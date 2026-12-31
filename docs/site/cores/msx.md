# MSX and MSX2 core

`src/MsxCore` runs the MSX (MSX1) and the MSX2 as one machine class, `MsxCore.Msx` (`Msx*.cs`), built for the generation chosen
(`MsxModel`). The CPU is BeamRacer's Z80 (`src/Z80Core`), the MSX1's video chip the TMS9918A of the Sega core (`SmsVdp` in its
SG-1000 mode) and the FM unit the Sega core's YM2413. Everything was written from public documents only; the sources are listed in
[`docs/cleanroom/MSX.md`](../../cleanroom/MSX.md). Compatibility (both sets): [`../compat/msx.md`](../compat/msx.md). General method: [`../how-we-build-cores.md`](../how-we-build-cores.md).

![MSX core: the shared Z80 and firmware on the slots and I/O ports, with RAM, cartridges, disk interface and SCC in the slots and the VDP, PSG, YM2413 and PPI on the ports](../img/diagrams/core-msx.png)

Diagram source: [`diagrams/core-msx.txt`](../diagrams/core-msx.txt); the code it was drawn from is listed under the picture.

## At a glance

| Part | Class | Notes |
|---|---|---|
| CPU | `Z80Core.Z80` | 3.579545 MHz with the MSX's one wait state on each M1 cycle (`Z80.M1Wait`, off for the other machines) |
| Video (MSX1) | `TmsVdp` over `SmsCore.SmsVdp` | TMS9918A: SCREEN 0-3, sprites, 16 KB |
| Video (MSX2) | `V9938` (`V9938*.cs`) | 128 KB VRAM; TEXT 1 / 2, MULTICOLOR, GRAPHIC 1-7; sprite mode 1 and 2; palette; line interrupt; the command engine in CPU time; interlace; 512-dot modes |
| Sound | `Ay8910`, `Scc`, `SmsCore.Ym2413` | the PSG (with the joystick ports and the keyboard layout bit on its I/O ports), Konami's SCC on SCC cartridges, the FM unit (MSX-MUSIC) |
| I/O | `Msx.cs` | the PPI's slot select, keyboard row and cassette bits; the clock chip (`Rp5c01`, MSX2); the memory mapper ports FCh-FFh |
| Memory | `MsxSlotDevice.cs` | primary slots and subslots (FFFFh); MSX1: 64 KB RAM in slot 3; MSX2: a 256 KB memory mapper in slot 3-2 |
| Cartridges | `MsxCartridge.cs` | plain (8-64 KB), ASCII 8 KB, ASCII 16 KB (both also with battery RAM), Konami, Konami SCC, R-Type, Harry Fox; `MsxCartridge.Boards.cs` names the board of 16 cartridges the detector cannot settle |
| Tape | `MsxCassette.cs` | `.cas` blocks through the BIOS's tape entries |
| Disk | `MsxDiskInterface.cs`, `MsxDos.cs` | a WD2793 interface at 7FF8h-7FFFh with a disk ROM, `.dsk` images through the shared media layer |
| Firmware | `MsxBios*.cs`, `MsxFirmwareRom.cs`, `MsxFont.cs`, `MsxFont.Japanese.cs` | BeamRacer's own BIOS, MSX2 SUB-ROM, disk ROM and DOS; the user's originals optional; the international character set, or on Japanese machines the Japanese one (kana, yen sign, kanji graphic characters; BeamRacer's own glyphs) |

## Timing

The machine runs in lines of 228 CPU cycles, 262 lines at 60 Hz or 313 at 50 Hz. At the start of each line the video chip draws
it and updates its interrupt flags; the PSG, SCC and FM unit catch up to the CPU when it touches them and at the end of each line.
The V9938's line interrupt fires when the line (plus R23) equals R19, partway through the line (an estimate, unverified). The
command engine runs in the CPU's time: each byte or dot costs the CPU cycles that Grauw's published measurements of HMMV, HMMM,
YMMM, LMMV and LMMM imply (sprites on, off, screen off); LINE, SRCH, PSET and POINT are estimates. CE in S2 stays set until the
command's last unit has been paid for, so games that poll it wait as long as on the hardware (to the precision of the
measurements).

## Speed

