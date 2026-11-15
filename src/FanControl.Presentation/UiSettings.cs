using System.Text.Json;
using System.Text.Json.Serialization;

namespace FanControl.Presentation;

public enum AppTheme { System, Light, Dark }

/// <summary>Per-user UI preferences in %LocalAppData%\nbfc-win\app.json. Service settings live in the service.</summary>
public sealed class UiSettings
{
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "nbfc-win", "app.json");

    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Missing or unreadable file: defaults.</summary>
    public static UiSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllText(path), UiSettingsJsonContext.Default.UiSettings) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    /// <summary>Atomic write; failures are ignored (preferences are a convenience).</summary>
    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, UiSettingsJsonContext.Default.UiSettings));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(UiSettings))]
internal sealed partial class UiSettingsJsonContext : JsonSerializerContext;
