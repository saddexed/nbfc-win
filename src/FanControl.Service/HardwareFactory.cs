using FanControl.Core;
using FanControl.Hardware;
using FanControl.Ipc;

namespace FanControl.Service;

internal interface IHardwareFactory
{
    IEmbeddedController GetEmbeddedController();
    ITemperatureSource GetTemperatureSource();

    /// <summary>The discrete GPU for the dashboard (never woken). Null if there is none.</summary>
    GpuInfo? ReadGpu() => null;

    /// <summary>The discrete GPU temperature for GPU fans; null: they follow the CPU.</summary>
    IGpuTemperatureSource? GetGpuTemperatureSource() => null;

    /// <summary>EC registers to read temperatures from (the selected config's); null: LibreHardwareMonitor only.</summary>
    void UseSensors(SensorRegisters? sensors) { }
}

/// <summary>
/// Opens PawnIO EC access and the LibreHardwareMonitor CPU sensor once, on first successful use. Temperatures come from
/// the EC registers of <see cref="UseSensors"/> when set, with LibreHardwareMonitor as the fallback.
/// </summary>
internal sealed class HardwareFactory : IHardwareFactory, IDisposable
{
    private readonly object _sync = new();
    private PawnIoEcPorts? _ports;
    private EcMutexLock? _lock;
    private EmbeddedController? _ec;
    private LhmCpuTemperatureSource? _temperature;
    private readonly DiscreteGpuMonitor _gpu = new();
    private SensorRegisters? _sensors;

    public IEmbeddedController GetEmbeddedController()
    {
        lock (_sync)
        {
            if (_ec is not null)
                return _ec;

            // Build in locals so a failure part-way doesn't leak the PawnIO handle on retry.
            var ports = PawnIoEcPorts.Open();
            try
            {
                var ecLock = new EcMutexLock();
                _ec = new EmbeddedController(ports, ecLock);
                _ports = ports;
                _lock = ecLock;
                return _ec;
            }
            catch
            {
                ports.Dispose();
                throw;
            }
        }
    }

    public ITemperatureSource GetTemperatureSource()
    {
        lock (_sync)
        {
            if (_sensors?.CpuRegister is not { } register)
                return Lhm();
            IEmbeddedController ec;
            try
            {
                ec = GetEmbeddedController();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return Lhm(); // no EC access: sensors only
            }
            return new FallbackTemperatureSource(new EcTemperatureSource(ec, (byte)register), Lhm);
        }
    }

    private LhmCpuTemperatureSource Lhm()
    {
        lock (_sync)
            return _temperature ??= new LhmCpuTemperatureSource();
    }

    public void UseSensors(SensorRegisters? sensors)
    {
        lock (_sync)
            _sensors = sensors;
        _gpu.EcTemperature = sensors?.GpuRegister is { } register ? () => ReadEcTemperature((byte)register) : null;
    }

    private float? ReadEcTemperature(byte register)
    {
        var ec = GetEmbeddedController();
        using (ec.AcquireLock(TimeSpan.FromSeconds(1)))
            return SensorRegisters.Plausible(ec.ReadByte(register));
    }

    public IGpuTemperatureSource GetGpuTemperatureSource() => _gpu;

    public GpuInfo? ReadGpu() => _gpu.Read() is { } g ? new GpuInfo(g.Name, g.Active, g.Temperature) : null;

    public void Dispose()
    {
        _gpu.Dispose();
        lock (_sync)
        {
            _temperature?.Dispose();
            _lock?.Dispose();
            _ports?.Dispose();
        }
    }
}
