using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace FanControl.Tray.Ui;

/// <summary>A control that draws itself from a <see cref="FluentTheme"/> (see <see cref="FluentTheme.ApplyTo"/>).</summary>
internal interface IThemed
{
    void ApplyTheme(FluentTheme theme);
}

/// <summary>
/// Hiding controls in a way layout code can read: <see cref="Control.Visible"/> reads false for every control until its
/// window is shown, so a window couldn't measure its content before showing it.
/// </summary>
internal static class Collapse
{
    private static readonly ConditionalWeakTable<Control, object> Hidden = new();
    private static readonly object Marker = new();

    public static bool IsShown(this Control control) => !Hidden.TryGetValue(control, out _);

    public static void SetShown(this Control control, bool shown)
    {
        if (shown)
            Hidden.Remove(control);
        else
            Hidden.AddOrUpdate(control, Marker);
        control.Visible = shown;
        control.Parent?.PerformLayout();
    }
}

/// <summary>Base for the custom-drawn controls: double buffered, themed, DPI helper.</summary>
internal abstract class FluentControl : Control, IThemed
{
    private FluentTheme _theme = FluentTheme.Light;

    protected FluentControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = FluentTheme.Body;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public FluentTheme Theme
    {
        get => _theme;
        set { _theme = value; OnThemeChanged(); Invalidate(); }
    }

    void IThemed.ApplyTheme(FluentTheme theme) => Theme = theme;

    protected bool Hover { get; private set; }
    protected bool Pressed { get; private set; }

    protected virtual void OnThemeChanged() { }

    protected float S(float logicalPixels) => logicalPixels * DeviceDpi / 96f;

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Hover = false; Pressed = false; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        // Take focus first: a number box being edited commits its value before this control acts on it.
        if (TabStop && CanFocus && !ContainsFocus)
            Focus();
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            Pressed = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Pressed = false; Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>Rounded card (WinUI card background + stroke). Children with a transparent background show the card.</summary>
internal class CardPanel : Panel, IThemed
{
    private FluentTheme _theme = FluentTheme.Light;

    public CardPanel()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Padding = Padding.Empty;
    }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public FluentTheme Theme
    {
        get => _theme;
        set { _theme = value; Invalidate(true); }
    }

    public virtual void ApplyTheme(FluentTheme theme) => Theme = theme;

    protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.Clear(Parent?.BackColor ?? _theme.Background);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        float r = 6 * DeviceDpi / 96f;
        using var path = FluentTheme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), r);
        using var fill = new SolidBrush(_theme.Card);
        using var border = new Pen(_theme.CardBorder);
        g.FillPath(fill, path);
        g.DrawPath(border, path);
    }
}

/// <summary>A card of rows stacked top to bottom with a divider between them; its height follows the rows.</summary>
internal sealed class CardStack : CardPanel
{
    private readonly List<Control> _rows = [];

    public void AddRow(Control row)
    {
        _rows.Add(row);
        Controls.Add(row);
        PerformLayout();
    }

    public void RemoveRow(Control row)
    {
        _rows.Remove(row);
        Controls.Remove(row);
        PerformLayout();
    }

    private IEnumerable<Control> Shown => _rows.Where(r => r.IsShown());

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int y = 1;
        foreach (var row in Shown)
        {
            row.SetBounds(1, y, Math.Max(0, Width - 2), row.Height);
            y += row.Height;
        }
        int height = y + 1;
        if (Height != height)
            Height = height;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var divider = new Pen(Theme.Divider);
        foreach (var row in Shown.Skip(1))
            e.Graphics.DrawLine(divider, row.Left, row.Top, row.Right - 1, row.Top);
    }
}

/// <summary>Transparent row inside a <see cref="CardStack"/>: paints its own text over the card, lays out its children.</summary>
internal abstract class CardRow : Panel, IThemed
{
    private FluentTheme _theme = FluentTheme.Light;

    protected CardRow()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Font = FluentTheme.Body;
    }

    protected FluentTheme Theme => _theme;

    public virtual void ApplyTheme(FluentTheme theme)
    {
        _theme = theme;
        Invalidate();
    }

    protected int Px(float logical) => (int)MathF.Round(logical * DeviceDpi / 96f);
}

/// <summary>A setting: title (and optional caption under it) on the left, controls on the right.</summary>
internal sealed class SettingRow : CardRow
{
    private readonly Control[] _right;
    private readonly string _title;
    private string _caption = "";

