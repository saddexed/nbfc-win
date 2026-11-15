using FanControl.Core.Configuration;

namespace FanControl.Core;

/// <summary>
/// Port of NBFC's FanControl update loop, made synchronous: the host calls <see cref="Tick"/>
/// every <see cref="PollInterval"/>. Thread-safe; <see cref="SetTargetSpeed"/> may be called
/// from any thread.
/// Each fan follows its own sensor (<see cref="FanSensors.ForName"/>): GPU fans the discrete GPU while it reports,
/// otherwise the CPU. Each fan has its own critical temperature; critical mode is shared: it starts when any fan's
/// temperature is above its limit and ends when every fan's is below its own.
/// </summary>
public sealed class FanControlEngine
{
    public const float AutoSpeed = Fan.AutoFanSpeed;

    private const int MinPollIntervalMs = 100;
    private static readonly TimeSpan EcLockTimeout = TimeSpan.FromMilliseconds(200);

    private readonly object _sync = new();
    private readonly FanControlConfigV2 _config;
    private readonly IEmbeddedController _ec;
    private readonly ITemperatureSource _temperatureSource;
    private readonly ITemperatureFilter _filter;
    private readonly IGpuTemperatureSource? _gpuSource;
    private readonly Func<ITemperatureFilter> _gpuFilterFactory;
    private ITemperatureFilter? _gpuFilter;
    private readonly FanSensor[] _sensors;
    private readonly int[] _criticalTemperatures;
    private bool _critical;
    private readonly Fan[] _fans;
    private readonly string[] _fanNames;
    private readonly float[] _requestedSpeeds;

    private bool _started;
    private volatile bool _resetPending;
    private volatile bool _readOnly = true;
    private volatile bool _failSafeActive;
    private volatile float _temperature;
    private volatile FanStatus[] _status;

    /// <param name="curves">Optional MSI Afterburner-style curves replacing the config's NBFC thresholds
    /// (and its critical temperature). Must match the config's fan count.</param>
    /// <param name="gpuTemperatureSource">Discrete GPU for fans named after the GPU; null: every fan follows the CPU.</param>
    public FanControlEngine(FanControlConfigV2 config, IEmbeddedController ec, ITemperatureSource temperatureSource,
        CurveProfile? curves = null, IGpuTemperatureSource? gpuTemperatureSource = null)
        : this(config, ec, temperatureSource,
               new ArithmeticMeanTemperatureFilter(Math.Max(config.EcPollInterval, MinPollIntervalMs)), curves,
               gpuTemperatureSource: gpuTemperatureSource)
    {
    }

    internal FanControlEngine(FanControlConfigV2 config, IEmbeddedController ec, ITemperatureSource temperatureSource,
        ITemperatureFilter filter, CurveProfile? curves = null, Func<long>? clock = null,
        IGpuTemperatureSource? gpuTemperatureSource = null, Func<ITemperatureFilter>? gpuFilterFactory = null)
    {
        if (config.FanConfigurations.Count == 0)
            throw new ArgumentException("The config has no fans.", nameof(config));
        if (curves?.Validate(config.FanConfigurations.Count) is { } curveError)
            throw new ArgumentException(curveError, nameof(curves));
        _config = config;
        _ec = ec;
        _temperatureSource = temperatureSource;
        _filter = filter;
        _gpuSource = gpuTemperatureSource;
        int pollInterval = Math.Max(config.EcPollInterval, MinPollIntervalMs);
        _gpuFilterFactory = gpuFilterFactory ?? (() => new ArithmeticMeanTemperatureFilter(pollInterval));

        int count = config.FanConfigurations.Count;
        _fans = new Fan[count];
        _fanNames = new string[count];
        _requestedSpeeds = new float[count];
        _status = new FanStatus[count];
        _sensors = new FanSensor[count];
        _criticalTemperatures = new int[count];
        for (int i = 0; i < count; i++)
        {
            var fanConfig = config.FanConfigurations[i];
            ISpeedCurve? curve = curves is null
                ? null
                : new HysteresisCurve(curves.Fans[i], curves.ModeFor(i), curves.Hysteresis, curves.UpdatePeriodMs, clock);
            _criticalTemperatures[i] = curves?.CriticalTemperatureFor(i) ?? config.CriticalTemperature;
            _fans[i] = new Fan(ec, fanConfig, _criticalTemperatures[i], config.ReadWriteWords, curve);
            _fanNames[i] = string.IsNullOrWhiteSpace(fanConfig.FanDisplayName) ? $"Fan #{i + 1}" : fanConfig.FanDisplayName;
            _sensors[i] = FanSensors.ForName(_fanNames[i]);
            _requestedSpeeds[i] = AutoSpeed;
            _status[i] = new FanStatus(_fanNames[i], 0, 0, AutoControl: true, CriticalMode: false);
        }
    }

    public TimeSpan PollInterval => TimeSpan.FromMilliseconds(Math.Max(_config.EcPollInterval, MinPollIntervalMs));
    public bool IsStarted { get { lock (_sync) return _started; } }
    public bool ReadOnly => _readOnly;

