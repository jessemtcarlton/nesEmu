# NES / Famicom core

The NES core emulates the Nintendo Entertainment System and the Family Computer (Famicom) in NTSC, PAL and Dendy timing.
It also covers the Famicom Disk System (FDS), Vs. System and PlayChoice-10 cartridges, NSF/NSFe music files, and selectable
CPU and PPU chip revisions. The main class is `Nes` (`src/NesCore/Nes.cs` and its partials). It owns the CPU (`Cpu.cs`),
PPU (`Ppu.cs`), APU (`Apu.cs`), the cartridge board (`Mapper.cs`, `Mappers/`) and the DMA unit (`Nes.Dma.cs`). The project
is `src/NesCore`. The timing-critical parts (clock split, DMA, interrupt polling, sprite evaluation, frame counter, length
counters, RAMBO-1 IRQ) were rewritten clean-room from [SPEC.md](../../cleanroom/SPEC.md). The rewrite is described in
[IMPLEMENTATION.md](../../cleanroom/IMPLEMENTATION.md) and was checked against [BASELINE.md](../../cleanroom/BASELINE.md).
The built-in FDS BIOS is described in [FDSBIOS.md](../../cleanroom/FDSBIOS.md).

The app services built on top of this core (rewind, run-ahead, netplay, movies, Lua, HD packs, cheats, achievements) are
covered on the app page. They are mentioned here only where the console has a hook for them.

![NES core: the 2A03 (CPU, APU, DMA) and the PPU on the CPU bus, the cartridge board with its mapper, expansion sound and the Disk System, and the interfaces the app uses](../img/diagrams/core-nes.png)

Diagram source: [`diagrams/core-nes.txt`](../diagrams/core-nes.txt); the code it was drawn from is listed under the picture.

## At a glance

| Item | Value | Source |
|---|---|---|
| CPU | Ricoh 2A03 (NMOS 6502 without decimal mode). NTSC 1.789773 MHz, PAL 1.662607 MHz, Dendy 1.773448 MHz | `Cpu.cs`, `Apu.cs` (`CpuClock*`) |
| Master clock | NTSC 21.477272 MHz: CPU = master / 12, PPU dot = master / 4. PAL: CPU / 16, dot / 5. Dendy (26.601712 MHz): CPU / 15, dot / 5 | `Nes.cs` header comment, `PpuDivFor`, `Region` doc |
| PPU | 2C02 (NTSC), 2C07 (PAL), UA6538 (Dendy), RGB 2C03/2C04/2C05 (Vs./PlayChoice). 341 dots x 262 lines (NTSC) or 312 lines (PAL/Dendy) | `Ppu.cs`, `ConsoleRevision.cs` |
| Frame rate | NTSC 60.0988 fps, PAL and Dendy 50.007 fps | `Nes.Core.cs` `FrameRate`, `Pacing/HostRate.cs` |
| Resolution | 256 x 240, ARGB32 frame buffer, plus an optional 9-bit colour-index buffer for the composite and RF video signal | `Ppu.cs` (`Width`, `Height`, `IndexBuffer`) |
| Audio | 2A03 APU (2 pulse, triangle, noise, DMC) plus cartridge expansion audio (VRC6, VRC7, FDS, MMC5, Namco 163, Sunsoft 5B). Mono float output, default 44100 Hz (set by the host) | `Apu.cs`, `Audio/`, `Nes.Core.cs` (`AudioChannels => 1`) |
| Media | `.nes` (iNES and NES 2.0), UNIF, `.fds` / `.qd` disk images, `.nsf` / `.nsfe` (NSF2 too), all also inside zips. IPS/UPS/BPS patches | `Cartridge.cs`, `Unif.cs`, `FdsDisk.cs`, `Nsf/NsfFile.cs`, `RomPatcher.cs` |
| Regions | NTSC, PAL, Dendy (`enum Region`) | `Nes.cs` |

## Timing and scheduling

**One bus access is one CPU cycle.** The CPU calls `Nes.CpuRead`, `Nes.CpuReadOpcode` or `Nes.CpuWrite` for every bus access
a real 6502 makes, dummy reads and writes included. Time only moves forward through those calls. There is no cycle table:
an instruction takes as many cycles as it makes bus accesses (`Nes.cs` header comment).

**Each cycle is split around its bus access.** `StartCycle(forRead)` adds the master clocks that come before the access.
It increments `CycleCount`, catches the PPU up (`RunPpu`), updates the controller strobe pin, then clocks the mapper
(`Mapper.CpuCycle`) and the APU (`Apu.Step`) once. Next comes the access itself (`ReadBus` / `WriteBus`). Then
`EndCycle(forRead)` adds the rest of the cycle's master clocks, catches the PPU up again, and lets the CPU sample its interrupt
lines (`Cpu.PollInterrupts`). Reads and writes split the cycle at different points (`DeriveCycleSplit`):

