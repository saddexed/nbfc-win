using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Microsoft.Win32;

namespace FanControl.Tray.Ui;

/// <summary>
/// Windows 11 (Fluent) colours and type ramp for the WinForms UI, light or dark. Colours are the WinUI theme
/// resources flattened onto the window background; the accent comes from the user's accent palette.
/// </summary>
internal sealed class FluentTheme
{
    private static readonly string TextFamily = FirstInstalled("Segoe UI Variable Text", "Segoe UI");
    private static readonly string DisplayFamily = FirstInstalled("Segoe UI Variable Display", "Segoe UI");
    // WinUI headings are Semibold; GDI+ can't pick a weight inside the variable font, but Windows exposes the
    // named instances as their own families (names cut at 31 characters by GDI).
    private static readonly string TextStrongFamily = FirstInstalled("Segoe UI Variable Text Semibold", "Segoe UI Semibold");
    private static readonly string DisplayStrongFamily = FirstInstalled("Segoe UI Variable Display Semib", "Segoe UI Semibold");
    private static readonly string IconFamily = FirstInstalled("Segoe Fluent Icons", "Segoe MDL2 Assets");

    public static FluentTheme Light { get; } = new(dark: false);
    public static FluentTheme Dark { get; } = new(dark: true);

    /// <summary>The theme matching the Windows app mode (Settings > Personalisation > Colours).</summary>
    public static FluentTheme System => AppsUseDarkMode() ? Dark : Light;

    private FluentTheme(bool dark)
    {
        IsDark = dark;
        var (accentLight2, accentDark1) = AccentPalette();
        if (dark)
        {
            Background = Rgb(0x20, 0x20, 0x20);
            Card = Rgb(0x2B, 0x2B, 0x2B);
            CardBorder = Rgb(0x1D, 0x1D, 0x1D);
            Divider = Rgb(0x3A, 0x3A, 0x3A);
            Text = Color.White;
            TextSecondary = Rgb(0xC5, 0xC5, 0xC5);
            TextTertiary = Rgb(0x9A, 0x9A, 0x9A);
            ControlFill = Rgb(0x2D, 0x2D, 0x2D);
            ControlFillHover = Rgb(0x32, 0x32, 0x32);
            ControlFillPressed = Rgb(0x27, 0x27, 0x27);
            ControlBorder = Rgb(0x30, 0x30, 0x30);
            ControlStrong = Rgb(0x9A, 0x9A, 0x9A);
            SubtleFill = Rgb(0x2D, 0x2D, 0x2D);
            SubtleFillHover = Rgb(0x29, 0x29, 0x29);
            Accent = accentLight2;
            OnAccent = Color.Black;
            Disabled = Rgb(0x5D, 0x5D, 0x5D);
            ErrorBackground = Rgb(0x44, 0x27, 0x26);
            Error = Rgb(0xFF, 0x99, 0xA4);
            WarningBackground = Rgb(0x43, 0x35, 0x19);
            Warning = Rgb(0xFC, 0xE1, 0x00);
            SuccessBackground = Rgb(0x39, 0x3D, 0x1B);
            Success = Rgb(0x6C, 0xCB, 0x5F);
        }
        else
        {
            Background = Rgb(0xF3, 0xF3, 0xF3);
            Card = Rgb(0xFB, 0xFB, 0xFB);
            CardBorder = Rgb(0xE5, 0xE5, 0xE5);
            Divider = Rgb(0xEA, 0xEA, 0xEA);
            Text = Rgb(0x1B, 0x1B, 0x1B);
            TextSecondary = Rgb(0x5D, 0x5D, 0x5D);
            TextTertiary = Rgb(0x8A, 0x8A, 0x8A);
            ControlFill = Rgb(0xFE, 0xFE, 0xFE);
            ControlFillHover = Rgb(0xF6, 0xF6, 0xF6);
            ControlFillPressed = Rgb(0xF0, 0xF0, 0xF0);
            ControlBorder = Rgb(0xE0, 0xE0, 0xE0);
            ControlStrong = Rgb(0x8A, 0x8A, 0x8A);
            SubtleFill = Rgb(0xEA, 0xEA, 0xEA);
            SubtleFillHover = Rgb(0xED, 0xED, 0xED);
            Accent = accentDark1;
            OnAccent = Color.White;
            Disabled = Rgb(0xBF, 0xBF, 0xBF);
            ErrorBackground = Rgb(0xFD, 0xE7, 0xE9);
            Error = Rgb(0xC4, 0x2B, 0x1C);
            WarningBackground = Rgb(0xFF, 0xF4, 0xCE);
            Warning = Rgb(0x9D, 0x5D, 0x00);
            SuccessBackground = Rgb(0xDF, 0xF6, 0xDD);
            Success = Rgb(0x0F, 0x7B, 0x0F);
        }
    }

