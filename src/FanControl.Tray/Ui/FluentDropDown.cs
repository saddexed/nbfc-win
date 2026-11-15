using System.ComponentModel;
using System.Runtime.InteropServices;
using FanControl.Presentation;

namespace FanControl.Tray.Ui;

/// <summary>
/// WinUI ComboBox look: rounded button showing the selected item and a chevron; clicking opens a themed list.
/// The list only draws the rows in view, so a long catalogue (256 configs) opens instantly; lists longer than
/// <see cref="FilterFrom"/> items get a filter box.
/// </summary>
internal sealed class FluentDropDown : FluentControl
{
    private const int FilterFrom = 12;

    private readonly DropDownList _list = new();
    private readonly ToolStripControlHost _host;
    private readonly ToolStripDropDown _popup = new() { Padding = Padding.Empty, AutoClose = true };
    private readonly List<string> _items = [];
    private string? _selected;

    public FluentDropDown()
    {
        Size = new Size(LogicalToDeviceUnits(300), LogicalToDeviceUnits(32));
        Cursor = Cursors.Hand;
        TabStop = true;
        _host = new ToolStripControlHost(_list) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false };
        _popup.Items.Add(_host);
        _popup.Renderer = new BorderlessRenderer();
        _popup.HandleCreated += (_, _) => RoundCorners(_popup.Handle);
        _popup.Opened += (_, _) => _list.FocusInput();
        _popup.Closed += (_, _) => { DroppedDown = false; Invalidate(); };
        _list.Picked += item =>
        {
            _popup.Close(ToolStripDropDownCloseReason.ItemClicked);
            _selected = item;
            Invalidate();
            SelectionCommitted?.Invoke(this, EventArgs.Empty);
        };
        _list.Cancelled += () => _popup.Close(ToolStripDropDownCloseReason.Keyboard);
    }

    /// <summary>Raised when the user picks an item.</summary>
    public event EventHandler? SelectionCommitted;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Placeholder { get; set; } = "";

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool DroppedDown { get; private set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? SelectedItem
    {
        get => _selected;
        set { _selected = value; Invalidate(); }
    }

    public IReadOnlyList<string> Items => _items;

    public void SetItems(IEnumerable<string> items)
    {
        _items.Clear();
        _items.AddRange(items);
    }

    public void AddItem(string item)
    {
        if (!_items.Contains(item, StringComparer.OrdinalIgnoreCase))
            _items.Add(item);
    }

    protected override void OnThemeChanged() => _list.Theme = Theme;

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Open();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter or Keys.F4 || (e.Alt && e.KeyCode == Keys.Down))
            Open();
    }

    private void Open()
    {
        if (!Enabled || _items.Count == 0)
            return;
        _list.Font = Font;
        _list.Show(_items, _selected, filterable: _items.Count > FilterFrom, minWidth: Width,
            maxHeight: Screen.FromControl(this).WorkingArea.Height / 2);
        _host.Size = _list.Size;
        DroppedDown = true;
        Invalidate();
        _popup.Show(this, new Point(0, Height + LogicalToDeviceUnits(2)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        Color fill = DroppedDown || Pressed ? Theme.ControlFillPressed : Hover ? Theme.ControlFillHover : Theme.ControlFill;
        using (var path = FluentTheme.Rounded(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), S(4)))
        using (var brush = new SolidBrush(fill))
        using (var border = new Pen(Theme.ControlBorder))
        {
            g.FillPath(brush, path);
            g.DrawPath(border, path);
        }
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        bool empty = string.IsNullOrEmpty(_selected);
        TextRenderer.DrawText(g, empty ? Placeholder : _selected, Font,
            new Rectangle((int)S(11), 0, Width - (int)S(44), Height), !Enabled || empty ? Theme.TextTertiary : Theme.Text, flags);
        TextRenderer.DrawText(g, "\uE70D", FluentTheme.IconSmall, new Rectangle(Width - (int)S(30), 0, (int)S(16), Height),
            Enabled ? Theme.TextSecondary : Theme.TextTertiary, flags);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _popup.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>Windows 11 rounded popup corners (the system draws the border); ignored on Windows 10.</summary>
    private static void RoundCorners(nint handle)
    {
        int round = DwmwcpRoundSmall;
        DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref round, sizeof(int));
    }

    internal static bool HasRoundedPopups => Environment.OSVersion.Version.Build >= 22000;

    private const int DwmwaWindowCornerPreference = 33, DwmwcpRoundSmall = 3;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    private sealed class BorderlessRenderer : ToolStripRenderer
    {
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
    }
}

/// <summary>
/// The open list of a <see cref="FluentDropDown"/>: optional filter box, rows (only the visible ones are drawn),
/// thin scrollbar. Mouse, wheel, arrows, Page Up/Down, Home/End, Enter, Escape.
/// </summary>
internal sealed class DropDownList : Control
{
    private const int MaxRows = 10;

