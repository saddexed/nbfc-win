using FanControl.Ipc;
using FanControl.Presentation;

namespace FanControl.Tray.Ui;

/// <summary>
/// Afterburner-style curve editor around <see cref="CurveEditorModel"/>. Toolbar: fan, its mode and critical
/// temperature. The graph takes the free height. Under it: the selected point, and hysteresis and update period (all
/// fans). Footer: copy, reset, save state, discard, "Save &amp; apply" (the service validates and stores the curves).
/// </summary>
internal sealed class CurvesView : PageView
{
    private static readonly string[] ModeNames = ["Linear", "Step"];

    private readonly Func<IpcRequest, Task<IpcResponse?>> _send;
    private readonly InfoBar _notice = new();
    private readonly SelectorBar _fans = new();
    private readonly FluentDropDown _mode = new();
    private readonly FluentNumberBox _critical = new()
    {
        Minimum = CurveEditorModel.MinCriticalTemperature, Maximum = CurveEditorModel.MaxCriticalTemperature,
    };
    private readonly CardStack _toolbar = new();
    private readonly CardPanel _graphCard = new();
    private readonly CurveGraphControl _graph = new() { Dock = DockStyle.Fill };
    private readonly FluentNumberBox _pointTemperature = new();
    private readonly FluentNumberBox _pointSpeed = new() { Minimum = 0, Maximum = 100 };
    private readonly IconButton _remove = new("\uE74D", "Remove point");
    private readonly FluentNumberBox _hysteresis = new() { Minimum = CurveEditorModel.MinHysteresis, Maximum = CurveEditorModel.MaxHysteresis };
    private readonly FluentNumberBox _period = new()
    {
        Minimum = CurveEditorModel.MinUpdatePeriodMs / 1000.0, Maximum = CurveEditorModel.MaxUpdatePeriodMs / 1000.0,
        SmallChange = 0.5, DecimalPlaces = 1,
    };
    private readonly CardStack _editCard = new();
    private readonly ControlRow _footer = new(inset: 0, lineHeight: 32);
    private readonly RowText _state = new("");
    private readonly FluentButton _copy = new("Copy to other fans");
    private readonly FluentButton _reset = new("Reset to default");
    private readonly FluentButton _discard = new("Discard");
    private readonly FluentButton _save = new("Save & apply", accent: true);
    private readonly ToolTip _tooltip = new();

    private CurveEditorModel? _model;
    private ConfigCurves? _discardTo;
    private ServiceStatus? _status;
    private string? _done; // "Saved" / "Reset to default" until the next edit
    private bool _updating;
    private bool _loading;

    public CurvesView(Func<IpcRequest, Task<IpcResponse?>> send)
    {
        _send = send;
        _mode.Width = LogicalToDeviceUnits(100);
        _mode.SetItems(ModeNames);
        _pointTemperature.Width = _pointSpeed.Width = _hysteresis.Width = _period.Width = LogicalToDeviceUnits(68);
        _graphCard.Padding = new Padding(LogicalToDeviceUnits(4));
        _graphCard.Controls.Add(_graph);
        _tooltip.SetToolTip(_graph, "Click to add · drag to move · right-click to remove");
        _tooltip.SetToolTip(_remove, "Remove point");

        var toolbar = new ControlRow();
        toolbar.AddLeft(_fans);
        toolbar.AddRight("Mode", _mode, 20, "Critical", _critical, RowText.Unit("°C"));
        _toolbar.AddRow(toolbar);

        var edit = new ControlRow();
        edit.AddLeft("Point", _pointTemperature, RowText.Unit("°C"), 12, _pointSpeed, RowText.Unit("%"), 4, _remove);
        edit.AddRight(new RowText("All fans", TextTone.Tertiary), 12, "Hysteresis", _hysteresis, RowText.Unit("°C"), 16,
            "Update every", _period, RowText.Unit("s"));
        _editCard.AddRow(edit);

        _footer.AddLeft(_copy, _reset);
        _footer.AddRight(_state, 12, _discard, _save);

        _notice.SetShown(false);
        AddRow(_notice);
        AddRow(_toolbar);
        AddFillRow(_graphCard, minimum: 200, preferred: 340);
        AddRow(_editCard);
        AddRow(_footer, gap: 12);
        SetEditorEnabled(false);

        _fans.SelectionChanged += (_, _) =>
        {
            if (_model is null || _updating)
                return;
            _model.FanIndex = _fans.SelectedIndex;
            UpdateLive();
        };
        _mode.SelectionCommitted += (_, _) => { if (_model is not null) _model.StepMode = _mode.SelectedItem == ModeNames[1]; };
        _critical.ValueChanged += (_, _) => { if (_model is not null && !_updating) _model.CriticalTemperature = (int)_critical.Value; };
        _hysteresis.ValueChanged += (_, _) => { if (_model is not null && !_updating) _model.Hysteresis = (int)_hysteresis.Value; };
        _period.ValueChanged += (_, _) => { if (_model is not null && !_updating) _model.UpdatePeriodMs = (int)Math.Round(_period.Value * 1000); };
        _pointTemperature.ValueChanged += (_, _) => MovePoint();
        _pointSpeed.ValueChanged += (_, _) => MovePoint();
        _remove.Click += (_, _) => _model?.RemovePoint(_model.SelectedIndex);
        _copy.Click += (_, _) => _model?.CopyToOtherFans();
        _discard.Click += (_, _) =>
        {
            _done = null;
            if (_discardTo is not null)
                _model?.Load(_discardTo);
        };
        _save.Click += async (_, _) => await SaveAsync();
        _reset.Click += async (_, _) => await ResetAsync();
    }