| Region | Master clocks per CPU cycle | Read split (before / after the access) | Write split (before / after) | Master clocks per PPU dot |
|---|---|---|---|---|
| NTSC | 12 | 5 / 7 | 7 / 5 | 4 |
| PAL | 16 | 7 / 9 | 9 / 7 | 5 |
| Dendy | 15 | 6 / 9 | 8 / 7 | 5 |

**The PPU is caught up, not scheduled.** `RunPpu` steps the PPU one dot at a time (`Ppu.Step`) until the PPU clock reaches
`MasterClock - PpuOffset`. `PpuOffset` (default 1) sets the CPU/PPU phase alignment. So a CPU register access lands on a
precise dot, mid-cycle. There is no event queue: the APU and the mapper tick every CPU cycle, the PPU every dot.

**Where a frame ends.** `RunFrame` runs `Cpu.Step` until `Ppu.FrameCount` changes. `FrameCount` goes up at the start of
vblank: scanline 241 dot 1, or line 291 on Dendy. Line 240 dot 0 raises `FrameEndHook` (differential-test harness only).

**Interrupts.** The NMI is edge-detected and the IRQ is a level. Each cycle end moves "this cycle's view" into "previous
cycle's view". An instruction acts on what it saw at the end of its second-to-last cycle. Taken branches have their own
polling rules (`OnBranchTaken`). An NMI arriving by the vector-selection point hijacks BRK or IRQ (`SelectVector`). The IRQ
line is `Apu.Irq || Mapper.Irq`. The NMI line is `Ppu.NmiLine || ExtNmi`, where `ExtNmi` is used by the NSF2 player
(`Nes.cs`, `Cpu.cs`).

**DMA steals cycles on reads only.** `$4014` writes and DMC sample requests just set a bit. Every CPU read first calls
`ProcessPendingDma`. If anything is pending, the DMA unit (`RunDma` in `Nes.Dma.cs`) takes the bus and runs whole cycles
through `StartCycle`/`EndCycle` until nothing is left. Each cycle is one of three things, in this order: the DMC fetch (once
its halt and dummy cycles have passed, and only on a "get" cycle); an OAM read (get) or write to `$2004` (put); or an idle
cycle on which the halted CPU repeats its read, side effects included. APU get/put parity is the parity of `CycleCount`
(odd = get). On PAL (2A07) the DMA starts only on an opcode fetch or the first read of an interrupt sequence.

**Wait states.** The NES has none. Every access is one CPU cycle, so DMA is the only thing that adds cycles.

**Slowdown reduction (optional).** When `ReduceSlowdown` is on, the console gives the CPU extra cycles on the post-render line.
During those cycles the PPU, APU and mapper clocks are held (`HeldCycle`, `Nes.Slowdown.cs`). See "Improvements" below.

## Memory map and buses

CPU address decoding is in `Nes.ReadBus` / `Nes.WriteBus`:

| Range | What answers | Notes |
|---|---|---|
| `$0000-$1FFF` | 2 KB work RAM | Mirrored every `$800` |
| `$2000-$3FFF` | PPU registers | Mirrored every 8 bytes (`addr & 7`) |
| `$4000-$4013`, `$4015`, `$4017` (write) | APU | `$4015` read is internal to the 2A03: it updates the internal data bus only, and bit 5 is internal-bus open bus |
| `$4014` (write) | OAM DMA | Starts a 256-byte copy to `$2004` |
| `$4016` / `$4017` (read) | Controller ports | Bits 5-7 are open bus. Vs. System coin/DIP bits are merged in |
| `$4016` (write) | Controller strobe | Reaches the ports at the start of the next put cycle (`UpdateStrobePin`). Also passed to `Mapper.Write4016` (Vs. mapper 99) |
| `$4018-$401F` | `Mapper.ReadIo` / `WriteIo` | Open bus unless the board uses it (the NSF2 IRQ timer does) |
| `$4020-$FFFF` | Cartridge (`Mapper.CpuRead` / `CpuWrite`) | -1 from the mapper means open bus. Game Genie / ROM cheats are applied on `$8000+` reads |

**Open bus.** Every access sets `OpenBus` (the external bus). The 2A03's internal bus is tracked separately (`_internalBus`).
DMC fetches drive only the external bus. `$4015` reads update only the internal bus.

**DMA register conflicts.** When the CPU is halted on a read of `$4000-$401F`, the low five bits of the DMA address select
`$4015`/`$4016`/`$4017`, so a DMA from anywhere can read them. A run of DMA reads of the same joypad register clocks it once
(`DmaRead`, `RunDma`).