    public SettingRow(string title, params Control[] right)
    {
        _title = title;
        _right = right;
        Controls.AddRange(right);
        Height = Px(44);
    }

    /// <summary>Caption shortened in the middle (paths) instead of at the end.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool PathCaption { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Caption
    {
        get => _caption;
        set
        {
            if (_caption == value)
                return;
            _caption = value;
            Height = Px(value.Length > 0 ? 56 : 44);
            Invalidate();
        }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_right is null)
            return; // the base constructor lays out before ours has run
        int x = Width - Px(12);
        for (int i = _right.Length - 1; i >= 0; i--)
        {
            var c = _right[i];
            if (!c.IsShown())
                continue;
            c.Location = new Point(x - c.Width, (Height - c.Height) / 2);
            x = c.Left - Px(8);
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_right is null)
            return;
        int left = Px(12);
        int right = _right.Where(c => c.IsShown()).Select(c => c.Left).DefaultIfEmpty(Width).Min() - Px(12);
        int titleHeight = FluentTheme.Body.Height, captionHeight = _caption.Length > 0 ? FluentTheme.Caption.Height : 0;
        int top = (Height - titleHeight - captionHeight) / 2;
        FluentTheme.DrawText(g, _title, FluentTheme.Body, new Rectangle(left, top, right - left, titleHeight), Enabled ? Theme.Text : Theme.TextTertiary);
        if (_caption.Length == 0)
            return;
        var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix
                    | (PathCaption ? TextFormatFlags.PathEllipsis : TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, _caption, FluentTheme.Caption, new Rectangle(left, top + titleHeight, right - left, captionHeight), Theme.TextSecondary, flags);
    }
}

public enum TextTone { Primary, Secondary, Tertiary, Accent, Success, Error }

/// <summary>A text item of a <see cref="ControlRow"/>; change it with <see cref="ControlRow.SetText"/>.</summary>
internal sealed class RowText(string text, TextTone tone = TextTone.Primary)
{
    public string Text { get; set; } = text;
    public TextTone Tone { get; set; } = tone;

    /// <summary>A unit after a value ("°C", "%").</summary>
    public static RowText Unit(string text) => new(text, TextTone.Secondary);
}

/// <summary>
/// A line of controls and short texts: a left group and a right group (right-aligned). When the row is too narrow the
/// right group moves to a second line. Items are controls, strings / <see cref="RowText"/>, or ints (extra gap in
/// logical pixels; 8 px otherwise).
/// </summary>
internal sealed class ControlRow : CardRow
{
    private readonly List<object> _left = [], _right = [];
    private readonly List<(RowText Text, Rectangle Bounds)> _texts = [];
    private readonly int _inset, _lineHeight;

    /// <param name="inset">Space left and right (logical px).</param>
    /// <param name="lineHeight">Height of one line (logical px).</param>
    public ControlRow(int inset = 12, int lineHeight = 48)
    {
        _inset = inset;
        _lineHeight = lineHeight;
        Height = Px(lineHeight);
    }

    public void AddLeft(params object[] items) => Add(_left, items);

    public void AddRight(params object[] items) => Add(_right, items);

    public void SetText(RowText item, string text, TextTone tone)
    {
        if (item.Text == text && item.Tone == tone)
            return;
        item.Text = text;
        item.Tone = tone;
        PerformLayout();
    }

    private void Add(List<object> group, object[] items)
    {
        foreach (var item in items)
        {
            object entry = item is string s ? new RowText(s) : item;
            group.Add(entry);
            if (entry is Control c)
                Controls.Add(c);
        }
        PerformLayout();
    }

    private static bool Shown(object item) => item switch
    {
        Control c => c.IsShown(),
        RowText t => t.Text.Length > 0,
        _ => true,
    };

    private int ItemWidth(object item) => item switch
    {
        Control c => c.Width,
        RowText t => FluentTheme.TextWidth(t.Text, Font),
        _ => 0,
    };

