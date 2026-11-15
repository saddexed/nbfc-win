using System.Drawing.Drawing2D;
using FanControl.Presentation;

namespace FanControl.Tray.Ui;

/// <summary>
/// Interactive fan-curve graph, MSI Afterburner style, drawing a <see cref="CurveEditorModel"/>.
/// Click empty space to add a point (keep holding to drag it), drag points, right-click a point to remove it;
/// arrow keys nudge the selected point (Shift = 5), Delete removes it.
/// </summary>
internal sealed class CurveGraphControl : FluentControl
{
    private const float PlotLeft = 40, PlotTop = 10, PlotRight = 14, PlotBottom = 24;
    private const float HandleRadius = 6, HitRadius = 11;

    private CurveEditorModel? _model;
    private float? _liveTemperature, _liveSpeed;
    private int _dragIndex = -1;

    public CurveGraphControl()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
    }

    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public CurveEditorModel? Model
    {
        get => _model;
        set
        {
            if (_model is not null)
                _model.Changed -= OnModelChanged;
            _model = value;
            if (_model is not null)
                _model.Changed += OnModelChanged;
            Invalidate();
        }
    }

    /// <summary>Live temperature and the selected fan's current speed (null hides the marker).</summary>
    public void SetLive(float? temperature, float? speed)
    {
        if (_liveTemperature == temperature && _liveSpeed == speed)
            return;
        _liveTemperature = temperature;
        _liveSpeed = speed;
        Invalidate();
    }

    private void OnModelChanged(object? sender, EventArgs e) => Invalidate();

    // ---- geometry ----

    private RectangleF Plot => new(S(PlotLeft), S(PlotTop), Math.Max(10, Width - S(PlotLeft) - S(PlotRight)), Math.Max(10, Height - S(PlotTop) - S(PlotBottom)));

    private int AxisMax => _model?.AxisMaxTemperature ?? 100;

    private float X(float t) => Plot.Left + t / AxisMax * Plot.Width;

    private float Y(float s) => Plot.Bottom - s / 100f * Plot.Height;

    private float TemperatureAt(float x) => (x - Plot.Left) / Plot.Width * AxisMax;

    private float SpeedAt(float y) => (Plot.Bottom - y) / Plot.Height * 100f;

    // ---- drawing ----

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentTheme.Smooth(g);
        var plot = Plot;
        Color fg = Theme.Text;
        using var small = new Font(FluentTheme.Caption.FontFamily, 8.25f);
        using var gridPen = new Pen(Color.FromArgb(0x1E, fg));
        Color labelColor = Color.FromArgb(0x99, fg);

        int labelStep = plot.Width / (AxisMax / 10f) < S(30) ? 20 : 10;
        for (int t = 0; t <= AxisMax; t += 10)
        {
            g.DrawLine(gridPen, X(t), plot.Top, X(t), plot.Bottom);
            if (t % labelStep == 0)
                DrawText(g, $"{t}°", small, labelColor, X(t), plot.Bottom + S(5), center: true);
        }
        for (int s = 0; s <= 100; s += 10)
        {
            g.DrawLine(gridPen, plot.Left, Y(s), plot.Right, Y(s));
            DrawText(g, $"{s}%", small, labelColor, plot.Left - S(6), Y(s) - small.Height / 2f, alignRight: true);
        }

        if (_model is null)
            return;

        int critical = _model.CriticalTemperature;
        if (critical < AxisMax)
        {
            float cx = X(critical);
            using var zone = new SolidBrush(Color.FromArgb(0x22, FluentTheme.Hot));
            g.FillRectangle(zone, cx, plot.Top, plot.Right - cx, plot.Height);
            using var critPen = new Pen(Color.FromArgb(0xC8, FluentTheme.Hot), S(1)) { DashPattern = [4, 3] };
            g.DrawLine(critPen, cx, plot.Top, cx, plot.Bottom);
            // At the bottom: inside the zone the curve runs at 100% along the top.
            DrawLineLabel(g, $"Critical {critical} °C", small, FluentTheme.Hot, cx, plot.Bottom - small.Height - S(4));
        }

        var path = _model.CurvePath();
        if (path.Count > 0)
        {
            var points = path.Select(p => new PointF(X(p.Temperature), Y(p.Speed))).ToArray();
            using (var area = new GraphicsPath())
            {
                area.AddLines(points);
                area.AddLine(points[^1], new PointF(points[^1].X, plot.Bottom));
                area.AddLine(new PointF(points[^1].X, plot.Bottom), new PointF(points[0].X, plot.Bottom));
                area.CloseFigure();
                using var fill = new SolidBrush(Color.FromArgb(0x30, Theme.Accent));
                g.FillPath(fill, area);
            }
            using var curve = new Pen(Theme.Accent, S(2.5f)) { LineJoin = LineJoin.Round };
            g.DrawLines(curve, points);
        }

        using var handleFill = new SolidBrush(Theme.Accent);
        using var handleBorder = new Pen(Theme.IsDark ? Color.FromArgb(32, 32, 32) : Color.White, S(2));
        using var selectedRing = new Pen(Color.FromArgb(0x90, Theme.Accent), S(2));
        for (int i = 0; i < _model.Points.Count; i++)
        {
            var p = _model.Points[i];
            float x = X(p.Temperature), y = Y(p.Speed), r = S(HandleRadius);
            if (i == _model.SelectedIndex)
                g.DrawEllipse(selectedRing, x - r - S(5), y - r - S(5), 2 * (r + S(5)), 2 * (r + S(5)));
            g.FillEllipse(handleFill, x - r, y - r, 2 * r, 2 * r);
            g.DrawEllipse(handleBorder, x - r, y - r, 2 * r, 2 * r);
        }

        if (_model.SelectedPoint is { } selected)
            DrawTag(g, $"{selected.Temperature} °C · {selected.Speed:F0}%", X(selected.Temperature), Y(selected.Speed));

        if (_liveTemperature is { } lt && lt >= 0 && lt <= AxisMax)
        {
            float lx = X(lt);
            using var livePen = new Pen(FluentTheme.Warm, S(1.5f)) { DashPattern = [1, 2] };
            g.DrawLine(livePen, lx, plot.Top, lx, plot.Bottom);
            DrawLineLabel(g, $"now {lt:F0} °C", small, FluentTheme.Warm, lx, plot.Top + S(4));
            if (_liveSpeed is { } ls)
            {
                using var dot = new SolidBrush(FluentTheme.Warm);
                float ly = Y(Math.Clamp(ls, 0, 100)), r = S(4);
                g.FillEllipse(dot, lx - r, ly - r, 2 * r, 2 * r);
            }
        }

    }

    private static void DrawText(Graphics g, string text, Font font, Color color, float x, float y, bool center = false, bool alignRight = false)
    {
        var size = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding);
        if (center)
            x -= size.Width / 2f;
        else if (alignRight)
            x -= size.Width;
        TextRenderer.DrawText(g, text, font, new Point((int)x, (int)y), color, TextFormatFlags.NoPadding);
    }

    /// <summary>
    /// Label beside a vertical line, on a backing in the card colour so lines don't run through it: to the line's right,
    /// or to its left if it would leave the plot.
    /// </summary>
    private void DrawLineLabel(Graphics g, string text, Font font, Color color, float lineX, float y)
    {
        var size = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding);
        float x = lineX + S(6) + size.Width <= Plot.Right ? lineX + S(6) : lineX - S(6) - size.Width;
        using (var backing = new SolidBrush(Color.FromArgb(0xD8, Theme.Card)))
            g.FillRectangle(backing, x - S(3), y - S(1), size.Width + S(6), size.Height + S(2));
        TextRenderer.DrawText(g, text, font, new Point((int)x, (int)y), color, TextFormatFlags.NoPadding);
    }

    private void DrawTag(Graphics g, string text, float x, float y)
    {
        var font = FluentTheme.Body;
        var size = TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPadding);
        var plot = Plot;
        float w = size.Width + S(12), h = size.Height + S(5);
        float tx = Math.Clamp(x + S(12), plot.Left, Math.Max(plot.Left, plot.Right - w));
        float ty = y - h - S(12) < plot.Top ? y + S(12) : y - h - S(12);
        using (var path = FluentTheme.Rounded(new RectangleF(tx, ty, w, h), S(4)))
        using (var bg = new SolidBrush(Theme.IsDark ? Color.FromArgb(0xF0, 45, 45, 45) : Color.FromArgb(0xF0, 252, 252, 252)))
        using (var border = new Pen(Color.FromArgb(0x30, Theme.Text)))
        {
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }
        TextRenderer.DrawText(g, text, font, new Point((int)(tx + S(6)), (int)(ty + S(2))), Theme.Text, TextFormatFlags.NoPadding);
    }

    // ---- input ----

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (_model is null)
            return;
        Focus();
        int hit = HitTest(e.Location);
        if (e.Button == MouseButtons.Right)
        {
            if (hit >= 0)
                _model.RemovePoint(hit);
            return;
        }
        if (e.Button != MouseButtons.Left)
            return;
        if (hit < 0)
        {
            if (!Plot.Contains(e.Location))
                return;
            hit = _model.AddPoint((int)MathF.Round(TemperatureAt(e.X)), SpeedAt(e.Y));
            if (hit < 0)
                return;
        }
        _model.SelectedIndex = hit;
        _dragIndex = hit;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragIndex < 0 || _model is null)
        {
            Cursor = HitTest(e.Location) >= 0 ? Cursors.Hand : Plot.Contains(e.Location) ? Cursors.Cross : Cursors.Default;
            return;
        }
        _model.MovePoint(_dragIndex, TemperatureAt(e.X), SpeedAt(e.Y));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _dragIndex = -1;
        Capture = false;
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_model?.SelectedPoint is null)
            return;
        int step = e.Shift ? 5 : 1;
        switch (e.KeyCode)
        {
            case Keys.Delete: _model.RemovePoint(_model.SelectedIndex); break;
            case Keys.Left: _model.Nudge(-step, 0); break;
            case Keys.Right: _model.Nudge(step, 0); break;
            case Keys.Up: _model.Nudge(0, step); break;
            case Keys.Down: _model.Nudge(0, -step); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }

    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    private int HitTest(Point location)
    {
        if (_model is null)
            return -1;
        int best = -1;
        float bestDistance = S(HitRadius);
        for (int i = 0; i < _model.Points.Count; i++)
        {
            float dx = location.X - X(_model.Points[i].Temperature), dy = location.Y - Y(_model.Points[i].Speed);
            float d = MathF.Sqrt(dx * dx + dy * dy);
            if (d <= bestDistance)
            {
                best = i;
                bestDistance = d;
            }
        }
        return best;
    }
}
