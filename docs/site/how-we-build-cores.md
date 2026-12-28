# How we build cores

[All platforms](index.md) · core pages: [NES](cores/nes.md) · [Game Boy](cores/gb.md) · [Super NES](cores/snes.md) ·
[GBA](cores/gba.md) · [Sega 8-bit](cores/sega8.md) · [Mega Drive / 32X](cores/md.md) · [PC Engine](cores/pce.md)

Every BeamRacer core follows the same method: write it clean-room from public hardware documentation, prove the CPU
instruction by instruction, schedule the chips on the console's own clock, treat states and files as untrusted input, and
measure every change against test ROMs and whole game sets. The per-core pages give the details with file paths. This page
covers what the cores share and where they differ.

## 1. Clean room

BeamRacer is MIT-licensed. An earlier version of the NES core contained code modelled on Mesen 2 (GPL-3.0). That code was
removed and written again clean-room, and every later core was clean-room from the start:

1. A **specification** is written from public documentation only: hardware wikis, data sheets, test ROM sources and
   documented behaviour. It says what each part must do, what results it must match, and which tests prove it. It contains no
   code from another emulator. The specifications are in [docs/cleanroom](../cleanroom/), for example
   [SPEC.md](../cleanroom/SPEC.md) (NES), [GBCORE.md](../cleanroom/GBCORE.md), [SNESCORE.md](../cleanroom/SNESCORE.md),
   [GBACORE.md](../cleanroom/GBACORE.md), [SMSCORE.md](../cleanroom/SMSCORE.md), [MDCORE.md](../cleanroom/MDCORE.md) and
   [32X.md](../cleanroom/32X.md).
2. The **implementation** is written from the specification by someone who has not seen the original code.
3. Where the original firmware is copyrighted, BeamRacer ships **its own replacement**: the FDS BIOS, the Game Boy boot
   programs, the GBA BIOS, the 32X boot ROMs and the Super NES sound boot program are new programs written from the documented
   behaviour, and the Super NES DSP-1, DSP-2 and ST010 programs are replaced by computing each command. The notes record which
   quirks of the original they keep, and why.
4. Each specification ends with its **sources**, so anyone can check that nothing else was used.

## 2. A core is a set of chips on a bus

