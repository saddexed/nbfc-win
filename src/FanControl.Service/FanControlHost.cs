using FanControl.Core;
using FanControl.Core.Configuration;
using FanControl.Ipc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FanControl.Service;

/// <summary>
/// Owns the engine and persisted settings; every operation the pipe, the control loop and
/// power events perform goes through here, serialized by one lock.
/// Methods throw <see cref="ArgumentException"/>/<see cref="InvalidOperationException"/> with
/// user-facing messages on bad requests.
/// </summary>
internal sealed class FanControlHost : IDisposable
{
    private static readonly TimeSpan IdlePollInterval = TimeSpan.FromSeconds(1);

    private readonly object _sync = new();
    private readonly SettingsStore _store;
    private readonly ConfigRepository _configs;
    private readonly CurveStore _curves;
    private readonly SensorStore _sensors;
    private readonly IHardwareFactory _hardware;
    private readonly ILogger _logger;
    private readonly ServiceSettings _settings;

    /// <summary>Engines whose hand-back to the firmware failed; retried every tick and on dispose.</summary>
    private readonly List<FanControlEngine> _pendingResets = [];

    private FanControlEngine? _engine;
    private FanControlConfigV2? _config;

    /// <summary>
    /// While control is off: a read-only engine (it never writes the EC; the BIOS keeps the fans) so the status still
    /// shows the temperatures and fan speeds.
    /// </summary>
    private FanControlEngine? _monitor;
    private string? _monitorConfig;
    private bool _monitorValid;
    private long _nextMonitorAttempt;
    private bool _suspended;
    private bool _disposed;
    private string? _lastError;
    private long _nextStartAttempt;

    public FanControlHost(ServicePaths paths, IHardwareFactory hardware, ILogger<FanControlHost>? logger = null)
    {
        _store = new SettingsStore(paths.SettingsFile);
        _configs = new ConfigRepository(paths.ConfigDirectories);
        _curves = new CurveStore(paths.CurvesDirectory);
        _sensors = new SensorStore(paths.SensorDirectories ?? []);
        _hardware = hardware;
        _logger = (ILogger?)logger ?? NullLogger.Instance;

        var loaded = LoadSettings();
        if (loaded is null)
        {
            loaded = NbfcSettingsImporter.TryImport(paths.NbfcSettingsFile);
            if (loaded is not null)
            {
                _logger.LogInformation("Imported NBFC settings (config '{Config}').", loaded.SelectedConfigId);
                if (loaded.SelectedConfigId is { } importedId)
                    AdoptImportedConfig(importedId);
            }
            loaded ??= new ServiceSettings();
            TrySave(loaded);
        }
        _settings = loaded;
    }