    /// <summary>Total width, and each shown item with its x offset from the group start.</summary>
    private (int Width, List<(object Item, int X)> Placed) Measure(List<object> group)
    {
        var placed = new List<(object, int)>();
        int x = 0, gap = 0;
        bool any = false;
        foreach (var item in group)
        {
            if (item is int extra)
            {
                gap += Px(extra);
                continue;
            }
            if (!Shown(item))
                continue;
            if (any)
                x += gap == 0 ? Px(8) : gap;
            placed.Add((item, x));
            x += ItemWidth(item);
            gap = 0;
            any = true;
        }
        return (x, placed);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int inset = Px(_inset), line = Px(_lineHeight);
        var (leftWidth, left) = Measure(_left);
        var (rightWidth, right) = Measure(_right);
        bool wrap = left.Count > 0 && right.Count > 0 && leftWidth + Px(24) + rightWidth > Width - 2 * inset;

        _texts.Clear();
        Place(left, inset, 0, line);
        if (wrap)
            Place(right, inset, line - Px(10), line);
        else
            Place(right, Width - inset - rightWidth, 0, line);

        int height = wrap ? 2 * line - Px(10) : line;
        if (Height != height)
            Height = height;
        Invalidate();
    }

    private void Place(List<(object Item, int X)> items, int x0, int top, int line)
    {
        foreach (var (item, x) in items)
        {
            if (item is Control c)
                c.Location = new Point(x0 + x, top + (line - c.Height) / 2);
            else if (item is RowText t)
                _texts.Add((t, new Rectangle(x0 + x, top, ItemWidth(t) + 1, line)));
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        foreach (var (text, bounds) in _texts)
        {
            Color color = text.Tone switch
            {
                TextTone.Secondary => Theme.TextSecondary,
                TextTone.Tertiary => Theme.TextTertiary,
                TextTone.Accent => Theme.Accent,
                TextTone.Success => Theme.Success,
                TextTone.Error => Theme.Error,
                _ => Enabled ? Theme.Text : Theme.TextTertiary,
            };
            FluentTheme.DrawText(e.Graphics, text.Text, Font, bounds, color);
        }
    }
}

/// <summary>WinUI ToggleSwitch: 40×20 track and knob.</summary>
internal sealed class ToggleSwitch : FluentControl
{
    private bool _checked;

    public ToggleSwitch()
    {
        Size = new Size(LogicalToDeviceUnits(42), LogicalToDeviceUnits(28));
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public event EventHandler? CheckedChanged;

    [DefaultValue(false)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value)
                return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Sets the state without raising <see cref="CheckedChanged"/> (status updates).</summary>
    public void SetSilently(bool value)
    {
        if (_checked == value)
            return;
        _checked = value;
        Invalidate();
    }

    protected override void OnClick(EventArgs e) { base.OnClick(e); if (Enabled) Checked = !Checked; }

    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space && Enabled) Checked = !Checked; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        var track = new RectangleF(S(1), (Height - S(20)) / 2f, S(40), S(20));
        using var path = FluentTheme.Rounded(track, track.Height / 2);
        float knob = Pressed || Hover ? S(14) : S(12);
        float cy = track.Y + track.Height / 2;

        if (_checked)
        {
            using var fill = new SolidBrush(Enabled ? Theme.Accent : Theme.Disabled);
            g.FillPath(fill, path);
            using var k = new SolidBrush(Theme.OnAccent);
            float cx = track.Right - S(10);
            g.FillEllipse(k, cx - knob / 2, cy - knob / 2, knob, knob);
        }
        else
        {
            using var outline = new Pen(Enabled ? Theme.TextSecondary : Theme.Disabled, S(1));
            g.DrawPath(outline, path);
            using var k = new SolidBrush(Enabled ? Theme.TextSecondary : Theme.Disabled);
            float cx = track.X + S(10);
            g.FillEllipse(k, cx - knob / 2, cy - knob / 2, knob, knob);
        }
    }
}

public enum InfoSeverity { Informational, Success, Warning, Error }

/// <summary>WinUI InfoBar: tinted rounded bar with a status icon, bold title and message.</summary>
internal sealed class InfoBar : FluentControl
{
    private InfoSeverity _severity;
    private string _title = "";
    private string _message = "";

    public InfoBar()
    {
        Height = LogicalToDeviceUnits(40);
        TabStop = false;
    }

    public void Show(InfoSeverity severity, string title, string message)
    {
        _severity = severity;
        _title = title;
        _message = message;
        this.SetShown(true);
        Invalidate();
    }

