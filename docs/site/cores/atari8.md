# Atari core: 2600, 5200, 7800, Lynx and the 400/800/XL/XE computers (and the 6502 family CPU)

The Atari consoles live in `src/AtariCore`, a plugin built into both apps from source: `AtariPlugin` registers four
platforms through the platform registry (`docs/PLUGINS.md`): `atari.2600` (`A2600/`), `atari.5200` (`A5200/`), `atari.7800`
(`A7800/`) and `atari.lynx` (`Lynx/`). The CPU of all four is the shared, cycle-by-cycle 6502 family core in `src/Mos6502Core`
(`Mos6502Core.Mos6502`: NMOS 6502 with the undocumented opcodes, 65C02 / 65SC02), which the Commodore cores use too. The
POKEY (`Pokey.cs`) is shared by the 7800 and the 5200; ANTIC, GTIA and the machine loop around them (`A8/`) are the 5200's
and will be the 8-bit computers'. Everything was written from public
documents and black-box observation only; provenance and sources: [`docs/cleanroom/ATARI.md`](../../cleanroom/ATARI.md) and
[`docs/cleanroom/MOS6502.md`](../../cleanroom/MOS6502.md). General method: [`../how-we-build-cores.md`](../how-we-build-cores.md).

The 400/800/XL/XE computers (`A8/Atari8*.cs`) are a built-in system (`ConsoleSystem.Atari8Bit`), not a plugin platform,
because they need the shared keyboard and media layers the plugin SDK does not carry (as the Commodore machines).

![Atari 2600 and 7800: the shared 6502 core with the TIA, RIOT and cartridges, MARIA and POKEY on the 7800, registered through AtariPlugin](../img/diagrams/core-atari-tia.png)

Diagram source: [`diagrams/core-atari-tia.txt`](../diagrams/core-atari-tia.txt); the code it was drawn from is listed under the picture.

![Atari 5200 and 400/800/XL/XE: the AnticMachine (6502, ANTIC, GTIA, POKEY) shared by both, with the 5200 cartridge and firmware and the computers' OS, cartridges, disk drive and recorder](../img/diagrams/core-atari-antic.png)

Diagram source: [`diagrams/core-atari-antic.txt`](../diagrams/core-atari-antic.txt); the code it was drawn from is listed under the picture.

![Atari Lynx: the 65SC02 on 64 KB of RAM with Suzy, Mikey and its sound, the boot ROM and the cartridge read through Suzy](../img/diagrams/core-lynx.png)

Diagram source: [`diagrams/core-lynx.txt`](../diagrams/core-lynx.txt); the code it was drawn from is listed under the picture.

## At a glance

| Item | 2600 | 5200 | 7800 | Lynx |
|---|---|---|---|---|
| CPU | 6507 (NMOS 6502, 13 address lines), 1.19 MHz (3 colour clocks a cycle) | 6502C ("SALLY"), 1.79 MHz, halted for ANTIC's DMA | 6502C ("SALLY"), 1.79 MHz; 1.19 MHz for TIA / RIOT accesses | 65SC02, 4 MHz (4 ticks of the 16 MHz system clock a cycle) |
| Line / frame | 228 colour clocks; as many lines as the game makes (VSYNC ends the frame) | 114 cycles (228 colour clocks); 262 lines NTSC, 312 PAL | 454 master clocks; 263 lines NTSC, 313 PAL | timer 0 = one line, timer 2 = one frame (usually 159 µs x 105 lines = 59.9 Hz; games may change it) |
| Picture | 160 x 228 (160 x 240 for 290+ line games), each pixel sent twice: 320 wide, shown in the NES's width | the normal playfield, colour clocks 30h-CFh, x lines 8-247: 320 x 240 (two pixels a colour clock; a wide playfield's edges are cut) | 320 x 240 (PAL 320 x 272) | 160 x 102, turned to 102 x 160 for games held on their side |
| Sound | TIA, 2 channels, two samples a line (31.4 kHz NTSC) | POKEY, one sample a line (15.7 kHz) | TIA + POKEY on the cartridge, two samples a line | 4 LFSR channels, stereo, 31,250 Hz |
| Media | `.a26`, `.bin` in zips; Supercharger tapes (8448-byte loads) | `.a52` (4, 8, 16 one- or two-chip, 32, 40 KB) | `.a78` (128-byte header), headerless by name | `.lnx` (64-byte header), `.lyx` (headerless) |
| Firmware | none | built-in firmware (traps + 6502 code, BeamRacer font); original 2 KB BIOS optional | built-in boot; original 4 KB BIOS optional | built-in start-up; original 512-byte boot ROM optional |
| Saves | Supercharger has none | none | (high score cartridge not built) | serial EEPROM (93C46-93C86) from the .lnx header |

