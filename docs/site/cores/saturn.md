# Sega Saturn core

The Saturn core (`src/SaturnCore`) is being written to run Sega's Saturn on the user's own BIOS. It is clean-room work from
Sega's own hardware manuals; the sources, the BIOS hashes and the simplifications are in
[SATURN.md](../../cleanroom/SATURN.md).

**Status: in progress.** The hardware is written and checked piece by piece against hand-worked cases (`NesTest saturntest`).
In the second sitting every one of the user's eleven BIOS files boots to its own screens with no disc (the language and
clock settings with the clock unset; the Saturn logo and the CD player with it set), and the BIOS takes 50 of the user's 53
discs through its disc check into the game's own code (the other three: two Video CD system discs with no game, and the
Electronic Book Operator, which stays on the licence screen). 27 are still moving after a minute; how far each gets is in
the [compatibility list](../compat/saturn.md). In the third sitting the apps open Saturn discs (below), and four of the
discs that stayed black reach their title screens ([SATURN.md](../../cleanroom/SATURN.md), third sitting).

## At a glance

| | |
|---|---|
| CPUs | two SH-2s (Sh2Core, as in the 32X) at 26.85 or 28.64 MHz (the 320 / 352 dot clocks; PAL 26.69 / 28.44 MHz), the SCU DSP, the 68EC000 sound CPU (M68kCore) |
| RAM | 1 MB low and 1 MB high work RAM, 512 KB VDP1 VRAM and two 256 KB frame buffers, 512 KB VDP2 VRAM and 4 KB colour RAM, 512 KB sound RAM, 32 KB backup RAM |
| Frame | 263 lines (NTSC) or 313 (PAL) of 1708 or 1820 master states (unverified: from the dot clocks) |
| Picture | VDP2's 320, 352, 640 or 704 dots by 224, 240 or 256 lines (448 / 480 / 512 interlaced) |
| Sound | SCSP: 32 slots of PCM and FM, 44.1 kHz stereo, resampled to the host's rate; CD-DA mixed in |
| Media | `.cue` / `.bin`, `.ccd`, `.iso`, `.chd` through the shared CD layer (`src/NesCore/Media/Cd`) |
| Input | two digital pads through the SMPC's INTBACK or the SH-2 direct mode ports |
| Saves | the 32 KB backup RAM as the battery file; save states |

## The parts

- **SH-2s** (`src/Sh2Core`): the master and the slave, with the on-chip modules Sh2Core already had for the 32X (cache
  arrays and purge, DIVU, FRT, WDT, DMAC, SCI) and, for the Saturn, NMI, the interrupt controller's external vector mode
  (the SCU gives the vector) and the FRT input capture the master and the slave trigger in each other (SINIT / MINIT).
  Instructions are decoded once through a 64K table and fetched straight from the BIOS and work RAM
  ([feasibility.md](../feasibility.md) has the speed before and after).
- **Bus** (`SaturnBus.cs`): the memory map, wait states, the B-bus devices, and the line loop: V-blank-out, H-blank, timer 0
  and 1, V-blank-in, and VDP1's frame changes (below). The CPUs and devices run in slices of 32 master states. The slave SH-2 gets only
  its FRT input capture interrupt (Sega's *Dual CPU User's Guide*, ST-202), no blank interrupts. CKCHG352 / CKCHG320 reset
  VDP1, VDP2, the SCU and the SCSP, stop the slave and return the master through NMI (Sega's *SMPC User's Manual*).
- **SMPC** (`Smpc.cs`): the commands (MSHON is ignored, SSHON / SSHOFF, SNDON / SNDOFF, CDON / CDOFF, SYSRES, CKCHG352 /
  CKCHG320, INTBACK, SETTIME, SETSMEM, NMIREQ, RESENAB / RESDISA), INTBACK's status and pads with continue and break, the
  clock (counted from SETTIME), the reset button, and the SH-2 direct mode ports with the pad answering TH / TR on its data
  lines (the nibble order is the public description of the pad, unverified against a pad). An INTBACK whose pads are
  never asked for ends at V-blank-in (the manual's "time over"), so SF reads 0 again; SR gives PDL (the first peripheral
  data) with the pads.
