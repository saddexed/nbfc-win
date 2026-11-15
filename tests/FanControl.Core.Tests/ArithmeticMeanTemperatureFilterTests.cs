namespace FanControl.Core.Tests;

public class ArithmeticMeanTemperatureFilterTests
{
    [Fact]
    public void AveragesOverSixSecondsOfSamples()
    {
        var filter = new ArithmeticMeanTemperatureFilter(pollInterval: 2000); // window = 3 samples

        Assert.Equal(30, filter.FilterTemperature(30));
        Assert.Equal(45, filter.FilterTemperature(60));
        Assert.Equal(50, filter.FilterTemperature(60));
        Assert.Equal(70, filter.FilterTemperature(90)); // 30 dropped
    }

    [Fact]
    public void WindowRoundsUp()
    {
        var filter = new ArithmeticMeanTemperatureFilter(pollInterval: 4000); // ceil(1.5) = 2 samples

        filter.FilterTemperature(10);
        filter.FilterTemperature(20);

        Assert.Equal(25, filter.FilterTemperature(30));
    }
}
