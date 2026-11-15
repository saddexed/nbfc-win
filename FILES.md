# FILES.md

Map of the repo. Build outputs (`bin/`, `obj/`) are omitted.

## Root

| File | Purpose |
|---|---|
| `FanControl.slnx` | Solution (all `src` and `tests` projects). |
| `README.md` | User-facing overview, build/run/install instructions. |
| `AGENTS.md` | Agent guidance: user preferences, decisions and rationale, gotchas. |
| `FILES.md` | This file. |
| `TODO.md` | Pending and unverified work. |
| `LICENSE`, `THIRD-PARTY-NOTICES.md` | GPL-3.0-or-later (engine ported from NBFC); third-party components and licences. |
| `Directory.Build.props` | Shared version (0.1.0) and product metadata for all projects. |
| `.gitignore` | Build output, IDE files, `--preview` PNGs. |
| `scripts/Install.ps1` | Admin, development install (refuses if the MSI is installed): publish to `Program Files\nbfc-win`, disable NBFC, register the `nbfc-win` service (auto start, restart on failure, `failureflag`), tray autostart. |
| `installer/nbfc-win.wixproj` | WiX 5 MSI project (not in the solution): publishes Service, Tray, App, Cli, SensorFinder, Probe framework-dependent (win-x64) to `obj\publish`, then builds `bin\Release\nbfc-win-<version>-x64.msi`. ICE43/ICE57 suppressed (per-machine shortcuts). |
| `installer/Package.wxs` | MSI: PawnIO launch condition, refuses over a script install, service (auto, LocalSystem, restart on failure + `sc failureflag`), stops/disables NBFC (`KEEPNBFC=1` skips; re-enabled on uninstall), HKLM tray autostart, Start menu shortcuts, closes the tray, WixUI_Minimal with "start tray" checkbox. `UpgradeCode` must never change. |
| `installer/License.rtf` | GPL text for the installer's licence page, generated from `LICENSE`. |
| `scripts/Uninstall.ps1` | Admin: remove the service and tray autostart, re-enable NBFC; `-RemoveFiles` / `-RemoveData` options. |

## src/FanControl.Core (net10.0): pure logic, no hardware

| File | Purpose |
|---|---|
| `Abstractions.cs` | `IEmbeddedController` (re-entrant `AcquireLock` plus byte/word read and write), `ITemperatureSource`, `FanStatus`. |
| `Configuration/FanControlConfigV2.cs` | NBFC XML config model (`FanControlConfigV2`, `FanConfiguration`, `TemperatureThreshold`, overrides, register writes) with NBFC defaults. |
| `Configuration/NbfcConfigLoader.cs` | `Load` (XML, DTD prohibited) and `Save` (atomic). `Save` is currently unused (see TODO). |
| `Configuration/ConfigBundle.cs` | nbfc-win config file (`*.nbfcwin.json`): NBFC config + `SensorRegisters` + `CurveProfile`, format version, parse/write, `FromNbfcXml`, `IdFor`/`IsValidId`. |
| `Configuration/ConfigValidator.cs` | User-facing checks of an NBFC config (ranges with byte/word registers, fan names, thresholds, overrides, register writes, sensor registers). |
| `Configuration/ConfigInstaller.cs` | Writes a bundle to `Configs\<id>.xml`, `Sensors\<id>.json` (always) and `Curves\<id>.json` (if any) after validating; `DefaultDataDirectory`. |
| `Configuration/CurveProfile.cs` | Afterburner-style curve profile (hysteresis, update period, default mode and critical temperature, per-fan points, mode and critical temperature, `ModeFor`, `CriticalTemperatureFor`), `Validate(fanCount)`, `FromNbfc(config)` conversion (hysteresis 5 °C). |
| `EcTemperatureSources.cs` | `SensorRegisters` (EC temperature registers per config, `Plausible` byte check), `EcTemperatureSource`, `FallbackTemperatureSource` (EC first, LHM when it fails). |
| `SpeedCurves.cs` | `ISpeedCurve`; `ThresholdCurve` (NBFC steps); `HysteresisCurve` (Afterburner: interpolate, immediate increase, latched-hysteresis decrease, update period). |
| `TemperatureThresholdManager.cs` | Exact port of NBFC's step selection (one step per poll; duplicate ordering matches NBFC). |
| `ArithmeticMeanTemperatureFilter.cs` | Port of NBFC's 6 s moving average. |
| `Fan.cs` | Port of NBFC `Fan`: percent↔raw (overrides, independent read range, words), auto/fixed speed, critical mode (passed in by the engine, or its own limit; exits below it, NBFC waits for 15 °C below), reset. Takes an optional `ISpeedCurve`. |
| `Discovery/RegisterAnalyzer.cs` | EC Sensor Finder heuristics: `EcSample` (snapshot + reference temperature + `TestPhase`), scores each register as CpuTemperature / GpuTemperature (copies merged) / Temperature (other) / FanSpeed / FanRpm (16-bit pair) with plain-language reasons; drops constant and noisy (counter/flag) registers. |
| `Discovery/FanWriteTest.cs` | Fan test state machine (baseline → write, re-asserted → observe → restore + read-back → settle back), `IFanTestEc`, `FanSignals`, `FindCandidates` (neighbours of a fan duty register that held still; 255 first, then 0), `ChooseTestValue`/`TooHotToSlow` (CPU and GPU). Only an exact read-back confirms a restore. |
| `Discovery/FanRoleSuggester.cs` | Suggests CPU/GPU per found fan (partial correlation of duty with each temperature); only when obvious, else null. |
| `Discovery/ConfigBuilder.cs` | `FoundFan` → NBFC `FanControlConfigV2` (critical 90 °C, default thresholds), `FileNameFor`. |
| `Discovery/RecordingCsv.cs` | Loads the finder's raw-readings CSV back into `EcSample`s (tests, "Load a previous run"); `ComputerModelFor` reads the model from the report saved next to it (null for none, unreadable, blank or `UnknownModel`; `DemoModel` for simulated runs). |
| `Discovery/RegisterSearch.cs` | Memory-scanner-style narrowing (changed / unchanged / up / down / between) with undo. |
| `Discovery/SimulatedEc.cs` | Deterministic fake laptop EC (temperatures, fan duties, RPM, distractors) for the finder's demo mode and tests. |
| `FanControlEngine.cs` | Port of NBFC's update loop as a synchronous `Tick()`: register writes, re-init when a fan drifts >15%, read-only switching, fail-safe, robust `ResetEc` (per-write isolation, 3 forced attempts, `ResetPending`), `ForceReset`, optional `CurveProfile`. |