    public void Dismiss() => this.SetShown(false);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        var (bg, fg, glyph) = _severity switch
        {
            InfoSeverity.Error => (Theme.ErrorBackground, Theme.Error, "\uEA39"),
            InfoSeverity.Warning => (Theme.WarningBackground, Theme.Warning, "\uE7BA"),
            InfoSeverity.Success => (Theme.SuccessBackground, Theme.Success, "\uE930"),
            _ => (Theme.Card, Theme.Accent, "\uE946"),
        };
        using (var path = FluentTheme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(6)))
        using (var fill = new SolidBrush(bg))
        using (var border = new Pen(Theme.CardBorder))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        int x = (int)S(12);
        TextRenderer.DrawText(g, glyph, FluentTheme.Icon, new Rectangle(x, 0, (int)S(18), Height), fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        x += (int)S(28);
        int right = Width - (int)S(12);
        if (_title.Length > 0)
        {
            int w = Math.Min(FluentTheme.TextWidth(_title, FluentTheme.BodyStrong) + 1, right - x);
            FluentTheme.DrawText(g, _title, FluentTheme.BodyStrong, new Rectangle(x, 0, w, Height), Theme.Text);
            x += w + (int)S(8);
        }
        FluentTheme.DrawText(g, _message, FluentTheme.Body, new Rectangle(x, 0, right - x, Height), Theme.Text);
    }
}

/// <summary>WinUI Slider: rounded track (accent up to the value) and a ringed thumb. Drag, click or arrow keys.</summary>
internal sealed class FluentSlider : FluentControl
{
    private int _value;
    private bool _dragging;

    public FluentSlider()
    {
        Height = LogicalToDeviceUnits(24);
        TabStop = true;
    }

    public event EventHandler? ValueChanged;

    /// <summary>Raised when the user lets go (mouse up, or after a key press).</summary>
    public event EventHandler? ValueCommitted;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, 0, 100);
            if (v == _value)
                return;
            _value = v;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Distance from each end of the control to the end of the track.</summary>
    public int TrackInset => (int)S(10);

    public void SetSilently(int value)
    {
        int v = Math.Clamp(value, 0, 100);
        if (v == _value)
            return;
        _value = v;
        Invalidate();
    }

    private float TrackLeft => TrackInset;
    private float TrackRight => Width - TrackInset;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.Button != MouseButtons.Left)
            return;
        _dragging = true;
        Capture = true;
        Value = ValueAt(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
            Value = ValueAt(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging)
            return;
        _dragging = false;
        Capture = false;
        ValueCommitted?.Invoke(this, EventArgs.Empty);
    }

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int step = e.KeyCode switch { Keys.Left => -5, Keys.Right => 5, Keys.PageDown => -10, Keys.PageUp => 10, _ => 0 };
        if (step == 0 || !Enabled)
            return;
        Value += step;
        ValueCommitted?.Invoke(this, EventArgs.Empty);
    }

    private int ValueAt(int x) => (int)MathF.Round((x - TrackLeft) / Math.Max(1, TrackRight - TrackLeft) * 100);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        float h = S(4), y = Height / 2f;
        float tx = TrackLeft + (TrackRight - TrackLeft) * _value / 100f;
        Color active = Enabled ? Theme.Accent : Theme.Disabled;

        using (var trackPath = FluentTheme.Rounded(new RectangleF(TrackLeft, y - h / 2, TrackRight - TrackLeft, h), h / 2))
        using (var track = new SolidBrush(Enabled ? Theme.ControlStrong : Theme.Disabled))
            g.FillPath(track, trackPath);
        using (var fillPath = FluentTheme.Rounded(new RectangleF(TrackLeft, y - h / 2, Math.Max(h, tx - TrackLeft), h), h / 2))
        using (var fill = new SolidBrush(active))
            g.FillPath(fill, fillPath);

        float outer = S(18), inner = _dragging ? S(8) : Hover ? S(12) : S(10);
        using (var ring = new SolidBrush(Theme.ControlFill))
        using (var ringBorder = new Pen(Theme.ControlBorder, S(1)))
        {
            g.FillEllipse(ring, tx - outer / 2, y - outer / 2, outer, outer);
            g.DrawEllipse(ringBorder, tx - outer / 2, y - outer / 2, outer, outer);
        }
        using (var dot = new SolidBrush(active))
            g.FillEllipse(dot, tx - inner / 2, y - inner / 2, inner, inner);
    }
}

/// <summary>WinUI Button: rounded, control fill and stroke, optional icon glyph; Accent variant.</summary>
internal sealed class FluentButton : FluentControl
{
    public FluentButton(string text, string? glyph = null, bool accent = false)
    {
        Text = text;
        Glyph = glyph;
        IsAccent = accent;
        Cursor = Cursors.Hand;
        TabStop = true;
        int textWidth = FluentTheme.TextWidth(text, FluentTheme.Body);
        Size = new Size(textWidth + LogicalToDeviceUnits(glyph is null ? 24 : 46), LogicalToDeviceUnits(32));
    }

