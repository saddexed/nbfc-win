namespace FanControl.Core;

/// <summary>
/// EC registers holding temperatures (one byte, °C) for a config. NBFC's XML has no field for them, so they are stored
/// next to it (<c>Sensors\&lt;config&gt;.json</c>). Found with EC Sensor Finder.
/// </summary>
public sealed record SensorRegisters(int? CpuRegister = null, int? GpuRegister = null)
{
    /// <summary>Returns an error, or null if the registers are usable.</summary>
    public string? Validate() =>
        CpuRegister is < 0 or > 255 || GpuRegister is < 0 or > 255 ? "Sensor registers must be 0-255." : null;

    /// <summary>A plausible temperature from a register byte (0 and 128+ mean "no reading" on the ECs seen so far).</summary>
    public static float? Plausible(byte value) => value is > 0 and < 128 ? value : null;
}

/// <summary>A temperature read from one EC register (under the EC lock). Throws if the value isn't plausible.</summary>
public sealed class EcTemperatureSource(IEmbeddedController ec, byte register) : ITemperatureSource
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(1);

    public string DisplayName => $"EC register {register}";

    public float GetTemperature()
    {
        byte value;
        using (ec.AcquireLock(LockTimeout))
            value = ec.ReadByte(register);
        return SensorRegisters.Plausible(value)
            ?? throw new InvalidDataException($"EC register {register} reads {value}, not a temperature.");
    }
}

/// <summary>
/// The primary source, or the fallback whenever the primary fails (EC register first, LibreHardwareMonitor second). The
/// fallback is created on first use; if it fails too, its exception propagates (and the engine's fail-safe applies).
/// </summary>
public sealed class FallbackTemperatureSource(ITemperatureSource primary, Func<ITemperatureSource> fallback) : ITemperatureSource
{
    private ITemperatureSource? _fallback;
    private volatile bool _usingFallback;

    public string DisplayName => _usingFallback && _fallback is { } f ? f.DisplayName : primary.DisplayName;

    public float GetTemperature()
    {
        try
        {
            float t = primary.GetTemperature();
            if (float.IsFinite(t))
            {
                _usingFallback = false;
                return t;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
        _usingFallback = true;
        _fallback ??= fallback();
        return _fallback.GetTemperature();
    }
}
