using System.Text.Json;
using System.Text.Json.Serialization;

namespace FanControl.Core.Configuration;

/// <summary>
/// An nbfc-win config: the NBFC model config plus what NBFC's XML can't hold (EC temperature registers, fan curves),
/// in one JSON file. <see cref="Id"/> is the config's name (its file name without extension).
/// </summary>
public sealed class ConfigBundle
{
    public const int CurrentFormat = 1;
    public const string FileExtension = ".nbfcwin.json";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public int Format { get; set; } = CurrentFormat;
    public string Id { get; set; } = "";
    public FanControlConfigV2 Config { get; set; } = new();
    public SensorRegisters? Sensors { get; set; }
    public CurveProfile? Curves { get; set; }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    /// <summary>Throws <see cref="InvalidDataException"/> if it isn't a bundle this version understands.</summary>
    public static ConfigBundle Parse(string json)
    {
        ConfigBundle? bundle;
        try
        {
            bundle = JsonSerializer.Deserialize<ConfigBundle>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Not an nbfc-win config: {ex.Message}", ex);
        }
        if (bundle is null)
            throw new InvalidDataException("Not an nbfc-win config: empty file.");
        if (bundle.Format is < 1 or > CurrentFormat)
            throw new InvalidDataException($"This nbfc-win config is format {bundle.Format}; this version reads up to {CurrentFormat}.");
        bundle.Config ??= new FanControlConfigV2();
        bundle.Config.FanConfigurations ??= [];
        bundle.Config.RegisterWriteConfigurations ??= [];
        foreach (var fan in bundle.Config.FanConfigurations)
        {
            fan.TemperatureThresholds ??= [];
            fan.FanSpeedPercentageOverrides ??= [];
        }
        return bundle;
    }

    public static ConfigBundle Read(string path) => Parse(File.ReadAllText(path));

    public void Write(string path)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, ToJson());
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>An NBFC XML config as a bundle (no sensor registers, no curves); the id is the file name.</summary>
    public static ConfigBundle FromNbfcXml(string path) => new()
    {
        Id = Path.GetFileNameWithoutExtension(path),
        Config = NbfcConfigLoader.Load(path),
    };

    /// <summary>A file name (without extension) usable as a config id; invalid characters become '_'.</summary>
    public static string IdFor(string model)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(model.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
        return name.Length == 0 ? "My laptop" : name;
    }

    public static bool IsValidId(string id) =>
        !string.IsNullOrWhiteSpace(id) && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && id.Trim('.', ' ').Length > 0
        && id == id.Trim();
}
