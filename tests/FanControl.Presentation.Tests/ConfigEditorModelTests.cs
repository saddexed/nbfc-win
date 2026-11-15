using FanControl.Core;
using FanControl.Core.Configuration;

namespace FanControl.Presentation.Tests;

public class ConfigEditorModelTests
{
    private static ConfigBundle Existing() => new()
    {
        Id = "HP Test",
        Config = new FanControlConfigV2
        {
            NotebookModel = "HP Test",
            EcPollInterval = 1000,
            CriticalTemperature = 85,
            FanConfigurations =
            [
                new FanConfiguration { FanDisplayName = "CPU", ReadRegister = 47, WriteRegister = 45, MaxSpeedValue = 100, ResetRequired = true, FanSpeedResetValue = 255 },
                new FanConfiguration { FanDisplayName = "GPU", ReadRegister = 46, WriteRegister = 44, MaxSpeedValue = 100, ResetRequired = true, FanSpeedResetValue = 255 },
            ],
        },
        Sensors = new SensorRegisters(87, 183),
        Curves = new CurveProfile(CurveMode.Linear, 5, 1000, 85, [new("CPU", [new(50, 20)]), new("GPU", [new(50, 20)])]),
    };

    [Fact]
    public void Blank_HasOneDefaultFan_NeedsAModelName()
    {
        var model = ConfigEditorModel.Blank();
        Assert.Single(model.Fans);
        Assert.Equal("CPU", model.Fans[0].FanDisplayName);
        Assert.Equal(6, model.Fans[0].TemperatureThresholds.Count);
        Assert.False(model.IsDirty);
        Assert.Contains(model.Validate(), e => e.Contains("model name"));

        model.Config.NotebookModel = "My: Laptop";
        model.MarkChanged();
        Assert.Equal("My_ Laptop", model.Id); // follows the model until edited
        Assert.Empty(model.Validate());
    }

    [Fact]
    public void EditsAreOnACopy()
    {
        var bundle = Existing();
        var model = new ConfigEditorModel(bundle, isNew: false);
        model.Config.FanConfigurations[0].ReadRegister = 99;
        Assert.Equal(47, bundle.Config.FanConfigurations[0].ReadRegister);
    }

    [Fact]
    public void ExistingConfig_KeepsItsName()
    {
        var model = new ConfigEditorModel(Existing(), isNew: false);
        model.Config.NotebookModel = "Renamed model";
        Assert.Equal("HP Test", model.Id);
    }

    [Fact]
    public void ToBundle_CarriesRegistersAndCurves()
    {
        var model = new ConfigEditorModel(Existing(), isNew: false);
        model.GpuRegister = null;
        var bundle = model.ToBundle();
        Assert.Equal(new SensorRegisters(87, null), bundle.Sensors);
        Assert.NotNull(bundle.Curves);

        model.CpuRegister = null;
        Assert.Null(model.ToBundle().Sensors);
    }

    [Fact]
    public void AddingOrRemovingAFan_DropsTheCurves()
    {
        var model = new ConfigEditorModel(Existing(), isNew: false);
        model.FanIndex = 1;
        model.RemoveSelectedFan();
        Assert.Single(model.Fans);
        Assert.Equal(0, model.FanIndex);
        Assert.Null(model.Curves);
        Assert.True(model.IsDirty);
    }

    [Fact]
    public void Validate_ReportsBadValues()
    {
        var model = new ConfigEditorModel(Existing(), isNew: false);
        model.Config.FanConfigurations[1].FanDisplayName = "cpu";
        model.Config.FanConfigurations[0].WriteRegister = 300;
        model.Config.FanConfigurations[0].TemperatureThresholds = [new(60, 70, 50)];
        model.CpuRegister = 256;

        var errors = model.Validate();
        Assert.Contains(errors, e => e.Contains("Two fans"));
        Assert.Contains(errors, e => e.Contains("registers must be 0-255"));
        Assert.Contains(errors, e => e.Contains("down temperature"));
        Assert.Contains(errors, e => e.Contains("Sensor registers"));
    }
}