    /// <summary>True after a temperature read failed and fans were successfully handed back to the firmware.</summary>
    public bool FailSafeActive => _failSafeActive;

    /// <summary>True when a reset (hand-back to firmware) failed and must be retried with <see cref="ForceReset"/>.</summary>
    public bool ResetPending => _resetPending;

    /// <summary>Filtered CPU temperature from the last successful tick.</summary>
    public float Temperature => _temperature;
    public string TemperatureSourceName => _temperatureSource.DisplayName;
    public IReadOnlyList<FanStatus> Fans => _status;

    /// <summary>Starts control. In read-only mode the EC is never written.</summary>
    public void Start(bool readOnly)
    {
        lock (_sync)
        {
            if (_started)
            {
                SetReadOnlyCore(readOnly);
                return;
            }

            if (!readOnly)
            {
                using (_ec.AcquireLock(EcLockTimeout))
                    ApplyRegisterWriteConfigurations(initializing: true);
            }
            _readOnly = readOnly;
            _started = true;
        }
    }

    /// <summary>
    /// Stops control and hands fans back to the firmware (if the config requires a reset).
    /// If the reset fails, <see cref="ResetPending"/> is set and the exception is rethrown;
    /// the caller should retry with <see cref="ForceReset"/>.
    /// </summary>
    public void Stop()
    {
        lock (_sync)
        {
            if (!_started)
                return;
            _started = false;
            if (!_readOnly)
                ResetEc(force: true);
        }
    }

    /// <summary>Hands fans back to the firmware regardless of state (retry path for a failed reset).</summary>
    public void ForceReset()
    {
        lock (_sync)
            ResetEc(force: true);
    }

    public void SetReadOnly(bool readOnly)
    {
        lock (_sync)
        {
            if (_started)
                SetReadOnlyCore(readOnly);
            else
                _readOnly = readOnly;
        }
    }

