using System.ComponentModel;
using System.Globalization;

namespace FanControl.Tray.Ui;

/// <summary>
/// WinUI NumberBox (compact spin): rounded box with an editable value and up/down chevrons. The value is committed
/// on Enter, focus loss, the chevrons, arrow keys or the mouse wheel (only while focused; otherwise the wheel scrolls
/// the page); invalid text reverts.
/// </summary>
internal sealed class FluentNumberBox : FluentControl
{
    private readonly TextBox _text = new() { BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Left };
    private double _value;

    public FluentNumberBox()
    {
        Size = new Size(LogicalToDeviceUnits(76), LogicalToDeviceUnits(32));
        _text.Font = FluentTheme.Body;
        Controls.Add(_text);
        _text.KeyDown += (_, e) =>
        {
            switch (e.KeyCode)
            {
                case Keys.Enter:
                    Commit();
                    e.SuppressKeyPress = true;
                    break;
                case Keys.Up:
                    Step(+1);
                    e.Handled = true;
                    break;
                case Keys.Down:
                    Step(-1);
                    e.Handled = true;
                    break;
                case Keys.Escape:
                    ShowValue();
                    break;
            }
        };
        _text.LostFocus += (_, _) => { Commit(); Invalidate(); };
        _text.GotFocus += (_, _) => Invalidate();
        _text.MouseWheel += (_, e) => Wheel(e);
        OnThemeChanged();
    }

    /// <summary>Raised when the user commits a new value.</summary>
    public event EventHandler? ValueChanged;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Minimum { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Maximum { get; set; } = 100;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double SmallChange { get; set; } = 1;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int DecimalPlaces { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public double Value => _value;

    /// <summary>
    /// Sets the value without raising <see cref="ValueChanged"/> (model → view). The text is replaced even while focused:
    /// keeping stale text would commit it later to whatever the box shows by then (e.g. another fan's value).
    /// </summary>
    public void SetSilently(double value)
    {
        _value = Math.Clamp(value, Minimum, Math.Max(Minimum, Maximum));
        ShowValue();
    }

    /// <summary>Clicking the box (outside the chevrons) puts the caret in the text.</summary>
    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        _text.Focus();
    }

    protected override void OnThemeChanged()
    {
        _text.BackColor = Theme.ControlFill;
        _text.ForeColor = Theme.Text;
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        _text.Enabled = Enabled;
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int left = LogicalToDeviceUnits(10);
        _text.SetBounds(left, (Height - _text.PreferredHeight) / 2 + 1, Width - left - LogicalToDeviceUnits(28), _text.PreferredHeight);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.X < Width - S(26))
            return;
        Step(e.Y < Height / 2 ? +1 : -1);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Wheel(e);
    }

    /// <summary>Steps the value only while focused and marks the wheel handled, so the page doesn't scroll as well.</summary>
    private void Wheel(MouseEventArgs e)
    {
        if (!_text.Focused || !Enabled)
            return; // unhandled: Windows passes it on to the page
        Step(Math.Sign(e.Delta));
        if (e is HandledMouseEventArgs handled)
            handled.Handled = true;
    }

    private void Step(int direction)
    {
        if (!Enabled)
            return;
        Commit();
        SetAndRaise(_value + direction * SmallChange);
    }

    private void Commit()
    {
        if (double.TryParse(_text.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double v) && !double.IsNaN(v))
            SetAndRaise(v);
        else
            ShowValue();
    }

    private void SetAndRaise(double value)
    {
        double v = Math.Round(Math.Clamp(value, Minimum, Math.Max(Minimum, Maximum)), DecimalPlaces);
        bool changed = v != _value;
        _value = v;
        ShowValue();
        if (changed)
            ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowValue()
    {
        string text = _value.ToString("F" + DecimalPlaces, CultureInfo.CurrentCulture);
        if (_text.Text != text)
            _text.Text = text;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        using (var path = FluentTheme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(4)))
        using (var fill = new SolidBrush(Theme.ControlFill))
        using (var border = new Pen(Theme.ControlBorder))
        {
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }
        if (_text.Focused)
        {
            using var underline = new Pen(Theme.Accent, S(2));
            g.DrawLine(underline, S(4), Height - S(1), Width - S(4), Height - S(1));
        }
        Color glyph = Enabled ? Theme.TextSecondary : Theme.TextTertiary;
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
        int x = Width - (int)S(24);
        TextRenderer.DrawText(g, "\uE70E", FluentTheme.IconTiny, new Rectangle(x, (int)S(3), (int)S(18), Height / 2 - (int)S(3)), glyph, flags);
        TextRenderer.DrawText(g, "\uE70D", FluentTheme.IconTiny, new Rectangle(x, Height / 2, (int)S(18), Height / 2 - (int)S(3)), glyph, flags);
    }
}

/// <summary>Segmented selector: text items in a rounded track, the selected one raised. Click or Left/Right.</summary>
internal sealed class SelectorBar : FluentControl
{
    private readonly List<string> _items = [];
    private int _selected = -1;

    public SelectorBar()
    {
        Height = LogicalToDeviceUnits(32);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public event EventHandler? SelectionChanged;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            int v = _items.Count == 0 ? -1 : Math.Clamp(value, 0, _items.Count - 1);
            if (v == _selected)
                return;
            _selected = v;
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetItems(IEnumerable<string> items)
    {
        _items.Clear();
        _items.AddRange(items);
        _selected = _items.Count > 0 ? 0 : -1;
        Width = ItemRects().Select(r => r.Right).DefaultIfEmpty(0).Max() + LogicalToDeviceUnits(3);
        Invalidate();
    }

    private List<Rectangle> ItemRects()
    {
        var rects = new List<Rectangle>();
        int x = LogicalToDeviceUnits(3), pad = LogicalToDeviceUnits(14), inset = LogicalToDeviceUnits(3);
        foreach (var item in _items)
        {
            int w = Math.Max(FluentTheme.TextWidth(item, FluentTheme.Body) + 2 * pad, LogicalToDeviceUnits(56));
            rects.Add(new Rectangle(x, inset, w, Height - 2 * inset));
            x += w;
        }
        return rects;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        int hit = ItemRects().FindIndex(r => r.Contains(e.Location));
        if (hit >= 0 && e.Button == MouseButtons.Left)
            SelectedIndex = hit;
    }

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Left)
            SelectedIndex--;
        else if (e.KeyCode == Keys.Right)
            SelectedIndex++;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        using (var track = FluentTheme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(5)))
        using (var fill = new SolidBrush(Theme.SubtleFill))
            g.FillPath(fill, track);
        var rects = ItemRects();
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            bool selected = i == _selected;
            if (selected)
            {
                using var path = FluentTheme.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), S(4));
                using var fill = new SolidBrush(Theme.ControlFill);
                using var border = new Pen(Focused ? Theme.Accent : Theme.ControlBorder);
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }
            FluentTheme.DrawText(g, _items[i], selected ? FluentTheme.BodyStrong : FluentTheme.Body, r,
                selected ? Theme.Text : Theme.TextSecondary, TextFormatFlags.HorizontalCenter);
        }
    }
}
