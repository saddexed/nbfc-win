using System.Text.Json;
using FanControl.Core;

namespace FanControl.Service;

/// <summary>
/// EC temperature registers per config (<c>&lt;id&gt;.json</c>, e.g. <c>{"cpuRegister":87,"gpuRegister":183}</c>). The first
/// directory with a file for the config wins (user data before the ones bundled with the install).
/// </summary>
internal sealed class SensorStore(string[] directories)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>The registers for a config, or null if none. Throws <see cref="InvalidDataException"/> for a bad file.</summary>
    public SensorRegisters? Load(string configId)
    {
        if (string.IsNullOrWhiteSpace(configId) || configId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return null;
        foreach (string directory in directories)
        {
            string path = Path.Combine(directory, configId + ".json");
            if (!File.Exists(path))
                continue;
            try
            {
                var sensors = JsonSerializer.Deserialize<SensorRegisters>(File.ReadAllText(path), Options)
                    ?? throw new InvalidDataException($"{path} is empty.");
                if (sensors.Validate() is { } error)
                    throw new InvalidDataException($"{path}: {error}");
                return sensors;
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"{path} is corrupt: {ex.Message}", ex);
            }
        }
        return null;
    }
}
