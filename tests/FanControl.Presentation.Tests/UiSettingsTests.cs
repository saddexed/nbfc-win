namespace FanControl.Presentation.Tests;

public sealed class UiSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nbfc-win-ui-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "app.json");

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void RoundTrips()
    {
        new UiSettings { Theme = AppTheme.Dark }.Save(FilePath);

        Assert.Equal(AppTheme.Dark, UiSettings.Load(FilePath).Theme);
        Assert.Contains("\"dark\"", File.ReadAllText(FilePath), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingOrCorrupt_GivesDefaults()
    {
        Assert.Equal(AppTheme.System, UiSettings.Load(FilePath).Theme);
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");
        Assert.Equal(AppTheme.System, UiSettings.Load(FilePath).Theme);
    }

    [Fact]
    public void ReadsNumericThemeFromOlderFiles()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ \"theme\": 1 }");
        Assert.Equal(AppTheme.Light, UiSettings.Load(FilePath).Theme);
    }
}
