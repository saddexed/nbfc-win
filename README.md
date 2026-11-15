# nbfc-win

Notebook fan control for Windows 10/11: a modern replacement for
[NBFC](https://github.com/UraniumDonut/nbfc-revive) that loads **NBFC's XML model configs unchanged**.

> Status: pre-release (0.1.0). Developed and verified on an HP Pavilion Gaming 15-ec2xxx (Ryzen 7 5800H).
> Expect rough edges on other models; please report what works and what doesn't.

## Why

- **No WinRing0.** NBFC's WinRing0 driver is flagged by Defender (`HackTool:Win32/Winring0`) and blocked
  by Memory Integrity. nbfc-win talks to the embedded controller (EC) through the signed
  [PawnIO](https://pawnio.eu/) driver.
- **Modern CPU temperature.** LibreHardwareMonitorLib 0.9.6 (also PawnIO-based) supports Ryzen 5000 and newer.
- **Fail-safe.** If the temperature can't be read, the fans are handed back to the BIOS until it recovers.
- **A quiet tray app with a Windows 11 style window.** Live temperature in the tray icon, notifications
  only on real events (critical temperature, fail-safe, service lost) that time out on their own, and a
  dashboard window (CPU and GPU temperature, fans, config), with fan curves and settings in their own windows.
  One small process (about 16 MB). A sleeping hybrid-graphics GPU shows as inactive and isn't woken up.
- **Fan curve editor** in the style of MSI Afterburner: click to add points, drag to move, right-click
  to remove, linear or step mode, hysteresis and update period.

## Requirements

- Windows 10/11 x64
- [PawnIO](https://pawnio.eu/) installed
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64)
- To build: .NET 10 SDK

## Components

| Project | Output | Purpose |
|---|---|---|
| `src/FanControl.Service` | `NbfcWinService.exe` | Windows service: control loop, sleep/resume, settings, named pipe |
| `src/FanControl.Tray` | `NbfcWinTray.exe` | Tray icon (live temperature, menu, notifications), the dashboard, the fan curve editor and settings |
| `src/FanControl.Cli` | `fanctl.exe` | Command-line client (replaces `nbfc.exe`) |
| `src/FanControl.Probe` | `ec-probe2.exe` | Read-only EC and temperature probe (replaces `ec-probe.exe`) |
| `src/FanControl.Core` | library | NBFC config model and engine (port of NBFC's `StagWare.FanControl`), curves |
| `src/FanControl.Hardware` | library | PawnIO EC I/O, ACPI EC protocol, EC mutexes, LHM temperatures |
| `src/FanControl.Ipc` | library | JSON-lines pipe protocol and client |
| `src/FanControl.Presentation` | library | UI logic, unit-tested (curve editor model, status texts, autostart, UI settings) |

## Build and test

```powershell
dotnet build FanControl.slnx
dotnet test FanControl.slnx
```

## Try it without installing

Only one program may drive the fans, so stop NBFC first. In an admin PowerShell:

```powershell
Stop-Service NbfcService
.\src\FanControl.Service\bin\Debug\net10.0-windows\NbfcWinService.exe
```

In a second terminal (no admin needed):

```powershell
.\src\FanControl.Cli\bin\Debug\net10.0\fanctl.exe status
.\src\FanControl.Tray\bin\Debug\net10.0-windows\NbfcWinTray.exe
```

Starting the tray opens the window; later it lives in the notification area (click the icon).

Ctrl+C in the service terminal hands the fans back to the BIOS. To go back to NBFC:

```powershell
Start-Service NbfcService
```

## Install

1. Install [PawnIO](https://pawnio.eu/) and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).
2. Run `nbfc-win-<version>-x64.msi`.

The installer checks both. It installs to `C:\Program Files\nbfc-win`, stops and disables NBFC,
registers and starts the `nbfc-win` service (automatic start, restart on failure), starts the tray for
every user at sign-in, and adds a Start menu entry. Uninstall it from Settings > Apps: that stops the service (the fans go back to
the BIOS) and re-enables NBFC. Your settings in `C:\ProgramData\nbfc-win` are kept.

Unattended: `msiexec /i nbfc-win-<version>-x64.msi /qn`. Add `KEEPNBFC=1` to leave NBFC's service alone.

### Build the installer

```powershell
dotnet build installer\nbfc-win.wixproj -c Release
```

Output: `installer\bin\Release\nbfc-win-<version>-x64.msi`. It publishes all apps first, so it
takes a minute. The version comes from `Directory.Build.props`.

### Install from source (development)

In an admin PowerShell, from the repo root (needs the .NET 10 SDK; framework-dependent):

```powershell
.\scripts\Install.ps1
.\scripts\Uninstall.ps1
```

`Install.ps1` takes `-KeepNbfc`; `Uninstall.ps1` takes `-RemoveFiles` and `-RemoveData`. Use either the
scripts or the MSI, not both: each refuses to run over the other.

## Coming from NBFC

On first start the service imports NBFC's selected config, fan speeds and read-only flag from
`C:\ProgramData\NbfcService\NbfcServiceSettings.xml`.

Configs are looked up by name (file name without `.xml`) in this order:

1. `C:\ProgramData\nbfc-win\Configs` (your own configs)
2. `C:\Program Files (x86)\NoteBook FanControl\Configs` (NBFC's, in case you edited one)
3. `<install dir>\Configs` (the 256 configs from nbfc-revive, bundled with nbfc-win)

The config imported from NBFC is copied to the first folder, so it keeps working after NBFC is
uninstalled, even if it was your own config.

Data lives in `C:\ProgramData\nbfc-win`: `settings.json`, `Configs\`, and `Curves\<config>.json`
(custom fan curves). The service restricts this folder to SYSTEM and Administrators, because the
service applies whatever it finds there.

## fanctl

```text
fanctl [status]                     temperature, fan speeds, mode
fanctl set <fan|all> <0-100|auto>   fan by index (0, 1) or name (CPU, GPU)
fanctl readonly <on|off>
fanctl config list
fanctl config set <name>
fanctl start | stop                 stop hands the fans back to the BIOS
```

## Behaviour

- **Without a custom curve** the config's temperature thresholds apply with NBFC's exact semantics:
  one step per poll, up when the temperature reaches the next step's `UpThreshold`, down at the
  current step's `DownThreshold`, on a 6 s moving average.
- **With a custom curve** (Fan curves on the dashboard or in the tray menu) the fans follow (temperature, speed) points,
  Afterburner style: increases apply immediately; decreases wait until the temperature has dropped by
  the hysteresis since the last speed change; the speed changes at most once per update period.
  "Reset to default" returns to the config's thresholds.
- Each fan follows its own sensor: a fan named after the GPU follows the discrete GPU temperature (the CPU's while
  the GPU sleeps), the others the CPU. (NBFC drives every fan from the CPU.)
- Each fan has its own critical temperature (set per fan in Fan curves). If any fan's temperature goes above its
  limit, all fans go to 100% until every fan is below its own limit. (NBFC uses one limit and keeps 100% until 15 °C
  below it.)
- On stop, read-only, sleep and service shutdown, fans with `ResetRequired` get their
  `FanSpeedResetValue` (typically: hand control back to the BIOS).
- EC access holds both `Global\Access_EC` (PawnIO/LibreHardwareMonitor convention) and
  `Global\Access_ISABUS.HTP.Method` (OpenHardwareMonitor/NBFC), so it never interleaves with those tools.
- The pipe allows SYSTEM, Administrators and interactive users (the same trust model as NBFC).

## Licence

GPL-3.0-or-later, like NBFC, from which the control engine is ported. See [LICENSE](LICENSE) and
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
