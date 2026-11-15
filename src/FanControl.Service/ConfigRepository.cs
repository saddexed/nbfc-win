using FanControl.Core.Configuration;

namespace FanControl.Service;

/// <summary>
/// Finds NBFC XML configs by id (file name without extension) across several directories; the
/// first directory containing an id wins (user configs first, then bundled, then NBFC's).
/// </summary>
internal sealed class ConfigRepository(IReadOnlyList<string> directories)
{
    public IReadOnlyList<string> ListIds() =>
        directories
            .Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.xml"))
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    public string? TryResolve(string id) => FindIn(directories, id);

    /// <summary>
    /// Copies config <paramref name="id"/> into the first (user) directory if it currently resolves to
    /// another one, so it survives the source going away (e.g. NBFC being uninstalled). Returns whether
    /// a copy was made. An existing user copy is never overwritten.
    /// </summary>
    public bool CopyToUserDirectory(string id)
    {
        string? source = TryResolve(id);
        if (source is null || directories.Count == 0)
            return false;
        string target = Path.Combine(directories[0], id + ".xml");
        if (File.Exists(target))
            return false;
        Directory.CreateDirectory(directories[0]);
        File.Copy(source, target);
        return true;
    }

    public FanControlConfigV2 Load(string id)
    {
        string path = TryResolve(id) ?? throw new ArgumentException($"Config '{id}' was not found.");
        var config = NbfcConfigLoader.Load(path);
        if (config.FanConfigurations.Count == 0)
            throw new InvalidDataException($"Config '{id}' has no fans.");
        return config;
    }

    private static string? FindIn(IEnumerable<string> dirs, string id)
    {
        if (!IsValidId(id))
            return null;
        foreach (var dir in dirs)
        {
            string path = Path.Combine(dir, id + ".xml");
            if (File.Exists(path))
                return path;
        }
        return null;
    }

    private static bool IsValidId(string id) =>
        !string.IsNullOrWhiteSpace(id) && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && id is not ("." or "..");
}
