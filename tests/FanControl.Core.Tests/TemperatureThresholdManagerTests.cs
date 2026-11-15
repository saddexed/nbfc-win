using FanControl.Core.Configuration;

namespace FanControl.Core.Tests;

public class TemperatureThresholdManagerTests
{
    // HP Pavilion CPU curve: (up, down, speed)
    private static TemperatureThresholdManager HpCpu() => new(
    [
        new(60, 0, 0), new(64, 56, 20), new(68, 58, 40),
        new(72, 62, 60), new(75, 66, 80), new(100, 70, 100),
    ]);

    [Fact]
    public void StartsAtLowestThreshold()
    {
        Assert.Equal(0, HpCpu().AutoSelectThreshold(30).FanSpeed);
    }

    [Fact]
    public void MovesUpOneStepPerCall()
    {
        var m = HpCpu();

        Assert.Equal(20, m.AutoSelectThreshold(90).FanSpeed);
        Assert.Equal(40, m.AutoSelectThreshold(90).FanSpeed);
        Assert.Equal(60, m.AutoSelectThreshold(90).FanSpeed);
        Assert.Equal(80, m.AutoSelectThreshold(90).FanSpeed);
        Assert.Equal(80, m.AutoSelectThreshold(90).FanSpeed); // next UpThreshold is 100
        Assert.Equal(100, m.AutoSelectThreshold(100).FanSpeed);
    }

    [Fact]
    public void StepsUpOnlyWhenNextUpThresholdReached()
    {
        var m = HpCpu();

        Assert.Equal(0, m.AutoSelectThreshold(63).FanSpeed);
        Assert.Equal(20, m.AutoSelectThreshold(64).FanSpeed);
        Assert.Equal(20, m.AutoSelectThreshold(67).FanSpeed);
    }

    [Fact]
    public void HysteresisHoldsUntilCurrentDownThreshold()
    {
        var m = HpCpu();
        m.AutoSelectThreshold(70); // 20
        m.AutoSelectThreshold(70); // 40 (down threshold 58)

        Assert.Equal(40, m.AutoSelectThreshold(59).FanSpeed);
        Assert.Equal(20, m.AutoSelectThreshold(58).FanSpeed);
        Assert.Equal(20, m.AutoSelectThreshold(57).FanSpeed); // 20% step's down threshold is 56
        Assert.Equal(0, m.AutoSelectThreshold(56).FanSpeed);
    }

    [Fact]
    public void SortsUnorderedThresholdsByUpThreshold()
    {
        var m = new TemperatureThresholdManager([new(70, 60, 100), new(0, 0, 0), new(50, 40, 50)]);

        Assert.Equal(50, m.AutoSelectThreshold(55).FanSpeed); // 0 -> 50 (next up threshold 50)
        Assert.Equal(50, m.AutoSelectThreshold(69).FanSpeed);
        Assert.Equal(100, m.AutoSelectThreshold(70).FanSpeed);
    }

    [Fact]
    public void DuplicateUpThresholds_LastInFileComesFirst()
    {
        // NBFC's sorted insert puts a later duplicate before earlier ones.
        var m = new TemperatureThresholdManager([new(0, 0, 0), new(50, 40, 30), new(50, 40, 70)]);

        Assert.Equal(70, m.AutoSelectThreshold(55).FanSpeed);
        Assert.Equal(30, m.AutoSelectThreshold(55).FanSpeed);
    }
}
