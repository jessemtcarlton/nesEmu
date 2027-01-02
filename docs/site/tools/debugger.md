# Debugger and viewers

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

The NES debugger: a 6502 debugger with breakpoints, read/write watchpoints, conditions, hit counts, logpoints, symbols, a trace log and a
code/data logger, plus the status viewer. The other systems have a processor debugger (below), and the viewers work on most of
them: see [Viewers](viewers.md). To debug from VS Code, Visual Studio, GDB or Ghidra with your source lines, see
[Debugging from an IDE](ide-debugging.md).

Code: `src/NesCore/Debugger.cs`, `src/NesCore/DebugExpr.cs` (expressions), `src/NesCore/Symbols.cs`, `src/NesCore/Cdl.cs`; the
processor debugger `src/NesCore/Inspect/Cpu/` (hooks, conditions, the shared disassemblers) and each core's `*.Debug.cs`;
`src/NesEmu/Viewers/*.cs`, `src/NesAndroid/Debug/*.cs`; the cross-platform app's windows `src/BeamRacer.Avalonia/NesDebuggerWindow.cs`
(the NES debugger), `CpuDebuggerWindow.cs` (the processor debugger) and `DebugViewerWindows.cs` (code/data logger, status, audio
viewer), with the texts shared in `src/BeamRacer.Host/DebugToolsModel.cs`. The cross-platform app's debugger has the same
buttons, keys, lists and fields; its selftest checks the NES and the Game Boy.

## Which systems

