using System.Globalization;
using FanControl.Ipc;
using FanControl.Presentation;
using FanControl.Tray.Ui;
using Microsoft.Win32;

namespace FanControl.Tray;

/// <summary>
/// Tray icon, context menu and the window (<see cref="Ui.MainForm"/>: dashboard, fan curves and settings tabs,
/// created on demand). Polls the service every 2 s (1 s while the window is open; the
/// discrete GPU is only read while the dashboard is open). Notifications are only shown on state transitions that
/// matter (critical temperature, fail-safe, service lost) and are ordinary Windows notifications that time out on their own.
/// </summary>
internal sealed class TrayContext : ApplicationContext
{
    private static readonly float[] SpeedSteps = [0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100];

    private readonly FanControlClient _client = new() { ConnectTimeout = TimeSpan.FromSeconds(1), ResponseTimeout = TimeSpan.FromSeconds(5) };
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };

    private ServiceStatus? _status;
    private string? _connectionError;
    private bool _polling;
    private bool _wasConnected;
    private bool _wasCritical;
    private bool _wasFailSafe;
    private Icon? _currentIcon;
    private readonly UiSettings _uiSettings = UiSettings.Load();
    private readonly RegisteredWaitHandle _showRequests;
    private readonly SynchronizationContext _ui;
    private MainForm? _main;
    private bool _setupOffered;

    /// <param name="showRequested">Signalled by a second launch (Start menu, shortcut): bring the window up.</param>
    /// <param name="openWindow">Open the window now (false when started at sign-in with --tray).</param>
    public TrayContext(EventWaitHandle showRequested, bool openWindow)
    {
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _menu.Opening += (_, _) => BuildMenu();
        _notifyIcon = new NotifyIcon { ContextMenuStrip = _menu, Text = "nbfc-win", Visible = true };
        _notifyIcon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
        SetIcon("…", IconTone.Inactive);
        // Re-render when the taskbar theme or DPI changes.
        SystemEvents.UserPreferenceChanged += OnSystemChanged;
        SystemEvents.DisplaySettingsChanged += OnSystemChanged;

        _timer.Tick += async (_, _) => await PollAsync();
        _timer.Start();
        _ = PollAsync();

        _showRequests = ThreadPool.RegisterWaitForSingleObject(showRequested,
            (_, _) => _ui.Post(_ => ShowWindow(), null), null, Timeout.Infinite, executeOnlyOnce: false);
        if (openWindow)
            _ui.Post(_ => ShowWindow(), null);
    }

    protected override void ExitThreadCore()
    {
        _notifyIcon.Visible = false; // remove the icon immediately instead of leaving a ghost
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemChanged;
            SystemEvents.DisplaySettingsChanged -= OnSystemChanged;
            _showRequests.Unregister(null);
            _main?.Dispose();
            _timer.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            _currentIcon?.Dispose();
        }
        base.Dispose(disposing);
    }

    private async Task PollAsync()
    {
        if (_polling)
            return;
        _polling = true;
        try
        {
            var response = await _client.GetStatusAsync(includeGpu: _main is not null);
            _status = response.Status;
            _connectionError = null;
        }
        catch (Exception ex) when (ex is ServiceUnavailableException or IOException or TimeoutException or OperationCanceledException or System.Text.Json.JsonException)
        {
            _status = null;
            _connectionError = ex.Message;
        }
        finally
        {
            _polling = false;
        }
        UpdateIcon();
        UpdateWindows();
        NotifyTransitions();
        // Nothing to control without a config: offer the setup once per run.
        if (_status is { ConfigId: null } && !_setupOffered)
        {
            _setupOffered = true;
            ShowSetup();
        }
    }

    private void UpdateWindows() => _main?.UpdateStatus(_status, _connectionError);

    private FluentTheme Theme => Ui.MainForm.ThemeFor(_uiSettings.Theme);

    /// <summary>Shows the window (creating it if needed) in front.</summary>
    private MainForm ShowWindow()
    {
        if (_main is null)
        {
            _main = new MainForm(Theme, SendForResultAsync, ListConfigsAsync, _uiSettings, _ => _main?.ApplyTheme(Theme));
            _main.FormClosed += (_, _) => { _main = null; WindowsChanged(); };
            _main.UpdateStatus(_status, _connectionError);
        }
        _main.Bring();
        WindowsChanged();
        _ = PollAsync();
        return _main;
    }

    private void ShowCurves() => _ = ShowWindow().ShowTabAsync(MainTab.Curves);

    /// <summary>Scan, known model, new or imported config.</summary>
    private void ShowSetup() => ShowWindow().ShowSetup();

    /// <summary>Poll faster while the window is open.</summary>
    private void WindowsChanged() => _timer.Interval = _main is not null ? 1000 : 2000;

    private async Task<string[]> ListConfigsAsync()
    {
        try
        {
            return (await _client.SendAsync(new IpcRequest(Commands.ListConfigs))).Configs ?? [];
        }
        catch (Exception ex) when (ex is ServiceUnavailableException or IOException or TimeoutException or OperationCanceledException or System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private void UpdateIcon()
    {
        var s = _status;
        if (s is null)
        {
            SetIcon("!", IconTone.Inactive);
            SetTooltip("nbfc-win: disconnected");
            return;
        }

        bool problem = !s.Enabled || s.FailSafe || s.LastError is not null;
        string text = s.Temperature is { } t && s.Enabled ? Math.Round(t).ToString(CultureInfo.InvariantCulture) : "-";
        SetIcon(text, TrayIconRenderer.ToneFor(s.Temperature, problem));

        string fans = string.Join("  ", s.Fans.Select(f => $"{f.Name} {f.CurrentSpeed:F0}%"));
        string head = s.Enabled
            ? $"{s.Temperature:F0} °C{(s.ReadOnly ? " (read-only)" : "")}"
            : "Fan control stopped";
        SetTooltip($"nbfc-win: {head}\n{fans}".TrimEnd());
    }

    private void NotifyTransitions()
    {
        var s = _status;
        bool connected = s is not null;
        bool critical = s?.Fans.Any(f => f.CriticalMode) ?? false;
        bool failSafe = s?.FailSafe ?? false;

        if (_wasConnected && !connected)
            ShowNotification("nbfc-win", "Service stopped.", ToolTipIcon.Warning);
        if (critical && !_wasCritical)
            ShowNotification("Critical temperature", $"{s!.Temperature:F0} °C, fans at 100%.", ToolTipIcon.Warning);
        if (failSafe && !_wasFailSafe)
            ShowNotification("Temperature sensor failed", "Fans handed to the BIOS.", ToolTipIcon.Error);

        _wasConnected = connected;
        _wasCritical = critical;
        _wasFailSafe = failSafe;
    }

    private void ShowNotification(string title, string text, ToolTipIcon icon) =>
        _notifyIcon.ShowBalloonTip(5000, title, text, icon);

    private void BuildMenu()
    {
        _menu.SuspendLayout();
        // Dispose old items (and their drop-down windows) instead of just dropping them.
        foreach (var old in _menu.Items.Cast<ToolStripItem>().ToArray())
            old.Dispose();
        _menu.Items.Clear();
        var s = _status;

        _menu.Items.Add(new ToolStripMenuItem("Open nbfc-win", null, (_, _) => ShowWindow()) { Font = new Font(_menu.Font, FontStyle.Bold) });
        _menu.Items.Add(new ToolStripSeparator());

        if (s is null)
        {
            _menu.Items.Add(Disabled("Disconnected"));
            if (_connectionError is not null)
                _menu.Items.Add(Disabled(_connectionError));
        }
        else
        {
            _menu.Items.Add(Disabled(s.ConfigId ?? "No config selected"));
            if (s.Enabled && s.Temperature is { } t)
                _menu.Items.Add(Disabled($"Temperature: {t:F1} °C"));
            if (s.FailSafe)
                _menu.Items.Add(Disabled("Fail-safe: fans handed to BIOS"));
            if (s.LastError is not null)
                _menu.Items.Add(Disabled("Error: " + Truncate(s.LastError, 80)));
            _menu.Items.Add(new ToolStripSeparator());

            for (int i = 0; i < s.Fans.Length; i++)
                _menu.Items.Add(BuildFanMenu(i, s.Fans[i], s.Enabled && !s.ReadOnly));
            if (s.Fans.Length > 0)
                _menu.Items.Add(new ToolStripSeparator());

            _menu.Items.Add(new ToolStripMenuItem("Fan control enabled", null, async (_, _) =>
                await SendAsync(new IpcRequest(s.Enabled ? Commands.Stop : Commands.Start))) { Checked = s.Enabled });
            _menu.Items.Add(new ToolStripMenuItem("Read-only (monitor only)", null, async (_, _) =>
                await SendAsync(new IpcRequest(Commands.SetReadOnly, Value: !s.ReadOnly))) { Checked = s.ReadOnly });
            _menu.Items.Add(new ToolStripMenuItem("Fan curves…", null, (_, _) => ShowCurves()) { Enabled = s.ConfigId is not null });
        }

        _menu.Items.Add(new ToolStripSeparator());
        var autostart = Autostart.Default.State;
        _menu.Items.Add(autostart == AutostartState.Machine
            // The MSI starts the tray for every user (HKLM); Task Manager > Startup apps can turn that off.
            ? new ToolStripMenuItem("Start tray with Windows") { Checked = true, Enabled = false, ToolTipText = "Set by the installer (Task Manager > Startup apps)" }
            : new ToolStripMenuItem("Start tray with Windows", null, (_, _) =>
                Autostart.Default.SetUserEnabled(autostart == AutostartState.Off, Environment.ProcessPath!)) { Checked = autostart == AutostartState.User });
        _menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()));
        _menu.ResumeLayout();
    }

    private ToolStripMenuItem BuildFanMenu(int index, FanInfo fan, bool writable)
    {
        string mode = fan.CriticalMode ? "critical" : fan.AutoControl ? "auto" : "fixed";
        var item = new ToolStripMenuItem($"{fan.Name}: {fan.CurrentSpeed:F0}%  (target {fan.TargetSpeed:F0}%, {mode})") { Enabled = writable };

        item.DropDownItems.Add(new ToolStripMenuItem("Auto", null, async (_, _) =>
            await SendAsync(new IpcRequest(Commands.SetSpeed, Fan: index, Speed: Protocol.AutoSpeed))) { Checked = fan.AutoControl });
        item.DropDownItems.Add(new ToolStripSeparator());
        foreach (float step in SpeedSteps)
        {
            item.DropDownItems.Add(new ToolStripMenuItem($"{step:F0}%", null, async (_, _) =>
                await SendAsync(new IpcRequest(Commands.SetSpeed, Fan: index, Speed: step)))
            { Checked = !fan.AutoControl && Math.Abs(fan.RequestedSpeed - step) < 0.5f });
        }
        return item;
    }

    private Task SendAsync(IpcRequest request) => SendForResultAsync(request);

    /// <summary>Sends a request, shows any error to the user, refreshes the UI. Returns null if the service was unreachable.</summary>
    private async Task<IpcResponse?> SendForResultAsync(IpcRequest request)
    {
        IpcResponse? response = null;
        try
        {
            response = await _client.SendAsync(request);
            if (response.Status is not null)
                _status = response.Status;
            if (!response.Ok)
                MessageBox.Show(Form.ActiveForm ?? _main, response.Error, "nbfc-win", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex) when (ex is ServiceUnavailableException or IOException or TimeoutException or OperationCanceledException or System.Text.Json.JsonException)
        {
            MessageBox.Show(Form.ActiveForm ?? _main, ex.Message, "nbfc-win", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        UpdateIcon();
        UpdateWindows();
        return response;
    }

    private void OnSystemChanged(object? sender, EventArgs e) => UpdateIcon();

    private void SetIcon(string text, IconTone tone)
    {
        var icon = TrayIconRenderer.Render(text, tone);
        _notifyIcon.Icon = icon;
        _currentIcon?.Dispose();
        _currentIcon = icon;
    }

    private void SetTooltip(string text) => _notifyIcon.Text = Truncate(text, 127);

    private static ToolStripMenuItem Disabled(string text) => new(text) { Enabled = false };

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
