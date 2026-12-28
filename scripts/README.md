# Lua scripting

Scripts draw overlays on top of the game (text, boxes, lines, graphs), read and write memory, hook reads/writes/instruction
fetches, inject controller input and save/load in-memory states. The API follows FCEUX / BizHawk / Mesen naming so existing
scripts are easy to adapt. Engine: [MoonSharp](https://www.moonsharp.org/) (pure managed Lua 5.2, runs on desktop and Android).

* Desktop: **Tools > Lua Script Window... (Ctrl+L)**: a script **editor** (line numbers, Lua syntax highlighting, two-space tabs,
  auto-indent) above the console. New / Open... (Ctrl+O, opens and runs) / Save (Ctrl+S) / Save As... (Ctrl+Shift+S), **Save & Run (F5)**
  (an untitled script runs straight from the editor), Stop (Shift+F5), Restart (reload from disk), recent list, drop a file on the window.
  When the script fails, the console shows the error and the editor **selects the error line** and marks it red in the gutter.
  Unsaved changes are asked about before New / Open / closing. **Auto-reload**: when another editor saves the running script's file the
  script restarts (and the editor reloads it unless it has unsaved changes); saving from the built-in editor restarts it exactly once.
  Command line: `BeamRacer.exe <rom> --lua <script.lua>`.
* Android: **Menu > Game > Lua script...**: Load (document picker), Restart, Stop, **Edit script** (full-screen monospace editor for the
  loaded script: Save, Save & run, Stop, Close; a script error selects its line) and **New script** (runs unsaved; Save asks where to save).
  The dialog shows the console.
* Headless: `NesTest luashot <rom> <script.lua> <frames> out.png [--scale 4] [--press <hex>@<from>-<to>]` renders frame + overlay to a PNG;
  `NesTest luatest` runs the scripting test suite.

Scripts shipped here: `smb_hud.lua` (Super Mario Bros.: position/speed/timer, the game's own enemy hitboxes, graphs),
`ram_watch.lua` (configurable labelled RAM list with change highlighting), `input_display.lua` (controller, drawn by hand with `gui.*`),
`input_plan.lua` (the built-in input display: the live pads, a planned input next to them, a canvas with the system's buttons; any system),
`sprite_boxes.lua` (every OAM sprite boxed and numbered, 8-per-scanline overload markers),
`bizhawk_style_smb.lua` (a BizHawk-style script: `mainmemory`, `event.onframeend`, `gui.drawText/drawBox`, `joypad.get()["P1 A"]`),
`fceux_style_smb.lua` (a classic FCEUX-style script: `FCEU.frameadvance`, `AND`/`SHIFT`, `gui.register`, `gui.drawbox`, lag counter),
`mesen_style_overlay.lua` (a Mesen / MesenCE script, unchanged: `emu.read(addr, emu.memType.nesMemory)`, `emu.drawString`,
`emu.addEventCallback(fn, emu.eventType.endFrame)`; its RAM addresses are from a user's own game, edit them for yours),
`canvas_ram_watch.lua` (a RAM watch list and speed graph drawn in a **canvas window** instead of over the game).

## Execution model

The script's main body is a **coroutine resumed once per emulated frame** (FCEUX style):

```lua
while true do
  gui.text(10, 10, "frame " .. emu.framecount())
  emu.frameadvance()      -- emulate one frame, then continue here
end
```

Per frame the host does: `registerbefore` callbacks, apply `joypad.set` overrides, run the frame (bus hooks fire here), `registerafter`
callbacks, resume the main body, publish the draw list. The draw list is **cleared at the start of every frame** (everything drawn
since then is shown with that frame; `gui.persist(true)` keeps it). A script whose body ends without a loop keeps working through its
callbacks. Scripts do not run while the emulator is paused or stopped in the debugger (the last overlay stays) or while rewinding.

Errors (syntax or runtime, also inside callbacks) stop the script, print `Lua error: <chunk>:(line,col): message` to the console and never
affect the emulator. A watchdog aborts a script that spends more than 250 ms of Lua time in one frame (infinite loops).
Hooks are free when unused: the CPU bus / instruction loop is only slowed while a read/write/exec hook exists. While **netplay** is
active: hooks do not fire, `joypad.set`, `memory.write*`, `savestate.load` and `emu.reset` raise an error. While a **movie** plays,
`joypad.set` is overridden by the movie (while recording it is recorded) and `savestate.load` is refused. Loading a ROM stops the script.

## API

Addresses are CPU addresses (`memory.*` uses side-effect-free peeks) unless noted. Numbers are Lua doubles.

**emu**: `framecount()`, `frameadvance()`, `registerbefore(fn)`, `registerafter(fn)`, `registerexit(fn)`, `pause()`, `unpause()`, `paused()`,
`speedmode("normal"|"slow"|"turbo"|"maximum" or percent)`, `message(str)` / `print`, `romname()`, `getregisters()` (table `pc a x y sp p n v d i z c scanline dot cycles`),
`getscreenpixel(x, y)` (r, g, b of the emulated frame), `reset()`, `isnetplay()`.
**debugger**: `getregister(name)`, `setregister(name, v)`, `getregisters()`.

**memory**: `readbyte(a)`, `readbytesigned(a)`, `readword(a)` (little endian), `readwordsigned`, `readwordbe`, `readdword`, `readbyterange(a, len)` (table, 1-based),
`writebyte(a, v)`, `writeword(a, v)`, `writebyterange(a, table)`; BizHawk aliases `read_u8 read_s8 read_u16_le write_u8 ...`; `getregister(name)`/`setregister`.
Hooks: `registerwrite(a, [len,] fn)`, `registerread(a, [len,] fn)` call `fn(addr, size, value)` (FCEUX order; size is always 1) right after the access;
`registerexec(a, [len,] fn)` calls `fn(addr)` before the instruction at `addr` executes. Pass `nil` instead of `fn` to remove the hooks for that range.
(`memory.writebyte` pokes RAM / PRG RAM like the debugger; it does not trigger write hooks and cannot change ROM.)

**ppu / oam**: `ppu.readbyte(a)` (PPU address space $0000-$3FFF), `ppu.readpalette(i)`, `ppu.getregisters()`, `ppu.spritesize()`;
`oam.readbyte(i)`, `oam.read(i)` / `oam.sprite(i)` -> `{index, x, y, rawy, tile, attr, palette, behind, flipx, flipy, w, h, visible}` (`y` is the displayed top row = OAM y + 1),
`oam.sprites()` -> array of all 64.

**joypad**: `read(port)` -> `{A,B,select,start,up,down,left,right = bool}` (what the game received this frame; also lower-case keys), `readbyte(port)`,
`set(port, {A=true, B=false, ...})` forces buttons for the **next** frame only (keys not mentioned are left alone). Ports are 1-4.

**savestate** (in-memory): `create()` -> handle, `save(h)`, `load(h)`, `has(h)`. (`create(n)` just picks the handle number; there are no disk slots.)

**gui** (all coordinates in NES pixels, 256x240, drawn at the display's output resolution so it is crisp at any window size; clipped to the picture):

| call | |
|---|---|
| `gui.text(x, y, str, [fg], [outline], [size])` | white with black outline by default (`"clear"` = no outline); `size` = font pixels per NES pixel (default 1; 0.5 = tiny). `\n` allowed |
| `gui.textbox(x, y, str, [fg], [back], [size])` | text on a translucent box |
| `gui.hud(anchor, str, [fg], [outline], [size], [dx], [dy])` / `gui.hudbox(...)` | anchored inside the picture (`tl tr bl br top bottom center`), consecutive calls to one anchor **stack** automatically; `size` default 1, `dx/dy` NES-pixel offsets |
| `gui.box(x1, y1, x2, y2, [fill], [outline], [thickness])` (`gui.rect`) | inclusive corners. With only a fill given the box is solid; `nil` fill = outline only |
| `gui.drawrect(x, y, w, h, [line], [fill])` | BizHawk argument order |
| `gui.line(x1, y1, x2, y2, [color], [thickness])`, `gui.pixel(x, y, [color])` | lines are anti-aliased |
| `gui.circle(x, y, r, [fill], [outline])` | `gui.circle(x, y, r, color)` = outline only (FCEUX) |
| `gui.graph(id, value, x, y, w, h, [min], [max], [color], [label])` | rolling line graph, keeps `w` samples, one per frame per `id` (calling twice in a frame replaces the sample) |
| `gui.opacity(0..1)` | multiplies the alpha of everything drawn afterwards |
| `gui.space("nes"\|"screen")` | `"screen"`: coordinates are output (window) pixels, negative = from the right/bottom edge, text `size` = screen pixels per font pixel (default 2), not clipped to the picture |
| `gui.persist(bool)`, `gui.clear()`, `gui.measure(str, [size])`, `gui.getpixel(x, y)`, `gui.parsecolor(c)`, `gui.screenwidth()/screenheight()` | |
| `gui.canvas(w, h, [title])` / `gui.createcanvas(w, h, [x], [y])` | a separate drawing surface (see **Canvases** below) |

Colors: `"red"` (names: black white red green lime blue yellow cyan magenta orange gray pink purple brown teal gold skyblue clear), `"#RGB"`, `"#RRGGBB"`,
`"#RRGGBBAA"`, a number `0xAARRGGBB` (numbers up to 0xFFFFFF are treated as opaque RGB), or a table `{r, g, b, a}` (0-255).

`print(...)` writes to the script console. `bit` is an alias of `bit32`; `unpack` = `table.unpack`.

## Input display

The apps' input display (View > On-screen display > Input display; Android: Menu > TAS tools) shows the input each player's console
received this frame, live, from a movie, the TAS editor or netplay, in the system's own buttons: a **diagram** (a small drawing of each
controller, held buttons lit in cyan) or a **text** line (`P1 <^v> Y B X A L R Sel St`, held names lit). Devices the layout describes
(the NES light gun, Arkanoid paddle, Power Pad) are shown while plugged in. Scripts can change it while they run and draw the same
drawings anywhere. Drawn with the overlay renderer, so it is sharp at any window size.

| call | |
|---|---|
| `inputdisplay.get()` | `{enabled, mode = "text"\|"diagram", corner = "topleft"\|"topright"\|"bottomleft"\|"bottomright", size = "small"\|"medium"\|"large", scale, opacity (0-1), players = {1, 2, ...}, x, y, script}` (`x`/`y` only when placed by a script; `script` = a script changed it) |
| `inputdisplay.set{enabled, mode, corner, size, scale, opacity, x, y, players}` | any of the fields; `corner` accepts `tl tr bl br`; `x, y` (both, game pixels) place it instead of the corner; `scale` 0.25-8 overrides `size`; `players` a list or a number. The user's settings are not changed: they come back when the script stops |
| `inputdisplay.reset()` | back to the user's settings now |
| `inputdisplay.draw(x, y, player, [input], [options])` -> `w, h` | draws one controller (`player` 1-n) or device (`"Zapper"`, `"Paddle"`, `"Power Pad"`) with its top-left at `x, y` (in the current `gui.space`; on a canvas, canvas pixels). `input`: `nil` = what the console received this frame; a table of button / control names (any case) to `true`/`false` or numbers (`{A = true, Up = true}`, `{X = 120, Y = 80, Trigger = true}`): e.g. a TAS plan; or a number = the port's raw button mask. `options`: `{mode = "text"\|"diagram", scale, opacity, label = true\|false\|"text", backdrop = true\|false}` (defaults: the display's mode and size, the player number when it helps, a backdrop). `gui.inputdisplay` is the same function |
| `inputdisplay.text(player, [input], [label])` -> string | the text line with released buttons as dots: `"P1 .^.. . A ... .."` (`label` `false` leaves out `P1`) |
| `inputdisplay.size(player, [options])` -> `w, h` | what `draw` would cover |
| `input.layout()` | the running system: `{system = "nes"\|"gb"\|"gbc"\|"snes"\|"gba", name, ports = {{player, name, buttons = {...}, connected}}, devices = {{name, connected, controls = {{name, kind = "button"\|"axis"\|"valid", min, max}}}}}`: button names are the system's own, in its order (Super NES: `B Y Select Start Up Down Left Right A X L R`) |

Canvases have `c:inputdisplay(x, y, player, [input], [options])` (also `c:DrawInputDisplay`). Bad arguments (an unknown mode, button or
field, a player that does not exist) raise an error naming the function and what is wrong.

```lua
-- the live pad of player 1 at the top right, and what the plan says for the next frame under it
inputdisplay.set{ enabled = false }               -- the script draws its own
local plan = { {A = true}, {A = true, Right = true}, {} }
local i = 1
while true do
  local w = inputdisplay.size(1)
  inputdisplay.draw(250 - w, 8, 1)
  inputdisplay.draw(250 - w, 44, 1, plan[i], { label = "next" })
  i = i % #plan + 1
  emu.frameadvance()
end
```

Scripts run on NES games only for now (the API reads the NES's memory and buses); `input.layout()` and `inputdisplay.*` are written for
every system and are tested with each system's layout.

## Canvases

`local c = gui.canvas(width, height, [title])` (or BizHawk's `gui.createcanvas(width, height, [x], [y])`, x/y = window position) creates a
drawing surface **outside the game picture** (up to 2048x2048, 8 per script). Desktop: each canvas is its own resizable tool window
(scaled nearest-neighbour, whole multiples when they fit; closing the window hides it until the script restarts). Android: the first canvas
is shown as a panel below the game (portrait) or beside it (landscape, when the side bars are wide enough; otherwise a small panel over the
picture's top left). Canvases close when the script stops. `NesTest luashot` also saves `<out>-canvas<n>.png`.

Drawing is **retained** (like BizHawk): it stays until the canvas is cleared. Commands are rasterized at canvas resolution by the same
renderer as the overlay, at the end of each frame or on `Refresh()`; the window only scales the finished picture. Coordinates are canvas
pixels. Methods work as `c:Method(...)` or `c.Method(...)`:

| BizHawk names | |
|---|---|
| `Clear(color)`, `Refresh()`, `SetTitle(title)`, `SetLocation(x, y)`, `GetMouseX()`, `GetMouseY()` | mouse position in canvas pixels (-1 outside) |
| `DrawText(x, y, msg, [fore], [back], [size], [family], [style], [halign], [valign])` / `DrawString` | as `gui.drawText` |
| `DrawRectangle(x, y, w, h, [line], [fill])`, `DrawBox(x1, y1, x2, y2, [line], [fill])`, `DrawLine(x1, y1, x2, y2, [color])`, `DrawPixel(x, y, [color])` | |
| `DrawEllipse(x, y, w, h, [line], [fill])`, `DrawPolygon(points, [x], [y], [line])`, `DrawArc(x, y, w, h, start, sweep, [line])`, `DrawPie` (outline), `DrawAxis` | |
| `DrawImage`, `DrawImageRegion`, `DrawIcon` | ignored with a note (no file access); `SetDefault*Color`, `ClearImageCache` accepted |

Our names (same arguments and colours as the `gui.*` functions): `c:clear([color])` (default black), `c:text`, `c:textbox`, `c:hud`, `c:hudbox`,
`c:box` / `c:rect`, `c:drawrect`, `c:line`, `c:pixel`, `c:circle`, `c:graph`, `c:measure`, `c:refresh()`, `c:settitle(t)`, `c:getmouse()` ->
`{x, y, left, right, middle, inside}`, `c:close()`; fields `c.width`, `c.height`.

```lua
local c = gui.canvas(200, 100, "Speed")
while true do
  c:clear("#101418")
  c:text(4, 4, "X speed " .. memory.readbytesigned(0x57))
  c:graph("vx", memory.readbytesigned(0x57), 4, 16, 192, 80, -48, 48, "yellow")
  emu.frameadvance()
end
```

## Mesen / MesenCE compatibility

Scripts written for Mesen 2 / MesenCE (and most Mesen 0.9.x scripts) run unchanged. Mesen's functions live on the same `emu` table as
the FCEUX / BizHawk ones; Mesen uses camelCase names, so nothing collides (`emu.reset()` exists in both and does the same).
**Colours** are Mesen's: `0xAARRGGBB` with **inverted alpha** (`0x00` opaque, `0xFF` transparent), so `0xFFFFFF` is opaque white and
`0x80000000` is ~50% black (strings / tables use our colour formats). Drawing uses NES pixels and is shown with the frame it was drawn in
(an `endFrame` callback's drawing appears on that frame, like `gui.text` in `registerafter`).

| | supported |
|---|---|
| memory | `emu.read(addr, memType, [signed])`, `emu.readWord`, `emu.readDword` (`read16/read32`), `emu.write(addr, value, memType)`, `writeWord`, `writeDword`, `emu.getMemorySize(memType)`. `emu.memType`: Mesen 0.9 names `cpu`, `ppu`, `palette`, `oam`, `secondaryOam`, `prgRom`, `chrRom`, `chrRam`, `workRam`, `saveRam`, `cpuDebug`, `ppuDebug` and Mesen 2 names `nesMemory`, `nesPpuMemory`, `nesPaletteRam`, `nesSpriteRam`, `nesSecondarySpriteRam`, `nesPrgRom`, `nesChrRom`, `nesChrRam`, `nesWorkRam`, `nesSaveRam`, `nesInternalRam`, `nesNametableRam` (+ `internalRam`, `nametableRam`, `spriteRam`, `paletteRam`). An unknown name raises an error. As in Mesen, `cpu` / `nesMemory` reads and writes are real bus accesses with their side effects (reading $2002 clears vblank, writing $2006 / $2007 / mapper registers acts) while `cpuDebug` / `nesDebug` / `nesMemoryDebug` (and a missing memType) peek / poke; `workRam` and `saveRam` are both the cartridge PRG RAM; `ppu` writes go to CHR RAM / nametables / palette without bus side effects; `prgRom` / `chrRom` are writable as in Mesen's debugger |
| events | `emu.addEventCallback(fn, type)` -> reference, `emu.removeEventCallback(ref, type)`. `emu.eventType`: `startFrame`, `endFrame`, `inputPolled` (before the frame, after `startFrame`: `emu.setInput` here affects this frame), `nmi` / `irq` (when the CPU fetches the vector; IRQ also fires for BRK), `reset` (reset button / power cycle / `emu.reset`), `stateLoaded` / `stateSaved` (slots from the menu or hotkeys, and script loads), `scriptEnded`, `codeBreak` (whenever the debugger stops: breakpoints, steps, `emu.breakExecution`; the callback may call `emu.resume()` / `emu.step()` and the stop is undone in place), `spriteZeroHit` (when the PPU sets the sprite 0 hit flag, mid-frame) |
| memory callbacks | `emu.addMemoryCallback(fn, type, start, [end], [cpuType], [memType])` -> reference, `emu.removeMemoryCallback(ref, ...)`; `emu.callbackType` `read` / `write` / `exec` (Mesen 0.9 `emu.memCallbackType` `cpuRead` / `cpuWrite` / `cpuExec`); `fn(address, value)` after the access (exec: before the instruction, value = opcode). memType `nesInternalRam` / `nesWorkRam` (addresses relative to $6000) / CPU memory. A number returned from a **read** callback is the value the CPU receives (memory is unchanged); from a **write** callback it replaces the value in RAM / PRG RAM. **PPU callbacks**: Mesen 0.9 `ppuRead` / `ppuWrite`, or `read` / `write` with memType `nesPpuMemory` / `ppu` (PPU addresses), `nesChrRom` / `nesChrRam`, `nesNametableRam` (relative to $2000) or `nesPaletteRam` (relative to $3F00): `fn(address, value)` for every VRAM access made through $2007 (rendering fetches do not call them) |
| drawing | `emu.drawString(x, y, text, [textColor], [backColor], [maxWidth], [frameCount], [delay])` (Mesen 2 argument order; maxWidth wraps), `emu.drawRectangle(x, y, w, h, [color], [fill], [frameCount], [delay])`, `emu.drawLine(x, y, x2, y2, [color], ...)`, `emu.drawPixel(x, y, color, ...)`, `emu.clearScreen()`, `emu.measureString(text, [maxWidth])` -> `{width, height}`, `emu.getScreenSize()`, `emu.getPixel(x, y)` (0xRRGGBB), `emu.getScreenBuffer()` (256x240 table), `emu.setScreenBuffer(buffer)` (drawn over the picture). `emu.selectDrawSurface(surface, [scale])`: `emu.drawSurface.consoleScreen` (NES pixels) or `scriptHud` (Mesen 2's HUD: `scale` 1-4, default 2, times the console resolution, drawn over the picture, so `scriptHud` at scale 2 has 512x480 half-NES-pixel coordinates); `emu.getDrawSurfaceSize([surface])` -> `{width, height, visibleWidth, visibleHeight, overscan}`. Text uses **Mesen's font metrics**: proportional advance (2-7 px per character as in Mesen / FCEUX), 9-pixel lines, Mesen's wrapping and background box (1 px above to 1 px below each line), so `measureString` and layouts match Mesen; the letter shapes are our 5x7 glyphs |
| state / input | `emu.getState()` (`cpu.{a,x,y,sp,pc,status,ps,cycleCount}`, `ppu.{frameCount,scanline,cycle,control,mask,status,...}`, `frameCount`, `masterClock`; nested tables and Mesen 2 flat keys like `state["cpu.pc"]`), `emu.setState(t)` (CPU registers and the PPU fields below), `emu.setPpuState(t)` (`control`, `mask`, `status` (bits 5-7), `videoRamAddr`, `tmpVideoRamAddr`, `xScroll`, `writeToggle`, `spriteRamAddr`; plain keys, `state.*` or `ppu.*`), `emu.isKeyPressed(name)` (Mesen key names: `"A"`, `"F1"`, `"Left Arrow"`, `"Space"`, `"Left Shift"`, `"Numpad 5"`, `"Mouse Left"` ...; Mesen 0.9 short names such as `"Left"` too; unknown name = error; desktop: the keyboard while BeamRacer has the focus; Android: hardware keyboard / gamepad keys), `emu.getMouseState()` -> `{x, y, relativeX, relativeY, left, middle, right}` (x / y in NES pixels over the picture, -1 outside; Android: touch or mouse; also feeds `input.get()` / `input.getmouse()`), `emu.getInput(port)` (0-based) -> `{a, b, select, start, up, down, left, right}`, `emu.setInput(input, port)` (Mesen 2) / `emu.setInput(port, input)` (0.9): `true` / `false` force a button, `nil` leaves it |
| misc | `emu.log(...)`, `emu.displayMessage(category, text)` (console), `emu.getLogWindowLog()`, `emu.getRomInfo()` (`name, path, fileName, prgChrCrc32Hash, format, isChrRam, mapperId, hasBattery, consoleType`), `emu.reset()`, `emu.takeScreenshot()` (PNG data as a string), `emu.saveSavestate()` -> string / `emu.loadSavestate(s)`, `emu.saveSavestateAsync(slot)` / `loadSavestateAsync(slot)` / `getSavestateData(slot)` / `clearSavestateData(slot)` (in-memory slots of the script), `emu.cpuType.nes`, `emu.drawSurface` |
| execution control | Uses the debugger (the same one the debugger window shows; attached when a script first needs it, released when the script stops). `emu.breakExecution()` stops at the next instruction; `emu.step(count, stepType)` with `emu.stepType` `step` (instructions), `stepOut`, `stepOver`, `cpuCycleStep`, `ppuStep` (dots), `ppuScanline`, `ppuFrame`, `specificScanline` (stop when scanline `count` starts), `runToNmi`, `runToIrq`; Mesen 0.9 `emu.execute(count, emu.executeCountType.cpuCycles / ppuCycles / cpuInstructions)`; `emu.resume()`. Stops land on instruction boundaries (the first one at or after the target). When a script stops the emulation the desktop opens the debugger window (Android: the debug screen) so you can continue; a stop the script asked for is continued when the script ends. `emu.stop([exitCode])` ends the script and pauses the emulation (Mesen stops the game; `LuaHost.ExitCode` keeps the code). `emu.rewind(seconds)` goes back through the rewind history (needs rewind on; not with the debugger attached, movies, TAS editor, netplay or RetroAchievements hardcore; from a memory callback it happens at the end of the frame) |
| debug info | `emu.getLabelAddress(label)` -> Mesen 2 table `{address, memType}` (RAM labels: `nesInternalRam`, PRG labels: `nesPrgRom` offset, registers: `nesMemory`), nil if unknown; labels come from the debugger (or the ROM's .mlb / .nl / .dbg / user label files). The table also works as a number (the CPU address, as Mesen 0.9 returned): `emu.read(emu.getLabelAddress("x"), ...)`, `+`, `-`, comparisons. `emu.convertAddress(address, [memType])`: CPU address -> `{address, memType}` of internal RAM / work or save RAM / PRG ROM it reaches now, or such an offset (or a CHR ROM offset) -> the CPU (PPU) address mapping it now; nil when unmapped. `emu.getAddressInfo` is the same; Mesen 0.9 `emu.getPrgRomOffset(addr)` / `getChrRomOffset(addr)` -> offset or -1. `emu.getAccessCounters(memType, counterType)` -> 0-based table, one entry per byte, `emu.counterType` `readCount` / `writeCount` / `execCount` / `lastReadClock` / `lastWriteClock` / `lastExecClock` (master clock), for `nesMemory`, `nesInternalRam`, `nesPrgRom`, `nesWorkRam` / `nesSaveRam` (PPU memory types read as zeros); `emu.resetAccessCounters()`. Counting starts when the script is loaded if its source mentions them (else at the first call) and costs nothing otherwise. `emu.getCdlData(memType)` (`nesPrgRom` / `nesChrRom`) -> 0-based table of CDL flags (bit 0 code, bit 1 data, as in Mesen; FCEUX-compatible bits above); the code/data logger runs from the script's start when its source mentions `getCdlData` |
| cheats / files | `emu.addCheat(cheatType, code)` (Mesen 2; `emu.cheatType.nesGameGenie`, `nesProActionRocky`, `nesCustom` = `"AAAA:VV"` or `"AAAA:VV:CC"` with compare; RAM addresses freeze the value) or `emu.addCheat(code)` (Mesen 0.9: Game Genie, our raw formats, or 8 hex digits = Pro Action Rocky). Script cheats show in Tools > Cheats, are not saved, and are removed by `emu.clearCheats()` (which leaves your own cheats alone) and when the script stops; blocked in RetroAchievements hardcore mode. `emu.getScriptDataFolder()` creates and returns `<BeamRacer data folder>/LuaScriptData/<script name>` (desktop: %AppData%\BeamRacer, or %AppData%\NesEmu kept from an older install, or the portable UserData folder; Android: the app's files folder); scripts still have no `io` library to write there |
| not supported | `emu.stepType.stepBack`; Mesen's other consoles' memory / cheat types. PPU memory callbacks only see $2007 accesses, access counters only CPU-side memory |

## Differences from FCEUX / BizHawk / Mesen

* Lua 5.2 semantics (MoonSharp): `bit32`, no `goto`, integer/float are both doubles; no `io`, `os.execute`, `require`, `dofile`, `loadfile` (sandboxed). `os.time/clock/date` exist.
* Text is the embedded 5x7 pixel font (not a vector font), rendered by the shared core rasterizer, so desktop, Android and `luashot` match exactly.
  Rects, text and pixels snap to the output pixel grid; lines and circles are anti-aliased. Text is not drawn with FCEUX's exact 8x8 glyph metrics (advance 6, line height 8 font pixels).
* `gui.text(x, y, s, fg, bg)`: `bg` is an outline colour (FCEUX's behaviour is similar); use `gui.textbox` for a background box.
* Write/read hook callbacks get FCEUX's `(addr, size, value)` (`memory.register*`) or BizHawk's `(addr, value, flags)` (`event.onmemory*`); they cannot replace the value (Mesen's `emu.addMemoryCallback` can).
* `memory.readbyterange` returns a table (FCEUX returns a string).
* `joypad.set` is per-frame. `input.get()` / `input.getmouse()` report the mouse over the picture (no keyboard keys; use Mesen's `emu.isKeyPressed`); no `emu.registerreset` (Mesen's `reset` event exists).
* `savestate.create/save/load` are in-memory; `savestate.saveslot(n)` / `loadslot(n)` use the emulator's real slots 0-9 (desktop and Android).
* All callbacks run synchronously on the emulation thread; `emu.frameadvance()` is only valid in the main body, not in callbacks.
* Drawing made in `registerbefore`, hooks and `registerafter` callbacks belongs to the frame being emulated and is shown with it.

## BizHawk and FCEUX compatibility

Common scripts written for BizHawk or FCEUX run unchanged through aliases and small shims:

| table | supported |
|---|---|
| `mainmemory` (BizHawk, the 2 KB "RAM" domain) | `read_u8 read_s8 read_u16_le/_be read_s16_le/_be read_u24_le/_be read_s24_* read_u32_le/_be read_s32_*`, matching `write_*`, `readbyte`, `writebyte`, `readbyterange(a, n)` (**zero-based** table, as in BizHawk), `writebyterange(t)`, `getname()`, `getcurrentmemorydomainsize()` |
| `memory` (BizHawk names) | the same `read_*` / `write_*` on the current domain (default `"System Bus"`), optional last argument = domain name; `usememorydomain(name)`, `getcurrentmemorydomain()`, `getcurrentmemorydomainsize()`, `getmemorydomainsize(name)`, `getmemorydomainlist()`, `read_bytes_as_array`. Domains: `RAM`, `System Bus`, `WRAM` (also `Battery RAM` / `PRG RAM`; $6000-$7FFF), `PPU Bus`, `CIRAM (nametables)`, `PALRAM`, `OAM` (read/write) and `PRG ROM` (read-only). FCEUX names (`readbyte`, `readword`, `readbyterange` 1-based...) always use the CPU bus |
| `event` | `onframestart`, `onframeend`, `oninputpoll` (= frame start), `onexit`, `onsavestate`/`onloadstate` (script and menu / hotkey slot saves / loads), `onmemorywrite/onmemoryread/onmemoryexecute(fn, [addr], [name], [domain])` (nil address = every address; callbacks get `(addr, value, flags)`), `onmemoryexecuteany`, `unregisterbyid(id)`, `unregisterbyname(name)`; every `on*` returns an id |
| `emu` | `frameadvance`, `yield` (= frameadvance), `framecount`, `lagcount`, `islagged`/`lagged`, `setislagged`/`setlagflag` (a frame without a $4016/$4017 read is a lag frame), `getsystemid()` = "NES", `getdisplaytype`, `totalexecutedcycles`, `softreset`, `poweron`; `limitframerate`, `minimizeframeskip`, `setrenderplanes`, `frameskip` are accepted and ignored. `FCEU` is an alias of `emu` |
| `client` | `pause`, `unpause`, `togglepause`, `ispaused`, `screenwidth`/`bufferwidth` (256), `screenheight`/`bufferheight` (240), `speedmode(percent)`, `getversion` (returns `"BeamRacer"`), `reboot_core`; a few window/padding setters are accepted and ignored |
| `console` | `log(...)` / `writeline(...)` (tables printed as `"key": value` lines), `write`, `clear` |
| `joypad` | `get()` -> `{["P1 A"]=..., ["P1 Up"]=..., ["P2 Start"]=...}`; `get(port)` / `read(port)` -> `A B Select Start Up Down Left Right` (plus FCEUX lower-case keys); `set(buttons, [port])` (BizHawk order, keys may be `"P1 A"`) or `set(port, buttons)` (FCEUX order); `getdown`, `getup` |
| `gui` (BizHawk) | `drawText`/`drawString(x, y, msg, [fore], [back], [size], [family], [style], [halign], [valign])`, `pixelText`, `drawBox(x1, y1, x2, y2, [line], [bg])`, `drawRectangle(x, y, w, h, [line], [bg])`, `drawLine`, `drawPixel`, `drawEllipse` (drawn as a circle of the mean radius), `drawPolygon(points, [dx], [dy], [line])` (outline), `drawAxis`, `clearGraphics`, `addmessage`, `use_surface("client"\|"emucore")`, `text(x, y, msg, [color], [anchor])` (anchor = `topleft` ... -> anchored HUD text). `drawImage` / `drawImageRegion` are ignored (scripts cannot read image files; a note is printed once) |
| `gui` (FCEUX) | `drawbox`, `drawline`, `drawpixel`, `drawtext`, `transparency(0-4)`, `register(fn)` (drawing function called after every frame), `popup` (prints), colours `"P00"`-`"P3F"` (NES palette) and FCEUX's partial `"#RRGGB"`-style hex rule, `""` = transparent |
| `savestate` | `saveslot(n)`, `loadslot(n)` (real slots 0-9), `registersave(fn)`, `registerload(fn)`; `memorysavestate.savecorestate()` -> id, `loadcorestate(id)`, `removestate(id)`, `clearstatesfromram()` |
| `bizstring` | `hex binary octal trim toupper tolower replace substring remove contains startswith endswith pad_start pad_end split` |
| FCEUX globals / Lua 5.1 | `AND OR XOR BIT SHIFT`, `math.mod`, `table.getn`, `table.maxn`, lenient `table.remove` (out-of-range = nil), `loadstring`/`load` (from strings), `require` / `dofile` of `.lua` files **in the script's own folder** (desktop and `luashot`; e.g. FCEUX's `x_functions.lua`) |
| stubs | `movie.*` (no movie: `active()` false, `mode()` nil, `framecount()` = emulator frame), `input.get()` (no mouse), `zapper.read()` (aim / trigger), `sound.get()` (FCEUX layout: `rp2a03.square1/square2/triangle/noise/dpcm` with volume, frequency, midikey, duty, regs, dmc fields), `rom.readbyte(offset)` (file offset incl. the 16-byte header), `rom.gethash()` |

Not supported: `forms.*` and other BizHawk window/UI tables (`client.*` beyond the list above, `tastudio`, `userdata`, `comm`, `nds`...),
FCEUX's `iup` / `auxlib` GUI toolkit and `gd` images, `io.*` / `os.execute` (sandbox), `taseditor`, real `movie.*` control.

Tested with FCEUX's bundled example scripts (from github.com/TASEmulators/fceux `output/luaScripts`, not included here):
SMB-Snow, SMB-Lives&HPDisplay, SMB-Jetpack (needs `x_functions.lua` next to it), SMB-AreaScrambler, SMB-Mouse, SMB3-RainbowRiding,
SMB2U, MegamanII-LaserEyes, Excitingbike (+ speedometer), Gradius-BulletHell, BoulderDash_AmoebaAI, BugsBunnyBirthdayBlowout,
PunchOutStats / Training / Challenge, TeenageMutantNinjaTurtles, NightmareElmStreet-4Player, tetris, ButtonCount, CustomLagIndicator_RvT,
ShowPalette, Sprites, SpritesSimple, SoundDisplay, SoundDisplay2, scrolling-pitch-display, AVI-HeadsUpDisplay, Subtitler, ZapperDisplay,
Rewinder and Multitrack run. Scripts that need `iup`/`auxlib` (SMB-HitBoxes, MemoryWatch, Registerfind, Luabot, the GUI examples) or `io.open`
(SMB-CompetitionRecorder, Multitrack2) do not.

## Packaging

- `package-desktop.sh [scratch dir]` builds `artifacts/BeamRacer-portable-win-x64.zip` (the single-file `BeamRacer.exe`, `openxr_loader.dll`, and from `packaging/desktop/` the `portable.txt` that keeps the copy's data in `UserData` beside it, plus `README.txt`, `LICENSE.txt` and `THIRD-PARTY-NOTICES.txt`). Run it from the repository root.
- `package-avalonia.sh [scratch dir]` builds `artifacts/BeamRacer-Avalonia-portable-win-x64.zip`: the cross-platform app as one self-contained `BeamRacer.Avalonia.exe` (its native Skia, HarfBuzz and SDL libraries inside it), and from `packaging/avalonia/` its `portable.txt` and `README.txt`, plus `LICENSE.txt` and `THIRD-PARTY-NOTICES.txt`. It stops if anything else is left beside the exe. Run it from the repository root.