Measured with `NesTest msxshot` (Release build, one thread, below-normal priority, other work running on the machine): 0.3 to
0.45 ms per emulated frame for MSX1 cartridges and 0.35 to 0.85 ms for MSX2 ones (V9938 commands and 212-line modes), about
2 % to 5 % of a 60 Hz frame.

## Picture

MSX1 frames are 256 x 192. MSX2 frames are 256 x 192 or 212, or 512 wide when any line of the frame is in a 512-dot mode
(TEXT 2, GRAPHIC 5, GRAPHIC 6): the 256-dot lines are then doubled, as the PC Engine core makes mixed-width frames. With
interlace and alternate pages the two fields are woven to 424 lines. The apps show these through the same wide-picture path as
the Mega Drive and the PC Engine.

## Cartridges and mapper detection

A cartridge of 32 KB or less is plain, placed by its "AB" header (4000h, 8000h for page-2 cartridges, or 0000h for 48 / 64 KB
images). A larger one is a MegaROM: the loader counts the program's stores to each board's bank registers (`LD (nnnn),A`, and
`LD HL / DE / BC,nnnn` followed by a store through that pair) and picks the board with the most. When the evidence is thin
(fewer than 8 stores, or less than twice the runner-up's), the cartridge starts as that guess and the program's first bank
write that only one board has (5000h / 9000h / B000h: Konami SCC; 6800h / 7800h: ASCII 8 KB; exactly 8000h / A000h: Konami;
77FFh: ASCII 16 KB) decides; the bank writes made so far are replayed under the board chosen. The decision is part of the
save state. Battery RAM is given to the ASCII games known to have it (by title); R-Type's board by its title. Some programs
store to their bank registers in ways the count cannot see (through an index register, a computed address, or only after the
first frames), and a wrong first guess can crash them before their first telling write: the 16 such cartridges in the sets
(Aleste, Fantasy Zone II, Gall Force, Super Laydock, the two Harry Fox games and others) are named by CRC-32 in
`MsxCartridge.Boards.cs`, with boards found by running each game under every board (`NesTest msxshot --mapper <board>`) and
looking at the pictures. R-Type's board keeps segment 0Fh at 4000h and switches 8000h through 7000h-77FFh; Harry Fox's switches
16 KB pages at 4000h (6000h) and 8000h (7000h) (msx.org wiki "MegaROM Mappers").

## Firmware

The built-in BIOS is a ROM image holding the documented jump table, the system work area set up as the documents describe it, a
real Z80 interrupt handler at 0038h (H.KEYI, the VDP status, H.TIMI, the key scan into the key buffer, JIFFY), and small stubs
whose addresses the machine traps: before each CPU step, an address that is a trap in a firmware ROM the CPU sees runs a C#
routine (`MsxBios*.cs`). Inter-slot calls (RDSLT, WRSLT, CALSLT, ENASLT, CALLF) switch the slots as documented, including
page 0. After the cartridges' INIT routines and H.STKE, a BASIC cartridge (its header's TEXT entry) runs in the built-in
MSX-BASIC, also when the same header has an INIT; the VDP routines and SNSMAT return with interrupts enabled, as games need
([errata](../errata.md)); with
nothing else to run, the tape's first file is started (a BASIC program, or machine code as `BLOAD"CAS:",R` would load it), or
the BIOS shows its own start screen. A disk boots from its boot sector, or BeamRacer DOS (MSX-DOS 1 system calls) starts the
`.COM` program its AUTOEXEC.BAT names, or AUTOEXEC.BAS runs in the built-in BASIC.

