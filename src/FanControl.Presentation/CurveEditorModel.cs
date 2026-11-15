using FanControl.Ipc;

namespace FanControl.Presentation;

/// <summary>Mutable curve point used while editing (mirrors <see cref="CurvePoint"/>).</summary>
public sealed class EditablePoint(int temperature, float speed)
{
    public int Temperature { get; set; } = temperature;
    public float Speed { get; set; } = speed;

    public EditablePoint Clone() => new(Temperature, Speed);
}

/// <summary>
/// State of the MSI Afterburner-style curve editor, independent of any UI: (temperature, speed)
/// points per fan kept sorted with unique temperatures, the selected fan and point, the global
/// hysteresis/period settings, a mode and critical temperature per fan, and whether anything changed since loading.
/// The view draws <see cref="CurvePath"/> and forwards pointer and keyboard input here.
/// </summary>
public sealed class CurveEditorModel
{
    public const int MaxTemperature = 120;
    public const int MinHysteresis = 0, MaxHysteresis = 20;
    public const int MinUpdatePeriodMs = 1000, MaxUpdatePeriodMs = 10000;
    public const int MinCriticalTemperature = 40, MaxCriticalTemperature = 120;

    private ConfigCurves _source;
    private List<List<EditablePoint>> _fans = [];
    private int _fanIndex;
    private int _selected = -1;
    private List<bool> _stepModes = [];
    private int _hysteresis;
    private int _updatePeriodMs;
    private List<int> _criticalTemperatures = [];

    public CurveEditorModel(ConfigCurves curves)
    {
        _source = curves;
        Load(curves);
    }

    /// <summary>Raised after any change to points, selection or settings.</summary>
    public event EventHandler? Changed;

    public string ConfigId => _source.ConfigId;
    public bool Customized => _source.Customized;
    public bool CanReset => _source.CanReset;
    public IReadOnlyList<string> FanNames => _source.Fans.Select(f => f.Name).ToArray();
    public bool IsDirty { get; private set; }

    public int FanIndex
    {
        get => _fanIndex;
        set
        {
            int v = Math.Clamp(value, 0, Math.Max(0, _fans.Count - 1));
            if (v == _fanIndex)
                return;
            _fanIndex = v;
            _selected = Points.Count > 0 ? Math.Clamp(_selected, 0, Points.Count - 1) : -1;
            OnChanged(dirty: false);
        }
    }

