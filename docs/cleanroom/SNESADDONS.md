# Sufami Turbo and Satellaview provenance

The Sufami Turbo adapter (`src/SnesCore/SufamiTurbo.cs`, `SufamiBios.cs`) and the Satellaview BS-X cartridge
(`src/SnesCore/SatellaviewBoard.cs`, `SatellaviewBios.cs`), with the board hook they share (`SnesBoard.cs`, `Snes.AddOn.cs`,
`SnesAddOnBios.cs`), were written from public documentation only. No emulator source code was read (bsnes / higan / ares,
Snes9x, Mesen, MAME or any project derived from them). The two BIOS cartridges were never read, disassembled or copied: the
original images were only **run** as black boxes, in this project's own Super NES core, to observe the CPU state in which the
Sufami Turbo BIOS hands control to a game. Nothing from either BIOS is in the repository or the apps.

## Documents used

- **fullsnes** by Martin Korth (problemkaputt.de/fullsnes.htm), chapters:
  - "SNES Cart Sufami Turbo (Mini Cartridge Adaptor)", "General Notes", "ROM/RAM Headers", "BIOS Functions & Charset": the
    memory map (BIOS 00-1F, slot A ROM 20-3F, slot B ROM 40-5F, SRAM A 60-63, SRAM B 70-73, mirrors at 80-FF; SRAM B also
    at 70:0000), the game header (ID, title, entry point and vectors in bank 20h, the "WRAM[0] selects the game's NMI
    handler" rule, ROM and SRAM sizes), the SRAM file header ("SFC-ADX BACKUP", size at 24h, files packed from page 0), the
    15 BIOS function entry points at 80FF00h (12 duplicated at 80FF80h) with their register parameters, and the layout of
    the ROM images that include the BIOS.
  - "SNES Cart Satellaview" and its sub-chapters "I/O Map", "I/O Ports of MCC Memory Controller", "FLASH Detection",
    "FLASH Access (Type 1,3,4)", "FLASH Access (Type 2)", "SRAM (Battery-backed)", "FLASH File Header", "BIOS Function
    Summary", "Chipsets": the MCC bits and the memory map they select, the PSRAM, SRAM and FLASH sizes, the chip-detection
    and status sequences and the values the BIOS accepts, the file header (map mode, execution area, program type, limited
    starts, checksum rule), the SRAM hook table (0974h-0C3Bh) and the "reboot BIOS" entry, the statement that programs are
    started without initialisation, and how a program returns to the BIOS.
- **No-Intro DATs** (file names and sizes of the sets used for testing; read only).

## What the original BIOSes were used for (black box)

`NesTest addontest --part probe --st-bios <file>` runs the user's Sufami Turbo BIOS with each game and prints the CPU
registers and WRAM 0-15 at the first instruction executed in bank 20h. Every game showed the same state: native mode, P = 94h
(16-bit A, 8-bit X/Y, interrupts disabled), A = entry - 1, X = 05h, Y = 80h, S = 1FF7h, D = 0, DB = 80h, and WRAM
000000h-000002h = 01h; it took 291 frames (the title screen). The sound module was not in its boot program then: the
original leaves a sound program of its own running (the SPC700 at 0B39h, ports 67h 00h D5h 65h). Most games upload their own
through the boot program and work with the built-in BIOS, which waits for the boot program's "ready" (AAh BBh) before starting
the game; Gegege no Kitarou talks to the original's sound program directly and waits for it forever, so it needs the
original BIOS (the original's sound program is its code and is not reproduced). The built-in BIOS starts the game in that state at once. The
original is selectable in both apps (Auto / Built-in / Original); BIOS images are found by their header (title "ADD-ON BASE
CASSETE" at 7FC0h; game code "ZBSJ" at 7FB2h), never by a checksum of their content.

## The built-in BIOSes

Both are small 65C816 programs written for this project (emitted by C# in `SufamiBios.Build` / `SatellaviewBios.Build`).
Their work is done in C# behind the WDM opcode (`Cpu65816.WdmHook`; the board honours a trap only while its built-in image
is mapped where it executes).

| | Built-in Sufami Turbo BIOS | Built-in BS-X BIOS |
|---|---|---|
| Start | forced blank, interrupts off, then slot A's game at 20:[entry] in the observed state | maps the memory pack per its header (LoROM / HiROM; copied to PSRAM when the execution area says so), switches the BIOS out, starts the program at 80:[FFFCh] in emulation mode |
| Interrupts | NMI goes to the game's handler when WRAM[0] is nonzero, else returns; IRQ, COP, BRK, ABORT go to the game's vectors | the program's own vectors (the BIOS is mapped out) |
| BIOS calls | the 15 functions, from the fullsnes descriptions; the help screens return at once | every byte of the image is RTL, and the SRAM hook table is filled with RTL, so calls return; 105C3Ch restarts the program |
| Not reproduced | the 4096-character font (Bandai's artwork): the two character functions return a blank character, so text that games draw with them is missing | the town, satellite broadcasts (SoundLink audio, downloads, time-limited content), the token interpreter (such files are refused with the built-in BIOS), the "limited starts" count |

Where fullsnes does not say which way a "direction" parameter of the Sufami Turbo SRAM copy functions goes, 0 is taken as
slot A / SRAM to the other side. The memory pack is kept read-only: FLASH programming and erase commands are accepted and
answered as done, but do not change the pack (no known Satellaview program saves to FLASH, fullsnes "SRAM"), so the pack
needs no space in save states. The receiver ports 2188h-2199h read 0 (no receiver unit).

## Files

| Part | Source |
|---|---|
| `SnesCore/SnesBoard.cs`, `Snes.AddOn.cs` | this project's design (a board in front of the cartridge, the IBiosCore identity as for the GBA and FDS) |
| `SnesCore/SufamiTurbo.cs`, `SufamiBios.cs` | fullsnes Sufami Turbo chapters; the start state observed as above |
| `SnesCore/SatellaviewBoard.cs`, `SatellaviewBios.cs` | fullsnes Satellaview chapters |
| `tools/NesTest/SnesAddOnTest.cs` | test programs written for this project (a mini-cartridge that calls the BIOS functions, LoROM and HiROM memory packs) |

## Errata

Where games showed a public document wrong or incomplete, the finding, its evidence and the proposed correction are in
`docs/site/errata.md` ("Super NES and add-ons: details the documents leave open"). Nothing was sent to the documents' maintainers.
