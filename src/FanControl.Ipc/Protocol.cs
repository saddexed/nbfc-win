using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace FanControl.Ipc;

/// <summary>
/// Wire protocol: newline-delimited JSON over the named pipe <see cref="PipeName"/>.
/// The client writes one <see cref="IpcRequest"/> per line and reads one <see cref="IpcResponse"/> per line.
/// Serialization is source-generated (<see cref="ProtocolJsonContext"/>).
/// </summary>
public static class Protocol
{
    public const string PipeName = "nbfc-win.service";

    /// <summary>Fan speed value meaning "follow the temperature curve" (NBFC convention).</summary>
    public const float AutoSpeed = 101;

    public static string Serialize(IpcRequest value) => JsonSerializer.Serialize(value, ProtocolJsonContext.Default.IpcRequest);

    public static string Serialize(IpcResponse value) => JsonSerializer.Serialize(value, ProtocolJsonContext.Default.IpcResponse);

    public static T Deserialize<T>(string json) where T : class =>
        JsonSerializer.Deserialize(json, TypeInfo<T>()) ?? throw new JsonException("Empty message.");

    private static JsonTypeInfo<T> TypeInfo<T>() =>
        ProtocolJsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
        ?? throw new NotSupportedException($"{typeof(T).Name} is not part of the protocol.");
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(IpcRequest))]
[JsonSerializable(typeof(IpcResponse))]
public sealed partial class ProtocolJsonContext : JsonSerializerContext;

public static class Commands
{
    public const string Status = "status";
    public const string ListConfigs = "list-configs";
    public const string SetSpeed = "set-speed";
    public const string SetReadOnly = "set-readonly";
    public const string SetConfig = "set-config";
    public const string Start = "start";
    public const string Stop = "stop";
    public const string GetCurves = "get-curves";
    public const string SaveCurves = "save-curves";
    public const string ResetCurves = "reset-curves";
    public const string GetConfig = "get-config";
}

public static class CurveModes
{
    public const string Linear = "linear";
    public const string Step = "step";
}

/// <summary>One curve point: <see cref="Speed"/>% at <see cref="Temperature"/> °C.</summary>
public sealed record CurvePoint(int Temperature, float Speed);

/// <param name="CriticalTemperature">This fan's limit (°C, on its own sensor); null: <see cref="ConfigCurves.CriticalTemperature"/>.</param>
/// <param name="Mode">This fan's <see cref="CurveModes"/> value; null: <see cref="ConfigCurves.Mode"/>.</param>
public sealed record FanCurve(string Name, CurvePoint[] Points, int? CriticalTemperature = null, string? Mode = null);

/// <summary>MSI Afterburner-style curves for the selected config.</summary>
/// <param name="CriticalTemperature">Default limit for fans without their own (<see cref="FanCurve.CriticalTemperature"/>).
/// If any fan is above its limit, all fans run at 100% until every fan is below its own.</param>
/// <param name="Mode">Default for fans without their own (<see cref="FanCurve.Mode"/>): <see cref="CurveModes.Linear"/>
/// (interpolated) or <see cref="CurveModes.Step"/>.</param>
/// <param name="Hysteresis">°C the temperature must fall below the last speed change before the fan slows down.</param>
/// <param name="UpdatePeriodMs">The fan speed changes at most once per period.</param>
/// <param name="Customized">User curves are saved for this config (otherwise these are converted from the NBFC config).</param>
public sealed record ConfigCurves(
    string ConfigId,
    int CriticalTemperature,
    FanCurve[] Fans,
    string Mode,
    int Hysteresis,
    int UpdatePeriodMs,
    bool Customized = false)
{
    /// <summary>Reset is possible when user curves are saved.</summary>
    public bool CanReset => Customized;
}

/// <param name="Command">One of <see cref="Commands"/>.</param>
/// <param name="Fan">Fan index for set-speed; null means all fans.</param>
/// <param name="Speed">0-100, or <see cref="Protocol.AutoSpeed"/> for auto.</param>
/// <param name="Value">Boolean argument (set-readonly).</param>
/// <param name="ConfigId">Config id (file name without extension) for set-config.</param>
/// <param name="Gpu">status: also read the discrete GPU (<see cref="ServiceStatus.Gpu"/>). Only while a window shows it.</param>
public sealed record IpcRequest(
    string Command,
    int? Fan = null,
    float? Speed = null,
    bool? Value = null,
    string? ConfigId = null,
    ConfigCurves? Curves = null,
    bool? Gpu = null);

public sealed record IpcResponse(
    bool Ok,
    string? Error = null,
    ServiceStatus? Status = null,
    string[]? Configs = null,
    ConfigCurves? Curves = null,
    string? Bundle = null)
{
    public static IpcResponse Success(ServiceStatus? status = null) => new(true, Status: status);
    public static IpcResponse Failure(string error) => new(false, Error: error);
}

public sealed record ServiceStatus(
    bool Enabled,
    bool ReadOnly,
    bool Suspended,
    bool FailSafe,
    string? ConfigId,
    string? NotebookModel,
    float? Temperature,
    string? TemperatureSource,
    FanInfo[] Fans,
    string? LastError,
    GpuInfo? Gpu = null);

/// <summary>The discrete GPU. <see cref="Active"/> is false while it sleeps (D3); it isn't woken to read it.</summary>
public sealed record GpuInfo(string Name, bool Active, float? Temperature);

/// <param name="Temperature">The temperature this fan follows (°C).</param>
/// <param name="Sensor">"CPU" or "GPU": where <see cref="Temperature"/> comes from (GPU fans use the CPU while the GPU sleeps).</param>
public sealed record FanInfo(
    string Name,
    float TargetSpeed,
    float CurrentSpeed,
    float RequestedSpeed,
    bool AutoControl,
    bool CriticalMode,
    float? Temperature = null,
    string? Sensor = null);