**PPU bus.** Pattern tables (`$0000-$1FFF`) and nametables (`$2000-$3EFF`) belong to the cartridge (`Mapper.PpuRead`/`PpuWrite`).
The cartridge controls CIRAM and the mirroring, using a 4 KB `Ciram` array: 2 KB of console RAM plus 2 KB for four-screen
boards. Palette RAM (`$3F00-$3FFF`) is inside the PPU. Every PPU address change is reported to `Mapper.PpuAddressChanged`.
This is how the MMC3 and the other boards that count A12 edges see the PPU address bus, including the dot-0 pattern
address blip.

**Debug access.** `Peek` reads without side effects, `DebugReadWithSideEffects` reads with them but clocks nothing, and `Poke`
writes RAM and cartridge RAM only. `IConsoleCore.Memory` (`Nes.Core.cs`) exposes the spaces "cpu", "ram", "save", "vram",
"oam", "palette" and "achievements" to the app's RAM search, scripts and achievements.

## CPU

- **Debug views through the shared interfaces.** Sprites (OAM, 64), both pattern tables with a palette choice, the four nametables with the scroll, palette RAM, the 2A03 channels with the expansion row and the mapper's expansion audio, and the memory spaces (cpu, ram, save, vram, oam, palette, prg, chr). Looking never changes the console; the mute and the waveform history are debug only (refused in hardcore mode and netplay). See [Viewers](../tools/viewers.md) and `docs/DEBUG.md`.
- **Style.** One `switch` on the opcode in `Cpu.Step`. A 256-entry addressing-mode table (`BuildModes`) gives each opcode
  its mode, and `GetAddr` makes the mode's bus accesses, dummy reads included. Read-modify-write instructions do the dummy
  write of the original value (`Rmw`). Each bus access is a full cycle, so timing follows from the access pattern.
- **All 256 opcodes.** This includes the unofficial ones (LAX, SAX, DCP/ISC etc., the NOP forms, LXA, XAA with
  `(A | $EE)`, LAS, AXS, TAS). SHA/SHX/SHY/TAS use the "& (H+1)" rule, and that term drops out when a DMA halted the CPU on
  the cycle just before the write (`StoreUnstable`). KIL opcodes jam the CPU, which then just repeats reads (`Jammed`).
- **Decimal mode.** ADC/SBC are binary only (2A03).
- **Interrupts.** See "Timing and scheduling". A DMC IRQ raised by the DMC fetch of a cycle is first seen at the end of the
  next cycle (`DmcIrqJustRaised`, `PollInterrupts`).
- **Reset.** Power-on clears A/X/Y/SP and sets P = `$24`. Reset runs the 6502's reset sequence: two reads, three stack
  reads with SP decrementing, then the vector.
- **Validation.** `NesTest nestest testroms/other/nestest.nes testroms/other/nestest.log` matches all 8991 log lines,
  cycle counts included (README). The blargg/bisqwit CPU suites (instr_test v3/v5, instr_timing, cpu_interrupts_v2, dummy
  reads/writes, exec space, cpu_reset, branch timing) all pass ([scoreboard](../../accuracy/scoreboard.md)).
  `NesTest debugtest` checks breakpoints and stepping against the nestest log.

## Video (PPU)

The PPU is dot-accurate. `Ppu.Step` advances exactly one dot. Rendering runs dot by dot (`RenderDot`): background fetches
in 2-dot accesses, the background shift registers, the 8 sprite output units with X down-counters in drawing/counting mode,
and sprite evaluation stepping OAMADDR as an 8-bit counter on every dot from 65 to 256. Details from the code:

- **Odd-frame skip.** On NTSC 2C02s, dot 339 jumps to 340 on odd frames while rendering is on. The skipped dot also changes
  where line-0 sprites start (`_sprSkipStart`).
- **Rendering-enable pipeline.** A `$2001` write reaches the fetch logic one dot later (`_rend1`) and the scroll counters a
  dot after that (`_rend2`). Greyscale and emphasis act on the output, two dots behind (`RecolorLastPixels`).
- **`$2006` and `$2007` are delayed.** The second `$2006` write updates V 3 dots later (`_vDelay`). `$2007` reads and writes
  go through a PPU DATA state machine that fires 6 dots after the register access (`RdDelay`, `WrDelay`). During rendering,
  a `$2007` write lands on the current fetch address with its low byte as data.
- **Open-bus latch with decay.** Each bit of the PPU's I/O latch decays to 0 if it was not refreshed for 36 frames
  (`DecayedLatch`).
- **Sprite details.** The overflow flag includes the hardware's diagonal-scan bug. OAM row corruption when rendering is
  turned off mid-line is modelled (`EmulateOamCorruption`, on by default). So are the OAMADDR >= 8 copy at render start,
  the `$2004` read buffer during rendering, and the `$2004` write during rendering (OAMADDR bumped by 4).
