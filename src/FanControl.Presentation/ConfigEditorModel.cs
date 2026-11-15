using FanControl.Core;
using FanControl.Core.Configuration;

namespace FanControl.Presentation;

/// <summary>
/// State of the config editor, independent of any UI: a working copy of a <see cref="ConfigBundle"/> (the view edits
/// <see cref="Config"/> directly and calls <see cref="MarkChanged"/>), the selected fan, fan add/remove, the temperature
/// registers, the config name (follows the model name for a new config until edited), validation and dirty tracking.
/// </summary>
public sealed class ConfigEditorModel
{
    private string _id;
    private bool _idEdited;
    private int _fanIndex;

    /// <param name="bundle">Copied; the original isn't changed.</param>
    /// <param name="isNew">A config that doesn't exist yet (blank or imported): its name may change.</param>
    public ConfigEditorModel(ConfigBundle bundle, bool isNew)
    {
        var copy = ConfigBundle.Parse(bundle.ToJson());
        Config = copy.Config;
        Curves = copy.Curves;
        CpuRegister = copy.Sensors?.CpuRegister;
        GpuRegister = copy.Sensors?.GpuRegister;
        IsNew = isNew;
        _id = copy.Id;
        _idEdited = !isNew || copy.Id.Length > 0;
    }

    /// <summary>A blank config: one fan with NBFC's default thresholds.</summary>
    public static ConfigEditorModel Blank()
    {
        var model = new ConfigEditorModel(new ConfigBundle { Config = new FanControlConfigV2 { EcPollInterval = 1000, CriticalTemperature = 90 } }, isNew: true);
        model.AddFan();
        model.IsDirty = false;
        return model;
    }

    public event EventHandler? Changed;

    public FanControlConfigV2 Config { get; }
    public CurveProfile? Curves { get; private set; }
    public bool IsNew { get; }
    public bool IsDirty { get; private set; }

    public int? CpuRegister { get; set; }
    public int? GpuRegister { get; set; }

    /// <summary>The config's name (file name). Changing it on an existing config saves a copy under the new name.</summary>
    public string Id
    {
        get => _idEdited ? _id : ConfigBundle.IdFor(Config.NotebookModel ?? "");
        set
        {
            _id = value.Trim();
            _idEdited = true;
            MarkChanged();
        }
    }

    public IReadOnlyList<FanConfiguration> Fans => Config.FanConfigurations;

    public int FanIndex
    {
        get => Fans.Count == 0 ? -1 : Math.Clamp(_fanIndex, 0, Fans.Count - 1);
        set
        {
            _fanIndex = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public FanConfiguration? SelectedFan => FanIndex >= 0 ? Fans[FanIndex] : null;

    public IReadOnlyList<string> FanNames =>
        Fans.Select((f, i) => string.IsNullOrWhiteSpace(f.FanDisplayName) ? $"Fan {i + 1}" : f.FanDisplayName.Trim()).ToArray();

    public void AddFan()
    {
        Config.FanConfigurations.Add(new FanConfiguration
        {
            FanDisplayName = Fans.Count switch { 0 => "CPU", 1 => "GPU", _ => $"Fan {Fans.Count + 1}" },
            MinSpeedValue = 0,
            MaxSpeedValue = 100,
            ResetRequired = true,
            FanSpeedResetValue = 255,
            TemperatureThresholds = FanConfiguration.DefaultTemperatureThresholds
                .Select(t => new TemperatureThreshold(t.UpThreshold, t.DownThreshold, t.FanSpeed)).ToList(),
        });
        _fanIndex = Fans.Count - 1;
        CurvesNoLongerFit();
        MarkChanged();
    }

    public void RemoveSelectedFan()
    {
        if (FanIndex < 0)
            return;
        Config.FanConfigurations.RemoveAt(FanIndex);
        _fanIndex = Math.Max(0, _fanIndex - 1);
        CurvesNoLongerFit();
        MarkChanged();
    }

    /// <summary>Saved curves are per fan; after adding or removing a fan they are dropped (the curve editor starts again from the thresholds).</summary>
    private void CurvesNoLongerFit()
    {
        if (Curves is not null && Curves.Fans.Count != Fans.Count)
            Curves = null;
    }

    public void MarkChanged()
    {
        IsDirty = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Every problem (empty: can be saved).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!ConfigBundle.IsValidId(Id))
            errors.Add(Id.Length == 0 ? "The config needs a name." : $"\"{Id}\" can't be used as a config name.");
        errors.AddRange(ConfigValidator.Validate(Config, Sensors));
        return errors;
    }

    private SensorRegisters? Sensors => CpuRegister is null && GpuRegister is null ? null : new SensorRegisters(CpuRegister, GpuRegister);

    public ConfigBundle ToBundle() =>
        ConfigBundle.Parse(new ConfigBundle { Id = Id, Config = Config, Sensors = Sensors, Curves = Curves }.ToJson());

    /// <summary>After saving: the current state is the clean state.</summary>
    public void MarkSaved()
    {
        IsDirty = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
