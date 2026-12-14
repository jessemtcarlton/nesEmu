# Lua scripting

Scripts draw overlays on top of the game (text, boxes, lines, graphs), read and write memory, hook reads/writes/instruction
fetches, inject controller input and save/load in-memory states. The API follows FCEUX / BizHawk / Mesen naming so existing
scripts are easy to adapt. Engine: [MoonSharp](https://www.moonsharp.org/) (pure managed Lua 5.2, runs on desktop and Android).

* Desktop: **Tools > Lua Script Window... (Ctrl+L)**: load a `.lua` (or drop it on the window), Run / Stop / Restart, recent list,
  console, **auto-reload when the file changes** (save in your editor and the overlay updates; handy while making a video).
  Command line: `NesEmu.exe <rom> --lua <script.lua>`.
* Android: **Menu > Game > Lua script...**: Load (document picker), Restart, Stop; the dialog shows the console.
* Headless: `NesTest luashot <rom> <script.lua> <frames> out.png [--scale 4] [--press <hex>@<from>-<to>]` renders frame + overlay to a PNG;
  `NesTest luatest` runs the scripting test suite.

Scripts shipped here: `smb_hud.lua` (Super Mario Bros.: position/speed/timer, the game's own enemy hitboxes, graphs),
`ram_watch.lua` (configurable labelled RAM list with change highlighting), `input_display.lua` (controller),
`sprite_boxes.lua` (every OAM sprite boxed and numbered, 8-per-scanline overload markers).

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
Hooks: `registerwrite(a, [len,] fn)`, `registerread(a, [len,] fn)` call `fn(addr, value)` right after the access;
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

Colors: `"red"` (names: black white red green lime blue yellow cyan magenta orange gray pink purple brown teal gold skyblue clear), `"#RGB"`, `"#RRGGBB"`,
`"#RRGGBBAA"`, a number `0xAARRGGBB` (numbers up to 0xFFFFFF are treated as opaque RGB), or a table `{r, g, b, a}` (0-255).

`print(...)` writes to the script console. `bit` is an alias of `bit32`; `unpack` = `table.unpack`.

## Differences from FCEUX / BizHawk / Mesen

* Lua 5.2 semantics (MoonSharp): `bit32`, no `goto`, integer/float are both doubles; no `io`, `os.execute`, `require`, `dofile`, `loadfile` (sandboxed). `os.time/clock/date` exist.
* Text is the embedded 5x7 pixel font (not a vector font), rendered by the shared core rasterizer, so desktop, Android and `luashot` match exactly.
  Rects, text and pixels snap to the output pixel grid; lines and circles are anti-aliased. Text is not drawn with FCEUX's exact 8x8 glyph metrics (advance 6, line height 8 font pixels).
* `gui.text(x, y, s, fg, bg)`: `bg` is an outline colour (FCEUX's behaviour is similar); use `gui.textbox` for a background box.
* Write/read hook callbacks get `(addr, value)` (value written/read) rather than FCEUX's `(addr, size, value)`; they cannot replace the value.
* `memory.readbyterange` returns a table (FCEUX returns a string).
* `joypad.set` is per-frame; there is no `input.get`/mouse API, no `rom.*`, `movie.*`, `sound.*`, `emu.softreset`, memory domains or `emu.registerreset`.
* `savestate.*` is in-memory only (no slot files, no `savestate.object` from disk).
* All callbacks run synchronously on the emulation thread; `emu.frameadvance()` is only valid in the main body, not in callbacks.
* Drawing made in `registerbefore`, hooks and `registerafter` callbacks belongs to the frame being emulated and is shown with it.
