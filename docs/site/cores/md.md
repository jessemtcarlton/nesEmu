# Mega Drive / Genesis, 32X and Sega CD core

The Mega Drive core runs the Sega Mega Drive (Japan, NTSC), the Genesis (Americas, NTSC), the PAL Mega Drive, and the 32X
add-on when a 32X cartridge is loaded. The main class is `MdCore.Md` (`src/MdCore/Md.cs`, its `IConsoleCore` side in
`src/MdCore/Md.Core.cs`). It uses three CPU projects: the Motorola 68000 in `src/M68kCore`, the Zilog Z80 in `src/Z80Core`
(shared with the Sega 8-bit core and described on that core's page), and, for the 32X, two Hitachi SH-2s from `src/Sh2Core`.
The SN76489 sound chip is the Master System core's `SmsCore.SmsPsg` (`src/SmsCore/SmsPsg.cs`). The 32X is not a separate
core. It is an object (`MdCore.Mars`, `src/MdCore/Mars*.cs`) that the Mega Drive attaches when the cartridge is a 32X game
(`Md.SetupMars` in `src/MdCore/Md.Mars.cs`). The core then reports `ConsoleSystem.Sega32X` instead of
`ConsoleSystem.MegaDrive`.

All of it was written clean-room. The specifications are [MDCORE.md](../../cleanroom/MDCORE.md) (68000, VDP, YM2612, I/O,
cartridges) and [32X.md](../../cleanroom/32X.md) (SH-2, 32X, boot ROMs). Game compatibility is on the
[compatibility page](../compat/md.md). The Sega CD / Mega-CD is an add-on object too (`MdCore.MegaCd`, `src/MdCore/MegaCd*.cs`),
attached when a disc is loaded (`Md.LoadDiscs` in `src/MdCore/Md.Mcd.cs`); the core then reports `ConsoleSystem.SegaCd`. It is
described in "The Sega CD" below and in [SEGACD.md](../../cleanroom/SEGACD.md). Without a disc, the 68000 range it uses
(000000h-7FFFFFh outside the cartridge) is the cartridge's, as before.

![Mega Drive core: the shared 68000 on its 24-bit bus with the VDP, SN76489, I/O chip, cartridge, work RAM, the 32X and Sega CD add-ons and the Z80 sound subsystem with the YM2612](../img/diagrams/core-md.png)

Diagram source: [`diagrams/core-md.txt`](../diagrams/core-md.txt); the code it was drawn from is listed under the picture.

![32X: two SH-2 cores (src/Sh2Core) on the SH-2 bus with the boot ROMs, system registers, 32X VDP frame buffers, SDRAM and the cartridge window; PWM sound and the Mega Drive side](../img/diagrams/core-32x.png)

Diagram source: [`diagrams/core-32x.txt`](../diagrams/core-32x.txt). The Sega CD's diagram is in [The Sega CD](#the-sega-cd).

## At a glance

| | Mega Drive / Genesis | 32X add-on |
|---|---|---|
| CPUs | 68000 at master / 7 (7.67 MHz NTSC); Z80 at master / 15 (3.58 MHz NTSC) | plus two SH-2s (master and slave) at master x 3 / 7 (23.01 MHz NTSC) |
| Master clock | 53,693,175 Hz NTSC, 53,203,424 Hz PAL (`Md.NtscMaster`, `Md.PalMaster`) | same clock; SH-2 time = (master - release time) x 3 / 7 (`Mars.ShTime`) |
| Line / frame | 3420 master clocks a line (`MdVdp.LineClocks`); 262 lines NTSC, 313 PAL | the same lines |
| Frame rate | 59.92 Hz NTSC, 49.70 Hz PAL (`Md.NtscFrameRate`, `Md.PalFrameRate`) | the same |
| Picture | 320x224 (H40) or 256x224 (H32); 240 lines in V30 (PAL only); 448 / 480 rows in double-resolution interlace | 320x224 / 240 frame buffer over the VDP picture; only when the VDP is in H40 |
| Colours | 9-bit CRAM (64 entries) with shadow / highlight | 15-bit palette (256 entries) or direct colour |
| Sound | YM2612 (6 FM channels, DAC on channel 6) + SN76489, stereo | plus PWM, 2 channels |
| Output | interleaved stereo floats at the host rate (default 48,000 Hz) | the same mix |
| Media | `.md`, `.gen`, `.bin`, `.smd` (de-interleaved), byte-swapped images, zips; ROM at most 10 MB (`MdCartridge.MaxRom`) | `.32x`, or a header with "32X" at 100h / "MARS" at 3C0h (`Mars.IsMarsRom`) |
| Save | battery RAM (odd, even or word wide), serial EEPROM (X24C01, 24C02-24C16, 24C64) | the same cartridge saves |
| Ports | port 1: pad, Mega Mouse, Team Player, EA 4-Way Play; port 2: pad, Mega Mouse, Team Player, Menacer, one or two Justifiers (`Md.Ports.cs`); the guns pull TH low on the line they see, which with HL raises the level-2 interrupt and latches the HV counter (`MdVdp`); eight pads in the frame | the same |

## Timing and scheduling

Time is counted in **master clocks**. The 68000 sets the pace: `Md.Now` is `Cpu.Cycles * 7`. All the other parts run behind
it and catch up to it when needed. The 68000 is instruction-stepped. Each bus cycle's clocks are added to `M68k.Cycles`
before the bus sees the access, so a device that is caught up during an access sees the right time (`src/M68kCore/IM68kBus.cs`).

**The frame loop** (`Md.RunFrame`) handles one line at a time. Each line has two events:

1. `RunCpu(_lineStart + MdVdp.ActiveStart)` runs the 68000 up to the line's first picture pixel. That point is 736 master
   clocks after the line starts (the line starts at H counter A5h in H40, 85h in H32).
2. `PictureStart` then draws the line (`MdVdp.RenderLine`) and, with a 32X attached, composes the 32X line over it. On the
   first blank line it does something else instead: it raises the vertical interrupt (68000 level 6), asserts the Z80's
   interrupt and finishes the picture. The Z80's interrupt stays asserted until the next `PictureStart`, about one line.
   This is the point where the frame ends: `FinishPicture` sets `_frameDone`.
3. `RunCpu(_lineStart + LineClocks)` runs the 68000 to the end of the line.
4. `EndLine` brings the 32X's H counter, the Z80 and the VDP's DMA up to the line end and starts the next line
   (`MdVdp.StartLine`: the H interrupt counter, the vertical blank flag, the interlace field). Every 16 lines it also runs
   the sound.

**The Z80** (`Md.RunZ80`) is run up to the 68000's time at each line end and at the vertical interrupt. It is also caught up
whenever the 68000 touches something the two share: a bus request or Z80 reset change at A11100h / A11200h, and PSG writes.
While the bus is requested or the Z80 is held in reset, its clock just moves forward. When the Z80 reads or writes the
68000's bus through its bank window, it pays 3 Z80 clocks. The 68000 is charged 3 clocks as well (`_cpuPenalty`), paid
before its next instruction.

**Sound** (`Md.RunAudio`, `src/MdCore/Md.Audio.cs`) is brought up to time on every YM2612 or PSG access, every 16 lines and
at frame end. It steps in master clocks: the PSG ticks every 240 master clocks (16 Z80 clocks), and the YM2612 makes one
sample every 1008 master clocks (144 68000 clocks).

**VDP time stealing:**
- A DMA from the 68000's bus (mode 1) takes the 68000 off the bus until the transfer ends. `Run68k` sees
  `Vdp.CpuBlocked`, runs the DMA to its end or to the line end, and moves the 68000's clock forward.
- VRAM fill and VRAM copy run while the 68000 keeps going (`MdVdp.RunDma`).
- DMA moves a fixed number of access slots per line, from the documented bandwidth table (`MdVdp.DmaPerLine`; read as bytes,
  **unverified**: nothing in the repository shows the table's units). 68000 to VDP: 18 per active line and 205 per blank line in
  H40, 16 and 167 in H32. Fill: 17 / 204 (H40), 15 / 166 (H32). Copy: 9 / 102 (H40), 8 / 83 (H32). VRAM is written a byte at a
  time, so a 68000 transfer takes two slots a word to VRAM, in the picture and in the blank alike (**unverified** for the blank;
  `MdVdp.DmaCost`); CRAM and VSRAM take one. Decision: whole master clocks, so an H40 line moves 9 words to VRAM and 18 to CRAM in
  the picture, and 103 VRAM words and 213 CRAM words in the blank, against the table's 102.5 and 205. The clocks: 33 a VRAM word
  (two slots; from 33.4) and 16 a CRAM word (from 16.7). Exact per-unit timing from `LineStart` is a follow-up.
- The data port has a 4-entry write FIFO (`MdVdp.FifoPush`). During the active picture, writes leave the FIFO at access
  slots: 18 a line in H40 (190 master clocks apart), 16 in H32; a VRAM word takes two of them, a CRAM or VSRAM word one. A fifth
  write stalls the 68000 until the oldest entry has gone (`Md.Stall`). A data-port read waits for the FIFO to drain first.

**The 32X** adds a second loop. With a 32X attached, `RunCpu` runs the 68000 in slices of a quarter line (`MarsSlice` = 855
master clocks). After each slice `Mars.CatchUp` runs both SH-2s up to the 68000's time. Inside the catch-up, the two SH-2s
take turns of 32 SH-2 states each (`Mars.Quantum`), so each sees the other's writes soon after they happen. The PWM timer
runs in step with them, and DREQ requests are fed to the SH-2 DMA between turns. The SH-2s are also caught up before every
68000 access to a 32X register, the frame buffer or the communication words. They are caught up at the vertical blank, at
each H blank (`Mars.HBlank`) and before each 32X line is composed as well. Each SH-2 is instruction-stepped
(`Sh2.Run(until)`; the last instruction may go past `until`). Devices add their wait states to `Sh2.Cycles`.

**Interrupts.**
- 68000: the VDP asks for level 6 (vertical) or level 4 (horizontal) (`MdVdp.IrqLevel`). `Md.UpdateIrq` copies that to
  `Cpu.IrqLevel` after every control-port write, interrupt acknowledge and line change. A control-port write that raises the
  level (an interrupt enabled while it is pending) is taken after the next instruction, not at once (`M68k.IrqRoseLate`;
  Sesame Street: Counting Cafe needs it; inferred from the game, unverified on hardware).
- H interrupt counter: it counts picture lines and is reloaded from register 10 during the vertical blank.
- VDP status F flag: set at the start of the first blank line, before the interrupt itself, which comes at that line's
  picture time (a choice recorded in MDCORE.md).
- 32X: each SH-2's IRL level comes from its pending interrupts and its mask (`Mars.UpdateIrl`): VRES 14, V 12, H 10,
  CMD 8, PWM 6.

## Memory map and buses

The 68000 bus is a plain address decoder in `Md.Read16 / Read8 / Write16 / Write8` (`src/MdCore/Md.cs`). The address is cut
to 24 bits.

| 68000 address | What | Notes |
|---|---|---|
| 000000h-3FFFFFh | Cartridge | ROM; battery RAM or EEPROM over its range (`Md.Cart.cs`); SSF2 banking in 512 KB slots for ROMs over 4 MB |
| 000000h-0000FFh (32X) | 32X vector ROM | while the adapter is on and RV = 0; only the H-interrupt vector at 70h is writable (`Md.Mars.cs`) |
| 400000h-7FFFFFh | nothing | reads 0 (Sega CD space, not implemented) |
| 840000h-85FFFFh (32X) | 32X frame buffer (the one being drawn) | 860000h-87FFFFh is its overwrite image: zero bytes are not written |
| 880000h-8FFFFFh (32X) | cartridge's first 512 KB | read like the cartridge, save RAM included |
| 900000h-9FFFFFh (32X) | 1 MB cartridge bank picked by A15104h | |
| A00000h-A0FFFFh | Z80 space | 8 KB RAM (mirrored to 3FFFh), YM2612 at 4000h-5FFFh, bank register at 6000h; anything else reads FFh |
| A10000h-A1001Fh | I/O chip | version, 3 port data and control registers, serial registers (nothing connected) (`Md.Io.cs`) |
| A11100h | Z80 bus request | only bit 8 is driven; the other bits read the 68000's prefetched word (`Cpu.IRC`), as open bus |
| A11200h | Z80 reset | also resets the YM2612 |
| A130ECh-A130EFh (32X) | "MARS" ID | |
| A130F1h, A130F3h-A130FFh | save RAM enable / write-protect; SSF2 bank registers | |
| A15100h-A153FFh (32X) | 32X system registers, VDP registers (A15180h), palette (A15200h) | `Mars.Read68k / Write68k` |
| C00000h-DFFFFFh | VDP, when `(a & E700E0h) == C00000h` | data 00h-03h, control 04h-07h, HV counter 08h-0Fh, PSG write 10h-17h; other addresses read 0 |
| E00000h-FFFFFFh | 64 KB work RAM | mirrored every 64 KB |

Any other address reads 0 and ignores writes. The only open-bus behaviour modelled is the A11100h read. TMSS writes to
A14000h are ignored, because the I/O chip reports version 0 (a console without TMSS).

**No wait states** are added for 68000 accesses to ROM, RAM or I/O. The 68000 only loses time to the VDP (FIFO stall, DMA)
and to the Z80's bank-window accesses. Real hardware's refresh and cartridge wait states are not modelled. MDCORE.md does
not mention them, and no code adds them.

**The Z80's view** (`Md.Read` / `Md.Write`):
- 0000h-3FFFh: its RAM.
- 4000h-5FFFh: the YM2612.
- 6000h-60FFh: the bank register. Each write shifts in one bit, building a 9-bit bank number.
- 7F00h-7F1Fh: the VDP / PSG ports.
- 8000h-FFFFh: a 32 KB window into the 68000's space, at bank x 8000h. A window access to A00000h-A0FFFFh reads FFh.
- Z80 I/O ports read FFh.

**DMA units:**
- The VDP's DMA: 68000 to VRAM / CRAM / VSRAM, VRAM fill, VRAM copy. The source wraps inside its 128 KB window.
  `Md.DmaRead` reads only ROM, RAM and the 32X windows, so nothing with side effects.
- The 32X's 68000-to-SH-2 FIFO (DREQ0, eight words).
- The SH-2s' own DMA controllers.

**SH-2 address space** (`Mars.CpuBus` in `src/MdCore/Mars.cs`): bits 31-29 select cached or cache-through. The table gives
the extra states each access adds.

| SH-2 address | What | Extra states |
|---|---|---|
| 00000000h-00003FFFh | the CPU's boot ROM (master 2 KB, slave 1 KB) | 0 |
| 00004000h-000040FFh | system registers (interrupt mask, H count, DREQ, FIFO, comm words, PWM) | read 3, write 2 |
| 00004100h-000041FFh | 32X VDP registers | read 3, write 2 |
| 00004200h-000043FFh | palette | read 3, write 2 |
| 02000000h-03FFFFFFh | cartridge (4 MB window) | 6 through the cache-through area, 1 cached |
| 04000000h-0401FFFFh | frame buffer being drawn | read 4, write 1 |
| 04020000h-0403FFFFh | overwrite image | write 1 |
| 06000000h-0603FFFFh | 256 KB SDRAM | word read 2, long read 3, write 1 (0 for cached reads with the cache on) |
| FFFFFE00h-FFFFFFFFh | on-chip modules | handled inside `Sh2` (`src/Sh2Core/Sh2.Onchip.cs`) |

These wait states are rounded from the manual's tables. 32X.md calls them approximate.

## CPUs

### Motorola 68000 (`src/M68kCore`)

- **Style:** instruction-stepped interpreter with exact clock totals (`M68k.Step`). At start-up a 65,536-entry table maps
  every opcode to an operation (`M68k.Decode.cs`, `BuildOps`). The allowed addressing modes come from the reference
  manual's formats, and anything else decodes as illegal. Instruction bodies are in `M68k.Ops.cs`, effective addresses in
  `M68k.Ea.cs`.
- **The prefetch queue:** `IR` / `IRC` is the real two-word queue, so code that changes memory under it sees the stale
  words.
- **Code pages (the cached interpreter's fetch path, `M68k.Code.cs`):** decoding never goes stale, because the operation table
  is keyed by the opcode's value. What costs time is the fetch through `IM68kBus` and the console's address decoding. A bus
  that implements `IM68kCodePages` hands the CPU 2 KB pages of plain memory (no wait states, no side effects): the CPU then
  reads opcode words from the live array, so a write to code is seen at once and needs no invalidation. The bus calls
  `InvalidateCode` when a mapping changes: the Super Street Fighter II banks, cheat codes, a RAM trace hook, the Sega CD's
  BIOS overlay, word RAM's 2M / 1M mode and its owner. The Mega Drive maps cartridge ROM (not pages under save memory, and
  not the 32X's vectors) and work RAM; the Sega CD maps the main BIOS (not page 0: the H-int vector), word RAM when the main
  CPU owns it in 2M mode, and the sub CPU's program RAM. Everything else (I/O, the 32X windows, the Jaguar's bus) is fetched
  through the bus as before. The pages are not in save states (`Attach`, called after a load, and `Reset` drop them).
  `M68k.CodePageMap = false` is the plain interpreter, a hidden test switch. `NesTest dcachetest` runs games both ways and
  compares the picture, sound and state every frame; `m68ktest` runs every single-step case both ways.
- **Timing:** internal cycles follow the user's manual tables, and MULU / MULS / DIVU / DIVS times depend on the data.
- **Exceptions:** address errors with the 7-word group 0 frame (`AddressFault`, thrown and caught inside `Step`), trace,
  autovectored and vectored interrupts with the level-7 edge, illegal and line A / F opcodes, privilege violation,
  TRAP / TRAPV / CHK / divide by zero, STOP, RESET (`IM68kBus.ResetDevices` resets the YM2612 and the I/O chip) and the
  double-fault halt.
- **Mega Drive setting:** TAS's write cycle is not completed on the Mega Drive's bus, so `Md` sets `TasWriteBack = false`.
- **Validated by:** `NesTest m68ktest` against the public SingleStepTests 68000 data, fetched by
  `scripts/fetch-md-testroms.sh`. Each case compares registers, SR, PC, the prefetch queue, memory and clocks. The commit that
  added the core (b4af4b7) reports **1,000,057 of 1,000,060** passing. The three left over disagree with every other test of
  their instruction (two ASL.b results and one DIVU by zero), and `m68ktest` allows exactly those (MDCORE.md,
  `testroms/md/README.md`). Hand-written programs check interrupts, trace, STOP, reset and the halt. `m68ktest --bench`
  measures speed.
- **Not modelled:** bus error (BERR). The interrupt acknowledge takes a fixed time (MDCORE.md).

### Hitachi SH-2 / SH7604 (`src/Sh2Core`)

- **Style:** instruction-stepped. `Sh2.Execute` (`Sh2.Ops.cs`) switches on the opcode's top nibble and then its sub-fields.
  It covers every SH-2 instruction, delayed branches run together with their slot, and slot-illegal and general-illegal
  exceptions.
- **Timing:** execution states come from the programming manual's tables. Pipeline contention is not modelled (comment at
  the top of `Sh2.Ops.cs`).
- **Exceptions and interrupts:** the SR-then-PC stack frame and address errors (`StrictAlignment`). Interrupts are taken at
  instruction boundaries against the mask, and none is taken right after LDC / STC / LDS / STS.
- **On-chip modules** (`Sh2.Onchip.cs`):
  - interrupt controller with IPRA / IPRB and the vector registers
  - division unit (DIVU, 32/32 and 64/32, overflow saturation, mirrored at FF20h)
  - two-channel DMA controller with external requests (`Dreq`, `DreqArmed`). An auto-request transfer runs to the end as
    soon as it is enabled.
  - free-running timer and watchdog timer (brought up to date when read and at their next event)
  - serial port joined to the other CPU's (`SciPeer`). A byte is sent at once; line time is not modelled.
  - the bus state controller's keyed registers
  - UBC registers, stored but with no break function
- **Cache:** not modelled as a cache. Memory is always coherent, and cached accesses cost no wait states while CCR's cache
  enable is on. The data array is 4 KB of RAM at C0000000h, and the address array keeps what is written to it (`Sh2.cs`
  remarks).
- **Validated by:** `NesTest sh2test` (`tools/NesTest/Sh2Test.cs`, `Sh2ExtraTests.cs`), in two parts:
  1. The public SingleStepTests SH-4 data (`scripts/fetch-sh2-tests.sh`), run on every encoding the SH-2 shares with the
     SH-4. Each test compares the registers the SH-2 has and the one memory access. Four encodings whose SH-4 meaning differs
     (RTE, LDC Rm,SR, LDC.L @Rm+,SR, TRAPA) are left to the hand-written tests. SH-4-only encodings must be refused as
     illegal.
  2. Hand-written programs, assembled by `tools/NesTest/AsmSh2.cs`, for exceptions and stack frames, interrupt masking,
     delay slots, SLEEP, MAC saturation, DIVU, DMAC, FRT, the cache data array and the serial link.

  The repository does not state a pass count for `sh2test`.

### Zilog Z80

The Z80 is `Z80Core.Z80`, shared with the Sega 8-bit core (see that core's page and [SMSCORE.md](../../cleanroom/SMSCORE.md)).
Here it is the sound CPU: 8 KB RAM, the YM2612 and PSG, and the bank window. Its interrupt is asserted once per frame at the
vertical blank.

## Video: the VDP (`src/MdCore/MdVdp.cs`, `MdVdp.Render.cs`)

The VDP (Sega 315-5313) is modelled **in mode 5 only**. It has 64 KB VRAM, 64 CRAM words, 40 VSRAM words, 24 registers and
an 80-entry sprite attribute cache. The cache is filled by VRAM writes inside the sprite table at the time of the write.

**The renderer works a line at a time.** `RenderLine` draws a line from the registers, VRAM, CRAM and VSRAM as they are when
that line's picture starts. Changes made in the horizontal blank therefore show on the next line, which is what raster
effects rely on. Changes made in the middle of a line show from the following line. It draws:
- planes B and A, or the window, with every horizontal scroll mode and full-screen or 2-cell-column vertical scroll
- sprites with the per-line limits: 20 sprites and 320 dots in H40, 16 and 256 in H32; 80 / 64 in the list
- sprite masking at X = 0, including after a dot overflow on the previous line
- the overflow and collision status flags
- shadow / highlight, including the colour-14 rule and the shadow / highlight sprite operators
- left-column blanking
- H32 and H40
- normal interlace, and double-resolution interlace with 8x16 tiles and each field drawn into its own rows

Colours are expanded to 0xAARRGGBB through a 192-entry table (normal, shadow, highlight).

**The HV counter** (`HCounterAt`, `VCounter`): the H counter runs 00h-B6h then E5h-FFh in H40, and 00h-93h then E9h-FFh in
H32. The V counter has the documented jumps: NTSC V28 goes from EAh to 1E5h, PAL V28 from 102h to 1CAh, PAL V30 from 10Ah to
1D2h. In interlace, bit 8 takes the place of bit 0.

| Reg | Name | Status | Notes |
|---|---|---|---|
| 0 | Mode 1 | partial | bit 4 H interrupt enable, bit 5 left column blank. The HV counter latch (bit 1) is not referenced in the code |
| 1 | Mode 2 | partial | display on, V interrupt enable, DMA enable, V30. The mode 4 / 5 select and 128 KB VRAM bits are not used (mode 5 only) |
| 2, 3, 4 | Plane A, window, plane B name tables | implemented | the window base is masked per H32 / H40 |
| 5 | Sprite table | implemented | bit 0 ignored in H40; feeds the sprite cache |
| 6, 8, 9, 14 | (128 KB VRAM / unused) | not used | stored only |
| 7 | Backdrop colour | implemented | |
| 10 | H interrupt counter | implemented | reloaded during the vertical blank |
| 11 | Mode 3 | partial | horizontal scroll modes (full, per 8 lines, per line), 2-cell vertical scroll. The external interrupt (bit 3) is not referenced |
| 12 | Mode 4 | implemented | H40 (bits 0 / 7), interlace modes, shadow / highlight |
| 13 | H scroll table | implemented | |
| 15 | Auto-increment | implemented | |
| 16 | Plane size | implemented | 128-wide planes limit the height to 32; 64 x 128 becomes 64 x 64 |
| 17, 18 | Window H / V position | implemented | |
| 19-23 | DMA length, source, mode | implemented | 68000 transfer, fill, copy; the length and source registers count down / up as on hardware |
| status | C00004h | implemented | FIFO empty / full, V interrupt pending, sprite overflow, collision, odd field, V blank, H blank, DMA busy, PAL. Unused high bits read 3400h |
| HV | C00008h | implemented | see above |

**32X picture** (`src/MdCore/Mars.Video.cs`): two 128 KB frame buffers, one shown while the other is drawn. A buffer starts
with a 256-word line table. There are three line formats:
- packed pixel: 8-bit indexes, with a one-dot shift
- direct colour: 15-bit
- run length: (length - 1, index) words

The auto-fill function writes up to 256 words along a 256-word page and marks the frame buffer busy (FEN) for 7 + 3 x length
states. A change of the FS bit takes effect at the next vertical blank, or at once when the display is off or already in the
blank. `Mars.ComposeLine` puts the 32X line over the VDP's line. The palette's priority bit and the PRI bit decide which
picture is in front, and the Mega Drive picture counts as transparent where it shows its backdrop (`MdVdp.Backdrop`). The
composition only runs when the VDP is in H40 (`Md.PictureStart`).

## Audio (`src/MdCore/Ym2612.cs`, `Md.Audio.cs`, `Mars.Pwm.cs`)

**YM2612** (`Ym2612`):
- six 4-operator channels with the eight algorithms, feedback, detune, multiple and key scaling
- the documented envelope generator, updated every third sample with per-rate increment patterns
- SSG-EG, LFO tremolo and vibrato
- channel 3's per-operator frequencies, and CSM key-on by timer A
- the DAC on channel 6, timers A and B, and the busy flag

`Ym2612.Clock` makes one sample every 144 68000 clocks (53.27 kHz NTSC). Each channel's 14-bit output is cut to the 9-bit
DAC, and the Model 1 "ladder" crossover step is applied (`Ym2612.Ladder`, on by default). The documented approximations
(MDCORE.md):
- vibrato applies the cents per PMS to the whole frequency number
- operators are evaluated in algorithm order without the chip's one-sample modulator delays
- the busy flag is accurate to a sample
- test register 2Ch is ignored

**SN76489:** the Master System core's `SmsPsg`. It ticks every 240 master clocks and is averaged over each YM2612 sample.

**32X PWM** (`Mars.Pwm.cs`):
- a timer of (cycle - 1) SH-2 states (cycle 0 = 4095) takes a pulse width from each channel's 3-deep FIFO
- every TM ticks (0 = 16) it raises the PWM interrupt, and with RTP requests DREQ1 so an SH-2 DMA refills the FIFOs
- LMD / RMD route the channels to the outputs
- the mixer reads the latest level once per YM2612 sample: sample-and-hold at about 53 kHz, no extra filtering

**Mix** (`Md.MixSample`):
1. Sum: FM x 1/32768 + PSG x 0.125 + PWM x 0.8. One FM channel at full scale is a quarter of the range. The PSG level is a
   judgement call (MDCORE.md).
2. Optional one-pole low-pass at 3390 Hz, the Model 1 output stage (`Md.LowPass`, on by default).
3. Linear-interpolation resampling to the host rate.
4. About 10 Hz DC blocker.
5. A 16,384-frame stereo ring buffer read by `ReadSamples`.

## Cartridges, save types and add-on chips

`MdCartridge.Parse` (`src/MdCore/MdCartridge.cs`) normalizes the image and reads the header at 100h-1FFh:
- **Image formats:** `.smd` blocks are de-interleaved, byte-swapped images ("ESAG" at 100h) are swapped back, and a 512-byte
  copier header is removed.
- **Header fields:** titles, serial, the I/O field ("6" = six-button pad), the save RAM descriptor ("RA" at 1B0h) and the
  regions at 1F0h (old J / U / E letters or a hex digit of region bits).

| Feature | Status | Where |
|---|---|---|
| Plain ROM up to 4 MB | done | `Md.Cart.cs` |
| Super Street Fighter II mapper (A130F3h-A130FFh, 512 KB banks; for images over 4 MB) | done | `Md.WriteMapper` |
| Battery RAM: 8-bit on odd bytes, 8-bit on even bytes, 16-bit | done | `MdSaveKind`; mapped always when the ROM ends below it, else while A130F1h bit 0 is set; bit 1 write-protects |
| Serial EEPROM, mode 1 (X24C01, 128 B), mode 2 (24C02-24C16), mode 3 (24C64) | done | `MdEeprom.cs`; header type 40h (Sega wiring) or a per-game table of 16 product codes (`MdCartridge.EepromGames`) |
| Triple Play (byte-swapped; third megabyte at 300000h) | done | `MdCartridge.Parse` |
| QuackShot (second 256 KB ROM at 100000h) | done | `MdCartridge.Parse` |
| Virtua Racing (SVP DSP) | not supported | refused with a message (`MdCartridge.Parse`) |
| Codemasters J-Cart (Micro Machines; its EEPROM and extra pad ports) | not supported | MDCORE.md |
| Other mappers (unlicensed / pirate boards) | not implemented | only the SSF2 mapper exists in `Md.Cart.cs` |
| 32X cartridges | done | `Mars.IsMarsRom`; the cartridge is also visible to the SH-2s at 02000000h |
| Sega CD / Mega CD | not implemented | queued |

`.sav` files store only the used bytes of 8-bit RAM. `LoadBatteryRam` also accepts files that store both bytes of every word
(twice the size), the layout some other emulators write (`Md.Core.cs`).

**Controllers** (`src/MdCore/Md.Io.cs`): three-button and six-button pads on ports 1 and 2. The six-button TH sequence is
implemented, and its count restarts after about 1.5 ms (80,000 master clocks) without a TH change. Six-button pads are the
default, and a host setting switches to three-button pads (`Md.SixButton`). No other peripherals are modelled: the
expansion port and serial registers read as unconnected, and there is no mouse, multitap or light gun.

**Regions** (`src/MdCore/MdRegion.cs`): Japan (NTSC), USA (NTSC) and Europe (PAL). In "Auto", the core uses the region the
file name names if the header allows it, otherwise the header's first of USA, Japan, Europe. A game whose header allows a
single region always gets that region. The header's Asia bit counts as the PAL console. A setting can force a region
(`Md.RegionOverride`).

## Firmware

- **Mega Drive / Genesis:** no firmware is needed or used. The I/O version register reports version 0, a console without
  TMSS (`Md.Version`), so no licence screen is shown and games need not write "SEGA" to A14000h. No TMSS ROM was read or run
  (MDCORE.md).
- **32X:** BeamRacer ships its own three boot ROMs (`MarsBios.BuiltIn`), assembled from `src/MdCore/MarsBoot/*.s` into
  `src/MdCore/MarsBios.Data.cs` by `NesTest marsboot build`. `NesTest marsboot` checks that the committed images match the
  sources.
  - **Vector ROM** (`vectors.s`, 256 bytes): its vectors point into the cartridge's jump table at 880200h. C0h holds
    `move.b d0,(a1); rts`, a routine inferred from the games that call it.
  - **Master** (`master.s`, 2 KB) does this in order:
    1. Turns on the cache.
    2. Sums the cartridge's words from 200h to the header's end address and writes the sum to comm word 8.
    3. Copies the user header's initial data to SDRAM.
    4. Writes "M_OK".
    5. Leaves GBR at the system registers, sets VBR and the stack, and jumps to the game. There is no security check.
  - **Slave** (`slave.s`, 1 KB): waits for "M_OK", writes "S_OK" and jumps to the game.
- **Original 32X ROMs are optional.** The user can supply `32X_G_BIOS.BIN`, `32X_M_BIOS.BIN` and `32X_S_BIOS.BIN` (256,
  2048 and 1024 bytes). They are run as they are and never examined. The setting is `MarsBiosMode` (`src/MdCore/MarsBios.cs`):
  - Auto: the originals when all three are found, else the built-in ROMs (the default)
  - Built-in: always the built-in ROMs
  - Original: loading fails without the three files
- **Identity:** `MarsBios.Id` is 0 for the built-in set, otherwise the CRC32 of the three files. It goes into 32X save
  states and netplay (`Md.BiosId`, `IBiosCore`). Loading a state made with other boot ROMs switches to them, or is refused
  with a message naming them when they are not available (`Md.LoadState`).

## Save states

`Md.SaveState` / `Md.LoadState` (`src/MdCore/Md.Core.cs`):
- **Format:** a small header followed by a Brotli-compressed body. The body is the reflection-based `StateSnapshot` of the
  whole object graph; fields marked `[NonState]` are left out, such as the picture, the host-rate audio filters, the ROM and
  the cartridge description.
- **Header:**

  | Bytes | Content |
  |---|---|
  | 0-3 | magic: "MDDS" for a Mega Drive game, "M2XS" for a 32X game |
  | 4-7 | version 1 |
  | 8-11 | ROM CRC32 |
  | 12-15 | layout signature of the state's fields |
  | 16-19 | region bits (PAL, Japanese) |
  | 20-23 | 32X only: boot ROM id |

- **What is saved:** the 68000, the Z80, both SH-2s and their on-chip modules, all RAMs (68000, Z80, SDRAM, frame buffers),
  VDP memories and registers, the FIFO and DMA state, the YM2612, the PSG, the mapper, the EEPROM, the pads, and the six-button
  setting (`Md.SixButton` is a console setting saved with the state).
- **Checks on load:**
  - wrong magic, version, game, build layout or region are refused
  - the decompressed body may be at most 4 MB
  - `StateIsConsistent` checks every value the core would index with (VDP, YM2612, EEPROM, mapper banks, pad counters,
    audio phases, Z80 bank, and the 32X's FIFO, palette and both SH-2s)
  - on any failure the previous state is restored, so the console is unchanged
- **Hash:** `Md.StateHash` is an FNV-1a over the emulated state, for determinism checks.
- **After load:** `AfterStateLoad` rebuilds derived tables (the VDP palette) and re-attaches the CPUs to their buses.

## Viewers and debugger

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `Md.Inspect.cs`, `MdVdp.Inspect.cs` and `Ym2612.Inspect.cs`: they read
the console without side effects (no register reads, no open bus or latch changes), and a debug mute changes only what is mixed,
never the chip's state. The processor debugger ([Debugger](../tools/debugger.md#the-processor-debugger-systems-other-than-the-nes))
sees the main 68000 and the Z80 through `Md.Debug.cs`, `M68k.Debug.cs` and `Z80.Debug.cs`: each processor calls its hook (`CpuDebugHook`) before an instruction and, while a read or write
breakpoint is set, on each data access; with no debugger open the hook is null and costs one test an instruction. None of this is in
the save state. `NesTest inspecttest`, `cpudebugtest` and `disasmtest` check it.

With the 32X attached the viewers add its two frame buffers as layers, its 256 colours as 16 palettes and PWM left and right (`Mars.Inspect.cs`); with the Sega CD, Word RAM as four tile sheets (as laid out in 2M mode; the 1M layout is unverified) and the RF5C164's eight PCM channels (`Rf5c164.Inspect.cs`).

## Testing

All tests are in `tools/NesTest`. The list below gives commands and their scope. Results are given only where the repository
states them.

| Command | What it covers | Stated result |
|---|---|---|
| `NesTest m68ktest` | 68000 against the SingleStepTests 68000 set, plus hand-written interrupt / trace / STOP / reset / halt programs (`M68kTest.cs`) | 1,000,057 of 1,000,060 (commit b4af4b7); the 3 others are allowed exceptions |
| `NesTest sh2test` | SH-2 against the SH-4 single-step data on shared encodings, plus hand-written programs (`Sh2Test.cs`, `Sh2ExtraTests.cs`, `AsmSh2.cs`) | not stated |
| `NesTest ym2612test` | YM2612 alone: sine pitch against the formula, output scale, DAC, timers, busy flag, key-off release, register spam, state round trip and validation, benchmark (`Ym2612Test.cs`) | not stated |
| `NesTest mdtest` | unit checks of cartridge, region, I/O, VDP (ports, DMA fill / copy, HV counter), six-button protocol, Z80 bus, save RAM, EEPROM modes 1-3, `.smd`; the 240p Test Suite boots to its menu in both widths; state round trips and damaged-state refusal; Sonic's "SEGA" voice through the DAC (`MdTest.cs`) | not stated |
| `NesTest coretest` | Mega Drive part (`CoreTest.Md.cs`): the 240p Test Suite on the US and European consoles, determinism, rewind, run-ahead, rollback netplay, movies with a power cycle, RAM search, achievements map. 32X part (`CoreTest.Mars.cs`): BeamRacer's own 32X test program (`tools/NesTest/MarsDemo/demo.s`) on the built-in boot ROMs, plus states, foreign / damaged states refused and the boot ROM id in states | not stated |
| `NesTest marsboot` | the committed 32X boot images match `MarsBoot/*.s` (`MarsBootTest.cs`) | |
| `NesTest marstest <rom>` | runs one 32X game and prints CPU and 32X register state; `--trace` shows the 68000's accesses to the 32X's registers (`MarsTest.cs`) | diagnostic |
| `NesTest compat` | compatibility sweep (`CompatTest.Md.cs`): Start / A / C taps; results classified as jam (double-fault halt), hang (STOP with all interrupts masked for 5 s), unsupported (SVP) or load failure | see the [compatibility page](../compat/md.md) |
| `NesTest baseline` | per-frame hashes of 68000 RAM and the picture at frames 600 / 1800 / 3000: `baselines/md-set.json` (933 games) and `baselines/32x-set.json` (34 games, 32X layer included) | the baselines are the reference; no pass / fail summary is stored |
| `NesTest mdshot`, `mdbench` | screenshot after N frames; emulation time per frame | tools |
| `NesTest mdprobe <rom>` | where a cartridge stops, without reading its code (`MdProbe.cs`): once a second the 68000's PC and SR, the display and interrupt bits, the Z80, the system-area addresses touched; at the end the busiest PCs and the HV counter reads; `--pc` the work RAM a range of PCs touches, `--watch` who writes a word, `--vdpregs` interrupt register writes, `--trail` the last changes of flow | diagnostic |

The test data is fetched, never committed: `scripts/fetch-md-testroms.sh` (68000 single-step set, 240p Test Suite) and
`scripts/fetch-sh2-tests.sh` (SH-4 single-step set).

## Accuracy notes and known gaps

- **Line-based VDP:** register, scroll and palette changes made in the middle of a line show from the next line, so
  mid-line raster tricks are not dot-accurate (`MdVdp.Render.cs` header; MDCORE.md "Picture").
- **VDP mode 5 only:** Master System compatibility mode (mode 4) is not modelled (`MdVdp.cs` summary). A Master System game
  on a Mega Drive cartridge (Phantasy Star's Japanese re-release) is opened in the Master System core instead (MDCORE.md).
- **Missing VDP features:** the HV counter latch, the external interrupt (level 2, used by light guns) and 128 KB VRAM mode
  are not referenced anywhere in `MdVdp*.cs`.
- **No 68000 wait states:** none for ROM, RAM or I/O. The Z80 bank-window cost is a fixed 3 clocks on each side (`Md.cs`).
- **68000:** bus error (BERR) is not modelled, and the interrupt acknowledge takes a fixed time (MDCORE.md).
- **YM2612 approximations:** vibrato scaling, no one-sample modulator delays, sample-accurate busy flag, test register 2Ch
  ignored (MDCORE.md "YM2612").
- **Mix levels:** the PSG / FM balance and the 3.4 kHz low-pass are judgement calls; no exact public figure was found
  (MDCORE.md "Choices").
- **Unsupported cartridges:** Virtua Racing's SVP (refused), Codemasters J-Cart games, and unlicensed mappers (only SSF2 is
  implemented) (`MdCartridge.cs`, MDCORE.md).
- **Peripherals:** only 3- and 6-button pads. No mouse, multitap or light gun (`Md.Io.cs`).
- **Sega CD:** see "The Sega CD" below for what is assumed and what is not emulated.
- **SH-2 cache:** not modelled. Memory is always coherent, so a game that relies on stale cache lines would differ, and
  cached accesses cost nothing (`Sh2.cs` remarks; 32X.md).
- **SH-2 timing:** no pipeline contention (`Sh2.Ops.cs`). The 32X wait states are rounded from the manual (32X.md). The SH-2s
  interleave in 32-state turns, and the 68000 and SH-2s sync at quarter-line slices and on shared accesses (`Mars.cs`, 32X.md).
- **SH-2 on-chip:** auto-request DMA finishes at once. The serial link has no line time. The UBC has no break function
  (`Sh2.Onchip.cs`).
- **32X picture:** composed only when the VDP is in H40, a line at a time at the picture start (`Md.PictureStart`).
- **PWM:** sampled once per YM2612 sample (about 53 kHz), sample-and-hold (`Md.Audio.cs`, `Mars.PwmOut`).
- **32X adapter enable:** once on, the adapter stays on until power off (comment in `Mars.Write68k`).
- **m68ktest exceptions:** three SingleStepTests cases are allowed to differ (MDCORE.md).

## The Sega CD

![Sega CD: the main 68000 and the shared sub 68000 with the BIOS on the shared bus, program and Word RAM, graphics ASIC, PCM and backup RAM; the CD controller and drive reading discs through the shared CD layer](../img/diagrams/core-segacd.png)

Diagram source: [`diagrams/core-segacd.txt`](../diagrams/core-segacd.txt); the code it was drawn from is listed under the picture.

**Structure.** `MegaCd` holds the sub 68000 (a second `M68k` at 12.5 MHz, `MegaCd.SubClock`), 512 KB of program RAM, 256 KB
of Word RAM, the 8 KB backup RAM, the PCM chip (`Rf5c164`, 64 KB of wave RAM), the CD controller (`MegaCd.Cdc.cs`, an LC8951
with its 16 KB buffer), the CD drive (`MegaCd.Cdd.cs`), the graphics ASIC (`MegaCd.Gfx.cs`), the RAM cartridge
(`MegaCd.Backup.cs`) and the discs (`MegaCd.Discs.cs`). Discs are read through the shared CD image layer
(`src/NesCore/Media/Cd`, documented in docs/MEDIA.md): `.cue` with its `.bin` tracks, `.iso`, `.chd` (v5, read by
BeamRacer's own clean-room reader, docs/cleanroom/CHD.md); not zipped.

**Timing.** The main 68000 runs in quarter-line slices (`Md.McdSlice`, 855 master clocks); after each the sub CPU catches up
to the same time (`MegaCd.CatchUp`: sub clocks = master x 12.5 MHz / master clock, computed exactly). The sub CPU's events
(the timer, every n x 384 sub clocks; the drive's 75 Hz tick; the end of an ASIC operation) are run between its
instructions. A halted or stopped sub CPU skips ahead to its next event. A register access from either side sees the other
caught up to the slice, not to the instruction.

**Drive and decoder.** The drive ticks 75 times a second. Reading the table of contents or closing the tray takes 75 ticks
(13 after a stop or a periphery reset, when the disc is already spinning: unverified); a seek takes 11 + 30 x sqrt(distance / 270,000)
ticks, plus 75 to spin up from a stop (fitted to the black-box reference core: about 9 frames for a short seek; not
measured on hardware). While playing, each tick reads the next sector: a data sector goes to the decoder (from its header
on at the write address WA, the header pointer PT = WA, WA on by 2352, both counting over 16 bits (unverified); the decoder interrupt,
level 5), an audio sector's 588 samples to the CD-DA output. Transfers from the decoder's buffer go to the main or sub CPU's
host data register, PCM RAM, program RAM or Word RAM. The drive's command and status nibbles (FF8038h-FF8049h), RES0, HOCK
and the level 4 interrupt follow what Sega's BIOS sends and waits for (docs/cleanroom/SEGACD.md, "The CDD under Sega's
BIOS"): stop reported once after a reset or a stop, then status 9 while the table of contents is read again, report F
while not ready, seeks into the lead-in, pause after a stop. A real drive may do more (unverified on hardware).

**Graphics ASIC.** Writing the image buffer's V size starts an operation: the stamps of the stamp map are drawn through the
trace vector table into the image buffer in Word RAM (16x16 or 32x32 stamps, 1x1 or 16x16-screen maps, repeat, the four
rotations and the flip, priority modes), at once; the busy flag stays set and the level 1 interrupt comes after
32 + V x (H x 4 + 16) sub clocks (an estimate).

**Sound.** The PCM chip makes a sample every 384 sub clocks (32.55 kHz); CD audio is 44.1 kHz. Both are resampled to the
Mega Drive's YM2612 sample rate in `Md.RunAudio` and added after the Model 1 low-pass, in stereo, at a level close to the
FM's (an assumption). A sub-CPU write to a PCM register first brings the sound up to its time.

**Word RAM, interrupts, registers.** 2M mode (one CPU owns all 256 KB; DMNA / RET hand-over) and 1M mode (two banks, the dot
image view at 080000h-0BFFFFh with the underwrite / overwrite priority modes, the cell image view at 220000h on the main side)
are modelled; the 1M banks are the even and odd words of the 2M block (assumed). In 1M mode RET shows DMNA 1 for 100 sub
clocks, and the main CPU's write of DMNA 0 reads 1 until the sub CPU writes RET (fitted to The Terminator and Time Gal;
assumed). In 2M mode the main CPU's DMNA hands Word RAM over after 20 sub clocks, RET 1 DMNA 0 until then (fitted to Silpheed
and Lunar: The Silver Star under the built-in BIOS and Lunar: Eternal Blue under Sega's; assumed). The sub CPU's interrupts 1-6 (ASIC, main
CPU's level 2 request, timer, drive, decoder, subcode) have their mask bits in FF8032h and are autovectored. Communication
flags (a sub-CPU byte write to either byte of FF800Eh sets the sub CPU's flag: the 68000 drives a byte on both halves of the
bus; Dragon's Lair writes it at FF800Eh), the eight command and eight status words, program RAM banking and write protection, the stopwatch, the font
generator and the fader are there.

**The built-in BIOS** (`MegaCd.Hle.cs`). The main CPU's boot ROM is a few instructions around one line-A opcode that the core
answers natively: it draws BeamRacer's boot screen, waits for the drive, loads the disc's IP (to 68000 RAM at FF0000h) and SP
(to program RAM at 6000h), installs the main CPU's jump table at FFFD00h (the V interrupt entry at FFFD06h) and starts the IP
after the security block, which is never run or included, with the Z80 started on a loop of its own (Sega's BIOS leaves
the Z80 running; games wait for its bus). The sub CPU's BIOS image has the documented jump table
(5F0Ah-5FFFh: _CDBIOS, _BURAM, _CDBOOT, the user calls, the level 2-6 and trap entries) whose entries are line-A stubs; the
calls are implemented natively: the drive and CD-DA functions (MSC*, DRV*, ROM*), the decoder (CDCSTART, CDCREAD, CDCTRN,
CDCACK, CDCSTAT, with a five-frame queue; CDCSTAT counts only sectors past the one read and not acknowledged, CDCREAD clears
d1's low word, CDCSTOP turns level 5 off until the next read), subcode (SCD*), fader, LEDs, the 32-byte status table, and the backup RAM
functions (BRMINIT ... BRMVERIFY, in BeamRacer's own layout, `MegaCd.Backup.cs`: block 127 holds the signature and the
directory's size, a directory of 16-byte entries that grows down from block 126 into the data when its slots run out and gives
the block back when a file goes, the data from block 0 up, 125 blocks free on an empty RAM; BRMINIT answers 2 (8 KB), 12 and
"SEGA_CD_ROM" and BRMSERCH of a missing file 0 / 0 with carry, as Sega's BIOS did on Eye of the Beholder's calls; a RAM in the
first layout, BRAM01, is converted at the first call with its files kept). CDBSTAT takes about 1050 sub-CPU clocks and puts the
lead-out's time at the table's byte 20; ROMPAUSEON pauses a stopped drive; MSCSEEK1 seeks and pauses; levels 2 and 4 are on
before the game's init routine is called; 634h holds an RTE (Flashback's level 5 handler jumps there, a place in Sega's US
BIOS). These answers are fitted to what Sega's BIOS did as a black box (docs/cleanroom/SEGACD.md; unverified on hardware).
CDBTOCREAD of the track after the last answers the first track's start, track 0, carry
clear (Ecco the Dolphin). A read (ROMREAD*, CDCSTART) turns the decoder's interrupt and
level 5 on, as Sega's BIOS does; CDCREAD passes over a sector read and not acknowledged; DRVINIT reads the table of contents
again with the disc in (CDBSTAT shows 2xxxh meanwhile, CDBCHK the request taken). The boot ROM's routines that games' IPs call
by address run BeamRacer's code, each written from what Sega's BIOS was seen to do on a game's own call: 298h (both pads into
FFFE20h-FFFE23h), 2A0h / 2A8h / 2B8h (VRAM and scroll clears), 2ACh / 2B0h (the VDP registers from a table or list, with the
copy at FFFDB4h), 2BCh (a VRAM fill), 2C4h / 2CCh (name table blocks), 2D0h / 2D4h (68000-to-VRAM DMA), 2D8h / 2DCh (display
on / off), 2E4h / 2E8h (the palette buffer and its upload), 378h,
308h (wait for line 224), 340h, 344h (the command and status words traded with the sub CPU, its level 2), 350h / 358h / 35Ch
(D0 and D1 to command words), 360h (the sub CPU's level 2) and 368h; an entry not yet known (280h-3FFh) returns at once. The
jump table's FFFDAEh is the RAM cartridge's backup RAM call (Sega's BIOS answered a 64 KB cartridge with D0 = 10h) and
answers "no cartridge" without one (docs/cleanroom/SEGACD.md, "Boot ROM routines"). A disc whose IP holds the US security block (its CRC32) boots as a US console whatever its header's region
(Snatcher's names only Japan). The original BIOS (one 128 KB file per region, `McdBios`, `McdBiosFile`) is optional and runs as a
black box, its identity in states (`Md.BiosId`). Under it a backup RAM with no file in it (all zero, or BeamRacer's layout
with no file) is given the empty layout Sega's BIOS formats (its own FORMAT writes the same), so games find it initialized;
the built-in BIOS does the same for a RAM with nothing but that empty layout. The two layouts differ, so files saved under
one BIOS are not seen under the other. The built-in BIOS's file calls (BRMSERCH to BRMVERIFY) find no file in a RAM in Sega's
layout and write nothing. Its BRMFORMAT is refused in a Sega-layout RAM that holds a save (carry set, nothing written), so a
game's format cannot erase an original BIOS's saves; a blank RAM and Sega's empty layout still format. NBA Jam and AH-3
Thunderstrike call BRMFORMAT (`scdprobe --calls`, 2026-12-23), so under the built-in BIOS those games cannot save into such a
RAM. What Sega's BIOS does with the same call was not watched (open).

**Save, states, front end.** The battery save is the 8 KB backup RAM followed by the RAM cartridge's. A state holds both CPUs,
every memory and the drive position (about 1 MB raw, a few KB compressed; a Sega CD state is version 2, and a version 1 state made by an earlier build is refused with a message; rewind keeps every second frame on the desktop and every third on
Android, as for the 32X, in the shared rewind budget: `NesCore.RewindPlan`); a disc is named by its identity (`CdImage.Id`, the core's content CRC). The Media menu swaps discs
through the input frame. RAM search has "prgram", "wordram" and "bram"; the RetroAchievements map is 68000 RAM, program RAM
and the first 128 KB of Word RAM (rcheevos' regions; the byte order of the last two is assumed).

**Not emulated.** Mode 1 (a cartridge using the CD hardware), the CD 32X combination, CD+G subcode, the CD player and backup
RAM manager screens of the original BIOS, zipped images and parent CHDs. **Commercial discs** (the 62 in the user's
collection, 60 s each, 2026-12-31): with Sega's BIOS the automatic check accepts 51 and 11 end blank
(`docs/site/data/compat/segacd-bios.json`); with the built-in BIOS it accepts 50 (44 on 2026-12-28, 14 on 2026-12-23), 5 end frozen and 7 end
blank (`docs/site/data/compat/segacd.json`); see the known issues. `NesTest scdprobe` shows where a disc stops (both CPUs, the
drive, the registers each side touches, `--calls` for the BIOS calls and the register answers of _BURAM, CDBCHK, CDBTOCREAD and CDCSTAT, `--watch` for program RAM,
`--romdiff` for what a boot ROM routine changes on a game's own call, `--dmastat` for each frame's DMA from the 68000's bus,
`--every` for a status line every n frames (with the sub CPU's interrupt level and mask), `--writes` for every write to the
shared registers from a frame on, `--script` for the compat sweep's input, `--snap` to save the BIOS's status area to a file for comparing two runs); `NesTest scdref --cdd`
puts the drive's command and status nibbles next to the reference core's.

## Improvements on the original hardware

- **HD packs** ([HD packs](../tools/hd-packs.md)): while a pack or Record HD pack is attached, planes A and B, the window and
  the sprites note the tile source of each pixel they draw into the line, and the line's winner is recorded (`MdVdp.Hd.cs`;
  compositor and recorder shared, `NesCore/HdPacks`). H32 and H40 (the HD picture keeps the 320-pixel width); Sega CD games
  the same, 32X games except where the 32X's picture covers the Mega Drive's. A pixel drawn shadowed or highlighted (the
  planes shadowed, or an operator sprite over them) keeps the tile that shows there and its intensity: the compositor draws
  the replacement through the VDP's own channel levels (normal 2n, shadow n, highlight 7 + n of 14 steps) and the recorder
  records the normal colour it came from. In double-resolution interlace each 8x16 tile is two 8x8 tiles (its halves), the
  capture is the 448-row picture and each field keeps the other's rows (`HdTileCapture.BeginField`). Not captured: the masked
  left column, frames that switch width, the 32X's own frame buffer (a bitmap: the pack system takes tiles only). With
  nothing attached the picture is the same, and a pack changes neither the picture the console makes nor its save state
  (`NesTest hdtiletest`, `hdpacktest`).
- **Cheat codes** ([Cheat codes](../tools/cheat-codes.md#mega-drive--genesis-and-32x)): Action Replay RAM codes are written
  before each frame; Game Genie and Action Replay ROM codes replace the cartridge words and bytes the 68000 reads
  (`Md.Cheats.cs`, `Md.Cart.cs`).
- **No TMSS licence screen:** the console reports version 0, so games boot straight in (`Md.Version` in `Md.Io.cs`).
- **Region-free loading:** Auto region picks a console the header allows, so region-locked games start. The region can
  also be forced (`MdRegions.Pick`, `Md.RegionOverride`).
- **32X without Sega's ROMs:** the built-in boot ROMs do no security check and need no user files (`MarsBoot/master.s`).
  The originals stay optional.
- **Sound options:** the Model 1 ladder effect (`Ym2612.Ladder`) and the Model 1 low-pass (`Md.LowPass`) are settings, on by
  default. Turning them off gives the cleaner output of later revisions.
- **Six-button pads by default,** with a three-button setting for the few games that misread them (`Md.SixButton`).
- **Bad dumps and odd images load:** `.smd` de-interleave, byte-swapped images, copier headers, and the Triple Play and
  QuackShot layouts (`MdCartridge.Parse`). Other emulators' 16-bit-wide `.sav` files are imported (`Md.LoadBatteryRam`).
- **Front-end features through `IConsoleCore`** (`Md.Core.cs`, tested by `coretest`): save states with identity checks,
  rewind, run-ahead, rollback netplay, movies, RAM search over 68000 RAM, Z80 RAM and 32X SDRAM, and RetroAchievements memory
  maps.
- **Optional enhancements** ([manual](../manual/enhancements.md)), off by default: "Remove sprite limit" draws the sprites
  past the per-line sprite and dot limits (also for the 32X and Sega CD) while the overflow and collision flags and sprite
  masking follow the chip; a line whose budget is at least half spent on sprites wholly off the picture keeps the limit,
  as games use that to hide sprites (Sonic the Hedgehog's title screen) (`MdVdp.DrawSprites`, `MdVdp.LimitMeant`).
  "Overclock CPU" gives the 68000 held extra time before the vertical interrupt in cartridge games (`Md.Enhance.cs`).
- **Layer switches.** `MdVdp.View.cs` edits the line buffers of plane A, plane B and the sprites after `DrawSprites`, before the mix (the sprite collision and overflow flags are set while drawing, before it); `Mars.Video.cs` puts the 32X layer behind, in front or away (`ViewOrder`).