## src/FanControl.Hardware (net10.0-windows): real hardware

| File | Purpose |
|---|---|
| `IEcPortIo.cs` | `IEcPortIo` (raw port read/write) and `IEcLock`. |
| `EmbeddedController.cs` | ACPI EC protocol (0x80 read / 0x81 write on 0x66/0x62, IBF/OBF waits), 5 retries, word access; implements Core `IEmbeddedController`. |
| `EcMutexLock.cs` | Holds `Global\Access_EC` and `Global\Access_ISABUS.HTP.Method`; handles abandoned mutexes; rolls back partial acquisition. |
| `PawnIoEcPorts.cs` | P/Invoke to `PawnIOLib.dll` (resolved from the PawnIO install dir), loads the embedded `LpcACPIEC` module, `ioctl_pio_read` / `ioctl_pio_write`. |
| `PawnIO/LpcACPIEC.bin` | Signed PawnIO module (PawnIO.Modules 0.2.11), embedded resource. |
| `PawnIO/COPYING`, `PawnIO/README.md` | LGPL licence; provenance and SHA-256. |
| `LhmGpuTemperatureSource.cs` | Discrete GPU temperature via LHM (NVIDIA > discrete AMD > Intel Arc; integrated GPUs skipped). Null while the GPU sleeps. Polling can wake a hybrid-graphics dGPU: the finder uses it directly, the service only through `DiscreteGpuMonitor`. |
| `DisplayAdapters.cs` | Display adapters with vendor and current power state (D0/D3) via SetupAPI; asks Plug and Play, so it doesn't wake the GPU. |
| `DiscreteGpuMonitor.cs` | Discrete GPU for the dashboard: `Active: false` while in D3 (not touched), temperature only while in D0 (`EcTemperature` register first, else LHM); 2 s cache. |
| `LhmCpuTemperatureSource.cs` | LibreHardwareMonitor CPU temperature; sensor preference `Core (Tctl/Tdie)` > `CPU Package` > … |

## src/FanControl.Ipc (net10.0): wire protocol

| File | Purpose |
|---|---|
| `Protocol.cs` | Pipe name, source-generated JSON (`ProtocolJsonContext`), `Commands` (status, list-configs, set-speed, set-readonly, set-config, start, stop, get-curves, save-curves, reset-curves), `IpcRequest`/`IpcResponse` (`Gpu: true` on status reads the discrete GPU), `ServiceStatus`, `FanInfo`, `GpuInfo`, `CurveModes`, `CurvePoint`, `FanCurve`, `ConfigCurves`. |
| `FanControlClient.cs` | One-connection-per-request client; `ServiceUnavailableException`. |

