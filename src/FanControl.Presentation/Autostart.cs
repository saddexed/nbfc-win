using Microsoft.Win32;

namespace FanControl.Presentation;

public enum AutostartState
{
    /// <summary>Not started with Windows for this user.</summary>
    Off,
    /// <summary>Started for this user (HKCU Run; script installs). The user can toggle it.</summary>
    User,
    /// <summary>Started for every user by the MSI (HKLM Run). Changed in Task Manager > Startup apps.</summary>
    Machine,
}

/// <summary>Tray autostart via the Run keys. The paths are parameters so tests can use a scratch key.</summary>
public sealed class Autostart(RegistryKey userRoot, RegistryKey machineRoot, string runKeyPath = Autostart.RunKeyPath)
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "NbfcWinTray";

    /// <summary>Starts the tray without opening its window (sign-in).</summary>
    public const string TrayOnlyFlag = "--tray";

    public static Autostart Default { get; } = new(Registry.CurrentUser, Registry.LocalMachine);

    public AutostartState State
    {
        get
        {
            if (HasValue(machineRoot))
                return AutostartState.Machine;
            return HasValue(userRoot) ? AutostartState.User : AutostartState.Off;
        }
    }

    /// <summary>Turns the per-user entry on or off. Has no effect while the MSI's machine entry exists.</summary>
    public void SetUserEnabled(bool enabled, string trayExecutable)
    {
        using var key = userRoot.CreateSubKey(runKeyPath);
        if (enabled)
            key.SetValue(ValueName, $"\"{trayExecutable}\" {TrayOnlyFlag}");
        else if (key.GetValue(ValueName) is not null)
            key.DeleteValue(ValueName);
    }

    private bool HasValue(RegistryKey root)
    {
        using var key = root.OpenSubKey(runKeyPath);
        return key?.GetValue(ValueName) is not null;
    }
}
