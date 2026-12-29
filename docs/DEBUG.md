# Debug viewers: the core interfaces

The debug viewers (sprites, tiles, background layers, palettes, sound channels, memory) should work for every system, not only the
NES. A viewer therefore reads a console through a small set of optional interfaces in `src/NesCore/Inspect` (namespace
`NesCore.Inspect`; not `Debug`, which would shadow `System.Diagnostics.Debug` inside `NesCore`). A core implements the interfaces
it has; a viewer asks `core is ISpriteInspector` and leaves the console out of its menu when the answer is no.

## The interfaces

| Interface | What it gives | Members |
|---|---|---|
| `IConsoleCore.Memory` (existing `MemorySpace`) | Memory regions: name, kind, size, base address; `Peek` / `PeekBlock` without side effects; `Poke` where the space allows it | the list the Lua, RAM search and achievements code already use |
| `ISpriteInspector` | The sprite table as it is now: position, size, tile, palette, bank, priority, flips; each entry rendered | `SpriteCount`, `GetSprite(i, out SpriteInfo)`, `RenderSprite(i, Span<uint>)` |
| `ITileInspector` | Tile sheets (for example both VRAM banks), rendered with a chosen palette | `TileSheetCount`, `GetTileSheet(i, out TileSheetInfo)`, `RenderTileSheet(i, palette, Span<uint>)` |
| `ILayerInspector` | Background layers: whole-map image, scroll, visible screen, window, attribute block and a note; the text for a map cell under the pointer | `LayerCount`, `GetLayer(i, out LayerInfo)`, `RenderLayer(i, Span<uint>)`, `DescribeMapPosition(i, x, y)` |
| `IPaletteInspector` | Palettes as RGB, with the raw stored value | `PaletteCount`, `ColorsPerPalette`, `PaletteName`, `PaletteColor`, `PaletteRawValue` |
| `ISoundInspector` | Sound channels: name, state in words, current level (per channel maximum), debug mute, waveform history (off until a viewer asks), the register text | `SoundChannelCount`, `SoundChannelMaxLevel(ch)`, `SoundChannelName`, `SoundChannelState`, `SoundChannelLevel`, `SoundChannelMuted`, `SetSoundChannelMuted`, `SetSoundHistory`, `SoundChannelHistory`, `SoundDescription` |

Images are 0xAARRGGBB, row-major, and sized by the info struct the viewer asked for first. A transparent sprite pixel is 0.

## Rules

- **Peeks and renders never change the console.** Reading the memory spaces or any image leaves the save state, the state hash
  and the picture as they were. No read side effects, no open-bus updates, no timers, no register writes. The Game Boy's
  `Memory` peeks are the ones that go through the same decoding as the bus without the effects. `NesTest inspecttest` compares
  the full save state before and after every read.
- **Read between frames, under the emulation lock.** A shared viewer refreshes once per presented frame (when a frame arrives;
  every 200 ms when none does, paused or stopped), never more than 10 to 30 times a second. Its whole refresh (`ViewerForm.SafeRefresh`) runs inside `lock (EmuLock)`, so no frame changes a size or a buffer between two
  reads (a sprite that changes size after `GetSprite` still renders into the span it was sized for: `RenderSprite` fills at most
  `dest.Length` pixels). The viewer copies into buffers it owns and keeps them: a refresh allocates nothing (the NES background
  render keeps its scratch on the PPU, `[NonState]`; the palette strip reuses its arrays while the palette size holds).
- **Index arguments are checked.** A negative index, or one past the count, throws `ArgumentOutOfRangeException` on every
  interface method (`inspecttest` checks both cores).
- **No cost when no viewer is open.** The cores do no inspection work on the frame path. `inspecttest` runs 300 frames with no
  viewer and checks that they allocate nothing.
- **What is shown is the state now.** A layer or sprite image is the console's current memory, not a record of the frame. A
  game that changes scroll, palettes or tiles inside a frame (dmg-acid2 changes its horizontal scroll on many scanlines) shows
  its end-of-frame state in the layer view. Viewers say so where it matters.
