using System.Diagnostics;
using System.Reflection;
using FanControl.Presentation;

namespace FanControl.Tray.Ui;

/// <summary>Theme, tray autostart, data folder, EC Sensor Finder (when installed); About below.</summary>
internal sealed class SettingsView : PageView
{
    internal static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "nbfc-win");

    private static string FinderExecutable => ConfigActions.FinderExecutable;
    private static readonly string[] ThemeNames = ["System", "Light", "Dark"];

    private readonly UiSettings _settings;
    private readonly Action<AppTheme> _themeChanged;
    private readonly FluentDropDown _theme = new();
    private readonly ToggleSwitch _autostart = new();
    private readonly FluentButton _openData = new("Open");
    private readonly FluentButton _openFinder = new("Open");
    private readonly FluentButton _editConfig = new("Edit");
    private readonly FluentButton _addConfig = new("Add");
    private readonly SettingRow _autostartRow;
    private readonly CardStack _settingsCard = new();
    private readonly CardStack _aboutCard = new();

    public SettingsView(UiSettings settings, Action<AppTheme> themeChanged, Action editConfig, Action addConfig)
    {
        _settings = settings;
        _themeChanged = themeChanged;

        _theme.Width = LogicalToDeviceUnits(120);
        _theme.SetItems(ThemeNames);
        _theme.SelectedItem = ThemeNames[(int)settings.Theme];

        _autostartRow = new SettingRow("Start with Windows", _autostart);
        var finderRow = new SettingRow("EC Sensor Finder", _openFinder);
        _settingsCard.AddRow(new SettingRow("Theme", _theme));
        _settingsCard.AddRow(new SettingRow("Config", _editConfig, _addConfig));
        _settingsCard.AddRow(_autostartRow);
        _settingsCard.AddRow(new SettingRow("Data folder", _openData) { Caption = DataDirectory, PathCaption = true });
        _settingsCard.AddRow(finderRow);
        finderRow.SetShown(File.Exists(FinderExecutable));

        string version = typeof(SettingsView).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        int plus = version.IndexOf('+');
        _aboutCard.AddRow(new AboutRow(plus > 0 ? version[..plus] : version));

        AddRow(_settingsCard);
        AddRow(_aboutCard);

        _theme.SelectionCommitted += (_, _) =>
        {
            var theme = (AppTheme)Array.IndexOf(ThemeNames, _theme.SelectedItem);
            _settings.Theme = theme;
            _settings.Save();
            _themeChanged(theme);
        };
        _autostart.CheckedChanged += (_, _) => SetAutostart(_autostart.Checked);
        _openData.Click += (_, _) => OpenDataFolder();
        _openFinder.Click += (_, _) => OpenFinder();
        _editConfig.Click += (_, _) => editConfig();
        _addConfig.Click += (_, _) => addConfig();
        RefreshAutostart();
    }

    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<string> ShowError { get; set; } = _ => { };

    public override int LogicalWidth => 440;

    private void RefreshAutostart()
    {
        var state = Autostart.Default.State;
        _autostart.SetSilently(state != AutostartState.Off);
        _autostart.Enabled = state != AutostartState.Machine;
        _autostartRow.Caption = state == AutostartState.Machine ? "Set by the installer (Task Manager > Startup apps)" : "";
    }

    private void SetAutostart(bool enabled)
    {
        try
        {
            Autostart.Default.SetUserEnabled(enabled, Environment.ProcessPath!);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            ShowError(ex.Message);
        }
        RefreshAutostart();
    }

    private void OpenDataFolder()
    {
        if (Directory.Exists(DataDirectory))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataDirectory}\"") { UseShellExecute = true })?.Dispose();
        else
            ShowError($"{DataDirectory} doesn't exist yet.");
    }

    private void OpenFinder()
    {
        try
        {
            Process.Start(new ProcessStartInfo(FinderExecutable) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            ShowError(ex.Message);
        }
    }
}

/// <summary>About: icon, name and version, links, licence (wrapped; the row's height follows).</summary>
internal sealed class AboutRow : CardRow
{
    private const string Licence =
        "GPL-3.0-or-later. Includes LibreHardwareMonitorLib (MPL-2.0), PawnIO LpcACPIEC (LGPL-2.1-or-later) and .NET (MIT).";

    private static readonly (string Text, string Url)[] Links =
    [
        ("GitHub", "https://github.com/saddexed/nbfc-win"),
        ("nbfc-revive", "https://github.com/UraniumDonut/nbfc-revive"),
        ("PawnIO", "https://pawnio.eu/"),
        ("LibreHardwareMonitor", "https://github.com/LibreHardwareMonitor/LibreHardwareMonitor"),
    ];

    private readonly string _version;
    private readonly List<LinkLabel> _links = [];
    private Rectangle _licence;

    public AboutRow(string version)
    {
        _version = "Version " + version;
        foreach (var (text, url) in Links)
        {
            var link = new LinkLabel
            {
                Text = text, AutoSize = true, BackColor = Color.Transparent, Font = FluentTheme.Body,
                LinkBehavior = LinkBehavior.HoverUnderline, Padding = Padding.Empty, Margin = Padding.Empty,
            };
            link.LinkClicked += (_, _) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
            _links.Add(link);
            Controls.Add(link);
        }
        Height = Px(130);
    }

    public override void ApplyTheme(FluentTheme theme)
    {
        base.ApplyTheme(theme);
        foreach (var link in _links)
            link.LinkColor = link.ActiveLinkColor = link.VisitedLinkColor = theme.Accent;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int pad = Px(12), right = Width - pad;
        // Links: a wrapping line under the name. Labels draw their text a few pixels in; pull them back to align.
        int x = pad, y = Px(54), lineHeight = 0;
        foreach (var link in _links)
        {
            var size = link.PreferredSize;
            if (x > pad && x + size.Width > right)
            {
                x = pad;
                y += lineHeight + Px(2);
            }
            link.Location = new Point(x - Px(3), y);
            x += size.Width + Px(10);
            lineHeight = Math.Max(lineHeight, size.Height);
        }
        int top = y + lineHeight + Px(6);
        int width = Math.Max(1, right - pad);
        int height = TextRenderer.MeasureText(Licence, FluentTheme.Caption, new Size(width, 0),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
        _licence = new Rectangle(pad, top, width, height);
        int total = top + height + pad;
        if (Height != total)
            Height = total;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int pad = Px(12);
        TextRenderer.DrawText(g, "", FluentTheme.IconLarge, new Rectangle(pad, pad, Px(32), Px(36)), Theme.Accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        int x = pad + Px(42), width = Width - x - pad;
        FluentTheme.DrawText(g, "nbfc-win", FluentTheme.BodyStrong, new Rectangle(x, pad, width, Px(20)), Theme.Text);
        FluentTheme.DrawText(g, _version, FluentTheme.Caption, new Rectangle(x, pad + Px(20), width, Px(16)), Theme.TextSecondary);
        TextRenderer.DrawText(g, Licence, FluentTheme.Caption, _licence, Theme.TextSecondary, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
    }
}
