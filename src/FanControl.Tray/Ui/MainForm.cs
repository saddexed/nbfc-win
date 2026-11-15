using System.Runtime.InteropServices;
using FanControl.Core.Configuration;
using FanControl.Ipc;
using FanControl.Presentation;

namespace FanControl.Tray.Ui;

public enum MainTab { Dashboard, Curves, Settings }

/// <summary>
/// The one window. Tabs: Dashboard, Fan curves, Settings; Setup and the config editor open as sub-pages with a back
/// arrow. The window fits each page (its preferred width and content height, at most 90% of the screen) until the user
/// resizes it. Leaving a page or closing asks about unsaved edits. The title bar is tinted to the window background.
/// </summary>
internal sealed class MainForm : Form
{
    private readonly Func<IpcRequest, Task<IpcResponse?>> _send;
    private readonly Func<Task<string[]>> _listConfigs;
    private readonly NavBar _nav = new("Dashboard", "Fan curves", "Settings") { Dock = DockStyle.Top };
    private readonly List<PageView> _stack = []; // the tab's page, then sub-pages
    private readonly DashboardView _dashboard;
    private readonly SettingsView _settings;
    private CurvesView? _curves;
    private ServiceStatus? _status;
    private FluentTheme _theme;
    private MainTab _tab;
    private bool _userSized, _closeConfirmed, _navigating;
    private Size _sizeAtResizeBegin;

    public MainForm(FluentTheme theme, Func<IpcRequest, Task<IpcResponse?>> send, Func<Task<string[]>> listConfigs,
        UiSettings settings, Action<AppTheme> themeChanged)
    {
        _theme = theme;
        _send = send;
        _listConfigs = listConfigs;
        Text = "nbfc-win";
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        Font = FluentTheme.Body;

        _dashboard = new DashboardView(send, listConfigs);
        _settings = new SettingsView(settings, themeChanged, () => _ = EditCurrentConfigAsync(), ShowSetup) { ShowError = ShowError };
        foreach (var page in new PageView[] { _dashboard, _settings })
            Adopt(page);
        Controls.Add(_nav);
        _nav.TabClicked += i => _ = ShowTabAsync((MainTab)i);
        _nav.BackClicked += () => _ = BackAsync();

        _stack.Add(_dashboard);
        ApplyTheme(theme);
        Display();
    }

    public MainTab Tab => _tab;

    /// <summary>The page on screen (for the preview).</summary>
    internal PageView CurrentPage => _stack[^1];

    internal CurvesView? Curves => _curves;

    public static FluentTheme ThemeFor(AppTheme theme) => theme switch
    {
        AppTheme.Light => FluentTheme.Light,
        AppTheme.Dark => FluentTheme.Dark,
        _ => FluentTheme.System,
    };

    public void UpdateStatus(ServiceStatus? status, string? connectionError)
    {
        _status = status;
        _dashboard.UpdateStatus(status, connectionError);
        _curves?.UpdateStatus(status);
    }

    // ---- navigation ----

    public async Task ShowTabAsync(MainTab tab)
    {
        if (_navigating || (_tab == tab && _stack.Count == 1))
            return;
        _navigating = true;
        try
        {
            for (int i = _stack.Count - 1; i >= 0; i--)
            {
                if (!await _stack[i].CanLeaveAsync())
                    return;
            }
            DropSubPages();
            _tab = tab;
            _stack[0] = tab switch
            {
                MainTab.Dashboard => _dashboard,
                MainTab.Curves => _curves ??= CreateCurves(),
                _ => _settings,
            };
            Display();
        }
        finally
        {
            _navigating = false;
        }
    }

    private CurvesView CreateCurves()
    {
        var curves = new CurvesView(_send);
        Adopt(curves);
        curves.ApplyTheme(_theme);
        curves.UpdateStatus(_status);
        return curves;
    }

