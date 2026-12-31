# Super NES / Super Famicom core

The Super NES core emulates the NTSC and PAL Super NES (Super Famicom) with standard cartridges in the LoROM, HiROM and
ExHiROM layouts, and six cartridge enhancement chips: DSP-1, DSP-2, Cx4, ST010, the Super FX (GSU-1 / GSU-2) and the SA-1,
with the board RAM they come with. The
console class is `SnesCore.Snes` (`src/SnesCore/Snes.cs`, `Snes.Dma.cs`, and the `IConsoleCore` adapter in
`Snes.Core.cs`); the project is `src/SnesCore`. Every part was written from public hardware documentation and test-ROM
sources; the clean-room record is [SNESCORE.md](../../cleanroom/SNESCORE.md) for the console and
[SNESCHIPS.md](../../cleanroom/SNESCHIPS.md) for the enhancement chips. No firmware file of any kind is needed.

See also: [How we build cores](../how-we-build-cores.md), [Super NES compatibility](../compat/snes.md).

![Super NES core: the 5A22 (65C816, CPU I/O, DMA) on the A bus, the PPUs and sound unit on the B bus, the cartridge with its coprocessor chips and boards, MSU-1 and the interfaces](../img/diagrams/core-snes.png)

Diagram source: [`diagrams/core-snes.txt`](../diagrams/core-snes.txt); the code it was drawn from is listed under the picture.

## At a glance