## 2600

`Atari2600` (`A2600/Atari2600.cs`) is the bus: every CPU access runs 3 TIA colour clocks and one RIOT cycle (and the DPC's
clock), then decodes A12 (cartridge), A7 (TIA) and A9 (RIOT RAM / I/O). WSYNC holds the CPU's RDY line until the line ends.
The TIA (`Tia.cs`, `Tia.Registers.cs`) is clocked one colour clock at a time: object position counters, the HMOVE extra pulses
and the late-HBLANK comb, NUSIZ copies, VDEL, collisions every visible pixel, the playfield with score and priority modes;
`TiaAudio.cs` runs the two polynomial channels. The frame ends at VSYNC; the line count is voted (8 frames in a row) before
the shown window and frame rate follow it, so games with odd counts stay still. Bank switching (`Cart2600.cs`, `.Dpc.cs`,
`.Ar.cs`) covers 2K/4K, F8/F6/F4/EF (+ Superchip), FA, FE, E0, E7 (16 and 8 KB), 3F, 3E, UA, 0840, SB, X07, CV, DPC and
the Supercharger; `Detect2600.cs` picks the scheme from size and code patterns. Controllers: joystick, paddles, driving,
keypad, booster grip and the Trak-Ball in joystick and trackball mode (`Atari2600.Input.cs`, `AtariTrackball.cs`); console
switches are platform commands with hotkeys. With SDK 1.1 the platform's frame is 31 bytes: byte 12 says what each port holds
(Automatic = the Controllers settings, else the game), and the app fills the paddles (axes), the driving controllers (dials)
and the Trak-Balls from the mouse, a pad's stick or keys, so they are chosen in Emulation > Platforms and recorded in movies.
The 5200's Trak-Ball (a port's choice, SDK 1.1) pushes the pots by the roll's speed (scale unverified). The 8-bit computers'
ports (`A8/Atari8.Ports.cs`, Emulation > Atari > Controller ports) take a joystick, two paddles (POT0-7: 228 to 1) or the
Trak-Ball in either mode (four ports on the 400 / 800, two on the XL / XE).

## 5200

