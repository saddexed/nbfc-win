using System.ComponentModel;
using System.Diagnostics;
using FanControl.Core.Configuration;

namespace FanControl.Tray;

/// <summary>
/// Installing configs and starting the EC Sensor Finder setup. The service's data folder is writable by admins only
/// (a config tells the SYSTEM service which EC registers to write), so installing runs a second, elevated copy of the
/// tray: <c>NbfcWinTray --install &lt;bundle.json&gt;</c> (one UAC prompt).
/// </summary>
internal static class ConfigActions
{
    public const string InstallFlag = "--install";
    private const int ErrorCancelled = 1223; // the user said no at the UAC prompt

    /// <summary>Next to the tray when installed; in a source checkout, the finder project's build of the same configuration.</summary>
    public static string FinderExecutable { get; } = FindFinder();

    private static string FindFinder()
    {
        string installed = Path.Combine(AppContext.BaseDirectory, "EcSensorFinder.exe");
        if (File.Exists(installed))
            return installed;
        // src\FanControl.Tray\bin\<Configuration>\<tfm>\ -> src\FanControl.SensorFinder\bin\<Configuration>\<tfm>\
        var tfm = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        if (tfm.Parent is { } configuration && configuration.Parent?.Parent?.Parent is { } src)
        {
            string dev = Path.Combine(src.FullName, "FanControl.SensorFinder", "bin", configuration.Name, tfm.Name, "EcSensorFinder.exe");
            if (File.Exists(dev))
                return dev;
        }
        return installed;
    }

    /// <summary>The elevated side. Exit code 0: installed; otherwise the message is in <c>&lt;bundle&gt;.error</c>.</summary>
    public static int RunInstall(string path)
    {
        try
        {
            ConfigInstaller.Install(ConfigBundle.Read(path), ConfigInstaller.DefaultDataDirectory);
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            try
            {
                File.WriteAllText(path + ".error", ex.Message);
            }
            catch (Exception writeEx) when (writeEx is IOException or UnauthorizedAccessException)
            {
            }
            return 1;
        }
    }

    /// <summary>Installs <paramref name="bundle"/> after a UAC prompt. Null: installed; "": the user cancelled; otherwise the problem.</summary>
    public static async Task<string?> InstallAsync(ConfigBundle bundle)
    {
        string folder = Path.Combine(Path.GetTempPath(), "nbfc-win");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".json");
        bundle.Write(path);
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"{InstallFlag} \"{path}\"",
            });
            if (process is null)
                return "Could not start the installer.";
            await process.WaitForExitAsync();
            if (process.ExitCode == 0)
                return null;
            return File.Exists(path + ".error") ? await File.ReadAllTextAsync(path + ".error") : $"Installing failed (exit code {process.ExitCode}).";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return "";
        }
        catch (Win32Exception ex)
        {
            return ex.Message;
        }
        finally
        {
            TryDelete(path);
            TryDelete(path + ".error");
        }
    }

    /// <summary>Starts EC Sensor Finder in setup mode (UAC prompt). Null if it isn't installed or was cancelled.</summary>
    public static Process? StartFinderSetup()
    {
        if (!File.Exists(FinderExecutable))
            return null;
        try
        {
            // Elevated from the start: otherwise the finder relaunches itself elevated and this process exits at once.
            return Process.Start(new ProcessStartInfo(FinderExecutable) { UseShellExecute = true, Verb = "runas", Arguments = "--setup" });
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
