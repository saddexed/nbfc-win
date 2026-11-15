using FanControl.Core.Configuration;

namespace FanControl.Core;

/// <summary>
/// Port of NBFC's Fan: percent/raw conversion, auto curve, critical mode, reset. Unlike NBFC (which stays critical
/// until 15 °C below), critical mode ends as soon as the temperature is below the critical temperature (user's call). The engine decides
/// critical mode for all fans together and passes it in; a fan on its own uses its own limit.
/// </summary>
internal sealed class Fan
{
    public const int AutoFanSpeed = 101;

    private readonly IEmbeddedController _ec;
    private readonly FanConfiguration _config;
    private readonly int _criticalTemperature;
    private readonly bool _readWriteWords;

    private readonly int _minWrite;
    private readonly int _maxWrite;
    private readonly int _minRead;
    private readonly int _maxRead;
    private readonly int _minReadAbs;
    private readonly int _maxReadAbs;
    private readonly ISpeedCurve _curve;
    private readonly Dictionary<float, int> _writeOverrides = [];
    private readonly Dictionary<int, float> _readOverrides = [];

    private float _targetSpeed;

    /// <param name="curve">Automatic-speed curve; defaults to the config's NBFC thresholds.</param>
    public Fan(IEmbeddedController ec, FanConfiguration config, int criticalTemperature, bool readWriteWords, ISpeedCurve? curve = null)
    {
        _ec = ec;
        _config = config;
        _criticalTemperature = criticalTemperature;
        _readWriteWords = readWriteWords;

        _minWrite = config.MinSpeedValue;
        _maxWrite = config.MaxSpeedValue;
        (_minRead, _maxRead) = config.IndependentReadMinMaxValues
            ? (config.MinSpeedValueRead, config.MaxSpeedValueRead)
            : (_minWrite, _maxWrite);
        _minReadAbs = Math.Min(_minRead, _maxRead);
        _maxReadAbs = Math.Max(_minRead, _maxRead);

        _curve = curve ?? new ThresholdCurve(
            config.TemperatureThresholds is { Count: > 0 } t ? t : FanConfiguration.DefaultTemperatureThresholds);

        foreach (var o in config.FanSpeedPercentageOverrides)
        {
            if (o.TargetOperation.HasFlag(OverrideTargetOperation.Write))
                _writeOverrides.TryAdd(o.FanSpeedPercentage, o.FanSpeedValue);
            if (o.TargetOperation.HasFlag(OverrideTargetOperation.Read))
                _readOverrides.TryAdd(o.FanSpeedValue, o.FanSpeedPercentage);
        }
    }

    public float TargetSpeed => CriticalModeEnabled ? 100f : _targetSpeed;
    public int CriticalTemperature => _criticalTemperature;
    public float CurrentSpeed { get; private set; }
    public bool AutoControlEnabled { get; private set; }
    public bool CriticalModeEnabled { get; private set; }

    /// <param name="speed">0-100 for a fixed speed; anything outside that range selects auto control.</param>
    /// <param name="critical">Critical mode decided by the engine for all fans; null: this fan's own limit.</param>
    public void SetTargetSpeed(float speed, float temperature, bool readOnly, bool? critical = null)
    {
        if (critical is { } shared)
            CriticalModeEnabled = shared;
        else
            HandleCriticalMode(temperature);
        AutoControlEnabled = speed is < 0 or > 100;

        _targetSpeed = AutoControlEnabled
            ? _curve.Next(temperature)
            : speed;

        if (!readOnly)
            WriteValue(PercentageToFanSpeed(TargetSpeed));
    }

    public float GetCurrentSpeed()
    {
        int value = 0;
        // Out-of-range three times in a row means min/max are probably wrong; accept it.
        for (int i = 0; i < 3; i++)
        {
            value = ReadValue();
            if (value >= _minReadAbs && value <= _maxReadAbs)
                break;
        }

        CurrentSpeed = FanSpeedToPercentage(value);
        return CurrentSpeed;
    }

    public void Reset()
    {
        if (_config.ResetRequired)
            WriteValue(_config.FanSpeedResetValue);
    }

    internal int PercentageToFanSpeed(float percentage)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(percentage, 0f);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(percentage, 100f);

        if (_writeOverrides.TryGetValue(percentage, out int overridden))
            return overridden;

        return (int)Math.Round(_minWrite + (_maxWrite - _minWrite) * percentage / 100.0);
    }

    internal float FanSpeedToPercentage(int value)
    {
        if (_readOverrides.TryGetValue(value, out float overridden))
            return overridden;
        if (_minRead == _maxRead)
            return 0;
        return (float)(value - _minRead) / (_maxRead - _minRead) * 100;
    }

    private void WriteValue(int value)
    {
        if (_readWriteWords)
            _ec.WriteWord((byte)_config.WriteRegister, (ushort)value);
        else
            _ec.WriteByte((byte)_config.WriteRegister, (byte)value);
    }

    private int ReadValue() => _readWriteWords
        ? _ec.ReadWord((byte)_config.ReadRegister)
        : _ec.ReadByte((byte)_config.ReadRegister);

    private void HandleCriticalMode(double temperature)
    {
        if (CriticalModeEnabled && temperature < _criticalTemperature)
            CriticalModeEnabled = false;
        else if (temperature > _criticalTemperature)
            CriticalModeEnabled = true;
    }
}
