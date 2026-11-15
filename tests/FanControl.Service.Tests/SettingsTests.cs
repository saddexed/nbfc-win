using System.Xml.Linq;

namespace FanControl.Service.Tests;

public class SettingsTests
{
    // Verbatim shape of the user's C:\ProgramData\NbfcService\NbfcServiceSettings.xml
    internal const string NbfcSettingsXml = """
        <?xml version="1.0"?>
        <ServiceSettings xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <SettingsVersion>0</SettingsVersion>
          <SelectedConfigId>HP Pavilion Gaming 15-ec2xxx</SelectedConfigId>
          <Autostart>true</Autostart>
          <ReadOnly>false</ReadOnly>
          <TargetFanSpeeds>
            <float>101</float>
            <float>55.5</float>
          </TargetFanSpeeds>
        </ServiceSettings>
        """;

    [Fact]
    public void NbfcImport_ReadsAllFields()
    {
        var s = NbfcSettingsImporter.Parse(XDocument.Parse(NbfcSettingsXml));

        Assert.Equal("HP Pavilion Gaming 15-ec2xxx", s.SelectedConfigId);
        Assert.True(s.Enabled);
        Assert.False(s.ReadOnly);
        Assert.Equal([101f, 55.5f], s.TargetFanSpeeds);
    }

    [Fact]
    public void NbfcImport_MissingOrCorruptFile_ReturnsNull()
    {
        Assert.Null(NbfcSettingsImporter.TryImport(null));
        Assert.Null(NbfcSettingsImporter.TryImport(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xml")));

        string corrupt = Path.GetTempFileName();
        try
        {
            File.WriteAllText(corrupt, "<not closed");
            Assert.Null(NbfcSettingsImporter.TryImport(corrupt));
        }
        finally
        {
            File.Delete(corrupt);
        }
    }

    [Fact]
    public void Store_RoundTrips()
    {
        using var env = new TestEnvironment();
        var store = new SettingsStore(env.Paths.SettingsFile);
        Assert.Null(store.Load());

        store.Save(new ServiceSettings { SelectedConfigId = "X", Enabled = false, ReadOnly = true, TargetFanSpeeds = [10, 101] });
        var loaded = store.Load()!;

        Assert.Equal("X", loaded.SelectedConfigId);
        Assert.False(loaded.Enabled);
        Assert.True(loaded.ReadOnly);
        Assert.Equal([10f, 101f], loaded.TargetFanSpeeds);
        Assert.False(File.Exists(env.Paths.SettingsFile + ".tmp"));
    }

    [Fact]
    public void ConfigRepository_CopyToUserDirectory_NeverOverwrites()
    {
        using var env = new TestEnvironment();
        var repo = new ConfigRepository([env.UserConfigDir, env.ConfigDir]);
        string userCopy = Path.Combine(env.UserConfigDir, TestEnvironment.HpConfigId + ".xml");

        Assert.False(repo.CopyToUserDirectory("Missing"));
        Assert.True(repo.CopyToUserDirectory(TestEnvironment.HpConfigId));
        Assert.Equal(userCopy, repo.TryResolve(TestEnvironment.HpConfigId));

        File.WriteAllText(userCopy, "<edited/>");
        Assert.False(repo.CopyToUserDirectory(TestEnvironment.HpConfigId));
        Assert.Equal("<edited/>", File.ReadAllText(userCopy));
    }

    [Fact]
    public void DefaultPaths_PreferNbfcConfigsOverBundledOnes()
    {
        string[] dirs = ServicePaths.Default.ConfigDirectories;
        int nbfc = Array.FindIndex(dirs, d => d.Contains("NoteBook FanControl"));
        int bundled = Array.IndexOf(dirs, Path.Combine(AppContext.BaseDirectory, "Configs"));
        Assert.True(nbfc is >= 1 && nbfc < bundled, string.Join(" | ", dirs));
    }

    [Fact]
    public void ConfigRepository_ListsAndResolvesWithPriority()
    {
        using var env = new TestEnvironment();
        string second = Path.Combine(env.Root, "Second");
        Directory.CreateDirectory(second);
        File.WriteAllText(Path.Combine(second, "Other.xml"), "<x/>");
        File.WriteAllText(Path.Combine(second, TestEnvironment.HpConfigId + ".xml"), "<x/>");
        var repo = new ConfigRepository([env.ConfigDir, second, Path.Combine(env.Root, "missing")]);

        Assert.Equal([TestEnvironment.HpConfigId, "Other"], repo.ListIds());
        Assert.Equal(Path.Combine(env.ConfigDir, TestEnvironment.HpConfigId + ".xml"), repo.TryResolve(TestEnvironment.HpConfigId));
        Assert.Null(repo.TryResolve("nope"));
        Assert.Null(repo.TryResolve(@"..\..\Windows\win"));
        Assert.Equal(2, repo.Load(TestEnvironment.HpConfigId).FanConfigurations.Count);
    }
}
