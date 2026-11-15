using FanControl.Core.Configuration;

namespace FanControl.Core.Tests;

/// <summary>Each fan follows its own sensor and limit; critical mode is shared (user's design, 2026-11-17).</summary>
public class PerFanSensorTests
{
    private const byte CpuWrite = 45, GpuWrite = 44;

    private sealed class FakeGpu : IGpuTemperatureSource
    {
        public float? Value { get; set; }
        public int Reads { get; private set; }
        public string DisplayName => "Fake GPU";
        public float? TryGetTemperature() { Reads++; return Value; }
    }

    /// <summary>HP config (fans "CPU" and "GPU"); CPU limit 80, GPU limit 85; flat curves (CPU 20%, GPU 30%).</summary>
    private static (FanControlEngine Engine, FakeEmbeddedController Ec, FakeTemperature Cpu, FakeGpu Gpu) Create(int cpuCritical = 80, int gpuCritical = 85)
    {
        var ec = new FakeEmbeddedController();
        var cpu = new FakeTemperature { Value = 50 };
        var gpu = new FakeGpu { Value = 45 };
        var profile = new CurveProfile(CurveMode.Linear, 5, 1000, 75,
        [
            new("CPU", [new(0, 20)], cpuCritical),
            new("GPU", [new(0, 30)], gpuCritical),
        ]);
        var engine = new FanControlEngine(ConfigLoaderTests.LoadHpConfig(), ec, cpu, new PassThroughFilter(), profile, () => 0,
            gpu, () => new PassThroughFilter());
        engine.Start(readOnly: false);
        return (engine, ec, cpu, gpu);
    }

    [Theory]
    [InlineData("GPU", FanSensor.Gpu)]
    [InlineData("GPU Fan", FanSensor.Gpu)]
    [InlineData("vga fan", FanSensor.Gpu)]
    [InlineData("CPU", FanSensor.Cpu)]
    [InlineData("Fan #1", FanSensor.Cpu)]
    public void SensorFromFanName(string name, FanSensor expected) => Assert.Equal(expected, FanSensors.ForName(name));

    [Fact]
    public void GpuFan_FollowsTheGpu_CpuFan_TheCpu()
    {
        var (engine, _, _, _) = Create();
        engine.Tick();

        Assert.Equal(50, engine.Fans[0].Temperature);
        Assert.Equal(FanSensor.Cpu, engine.Fans[0].Sensor);
        Assert.Equal(45, engine.Fans[1].Temperature);
        Assert.Equal(FanSensor.Gpu, engine.Fans[1].Sensor);
    }

    [Fact]
    public void SleepingGpu_GpuFanUsesTheCpu()
    {
        var (engine, _, cpu, gpu) = Create();
        gpu.Value = null; // D3
        cpu.Value = 62;
        engine.Tick();

        Assert.Equal(62, engine.Fans[1].Temperature);
        Assert.Equal(FanSensor.Cpu, engine.Fans[1].Sensor);
    }

    [Fact]
    public void GpuAboveItsLimit_BothFansGoToFullSpeed()
    {
        var (engine, ec, cpu, gpu) = Create();
        cpu.Value = 60;
        gpu.Value = 86; // GPU limit 85, CPU fine
        engine.Tick();

        Assert.Equal(100, ec.Registers[CpuWrite]);
        Assert.Equal(100, ec.Registers[GpuWrite]);
        Assert.True(engine.Fans[0].CriticalMode);
        Assert.True(engine.Fans[1].CriticalMode);
    }

    [Fact]
    public void CpuLimitIsCheckedOnTheCpu_NotTheGpu()
    {
        var (engine, ec, cpu, gpu) = Create();
        cpu.Value = 70;
        gpu.Value = 82; // above the CPU's 80, below the GPU's 85: not critical
        engine.Tick();

        Assert.False(engine.Fans[0].CriticalMode);
        Assert.Equal(20, ec.Registers[CpuWrite]);
        Assert.Equal(30, ec.Registers[GpuWrite]);
    }

    [Fact]
    public void CriticalEnds_OnlyWhenEveryFanIsBelowItsLimit()
    {
        var (engine, ec, cpu, gpu) = Create();
        cpu.Value = 81;
        gpu.Value = 86;
        engine.Tick();
        Assert.True(engine.Fans[0].CriticalMode);

        cpu.Value = 70; // CPU fine, GPU still above
        engine.Tick();
        Assert.True(engine.Fans[0].CriticalMode);

        gpu.Value = 85; // at the limit: stays
        engine.Tick();
        Assert.True(engine.Fans[1].CriticalMode);

        gpu.Value = 84;
        engine.Tick();
        Assert.False(engine.Fans[0].CriticalMode);
        Assert.False(engine.Fans[1].CriticalMode);
        Assert.Equal(20, ec.Registers[CpuWrite]);
        Assert.Equal(30, ec.Registers[GpuWrite]);
    }

