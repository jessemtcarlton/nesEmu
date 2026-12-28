# Drawing and canvases

[Lua manual](index.md) | [API reference](reference.md) | [Documentation home](../index.md)

A script draws in two places: the **overlay**, over the game picture, and **canvases**, separate surfaces outside the
picture. Both are made of the same drawing commands and are rasterized by the same software renderer
(`OverlayRenderer`), which gives identical pixels on the desktop app, on Android and in `NesTest luashot`.

## The overlay

### Commands, not pixels

`gui.text`, `gui.box`, `gui.line` and the other drawing functions do not change pixels. Each call adds a command (a
rectangle, a line, a pixel, a circle, text or an image) to the script's drawing list. At the end of the frame the list is
published as one immutable snapshot, and the display draws that snapshot over the frame it belongs to. Because of this:

* Drawing is shown with the frame in which it was made: in the main body after `emu.frameadvance()` returned, in
  `registerbefore` / `registerafter` callbacks, in memory hooks during the frame, in a Mesen `endFrame` callback.
* The list is **cleared at the start of every frame**. A script that wants something to stay must draw it again every
  frame, or call `gui.persist(true)` (then nothing is cleared until `gui.clear()`).
* A frame holds at most 40000 commands; beyond that, calls are ignored and the console shows a warning for that frame.
* While the emulation is paused, the last published overlay stays on the screen.

### Resolution

The overlay is **not** drawn into the 256x240 game picture. It is rasterized at the display's output resolution, the size
of the window or the phone's screen, into a separate transparent layer that is blended over the scaled picture. So text and
lines stay sharp at any window size, and a box from (8, 8) to (23, 23) covers exactly the NES pixels 8 to 23 at any scale.

* Rectangles, pixels and text snap to the output pixel grid (a crisp, pixel-art look).
* Lines and circles are anti-aliased.
* Coordinates may be fractions: at 4x, `gui.pixel(10.25, 10)` lands one output pixel to the right of `gui.pixel(10, 10)`.
* The overlay follows the display's crop, aspect ratio and integer scaling, so a box stays on its sprite.

### Coordinate spaces

| space | set with | coordinates | clipped to |
|---|---|---|---|
| NES pixels (default) | `gui.space("nes")` | 0-255 x 0-239, the game's own pixels | the game picture |
| screen | `gui.space("screen")`, BizHawk `gui.use_surface("client")` | output (window) pixels; a negative coordinate counts from the right or bottom edge (`-1` = the last column / row), and text placed at a negative x / y is right / bottom aligned to that point | the whole view, including the black bars |
| HUD anchor | `gui.hud(anchor, ...)`, `gui.hudbox(anchor, ...)`, BizHawk `gui.text(x, y, msg, color, anchor)` | an anchor inside the picture (`tl tr bl br top bottom center`, 3 NES pixels in from its edges) plus an optional offset in NES pixels | the whole view |

Consecutive HUD calls to the same anchor **stack**: the second line goes below the first (above it for the bottom
anchors), with a small gap, so a script does not have to compute line positions. The text size is in NES pixels per font
pixel, as in the NES space.

In screen space the text `size` counts screen pixels per font pixel and defaults to 2; in NES space it counts NES pixels
per font pixel and defaults to 1.

### Drawing beside the picture: margins

When the window is wider (or taller) than the picture, the picture has empty bars beside it. `gui.margin(side)` gives a
surface for one of them (`"left"`, `"right"`, `"top"` or `"bottom"`):

| method | does |
|---|---|
| `m:size()` -> w, h; `m:width()`, `m:height()` | the bar's size in output pixels, as the app last drew the window (0 x 0 before the first draw and in headless runs without `--view`) |
| `m:text(x, y, s, [color], [back], [size])`, `m:textbox`, `m:box` / `m:rect`, `m:drawrect`, `m:line`, `m:pixel`, `m:circle`, `m:graph`, `m:measure`, `m:inputdisplay` | the `gui.*` function of the same name, in the bar: output pixels from the bar's top-left corner, negative coordinates from its right / bottom edge, clipped to the bar; text size counts output pixels per font pixel and defaults to 2, as in screen space |
| `m:mouse()` -> `{x, y, inside, left, right, middle}` | the pointer in the bar's output pixels (x = y = -1 when it is not over the bar) and the buttons; on Android a finger on the screen is the left button. Watch `left` going from false to true for a click. `gui.mouse()` gives the same in the whole view's pixels |
| `m.side` | the side's name |

The left and right bars run the full height of the view, the top and bottom bars its full width. The drawing is placed
when the frame is drawn, so it follows a resized window or a turned phone at once; read `m:size()` each frame to lay text
out. `gui.view()` returns the whole view: `width`, `height`, and the picture's `x`, `y`, `picturewidth`, `pictureheight`.

