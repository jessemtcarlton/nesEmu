# Debugging from an IDE

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

BeamRacer can be the debug target of an IDE: VS Code (and any other Debug Adapter Protocol client), and GDB with everything
built on it (Visual Studio's GDB attach, CLion, Ghidra's and IDA's GDB debuggers). You set breakpoints on your source lines, step
by line or by instruction, look at registers, memory and the call stack, and read the game's own warnings about things real
hardware punishes. The servers are desktop only; the Android app has strict-hardware mode and the profiler (see
[Android](#android-strict-mode-and-the-profiler)) but no debug servers.

Code: `src/BeamRacer.Host/DebugServer/` (the two servers), `src/BeamRacer.Host/EmulatorHost.DebugServer.cs` and
`EmulatorHost.Strict.cs`, `src/NesCore/Inspect/Source/` (symbol files), `src/NesCore/Inspect/Strict/` (strict mode and the
profiler), each core's `*.Strict.cs`, `tools/vscode-beamracer/` (the VS Code extension), tests in `NesTest idedebugtest`.

## Turning the servers on

Both servers are off until you turn them on, listen on 127.0.0.1 only (nothing on another computer can connect), take one client
at a time, and are refused in RetroAchievements hardcore mode and in netplay (starting either stops them).

| Server | Turn on | Default port | For |
|---|---|---|---|
| IDE debug server (Debug Adapter Protocol) | Debug > IDE debug server, or `BeamRacer.exe --debug-server 4711 game.nes` | 4711 | VS Code, other DAP clients |
| GDB server (GDB remote serial protocol) | Debug > GDB server, or `BeamRacer.exe --gdb-server 2345 game.gba` | 2345 | GDB, Visual Studio, CLion, Ghidra, IDA |

While a server runs, the status bar shows it ("IDE debug server 127.0.0.1:4711, connected"). The menu choice is remembered: a
server turned on in the menu starts again with the app until you turn it off. The ports are the `DebugServerPort` and
`GdbServerPort` settings in `settings.json`.

A connected IDE uses the same debugger as the Debugger window (Ctrl+D): both can be open at once, and as with the window,
rewind and run-ahead are off while it is connected. When another game starts the IDE stays connected and reads the new game's
symbols; when the IDE leaves, its breakpoints go and the game runs on.

| System | Processors the IDE sees (threads in DAP) | GDB architecture |
|---|---|---|
| NES, Famicom Disk System | 6502 | none in GDB: a description of our own (`org.beamracer.6502`) |
| Super NES | Main 65816, SPC700, SA-1 | none (`org.beamracer.65816`, `org.beamracer.spc700`) |
| Game Boy, Game Boy Color | SM83 | none (`org.beamracer.sm83`) |
| Game Boy Advance | ARM7TDMI | `arm` (`org.gnu.gdb.arm.core`: r0-r12, sp, lr, pc, cpsr) |
| Mega Drive | Main 68000, Z80 | `m68k` (`org.gnu.gdb.m68k.core`: d0-d7, a0-a5, fp, sp, ps, pc); `z80` |
| Master System, Game Gear, SG-1000 | Z80 | `z80` (af, bc, de, hl, sp, pc, ix, iy, af', bc', de', hl', ir) |
| PC Engine, SuperGrafx | HuC6280 | none (`org.beamracer.6502` with the MPRs) |

The GDB server serves one processor at a time: the first one GDB has an architecture for, else the main one. `monitor cpus` lists
them and `monitor cpu 1` switches (then connect again). For a processor GDB has no architecture for, GDB itself can only show raw
memory; tools that read the target description themselves can do more (unverified).

## Symbols and source lines

The servers read the game's symbol files from beside it: `game.dbg`, `game.elf`, `game.sym`, `game.map`, `game.noi`, `game.cdb`
next to `game.nes` (or `game.nes.dbg` and so on), plus any you name in the IDE's configuration (`"symbols"`).

| File | Made by | What is read |
|---|---|---|
| `.dbg` | ca65 / ld65 (`ld65 --dbgfile`) | files, segments, spans, lines, symbols; ROM offsets from each segment's file offset, so a line in a switched bank is only that bank |
| `.elf` | GCC, Clang, llvm-mos, devkitARM, SGDK and other ELF linkers | the symbol table (functions, objects; the Thumb bit taken off), and the DWARF line table (`.debug_line`, versions 2 to 5) |
| `.sym` | RGBDS, WLA-DX (with its `[source files]` and `[addr-to-line mapping]` sections), asar, bass, no$ style lists | `bank:address name`, `address name`, `name = $address` |
| `.map` | RGBDS (`rgblink -m`) | labels under their ROM banks |
| `.noi`, `.cdb` | SDCC, GBDK | `DEF name 0xaddress` (a bank in the high bits); `.cdb` labels and C line records |

The ca65 `.dbg` reader is tested on a debug file written by hand from the cc65 documentation's "debug info" chapter, and the
ELF/DWARF reader on two ELF files the test builds byte by byte (ARM with a DWARF 4 line program, 68000 with a DWARF 5 one), not on
a real linker's or compiler's output (unverified). The RGBDS, WLA-DX, asar, bass and SDCC formats are read as their manuals give
them, tested on short samples written from those manuals (unverified against the tools' own output).

Banks: on the NES (through the mapper) and the Game Boy (through the MBC), a line's ROM offset is compared with what is mapped
when the breakpoint's address runs, so a breakpoint on a line in bank 3 stops only when bank 3 is mapped there. On the Super NES
and the others, addresses are the processor's full addresses (the 65816's 24-bit ones), which already tell banks apart.

## VS Code

The extension is in `tools/vscode-beamracer` (MIT, no telemetry; it only tells VS Code where BeamRacer's server is, and can
start BeamRacer). Build it once with Node.js:

    cd tools/vscode-beamracer
    npm install
    npm run compile
    npx @vscode/vsce package --no-dependencies

and install the `.vsix` it makes (Extensions > ... > Install from VSIX). (Not built here: this computer has no Node.js; the
extension is unverified.) Then add to your project's `.vscode/launch.json`:

```json
{
    "version": "0.2.0",
    "configurations": [
        {
            "type": "beamracer",
            "request": "launch",
            "name": "BeamRacer: debug the game",
            "program": "${workspaceFolder}/build/game.nes",
            "beamracer": "C:/Tools/BeamRacer/BeamRacer.exe",
            "port": 4711,
            "stopOnEntry": true
        },
        { "type": "beamracer", "request": "attach", "name": "BeamRacer: attach", "port": 4711 }
    ]
}
```

`launch` starts BeamRacer with `--debug-server` if nothing listens on the port, and opens `program`; `attach` debugs the game
already running (turn on Debug > IDE debug server first). Other settings: `"symbols"` (more symbol files), `"cpu"` (the processor
for source breakpoints and expressions: 1 for the SNES's SPC700 or the Mega Drive's Z80), `"strict": true` (strict-hardware mode,
below).

What works, as the Debug Adapter Protocol names it:

| Feature | Notes |
|---|---|
| Breakpoints on source lines | a line with no code moves to the next one with code (up to 50 lines); conditions (`A == $10`, `[$0300] > 4`; registers and symbols by name; on the NES also flags and `w[$10]` words, as in the [debugger](debugger.md)) and hit counts (`5`, `>= 5`) |
| Function breakpoints | a symbol or an address (`bump`, `$C013`, `Z80:$0038` or `c1:$38` for another processor) |
| Data breakpoints | on a variable or an address range: read, write or both |
| Instruction breakpoints | from the disassembly view |
| Continue, pause, step over, into and out | by source line where there is source, else by instruction; over a call runs it whole |
| Threads | one per processor |
| Call stack | worked out from return addresses on the stack (marked "(guessed)"): a heuristic, like every debugger's without debug frame info |
| Variables | Registers (with the flags and the clock count), Memory (the processor's address space and each memory region), Symbols |
| Set a register | while stopped, in the Registers scope |
| Memory and disassembly views | readMemory, writeMemory (refused in hardcore mode and netplay), disassemble with source lines |
| Debug console | expressions (`A + 1`, `[$10]`, a symbol), and commands: `!strict on`, `!strict off`, `!profile start`, `!profile report`, `!symbols path`, `!cpu 1`, `!regions` |

## Visual Studio

Visual Studio debugs over GDB with its "Open Folder" mode (C++ workload, unverified here: Visual Studio is not on this computer).
Open the folder with your code, and add `.vs/launch.vs.json`:

```json
{
  "version": "0.2.1",
  "configurations": [
    {
      "type": "cppdbg",
      "name": "BeamRacer (GBA, GDB)",
      "project": "build/game.elf",
      "cwd": "${workspaceRoot}",
      "program": "${workspaceRoot}/build/game.elf",
      "MIMode": "gdb",
      "miDebuggerPath": "C:/devkitPro/devkitARM/bin/arm-none-eabi-gdb.exe",
      "miDebuggerServerAddress": "127.0.0.1:2345",
      "setupCommands": [ { "text": "set architecture arm" } ]
    }
  ]
}
```

Start BeamRacer with the game and Debug > GDB server on, then choose the configuration in Visual Studio's debug target list. For
the Mega Drive use an m68k GDB (`m68k-elf-gdb`) and `set architecture m68k`.

## GDB, CLion, Ghidra, IDA

```
arm-none-eabi-gdb build/game.elf
(gdb) target remote 127.0.0.1:2345
(gdb) break main
(gdb) continue
(gdb) monitor strict on
```

What the server answers: `qSupported`, the target description (`qXfer:features:read`), `?`, `g` / `G` / `p` / `P` (registers),
`m` / `M` / `X` (memory), `Z0`-`Z4` / `z0`-`z4` (breakpoints, write / read / access watchpoints), `c`, `s`, `vCont`, the
interrupt (Ctrl+C), `qRcmd` (`monitor cpus`, `monitor cpu n`, `monitor strict on|off`, `monitor strict` to list the warnings,
`monitor profile start|stop|report|reset`), `D` and `k`, with acknowledgements or in no-ack mode. Tested by `NesTest
idedebugtest` with a client of our own; the real GDB, CLion, Ghidra and IDA are unverified here.

- **CLion**: Run > Edit Configurations > Remote Debug: "target remote" args `127.0.0.1:2345`, the symbol file your ELF, and the
  GDB of your toolchain (unverified).
- **Ghidra**: the Debugger tool, "gdb" connector, then `target remote 127.0.0.1:2345` in its GDB console (unverified).
- **IDA**: Debugger > Remote GDB debugger, host 127.0.0.1, port 2345 (unverified).

## Strict-hardware mode

Debug > Strict hardware mode (also `!strict on` in the IDE's debug console, `monitor strict on` in GDB, or `"strict": true` in
launch.json) watches the game for things real hardware punishes and emulators forgive. Each warning is given once, with how often
it happened; they go to Debug > Strict hardware warnings & profiler and to the connected IDE's debug console.

| Warning | Systems |
|---|---|
| a read of RAM nothing wrote since power-on (after a state is loaded this check is off until the next power-on) | NES, Game Boy, Super NES, GBA, Mega Drive, Master System |
| VRAM, OAM or palette accesses while the video chip draws | NES ($2004, $2007 writes), Game Boy (VRAM in mode 3, OAM in modes 2-3, CGB palette writes in mode 3), Super NES ($2104, $2118/9, $2122 outside vblank and forced blank) |
| reads of write-only registers or of nothing (open bus) | NES (PPU and APU registers, $6000-$7FFF without RAM), Game Boy (FEA0-FEFF), Super NES (PPU write-only registers), GBA (unused regions, the BIOS from outside it) |
| DMA races | NES (the DMC fetch against $2007 and controller reads; OAM DMA while drawing), Game Boy (anything but HRAM during OAM DMA) |
| more sprites on a line than the video chip draws | NES (8), Game Boy (10), Super NES (32), Mega Drive (20 or 16), Master System (8) |
| writes to ROM | NES (NROM), Game Boy (no MBC), GBA, Mega Drive |
| mapper misuse | Game Boy (cartridge RAM while disabled), Mega Drive (Z80 area without its bus) |
| misaligned accesses | GBA (by access size; 8-bit writes to palette, VRAM and OAM), Mega Drive (68000 word and long at odd addresses) |
| undefined or unofficial opcodes | every system with the processor debugger, and the NES |

The rules follow the public hardware documents named in each core's `*.Strict.cs`. They are warnings about the program, not
changes to the emulation: the game runs exactly as it does with the mode off.

## Android: strict mode and the profiler

On Android both are the Debug screen's **Strict** tab (Menu > Debugger and viewers > Debugger / viewers…, then Strict), the same
`NesCore.Inspect.Strict.StrictTools` as the desktop's (the desktop's `EmulatorHost.Strict.cs` and the Android app's are thin
wrappers over it). **Warnings**: the **Strict hardware mode** switch, **Clear**, the count, and the warnings as above, each once.
Strict mode stays on after the Debug screen closes, across games, until it is switched off. **Profiler**: **Start**, **Stop**,
**Reset**, **‹ ›** for the processor, and a table of the busiest 60 functions (clocks, share, instructions, function), filled twice
a second while it counts; the names come from the symbol file opened on the Debugger tab (**Symbols**), else addresses. Both are
refused in RetroAchievements hardcore mode and netplay, and turned off when either starts. `NesTest androidtoolstest` checks
the state machine headless (refusal, the monitor made on the next frame, the report by symbol, another game, off giving the
debugger back). Looked at on the Android emulator: nestest's uninitialised RAM reads as warnings and its profile by address, and
the Mega Drive 240p test suite with no warnings. Strict mode is kept in memory only: it is off again when the app restarts.

## The cycle profiler

In the same window's Profiler tab (or `!profile start` / `monitor profile start`): Start counts the clocks of every instruction,
Report groups them by function from the game's symbols (by address without symbols), with the share of the total. The counts
are the core's own clock counts for each instruction, so they include the waits the core models (DMA, wait states).