Each chip is its own class: CPU, video, sound, timers, DMA, cartridge hardware. A console class wires them together and owns
the clock. The console class implements `NesCore.Systems.IConsoleCore`, the interface the system-neutral services use
(rewind, run-ahead, netplay, movies, RAM search, achievements, pacing). It is described in
[ARCHITECTURE.md](../ARCHITECTURE.md#consoles-and-the-core-interface).

| Core | Console class | CPUs | Project |
|---|---|---|---|
| NES / Famicom | `NesCore.Nes` | 2A03 (6502 without decimal mode) | `src/NesCore` |
| Game Boy / Color | `GbCore.GameBoy` | SM83 | `src/GbCore` |
| Super NES | `SnesCore.Snes` | 65C816, SPC700 | `src/SnesCore` |
| Game Boy Advance | `GbaCore.Gba` | ARM7TDMI | `src/GbaCore` |
| SG-1000 / Master System / Game Gear | `SmsCore.Sms` | Z80 (`src/Z80Core`) | `src/SmsCore` |
| Mega Drive / Genesis / 32X | `MdCore.Md` | 68000 (`src/M68kCore`), Z80, two SH-2s (`src/Sh2Core`) | `src/MdCore` |
| PC Engine / TurboGrafx-16 / SuperGrafx | `PceCore.Pce` | HuC6280 (its own class in `src/PceCore`) | `src/PceCore` |

CPU cores that more than one console needs are projects of their own with a small bus interface and no other dependencies:
`Mos6502Core` (`IMos6502Bus`) serves the Atari consoles and computers and the Commodore machines, `Z80Core` (`IZ80Bus`) the Sega
8-bit consoles, the Mega Drive and the MSX, `M68kCore` (`IM68kBus`) the Mega Drive, the Sega CD's sub CPU and the Jaguar,
`Sh2Core` (`ISh2Bus`) the 32X and `X86Core` (`IX86Bus`) the FM Towns. Chips are shared by project reference: the Mega Drive
uses the Sega 8-bit core's SN76489, the MSX its TMS9918A and YM2413, the FM Towns the Mega Drive's YM2612.

### Where the cores hook together

Drawn by `NesTest diagrams` from [`diagrams/hooks-cpus.txt`](diagrams/hooks-cpus.txt),
[`hooks-chips.txt`](diagrams/hooks-chips.txt) and [`hooks-features.txt`](diagrams/hooks-features.txt); the code each was
read from is listed under it. Each core's own diagram is at the top of its page.

![Shared CPU cores and media readers: which platform runs the 6502, Z80, 68000, SH-2 and 80386 cores, the CD image layer, MediaBay and the KryoFlux reader](img/diagrams/hooks-cpus.png)

![Shared sound and video chips: the SN76489, TMS9918A and YM2413 of the Sega 8-bit core, the YM2612 of the Mega Drive core, POKEY and the TIA of the Atari core, and the platforms that use them](img/diagrams/hooks-chips.png)

![Host features by platform: netplay, achievements, enhancements, 3-D eyes, firmware choice, graphics and sound viewers, Lua and the libretro cores](img/diagrams/hooks-features.png)

How the app and a core meet, for one frame and for the time-travel features, is drawn on [the app page](app.md#how-it-fits-together).

## 3. Validating a CPU

A CPU is finished when it agrees with the hardware on every instruction, not when games start to boot.

- **Single-step tests.** For most CPUs a public set of JSON test vectors gives the registers and memory before and after
  one instruction, with every bus cycle. `NesTest` runs them all.

  | CPU | Command | Result stated in the repository |
  |---|---|---|
  | 65C816 | `snestest --part cpu` | 5,080,136 of 5,080,400; the rest is the emulation-mode (dp,X) page wrap, where the core follows a hardware note |
  | SPC700 | `snestest --part spc` | all pass |
  | ARM7TDMI | `gbatest --part cpu` | about 2.25 million cases; 14,288 differ, all in the multiply carry flag |
  | Z80 | `z80test` | 1,604,000 of 1,604,000; ZEXDOC and ZEXALL pass |
  | 68000 | `m68ktest` | 1,000,057 of 1,000,060 (3 allowed exceptions) |
  | SH-2 | `sh2test` | the SH-4 single-step data for the shared instructions plus hand-written cases (no total stated) |

- **Trace logs.** The NES 2A03 matches all 8991 lines of the `nestest` log, cycle counts included (`NesTest nestest`).
- **Test ROMs** for the cases the vectors do not cover: interrupts, timing against other chips, undocumented opcodes. These
  are blargg, kevtris, Mooneye, gilyon, krom, jsmolka, FuzzARM, ARMWrestler and others.

## 4. Time: one master clock per console

Each core counts time in the console's own unit, and every chip is driven from it. How the chips interleave differs by core.
The choice depends on how finely the hardware's behaviour depends on timing and on what the test suites demand.

| Core | Unit | How the chips interleave | Where a frame ends |
|---|---|---|---|
| NES | Master clock, 21.477 MHz (NTSC); 12 per CPU cycle (PAL 16, Dendy 15) | **Lockstep per bus access.** Every CPU access is one cycle. The PPU is caught up dot by dot on both sides of the access, with the cycle split unevenly around it (read 5/7, write 7/5 clocks on NTSC). The APU and the mapper tick once per cycle. DMA takes over the CPU's read cycles. | When the PPU's frame counter goes up at the start of vblank |
| Game Boy | M-cycle (4 dots, 2 at CGB double speed) | **Lockstep per M-cycle.** Every CPU memory access or internal cycle first ticks the rest of the console one M-cycle: OAM DMA, timer, the PPU dot by dot, APU, cartridge clock. No scheduler, no catch-up. | Start of VBlank, or after 70224 dots with the LCD off |
| Super NES | Master clock, 21.477 MHz | **Lockstep for the CPU**, which adds 6, 8 or 12 clocks per access by address (FastROM through MEMSEL). Fixed per-line events run as the H position passes them: HDMA setup, DRAM refresh (+40 clocks), the line render, HDMA. The SPC700 and DSP are **caught up** by clock ratio on port access, every line and at frame end. | Start of vertical blank |
| GBA | CPU cycle, 16.78 MHz | **Event table between instructions.** Every access adds 1 cycle plus its region's wait states. Six events (PPU line phases, four timer overflows, the audio sample) run earliest first between instructions. Timers are lazy; sound catches up on register access; DMA runs to completion between instructions. | V-blank start at line 160 |
| Sega 8-bit | Z80 T-state | **Catch-up by line events.** The Z80 runs instruction by instruction, advancing time before each bus access. The VDP is caught up every 228-cycle line and on any VDP port access mid-instruction, and draws a line at a time. The H counter is computed within the line. The PSG and FM chip catch up on write. | Start of the first bottom-border line |
| Mega Drive | Master clock, 53.69 MHz (NTSC), 3420 per line | **The 68000 sets the pace**, one instruction at a time, against two events per line (picture start: render or V interrupt; line end: Z80, DMA and 32X catch-up). The Z80 (master / 15) and the sound chips also catch up when the 68000 touches what they share. With a 32X the 68000 runs in quarter-line slices, then both SH-2s (master x 3/7) catch up in turns of 32 states, and also before any 68000 access to the 32X. | First blank line (V interrupt) |
| PC Engine | Master clock, 21.477 MHz; 1365 per line, 3 (7.16 MHz) or 12 (1.79 MHz) per CPU cycle | **The HuC6280 sets the pace**, one instruction (or block-transfer byte) at a time, against events per line (line start, display start: render; display end: raster and vertical blank interrupts). The timer counts in master clocks; the PSG catches up on write and at frame end. | After the last line of the VCE's frame (262 or 263) |

What this buys and costs:

- **Lockstep** (NES, Game Boy) reproduces mid-scanline effects and bus-level races exactly; that is what the NES and Game Boy
  test suites check. It costs one call per cycle, so those paths are written to the hot-path rules below.
- **Line rendering** (Super NES, GBA, Sega 8-bit, Mega Drive) draws a whole line from the register state at one moment.
  Mid-line register changes show from the next line; each core lists this under known issues. The events that games time
  against (H and V interrupts, counters, DMA slots) still run at their exact clocks.
- **Catch-up** keeps a slower or separate processor (SPC700, Z80, SH-2s, sound chips) exact at every point where the main CPU
  can observe it, without stepping it in lockstep.

### Regions

The clock unit stays the same and the divisors and line counts change: the NES PAL (16 clocks per CPU cycle, 312 lines) and
Dendy (15 clocks, 312 lines, NTSC sound tables), the Super NES PAL master clock (21.281 MHz), the Master System and Mega Drive
PAL (313 lines). Frame rates are exact rationals, and hosts pace at them through `HostRate` (NES 60.0988 / 50.007 Hz,
Game Boy and GBA 59.7275 Hz, Sega 8-bit and Mega Drive 59.9227 / 49.7015 Hz).

## 5. Buses and address decoding

Every core decodes addresses with plain code, by range or by the top address bits. Regions that bank-switch go through page
tables that are rebuilt when a bank register changes and after a state load.

| Core | Decoding | Open bus | Wait states / bus sharing | DMA |
|---|---|---|---|---|
| NES | `Nes.ReadBus` / `WriteBus` by range; the cartridge owns $4020-$FFFF and the PPU's pattern and name tables, and sees every PPU address change (A12 counters) | External open bus and the 2A03's internal bus tracked separately; PPU open bus with decay | None; every access is one cycle | OAM and DMC DMA on CPU read cycles, with their halt and alignment cycles |
| Game Boy | One range chain (`GameBoy.Bus.cs`) | Not a last-value bus: unmapped reads give FFh | VRAM and OAM blocked in the PPU modes that own them; OAM DMA conflicts modelled per bus | OAM DMA per M-cycle; CGB general and HBlank VRAM DMA |
| Super NES | `Snes.ReadBus` / `WriteBus`; the cartridge is a 4 KiB page table over 24 bits (LoROM, HiROM, ExHiROM) | CPU MDR; separate PPU1 / PPU2 latches | 6, 8 or 12 master clocks by address and MEMSEL | General DMA and HDMA, eight channels |
| GBA | Address bits 24-31 | Last fetched opcode, by PC region; DMA latch; BIOS read protection | Per region from WAITCNT, sequential vs non-sequential, an approximate prefetch buffer | Four channels, run to completion |
| Sega 8-bit | `Sms.Read` / `Write`; cartridge through 1 KB pages rebuilt from the bank registers | None: FFh | None | None |
| Mega Drive | 24-bit decoder (`Md.Read16` etc.) | Only the A11100h read | None for ROM, RAM, I/O; the 68000 waits for 68000-bus DMA, a full VDP FIFO (access slots per line) and Z80 bank-window accesses | VDP DMA: 68000 bus, fill, copy |

## 6. Hardware registers

Registers are modelled as the chip's own state, not as a memory array with side effects bolted on:

- A write goes through a `switch` on the register number and updates the fields the chip uses. A read computes its value
  from those fields, with the unused bits the hardware returns (the GBA keeps a `ReadMask` table; the Game Boy returns 1s
  for unused bits and for CGB registers in DMG mode).
- **Delays the hardware has are kept.** On the NES, `$2006` updates the VRAM address 3 dots later and `$2007` acts 6 dots
  later; `$2001` goes through a two-stage pipeline; APU length-counter writes land in the next cycle.
- Counters that run on their own (timers, H/V counters, the GBA's timers) are computed when read, from a start stamp and the
  current clock, rather than ticked every cycle.
- Each core page has a table of its key registers and what is implemented.

## 7. Save states

States are the base of rewind, run-ahead, rollback netplay and movies, so they must be complete, deterministic and safe.

- **Every emulated field is saved by default.** A reflection walker visits the object graph and saves every instance field
  unless it is marked `[NonState]` (caches, buffers rebuilt on load, host hooks). The NES uses `StateSerializer`
  (`src/NesCore/SaveState.cs`); the newer cores use the shared `StateSnapshot`. A new field cannot be forgotten.
- **Versioned layouts.** A state starts with a magic and version (`ENSS`, `GBSS`, `SNSS`, `GBAS`, `SMSS`, `MDDS` / `M2XS`,
  plugins `BRPS`), the ROM's CRC-32 and a layout signature. The NES stores the writing build's field layout inside the state
  and matches fields by name. States from older builds therefore load: unknown fields are skipped, missing ones keep their
  power-on value, changed number types are converted, and renamed fields carry `[FormerName]`
  ([STYLE.md](../STYLE.md#save-states)).
- **Consistency checks and refusal.** Every load is validated before the running game is touched. Sizes are capped, every
  value the core will use as an index is range-checked (`StateIsConsistent`), and on any failure the previous state is
  restored. A state of another game, another model or a damaged file is refused with a message. States come from files and
  netplay peers, so they are untrusted input.
- **Firmware identity travels with the state.** The GBA BIOS, the FDS BIOS and the 32X boot ROMs are named in the state (0 =
  built-in, else the CRC-32 of the user's file). Loading a state made with another one switches to it or refuses with the
  file's name. Another BIOS at the same addresses would crash a game that was inside BIOS code.
- **Raw snapshots** (same serializer, no header or compression) serve rewind, run-ahead and rollback, where speed matters.

## 8. Determinism

The same state and the same input must give the same frames, samples and next state, on any PC or phone. Rewind,
run-ahead, rollback netplay, movies and the regression baselines depend on it. Cores therefore:

- keep every input to emulation in the state: chosen-at-load options (region, model), random seeds, clocks such as the
  Game Boy MBC3 and GBA real-time clocks (which run on emulated time);
- power on in a fixed state (the Sega 8-bit core sets fixed Z80 registers; the NES fixes the CPU/PPU alignment, which is random
  on hardware);
- avoid floating-point that can differ by CPU in emulation paths. The DSP-1 sine table is built with + - * / only, so it is the
  same on every machine;
- treat speculation (run-ahead, rollback) as a normal frame for state purposes: only output may be skipped.

`NesTest statetest`, `rewindtest`, `runaheadtest`, `rollbacktest` and `coretest` check this. `coretest` runs the shared
services on a small test console and then on each real core.

## 9. Testing

| Layer | What | Commands |
|---|---|---|
| CPU | Single-step vectors, trace logs | `nestest`, `snestest --part cpu/spc`, `gbatest --part cpu`, `z80test`, `m68ktest`, `sh2test` |
| Chips | Test ROM suites, chip unit tests | `testsuite` (375 NES results), `accuracycoin` (147/147), `gbtest`, `gbatest`, `snestest --part roms`, `smstest`, `mdtest`, `ym2612test`, `audiotest`, `mappertest`, `sneschips` |
| Firmware replacements | The built-in program against the documented results and, where available, A/B against the original | `fdsbiostest`, `gbboot`, `gbatest --part bios`, `marsboot` |
| Services on every core | Rewind, run-ahead, rollback, movies, RAM search, achievements, pacing | `coretest`, `plugintest` |
| Regression | RAM and picture hashes at frames 600 / 1800 / 3000 for whole sets | `baseline check tools/NesTest/baselines/<set>.json` |
| Compatibility | 60 s of every game with scripted input; load errors, crashes, hangs, blank or frozen pictures, bad audio | `compat`, `snessweep`, `gbatest --part library` (all with `--json` for this site) |
| Hidden layers | Per-frame layer reports in the cores: sprites cut out by a layer behind them, sprite layers that never reach the screen, background layers switched on that never draw; a log of the rarely used priority modes games set ([the hidden-layer check](layercheck.md)) | `layertest` (about 80 s: the rules, the SuperGrafx regression and one game of every covered set), and the sweeps above (on by default) |
| Differential | Frame-by-frame comparison with another emulator (NES, MesenCE) | `diff` ([mesen-diff.md](../accuracy/mesen-diff.md)) |
| Robustness | Mutation fuzzing of every file and packet parser; leak checks | `fuzz`, `leaktest` |

The NES scoreboard ([docs/accuracy/scoreboard.md](../accuracy/scoreboard.md)) lists every test ROM against MesenCE and the
TASVideos accuracy table. A change to a core is done when its suites and baselines are unchanged or better
([STYLE.md](../STYLE.md#tests)). Test runs are bounded (at most 8 worker threads, below-normal priority, a memory cap), and
no test drives the real display.

## 10. Performance

The CPU, video, sound and bus paths run millions of times a second. The rules ([STYLE.md](../STYLE.md#hot-paths)):

- no allocation, LINQ, `foreach` over interfaces, exceptions or locks per cycle, dot, scanline or sample;
- mappers are virtual by design; other virtual calls are avoided;
- page tables for banked memory (Super NES, Sega 8-bit) are rebuilt on bank writes, not looked up per access;
- debugger, cheat, Lua and HD-pack hooks are a single null check when unused (NES `IBusHooks`, `Nes.AttachDebugger`);
- line renderers where the hardware allows it (section 4);
- raw snapshots for rewind and rollback (an NES snapshot is about 15 KB and 0.05 ms).

`NesTest frames`, `mdbench`, `consolebench` and `runaheadtest` measure speed before and after a change.

## 11. Bringing up a new core

1. Write the clean-room specification and its source list (`docs/cleanroom/<CORE>.md`).
2. Build the CPU against its single-step tests until they pass, then the other chips against their test ROMs.
3. Implement `IConsoleCore` (states, memory spaces, input layout, audio). Run `coretest` on it.
4. Add the system to the hosts (file detection, library folder, input, display options and frame, netplay id, achievements
   console id).
5. Sweep the game set (`compat --json`), record a baseline, fix what the sweep finds.
6. Update this site: `docs/site/data/platforms/<id>.json`, the compat data, a core page, then `NesTest docsite`
   ([CONTRIBUTING](CONTRIBUTING.md)).

A platform can also come from outside the repository as a plugin: see the [SDK guide](sdk.md).
