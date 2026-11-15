using FanControl.Core.Configuration;

namespace FanControl.Core;

/// <summary>Decides a fan's automatic speed (percent) from the filtered temperature, one call per poll.</summary>
internal interface ISpeedCurve
{
    float Next(double temperature);
}

/// <summary>NBFC semantics: step thresholds with per-step up/down temperatures.</summary>
internal sealed class ThresholdCurve(IEnumerable<TemperatureThreshold> thresholds) : ISpeedCurve
{
    private readonly TemperatureThresholdManager _manager = new(thresholds);

    public float Next(double temperature) => _manager.AutoSelectThreshold(temperature).FanSpeed;
}

/// <summary>
/// MSI Afterburner semantics:
/// <list type="bullet">
/// <item>Target speed comes from the curve (linear interpolation or steps), flat beyond the end points.</item>
/// <item>Increases apply immediately.</item>
/// <item>Decreases are delayed until the temperature has fallen <c>hysteresis</c> °C below the temperature
/// at the last speed change (Afterburner "latches" the temperature on each change; it is not a fixed offset).</item>
/// <item>The speed changes at most once per update period.</item>
/// </list>
/// </summary>
internal sealed class HysteresisCurve : ISpeedCurve
{
    private readonly CurvePointDefinition[] _points;
    private readonly CurveMode _mode;
    private readonly int _hysteresis;
    private readonly long _updatePeriodMs;
    private readonly Func<long> _nowMs;

    private float? _current;
    private double _latchedTemperature;
    private long _lastChangeMs;

    public HysteresisCurve(FanCurveDefinition curve, CurveMode mode, int hysteresis, int updatePeriodMs, Func<long>? nowMs = null)
    {
        if (curve.Points.Count == 0)
            throw new ArgumentException("A curve needs at least one point.", nameof(curve));
        _points = curve.Points.OrderBy(p => p.Temperature).ToArray();
        _mode = mode;
        _hysteresis = hysteresis;
        _updatePeriodMs = updatePeriodMs;
        _nowMs = nowMs ?? (() => Environment.TickCount64);
    }

    /// <summary>Temperature the hysteresis is measured from (exposed for tests/diagnostics).</summary>
    internal double LatchedTemperature => _latchedTemperature;

    public float Next(double temperature)
    {
        float target = Evaluate(temperature);
        long now = _nowMs();

        if (_current is not { } current)
            return Change(target, temperature, now);

        if (now - _lastChangeMs < _updatePeriodMs)
            return current;

        if (target > current)
            return Change(target, temperature, now);
        if (target < current && temperature <= _latchedTemperature - _hysteresis)
            return Change(target, temperature, now);
        return current;
    }

    /// <summary>The curve's speed at a temperature, without hysteresis.</summary>
    internal float Evaluate(double temperature)
    {
        if (temperature <= _points[0].Temperature)
            return _points[0].Speed;
        if (temperature >= _points[^1].Temperature)
            return _points[^1].Speed;

        int i = 0;
        while (_points[i + 1].Temperature <= temperature)
            i++;
        var a = _points[i];
        if (_mode == CurveMode.Step)
            return a.Speed;

        var b = _points[i + 1];
        double t = (temperature - a.Temperature) / (b.Temperature - a.Temperature);
        return (float)(a.Speed + (b.Speed - a.Speed) * t);
    }

    private float Change(float target, double temperature, long now)
    {
        _current = target;
        _latchedTemperature = temperature;
        _lastChangeMs = now;
        return target;
    }
}