    /// <summary>Keeps a copy of the config NBFC was using, so uninstalling NBFC doesn't take it away.</summary>
    private void AdoptImportedConfig(string id)
    {
        try
        {
            if (_configs.CopyToUserDirectory(id))
                _logger.LogInformation("Copied NBFC config '{Config}' to the user config directory.", id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not copy NBFC config '{Config}'; it is still used from its original location.", id);
        }
    }

    /// <summary>How often to retry starting when Enabled but the hardware/config isn't available yet.</summary>
    internal TimeSpan StartRetryInterval { get; set; } = TimeSpan.FromSeconds(10);

    public TimeSpan PollInterval
    {
        get { lock (_sync) return _engine?.PollInterval ?? _monitor?.PollInterval ?? IdlePollInterval; }
    }

    /// <summary>Starts control if the persisted settings say so. Errors are recorded and retried by <see cref="Tick"/>.</summary>
    public void Initialize()
    {
        lock (_sync)
        {
            if (_settings.Enabled && _settings.SelectedConfigId is null)
                _lastError = "No config selected.";
            TryAutoStart(force: true);
        }
    }

    public void Start()
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            if (_settings.SelectedConfigId is null)
                throw new InvalidOperationException("No config selected. Use set-config first.");
            StartCore();
            _settings.Enabled = true;
            TrySave(_settings);
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            _lastError = null;
            StopCore();
            _settings.Enabled = false;
            TrySave(_settings);
            TickMonitor(force: true);
        }
    }

    /// <param name="fan">Fan index, or null for all fans.</param>
    /// <param name="speed">0-100, or <see cref="Protocol.AutoSpeed"/>.</param>
    public void SetSpeed(int? fan, float speed)
    {
        if (!(speed is >= 0 and <= 100 || speed == Protocol.AutoSpeed))
            throw new ArgumentException($"Speed must be 0-100 or {Protocol.AutoSpeed} (auto).");

        lock (_sync)
        {
            ThrowIfDisposed();
            var config = _config ?? (_settings.SelectedConfigId is { } id
                ? _configs.Load(id)
                : throw new InvalidOperationException("No config selected."));
            int count = config.FanConfigurations.Count;
            if (fan is { } f && (f < 0 || f >= count))
                throw new ArgumentException($"Fan index must be 0-{count - 1}.");

            NormalizeSpeeds(count);
            for (int i = 0; i < count; i++)
            {
                if (fan is null || fan == i)
                {
                    _settings.TargetFanSpeeds[i] = speed;
                    _engine?.SetTargetSpeed(i, speed);
                }
            }
            TrySave(_settings);

            // Apply immediately rather than waiting for the next poll (NBFC does the same).
            TickCore();
        }
    }

    public void SetReadOnly(bool readOnly)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            _engine?.SetReadOnly(readOnly);
            _settings.ReadOnly = readOnly;
            TrySave(_settings);
        }
    }

    public void SelectConfig(string id)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            var config = _configs.Load(id);
            bool restart = _engine is not null || _settings.Enabled;
            StopCore();

            if (_settings.TargetFanSpeeds.Count != config.FanConfigurations.Count)
                _settings.TargetFanSpeeds.Clear();
            _settings.SelectedConfigId = id;
            _lastError = null;
            TrySave(_settings);

            if (restart)
            {
                StartCore();
                _settings.Enabled = true;
                TrySave(_settings);
            }
            else
            {
                DropMonitor(); // same id after an edit: reload it
                TickMonitor(force: true);
            }
        }
    }

    public IReadOnlyList<string> ListConfigs() => _configs.ListIds();

    /// <summary>The selected config's curves: the saved user curves, or ones converted from the NBFC config.</summary>
    public ConfigCurves GetCurves()
    {
        lock (_sync)
        {
            string id = _settings.SelectedConfigId ?? throw new InvalidOperationException("No config selected.");
            var config = _config ?? _configs.Load(id);
            var saved = TryLoadCurves(id, config);
            var profile = saved ?? CurveProfile.FromNbfc(config);
            return new ConfigCurves(
                id,
                profile.CriticalTemperature,
                profile.Fans.Select((f, i) => new FanCurve(f.Name, f.Points
                    .OrderBy(p => p.Temperature)
                    .Select(p => new CurvePoint(p.Temperature, p.Speed)).ToArray(), profile.CriticalTemperatureFor(i),
                    ModeName(profile.ModeFor(i)))).ToArray(),
                ModeName(profile.Mode),
                profile.Hysteresis,
                profile.UpdatePeriodMs,
                Customized: saved is not null);
        }
    }

    /// <summary>
    /// A config as an nbfc-win bundle (JSON): the NBFC config, its sensor registers and saved curves. For the editor and
    /// export; <paramref name="id"/> null means the selected config.
    /// </summary>
    public string GetConfigBundle(string? id)
    {
        lock (_sync)
        {
            id ??= _settings.SelectedConfigId ?? throw new InvalidOperationException("No config selected.");
            var config = _configs.Load(id);
            SensorRegisters? sensors = null;
            try
            {
                sensors = _sensors.Load(id);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Ignoring the sensor registers for '{Config}'.", id);
            }
            return new ConfigBundle { Id = id, Config = config, Sensors = sensors, Curves = TryLoadCurves(id, config) }.ToJson();
        }
    }

    /// <summary>Validates and saves user curves for the selected config, then applies them.</summary>
    public void SaveCurves(ConfigCurves curves)
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            string id = _settings.SelectedConfigId ?? throw new InvalidOperationException("No config selected.");
            if (!string.Equals(curves.ConfigId, id, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The selected config changed while editing; reopen the curve editor.");

            var mode = ParseMode(curves.Mode);
            var profile = new CurveProfile(
                mode,
                curves.Hysteresis,
                curves.UpdatePeriodMs,
                curves.CriticalTemperature,
                curves.Fans.Select(f => new FanCurveDefinition(f.Name, f.Points
                    .OrderBy(p => p.Temperature)
                    .Select(p => new CurvePointDefinition(p.Temperature, p.Speed)).ToList(),
                    f.CriticalTemperature ?? curves.CriticalTemperature,
                    f.Mode is null ? mode : ParseMode(f.Mode))).ToList());

            var config = _configs.Load(id);
            if (profile.Validate(config.FanConfigurations.Count) is { } error)
                throw new ArgumentException(error);

            _curves.Save(id, profile);
            _logger.LogInformation("Saved fan curves for '{Config}' ({Mode}, hysteresis {Hysteresis} °C).", id, mode, profile.Hysteresis);
            RestartEngine();
        }
    }

    /// <summary>Deletes the user curves so the NBFC config's own thresholds apply again.</summary>
    public void ResetCurves()
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            string id = _settings.SelectedConfigId ?? throw new InvalidOperationException("No config selected.");
            if (!_curves.Delete(id))
                throw new InvalidOperationException($"Config '{id}' has no saved curves to reset.");
            _logger.LogInformation("Reset fan curves for '{Config}' to the NBFC config.", id);
            RestartEngine();
        }
    }

    private static string ModeName(CurveMode mode) => mode == CurveMode.Step ? CurveModes.Step : CurveModes.Linear;

    private static CurveMode ParseMode(string mode) => mode switch
    {
        CurveModes.Linear => CurveMode.Linear,
        CurveModes.Step => CurveMode.Step,
        _ => throw new ArgumentException($"Unknown curve mode '{mode}'."),
    };

    /// <summary>Saved curves for a config, or null if none or unusable (logged, NBFC thresholds are used instead).</summary>
    private CurveProfile? TryLoadCurves(string id, FanControlConfigV2 config)
    {
        try
        {
            var profile = _curves.Load(id);
            if (profile?.Validate(config.FanConfigurations.Count) is { } error)
            {
                _logger.LogWarning("Ignoring saved curves for '{Config}': {Error}", id, error);
                return null;
            }
            return profile;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Ignoring unreadable saved curves for '{Config}'.", id);
            return null;
        }
    }

    /// <summary>Reloads the config from disk if control is running (brief hand-back to the BIOS in between).</summary>
    private void RestartEngine()
    {
        DropMonitor(); // rebuilt with the new curves on the next tick
        if (_engine is null)
            return;
        StopCore();
        StartCore();
    }

    /// <summary>One control-loop iteration. Returns false if it failed (see <see cref="ServiceStatus.LastError"/>).</summary>
    public bool Tick()
    {
        lock (_sync)
            return TickCore();
    }

    public void Suspend()
    {
        lock (_sync)
        {
            if (_suspended || _disposed)
                return;
            _suspended = true;
            DropMonitor();
            if (_engine is { } engine)
                StopEngine(engine, "before suspend"); // hand fans back to the firmware while asleep
        }
    }

    public void Resume()
    {
        lock (_sync)
        {
            if (!_suspended || _disposed)
                return;
            _suspended = false;
            if (_engine is null)
            {
                TryAutoStart(force: true);
                return;
            }
            try
            {
                _engine.Start(_settings.ReadOnly); // re-applies initialization writes
            }
            catch (Exception ex)
            {
                _lastError = ex.Message; // TickCore retries Start on the next poll
                _logger.LogError(ex, "Re-initializing after resume failed.");
            }
        }
    }

    /// <param name="includeGpu">Also read the discrete GPU (outside the lock: the driver call can be slow).</param>
    public ServiceStatus GetStatus(bool includeGpu)
    {
        var status = GetStatus();
        if (!includeGpu || _disposed)
            return status;
        return status with { Gpu = _hardware.ReadGpu() };
    }

    public ServiceStatus GetStatus()
    {
        lock (_sync)
        {
            var engine = _engine;
            // Control off: the monitor's readings (no critical mode: nothing is controlled).
            var source = engine ?? (_monitorValid ? _monitor : null);
            bool controlling = engine is not null;
            FanInfo[] fans = source is null
                ? []
                : source.Fans.Select((f, i) => new FanInfo(
                    f.Name, f.TargetSpeed, f.CurrentSpeed, source.GetRequestedSpeed(i), f.AutoControl, controlling && f.CriticalMode,
                    float.IsFinite(f.Temperature) ? f.Temperature : null,
                    float.IsFinite(f.Temperature) ? (f.Sensor == FanSensor.Gpu ? "GPU" : "CPU") : null)).ToArray();

            return new ServiceStatus(
                Enabled: controlling,
                ReadOnly: _settings.ReadOnly,
                Suspended: _suspended,
                FailSafe: engine?.FailSafeActive ?? false,
                ConfigId: _settings.SelectedConfigId,
                NotebookModel: _config?.NotebookModel,
                Temperature: source?.Temperature,
                TemperatureSource: source?.TemperatureSourceName,
                Fans: fans,
                LastError: _lastError);
        }
    }

    /// <summary>Hands fans back to the firmware without changing the persisted Enabled flag; rejects further work.</summary>
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            DropMonitor();
            StopCore();

            // Last chance for any failed hand-back before the process exits.
            for (int i = 0; i < 3 && _pendingResets.Count > 0; i++)
            {
                if (i > 0)
                    Thread.Sleep(200);
                RetryPendingResets();
            }
            if (_pendingResets.Count > 0)
                _logger.LogCritical("Could not hand {Count} fan control session(s) back to the BIOS before exiting.", _pendingResets.Count);
        }
    }

    private void StartCore()
    {
        if (_engine is not null)
            return;

        var config = _configs.Load(_settings.SelectedConfigId!);
        var curves = TryLoadCurves(_settings.SelectedConfigId!, config);
        ApplySensors(_settings.SelectedConfigId!);
        var engine = new FanControlEngine(config, _hardware.GetEmbeddedController(), _hardware.GetTemperatureSource(), curves,
            _hardware.GetGpuTemperatureSource());

        NormalizeSpeeds(config.FanConfigurations.Count);
        for (int i = 0; i < config.FanConfigurations.Count; i++)
            engine.SetTargetSpeed(i, _settings.TargetFanSpeeds[i]);

        if (!_suspended)
        {
            try
            {
                engine.Start(_settings.ReadOnly);
            }
            catch
            {
                // Some initialization writes may already be applied (e.g. manual fan mode): undo them.
                if (!_settings.ReadOnly)
                {
                    try
                    {
                        engine.ForceReset();
                    }
                    catch (Exception resetEx)
                    {
                        _logger.LogError(resetEx, "Resetting the EC after a failed start failed; will retry.");
                        _pendingResets.Add(engine);
                    }
                }
                throw;
            }
        }

        DropMonitor();
        _engine = engine;
        _config = config;
        _lastError = null;
        _logger.LogInformation("Fan control started with config '{Config}' (read-only: {ReadOnly}).", _settings.SelectedConfigId, _settings.ReadOnly);
    }

    private void StopCore()
    {
        var engine = _engine;
        _engine = null;
        _config = null;
        if (engine is not null && StopEngine(engine, "on stop"))
            _logger.LogInformation("Fan control stopped.");
    }

    /// <summary>Stops an engine; if its reset fails, queues it for retry. Returns true on success.</summary>
    private bool StopEngine(FanControlEngine engine, string when)
    {
        try
        {
            engine.Stop();
            return true;
        }
        catch (Exception ex)
        {
            _lastError = $"Handing fans back to the BIOS {when} failed: {ex.Message}";
            _logger.LogError(ex, "Resetting the EC {When} failed; will retry.", when);
            if (!_pendingResets.Contains(engine))
                _pendingResets.Add(engine);
            return false;
        }
    }

    private void RetryPendingResets()
    {
        for (int i = _pendingResets.Count - 1; i >= 0; i--)
        {
            var engine = _pendingResets[i];
            // A queued engine that has since been restarted (resume) controls the fans again; nothing to undo.
            if (engine == _engine && engine.IsStarted)
            {
                _pendingResets.RemoveAt(i);
                continue;
            }
            try
            {
                engine.ForceReset();
                _pendingResets.RemoveAt(i);
                _logger.LogInformation("Pending hand-back to the BIOS succeeded.");
            }
            catch (Exception ex)
            {
                _lastError = $"Handing fans back to the BIOS failed: {ex.Message}";
            }
        }
    }

    /// <summary>Starts the engine when settings say it should run but it isn't (boot race, earlier failure).</summary>
    private bool TryAutoStart(bool force)
    {
        if (_disposed || _suspended || _engine is not null || !_settings.Enabled || _settings.SelectedConfigId is null)
            return true;

        long now = Environment.TickCount64;
        if (!force && now < _nextStartAttempt)
            return false;
        _nextStartAttempt = now + (long)StartRetryInterval.TotalMilliseconds;

        try
        {
            StartCore();
            return true;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            _logger.LogError(ex, "Could not start fan control; retrying in {Seconds} s.", StartRetryInterval.TotalSeconds);
            return false;
        }
    }

    private bool TickCore()
    {
        if (_disposed)
            return true;
        if (_pendingResets.Count > 0)
            RetryPendingResets();
        if (_suspended)
            return true;
        if (_engine is null)
        {
            bool ok = TryAutoStart(force: false) && _pendingResets.Count == 0;
            if (_engine is null)
                TickMonitor(force: false);
            return ok;
        }

        try
        {
            if (!_engine.IsStarted)
                _engine.Start(_settings.ReadOnly);
            _engine.Tick();
            _lastError = null;
            return _pendingResets.Count == 0;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            return false;
        }
    }

    /// <summary>The selected config's EC temperature registers for the hardware (none, or unreadable: LHM only).</summary>
    private void ApplySensors(string id)
    {
        SensorRegisters? sensors = null;
        try
        {
            sensors = _sensors.Load(id);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Ignoring the sensor registers for '{Config}'.", id);
        }
        _hardware.UseSensors(sensors);
    }

    /// <summary>Reads temperatures and fan speeds while control is off (see <see cref="_monitor"/>). Failures only blank the readings.</summary>
    private void TickMonitor(bool force)
    {
        if (_disposed || _suspended || _engine is not null || _settings.SelectedConfigId is not { } id)
        {
            DropMonitor();
            return;
        }
        if (_monitor is null || !string.Equals(_monitorConfig, id, StringComparison.OrdinalIgnoreCase))
        {
            DropMonitor();
            long now = Environment.TickCount64;
            if (!force && now < _nextMonitorAttempt)
                return;
            _nextMonitorAttempt = now + (long)StartRetryInterval.TotalMilliseconds;
            try
            {
                var config = _configs.Load(id);
                ApplySensors(id);
                var monitor = new FanControlEngine(config, _hardware.GetEmbeddedController(), _hardware.GetTemperatureSource(),
                    TryLoadCurves(id, config), _hardware.GetGpuTemperatureSource());
                NormalizeSpeeds(config.FanConfigurations.Count);
                for (int i = 0; i < config.FanConfigurations.Count; i++)
                    monitor.SetTargetSpeed(i, _settings.TargetFanSpeeds[i]);
                monitor.Start(readOnly: true);
                _monitor = monitor;
                _monitorConfig = id;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Monitoring while fan control is off is not available.");
                return;
            }
        }
        try
        {
            _monitor.Tick();
            _monitorValid = true;
        }
        catch (Exception ex)
        {
            _monitorValid = false;
            _logger.LogDebug(ex, "Reading temperatures while fan control is off failed.");
        }
    }

    private void DropMonitor()
    {
        _monitor?.Stop(); // read-only: writes nothing
        _monitor = null;
        _monitorConfig = null;
        _monitorValid = false;
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new InvalidOperationException("The service is shutting down.");
    }

    private void NormalizeSpeeds(int count)
    {
        var speeds = _settings.TargetFanSpeeds;
        if (speeds.Count > count)
            speeds.RemoveRange(count, speeds.Count - count);
        while (speeds.Count < count)
            speeds.Add(Protocol.AutoSpeed);
        for (int i = 0; i < count; i++)
        {
            if (!(speeds[i] is >= 0 and <= 100))
                speeds[i] = Protocol.AutoSpeed;
        }
    }

    private ServiceSettings? LoadSettings()
    {
        try
        {
            return _store.Load();
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Settings file {Path} is unreadable; starting with defaults.", _store.Path);
            return null;
        }
    }

    private void TrySave(ServiceSettings settings)
    {
        try
        {
            _store.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save settings to {Path}.", _store.Path);
        }
    }
}