The built-in MSX-BASIC (`MsxBios.Basic*.cs`, `MsxBasicText.cs`) interprets the tokenized program text where it is (a
cartridge's ROM, or RAM from 8001h for a program from a file), one statement per trap of a small loop in the BIOS, so the
interrupt handler, the key scan and ON ... GOSUB traps run between statements. Variables, arrays, strings and the stacks live
in the documented work area's pointers (VARTAB, ARYTAB, STREND, FRETOP), in the MSX's own layouts (numbers in BCD), so USR
routines, VARPTR and PEEKs into them see what the original keeps. It has the statements and functions games use: the screen
(SCREEN, COLOR, LOCATE, PRINT USING, WIDTH), graphics (PSET, LINE, CIRCLE, PAINT, DRAW, PUT SPRITE, SPRITE$), sound (PLAY on
the PSG with its queues, SOUND, BEEP), the traps (ON INTERVAL / KEY / STOP / SPRITE / STRIG GOSUB, ON ERROR), DEF FN, DEF USR
and USR, CALL (the cartridges' STATEMENT handlers, with CHRGTR and SYNCHR for them), and the files: RUN / LOAD / CLOAD /
BLOAD from the tape or the disk, OPEN "GRP:" for text on the graphic screens. There is no direct mode: the program's END or
an error shows Ok. Each statement costs a fixed estimate of Z80 cycles (unverified against the original's speed). The MSX2 SUB-ROM implements the calls games use (screen modes, palette, clock, VDP
command helpers). The user's original ROMs run instead when chosen; their CRC is the firmware identity in states and netplay.

## Input

Two joystick ports read through the PSG (two triggers each); the MSX2 can have a mouse in port 1 (the nibble protocol through
the select pin). The keyboard is the 11-row matrix on the PPI, declared to the shared keyboard layer (`MsxKeyboard.cs`), in
Japanese (JIS) or international layout by the region, travelling in bytes 12-22 of the 32-byte input frame. The pad's Select
and Start press SPACE and RETURN; player 1's d-pad also presses the cursor keys.

## States, netplay, achievements

States are BeamRacer's reflection snapshots (magic `MSXB`); the machine's region and FM unit are part of the state, so a netplay
joiner takes the host's. Netplay protocol 26 adds the MSX (23, 24 and 25 are taken by other branches). RetroAchievements: console
id 29, the whole file's MD5 (the public docs say so for disks; cartridges likewise, unverified), and a 64 KB memory map of the
RAM as the CPU sees it with RAM selected in every page (the MSX2's mapper segments as currently set; unverified against
RetroAchievements' own map).

## Tests

`NesTest msxtest` boots a test cartridge (built in the test) on both machines, types on the keyboard, reads the joystick, saves
and restores states, and unit-tests the PSG, the mappers (including detection), the memory mapper, the V9938's ports, interrupts,
commands (results and timing) and sprites, and the tape loader. `NesTest coretest` runs the core contract checks (determinism,
rewind, run-ahead, rollback netplay, movies, RAM search, achievements map) on both machines. `NesTest msxshot <file> <png>` runs
a game and saves its picture (`--press` with the sweep's script, `--mapper <board>` to force a board, `--trace` for the BIOS
entries the game calls, its slot, bank and hook changes and the last addresses run, as addresses only); `NesTest msxmapscan
<dir>` lists each MegaROM's detected board, the detector's evidence and the cartridge writes it makes per 2 KB area. The
compatibility sweep (`NesTest compat`) runs each game 60 s with the default pad script plus keys for menus: 1 at 10 s, 0 at
15 s, SPACE at 20 s and 25 s, repeated every 30 s. The desktop selftest runs the test cartridge
through the main window.

## Viewers

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `Msx.Inspect.cs`, `V9938.Inspect.cs`, `Ay8910.Inspect.cs`, `Scc.Inspect.cs` and (in SmsCore) `Ym2413.Inspect.cs`: the pattern and sprite pattern tables, the 32 sprites, the screen in every TMS9918 / V9938 mode with its vertical scroll, the palette, and the PSG, SCC and MSX-MUSIC channels. They read the console without side effects, a debug mute changes only what is mixed, and none of it is in the save state; `NesTest inspecttest` checks it, and that the main layer, the sprites and the palettes hold what the core drew.

## Enhancements

Optional, off by default ([manual](../manual/enhancements.md)): "Remove sprite limit" draws the sprites past the 4 a line
(sprite mode 2: 8) while the fifth-sprite and collision flags follow the chip (`V9938.Sprites.cs`, `TmsVdp`); "Overclock CPU"
gives the Z80 extra time after the last display line (`Msx.Enhance.cs`).
- **Layer switches.** BG and sprites on the TMS9918A (`SmsVdp.View.cs`) and the V9938 (`V9938.View.cs`); the collision and fifth-sprite flags are set as on the console.
