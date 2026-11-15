using FanControl.Core.Configuration;

namespace FanControl.Core;

/// <summary>
/// Port of NBFC's TemperatureThresholdManager. Thresholds are ordered by UpThreshold;
/// each call moves at most one step: up when the temperature reaches the *next*
/// step's UpThreshold, down when it falls to the *current* step's DownThreshold.
/// </summary>
internal sealed class TemperatureThresholdManager
{
    private readonly TemperatureThreshold[] _thresholds;
    private int _current = -1;

    public TemperatureThresholdManager(IEnumerable<TemperatureThreshold> thresholds)
    {
        // Stable sort by UpThreshold. NBFC inserts each item before the first node with an
        // UpThreshold >= its own, so among duplicates the *last* one in the file comes first.
        _thresholds = thresholds.Reverse().OrderBy(t => t.UpThreshold).ToArray();
        if (_thresholds.Length == 0)
            throw new ArgumentException("At least one threshold is required.", nameof(thresholds));
    }

    public TemperatureThreshold? SelectedThreshold => _current < 0 ? null : _thresholds[_current];

    public TemperatureThreshold AutoSelectThreshold(double temperature)
    {
        if (_current < 0)
            _current = 0;

        if (temperature <= _thresholds[_current].DownThreshold)
        {
            if (_current > 0)
                _current--;
        }
        else if (_current + 1 < _thresholds.Length && temperature >= _thresholds[_current + 1].UpThreshold)
        {
            _current++;
        }

        return _thresholds[_current];
    }
}
