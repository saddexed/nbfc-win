using System.Runtime.InteropServices;
using FanControl.Core;

namespace FanControl.Hardware;

/// <summary>Discrete GPU name, whether it is powered (D0), and its temperature when it is.</summary>
public sealed record GpuReading(string Name, bool Active, float? Temperature);

/// <summary>
/// Reads the discrete GPU without waking it: the power state comes from Plug and Play (<see cref="DisplayAdapters"/>),
/// and the temperature only while the GPU is already in D0: from the EC (<see cref="EcTemperature"/>) when the config
/// names a register, otherwise (or if that read fails) from <see cref="LhmGpuTemperatureSource"/>, which talks to the
/// driver. Readings are cached for 2 s. Thread-safe.
/// </summary>
public sealed class DiscreteGpuMonitor : IGpuTemperatureSource, IDisposable
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RetryOpenAfter = TimeSpan.FromMinutes(1);

    private readonly object _sync = new();
    private LhmGpuTemperatureSource? _sensor;
    private long _nextOpenAttempt;
    private GpuReading? _last;
    private long _lastAt = long.MinValue / 2;
    private bool _disposed;

    public string DisplayName => _last?.Name ?? "GPU";

    /// <summary>Reads the GPU temperature from the EC; null when it has no plausible value. Null: LHM only.</summary>
    public Func<float?>? EcTemperature { get; set; }

    /// <summary>For the fans: the temperature while the GPU is on and reporting, otherwise null.</summary>
    public float? TryGetTemperature() => Read() is { Active: true, Temperature: { } t } ? t : null;

    /// <summary>The discrete GPU, or null if there is none.</summary>
    public GpuReading? Read()
    {
        lock (_sync)
        {
            if (_disposed)
                return null;
            long now = Environment.TickCount64;
            if (now - _lastAt < CacheFor.TotalMilliseconds)
                return _last;
            _last = ReadCore(now);
            _lastAt = now;
            return _last;
        }
    }

    private GpuReading? ReadCore(long now)
    {
        var adapters = DisplayAdapters.Enumerate();
        int index = LhmGpuTemperatureSource.ChooseGpu(adapters.Select(a => (a.Kind, a.Name)).ToArray());
        if (index < 0)
            return null;
        var gpu = adapters[index];
        if (!IsActive(gpu.PowerState))
            return new GpuReading(gpu.Name, Active: false, Temperature: null);

        if (ReadEc() is { } fromEc)
            return new GpuReading(gpu.Name, Active: true, fromEc);

        if (_sensor is null && now >= _nextOpenAttempt)
        {
            _sensor = LhmGpuTemperatureSource.TryOpen();
            if (_sensor is null)
                _nextOpenAttempt = now + (long)RetryOpenAfter.TotalMilliseconds;
        }
        float? temperature;
        try
        {
            temperature = (float?)_sensor?.GetTemperature();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException or DllNotFoundException or EntryPointNotFoundException)
        {
            temperature = null;
        }
        return new GpuReading(gpu.Name, Active: true, temperature);
    }

    private float? ReadEc()
    {
        try
        {
            return EcTemperature?.Invoke();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>D0, or no power state reported (treated as on).</summary>
    internal static bool IsActive(DevicePowerState state) => state is DevicePowerState.D0 or DevicePowerState.Unknown;

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _sensor?.Dispose();
            _sensor = null;
        }
    }
}