    /// <summary>Raised when the edited config changes (window title).</summary>
    public event EventHandler? ConfigChanged;

    public string? ConfigId => _model?.ConfigId;

    public override int LogicalWidth => 760;

    public override void OnDisplayed()
    {
        if (_model is null)
            _ = LoadAsync();
    }

    public override Size LogicalMinimum => new(560, 380);

    public bool IsDirty => _model?.IsDirty == true;

    /// <summary>For the preview.</summary>
    internal CurveEditorModel? Model => _model;

    /// <summary>Live marker; reloads if the config was switched elsewhere (unless there are unsaved edits).</summary>
    public void UpdateStatus(ServiceStatus? status)
    {
        _status = status;
        if (_model is not null && status?.ConfigId is { } id && !string.Equals(id, _model.ConfigId, StringComparison.OrdinalIgnoreCase))
        {
            if (_model.IsDirty)
                _notice.Show(InfoSeverity.Warning, "Config changed", $"Now using \"{id}\"; these edits are for \"{_model.ConfigId}\".");
            else if (Parent is not null)
                _ = LoadAsync();
            else
                Detach();
            return;
        }
        UpdateLive();
    }

    /// <summary>Asks about unsaved edits. True if the page may be left (saved, discarded, or nothing to save).</summary>
    public override async Task<bool> CanLeaveAsync()
    {
        if (_model is not { IsDirty: true })
            return true;
        var save = new TaskDialogButton("Save");
        var discard = new TaskDialogButton("Discard");
        var page = new TaskDialogPage
        {
            Caption = "nbfc-win",
            Heading = "Save changes?",
            Buttons = { save, discard, TaskDialogButton.Cancel },
            DefaultButton = save,
        };
        var result = TaskDialog.ShowDialog(this, page);
        if (result == save)
            return await SaveAsync();
        if (result == discard)
        {
            if (_discardTo is not null)
                _model.Load(_discardTo);
            return true;
        }
        return false;
    }

    private async Task LoadAsync()
    {
        if (_loading)
            return;
        _loading = true;
        try
        {
            if (_status is { ConfigId: null })
            {
                Detach();
                _notice.Show(InfoSeverity.Informational, "No config selected", "");
                return;
            }
            var response = await _send(new IpcRequest(Commands.GetCurves));
            if (response is not { Ok: true, Curves: { } curves })
            {
                Detach();
                _notice.Show(InfoSeverity.Warning, "Curves unavailable", response?.Error ?? "");
                return;
            }
            if (_notice.IsShown())
                _notice.Dismiss();
            Attach(curves);
        }
        finally
        {
            _loading = false;
        }
    }

