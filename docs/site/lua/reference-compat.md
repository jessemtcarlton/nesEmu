# BizHawk and FCEUX compatibility

[Lua manual](index.md) | [API reference](reference.md) | [Mesen compatibility](reference-mesen.md) | [Documentation home](../index.md)

Common scripts written for BizHawk or FCEUX run unchanged through the aliases and shims on this page
(`src/NesCore/Scripting/LuaHost.Compat.cs` and `LuaHost.Tas.cs`). On the NES they address the NES as described here; on
the other systems the memory, joypad, savestate and emu functions use that system's memory domains, buttons and state, and
the hooks take a processor (see [Which systems](reference.md#which-systems)); the few NES-only parts raise "only on the
NES".

## mainmemory

BizHawk's main memory: the NES's 2 KB of internal RAM (domain `"RAM"`, addresses $000-$7FF, wrapping).

| function | description |
|---|---|
| `mainmemory.read_u8(a)`, `read_s8(a)` | One byte, unsigned / signed. |
| `mainmemory.read_u16_le(a)`, `read_u16_be`, `read_s16_le`, `read_s16_be` | Two bytes. |
| `mainmemory.read_u24_le(a)`, `read_u24_be`, `read_s24_le`, `read_s24_be` | Three bytes. |
| `mainmemory.read_u32_le(a)`, `read_u32_be`, `read_s32_le`, `read_s32_be` | Four bytes. |
| `mainmemory.write_u8(a, v)` .. `write_u32_be(a, v)`, `write_s8` .. `write_s32_be` | The matching writes (`write_s*` = `write_u*`). |
| `mainmemory.readbyte(a)`, `mainmemory.writebyte(a, v)` | |
| `mainmemory.readbyterange(a, n)` -> table | `n` bytes in a table indexed **from 0**, as in BizHawk. |
| `mainmemory.writebyterange(t)` | Writes `t[address] = value` pairs. |
| `mainmemory.read_bytes_as_array(a, n)` -> table | `n` bytes indexed from 1. |
| `mainmemory.getname()` -> `"RAM"`, `mainmemory.getcurrentmemorydomainsize()` -> 2048 | |

Writes raise the netplay / hardcore errors like `memory.writebyte`.

## memory (BizHawk names)

The same `read_*` / `write_*` functions exist on `memory`, working on the **current domain** (default `"System Bus"`), with an
optional last argument naming another domain: `memory.read_u8(addr, [domain])`, `memory.write_u16_le(addr, value, [domain])`,
`memory.read_bytes_as_array(addr, n, [domain])`.

| domain | size | contents | writable |
|---|---|---|---|
| `RAM` (also `Main RAM`) | $800 | internal RAM | yes |
| `System Bus` | $10000 | the CPU address space (peeks / pokes, as `memory.readbyte`) | yes |
| `WRAM` (also `Battery RAM`, `PRG RAM`, `SRAM`) | $2000 | $6000-$7FFF | yes |
| `PPU Bus` | $4000 | the PPU address space | no |
| `CIRAM (nametables)` (also `CIRAM`) | $800 | $2000-$27FF of the PPU bus | no |
| `PALRAM` | $20 | palette RAM | yes |
| `OAM` | $100 | sprite memory | yes |
| `PRG ROM` | the ROM size | PRG ROM | no |

Domain names are not case sensitive.

| function | description |
|---|---|
| `memory.usememorydomain(name)` -> boolean | Makes `name` the current domain; `false` when it does not exist. |
| `memory.getcurrentmemorydomain()` -> string | |
| `memory.getcurrentmemorydomainsize()` -> number | |
| `memory.getmemorydomainsize([name])` -> number | Raises `unknown memory domain`. |
| `memory.getmemorydomainlist()` -> table | The domain names, indexed from 0. |

Errors: `memory.read_u8: unknown memory domain 'X'`, `memory.write_u8: memory domain 'PRG ROM' is read-only`. The FCEUX
names on `memory` (`readbyte`, `readword`, `readbyterange` (from 1)…) always use the CPU bus; see the
[reference](reference.md#memory). `memory.register` is FCEUX 2.0's name for `memory.registerwrite`.

## event

Every `on*` function returns an id (a string) for `event.unregisterbyid`; the optional `name` is for `unregisterbyname`.

| function | description |
|---|---|
| `event.onframestart(fn, [name])` | `fn()` at the start of every frame (as `emu.registerbefore`). |
| `event.oninputpoll(fn, [name])` | Same as `onframestart`. |
| `event.onframeend(fn, [name])` | `fn()` after every frame (as `emu.registerafter`). |
| `event.onexit(fn, [name])` | `fn()` when the script stops. |
| `event.onsavestate(fn, [name])` | `fn(id)` after `savestate.save(id)`, `savestate.saveslot(n)` and when the user saves a slot from the menu or a hotkey (`id` = the handle or slot). |
| `event.onloadstate(fn, [name])` | `fn(id)` after `savestate.load`, `savestate.loadslot`, Mesen's `emu.loadSavestate` / `loadSavestateAsync` (`id` = -1) and when the user loads a slot. `memorysavestate.loadcorestate` does not call it. |
| `event.onmemorywrite(fn, [address], [name], [domain])` | `fn(address, value, flags)` after a CPU write to `address` (`nil` = every address; `flags` is 0). `domain`: `System Bus`, `RAM` or `WRAM` (with `WRAM`, `address` is relative to $6000; the callback still receives the CPU address). |
| `event.onmemoryread(fn, [address], [name], [domain])` | The same for reads. |
| `event.onmemoryexecute(fn, [address], [name], [domain])` | `fn(address)` before an instruction at `address` runs (only the address is passed). |
| `event.onmemoryexecuteany(fn, [name])` | `fn(address)` before every instruction (slow). |
| `event.unregisterbyid(id)` -> boolean | Removes one registration. |
| `event.unregisterbyname(name)` -> boolean | Removes every registration with that name. |
| `event.availableScopes()` -> table | `{[0] = "System Bus"}`. |

Hooking another domain raises `onmemorywrite: only the System Bus / RAM / WRAM domains can be hooked`. On another system the last argument names the processor instead (its cpuType, `"spc"`, `"mdZ80"`, ..., or
`"System Bus"` for the main one); `memory.registerwrite(address, [size], fn, [cpu])` and the other FCEUX hooks take it last
too.

## emu extras

| function | description |
|---|---|
| `emu.yield()` | Same as `emu.frameadvance()`. |
| `emu.getsystemid()` -> `"NES"` | |
| `emu.getdisplaytype()` -> `"NTSC"` or `"PAL"` | |
| `emu.totalexecutedcycles()` -> number | CPU cycles since power-on. |
| `emu.softreset()` | Reset button. Refused during netplay / hardcore. |
| `emu.poweron()` | Power cycle. Refused during netplay / hardcore. |
| `emu.emulating()` -> boolean | A game is loaded. |
| `emu.islagged()`, `emu.lagged()`, `emu.lagcount()`, `emu.setislagged(b)`, `emu.setlagflag(b)` | The lag counter; see the [reference](reference.md#emu). |
| `emu.limitframerate`, `emu.minimizeframeskip`, `emu.setrenderplanes`, `emu.frameskip`, `emu.displayvsync` | Accepted and ignored. |

`FCEU` is the same table as `emu`, so `FCEU.frameadvance()`, `FCEU.lagcount()` and the rest work.

## client

| function | description |
|---|---|
| `client.pause()`, `client.unpause()`, `client.togglepause()`, `client.ispaused()` | |
| `client.screenwidth()`, `client.bufferwidth()` -> 256; `client.screenheight()`, `client.bufferheight()` -> 240 | |
| `client.speedmode(percent)` | 0-1000, 0 = no limit. |
| `client.getversion()` -> `"BeamRacer"` | |
| `client.getwindowsize()` -> 1 | |
| `client.reboot_core()` | Same as `emu.poweron()`. |
| `client.frameskip`, `SetGameExtraPadding`, `SetClientExtraPadding`, `clearautohold`, `displaymessages`, `setwindowsize`, `enablerewind` | Accepted and ignored. |

## console

| function | description |
|---|---|
| `console.log(...)`, `console.writeline(...)` | Writes the arguments separated by spaces; a table is printed as `"key": value` lines (one level deep). |
| `console.write(...)` | The same without separators. |
| `console.clear()` | Empties the console. |
| `console.getluafunctionslist()` -> `""` | |

## bizstring

`bizstring.hex(n)`, `binary(n)`, `octal(n)`, `trim(s)`, `toupper(s)`, `tolower(s)`, `replace(s, old, new)`,
`substring(s, start, length)` (0-based start), `remove(s, start, count)`, `contains(s, part)`, `startswith(s, part)`,
`endswith(s, part)`, `pad_start(s, width, [char])`, `pad_end(s, width, [char])`, `split(s, [separator])` (default `","`,
a table indexed from 1).

## joypad (BizHawk forms)

`joypad.get()` without a port returns `{["P1 A"] = ..., ["P1 Up"] = ..., ["P2 Start"] = ...}`; `joypad.set(buttons, [port])`
takes BizHawk's argument order and `"P1 A"`-style names. See [joypad](reference.md#joypad).

## savestate slots and memorysavestate

| function | description |
|---|---|
| `savestate.saveslot(n)` | Saves the emulator's own slot `n` (0-9), as the menu does; runs the save callbacks. Raises `savestate.saveslot: slots are 0-9` and the host's error. |
| `savestate.loadslot(n)` -> true | Loads slot `n`; runs the load callbacks. Raises `savestate.loadslot: slot N is empty` (Android), the movie / hardcore reasons, `savestate.loadslot cannot be used from memory/exec hooks`. |
| `savestate.registersave(fn)`, `savestate.registerload(fn)` | `fn(id)`: the same callbacks as `event.onsavestate` / `event.onloadstate`. `nil` removes all of them (including those added through `event` and Mesen's `stateSaved` / `stateLoaded`). |
| `memorysavestate.savecorestate()` -> string | Saves the machine in memory; returns an id. Raises `no ROM loaded`. |
| `memorysavestate.loadcorestate(id)` | Raises `loadcorestate: unknown state id`, `loadcorestate cannot be used from memory/exec hooks`, the movie / netplay / hardcore errors. |
| `memorysavestate.removestate(id)`, `memorysavestate.clearstatesfromram()` | |

## gui: BizHawk and FCEUX names

| function | description |
|---|---|
| `gui.drawText(x, y, text, [fore], [back], [size], [family], [style], [halign], [valign])`, `gui.drawString` | BizHawk text. `size` is a font size in points, mapped to our font as `size / 12` rounded to halves (minimum 0.5; 12 = 1x). With a `back` colour the text is on a box, otherwise it has a black outline. `halign`: `left` (default), `center` / `middle`, `right`; `valign`: `top` (default), `center` / `middle`, `bottom`. `family` and `style` are ignored: BizHawk scripts keep the pixel font. Our smooth font (`gui.font`, `gui.text` with an options table, [Smooth text](canvas.md#smooth-text)) is our own extension; no FCEUX, BizHawk or Mesen call changes because of it. |
| `gui.pixelText(x, y, text, [fore], [back])` | Text on a box, default black. |
| `gui.text(x, y, text, [color], anchor)` | BizHawk's anchored text: when the fifth argument is a string that is not a colour (`"topleft"`, `"topright"`, `"bottomleft"`, `"bottomright"` ...), `x, y` is an offset from that corner of the picture. |
| `gui.drawBox(x1, y1, x2, y2, [line], [bg])` | Corners in any order; `line` default white. |
| `gui.drawRectangle(x, y, w, h, [line], [bg])` | Same as `gui.drawrect`. |
| `gui.drawLine(x1, y1, x2, y2, [color])`, `gui.drawPixel(x, y, [color])` | |
| `gui.drawEllipse(x, y, w, h, [line], [bg])` | Drawn as a circle of the mean radius centred in the box. |
| `gui.drawPolygon(points, [dx], [dy], [line])` | `points` = `{{x, y}, ...}` (or `{x = , y = }`); drawn as a closed outline (not filled). |
| `gui.drawAxis(x, y, size, [color])` | A cross. |
| `gui.drawImage`, `gui.drawImageRegion` | Ignored; a note is printed once (scripts cannot read image files). |
| `gui.clearGraphics()` | Same as `gui.clear()`. |
| `gui.use_surface(name)` | `"client"` = screen space, anything else = NES space. |
| `gui.addmessage(text)`, `gui.message(text)` | Print to the console. |
| `gui.clearImageCache`, `defaultForeground`, `defaultBackground`, `defaultTextBackground`, `defaultPixelFont`, `DrawNew`, `DrawFinish`, `gdoverlay`, `savescreenshot` | Accepted and ignored. |
| `gui.drawbox`, `gui.drawline`, `gui.drawpixel`, `gui.drawtext` (FCEUX) | Same as `gui.box`, `gui.line`, `gui.pixel`, `gui.text`. |
| `gui.transparency(t)` | FCEUX: 0 = opaque .. 4 = invisible; sets `gui.opacity(1 - t / 4)`. |
| `gui.register(fn)` | FCEUX: `fn()` is called after every frame to draw (`nil` removes it). |
| `gui.popup(text)` -> `"ok"` | Prints the text (no dialog). |

FCEUX colours (`"P00"`-`"P3F"`, partial `#` hex, `""` = transparent) are part of the [colour formats](reference.md#colours).

## FCEUX globals and Lua 5.1

| name | description |
|---|---|
| `AND(...)`, `OR(...)`, `XOR(...)` | Bitwise over any number of arguments, 32-bit result. |
| `BIT(n)` | `1 << n` (n 0-31). |
| `SHIFT(v, n)` | `v >> n` for positive `n`, `v << -n` for negative, 32-bit. |
| `math.mod` | `math.fmod`. |
| `table.getn(t)`, `table.maxn(t)` | Lua 5.0 / 5.1 functions. |
| `table.remove(t, [pos])` | Lua 5.1 behaviour: an out-of-range position returns `nil` instead of raising an error. |
| `loadstring(code, [name])`, `load(code)` | Compile a string into a function; on a syntax error return `nil, message`. No file access. |
| `require(name)` | Loads `name` or `name.lua` (dots become folders) from **the script's own folder** once and caches it in `package.loaded`. Desktop and `NesTest luashot` only. Raises `module 'x' not found (only .lua files in the script's folder can be required)`. |
| `dofile(name)` | Runs a file from the script's folder. Raises `cannot open 'x' (only files in the script's folder)`. |

## stubs

| function | description |
|---|---|
| `input.get()`, `input.read()` -> table | The mouse over the picture: `{xmouse, ymouse, leftclick, rightclick, middleclick}` (the click fields only while held; coordinates in NES pixels, 0 when outside). No keyboard keys: use Mesen's [`emu.isKeyPressed`](reference-mesen.md#state-and-input). |
| `input.getmouse()` -> table | `{X, Y, Left, Right, Middle, Wheel}` (`Wheel` is always 0). |
| `input.update()` | Accepted and ignored. |
| `zapper.read()` -> table | `{x, y, fire, z}`: where the light gun aims and whether its trigger is pulled (`fire` = `z` = 0 or 1). |
| `sound.get()` -> table | FCEUX's layout: `{rp2a03 = {square1, square2, triangle, noise, dpcm}}`; each channel has `volume` (0-1), `frequency` (Hz), `midikey` and `regs = {frequency, volume}`; squares add `duty` (0-3), noise `short`, DPCM `dmcaddress`, `dmcsize`, `dmcloop`, `dmcseed`. |
| `rom.readbyte(offset)`, `rom.readbytesigned(offset)` | A byte of the `.nes` file's PRG ROM, offset counted with the 16-byte header (FCEUX). 0 outside. |
| `rom.gethash()` -> string | The PRG + CHR CRC32 as 8 hex digits. |
| `movie.*` | See the [reference](reference.md#movie). |

## Not supported

`forms.*` and the other BizHawk window tables (`tastudio`, `userdata`, `comm`, `nds`...), `client.*` beyond the list
above, FCEUX's `iup` / `auxlib` GUI toolkits and `gd` images, `taseditor`, `io.*` and `os.execute`, starting or stopping
movies.

The repository's `scripts/README.md` lists FCEUX's bundled example scripts that were tried and run (SMB-Snow,
MegamanII-LaserEyes, Excitingbike, PunchOut scripts, ShowPalette, Sprites, SoundDisplay, Rewinder, Multitrack and others) and
those that do not (scripts that need `iup` / `auxlib` or `io.open`).
