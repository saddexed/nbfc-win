namespace FanControl.Core.Configuration;

public enum CurveMode
{
    /// <summary>Speed is linearly interpolated between points (MSI Afterburner's default).</summary>
    Linear,

    /// <summary>Each point's speed applies from its temperature up to the next point.</summary>
    Step,
}

public sealed record CurvePointDefinition(int Temperature, float Speed);

/// <param name="CriticalTemperature">This fan's limit (°C, measured on its own sensor); null: the profile's.</param>
/// <param name="Mode">This fan's curve mode; null: the profile's.</param>
public sealed record FanCurveDefinition(string Name, IReadOnlyList<CurvePointDefinition> Points, int? CriticalTemperature = null,
    CurveMode? Mode = null);

/// <summary>
/// User fan curves for one config, MSI Afterburner style: (temperature, speed) points per fan plus a
/// global hysteresis and update period, and a mode and critical temperature per fan (<see cref="Mode"/> and
/// <see cref="CriticalTemperature"/> are the defaults for fans without their own). Stored separately from the NBFC XML
/// (which has no fields for these).
/// </summary>
public sealed record CurveProfile(
    CurveMode Mode,
    int Hysteresis,
    int UpdatePeriodMs,
    int CriticalTemperature,
    IReadOnlyList<FanCurveDefinition> Fans)
{
    public const int MaxPoints = 32;
    public const int MaxTemperature = 120;
    public const int MaxHysteresis = 20;
    public const int DefaultHysteresis = 5;
    public const int MinUpdatePeriodMs = 1000;
    public const int MaxUpdatePeriodMs = 10000;
    public const int MinCriticalTemperature = 40;

    /// <summary>The critical temperature of fan <paramref name="index"/>.</summary>
    public int CriticalTemperatureFor(int index) => Fans[index].CriticalTemperature ?? CriticalTemperature;

    /// <summary>The curve mode of fan <paramref name="index"/>.</summary>
    public CurveMode ModeFor(int index) => Fans[index].Mode ?? Mode;

    /// <summary>Returns a user-facing error, or null if the profile is valid for a config with <paramref name="fanCount"/> fans.</summary>
    public string? Validate(int fanCount)
    {
        if (Fans.Count != fanCount)
            return $"Expected curves for {fanCount} fans, got {Fans.Count}.";
        if (Hysteresis is < 0 or > MaxHysteresis)
            return $"Hysteresis must be 0-{MaxHysteresis} °C.";
        if (UpdatePeriodMs is < MinUpdatePeriodMs or > MaxUpdatePeriodMs)
            return $"Update period must be {MinUpdatePeriodMs}-{MaxUpdatePeriodMs} ms.";
        if (CriticalTemperature is < MinCriticalTemperature or > MaxTemperature)
            return $"Critical temperature must be {MinCriticalTemperature}-{MaxTemperature} °C.";

        foreach (var fan in Fans)
        {
            if (fan.CriticalTemperature is < MinCriticalTemperature or > MaxTemperature)
                return $"{fan.Name}: critical temperature must be {MinCriticalTemperature}-{MaxTemperature} °C.";
            if (fan.Points.Count == 0)
                return $"{fan.Name}: the curve needs at least one point.";
            if (fan.Points.Count > MaxPoints)
                return $"{fan.Name}: at most {MaxPoints} points are allowed.";
            foreach (var p in fan.Points)
            {
                if (p.Temperature is < 0 or > MaxTemperature)
                    return $"{fan.Name}: temperatures must be 0-{MaxTemperature} °C.";
                if (!(p.Speed is >= 0 and <= 100))
                    return $"{fan.Name}: speeds must be 0-100%.";
            }
            if (fan.Points.GroupBy(p => p.Temperature).FirstOrDefault(g => g.Count() > 1) is { } dup)
                return $"{fan.Name}: two points share the temperature {dup.Key} °C.";
        }
        return null;
    }

    /// <summary>
    /// Converts NBFC thresholds into an equivalent starting profile: Step mode, one point per threshold,
    /// hysteresis = <see cref="DefaultHysteresis"/> (user's call; NBFC's own up/down gaps are often 10 °C or more),
    /// update period = the config's poll interval, every fan's critical temperature = the config's.
    /// </summary>
    public static CurveProfile FromNbfc(FanControlConfigV2 config)
    {
        var fans = config.FanConfigurations.Select((f, i) =>
        {
            var thresholds = (f.TemperatureThresholds.Count > 0 ? f.TemperatureThresholds : FanConfiguration.DefaultTemperatureThresholds)
                .OrderBy(t => t.UpThreshold).ToList();
            var points = thresholds
                .Select(t => new CurvePointDefinition(Math.Clamp(t.UpThreshold, 0, MaxTemperature), t.FanSpeed))
                .DistinctBy(p => p.Temperature)
                .ToList();
            return (Name: string.IsNullOrWhiteSpace(f.FanDisplayName) ? $"Fan #{i + 1}" : f.FanDisplayName, Points: points);
        }).ToList();

        int critical = Math.Clamp(config.CriticalTemperature, MinCriticalTemperature, MaxTemperature);
        return new CurveProfile(
            CurveMode.Step,
            DefaultHysteresis,
            Math.Clamp(config.EcPollInterval, MinUpdatePeriodMs, MaxUpdatePeriodMs),
            critical,
            fans.Select(f => new FanCurveDefinition(f.Name, f.Points, critical)).ToList());
    }
}
