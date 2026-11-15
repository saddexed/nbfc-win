using System.ComponentModel;

namespace FanControl.Tray.Ui;

/// <summary>WinUI TextBox: rounded box around a borderless text box, accent underline while focused, placeholder.</summary>
internal sealed class FluentTextBox : FluentControl
{
    private readonly TextBox _text = new() { BorderStyle = BorderStyle.None };
    private bool _silent;

    public FluentTextBox(int logicalWidth = 220, string placeholder = "")
    {
        Size = new Size(LogicalToDeviceUnits(logicalWidth), LogicalToDeviceUnits(32));
        _text.Font = FluentTheme.Body;
        _text.PlaceholderText = placeholder;
        Controls.Add(_text);
        _text.TextChanged += (_, _) => { if (!_silent) ValueChanged?.Invoke(this, EventArgs.Empty); };
        _text.GotFocus += (_, _) => Invalidate();
        _text.LostFocus += (_, _) => Invalidate();
        OnThemeChanged();
    }

    /// <summary>Raised as the user types.</summary>
    public event EventHandler? ValueChanged;

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Value => _text.Text;

    public void SetSilently(string value)
    {
        if (_text.Text == value)
            return;
        _silent = true;
        _text.Text = value;
        _silent = false;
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

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        _text.Focus();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int left = LogicalToDeviceUnits(10);
        _text.SetBounds(left, (Height - _text.PreferredHeight) / 2 + 1, Width - 2 * left, _text.PreferredHeight);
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
    }
}

/// <summary>A section title between cards (painted, on the window background).</summary>
internal sealed class SectionHeader : CardRow
{
    private readonly string _text;

    public SectionHeader(string text)
    {
        _text = text;
        Height = Px(24);
    }

    protected override void OnPaint(PaintEventArgs e) =>
        FluentTheme.DrawText(e.Graphics, _text, FluentTheme.BodyStrong, new Rectangle(Px(2), 0, Width - Px(4), Height), Theme.Text);
}

/// <summary>A column of a <see cref="GridRow{T}"/>: header, how to show an item's value, how to set it (false: invalid).</summary>
internal sealed record GridColumn<T>(string Header, Func<T, object?> Get, Func<T, object?, bool> Set, string[]? Choices = null,
    bool Check = false, float Weight = 1);

/// <summary>
/// An editable table inside a card: a title with Add/Remove, and a grid bound to a list of items. Each edit is parsed
/// into the item; an invalid value is marked and the item keeps its old value. The row's height follows the item count.
/// </summary>
internal sealed class GridRow<T> : CardRow where T : class
{
    private const int MaxVisibleRows = 8;

    private readonly string _title;
    private readonly IReadOnlyList<GridColumn<T>> _columns;
    private readonly Func<T> _create;
    private readonly DataGridView _grid = new()
    {
        BorderStyle = BorderStyle.None,
        RowHeadersVisible = false,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        AllowUserToResizeColumns = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        EnableHeadersVisualStyles = false,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
        ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None,
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
        EditMode = DataGridViewEditMode.EditOnEnter,
        MultiSelect = false,
        SelectionMode = DataGridViewSelectionMode.CellSelect,
        ScrollBars = ScrollBars.Vertical,
    };
    private readonly FluentButton _add = new("Add", "\uE710");
    private readonly FluentButton _remove = new("Remove", "\uE74D");
    private List<T> _items = [];
    private bool _filling;