`gui.reserve(side, px)` shrinks the picture so that the bar on that side is at least `px` output pixels wide (or high);
`gui.reserve(side, 0)` gives the room back, `gui.reserve()` clears every side, and stopping the script clears them too.
With a TV or handheld frame on, the frame's artwork fixes where the picture goes: the reserve is ignored and the margins
are the artwork beside the picture, which margin drawing covers. With integer scaling the picture may shrink by a whole
step to make the room.

```lua
gui.reserve("left", 220)
local left = gui.margin("left")
while true do
  local w, h = left:size()
  left:box(0, 0, w - 1, h - 1, "#000000C0", "clear")
  left:text(8, 8, "Player 1", "yellow")
  emu.frameadvance()
end
```

Screenshots and recordings show the picture only: margin drawing is not in them (there is no setting to include it yet).
`NesTest luarun ... --view WxH` saves pictures of a whole W x H window with the margins (see
[Getting started](getting-started.md)). The desktop app (Direct3D and GDI), the cross-platform app and Android (canvas
and OpenGL drawing, both orientations) all report their view and place margin drawing the same way, through the shared
renderer. The renderer's placement and clipping are tested (`NesTest luatest`) and the pictures were checked in `luarun`;
margin drawing has not yet been looked at in the apps' own windows (unverified).

### Text

By default text uses an embedded 5x7 pixel font: each character is 6 font pixels wide and each line 8 font pixels high, `\n` starts a
new line. `gui.measure(text, [size])` returns the width and height in NES pixels:
`(columns x 6 - 1) x size` by `(lines x 8 - 1) x size`. `size` scales the font: `0.5` is a tiny font that is still legible
on a large window, `2` is double size.

`gui.text` draws white text with a black outline. The fifth argument is the outline colour (`"clear"` for none). For text
on a box use `gui.textbox` (the default box is black at about 70% opacity) or `gui.hudbox`.

### Smooth text

Besides the pixel font, text can be drawn in a smooth font: the app's own Chakra Petch (sans and bold) or JetBrains Mono
(fixed width; bold is drawn twice a little apart), bundled under the SIL Open Font License. Smooth text is anti-aliased
and drawn at the window's resolution, not in the game's pixels, by the same renderer on every front end (Direct3D and GDI
on Windows, the cross-platform app, Android, headless pictures), so it looks the same everywhere.

Turn it on for all later text with `gui.font`, or for one call with a table of options as `gui.text`'s fourth argument:

```lua
gui.font({ font = "sans", size = 9, outline = "black" })   -- gui.text, textbox, hud, hudbox and measure use it from now on
gui.text(10, 10, "HP 25/30")                                -- old arguments still work: colour, outline (or box), size multiple
gui.text(128, 40, "PERFECT x2", { color = "lime", bold = true, size = 12, align = "center", shadow = true })
local w, h = gui.measure("PERFECT x2", { bold = true, size = 12 })
gui.font("pixel")                                           -- back to the 5x7 font (also gui.font())
```

| option | meaning |
|---|---|
| `font` / `face` | `"sans"` (default), `"bold"`, `"mono"`, or `"pixel"` for the 5x7 font |
| `size` | the font's em in NES pixels (default 10), or output pixels in screen space and in the bars (default 16); 1-512 |
| `bold` | `true` for the bold face |
| `color` / `fg`, `back` / `box` | text colour (default white) and a box behind it (default none for `text`, black at 69% for `textbox`) |
| `outline` | a ring around each glyph (a twelfth of the em, at least one output pixel); `true` = black; default black for `text` |
| `shadow` | a drop shadow below right, as far as the outline; `true` = black at 75% |
| `align` | `"left"` (default), `"center"` or `"right"`: `x` is the text's left edge, middle or right edge |

`gui.measure` with smooth text returns exact widths: they are a multiple of the size, so a layout measured once is the same
in any window. Positions and sizes follow `gui.space` and the bars as the pixel font does. In `gui.font`'s positional form
(`gui.text(x, y, s, color, outline, size)`) `size` multiplies the font's size. `gui.hud` / `gui.hudbox` take the options table
as their third argument (then `dx, dy`).

The Mesen function `emu.drawString` lays text out with Mesen's proportional metrics (2 to 7 pixels per character, 9-pixel
lines and Mesen's background box) so that layouts made for Mesen line up; the letter shapes are the same 5x7 glyphs.

### Colours and opacity

