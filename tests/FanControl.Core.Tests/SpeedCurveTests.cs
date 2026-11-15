using FanControl.Core.Configuration;

namespace FanControl.Core.Tests;

public class SpeedCurveTests
{
    private static readonly FanCurveDefinition Curve = new("CPU",
    [
        new(40, 0), new(60, 40), new(80, 100),
    ]);

    private sealed class Clock
    {
        public long Now;
        public long Read() => Now;
    }

    private static HysteresisCurve Linear(Clock clock, int hysteresis = 5, int periodMs = 1000) =>
        new(Curve, CurveMode.Linear, hysteresis, periodMs, clock.Read);

    [Theory]
    [InlineData(20, 0f)]     // below first point: flat
    [InlineData(40, 0f)]
    [InlineData(50, 20f)]    // halfway 40->60: 0..40
    [InlineData(70, 70f)]    // halfway 60->80: 40..100
    [InlineData(95, 100f)]   // beyond last point: flat
    public void Linear_Interpolates(double temperature, float expected)
    {
        Assert.Equal(expected, Linear(new Clock()).Evaluate(temperature), 3);
    }

    [Theory]
    [InlineData(50, 0f)]
    [InlineData(60, 40f)]
    [InlineData(79, 40f)]
    [InlineData(80, 100f)]
    public void Step_HoldsUntilNextPoint(double temperature, float expected)
    {
        var curve = new HysteresisCurve(Curve, CurveMode.Step, 0, 1000, new Clock().Read);
        Assert.Equal(expected, curve.Evaluate(temperature));
    }

    [Fact]
    public void IncreasesApplyImmediately()
    {
        var clock = new Clock();
        var curve = Linear(clock);

        Assert.Equal(20f, curve.Next(50));
        clock.Now += 1000;
        Assert.Equal(70f, curve.Next(70), 3);
    }

    [Fact]
    public void Decreases_WaitUntilHysteresisBelowLastChange()
    {
        var clock = new Clock();
        var curve = Linear(clock, hysteresis: 5);
        curve.Next(70); // 70%, latched at 70 °C

        clock.Now += 1000;
        Assert.Equal(70f, curve.Next(66), 3); // only 4 °C below: hold
        clock.Now += 1000;
        Assert.Equal(55f, curve.Next(65), 3); // 5 °C below: drop to curve(65) and latch at 65
        clock.Now += 1000;
        Assert.Equal(55f, curve.Next(61), 3); // hysteresis now measured from 65
        clock.Now += 1000;
        Assert.Equal(40f, curve.Next(60), 3);
        Assert.Equal(60, curve.LatchedTemperature);
    }

    [Fact]
    public void Increase_RelatchesHysteresis()
    {
        // Unwinder's example: last increase at 65 °C with 15 °C hysteresis -> next decrease allowed at 50 °C.
        var clock = new Clock();
        var curve = Linear(clock, hysteresis: 15);
        curve.Next(60);
        clock.Now += 1000;
        curve.Next(65); // increase, latched at 65

        clock.Now += 1000;
        Assert.Equal(55f, curve.Next(51), 3); // still held at curve(65)
        clock.Now += 1000;
        Assert.Equal(20f, curve.Next(50), 3);
    }

    [Fact]
    public void UpdatePeriod_LimitsChanges()
    {
        var clock = new Clock();
        var curve = Linear(clock, periodMs: 5000);
        curve.Next(50); // 20%

        clock.Now += 4999;
        Assert.Equal(20f, curve.Next(70)); // too soon
        clock.Now += 1;
        Assert.Equal(70f, curve.Next(70), 3);
    }

    [Fact]
    public void ZeroHysteresis_FollowsCurveBothWays()
    {
        var clock = new Clock();
        var curve = Linear(clock, hysteresis: 0);
        curve.Next(70);
        clock.Now += 1000;
        Assert.Equal(40f, curve.Next(60), 3);
    }

    [Fact]
    public void Engine_UsesProfileCurves_AndCriticalTemperature()
    {
        var ec = new FakeEmbeddedController();
        var temp = new FakeTemperature { Value = 50 };
        var config = ConfigLoaderTests.LoadHpConfig();
        var profile = new CurveProfile(CurveMode.Linear, 5, 1000, 70,
        [
            new("CPU", [new(40, 0), new(60, 40)]),
            new("GPU", [new(0, 25)]),
        ]);
        var engine = new FanControlEngine(config, ec, temp, new PassThroughFilter(), profile, () => 0);
        engine.Start(readOnly: false);

        engine.Tick();
        Assert.Equal(20, ec.Registers[45]); // CPU: interpolated 20% at 50 °C
        Assert.Equal(25, ec.Registers[44]); // GPU: flat 25%

        temp.Value = 71; // above the profile's critical temperature (config says 80)
        engine.Tick();
        Assert.Equal(100, ec.Registers[45]);
        Assert.True(engine.Fans[0].CriticalMode);
    }

    [Fact]
    public void Engine_RejectsProfileWithWrongFanCount()
    {
        var profile = new CurveProfile(CurveMode.Linear, 5, 1000, 80, [new("CPU", [new(0, 0)])]);

        Assert.Throws<ArgumentException>(() =>
            new FanControlEngine(ConfigLoaderTests.LoadHpConfig(), new FakeEmbeddedController(), new FakeTemperature(), profile));
    }
}

public class CurveProfileTests
{
    private static CurveProfile Valid() => new(CurveMode.Linear, 5, 5000, 80,
    [
        new("CPU", [new(40, 0), new(80, 100)]),
    ]);

    [Fact]
    public void Valid_Passes() => Assert.Null(Valid().Validate(1));

    [Fact]
    public void WrongFanCount_Fails() => Assert.NotNull(Valid().Validate(2));

    [Theory]
    [InlineData(-1, 5000, 80)]
    [InlineData(21, 5000, 80)]
    [InlineData(5, 999, 80)]
    [InlineData(5, 10001, 80)]
    [InlineData(5, 5000, 39)]
    public void OutOfRangeSettings_Fail(int hysteresis, int period, int critical) =>
        Assert.NotNull((Valid() with { Hysteresis = hysteresis, UpdatePeriodMs = period, CriticalTemperature = critical }).Validate(1));

    [Fact]
    public void DuplicateTemperature_Fails() =>
        Assert.Contains("share", (Valid() with { Fans = [new("CPU", [new(50, 0), new(50, 10)])] }).Validate(1));

    [Fact]
    public void EmptyCurve_Fails() =>
        Assert.NotNull((Valid() with { Fans = [new("CPU", [])] }).Validate(1));

    [Fact]
    public void BadSpeed_Fails() =>
        Assert.NotNull((Valid() with { Fans = [new("CPU", [new(50, 101)])] }).Validate(1));

    [Fact]
    public void FromNbfc_ConvertsHpConfig()
    {
        var profile = CurveProfile.FromNbfc(ConfigLoaderTests.LoadHpConfig());

        Assert.Equal(CurveMode.Step, profile.Mode);
        Assert.Equal(1000, profile.UpdatePeriodMs);
        Assert.Equal(80, profile.CriticalTemperature);
        Assert.Equal(CurveProfile.DefaultHysteresis, profile.Hysteresis); // 5 °C, not derived from the thresholds
        Assert.Equal(["CPU", "GPU"], profile.Fans.Select(f => f.Name));
        Assert.Equal([60, 64, 68, 72, 75, 100], profile.Fans[0].Points.Select(p => p.Temperature));
        Assert.Equal(40f, profile.Fans[0].Points[2].Speed);
        Assert.Null(profile.Validate(2));
    }
}
