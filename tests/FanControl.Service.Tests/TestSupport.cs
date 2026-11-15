using FanControl.Core;
using FanControl.Ipc;

namespace FanControl.Service.Tests;

/// <summary>Temp directory laid out like the service's data: settings + a Configs folder with the HP config.</summary>
internal sealed class TestEnvironment : IDisposable
{
    public const string HpConfigId = "HP Pavilion Gaming 15-ec2xxx";

    public TestEnvironment()
    {
        Root = Path.Combine(Path.GetTempPath(), "FanControlTests_" + Guid.NewGuid().ToString("N"));
        ConfigDir = Path.Combine(Root, "Configs");
        UserConfigDir = Path.Combine(Root, "UserConfigs");
        Directory.CreateDirectory(ConfigDir);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", HpConfigId + ".xml"), Path.Combine(ConfigDir, HpConfigId + ".xml"));
        // Same layout as production: writable user directory first, originals after it.
        CurvesDir = Path.Combine(Root, "Curves");
        SensorsDir = Path.Combine(Root, "Sensors");
        Paths = new ServicePaths(Path.Combine(Root, "settings.json"), [UserConfigDir, ConfigDir], Path.Combine(Root, "NbfcServiceSettings.xml"), CurvesDir,
            [SensorsDir]);
    }

    public string Root { get; }
    public string ConfigDir { get; }
    public string UserConfigDir { get; }
    public string CurvesDir { get; }
    public string SensorsDir { get; }
    public ServicePaths Paths { get; }
    public FakeHardware Hardware { get; } = new();

    public void WriteNbfcSettings(string xml) => File.WriteAllText(Paths.NbfcSettingsFile!, xml);

    public FanControlHost CreateHost() => new(Paths, Hardware);

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
    }
}

internal sealed class FakeHardware : IHardwareFactory
{
    public MirrorEc Ec { get; } = new();
    public FakeTemperature Temperature { get; } = new();
    public Exception? OpenError { get; set; }
    public GpuInfo? Gpu { get; set; }
    public int GpuReads { get; private set; }

    public IEmbeddedController GetEmbeddedController() => OpenError is null ? Ec : throw OpenError;
    public ITemperatureSource GetTemperatureSource() => Temperature;
    public GpuInfo? ReadGpu() { GpuReads++; return Gpu; }

    /// <summary>Every <see cref="IHardwareFactory.UseSensors"/> call.</summary>
    public List<SensorRegisters?> SensorCalls { get; } = [];
    public void UseSensors(SensorRegisters? sensors) => SensorCalls.Add(sensors);
}

/// <summary>EC where each fan's read register mirrors what was last written to its write register (HP layout).</summary>
internal sealed class MirrorEc : IEmbeddedController
{
    private readonly object _sync = new();
    public byte[] Registers { get; } = new byte[256];

    public IDisposable AcquireLock(TimeSpan timeout) => new Noop();

    public byte ReadByte(byte register) { lock (_sync) return Registers[register]; }

    public ushort ReadWord(byte register) { lock (_sync) return (ushort)(Registers[register] | Registers[register + 1] << 8); }

    public volatile int FailingRegister = -1;
    public int WriteCount;

    public void WriteByte(byte register, byte value)
    {
        Interlocked.Increment(ref WriteCount);
        if (register == FailingRegister)
            throw new TimeoutException($"fake write timeout on register {register}");
        lock (_sync)
        {
            Registers[register] = value;
            if (register == 44) Registers[46] = value;
            if (register == 45) Registers[47] = value;
        }
    }

    public void WriteWord(byte register, ushort value) => throw new NotSupportedException();

    private sealed class Noop : IDisposable { public void Dispose() { } }
}

internal sealed class FakeTemperature : ITemperatureSource
{
    public volatile float Value = 70;
    public string DisplayName => "Fake CPU";
    public float GetTemperature() => Value;
}
