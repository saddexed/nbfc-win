using FanControl.Ipc;
using FanControl.Presentation;

namespace FanControl.Tray.Ui;

/// <summary>
/// One fan, two lines: name, the temperature it follows, a meter and the current speed; then Auto, the fixed-speed
/// slider and its value. The slider can be moved while Auto is on; the value is only
/// sent when Auto is turned off.
/// </summary>
internal sealed class FanRow : CardRow
{
    /// <summary>Incoming status doesn't move the controls for this long after the user touched them.</summary>
    private static readonly TimeSpan UserEditGrace = TimeSpan.FromSeconds(3);

    private const int LabelColumn = 128, ValueColumn = 40, Gap = 12;

    private readonly int _index;
    private readonly Func<IpcRequest, Task<IpcResponse?>> _send;
    private readonly FluentCheckBox _auto = new("Auto");
    private readonly FluentSlider _slider = new();
    private FanInfo? _fan;
    private long _lastUserEdit = long.MinValue / 2;
    private bool _sliderSet;

    public FanRow(int index, string name, Func<IpcRequest, Task<IpcResponse?>> send)
    {
        _index = index;
        _send = send;
        FanName = name;
        Height = Px(72);
        Controls.AddRange([_auto, _slider]);

        _slider.ValueChanged += (_, _) =>
        {
            MarkEdited();
            _sliderSet = true;
            Invalidate();
        };
        _slider.ValueCommitted += async (_, _) =>
        {
            MarkEdited();
            if (_auto.Checked || !_slider.Enabled)
                return; // kept for when Auto is turned off
            await _send(new IpcRequest(Commands.SetSpeed, Fan: _index, Speed: _slider.Value));
        };
        _auto.CheckedChanged += async (_, _) =>
        {
            MarkEdited();
            Invalidate();
            await _send(new IpcRequest(Commands.SetSpeed, Fan: _index, Speed: _auto.Checked ? Protocol.AutoSpeed : _slider.Value));
        };
    }

    public string FanName { get; }

    public void Update(FanInfo fan, bool writable)
    {
        _fan = fan;
        _auto.Enabled = _slider.Enabled = writable;
        if (Environment.TickCount64 - _lastUserEdit > UserEditGrace.TotalMilliseconds)
        {
            _auto.SetSilently(fan.AutoControl);
            _slider.SetSilently(StatusText.SliderValue(fan, _sliderSet ? _slider.Value : null));
            _sliderSet = true;
        }
        Invalidate();
    }

    private int Line1 => Px(22);
    private int Line2 => Px(50);
    private int BarLeft => Px(12 + LabelColumn + Gap);
    private int BarRight => Width - Px(12 + ValueColumn + Gap);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        _auto.Location = new Point(Px(12), Line2 - _auto.Height / 2);
        int inset = _slider.TrackInset;
        _slider.SetBounds(BarLeft - inset, Line2 - _slider.Height / 2, Math.Max(Px(40), BarRight - BarLeft + 2 * inset), _slider.Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int left = Px(12), lineHeight = Px(20);
        var value = new Rectangle(Width - Px(12 + ValueColumn), 0, Px(ValueColumn), lineHeight);
        bool critical = _fan?.CriticalMode == true;

        // Line 1: name, temperature it follows, speed bar, current speed.
        int nameWidth = Math.Min(FluentTheme.TextWidth(FanName, FluentTheme.BodyStrong) + 1, Px(LabelColumn));
        FluentTheme.DrawText(g, FanName, FluentTheme.BodyStrong, new Rectangle(left, Line1 - lineHeight / 2, nameWidth, lineHeight), Theme.Text);
        if (_fan is not null)
        {
            int tx = left + nameWidth + Px(8);
            FluentTheme.DrawText(g, StatusText.FanTemperature(_fan), FluentTheme.Caption,
                new Rectangle(tx, Line1 - lineHeight / 2, Math.Max(0, left + Px(LabelColumn) - tx), lineHeight), Theme.TextSecondary);
            DrawBar(g, _fan, critical);
            FluentTheme.DrawText(g, $"{_fan.CurrentSpeed:F0}%", FluentTheme.BodyStrong, value with { Y = Line1 - lineHeight / 2 },
                critical ? Theme.Error : Theme.Text, TextFormatFlags.Right);
        }

        // Line 2: the slider's value (greyed while Auto is on: not applied).
        FluentTheme.DrawText(g, $"{_slider.Value}%", FluentTheme.Body, value with { Y = Line2 - lineHeight / 2 },
            _auto.Checked || !_slider.Enabled ? Theme.TextTertiary : Theme.Text, TextFormatFlags.Right);
    }

    /// <summary>Current speed as a meter: thicker than the slider track and without a thumb.</summary>
    private void DrawBar(Graphics g, FanInfo fan, bool critical)
    {
        FluentTheme.Smooth(g);
        float h = Px(6), y = Line1 - h / 2, left = BarLeft, width = Math.Max(1, BarRight - BarLeft);
        using (var trackPath = FluentTheme.Rounded(new RectangleF(left, y, width, h), h / 2))
        using (var track = new SolidBrush(Color.FromArgb(0x2C, Theme.Text)))
            g.FillPath(track, trackPath);
        float current = Math.Clamp(fan.CurrentSpeed, 0, 100) / 100f * width;
        if (current > 0)
        {
            using var fillPath = FluentTheme.Rounded(new RectangleF(left, y, Math.Max(h, current), h), h / 2);
            using var fill = new SolidBrush(critical ? Theme.Error : Theme.Accent);
            g.FillPath(fill, fillPath);
        }
    }

    private void MarkEdited() => _lastUserEdit = Environment.TickCount64;
}
