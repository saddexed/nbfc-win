namespace FanControl.Hardware.Tests;

public class LhmSensorSelectionTests
{
    [Fact]
    public void PrefersTctlTdieOnRyzen()
    {
        string[] names = ["Core #1", "CCD1 (Tdie)", "Core (Tctl/Tdie)"];

        Assert.Equal(2, LhmCpuTemperatureSource.ChooseSensor(names));
    }

    [Fact]
    public void PrefersPackageOnIntel()
    {
        string[] names = ["CPU Core #1", "CPU Core #2", "Core Max", "CPU Package"];

        Assert.Equal(3, LhmCpuTemperatureSource.ChooseSensor(names));
    }

    [Fact]
    public void MatchIsCaseInsensitive()
    {
        Assert.Equal(1, LhmCpuTemperatureSource.ChooseSensor(["x", "core max"]));
    }

    [Fact]
    public void FallsBackToFirstSensor()
    {
        Assert.Equal(0, LhmCpuTemperatureSource.ChooseSensor(["Something", "Else"]));
    }

    [Fact]
    public void NoSensors_ReturnsMinusOne()
    {
        Assert.Equal(-1, LhmCpuTemperatureSource.ChooseSensor([]));
    }
}
