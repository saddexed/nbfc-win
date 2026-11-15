namespace FanControl.Core.Tests;

public class EcTemperatureSourceTests
{
    private sealed class Counting(float value) : ITemperatureSource
    {
        public int Reads;
        public string DisplayName => "LHM";
        public float GetTemperature() { Reads++; return value; }
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, 1f)]
    [InlineData(87, 87f)]
    [InlineData(127, 127f)]
    [InlineData(128, null)]
    [InlineData(255, null)]
    public void Plausible(byte value, float? expected) => Assert.Equal(expected, SensorRegisters.Plausible(value));

    [Fact]
    public void ReadsTheRegister_ThrowsWhenImplausible()
    {
        var ec = new FakeEmbeddedController();
        ec.Registers[87] = 64;
        var source = new EcTemperatureSource(ec, 87);
        Assert.Equal(64, source.GetTemperature());
        Assert.Equal("EC register 87", source.DisplayName);

        ec.Registers[87] = 255;
        Assert.Throws<InvalidDataException>(() => source.GetTemperature());
    }

    [Fact]
    public void Fallback_OnlyWhenTheEcFails_AndBackAgain()
    {
        var ec = new FakeEmbeddedController();
        ec.Registers[87] = 64;
        var lhm = new Counting(66);
        int created = 0;
        var source = new FallbackTemperatureSource(new EcTemperatureSource(ec, 87), () => { created++; return lhm; });

        Assert.Equal(64, source.GetTemperature());
        Assert.Equal(0, created); // LHM not even opened while the EC works
        Assert.Equal("EC register 87", source.DisplayName);

        ec.Registers[87] = 0;
        Assert.Equal(66, source.GetTemperature());
        Assert.Equal("LHM", source.DisplayName);

        ec.Registers[87] = 70;
        Assert.Equal(70, source.GetTemperature());
        Assert.Equal("EC register 87", source.DisplayName);
        Assert.Equal(1, created);
    }

    [Fact]
    public void BothFailing_Throws() // the engine's fail-safe takes over
    {
        var ec = new FakeEmbeddedController(); // register 87 reads 0: no reading
        var throwing = new FallbackTemperatureSource(new EcTemperatureSource(ec, 87), () => throw new InvalidOperationException("no sensor"));
        Assert.Throws<InvalidOperationException>(() => throwing.GetTemperature());
    }
}