## src/FanControl.Service (Worker, net10.0-windows): `NbfcWinService.exe`

| File | Purpose |
|---|---|
| `Program.cs` | Host setup: secures the data dir, Windows service lifetime (with power events when running as a service), DI, exit code 1 on fault. |
| `ServicePaths.cs` | Settings file, config search dirs (ProgramData → NBFC → install dir), NBFC settings file, curves dir, sensor dirs (ProgramData → install dir). |
| `SensorStore.cs` | EC temperature registers per config id (`Sensors\<id>.json`; first directory wins; bad file throws `InvalidDataException`). |
| `ServiceSettings.cs` | `ServiceSettings` (selected config, enabled, read-only, fan speeds), atomic JSON `SettingsStore`, `NbfcSettingsImporter`. |
| `ConfigRepository.cs` | List and resolve NBFC configs by id across dirs (first wins), with id validation; `CopyToUserDirectory` (used for the config imported from NBFC). |
| `Configs/*.xml`, `Configs/README.md` | 256 NBFC configs from nbfc-revive (commit in the README), copied to the output and published to `<install dir>\Configs`. |
| `CurveStore.cs` | JSON curve profiles per config id (`Load` throws `InvalidDataException` if corrupt; `Save` is atomic). |
| `HardwareFactory.cs` | Lazily opens PawnIO EC and the LHM sensor once; leak-safe on partial failure; `UseSensors` (EC registers: CPU via `FallbackTemperatureSource`, GPU via the monitor); `ReadGpu` (`DiscreteGpuMonitor`). |
| `FanControlHost.cs` | Central orchestrator (single lock): start/stop, speeds, read-only, config selection, curves (get/save/reset), tick, suspend/resume, start retry, pending-reset retry, dispose semantics, status; read-only monitor engine while control is off (temperatures and BIOS fan speeds, never critical). |
| `ControlLoopService.cs` | Ticks the host every poll interval; logs only persistent failures; disposes the host on stop; `BackgroundFault`. |
| `PipeServer.cs` | Named pipe server with an ACL (SYSTEM/Admins full, Interactive read/write + Synchronize); resilient accept loop. |
| `IpcDispatcher.cs` | Maps `IpcRequest` to host calls; converts expected exceptions into error responses. |
| `PowerAwareServiceLifetime.cs` | `WindowsServiceLifetime` subclass: suspend → host.Suspend, resume → host.Resume. |
| `SecureDataDirectory.cs` | Protected DACL on `ProgramData\nbfc-win` (admin required). |
| `app.manifest` | `requireAdministrator` (for console runs). |
| `appsettings.json`, `Properties/launchSettings.json` | Worker template defaults (logging). |

## src/FanControl.Cli: `fanctl.exe`

| File | Purpose |
|---|---|
| `Program.cs` | `status`, `set <fan|all> <0-100|auto>` (fan index or name), `readonly on|off`, `config list|set`, `start|stop`. |

## src/FanControl.Tray (WinForms, net10.0-windows): `NbfcWinTray.exe`

Tray icon and its windows in one process (about 16 MB with the window open): the dashboard (main window), Fan curves
and Settings (with About), each its own window. Launching it opens the dashboard; autostart passes `--tray`; a second
launch signals the running one (`Local\nbfc-win.Tray.Show`).

