namespace FanControl.Tray.Ui;

/// <summary>
/// A window's content: full-width rows stacked with a 12 px margin and 8 px gaps. Rows keep their own height, except
/// one optional fill row that takes the space left (at least its minimum). Hidden rows (<see cref="Collapse.SetShown"/>)
/// take no space. <see cref="PreferredHeight"/> is the height that shows everything, which the window sizes itself to.
/// </summary>
internal abstract class PageView : UserControl, IThemed
{
    private readonly List<(Control Control, int Gap)> _rows = [];
    private Control? _fill;
    private int _fillMinimum, _fillPreferred;
    private int _preferredHeight;

    protected PageView()
    {
        DoubleBuffered = true;
    }

    /// <summary>Raised when <see cref="PreferredHeight"/> changes (a row appeared, grew or went away).</summary>
    public event EventHandler? PreferredHeightChanged;

    /// <summary>Client height that shows every row (the fill row at its preferred height).</summary>
    public int PreferredHeight => _preferredHeight;

    /// <summary>Smallest client height that shows every row (the fill row at its minimum); 0 for a scrolling page.</summary>
    public int MinimumContentHeight { get; private set; }

    protected FluentTheme Theme { get; private set; } = FluentTheme.Light;

    /// <summary>Shown next to the back arrow when this page is opened on top of a tab.</summary>
    public virtual string Title => "";

    /// <summary>Window width this page wants (logical px).</summary>
    public virtual int LogicalWidth => 440;

    /// <summary>Smallest window client size for this page (logical px).</summary>
    public virtual Size LogicalMinimum => new(380, 200);

    /// <summary>Docked under the page, outside the scrolling area (e.g. Save buttons); null for none.</summary>
    public virtual Control? Footer => null;

    /// <summary>Called each time the window shows this page (load data here: Visible doesn't change on a page swap).</summary>
    public virtual void OnDisplayed() { }

    /// <summary>Asked before the window leaves this page or closes (unsaved edits). True: it may.</summary>
    public virtual Task<bool> CanLeaveAsync() => Task.FromResult(true);

    protected void AddRow(Control control, int gap = 8)
    {
        _rows.Add((control, gap));
        Controls.Add(control);
    }

    /// <summary>The row that takes the remaining height (no scrolling then: the window's minimum size fits the page).</summary>
    protected void AddFillRow(Control control, int minimum, int preferred, int gap = 8)
    {
        AddRow(control, gap);
        _fill = control;
        _fillMinimum = minimum;
        _fillPreferred = preferred;
    }

    protected void RemoveRow(Control control)
    {
        _rows.RemoveAll(r => r.Control == control);
        Controls.Remove(control);
        PerformLayout();
    }

    /// <summary>Applies the theme to every themed control on the page; override to colour anything else.</summary>
    public virtual void ApplyTheme(FluentTheme theme)
    {
        Theme = theme;
        BackColor = theme.Background;
        foreach (Control child in Controls)
            theme.ApplyTo(child);
        Invalidate(true);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        LayoutRows();
    }

    /// <summary>A scrollbar appearing or going away changes only the client size, which doesn't trigger a layout.</summary>
    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        if (IsHandleCreated)
            BeginInvoke(PerformLayout);
    }

    private void LayoutRows()
    {
        int margin = LogicalToDeviceUnits(12);
        var shown = _rows.Where(r => r.Control.IsShown()).ToList();

        int fixedHeight = 2 * margin;
        for (int i = 0; i < shown.Count; i++)
        {
            if (i > 0)
                fixedHeight += LogicalToDeviceUnits(shown[i].Gap);
            if (shown[i].Control != _fill)
                fixedHeight += shown[i].Control.Height;
        }
        bool hasFill = _fill is not null && _fill.IsShown();
        int fillHeight = hasFill ? Math.Max(LogicalToDeviceUnits(_fillMinimum), ClientSize.Height - fixedHeight) : 0;

        // Without a fill row the content height doesn't depend on the width, so whether it scrolls is known up front:
        // leave room for the scrollbar now (rows laid out wider and then overlapped would add a horizontal scrollbar).
        bool scroll = _fill is null && fixedHeight > ClientSize.Height;
        int scrollbar = scroll && !VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0;
        int width = Math.Max(0, ClientSize.Width - scrollbar - 2 * margin);

        int x = margin + AutoScrollPosition.X;
        int y = margin + AutoScrollPosition.Y;
        for (int i = 0; i < shown.Count; i++)
        {
            var (control, gap) = shown[i];
            if (i > 0)
                y += LogicalToDeviceUnits(gap);
            control.SetBounds(x, y, width, control == _fill ? fillHeight : control.Height);
            y = control.Bottom;
        }

        MinimumContentHeight = hasFill ? fixedHeight + LogicalToDeviceUnits(_fillMinimum) : 0; // scrolling pages: any height
        int preferred = fixedHeight + (hasFill ? LogicalToDeviceUnits(_fillPreferred) : 0);
        if (_fill is null)
        {
            // Scroll only while the content is taller than the window. (A scrollbar WinForms showed once, e.g. while the
            // window was still growing to fit, otherwise stays even when everything fits.)
            int content = y - AutoScrollPosition.Y + margin;
            if (AutoScroll != scroll)
                AutoScroll = scroll; // lays out again
            else if (scroll && HorizontalScroll.Visible)
            {
                // Rows never overflow sideways; a horizontal bar is left over from a narrower layout (e.g. before the
                // window widened for this page). Only switching AutoScroll off and on removes it.
                AutoScroll = false;
                AutoScroll = true;
            }
            if (scroll)
            {
                var extent = new Size(0, content);
                if (AutoScrollMinSize != extent)
                    AutoScrollMinSize = extent;
                AdjustFormScrollbars(true);
            }
        }
        if (preferred != _preferredHeight)
        {
            _preferredHeight = preferred;
            PreferredHeightChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
