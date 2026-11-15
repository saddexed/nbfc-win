# Third-party notices

nbfc-win is licensed under GPL-3.0-or-later (see `LICENSE`). It includes or depends on:

| Component | Use | Licence |
|---|---|---|
| [NBFC](https://github.com/hirschmann/nbfc) / [nbfc-revive](https://github.com/UraniumDonut/nbfc-revive) | The control engine (`FanControl.Core`) is a port of `StagWare.FanControl`; the config format is NBFC's | GPL-3.0 |
| [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 0.9.6 | CPU and GPU temperatures (NuGet package) | MPL-2.0 |
| [PawnIO.Modules](https://github.com/namazso/PawnIO.Modules) 0.2.11, `LpcACPIEC.bin` | Signed EC port I/O module, embedded unmodified; see `src/FanControl.Hardware/PawnIO/` | LGPL-2.1-or-later |
| [PawnIO](https://pawnio.eu/) | Kernel driver, installed separately by the user; not redistributed | see pawnio.eu |
| Microsoft .NET and `Microsoft.Extensions.*` packages | Runtime, hosting, Windows service support | MIT |