| File | Purpose |
|---|---|
| `Program.cs` | `--preview`, single instance + show signal, `--tray`, system colour mode. |
| `TrayContext.cs` | NotifyIcon, 2 s polling (1 s with a window open; GPU only while the dashboard is open), transition notifications, context menu (fans, toggles, Fan curves), the three windows (`ShowWindow`, `ShowCurves`, `ShowSettings`, theme broadcast), requests (`SendForResultAsync`). |
| `ConfigActions.cs` | `--install` (elevated side: installs a bundle) and `InstallAsync` (UAC, then reports the problem or cancel); starts EC Sensor Finder `--setup` elevated; finds the finder next to the tray or in the dev build. |
| `TrayIconRenderer.cs` | Temperature digits filling the icon at the real DPI size, theme-aware colours (`IconTone`). |
| `IconPreview.cs` | `--preview`: icon sheets, each window and the open config list in light and dark with sample data. |
| `Ui/FluentTheme.cs` | Windows 11 colours (light/dark, flattened WinUI resources, `Divider`), user accent from the registry, Segoe UI Variable type ramp (semibold via the named-instance families), `ApplyTo` (themes a control tree), `Rounded`, `DrawText`/`TextWidth` helpers. |
| `Ui/FluentControls.cs` | `IThemed`, `Collapse` (`SetShown`/`IsShown`: hiding that layout can read before the window shows), `FluentControl` base (takes focus on mouse down, so an edited number box commits first), `CardPanel`, `CardStack` (rows with dividers, height follows), `CardRow` (transparent painted row), `SettingRow` (title/caption + right controls), `ControlRow` (left/right groups of controls and texts, wraps when narrow), `ToggleSwitch`, `InfoBar`, `FluentSlider`, `FluentButton`, `FluentCheckBox`, `IconButton`. |
| `Ui/FluentInputs.cs` | `FluentNumberBox` (commit on Enter/blur/spin; wheel only while focused; `SetSilently` always replaces the text, otherwise stale text was committed to another fan), `SelectorBar` (segmented, Left/Right keys). |
| `Ui/FluentDropDown.cs` | Rounded dropdown; `DropDownList` popup draws only the visible rows (256 configs open instantly), filter box above 12 items (`ListFilter`), scrollbar, keyboard. |
| `Ui/MainForm.cs` | The one window: `NavBar` tabs (Dashboard, Fan curves, Settings) and a page stack for sub-pages (Setup, config editor) with a back arrow; fits each page (`LogicalWidth`, `PreferredHeight`, footer) until the user resizes; asks pages before leaving or closing (`CanLeaveAsync`); DWM-tinted title bar; `ShowTabAsync`, `ShowSetup`, `ShowEditor`, `EditCurrentConfigAsync`. |
| `Ui/NavBar.cs` | Top bar: tabs with an accent underline, or back arrow + page title; keyboard (Left/Right, Backspace, Alt+Left). |
| `Ui/PageView.cs` | A page: stacked full-width rows (12 px margin, 8 px gaps), optional fill row (curve graph), `PreferredHeight`/`MinimumContentHeight`, `Title`, `LogicalWidth`/`LogicalMinimum`, `Footer`, `OnDisplayed`, `CanLeaveAsync`; scrolls only while the content is taller than the window (scrollbar width reserved up front; leftover scrollbars reset). |
| `Ui/DashboardView.cs`, `FanRow.cs` | `DashboardHeader` (painted CPU/GPU temperature, GPU "--" and "Inactive" while asleep, state dot, settings button, config, Fan curves), message, fan control / read-only card, one `FanRow` per fan (temperature it follows, meter, Auto, slider usable while Auto is on and applied when it's turned off; 3 s edit grace). |
| `Ui/CurvesView.cs`, `CurveGraphControl.cs` | Curve editor around `CurveEditorModel`: toolbar (fan, its mode and critical temperature), graph filling the window (add/drag/right-click remove, keys, live marker), point + all-fans row, footer (copy, reset, save state, discard, save); Save/Discard/Cancel and Reset via `TaskDialog`. |
| `Ui/FluentEditors.cs` | `FluentTextBox`, `SectionHeader`, `GridRow<T>` (themed editable table in a card: Add/Remove, per-cell parse, invalid values marked and reverted). |
| `Ui/ConfigEditorView.cs` | Config editor page: general, temperature registers, fans (selector, registers, speed and read range, reset, thresholds, overrides), register writes; footer (first problem, Export bundle/XML, Save &amp; use via UAC + `set-config`); asks before discarding. |
| `Ui/SetupView.cs` | Setup page: scan (EC Sensor Finder `--setup`), known model, new, import NBFC, import nbfc-win. |
| `Ui/SettingsView.cs` | Theme, autostart, data folder, EC Sensor Finder (only when installed); `AboutRow` (version, links, wrapped licence). |

## src/FanControl.Presentation (net10.0-windows): UI logic without UI

Used by the tray's window; tested in `FanControl.Presentation.Tests`.

| File | Purpose |
|---|---|
| `ConfigEditorModel.cs` | Config editor state: working copy of a bundle, fan add/remove (drops curves that no longer fit), selected fan, temperature registers, name that follows the model for new configs, `Validate`, dirty tracking, `ToBundle`. |
| `CurveEditorModel.cs` | Curve editor state: per-fan sorted points with unique temperatures, add/remove/move (clamped between neighbours)/nudge, selection, hysteresis/period and per-fan mode/critical with limits, `CurvePath()` (what the fans follow, incl. the critical jump), axis range, copy to other fans (points and mode), dirty tracking, `ToConfigCurves`, `MarkSaved`; `EditablePoint`. |
| `StatusText.cs` | State, CPU/GPU temperature text and tone (60/75 °C), the most important message (fail-safe > critical > error), fan texts (`FanTemperature` names the sensor when it isn't the fan's), `CanWrite`, slider value (kept while in Auto). |
| `ListFilter.cs` | Type-to-filter for long lists: every word must appear. |
| `Autostart.cs` | Tray autostart: HKLM Run (MSI, read-only here) vs HKCU Run (user toggle, writes `--tray`); registry roots injectable for tests. |
| `UiSettings.cs` | `%LocalAppData%\nbfc-win\app.json` (theme), source-generated JSON. |

## src/FanControl.SensorFinder (WinForms): `EcSensorFinder.exe`

GUI for finding sensor registers on unknown laptops, aimed at non-experts. Read-only except explicit edits in the Registers view. Elevates itself via UAC
(manifest is asInvoker so `--demo`/`--preview` work unelevated).

| File | Purpose |
|---|---|
| `Program.cs` | Self-elevation, PawnIO error → offer demo, `--demo`, `--preview <dir>`. |
| `RegisterSources.cs` | `IRegisterSource`; `HardwareRegisterSource` (PawnIO EC, one lock per 256-register sweep, cancellable, keeps last value on a busy read and reports it via `WasRead`, LHM CPU temperature as reference; every access and `Dispose` share a gate, so disposal waits for a sweep); `DemoRegisterSource` (`SimulatedEc`). |
| `MainForm.FanTest.cs` | Registers view: double-click edits, right-click restores the prior value, Reset edited restores each original; setup config grid and Save config. |
| `RestoreJournal.cs` | Crash safety: each original value is saved before its first write (folder locked to SYSTEM/Administrators, owner checked), restored at next start; unreadable/untrusted/unconfirmed notes block edits. `JournalDialog`: TaskDialog that clears (archives) a blocking note after a power-off confirmation. |
| `CpuStress.cs` | Built-in load: one busy thread per logical core, below-normal priority. |
| `MainForm.cs` | Three views: Discover (Guided test and Search subviews), Registers (live map and optional setup config), Watch (graph vs CPU temperature). Samples once per second on a background task. |
| `RegisterGrid.cs` | 16×16 live register map: change flash, activity tint, click to watch, optional edit and restore events. |
| `LineChart.cs` | Minimal multi-series line chart. |
| `Preview.cs` | Renders all tabs with a simulated test to `finder-*.png`. |

## src/FanControl.Probe: `ec-probe2.exe` (admin)

| File | Purpose |
|---|---|
| `Program.cs` | Read-only EC probe: `info`, `read <regs>`, `dump`, `monitor [regs] [-i ms] [-n count]`, `temp` (LHM). No write command, by design. |
| `app.manifest` | `requireAdministrator`. |

## tests

| Project | Covers |
|---|---|
| `FanControl.Core.Tests` | Config loading (HP fixture, all installed NBFC configs if present), threshold manager, filter, `Fan`, engine (register writes, reset robustness, fail-safe), `HysteresisCurve` (incl. Unwinder's example), `CurveProfile` validation and conversion, finder heuristics and search (`DiscoveryTests.cs`, simulated EC, several seeds), and against the user's three real recordings (`RealRecordingTests.cs`, `Fixtures/hp-15-ec2xxx-bios-{game,stress,game-long}.csv`); fan test and config builder (`FanWriteTestTests.cs`, simulated EC with writable fan registers). `Fakes.cs`: lock-asserting fake EC with failure injection. `Fixtures/HP Pavilion Gaming 15-ec2xxx.xml`: the user's config. |
| `FanControl.Hardware.Tests` | EC protocol against a strict simulated EC (`FakeEc.cs`), retries/timeouts, mutex lock (re-entrancy, rollback, timeouts) with unique `Local\` names, LHM sensor selection. |
| `FanControl.Presentation.Tests` | `CurveEditorModel` (load/sort/clamp, add/remove/move/nudge, dirty tracking, `CurvePath` linear/step/critical, axis range, copy, save), `StatusText`, `Autostart` (scratch HKCU keys), `UiSettings`. |
| `FanControl.Service.Tests` | Settings and NBFC import, config repository, host lifecycle (start retry, pending resets, suspend/resume, dispose), curves (get/save/reset/corrupt/validation), dispatcher, real named-pipe round trip. `TestSupport.cs`: temp-dir `TestEnvironment`, `MirrorEc`, fake hardware. |
