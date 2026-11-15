# PawnIO module

`LpcACPIEC.bin` is the signed, compiled `LpcACPIEC` module from
[namazso/PawnIO.Modules](https://github.com/namazso/PawnIO.Modules) release **0.2.11**
(`release_0_2_11.zip`), licensed LGPL-2.1-or-later (see `COPYING`).

SHA-256: `c38fd116e7aff4d1fdb0a494e296be0a6708e5a22fc72f14587442fb7f8f7906`

The module only exposes raw byte I/O on the ACPI EC ports `0x62` (data) and `0x66`
(command/status) via `ioctl_pio_read` / `ioctl_pio_write`. The EC protocol itself is
implemented in user mode in `EmbeddedController.cs`.

Requires the PawnIO driver to be installed (https://pawnio.eu/) and the caller to be elevated.