`Atari5200` (`A5200/Atari5200.cs`) is an `AnticMachine` (`A8/AnticMachine.cs`): one machine cycle per CPU bus cycle, each
waiting out the cycles ANTIC takes (`Antic.Busy`: missiles at cycle 0, the display list at 1, players at 2-5, LMS / jump
addresses at 6-7, refresh from 25 every 4 cycles, playfield and character fetches at the manual's start cycles and rates,
nothing from cycle 106), WSYNC holding the CPU until cycle 105, the VBI at line 248 cycle 7, DLIs at cycle 8. ANTIC
(`A8/Antic.cs`) works out each line at its cycle 0: display list (blank, jump, JVB, LMS, modes 2-F), fine scrolling,
playfield widths, character modes (CHBASE, CHACTL, mode 3's descenders), player / missile DMA. GTIA (`A8/Gtia.cs`) draws
the line colour clock by colour clock as far as the CPU has run (so mid-line colour and position writes land in place):
players and missiles in three widths, the manual's priority equations (fifth player, multicolour players), hi-res
playfields, the three GTIA modes, the collision latches, the triggers and CONSOL. Cartridges (`Cart5200.cs`): mirrored
4 / 8 / 16 / 32 KB, two-chip 16 KB (code at 6000h-9FFFh; told apart by where the code's near references fit) and the 40 KB
Bounty Bob board. Controllers: the analog stick through POKEY's pots (the d-pad pushes it to its edges), the bottom
button on GTIA's triggers, keypad and top button through POKEY's keyboard scan on the controller CONSOL selects. The
built-in firmware (`Bios5200.cs`) is BeamRacer's: the entry points games jump to (the NMI at FCA2h, the IRQ dispatcher at
FC03h, the system VBI at FCB8h / FCBDh, the exit at FCB2h, the keypad routine at FD02h, the default vector table at FE95h)
were found by running the original as a black box (`NesTest a52probe --trace`); see the clean-room document.

## 400/800/XL/XE computers

`Atari8` (`A8/Atari8.cs`) is an `AnticMachine` like the 5200, with the computers' memory map: 48 KB (800), 64 KB (800XL) or
128 KB (130XE) of RAM, the PIA (`PORTA` the joysticks; `PORTB` on the XL / XE switching the OS ROM, BASIC, the self-test ROM
and the 130XE's four 16 KB banks at 4000h for the CPU and ANTIC separately), cartridges (`Atari8Cart.cs`: 8 / 16 KB, the right
slot, XEGS 32-128 KB; `.car` headers or raw dumps by size). The keyboard (`Atari8Keyboard.cs`) is the shared keyboard device:
the frame's key bits are scanned the way POKEY does (key code, Shift, Control, debounce, the keyboard and Break interrupts);
START / SELECT / OPTION reach CONSOL. The media layer holds disk drive 1 and the program recorder (`MediaBay`): disks are
`.atr` (writes go to the overlay) and `.atx` track images (`AtariDisk.cs`: phantom sectors by the angle of the disk, missing
sectors, weak bytes, the head's track), tapes `.cas`; `.xex` binary load files are loaded by the OS. A zip of KryoFlux flux
dumps ("NN.S.raw" track files, the preservation sets' "(Kryoflux)" zips) opens as the disk it holds: `AtariFlux.cs` decodes
each track's FM recording (ID and data marks, CRCs, the 810's complemented data bytes) over all the dump's turns into an
`.atx` track image in memory, so each sector keeps its angle, a sector whose CRC fails on every turn reads as a CRC error and
one that reads differently from turn to turn as weak. A 96 tpi dump's half tracks are left out by their IDs. Enhanced
density (MFM, the 1050) is not decoded.

The OS is BeamRacer's (`Atari8Os.cs` builds the 16 KB image; `Atari8.Os.cs`, `Atari8.Cio.cs` are its routines, run as traps):
the documented vectors and RAM variables, the cold / warm start, the boot (cartridge init, disk boot through the boot header,
DOSINI, the cassette boot, binary load files with INITAD / RUNAD, then the cartridge, DOSVEC or a memo pad), SIO and DSKINV for
the disk and the recorder (the drive's time is spent in a wait loop with interrupts running, using the 810's ideal timing
from the Altirra manual: the copy of a phantom sector is the one under the head), CIO with eight IOCBs and HATABS (DOS's D:
handler loaded from disk is called as 6502 code), and its handlers: E: (the screen editor: logical lines, cursor
control characters, insert / delete, the record on Return), S: (graphics 0-15 with the text window; PLOT, LOCATE, DRAWTO
(XIO 17); XIO 18 fill is drawn as a line), K: (ATASCII with Caps and inverse), C: (reading records), P: (absent). The
vertical blank keeps the shadows, the clock, the five timers and key repeat. There is no BASIC; the original OS and BASIC
can be set (unverified: no original ROM was at hand). A BASIC of BeamRacer's own (the tokenised program format SAVE writes,
the statements and the BCD floating point the manuals document) is feasible clean-room, as the C64's is, but only one title of
the sets at hand needs it (Air Rescue I), so it is not built yet.

Optional enhancement, off by default ([manual](../manual/enhancements.md)): **Overclock CPU** (`Atari8.Enhance.cs`,
`AnticMachine.RunHeldTime`). At the start of line 248 (before the VBI) the 6502 runs on for 25, 50 or 100% of a frame's
cycles while time stands still: bus cycles do not tick ANTIC, GTIA or POKEY, and neither ANTIC's DMA nor WSYNC stalls the
CPU. It ends at a WSYNC write, a pending NMI or a jammed CPU; not in the first 180 frames; refused in hardcore mode. There is
no sprite-limit option: GTIA draws its four players and four missiles on every line, so there is no per-line limit to lift.
The 5200 shares `AnticMachine` but has no enhancement (it is a plugin platform, outside the hosts' enhancement settings).

## 7800

`Atari7800` (`A7800/Atari7800.cs`) counts master clocks: 4 per CPU cycle, 6 for TIA / RIOT accesses. MARIA (`Maria.cs`) does its
DMA from line 16 (`FirstDmaLine`) for the 240 (PAL 272) shown lines: it walks the display list list and the zone's display lists (4- and 5-byte headers, indirect /
character mode, holey DMA), draws 160A/B and 320A-D, and its DMA time is added to the line so the CPU is
halted for it; a DLI raises an NMI. Cartridges (`Cart7800.cs`): flat, SuperGame (with RAM / bank 6 at 4000h), Absolute,
Activision, POKEY at 4000h or 450h. Without the BIOS the console starts in the state the BIOS leaves (INPTCTRL locked in 7800
mode) at the cartridge's reset vector; no signature check.

## Lynx

`Lynx` (`Lynx/Lynx.cs`) counts 16 MHz ticks; Mikey's timers (`Mikey.cs`) count microseconds, chain (0-2-4, 1-3-5-7-audio),
and timer 0's borrow draws a display line (DMA from DISPADR, 4 bits a pixel through the 16-entry palette) and timer 2's ends
the frame. Writing CPUSLEEP after SPRGO runs Suzy's sprite engine (`Suzy.cs`: SCB chain, reload depth, literal and packed
data, quadrants, sizes, stretch, tilt, flips, sprite types, collision buffer) while the CPU sleeps, for the bus time it
counted. Suzy's math unit multiplies (signed or not, accumulating) and divides. The cartridge (`LynxCart.cs`) is a page
shift register and a counter. The EEPROM (`LynxEeprom.cs`) speaks the 93Cxx command set. The built-in start-up
(`LynxBoot.cs`) loads the two files named by the cartridge's directory and starts the second without decrypting the
loader; how that layout was learnt is in the clean-room document. The handheld frame is drawn in code (`LynxFrame.cs`).

