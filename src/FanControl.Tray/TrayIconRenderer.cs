using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FanControl.Tray;

internal enum IconTone { Normal, Warm, Hot, Inactive }

/// <summary>
/// Draws the temperature as large digits that fill the whole tray icon, rendered at the
/// tray's real pixel size and coloured for the current taskbar theme.
/// </summary>
internal static class TrayIconRenderer
{
    private const int SM_CXSMICON = 49;

    // Condensed faces keep "100" legible at 16 px; fall back to Segoe UI.
    private static readonly string[] PreferredFonts = ["Bahnschrift SemiCondensed", "Bahnschrift", "Segoe UI"];
    private static readonly FontFamily Family = ResolveFont();

    public static IconTone ToneFor(float? temperature, bool inactive) =>
        inactive || temperature is null ? IconTone.Inactive
        : temperature >= 75 ? IconTone.Hot
        : temperature >= 60 ? IconTone.Warm
        : IconTone.Normal;

    public static Icon Render(string text, IconTone tone)
    {
        using var bitmap = RenderBitmap(text, tone, TrayIconSize(), TaskbarUsesLightTheme());
        IntPtr hIcon = bitmap.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    internal static Bitmap RenderBitmap(string text, IconTone tone, int size, bool lightTaskbar)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        // Winding fill: glyphs with self-overlapping contours (e.g. Bahnschrift's "4") would get holes with the default.
        using var path = new GraphicsPath(FillMode.Winding);
        var style = Family.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Regular;
        path.AddString(text, Family, (int)style, 100f, PointF.Empty, StringFormat.GenericTypographic);

        // Scale so digits fill the icon height (tiny margin so anti-aliasing isn't clipped); symbols like
        // "-" or "!" use the same digit-height scale instead of being stretched to fill.
        var bounds = path.GetBounds();
        if (bounds.Width > 0 && bounds.Height > 0)
        {
            float margin = Math.Max(0.5f, size / 32f);
            float scale = Math.Min((size - 2 * margin) / bounds.Width, (size - 2 * margin) / DigitHeight(style));
            using var m = new Matrix();
            m.Translate(size / 2f, size / 2f);
            m.Scale(scale, scale);
            m.Translate(-(bounds.X + bounds.Width / 2f), -(bounds.Y + bounds.Height / 2f));
            path.Transform(m);
        }

        using var brush = new SolidBrush(ColorFor(tone, lightTaskbar));
        g.FillPath(brush, path);
        return bitmap;
    }

    private static float DigitHeight(FontStyle style)
    {
        using var reference = new GraphicsPath();
        reference.AddString("0", Family, (int)style, 100f, PointF.Empty, StringFormat.GenericTypographic);
        return reference.GetBounds().Height;
    }

    private static Color ColorFor(IconTone tone, bool lightTaskbar) => (tone, lightTaskbar) switch
    {
        (IconTone.Normal, false) => Color.White,
        (IconTone.Normal, true) => Color.FromArgb(28, 28, 28),
        (IconTone.Warm, false) => Color.FromArgb(255, 183, 77),
        (IconTone.Warm, true) => Color.FromArgb(214, 96, 0),
        (IconTone.Hot, false) => Color.FromArgb(255, 99, 99),
        (IconTone.Hot, true) => Color.FromArgb(198, 40, 40),
        (_, false) => Color.FromArgb(150, 150, 150),
        (_, true) => Color.FromArgb(120, 120, 120),
    };

    /// <summary>Small-icon size in physical pixels for the current DPI (16 at 100%, 24 at 150%, 32 at 200%).</summary>
    private static int TrayIconSize()
    {
        try
        {
            int size = GetSystemMetricsForDpi(SM_CXSMICON, GetDpiForSystem());
            return size > 0 ? size : SystemInformation.SmallIconSize.Width;
        }
        catch (EntryPointNotFoundException)
        {
            return SystemInformation.SmallIconSize.Width;
        }
    }

    private static bool TaskbarUsesLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is int v && v != 0;
    }

    private static FontFamily ResolveFont()
    {
        foreach (var name in PreferredFonts)
        {
            try
            {
                return new FontFamily(name);
            }
            catch (ArgumentException)
            {
                // not installed
            }
        }
        return FontFamily.GenericSansSerif;
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
