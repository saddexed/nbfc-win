using System.Text;
using FanControl.Core.Configuration;

namespace FanControl.Core.Tests;

public class ConfigLoaderTests
{
    private const string NbfcConfigsDir = @"C:\Program Files (x86)\NoteBook FanControl\Configs";

    internal static FanControlConfigV2 LoadHpConfig() =>
        NbfcConfigLoader.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "HP Pavilion Gaming 15-ec2xxx.xml"));

    internal static FanControlConfigV2 LoadXml(string xml) =>
        NbfcConfigLoader.Load(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

    [Fact]
    public void Load_HpPavilionConfig_ReadsAllFields()
    {
        var cfg = LoadHpConfig();

        Assert.Equal("HP Pavilion Gaming 15 - ec2xxx", cfg.NotebookModel);
        Assert.Equal("saddex", cfg.Author);
        Assert.Equal(1000, cfg.EcPollInterval);
        Assert.False(cfg.ReadWriteWords);
        Assert.Equal(80, cfg.CriticalTemperature);
        Assert.Empty(cfg.RegisterWriteConfigurations);
        Assert.Equal(2, cfg.FanConfigurations.Count);

        var cpu = cfg.FanConfigurations[0];
        Assert.Equal("CPU", cpu.FanDisplayName);
        Assert.Equal(47, cpu.ReadRegister);
        Assert.Equal(45, cpu.WriteRegister);
        Assert.Equal(0, cpu.MinSpeedValue);
        Assert.Equal(100, cpu.MaxSpeedValue);
        Assert.True(cpu.ResetRequired);
        Assert.Equal(255, cpu.FanSpeedResetValue);
        Assert.Equal(6, cpu.TemperatureThresholds.Count);
        Assert.Equal(60.0000038f, cpu.TemperatureThresholds[3].FanSpeed);
        Assert.Empty(cpu.FanSpeedPercentageOverrides);

        var gpu = cfg.FanConfigurations[1];
        Assert.Equal("GPU", gpu.FanDisplayName);
        Assert.Equal(46, gpu.ReadRegister);
        Assert.Equal(44, gpu.WriteRegister);
        Assert.Equal(5, gpu.TemperatureThresholds.Count);
    }

    [Fact]
    public void Load_RegisterWritesAndOverrides()
    {
        var cfg = LoadXml("""
            <?xml version="1.0"?>
            <FanControlConfigV2 xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
              <NotebookModel>Test</NotebookModel>
              <ReadWriteWords>true</ReadWriteWords>
              <FanConfigurations>
                <FanConfiguration>
                  <ReadRegister>1</ReadRegister>
                  <WriteRegister>2</WriteRegister>
                  <FanSpeedPercentageOverrides>
                    <FanSpeedPercentageOverride>
                      <FanSpeedPercentage>0</FanSpeedPercentage>
                      <FanSpeedValue>255</FanSpeedValue>
                      <TargetOperation>Write</TargetOperation>
                    </FanSpeedPercentageOverride>
                    <FanSpeedPercentageOverride>
                      <FanSpeedPercentage>100</FanSpeedPercentage>
                      <FanSpeedValue>0</FanSpeedValue>
                    </FanSpeedPercentageOverride>
                  </FanSpeedPercentageOverrides>
                </FanConfiguration>
              </FanConfigurations>
              <RegisterWriteConfigurations>
                <RegisterWriteConfiguration>
                  <WriteMode>Or</WriteMode>
                  <WriteOccasion>OnInitialization</WriteOccasion>
                  <Register>147</Register>
                  <Value>20</Value>
                  <ResetRequired>true</ResetRequired>
                  <ResetValue>4</ResetValue>
                  <ResetWriteMode>And</ResetWriteMode>
                  <Description>Manual mode</Description>
                </RegisterWriteConfiguration>
              </RegisterWriteConfigurations>
            </FanControlConfigV2>
            """);

        Assert.True(cfg.ReadWriteWords);
        Assert.Equal(3000, cfg.EcPollInterval); // default when omitted
        Assert.Equal(75, cfg.CriticalTemperature); // default when omitted

        var overrides = cfg.FanConfigurations[0].FanSpeedPercentageOverrides;
        Assert.Equal(OverrideTargetOperation.Write, overrides[0].TargetOperation);
        Assert.Equal(OverrideTargetOperation.ReadWrite, overrides[1].TargetOperation); // default

        var rwc = Assert.Single(cfg.RegisterWriteConfigurations);
        Assert.Equal(RegisterWriteMode.Or, rwc.WriteMode);
        Assert.Equal(RegisterWriteOccasion.OnInitialization, rwc.WriteOccasion);
        Assert.Equal(147, rwc.Register);
        Assert.Equal(20, rwc.Value);
        Assert.True(rwc.ResetRequired);
        Assert.Equal(4, rwc.ResetValue);
        Assert.Equal(RegisterWriteMode.And, rwc.ResetWriteMode);
    }

    [Fact]
    public void Load_InvalidXml_ThrowsInvalidData()
    {
        Assert.Throws<InvalidDataException>(() => LoadXml("<NotAConfig/>"));
    }

    [Fact]
    public void Load_AllBundledConfigs()
    {
        // The configs shipped with the service (src\FanControl.Service\Configs), linked into the test output.
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "BundledConfigs"), "*.xml");
        Assert.True(files.Length >= 250, $"Only {files.Length} bundled configs found.");
        foreach (var file in files)
        {
            var cfg = NbfcConfigLoader.Load(file);
            Assert.True(cfg.FanConfigurations.Count > 0, $"{Path.GetFileName(file)} has no fans");
        }
    }

    [Fact]
    public void Load_AllInstalledNbfcConfigs()
    {
        // Validates against the real config collection when NBFC is installed on this machine.
        if (!Directory.Exists(NbfcConfigsDir))
            return;

        var files = Directory.GetFiles(NbfcConfigsDir, "*.xml");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var cfg = NbfcConfigLoader.Load(file);
            Assert.True(cfg.FanConfigurations.Count > 0, $"{Path.GetFileName(file)} has no fans");
        }
    }
}
