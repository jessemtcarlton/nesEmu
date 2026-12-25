# Viewers

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

The viewers look inside a running game. The memory, pattern and sprite, nametable or background layer, and audio viewers are
shared: they read the console through the optional interfaces in `src/NesCore/Inspect` (see `docs/DEBUG.md`), so each one
opens for every system that offers its interface. The debugger, the code/data logger and the CPU / PPU status are NES only
(see [Debugger and viewers](debugger.md)).

## Which systems

| Viewer | NES | Game Boy | Game Boy Color | Other cores |
|---|---|---|---|---|
| Memory Viewer | yes | yes | yes | the cores that list their memory spaces (not checked one by one) |
| Pattern Tables & Sprites | yes | yes (both VRAM banks on Color) | yes | not yet |
| Nametable (Background) Viewer | yes (four nametables) | yes (background and window) | yes | not yet |
| Audio Viewer | yes | yes (four channels) | yes | not yet |

Game Boy and Game Boy Color are checked by `NesTest inspecttest` and by the desktop selftest, which opens each of these on the
NES and on the Game Boy and saves a screenshot of each. Super NES, Game Boy Advance and the other systems are not covered yet.

## What the viewers do

- **Memory Viewer**: a hex view of each memory space of the running console. Viewing never changes the console. Editing (click a
  byte and type hex digits) is offered only where the space can be written, and is blocked in hardcore mode.
- **Pattern Tables & Sprites**: the tile sheets (the NES's two pattern tables; the Game Boy's VRAM, one or two banks) drawn with
  the palette chosen in **Palette**, the palettes, the sprites as a table and as a grid, and the sprite layer over a checker.
- **Nametable (Background) Viewer**: the whole background map with the screen's scroll viewport, the tile grid and, where the
  layer has one, the attribute grid. A layer box picks the Game Boy's background or window. The text under the map describes the
  cell under the pointer.
- **Audio Viewer**: each channel's waveform (the last 512 values, triggered on a rising edge), its state, and **Mute** and
  **Solo**. The master mix is the last row. Muting changes only what the host plays: it is not stored in a save state or a movie,
  and it is refused, with a message, in RetroAchievements hardcore mode and during netplay. Hardcore mode or a netplay session
  clears every mute that is set. The boxes are the request: a tick is sent to the core at once. When the core's mutes differ from the last request (a restriction cleared them), every Mute and Solo box is unticked to match; a box is never ticked to show the core's state alone.

## Rules that hold for every system

- Looking never changes the emulated console: the save state, the picture and the timing are the same after any read.
- A viewer closes when the system it opened on stops running.
- Viewers cost nothing while they are closed: a frame with no viewer open allocates nothing.

Code: `src/NesEmu/Viewers/` (desktop), `src/NesCore/Inspect/` (the interfaces), `src/NesCore/Inspect/DebugMutes.cs` (the mute rules).
