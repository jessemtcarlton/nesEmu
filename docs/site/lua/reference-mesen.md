# Mesen compatibility

[Lua manual](index.md) | [API reference](reference.md) | [BizHawk / FCEUX compatibility](reference-compat.md) | [Documentation home](../index.md)

Scripts written for Mesen 2 / MesenCE, and most Mesen 0.9.x scripts, run unchanged. Mesen's functions live on the same `emu`
table as the FCEUX / BizHawk ones; Mesen uses camelCase names, so nothing collides (`emu.reset()` exists in both and does the
same thing). The implementation is `src/NesCore/Scripting/LuaHost.Mesen.cs` and `LuaHost.Mesen2.cs`, written from Mesen's
public API documentation, and `LuaHost.SystemApi.cs` for the other systems ([below](#other-systems)).

Mesen runs Lua 5.4; BeamRacer's engine is Lua 5.2 (MoonSharp), so scripts are translated as they load: the integer operators
`&`, `|`, `~` (binary and unary), `<<`, `>>` and `//` become calls of helper functions (64-bit integers, `>>` logical as in
Lua 5.3; an operand without an integer value raises `number has no integer representation`), keeping the line numbers of
errors. `math.tointeger`, `math.type`, `math.ult`, `math.maxinteger` and `math.mininteger` are there too. Code given to
`load`, `loadstring`, `dofile` and `require` is translated the same way.

Enum tables (`emu.memType`, `emu.eventType`, ...) raise an error for a name they do not have:
`emu.memType.snesMemory is not supported in BeamRacer (NES memory types: ...)`, so a script for another console fails at the
line that needs it instead of passing `nil` along.

## Colours

Mesen colours are numbers `0xAARRGGBB` with **inverted alpha**: `0x00` is opaque and `0xFF` transparent. So `0xFFFFFF` is
opaque white and `0x80000000` is about 50% black. Strings and tables use the [native formats](reference.md#colours).

## Memory

| function | description |
|---|---|
| `emu.read(addr, memType, [signed])` -> number | One byte. Alias `emu.read8`. |
| `emu.readWord(addr, memType, [signed])`, `emu.readDword(addr, memType, [signed])` | Two / four bytes, little endian. Aliases `read16`, `read32`, `readDWord`. |
| `emu.write(addr, value, memType)`, `emu.writeWord`, `emu.writeDword` | Aliases `write8`, `write16`, `write32`, `writeDWord`. Refused during netplay / hardcore. Raises `emu.write: this memory type is read-only`. |
| `emu.getMemorySize(memType)` -> number | |

`emu.memType` values:

| Mesen 2 name | Mesen 0.9 name | memory |
|---|---|---|
| `nesMemory` | `cpu` | CPU address space **with side effects**, like a real access: reading $2002 clears vblank, writing $2006 / $2007 / mapper registers acts |
| `nesDebug`, `nesMemoryDebug` | `cpuDebug` | CPU address space without side effects (peek / poke). A missing `memType` is this too |
| `nesPpuMemory` | `ppu` | PPU address space; writes reach CHR RAM, nametables and palette without bus side effects |
| `nesPpuDebug` | `ppuDebug` | the same |
| `nesPaletteRam`, `paletteRam` | `palette` | 32 bytes of palette RAM |
| `nesSpriteRam`, `spriteRam` | `oam` | 256 bytes of OAM |
| `nesSecondarySpriteRam`, `secondarySpriteRam` | `secondaryOam` | 32 bytes of secondary OAM |
| `nesPrgRom` | `prgRom` | PRG ROM (writable, as in Mesen's debugger) |
| `nesChrRom` | `chrRom` | CHR ROM (empty when the cartridge has CHR RAM) |
| `nesChrRam` | `chrRam` | CHR RAM (empty when it has CHR ROM) |
| `nesWorkRam`, `nesSaveRam` | `workRam`, `saveRam` | both are the cartridge's PRG RAM |
| `nesInternalRam`, `internalRam` | | 2 KB internal RAM |
| `nesNametableRam`, `nametableRam` | | the console's 2 KB nametable RAM |

## Events

`emu.addEventCallback(fn, type)` -> reference; `emu.removeEventCallback(reference, type)` -> boolean. Raises
`emu.addEventCallback: unknown event type N`.

| `emu.eventType` | when `fn()` runs |
|---|---|
| `startFrame` | at the start of each frame (with `emu.registerbefore`) |
| `inputPolled` | after `startFrame`, before the frame: `emu.setInput` here affects this frame |
| `endFrame` | after each frame; drawing made here appears on that frame |
| `nmi`, `irq` | when the CPU fetches the NMI / IRQ vector (IRQ also fires for BRK) |
| `reset` | reset button, power cycle, `emu.reset()` |
| `stateLoaded`, `stateSaved` | the user's slot loads / saves (menu or hotkeys); script loads (`savestate.load` / `loadslot`, `emu.loadSavestate` / `loadSavestateAsync`) and saves (`savestate.save` / `saveslot`; `emu.saveSavestate` and `saveSavestateAsync` do not call it). The same callbacks as `event.onloadstate` / `onsavestate` |
| `scriptEnded` | when the script stops |
| `codeBreak` | whenever the debugger stops (breakpoints, steps, `emu.breakExecution`); the callback may call `emu.resume()` / `emu.step()` |
| `spriteZeroHit` | when the PPU sets the sprite 0 hit flag, mid-frame |

## Memory callbacks

`emu.addMemoryCallback(fn, type, start, [end], [cpuType], [memType])` -> reference;
`emu.removeMemoryCallback(reference, ...)` -> boolean.

* `type`: `emu.callbackType.read`, `write`, `exec` (Mesen 0.9: `emu.memCallbackType.cpuRead`, `cpuWrite`, `cpuExec`,
  `ppuRead`, `ppuWrite`).
* `fn(address, value)` runs after the access; for `exec` before the instruction, with the opcode as `value`.
* A number returned from a **read** callback is the value the CPU receives (memory is unchanged). A number returned from a
  **write** callback replaces the value written to internal RAM or PRG RAM.
* `memType`: CPU memory (default), `nesInternalRam` (addresses $000-$7FF), `nesWorkRam` / `nesSaveRam` (addresses
  $0000-$1FFF, relative to $6000). Other types raise
  `emu.addMemoryCallback is not supported in BeamRacer for this memory type (CPU memory, internal RAM and work RAM only)`.
* **PPU callbacks**: `ppuRead` / `ppuWrite`, or `read` / `write` with memType `nesPpuMemory` / `ppu` (PPU addresses),
  `nesChrRom` / `nesChrRam`, `nesNametableRam` (relative to $2000) or `nesPaletteRam` (relative to $3F00). They run for every
  VRAM access made through $2007; the PPU's rendering fetches do not call them.

## Drawing

Drawing uses NES pixels and appears with the frame it was drawn in. Every drawing function takes two optional trailing
arguments: `frameCount` (how many frames the drawing stays, default 1) and `delay` (frames before it appears, default 0).

| function | description |
|---|---|
| `emu.drawString(x, y, text, [textColor], [backColor], [maxWidth], [frameCount], [delay])` | Mesen 2 argument order; `maxWidth` wraps the text. Default white, no background. |
| `emu.drawRectangle(x, y, w, h, [color], [fill], [frameCount], [delay])` | Outline, or filled when `fill` is true. |
| `emu.drawLine(x, y, x2, y2, [color], [frameCount], [delay])` | |
| `emu.drawPixel(x, y, color, [frameCount], [delay])` | |
| `emu.clearScreen()` | Removes everything drawn, including timed drawings. |
| `emu.measureString(text, [maxWidth])` -> `{width, height}` | |
| `emu.getScreenSize()` -> `{width = 256, height = 240}` | |
| `emu.getPixel(x, y)` -> number | `0xRRGGBB` of the emulated frame (0 outside). |
| `emu.getScreenBuffer()` -> table | 256 x 240 values `0xRRGGBB`, indexed from 1. |
| `emu.setScreenBuffer(buffer)` | Draws a 256 x 240 table of Mesen colours over the picture. |
| `emu.selectDrawSurface(surface, [scale])` | `emu.drawSurface.consoleScreen` (NES pixels, scale must be 1) or `scriptHud` (Mesen 2's HUD: `scale` 1-4, default 2, times the console resolution, so `scriptHud` at scale 2 has 512 x 480 half-pixel coordinates). Raises `invalid draw surface value`, `scale for the console screen must be 1`, `scale for the script HUD must be between 1 and 4`. |
| `emu.getDrawSurfaceSize([surface])` -> table | `{width, height, visibleWidth, visibleHeight, overscan = {top, bottom, left, right}}`. |

Text uses **Mesen's font metrics**: a proportional advance of 2 to 7 pixels per character, 9-pixel lines, Mesen's wrapping and
its background box (from one pixel above to one pixel below each line), so `measureString` and layouts match Mesen. The letter
shapes are the 5x7 glyphs of the native font.

## State and input

| function | description |
|---|---|
| `emu.getState()` -> table | `cpu = {a, x, y, sp, pc, status, ps, cycleCount}`, `ppu = {frameCount, scanline, cycle, control, mask, status, videoRamAddr, tmpVideoRamAddr, xScroll, spriteRamAddr, writeToggle}`, `frameCount`, `masterClock`, `region`; the same values under Mesen 2's flat keys (`state["cpu.pc"]`, `state["ppu.scanline"]`). |
| `emu.setState(table)` | Sets the CPU registers (`cpu.a` ... `cpu.ps` / `cpu.status`) and the PPU fields below, nested or flat. Refused during netplay / hardcore. |
| `emu.setPpuState(table)` | `control`, `mask`, `status` (bits 5-7), `videoRamAddr`, `tmpVideoRamAddr`, `xScroll`, `writeToggle`, `spriteRamAddr`; plain keys, under `state`, or `ppu.*`. |
| `emu.getInput([port])` -> table | `{a, b, select, start, up, down, left, right}`; `port` is **0-based** (0-3). |
| `emu.setInput(input, [port])` (Mesen 2) or `emu.setInput(port, input)` (0.9) | `true` / `false` force a button for the next frame (or this frame from an `inputPolled` callback); `nil` leaves it. Raises `emu.setInput is disabled during netplay` / hardcore. |
| `emu.isKeyPressed(name)` -> boolean | Mesen key names: `"A"`-`"Z"`, `"0"`-`"9"`, `"F1"`-`"F24"`, `"Left Arrow"` (or Mesen 0.9's `"Left"`), `"Space"`, `"Enter"`, `"Esc"`, `"Left Shift"`, `"Ctrl"`, `"Numpad 5"`, `"Mouse Left"` and the rest of Mesen's list. Desktop: the keyboard while BeamRacer has the focus. Android: hardware keyboard and gamepad keys. Raises `emu.isKeyPressed: invalid key name '...'`. |
| `emu.getMouseState()` -> table | `{x, y, relativeX, relativeY, left, middle, right}`: `x, y` in NES pixels over the picture, -1 outside; `relativeX / Y` 0-1. Android: touch or a mouse. |

## Save states

| function | description |
|---|---|
| `emu.saveSavestate()` -> string | The whole machine as a string of bytes. Raises `no ROM loaded`. |
| `emu.loadSavestate(state)` -> true | Raises `emu.loadSavestate: not a valid save state (...)`, `... cannot be used from memory callbacks` and the movie / netplay / hardcore errors. Runs the `stateLoaded` callbacks with -1. |
| `emu.saveSavestateAsync(slot)`, `emu.loadSavestateAsync(slot)` -> boolean | In-memory slots of the script (not the emulator's slots); load returns false for an empty slot. |
| `emu.getSavestateData(slot)` -> string, `emu.clearSavestateData(slot)` | `""` for an empty slot. |

## Execution control

These use the debugger, the same one the debugger window shows. It is attached when a script first needs it and released when
the script stops.

| function | description |
|---|---|
| `emu.breakExecution()` | Stops at the next instruction. Raises `emu.breakExecution: no ROM loaded`. |
| `emu.step(count, [stepType])` | `emu.stepType`: `step` (instructions, default), `stepOut`, `stepOver`, `cpuCycleStep`, `ppuStep` (dots), `ppuScanline`, `ppuFrame`, `specificScanline` (stop when scanline `count` starts), `runToNmi`, `runToIrq`. Raises `emu.step: count must be >= 1`, `invalid step type`. |
| `emu.execute(count, [type])` | Mesen 0.9: `emu.executeCountType.cpuCycles`, `ppuCycles`, `cpuInstructions` (default). |
| `emu.resume()` | Continues after a stop. |
| `emu.stop([exitCode])` | Ends the script and pauses the emulation (Mesen stops the game). The console shows `emu.stop(N): script ended, emulation stopped.` |
| `emu.rewind(seconds)` | Goes back through the rewind history. Needs rewind turned on; not with the debugger attached, a movie, the TAS editor, netplay or hardcore mode. Called from a memory callback it happens at the end of the frame. Raises `emu.rewind: seconds must be >= 1` and `emu.rewind: <reason>`. |

Stops land on instruction boundaries (the first one at or after the target). When a script stops the emulation, the desktop
app opens the debugger window (Android: the debug screen) so you can continue; a stop the script asked for is continued when
the script ends.

## Debug information

| function | description |
|---|---|
| `emu.getLabelAddress(label)` -> table or nil | Mesen 2's `{address, memType}` (RAM labels: `nesInternalRam`, PRG labels: a `nesPrgRom` offset, registers: `nesMemory`). Labels come from the debugger, or from the ROM's `.mlb` / `.nl` / `.dbg` / user label files. The table also works as a number (the CPU address, as Mesen 0.9 returned): `emu.read(emu.getLabelAddress("x"), ...)`, `+`, `-`, comparisons, `..`. Raises `emu.getLabelAddress: label cannot be empty`. |
| `emu.convertAddress(address, [memType])` -> table or nil | A CPU address -> `{address, memType}` of the internal RAM / work or save RAM / PRG ROM byte it reaches now; such an offset (or a CHR ROM offset) -> the CPU (PPU) address that maps it now; `nil` when unmapped. Alias `emu.getAddressInfo`. Raises `invalid memory type`, `address is out of range`. |
| `emu.getPrgRomOffset(addr)`, `emu.getChrRomOffset(addr)` -> number | Mesen 0.9: the ROM offset, or -1. |
| `emu.getAccessCounters(memType, counterType)` -> table | One entry per byte, indexed from 0. `emu.counterType`: `readCount`, `writeCount`, `execCount`, `lastReadClock`, `lastWriteClock`, `lastExecClock` (master clock). For `nesMemory`, `nesInternalRam`, `nesPrgRom`, `nesWorkRam` / `nesSaveRam`; PPU memory types read as zeros. |
| `emu.resetAccessCounters()` | |
| `emu.getCdlData(memType)` -> table | `nesPrgRom` / `nesChrRom`: CDL flags per byte, indexed from 0 (bit 0 code, bit 1 data, as in Mesen; FCEUX-compatible bits above). Raises `emu.getCdlData: this memory type does not support CDL data (prgRom and chrRom do)`. |

Counting starts when the script is loaded if its source mentions `AccessCounters` (otherwise at the first call) and costs
nothing when unused. The code/data logger runs from the script's start when its source mentions `getCdlData`.
`emu.counterMemType` (`nesRam`, `prgRom`, `workRam`, `videoRam`) is also provided.

## Cheats

| function | description |
|---|---|
| `emu.addCheat(cheatType, code)` (Mesen 2) | `emu.cheatType.nesGameGenie`, `nesProActionRocky`, `nesCustom` (`"AAAA:VV"` or `"AAAA:VV:CC"` with a compare value; RAM addresses freeze the value). |
| `emu.addCheat(code)` (Mesen 0.9) | A Game Genie code, our raw formats, or 8 hex digits = Pro Action Rocky. On the other systems: any code the running system's [Cheats window](../tools/cheat-codes.md#which-systems) takes. |
| `emu.addCheat(cheatType, code)` on the other systems | BeamRacer's own types: `gbGameGenie` (10), `gbGameShark` (11), `snesGameGenie` (12), `snesProActionReplay` (13), `gbaCodeBreaker` (14), `gbaGameShark` (15), `genesisGameGenie` (16), `genesisProActionReplay` (17), `smsGameGenie` (18), `smsProActionReplay` (19), `custom` (20: raw `ADDR=VV`, `ADDR:VV`, `ADDR?CC:VV`). The type names the system's devices; the code is read with that system's decoder, so either of its device types takes either device's codes. |
| `emu.clearCheats()` | Removes the script's cheats (the user's own stay). |

Script cheats appear in Tools > Cheats, are not saved, and are removed when the script stops. Raises
`emu.addCheat: invalid cheat code '...'`, `invalid cheat type`, and on the other systems `emu.addCheat: <type> codes are not for
the <system>` (for example a `snesGameGenie` code while a Game Boy game runs); refused in hardcore mode and during netplay.

## Miscellaneous

| function | description |
|---|---|
| `emu.log(...)` | Prints the arguments, separated by spaces. |
| `emu.displayMessage(category, text)` | Prints `[category] text` to the console (no on-screen message). |
| `emu.getLogWindowLog()` -> string | The console's lines. |
| `emu.getRomInfo()` -> table | `{name, path, fileName, prgChrCrc32Hash, format ("iNes", "iNes2", "Fds", "Nsf"), isChrRam, mapperId, hasBattery, consoleType = "Nes"}`. |
| `emu.reset()` | Reset button; runs `reset` callbacks. |
| `emu.takeScreenshot()` -> string | The emulated frame as PNG data (without the overlay). |
| `emu.getScriptDataFolder()` -> string | Creates and returns `<BeamRacer data folder>/LuaScriptData/<script name>` (desktop: `%AppData%\BeamRacer`, or `%AppData%\NesEmu` kept from an older install, or the portable `UserData` folder; Android: the app's files folder; `""` when the host has none). Files are opened with the `io` library where the host allows it ([below](#files)). |
| `emu.cpuType` | The processors of the running game: `nes` on the NES; the other systems' are in [Processors per system](reference.md#processors-per-system). |

## Files

Mesen gives scripts Lua's `io` and `os` libraries when "allow access to I/O and OS functions" is on. BeamRacer has `io.open`
(modes `r`, `w`, `a`, `r+`, `w+`, `a+`, with or without `b`), `io.lines`, `io.close`, `io.type`, and the file methods `write`,
`read` (`"l"`, `"L"`, `"n"`, `"a"` or a count), `lines`, `seek`, `flush`, `setvbuf` and `close`; strings are bytes, so
`f:write(emu.takeScreenshot())` writes a PNG file. A failed open returns `nil` and the message, as in Lua; a closed file raises
`attempt to use a closed file`. Files are closed when the script stops. `io.write` prints to the script console.

File access is on in `NesTest luarun`; in the apps `io.open` raises `io.open: file access is off for scripts here` (a script
could otherwise read and write any file the user can).

## Other systems

On every system the Mesen API works with that system's memory types and processors. The memory types are Mesen 2's names
where Mesen has the system, plus a name for each of the core's memory spaces made of the system's prefix and the kind of
memory (`<prefix>WorkRam`, `<prefix>SaveRam`, `<prefix>VideoRam`, `<prefix>SpriteRam`, `<prefix>PaletteRam`, ...):

| system | Mesen 2 memory types |
|---|---|
| Super NES | `snesMemory`, `snesDebug` (the 65816's bus), `spcMemory`, `spcDebug`, `sa1Memory`, `gsuMemory` (the other processors' buses), `snesPrgRom`, `snesWorkRam`, `snesSaveRam`, `snesVideoRam`, `snesSpriteRam`, `snesCgRam`, `spcRam`, `sa1InternalRam`, `gsuWorkRam` (the Super FX's game RAM) |
| Game Boy / Color | `gameboyMemory`, `gameboyDebug`, `gbPrgRom`, `gbWorkRam`, `gbCartRam`, `gbHighRam`, `gbVideoRam`, `gbSpriteRam` |
| Game Boy Advance | `gbaMemory`, `gbaDebug`, `gbaPrgRom`, `gbaIntWorkRam`, `gbaExtWorkRam`, `gbaSaveRam`, `gbaVideoRam`, `gbaSpriteRam`, `gbaPaletteRam` |
| PC Engine | `pceMemory`, `pceDebug`, `pcePrgRom`, `pceWorkRam`, `pceSaveRam`, `pceCdromRam`, `pceVideoRam`, `pceVideoRamVdc2`, `pcePaletteRam` |
| Master System, Game Gear | `smsMemory`, `smsDebug`, `smsPrgRom`, `smsWorkRam`, `smsCartRam`, `smsVideoRam`, `smsPaletteRam` |
| systems Mesen does not have | `<cpu>Memory`, `<cpu>Debug` for each processor (`mdMemory`, `mdZ80Memory`, ...) and `<cpu><kind>` for the spaces (`mdWorkRam`, `mdZ80Ram`, `mdVideoRam`, `vbWorkRam`, ...) (names of our own) |

`print(emu.memType.noSuchName)` lists the running system's names in its error. The numbers are not Mesen's (scripts use
the names).

* `emu.read` / `write` (8, 16, 32 bits) and `emu.getMemorySize` take any of them; offset 0 is the space's first byte
  (`snesWorkRam` 0 is $7E0000).
* `emu.addMemoryCallback(fn, type, start, [end], [cpuType], [memType])` hooks a processor: a bus memory type picks its
  processor, `snesWorkRam` takes offsets in it (the 65816's $7E0000 + offset), `gsuWorkRam` the Super FX's $700000 + offset,
  `spcRam` the SPC700's addresses; the callback gets the offset, as with `nesWorkRam`. A space that is not at a fixed place
  on a bus raises an error.
* `emu.getState()` has a table per processor under its cpuType (`state.snes.a`, `state.spc.pc`, flat `state["gsu.r15"]`),
  `cpu` for the main one, `ppu` with the [video state](reference.md#video-state-per-system), `frameCount`, `region`;
  `emu.setState` sets the registers that can be set.
* `emu.getInput(port)` / `setInput(input, port)` use the system's button names in lower case (`a`, `b`, `x`, `y`, `l`, `r`,
  `start`, `select`, `up`, ... on the Super NES); ports count from 0.
* `emu.takeScreenshot`, `getPixel`, `getScreenBuffer`, `setScreenBuffer`, `getScreenSize`, `getDrawSurfaceSize`, the save
  state functions, `getRomInfo` (`name`, `fileName`, `consoleType`, `crc32`, `size`), `reset`, events and drawing work as on
  the NES. `startFrame`, `endFrame`, `inputPolled`, `reset`, `stateLoaded`, `stateSaved`, `scriptEnded` fire on every system;
  `nmi`, `irq`, `codeBreak` and `spriteZeroHit` raise `this event is only on the NES` elsewhere. On the Jaguar an exec
  callback's `value` is 0 (no opcode peek there).

## Not supported

`emu.stepType.stepBack`; Mesen's cheat type numbers for its other consoles (BeamRacer's own types above have other names and numbers); Mesen's `nmi` / `irq` events, the debugger functions and
the memory access counters off the NES; Mesen's memory types for chips BeamRacer has no space for (`spcRom`, `dspProgramRom`,
`cx4DataRam`, `bsxPsRam`, `st018*`, `sufamiTurbo*`, `pceArcadeCardRam`, ...). PPU memory callbacks only see $2007 accesses,
and access counters only count CPU-side memory.