## States, rewind, netplay, movies

Every core saves all its fields through `StateSnapshot` (`StateIo.cs`, with a layout signature and a consistency check on
load). Power-on is fixed (registers, RAM cleared), so movies and netplay replay exactly. The dump headers (.a78, .lnx) are
left out of the netplay content hash (netplay protocol 22 names the platforms on the wire by id; 23 added the 5200) and the RetroAchievements hash (`Platforms.SetContentHeaderRule`). RetroAchievements
console ids: 2600 = 25, 5200 = 50, 7800 = 51, Lynx = 13 (the 5200 hashes the whole file; unverified against rcheevos). The 400/800/XL/XE
have no RetroAchievements console here (unverified whether rcheevos has added one); netplay protocol 28 added them, a disk set
travelling as its first disk.

## Tests

- `NesTest mos6502test`: SingleStepTests 6502 / 65C02 sets and Klaus Dormann's functional and decimal tests.
- `NesTest ataritest`: the test programs (hello8 and boot8 for the computers) in `tools/NesTest/fixtures/atari` (picture, input, sound, states, bank
  switching, detection, hashing, determinism, rewind, run-ahead, netplay, movies).
- `NesTest compat <set>`: the sweeps (`../compat/a2600.md`, `../compat/a5200.md`, `../compat/a7800.md`, `../compat/lynx.md`).
- `NesTest lynxprobe`, `a26probe`, `a52probe`: black-box probes used to learn the Lynx boot layout and to debug 2600 games.

## Viewers

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `A2600/Atari2600.Inspect.cs` with `Tia.Inspect.cs` and `TiaAudio.Inspect.cs` (the 2600 keeps no picture memory: from the first viewer request the TIA notes which object drew each pixel), `A8/AnticMachine.Inspect.cs` with `Antic.Inspect.cs`, `Gtia.Inspect.cs` and `Pokey.Inspect.cs` (the 5200 and the computers: the playfield drawn again by copies of ANTIC and GTIA with each line's registers as noted), `A7800/Atari7800.Inspect.cs` with `Maria.Inspect.cs` (the display lists walked and drawn by a copy of MARIA), and `Lynx/Lynx.Inspect.cs` with `Suzy.Inspect.cs` and `Mikey.Inspect.cs` (every sprite Suzy drew, noted from the first request and drawn again by a copy of Suzy). They read the console without side effects, a debug mute changes only what is mixed, and none of it is in the save state; `NesTest inspecttest` checks it, and that the main layer, the sprites and the palettes hold what the core drew.

## Layer switches

View > Layers: the 2600's playfield, ball, players and missiles (`Tia.View.cs`), the 7800's direct and character objects (`Maria.View.cs`: a copy of the line buffer is drawn and shown, since MARIA's own buffer is state), and the playfield, players and missiles of the 5200 and the computers (`Gtia.View.cs`). The collision registers are set before the switches apply. The Lynx has none: Suzy draws its sprites into RAM, which games read.

## Gaps

See the platform's known issues on the [index](../index.md).
