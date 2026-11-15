using Microsoft.Win32;

namespace FanControl.Presentation.Tests;

/// <summary>Runs against scratch keys under HKCU\Software\nbfc-win-tests-*, never the real Run keys.</summary>
public sealed class AutostartTests : IDisposable
{
    private readonly string _root = @"Software\nbfc-win-tests-" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _user;
    private readonly RegistryKey _machine;

    public AutostartTests()
    {
        _user = Registry.CurrentUser.CreateSubKey(_root + @"\user");
        _machine = Registry.CurrentUser.CreateSubKey(_root + @"\machine");
    }

    public void Dispose()
    {
        _user.Dispose();
        _machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
    }

    [Fact]
    public void UserToggle_RoundTrips()
    {
        var autostart = new Autostart(_user, _machine, "Run");
        Assert.Equal(AutostartState.Off, autostart.State);

        autostart.SetUserEnabled(true, @"C:\nbfc-win\NbfcWinTray.exe");
        Assert.Equal(AutostartState.User, autostart.State);
        using (var run = _user.OpenSubKey("Run"))
            Assert.Equal("\"C:\\nbfc-win\\NbfcWinTray.exe\" --tray", run!.GetValue(Autostart.ValueName));

        autostart.SetUserEnabled(false, "ignored");
        Assert.Equal(AutostartState.Off, autostart.State);
        autostart.SetUserEnabled(false, "ignored"); // already off: no error
    }

    [Fact]
    public void MachineEntry_Wins()
    {
        using (var run = _machine.CreateSubKey("Run"))
            run.SetValue(Autostart.ValueName, "x");
        var autostart = new Autostart(_user, _machine, "Run");

        Assert.Equal(AutostartState.Machine, autostart.State);
    }
}