    public GridRow(string title, IReadOnlyList<GridColumn<T>> columns, Func<T> create)
    {
        _title = title;
        _columns = columns;
        _create = create;
        _grid.Font = FluentTheme.Body;
        _grid.ColumnHeadersHeight = Px(30);
        _grid.RowTemplate.Height = Px(30);
        foreach (var c in columns)
        {
            DataGridViewColumn column = c.Check
                ? new DataGridViewCheckBoxColumn()
                : c.Choices is { } choices
                    ? new DataGridViewComboBoxColumn { DataSource = choices, FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing }
                    : new DataGridViewTextBoxColumn();
            column.HeaderText = c.Header;
            column.FillWeight = c.Weight * 100;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(column);
        }
        Controls.AddRange([_grid, _add, _remove]);

        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell)
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) => OnCellChanged(e.RowIndex, e.ColumnIndex);
        _grid.DataError += (_, e) => e.ThrowException = false;
        _add.Click += (_, _) =>
        {
            _items.Add(_create());
            Fill();
            Changed?.Invoke(this, EventArgs.Empty);
        };
        _remove.Click += (_, _) =>
        {
            if (_grid.CurrentCell?.RowIndex is { } row && row >= 0 && row < _items.Count)
            {
                _items.RemoveAt(row);
                Fill();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    /// <summary>Raised after an item was added, removed or changed.</summary>
    public event EventHandler? Changed;

    public void Bind(List<T> items)
    {
        _items = items;
        Fill();
    }

    private void Fill()
    {
        _filling = true;
        _grid.Rows.Clear();
        foreach (var item in _items)
        {
            int index = _grid.Rows.Add(_columns.Select(c => c.Get(item) ?? "").ToArray());
            _grid.Rows[index].Tag = item;
        }
        _filling = false;
        _remove.Enabled = _items.Count > 0;
        Height = Px(48) + _grid.ColumnHeadersHeight + Math.Clamp(_items.Count, 1, MaxVisibleRows) * _grid.RowTemplate.Height + Px(10);
        PerformLayout();
    }

    private void OnCellChanged(int row, int column)
    {
        if (_filling || row < 0 || column < 0 || _grid.Rows[row].Tag is not T item)
            return;
        var cell = _grid.Rows[row].Cells[column];
        var spec = _columns[column];
        if (spec.Set(item, cell.Value))
        {
            cell.ErrorText = "";
            Changed?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            cell.ErrorText = "Invalid value";
            _filling = true;
            cell.Value = spec.Get(item);
            _filling = false;
        }
    }

    public override void ApplyTheme(FluentTheme theme)
    {
        base.ApplyTheme(theme);
        _grid.BackgroundColor = _grid.DefaultCellStyle.BackColor = theme.Card;
        _grid.DefaultCellStyle.ForeColor = theme.Text;
        _grid.DefaultCellStyle.SelectionBackColor = Blend(theme.Card, theme.Accent, 0.25f);
        _grid.DefaultCellStyle.SelectionForeColor = theme.Text;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = theme.Card;
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = theme.TextSecondary;
        _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = theme.Card;
        _grid.ColumnHeadersDefaultCellStyle.Font = FluentTheme.Caption;
        _grid.GridColor = theme.Divider;
    }

    private static Color Blend(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_grid is null)
            return;
        int pad = Px(12);
        _remove.Location = new Point(Width - pad - _remove.Width, Px(8));
        _add.Location = new Point(_remove.Left - Px(8) - _add.Width, Px(8));
        _grid.SetBounds(pad, Px(48), Math.Max(10, Width - 2 * pad), Math.Max(10, Height - Px(48) - Px(10)));
    }

    protected override void OnPaint(PaintEventArgs e) =>
        FluentTheme.DrawText(e.Graphics, _title, FluentTheme.Body, new Rectangle(Px(12), Px(8), Width - Px(200), Px(32)), Theme.Text);

    // ---- helpers for column setters ----

    public static bool Int(object? value, int min, int max, Action<int> set)
    {
        if (!int.TryParse(Convert.ToString(value)?.Trim(), out int v) || v < min || v > max)
            return false;
        set(v);
        return true;
    }

    public static bool Float(object? value, float min, float max, Action<float> set)
    {
        if (!float.TryParse(Convert.ToString(value)?.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out float v)
            || !float.IsFinite(v) || v < min || v > max)
            return false;
        set(v);
        return true;
    }
}