    private void Attach(ConfigCurves curves)
    {
        Detach();
        _model = new CurveEditorModel(curves);
        _discardTo = curves;
        _done = null;
        _model.Changed += OnModelChanged;
        _graph.Model = _model;
        _updating = true;
        _fans.SetItems(_model.FanNames);
        _updating = false;
        _copy.SetShown(_model.FanNames.Count > 1);
        SetEditorEnabled(true);
        SyncFromModel();
        UpdateLive();
        ConfigChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Detach()
    {
        if (_model is not null)
            _model.Changed -= OnModelChanged;
        _model = null;
        _graph.Model = null;
        SetEditorEnabled(false);
        ConfigChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetEditorEnabled(bool enabled)
    {
        _toolbar.Enabled = _graphCard.Enabled = _editCard.Enabled = _copy.Enabled = enabled;
        if (!enabled)
            _save.Enabled = _discard.Enabled = _reset.Enabled = false;
        _footer.SetText(_state, "", TextTone.Primary);
    }

    private void OnModelChanged(object? sender, EventArgs e) => SyncFromModel();

    private void SyncFromModel()
    {
        if (_model is null)
            return;
        _updating = true;
        try
        {
            _fans.SelectedIndex = _model.FanIndex;
            _mode.SelectedItem = ModeNames[_model.StepMode ? 1 : 0];
            _critical.SetSilently(_model.CriticalTemperature);
            _hysteresis.SetSilently(_model.Hysteresis);
            _period.SetSilently(_model.UpdatePeriodMs / 1000.0);

            var point = _model.SelectedPoint;
            _pointTemperature.Enabled = _pointSpeed.Enabled = point is not null;
            _remove.Enabled = point is not null && _model.Points.Count > 1;
            if (point is not null)
            {
                var (min, max) = _model.TemperatureRange(_model.SelectedIndex);
                _pointTemperature.Minimum = min;
                _pointTemperature.Maximum = Math.Max(min, max);
                _pointTemperature.SetSilently(point.Temperature);
                _pointSpeed.SetSilently(point.Speed);
            }

            if (_model.IsDirty)
                _done = null;
            _footer.SetText(_state, _model.IsDirty ? "Unsaved changes" : _done ?? "", _model.IsDirty ? TextTone.Accent : TextTone.Success);
            _save.Enabled = _discard.Enabled = _model.IsDirty;
            _reset.Enabled = _model.CanReset;
        }
        finally
        {
            _updating = false;
        }
    }

    private void MovePoint()
    {
        if (_updating || _model is null || _model.SelectedIndex < 0)
            return;
        _model.MovePoint(_model.SelectedIndex, (float)_pointTemperature.Value, (float)_pointSpeed.Value);
    }

    private void UpdateLive()
    {
        var s = _status;
        int fan = _model?.FanIndex ?? -1;
        bool live = s is { Enabled: true } && fan >= 0 && fan < s.Fans.Length;
        // The fan's own sensor (GPU fans: the GPU while it reports); older services only send the CPU temperature.
        _graph.SetLive(live ? s!.Fans[fan].Temperature ?? s.Temperature : null, live ? s!.Fans[fan].CurrentSpeed : null);
    }

    private async Task<bool> SaveAsync()
    {
        if (_model is null)
            return true;
        _save.Enabled = false;
        var response = await _send(new IpcRequest(Commands.SaveCurves, Curves: _model.ToConfigCurves()));
        if (response is { Ok: true })
        {
            _done = "Saved";
            _model.MarkSaved();
            _discardTo = _model.ToConfigCurves() with { Customized = true };
            return true;
        }
        SyncFromModel();
        return false;
    }

    private async Task ResetAsync()
    {
        if (_model is null)
            return;
        var reset = new TaskDialogButton("Reset");
        var page = new TaskDialogPage
        {
            Caption = "nbfc-win",
            Heading = "Reset to default?",
            Text = $"Deletes the custom curves for \"{_model.ConfigId}\".",
            Buttons = { reset, TaskDialogButton.Cancel },
            DefaultButton = TaskDialogButton.Cancel,
        };
        if (TaskDialog.ShowDialog(this, page) != reset)
            return;
        var response = await _send(new IpcRequest(Commands.ResetCurves));
        if (response is { Ok: true, Curves: { } fresh })
        {
            _done = "Reset to default";
            _discardTo = fresh;
            _model.Load(fresh);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _tooltip.Dispose();
        base.Dispose(disposing);
    }
}
