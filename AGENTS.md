# AGENTS.md

> Project name: **nbfc-win** (renamed from "FanControl" on 2026-11-16 to avoid confusion with
> Rem0o's FanControl). User-visible names use nbfc-win; the C# projects and namespaces keep the
> `FanControl.*` prefix (as NBFC's own `StagWare.FanControl` does).

Guidance for AI agents working in this repo. Read this, then `FILES.md` (where things are) and
`TODO.md` (what's pending) before changing anything.

## What this is

A replacement for **NBFC** ([nbfc-revive](https://github.com/UraniumDonut/nbfc-revive)) on Windows 11,
built for the user's **HP Pavilion Gaming 15-ec2xxx** (Ryzen 7 5800H). It keeps NBFC's core
behaviour and reads NBFC's XML model configs unchanged, but:

- talks to the embedded controller (EC) through the signed **PawnIO** driver instead of WinRing0
  (Defender flags WinRing0 as `HackTool:Win32/Winring0`; Memory Integrity blocks it);
- reads CPU temperature with **LibreHardwareMonitorLib 0.9.6** (PawnIO-based, supports Zen 3);
- adds a fail-safe, a WinForms tray app with a main window, and an **MSI Afterburner-style fan
  curve editor**;
- ships **EC Sensor Finder** (`EcSensorFinder.exe`), a read-only GUI that helps non-experts find
  temperature and fan registers on unknown laptops (guided idle/load/cooldown test, memory-scanner-style
  search, live register grid, watch graph).

The original motivation was NBFC's buggy GUI (notifications that don't go away until you open the window).

## The user and how to work with them

- **Shell:** Windows + PowerShell. The agent's Bash tool is Git Bash and is **not elevated**.
  Anything that touches hardware (service, probe, install script) needs admin, so the **user runs
  those**. Give them PowerShell commands.
- **Never put a full stop right after a command** in prose or lists. The user copies commands
  literally; `dotnet build FanControl.slnx -c Release.` has failed twice because of this. Put
  commands in their own code block.
- When the user types `! <command>` it runs in Git Bash, which **strips Windows backslashes**.
  Suggest forward slashes, or run it for them.
- The user asked to use **ultracode / multi-agent workflows sparingly**. One adversarial review
  workflow per milestone has been acceptable. Do implementation inline.
- Prefer minimal diffs, follow the existing style, write tests for new logic, and run build + tests
  before reporting. Don't run installs or stop NBFC without asking.
- **Git:** public repo at https://github.com/saddexed/nbfc-win (`main`; first preview tagged
  `v0.1.0-preview.1`). Commit and push only when the user asks. No AI attribution (no `Co-Authored-By`)
  in commits, tags, PRs or release notes (user's call, 2026-11-20).
- **CI and releases** (`.github/workflows/ci.yml`): every push and PR to `main` builds and tests on `windows-latest`.
  Pushing a `v<Version>` tag (prerelease if it has a suffix, e.g. `v0.1.0-preview.2`) also builds the MSI and publishes
  the GitHub release (creates it with generated notes, or replaces the MSI on an existing one). The tag must match
  `Version` in `Directory.Build.props`. Release through the workflow only, never by building and uploading locally
  (user's call, 2026-12-12).
- The user decides UX. For example, they chose "click to add a point, right-click to remove" for the curve
  editor, and Afterburner semantics for ramping.
- **UI copy: labels, not explanations.** No description lines under self-explanatory settings, no tooltips
  restating the label, no "this does X so that Y" sentences. Show state ("Running", a path) or a short reason
  when something is unavailable; one line at most. (The user called the earlier verbose copy "bs", 2026-11-17.)

## Hardware facts (verified on the user's laptop)

- EC fan registers (decimal, from the user's own NBFC config):

  | Fan | Write register | Read register |
  |---|---|---|
  | CPU | 45 | 47 |
  | GPU | 44 | 46 |

  Raw values are 0–100. Writing **255 hands the fan back to the BIOS** (`FanSpeedResetValue`).
- Verified with `ec-probe2 monitor 46 47 44 45`: read registers track written values (60→59/60, 20→18/20).
- Found with EC Sensor Finder (BIOS controlling the fans, game load; recording in
  `tests\FanControl.Core.Tests\Fixtures\hp-15-ec2xxx-bios-game.csv`):

  | Register(s) | Meaning |
  |---|---|
  | 90 (0x5A; copy in 87, about 1 s behind) | CPU temperature (matches LHM Tctl/Tdie within 1 °C; confirmed by the user) |
  | 183 (0xB7) | GPU temperature (matches the RTX 3050 within 1 °C) |
  | 47 | CPU fan duty read-back. **0 = fan off** at idle under BIOS control |
  | 46 | GPU fan duty read-back (about 52 at idle under BIOS control) |
  | 178+179 (little-endian) | CPU fan RPM (0 when off, about 2900 under load) |
  | 176+177 (little-endian) | GPU fan RPM (about 2500 at idle, about 3300 under load) |
  | 44, 45 | Write registers; read 255 while the BIOS is in control |
- CPU sensor: `AMD Ryzen 7 5800H with Radeon Graphics - Core (Tctl/Tdie)`, around 60–70 °C at idle and
  light load.
- PawnIO 2.1 is installed (`C:\Program Files\PawnIO`; PawnIOLib reports 2.0.0). NBFC is installed at
  `C:\Program Files (x86)\NoteBook FanControl`, with its settings in `C:\ProgramData\NbfcService`.

## Architecture (one paragraph)

`FanControl.Service` (Windows service running as LocalSystem, or as a console app when started elevated) owns a
`FanControlHost`. The host loads settings and the selected NBFC config, plus an optional curve profile, and
drives a `FanControlEngine` (Core) on a timer. The engine reads the temperature (`ITemperatureSource`
→ LHM), runs one `Fan` per configured fan, and reads and writes EC registers through `IEmbeddedController`
(Hardware: ACPI EC protocol over `PawnIoEcPorts`, serialized by `EcMutexLock`). Clients (`fanctl`
CLI, the tray, the app) talk to the service over a named pipe (`nbfc-win.service`) using newline-delimited
JSON (`FanControl.Ipc`). The UI is **one WinForms process** (`NbfcWinTray.exe`): tray icon plus **one window** with
tabs at the top (Dashboard, Fan curves, Settings); Setup and the config editor open as sub-pages with a back arrow
(user's call, 2026-11-17: no sidebar, everything in one window except EC Sensor Finder, which needs admin). Compact
layout with grouped cards; the window fits each page until the user resizes it. Drawn with the custom controls in
`src\FanControl.Tray\Ui` (`FluentTheme` colours/fonts, cards, toggle, slider, dropdown, number box...). UI logic
lives in `FanControl.Presentation` (tested). WinUI 3 was tried and dropped on 2026-11-17 (user's call: 75 MB install
and 157 MB RAM for three pages); don't bring it back without asking.

## Key decisions and why (don't undo without reason)

- **NBFC semantics are ported exactly** from nbfc-revive's C# source (`Core/StagWare.FanControl`), not
  from nbfc-linux:
  - The curve moves at most one threshold step per poll: up when temp ≥ the *next* step's UpThreshold,
    down when temp ≤ the *current* step's DownThreshold.
  - Temperature is averaged over the last 6 s.
  - Critical mode: above `CriticalTemperature` all fans go to 100%; below it, back to the curve. **Deliberate
    deviation:** NBFC stays critical until 15 °C below; the user wants no gap (2026-11-17).
- **Per-fan sensors and limits (user's design, 2026-11-17; deviates from NBFC, where everything follows the CPU):**
  - A fan whose name mentions the GPU ("GPU", "VGA") follows the discrete GPU temperature (`IGpuTemperatureSource`,
    `DiscreteGpuMonitor` in the service); every other fan follows the CPU. While the GPU sleeps (D3) or doesn't
    report, GPU fans use the CPU temperature. A GPU failure never triggers the fail-safe. No GPU fan: the GPU is never read.
  - Each fan has its own critical temperature and curve mode (curve profile `FanCurveDefinition.CriticalTemperature`
    / `.Mode`, falling back to the profile's; without a profile, the config's critical temperature for all). Hysteresis
    and update period stay global (Afterburner). Critical mode is **shared**: any fan above its limit puts all fans at 100% (fixed
    speeds too) until every fan is below its own limit.
  - Unverified: whether reading the GPU every 2 s keeps an idle hybrid-graphics dGPU from sleeping.
- **Temperatures: EC first, LibreHardwareMonitor second (user's call, 2026-11-17).** NBFC's XML has no temperature
  register, so registers live in `Sensors\<configId>.json` (`{"cpuRegister":90,"gpuRegister":183}`; ProgramData first,
  then the install's `Sensors`, which ships the user's HP). `FallbackTemperatureSource` reads the EC register and uses
  LHM when there's no register, no EC access, or an implausible byte (0 or 128+). The GPU temperature also comes from
  the EC when a register is set (only while Plug and Play says the GPU is in D0, as before).
- **Setup and config editor (user's design, 2026-11-17):** with no config selected the tray opens a setup window:
  scan (EC Sensor Finder `--setup`, elevated: guided discovery, register editing, "Save and use" installs the config plus the found
  temperature registers, switches the service to read-only and selects it), a known (bundled) model, a blank config, or
  import an NBFC XML / nbfc-win bundle (`*.nbfcwin.json`: NBFC config + sensor registers + curves, `ConfigBundle`).
  New and imported configs open in the config editor (every NBFC field plus the temperature registers); Settings has
  Config > Edit (current config via `get-config`) and Add (the setup page).
  **Installing needs admin:** the data folder is admin-only because a config makes the SYSTEM service write EC
  registers, so the editor installs through an elevated copy of the tray (`NbfcWinTray --install <bundle>`, UAC) and
  then sends `set-config`. Don't move config writes into the pipe (any interactive user could then make SYSTEM write
  arbitrary EC registers).
- **Control off still monitors:** with fan control stopped the host runs a read-only engine (never writes the EC; the
  BIOS keeps the fans), so status reports temperatures and the BIOS's fan speeds. Its fans never report critical mode.
  - A forced reset always makes 3 attempts.
- **Afterburner curves** (`HysteresisCurve`, used only when a profile exists for the config):
  - (temperature, speed) points, Linear or Step.
  - Increases apply immediately.
  - Decreases wait until temp ≤ (temperature at the last speed change) − hysteresis. The reference
    temperature is re-latched on *every* change, increases and decreases alike.
  - The speed changes at most once per update period.
  - Source: Unwinder's posts on Guru3D (example: last increase at 65 °C with 15 °C hysteresis → next
    decrease at 50 °C).
  - Profiles live in `ProgramData\nbfc-win\Curves\<configId>.json` because NBFC's XML has no fields
    for hysteresis or period. No profile means pure NBFC behaviour; "Reset to default" deletes the file.
- **EC locking:** take both `Global\Access_EC` (the PawnIO/LHM convention) and
  `Global\Access_ISABUS.HTP.Method` (OpenHardwareMonitor's mutex, which NBFC's ECWindows plugin uses,
  confirmed via `WaitIsaBusMutex` in its DLL). Named mutexes are re-entrant; the engine holds the lock
  across a whole update.
- **Windows' own ACPI EC driver shares the EC with no lock**, and occasionally consumes our response
  byte. That is why `EmbeddedController` retries a whole transaction up to 5 times, and why the
  control loop only logs failures after 3 failed polls in a row. Do not "fix" this by draining OBF.
- **Fail-safe and reset robustness** (from an adversarial review):
  - If the temperature can't be read, fans are handed to the BIOS. `FailSafeActive` is set only once
    that hand-back has succeeded; otherwise it is retried on every tick.
  - Reset writes are isolated per fan, so one failure doesn't skip the others.
  - Failed resets are queued in `_pendingResets` and retried on each tick and on dispose.
  - A start that fails partway is undone with `ForceReset`.
  - The host retries start every 10 s while `Enabled` is set (covers a boot race with PawnIO).
  - After `Dispose`, every command is rejected.
- **Security:**
  - The service locks `C:\ProgramData\nbfc-win` to SYSTEM and Administrators (read-only for Users)
    at startup (`SecureDataDirectory`). Otherwise any user could drop configs or curves that the SYSTEM
    service would apply.
  - The pipe allows SYSTEM, Administrators and Interactive users (the same trust model as NBFC). The
    Interactive rule needs `Synchronize`.
- **Tray:**
  - Plain WinForms `NotifyIcon`. Notifications fire only on transitions (critical, fail-safe, lost
    service) and time out on their own.
  - The icon is digits drawn to fill the whole icon (Bahnschrift SemiCondensed), at the real DPI
    size, in taskbar-theme colours. `GraphicsPath` must use `FillMode.Winding`; otherwise the "4" gets
    a hole.

## Build, test, run

```powershell
dotnet build FanControl.slnx
dotnet test FanControl.slnx
```

Expect all tests green (four test projects). The window isn't unit-tested (its logic is, in
`FanControl.Presentation`), so check it visually.

- **Visual check without a GUI session:**

  ```powershell
  src\FanControl.Tray\bin\Debug\net10.0-windows\NbfcWinTray.exe --preview <dir>
  ```

  It writes `window-<page>-<light|dark>.png` for every page (sample data) and `icons-dark.png` /
  `icons-light.png`, then exits. Works while a tray is running. Read the PNGs to review UI changes. The
  title bar isn't captured (Windows draws it). The finder has the same aid:
  `src\FanControl.SensorFinder\bin\Debug\net10.0-windows\EcSensorFinder.exe --preview <dir>`
  (writes `finder-*.png`), and `--demo` runs it live against a simulated EC without admin.
- **EC Sensor Finder rules:** three main views: Discover (Guided test and Search), Registers, and Watch.
  Registers is read-only until **Edit values** is enabled; double-click writes one byte (0–255), right-click
  restores that register's previous edit, and Reset edited restores all edited registers to their value before
  the first edit. Every original is journalled to `ProgramData\EC Sensor Finder\pending-restore.txt`
  *before* its first write, then restored on close, unhandled exception, and (via the journal) on the next start
  after a crash. The register editor does not use guided-test candidates. Journal rules (audit fixes, 2026-11-17; user's calls):
  only an exact read-back clears it (a failed read is a failed attempt; a register that keeps reading back
  something else is "unverified" and the journal **stays**); an unreadable, untrusted (owner not
  Administrators/SYSTEM) or unconfirmed journal is never deleted automatically and blocks editing until the user
  clears it in the dialog after confirming a full power-off (archived as `pending-restore.cleared-*.txt`, not
  deleted). The journal folder is locked to SYSTEM/Administrators. Saved reports keep the recording's own model ("Unknown" or the
  demo marker for loaded/simulated runs), so a re-saved foreign recording still warns on load. Keep `ec-probe2` write-free. Its heuristics live
  in Core (`Discovery/`) and are tested against `SimulatedEc`; when changing them, check a wide seed range
  (a temporary 300-seed sweep was clean at the time of writing), because adjacent registers easily form
  fake 16-bit RPM pairs (e.g. the HP's fan duties at 44–47). Also run them against the three real HP
  recordings (`Fixtures\hp-15-ec2xxx-bios-*.csv`, `RealRecordingTests.EveryRecording_FindsTheWholeConfig`).
  Lessons from those (2026-11-20):
  - EC reads sometimes return a status byte (0x90, 0x80, 45, 30) for one sample, so analysis despikes first.
  - Fans may only react once the cooldown starts.
  - 132 of NBFC's 307 fans are inverted, so fans score on change in either direction.
  - Fans that step together are paired with RPMs in register order.
  - Write candidates prefer the offset that fits every fan.
  - Gap: 44% of NBFC fans write to their own read register, which the write test can't check yet.
  - The register editor watches each write (`WriteStickCheck`). On the HP, the EC puts 46/47 straight back
    (they're read-backs), and the editor says so.
- **GPU reference:** the finder reads the discrete GPU temperature (`LhmGpuTemperatureSource`) as a second
  reference so it can label GPU temperature registers.
- **GPU on the dashboard:** status requests with `Gpu: true` (sent while the dashboard window is open) add the
  discrete GPU (`GpuInfo`). It is only read while Plug and Play reports it in D0 (`DiscreteGpuMonitor`, shared with
  the GPU fans, 2 s cache); in D3 it shows "--" and "Inactive" without touching the driver.
- **Config builder:** Setup's Registers view uses guided results for read registers and editable fields for
  write/reset values, then saves an NBFC XML config (`ConfigBuilder`, saved to `ProgramData\nbfc-win\Configs`).
  Critical temperature defaults to 90 °C (NBFC's
  75 would leave a Ryzen laptop in critical mode); temperature steps are NBFC's defaults. Polling NVAPI can wake a sleeping Optimus dGPU,
  which is acceptable for a few minutes of diagnostics but **not** for the always-on service; the service only reads
  the GPU while it is already in D0 (EC register first).
- **Locked files:** a running `NbfcWinService.exe` (Release, usually) or `NbfcWinTray.exe`
  locks its `bin` folder, so builds fail with MSB3021/MSB3027. Build the other configuration, or ask
  the user to stop it. Use `tasklist /FI "IMAGENAME eq NbfcWinService.exe"` to check.
- **Running for real (user, in an admin PowerShell):** stop NBFC first (`Stop-Service NbfcService`),
  then run `src\FanControl.Service\bin\Release\net10.0-windows\NbfcWinService.exe`. Ctrl+C hands
  the fans back to the BIOS.
- **Installer (MSI, the user-facing install):** `dotnet build installer\nbfc-win.wixproj -c Release` →
  `installer\bin\Release\nbfc-win-<version>-x64.msi` (framework-dependent, about 4 MB; checks for the .NET 10 Desktop Runtime). WiX **5** on purpose (WiX 6+
  adds the OSMF fee EULA). Not in the solution because publishing is slow. Check MSI changes by reading its
  tables (Windows Installer COM, database opened read-only); never install it without the user.
  Never change `UpgradeCode`.
- **Install from source:** `scripts\Install.ps1` publishes to `C:\Program Files\nbfc-win`, disables NBFC,
  registers the service with restart-on-failure, and adds tray autostart (HKCU). `scripts\Uninstall.ps1`
  reverses it. Scripts and MSI refuse to run over each other (same service name).
- **Tray autostart:** the MSI writes HKLM Run (all users); the toggle (tray menu, Settings) then shows greyed out, and
  Task Manager > Startup apps is the way to turn it off. Script installs use HKCU, which the toggle controls. Every
  autostart entry passes `--tray` (start without the window); any other launch opens the window, and a second launch
  signals the running tray (`Local\nbfc-win.Tray.Show`) to bring its window up.
- **Configs:** 256 nbfc-revive configs live in `src\FanControl.Service\Configs` (published to `<install dir>\Configs`).
  Lookup order is ProgramData → NBFC's folder → bundled, so a user-edited NBFC config wins over the stock copy.
  On first run the config imported from NBFC is copied to `ProgramData\nbfc-win\Configs`.

## Gotchas

- **Stopping processes:** stop test instances by PID, never by name: the user's installed tray and service
  share the names (an earlier `Stop-Process -Name NbfcWinTray` may have closed the installed tray).
- **The user's laptop:** the MSI was installed and later uninstalled (2026-11-17). Check with
  `sc query nbfc-win` before assuming a running service. Reinstalling the MSI upgrades it (same-version
  upgrades are allowed).
- **Hiding UI rows:** use `SetShown(bool)` and `IsShown()` (`Collapse` in `FluentControls.cs`), not `Visible`, in anything
  layout reads. `Visible` is false for every control until its window is shown, so windows measured their content as
  empty before showing.
- **Icon glyphs (Segoe Fluent Icons):** write them as `\uXXXX` escapes. Typing them produces invisible
  private-use characters (or empty strings) that are hard to review.

- Bash heredocs with complex C# content sometimes break in this environment. Write Python patch
  scripts to a temp dir (outside the repo) and run them, or use the Edit/Write tools.
- A hook rewrites some Bash commands (`rtk ...`). If auto mode says "no verdict", re-issue the exact
  rewritten command it quotes.
- The NBFC config the user runs stores speeds such as `60.0000038`, so compare floats with a tolerance.
- `SecureDataDirectory.Ensure` needs admin. It runs in the service's `Program.cs`, never in tests.
- `ServicePaths` has 5 parameters: settings file, config dirs (user, bundled, NBFC), NBFC settings
  file, curves dir, and sensor dirs (optional). `TestEnvironment` mirrors this layout in a temp folder.