- **Power-on.** Palette RAM starts with the values from blargg's power_up_palette test. Secondary OAM starts at `$FF`
  (`PowerOnSecondaryOam`). The register warm-up after power-on (~29658 CPU cycles) is optional and off by default
  (`EmulateWarmup`).
- **RGB PPUs.** These use a fixed hardware palette. Emphasis forces channels to full instead of dimming. The 2C05 swaps
  `$2000`/`$2001` and returns an ID in `$2002` (`Ppu.Rgb.cs`, `ConsoleRevision.cs`).

Key registers (`Ppu.ReadRegister` / `WriteRegister`):

| Address | Name | Status | Notes |
|---|---|---|---|
| `$2000` | PPUCTRL | Implemented | Nametable bits go into T. Ignored during warm-up when warm-up is on |
| `$2001` | PPUMASK | Implemented | Two-stage enable pipeline. Emphasis R/G swapped on PAL/Dendy. Turning rendering off mid-frame seeds OAM corruption |
| `$2002` | PPUSTATUS | Implemented | A read on the vblank-set dot suppresses the flag. Sprite flags read cleared on pre-render dot 0. Low 5 bits are decayed open bus. 2C05 ID bits |
| `$2003` | OAMADDR | Implemented | |
| `$2004` | OAMDATA | Implemented | Byte 2 masked with `$E3`. Reads OAM buffer while rendering. Not readable on 2C02E and earlier and on RGB PPUs |
| `$2005` | PPUSCROLL | Implemented | Shared write toggle W |
| `$2006` | PPUADDR | Implemented | V updated 3 dots after the second write |
| `$2007` | PPUDATA | Implemented | Delayed state machine. Back-to-back reads ignored. Palette reads come straight back (2C02G+, 2C07), otherwise through the buffer |

## Audio (APU and expansion chips)

- **Clocking.** `Apu.Step` runs once per CPU cycle at the start of the cycle. The order is: frame counter, then
  length-counter writes taken (latched writes land in the next cycle, `LengthCounter.EndOfCycle`), then the four channels'
  timers, then the DMC. The frame counter counts CPU cycles since its last restart and compares against step tables. A
  `$4017` write restarts it 3 or 4 cycles later depending on the cycle's parity.
- **DMC.** Sample fetches go through the DMA unit (`StartDmcDma` / `StopDmcDma`). This includes the "implicit abort" of a
  1-byte non-looping sample, modelled on the early RP2A03G (`Apu.cs` remarks).
- **Mixer.** The non-linear 2A03 mix comes from lookup tables: `PulseTable[n] = 95.52 / (8128 / n + 100)` and
  `TndTable[n] = 163.67 / (24329 / n + 100)`. Expansion audio (`Mapper.ExpansionAudio`) is added in 2A03-mixer units every
  cycle when the board has it.
- **Output.** Mixed values are averaged over each output sample (a box filter at the CPU-to-output rate ratio). They then
  pass a 90 Hz first-order high-pass and a 14 kHz first-order low-pass, are scaled by 1.8, clamped to +/-1, and go into a
  16384-sample ring buffer (`EmitSample`). The 440 Hz high-pass is gone on purpose; the code comment cites the NESdev wiki.
  The host does the fine rate control (`Audio/RateResampler.cs`, cubic Hermite).
- **Region tables.** PAL uses its own noise and DMC period tables. Dendy uses the NTSC tables. The letterless RP2A03 has no
  tonal noise mode and noise period `$F` = 2046 (`Apu.cs`).

Expansion chips (`src/NesCore/Audio/`). Each is clocked per CPU cycle, and its mix level is documented in the class header:

| Chip | Boards | Notes from the code |
|---|---|---|
| VRC6 | 24, 26 | 2 pulses + sawtooth, `$9003` halt/frequency shift |
| VRC7 | 85 | YM2413-derived FM: 6 channels, 15 built-in patches + 1 custom. "Accurate-enough" integer model, one sample every 36 CPU cycles, no rhythm mode |
| FDS | FDS RAM adapter | 64-step wavetable, volume/mod envelopes, modulator, ~2 kHz low-pass |
| MMC5 | 5 | 2 pulses (no sweep, own ~240 Hz divider) + 8-bit PCM with IRQ |
| Namco 163 | 19 | Up to 8 wavetable channels, one updated every 15 CPU cycles, output = mean of active channels |
| Sunsoft 5B | 69 | YM2149-style PSG: 3 tones, noise, envelope |

## Cartridges, mappers and media