    /// <param name="speed">0-100 for a fixed speed, or <see cref="AutoSpeed"/> for the temperature curve.</param>
    public void SetTargetSpeed(int fanIndex, float speed)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fanIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(fanIndex, _requestedSpeeds.Length);
        Volatile.Write(ref _requestedSpeeds[fanIndex], speed);
    }

    public float GetRequestedSpeed(int fanIndex) => Volatile.Read(ref _requestedSpeeds[fanIndex]);

    /// <summary>Re-applies initialization writes; call after resume from sleep (the EC may have reset).</summary>
    public void Reinitialize()
    {
        lock (_sync)
        {
            if (!_started || _readOnly)
                return;
            using (_ec.AcquireLock(EcLockTimeout))
                ApplyRegisterWriteConfigurations(initializing: true);
        }
    }

    /// <summary>One control-loop iteration. EC errors propagate to the caller.</summary>
    public void Tick()
    {
        lock (_sync)
        {
            if (!_started)
                throw new InvalidOperationException("The engine is not started.");

            // Like NBFC: read the temperature *before* taking the EC lock.
            float raw;
            try
            {
                raw = _temperatureSource.GetTemperature();
                if (!float.IsFinite(raw))
                    throw new InvalidDataException($"Temperature source returned {raw}.");
            }
            catch (Exception ex) when (!_readOnly)
            {
                if (!_failSafeActive)
                {
                    try
                    {
                        ResetEc(force: true);
                        _failSafeActive = true;
                    }
                    catch (Exception resetEx)
                    {
                        // Not marked active, so the next failing tick retries the hand-back.
                        throw new InvalidOperationException(
                            $"Temperature read failed ({ex.Message}) and handing fans to the BIOS also failed ({resetEx.Message}).",
                            new AggregateException(ex, resetEx));
                    }
                }
                throw;
            }

            _temperature = (float)_filter.FilterTemperature(raw);
            float? gpu = ReadGpuTemperature();

            using (_ec.AcquireLock(EcLockTimeout))
            {
                if (_failSafeActive && !_readOnly)
                    ApplyRegisterWriteConfigurations(initializing: true);
                UpdateEc(_temperature, gpu);
            }
            _failSafeActive = false;
        }
    }

    /// <summary>
    /// Filtered GPU temperature, or null (no GPU fan, no source, GPU asleep or failing: GPU fans use the CPU then).
    /// Never fail-safe: the CPU temperature is the fallback. The filter restarts after a gap.
    /// </summary>
    private float? ReadGpuTemperature()
    {
        if (_gpuSource is null || Array.IndexOf(_sensors, FanSensor.Gpu) < 0)
            return null;
        float? raw;
        try
        {
            raw = _gpuSource.TryGetTemperature();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            raw = null;
        }
        if (raw is not { } t || !float.IsFinite(t) || t <= 0)
        {
            _gpuFilter = null;
            return null;
        }
        _gpuFilter ??= _gpuFilterFactory();
        return (float)_gpuFilter.FilterTemperature(t);
    }

    /// <summary>Shared critical mode: on when any fan is above its limit, off when every fan is below its own.</summary>
    private void UpdateCriticalMode(float[] temperatures)
    {
        bool anyAbove = false, allBelow = true;
        for (int i = 0; i < temperatures.Length; i++)
        {
            anyAbove |= temperatures[i] > _criticalTemperatures[i];
            allBelow &= temperatures[i] < _criticalTemperatures[i];
        }
        if (!_critical && anyAbove)
            _critical = true;
        else if (_critical && allBelow)
            _critical = false;
    }

    private void UpdateEc(float cpuTemperature, float? gpuTemperature)
    {
        // Re-initialize if any fan is more than 15% away from its target (EC may have reset).
        bool reinitRequired = false;
        foreach (var fan in _fans)
        {
            if (Math.Abs(fan.GetCurrentSpeed() - fan.TargetSpeed) > 15)
                reinitRequired = true;
        }

        if (!_readOnly)
            ApplyRegisterWriteConfigurations(reinitRequired);

        var temperatures = new float[_fans.Length];
        var used = new FanSensor[_fans.Length];
        for (int i = 0; i < _fans.Length; i++)
        {
            bool gpu = _sensors[i] == FanSensor.Gpu && gpuTemperature is not null;
            temperatures[i] = gpu ? gpuTemperature!.Value : cpuTemperature;
            used[i] = gpu ? FanSensor.Gpu : FanSensor.Cpu;
        }
        UpdateCriticalMode(temperatures);

        for (int i = 0; i < _fans.Length; i++)
            _fans[i].SetTargetSpeed(Volatile.Read(ref _requestedSpeeds[i]), temperatures[i], _readOnly, _critical);

        var status = new FanStatus[_fans.Length];
        for (int i = 0; i < _fans.Length; i++)
        {
            var fan = _fans[i];
            fan.GetCurrentSpeed();
            status[i] = new FanStatus(_fanNames[i], fan.TargetSpeed, fan.CurrentSpeed, fan.AutoControlEnabled, fan.CriticalModeEnabled,
                temperatures[i], used[i]);
        }
        _status = status;
    }

    private void SetReadOnlyCore(bool readOnly)
    {
        if (_readOnly == readOnly)
            return;

        if (readOnly)
        {
            ResetEc(force: false);
        }
        else
        {
            using (_ec.AcquireLock(EcLockTimeout))
                ApplyRegisterWriteConfigurations(initializing: true);
        }
        _readOnly = readOnly;
    }

    private void ApplyRegisterWriteConfigurations(bool initializing)
    {
        foreach (var cfg in _config.RegisterWriteConfigurations)
        {
            if (initializing || cfg.WriteOccasion == RegisterWriteOccasion.OnWriteFanSpeed)
                ApplyRegisterWrite((byte)cfg.Value, (byte)cfg.Register, cfg.WriteMode);
        }
    }

    private void ApplyRegisterWrite(byte value, byte register, RegisterWriteMode mode)
    {
        if (mode == RegisterWriteMode.And)
            value &= _ec.ReadByte(register);
        else if (mode == RegisterWriteMode.Or)
            value |= _ec.ReadByte(register);

        _ec.WriteByte(register, value);
    }

    /// <summary>
    /// Writes reset values. Each write is attempted independently so one failure doesn't skip the
    /// rest; forced resets always make 3 attempts (like NBFC) and succeed if any attempt was clean.
    /// Otherwise throws and sets <see cref="ResetPending"/>.
    /// </summary>
    private void ResetEc(bool force)
    {
        if (!_config.RegisterWriteConfigurations.Any(x => x.ResetRequired)
            && !_config.FanConfigurations.Any(x => x.ResetRequired))
        {
            _resetPending = false;
            return;
        }

        int attempts = force ? 3 : 1;
        bool succeeded = false;
        List<Exception> errors = [];
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            if (!succeeded)
                errors.Clear();
            IDisposable? ecLock = null;
            try
            {
                ecLock = _ec.AcquireLock(EcLockTimeout * 2);
            }
            catch (TimeoutException ex) when (force)
            {
                // Individual writes still take the lock themselves; try them anyway.
                errors.Add(ex);
            }

            try
            {
                bool writeFailed = false;
                foreach (var cfg in _config.RegisterWriteConfigurations.Where(c => c.ResetRequired))
                    writeFailed |= !TryWrite(() => ApplyRegisterWrite((byte)cfg.ResetValue, (byte)cfg.Register, cfg.ResetWriteMode), errors);
                foreach (var fan in _fans)
                    writeFailed |= !TryWrite(fan.Reset, errors);

                // Like NBFC, a forced reset always repeats (EC writes are unacknowledged); it
                // counts as successful if any attempt completed without errors.
                if (!writeFailed)
                    succeeded = true;
            }
            finally
            {
                ecLock?.Dispose();
            }
        }

        if (succeeded)
        {
            _resetPending = false;
            return;
        }
        _resetPending = true;
        throw new AggregateException("Handing fans back to the firmware failed.", errors);
    }

    private static bool TryWrite(Action write, List<Exception> errors)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            errors.Add(ex);
            return false;
        }
    }
}
