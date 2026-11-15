using FanControl.Core.Configuration;

namespace FanControl.Core.Tests;

public class ConfigBundleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "BundleTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static ConfigBundle Hp() => new()
    {
        Id = "HP Pavilion Gaming 15-ec2xxx",
        Config = ConfigLoaderTests.LoadHpConfig(),
        Sensors = new SensorRegisters(87, 183),
        Curves = new CurveProfile(CurveMode.Step, 5, 1000, 80,
            [new("CPU", [new(50, 20)], 82, CurveMode.Linear), new("GPU", [new(50, 30)])]),
    };

    [Fact]
    public void RoundTripsThroughJson()
    {
        var json = Hp().ToJson();
        var back = ConfigBundle.Parse(json);

        Assert.Equal("HP Pavilion Gaming 15-ec2xxx", back.Id);
        Assert.Equal(new SensorRegisters(87, 183), back.Sensors);
        Assert.Equal(2, back.Config.FanConfigurations.Count);
        Assert.Equal(45, back.Config.FanConfigurations[0].WriteRegister);
        Assert.Equal(Hp().Config.FanConfigurations[0].TemperatureThresholds.Count, back.Config.FanConfigurations[0].TemperatureThresholds.Count);
        Assert.Equal(CurveMode.Linear, back.Curves!.ModeFor(0));
        Assert.Equal(82, back.Curves.CriticalTemperatureFor(0));
        Assert.Contains("\"step\"", json); // enums as names
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("""{"format":2,"id":"x"}""")]
    public void Parse_RejectsWhatItCannotRead(string json) => Assert.Throws<InvalidDataException>(() => ConfigBundle.Parse(json));

    [Fact]
    public void Install_WritesConfigSensorsAndCurves()
    {
        ConfigInstaller.Install(Hp(), _dir);

        var config = NbfcConfigLoader.Load(Path.Combine(_dir, "Configs", "HP Pavilion Gaming 15-ec2xxx.xml"));
        Assert.Equal(2, config.FanConfigurations.Count);
        Assert.Contains("183", File.ReadAllText(Path.Combine(_dir, "Sensors", "HP Pavilion Gaming 15-ec2xxx.json")));
        Assert.True(File.Exists(Path.Combine(_dir, "Curves", "HP Pavilion Gaming 15-ec2xxx.json")));
    }

    [Fact]
    public void Install_WithoutRegisters_WritesAnEmptySensorFile_KeepsExistingCurves()
    {
        ConfigInstaller.Install(Hp(), _dir);
        var edited = Hp();
        edited.Sensors = null;
        edited.Curves = null;

        ConfigInstaller.Install(edited, _dir);

        Assert.DoesNotContain("87", File.ReadAllText(Path.Combine(_dir, "Sensors", edited.Id + ".json")));
        Assert.True(File.Exists(Path.Combine(_dir, "Curves", edited.Id + ".json")));
    }

    [Fact]
    public void Install_RejectsInvalid_WithoutWriting()
    {
        var bad = Hp();
        bad.Config.FanConfigurations[0].WriteRegister = 400;
        var badName = Hp();
        badName.Id = "a/b";

        Assert.Throws<ArgumentException>(() => ConfigInstaller.Install(bad, _dir));
        Assert.Throws<ArgumentException>(() => ConfigInstaller.Install(badName, _dir));
        Assert.False(Directory.Exists(_dir));
    }

    [Fact]
    public void FromNbfcXml_UsesTheFileName()
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "Some Laptop.xml");
        NbfcConfigLoader.Save(ConfigLoaderTests.LoadHpConfig(), path);

        var bundle = ConfigBundle.FromNbfcXml(path);

        Assert.Equal("Some Laptop", bundle.Id);
        Assert.Null(bundle.Sensors);
        Assert.Equal(2, bundle.Config.FanConfigurations.Count);
    }

    [Fact]
    public void Validator_AcceptsTheShippedHpConfig() => Assert.Empty(ConfigValidator.Validate(ConfigLoaderTests.LoadHpConfig()));
}
