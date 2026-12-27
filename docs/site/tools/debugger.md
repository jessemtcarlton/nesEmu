# Debugger and viewers

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

A 6502 debugger with breakpoints, read/write watchpoints, conditions, hit counts, logpoints, symbols, a trace log and a
code/data logger, plus the status viewer and the viewers that also work on other systems: see [Viewers](viewers.md).

Code: `src/NesCore/Debugger.cs`, `src/NesCore/DebugExpr.cs` (expressions), `src/NesCore/Symbols.cs`, `src/NesCore/Cdl.cs`,
`src/NesEmu/Viewers/*.cs`, `src/NesAndroid/Debug/*.cs`.

## Which systems

The **debugger**, the **code/data logger** and the **CPU / PPU status** are **NES only** (Famicom Disk System games included).
The memory, pattern, nametable and audio viewers also work for the Game Boy and Game Boy Color: see [Viewers](viewers.md). The
Android "Debug" section of the menu appears only for NES games. The other cores have no debugger window in the app yet.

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

Android: Menu > Debug > Debugger / viewers… opens the Debug screen with the tabs "CPU/PPU", "Memory", "Patterns", "Nametables",
"Sprites", "Audio", "Debugger" and "RAM search", a **Pause** / **Run** button and **Step frame**. The whole screen is blocked in
hardcore mode.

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
