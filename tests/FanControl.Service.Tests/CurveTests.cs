using FanControl.Ipc;

namespace FanControl.Service.Tests;

public class CurveTests
{
    private const byte CpuWrite = 45, GpuWrite = 44;

    private static ConfigCurves LinearCurves(ConfigCurves current) => current with
    {
        Mode = CurveModes.Linear,
        Hysteresis = 3,
        UpdatePeriodMs = 1000,
        CriticalTemperature = 90,
        Fans =
        [
            new FanCurve("CPU", [new CurvePoint(40, 0), new CurvePoint(80, 80)]),
            new FanCurve("GPU", [new CurvePoint(0, 33)]),
        ],
    };

    private string CurveFile(TestEnvironment env) => Path.Combine(env.CurvesDir, TestEnvironment.HpConfigId + ".json");

    [Fact]
    public void GetCurves_WithoutSavedCurves_ConvertsNbfcConfig()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);

        var curves = host.GetCurves();

        Assert.Equal(TestEnvironment.HpConfigId, curves.ConfigId);
        Assert.Equal(CurveModes.Step, curves.Mode);
        Assert.Equal(5, curves.Hysteresis);
        Assert.Equal(1000, curves.UpdatePeriodMs);
        Assert.Equal(80, curves.CriticalTemperature);
        Assert.Equal([60, 64, 68, 72, 75, 100], curves.Fans[0].Points.Select(p => p.Temperature));
        Assert.False(curves.Customized);
        Assert.False(curves.CanReset);
    }

    [Fact]
    public void SaveCurves_WritesJson_AndAppliesImmediately()
    {
        using var env = new TestEnvironment();
        env.Hardware.Temperature.Value = 60;
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);
        host.Tick();

        host.SaveCurves(LinearCurves(host.GetCurves()));
        host.Tick();

        Assert.True(File.Exists(CurveFile(env)));
        Assert.Equal(40, env.Hardware.Ec.Registers[CpuWrite]); // linear 40->80 °C maps 0->80%: 40% at 60 °C
        Assert.Equal(33, env.Hardware.Ec.Registers[GpuWrite]);

        var saved = host.GetCurves();
        Assert.True(saved.Customized);
        Assert.Equal(CurveModes.Linear, saved.Mode);
        Assert.Equal(3, saved.Hysteresis);
        Assert.Equal(90, saved.CriticalTemperature);
    }

    [Fact]
    public void SavedCurves_SurviveRestart()
    {
        using var env = new TestEnvironment();
        env.Hardware.Temperature.Value = 60;
        using (var host = env.CreateHost())
        {
            host.SelectConfig(TestEnvironment.HpConfigId);
            host.SaveCurves(LinearCurves(host.GetCurves()));
        }

        using var restarted = env.CreateHost();
        restarted.Initialize();
        restarted.Tick();
        Assert.Equal(40, env.Hardware.Ec.Registers[CpuWrite]);
    }

    [Fact]
    public void ResetCurves_DeletesJson_AndRestoresNbfcBehaviour()
    {
        using var env = new TestEnvironment();
        env.Hardware.Temperature.Value = 60;
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);
        host.SaveCurves(LinearCurves(host.GetCurves()));

        host.ResetCurves();
        host.Tick();

        Assert.False(File.Exists(CurveFile(env)));
        Assert.False(host.GetCurves().Customized);
        Assert.Equal(0, env.Hardware.Ec.Registers[CpuWrite]); // NBFC HP curve: 0% at 60 °C
    }

    [Fact]
    public void ResetCurves_WithoutSavedCurves_Throws()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);

        Assert.Throws<InvalidOperationException>(host.ResetCurves);
    }

    [Fact]
    public void CorruptCurveFile_IsIgnored_AndNbfcCurveUsed()
    {
        using var env = new TestEnvironment();
        env.Hardware.Temperature.Value = 60;
        Directory.CreateDirectory(env.CurvesDir);
        File.WriteAllText(CurveFile(env), "{ not json");
        using var host = env.CreateHost();

        host.SelectConfig(TestEnvironment.HpConfigId);
        host.Tick();

        Assert.True(host.GetStatus().Enabled);
        Assert.False(host.GetCurves().Customized);
        Assert.Equal(0, env.Hardware.Ec.Registers[CpuWrite]);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("empty")]
    [InlineData("speed")]
    [InlineData("hysteresis")]
    [InlineData("period")]
    [InlineData("critical")]
    [InlineData("mode")]
    [InlineData("fan-count")]
    [InlineData("config-changed")]
    public void SaveCurves_RejectsInvalidInput_WithoutWriting(string kind)
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);
        var good = LinearCurves(host.GetCurves());

        ConfigCurves bad = kind switch
        {
            "duplicate" => good with { Fans = [new FanCurve("CPU", [new(50, 10), new(50, 20)]), good.Fans[1]] },
            "empty" => good with { Fans = [new FanCurve("CPU", []), good.Fans[1]] },
            "speed" => good with { Fans = [new FanCurve("CPU", [new(50, 150)]), good.Fans[1]] },
            "hysteresis" => good with { Hysteresis = 50 },
            "period" => good with { UpdatePeriodMs = 100 },
            "critical" => good with { CriticalTemperature = 10 },
            "mode" => good with { Mode = "wobbly" },
            "fan-count" => good with { Fans = [good.Fans[0]] },
            _ => good with { ConfigId = "Other" },
        };

        Assert.Throws<ArgumentException>(() => host.SaveCurves(bad));
        Assert.False(File.Exists(CurveFile(env)));
    }

    [Fact]
    public void Dispatcher_RoundTripsCurves()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        IpcDispatcher.Handle(host, new IpcRequest(Commands.SetConfig, ConfigId: TestEnvironment.HpConfigId));

        var get = IpcDispatcher.Handle(host, new IpcRequest(Commands.GetCurves));
        Assert.True(get.Ok);

        var save = IpcDispatcher.Handle(host, new IpcRequest(Commands.SaveCurves, Curves: LinearCurves(get.Curves!)));
        Assert.True(save.Ok, save.Error);
        Assert.True(save.Curves!.Customized);

        var missing = IpcDispatcher.Handle(host, new IpcRequest(Commands.SaveCurves));
        Assert.False(missing.Ok);

        var reset = IpcDispatcher.Handle(host, new IpcRequest(Commands.ResetCurves));
        Assert.True(reset.Ok, reset.Error);
        Assert.False(reset.Curves!.Customized);
    }

    [Fact]
    public void PerFanCriticalTemperature_RoundTrips()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);
        Assert.All(host.GetCurves().Fans, f => Assert.Equal(80, f.CriticalTemperature)); // from the config

        var edited = LinearCurves(host.GetCurves());
        edited = edited with { Fans = [edited.Fans[0] with { CriticalTemperature = 82 }, edited.Fans[1] with { CriticalTemperature = 88 }] };
        host.SaveCurves(edited);

        var saved = host.GetCurves();
        Assert.Equal(82, saved.Fans[0].CriticalTemperature);
        Assert.Equal(88, saved.Fans[1].CriticalTemperature);
    }

    [Fact]
    public void CurveFileWithoutPerFanCritical_UsesTheProfileDefault()
    {
        using var env = new TestEnvironment();
        Directory.CreateDirectory(env.CurvesDir);
        File.WriteAllText(CurveFile(env), """
            {"mode":"linear","hysteresis":10,"updatePeriodMs":1000,"criticalTemperature":78,
             "fans":[{"name":"CPU","points":[{"temperature":60,"speed":0}]},{"name":"GPU","points":[{"temperature":60,"speed":0}]}]}
            """);
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);

        var curves = host.GetCurves();
        Assert.True(curves.Customized);
        Assert.All(curves.Fans, f => Assert.Equal(78, f.CriticalTemperature));
    }

    [Fact]
    public void PerFanMode_RoundTrips_AndApplies()
    {
        using var env = new TestEnvironment();
        env.Hardware.Temperature.Value = 60;
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);

        var edited = LinearCurves(host.GetCurves());
        edited = edited with
        {
            Fans =
            [
                edited.Fans[0],
                new FanCurve("GPU", [new CurvePoint(40, 0), new CurvePoint(80, 80)], Mode: CurveModes.Step), // 0% until 80 °C
            ],
        };
        host.SaveCurves(edited);
        host.Tick();

        var saved = host.GetCurves();
        Assert.Equal(CurveModes.Linear, saved.Fans[0].Mode);
        Assert.Equal(CurveModes.Step, saved.Fans[1].Mode);
        Assert.Equal(40, env.Hardware.Ec.Registers[CpuWrite]); // linear: 40% at 60 °C
        Assert.Equal(0, env.Hardware.Ec.Registers[GpuWrite]);  // step: still the 40 °C point's 0%
    }

    [Fact]
    public void CurveFileWithoutPerFanMode_UsesTheProfileMode()
    {
        using var env = new TestEnvironment();
        Directory.CreateDirectory(env.CurvesDir);
        File.WriteAllText(CurveFile(env), """
            {"mode":"step","hysteresis":10,"updatePeriodMs":1000,"criticalTemperature":78,
             "fans":[{"name":"CPU","points":[{"temperature":60,"speed":0}]},{"name":"GPU","points":[{"temperature":60,"speed":0}]}]}
            """);
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);

        Assert.All(host.GetCurves().Fans, f => Assert.Equal(CurveModes.Step, f.Mode));
    }

    [Fact]
    public void SaveCurves_RejectsUnknownPerFanMode()
    {
        using var env = new TestEnvironment();
        using var host = env.CreateHost();
        host.SelectConfig(TestEnvironment.HpConfigId);
        var good = LinearCurves(host.GetCurves());

        Assert.Throws<ArgumentException>(() => host.SaveCurves(good with { Fans = [good.Fans[0] with { Mode = "wobbly" }, good.Fans[1]] }));
        Assert.False(File.Exists(CurveFile(env)));
    }
}
