# API reference

[Lua manual](index.md) | [BizHawk / FCEUX compatibility](reference-compat.md) | [Mesen compatibility](reference-mesen.md) | [Documentation home](../index.md)

This page lists the native API: every function the script host (`src/NesCore/Scripting/LuaHost*.cs`) registers outside the
compatibility layers. The BizHawk / FCEUX names are on [their own page](reference-compat.md), the Mesen names on
[another](reference-mesen.md). Several tables are shared: where a compatibility layer replaces a native function the entry
here says so.

Notation: `f(a, [b])` means `b` is optional. `->` gives the return value. "Raises" lists the errors the function itself
raises; every error stops the script (unless caught with `pcall`).

## Which systems

Scripts run on every system. The NES (with the Famicom Disk System and NSF files, which run on the NES core) has the
whole API; the other systems have the same API with their own processors, memory and video chip:

| part of the API | NES | other systems |
|---|---|---|
| `memory.read*` / `write*`, `memory.getmemorydomainlist`, `memory.usememorydomain`, `mainmemory.*` and the other BizHawk memory functions | yes | yes: the system's memory domains (below); an optional last argument names the domain |
| `joypad.read` / `set` / `get` | yes | yes, with the system's own button names (`input.layout()` lists them; any case, optional `"P1 "` prefix) |
| `savestate.*`, `memorysavestate.*`, `emu.framecount`, `emu.frameadvance`, `emu.pause`, `emu.reset`, `emu.getsystemid`, `emu.lagged`, `emu.lagcount` | yes | yes (the core's own state and frame counter; off the NES `emu.lagcount` counts the lag frames since the script started) |
| `gui.*`, canvases, `inputdisplay.*`, `input.layout()`, `emu.register*` (before / after frame, exit) | yes | yes; `gui.*` draws in the system's picture pixels (`gui.screenwidth()` / `screenheight()` give its size) |
| `memory.registerwrite` / `registerread` / `registerexec`, `event.onmemory*`, Mesen memory callbacks | yes | yes, on every processor of the system ([processors](#processors-per-system)); a last argument names the processor (`"spc"`, `"gsu"`, `"mdZ80"`, ...; the main one by default) |
| registers: `emu.getregisters([cpu])`, `memory.getregister(name, [cpu])` / `setregister(name, value, [cpu])`, `debugger.getregister*`, `emu.totalexecutedcycles([cpu])` | the 6502's | each processor's ([below](#processors-per-system)); a name may carry the processor: `"spc.A"`, `"gsu:R15"` |
| `rom.readbyte` / `readbytesigned` / `readbyterange` / `size` / `gethash` | yes | the game's ROM image as the core loaded it on the Super NES, Game Boy, Game Boy Advance, Mega Drive, Master System, PC Engine, Virtual Boy, Pokémon Mini, Game & Watch, Atari 2600 and Jaguar; elsewhere (MSX, Commodore, FM Towns, the other Atari systems) `rom.size()` is 0; `rom.writebyte` raises an error |
| `ppu.getregisters()` | the PPU's | the video chip's state ([below](#video-state-per-system)); `ppu.readbyte` / `writebyte` read and write the video RAM, `oam.readbyte` the sprite RAM |
| `layers.*` | yes | yes, on every system with layer switches (empty lists elsewhere) |
| `emu.addCheat`, `emu.clearCheats` (Mesen) | yes | yes, with the system's own codes ([Cheats](reference-mesen.md#cheats)) |
| the Mesen API | yes | yes, with Mesen 2's memory type names for the systems Mesen has ([Mesen page](reference-mesen.md#other-systems)) |
| `debugger.*` (but the register functions), `zapper.*`, `barcode.*`, `sound.*`, `ppu.*` and `oam.*` (but the functions above), `emu.setlagflag` | yes | raise `<name> is only on the NES (this script runs on <system>)` |

Hooks cost nothing while no script installs one: each processor has a hook field that is empty until a script asks for a
read, write or exec callback on it, and the core checks only that. Exec hooks use a page map of the ranges asked for, so a
hook on one routine does not call into Lua for every instruction. Read hooks see the data reads the processor makes (not
its instruction fetches) on the 65816, SPC700, Super FX, 68000, Z80, HuC6280, ARM7, SH-2, V810, 386 and S1C88; on the Game
Boy and the 6502 family they see every read. A read hook that returns a number replaces the value the processor reads.

### Processors per system

`emu.cpuType` lists the processors of the game that is running (the number is what `emu.addMemoryCallback` takes); the
names are Mesen 2's where Mesen has the processor. Addresses are the processor's own (the 65816's 24-bit address, the Super
FX's bank:address, the HuC6280's 16-bit logical address, the 386's physical address for reads and writes and its linear
address, CS base + EIP, for exec).

| system | processors (`cpuType`) | registers |
|---|---|---|
| NES | `nes` | A, X, Y, S, P, PC |
| Super NES | `snes` (65816), `spc` (SPC700), and on cartridges with them `sa1`, `gsu` (Super FX) | 65816: A, X, Y, S, D, DBR, PBR, P, E, PC; SPC700: A, X, Y, SP, PSW, PC; Super FX: R0-R15, SFR (read only) |
| Game Boy / Color | `gameboy` | A, F, B, C, D, E, H, L, SP, PC |
| Game Boy Advance | `gba` (ARM7TDMI) | R0-R12, SP, LR, PC, CPSR |
| Mega Drive | `md` (68000), `mdZ80` | 68000: D0-D7, A0-A7, USP, SSP, SR, PC; Z80: AF, BC, DE, HL, IX, IY, SP, PC, AF', BC', DE', HL', I, R |
| Mega-CD | as the Mega Drive, and `segaCd` (the second 68000) | |
| 32X | as the Mega Drive, and `sh2Master`, `sh2Slave` | SH-2: R0-R15, PC, SR, GBR, VBR, MACH, MACL, PR (R0-R15 can be set) |
| Master System, Game Gear, SG-1000 | `sms` (Z80) | the Z80's |
| PC Engine, SuperGrafx, PC Engine CD | `pce` (HuC6280) | A, X, Y, S, P, PC, MPR0-7 |
| Virtual Boy | `vb` (V810) | R0-R31, PC, PSW |
| Pokémon Mini | `pokemonMini` (S1C88) | A, B, H, L, BA, HL, IX, IY, SP, PC, BR, EP, XP, YP, CB, NB, SC |
| Game & Watch | `gameAndWatch` (SM510 / SM5A) | PC, PU, PM, PL, ACC, BM, BL, C; exec hooks only (the chip has no memory bus) |
| MSX, MSX2 | `msx` (Z80) | the Z80's |
| Commodore 64, VIC-20 | `c64` / `vic20` (6510 / 6502), and `c64Drive` (the 1541's 6502) with the true drive on | A, X, Y, S, P, PC |
| Atari 2600, 5200, 7800, 8-bit, Lynx | `a2600`, `a5200`, `a7800`, `atari8`, `lynx` (6502 family) | A, X, Y, S, P, PC |
| Atari Jaguar | `jaguar` (68000) | the 68000's |
| FM Towns | `fmTowns` (386) | EAX, ECX, EDX, EBX, ESP, EBP, ESI, EDI, EIP, EFLAGS, ES, CS, SS, DS, FS, GS, CR0, CR3 (the eight general registers can be set) |

The register lists come from the debugger, so the names are the ones its register view shows (case-insensitive here).

### Video state per system

`ppu.getregisters()` (and the `ppu` part of Mesen's `emu.getState()`) gives `frameCount` on every system, and:

| system | fields |
|---|---|
| Super NES | scanline, cycle, forcedBlank, brightness, bgMode, overscan, interlace, vramAddress, oamAddress, cgramAddress |
| Game Boy / Color | scanline, cycle, mode, lcdc, scx, scy, wx, wy, lyc, bgp, obp0, obp1 |
| Game Boy Advance | scanline, bitmapMode, forcedBlank |
| Mega Drive, Mega-CD, 32X | scanline, displayOn, h40, v30, reg0, reg1, reg12 |
| Master System, Game Gear, SG-1000 | scanline, displayOn, reg0, reg1, scrollX, scrollY |
| PC Engine | scanline, backgroundOn, spritesOn, status, control, scrollX, scrollY |
| Virtual Boy | dpctrl, intpnd, intenb, frmcyc, brta, brtb, brtc, bkcol |
| other systems | frameCount only |

The Lua menus open for every system's game (desktop, cross-platform app and Android). Loading another game of the same
system keeps the script running (its memory domains are found again); loading a game for another system stops it with
`A <system> game was loaded: the script was written for <system>.`

### Memory domains per system

The default domain is the CPU's bus ("System Bus"). Names are case-insensitive; the core's own space name (as the memory
viewer shows it, for example `aram`) works too. `mainmemory` is the work RAM.

| system | domains |
|---|---|
| NES | RAM, System Bus, WRAM, PPU Bus, CIRAM (nametables), PALRAM, OAM, PRG ROM and the rest listed on the [BizHawk page](reference-compat.md) |
| Super NES | System Bus (the 65816's 24-bit bus), WRAM (128 KiB), SRAM (the cartridge's save RAM; the SA-1's BW-RAM), VRAM, CGRAM, OAM, APURAM, and on SA-1 cartridges IRAM (the SA-1's 2 KiB at $3000) |
| Game Boy / Color | System Bus, WRAM, HRAM, SRAM (cartridge RAM), VRAM, OAM |
| Game Boy Advance | System Bus, EWRAM, IWRAM, SRAM (save memory), VRAM, PALETTE, OAM |
| Mega Drive (and 32X, Mega-CD) | System Bus (68000), RAM, Z80RAM, SRAM, VRAM, CRAM, VSRAM, and PRGRAM on the Mega-CD |
| Master System, Game Gear, SG-1000 | System Bus (Z80), RAM, SRAM (cartridge RAM), VRAM, CRAM |
| PC Engine, SuperGrafx, PC Engine CD | System Bus (HuC6280 logical addresses), RAM, BRAM, VRAM, PALETTE, VRAM2 (SuperGrafx), CDRAM |
| Virtual Boy | System Bus, WRAM, SRAM, VRAM |
| Pokémon Mini | System Bus, RAM, EEPROM |
| Game & Watch | System Bus, RAM, ROM |
| plugin cores (Atari, computers, …) | the spaces the plugin offers (`memory.getmemorydomainlist()` lists them) |

`NesTest luatest` checks the domains, reads and writes, the hardcore block, savestates, the frame count, the picture size,
`joypad.set` / `read` with the system's names, registers, `rom.*`, `ppu.getregisters`, `emu.lagcount`, read / write / exec
hooks on every processor (each by its cpuType), the Mesen memory types, and the stop on a change of system, on the Super NES,
Game Boy Advance, Game Boy, Mega Drive, Master System, Game Gear and PC Engine.

## Arguments and errors

* Numbers: any value Lua can convert to a number (`"12"` works). Integer arguments are rounded down. Addresses wrap to 16
  bits (`0x10000` is `0x0000`).
* Strings: a string, or a number (converted).
* A wrong type raises `bad argument #N to 'name' (number expected, got nil)`.
* An unknown colour raises `bad argument #N to 'name' (unknown color '...')`.
* Functions that change the game (`memory.write*`, `joypad.set`, `savestate.load`, `emu.reset`, `debugger.setregister` and
  their compatibility aliases) raise `<name> is disabled during netplay` during netplay and
  `<name> is disabled in RetroAchievements hardcore mode` in hardcore mode.
* Functions that need a game raise `no ROM loaded` when there is none; reads without a game return 0.

## Global functions and libraries

| name | description |
|---|---|
| `print(...)` | Writes its arguments to the console, separated by tabs (Lua's `print`). |
| `bit` | Alias of `bit32` (`band`, `bor`, `bxor`, `bnot`, `lshift`, `rshift`, `arshift`, `btest`, `extract`, `replace`, `lrotate`, `rrotate`). |
| `unpack` | Alias of `table.unpack`. |
| `math.pow(x, y)` | Added when the Lua library has none. |
| `math`, `string`, `table`, `coroutine`, `os.time`, `os.clock`, `os.date` | The Lua 5.2 standard library in MoonSharp's soft sandbox: no `io`, no `os.execute`, no file functions. |
| `loadstring(code, [name])`, `load(code)` | Compile a string; on a syntax error return `nil, message`. See [compatibility](reference-compat.md#fceux-globals-and-lua-51). |
| `require(name)`, `dofile(name)` | Load a `.lua` file from the script's own folder only. See [compatibility](reference-compat.md#fceux-globals-and-lua-51). |
| `AND`, `OR`, `XOR`, `BIT`, `SHIFT` | FCEUX bit globals. See [compatibility](reference-compat.md#fceux-globals-and-lua-51). |

## emu

| function | description |
|---|---|
| `emu.frameadvance()` | Emulates one frame; the main body continues after it. Only in the main body. Raises `emu.frameadvance() can only be called from the script's main body, not from callbacks`. Alias: `emu.yield()`. |
| `emu.framecount()` -> number | Frames emulated since power-on (the PPU's frame counter; part of save states). |
| `emu.registerbefore(fn)` | Calls `fn()` at the start of every frame, before the buttons are applied. Raises `bad argument` when `fn` is not a function. Callbacks cannot be removed one by one (use `event.onframestart` and `event.unregisterbyid` for that). |
| `emu.registerafter(fn)` | Calls `fn()` after every frame, before the main body is resumed. |
| `emu.registerexit(fn)` | Calls `fn()` when the script is stopped (not when it stops because of an error). |
| `emu.pause()`, `emu.unpause()` | Pause / resume the emulation. |
| `emu.paused()` -> boolean | Whether the emulation is paused. |
| `emu.speedmode([mode])` -> string | Sets the speed: `"normal"` (100%), `"slow"` / `"slowmo"` (50%), `"turbo"` (300%), `"maximum"` / `"nothrottle"` / `"unlimited"` (no limit), or a percentage 0-1000 (0 = no limit). Returns the current speed: `"normal"`, `"maximum"` or `"N%"`. Without an argument it only returns it. Raises `emu.speedmode: expected normal, slow, turbo, maximum or a percentage`. |
| `emu.message(text)`, `emu.print(text)` | Write `text` to the console. |
| `emu.romname()` -> string | The game's file name without the extension. |
| `emu.getregisters()` -> table | `{pc, a, x, y, sp, s, p, n, v, d, i, z, c, scanline, dot, cycles}`: CPU registers, flags as booleans, the PPU's scanline and dot, CPU cycles since power-on. |
| `emu.getscreenpixel(x, y)` -> r, g, b | The colour of a pixel of the last emulated frame (0-255 each). Raises `getscreenpixel: coordinates out of range` outside 0-255 x 0-239. |
| `emu.reset()` | Presses the reset button; runs Mesen `reset` callbacks. Refused during netplay / hardcore. |
| `emu.isnetplay()` -> boolean | Whether netplay is active. |
| `emu.inputblocked()` -> string or nil | Why a script may not drive the game now (`"netplay is active"`, RetroAchievements hardcore), or nil. For practice tools that feed input: check it before starting, instead of waiting for `joypad.set` to raise. |
| `emu.lagged()` -> boolean | Whether the last frame was a lag frame (the game did not read the controllers). Alias `emu.islagged()`. |
| `emu.lagcount()` -> number | Lag frames since power-on. The same counter as the on-screen display; part of save states. |
| `emu.setlagflag(bool)` | Overrides the lag flag of the current frame. Alias `emu.setislagged`. |

The FCEUX / BizHawk extras on `emu` (`getsystemid`, `softreset`, `poweron`, `totalexecutedcycles`...) are listed on the
[compatibility page](reference-compat.md#emu-extras), the Mesen ones (`emu.read`, `emu.addEventCallback`, `emu.drawString`...)
on the [Mesen page](reference-mesen.md). `FCEU` is the same table as `emu`.

## debugger

| function | description |
|---|---|
| `debugger.getregister(name)` -> number | `name`: `pc`, `a`, `x`, `y`, `s` / `sp`, `p` / `flags`, `cycles`, `scanline`, `dot` (any case). Raises `unknown register 'name' (pc, a, x, y, s, p, cycles, scanline, dot)`. |
| `debugger.setregister(name, value)` | `name`: `pc`, `a`, `x`, `y`, `s` / `sp`, `p`. Raises `cannot set register 'name'`; refused during netplay / hardcore. |
| `debugger.getregisters()` -> table | Same as `emu.getregisters()`. |

`memory.getregister` and `memory.setregister` are the same functions.

## memory

Addresses are CPU addresses ($0000-$FFFF). Reads are **peeks**: they have no side effects (reading $2002 does not clear the
vblank flag, reading a mapper register does not change it). Writes are **pokes**, like the debugger's: they change internal
RAM, PRG RAM and other writable memory, do not trigger write hooks, and cannot change ROM.

| function | description |
|---|---|
| `memory.readbyte(addr)` -> 0-255 | Aliases: `readbyteunsigned`, `peek`. |
| `memory.readbytesigned(addr)` -> -128-127 | |
| `memory.readword(addr)` -> number | Little endian: `addr` is the low byte. Alias `readwordunsigned`. |
| `memory.readwordsigned(addr)` -> number | Little endian, signed. |
| `memory.readwordbe(addr)` -> number | Big endian. |
| `memory.readdword(addr)` -> number | Four bytes, little endian, unsigned. |
| `memory.readbyterange(addr, length)` -> table | `length` bytes (clamped to 0-65536) in a table indexed **from 1**. |
| `memory.writebyte(addr, value)` | Alias `write_u8` is replaced by the [BizHawk version](reference-compat.md#memory-bizhawk-names). |
| `memory.writeword(addr, value)` | Little endian. |
| `memory.writebyterange(addr, table)` | Writes `table[1]` .. `table[#table]` from `addr` on. |
| `memory.getregister(name)`, `memory.setregister(name, value)` | As `debugger.*`. |
| `memory.registerwrite(addr, [length,] fn)` | Calls `fn(address, size, value)` right after the CPU writes to `addr` .. `addr + length - 1` (`size` is always 1). Alias `memory.register`. |
| `memory.registerread(addr, [length,] fn)` | Calls `fn(address, size, value)` right after the CPU reads the range. |
| `memory.registerexec(addr, [length,] fn)` | Calls `fn(address)` before the CPU executes an instruction that starts in the range. Aliases `registerrun`, `registerexecute`. |

Hooks:

* Passing `nil` instead of `fn` removes every hook registered for exactly that range.
* Several hooks may cover one address; they run in the order they were added.
* Hooks run on the emulation thread in the middle of the frame. A memory access made inside a hook does not call hooks again.
* Hooks cost nothing while none is registered; while one exists the CPU reports its bus accesses, which slows emulation.
* Hooks do not fire during netplay.
* The callbacks cannot change the value; Mesen's `emu.addMemoryCallback` can (see the [Mesen page](reference-mesen.md#memory-callbacks)).
* `savestate.load` and the other state loads cannot be called from a hook.
* Raises `bad argument to 'registerwrite' (function expected, got ...)` when the last argument is not a function or nil.

The BizHawk names on `memory` (`read_u8`, `read_u16_be`, `usememorydomain`...) are on the
[compatibility page](reference-compat.md#memory-bizhawk-names).

## ppu

| function | description |
|---|---|
| `ppu.readbyte(addr)` -> 0-255 | A peek of the PPU address space $0000-$3FFF (pattern tables through the mapper, nametables, palette). |
| `ppu.readpalette(index)` -> 0-63 | Palette RAM entry `index` (0-31, mirrors folded as the PPU does). |
| `ppu.getregisters()` -> table | `{ctrl, mask, status, v, t, finex, scanline, dot, scrollx, scrolly, oamaddr}`: $2000 / $2001 / $2002, the internal VRAM address `v`, temporary address `t`, fine X, the current scanline and dot, the frame's scroll position, OAMADDR. |
| `ppu.spritesize()` -> 8 or 16 | The sprite height set in $2000. |

## oam

| function | description |
|---|---|
| `oam.readbyte(index)` -> 0-255 | Byte `index` (0-255) of sprite memory. |
| `oam.read(i)` -> table | Sprite `i` (0-63, clamped). Alias `oam.sprite(i)`. |
| `oam.sprites()` -> table | All 64 sprites, indexed from 1 (`[1]` is sprite 0). |
| `oam.count()` -> 64 | |

A sprite table has `index` (0-63), `x`, `y` (the top row it is displayed on: OAM Y + 1), `rawy` (the OAM byte), `tile`,
`attr`, `palette` (0-3), `behind` (behind the background), `flipx`, `flipy`, `w` (8), `h` (8 or 16, from $2000) and
`visible` (OAM Y below $EF).

## joypad

Buttons are named `A`, `B`, `select`, `start`, `up`, `down`, `left`, `right` (any case). Ports are 1-4 (clamped).

| function | description |
|---|---|
| `joypad.read([port])` -> table | The buttons the console received this frame on `port` (default 1), as booleans under three spellings: `A B select start up down left right`, `A B Select Start Up Down Left Right` and lower case `a b ...`. Alias `readimmediate`. |
| `joypad.get([port])` -> table | With a port: as `read`. Without: BizHawk's form, `{["P1 A"] = ..., ["P1 Up"] = ..., ["P2 Start"] = ...}` for players 1 and 2. Alias `getimmediate`. |
| `joypad.readbyte([port])` -> 0-255 | The same buttons as a byte: bit 0 A, 1 B, 2 Select, 3 Start, 4 Up, 5 Down, 6 Left, 7 Right. |
| `joypad.getdown([port])`, `joypad.getup([port])` -> table | Only the buttons held (or released), each `= true`. |
| `joypad.set(port, buttons)` or `joypad.set(buttons, [port])` | Forces buttons for the **next** emulated frame only. `buttons` is a table of names to booleans; names may carry a player prefix (`"P2 A"`); names that are not mentioned, unknown names and `nil` values leave the button as the player holds it. Alias `joypad.write`. Raises `joypad.set is disabled during netplay`, `joypad.set is disabled in RetroAchievements hardcore mode`, `bad argument #2 to 'set' (table expected, ...)`. |
| `joypad.setanalog(...)` | Accepted and ignored (BizHawk). |

`joypad.set` is applied when the next frame starts, so set it every frame to hold a button:

```lua
for i = 1, 30 do
  joypad.set(1, { right = true, B = true })
  emu.frameadvance()
end
```

While a movie plays its input replaces the script's; while one records, the script's buttons are recorded.

## barcode

The Datach Joint ROM System's barcode reader (mapper 157 games; see [Datach barcodes](../manual/controls.md#datach-barcodes)).
A number is 13 or 8 digits; spaces and dashes are dropped, and a 12- or 7-digit number gets its check digit.

| function | description |
|---|---|
| `barcode.swipe(number)` -> boolean, [reason] | Starts passing the barcode through the reader (it takes a few frames; the game reads it as it passes). `true`, or `false` and the reason: `no barcode reader: the game is not a Datach game`, or why the number is refused (for example `The last digit (the check digit) of 4901234567890 should be 4.`). Raises the netplay and hardcore errors, as `joypad.set`. |
| `barcode.busy()` -> boolean | `true` while a swipe is passing the reader. |
| `barcode.check(number)` -> string or nil, [reason] | The number made whole (`barcode.check('490123456789')` is `'4901234567894'`), or `nil` and why it is refused. Changes nothing. |

```lua
-- swipe a card when the game shows its "swipe" screen (here: a frame number found by watching)
emu.registerbefore(function()
  if emu.framecount() == 1200 then print(barcode.swipe('4901234567894')) end
end)
```

`NesTest luatest` checks the swipe, `busy`, `check`, the refusals and the netplay block on a mapper 157 board.

## savestate

States made by the script live in memory (they are not files and disappear when the script stops).

| function | description |
|---|---|
| `savestate.create([n])` -> number | A handle for a state. Without `n` the next free number; with `n` that number. Alias `savestate.object`. |
| `savestate.save(handle)` | Saves the whole machine into the handle; runs `savestate.registersave` / `event.onsavestate` / Mesen `stateSaved` callbacks with the handle. Raises `no ROM loaded`. |
| `savestate.load(handle)` | Loads it; runs the load callbacks. Raises `savestate.load: that state was never saved`, `savestate.load cannot be used from memory/exec hooks`, `savestate.load: not available while a movie is recording or playing (or in the TAS editor)` (desktop wording; Android: `... recording or playing`), and the netplay / hardcore errors. |
| `savestate.has(handle)` -> boolean | Whether the handle holds a state. |

The emulator's own numbered slots (`savestate.saveslot(n)`, `savestate.loadslot(n)`), the callbacks
(`registersave`, `registerload`) and BizHawk's `memorysavestate` are on the [compatibility page](reference-compat.md#savestate-slots-and-memorysavestate).

## gui

Coordinates are NES pixels (0-255 x 0-239) unless `gui.space("screen")` is active; see [Drawing and canvases](canvas.md).
Colour arguments accept every [colour format](#colours). The BizHawk and FCEUX drawing names (`drawText`, `drawBox`,
`drawRectangle`, `drawline`, `transparency`, `register`...) are on the [compatibility page](reference-compat.md#gui-bizhawk-and-fceux-names).

| function | description |
|---|---|
| `gui.text(x, y, text, [color], [outline], [size])` | Text at `x, y` (top left). Default white with a black outline; `outline` `"clear"` = none. `size`: font pixels per NES pixel (default 1; in screen space screen pixels, default 2). `\n` starts a line. Called with a fifth argument that is a string but not a colour, it is BizHawk's `gui.text(x, y, text, color, anchor)` (see the [compatibility page](reference-compat.md#gui-bizhawk-and-fceux-names)). Alias `gui.drawtext`. |
| `gui.text(x, y, text, options)` | Smooth text with an options table (`font`, `size`, `bold`, `color`, `back`, `outline`, `shadow`, `align`); see [Smooth text](canvas.md#smooth-text). Also for `gui.textbox`. |
| `gui.font([font or options])` | Sets the face and style `gui.text`, `textbox`, `hud`, `hudbox` and `measure` use from now on: `"sans"`, `"bold"`, `"mono"` or an options table; `"pixel"` or no argument gives the 5x7 font back. Raises `font: unknown font '...' (sans, bold, mono, pixel)`. |
| `gui.textbox(x, y, text, [color], [back], [size])` | Text on a box; `back` defaults to black at 69% opacity (`0xB0000000`). |
| `gui.hud(anchor, text, [color], [outline], [size], [dx], [dy])` | Text anchored inside the picture. `anchor`: `tl` / `topleft`, `tr` / `topright`, `bl` / `bottomleft`, `br` / `bottomright`, `top`, `bottom`, `center` (also `t`, `b`, `c`, `middle`, `centre`; `-`, `_` and spaces are ignored). Consecutive calls to one anchor stack. `dx, dy`: offset in NES pixels. Raises `unknown hud anchor '...' (tl, tr, bl, br, top, bottom, center)`. |
| `gui.hudbox(anchor, text, [color], [back], [size], [dx], [dy])` | Anchored text on a box. `gui.hud` and `gui.hudbox` also take an options table as the third argument: `(anchor, text, options, [dx], [dy])`. |
| `gui.measure(text, [size or options])` -> w, h | The size `gui.text` would cover, in NES pixels: `(columns x 6 - 1) x size`, `(lines x 8 - 1) x size` for the pixel font; with `gui.font` set or an options table, the smooth text's exact width and height (lines' tops to the last line's descender). |
| `gui.box(x1, y1, x2, y2, [fill], [outline], [thickness])` | A rectangle with inclusive corners. No colours: a white outline. Only `fill`: a solid box (the outline is the fill colour, opaque). `nil` fill and an outline: outline only. `thickness` in NES pixels (default 1). Aliases `gui.rect`, `gui.drawbox`. |
| `gui.drawrect(x, y, w, h, [line], [fill])` | BizHawk argument order: top left, width, height, outline (default white), fill. Alias `gui.drawRectangle`. |
| `gui.line(x1, y1, x2, y2, [color], [thickness])` | Anti-aliased line, default white, thickness in NES pixels. Alias `gui.drawline`. |
| `gui.pixel(x, y, [color])` | One NES pixel, default white. Aliases `gui.setpixel`, `gui.drawpixel`, `gui.drawPixel`. |
| `gui.circle(x, y, r, [fill], [outline], [thickness])` | Anti-aliased circle around `x, y`. Called with exactly four arguments, the colour is the outline (FCEUX). |
| `gui.graph(id, value, x, y, w, h, [min], [max], [color], [label])` | A rolling line graph: keeps the last `w` values (2-2000) of the series `id`, one per frame (a second call in the same frame replaces that frame's value), and draws them in a box with a zero line (when `min < 0 < max`) and `label value` in its corner. `min` default 0, `max` default 255, `color` default `#40FF40`. Raises `graph: width and height must be at least 2`. |
| `gui.graphreset([id])` | Forgets the values of one series, or of all. |
| `gui.opacity(a)` | Multiplies the alpha of everything drawn afterwards by `a` (0-1, clamped). |
| `gui.space([space])` -> string | `"nes"` (or `"game"`) / `"screen"` (or `"view"`, `"window"`); returns the current space. Raises `gui.space: use "nes" or "screen"`. |
| `gui.mouse()` -> table | `{x, y, picturex, picturey, inside, left, right, middle}`: the pointer in the view's output pixels (bars included; -1 outside the view) and in picture pixels (-1 when not over the picture). |
| `gui.margin(side)` -> surface | A surface for the bar beside the picture: `"left"`, `"right"`, `"top"`, `"bottom"`. Methods `size()` -> w, h (output pixels, as last drawn), `width()`, `height()`, and the drawing functions `text`, `textbox`, `box` / `rect`, `drawrect`, `line`, `pixel`, `circle`, `graph`, `measure`, `inputdisplay` in the bar's own output pixels, clipped to it, and `mouse()` -> `{x, y, inside, left, right, middle}`: the pointer in the bar's pixels (x = y = -1 when it is not over the bar; a touch on Android counts as the left button). See [Drawing beside the picture](canvas.md#drawing-beside-the-picture-margins). Raises `gui.margin: use "left", "right", "top" or "bottom"`. |
| `gui.reserve([side], [px])` | Shrinks the picture so the bar on `side` is at least `px` output pixels; `px` 0 gives it back, no arguments clears all. Ignored under a TV or handheld frame. Cleared when the script stops. |
| `gui.view()` -> table | The view as last drawn: `width`, `height`, and the picture's `x`, `y`, `picturewidth`, `pictureheight` (output pixels; zeros before the first draw). |
| `gui.persist([on])` | `true` (or no argument): the drawing list is no longer cleared every frame. `false`: back to normal. |
| `gui.clear()` | Removes everything drawn so far. Aliases `gui.cleartext`, `gui.clearscreen`, `gui.clearGraphics`. |
| `gui.parsecolor(color)` -> number | The colour as `0xAARRGGBB`. Raises `unknown color`. |
| `gui.getpixel(x, y)` -> r, g, b | As `emu.getscreenpixel`. Raises `getpixel: coordinates out of range`. |
| `gui.screenwidth()` -> 256, `gui.screenheight()` -> 240 | |
| `gui.canvas(w, h, [title])` | Creates a canvas; see [Canvases](#canvases). Also `gui.createcanvas`, `gui.createCanvas`. |
| `gui.inputdisplay(...)` | Same as `inputdisplay.draw`. |

## Colours

| form | example | meaning |
|---|---|---|
| name | `"red"` | `black white red green lime blue yellow cyan magenta orange gray grey darkgray lightgray pink purple brown teal gold skyblue chartreuse navy maroon olive silver darkred darkgreen darkblue violet indigo` (any case); `clear`, `transparent`, `none` = transparent |
| `#RGB`, `#RRGGBB` | `"#F80"`, `"#FF8800"` | opaque |
| `#RRGGBBAA` | `"#FF880080"` | with alpha (`00` transparent, `FF` opaque) |
| `0x` string | `"0xFF8800"` | as `#` |
| FCEUX partial hex | `"#FF88"` | FCEUX's rule: the digits fill `RRGGBBAA` from the left; alpha is `FF` when two or more digits are missing |
| FCEUX palette | `"P00"` .. `"P3F"` | an entry of the current NES palette |
| number | `0xFF8800`, `0x80FF0000` | `0xAARRGGBB`; a number up to `0xFFFFFF` is opaque RGB |
| table | `{255, 136, 0}`, `{r = 255, g = 136, b = 0, a = 128}` | 0-255 values; alpha defaults to 255 |
| `nil`, `false`, `""` | | transparent / not given (the function's default) |

Mesen's drawing functions read **numbers** in Mesen's format instead (alpha inverted); see the [Mesen page](reference-mesen.md#drawing).

## inputdisplay

The app's input display shows the input each player's console received, as a small drawing of each controller
(**diagram**) or a line of text (`P1 <^v> Y B X A L R Sel St`, held buttons lit). Scripts can change its look while they run
and draw the same drawings anywhere. These functions use the **running console's** input layout. If the host has no input
display (the test tool), the script gets one of its own that nothing shows.

| function | description |
|---|---|
| `inputdisplay.get()` -> table | `{enabled, mode, corner, size, scale, opacity, players, x, y, script}`: `mode` `"text"` / `"diagram"`; `corner` `"topleft"`, `"topright"`, `"bottomleft"`, `"bottomright"`; `size` `"small"` / `"medium"` / `"large"`; `scale` the resulting factor; `opacity` 0-1; `players` a list of player numbers; `x, y` only when a script placed it; `script` = a script changed it. |
| `inputdisplay.set(fields)` | Changes the display while the script runs; any of `enabled` (boolean), `mode`, `corner` (also `tl tr bl br`), `size` (also `s m l`), `scale` (0.25-8, overrides `size`), `opacity` (0-1, at least 0.1 is used), `x` and `y` (both, -4096 to 4096 game pixels; places it instead of the corner), `players` (a list of 1-8, a number, or `"all"`). The user's settings are not changed: they return when the script stops. Raises `inputdisplay.set: unknown field '...'`, `... must be a number from A to B`, `give both x and y (or a corner)`, `players are numbers from 1 to 8`, `unknown corner`, `unknown mode`, `unknown size`. |
| `inputdisplay.reset()` | Back to the user's settings now. |
| `inputdisplay.draw(x, y, who, [input], [options])` -> w, h | Draws one controller (`who` = player number 1-n) or device (`who` = a device name from `input.layout()`, any case: on the NES `"Zapper"`, `"Paddle"`, `"Power Pad"`...) with its top left at `x, y` (current `gui.space`; canvas pixels on a canvas). `input`: `nil` = what the console received this frame; a table of button / control names to booleans or numbers (`{A = true, Up = true}`, `{X = 120, Y = 80, Trigger = true}`); or, for a player, a number = the raw button mask. `options`: `{mode = "text"/"diagram", scale, opacity, label = true/false/"text", backdrop = true/false}`; defaults: the display's mode and size, the player label when the mode is text or the system has more than one port, a backdrop. Returns the size drawn. Raises `inputdisplay.draw: player N does not exist (1 to M)`, `no device '...' (devices: ...)`, `no button '...' on <port> (<buttons>)`, `no control '...' on the <device> (...)`, `unknown option '...'`. Also `gui.inputdisplay`. |
| `inputdisplay.text(who, [input], [label])` -> string | The text form, released buttons as dots: `"P1 .^.. . A ... .."`. `label` `false` leaves out `P1`; a string replaces it. |
| `inputdisplay.size(who, [options])` -> w, h | What `draw` would cover. |

A device given a position without its "aimed" control is drawn as aimed.

## input.layout

`input.layout()` -> table describes the running console:

```
{
  system = "nes",                -- nes gb gbc snes gba vb pokemini gw sg1000 sms gg md 32x segacd vic20 c64, or a plugin platform's id
  name = "...",                  -- the system's display name
  ports = {                      -- one per controller port
    { player = 1, name = "...", connected = true, buttons = { "A", "B", "Select", "Start", "Up", "Down", "Left", "Right" } },
    ...
  },
  devices = {                    -- other input devices the layout describes
    { name = "Zapper", connected = false, controls = {
        { name = "X", kind = "axis", min = 0, max = 255 }, ... } },   -- kind: "button", "axis" or "valid"
  },
  keyboard = {                   -- computers only (VIC-20, C64): nil on a console
    name = "...", width = ..., height = ...,     -- the drawing's size in key units
    keys = { { name = "Return", label = "RETURN", shifted = nil, x = ..., y = ..., w = ..., h = ...,
               role = "shift", locking = true }, ... },   -- role (shift, ctrl, ...) and locking only on keys that have them
  },
}
```

Button names and order are the system's own (Super NES: `B Y Select Start Up Down Left Right A X L R`). The test suite checks
the NES (4 ports; devices Zapper and ten more, the Jissen Mahjong controller and the Famicom expansion devices among them), Game
Boy (1 port, 1 device), Super NES (5 ports, the multitap's among them; 4 devices) and Game Boy Advance (1 port) layouts. The `input` table also holds the [mouse stubs](reference-compat.md#stubs) `input.get`, `input.read`,
`input.getmouse` and `input.update`.

The Super NES, Mega Drive, PC Engine, PlayStation, Commodore 64, Master System, Atari computers and plugin platforms' layouts
list their light guns, mice, paddles, dials and trackballs too (for example `"Light gun"`, `"Justifier 2"`, `"Mouse (port 2)"`,
`"Paddle X (port 1)"`, `"Trak-Ball 2"`, `"Driving controller (left)"`, `"neGcon twist (port 1)"`), `connected` only while the
port holds that device (the Controller ports choice).

### Driving the devices

| Function | Does |
|---|---|
| `input.set(device, values)` | Sets controls of a device of `input.layout().devices` for the next frame (any case): a light gun's `X`, `Y` (0-65535, fractions of the picture), `Aim`, `Trigger`, `A`, `B`, `C`, `Start`; a mouse's or trackball's `dX`, `dY` (-128 to 127, the movement this frame), `Left`, `Right`, `Middle`, `Start`; a paddle's or other axis's `Position` (0-255, 128 the centre), `Button`, `Button 2`; a dial's `Turn` (-128 to 127), `Button`, `Button 2`; a device's own controls (the neGcon's `I`, `II`, `L`). Numbers are clamped to the control's range. Raises `input.set: no device '...'` and `... has no '...'`. |
| `input.plug(port, choice)` | Plugs `choice` (a name from the port's choices, or its number from 1) into `port` (a port's name, `"Port 1"`, or its number from 1) for the next frame, so a script can play with a device the menu has not chosen. Raises `input.plug: no port '...'`, `... takes ...` (the choices). |
| `input.plugs()` -> table | What each port held in the last frame: `{ ["Port 1"] = "Paddles", ... }`. |

Both write into the frame after the apps' own input (as `joypad.set` does), so movies record them and run-ahead replays
them; they hold for one frame (call them every frame to keep a device turned), and they are refused during netplay and in
hardcore mode. Example, a paddle swept across on the C64:

```lua
input.plug("Port 1", "Paddles")
local x = 0
while true do
  input.plug("Port 1", "Paddles")
  input.set("Paddle X (port 1)", { Position = x, Button = (x % 64) < 4 })
  x = (x + 2) % 256
  emu.frameadvance()
end
```

### Keyboards

On a system with a keyboard (`input.layout().keyboard` is not nil):

| Function | What it does |
|---|---|
| `input.keys()` -> table | the names of the keys held in the frame last applied |
| `input.keydown(name)` -> boolean | whether that key is held in the frame last applied |
| `input.presskey(name, [frames])` | holds the key from the next frame for `frames` frames (default 1; 0 releases it) |
| `input.type(text)` -> number | types the text like a paste (one key at a time, at a rate the firmware reads); returns the characters queued |
| `input.typing()` -> number | characters still to type |
| `input.canceltyping()` | stops typing and releases the keys `presskey` holds |

Keys are named as in `input.layout().keyboard.keys` (any case). The keys a script presses or types are added to the user's
before the frame, so a movie records them. On a system without a keyboard these raise `this system has no keyboard`; an
unknown name raises `no key '...' (keys: ...)`.

```lua
input.type('10 PRINT "HELLO"\nRUN\n')
```

## Canvases

`gui.canvas(width, height, [title])` and `gui.createcanvas(width, height, [x], [y], [title])` (also `gui.createCanvas`)
return a canvas object. A string third argument is the title; numbers are the window position (screen pixels). Size 1-2048
in each direction, at most 8 per script. Raises `createcanvas: canvas size must be 1..2048 pixels (got WxH)` and
`createcanvas: at most 8 canvases`. See [Drawing and canvases](canvas.md#canvases) for how they are drawn and shown.

Fields: `c.width`, `c.height`, `c.id`. Methods are called as `c:name(...)` or `c.name(...)`. After `c:close()` every method
except `getwidth` / `getheight` raises `the canvas was closed`.

| method | description |
|---|---|
| `c:clear([color])`, `c:Clear([color])` | Fills the canvas (default black) and discards queued drawing. |
| `c:text`, `c:drawtext`, `c:textbox`, `c:hud`, `c:hudbox`, `c:box`, `c:rect`, `c:drawrect`, `c:line`, `c:pixel`, `c:circle`, `c:graph`, `c:measure` | The `gui.*` function of that name drawing on the canvas (canvas pixels, full opacity). |
| `c:inputdisplay(x, y, who, [input], [options])`, `c:DrawInputDisplay(...)` | `inputdisplay.draw` on the canvas. |
| `c:refresh()`, `c:Refresh()` | Rasterizes the queued drawing and shows it now (otherwise this happens at the end of the frame). |
| `c:settitle(title)`, `c:title(title)`, `c:SetTitle(title)` | The window title. |
| `c:SetLocation(x, y)` | The window position in screen pixels. |
| `c:getmouse()` -> table | `{x, y, left, right, middle, inside}`: the pointer in canvas pixels (-1 outside) and the buttons. |
| `c:GetMouseX()`, `c:GetMouseY()` -> number | The pointer in canvas pixels (-1 outside). |
| `c:close()`, `c:Close()` | Closes the canvas. |
| `c:getwidth()`, `c:getheight()` | The size (still work after close). |
| `c:DrawText(x, y, text, [fore], [back], [size], [family], [style], [halign], [valign])`, `c:DrawString` | As `gui.drawText`. |
| `c:DrawRectangle(x, y, w, h, [line], [fill])`, `c:DrawBox(x1, y1, x2, y2, [line], [fill])`, `c:DrawLine(x1, y1, x2, y2, [color])`, `c:DrawPixel(x, y, [color])` | As `gui.drawRectangle`, `gui.drawBox`, `gui.drawLine`, `gui.pixel`. |
| `c:DrawEllipse(x, y, w, h, [line], [fill])`, `c:DrawPolygon(points, [x], [y], [line])`, `c:DrawAxis(x, y, size, [color])` | As the `gui.*` versions (an ellipse is drawn as a circle of the mean radius; polygons as outlines). |
| `c:DrawArc(x, y, w, h, start, sweep, [line])`, `c:DrawPie(x, y, w, h, start, sweep, [line])` | An arc of the ellipse in the box, angles in degrees clockwise from +x, drawn as line segments; a pie adds the two radii (not filled). |
| `c:DrawImage`, `c:DrawImageRegion`, `c:DrawIcon` | Ignored; the console notes once that scripts cannot read image files. |
| `c:ClearImageCache`, `c:SetDefaultForegroundColor`, `c:SetDefaultBackgroundColor`, `c:SetDefaultTextBackground` | Accepted and ignored. |

## movie

What the script sees of the movie or TAS editor project (FCEUX and BizHawk names). Scripts cannot start or stop movies.

| function | description |
|---|---|
| `movie.active()` -> boolean | A movie is recording or playing. Alias `movie.isloaded`. |
| `movie.mode()` -> string or nil | `"record"`, `"playback"`, or `nil` without a movie. |
| `movie.framecount()` -> number | The movie's frame; without a movie, `emu.framecount()`. |
| `movie.length()` -> number | Alias `getlength`. |
| `movie.rerecordcount()` -> number | Alias `getrerecordcount`. |
| `movie.readonly()` -> boolean | Alias `getreadonly`. |
| `movie.name()` -> string | The movie's file path. Aliases `getname`, `filename`. |
| `movie.ispoweron()`, `movie.isfromsavestate()` -> boolean | Whether the active movie starts from power-on or from a save state. |
| `movie.rerecordcounting()`, `movie.stop()`, `movie.close()` | Accepted and ignored. |

On Android the host does not report movies to scripts, so `movie.active()` is always false there (unverified in a running
app; the Android host does not provide the movie information the desktop host does).

## layers

The running game's layer switches, the same ones as **View > Layers** ([Display > Layers](../manual/display.md#layers) lists
each system's): only the picture changes, never the game. Names are the menu's (`"BG"`, `"sprites"`, `"plane A"`, `"OBJ
(priority 2)"`...), case ignored. A change is refused, not raised: the call returns `false` and the reason, for an unknown
name, on a system without switches, and in netplay, while a movie records or plays and in hardcore mode (then the picture is
the console's whatever the script set). A change made by a script stays when the script stops, as one made in the menu.

| function | description |
|---|---|
| `layers.list()` -> table | One entry per layer, in the console's order: `{name=, shown=, top=, cantop=}` (`top`: drawn in front now; `cantop`: may be put in front). |
| `layers.options()` -> table | The system's priority options: `{name=, on=}`. |
| `layers.set(name, shown)` -> true, or false and the reason | Shows (`true`, or no second argument) or hides a layer. |
| `layers.priority(option, on)` -> true, or false and the reason | Turns a priority option on (`true`, or no second argument) or off. `layers.priority("top", layer)` is `layers.top(layer)`. |
| `layers.top(layer)` -> true, or false and the reason | Draws that layer in front of all others; `layers.top(nil)` goes back to the console's order. |
| `layers.reset()` -> true, or false and the reason | Every layer shown, the console's order, every option off. |
| `layers.locked()` -> string or nil | Why the switches are off now (`"off in netplay"`, `"off while a movie records or plays"`, `"off in hardcore mode"`), or `nil`. |

```lua
layers.set("sprites", false)      -- the background alone
local ok, why = layers.set("BG4", false)
if not ok then print(why) end     -- on the NES: no layer named "BG4" (layers.list() names them)
layers.reset()
```

## Lag counter

`emu.lagged()`, `emu.lagcount()` and `emu.setlagflag()` (above) read the core's own lag counter: a frame in which the game
did not read $4016 / $4017 is a lag frame. It is part of save states and is the same counter as the on-screen display.