    public string? Glyph { get; }
    public bool IsAccent { get; }

    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        Color fill = IsAccent
            ? (Enabled ? (Pressed ? ControlPaint.Dark(Theme.Accent, 0.05f) : Hover ? ControlPaint.Light(Theme.Accent, 0.1f) : Theme.Accent) : Theme.Disabled)
            : Pressed ? Theme.ControlFillPressed : Hover && Enabled ? Theme.ControlFillHover : Theme.ControlFill;
        Color text = IsAccent ? (Enabled ? Theme.OnAccent : Theme.TextTertiary) : Enabled ? Theme.Text : Theme.TextTertiary;
        using (var path = FluentTheme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(4)))
        using (var brush = new SolidBrush(fill))
        using (var border = new Pen(IsAccent ? fill : Theme.ControlBorder))
        {
            g.FillPath(brush, path);
            g.DrawPath(border, path);
        }

        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        int textWidth = FluentTheme.TextWidth(Text, Font);
        int iconWidth = Glyph is null ? 0 : (int)S(22);
        int x = (Width - textWidth - iconWidth) / 2;
        if (Glyph is not null)
            TextRenderer.DrawText(g, Glyph, FluentTheme.IconSmall, new Rectangle(x, 0, (int)S(16), Height), text, flags);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x + iconWidth, 0, textWidth + 2, Height), text, flags);
    }
}

/// <summary>WinUI CheckBox: 20 px rounded box, accent fill with a checkmark when checked.</summary>
internal sealed class FluentCheckBox : FluentControl
{
    private bool _checked;

    public FluentCheckBox(string text)
    {
        Text = text;
        Cursor = Cursors.Hand;
        TabStop = true;
        Size = new Size(FluentTheme.TextWidth(text, FluentTheme.Body) + LogicalToDeviceUnits(30), LogicalToDeviceUnits(24));
    }

    public event EventHandler? CheckedChanged;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value)
                return;
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetSilently(bool value)
    {
        if (_checked == value)
            return;
        _checked = value;
        Invalidate();
    }

    protected override void OnClick(EventArgs e) { base.OnClick(e); if (Enabled) Checked = !Checked; }

    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space && Enabled) Checked = !Checked; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        float d = S(20), y = (Height - d) / 2f;
        var box = new RectangleF(S(1), y, d, d);
        using var path = FluentTheme.Rounded(box, S(4));
        if (_checked)
        {
            using var fill = new SolidBrush(Enabled ? Theme.Accent : Theme.Disabled);
            g.FillPath(fill, path);
            TextRenderer.DrawText(g, "\uE73E", FluentTheme.IconSmall, Rectangle.Round(box), Theme.OnAccent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        else
        {
            using var fill = new SolidBrush(Theme.ControlFill);
            using var border = new Pen(Enabled ? Theme.ControlStrong : Theme.Disabled, S(1));
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }
        FluentTheme.DrawText(g, Text, Font, new Rectangle((int)(box.Right + S(8)), 0, Width - (int)(box.Right + S(8)), Height),
            Enabled ? Theme.Text : Theme.TextTertiary);
    }
}

/// <summary>WinUI subtle icon button: just the glyph, a rounded fill on hover. Give it a tooltip (no label).</summary>
internal sealed class IconButton : FluentControl
{
    public IconButton(string glyph, string accessibleName)
    {
        Glyph = glyph;
        AccessibleName = accessibleName;
        Cursor = Cursors.Hand;
        TabStop = true;
        Size = new Size(LogicalToDeviceUnits(32), LogicalToDeviceUnits(32));
    }

    public string Glyph { get; }

    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode is Keys.Space or Keys.Enter) OnClick(EventArgs.Empty); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        if ((Hover || Pressed) && Enabled)
        {
            using var path = FluentTheme.Rounded(new RectangleF(0, 0, Width, Height), S(4));
            using var fill = new SolidBrush(Pressed ? Theme.SubtleFill : Theme.SubtleFillHover);
            g.FillPath(fill, path);
        }
        TextRenderer.DrawText(g, Glyph, FluentTheme.Icon, ClientRectangle, Enabled ? Theme.Text : Theme.TextTertiary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