| System | Debugger | Processors | Code/data logger | Frame / Scanline steps |
|---|---|---|---|---|
| NES (Famicom Disk System included) | the NES debugger below | 6502 | yes (FCEUX `.cdl`), and the CPU / PPU status viewer | yes |
| Super NES | the processor debugger | Main 65816, SPC700, SA-1 (SA-1 cartridges), Super FX (Super FX cartridges) | the cartridge ROM, for the 65816, the SA-1 and the Super FX (its program, ROM buffer and GETB reads; not the Satellaview or Sufami Turbo boards) | yes |
| Game Boy, Game Boy Color | the processor debugger | SM83 | the ROM, through the MBC's banks | yes |
| Game Boy Advance | the processor debugger | ARM7TDMI (ARM and Thumb) | the Game Pak ROM | yes |
| Mega Drive (with the Sega CD or the 32X) | the processor debugger | Main 68000, Z80, and the Sega CD's sub 68000 with a disc (unverified), or the 32X's master and slave SH-2s with a 32X game | the cartridge ROM, for the 68000, the Z80's window and the SH-2s' cartridge window at 02000000h (none with a disc) | yes |
| Master System, Game Gear, SG-1000 | the processor debugger | Z80 | the ROM, through the mapper's pages | yes |
| PC Engine, SuperGrafx (HuCards and CD) | the processor debugger | HuC6280 (logical addresses, through the MPRs; the MPRs are listed with the registers) | the HuCard or system card | yes |
| MSX | the processor debugger | Z80 (through the selected slots) | the first cartridge, through its mapper's banks | yes |
| Commodore 64, VIC-20 | the processor debugger | 6510 (C64) or 6502 (VIC-20), and the true 1541's 6502 while the original drive ROM runs (unverified) | no (programs run from RAM) | yes |
| Atari 2600 | the processor debugger | 6507 | the cartridge, through the board's 1 KiB slices | yes |
| Atari 7800, 5200, 400/800/XL/XE | the processor debugger (unverified: built, not tested) | 6502 (SALLY) | no | yes |
| Atari Lynx | the processor debugger (unverified: built, not tested) | 65SC02 | no | no |
| Virtual Boy | the processor debugger | V810 (27-bit bus addresses) | the cartridge ROM at 07000000h | Frame only (the mirrors scan the picture: no lines) |
| Pokémon mini | the processor debugger | S1C88 (24-bit physical addresses: the code bank is folded in) | the cartridge from 2100h | Frame only |
| FM Towns | the processor debugger | i386 (linear addresses; reads and writes at physical ones, page-table walks included; 16- or 32-bit code by the code segment) | no (the software runs from RAM) | yes |
| Game & Watch | the processor debugger | SM510 or SM-5A (addresses in execution order: see below) | the program ROM (code only: the data memory is inside the chip) | Frame only |
| Atari Jaguar | the processor debugger | 68000, GPU, DSP (24-bit addresses of the shared bus) | the cartridge, for all three | yes |
| PlayStation | the processor debugger | R3000A (the general, COP0 and GTE registers; a step knows the delay slot) | no (games run from RAM) | yes |
| Nintendo 64 | the processor debugger | VR4300 (64-bit general registers, HI / LO, COP0, FCR31; a step knows the delay slot) and the RSP (IMEM at 1000h-1FFFh, its 32 registers) | no (games run from RDRAM) | yes |
| Saturn (in progress) | the processor debugger (Debug > Debugger in the apps; the Windows and Avalonia self-tests check its two CPUs are listed) | master and slave SH-2 (32-bit addresses; the cache-through mirror and the cache's data array read as the processor sees them) | no (games run from work RAM) | yes |

The memory, pattern, nametable and audio viewers work on more systems: see [Viewers](viewers.md). On Android the Debug screen
has the same two debuggers (the 6502 debugger on the NES, the processor debugger on the other systems of the table) as its
**Debugger** tab: see [Android](#android).

## The processor debugger (systems other than the NES)

**Debug > Debugger…** (Ctrl+D) on a system in the table above opens the processor debugger. It is a window of its own, with the
same engine for every processor (`src/NesCore/Inspect/Cpu`: one breakpoint engine, one trace logger, one code/data log). With a symbol file beside the game (`game.dbg`,
`game.elf`, `game.sym`, `game.map`, `game.noi`, `game.cdb`: see [Debugging from an IDE](ide-debugging.md#symbols-and-source-lines))
the disassembly names the labels (`; name`) and a source pane under it shows the lines around the one the processor is on
(unverified on screen: built, not looked at).

| Control | What it does |
|---|---|
| Processor box | Picks the processor the window shows and steps ("Main 68000", "Z80", "SPC700"...). A stop on another processor switches to it. |
| Continue (F6) | Runs on until the next breakpoint. |
| Break | Stops at the next instruction of any processor. |
| Step Into (F11) | Runs one instruction of the chosen processor (the others run alongside it, as on the console). A processor the game holds (the Mega Drive's Z80 while the 68000 keeps it in reset or off the bus) runs no instruction, so the console runs on until it does: press **Break** to stop. |
| Step Over (F10) | On a call (JSR, JSL, BSR, CALL, BL, RST, TRAP, SWI...), runs the whole call and stops after it; else a step. |
| Step Out (Shift+F11) | Runs until a return leaves the stack above where it was. On the processors whose calls keep the return address in a register (the V810's JAL, the SH-2's BSR / JSR, the Super FX's LINK), and on the Game & Watch chips whose stack is inside the chip, it counts calls and returns instead, and an interrupt taken on the way is counted as a call. The Jaguar's GPU and DSP have no call instruction: there Step Out runs to the next breakpoint or **Break**. |
| Run to Cursor (F4) | Runs until the chosen processor reaches the selected line. |
| Frame | Runs to the start of the next frame and stops at the first instruction there. |
| Scanline, and the line box | Empty: runs to the next line. A number: runs until that line starts (0 is the first line of the frame). On a system whose picture has no lines (Frame only in the table) the status line says so and the console stays stopped. |
| CDL… | Opens the code/data logger (below) on the debugger's session. |
| Symbols… | Loads a symbol file (the same kinds as above) for the game, for the disassembly, conditions and the address box. |
| Trace… | Asks for a filter, then writes the instructions to a file: processor, address, instruction and the registers. The filter keeps one processor (or all), an address range and a condition; empty keeps everything. |
| F9, or a double click | Toggles an execute breakpoint on the selected line. |
| go to (hex) | Shows the disassembly from an address; empty follows the PC. |

The right side shows the registers (with the flags and the processor's cycle count), the breakpoint list (tick boxes enable and
disable; Hits counts the stops) and a row to add one: **exec**, **read** or **write**, an address or a range in hex
(`FF0010-FF0011`), an optional condition, **after n** (a hit count: it stops on the nth pass whose condition holds, and every
pass after) and a **log message**. A breakpoint with a log message is a logpoint: it never stops, and each pass adds a line to the
log list under the breakpoints (the processor, the address and the message; **Clear log** empties it). In the message `{expr}`
is replaced by the expression's value in hex, `{expr:D}` in decimal and `{expr:X4}` in four hex digits, for example
`A={A:X2} at {PC}`. Conditions use the processor's register names (`D0`, `A7`, `SP`, `PC`, `AF`,
`R13`, `CPSR`...), numbers (`$FF`, `0xFF`, `255`), `[address]` for a byte of memory, and the C operators
(`|| && | ^ & == != < > <= >= << >> + - * / % ! ~ -`). An execute breakpoint stops before its instruction; a read or write
breakpoint stops after the instruction that made the access. On the SM83 and the SPC700 a read breakpoint also sees the
processor's instruction fetches; on the 65816, the 68000, the ARM, the Z80 and the HuC6280 it sees data reads only. The HuC6280's
breakpoints take logical addresses (`0000-FFFF`, as the disassembly shows them), so a breakpoint follows whatever bank the MPRs
map there.

Some processors need a word more:

- **Delay slots.** The SH-2 runs a delayed branch and the instruction in its slot as one step (a breakpoint on the slot is never
  reached by the branch: put it on the branch). The Jaguar's GPU and DSP likewise run a jump's slot inside the jump. The Super
  FX stops at every instruction, its slot included; its prefixes (ALT1-3, TO, FROM, WITH) are shown on the instruction they
  change (`FROM R1; TO R2; ADD R3`), and a stop never falls between a prefix and its instruction.
- **Game & Watch addresses.** The SM510's and SM-5A's program counter steps through each 64-byte page in the order of a
  polynomial counter (0, 20h, 30h, 38h, ...), not byte by byte. The debugger's addresses are page x 64 + the step's place in that
  order, so the disassembly reads in the order the program runs and a two-byte instruction's bytes are side by side; the PL
  register still shows the counter's own value, and the code/data log is by the ROM image's offset (page x 64 + step). An
  instruction the one before it skips (TC, TAM, INCB...) still takes its cycle, so a breakpoint on it stops there.
- **The V810's PC** is shown as the 27-bit bus address, as the breakpoints and the disassembly use it.
- **The FM Towns's 386** takes execute breakpoints at linear addresses (the CS base plus EIP, as the disassembly shows them) and
  read and write breakpoints at physical ones (the same while paging is off).
- **Read breakpoints** see data reads only on the V810, the S1C88, the SH-2s, the 386, the Super FX and the Jaguar's processors.

### Code/data logger (systems other than the NES)

**Debug > Code/Data Logger…** (or **CDL…** in the debugger) on a system with a logger in the table: **Start logging** /
**Stop logging**, **Reset**, **Save…**, **Load…** and the counts (code, data, both, unused). It shares the debugger's session,
so it can run with or without the debugger open. Each instruction a processor runs marks its bytes as code, and the first
instruction after a jump, a branch taken or a call is also marked as a jump target or a subroutine entry; each byte read as data
by an instruction is marked as data. Only cartridge ROM is logged, by its offset in the file: the core maps each address to that
offset through the board's current banks, so a byte is the same entry in every bank it shows in. While a log has entries, the
disassembly shows bytes that were only read as data as `.db $xx,...` lines (up to eight to a line) instead of instructions,
except at the PC.

The file (`game.cdl`) is BeamRacer's own, because no public description of a non-NES code/data log was found (Mesen 2's
per-system files are not publicly described): 16 bytes of header, then one byte per ROM byte.

| Offset | Size | Holds |
|---|---|---|
| 0 | 5 | `BRCDL` in ASCII |
| 5 | 1 | version, 1 |
| 6 | 2 | zero |
| 8 | 4 | the ROM's CRC-32, little-endian |
| 12 | 4 | the ROM's length in bytes, little-endian |
| 16 | length | flags per ROM byte: 1 code, 2 data, 4 jump target, 8 subroutine entry |

**Load…** replaces the log with the file's; it refuses a file for another game (another CRC or length) and keeps the log as it was. A file without the header is loaded when
its length is exactly the ROM's (flags as above). Saving writes the whole file next to it first, then replaces the old one.

The NES keeps its own FCEUX-compatible logger ([below](#codedata-logger)).

### What the NES debugger has that the processor debugger does not

User labels (the NES's **Add / edit label…**; the processor debugger loads symbol files only), breaking on NMI, IRQ or BRK, the
FCEUX `.cdl` format and the CPU / PPU status viewer. Neither debugger has an event viewer or a step back through rewind (rewind is
off while a debugger is open).

While the window is open, rewind and run-ahead are off (their re-run frames would stop at breakpoints). A stop parks the
console inside the frame: the viewers keep working and show the console at that instruction. Loading a state or resetting runs a
stopped console on from the new state; another game closes the window. The debugger is closed by RetroAchievements hardcore mode
and is not available during netplay. With the window closed the processors carry no hook at all.

### Worked example: a breakpoint in a Mega Drive game

1. Load a Mega Drive game and open **Debug > Debugger…**. The processor box says **Main 68000**.
2. Press **Break**: the console stops and the disassembly starts at the PC, marked with ▶.
3. Pick **write**, type `FF0000-FFFFFF` (all of work RAM) and the condition `D0 == 0`, press **Add**, then **Continue**: the
   console stops after the next instruction that writes work RAM while D0 is zero; the status line names the address.
4. Press **Step Over** on a `JSR` to run the subroutine whole; **Step Into** to go inside it and **Step Out** to come back.
5. Pick **Z80** in the processor box to see the sound program; a breakpoint there stops the whole console in the same way.

The repository's test of this (`NesTest cpudebugtest`) builds a small 68000 program with `tools/NesTest/Asm68k.cs` and a HuCard
program with `tools/NesTest/Asm6502.cs`, and checks each of these steps on both, and that a conditional breakpoint stops after
exactly the clocks the documented instruction times add up to (the 68000's, and the HuC6280's). A trace started at a stop begins
with the instruction stopped at. `NesTest disasmtest` checks the shared disassemblers' instruction lengths against the data
sheets' tables and round-trips the 6502, HuC6280 and SM83 sets through the repository's assemblers.

`cpudebugtest` then runs a small loop that reads a table on each processor that has a debugger (the Mega Drive's 68000, the
Master System's and the MSX's Z80, the Game Boy's SM83, the Super NES's 65816, SPC700 and Super FX, the GBA's ARM7, the PC
Engine's HuC6280, the Atari 2600's 6507, the C64's 6510, the VIC-20's 6502, the Virtual Boy's V810, the Pokémon mini's S1C88,
the 32X's master SH-2, the FM Towns's 386 (on a stand-in boot ROM written by the test), the Game & Watch's SM510 and the
Jaguar's 68000, GPU and DSP; each program is the test's own, never a game) and checks on each: a breakpoint on a range, a
condition, a hit count of 5 with a logpoint beside it (five lines, no stop), the trace filter (only that processor's
instructions at one address), the code/data log (the loop's bytes code and a jump target, the table data only, an unused byte
untouched, the file saved, loaded back and refused for another CRC) where the core has one, and the Frame and Scanline steps
(the refused line step where the picture has no lines). On the processors added last it also checks step over, into and out
of a call (all but the Jaguar's, whose RISCs have no call instruction), and that a console run for some frames with
breakpoints set that never stop ends in exactly the state of one run without the debugger (`cpudebugtest --more` runs these
alone).

## Opening the tools (desktop)

| Debug menu item | Window title | Blocked in hardcore |
|---|---|---|
| Debugger… (Ctrl+D) | Debugger | yes |
| Code/Data Logger… | Code/Data Logger | yes |
| Memory Viewer | Memory Viewer | yes |
| Pattern Tables & Sprites | Pattern Tables & Sprites | no |
| Nametable (Background) Viewer | Nametable Viewer | no |
| CPU / PPU Status | CPU / PPU Status | no |
| Audio Viewer | Audio Viewer | no |

Which systems each viewer offers: [Viewers](viewers.md).

The debugger and the code/data logger are not available during netplay ("Not available during netplay").

Android: Menu > Debugger and viewers > Debugger / viewers… opens the Debug screen. On the NES its tabs are "CPU/PPU", "Memory",
"Patterns", "Nametables", "Sprites", "Audio", "Debugger", "RAM search", "Chips" and "Strict"; on the Game Boy, Super NES, GBA,
Mega Drive (with the 32X and Sega CD), Master System, Game Gear, SG-1000 and PC Engine they are the shared viewers "Tiles",
"Layers", "Sprites", "Palettes", "Audio" and "Memory" (see [Viewers](viewers.md#android)), then "Debugger", "RAM search",
"Chips" and "Strict". Both have a **Pause** / **Run** button and **Step frame**. The whole screen is blocked in hardcore mode.
The Debugger tab is described [below](#android); "Chips" is the [chip debugger](chip-studio.md#android) and "Strict" is
[strict-hardware mode and the profiler](ide-debugging.md#android-strict-mode-and-the-profiler).

## Android

The Debug screen's **Debugger** tab, sized for touch. On the NES it is the 6502 debugger (`src/NesAndroid/Debug/DebuggerPanel.cs`,
the same `NesCore.Debugger` as the desktop window); on the other systems of the table above it is the processor debugger
(`src/NesAndroid/Debug/CpuDebugPanel.cs`, the same `NesCore.Inspect.Cpu` session as the desktop's, with the registers, the
disassembly and the breakpoint text made by `NesCore.Inspect.Cpu.CpuDebugView`, which the desktop window uses too).

| Control | NES | Other systems |
|---|---|---|
| **‹ ›** and the processor's name | | Picks the processor shown and stepped ("Main 68000", "Z80", "SPC700"...); a stop on another processor switches to it. |
| Registers | PC, A, X, Y, SP, P with the flags, the PPU's scanline, dot and frame | every register of the processor, as many to a line as the screen is wide, the flags and the cycle count |
| **Run** / **Continue** | runs on | runs on (and lifts the screen's Pause) |
| **Break** | stops at the next instruction | the same |
| **Into**, **Over**, **Out** | step into, over and out | the same, on the chosen processor; only while the console is stopped ("Stop the console first") |
| **Frame** | runs to the next frame | the same (on the systems with frame steps in the table) |
| **Line** | | runs to the start of the next line |
| **CDL** | | the code/data logger: Start / Stop, **Save** (shares the `.cdl` file) and **Load** (opens one from the device), with the counts |
| **Log** | | the logpoints' lines, newest last, and Clear |
| **PC** | shows the PC again after a scroll | (the disassembly follows the PC after each stop) |
| **Breakpoints** | a dialog: exec, read, write or read/write; an address, a range `first-last` or a label; a condition; the list with on/off boxes, hit counts and Remove | a dialog: exec, read or write; an address or a range in hex; a condition; after n (a hit count) and a log message (a logpoint); the list with on/off boxes, hit counts and Remove |
| **Go to** | shows the disassembly from an address or a label | from a hex address (empty: the PC) |
| **Trace** | Start writes every instruction to a file; after Stop the dialog shows the newest 400 lines and **Share** sends the file | the same, every instruction of every processor (or those the **Filter** keeps: only this processor, an address range, a condition); the newest lines also while it runs |
| **Symbols** | | opens a symbol file from the device (`.dbg`, `.elf`, `.sym`, `.map`, `.noi`, `.cdb`): its labels name the disassembly's lines and the profiler's functions until another game starts |
| Tap a line | toggles an execute breakpoint | the same |
| Long-press a line | runs to it | the same |
| Drag | scrolls the disassembly | the same |

With a game controller or a TV remote the D-pad moves a cursor over the lines and the centre button toggles a breakpoint; on the
processor debugger R1 (or fast-forward) runs to the cursor's line.

The processor debugger's session opens when the tab is first shown and closes with the Debug screen: its breakpoints and its
trace go with it, and a stopped console runs on, so nothing stops the game once the screen is gone. While it is open, rewind
and run-ahead are off; **Step frame** is refused while the console is stopped inside a frame (Continue first). Another game, a
state load or a reset runs a stopped console on, as on the desktop. The NES debugger keeps its breakpoints and watchpoints when
the screen is left (as before). Neither is available during netplay or in RetroAchievements hardcore mode (the menu refuses the
screen in hardcore; the tab says "not available during netplay").

`NesTest androidtoolstest` checks the shared pieces headless: `CpuDebugView` (hex and ranges, the register text, the disassembly
with its labels and breakpoint marks, toggling and typed breakpoints, the backward start) on the 68000 program of
`cpudebugtest`, and the session's sharing (`CpuDebugOwner`). Looked at on the Android emulator: the Mega Drive 240p test suite
(break, step into and over, an execute breakpoint by tap, a typed write breakpoint, the Z80, a trace and its share) and nestest
on the NES (a typed breakpoint, go to, a trace). The D-pad keys, long-press run to and symbol files on a device are unverified,
as is a real phone.

## The debugger window

### Toolbar

| Button | Tooltip / key |
|---|---|
| Continue | Continue (F6) |
| Break | Break now |
| Step Into | Step into (F11) |
| Step Over | Step over (F10) |
| Step Out | Step out (Shift+F11) |
| Run to Cursor | Run to selected line (F4) |
| Scanline | Run to next scanline |
| Frame | Run to next frame |
| NMI / IRQ / BRK | Toggle: break on NMI / on IRQ / on a BRK instruction |
| Trace… / Stop Trace | Start or stop the trace log |
| Symbols | Load symbol file (.dbg .nl .mlb .labels)… - Reload symbol files next to the ROM - Save user labels - Clear all symbols |
| CDL… | Opens the Code/Data Logger window |

**F9** toggles a breakpoint on the selected disassembly line. The keys work while the debugger window has the focus; in the
main window F6 is still frame advance.

### Panels

- **Disassembly** with a breakpoint margin. Up / Down / PageUp / PageDown scroll. **Go to (label / $addr)** jumps to an
  address or label, **To PC** back to the program counter. Right-click a line: Toggle breakpoint (F9) - Breakpoint properties
  (condition / hit count / logpoint)… - Run to here (F4) - Set PC here (only while stopped) - Add / edit label… - Remove
  label - Copy address.
- **Registers**: PC, SP, A, X, Y as editable hex boxes (Enter applies) and the eight status bits N V - B D I Z C as tick boxes.
- **Stack ($0100+SP)**.
- **Breakpoints / watchpoints** list with columns Type (Execute, Logpoint, Watch), Address, Mode (x, R, W, RW), Condition /
  log, Hits; tick boxes enable and disable. Under it, an address box (`addr[-addr] or label`), **+BP**, **+Watch** with **R**
  and **W** tick boxes (W is ticked by default), **Remove**. Right-click: Properties (condition, hit count, logpoint)… -
  Reset hit counts - Remove.
- **Log** with **Clear**: logpoint output.
- Status line: "Stopped: <reason>   PC=$xxxx" (with the source file and line when a `.dbg` file is loaded), "Running", or
  "Emulation paused (P) - step commands advance one frame at a time". Also scanline, dot, frame and CPU cycle count.

A break stops mid-frame on an instruction boundary and resumes exactly. Rewind is suspended while the debugger is attached
(README).

### Conditions, hit counts and logpoints

Breakpoint properties asks for:

- **Condition (e.g. A == $10 && X > 3)** - the breakpoint only fires when it is true.
- **Break after N hits (0 = always)**.
- **Log message (logpoint, no break)** - instead of stopping, the message goes to the Log panel. `{expr}` inserts a value and
  `{expr:X2}` formats it (e.g. `X2` = two hex digits).

Expression language (`DebugExpr`), all values 64-bit integers, true = 1:

| Kind | Syntax |
|---|---|
| Numbers | `$FF`, `0xFF`, `255`, `%1010` |
| Registers | `A`, `X`, `Y`, `SP`, `PC`, `P` |
| Flags | `C`, `Z`, `I`, `D`, `B`, `V`, `N` |
| Timing | `scanline`, `dot`, `frame`, `cycle` |
| Watchpoint access | `value`, `address` (or `addr`), `iswrite`, `isread` |
| Memory | `[addr]` byte, `w[addr]` little-endian word |
| Labels | any other name is looked up in the symbols |
| Operators | `\|\| && \| ^ & == != < > <= >= << >> + - * / % ! ~ -` (C precedence) |

Names are case-insensitive. A bad expression shows "Expression error".

Examples: `[$075A] == 0` (stop when a RAM byte reaches zero), `value >= $80` on a write watchpoint (only large values),
`scanline == 241 && dot < 10`.

## Worked example: nestest.nes

`nestest.nes` (kevtris; `testroms/other/` in the test ROM collection, see `testroms/SOURCES.md`) has an automatic mode that starts
at `$C000`. The repository's debugger test (`tools/NesTest/DebugTest.cs`) uses it with PC=`$C000`, SP=`$FD`, P=`$24`, A=X=Y=0.

1. Open `nestest.nes`, then Debug > Debugger… (Ctrl+D). Press **Break**.
2. Set the registers like the test: type `C000` in **PC**, `FD` in **SP**, `0` in A, X and Y (Enter after each), and set the
   status tick boxes so P = `$24`: only **-** (bit 5) and **I** ticked.
3. Type `0000` in the address box, leave **W** ticked, press **+Watch**.
4. Press **Continue** (F6). The debugger stops on the first write to `$0000`: per the test, the `STX $00` at `$C5F7`, with
   the reason naming "write $0000".
5. Type `C5FD` (a `JSR $C72D`), press **+BP**, then **Continue**. Stopped at `$C5FD`: press **Step Into** (F11) to land at
   `$C72D`, then **Step Out** (Shift+F11) to return.
6. Select a line further down and press **F4** (run to cursor).
7. Press **Trace…**, choose a file (default `<rom>.trace.log`), **Continue** for a moment, then **Stop Trace**. The trace
   uses the nestest log layout (README), so it can be compared with `nestest.log`.

## Symbols and labels

Loaded automatically when the ROM loads, from the ROM's folder (for `game.nes`):

- `game.dbg` or `game.nes.dbg` (ca65 / ld65 debug info, with source lines),
- `game.mlb` or `game.nes.mlb` (Mesen labels),
- `game.nes.ram.nl` and `game.nes.*.nl` (FCEUX name lists; the number in the name is the bank),
- `game.labels` (your own labels).

Labels you add with **Add / edit label…** (name and comment) are saved to `game.labels` next to the ROM; **Save user
labels** writes it on demand. Labels in switchable banks are tied to the PRG ROM offset, so they only show while their bank is
mapped. Labels work in the address box, Go to, and expressions.

## Code/Data Logger

Window "Code/Data Logger": **Start logging** / **Stop logging**, **Reset**, **Save…**, **Load…**. Play the game while it
logs, then save an FCEUX-compatible `.cdl` file (PRG flags: code, data, indirect code, indirect data, PCM data, the bank bits;
CHR flags: rendered, read through `$2007`). While a CDL is loaded the debugger shows known data as `.db` lines instead of
instructions. Logging runs through the debugger loop, so rewind is suspended meanwhile.

## Memory Viewer

**Region** lists the memory spaces the running console has: `cpu` (CPU bus $0000-$FFFF), `ram` (CPU RAM, 2 KB), `save` (PRG RAM
at $6000), `vram` (PPU bus $0000-$3FFF), `oam`, `palette` (32), `achievements` (the RetroAchievements map), `prg` (PRG ROM) and
`chr` (CHR, writable only for CHR RAM). **Go to $** and **Go**. Click a byte and type hex digits to edit it ("Click a byte, then
type hex digits to edit"); PRG ROM is read-only, CHR is writable only for CHR RAM. Edits are blocked in hardcore mode. RAM
search's **Show in memory viewer** opens this window.

## PPU and other viewers

- **Pattern Tables & Sprites**: both pattern tables with a **Palette** choice (Background 0-3, Sprite 0-3), palette RAM
  (hover for the palette's name, the colour and the raw value), the 64 OAM sprites, a sprite table and the sprite layer
  (256x240). Hover or click a sprite for its X, Y, tile and attributes. The sprite table's Pal column shows the sprite
  palette as the core numbers it (4-7 on the NES).
- **Nametable Viewer**: the four nametables with **Zoom**, **Tile grid**, **Attribute grid** and **Scroll viewport** (on);
  hover for the tile address; the footer shows the mirroring and the background pattern table.
- **CPU / PPU Status**: registers and flags, cycles, IRQ and NMI lines, scanline / dot / frame, PPUCTRL, PPUMASK, PPUSTATUS
  decoded.
- **Audio Viewer**: one row per sound channel (the NES's five, plus the expansion row, which reads zero on a board without
  expansion audio) and the master mix, each with a trigger-aligned waveform, **Mute** and **Solo** tick boxes. Muting is for the
  host's output only and is refused in hardcore mode and during netplay. Closing the viewer clears the mutes and the history.

## From RAM search to the debugger

In the [RAM search](ram-search.md) address list, right-click a row and choose **Break on write (debugger watchpoint)** (the
debugger must be open). The game then stops on the instruction that changes the value, which is how you find the code behind a
counter. Lua scripts can also break into the debugger; see the [Lua manual](../lua/index.md).