    /// <summary>Points of the selected fan, sorted by temperature.</summary>
    public IReadOnlyList<EditablePoint> Points => _fans.Count == 0 ? [] : _fans[_fanIndex];

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            int v = Points.Count == 0 ? -1 : Math.Clamp(value, 0, Points.Count - 1);
            if (v == _selected)
                return;
            _selected = v;
            OnChanged(dirty: false);
        }
    }

    public EditablePoint? SelectedPoint => _selected >= 0 ? Points[_selected] : null;

    /// <summary>The selected fan's mode: steps instead of interpolation.</summary>
    public bool StepMode
    {
        get => _stepModes.Count > 0 && _stepModes[_fanIndex];
        set
        {
            if (_stepModes.Count == 0 || _stepModes[_fanIndex] == value)
                return;
            _stepModes[_fanIndex] = value;
            OnChanged(dirty: true);
        }
    }

    public int Hysteresis
    {
        get => _hysteresis;
        set => Set(ref _hysteresis, Math.Clamp(value, MinHysteresis, MaxHysteresis));
    }

    public int UpdatePeriodMs
    {
        get => _updatePeriodMs;
        set => Set(ref _updatePeriodMs, Math.Clamp(value, MinUpdatePeriodMs, MaxUpdatePeriodMs));
    }

    /// <summary>The selected fan's critical temperature (on its own sensor).</summary>
    public int CriticalTemperature
    {
        get => _criticalTemperatures.Count == 0 ? MinCriticalTemperature : _criticalTemperatures[_fanIndex];
        set
        {
            if (_criticalTemperatures.Count == 0)
                return;
            int v = Math.Clamp(value, MinCriticalTemperature, MaxCriticalTemperature);
            if (v == _criticalTemperatures[_fanIndex])
                return;
            _criticalTemperatures[_fanIndex] = v;
            OnChanged(dirty: true);
        }
    }

    /// <summary>Replaces everything with <paramref name="curves"/> (initial load, or after reset) and clears <see cref="IsDirty"/>.</summary>
    public void Load(ConfigCurves curves)
    {
        _source = curves;
        _fans = curves.Fans
            .Select(f => f.Points
                .GroupBy(p => Math.Clamp(p.Temperature, 0, MaxTemperature))
                .Select(g => new EditablePoint(g.Key, Math.Clamp(g.Last().Speed, 0, 100)))
                .OrderBy(p => p.Temperature)
                .ToList())
            .ToList();
        _fanIndex = Math.Clamp(_fanIndex, 0, Math.Max(0, _fans.Count - 1));
        _selected = Points.Count > 0 ? 0 : -1;
        _stepModes = curves.Fans.Select(f => (f.Mode ?? curves.Mode) == CurveModes.Step).ToList();
        _hysteresis = Math.Clamp(curves.Hysteresis, MinHysteresis, MaxHysteresis);
        _updatePeriodMs = Math.Clamp(curves.UpdatePeriodMs, MinUpdatePeriodMs, MaxUpdatePeriodMs);
        _criticalTemperatures = curves.Fans
            .Select(f => Math.Clamp(f.CriticalTemperature ?? curves.CriticalTemperature, MinCriticalTemperature, MaxCriticalTemperature))
            .ToList();
        IsDirty = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Temperatures the point at <paramref name="index"/> may take without passing its neighbours.</summary>
    public (int Min, int Max) TemperatureRange(int index)
    {
        var points = Points;
        return (index == 0 ? 0 : points[index - 1].Temperature + 1,
                index == points.Count - 1 ? MaxTemperature : points[index + 1].Temperature - 1);
    }

    /// <summary>Adds a point and selects it; returns its index, or -1 if that temperature is taken.</summary>
    public int AddPoint(int temperature, float speed)
    {
        if (_fans.Count == 0)
            return -1;
        var points = _fans[_fanIndex];
        temperature = Math.Clamp(temperature, 0, MaxTemperature);
        if (points.Any(p => p.Temperature == temperature))
            return -1;
        int index = points.FindIndex(p => p.Temperature > temperature);
        if (index < 0)
            index = points.Count;
        points.Insert(index, new EditablePoint(temperature, Math.Clamp(MathF.Round(speed), 0, 100)));
        _selected = index;
        OnChanged(dirty: true);
        return index;
    }

    /// <summary>Removes a point; the last remaining point can't be removed.</summary>
    public bool RemovePoint(int index)
    {
        if (_fans.Count == 0)
            return false;
        var points = _fans[_fanIndex];
        if (index < 0 || index >= points.Count || points.Count <= 1)
            return false;
        points.RemoveAt(index);
        _selected = Math.Min(index, points.Count - 1);
        OnChanged(dirty: true);
        return true;
    }

    /// <summary>Moves a point, clamped between its neighbours and to 0-100%. Speeds are whole percent.</summary>
    public void MovePoint(int index, float temperature, float speed)
    {
        if (index < 0 || index >= Points.Count)
            return;
        var p = Points[index];
        var (min, max) = TemperatureRange(index);
        int t = Math.Clamp((int)MathF.Round(temperature), min, max);
        float s = Math.Clamp(MathF.Round(speed), 0, 100);
        if (t == p.Temperature && s == p.Speed)
            return;
        p.Temperature = t;
        p.Speed = s;
        OnChanged(dirty: true);
    }

    /// <summary>Arrow-key nudge of the selected point.</summary>
    public void Nudge(int temperatureDelta, float speedDelta)
    {
        if (SelectedPoint is { } p)
            MovePoint(_selected, p.Temperature + temperatureDelta, p.Speed + speedDelta);
    }

    /// <summary>Copies the selected fan's points and mode to every other fan (critical temperatures stay).</summary>
    public void CopyToOtherFans()
    {
        for (int i = 0; i < _fans.Count; i++)
        {
            if (i == _fanIndex)
                continue;
            _fans[i] = _fans[_fanIndex].Select(p => p.Clone()).ToList();
            _stepModes[i] = _stepModes[_fanIndex];
        }
        OnChanged(dirty: true);
    }

    /// <summary>Upper end of the temperature axis: at least 100 °C, room for the critical zone and the last point, at most 120 °C.</summary>
    public int AxisMaxTemperature
    {
        get
        {
            int lastPoint = Points.Count == 0 ? 0 : Points[^1].Temperature + 5;
            int needed = Math.Max(CriticalTemperature + 10, lastPoint);
            return Math.Min(MaxTemperature, Math.Max(100, (needed + 9) / 10 * 10));
        }
    }

    /// <summary>
    /// The curve as the fans follow it, in (°C, %): flat before the first point, linear or stepped
    /// between points, flat after the last, and 100% from the critical temperature on.
    /// </summary>
    public IReadOnlyList<(float Temperature, float Speed)> CurvePath()
    {
        var points = Points;
        if (points.Count == 0)
            return [];
        int axisMax = AxisMaxTemperature;
        var path = new List<(float, float)> { (0, points[0].Speed) };
        for (int i = 0; i < points.Count; i++)
        {
            if (StepMode && i > 0)
                path.Add((points[i].Temperature, points[i - 1].Speed));
            path.Add((points[i].Temperature, points[i].Speed));
        }
        float lastSpeed = points[^1].Speed;
        int critical = CriticalTemperature;
        if (critical < axisMax && critical > points[^1].Temperature)
        {
            path.Add((critical, lastSpeed));
            path.Add((critical, 100));
            path.Add((axisMax, 100));
        }
        else
        {
            path.Add((axisMax, lastSpeed));
        }
        return path;
    }

    /// <summary>The edited curves, ready for <see cref="Commands.SaveCurves"/>.</summary>
    public ConfigCurves ToConfigCurves() => _source with
    {
        Mode = _stepModes.Count > 0 ? ModeName(_stepModes[0]) : _source.Mode,
        Hysteresis = _hysteresis,
        UpdatePeriodMs = _updatePeriodMs,
        CriticalTemperature = _criticalTemperatures.Count > 0 ? _criticalTemperatures[0] : _source.CriticalTemperature,
        Fans = _source.Fans.Select((f, i) => new FanCurve(f.Name,
            _fans[i].OrderBy(p => p.Temperature).Select(p => new CurvePoint(p.Temperature, p.Speed)).ToArray(),
            _criticalTemperatures[i], ModeName(_stepModes[i]))).ToArray(),
    };

    private static string ModeName(bool step) => step ? CurveModes.Step : CurveModes.Linear;

    /// <summary>After a successful save: the current state becomes the clean state.</summary>
    public void MarkSaved()
    {
        _source = ToConfigCurves() with { Customized = true };
        IsDirty = false;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        OnChanged(dirty: true);
    }

    private void OnChanged(bool dirty)
    {
        if (dirty)
            IsDirty = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
