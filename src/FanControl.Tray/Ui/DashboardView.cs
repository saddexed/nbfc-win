using FanControl.Ipc;
using FanControl.Presentation;

namespace FanControl.Tray.Ui;

/// <summary>Header (temperatures, state, config), problems, the control toggles and one row per fan.</summary>
internal sealed class DashboardView : PageView
{
    private readonly Func<IpcRequest, Task<IpcResponse?>> _send;
    private readonly Func<Task<string[]>> _listConfigs;

    private readonly DashboardHeader _header = new();
    private readonly InfoBar _message = new();
    private readonly ToggleSwitch _enabled = new();
    private readonly ToggleSwitch _readOnly = new();
    private readonly CardStack _control = new();
    private readonly CardStack _fans = new();
    private readonly SettingRow _noFans = new("No fans");
    private readonly List<FanRow> _fanRows = [];
    private bool _updating;
    private bool _configsLoaded;
    private string? _currentConfig;

    public DashboardView(Func<IpcRequest, Task<IpcResponse?>> send, Func<Task<string[]>> listConfigs)
    {
        _send = send;
        _listConfigs = listConfigs;

        _control.AddRow(new SettingRow("Fan control", _enabled));
        _control.AddRow(new SettingRow("Read-only", _readOnly));
        _fans.AddRow(_noFans);
        _message.SetShown(false);

        AddRow(_header);
        AddRow(_message);
        AddRow(_control);
        AddRow(_fans);

        _enabled.CheckedChanged += async (_, _) =>
        {
            if (!_updating)
                await _send(new IpcRequest(_enabled.Checked ? Commands.Start : Commands.Stop));
        };
        _readOnly.CheckedChanged += async (_, _) =>
        {
            if (!_updating)
                await _send(new IpcRequest(Commands.SetReadOnly, Value: _readOnly.Checked));
        };
        _header.Config.SelectionCommitted += async (_, _) =>
        {
            if (_header.Config.SelectedItem is { } id && !string.Equals(id, _currentConfig, StringComparison.OrdinalIgnoreCase))
                await _send(new IpcRequest(Commands.SetConfig, ConfigId: id));
        };
    }

    public void UpdateStatus(ServiceStatus? s, string? connectionError)
    {
        _updating = true;
        SuspendLayout();
        try
        {
            _header.Update(s);

            if (StatusText.Message(s, connectionError) is { } m)
                _message.Show(m.Severity == MessageSeverity.Error ? InfoSeverity.Error : InfoSeverity.Warning, m.Title, m.Text);
            else if (_message.IsShown())
                _message.Dismiss();

            bool connected = s is not null;
            _enabled.Enabled = _readOnly.Enabled = connected;
            _enabled.SetSilently(s?.Enabled ?? false);
            _readOnly.SetSilently(s?.ReadOnly ?? false);

            _currentConfig = s?.ConfigId;
            if (!_header.Config.DroppedDown)
            {
                if (s?.ConfigId is { } id)
                    _header.Config.AddItem(id);
                _header.Config.SelectedItem = s?.ConfigId;
            }
            if (connected && !_configsLoaded)
                _ = LoadConfigsAsync();

            SyncFans(s);
        }
        finally
        {
            _updating = false;
            ResumeLayout(true);
        }
    }

    private void SyncFans(ServiceStatus? s)
    {
        var fans = s?.Fans ?? [];
        if (_fanRows.Count != fans.Length || _fanRows.Where((r, i) => r.FanName != fans[i].Name).Any())
        {
            foreach (var row in _fanRows)
            {
                _fans.RemoveRow(row);
                row.Dispose();
            }
            _fanRows.Clear();
            for (int i = 0; i < fans.Length; i++)
            {
                var row = new FanRow(i, fans[i].Name, _send);
                Theme.ApplyTo(row);
                _fanRows.Add(row);
                _fans.AddRow(row);
            }
        }
        bool writable = StatusText.CanWrite(s);
        for (int i = 0; i < fans.Length; i++)
            _fanRows[i].Update(fans[i], writable);
        if (_noFans.IsShown() != (fans.Length == 0))
            _noFans.SetShown(fans.Length == 0);
        if (_fans.IsShown() != (s is not null))
            _fans.SetShown(s is not null);
    }

    private async Task LoadConfigsAsync()
    {
        if (_configsLoaded)
            return;
        _configsLoaded = true;
        string[] configs = await _listConfigs();
        if (configs.Length == 0)
        {
            _configsLoaded = false; // try again on the next status update
            return;
        }
        _header.Config.SetItems(configs);
    }
}