Colours are strings (`"red"`, `"#RGB"`, `"#RRGGBB"`, `"#RRGGBBAA"`), numbers (`0xAARRGGBB`; up to `0xFFFFFF` a number is an
opaque RGB colour), or tables `{r, g, b, [a]}` with 0-255 values. `"clear"`, `""`, `nil` and `false` are transparent. The
full list is in the [reference](reference.md#colours). Mesen functions take Mesen's own format (alpha inverted) when the
colour is a number.

`gui.opacity(a)` multiplies the alpha of everything drawn after it (0 = invisible, 1 = as given) until it is changed;
FCEUX's `gui.transparency(0-4)` sets the same value (`4` = invisible).

### Rendering order

Commands are drawn in the order they were made, each blended over the ones before it. The app's input display is drawn
on top of the script's overlay, in the same layer.

## Canvases

`gui.canvas(width, height, [title])`, or BizHawk's `gui.createcanvas(width, height, [x], [y])`, creates a drawing surface
**outside** the game picture and returns an object with drawing methods.

* Size 1 to 2048 pixels in each direction; at most 8 canvases per script.
* **Desktop**: each canvas is its own tool window, to the right of the main window unless `x, y` (screen pixels) were given.
  The window can be resized; the picture is scaled nearest-neighbour, by whole multiples when they fit. Closing the window
  hides it until the script restarts.
* **Android**: the first canvas is a panel below the game in portrait, beside it in landscape when the side bars are wide
  enough, otherwise a small panel over the top left of the picture.
* `NesTest luashot` saves each canvas as `<out>-canvas<n>.png`.
* Canvases close when the script stops or calls `c:close()`.

### Retained drawing

A canvas works like BizHawk's: drawing is **retained**. What was drawn stays until the canvas is cleared with `c:clear()`
(default colour black) or `c:Clear(color)`; nothing is cleared at the start of a frame. A canvas is opaque: a translucent
clear colour is applied over black.

Commands are rasterized at the canvas's own resolution by the same renderer as the overlay, at the end of each frame or when
the script calls `c:refresh()` / `c:Refresh()`. The window only scales the finished picture. A script that draws a great
deal without refreshing is rasterized early, every 8192 commands.

### Coordinates and methods

Canvas coordinates are canvas pixels, (0, 0) at the top left. Every canvas method reuses the `gui.*` implementation with the
canvas as the target, so arguments and colours are the same; `gui.opacity` and `gui.space` do not apply on a canvas (it is
always canvas pixels at full opacity). HUD anchors work relative to the canvas.

Methods can be called as `c:text(...)` or `c.text(...)`. Our names: `clear`, `text`, `drawtext`, `textbox`, `hud`, `hudbox`,
`box`, `rect`, `drawrect`, `line`, `pixel`, `circle`, `graph`, `measure`, `inputdisplay`, `refresh`, `settitle`, `title`,
`getmouse`, `close`; BizHawk's names: `Clear`, `Refresh`, `SetTitle`, `SetLocation`, `GetMouseX`, `GetMouseY`, `DrawText`,
`DrawString`, `DrawRectangle`, `DrawBox`, `DrawLine`, `DrawPixel`, `DrawEllipse`, `DrawPolygon`, `DrawArc`, `DrawPie`,
`DrawAxis`, `DrawInputDisplay`. The [reference](reference.md#canvases) lists their arguments.

`c:getmouse()` returns `{x, y, left, right, middle, inside}`: the pointer in canvas pixels (`-1` outside the canvas) and
the buttons, so a canvas can be a small interactive panel.

```lua
local c = gui.canvas(200, 100, "Speed")
while true do
  c:clear("#101418")
  local v = memory.readbytesigned(0x57)
  c:text(4, 4, "X speed " .. v)
  c:graph("vx", v, 4, 16, 192, 80, -48, 48, "yellow")
  emu.frameadvance()
end
```

## Screenshots and recordings

| output | overlay | canvases | app input display |
|---|---|---|---|
| Desktop screenshot | included when **Overlay in screenshots** (Lua window toolbar) is on, the default | no | no |
| Android screenshot | included (burned in at 4x the console resolution) | no | no |
| Video recording (desktop and Android) | **no**: the recorder takes the console's own frame | no | no |
| `NesTest luashot` | included | saved as separate PNG files | no |
| `NesTest luarun` | included; with `--view WxH` the whole window with the margins | no | no |
| Mesen `emu.takeScreenshot()` | no: the console's frame only | no | no |

For a raw desktop screenshot (the 256x240 frame) the overlay is burned in at 4x so that its text stays sharp; a filtered
screenshot gets it at the filtered image's resolution.

## The renderer

`OverlayRenderer` (in `src/NesCore/Scripting`) is a small software rasterizer with no GPU or platform dependency. It takes an
`OverlayFrame` (the command snapshot) and an `OverlayView` (the view size, where the picture sits in it and the crop) and
fills a premultiplied ARGB buffer. The desktop app blends that buffer over the frame (GDI or its GPU path), Android does the
same in its renderer, and screenshots composite it with `CompositeOnto`. The app's input display uses the same renderer, so
`inputdisplay.draw` and the app's own display look identical.
