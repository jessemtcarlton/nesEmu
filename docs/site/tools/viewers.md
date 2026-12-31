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
| Mega Drive with the 32X | as the Mega Drive, and the 32X's 256 colours as 16 more palettes | as the Mega Drive, and the 32X's two frame buffers (the shown one marked) | as the Mega Drive, and PWM left and right | yes |
| Sega CD | as the Mega Drive, and Word RAM as 4 more sheets (laid out as in 2M mode) | as the Mega Drive | as the Mega Drive, and the RF5C164's PCM 1-8 | yes |
| Virtual Boy | 4 sheets of 512 characters, 1024 objects (with their group) | the left and right frame buffers, BG maps 0-13 | the VSU's six channels | yes |
| Pokémon mini | map tiles and sprite tiles, 24 sprites of 16x16 | the map (with its scroll) and the frame buffer | the square channel | yes |
| Game & Watch | none (no tiles or sprites) | the LCD segments (the name of the one under the pointer) and the artwork | the buzzer | yes |
| MSX, MSX2 | the pattern table (3 parts) and the sprite patterns, 32 sprites | the screen in every TMS9918 / V9938 mode, with its vertical scroll | PSG A-C, SCC 1-5 (on an SCC cartridge), MSX-MUSIC FM 1-9 (with the FM unit) | yes |
| Commodore 64 | the character set as hi-res and as multicolour, 8 sprites (expanded, multicolour) | the screen in every VIC-II mode, with its fine scroll | SID voices 1-3 | yes |
| VIC-20 | the character set as hi-res and as multicolour (no sprites) | the screen (its columns, rows and character height) | Bass, Alto, Soprano, Noise | yes |
| Atari 2600 | none; the five objects (players, missiles, ball), each as drawn in the last frame | the whole frame with every line, and the playfield, ball, players and missiles each alone | TIA 1-2 | yes |
| Atari 5200, Atari 8-bit computers | the character set at CHBASE as 2 and 4 colours, 4 players and 4 missiles | the playfield from the display list (no players) | POKEY 1-4 | yes |
| Atari 7800 | the 256 characters at CHARBASE (160A), every object of the display lists | the screen drawn again from the display lists | TIA 1-2, POKEY 1-4 on a cartridge with one | yes |
| Atari Lynx | none; every sprite Suzy drew in the last frame | the display buffer, the drawing buffer and the collision buffer | Mikey's channels 0-3 | yes |
| Atari Jaguar | none; every bit-mapped object of the last frame, whole | the largest object (most games' frame buffer) | the DAC's left and right | yes |
| Nintendo 64 | TMEM as 16-bit RGBA, 8-bit and 4-bit intensity tiles (3 sheets, a grey ramp as the palette); no sprites | the framebuffer the VI shows (16- or 32-bit), with the RDRAM address under the pointer | none | yes |
| FM Towns | the 1024 sprite patterns (16 and 32768 colours), 1024 sprites | the VRAM layers (one or two) from their start address | YM2612 FM 1-6, RF5C68 PCM 1-8 | yes |

`NesTest inspecttest` checks every system in the table on test ROMs and on commercial games when the ROM sets are present, and
the desktop selftest opens each viewer on the NES, the Game Boy, the Super NES, the Game Boy Advance, the Mega Drive, the Atari
7800 and the Lynx (BeamRacer's own test programs) and, when the ROM sets are present, a Virtual Boy game, and saves a
screenshot of each.

On the newer cores (the rows from the 32X down) `inspecttest` also checks that the viewers show what the core drew: the main
layer's view, at its scroll and its place in the frame, is the frame's picture; the sprites' pixels are the frame's where the
viewer places them; every colour of the frame is in a palette; and, on the MSX, the C64 and the VIC-20, the frame's 8x8 cells are
tiles of the character sheet. Each check was proven by breaking the viewer code on purpose.

### Notes on the newer cores

- **Atari 2600, Lynx, Jaguar**: these consoles keep no list of what they drew (the TIA has no video memory, Suzy paints into RAM,
  the Object Processor writes each object's header back as it draws it). From the moment a viewer first asks, the core notes what
  it draws (one check of a field a pixel, sprite or object while no viewer has asked), and the viewers show the last frame
  finished after that: the first frame after opening a viewer shows nothing.
- **Atari 5200, 8-bit computers and 7800**: the playfield is drawn again from the display list as it is in memory now, by a copy of
  ANTIC and GTIA (MARIA on the 7800). From the first time the layer is shown, the machine notes each line's colour registers
  and character base (and PRIOR, CHACTL and HSCROL; CTRL on the 7800), and the copy takes them line by line, so the changes a
  display list interrupt makes are repeated; a change in the middle of a line shows from the next line, and the first frame
  after opening uses the registers as they are.
- **Jaguar**: an object is shown whole at one pixel a source pixel (a scaled object unscaled), in the colours of the video mode
  now; its place is its line buffer X and the picture row it began on.
- **Game & Watch**: the LCD is a set of segments, not tiles: the Nametable viewer shows the segment grid and names the segment
  under the pointer; the Pattern viewer has no sheets.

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
but were not opened on a device (unverified). On the Atari consoles the panels read the platform's own core inside the plugin
host, as the desktop viewers do. A system with no tile sheets (the Game & Watch, the 2600, the Lynx, the Jaguar) says so on the
Tiles tab.

## Rules that hold for every system

- Looking never changes the emulated console: the save state, the picture and the timing are the same after any read.
  `inspecttest` runs 120 frames of each game while reading every viewer after every frame, beside a twin run with no viewer,
  and compares their state hashes and pictures frame by frame.
- A viewer closes when the system it opened on stops running.
- Viewers cost nothing while they are closed: a frame with no viewer open allocates nothing.

Code: `src/NesEmu/Viewers/` (desktop), `src/NesCore/Inspect/` (the interfaces), `src/NesCore/Inspect/DebugMutes.cs` (the mute rules),
and each core's `*.Inspect.cs` files.