    [Fact]
    public void FixedSpeed_IsOverriddenByCritical_AndRestored()
    {
        var (engine, ec, cpu, gpu) = Create();
        engine.SetTargetSpeed(0, 30);
        gpu.Value = 90;
        engine.Tick();
        Assert.Equal(100, ec.Registers[CpuWrite]);

        gpu.Value = 50;
        engine.Tick();
        Assert.Equal(30, ec.Registers[CpuWrite]);
    }

    [Fact]
    public void GpuFailure_FallsBackToCpu_WithoutFailSafe()
    {
        var ec = new FakeEmbeddedController();
        var cpu = new FakeTemperature { Value = 55 };
        var gpu = new ThrowingGpu();
        var engine = new FanControlEngine(ConfigLoaderTests.LoadHpConfig(), ec, cpu, new PassThroughFilter(), null, () => 0,
            gpu, () => new PassThroughFilter());
        engine.Start(readOnly: false);

        engine.Tick();

        Assert.False(engine.FailSafeActive);
        Assert.Equal(55, engine.Fans[1].Temperature);
    }

    [Fact]
    public void NoGpuFan_GpuIsNeverRead()
    {
        var ec = new FakeEmbeddedController();
        var config = ConfigLoaderTests.LoadHpConfig();
        foreach (var fan in config.FanConfigurations)
            fan.FanDisplayName = "Fan";
        var gpu = new FakeGpu { Value = 50 };
        var engine = new FanControlEngine(config, ec, new FakeTemperature(), new PassThroughFilter(), null, () => 0,
            gpu, () => new PassThroughFilter());
        engine.Start(readOnly: false);

        engine.Tick();

        Assert.Equal(0, gpu.Reads);
    }

    [Fact]
    public void WithoutProfile_EveryFanUsesTheConfigLimit()
    {
        var ec = new FakeEmbeddedController();
        var gpu = new FakeGpu { Value = 81 }; // HP config: CriticalTemperature 80
        var engine = new FanControlEngine(ConfigLoaderTests.LoadHpConfig(), ec, new FakeTemperature { Value = 50 },
            new PassThroughFilter(), null, () => 0, gpu, () => new PassThroughFilter());
        engine.Start(readOnly: false);

        engine.Tick();

        Assert.True(engine.Fans[0].CriticalMode);
    }

    [Fact]
    public void Profile_PerFanCriticalTemperature()
    {
        var profile = new CurveProfile(CurveMode.Linear, 5, 1000, 75, [new("CPU", [new(0, 0)], 80), new("GPU", [new(0, 0)])]);
        Assert.Equal(80, profile.CriticalTemperatureFor(0));
        Assert.Equal(75, profile.CriticalTemperatureFor(1)); // falls back to the profile's
        Assert.Null(profile.Validate(2));
        Assert.NotNull((profile with { Fans = [new("CPU", [new(0, 0)], 39), new("GPU", [new(0, 0)])] }).Validate(2));

        var converted = CurveProfile.FromNbfc(ConfigLoaderTests.LoadHpConfig());
        Assert.All(converted.Fans, f => Assert.Equal(80, f.CriticalTemperature));
    }

    private sealed class ThrowingGpu : IGpuTemperatureSource
    {
        public string DisplayName => "Broken GPU";
        public float? TryGetTemperature() => throw new InvalidOperationException("driver gone");
    }

    [Fact]
    public void EachFanUsesItsOwnMode()
    {
        var ec = new FakeEmbeddedController();
        var profile = new CurveProfile(CurveMode.Linear, 0, 1000, 90,
        [
            new("CPU", [new(40, 0), new(60, 100)]),                  // the profile's: linear
            new("GPU", [new(40, 0), new(60, 100)], Mode: CurveMode.Step),
        ]);
        Assert.Equal(CurveMode.Linear, profile.ModeFor(0));
        Assert.Equal(CurveMode.Step, profile.ModeFor(1));
        var engine = new FanControlEngine(ConfigLoaderTests.LoadHpConfig(), ec, new FakeTemperature { Value = 50 }, new PassThroughFilter(),
            profile, () => 0, new FakeGpu { Value = 50 }, () => new PassThroughFilter());
        engine.Start(readOnly: false);

        engine.Tick();

        Assert.Equal(50, ec.Registers[CpuWrite]); // halfway between the points
        Assert.Equal(0, ec.Registers[GpuWrite]);  // the 40 °C step until 60 °C
    }
}
