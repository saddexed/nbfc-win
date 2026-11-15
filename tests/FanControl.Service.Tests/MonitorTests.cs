using FanControl.Core;

namespace FanControl.Service.Tests;

/// <summary>With fan control off the service still reports temperatures and fan speeds, without writing the EC.</summary>
public class MonitorTests
{
    private const byte CpuRead = 47, GpuRead = 46;

    private static FanControlHost StoppedHost(TestEnvironment env)
    {
        var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);
        host.Stop();
        env.Hardware.Ec.Registers[CpuRead] = 30; // the BIOS's speeds
        env.Hardware.Ec.Registers[GpuRead] = 52;
        env.Hardware.Ec.WriteCount = 0;
        return host;
    }

    [Fact]
    public void ControlOff_ReportsTemperatureAndFans_WithoutWriting()
    {
        using var env = new TestEnvironment();
        env.Hardware.Temperature.Value = 64;
        using var host = StoppedHost(env);

        host.Tick();
        host.Tick();
        var s = host.GetStatus();

        Assert.False(s.Enabled);
        Assert.Equal(64, s.Temperature);
        Assert.Equal("Fake CPU", s.TemperatureSource);
        Assert.Equal(2, s.Fans.Length);
        Assert.Equal(30, s.Fans[0].CurrentSpeed, 0.01f);
        Assert.Equal(52, s.Fans[1].CurrentSpeed, 0.01f);
        Assert.Equal(0, env.Hardware.Ec.WriteCount);
    }

    [Fact]
    public void ControlOff_IsNeverCritical()
    {
        using var env = new TestEnvironment();
        env.Hardware.Temperature.Value = 95; // above the config's 80
        using var host = StoppedHost(env);

        host.Tick();

        Assert.All(host.GetStatus().Fans, f => Assert.False(f.CriticalMode));
        Assert.Equal(0, env.Hardware.Ec.WriteCount);
    }

    [Fact]
    public void ControlOff_SensorFailure_BlanksReadings()
    {
        using var env = new TestEnvironment();
        using var host = StoppedHost(env);
        host.Tick();
        env.Hardware.Temperature.Value = float.NaN;

        host.Tick();

        var s = host.GetStatus();
        Assert.Null(s.Temperature);
        Assert.Empty(s.Fans);
        Assert.Equal(0, env.Hardware.Ec.WriteCount);
    }

    [Fact]
    public void Start_ReplacesTheMonitor()
    {
        using var env = new TestEnvironment();
        using var host = StoppedHost(env);
        host.Tick();

        host.Start();
        host.Tick();

        var s = host.GetStatus();
        Assert.True(s.Enabled);
        Assert.True(env.Hardware.Ec.WriteCount > 0);
    }

    [Fact]
    public void SensorRegisters_ArePassedToTheHardware()
    {
        using var env = new TestEnvironment();
        Directory.CreateDirectory(env.SensorsDir);
        File.WriteAllText(Path.Combine(env.SensorsDir, TestEnvironment.HpConfigId + ".json"), """{"cpuRegister":87,"gpuRegister":183}""");
        using var host = env.CreateHost();

        host.SelectConfig(TestEnvironment.HpConfigId);
        host.Start();

        Assert.Equal(new SensorRegisters(87, 183), env.Hardware.SensorCalls[^1]);
    }

    [Fact]
    public void BadSensorFile_IsIgnored()
    {
        using var env = new TestEnvironment();
        Directory.CreateDirectory(env.SensorsDir);
        File.WriteAllText(Path.Combine(env.SensorsDir, TestEnvironment.HpConfigId + ".json"), """{"cpuRegister":300}""");
        using var host = env.CreateHost();

        host.SelectConfig(TestEnvironment.HpConfigId);
        host.Start();

        Assert.True(host.GetStatus().Enabled);
        Assert.Null(env.Hardware.SensorCalls[^1]);
    }
}
