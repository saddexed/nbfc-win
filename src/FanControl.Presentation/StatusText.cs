using FanControl.Ipc;

namespace FanControl.Presentation;

public enum TemperatureTone { Unknown, Normal, Warm, Hot }

public enum MessageSeverity { Warning, Error }

/// <summary>A notice to show prominently (fail-safe, critical mode, last error).</summary>
public sealed record StatusMessage(string Title, string Text, MessageSeverity Severity);

/// <summary>User-facing texts derived from <see cref="ServiceStatus"/>; shared by the tray and the app.</summary>
public static class StatusText
{
    public const float WarmFrom = 60, HotFrom = 75;

    public static string State(ServiceStatus? s) => s switch
    {
        null => "Disconnected",
        { Suspended: true } => "Suspended",
        { Enabled: false } => "Stopped",
        { ReadOnly: true } => "Monitoring (read-only)",
        _ => "Controlling fans",
    };

    /// <summary>"64 °C" whenever the service reports a temperature (also while control is off: it keeps monitoring), otherwise "--".</summary>
    public static string Temperature(ServiceStatus? s) =>
        s is { Temperature: { } t } ? $"{t:F0} °C" : "--";

    public static TemperatureTone Tone(ServiceStatus? s) =>
        s is { Temperature: { } t } ? Tone(t) : TemperatureTone.Unknown;

    /// <summary>"52 °C" while the discrete GPU is on and reporting, otherwise "--".</summary>
    public static string GpuTemperature(GpuInfo? gpu) =>
        gpu is { Active: true, Temperature: { } t } ? $"{t:F0} °C" : "--";

    /// <summary>Label above the GPU temperature: "GPU", or "GPU · Inactive" while it sleeps.</summary>
    public static string GpuLabel(GpuInfo? gpu) => gpu is { Active: false } ? "GPU · Inactive" : "GPU";

    public static TemperatureTone GpuTone(GpuInfo? gpu) =>
        gpu is { Active: true, Temperature: { } t } ? Tone(t) : TemperatureTone.Unknown;

    public static TemperatureTone Tone(float temperature) => temperature switch
    {
        >= HotFrom => TemperatureTone.Hot,
        >= WarmFrom => TemperatureTone.Warm,
        _ => TemperatureTone.Normal,
    };

    /// <summary>The most important problem, or null if all is well.</summary>
    public static StatusMessage? Message(ServiceStatus? s, string? connectionError = null)
    {
        if (s is null)
            return new StatusMessage("", connectionError ?? "The nbfc-win service is not running.", MessageSeverity.Error);
        if (s.FailSafe)
            return new StatusMessage("Temperature sensor failed", "Fans handed to the BIOS.", MessageSeverity.Error);
        if (s.Fans.Any(f => f.CriticalMode))
            return new StatusMessage("Critical temperature", "Fans at 100%.", MessageSeverity.Warning);
        if (s.LastError is { } error)
            return new StatusMessage("Error", error, MessageSeverity.Warning);
        return null;
    }

    public static string FanMode(FanInfo fan) => fan.CriticalMode ? "critical" : fan.AutoControl ? "auto" : "fixed";

    /// <summary>
    /// The temperature the fan follows: "64 °C", plus the sensor when the fan isn't named after it ("64 °C (CPU)" for
    /// the GPU fan while the GPU sleeps). Empty when the service doesn't report it.
    /// </summary>
    public static string FanTemperature(FanInfo fan) => fan.Temperature is not { } t
        ? ""
        : fan.Sensor is { } sensor && !fan.Name.Contains(sensor, StringComparison.OrdinalIgnoreCase)
            ? $"{t:F0} °C ({sensor})"
            : $"{t:F0} °C";

    /// <summary>Whether the user may change fan speeds (control running and not read-only).</summary>
    public static bool CanWrite(ServiceStatus? s) => s is { Enabled: true, ReadOnly: false, Suspended: false };

    /// <summary>
    /// Value the speed slider shows. Fixed mode: the requested speed. Auto mode: the slider holds the speed to use when
    /// Auto is turned off, so it keeps <paramref name="shown"/> (the user may have moved it); the curve's target the first time.
    /// </summary>
    public static int SliderValue(FanInfo fan, int? shown = null) => fan.AutoControl && shown is { } kept
        ? Math.Clamp(kept, 0, 100)
        : (int)Math.Clamp(MathF.Round(fan.AutoControl ? fan.TargetSpeed : fan.RequestedSpeed), 0, 100);
}
