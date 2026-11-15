namespace FanControl.Tray.Ui;

/// <summary>
/// The window's top bar: tabs (the selected one with an accent underline) or, on a sub-page, a back arrow and the
/// page title. Mouse, Left/Right between tabs, Backspace / Alt+Left for back.
/// </summary>
internal sealed class NavBar : FluentControl
{
    private readonly string[] _tabs;
    private int _selected;
    private int _hover = -1;
    private string? _title;

    public NavBar(params string[] tabs)
    {
        _tabs = tabs;
        Height = LogicalToDeviceUnits(44);
        TabStop = true;
        Cursor = Cursors.Hand;
    }

    public event Action<int>? TabClicked;
    public event Action? BackClicked;

    /// <summary>Shows the tabs with <paramref name="index"/> selected.</summary>
    public void ShowTabs(int index)
    {
        _selected = index;
        _title = null;
        Invalidate();
    }

    /// <summary>Shows a back arrow and <paramref name="title"/> instead of the tabs.</summary>
    public void ShowBack(string title)
    {
        _title = title;
        Invalidate();
    }

    private int Inset => LogicalToDeviceUnits(12);

    private List<Rectangle> TabRects()
    {
        var rects = new List<Rectangle>();
        int x = Inset - LogicalToDeviceUnits(10), pad = LogicalToDeviceUnits(10);
        for (int i = 0; i < _tabs.Length; i++)
        {
            int w = FluentTheme.TextWidth(_tabs[i], FluentTheme.BodyStrong) + 2 * pad;
            rects.Add(new Rectangle(x, LogicalToDeviceUnits(6), w, Height - LogicalToDeviceUnits(10)));
            x += w;
        }
        return rects;
    }

    private Rectangle BackRect => new(Inset - LogicalToDeviceUnits(6), LogicalToDeviceUnits(6), LogicalToDeviceUnits(32), Height - LogicalToDeviceUnits(12));

    private int HitTest(Point p) => _title is not null
        ? (BackRect.Contains(p) ? 0 : -1)
        : TabRects().FindIndex(r => r.Contains(p));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = HitTest(e.Location);
        if (hit != _hover)
        {
            _hover = hit;
            Invalidate();
        }
        Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = -1;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        int hit = HitTest(e.Location);
        if (hit < 0)
            return;
        if (_title is not null)
            BackClicked?.Invoke();
        else
            TabClicked?.Invoke(hit);
    }

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_title is not null)
        {
            if (e.KeyCode is Keys.Back or Keys.Enter or Keys.Space || (e.Alt && e.KeyCode == Keys.Left))
                BackClicked?.Invoke();
            return;
        }
        if (e.KeyCode == Keys.Left && _selected > 0)
            TabClicked?.Invoke(_selected - 1);
        else if (e.KeyCode == Keys.Right && _selected < _tabs.Length - 1)
            TabClicked?.Invoke(_selected + 1);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        if (_title is not null)
        {
            var back = BackRect;
            if (_hover == 0)
            {
                using var path = FluentTheme.Rounded(back, S(4));
                using var fill = new SolidBrush(Theme.SubtleFillHover);
                g.FillPath(fill, path);
            }
            TextRenderer.DrawText(g, "\uE72B", FluentTheme.Icon, back, Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            FluentTheme.DrawText(g, _title, FluentTheme.BodyStrong, new Rectangle(back.Right + LogicalToDeviceUnits(8), 0, Width - back.Right, Height), Theme.Text);
            return;
        }

        var rects = TabRects();
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            bool selected = i == _selected;
            if (i == _hover && !selected)
            {
                using var path = FluentTheme.Rounded(r, S(4));
                using var fill = new SolidBrush(Theme.SubtleFillHover);
                g.FillPath(fill, path);
            }
            FluentTheme.DrawText(g, _tabs[i], selected ? FluentTheme.BodyStrong : FluentTheme.Body, r,
                selected ? Theme.Text : Theme.TextSecondary, TextFormatFlags.HorizontalCenter);
            if (!selected)
                continue;
            float w = S(16), h = S(3);
            using var pill = FluentTheme.Rounded(new RectangleF(r.X + (r.Width - w) / 2, r.Bottom - h, w, h), h / 2);
            using var accent = new SolidBrush(Theme.Accent);
            g.FillPath(accent, pill);
        }
        if (Focused && ShowFocusCues && _selected < rects.Count)
        {
            using var focus = new Pen(Color.FromArgb(0x60, Theme.Text)) { DashPattern = [2, 2] };
            var r = rects[_selected];
            g.DrawRectangle(focus, r.X, r.Y, r.Width - 1, r.Height - 1);
        }
    }
}
