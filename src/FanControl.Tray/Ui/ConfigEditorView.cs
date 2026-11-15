using System.Globalization;
using FanControl.Core.Configuration;
using FanControl.Ipc;
using FanControl.Presentation;

namespace FanControl.Tray.Ui;

/// <summary>
/// Every field of an NBFC config plus the EC temperature registers, around a <see cref="ConfigEditorModel"/>: general
/// settings, temperature registers, fans (selector, registers, speed range, read range, reset, thresholds, speed
/// overrides) and register writes. Controls write straight into the model. Footer: the first problem, Export (bundle
/// or NBFC XML), "Save &amp; use" (installs after a UAC prompt, then selects the config). Leaving with edits asks first.
/// </summary>
internal sealed class ConfigEditorView : PageView
{
    private static readonly string[] WriteModes = ["Set", "And", "Or"];
    private static readonly string[] Occasions = ["Each update", "On start"];
    private static readonly string[] Targets = ["Read", "Write", "Both"];

    private readonly ConfigEditorModel _model;
    private readonly Func<IpcRequest, Task<IpcResponse?>> _send;
    private readonly Action<string> _showError;
    private readonly Action _done;
    private readonly ControlRow _footer = new(inset: 12, lineHeight: 56);
    private readonly RowText _problem = new("", TextTone.Error);
    private readonly FluentButton _export = new("Export…");
    private readonly FluentButton _save = new("Save & use", accent: true);
    private readonly FluentTextBox _name = new(260);
    private readonly FluentTextBox _modelName = new(260);
    private readonly FluentTextBox _author = new(260);
    private readonly FluentNumberBox _poll = new() { Minimum = ConfigValidator.MinPollInterval, Maximum = ConfigValidator.MaxPollInterval, SmallChange = 100 };
    private readonly FluentNumberBox _critical = new() { Minimum = ConfigValidator.MinCriticalTemperature, Maximum = ConfigValidator.MaxCriticalTemperature };
    private readonly ToggleSwitch _words = new();
    private readonly FluentTextBox _cpuRegister = new(90, "LHM");
    private readonly FluentTextBox _gpuRegister = new(90, "LHM");

    private readonly SelectorBar _fans = new();
    private readonly FluentButton _addFan = new("Add fan", "\uE710");
    private readonly FluentButton _removeFan = new("Remove", "\uE74D");
    private readonly FluentTextBox _fanName = new(200);
    private readonly FluentNumberBox _read = new() { Maximum = 255 };
    private readonly FluentNumberBox _write = new() { Maximum = 255 };
    private readonly FluentNumberBox _min = new() { Maximum = 255 };
    private readonly FluentNumberBox _max = new() { Maximum = 255 };
    private readonly ToggleSwitch _independent = new();
    private readonly FluentNumberBox _minRead = new() { Maximum = 255 };
    private readonly FluentNumberBox _maxRead = new() { Maximum = 255 };
    private readonly ToggleSwitch _reset = new();
    private readonly FluentNumberBox _resetValue = new() { Maximum = 255 };
    private readonly CardStack _fanCard = new();
    private readonly GridRow<TemperatureThreshold> _thresholds;
    private readonly GridRow<FanSpeedPercentageOverride> _overrides;
    private readonly GridRow<RegisterWriteConfiguration> _writes;
    private bool _loading;

