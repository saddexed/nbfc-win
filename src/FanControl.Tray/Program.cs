using System.Runtime.InteropServices;

namespace FanControl.Tray;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
#pragma warning disable WFO5001 // follow the Windows light/dark setting (experimental API)
        Application.SetColorMode(SystemColorMode.System);
#pragma warning restore WFO5001

        // Dev aid: NbfcWinTray --preview <dir> renders the tray icons and each window page to PNG.
        // Before the single-instance check, so it also works while a tray is running.
        if (args is ["--preview", var dir])
        {
            IconPreview.Write(dir);
            return;
        }

        // Elevated helper (see ConfigActions): installs a config bundle into the service's data folder and exits.
        if (args is [ConfigActions.InstallFlag, var bundle])
        {
            Environment.ExitCode = ConfigActions.RunInstall(bundle);
            return;
        }

        // One instance per user. A second launch (Start menu, shortcut) asks the running one to show its window.
        using var showRequested = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\nbfc-win.Tray.Show");
        using var singleInstance = new Mutex(initiallyOwned: true, @"Local\nbfc-win.Tray", out bool isFirst);
        if (!isFirst)
        {
            AllowSetForegroundWindow(AsfwAny);
            showRequested.Set();
            return;
        }

        // Autostart passes --tray: sit in the notification area without opening the window.
        bool openWindow = !args.Contains(Presentation.Autostart.TrayOnlyFlag, StringComparer.OrdinalIgnoreCase);
        using var context = new TrayContext(showRequested, openWindow);
        Application.Run(context);
    }

    private const int AsfwAny = -1;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
