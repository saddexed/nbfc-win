namespace FanControl.Core.Configuration;

/// <summary>
/// Writes a <see cref="ConfigBundle"/> where the service looks for it: <c>Configs\&lt;id&gt;.xml</c>,
/// <c>Sensors\&lt;id&gt;.json</c> (always written, so "no registers" overrides a bundled file) and, if the bundle has
/// curves, <c>Curves\&lt;id&gt;.json</c>. Needs write access to the data directory (admin: the service locks it down).
/// </summary>
public static class ConfigInstaller
{
    public static string DefaultDataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "nbfc-win");

    /// <summary>Validates and installs. Throws <see cref="ArgumentException"/> with every problem if invalid.</summary>
    public static void Install(ConfigBundle bundle, string dataDirectory)
    {
        if (!ConfigBundle.IsValidId(bundle.Id))
            throw new ArgumentException($"\"{bundle.Id}\" can't be used as a config name.");
        var errors = ConfigValidator.Validate(bundle.Config, bundle.Sensors);
        if (bundle.Curves?.Validate(bundle.Config.FanConfigurations.Count) is { } curveError)
            errors.Add("Curves: " + curveError);
        if (errors.Count > 0)
            throw new ArgumentException(string.Join(Environment.NewLine, errors));

        NbfcConfigLoader.Save(bundle.Config, Path.Combine(dataDirectory, "Configs", bundle.Id + ".xml"));
        WriteJson(Path.Combine(dataDirectory, "Sensors", bundle.Id + ".json"), bundle.Sensors ?? new SensorRegisters());
        if (bundle.Curves is not null)
            WriteJson(Path.Combine(dataDirectory, "Curves", bundle.Id + ".json"), bundle.Curves);
    }

    private static void WriteJson<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, System.Text.Json.JsonSerializer.Serialize(value, ConfigBundle.JsonOptions));
        File.Move(temp, path, overwrite: true);
    }
}