**Formats.** iNES 1.0 and NES 2.0 headers, including submappers, PRG-RAM/CHR-RAM sizes, the timing byte (Dendy = 3), the
Vs. PPU type and the default expansion device (byte 15). UNIF files are matched by board name (`Unif.TryMapBoard`). For
iNES 1.0 dumps, a game database (`GameDb.cs`, from MAME's NES software lists) keyed by the CRC32 of PRG+CHR fixes mapper,
submapper, mirroring, battery, PRG-RAM and region. NES 2.0 headers are trusted. Small CRC tables in `Cartridge.cs` fix known
bad headers and pick the MMC3 chip for test ROMs. The region also comes from the file-name tag (`(E)`, `(PAL)`) or the
`ForceRegion` setting.

**Supported mapper numbers** (`Mapper.CreateFor` and `Mappers/MapperRegistry.cs`):

| Family | Mapper numbers |
|---|---|
| NROM and discrete latches | 0, 2 (UxROM), 3 (CNROM), 7 (AxROM), 11, 13, 34, 66, 71, 77, 79, 87, 96, 113, 140, 144, 146, 180, 184, 232, 240; discrete boards 70, 72, 78, 86, 89, 92, 93, 94, 97, 152, 185 (`Discrete.cs`) |
| Nintendo MMC | 1 and 155 (MMC1), 105 (NES-EVENT), 4 (MMC3; sub 1 = MMC6, sub 3 = MC-ACC), 5 (MMC5 incl. vertical split and audio), 9/10 (MMC2/MMC4), 28 (Action 53) |
| MMC3 boards, clones and multicarts | 37, 45, 47, 118 (TxSROM), 119 (TQROM), 189, 191, 192, 194 (CHR-RAM variants), 205, 250 |
| Konami VRC | 21, 22, 23, 25 (VRC2/4), 24, 26 (VRC6), 73 (VRC3), 75, 151 (VRC1), 85 (VRC7), 547 (QTa adapter with the VRC5: QTRAM background banking, the kanji ROM and its JIS translation, `Mapper547.cs`) |
| Namco | 19 (163), 76, 88, 95, 154, 206 (108 family), 210 (175/340) |
| Bandai | 16, 153, 157 (Datach), 159 (FCG / LZ93D50, EEPROM), 188 (Karaoke Studio, with or without a song cartridge; the microphone unit at `$6000`) |
| Sunsoft | 67 (Sunsoft-3), 68 (Sunsoft-4 with option ROM), 69 (FME-7 / 5B); the discrete Sunsoft boards 89 and 93 are in the first row |
| Taito | 33, 48 (TC0190/0690), 80, 82, 207 (X1-005 / X1-017) |
| Irem, Jaleco, Tengen and others | 18 (Jaleco SS88006), 32 (Irem G-101), 65 (Irem H3001), 64 and 158 (Tengen RAMBO-1), 91, 133, 148, 193, 243, 246 |
| J.Y. Company | 90, 209, 211 (`JyCompany.cs`) |
| Multicarts | 15, 41, 46, 58, 61, 200, 201, 202, 203, 204, 212, 213, 225, 226, 227, 228, 229, 230, 231, 233, 235, 242 (`Discrete.cs` `MapperMulti`) |
| Vs. System | 99 |
| Special | 20 (FDS RAM adapter, `Mappers/Fds.cs`), NSF pseudo-board (`Nsf/NsfMapper.cs`) |

An unknown mapper number throws `NotSupportedException("Mapper N not supported")`; an unknown UNIF board likewise
(`Unif.cs`).

**MMC3 IRQ revisions.** The default is Sharp MMC3B/C behaviour. NES 2.0 submapper 4, database MMC3A entries and the MMC6
use the old MMC3A/NEC behaviour (README; `Submappers.cs`).

**Save types.** Battery PRG-RAM (`Mapper.SaveRam`), serial EEPROM for Bandai 16/159/157 (stored in the first bytes of
`SaveRam`), and FDS disk writes (saved as a `.fds.sav` sidecar, README). Boards without PRG-RAM return open bus at
`$6000-$7FFF` (`Cartridge.HasPrgRam` and the `NoPrgRamCrc` list).

**Input devices** (`InputDevices.cs`, `Zapper.cs`, `Controller.cs`, `Nes.Input.cs`): standard pads (4021 shift register),
NES Four Score and Famicom 4-player adapter, Zapper (light sensed from pixels the beam drew in the last 20 lines), Arkanoid
paddle (NES and Famicom), Power Pad / Family Trainer (sides A/B), the Bandai Hyper Shot (the Zapper in port 2 plus its
built-in controller on `$4016` D1, fed from player 1; NES 2.0 device 0x0A), the Jissen Mahjong controller (`JissenMahjong.cs`:
three rows of buttons selected by `$4016` D1-D2, read on `$4017` D1; NES 2.0 device 0x15; player 1's bindings drive it), and
the Famicom microphone bit (`$4016` bit 2), and on the expansion port (`FamicomDevices.cs`, from the NESdev wiki) the Family
Trainer mat (the Power Pad's matrix by the row `$4016` selects), the Oeka Kids tablet (an 18-bit report with its handshake on
`$4017` D2 / D3), the Konami Hyper Shot, the Exciting Boxing punching bag, the Party Tap and the Coconuts Pachinko controller
(its lever from the paddle). NES 2.0 byte 15 suggests a configuration (devices 0Dh-0Eh, 12h-14h, 16h, 17h for these).

**Datach Joint ROM System** (mapper 157, `Mapper016`, `I2cEeprom.cs`, `DatachBarcode.cs`): the unit's 24C02, Battle Rush's
X24C01 on the cartridge (NES 2.0 PRG-NVRAM 128 bytes; clocked by `$8000-$8003` D3; the two data outputs ANDed; stored after the
24C02 in the save), and the barcode reader on `$6000-$7FFF` D3: a swipe plays an EAN-13 or EAN-8 number's bars, one module
every 2500 CPU cycles between light quiet zones, 1 = light, 0 = a bar or no card. The apps' Input > Datach barcode window and
the Lua `barcode.swipe` start a swipe.

**Famicom 3D System** (`Nes.Glasses.cs`, `Systems/ShutterGlasses.cs`): the shutter glasses follow `$4016` bit 1 (0: the next
picture is the left eye's, 1: the right eye's, NESdev wiki "Famicom 3D System"). After each frame the picture is kept for the
eye selected while it was drawn; the glasses count as driven while the bit alternated within the last 30 frames, so a game in
its 2-D mode, or any other game, is untouched (the Family BASIC keyboard, which uses the same bit as its column select, never
counts). The core's own frames stay as the console sends them (movies, netplay and recordings); the hosts show the two eyes
through `IStereoCore` (anaglyph, one eye, side by side, cross-eye, a VR headset, Cardboard). Presentation only: the eye
pictures are not in save states.

## Firmware

The NES and Famicom need no BIOS. Only the Famicom Disk System does.

- **Built-in FDS BIOS.** This is BeamRacer's own 8 KB replacement for `$E000-$FFFF`, written in 6502 assembly
  (`src/NesCore/Fds/Bios/*.s`). It is assembled by `NesTest fdsbiostest build` into `Resources/fdsbios.bin` and embedded
  (`FdsBios.BuiltIn`). It was written from the NESdev wiki and black-box observation, without reading the original's code
  ([FDSBIOS.md](../../cleanroom/FDSBIOS.md)). It implements the documented calls and six undocumented entry points that
  games jump to (`$E3E7`, `$E68F`, `$E4F9`, `$E778`, `$E8DB`, `$EE24`). It keeps the original's documented quirks on
  purpose (dummy loads, VINTWait leaving I set, file-count side effects of WriteFile/AppendFile, `$00` at `$E000` for
  games' checksums). What it leaves out: the Nintendo logo and the licence ("kyodaku") screen and check. Its own boot screen
  reads "BEAMRACER DISK BIOS". One difference is intended: a file loaded to `$07F0`/`$17F0` that runs into zero page hangs
  the original but not this one.
- **Original BIOS optional.** `FdsBiosChoice` is Auto (the user's `disksys.rom` if found, else built-in), BuiltIn, or
  Original (disk games refuse to start without the file). `FdsBios.Extract` also accepts a `.nes` containing the BIOS.
- **Identity in states.** `FdsMapper._biosId` (0 = built-in, else the CRC32 of the user's file) is saved. Loading a state
  switches to that BIOS. If that BIOS is not available, the load is refused (`UseStateBios`), and the old state stays.

## Save states

- **Format.** `Nes.SaveState` serializes by reflection over every instance field of NesCore objects (`SaveState.cs`).
  `[NonState]` excludes caches, hooks and ROM arrays. The header holds the magic `"ENSS"`, version 2, the cartridge CRC32
  and a layout signature. The body is compressed.
- **Version 2.** The body starts with the field layout of the build that wrote it. Loading parses the whole body into a
  tree first, then copies values by field name: unknown fields are skipped, missing ones keep their power-on value, and
  number types are converted (`StateFormat.cs`). Renamed fields carry `[FormerName]`. Version 1 states load through the
  recovered layouts in `Resources/state-layouts-v1.txt.gz`.
- **Checks after loading.** `Nes.StateIsConsistent` requires a defined region, a PPU-clock lead within +/-64 master clocks,
  `PpuOffset` <= 16, PPU line numbers that match the region, and consistent APU and slowdown state. `AfterStateLoad`
  re-derives the non-state parts: clock split, revision traits, APU tables, mapper shortcuts.
- **What travels with a state.** Chip revisions (`CpuRevision`, `PpuRevision`), the lag counter, the slowdown-reduction
  level, and the FDS disk contents and BIOS identity. Vs. System DIPs, cheats and the input configuration are not saved.
- **Raw snapshots.** `SaveStateRaw` / `LoadStateRaw` use the same walker with no header or compression, for the app's
  rewind, run-ahead and netplay rollback. They do not include the frame buffer. `StateHash` is an FNV-1a hash of CPU,
  clocks, PPU registers, RAM, OAM, palette, VRAM and cartridge RAM, used for the netplay desync check.

## Testing

Commands (run with `dotnet run --project tools/NesTest -c Release -- <command>`; the test ROMs live in `testroms/`, which is
not in the repository). The results below are the ones stated in the repository:

| Command | What it checks | Stated result (source) |
|---|---|---|
| `testsuite` | 375 machine-checkable test ROM results incl. AccuracyCoin | `total 375 pass, 0 fail, 0 known` (BASELINE.md; README) |
| `accuracycoin testroms/accuracycoin/AccuracyCoin.nes --quiet` | AccuracyCoin (`tools/NesTest/AccuracyCoinTest.cs`) | `AccuracyCoin: 147/147 passed` (BASELINE.md; scoreboard.md) |
| `scoreboard` | All suites, with MesenCE 2.2.1 and TASVideos columns | 386 pass, 0 fail, 0 known fail, 130 manual (scoreboard.md) |
| `nestest` | CPU log compare | All 8991 lines incl. cycle counts (README) |
| `mappertest` | Mapper unit checks | `1454 checks passed, 0 failed` (BASELINE.md) |
| `revisiontest` | Every chip revision's distinguishing behaviour | `262 passed, 0 failed` (BASELINE.md) |
| `statetest`, `statecompat` | State round trip; old states load | PASS; `104 passed, 0 failed` (BASELINE.md) |
| `debugtest` | Debugger vs nestest log | `45 checks passed, 0 failed` (BASELINE.md) |
| `fdstest`, `fdsbiostest` | FDS adapter / built-in BIOS vs original (original only with `NES_FDS_BIOS`) | `fdstest`: `ALL PASS` (BASELINE.md) |
| `nsftest` | NSF/NSFe/NSF2 player | `all passed` (BASELINE.md) |
| `spritetest` | Sprite-limit removal | `all checks passed` (BASELINE.md) |
| `baseline check tools/NesTest/baselines/testroms.json` | RAM + picture hashes of 290 test ROMs at frames 600/1800/3000 | `290 same` (BASELINE.md) |
| `baseline check tools/NesTest/baselines/library.json` | Same over ~300 library games | `300 same` (BASELINE.md) |
| `baseline check tools/NesTest/baselines/nes-set.json` | No-Intro headered NES set, 1392 games | Recorded, and a second run gave 1392 same (commit `d76ba1d`) |
| `diff` | Frame-by-frame RAM and colour-index compare against MesenCE 2.2.1 | 519 of 642 library games identical for 3000 frames, the 123 others classified ([mesen-diff.md](../../accuracy/mesen-diff.md)) |
| `audiotest` | Expansion-chip pitch against datasheet formulas | (no stored summary line) |

The BASELINE.md figures were recorded before the clean-room rewrite (2026-12-18), as the target the rewrite had to match.
Re-runs are not recorded in the repository (unverified for the current build).

## Accuracy notes and known gaps

- **Vs. System is partial.** There is no per-game DIP database and no controller-swap or dual-system (two-board) handling
  (`VsSystem.cs` summary).
- **PlayChoice-10 runs the NES side only.** The INST-ROM and PROM are parsed but not used: no Z80 instruction-screen board
  (`Cartridge.Console.cs`, `InstRom` is `[NonState]` and has no other reference).
- **VRC7 is not die-accurate.** It is an "accurate-enough" OPLL model with no rhythm mode. Register-write delays and the
  `$E000` reset bit are ignored (`Audio/Vrc7Audio.cs`, README).
- **Some expansion-audio details are unverified.** Sunsoft 5B noise and envelope rates come from the YM2149 datasheet and
  are not checked against hardware. The MMC5 PCM IRQ is basic. The N163 multiplexing whine is not reproduced (README).
- **Datach barcode timing is measured, not documented.** The reader's polarity and speed come from swiping at the games
  (`DatachBarcode.cs`, [errata](../errata.md)); which numbers each game takes is not documented, and no number tried at Battle
  Rush's title screen changes it (unverified where that game reads cards).
- **NSF VT02.** The VT02 expansion flag is parsed (`NsfChips.Vt02`) but no VT02 sound is created (`Nsf/NsfMapper.cs`).
- **Some mapper numbers are not implemented,** for example 101, 129, 169, 245 and 249. A few known dumps with those headers
  are remapped by CRC (`Cartridge.cs`).
- **Back-to-back `$2007` writes (RMW) are unverified on hardware.** The pending write is landed early, so both happen
  (`Ppu.cs`; mesen-diff.md).
- **The stale background tile after a mid-line rendering re-enable is unverified on hardware** (`Ppu.cs`, `_tileAddr` comment).
- **Fixed CPU/PPU power-on alignment.** Hardware is random; the core is fixed (SPEC.md conventions).
- **Remaining MesenCE differences.** 123 games still differ from MesenCE 2.2.1. Most are MesenCE behaviours that AccuracyCoin
  shows to be wrong, or differences that hardware tests cannot decide. A short list is not yet explained (Rolling Thunder,
  Paperboy, 1943, Mendel Palace...). None of them is tied to a failing test on our side (mesen-diff.md).
- **Undocumented RGB PPU ID.** The 2C05-05's `$2002` ID is undocumented and left as open bus (`ConsoleRevision.cs`).

## Improvements on the original hardware

- **Record HD pack** ([HD packs](../tools/hd-packs.md#recording-a-pack)): the PPU's own HD capture (`Ppu.Hd.cs`) feeds
  `HdPackRecorder.FeedNes`, which writes the tile that shows at each pixel as a plain Mesen pack (`NesTest hdtiletest`).
- **Sprite limit removal.** `Ppu.RemoveSpriteLimit` draws up to 64 sprites per line. The overflow flag and timing still use
  the real 8 (`Ppu.cs`, `BuildExtraSprites`). HD packs can turn it on (`disableSpriteLimit`).
- **Reduce slowdown.** Off, Adaptive, or +25/50/100% of a frame's CPU time (`SlowdownReduction.cs`, `Nes.Slowdown.cs`). The
  extra time is given on the post-render line, only while the picture is on. The PPU, APU and mapper are held, so the
  picture, sound and raster IRQs are unchanged. It is blocked for netplay, movies, the TAS editor, hardcore achievements and
  the NSF player.
- **Built-in FDS BIOS.** Disk games run without the original `disksys.rom`, without the licence screen or logo check (see
  Firmware).
- **Selectable chip revisions.** 7 CPU and 21 PPU revisions, plus an optional "suggested revisions" choice per game
  (`ConsoleRevision.cs`).
- **Optional hardware warts.** The PPU warm-up (`EmulateWarmup`, off by default) and OAM corruption (`EmulateOamCorruption`,
  on by default) can be toggled.
- **Hooks for the app.** Debugger and script bus hooks cost nothing when unused (`IBusHooks`, `DbgWatch`). There are PPU
  hooks for frame end, input poll, sprite-0 and VRAM. The PPU can capture the 9-bit colour index for the composite video signal. HD
  pack capture is in `Ppu.Hd.cs`, and lag frames are counted (`Nes.Lag.cs`).
- **Layer switches.** `Ppu.View.cs`: one branch in `DrawPixel` after the sprite 0 hit is decided (`_viewEdit`, `[NonState]`) hides the BG or the sprites or puts one in front; the hit, overflow and the state are the hardware's. HD packs draw from their own capture and ignore a hidden BG (unverified with every pack).

## Variants

| Variant | Status | Notes |
|---|---|---|
| NES (NTSC) | Done | Default 2A03G + 2C02G behaviour |
| Famicom | Done | Same timing as the NTSC NES. Famicom 4-player adapter, microphone, Arkanoid (Famicom) and Family Trainer inputs |
| PAL NES | Done | 2A07/2C07: 16/5 dividers, 312 lines, PAL APU tables, DMA only on opcode fetch, OAM refresh in vblank |
| Dendy | Done | UA6527P/UA6538: ÷15 CPU, 312 lines, vblank at line 291, NTSC APU tables. Never chosen automatically, only suggested |
| Famicom Disk System | Done | RAM adapter, raw-stream drive model, wavetable audio, built-in or original BIOS. `$4023` sound gate missing |
| Vs. System | Partial | RGB PPUs incl. 2C05 swap and ID, coin/service/DIP inputs, mapper 99. No DIP database or dual-system boards |
| PlayChoice-10 | Partial | Games run on a 2C03 RGB palette. No Z80 menu/instruction side |
| NSF / NSFe / NSF2 player | Done | All expansion chips except VT02. NSF2 IRQ and non-returning init |
| Chip revisions | Done | CPU: RP2A03 (letterless), E, G, H, RP2A07, UA6527P. PPU: 2C02 letterless to H, 2C03B, 2C04-0001..0004, 2C05-01..05 and -99, 2C07, UA6538 |