- **SCU** (`Scu.cs`, `ScuDsp.cs`): the interrupt mask and status with the vectors and levels of the manual's table, the
  three DMA levels (direct and indirect, the start factors, the address steps, the B-bus in 16-bit halves, the end
  interrupts), timers 0 and 1, and the DSP with its whole instruction set (ALU, multiplier, X / Y / D1 bus moves, MVI with
  conditions, the D0-bus DMA, JMP, LPS, BTM, END / ENDI).
- **VDP2** (`Vdp2.cs`): NBG0-3 and RBG0, cell and bitmap screens, 16 to 16M colours, the three colour RAM modes, 1- and
  2-word pattern names, scroll with fractions and reduction, line scroll and vertical cell scroll, rotation parameter A / B
  with the coefficient table and the over-area modes, the sprite screen (data types 0-F, mixed RGB), priority, colour
  calculation (ratio and addition, by the top two screens), windows W0 / W1 with line windows, colour offset A / B, the back
  screen, the TV modes and interlace. The VRAM cycle patterns only decide whether a normal screen is drawn at all (a
  screen given no slot is not); their timing is not modelled.
- **VDP1** (`Vdp1.cs`): the command list (jump, call, return, skip, end), normal, scaled and distorted sprites, polygons,
  polylines and lines, user and system clipping, local coordinates, colour modes 0-5 with end codes and transparency,
  shadow, half-luminance, half-transparency, Gouraud, mesh, MSB on, 8- and 16-bit frame buffers, the frame change modes
  (the 1-cycle mode and manual erase at V-blank-in; manual change, and erase and change with VBE 1, as V-blank ends, before
  the V-blank-out interrupt; FBCR takes effect at the next of them; the split is from games, unverified), and
  an estimated drawing time so a game that waits for the end of drawing waits.
- **CD block** (`CdBlock.cs`): the HIRQ and command registers, status and reports, the TOC, play by FAD or track with repeat,
  seek, pause, the 200-sector buffer in 24 partitions, 24 filters (range, mode, subheader, true / false outputs), getting and
  deleting sectors through the data port at the four sector sizes, CD-DA into the SCSP, the Saturn disc check, and the file
  system (`CdBlock.Files.cs`: change and read directory, the file scope from file 2, file information, read file with the
  drive waiting while the buffer is full, EFLS at the end, abort) on the disc's ISO 9660 directories. The register layout is
  from public community descriptions (unverified); what the commands do is from Sega's *CD Communication Interface* manual
  (ST-162) and from what the BIOS showed (below).
- **SCSP** (`Scsp.cs`): the 32 slots (8- and 16-bit PCM, noise, loops, the four-stage envelope, the LFOs, pitch, FM through
  the sound stack, direct and effect sends with pan), the timers, the interrupts of the 68EC000 and of the main CPU, DMA,
  and the 68EC000 running from sound RAM after SNDON. The effect DSP is not run yet.