    private async Task BackAsync()
    {
        if (_navigating || _stack.Count < 2)
            return;
        _navigating = true;
        try
        {
            if (!await CurrentPage.CanLeaveAsync())
                return;
            var page = CurrentPage;
            _stack.RemoveAt(_stack.Count - 1);
            Display();
            Drop(page);
        }
        finally
        {
            _navigating = false;
        }
    }

    private void Push(PageView page)
    {
        Adopt(page);
        page.ApplyTheme(_theme);
        if (page.Footer is { } footer)
            _theme.ApplyTo(footer);
        _stack.Add(page);
        Display();
    }

    /// <summary>The setup page (scan, known model, new or imported config), on top of the current tab.</summary>
    public void ShowSetup()
    {
        if (_stack.OfType<SetupView>().Any())
            return;
        var setup = new SetupView(_send, _listConfigs, ShowEditor) { ShowError = ShowError };
        setup.Finished += (_, _) => _ = ShowTabAsync(MainTab.Dashboard);
        Push(setup);
    }

    /// <summary>The config editor for <paramref name="model"/> (one at a time).</summary>
    public void ShowEditor(ConfigEditorModel model)
    {
        if (_stack.OfType<ConfigEditorView>().Any())
            return;
        Push(new ConfigEditorView(model, _send, ShowError, DoneEditing));
    }

    /// <summary>Saved and selected: back to the dashboard (nothing to ask).</summary>
    private void DoneEditing()
    {
        DropSubPages();
        _stack[0] = _dashboard;
        _tab = MainTab.Dashboard;
        Display();
    }

    /// <summary>Opens the selected config in the editor (read through the service: it knows where the files are).</summary>
    public async Task EditCurrentConfigAsync()
    {
        var response = await _send(new IpcRequest(Commands.GetConfig));
        if (response?.Bundle is not { } json)
            return;
        try
        {
            ShowEditor(new ConfigEditorModel(ConfigBundle.Parse(json), isNew: false));
        }
        catch (InvalidDataException ex)
        {
            ShowError(ex.Message);
        }
    }

    /// <summary>Refit when the page's content height changes; after the layout pass that reported it (a resize inside it is lost).</summary>
    private void Adopt(PageView page) => page.PreferredHeightChanged += (_, _) =>
    {
        if (_stack.Count == 0 || page != CurrentPage)
            return;
        if (IsHandleCreated)
            BeginInvoke(Fit);
        else
            Fit();
    };

    private void DropSubPages()
    {
        while (_stack.Count > 1)
        {
            var page = _stack[^1];
            _stack.RemoveAt(_stack.Count - 1);
            Drop(page);
        }
    }

    private void Drop(PageView page)
    {
        if (Controls.Contains(page))
            Controls.Remove(page);
        if (page.Footer is { } footer)
        {
            Controls.Remove(footer);
            footer.Dispose();
        }
        page.Dispose();
    }

    /// <summary>Puts <see cref="CurrentPage"/> (and its footer) under the bar and fits the window to it.</summary>
    private void Display()
    {
        var page = CurrentPage;
        SuspendLayout();
        foreach (var control in Controls.Cast<Control>().Where(c => c != _nav && c != page && c != page.Footer).ToArray())
            Controls.Remove(control);
        page.Dock = DockStyle.Fill;
        if (!Controls.Contains(page))
            Controls.Add(page);
        if (page.Footer is { } footer && !Controls.Contains(footer))
        {
            footer.Dock = DockStyle.Bottom;
            Controls.Add(footer);
        }
        Controls.SetChildIndex(page, 0); // docked last: fills what the bar and the footer leave
        ResumeLayout(true);

        if (_stack.Count == 1)
            _nav.ShowTabs((int)_tab);
        else
            _nav.ShowBack(page.Title);
        Fit();
        page.OnDisplayed();
    }

    // ---- size ----

    private Size ScreenArea => (IsHandleCreated ? Screen.FromHandle(Handle) : Screen.PrimaryScreen)?.WorkingArea.Size ?? new Size(1920, 1080);

