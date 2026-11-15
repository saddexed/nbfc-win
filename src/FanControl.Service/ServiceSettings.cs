using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace FanControl.Service;

internal sealed class ServiceSettings
{
    public string? SelectedConfigId { get; set; }

    /// <summary>Whether fan control should run (persisted across restarts, like NBFC's Autostart).</summary>
    public bool Enabled { get; set; } = true;

    public bool ReadOnly { get; set; }

    /// <summary>Per-fan requested speed: 0-100, or 101 for auto.</summary>
    public List<float> TargetFanSpeeds { get; set; } = [];
}

internal sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string Path { get; } = path;

    public ServiceSettings? Load()
    {
        if (!File.Exists(Path))
            return null;
        return JsonSerializer.Deserialize<ServiceSettings>(File.ReadAllText(Path), Options);
    }

    /// <summary>Writes atomically (temp file + rename) so a crash never leaves a truncated file.</summary>
    public void Save(ServiceSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        string temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
        File.Move(temp, Path, overwrite: true);
    }
}

/// <summary>Imports NBFC's NbfcServiceSettings.xml (selected config, autostart, read-only, fan speeds).</summary>
internal static class NbfcSettingsImporter
{
    public static ServiceSettings? TryImport(string? path)
    {
        if (path is null || !File.Exists(path))
            return null;
        try
        {
            return Parse(XDocument.Load(path));
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or FormatException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static ServiceSettings Parse(XDocument doc)
    {
        var root = doc.Root ?? throw new FormatException("Empty NBFC settings file.");
        return new ServiceSettings
        {
            SelectedConfigId = (string?)root.Element("SelectedConfigId") is { Length: > 0 } id ? id : null,
            Enabled = ParseBool(root.Element("Autostart"), defaultValue: true),
            ReadOnly = ParseBool(root.Element("ReadOnly"), defaultValue: false),
            TargetFanSpeeds = root.Element("TargetFanSpeeds")?.Elements("float")
                .Select(e => float.Parse(e.Value, CultureInfo.InvariantCulture))
                .ToList() ?? [],
        };
    }

    private static bool ParseBool(XElement? element, bool defaultValue) =>
        element is null ? defaultValue : bool.Parse(element.Value);
}
