namespace FanControl.Core.Configuration;

/// <summary>Checks an NBFC config (and its sensor registers) before it is saved. Messages are user-facing.</summary>
public static class ConfigValidator
{
    public const int MinPollInterval = 100, MaxPollInterval = 10000;
    public const int MinCriticalTemperature = 40, MaxCriticalTemperature = 120;
    public const int MaxFans = 8;

    /// <summary>Every problem found (empty: valid).</summary>
    public static List<string> Validate(FanControlConfigV2 config, SensorRegisters? sensors = null)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(config.NotebookModel))
            errors.Add("The model name is empty.");
        if (config.EcPollInterval is < MinPollInterval or > MaxPollInterval)
            errors.Add($"Poll interval must be {MinPollInterval}-{MaxPollInterval} ms.");
        if (config.CriticalTemperature is < MinCriticalTemperature or > MaxCriticalTemperature)
            errors.Add($"Critical temperature must be {MinCriticalTemperature}-{MaxCriticalTemperature} °C.");
        if (sensors?.Validate() is { } sensorError)
            errors.Add(sensorError);

        int maxValue = config.ReadWriteWords ? ushort.MaxValue : byte.MaxValue;
        int maxRegister = config.ReadWriteWords ? 254 : 255; // a word uses the next register too
        if (config.FanConfigurations.Count == 0)
            errors.Add("Add at least one fan.");
        if (config.FanConfigurations.Count > MaxFans)
            errors.Add($"At most {MaxFans} fans.");

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < config.FanConfigurations.Count; i++)
        {
            var fan = config.FanConfigurations[i];
            string name = string.IsNullOrWhiteSpace(fan.FanDisplayName) ? $"Fan {i + 1}" : fan.FanDisplayName.Trim();
            if (string.IsNullOrWhiteSpace(fan.FanDisplayName))
                errors.Add($"Fan {i + 1} has no name.");
            else if (!names.Add(name))
                errors.Add($"Two fans are called \"{name}\".");
            if (fan.ReadRegister < 0 || fan.ReadRegister > maxRegister || fan.WriteRegister < 0 || fan.WriteRegister > maxRegister)
                errors.Add($"{name}: registers must be 0-{maxRegister}.");
            if (!InRange(fan.MinSpeedValue, maxValue) || !InRange(fan.MaxSpeedValue, maxValue))
                errors.Add($"{name}: speed values must be 0-{maxValue}.");
            else if (fan.MinSpeedValue == fan.MaxSpeedValue)
                errors.Add($"{name}: the minimum and maximum speed values are the same.");
            if (fan.IndependentReadMinMaxValues)
            {
                if (!InRange(fan.MinSpeedValueRead, maxValue) || !InRange(fan.MaxSpeedValueRead, maxValue))
                    errors.Add($"{name}: read speed values must be 0-{maxValue}.");
                else if (fan.MinSpeedValueRead == fan.MaxSpeedValueRead)
                    errors.Add($"{name}: the minimum and maximum read values are the same.");
            }
            if (fan.ResetRequired && !InRange(fan.FanSpeedResetValue, maxValue))
                errors.Add($"{name}: the reset value must be 0-{maxValue}.");

            var ups = new HashSet<int>();
            foreach (var t in fan.TemperatureThresholds)
            {
                if (t.UpThreshold is < 0 or > 120 || t.DownThreshold is < 0 or > 120)
                    errors.Add($"{name}: threshold temperatures must be 0-120 °C.");
                else if (t.DownThreshold > t.UpThreshold)
                    errors.Add($"{name}: a threshold's down temperature ({t.DownThreshold}) is above its up temperature ({t.UpThreshold}).");
                if (!ups.Add(t.UpThreshold))
                    errors.Add($"{name}: two thresholds start at {t.UpThreshold} °C.");
            }
            foreach (var o in fan.FanSpeedPercentageOverrides)
            {
                if (o.FanSpeedPercentage is < 0 or > 100)
                    errors.Add($"{name}: override percentages must be 0-100.");
                if (!InRange(o.FanSpeedValue, maxValue))
                    errors.Add($"{name}: override values must be 0-{maxValue}.");
                if ((o.TargetOperation & OverrideTargetOperation.ReadWrite) == 0)
                    errors.Add($"{name}: an override applies to neither reading nor writing.");
            }
        }

        foreach (var w in config.RegisterWriteConfigurations)
        {
            if (w.Register is < 0 or > 255)
                errors.Add("Register writes: registers must be 0-255.");
            if (w.Value is < 0 or > 255 || (w.ResetRequired && w.ResetValue is < 0 or > 255))
                errors.Add($"Register write {w.Register}: values must be 0-255.");
        }
        return errors.Distinct().ToList();
    }

    private static bool InRange(int value, int max) => value >= 0 && value <= max;
}
