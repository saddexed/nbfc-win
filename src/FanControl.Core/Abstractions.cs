namespace FanControl.Core;

/// <summary>Embedded controller register access.</summary>
public interface IEmbeddedController
{
    /// <summary>
    /// Takes the cross-process EC lock for a multi-register transaction. Must be re-entrant
    /// (individual register operations may take it again). Throws <see cref="TimeoutException"/>.
    /// </summary>
    IDisposable AcquireLock(TimeSpan timeout);

    byte ReadByte(byte register);
    ushort ReadWord(byte register);
    void WriteByte(byte register, byte value);
    void WriteWord(byte register, ushort value);
}

/// <summary>Source of the temperature that drives the fan curves (°C).</summary>
public interface ITemperatureSource
{
    string DisplayName { get; }

    float GetTemperature();
}

/// <summary>
/// Discrete GPU temperature for fans that follow the GPU. Null while the GPU is asleep or not reporting; those fans then
/// use the CPU temperature.
/// </summary>
public interface IGpuTemperatureSource
{
    string DisplayName { get; }

    float? TryGetTemperature();
}

/// <summary>Which temperature a fan follows.</summary>
public enum FanSensor { Cpu, Gpu }

public static class FanSensors
{
    /// <summary>GPU for fans whose name mentions the GPU ("GPU", "GPU Fan", "VGA"), otherwise CPU.</summary>
    public static FanSensor ForName(string name) =>
        name.Contains("GPU", StringComparison.OrdinalIgnoreCase) || name.Contains("VGA", StringComparison.OrdinalIgnoreCase)
            ? FanSensor.Gpu
            : FanSensor.Cpu;
}

/// <param name="Temperature">The (filtered) temperature this fan followed on the last tick; NaN before the first.</param>
/// <param name="Sensor">The sensor that temperature came from (a GPU fan reports CPU while the GPU sleeps).</param>
public sealed record FanStatus(string Name, float TargetSpeed, float CurrentSpeed, bool AutoControl, bool CriticalMode,
    float Temperature = float.NaN, FanSensor Sensor = FanSensor.Cpu);
