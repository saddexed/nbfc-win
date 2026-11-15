using FanControl.Core.Configuration;

namespace FanControl.Core.Tests;

public class FanTests
{
    private static FanConfiguration Config(int min = 0, int max = 100) => new()
    {
        ReadRegister = 47,
        WriteRegister = 45,
        MinSpeedValue = min,
        MaxSpeedValue = max,
        ResetRequired = true,
        FanSpeedResetValue = 255,
        TemperatureThresholds = [new(0, 0, 0), new(60, 50, 50), new(70, 60, 100)],
    };

    private static FakeEmbeddedController Ec() => new() { RequireLock = false };

    [Theory]
    [InlineData(0, 100, 0f, 0)]
    [InlineData(0, 100, 60.0000038f, 60)]
    [InlineData(0, 255, 50f, 128)] // 127.5 rounds to even -> 128
    [InlineData(255, 0, 100f, 0)] // inverted range
    [InlineData(255, 0, 25f, 191)]
    public void PercentageToFanSpeed_MapsLinearly(int min, int max, float percent, int expected)
    {
        var fan = new Fan(Ec(), Config(min, max), 80, false);

        Assert.Equal(expected, fan.PercentageToFanSpeed(percent));
    }

    [Fact]
    public void Overrides_ApplyPerTargetOperation()
    {
        var cfg = Config();
        cfg.FanSpeedPercentageOverrides =
        [
            new() { FanSpeedPercentage = 0, FanSpeedValue = 200, TargetOperation = OverrideTargetOperation.Write },
            new() { FanSpeedPercentage = 100, FanSpeedValue = 150, TargetOperation = OverrideTargetOperation.Read },
        ];
        var fan = new Fan(Ec(), cfg, 80, false);

        Assert.Equal(200, fan.PercentageToFanSpeed(0));
        Assert.Equal(100, fan.PercentageToFanSpeed(100)); // read-only override not used for writes
        Assert.Equal(100f, fan.FanSpeedToPercentage(150));
        Assert.NotEqual(0f, fan.FanSpeedToPercentage(200)); // write-only override not used for reads
    }

    [Fact]
    public void FixedSpeed_WritesRawValue()
    {
        var ec = Ec();
        var fan = new Fan(ec, Config(), 80, false);

        fan.SetTargetSpeed(42, temperature: 40, readOnly: false);

        Assert.False(fan.AutoControlEnabled);
        Assert.Equal(42, fan.TargetSpeed);
        Assert.Equal([42], ec.WritesTo(45));
    }

    [Fact]
    public void AutoSpeed_FollowsThresholds()
    {
        var ec = Ec();
        var fan = new Fan(ec, Config(), 80, false);

        fan.SetTargetSpeed(Fan.AutoFanSpeed, 65, false);

        Assert.True(fan.AutoControlEnabled);
        Assert.Equal(50, fan.TargetSpeed);
    }

    [Fact]
    public void ReadOnly_NeverWrites()
    {
        var ec = Ec();
        var fan = new Fan(ec, Config(), 80, false);

        fan.SetTargetSpeed(50, 40, readOnly: true);

        Assert.Empty(ec.Writes);
        Assert.Equal(50, fan.TargetSpeed);
    }

    [Fact]
    public void CriticalMode_EntersAboveCritical_AndExitsBelowIt()
    {
        var ec = Ec();
        var fan = new Fan(ec, Config(), criticalTemperature: 80, readWriteWords: false);

        fan.SetTargetSpeed(10, 80, false);
        Assert.False(fan.CriticalModeEnabled); // must be strictly above

        fan.SetTargetSpeed(10, 81, false);
        Assert.True(fan.CriticalModeEnabled);
        Assert.Equal(100, fan.TargetSpeed);

        fan.SetTargetSpeed(10, 80, false);
        Assert.True(fan.CriticalModeEnabled); // at exactly 80 it stays (no flapping on the boundary)

        fan.SetTargetSpeed(10, 79, false);
        Assert.False(fan.CriticalModeEnabled);
        Assert.Equal([10, 100, 100, 10], ec.WritesTo(45));
    }

    [Fact]
    public void Reset_WritesResetValueOnlyWhenRequired()
    {
        var ec = Ec();
        new Fan(ec, Config(), 80, false).Reset();
        Assert.Equal([255], ec.WritesTo(45));

        var cfg = Config();
        cfg.ResetRequired = false;
        var ec2 = Ec();
        new Fan(ec2, cfg, 80, false).Reset();
        Assert.Empty(ec2.Writes);
    }

    [Fact]
    public void GetCurrentSpeed_UsesIndependentReadRange()
    {
        var ec = Ec();
        var cfg = Config();
        cfg.IndependentReadMinMaxValues = true;
        cfg.MinSpeedValueRead = 0;
        cfg.MaxSpeedValueRead = 200;
        ec.Registers[47] = 50;

        Assert.Equal(25f, new Fan(ec, cfg, 80, false).GetCurrentSpeed());
    }

    [Fact]
    public void Words_AreUsedWhenConfigured()
    {
        var ec = Ec();
        var fan = new Fan(ec, Config(0, 1000), 80, readWriteWords: true);
        ec.Registers[47] = 0xF4; // 500 little-endian
        ec.Registers[48] = 0x01;

        fan.SetTargetSpeed(75, 40, false);

        Assert.Equal([750], ec.WritesTo(45));
        Assert.Equal(50f, fan.GetCurrentSpeed());
    }

    [Fact]
    public void NoThresholds_UsesNbfcDefaults()
    {
        var cfg = Config();
        cfg.TemperatureThresholds.Clear();
        var fan = new Fan(Ec(), cfg, 80, false);

        fan.SetTargetSpeed(Fan.AutoFanSpeed, 61, false);

        Assert.Equal(10, fan.TargetSpeed);
    }
}