    public bool IsDark { get; }
    public Color Background { get; }
    public Color Card { get; }
    public Color CardBorder { get; }
    /// <summary>Line between the rows of a card.</summary>
    public Color Divider { get; }
    public Color Text { get; }
    public Color TextSecondary { get; }
    public Color TextTertiary { get; }
    public Color ControlFill { get; }
    public Color ControlFillHover { get; }
    public Color ControlFillPressed { get; }
    public Color ControlBorder { get; }
    /// <summary>Outlines of unchecked toggles/checkboxes, slider tracks, progress tracks.</summary>
    public Color ControlStrong { get; }
    /// <summary>Selected/hover background of navigation items.</summary>
    public Color SubtleFill { get; }
    public Color SubtleFillHover { get; }
    public Color Accent { get; }
    /// <summary>Foreground on an accent fill (toggle knob, checkmark).</summary>
    public Color OnAccent { get; }
    public Color Disabled { get; }
    public Color ErrorBackground { get; }
    public Color Error { get; }
    public Color WarningBackground { get; }
    public Color Warning { get; }
    public Color SuccessBackground { get; }
    public Color Success { get; }

    public static readonly Color Warm = Rgb(230, 140, 20);
    public static readonly Color Hot = Rgb(220, 60, 60);

    // Type ramp (WinUI: Caption 12, Body 14 px; 1 px = 0.75 pt at 96 dpi).
    public static Font Caption { get; } = new(TextFamily, 9f);
    public static Font Body { get; } = new(TextFamily, 10.5f);
    public static Font BodyStrong { get; } = new(TextStrongFamily, 10.5f);
    /// <summary>Dashboard temperatures (24 px).</summary>
    public static Font Metric { get; } = new(DisplayStrongFamily, 18f);
    public static Font Icon { get; } = new(IconFamily, 12f);
    public static Font IconSmall { get; } = new(IconFamily, 10f);
    public static Font IconTiny { get; } = new(IconFamily, 7f);
    public static Font IconLarge { get; } = new(IconFamily, 18f);

    /// <summary>Applies this theme to <paramref name="root"/> and every themed control inside it.</summary>
    public void ApplyTo(Control root)
    {
        if (root is IThemed themed)
            themed.ApplyTheme(this);
        foreach (Control child in root.Controls)
            ApplyTo(child);
    }

    /// <summary>Single-line text (no GDI padding) in <paramref name="bounds"/>, cut with an ellipsis if too long.</summary>
    public static void DrawText(Graphics g, string text, Font font, Rectangle bounds, Color color, TextFormatFlags align = TextFormatFlags.Left)
    {
        if (text.Length > 0 && bounds.Width > 0)
            TextRenderer.DrawText(g, text, font, bounds, color,
                align | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
    }

    public static int TextWidth(string text, Font font) =>
        text.Length == 0 ? 0 : TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(2 * radius, Math.Min(r.Width, r.Height));
        if (d <= 0)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }

    private static Color Rgb(int r, int g, int b) => Color.FromArgb(r, g, b);

    private static bool AppsUseDarkMode()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    /// <summary>(AccentLight2, AccentDark1) from the user's accent palette; WinUI's defaults if unavailable.</summary>
    private static (Color Light2, Color Dark1) AccentPalette()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
        if (key?.GetValue("AccentPalette") is byte[] { Length: >= 32 } p)
            return (Color.FromArgb(p[4], p[5], p[6]), Color.FromArgb(p[16], p[17], p[18]));
        return (Rgb(0x60, 0xCD, 0xFF), Rgb(0x00, 0x5F, 0xB8));
    }

    private static string FirstInstalled(params string[] families)
    {
        using var installed = new InstalledFontCollection();
        var names = installed.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return families.FirstOrDefault(names.Contains) ?? families[^1];
    }
}