| Item | Value | Source |
|---|---|---|
| Main CPU | WDC 65C816 (the 5A22's core), 6 / 8 / 12 master clocks per bus cycle (3.58 / 2.68 / 1.79 MHz) | `Cpu65816.cs`, `Snes.Speed` |
| Master clock | NTSC 945/44 MHz = 21.477272 MHz; PAL 21.28137 MHz | `Snes.NtscMasterClock`, `PalMasterClock` |
| Scanline | 1364 master clocks (340 dots of 4 clocks); one 1360-clock line on every second non-interlaced NTSC frame; one 1368-clock line in PAL interlace | `Snes.NewLine` |
| Frame | NTSC 262 lines, averaged 357366 clocks: 60.0988 Hz; PAL 312 lines: 50.0070 Hz | `Snes.NtscFrameRate`, `PalFrameRate` |
| Resolution | 256 x 224 or 239 (overscan); 512 wide when any line of the frame is hi-res; height doubled in interlace (max 512 x 478) | `Snes.ComposeFrame` |
| Sound CPU | Sony SPC700 at 1.024 MHz (own 24.576 MHz crystal), 64 KiB audio RAM | `Spc700.cs`, `SnesApu.cs` |
| Sound chip | S-DSP, 8 BRR voices, 32000 Hz stereo; resampled to the host rate (default 48000), interleaved float stereo | `SnesDsp.cs`, `SnesApu.Output` |
| Media | `.sfc` / `.smc` (and `.swc` / `.fig` in the apps), with or without a 512-byte copier header; up to 16 MiB | `SnesCartridge.Parse` |
| Input | 12-button pads; port 1 a pad or the mouse; port 2 a pad, the mouse, the Multiplayer 5 (pads 2-5), the Super Scope, one or two Justifiers (fullsnes; the PPU counters latched through IOBit) | `Snes.Ports.cs`, `Snes.Core.cs` (`SnesInputLayout`) |

## Timing and scheduling

**Unit.** Time is counted in master clocks (`Snes._clock`, and `_h` for the position in the current line).

**The CPU drives time.** `Cpu65816` makes exactly one `ICpuBus` call per bus cycle (`Read`, `Write` or `Idle`). The
`Snes` implementation of those calls adds the cycle's length with `Tick(n)` before doing the access: `Speed(addr)` gives
6, 8 or 12 clocks by address, and an internal (`Idle`) cycle is 6 clocks. Because the time is added per access, the
per-address memory speeds and FastROM give the exact instruction timing without any cycle table.

**Line events.** `Tick` runs `RunEvents` whenever `_h` passes the next fixed event position (`EventPos = [24, 536, 600,
1112]`, then the line length):

| H (clocks) | Event | Code |
|---|---|---|
| 24 | HDMA initialisation (line 0 only) | `HdmaInit` |
| 536 | DRAM refresh: the CPU is held for 40 clocks, and the H/V timer is checked across them | `RunEvents` case 1 |
| 600 | The PPU draws the whole visible line from the register values at this moment | `SnesPpu.RenderLine` |
| 1112 | HDMA transfers for the line (lines before vertical blank) | `HdmaLine` |
| 1364 (1360 / 1368) | New line: V counter, vertical blank, frame end, sound catch-up | `NewLine` |

**Interrupts.** `Tick` checks the H/V timer IRQ inside every advance (`CheckIrq`): the H position compared is
`HTIME * 4 + 14` clocks, or 10 clocks in V-only mode. The refresh's 40 clocks are checked too (`RunEvents` case 1): the refresh
starts where the CPU access that crossed dot 536 ended (536 to about 547), so an HTIME of 83h-8Ch always falls in it and up
to about 8Fh can, depending on that access. Before this was fixed (branch snes-superfx) such an IRQ was lost for the line;
Ring ni Kakero (HTIME 8Eh) is the game in the Super NES baseline whose result changed with it. The IRQ is a level line on the CPU (`Cpu.IrqLine`) cleared by reading
TIMEUP ($4211) or disabling the timer. In V-only mode a write to $4200 or VTIME that makes the condition true (line VTIME,
after H=2.5) raises the IRQ at the write (`WriteIo`, `IrqConditionNow`; inferred from two games, see the
[errata](../errata.md)): RoboCop versus The Terminator acknowledges its line-31 IRQ by turning the timer off and on again
22 dots into line 32, and without this its line-32 handler ran a frame late and every second frame was black
(branch snes-robocop-blink). The H and H+V modes are unchanged. NMI is raised at the start of vertical blank (line 225, or 240 with overscan) when
enabled in NMITIMEN; enabling NMI while the vblank flag is still set raises it late, as on hardware, and it is taken after
the instruction that follows the write (`Cpu65816.NmiAfterNext`; fullsnes "4210h - RDNMI": "around after the next opcode").
Taken straight after the write, as before, Mega Man Soccer lost its NMI for good: it saves the value it wrote to $4200 with
the next instruction, and its NMI handler writes $4200 from that copy. The CPU samples interrupt lines before each
instruction (`Cpu65816.Step`).

**DMA.** A write to MDMAEN ($420B) only records the channels; `RunFrame` runs the general-purpose DMA (`RunGpDma`) after
the current instruction finishes. It aligns to 8 clocks, then costs 8 clocks per channel and 8 per byte. HDMA costs 18 + 8
per active channel, plus 8 a byte, 8 for a new line counter and 16 for an indirect address (Anomie's figures, cited in
`Snes.Dma.cs`). DMA and HDMA time is added with the same `Tick`, so line events and IRQs fire during long transfers.
A channel enabled in HDMAEN outside vertical blank is not set up again (its table address and line counter are as the
program left them); as fullsnes ("Starting HDMA midframe") describes, the frame's first channel (HDMAEN still 0) begins by
counting its line counter down, and a channel added beside running ones begins with a transfer (`Snes.WriteIo`, $420C).
Before this was fixed (branch snes-aladdin-flicker) such a channel kept the previous frame's do-transfer flag: Aladdin, which
enables its foreground scroll channel from an IRQ at line 8, sent the table's line count to BG2HOFS and its awnings jumped.
In the Super NES set baseline (1746 games, counted again with the visible-picture hash) 55 games changed with this fix,
54 of them in work RAM (HDMA time moves the CPU's), every one of them a game that enables an HDMA channel outside vertical
blank (counted at frames 600 and 1800); among them Super Ghouls 'N Ghosts (the game fullsnes names), whose
first level was black at frame 1800 and is now drawn, and Energy Breaker, whose intro picture is now whole.

**Sound.** The sound module runs from its own clock. It is caught up (`CatchUpApu`, running the SPC700 to
`_clock * 5632 / 118125` on NTSC or `* 102400 / 2128137` on PAL) whenever the CPU touches the ports $2140-$217F, at every
new line, and at the end of `RunFrame`. Inside the module every SPC700 bus cycle is one 1.024 MHz tick
(`SnesApu.Tick`); timers 0 and 1 step every 128 ticks (8 kHz), timer 2 every 16 (64 kHz), and the DSP produces one sample
every 32 ticks. For a CPU read of the ports the catch-up stops the SPC700 exactly at the CPU's moment, partway through an
instruction if need be (`SnesApu.RunTo`, `Spc700.StepWithin`): the stopped instruction keeps the read values of the cycles
it made, and goes on in the next catch-up by running again from its start, those cycles taken from what it kept without
touching the bus (an instruction makes the same cycles for the same read values; `snestest --part spc` stops every
SingleStepTests case after each of its cycles and checks the result). So the CPU sees exactly the SPC700's port writes made by
its moment. When the whole instruction crossing it ran first, the CPU once saw such a write up to four cycles early, and Parlor! Mini 6 and Sankyo
Fever! Fever!, which stream sound data in a race the SPC700 must win, lost it and hung (docs/cleanroom/SNESCORE.md "Timing
constants"). The other way, a CPU write is queued with its SPC700 cycle (`SnesApu.WritePortIn`), and the SPC700 sees it
from the next cycle on, also inside the instruction crossing it; run first and written after, as before, Dream Basketball -
Dunk & Hoop's uploader missed an index by a few cycles and the game hung. The catch-ups at the end of each line and frame
stop up to 12 SPC700 cycles short of the CPU's time (`SnesApu.RunBefore`), so those catch-ups run no SPC700 port read
ahead of the CPU's next write. The Lost Vikings 1 and 2 hung at the start without these two details. A CPU read of the
ports used to: run through the instruction crossing the CPU's time, that instruction's later reads of $F4-$F7 missed a CPU
write made within its last cycles (329 of 9390 such reads in `snestest --part ports` with a CPU that reads port 0 before each
write); stopped at the CPU's moment, none does. Within a cycle an SPC700 read takes the port at the cycle's start and a
port clear ($F1 bits 4 and 5) acts at its end (`SnesApu.ReadLead`): a read in cycle N sees the CPU writes stamped before
N-1, and the clear removes those stamped before N, also one no read has seen yet, and keeps later ones. Kishin Douji Zenki
- Tenchi Meidou clears the ports and reads one eight cycles later while the CPU writes it every 6 to 8 cycles; with the read
and the clear at the same point a write always fell between them and the game stayed black. Rendering Ranger R2 stopped in
a port-3 handshake at frame 900 for the same reason (inferred from the two games, unverified on a console; docs/site/errata.md).

**Frame end.** `RunFrame` loops `Cpu.Step()` until `NewLine` reaches the vertical blank start line; at that point
`ComposeFrame` builds the output picture, `FrameCount` increments and auto-joypad read is started if enabled.

**Enhancement chips** are not scheduled: each command's results are ready as soon as the command is complete (DSP-1,
DSP-2, ST010), and a Cx4 program runs to its stop instruction when it is started (cap of 4,000,000 instructions). See
the chips section.

## Memory map and buses

The A bus is decoded in `Snes.ReadBus` / `WriteBus`; the cartridge map is a table of 4 KiB pages over the whole 24-bit
space (`SnesCartridge._pageKind` / `_pageBase`, kinds none / ROM / SRAM / chip).

| Banks | Addresses | Contents | Speed (clocks) |
|---|---|---|---|
| 00-3F, 80-BF | 0000-1FFF | First 8 KiB of work RAM | 8 |
| 00-3F, 80-BF | 2100-21FF | B bus: PPU $2100-$213F, APU ports $2140-$217F (4 mirrored), WRAM port $2180-$2183 | 6 |
| 00-3F, 80-BF | 2000-20FF, 2200-3FFF | Open bus | 6 |
| 00-3F, 80-BF | 4000-41FF | Joypad serial ports $4016/$4017 | 12 |
| 00-3F, 80-BF | 4200-43FF | CPU I/O ($4200-$421F) and DMA registers ($4300-$437F) | 6 |
| 00-3F, 80-BF | 4400-5FFF | Open bus | 6 |
| 00-3F, 80-BF | 6000-7FFF | Cartridge (SRAM on HiROM / ExHiROM, chip registers on Cx4 / DSP-1 HiROM boards) | 8 |
| 00-3F, 80-BF | 8000-FFFF | Cartridge ROM | 8; 6 in banks 80+ when MEMSEL bit 0 is set |
| 40-7D, C0-FF | 0000-FFFF | Cartridge | 8; 6 in banks C0+ with MEMSEL |
| 7E-7F | 0000-FFFF | 128 KiB work RAM | 8 |

**Open bus.** `_mdr` holds the last value on the data bus (set by every CPU read and write and by DMA); unmapped reads
return it. The PPU keeps separate PPU1 and PPU2 open-bus latches for its partially driven registers (`SnesPpu.Read`), and
STAT77 / STAT78 / the counter registers mix open-bus bits in where fullsnes says they float.

**Cartridge layouts** (`SnesCartridge.BuildMap`): LoROM maps 32 KiB ROM banks at 8000-FFFF of banks 00-7D / 80-FF and at
0000-7FFF of 40-7D / C0-FF, with SRAM at 70-7D / F0-FF:0000-7FFF (and 8000-FFFF too when the ROM is 2 MiB or less).
HiROM maps 64 KiB banks at 40-7D / C0-FF and their upper halves at 00-3F / 80-BF, SRAM at 20-3F / A0-BF:6000-7FFF.
ExHiROM puts the first 4 MiB at C0-FF and the rest at 40-7D. ROM sizes that are not a power of two mirror their last
part (`RomOffset`).

**WRAM port.** $2180-$2183 give a 17-bit auto-incrementing pointer into work RAM.

**DMA units** (`Snes.Dma.cs`): eight channels, registers $43x0-$43xB (and $43xF mirroring $43xB), the eight transfer
patterns, increment / decrement / fixed A-bus stepping, both directions, HDMA direct and indirect tables with repeat line
counters. The A-bus side of a DMA cannot reach the B bus or the DMA registers (it reads open bus there).

## CPU (65C816)

- **Style:** an opcode `switch` in `Cpu65816.Ops.cs`; addressing-mode helpers spend their cycles through `Idle()` /
  `Read()` / `Write()`, so each instruction makes the same sequence of bus cycles as the WDC datasheet's tables. It is
  per-instruction code with per-cycle bus calls (no microcode table).
- **Coverage:** every opcode (an undecoded one throws), native and emulation modes, 8/16-bit M and X, decimal mode, the
  direct-page and stack wrapping rules of emulation mode (`_eaWrap`), MVN / MVP, WAI (an IRQ wakes it even with I set),
  STP, WDM (skips its signature byte), NMI, IRQ, BRK, COP and ABORT (ABORT unused on the Super NES).
- **Notable details:** the reset sequence spends five idle cycles before reading the vector; interrupts spend the cycles
  of the replaced opcode fetch; in emulation mode the (dp,X) pointer's high byte is read from the same page even when DL is
  not zero (gilyon cputest README); PLB / PLD and other 65C816-only instructions run with a 16-bit S and fix it up after.
  At power on S is $01FF (some games never set it; commit `0769a3c`), and A, X, Y and the N V Z C flags, which the reset
  sequence leaves as they were and hardware leaves undefined, are 0 (`Cpu65816.PowerOn`, also the SA-1's CPU). Before, they
  kept the values of the run before the power cycle, so a movie from power on replayed differently on a core that had run
  other frames first: gilyon's spctest reads Y before writing it. The frame count also starts again at power on. Nothing but
  the cartridge RAM survives a power cycle (`NesTest coretest`: three cores with different pasts save the same state after it).
- **Validation:** `NesTest snestest --part cpu` runs the SingleStepTests 65816 suite and compares registers, memory and
  every bus cycle (`tools/NesTest/SnesCpuTest.cs`). Commit `8c6462a` records 5,080,136 of 5,080,400 passing, the rest
  being the emulation-mode (dp,X) page wrap where the core follows the gilyon hardware note; the test harness now counts
  those as known divergences (`SnesCpuTest.KnownDivergent`). gilyon's `cputest-basic` / `cputest-full` and krom's
  CPU tests also run (below).

## Video (PPU1 + PPU2)

The two PPU chips are one class, `SnesPpu` (`SnesPpu.cs` for registers and memory ports, `SnesPpu.Render.cs` for the
renderer). The renderer is a **scanline renderer**: each visible line is drawn whole at H = 600 from the registers as they
are at that moment. Raster effects that change registers between lines (HDMA, H-IRQ handlers) are therefore seen;
changes in the middle of a line are not.

Per line: backgrounds (2/4/8 bpp, 8x8 or 16x16 tiles, offset-per-tile, mosaic, direct colour), mode 7 with EXTBG,
sprites with the 32-sprite range limit and the 34-tile time limit, the two windows with their logic, main and sub screens,
colour math (add / subtract, half, fixed colour, clip / prevent regions), pseudo hi-res and modes 5 / 6, and master
brightness through a lookup table. Layer order follows the fullsnes BG priority chart (`BgZ`, with the mode 1 BG3
priority bit). A layer the mode does not have (BG4 outside mode 0, BG3 outside modes 0 and 1, BG2 in mode 6 and in mode 7
without EXTBG) is transparent even when TM or TS enables it (unverified: fullsnes leaves it open; the games' pictures are
the evidence, see [errata](../errata.md)).

| Address | Name | Status | Notes |
|---|---|---|---|
| $2100 | INIDISP | Implemented | Forced blank, brightness; leaving forced blank on the first vblank line reloads the OAM address |
| $2101 | OBSEL | Implemented | Size pairs, name base, name gap |
| $2102-$2104 | OAMADD / OAMDATA | Implemented | Word latch for the low table, priority rotation bit; reloaded at vblank |
| $2105 | BGMODE | Implemented | Modes 0-7, BG3 priority, 16x16 tiles |
| $2106 | MOSAIC | Implemented | |
| $2107-$210C | BGnSC, BGnnNBA | Implemented | |
| $210D-$2114 | BGnHOFS / VOFS | Implemented | Write-twice latches; $210D/$210E also feed the mode 7 offsets. HOFS is kept whole between writes (the high-byte write takes bits 8-10 of what the low-byte write left) and cut to 10 bits where drawn; cut at every write (before branch snes-aladdin-flicker), bit 2 of every horizontal scroll was lost and scrolling stepped back every 4 pixels (387 games' pictures changed in the set baseline, none of them in work RAM; 19 games changed with both fixes, 423 in all;
Power Drive (Europe) differed only outside the visible picture, which the baseline no longer hashes; Super Mario World walked
right in Yoshi's Island 2 stepped back 77 times in 600 frames before and none after) |
| $2115-$2119 | VMAIN, VMADD, VMDATA | Implemented | Address translation, increment on low or high byte; writes only in vblank or forced blank |
| $211A-$2120 | M7SEL, M7A-M7Y | Implemented | |
| $2121-$2122 | CGADD / CGDATA | Implemented | Writes are not blocked during active display |
| $2123-$212B | Window registers | Implemented | |
| $212C-$212F | TM, TS, TMW, TSW | Implemented | |
| $2130-$2132 | CGWSEL, CGADSUB, COLDATA | Implemented | |
| $2133 | SETINI | Partial | Overscan, interlace (doubled height), pseudo hi-res, EXTBG; per-field BG / OBJ interlace is not drawn (no use of the field in `SnesPpu.Render.cs`) |
| $2134-$2136 | MPYL/M/H | Implemented | Signed M7A x M7B high byte |
| $2137 | SLHV | Implemented | Latches counters when WRIO bit 7 is set |
| $2138-$213A | OAM / VRAM read | Implemented | VRAM prefetch buffer |
| $213B | CGDATAREAD | Implemented | |
| $213C-$213D | OPHCT / OPVCT | Implemented | Two-read latches |
| $213E-$213F | STAT77 / STAT78 | Implemented | Time / range over, field, latch flag, PAL bit; chip versions 1 and 3 |

**Output.** `SnesPpu.Output` is 512 x 478 ARGB; `RowHires` marks hi-res rows. `ComposeFrame` makes the frame 512 wide if any
row is hi-res and doubles the pixels of the normal rows. Hosts show the picture at 4:3 (8:7 pixels on a 256 line).

**CPU-side I/O** ($4200-$421F, `Snes.WriteIo` / `ReadIo`): NMITIMEN, WRIO (with the counter latch on bit 7 falling), the
multiplier and divider (results available at once; divide by zero gives $FFFF and the dividend as remainder), HTIME /
VTIME, MDMAEN / HDMAEN, MEMSEL, RDNMI, TIMEUP, HVBJOY (H-blank when H >= 1096 or < 4; auto-joypad busy for 4224 clocks
from where the read starts), the auto-joypad registers $4218-$421F and the serial ports $4016 / $4017. The auto-joypad read
starts as fullsnes gives it: at H=74.5 of line 225 on the first frame, then on a 256-clock grid from there, at the first grid
point at or after H=32.5 (`Snes.AutoJoypadStart`). Lines start on multiples of 4 clocks and the first read is 2 mod 4 clocks
into its line, so every start is, and the grid's one point in each line's range falls in H=32.5-95.5, fullsnes' range exactly
(NTSC: it moves 8 or 12 clocks earlier a frame through all 64 places; PAL: 8 places). It used to
start at H=130 every frame, past fullsnes' range, which kept Aero the Acro-Bat on the Iguana logo (SNESCORE.md, "Timing
constants"). `NesTest snestest --part joypad` measures the read's edges with the H/V counter latch.

## Audio

- **SPC700** (`Spc700.cs`, `Spc700.Ops.cs`, `Spc700.Stop.cs`): every instruction with its cycle-by-cycle bus pattern, dummy reads
  included (they reach the I/O ports, so a dummy read of a timer output clears it). SLEEP / STOP halt it for good. An
  instruction can be stopped after any of its cycles and gone on with later (`StepWithin`, see "Sound" above; a save state
  keeps it). Validated against the SingleStepTests SPC700 suite (all pass, also stopped after every cycle) and gilyon's
  `spctest`.
- **Sound module** (`SnesApu.cs`): 64 KiB RAM, the boot program at $FFC0-$FFFF while CONTROL bit 7 is set, three timers
  ($FA-$FF), CONTROL ($F1: timer enables, port clears, boot ROM), DSP address / data ($F2 / $F3), the four ports in each
  direction. TEST ($F0) is ignored (speed and RAM settings left normal). Writes to $F0-$FF also land in RAM.
- **S-DSP** (`SnesDsp.cs`, `GaussTable.cs`): emulated **per sample**, not per DSP cycle. Eight voices with BRR decoding,
  pitch and pitch modulation, 4-point Gaussian interpolation using the 512 table values printed in fullsnes, ADSR and GAIN
  envelopes with the rate table, the noise generator, echo with the 8-tap FIR, echo feedback and write-enable, main and
  echo volumes, FLG reset / mute / echo disable, ENDX. KON / KOFF are acted on every second sample (fullsnes "KON/KOFF
  Notes"). The dry mix may read between samples another way, an output-only choice (see "Improvements" below).
- **Resampling** (`SnesApu.Output`): each 32 kHz DSP sample produces as many host samples as fall before it, linearly
  interpolated between the previous and current DSP sample, into a 16384-frame ring. `snestest` checks that one second
  gives 44100 / 48000 samples at those rates. The MSU-1 track (when the game has one) is mixed into the same output
  (`SnesMsu1.Mix`, see the MSU-1 section).

## Cartridges and enhancement chips

**Header detection** (`SnesCartridge.Parse`): the copier header is dropped when the file size is 512 bytes over a multiple
of 1 KiB. The internal header is chosen by scoring the LoROM ($7FC0), HiROM ($FFC0) and ExHiROM ($40FFC0) locations
(checksum / complement, map mode, size bytes, a plausible reset vector and first opcode, printable title; the scoring is
original). The country byte picks PAL (codes $02-$0C and $11) unless the host overrides the region.

**SpecialLoROM** (`SnesCartridge.SpecialLoRom`): a 3 MiB LoROM whose game code starts with "Z" and whose extended
header byte $FFDA is 33h has a Data Pack slot (fullsnes "LoROM/SpecialLoROM Mapping Notes"): the 1st MiB in banks 00-1F,
the 2nd in 20-3F and A0-BF, the 3rd in 80-9F, save RAM in 70-71. The slot itself (C0-DF) is left empty. Derby Stallion 96
and Sound Novel Tsukuru need it; read as a plain LoROM they ran into zeros at their first long jump. `snestest --part
boards` reads every part of the map.

**Save RAM:** size from header byte $18 (1 << n KiB, up to 256 KiB), battery from the chipset byte; filled with $FF at
load; exposed as `.srm` through `BatteryRam` / `GetBatteryRam` / `LoadBatteryRam`.

| Chip | Games | Status | How |
|---|---|---|---|
| DSP-1 | Super Mario Kart, Pilotwings and 14 more | Runs | High-level: commands computed from the SNES Development Manual's equations (`SnesDsp1.cs`). Mapping per board (LoROM 30-3F or 60-6F, HiROM 00-1F / 00-0F + 20-2F) |
| DSP-2 | Dungeon Master | Runs | High-level from public command descriptions (`SnesDsp2.cs`); told from DSP-1 by title; DR 20-3F:8000-BFFF, SR C000-FFFF |
| Cx4 | Mega Man X2, X3 | Runs | Low-level: interprets the HG51B169 instruction set; the games' own programs run; data ROM rebuilt from formulas (`SnesCx4.cs`) |
| ST010 | F1 ROC II | Runs, partial | High-level (`SnesSt010.cs`); command 05 (computer cars) does nothing; its 4 KiB battery RAM is the save RAM |
| DSP-3 | SD Gundam GX | Refused | Message names the DSP-3 (detected by title) |
| DSP-4 | Top Gear 3000 | Refused | Message names the DSP-4 (detected by title) |
| ST011 | Hayazashi Nidan Morita Shougi | Refused | Detected by "MORITA" in the title |
| ST018 | Hayazashi Nidan Morita Shougi 2 | Refused | Sub-type $02 |
| Super FX (GSU-1, GSU-2) | Star Fox, Star Fox 2, Yoshi's Island, Stunt Race FX, Doom, Vortex, Dirt Trax FX, Dirt Racer, Winter Gold | Runs | Low-level: the GSU's instruction set runs the game's own program (`SnesSuperFx*.cs`); pixel caches, RON / RAN bus ownership with the dummy vector bytes, STOP's IRQ, battery RAM; caught up to the master clock after every CPU step (`Snes.SuperFx.cs`). Chipset 13h-15h / 1Ah; a ROM over 1 MB is a GSU-2 |
| SA-1 | Super Mario RPG, Kirby Super Star, Kirby's Dream Land 3 and 31 more | Runs | Low-level: a second 65C816 (the same `Cpu65816`) at 10.74 MHz on the chip's own map, with Super MMC banks, BW-RAM and its bitmap views, I-RAM, interrupts and messages both ways, the H/V timer, normal DMA, character conversion types 1 and 2, the arithmetic unit and the bit reader (`SnesSa1*.cs`). Map mode $x3 with chipset $3x |
| S-DD1 | | Refused | |
| SPC7110 | | Refused | |
| OBC1 | | Refused | |
| S-RTC | | Refused | |
| Super Game Boy | | Refused | Chipset $E3 |
| Satellaview | | Refused | Other chipset $Ex |
| Sufami Turbo | | Refused | Title "ADD-ON BASE CASSETE" (commit `afdf33e`) |

A refused game throws `SnesUnsupportedChipException` from `Snes.Load` with a message such as `"<title>" needs the S-DD1
decompression chip, which this Super NES core does not emulate yet` (`SnesCartridge.ChipName`); the apps show it instead
of a black screen. Sufami Turbo and Satellaview support is being developed on another branch and is **not** part of this
core yet; on this branch both are only detected and refused.

Chips are reached through the cartridge map's chip pages (`SnesCartridge.PageChip`, `ChipRegisterAt`) and implement the
small `SnesCoprocessor` base (`Read`, `Write`, `Reset`).

**SA-1 timing (coarse):** the SA-1 keeps its own master-clock count. The console runs it up to its own time after every CPU
instruction and before every console access to the SA-1's ports, I-RAM or BW-RAM (`SnesSa1.RunTo`), so the two CPUs are at
most one SA-1 instruction apart. An SA-1 bus cycle is 2 master clocks (I-RAM, ports, internal cycles, ROM), 4 for BW-RAM,
and 4 for ROM while the console's CPU also runs from ROM (manual page 1-2-3). The console's CPU stays at 2.68 MHz on SA-1
boards (MEMSEL ignored; manual 3.3.6.1). A normal DMA copies at once and flags its end after the documented transfer time. Not modelled: the
manual's finer waits, the holds when both CPUs access BW-RAM or I-RAM together, the arithmetic unit's execution time.

## MSU-1 add-on

The MSU-1 is the cartridge add-on that plays CD-quality music and sound from files beside the game. It is a chip of its
own, not a cartridge board: `SnesMsu1` (`SnesMsu1.cs`, `SnesMsu1.Track.cs`) answers the registers at $2000-$2007 in banks
00-3F and 80-BF (the bus, `Snes.cs`), and `Snes.Msu1.cs` attaches it to the game. The clean-room record is in
[SNESCORE.md](../../cleanroom/SNESCORE.md), "MSU-1".

- **Files.** The game's data file `<game>.msu` and its tracks `<game>-<n>.pcm` are read from the game's folder, or from
  the zip the game is in (the same folder of the zip). `SnesMsuMedia` (`SnesMsuMedia.cs`) is the host's opener; the
  desktop, Android and libretro hosts give it the files beside the game. Without a `.msu` the chip is not there and the
  game sees open bus at $2000 (as on a plain cartridge). A deflated file over 8 MiB is refused (see Tracks).
- **Registers.** $2000 status (data busy, audio busy, repeat, playing, error, revision 1), $2001 data port (the byte at the
  data pointer, which moves on), $2002-$2007 the ID "S-MSU1". Writes: $2000-$2003 the data seek address (the seek starts with
  the $2003 write), $2004-$2005 the track (selected by the $2005 write), $2006 volume, $2007 control (bit 0 play, bit 1 repeat;
  writes are ignored while the audio-busy bit is set). A data read while the data-busy bit is set has no effect and returns 0
  (unverified); the address wraps at 32 bits (unverified). A track select stops the playing track.
- **Timing.** The chip advances once per 32 kHz sound sample, from the sound module. A data seek keeps the data-busy bit for
  3 ms and a track select keeps the audio-busy bit for 10 ms while the track opens; both are estimates (unverified). A
  track is opened when its busy time ends; a missing or unreadable track sets the error bit and plays silence.
- **Tracks.** Opened only when selected and read in 16 KB windows as the sound needs them, never all at once. A track
  loops at its loop point, or stops at its end when it does not repeat; a loop point at or past the end loops from the start.
  A deflated file over 8 MiB uncompressed is refused at load (the host shows the reason, and the track reads as missing). A deflated
  file under that is inflated once when it opens, into memory, so a loop back or a rewind is a seek in that copy; the zip should still
  store the tracks uncompressed, which are read in place with no cap. The playback position is kept on an unwrapped time
  line, so a host sample just before a loop is read from the end of the track.
- **Mixing.** Each host sample of `SnesApu.Output` adds the track at the host sample's moment (linear interpolation of the
  44.1 kHz frames), scaled by the volume register: linear, 255 full and 127 half, as the page says. A change of volume is
  reached over 5 ms so it does not click (unverified). A sum above 0.9 of full scale bends smoothly towards 1 instead of
  clipping (unverified). It goes into the same ring as the S-DSP sound, so there is no new audio thread.
- **Save states.** The chip's registers and playback position are a section after the console's own snapshot, written only for
  a game with the chip, so the console's layout is unchanged and states of games without the chip load as before. A loaded
  state reopens the track it had at the saved sample, so rewind, run-ahead and states work with the track playing. A state with
  the section, loaded into a game whose files are not beside it, is refused with the reason (the console is left as it was); a
  state without the section, loaded into a game with the chip, leaves the chip at its power-on state.
- **Netplay.** Netplay can't check that both players have the same files, so a host whose game has them is refused
  ("... can't be hosted", naming the files). A joiner plays the host's game without its own files, so its chip is absent and
  its state follows the host's. (The libretro front end's own netplay can't refuse a game with the files; that is not checked
  here.)
- **Not done.** The later revisions' resume bit is ignored. A deflated file over the cap is refused at load: the host shows the
  reason as a notice (libretro logs it), and the track reads as missing. The playback does not allocate per sample; a loop or a
  rewind allocates a few hundred bytes (the state walk's own packing), not zero. The Android picker can't list the folder, so the
  files are not found there.

## Firmware

| Firmware | Built-in replacement | Original |
|---|---|---|
| SPC700 IPL boot ROM (64 bytes) | `SnesApu.BootRom`, an original 64-byte program implementing the documented upload protocol ($BBAA signature, $CC kick, block transfers, jump with A = X = Y = 0, SP = $EF) | Not used, not loadable |
| DSP-1 / DSP-2 / ST010 programs | Command-level replacements | Not used, not loadable |
| Cx4 data ROM (3 KiB) | Rebuilt from fullsnes formulas; all 1024 entries equal a dump in an aggregate comparison (`NesTest sneschips cx4rom`) | Not used |

Limits: code may enter the replacement at $FFC0 (the whole program) or $FFC9 (the $BBAA signature, then the uploader),
where fullsnes' listing puts that step; Young Merlin, Champions World Class Soccer, Bebe's Kids and Street Sports - Street
Hockey '95 need it. A NOP after the signature code keeps the rest of the program at the addresses earlier builds had, so
their save states made while the SPC700 waits in it still run. Other entry addresses
are not supported.
The DSP-1 data ROM dump command (1Fh) answers zeros; its memory test (0Fh) reports success. Since there is no firmware
choice, nothing firmware-related travels with save states.

## Save states

- `SaveStateRaw` / `LoadStateRaw` use the shared `StateSnapshot` walker over all fields of `Snes`, the CPU, PPU, APU, DSP
  and the coprocessor; fields marked `[NonState]` (frame buffer, host settings, logs) and the ROM are excluded.
- `SaveState` writes a 16-byte header (magic `SNSS`, version 2, ROM CRC32, layout signature) followed by the
  Brotli-compressed body (`Snes.Core.cs`): NesCore's named format (`StateFormat.cs`, as the NES core uses), a table of each
  saved type's fields and then the values, so a state is applied by field name. A field the state lacks gets its power-on
  value; a field this build lacks is skipped, so a state of a later build loads with its new fields ignored. A later format
  version is refused ("made by a newer version of the emulator").
- Version 1 states (the raw body with a hash of its layout, every build before this one) load through the layouts of the
  builds that wrote them, recovered from the git history (59 commits since Super NES states began, 11 distinct layouts:
  `src/SnesCore/Resources/state-layouts.txt.gz`, remade by `scripts/snes-state-layouts.sh`; the commits each covers are in
  `state-layouts.md`). statecompat loads a state made by each of the 11 builds. A version 1 state of a build not among them
  (a local build of a branch) is refused. The fields they lack (the sound-port queue, the NMI that waits for the next instruction) load at their
  power-on values. Such a state holds every value it had, but runs on as this build runs, which differs where the timing
  changed.
- `LoadState` refuses another game (by the header's CRC, and by the body's, which must agree), a damaged or over 8 MiB body, and values out of range (`StateIsConsistent`: H, V, event
  stage, WRAM pointer, OAM address, DSP divider, the sound-port queue's count and ports); a refused state restores the
  console from an undo snapshot. The raw snapshots of rewind, run-ahead and rollback are unchanged (the raw walker, this
  build's layout only).
- The Cx4 data ROM is rebuilt, not saved; the chip's RAM, ports and registers are saved.
- The SA-1's CPU, I-RAM, ports, timer, DMA and character conversion state are saved; BW-RAM is the save RAM, also saved.
- The Super FX's registers, flags, ROM buffer, code cache with its line bits, pixel caches and clock are saved; its RAM is
  the cartridge RAM, saved with it.
- `StateHash` (FNV-1a over both CPUs, clocks, all RAMs and key PPU registers) is used for desync checks.
- The picture is not saved: each line is drawn from the saved registers and memory, never from what an earlier line left in
  the renderer's buffers, and a frame smaller than the last clears the frame buffer past its end, so a console loaded from a
  state shows the same frames as the one that saved it (from the first whole frame after the load). Yoshi's Island's state
  check failed on both until they were fixed (docs/cleanroom/SNESCHIPS.md, Super FX).
- The audio resampler position is saved; the old `_accN` field is kept always zero so the layout does not change.
- The MSU-1 chip's registers and playback position are a section after the console's own body: in version 2 the magic `MSS2`
  and the chip's named body; in version 1 the magic `MSS1`, the chip's layout signature, the length, then the chip's fields. It is written only for a game with the chip, and read only when it is present, so a
  state without it loads as before, and a state of a game with the files loads only with them. The chip is not part of the console's
  layout signature. The files are not saved. A section is checked before the chip changes; a wrong magic, signature, length or a walk that
  does not use exactly its length is refused with the console unchanged.

## Viewers and debugger

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `Snes.Inspect.cs`, `SnesPpu.Inspect.cs` and `SnesDsp.Inspect.cs`: they read
the console without side effects (no register reads, no open bus or latch changes), and a debug mute changes only what is mixed,
never the chip's state. The processor debugger ([Debugger](../tools/debugger.md#the-processor-debugger-systems-other-than-the-nes))
sees the main 65816, the SPC700 and, on SA-1 cartridges, the SA-1 through `Snes.Debug.cs`, `Cpu65816.Debug.cs`, `Spc700.Debug.cs` and `SnesApu.Debug.cs`: each processor calls its hook (`CpuDebugHook`) before an instruction and, while a read or write
breakpoint is set, on each data access (the SPC700 also its instruction fetches); with no debugger open the hook is null and costs one test an instruction. None of this is in
the save state. `NesTest inspecttest`, `cpudebugtest` and `disasmtest` check it.

## Testing

| Command | What it checks | Result stated in the repo |
|---|---|---|
| `NesTest snestest --part cpu` | SingleStepTests 65816, every bus cycle | 5,080,136 / 5,080,400; the rest are the documented (dp,X) wrap (commit `8c6462a`) |
| `NesTest snestest --part spc` | SingleStepTests SPC700 (SLEEP / STOP skipped); each case also stopped after every one of its cycles (`Spc700.StepWithin`) and gone on with, at once or a cycle at a time, with the same cycles, registers and memory | 254000 / 254000 (branch `snes-spc-substep`; with the registers not put back at a stop 0 pass, with the kept reads not used 3289) |
| `NesTest snestest --part roms` | gilyon cputest-basic / cputest-full / spctest; krom CPU tests; krom picture ROMs shown after 2 s | gilyon all "Success", krom CPU 30/30 (commit `d6013bf`) |
| `NesTest snestest --part state` | Sample counts at 44100 / 48000 Hz, determinism of two consoles, raw and file save-state round trips, damaged state refused | (no stored figure) |
| `NesTest snestest --part joypad` (`SnesTest.Joypad.cs`) | The auto-joypad read's edges, latched with $2137 by a synthetic program over 64 frames: the first read at H=74.5 of line 225, every start between H=32.5 and H=95.5, the start moving frame to frame (the 256-clock grid), 4224 clocks long, ending in line 228 and the start offsets over 2000 NTSC and 2000 PAL frames (all 2 mod 4 clocks into line 225, in H=32.5-95.5: 64 places NTSC, 8 PAL) | 7 / 7 (branch `snes-aero-hang`) |
| `NesTest snestest --part nmi` (`SnesTest.Nmi.cs`) | An NMI enabled with STA $4200 while the vblank flag is set is taken after the next instruction (the handler sees one of two INC $10); an NMI raised while another waits for the next instruction is taken once; an NMI raised during a 64 KiB DMA across the vblank is taken after the instruction that follows the DMA | 3 / 3 (branch `snes-fixes`) |
| `NesTest snestest --part boards` (`SnesTest.Boards.cs`) | A synthetic 3 MiB SpecialLoROM image (each 32 KiB bank marked with its number): the board is detected, banks 00, 1F, 20, 3F, A0, 80 and 9F read the right parts of the image, the RAM at 70 and 71 is two separate banks, and the same image without the "Z" game code stays a plain LoROM; the SPC700 sent to $FFC9 with junk registers writes $AA/$BB and waits for the kick | 11 / 11 (branch `snes-fixes`) |
| `NesTest snestest --part irq` (`SnesTest.Irq.cs`) | A program polling TIMEUP on line VTIME: turning the V-only IRQ off and on again after H=2.5 raises it, and so does setting VTIME to the current line; writing $4200 again with the condition true, or turning the IRQ on on another line, raises nothing; an IRQ held waiting with I set is taken after the instruction that follows CLI | 5 / 5 (branch `snes-fixes`) |
| `NesTest snestest --part ports` (`SnesTest.Ports.cs`) | When the CPU sees the SPC700's port writes: a CPU loop reading $2140 against an SPC700 loop writing $F4 with MOV dp,dp; about 8000 of 25700 reads fall inside the writing instruction and must see the value from before its write; the other way, a CPU loop writing $2140 every 15 or so SPC700 cycles against an SPC700 loop reading $F4, about 1340 of 9390 reads fall inside the instruction crossing a write and must see the last write before their cycle, and none may be run before the write it follows was made; after each frame the queue holds only writes still to come; the same with a CPU read of port 0 before each write, where none of the reads may be run ahead either (329 of 9390 were before the SPC700 stopped at the CPU's moment); at each CPU read the SPC700 must stand exactly at the CPU's moment (19811 reads did not, before); a state saved with an SPC700 instruction stopped partway must run the same in a second console (not with the stopped instruction left out of the state); a DMA of 256 bytes to $2140 again and again against an SPC700 adding up its reads (every read sees the last write due, at most 33 writes wait, below the queue's 64; with a 16-entry queue it overflows and 3439 reads are wrong); a port clear by the SPC700 ($F1 bit 4) with a CPU write due before its cycle, in it and after it (cleared, kept, kept) | 19 / 19 (branch `snes-spc-substep`) |
| `NesTest snestest --roms <Super NES folder>` (opt-in) | Aero the Acro-Bat 1 and 2 go on past frame 1500 (at least 4 other pictures by frame 3000, Start and A pressed from frame 1800); Parlor! Mini 6, Sankyo Fever! Fever!, Dream Basketball - Dunk & Hoop, Mega Man Soccer and The Lost Vikings 1 and 2 still run after frame 2200 with the baseline's input script (at least 4 pictures); RoboCop versus The Terminator shows a picture in every frame from 2200 to 3000 with that script; Young Merlin, Champions - World Class Soccer, Derby Stallion 96, Sound Novel Tsukuru, Popful Mail, Zool and Marko's Magic Football show at least 4 different pictures of 4 or more colours from frame 900 to 2400 with the sweep's input and the CPU not stopped; a missing game fails; only picture hashes and colour counts are compared | 16 / 16 (branch `snes-fixes`; the seven sweep games all fail on main 091ce4f; branch `snes-robocop-blink`: RoboCop was black in every second frame without the V-IRQ raised by a $4200 write; before it, branch `snes-aero-hang`: Aero the Acro-Bat failed before the auto-joypad fix, the two pachinko games without the SPC700-to-CPU port fix, Dream Basketball without the CPU-to-SPC700 one, Mega Man Soccer with the NMI taken straight after enabling it, the Lost Vikings games with a write counted inside the read's cycle or the SPC700 run ahead at the end of a line) |
| `NesTest statecompat` (`StateCompatTest.Snes.cs`) | Super NES states across builds: the version 1 fixture caff61c loads with the values that build had; the states of main e96937b of nine synthetic chip games (SA-1, Super FX, DSP-1, DSP-2, Cx4, ST010, Sufami Turbo, Satellaview, MSU-1) load with every value, and states of this build of each run on identically; a state saved with a CPU port write queued and one saved with an NMI waiting for the next instruction run on identically (the SPC700 adds up its port reads, so a lost write shows); a state with a field this build lacks loads, the field it lacks at power on; a changed class and a later version are refused with the game unchanged; a version 1 state sets the port queue and the waiting NMI to their power-on values; the MSU-1 game's version 1 state with its raw chip section damaged (magic, signature, length, a byte cut off, bytes after it) is refused with the game unchanged; this build's version 2 fixture 4ca41bb runs on to its stored hash; a state made by each of the 11 builds whose layouts the core reads version 1 with (`fixtures/States/snes/v1`) loads with that build's hash | 98 / 98 for all cores (branch `snes-aero-hang`) |
| `NesTest statewalk snes` | Hostile states: lengths, an emptied PPU, 40 mutants of the named body, a port queue count of 65 or -1 or a write to port 4, and a body with another game's CRC under this game's header, each refused with the console unchanged | all pass (branch `snes-aero-hang`) |
| `NesTest msutest` (`SnesMsuTest*.cs`) | MSU-1 on synthetic files, written by the test: ID, data port (busy reads, the 32-bit wrap), track select (busy bits, stop), control writes while busy, loop, stop and repeat change, loop past the end, missing track, linear and ramped volume, the level and loop click after resampling, the soft limit, zip entries (stored and deflated, read in any order), the 8 MiB deflate cap and its notice at the host, a damaged deflated track through `RunFrame`, an opener that refuses access (no throw out of the frame), a 6 MB noise-like deflated track to its end and its repeat and rewind steps, the bus at $2000, save states (into a new console, into a game without the files, the state hash; the named chip part's magic, a cut chip body, bytes after it and a console length running into it refused with the console unchanged), a reset returns the chip to its power-on state, the library, the netplay refusal, the joiner, the movie render against live play, the movie flag, closing the game, the libretro unload closing the files | 91 of 91 checks pass (this build; the raw section's checks moved to statecompat); `NesTest statewalk snes` passes (a raw load allocates 376 B, as on main) |
| `NesTest coretest` (`CoreTest.Snes.cs`) | Rewind, run-ahead with exact audio, rollback netplay, a power cycle leaving nothing of the run before it, movies with a power cycle, RAM search, achievements map; on krom's Twinkle, or gilyon's spctest without it | All pass on both ROMs (branch `worktree-agent-a5b503c938863f013`) |
| `NesTest gsutest` | Super FX: instructions, caches, PLOT / RPIX and the bitplane bytes, the header, bus ownership, STOP's IRQ through the console, CLSR, a save state mid-program (synthetic programs only) | 184 / 184 |
| `NesTest snestest --part state` (`SnesTest.Layers.cs`) | The picture after a save state on a synthetic cartridge: a layer its mode lacks is transparent on the main and sub screens (BG4 in modes 1 and 7, BG2 in mode 7 without EXTBG), a state loaded in mode 1 gives the same picture, a 256-dot frame after a 512-dot one leaves nothing past its end | 10 / 10 |
| `NesTest sneschips trace <game> 600 --count 0 --statecheck` | A state loaded into a second console runs 300 frames to the same state hash and frame buffer: the 9 Super FX games and the FX2 Tour demo (Yoshi's Island also from frames 300 and 1200) | 10 / 10 PASS |
| `NesTest sneschips` | Chip command checks (DSP-1 protocol and commands, DSP-2, ST010, Cx4 programs and data ROM) | 50 DSP-1 checks at the time of `c31ea93`; later commits add DSP-2, Cx4, ST010 checks |
| `NesTest sneschips sweep` | Boots every chip game of a set for 60 s (`--chip`, `--pngs N`) | 16 DSP-1 games load and run (SNESCHIPS.md); 34 SA-1 games run, pictures checked by eye |
| `NesTest sa1test` | The SA-1 on synthetic cartridges built by the test: map, protection, vectors, CPU speeds, interrupts, timer, math, bit reader, DMA, character conversion, save states | 105 checks pass |
| `NesTest sneschips trace --script` | Logs chip commands and mode 7 registers with scripted input | Used for Mario Kart, Pilotwings, Mega Man X3, F1 ROC II (SNESCHIPS.md) |
| `NesTest snesrun <rom>` / `snessweep` | Boot one game headless / sort a library into boots, frozen (the picture changed at most once in 30 s), black screen, crash, unsupported (snessweep `--shots <dir>` saves the last picture of each game that does not boot). snesrun's diagnostics: `--trace N`, `--stop-at PC [--stop-from F]` (prints the line and clock reached), `--count-pc`, `--ports N [--ports-from F]`, `--spctrace N` (the SPC700's last N instructions and its last writes to $F0-$FF), `--watch-bw`, `--watch-bus ADDRESS` (the instruction that changed a byte of work RAM), `--audio` (keeps the sound; a hash of the samples so far and the level with each frame line), `--substep` (the SPC700 port reads that see a CPU write made while their instruction was stopped partway: the reads a whole-instruction catch-up made too early) | (no stored figure) |

Test ROMs are fetched by `scripts/fetch-snes-testroms.sh` into `testroms/snes`. The Satellaview and Sufami Turbo sets have baseline files
(`bs-set.json`, `st-set.json`); none covers the Super NES library.

## Accuracy notes and known gaps

- Scanline renderer: mid-line register changes are not shown (`SnesPpu.Render.cs` class summary).
- BG and OBJ interlace (SETINI bits 0 and 1 in modes 5 / 6) are not drawn per field; an interlaced frame is twice as tall
  but both fields render the same line content (from `SnesPpu.Render.cs`, which never reads the field).
- OAM and CGRAM writes are accepted at any time; only VRAM writes are limited to vblank / forced blank (`SnesPpu.Write`).
- The multiplier and divider give results immediately rather than after their 8 / 16 CPU cycles (`Snes.WriteIo`).
- General-purpose DMA starts after the instruction that wrote $420B finishes, not on the write cycle (`Snes.RunFrame`).
- An NMI raised during a general-purpose DMA is taken after the instruction that follows the $420B write (fullsnes:
  "somewhere after the DMA"; the exact place inferred from Popful Mail, `Snes.RunGpDma`).
- The S-DSP is emulated per 32 kHz sample, not per DSP cycle (`SnesDsp.cs` summary).
- The APU TEST register ($F0) is ignored (`SnesApu.Write`).
- The IPL replacement supports entry at $FFC0 and $FFC9 only (SNESCORE.md).
- An IRQ waiting at a CLI is taken after the next instruction, as on the 6502 family; that the 65C816 does so is
  inferred from Marko's Magic Football (unverified, SNESCORE.md and the [errata](../errata.md)).
- DSP-1: rounding may differ in the last bit or two; the projection commands are derived from the manual's figures;
  Pilotwings' plane banks and circles without input (attitude matrix order unsettled, open); Ace o Nerae! was on a black
  screen at the 60 s mark when SNESCHIPS.md was written; the 2026-12-22 sweep (30 s) has it ok (unverified at 60 s).
- DSP-2 command 0D (row scaling) has no public description and is done as nearest-pixel scaling (SNESCHIPS.md).
- ST010 command 05 does nothing, so computer cars do not race in F1 ROC II (SNESCHIPS.md, `SnesSt010.cs`).
- Cx4: the chip's timing is not modelled; Mega Man X3's boss fights were not reached by the test script (SNESCHIPS.md).
- SA-1: the timing is coarse (above); behaviours the documents leave open are recorded in SNESCHIPS.md, one of them settled by
  a game (BW-RAM write protection) and one left open (the bit reader's start address; [errata](../errata.md)).
- Super FX: the RAM write buffer is not modelled (a store costs its table figure), the secondary pixel cache is modelled by
  its write's end time only, and the plane byte clock is inferred (SNESCHIPS.md). Winter Gold's events were not reached by the
  test input.
- Unsupported chips listed above (S-DD1, SPC7110, OBC1, S-RTC, DSP-3/4, ST011/018, Super Game Boy,
  Satellaview, Sufami Turbo).
- Only two standard pads: no multitap, mouse or Super Scope (`Snes.Core.cs`).

## Improvements on the original hardware

- **HD packs** ([HD packs](../tools/hd-packs.md)): while a pack or Record HD pack is attached, each layer notes the tile
  source of the pixels it draws and the mix records the layer that won each main-screen pixel (`SnesPpu.Hd.cs`; the
  compositor and recorder are `NesCore/HdPacks/HdTileRenderer.cs`, `HdPackRecorder.cs`). Pixels changed by colour math or
  forced black, hi-res and interlaced frames keep the console's picture. With nothing attached the renderer tests one field
  per line and per drawn pixel and the picture is the same (`NesTest hdtiletest`).
- **Cheat codes** ([Cheat codes](../tools/cheat-codes.md#super-nes)): Pro Action Replay RAM codes are written before each
  frame; Game Genie, PAR ROM and raw ROM codes replace what the CPU and DMA read on the A bus (`Snes.Cheats.cs`, `Snes.cs`,
  `Snes.Dma.cs`).
- **Optional enhancements** ([manual](../manual/enhancements.md)), off by default: "Remove sprite limit" draws sprites past
  32 in range and 34 tiles while the range-over and time-over flags follow the chip (`SnesPpu.RenderObj`); "Overclock CPU"
  gives the 65816 held extra time after the last visible line's HDMA (`Snes.Enhance.cs`); "High-resolution Mode 7" and
  "Smooth Mode 7 perspective" (below).
- **High-resolution Mode 7** (`SnesPpu.HiRes.cs`, off by default; 2x, 3x, 4x): an extra picture (`IHiResPictureCore`) next to
  the console's, which stays as it was, so the state, movies and netplay are unchanged. On a Mode 7 line BG1 is sampled for
  every output sub-pixel (x + i/S, y + j/S): the line's start X0, Y0 (with the hardware's truncation of each product to a
  multiple of 64) plus A, C per pixel across and B, D per line down, in units of 1/(256 S²) texel, so sub-pixel (0, 0) is the
  console's own pixel exactly. Each sub-pixel is then mixed again from what the line's mix used: the best of the other layers
  on the main and sub screens per pixel (Pick without BG1), the window and colour-math flags, the fixed colour and the
  brightness; a sub-pixel with BG1's colour equal to the console pixel's reuses it. BG2 of EXTBG, sprites, windows and colour
  math are the console's pixel repeated. "Smooth Mode 7 perspective" defers each Mode 7 line until the next is drawn and
  blends its start and step into the next line's for the sub-lines (not where the next line's start is more than a few line
  widths from the expected place, or its step more than twice or half as long: a split screen). Lines not in Mode 7, a mosaic
  BG1, forced blank and lines without BG1 are pixel-repeated; a frame with a hi-res or interlaced line, an HD pack or a frame
  begun mid-way (a state load) has no picture, and the apps show the console's. The apps show it through the HD picture path
  (`EmulatorHost.HiRes.cs` on the desktop and Android, `RetroCore.Shown` in libretro). Speed over 600 frames (`NesTest
  hiresshot --bench 600`, one desktop machine): about 3 ms a frame with it off and 9 ms at 4x with smooth perspective in
  F-Zero, Super Mario Kart and Pilotwings.
- **Sound interpolation** ([manual](../manual/sound.md#super-nes-and-playstation-sound-interpolation)), Gaussian (the
  console) by default; Cubic (Catmull-Rom), Sinc (8 taps, a Lanczos window, a = 4) or None / linear for what is heard
  (`SnesDsp.Interp.cs`, the tables in `NesCore/Audio/SampleInterpolator.cs`: 256 phases, weights adding up to exactly 1).
  Only the dry mix changes: OUTX, ENVX, the pitch modulation (the previous voice's output) and the echo input stay the
  Gaussian result, because the echo buffer is in audio RAM where the SPC700 can read it, so the emulated state is the same
  under every choice and the echo is heard as the console made it. The sinc reads two samples ahead and five back: the next
  block is decoded ahead from audio RAM without touching the voice, and the previous block's samples are kept aside (not
  state; after a state load that does not match the three samples the state keeps, the oldest kept sample stands in for
  them). Noise voices and the pitch modulation are unchanged. The SPC player follows the same setting. `snestest --part
  interp` checks Gaussian bit for bit against hashes recorded before the choice existed, the same registers and audio RAM
  under every choice, samples worked by hand (including across both ends of a block) and that sinc keeps a 9 kHz tone
  8.8 dB louder than Gaussian (cubic 6.9 dB); `NesTest sndinterp` measures a game: on ActRaiser sinc raises 4-8 kHz by 2.7 dB and 8-16 kHz by 2.2-2.6
  dB, below 2 kHz within 0.2 dB; the chip alone takes about 100 ns more per sample with six voices playing (0.3% of a
  core; cubic and linear 40-70 ns), and the game's speed did not change measurably.
- **No firmware files at all:** the IPL boot ROM and the DSP-1, DSP-2 and ST010 programs are replaced, and the Cx4 data
  ROM is rebuilt (`SnesApu.BootRom`, `SnesDsp1`, `SnesDsp2`, `SnesSt010`, `SnesCx4.DataRom`).
- **Region override:** `Snes.RegionOverride` runs a game as NTSC or PAL regardless of its country code (Auto / NTSC / PAL in
  the apps).
- **Deterministic chip maths:** DSP-1 sine and cosine come from a table built with + - * / only, so results are identical
  on every machine for netplay and replays (`SnesDsp1.cs`, SNESCHIPS.md).
- **Mixed-resolution frames:** a frame where only some lines are hi-res is output at 512 wide with normal lines doubled,
  so nothing is lost (`Snes.ComposeFrame`).
- **Front-end features through `IConsoleCore`:** rewind, run-ahead (speculative frames discard audio), rollback netplay,
  movies, RAM search over work RAM and SRAM, a RetroAchievements memory map, and lag-frame detection (`Snes.Core.cs`,
  `Snes.LagFrame`).
- **Safe save states:** a state from another game, a later format version or a build whose layout is not known, or a
  damaged one, is refused and the console is left unchanged; states of earlier builds load (version 1, through the recovered
  layouts) and so do those of later builds (named fields).
- **Layer switches.** `SnesPpu.View.cs`: BG1-BG4, OBJ and its four priority groups, colour math and windows, per line before the compose loop (on local copies of the window and colour math registers); a BG or OBJ in front, the BG tile priority and the mode 1 BG3 priority bit ignored. Hi-res and pseudo-hi-res combinations are unverified.