    /// <param name="done">Called after saving (the config is installed and selected).</param>
    public ConfigEditorView(ConfigEditorModel model, Func<IpcRequest, Task<IpcResponse?>> send, Action<string> showError, Action done)
    {
        _model = model;
        _send = send;
        _showError = showError;
        _done = done;
        _footer.AddLeft(_problem);
        _footer.AddRight(_export, _save);
        _model.Changed += (_, _) => ShowProblems();
        _export.Click += (_, _) => Export();
        _save.Click += async (_, _) => await SaveAsync();

        var general = new CardStack();
        general.AddRow(Line("Name", _name));
        general.AddRow(Line("Model", _modelName));
        general.AddRow(Line("Author", _author));
        general.AddRow(Line("Poll interval", _poll, RowText.Unit("ms")));
        general.AddRow(Line("Critical temperature", _critical, RowText.Unit("°C")));
        general.AddRow(Line("16-bit registers", _words));

        var sensors = new CardStack();
        sensors.AddRow(Line("CPU temperature register", _cpuRegister));
        sensors.AddRow(Line("GPU temperature register", _gpuRegister));

        var fanBar = new ControlRow(lineHeight: 48);
        fanBar.AddLeft(_fans);
        fanBar.AddRight(_addFan, _removeFan);
        _fanCard.AddRow(fanBar);
        _fanCard.AddRow(Line("Name", _fanName));
        _fanCard.AddRow(Line("Registers", "Read", _read, 16, "Write", _write));
        _fanCard.AddRow(Line("Speed values", "Min", _min, 16, "Max", _max));
        _fanCard.AddRow(Line("Separate read range", "Min", _minRead, 16, "Max", _maxRead, 20, _independent));
        _fanCard.AddRow(Line("Reset on stop", "Value", _resetValue, 20, _reset));

        _thresholds = new GridRow<TemperatureThreshold>("Thresholds",
        [
            new("Up (°C)", t => t.UpThreshold, (t, v) => GridRow<TemperatureThreshold>.Int(v, 0, 120, x => t.UpThreshold = x)),
            new("Down (°C)", t => t.DownThreshold, (t, v) => GridRow<TemperatureThreshold>.Int(v, 0, 120, x => t.DownThreshold = x)),
            new("Speed (%)", t => t.FanSpeed.ToString("0.#", CultureInfo.CurrentCulture),
                (t, v) => GridRow<TemperatureThreshold>.Float(v, 0, 100, x => t.FanSpeed = x)),
        ], NextThreshold);
        _overrides = new GridRow<FanSpeedPercentageOverride>("Speed overrides",
        [
            new("Speed (%)", o => o.FanSpeedPercentage.ToString("0.#", CultureInfo.CurrentCulture),
                (o, v) => GridRow<FanSpeedPercentageOverride>.Float(v, 0, 100, x => o.FanSpeedPercentage = x)),
            new("Value", o => o.FanSpeedValue, (o, v) => GridRow<FanSpeedPercentageOverride>.Int(v, 0, MaxValue, x => o.FanSpeedValue = x)),
            new("Applies to", o => TargetName(o.TargetOperation), (o, v) => Choice(Targets, v, i => o.TargetOperation = (OverrideTargetOperation)(i + 1)), Targets),
        ], () => new FanSpeedPercentageOverride { FanSpeedPercentage = 0, FanSpeedValue = 0 });
        _fanCard.AddRow(_thresholds);
        _fanCard.AddRow(_overrides);

        _writes = new GridRow<RegisterWriteConfiguration>("Register writes",
        [
            new("Register", w => w.Register, (w, v) => GridRow<RegisterWriteConfiguration>.Int(v, 0, 255, x => w.Register = x), Weight: 0.8f),
            new("Value", w => w.Value, (w, v) => GridRow<RegisterWriteConfiguration>.Int(v, 0, 255, x => w.Value = x), Weight: 0.7f),
            new("Mode", w => WriteModes[(int)w.WriteMode], (w, v) => Choice(WriteModes, v, i => w.WriteMode = (RegisterWriteMode)i), WriteModes, Weight: 0.8f),
            new("When", w => Occasions[(int)w.WriteOccasion], (w, v) => Choice(Occasions, v, i => w.WriteOccasion = (RegisterWriteOccasion)i), Occasions),
            new("Reset", w => w.ResetRequired, (w, v) => { w.ResetRequired = v is true; return true; }, Check: true, Weight: 0.6f),
            new("Reset value", w => w.ResetValue, (w, v) => GridRow<RegisterWriteConfiguration>.Int(v, 0, 255, x => w.ResetValue = x), Weight: 0.8f),
            new("Reset mode", w => WriteModes[(int)w.ResetWriteMode], (w, v) => Choice(WriteModes, v, i => w.ResetWriteMode = (RegisterWriteMode)i), WriteModes, Weight: 0.8f),
            new("Description", w => w.Description ?? "", (w, v) => { w.Description = Convert.ToString(v); return true; }, Weight: 1.6f),
        ], () => new RegisterWriteConfiguration());
        var writes = new CardStack();
        writes.AddRow(_writes);

        AddRow(new SectionHeader("General"));
        AddRow(general);
        AddRow(new SectionHeader("Temperature sensors"), gap: 16);
        AddRow(sensors);
        AddRow(new SectionHeader("Fans"), gap: 16);
        AddRow(_fanCard);
        AddRow(new SectionHeader("Advanced"), gap: 16);
        AddRow(writes);

        Wire();
        LoadAll();
        ShowProblems();
    }

    public override string Title => _model.IsNew ? "New config" : _model.Id;

    public override int LogicalWidth => 680;

    public override Size LogicalMinimum => new(560, 300);

    public override Control? Footer => _footer;

