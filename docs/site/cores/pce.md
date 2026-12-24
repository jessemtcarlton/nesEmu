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

The **CD-ROM² unit is not emulated yet**. `PceCore.PceCd` (`src/PceCore/PceCd.cs`) holds its RAM and the places the console
calls it, but no CD image can be loaded and no System Card is implemented.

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

- **the timer**: one count per 3072 master clocks (1024 high-speed cycles) whatever the CPU speed; at zero it reloads and
  raises the timer interrupt (`Pce.TimerTick`);
- **the PSG**, which is brought up to time before every PSG write and at the end of the frame (`Pce.RunAudio`);
- **the CD unit** (`PceCd.Advance`, which does nothing yet).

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
  games, see the clean-room document).
- **Block transfers** run one byte per step, so interrupts and the line schedule see the CPU's time advance during them.

## Memory map

The physical map (`Pce.cs`): HuCard pages 00h-7Fh, the CD unit's RAM at 80h-87h (not used yet), backup RAM at F7h, work RAM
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
pads (netplay protocol 20 allows five players).

## States and identity

`Pce.SaveState` (`Pce.Core.cs`) writes a header (magic "PCES", version, game CRC, layout signature, console flags) and the
Brotli-compressed state from the reflection serializer. A state of another game, console or build layout, or a damaged one,
is refused and the running game is untouched (`NesTest coretest` checks it). The game identity is the CRC32 of the image after
header removal and bit-order repair.

## Firmware

None for HuCards. The CD-ROM² System Card (and a built-in replacement for it) is part of the CD work, which has not started.

## Tests

- `NesTest pcetest`: the 65C02 opcodes the HuC6280 shares with the 65C02 against the SingleStepTests 65x02 data
  (`--part cpu`), hand-written cases for the HuC6280's own instructions (`--part ops`), units (`--part units`: the copier
  header, the bit-reversal check, the 384 KB and 768 KB layouts, the region bit, the multitap's protocol, a state round trip
  and damaged-state refusal, the test card's picture, sound and button), and sample games when the sets are present (`--part roms`).
  `--film` and `--sheet` make picture strips and contact sheets for looking at a game.
- `NesTest coretest`: BeamRacer's own test card (`PceTestCard`, written here) on both consoles: state round trip, determinism,
  rewind, run-ahead, five-player netplay and movies, damaged-state refusal, memory spaces.
- `NesTest compat` over both sets, and the hashes-only baselines `tools/NesTest/baselines/pce-set.json` and `sgx-set.json`.

## Known gaps

- No CD-ROM² / TurboGrafx-CD, Super CD-ROM², Arcade Card or System Card.
- Line-based VDC: mid-line register changes show from the next line; no per-dot VRAM access timing (VRAM is always
  accessible to the CPU).
- The VDC / VCE access penalty is one cycle for every access; other wait states are not modelled.
- The 384 KB layout and the raster compare timing were inferred from games, not documents.
- Some titles in the sets still stop (see the compatibility pages).

## Enhancements

Optional, off by default ([manual](../manual/enhancements.md)): "Remove sprite limit" draws the sprites past the 16 a line on
each VDC while the overflow flag follows the chip (`Vdc.FetchSprites`, `Vdc.NoSpriteLimit`); "Overclock CPU" gives the
HuC6280 extra time after the last display line (`Pce.Enhance.cs`).