/// <summary>
/// Dashboard header card: CPU and GPU temperature and the state with a coloured dot on the first line; the config
/// picker under it. Texts are painted (no labels), so nothing shifts as values change.
/// </summary>
internal sealed class DashboardHeader : CardPanel
{
    private readonly ToolTip _tooltip = new();
    private string _cpu = "--", _gpu = "--", _gpuLabel = "GPU", _state = "";
    private TemperatureTone _cpuTone = TemperatureTone.Unknown, _gpuTone = TemperatureTone.Unknown;
    private bool _showGpu;
    private Color _dot;
    private string? _cpuSource, _gpuName;
    private Rectangle _cpuBounds, _gpuBounds;
    private string? _tip;

    public DashboardHeader()
    {
        Controls.Add(Config);
        Height = LogicalToDeviceUnits(110);
    }

    public FluentDropDown Config { get; } = new() { Placeholder = "No config selected" };

    public override void ApplyTheme(FluentTheme theme)
    {
        base.ApplyTheme(theme);
        Invalidate();
    }

    public void Update(ServiceStatus? s)
    {
        _cpu = StatusText.Temperature(s);
        _cpuTone = StatusText.Tone(s);
        _cpuSource = s?.TemperatureSource;
        _showGpu = s?.Gpu is not null;
        _gpu = StatusText.GpuTemperature(s?.Gpu);
        _gpuLabel = StatusText.GpuLabel(s?.Gpu);
        _gpuTone = StatusText.GpuTone(s?.Gpu);
        _gpuName = s?.Gpu?.Name;
        _state = StatusText.State(s);
        _dot = s switch
        {
            null => Theme.Error,
            { Enabled: false } or { Suspended: true } => Theme.TextTertiary,
            { ReadOnly: true } => Theme.Warning,
            _ => Theme.Success,
        };
        Config.Enabled = s is not null;
        Invalidate();
    }

    private int Px(float logical) => (int)MathF.Round(logical * DeviceDpi / 96f);

    private Color ToneColour(TemperatureTone tone) => tone switch
    {
        TemperatureTone.Hot => FluentTheme.Hot,
        TemperatureTone.Warm => FluentTheme.Warm,
        TemperatureTone.Unknown => Theme.TextTertiary,
        _ => Theme.Text,
    };

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int pad = Px(12);
        Config.SetBounds(pad, Px(66), Math.Max(Px(60), Width - 2 * pad), Px(32));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        int pad = Px(12), captionTop = Px(10), valueTop = Px(26), valueHeight = Px(32);
        int captionHeight = FluentTheme.Caption.Height;

        int x = pad;
        _cpuBounds = DrawTemperature(g, "CPU", _cpu, ToneColour(_cpuTone), ref x, captionTop, captionHeight, valueTop, valueHeight);
        _gpuBounds = _showGpu
            ? DrawTemperature(g, _gpuLabel, _gpu, ToneColour(_gpuTone), ref x, captionTop, captionHeight, valueTop, valueHeight)
            : Rectangle.Empty;

        // State, right-aligned, centred on the temperature block.
        int right = Width - pad;
        int textWidth = Math.Min(FluentTheme.TextWidth(_state, FluentTheme.Body) + 1, Math.Max(0, right - x - Px(16)));
        int cy = Px(34);
        var text = new Rectangle(right - textWidth, cy - Px(10), textWidth, Px(20));
        FluentTheme.DrawText(g, _state, FluentTheme.Body, text, Theme.TextSecondary);
        if (textWidth > 0)
        {
            FluentTheme.Smooth(g);
            float d = Px(8);
            using var dot = new SolidBrush(_dot);
            g.FillEllipse(dot, text.Left - Px(8) - d, cy - d / 2, d, d);
        }
    }

    private Rectangle DrawTemperature(Graphics g, string caption, string value, Color colour, ref int x,
        int captionTop, int captionHeight, int valueTop, int valueHeight)
    {
        int width = Math.Max(Px(72), Math.Max(FluentTheme.TextWidth(caption, FluentTheme.Caption), FluentTheme.TextWidth(value, FluentTheme.Metric)) + 1);
        FluentTheme.DrawText(g, caption, FluentTheme.Caption, new Rectangle(x, captionTop, width, captionHeight), Theme.TextSecondary);
        FluentTheme.DrawText(g, value, FluentTheme.Metric, new Rectangle(x - Px(1), valueTop, width + Px(2), valueHeight), colour);
        var bounds = new Rectangle(x, captionTop, width, valueTop + valueHeight - captionTop);
        x += width + Px(20);
        return bounds;
    }

    /// <summary>Hovering a temperature shows its source (sensor name, GPU model).</summary>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        string? tip = _cpuBounds.Contains(e.Location) ? _cpuSource : _gpuBounds.Contains(e.Location) ? _gpuName : null;
        if (tip == _tip)
            return;
        _tip = tip;
        _tooltip.SetToolTip(this, tip ?? "");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _tooltip.Dispose();
        base.Dispose(disposing);
    }
}