- **Mute is debug only.** `SetSoundChannelMuted` leaves a channel out of the mix the host plays. It changes no state, is not in
  a save state or a movie. `NesCore.Inspect.DebugMutes` holds the rules and is the only way a viewer sets one (through `EmulatorHost.SetDebugSoundMutes`
  on the desktop, and through the same rules in the Android debug screen's audio panel). A mute is refused while RetroAchievements
  hardcore mode or a netplay session applies (one notice per refused click), a netplay session starts with every mute cleared,
  and while hardcore mode is on every mute is cleared after each frame. A mute only ever applies to the core that is running: a
  viewer closing on another core unmutes its own core. Unmuting always works. The mute and the
  waveform history are `[NonState]` fields (a state load leaves them alone).
- **Writes are a viewer's, in their own space.** The NES's `vram` space is read-only, as it is on the main build; palette RAM and,
  where the cartridge's CHR is RAM, CHR have their own writable spaces. A region with a console address says so (the NES palette
  at `$3F00`); the viewers show the address.
- **Layer hide** (planned, per layer) follows the same rule: it changes only what is drawn into the picture, never timing or
  state, and is off in hardcore mode and netplay.
- **Indices** are the core's own: a palette index is the viewer's list of `IPaletteInspector` palettes (the same index a tile
  sheet and a sprite's `Palette` use); an out-of-range index throws `ArgumentOutOfRangeException`.

## Status

| System | Sprites | Tiles | Layers | Palettes | Sound + mute | Memory |
|---|---|---|---|---|---|---|
| Game Boy, Game Boy Color | done | done (both banks) | done (background and window; no per-layer hide yet) | done (colour RAM, or BGP/OBP0/OBP1) | done (4 channels, history, mute) | existing spaces (cpu, wram, hram, save, vram, oam) |
| NES | done (64 sprites) | done (both pattern tables, palette choice) | done (four nametables, scroll; no per-layer hide yet) | done (8 palettes, palette RAM) | done (2A03 channels, expansion row, master, history, mute) | existing spaces, plus prg and chr (cartridge) |
| Super NES | done (128 sprites, both sizes of OBSEL, name table) | done (VRAM at 2, 4 and 8 bpp: 14 sheets) | done (BG1-BG4 by mode, mode 7 1024x1024, EXTBG) | done (CGRAM as 16 palettes of 16) | done (DSP voices 1-8, history, mute) | existing spaces |
| Game Boy Advance | done (128 objects; affine objects drawn transformed, double size) | done (charblocks at 4 and 8 bpp, object VRAM: 11 sheets) | done (BG0-BG3 as text, rotation/scaling or bitmap by mode) | done (BG and OBJ palettes: 32 of 16) | done (Pulse 1-2, Wave, Noise, FIFO A/B, history, mute) | existing spaces |
| Mega Drive (Sega CD and 32X: the Mega Drive side, unverified) | done (80 sprites, link order) | done (VRAM: 4 sheets of 512 tiles) | done (Plane A, Plane B, window) | done (CRAM: 4 palettes) | done (YM2612 FM 1-6, PSG 1-4, history, mute) | existing spaces; CRAM and VSRAM writable, SRAM when the cartridge has it |
| Master System, Game Gear, SG-1000 | done (64 sprites in mode 4, 32 in TMS modes) | done (VRAM tiles or TMS pattern table) | done (the background) | done (CRAM, or the TMS9918A's 16 colours) | done (PSG 1-4; the YM2413 not listed) | existing spaces |
| PC Engine, SuperGrafx | done (64 per VDC) | done (per VDC: background tiles and sprite cells, 6 sheets) | done (each VDC's background map) | done (VCE: 16 BG and 16 sprite palettes) | done (PSG 1-6, history, mute; CD audio and ADPCM not listed) | existing spaces |
| The other cores | not yet | | | | | existing where the core has them |

The desktop Pattern, Nametable, Audio and Memory viewers read only these interfaces, so they work for every core that has them
(the Debug menu shows each one only for a running core that offers it). The NES keeps its own debugger, status
and code/data logger; the other systems with a CPU debug interface (below) get the processor debugger. On Android the Debug screen
reads the NES directly on the NES, and shows the shared viewers through these interfaces on the other systems
(`src/NesAndroid/Debug/InspectPanels.cs`) with the processor debugger (`src/NesAndroid/Debug/CpuDebugPanel.cs`).

## The processor debugger (`NesCore.Inspect.Cpu`)

A core whose processors can be debugged implements `ICpuDebugger`: `DebugCpus` lists one `DebugCpu` per processor, by the name
the window shows ("Main 65816", "SPC700", "SA-1", "ARM7TDMI", "SM83", "Main 68000", "Z80", "Sub 68000", "HuC6280", "6510",
"6502", "6507", "65SC02", "1541 drive"). A plugin core (the Atari systems) offers it through `PluginConsoleCore.Inner`; the hosts
find it with `CpuDebugOwner.DebuggerOf(core)`. Two optional interfaces add the extras: `ICodeDataMap` (`CdlRomLength`,
`CdlOffsetOf(cpu, address)`: the ROM offset an address maps to now, or -1) for the code/data logger, and `IDebugRaster`
(`DebugFrame`, `DebugScanline`) for the Frame and Scanline steps.

| Type | What it is |
|---|---|
| `DebugCpu` | One processor: `Name`, `Disassembler` and `DisasmMode` (the 65816's M/X/E bits, the ARM7's Thumb bit), `AddressBits`, `RegisterNames` / `GetRegister` / `RegisterDigits`, `Pc`, `StackPointer`, `Cycles`, `FlagsText`, a side-effect-free `Peek`, `Disassemble(address)`. `DebugCpuOf` builds one from functions, so a core adds a processor in a few lines (`*.Debug.cs`). |
| `CpuDebugHook` | Set on a processor while a session is open (`[NonState]`, null otherwise). The processor calls `Debug?.Exec(pc)` before each instruction and, only when a read or write breakpoint is set (`WatchesAccess`), `Access(address, value, write)` from its memory funnels. It holds the processor's breakpoints and its step mode (into, over, out, to an address; over and out use the disassembler's `DisasmFlow.Call` / `Return`). |
| `CpuDebugSession` | Every processor of one console. A stop parks the emulation thread inside the frame with `Monitor.Wait` on the host's `EmuLock`, so the UI and the viewers read the console while it is stopped; `Continue`, `StepInto`, `StepOver`, `StepOut`, `RunTo` and `RequestBreak` resume or stop it; `Release` removes every hook. `StartTrace` logs every instruction (processor, address, text, registers) to a file and keeps the newest 2000 lines. |
| `CpuBreakpoint` | Exec, read or write, over an address range, enabled or not, with a `DebugCondition`, a hit count (`BreakAfter`) and a log message (`SetLogMessage`: `{expr}`, `{expr:D}`, `{expr:X4}`; a logpoint never stops, it adds a line to the session's log). An exec breakpoint stops before its instruction; a read or write breakpoint stops at the next instruction boundary after the access. |
| `CodeDataLog` | One flag byte per ROM byte (code, data, jump target, subroutine entry), filled by the hooks through the core's `ICodeDataMap` while `Logging`; `Save` / `Load` write and read the `BRCDL` file (docs/site/tools/debugger.md). The session's `StartCdl` / `StopCdl` own it; it makes `WatchesAccess` true so data reads reach the hook. |
| `CpuTraceFilter` | What the trace keeps: one processor or all, an address range, a condition (`Parse` checks the text). |
| `DebugCondition` | A C-like expression over the processor's registers by name, numbers (`$FF`, `0xFF`, `255`), `[address]` (a byte through `Peek`) and the operators `! ~ - * / % + - << >> < <= > >= == != & ^ \| && \|\|`. An unknown register makes it false. |
| `IDisassembler` | One per instruction set, shared by every core that has it: `Disasm6502` (NMOS 6502, 65C02, HuC6280), `Disasm65816`, `DisasmSpc700`, `DisasmZ80`, `DisasmSm83`, `Disasm68000`, `DisasmArm7` (ARM and Thumb). `Decode(code, pc, mode)` gives the length, the text, the flow (jump, call, return, conditional) and the target. |

Rules:

- **No cost without a session.** With the window closed every hook is null: the processors pay one null test per instruction
  and per memory access. `NesTest consolebench --no-input` with the debugger closed, main against this branch on a shared, busy
  machine (2026-12-28): Atari 2600 River Raid 885 / 904 fps, Atari 7800 Galaga 1270 / 1301, Lynx California Games 731 / 707,
  PC Engine Blazing Lazers 781 / 788 (eight runs each), Game Boy Tetris 612 / 600: the same within the noise, which was large
  (one build gave 400 to 1043 fps from run to run).
- **Watches see what the processor's own funnel sees.** On the SM83 and the SPC700 the funnel also carries the instruction fetches,
  so a read breakpoint on code fires on its fetch; on the 65816, 68000, ARM7, Z80 and HuC6280 the opcode fetches do not go through the
  watch. The HuC6280's addresses are logical (as the program sees them through the MPRs).
- **The host keeps a stop consistent.** Rewind and run-ahead are off while a session is open (their re-run frames would stop at
  breakpoints); a state load or a reset resumes the parked thread first and keeps the session; a game change, hardcore mode, a
  netplay session and closing the app release it. A save state taken while stopped is taken at an instruction boundary, and a
  processor fetches its opcode only after `Exec` returns, so a state loaded while parked runs on correctly.
- **Not yet:** the processors of the other cores (the V810, Jaguar RISC, x86, the 32X's SH-2s, the Super FX, the Pokémon mini
  and Game & Watch processors), a code/data logger on the Commodore machines, the Atari 7800, 5200, 8-bit and Lynx and the Sega
  CD, user labels, and breaking on an interrupt. The window offers hit counts, logpoints and symbol files.

## Debugging from an IDE (`NesEmu.DebugServer`, `NesCore.Inspect.Source`, `NesCore.Inspect.Strict`)

Tutorial: [Debugging from an IDE](site/tools/ide-debugging.md).

| Type | What it is |
|---|---|
| `DebugTarget` (Host) | One debugger as the servers see it: processors, memory regions, symbols, stop state and cause, continue / pause / step (into, over, out, until a predicate), breakpoints with conditions, hit counts and a ROM offset, memory writes, an `ICpuObserver`. `NesTarget` wraps the NES's `Debugger` (stops by returning from `RunFrame`; the host idles); `CpuSessionTarget` wraps the host's `CpuDebugSession`, which the window, the servers and strict mode share (`OpenCpuDebug` counts its users; `CloseCpuDebug(session)` gives one back). |
| `DapSession`, `DapStream` | The Debug Adapter Protocol: Content-Length framing (16 MiB cap), requests on the connection's thread, a watch thread for stops, another game, refusals (hardcore, netplay end the session) and strict warnings. Source-line steps run inside the debugger (`StepUntil`), not as a round trip per instruction. |
| `GdbSession`, `GdbArch` | The GDB remote serial protocol: packets and checksums, acks and no-ack mode, the interrupt byte, the target description per processor (GDB's `arm`, `m68k`, `z80` features; descriptions of our own for the rest), registers, memory, Z0-Z4, c / s / vCont, monitor commands. |
| `LoopbackServer` | A TCP listener on `IPAddress.Loopback` only, one client at a time. |
| `IDebugHost` | What the servers need from the app; `EmulatorHost.DebugServer.cs` gives it, the tests give their own. |
| `SourceMap`, `SourceMapLoader` | Lines (file, line, address, size, ROM offset) and symbols; `AddressesFor(file, line)`, `EntryAt(address, romOffset)`, `FunctionAt`. Readers: `Ld65DbgReader`, `ElfImage` + `DwarfLineReader` (DWARF 2-5 line programs, our own), `SymbolTextReaders` (RGBDS / WLA-DX / asar / bass `.sym`, RGBDS `.map`, SDCC `.noi` / `.cdb`). Damaged files throw `InvalidDataException`; the loader turns that into a warning. |
| `IRomMapping` | A core's ROM offset of an address now (NES through the mapper, Game Boy through the MBC): bank-aware line breakpoints. |
| `StackWalker` | A guessed call stack: return addresses on the stack (per ISA) that follow a call instruction. Every frame but the first is marked guessed. |
| `ICpuObserver`, `StrictMonitor`, `StrictRules`, `IStrictHardware` | Strict-hardware mode: an observer on the debugger's hooks sees every instruction and access (only while on); per-core rules in `*.Strict.cs` (NES, Game Boy, Super NES, GBA, Mega Drive, Master System; the other systems get undefined-opcode checks only). `StrictLog` keeps each warning once (5000 at most) with its count. |
| `CycleProfiler` | Clocks per instruction address (and ROM offset), grouped by function from the symbols. |

Rules: the servers are off by default, listen on 127.0.0.1 only, and are refused in hardcore mode and netplay (`DebugRefusal`;
the frame loop stops them when either starts). Strict mode and the profiler change nothing in the emulation; with them off no
observer is set and the hooks cost what they cost before. The Android app has no servers (its `EmulatorHost` is its own and has
no network debug surface); the symbol, strict and profiler code in NesCore would run there.

The chip debugger (Debug > Chip Debugger, `src/NesEmu/ChipStudio`) does not use these interfaces: it listens to the sound chip
class itself. Each core's chip class has a `WriteSink` (`NesCore.ChipStudio.IChipWriteSink`, not state, a null check when no
debugger is attached) told every register write; the NES has `Nes.SoundWriteSink`, told every CPU write, which
`MusicCore.Studio.LiveChips` narrows to the 2A03 and the board's expansion chip. Its mute, solo and scopes act on a standalone
copy of the chip playing a capture (`SoundChip`), never on the game. See [the chip studio tutorial](site/tools/chip-studio.md).

## Tests

`NesTest idedebugtest` (from the repository root): the DAP server over a socket on `tools/NesTest/fixtures/ide/ide.s` with its
hand-made `ide.dbg` (initialize, attach, line, function, data, conditional and hit-count breakpoints, stack, scopes, variables,
setVariable, next / stepIn / stepOut, readMemory, writeMemory, evaluate, disassemble, pause, the hardcore and netplay refusals);
the GDB server on a Mega Drive program (checksums, acks, qSupported, qXfer, g/G/p/P, m/M/X, Z0/z0, Z2, c, s, the interrupt,
monitor, detach); the symbol readers; the ELF/DWARF reader on `arm-dwarf4.elf` and `m68k-dwarf5.elf`, built by the test itself
(`idedebugtest --write-fixtures`) and fuzzed by cutting and flipping bytes; strict mode on `strict.s` and a Mega Drive program;
the profiler's clocks against the 6502's documented instruction times.


`NesTest inspecttest [--root <folder with testroms/>]` (run from the repository root, or pass `--root`): the NES checks (the
per-read side-effect check on both NES test ROMs, the viewer images against the hashes main's viewer code gave for two ROMs,
the mute, the history and the allocation check on nestest), the host's hardcore and netplay mute rules on both cores, the Game Boy
checks above, the two fixed scenes in `tools/NesTest/fixtures/gb/inspect-scene.s` (DMG) and `inspect-scene-cgb.s` (Color), whose
background, window and sprite pixels must equal their picture exactly, and dmg-acid2 / cgb-acid2 sprite decoding.