- **Processor debugger** (`Saturn.Debug.cs`): the master and slave SH-2s in the shared debugger
  ([Debugger](../tools/debugger.md)), at their own 32-bit addresses (the cache-through mirror reads the same memory, the
  cache's data array is at C0000000h, the on-chip registers read as 0), with VDP2's frame and line for the Frame and
  Scanline steps. No code/data logger (games run from work RAM). The 68EC000 is not in it yet.

## In the apps

The Windows app, the Avalonia app, Android and libretro (`beamracer_saturn`) open Saturn discs (`.cue`, `.ccd`, `.iso`, `.chd`,
`.m3u`, or a zip holding one) and the library names them under "Sega - Saturn". Settings > Saturn (Emulation > Saturn on the
desktop) has the BIOS file (or the library's firmware store), the region (from the disc, or Japan / North America / Europe:
the SMPC's area code and the BIOS chosen) and whether the clock is set at power on (with it off the BIOS asks for the date and
language first). Pads 1 and 2 are Saturn pads (A B C X Y Z, L R, Start) on the PlayStation rows of the controller editor; on
Android the touch pad uses the Mega Drive six-button layout with L on the Mode button (R only on a controller). Save states use the versioned named format of
the PlayStation and N64 cores; the backup RAM is the battery file (`.sav`). Debug > Debugger shows the two SH-2s. Rewind and
run-ahead work as on the other systems (checked by `NesTest coretest`). Netplay and RetroAchievements are off for the Saturn.

## BIOS

The core needs the user's BIOS (512 KB; the known images are in [SATURN.md](../../cleanroom/SATURN.md)). It is found in the
file chosen in the Saturn settings, the library's firmware store (catalogue platform "saturn"), or the disc's folder; with
none, the core says what is needed. A BeamRacer BIOS (a clean replacement) is a possible later item.

## What the BIOS and the discs showed

Found black-box with the user's BIOS files and discs (details in [SATURN.md](../../cleanroom/SATURN.md)): the CD block's
session information answers the session's start as 0 (the BIOS adds 150 itself); the file scope starts at file 2 and counts
neither "." nor ".."; a full buffer holds the drive on its sector; EFLS comes only at the end of a read file; after the clock
change the BIOS waits for ICR's NMIL to read 1; it tells the slave by BCR1's MASTER bit; the slave takes no blank interrupts;
TVSTAT's ODD reads 1 outside interlace; a normal screen with no slot in the VRAM cycle patterns is not drawn; games refuse an all-zero backup RAM, so an empty one starts formatted.

## Not done yet

- The apps: the 3D pad and the other peripherals, netplay and RetroAchievements; the memory viewer and the VDP viewers.
- Most games stop before their title: see the [compatibility list](../compat/saturn.md) and the known issues.
- The SCSP's DSP, MIDI; VDP2 mosaic, sprite window, shadow, line colour, gradation, RBG1 and the rotation window; VDP1
  high-speed shrink and pre-clipping; the CD block's MPEG card and put sector; the cartridge port (RAM and ROM carts).
- Timing against hardware: the SMPC's and CD block's command times and VDP1's drawing time are estimates.
- A BeamRacer BIOS (possible later item).

## Tests

`NesTest saturntest` checks, each on hand-worked expectations and each proven by breaking the code on purpose: the SH-2's
mapped instruction fetch against the bus fetch on random self-rewriting programs; SCU DSP programs (ALU, multiplier, LPS,
BTM, a conditional jump, D0-bus DMA, ENDI's interrupt); SCU DMA (direct to the B-bus, indirect) and an interrupt taken by the
master through the SCU's vector; timer 0; SMPC commands (SETTIME and the clock, INTBACK status and pads, INTBACK's time over
at V-blank-in, SR's PDL with the pads, the direct mode pad lines, SETSMEM, SSHON / SSHOFF, NMIREQ); VDP2 pictures (cell and bitmap screens, scroll, reduction, priority, colour calculation, windows, colour
offset, RBG0, the sprite screen); VDP1 dots (polygon, sprite, line, half-transparency, Gouraud, local coordinates, user
clipping, drawing time, frame change, and a manual change set in V-blank changing by the V-blank-out interrupt); CD block command sequences on a disc image the test builds; the SCSP and 68EC000 (a
program, timer A's interrupt, a PCM slot's output); what the BIOS showed (BCR1's MASTER bit on the slave, ICR's NMIL,
TVSTAT's ODD outside interlace, an empty backup RAM starting formatted, and the file system on an ISO 9660 disc the test
builds: the scope, file information, a read file bigger than the buffer with no sector lost and EFLS only at the end);
save-state round trip, determinism and power cycle; and the app wiring (disc detection, region and area codes, BIOS ranking,
the host frame's pads and power flag, the controller rows, the libretro pad map, state refusals).

`NesTest saturntest --part boot --bios <file or folder> [--disc <zip or cue>]... [--discs <folder>] [--frames N] [--png <dir>]
[--json <file>] [--press N]` is the boot test: each BIOS alone (the clock unset and set, 900 frames; it passes when the display
is on with more than 8 colours), then each disc on the BIOS of its area (the IP's area symbols: 1.01 (J) for Japan, 1.01a
for the others; area code 1, 4 or 0Ch) with the clock set. A disc "boots" when the BIOS read the disc's first file, that
file's code ran, and the picture changed in the last 10 s; "partial" when the game's code ran but the picture stayed still;
"fail" when it never ran. `--json` writes the compatibility list (`SATURN_NOTES` names a file of "title<TAB>what the pictures
show" lines for its notes).