    private readonly TextBox _filter = new() { BorderStyle = BorderStyle.None, PlaceholderText = "Search" };
    private List<string> _all = [];
    private List<string> _rows = [];
    private string? _selected;
    private int _top;
    private int _highlight = -1;
    private bool _filterable;
    private bool _draggingThumb;
    private int _dragOffset;
    private FluentTheme _theme = FluentTheme.Light;

    public DropDownList()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        _filter.TextChanged += (_, _) => ApplyFilter();
        _filter.KeyDown += (_, e) => e.Handled = e.SuppressKeyPress = HandleKey(e.KeyCode);
        Controls.Add(_filter);
    }

    public event Action<string>? Picked;
    public event Action? Cancelled;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public FluentTheme Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            BackColor = value.Card;
            _filter.BackColor = value.ControlFill;
            _filter.ForeColor = value.Text;
            Invalidate();
        }
    }

    private int RowHeight => S(32);
    private int Inset => S(4);
    private int FilterHeight => _filterable ? S(40) : 0;
    private int ListTop => Inset + FilterHeight;
    private int VisibleRows => Math.Max(1, (Height - ListTop - Inset) / RowHeight);
    private int MaxTop => Math.Max(0, _rows.Count - VisibleRows);

    private int S(int logical) => LogicalToDeviceUnits(logical);

    /// <summary>Prepares the list for opening: sizes it and scrolls the selected item into view.</summary>
    public void Show(IReadOnlyList<string> items, string? selected, bool filterable, int minWidth, int maxHeight)
    {
        _all = [.. items];
        _selected = selected;
        _filterable = filterable;
        _filter.Visible = filterable;
        _filter.Font = Font;
        _filter.Text = "";
        _rows = [.. _all];

        int textWidth = _all.Count == 0 ? 0 : _all.Max(i => TextRenderer.MeasureText(i, Font).Width);
        int width = Math.Clamp(textWidth + S(56), minWidth, Math.Max(minWidth, S(520)));
        int rows = Math.Min(MaxRows, Math.Max(1, _all.Count));
        int height = Math.Min(2 * Inset + FilterHeight + rows * RowHeight, Math.Max(maxHeight, 2 * Inset + FilterHeight + 3 * RowHeight));
        Size = new Size(width, height);

        _highlight = _rows.FindIndex(r => string.Equals(r, selected, StringComparison.OrdinalIgnoreCase));
        _top = Math.Clamp(_highlight - VisibleRows / 2, 0, MaxTop);
        LayoutFilter();
        Invalidate();
    }

    public void FocusInput()
    {
        if (_filterable)
            _filter.Focus();
        else
            Focus();
    }

    private void ApplyFilter()
    {
        _rows = ListFilter.Apply(_all, _filter.Text);
        _highlight = _rows.Count > 0 ? 0 : -1;
        _top = 0;
        Invalidate();
    }

    private void LayoutFilter()
    {
        if (!_filterable)
            return;
        int left = Inset + S(12);
        int boxTop = Inset + S(4), boxHeight = S(32);
        _filter.SetBounds(left, boxTop + (boxHeight - _filter.PreferredHeight) / 2 + 1, Width - left - Inset - S(12), _filter.PreferredHeight);
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End or Keys.Enter or Keys.Escape
        || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        e.Handled = HandleKey(e.KeyCode);
    }

    private bool HandleKey(Keys key)
    {
        int page = Math.Max(1, VisibleRows - 1);
        int target = key switch
        {
            Keys.Down => _highlight + 1,
            Keys.Up => _highlight - 1,
            Keys.PageDown => _highlight + page,
            Keys.PageUp => _highlight - page,
            Keys.End when !_filterable => _rows.Count - 1,
            Keys.Home when !_filterable => 0,
            _ => int.MinValue,
        };
        if (target != int.MinValue)
        {
            if (_rows.Count > 0)
            {
                _highlight = Math.Clamp(target, 0, _rows.Count - 1);
                ScrollIntoView(_highlight);
            }
            return true;
        }
        switch (key)
        {
            case Keys.Enter:
                if (_highlight >= 0 && _highlight < _rows.Count)
                    Picked?.Invoke(_rows[_highlight]);
                return true;
            case Keys.Escape:
                Cancelled?.Invoke();
                return true;
            default:
                return false;
        }
    }

    private void ScrollIntoView(int index)
    {
        if (index < _top)
            _top = index;
        else if (index >= _top + VisibleRows)
            _top = index - VisibleRows + 1;
        _top = Math.Clamp(_top, 0, MaxTop);
        Invalidate();
    }

    private int RowAt(Point p)
    {
        if (p.Y < ListTop || p.X >= ScrollbarLeft)
            return -1;
        int row = _top + (p.Y - ListTop) / RowHeight;
        return row < _rows.Count && row < _top + VisibleRows ? row : -1;
    }

    // Scrollbar: a strip on the right; only when the rows don't fit.
    private bool HasScrollbar => _rows.Count > VisibleRows;
    private int ScrollbarLeft => HasScrollbar ? Width - Inset - S(10) : Width;

    private Rectangle ThumbRect()
    {
        int trackTop = ListTop + S(2), trackHeight = Height - ListTop - Inset - S(4);
        int thumbHeight = Math.Max(S(24), trackHeight * VisibleRows / Math.Max(1, _rows.Count));
        int y = trackTop + (MaxTop == 0 ? 0 : (trackHeight - thumbHeight) * _top / MaxTop);
        return new Rectangle(Width - Inset - S(8), y, S(6), thumbHeight);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _top = Math.Clamp(_top - Math.Sign(e.Delta) * 3, 0, MaxTop);
        _highlight = RowAt(e.Location) is var hit and >= 0 ? hit : _highlight;
        Invalidate();
        if (e is HandledMouseEventArgs handled)
            handled.Handled = true;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !HasScrollbar || e.X < ScrollbarLeft)
            return;
        var thumb = ThumbRect();
        if (thumb.Contains(e.Location) || (e.Y >= thumb.Top && e.Y <= thumb.Bottom))
        {
            _draggingThumb = true;
            _dragOffset = e.Y - thumb.Top;
            Capture = true;
        }
        else
        {
            // Click on the track: page towards the click.
            int page = Math.Max(1, VisibleRows - 1);
            _top = Math.Clamp(_top + (e.Y < thumb.Top ? -page : page), 0, MaxTop);
            Invalidate();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_draggingThumb)
        {
            var thumb = ThumbRect();
            int trackTop = ListTop + S(2), trackHeight = Height - ListTop - Inset - S(4);
            int range = Math.Max(1, trackHeight - thumb.Height);
            _top = Math.Clamp((int)Math.Round((double)(e.Y - _dragOffset - trackTop) * MaxTop / range), 0, MaxTop);
            Invalidate();
            return;
        }
        int hit = RowAt(e.Location);
        if (hit >= 0 && hit != _highlight)
        {
            _highlight = hit;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_draggingThumb)
        {
            _draggingThumb = false;
            Capture = false;
            return;
        }
        if (e.Button == MouseButtons.Left && RowAt(e.Location) is var hit and >= 0)
            Picked?.Invoke(_rows[hit]);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        g.Clear(_theme.Card);
        if (!FluentDropDown.HasRoundedPopups)
        {
            using var border = new Pen(_theme.CardBorder);
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        if (_filterable)
        {
            var box = new RectangleF(Inset + 0.5f, Inset + S(4) + 0.5f, Width - 2 * Inset - 1, S(32) - 1);
            using var path = FluentTheme.Rounded(box, S(4));
            using var fill = new SolidBrush(_theme.ControlFill);
            using var stroke = new Pen(_theme.ControlBorder);
            g.FillPath(fill, path);
            g.DrawPath(stroke, path);
            using var underline = new Pen(_theme.Accent, S(2));
            g.DrawLine(underline, box.Left + S(4), box.Bottom - S(1) + 0.5f, box.Right - S(4), box.Bottom - S(1) + 0.5f);
        }

        int rowRight = HasScrollbar ? ScrollbarLeft : Width - Inset;
        int last = Math.Min(_rows.Count, _top + VisibleRows);
        for (int i = _top; i < last; i++)
        {
            var r = new Rectangle(Inset, ListTop + (i - _top) * RowHeight, rowRight - Inset, RowHeight);
            bool selected = string.Equals(_rows[i], _selected, StringComparison.OrdinalIgnoreCase);
            if (selected || i == _highlight)
            {
                using var path = FluentTheme.Rounded(new RectangleF(r.X, r.Y + S(2), r.Width, r.Height - S(4)), S(4));
                using var fill = new SolidBrush(i == _highlight ? _theme.SubtleFill : _theme.SubtleFillHover);
                g.FillPath(fill, path);
            }
            if (selected)
            {
                float pill = S(16);
                using var path = FluentTheme.Rounded(new RectangleF(r.X, r.Y + (r.Height - pill) / 2, S(3), pill), S(3) / 2f);
                using var accent = new SolidBrush(_theme.Accent);
                g.FillPath(accent, path);
            }
            TextRenderer.DrawText(g, _rows[i], Font, new Rectangle(r.X + S(12), r.Y, r.Width - S(20), r.Height), _theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        if (_rows.Count == 0)
        {
            TextRenderer.DrawText(g, "No matches", Font, new Rectangle(Inset + S(12), ListTop, Width, RowHeight), _theme.TextTertiary,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        if (HasScrollbar)
        {
            var thumb = ThumbRect();
            using var path = FluentTheme.Rounded(thumb, thumb.Width / 2f);
            using var fill = new SolidBrush(_theme.ControlStrong);
            g.FillPath(fill, path);
        }
    }
}
