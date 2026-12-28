# Viewers

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

The viewers look inside a running game. The memory, pattern and sprite, nametable or background layer, and audio viewers are
shared: they read the console through the optional interfaces in `src/NesCore/Inspect` (see `docs/DEBUG.md`), so each one
opens for every system that offers its interface. The debugger works on the NES and, through a second window with a processor
picker, on the systems in the [debugger's table](debugger.md#which-systems). The code/data logger and the CPU / PPU status are
NES only.

## In the cross-platform app

The cross-platform desktop app (preview) has the Memory viewer, Pattern tables & sprites and the Nametable (background)
viewer in its **Debug** menu, reading the same interfaces, so the table below holds for it too (its selftest checks the NES;
the other systems are unverified there). They refresh after every frame the game shows, and close when another system starts.
The memory viewer edits a byte by clicking it and typing two hex digits. Its Debug menu also has the debugger, the code/data
logger, the CPU / PPU status, the audio viewer (for the same systems as the table's Audio Viewer column) and the chip
debugger (`src/BeamRacer.Avalonia/NesDebuggerWindow.cs`, `CpuDebuggerWindow.cs`, `DebugViewerWindows.cs`,
`ChipDebuggerWindow.cs`); its selftest checks them on the NES and the Game Boy.

## Which systems

| System | Pattern Tables & Sprites | Nametable (Background) Viewer | Audio Viewer | Memory Viewer |
|---|---|---|---|---|
| NES | two pattern tables, 64 sprites | four nametables | 2A03 and expansion channels | yes |
| Game Boy, Game Boy Color | VRAM (both banks on Color), 40 sprites | background and window | four channels | yes |
| Super NES | VRAM as 4, 2 and 8 bits per pixel (14 sheets), 128 sprites with their sizes | BG1-BG4 by mode, mode 7 (1024x1024), EXTBG | the SPC700's DSP: eight voices | yes |
| Game Boy Advance | background blocks at 4 and 8 bits per pixel, sprite VRAM (11 sheets), 128 sprites, affine ones drawn transformed | BG0-BG3 as text, affine or bitmap layers by mode | Pulse 1, Pulse 2, Wave, Noise, FIFO A, FIFO B | yes |
| Mega Drive | VRAM (4 sheets of 512 tiles), 80 sprites with their link order | Plane A, Plane B, the window | YM2612 FM 1-6, PSG 1-4 | yes |
| Master System, Game Gear | VRAM (512 tiles), 64 sprites | the background (mode 4) | PSG 1-4 (the Japanese FM unit is not listed) | yes |
| SG-1000 | TMS9918A pattern table (8 sheets), 32 sprites | the background in its TMS mode | PSG 1-4 | yes |
| PC Engine, SuperGrafx | each VDC's VRAM as background tiles and as 16x16 sprite cells (6 sheets per VDC), 64 sprites per VDC | each VDC's background map | PSG 1-6 (CD audio and ADPCM are not listed) | yes |
| Other cores | not yet | not yet | not yet | the cores that list their memory spaces |

`NesTest inspecttest` checks every system in the table on test ROMs and on commercial games when the ROM sets are present, and
the desktop selftest opens each viewer on the NES, the Game Boy, the Super NES, the Game Boy Advance and the Mega Drive and saves
a screenshot of each.

## What the viewers do

- **Memory Viewer**: a hex view of each memory space of the running console. Viewing never changes the console. Editing (click a
  byte and type hex digits) is offered only where the space can be written, and is blocked in hardcore mode.
- **Pattern Tables & Sprites**: the tile sheets drawn with the palette chosen in **Palette**, the palettes, the sprites as a table
  and as a grid, and the sprite layer over a checker. A system with more than two sheets (the Super NES, the GBA, the Mega Drive,
  the PC Engine) shows two **Sheet** boxes that pick the two sheets on show. The sprite grid's cells fit the system's largest
  sprite (64x64 on the Super NES and GBA, drawn at half size), and the sprite list's text gives each sprite's size, priority and
  the system's own detail: the Mega Drive's link list position, the GBA's affine matrix, the Super NES's name table.
- **Nametable (Background) Viewer**: the whole background map with the screen's scroll viewport, the tile grid and, where the
  layer has one, the attribute grid. A layer box picks the layer (the Game Boy's background or window, the Super NES's BG1-BG4,
  the GBA's BG0-BG3, the Mega Drive's planes and window, each VDC of a SuperGrafx). The text under the map describes the cell under
  the pointer. A layer the current mode does not have is listed with a note ("mode 1 has no BG4") and drawn blank.
- **Audio Viewer**: each channel's waveform (the last 512 values, triggered on a rising edge), its state, and **Mute** and
  **Solo**. The master mix is the last row. Muting changes only what the host plays: it is not stored in a save state or a movie,
  and it is refused, with a message, in RetroAchievements hardcore mode and during netplay. Hardcore mode or a netplay session
  clears every mute that is set. The boxes are the request: a tick is sent to the core at once. When the core's mutes differ from the last request (a restriction cleared them), every Mute and Solo box is unticked to match; a box is never ticked to show the core's state alone.

## Worked example: a Super NES mode 7 game

1. Load F-Zero and wait for the title screen. Open **Debug > Nametable (Background) Viewer**.
2. The layer box says **BG1 (mode 7)**: the map is the whole 1024x1024 track, 128x128 tiles of 8x8. The note under it gives the
   matrix (A, B, C, D) and the centre. The box drawn on the map is the screen's scroll position; it does not follow the rotation.
3. Pick **BG2**: in mode 7 it is listed as "BG2 (not in mode 7)", with the note "mode 7 has no BG2", unless the game sets
   EXTBG.
4. Open **Debug > Pattern Tables & Sprites**: each sprite line gives its priority, its size (small or large, as OBSEL
   sets them) and its name table. The mode 7 tiles are interleaved with the map in VRAM, so the 4-bit sheets look like noise: that is the data, not a fault.

## Worked example: Mega Drive sprites and their link order

1. Load Sonic The Hedgehog and wait for the title. Open **Debug > Pattern Tables & Sprites**.
2. The sprite list shows the 80 entries of the sprite table in table order. Each line says the entry's place in the link list
   ("number 1 in the link list") or "not in the link list": the VDP draws only the entries the chain from entry 0 reaches, in
   chain order, so an entry that is not reached is never on screen however its position looks.
3. Sonic on the emblem is made of sprites; the emblem, the wings and the ribbon are background tiles.
4. The Nametable viewer's **Plane A** holds the emblem and **Plane B** the sky, the hills and the sea; the note gives each plane's name table
   address, its size in cells and the scroll mode (whole screen, per cell or per line).

## Worked example: Game Boy Advance affine sprites and layers

1. Load a GBA game in a mode with a rotation/scaling layer (mode 1 or 2). The Nametable viewer lists BG2 (and BG3 in mode 2) as
   "BG2 (rotation/scaling)": the map is square, 128 to 1024 dots, of 8-bit tiles, and the note gives PA, PB, PC, PD and whether
   it wraps; the box is the reference point and ignores the rotation.
2. In a bitmap mode (3, 4 or 5) BG2 is the bitmap itself, frame 0 or 1 as the display control picks.
3. An affine sprite is drawn transformed inside its box (doubled when the double-size bit is set); its list line says "affine group n" (the parameter group it uses).

## Android

Menu > Debugger and viewers > Debugger / viewers… opens the Debug screen. On a system of the table above other than the NES it
shows the same interfaces as the desktop viewers, in tabs:

| Tab | What it shows |
|---|---|
| Tiles | One tile sheet, drawn with one palette: **‹ ›** pick the sheet and the palette. Transparent pixels show as a dark checker. |
| Layers | One background layer's whole map, its scroll and its note (mode, map size, matrix...): **‹ ›** pick the layer. |
| Sprites | Every sprite as a line: number, position, size, tile, palette, flips, priority and the system's note (link order, affine group...). |
| Palettes | Every palette as a row of swatches. |
| Audio | Each sound channel's name, state and level, with **Mute** / **Unmute** (refused in hardcore mode and during netplay; the mutes end when the tab is left), then the sound chip's whole state as text. |
| Memory | Each memory space the core lists, 256 bytes a page: **‹ ›** pick the space and the page, **+16 pages** jumps. Read only. |
| Debugger | The processor debugger ([Debugger](debugger.md#android)). |
| RAM search | As on the NES ([RAM search](ram-search.md)). |
| Chips | The chip debugger ([Chip studio](chip-studio.md#android)), on the NES too. |
| Strict | Strict-hardware mode and the profiler ([Debugging from an IDE](ide-debugging.md#android-strict-mode-and-the-profiler)), on the NES too. |

Code: `src/NesAndroid/Debug/InspectPanels.cs`. Checked by hand on the Android
emulator with the Mega Drive 240p test suite (every tab, and a channel muted and unmuted); the other systems use the same panels
but were not opened on a device (unverified).

## Rules that hold for every system

- Looking never changes the emulated console: the save state, the picture and the timing are the same after any read.
  `inspecttest` runs 120 frames of each game while reading every viewer after every frame, beside a twin run with no viewer,
  and compares their state hashes and pictures frame by frame.
- A viewer closes when the system it opened on stops running.
- Viewers cost nothing while they are closed: a frame with no viewer open allocates nothing.

Code: `src/NesEmu/Viewers/` (desktop), `src/NesCore/Inspect/` (the interfaces), `src/NesCore/Inspect/DebugMutes.cs` (the mute rules),
and each core's `*.Inspect.cs` files.
