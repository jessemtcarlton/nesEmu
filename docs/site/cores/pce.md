# PC Engine / TurboGrafx-16 and SuperGrafx core

The PC Engine core runs the NEC PC Engine (Japan), the TurboGrafx-16 (USA) and the SuperGrafx. The main class is
`PceCore.Pce` (`src/PceCore/Pce.cs`, its `IConsoleCore` side in `src/PceCore/Pce.Core.cs`). The CPU is its own class,
`PceCore.HuC6280` (`src/PceCore/HuC6280.cs`, the instructions in `HuC6280.Ops.cs`): the HuC6280 differs from a 65C02 in its
cycle counts, bus behaviour, mapper and extra instructions enough that it shares no code with the other 6502-family cores.
The SuperGrafx is not a separate core: a `.sgx` file (or a game from the SuperGrafx folder) switches on the second VDC, the
HuC6202 mixer and 32 KB of work RAM in the same class, and the core reports `ConsoleSystem.SuperGrafx`.

All of it was written clean-room from public documents; the sources are listed in
[PCENGINE.md](../../cleanroom/PCENGINE.md). Game compatibility for both sets (PC Engine / TurboGrafx-16 and SuperGrafx) is on the
[compatibility page](../compat/pce.md).

The **CD-ROM² unit** (PC Engine CD-ROM², TurboGrafx-CD, Super CD-ROM² and the Arcade Card) is `PceCore.PceCd`
(`src/PceCore/PceCd*.cs`), and its BIOS is **BeamRacer's own System Card**, written here in HuC6280 assembly
(`src/PceCore/SystemCard/*.s`); no original System Card is needed or used. See [CD-ROM²](#cd-rom) below and the provenance in
[PCECD.md](../../cleanroom/PCECD.md). Disc compatibility is on the [PC Engine compatibility page](../compat/pce.md) (the CD set at its end).

![PC Engine core: the HuC6280 (CPU, MPR mapper, PSG, timer and pads) on the physical bus with the HuCard, RAM, the VDC and VCE, and the CD-ROM² unit fed by the shared CD layer](../img/diagrams/core-pce.png)

Diagram source: [`diagrams/core-pce.txt`](../diagrams/core-pce.txt); the code it was drawn from is listed under the picture.

## At a glance

| | PC Engine / TurboGrafx-16 | SuperGrafx |
|---|---|---|
| CPU | HuC6280 at master / 3 (7.16 MHz) or master / 12 (1.79 MHz), switched by CSH / CSL | the same |
| Master clock | 21,477,272.7 Hz (NTSC colour burst x 6, `Pce.MasterClock`) | the same |
| Line / frame | 1365 master clocks a line (`Pce.LineClocks`); 262 or 263 lines (VCE control bit 2) | the same |
| Frame rate | 59.82 Hz with 263 lines, 60.05 Hz with 262 (`Pce.NominalFrameRate` is the 263-line rate) | the same |
| Picture | 256, 342 or 512 dots wide by the dot clock (5.37, 7.16, 10.74 MHz), 240 lines (lines 20-259 of the frame) | the same, two VDCs mixed |
| Colours | 512-entry table of 9-bit GGGRRRBBB colours (`Vce`), colour burst bit (black and white) | the same |
| Video | one HuC6270 VDC, 64 KB VRAM (`Vdc`) | two VDCs, the HuC6202 VPC (`Pce.Video.cs`) |
| Work RAM | 8 KB, mirrored at F8h-FBh | 32 KB at F8h-FBh |
| Sound | the HuC6280's PSG: 6 wave channels, stereo (`Psg`) | the same |
| Output | interleaved stereo floats at the host rate (`Pce.Audio.cs`) | the same |
| Media | `.pce`, `.sgx`, zips; 512-byte copier headers and bit-reversed TurboGrafx images undone; at most 2.5 MB plus a header (`PceCartridge.MaxSize`) | `.sgx` |
| Save | 2 KB backup RAM at page F7h (the Tennokoe Bank / backup booster for HuCards), saved as a battery file | the same |

## Timing and scheduling

Time is counted in **master clocks** inside a line. `Pce.RunFrame` runs every line of the VCE's frame (262 or 263) from the
vertical sync; each line (`Pce.RunLine`) has four steps:

1. `Vdc.BeginLine` (both VDCs on a SuperGrafx) starts the line: the vertical layout is followed, a late raster match is
   raised (below), and the interrupt line is updated.
2. The CPU runs up to the line's display start (`DisplayStartDot` x master clocks per dot), and the line is drawn
   (`RenderLine`).
3. The CPU runs to the end of the display, where `Vdc.LineEvents` raises the next line's raster compare and, on the last
   display line, the vertical blank interrupt and the sprite table DMA.
4. The CPU runs to the end of the line (1365 master clocks).

`Pce.RunCpu` steps the HuC6280 one instruction (or one byte of a block transfer, or an interrupt's start) at a time. Each
step's cycles are multiplied by 3 at high speed or 12 at low speed. The same master clocks drive:

- **the timer**: one count per 3072 master clocks (1024 high-speed cycles) whatever the CPU speed; passing zero it reloads and
  raises the timer interrupt, so the interrupt comes every reload + 1 counts (`Pce.TimerTick`). A read of 0C00h late in the
  instruction that runs across a count sees that count, and across the wrap it sees 7Fh before the reload
  (`Pce.TimerCountAtRead`; Battle Royale waits for a count that is not 0 with reload 0; inferred from the game, see the
  clean-room document);
- **the PSG**, which is brought up to time before every PSG write and at the end of the frame (`Pce.RunAudio`);
- **the CD unit** (`PceCd.Advance`): the drive's command, seek and sector timers, the CD-DA player and the ADPCM.

Reads and writes of the VDC and VCE add one CPU cycle (`HuC6280.Penalty`, set in `Pce.Io.cs`).

## The HuC6280

`HuC6280` implements the 65C02 instruction set (the Rockwell bit instructions included) and the HuC6280's own instructions:
the T flag (ADC / AND / EOR / ORA on the zero-page byte at X), the block transfers (TII, TDD, TIN, TIA, TAI), SXY / SAX / SAY,
CLA / CLX / CLY, ST0-ST2, TAM / TMA, CSL / CSH, TST, SET and BSR. Its cycle counts follow the archaicpixels instruction table:
no page-crossing penalties, no dummy reads or writes, the decimal-mode extra cycle. Zero page and stack are at logical
2000h / 2100h.

- **Memory mapper**: eight MPRs map the eight 8 KB logical pages onto 256 physical 8 KB pages (2 MB). Reset sets MPR7 to 0 so
  the first ROM page appears at E000h where the vector is. `Pce` keeps a page table rebuilt on bank switches and state loads.
- **Interrupts**: IRQ2 (CD / BRK), IRQ1 (VDC) and the timer, with the disable (1402h) and pending (1403h) registers.
  CLI and PLP take effect one instruction late (`HuC6280._irqDelay`), which games' interrupt handlers need (inferred from
  games, see the clean-room document); so does a write to 1402h that unmasks a pending request (`HuC6280.PollBeforeWrite`:
  After Burner II's timer handler unmasks the timer and acknowledges it in the next instruction).
- **Block transfers** run one byte per step, so interrupts and the line schedule see the CPU's time advance during them.

## Memory map

The physical map (`Pce.cs`): HuCard pages 00h-7Fh (the System Card's with a disc), the Super System Card's RAM at 68h-7Fh, the
CD unit's RAM at 80h-87h, the Arcade Card's ports at 40h-43h, backup RAM at F7h, work RAM
at F8h-FBh, the hardware page at FFh. The hardware page (`Pce.Io.cs`): the VDC at 0000h (the VPC and second VDC at 0008h-001Fh
on a SuperGrafx), the VCE at 0400h, the PSG at 0800h, the timer at 0C00h, the joypad port at 1000h, the interrupt controller
at 1400h, the CD interface at 1800h. Reads of the PSG, timer, joypad and interrupt controller go through the I/O buffer (the
last value written there).

## HuC6270 VDC

`Vdc` (`src/PceCore/Vdc.cs`) is line based: each line is drawn at its display start in one pass.

- **Background**: 32-128 x 32-64 characters (MWR), BXR / BYR scrolling with the line counter reloaded when BYR is written.
- **Sprites**: 64 in the sprite attribute table, 16x16 to 32x64, flips, priority over the background. Up to 16 16-dot
  units a line; more set the overflow flag. Sprite 0 collision sets its flag when drawn.
- **DMA**: VRAM to VRAM (with its end interrupt) and VRAM to the sprite table at vertical blank (once, or every frame with
  DCR's auto bit).
- **Interrupts**: raster compare (RCR, counted from 64 on the first display line), vertical blank, overflow, collision,
  DMA ends.
- **Burst mode**: background and sprites off when the display starts means no VRAM fetches for that frame.
- **Raster compare timing**: the compare matches every line of the display and the first line after it, that one raised as
  the next line starts, after the vertical blank interrupt (inferred from games, see the clean-room document).
- **A status read across the display's end**: the line's events (the next line's raster match, the vertical blank) come
  between instructions, at the first instruction boundary past the display's end; a status read in the instruction that runs
  across that moment, falling after it (counted from the bus accesses the instruction made before the read), raises them first
  and so sees VD and acknowledges it before the interrupt is taken (`Pce.CatchUpLineEvents`). Dungeon Explorer, Busou Keiji -
  Cyber Cross and Lode Runner - Lost Labyrinth poll VD this way with the vertical blank interrupt on (inferred from games).

## HuC6260 VCE and the picture

`Vce` holds the 512-entry colour table (0-255 background, 256-511 sprites), the dot clock (4, 3 or 2 master clocks per dot)
and the frame length. `Pce.Video.cs` cuts a window of dots out of each line from the sync, where the standard 256 / 336 /
512-dot modes begin, so a game that changes its VDC's horizontal registers stays in place. A frame whose lines use different
dot clocks is put together at the widest width used, the narrower rows stretched to it (`ComposeFrame`). The hosts show the
picture at 4:3, all widths filling the same width of a television (`FrontFrame.CopyNarrow` narrows it to 256 for the
standard renderer; the HD path keeps it whole).

**SuperGrafx**: the HuC6202 VPC (registers at 0008h-000Fh) chooses between the two VDCs' pixels by two window widths and
four priority settings (01b and 10b swapped from sgxtech.txt's text, as games need: see the clean-room notes), and ST0-ST2
can be sent to the second VDC (`Pce.Video.cs`, sgxtech.txt).

## PSG

`Psg` (`src/PceCore/Psg.cs`): six channels of 32-step 5-bit waveforms at a 12-bit period of the 3.58 MHz sound clock; direct
D/A (DDA) mode on each; noise on channels 5 and 6; channel 2 as the LFO modulating channel 1; 5-bit volume per channel
(1.5 dB steps), left / right balance per channel and for the whole (3 dB steps). It leaves one averaged stereo sample per 16
sound clocks; `Pce.Audio.cs` filters out the DC level and resamples to the host rate.

## HuCards

`PceCartridge` (`src/PceCore/PceCartridge.cs`):

- **Images**: a 512-byte copier header (size mod 8 KB = 512) is removed; a bit-reversed TurboGrafx-16 image is detected by its
  reset vector and turned back. The hash for RetroAchievements and the game identity use the bytes after both steps.
- **Plain boards**: power-of-two sizes mirror over 00h-7Fh. A 768 KB card is two chips chosen by bank bit 6. A 384 KB card
  answers as three 128 KB parts (the layout was inferred from what games bank; see the clean-room document).
- **Street Fighter II' Champion Edition**: 512 KB fixed, four 512 KB banks at 40h-7Fh selected by writes to 1FF0h-1FF3h.
- **Populous**: 32 KB of RAM on the card at pages 40h-43h.
- **Backup RAM**: 2 KB at page F7h, locked and unlocked through 1803h / 1807h as on a Tennokoe Bank or backup booster. It is
  saved as the game's battery file once the game has written there.

## Pads

`Pce.Input.cs`: the joypad port's SEL / CLR protocol; two-button pads (I, II, Select, Run, the d-pad), six-button pads
(the Avenue Pad 6: III-VI on alternate scans) and the multitap (five pads, stepped on each rising SEL and restarted by CLR). Turbo I / II (pad bits 12 and
13) press I / II on alternate pairs of scans (the pad counts CLR pulses). The port's region bit reads as a PC Engine or a TurboGrafx-16
(Emulation > PC Engine / TurboGrafx-16 > Console: Auto picks by the file name's region tag).

The input frame (`PceInputLayout`, `Pce.Core.cs`): five pads at bytes 0-1, 2-3, 4-5, 6-7 and 8-9 (bits 0-13: Up, Down, Left,
Right, I, II, Select, Run, III, IV, V, VI, Turbo I, Turbo II); reset and power at byte 11. Netplay and movies carry all five
pads (netplay protocol 20 allows five players). Byte 10 holds what the port has (a pad or multitap, or the PC Engine Mouse);
the mouse (bytes 12-14) sends Delta X and Delta Y in four scans, the high then the low nibble, with SEL high, and its buttons
with SEL low; it counts left and up as positive (pce-devel; the sign is unverified on a game).

## States and identity

`Pce.SaveState` (`Pce.Core.cs`) writes a header (magic "PCES", format version 2, game CRC, layout signature, console flags,
CD BIOS) and the Brotli-compressed state in the named format the NES and Super NES cores use (`src/NesCore/StateFormat.cs`):
the field layout of every saved class (names and types), then the values, so a state is applied by field name. A field the
state lacks gets its power-on value (the console is powered on before the values are applied), and a field this build lacks
is skipped, so a state of a later build loads too, without what that build added. A later format version is refused ("made by
a newer version of the emulator").

Version 1 states (the raw body with only a hash of its layout: every build up to v1.0.1294 and main ba2a5494) load through
the layouts of the builds that wrote them, recovered from the git history: the 76 commits on main that changed src/PceCore,
src/NesCore or src/Mos6502Core since the core began (d6d0e450) hold 2 distinct layouts (`src/PceCore/Resources/state-layouts.txt.gz`,
remade by `scripts/state-layouts.sh`; the commits each covers are in `state-layouts.md`). A version 1 state of a build not
among them (a local build of a branch) is refused ("an incompatible emulator build"). The fields those states lack (the
mouse's position and counters, added after them) load at their power-on values.

A state of another game or console, or a damaged one, is refused and the running game is untouched (`NesTest coretest`
checks it). Rewind, run-ahead and netplay's rollback keep the raw snapshot of the running build (`SaveStateRaw`), which is
not affected. The game identity is the CRC32 of the image after header removal and bit-order repair.

`NesTest statecompat` loads the HuCard, SuperGrafx and CD states that v1.0.1294 (c5a4f2e) made of BeamRacer's test card and
of pcecdtest's test disc (`tools/NesTest/fixtures/States/cores`), and checks that each runs on the same 120 frames, picture
and sound, as that build ran them from the same state; `statecompat --earlier <dir>` does the same with any earlier build's
cores, made at test time.

## CD-ROM²

`Pce.LoadCd` (`src/PceCore/Pce.Cd.cs`) starts a disc: the System Card is loaded as the HuCard, the work RAM and backup RAM are
cleared, and a `PceCd` is attached to the disc (`.cue` / `.bin`, `.iso`, `.chd`, or a zip of a cue sheet and its tracks, read
in place) through the shared CD layer `NesCore.Media.Cd`. The game identity is the disc's id.

- **The drive** (`PceCd.Drive.cs`, 1800h-1804h, 1808h): the SCSI-like bus seen through 1800h (BSY, REQ, MSG, C/D, I/O), the
  selection, command, data-in, status and message phases with the REQ / ACK handshake (1802h bit 7, or the automatic
  acknowledge of a read of 1808h), the interrupt enables (1802h) and flags (1803h: transfer ready, transfer done, ADPCM half and
  end), the reset line (1804h). Commands: TEST UNIT READY, REQUEST SENSE, READ (6), the NEC audio search, play and pause
  (D8h, D9h, DAh), the subchannel Q (DDh) and the table of contents (DEh). A read seeks 16 ms plus 1 ms per 400 sectors, then
  delivers a sector every 1/75 s (unverified timing).
- **CD-DA** (`PceCd.Audio.cs`): plays from the search's place to the end given (once, repeating, or with the end interrupt),
  pauses and stops; its samples are mixed with the PSG and readable at 1805h / 1806h; the fader (180Fh) fades the CD-DA and / or
  the ADPCM over 6 or 2.5 seconds.
- **ADPCM** (`PceCd.Adpcm.cs`): the OKI MSM5205 decoder (4-bit samples, 49 step sizes) at 32 kHz / (16 - rate); its 64 KB RAM
  with the read and write addresses, the length, the half and end flags, and the DMA from the drive (180Bh), whose bits clear
  when the transfer ends.
- **RAM**: 64 KB of CD RAM (80h-87h), the Super System Card's 192 KB (68h-7Fh) and the Arcade Card's 2 MB behind its four
  ports (`PceCd.ArcadeCard.cs`). Both are on (`Pce.CdSuperCard`, `Pce.CdArcadeCard`).
- **Backup RAM**: the 2 KB at F7h, unlocked by 1807h and locked by a read of 1803h, saved as the game's battery file.

### BeamRacer's System Card

The card (`src/PceCore/SystemCard/syscard.s`, `defs.s`, the generated `entries.s`, and the PSG driver `psgdrv.s` with
`psgdefs.s` and the generated `psgdata.s`) is assembled by `NesTest pcecdtest build`
into `src/PceCore/Resources/syscard.bin` and built into PceCore. It follows NEC's "Hu7 CD System BIOS Manual": the call table
at E000h-E0E4h, each routine's registers, the work RAM at 20DCh-22D0h, max_mapping at FFF5h, the IPL information block. It
has the boot, the IPL (the header of the data track's record 1, the opening picture and ADPCM, the program, the jump), the
CD_, AD_, BM_, EX_ and MA_ routines, the interrupt handlers with irq_m's eight bits and the vectors at 2200h, and the vertical
blank work (the control register, scroll, pads, random seed, palette commands), AD_CPLAY's streaming of long ADPCM through
the 64 KB buffer, and the PSG driver (PSG_BIOS / PSG_DRIVER: all 21 functions of NEC's PSG driver manual, 12 tracks, the
track commands, envelopes, modulation, percussion and fades, run by the vertical blank or the timer from bank 2). The console
sees a 256 KB card: bank 0 the BIOS, bank 2 the PSG driver, banks 04h-1Eh the kanji font EX_GETFNT reads (16 x 16 and
12 x 12, JIS level 1, from the public-domain Shinonome fonts, not NEC's), the rest RTS or empty. Each entry first writes the
routine's number to 18F0h, so the core counts the calls and logs those this card does not implement (`PceCd.Bios.cs`:
CD_CONTNTS, EX_JOYREP, GRP_BIOS and the ADPCM streaming pair; no document found gives their registers and no disc of the set
calls them). The driver's waves, envelopes, tuning and rates are BeamRacer's choices (the manual gives no data). The routines,
their sources, what is (unverified) and what each disc of the set calls are in [PCECD.md](../../cleanroom/PCECD.md).

## Firmware

None for HuCards. CD games use the built-in System Card above; an original System Card image is not used (the library's
BIOS section lists the built-in one).

## Viewers and debugger

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `Pce.Inspect.cs`, `Vdc.Inspect.cs` and `Psg.Inspect.cs`: they read
the console without side effects (no register reads, no open bus or latch changes), and a debug mute changes only what is mixed,
never the chip's state. The processor debugger ([Debugger](../tools/debugger.md#the-processor-debugger-systems-other-than-the-nes))
sees the HuC6280, by logical address (the MPRs map it as the program sees it; the MPRs are listed with the registers) through `Pce.Debug.cs` and `HuC6280.Debug.cs`: each processor calls its hook (`CpuDebugHook`) before an instruction and, while a read or write
breakpoint is set, on each data access (not the opcode and operand fetches); the debugger's cycle count is the CPU's own, penalties included; with no debugger open the hook is null and costs one test an instruction. None of this is in
the save state. `NesTest inspecttest`, `cpudebugtest` and `disasmtest` check it.

## Tests

- `NesTest pcetest`: the 65C02 opcodes the HuC6280 shares with the 65C02 against the SingleStepTests 65x02 data
  (`--part cpu`), hand-written cases for the HuC6280's own instructions (`--part ops`), units (`--part units`: the copier
  header, the bit-reversal check, the 384 KB and 768 KB layouts, the region bit, the multitap's protocol, a state round trip
  and damaged-state refusal, the test card's picture, sound and button), and sample games when the sets are present (`--part roms`).
  `--film` and `--sheet` make picture strips and contact sheets for looking at a game.
- `NesTest coretest`: BeamRacer's own test card (`PceTestCard`, written here) on both consoles: state round trip, determinism,
  rewind, run-ahead, five-player netplay and movies, damaged-state refusal, memory spaces.
- `NesTest pcecdtest`: the CD unit and the System Card, all synthetic (`--part asm`: the HuC6280 assembler and the built card
  against its source; `zip`: discs read in place from zips; `drive`: the handshake, phases, read timing, flags, interrupts and
  commands; `adpcm`: the ports, decoding, flags and DMA; `ipl`: a test disc built in the test boots through the card's IPL and
  its program checks the BIOS calls; `psg`: a test song through the PSG driver, its register writes each tick and the sound's
  level; `cdbios`: EX_GETFNT's font, AD_CPLAY's refills and stop, CD_PCMRD's channels, CD_SUBRD, EX_SATCLR / EX_SPRPUT beside
  a game's own control register). `pcecdtest boot <disc>` runs a disc and reports the BIOS calls, drive commands, I/O and
  busiest code (`--trace`, `--io`, `--hist`, `--video`, `--peek`, and the black-box probes `--count`, `--poll`, `--watch`,
  `--vdc`, `--crash`, `--from`, `--psg`). `pcecdtest font <dir>` makes the kanji font from the Shinonome BDF files.
- `NesTest compat` over both sets and the CD set (`pcecd`), and the hashes-only baselines `tools/NesTest/baselines/pce-set.json` and `sgx-set.json`.

## Known gaps

- CD-ROM²: the System Card is BeamRacer's own; routines games call that it does not implement return A = 0 (logged), its PSG
  driver's sounds and its kanji font are not NEC's, and code in a real card's other banks that a game calls directly is not
  there (Mugen Senshi Valis calls C950h in bank 1 and carries on). The Super CD-ROM² Taiken Soft Shuu maps its own bank at
  E000h, copies 8 KB from E964h over its own vectors and the next interrupt runs into nothing (not yet understood). CD discs have no RetroAchievements hash and are not offered over netplay; the libretro core does not open
  them.
- Line-based VDC: mid-line register changes show from the next line; no per-dot VRAM access timing (VRAM is always
  accessible to the CPU).
- The VDC / VCE access penalty is one cycle for every access; other wait states are not modelled.
- The 384 KB layout (not settled: the documented two-chip layout gives the same pictures in every 384 KB card seen), the
  raster compare timing, the status read across the display's end, the 1402h unmask delay and the timer's wrap were inferred
  from games, not documents; how long the timer shows 7Fh is not known (unverified).
- Some titles in the sets still stop (see the compatibility pages).

## Enhancements

Optional, off by default ([manual](../manual/enhancements.md)): "Remove sprite limit" draws the sprites past the 16 a line on
each VDC while the overflow flag follows the chip (`Vdc.FetchSprites`, `Vdc.NoSpriteLimit`); "Overclock CPU" gives the
HuC6280 extra time after the last display line (`Pce.Enhance.cs`).
- **Cheat codes** ([Cheat codes](../tools/cheat-codes.md#which-systems)): raw RAM codes (physical addresses, RAM at `1F0000`) are written before each frame; raw ROM codes replace what the CPU reads from the HuCard (`Pce.Cheats.cs`, `Pce.cs`).
- **HD packs** ([HD packs](../tools/hd-packs.md)): while a pack or Record HD pack is attached, each VDC notes per dot the
  background character or sprite quarter (a 16 x 16 cell is four 8 x 8 tiles) it drew (`Vdc.Hd.cs`), and per line the winner
  is recorded, on the SuperGrafx from the VDC the HuC6202 shows (`Pce.Hd.cs`; compositor and recorder shared,
  `NesCore/HdPacks`). All three dot clocks (the HD picture keeps the 342 and 512 widths); frames whose lines change dot clock,
  the two-plane CG modes and lines with layer switches on are not captured. CD-ROM² games the same. Sprite priority (in front
  of or behind the background) and the HuC6202's priority modes decide which tile a pixel records, as they decide the
  picture. With nothing attached the picture is the same, and a pack changes neither the picture the console makes nor its
  save state (`NesTest hdtiletest`, `hdpacktest`).
- **Layer switches.** `Vdc.cs` (`ViewHideBg`, `ViewHideSprites`, `ViewOnTop`) and `Pce.View.cs`: BG and sprites per VDC, one in front, and the SuperGrafx's VDC 2 in front of VDC 1 (`ViewMixVpc` instead of the VPC's mix). Hidden sprites are still fetched and still collide, so the collision and overflow flags are the console's.