    public override Task<bool> CanLeaveAsync()
    {
        if (!_model.IsDirty)
            return Task.FromResult(true);
        var discard = new TaskDialogButton("Discard");
        var page = new TaskDialogPage
        {
            Caption = "nbfc-win",
            Heading = "Discard changes?",
            Buttons = { discard, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
        };
        return Task.FromResult(TaskDialog.ShowDialog(this, page) == discard);
    }

    private void ShowProblems()
    {
        var problems = _model.Validate();
        string text = problems.Count == 0 ? "" : Shorten(problems[0], 56) + (problems.Count > 1 ? $"  (+{problems.Count - 1})" : "");
        _footer.SetText(_problem, text, TextTone.Error);
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private async Task SaveAsync()
    {
        var problems = _model.Validate();
        if (problems.Count > 0)
        {
            _showError(string.Join(Environment.NewLine, problems));
            return;
        }
        var bundle = _model.ToBundle();
        _save.Enabled = false;
        try
        {
            string? error = await ConfigActions.InstallAsync(bundle);
            if (error is null)
            {
                _model.MarkSaved();
                await _send(new IpcRequest(Commands.SetConfig, ConfigId: bundle.Id));
                _done();
                return;
            }
            if (error.Length > 0)
                _showError(error);
        }
        finally
        {
            if (!IsDisposed)
                _save.Enabled = true;
        }
    }

    private void Export()
    {
        var bundle = _model.ToBundle();
        using var dialog = new SaveFileDialog
        {
            Filter = $"nbfc-win config (*{ConfigBundle.FileExtension})|*{ConfigBundle.FileExtension}|NBFC config (*.xml)|*.xml",
            FileName = bundle.Id + ConfigBundle.FileExtension,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            if (dialog.FilterIndex == 2)
                NbfcConfigLoader.Save(bundle.Config, dialog.FileName);
            else
                bundle.Write(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _showError(ex.Message);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_footer.IsDisposed && _footer.Parent is null)
            _footer.Dispose();
        base.Dispose(disposing);
    }

    private static ControlRow Line(string label, params object[] right)
    {
        var row = new ControlRow(lineHeight: 44);
        row.AddLeft(label);
        row.AddRight(right);
        return row;
    }

    private int MaxValue => _model.Config.ReadWriteWords ? ushort.MaxValue : byte.MaxValue;

    private FanConfiguration? Fan => _model.SelectedFan;

    private TemperatureThreshold NextThreshold()
    {
        var last = Fan?.TemperatureThresholds.OrderBy(t => t.UpThreshold).LastOrDefault();
        int up = Math.Min(120, (last?.UpThreshold ?? 55) + 5);
        return new TemperatureThreshold(up, Math.Max(0, up - 5), Math.Min(100, (last?.FanSpeed ?? 0) + 10));
    }

    private static string TargetName(OverrideTargetOperation op) => op switch
    {
        OverrideTargetOperation.Read => Targets[0],
        OverrideTargetOperation.Write => Targets[1],
        _ => Targets[2],
    };

    private static bool Choice(string[] choices, object? value, Action<int> set)
    {
        int index = Array.IndexOf(choices, Convert.ToString(value));
        if (index < 0)
            return false;
        set(index);
        return true;
    }

    private void Wire()
    {
        _name.ValueChanged += (_, _) => Edit(() => _model.Id = _name.Value);
        _modelName.ValueChanged += (_, _) => Edit(() =>
        {
            _model.Config.NotebookModel = _modelName.Value;
            if (_model.IsNew)
                _name.SetSilently(_model.Id); // the name follows the model until edited
        });
        _author.ValueChanged += (_, _) => Edit(() => _model.Config.Author = _author.Value);
        _poll.ValueChanged += (_, _) => Edit(() => _model.Config.EcPollInterval = (int)_poll.Value);
        _critical.ValueChanged += (_, _) => Edit(() => _model.Config.CriticalTemperature = (int)_critical.Value);
        _words.CheckedChanged += (_, _) => Edit(() =>
        {
            _model.Config.ReadWriteWords = _words.Checked;
            ApplyValueRange();
        });
        _cpuRegister.ValueChanged += (_, _) => Edit(() => _model.CpuRegister = ParseRegister(_cpuRegister.Value));
        _gpuRegister.ValueChanged += (_, _) => Edit(() => _model.GpuRegister = ParseRegister(_gpuRegister.Value));

        _fans.SelectionChanged += (_, _) =>
        {
            if (_loading)
                return;
            _model.FanIndex = _fans.SelectedIndex;
            LoadFan();
        };
        _addFan.Click += (_, _) => { _model.AddFan(); LoadFans(); };
        _removeFan.Click += (_, _) => { _model.RemoveSelectedFan(); LoadFans(); };
        _fanName.ValueChanged += (_, _) => EditFan(f =>
        {
            f.FanDisplayName = _fanName.Value;
            int index = _model.FanIndex;
            _loading = true;
            _fans.SetItems(_model.FanNames);
            _fans.SelectedIndex = index;
            _loading = false;
            _fanCard.PerformLayout();
        });
        _read.ValueChanged += (_, _) => EditFan(f => f.ReadRegister = (int)_read.Value);
        _write.ValueChanged += (_, _) => EditFan(f => f.WriteRegister = (int)_write.Value);
        _min.ValueChanged += (_, _) => EditFan(f => f.MinSpeedValue = (int)_min.Value);
        _max.ValueChanged += (_, _) => EditFan(f => f.MaxSpeedValue = (int)_max.Value);
        _independent.CheckedChanged += (_, _) => EditFan(f =>
        {
            f.IndependentReadMinMaxValues = _independent.Checked;
            _minRead.Enabled = _maxRead.Enabled = _independent.Checked;
        });
        _minRead.ValueChanged += (_, _) => EditFan(f => f.MinSpeedValueRead = (int)_minRead.Value);
        _maxRead.ValueChanged += (_, _) => EditFan(f => f.MaxSpeedValueRead = (int)_maxRead.Value);
        _reset.CheckedChanged += (_, _) => EditFan(f =>
        {
            f.ResetRequired = _reset.Checked;
            _resetValue.Enabled = _reset.Checked;
        });
        _resetValue.ValueChanged += (_, _) => EditFan(f => f.FanSpeedResetValue = (int)_resetValue.Value);
        _thresholds.Changed += (_, _) => _model.MarkChanged();
        _overrides.Changed += (_, _) => _model.MarkChanged();
        _writes.Changed += (_, _) => _model.MarkChanged();
    }

    /// <summary>Empty: none (LibreHardwareMonitor); not a register: -1, which validation reports.</summary>
    private static int? ParseRegister(string text) =>
        text.Trim().Length == 0 ? null : int.TryParse(text.Trim(), out int r) && r is >= 0 and <= 255 ? r : -1;

    private void Edit(Action apply)
    {
        if (_loading)
            return;
        apply();
        _model.MarkChanged();
    }

    private void EditFan(Action<FanConfiguration> apply)
    {
        if (_loading || Fan is not { } fan)
            return;
        apply(fan);
        _model.MarkChanged();
    }

    private void LoadAll()
    {
        _loading = true;
        var c = _model.Config;
        _name.SetSilently(_model.Id);
        _modelName.SetSilently(c.NotebookModel ?? "");
        _author.SetSilently(c.Author ?? "");
        _poll.SetSilently(c.EcPollInterval);
        _critical.SetSilently(c.CriticalTemperature);
        _words.SetSilently(c.ReadWriteWords);
        _cpuRegister.SetSilently(_model.CpuRegister?.ToString(CultureInfo.InvariantCulture) ?? "");
        _gpuRegister.SetSilently(_model.GpuRegister?.ToString(CultureInfo.InvariantCulture) ?? "");
        _writes.Bind(c.RegisterWriteConfigurations);
        _loading = false;
        ApplyValueRange();
        LoadFans();
    }

    private void LoadFans()
    {
        _loading = true;
        _fans.SetItems(_model.FanNames);
        _fans.SelectedIndex = _model.FanIndex;
        _removeFan.Enabled = _model.Fans.Count > 1;
        _addFan.Enabled = _model.Fans.Count < ConfigValidator.MaxFans;
        _loading = false;
        LoadFan();
    }

    private void LoadFan()
    {
        if (Fan is not { } f)
            return;
        _loading = true;
        _fanName.SetSilently(f.FanDisplayName ?? "");
        _read.SetSilently(f.ReadRegister);
        _write.SetSilently(f.WriteRegister);
        _min.SetSilently(f.MinSpeedValue);
        _max.SetSilently(f.MaxSpeedValue);
        _independent.SetSilently(f.IndependentReadMinMaxValues);
        _minRead.SetSilently(f.MinSpeedValueRead);
        _maxRead.SetSilently(f.MaxSpeedValueRead);
        _minRead.Enabled = _maxRead.Enabled = f.IndependentReadMinMaxValues;
        _reset.SetSilently(f.ResetRequired);
        _resetValue.SetSilently(f.FanSpeedResetValue);
        _resetValue.Enabled = f.ResetRequired;
        _thresholds.Bind(f.TemperatureThresholds);
        _overrides.Bind(f.FanSpeedPercentageOverrides);
        _loading = false;
        _fanCard.PerformLayout();
    }

    /// <summary>Speed and reset values are bytes, or words with 16-bit registers.</summary>
    private void ApplyValueRange()
    {
        int max = MaxValue;
        foreach (var box in new[] { _min, _max, _minRead, _maxRead, _resetValue })
            box.Maximum = max;
        _read.Maximum = _write.Maximum = _model.Config.ReadWriteWords ? 254 : 255;
        LoadFan();
    }
}
