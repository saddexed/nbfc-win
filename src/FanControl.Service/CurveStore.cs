using System.Text.Json;
using System.Text.Json.Serialization;
using FanControl.Core.Configuration;

namespace FanControl.Service;

/// <summary>Stores user fan curves as JSON, one file per config id (<c>&lt;id&gt;.json</c>).</summary>
internal sealed class CurveStore(string directory)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public bool Exists(string configId) => File.Exists(PathFor(configId));

    /// <summary>The saved profile, or null if none. Throws <see cref="InvalidDataException"/> if the file is corrupt.</summary>
    public CurveProfile? Load(string configId)
    {
        string path = PathFor(configId);
        if (!File.Exists(path))
            return null;
        try
        {
            return JsonSerializer.Deserialize<CurveProfile>(File.ReadAllText(path), Options)
                ?? throw new InvalidDataException("Empty curve file.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Curve file {path} is corrupt: {ex.Message}", ex);
        }
    }

    public void Save(string configId, CurveProfile profile)
    {
        Directory.CreateDirectory(directory);
        string path = PathFor(configId);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(profile, Options));
        File.Move(temp, path, overwrite: true);
    }

    public bool Delete(string configId)
    {
        string path = PathFor(configId);
        if (!File.Exists(path))
            return false;
        File.Delete(path);
        return true;
    }

    private string PathFor(string configId)
    {
        if (string.IsNullOrWhiteSpace(configId) || configId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || configId is "." or "..")
            throw new ArgumentException($"'{configId}' is not a valid config name.");
        return Path.Combine(directory, configId + ".json");
    }
}