    /// <summary>The page's size (or, once the user resized the window, at least the page's minimum).</summary>
    private void Fit()
    {
        if (WindowState != FormWindowState.Normal || IsDisposed)
            return;
        var page = CurrentPage;
        var screen = ScreenArea;
        int chrome = _nav.Height + (page.Footer?.Height ?? 0);
        int minWidth = LogicalToDeviceUnits(page.LogicalMinimum.Width);
        int minHeight = Math.Min(Math.Max(LogicalToDeviceUnits(page.LogicalMinimum.Height), page.MinimumContentHeight) + chrome, screen.Height * 9 / 10);
        MinimumSize = SizeFromClientSize(new Size(minWidth, minHeight));

        if (_userSized)
        {
            var size = new Size(Math.Max(ClientSize.Width, minWidth), Math.Max(ClientSize.Height, minHeight));
            if (ClientSize != size)
                ClientSize = size;
        }
        else
        {
            int width = Math.Min(LogicalToDeviceUnits(page.LogicalWidth), screen.Width * 9 / 10);
            if (ClientSize.Width != width)
                ClientSize = new Size(width, ClientSize.Height);
            page.PerformLayout(); // the content height depends on the width
            int height = Math.Min(page.PreferredHeight + chrome, screen.Height * 9 / 10);
            if (ClientSize.Height != height)
                ClientSize = new Size(width, height);
        }
        PerformLayout();
        KeepOnScreen();
    }

    private void KeepOnScreen()
    {
        if (!Visible)
            return;
        var area = Screen.FromHandle(Handle).WorkingArea;
        int top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
        int left = Math.Max(area.Left, Math.Min(Left, area.Right - Width));
        if (top != Top || left != Left)
            Location = new Point(left, top);
    }

    protected override void OnResizeBegin(EventArgs e)
    {
        base.OnResizeBegin(e);
        _sizeAtResizeBegin = Size;
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        if (Size != _sizeAtResizeBegin)
            _userSized = true;
    }

    // ---- theme, showing, closing ----

    public void ApplyTheme(FluentTheme theme)
    {
        _theme = theme;
        BackColor = theme.Background;
        theme.ApplyTo(_nav);
        var pages = _stack.Concat([_dashboard, _settings]).ToList();
        if (_curves is not null)
            pages.Add(_curves);
        foreach (var page in pages.Distinct())
        {
            page.ApplyTheme(theme);
            if (page.Footer is { } footer)
                theme.ApplyTo(footer);
        }
        if (IsHandleCreated)
            ApplyTitleBar();
        Invalidate(true);
    }

    public void ShowError(string message) =>
        MessageBox.Show(this, message, "nbfc-win", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    /// <summary>Shows the window (or brings it back from minimised) in front.</summary>
    public void Bring()
    {
        if (!Visible)
            Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (_closeConfirmed || e.CloseReason != CloseReason.UserClosing)
            return;
        e.Cancel = true;
        for (int i = _stack.Count - 1; i >= 0; i--)
        {
            if (!await _stack[i].CanLeaveAsync())
                return;
        }
        _closeConfirmed = true;
        BeginInvoke(Close); // not from inside this FormClosing
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyTitleBar();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var page in _stack.Skip(1).ToArray())
                Drop(page);
            _dashboard.Dispose();
            _settings.Dispose();
            _curves?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void ApplyTitleBar()
    {
        int dark = _theme.IsDark ? 1 : 0;
        DwmSetWindowAttribute(Handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
        int caption = ColorTranslator.ToWin32(_theme.Background);
        DwmSetWindowAttribute(Handle, DwmCaptionColor, ref caption, sizeof(int));
        int text = ColorTranslator.ToWin32(_theme.Text);
        DwmSetWindowAttribute(Handle, DwmTextColor, ref text, sizeof(int));
    }

    private const int DwmUseImmersiveDarkMode = 20, DwmCaptionColor = 35, DwmTextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
