# Debug viewers: the core interfaces

The debug viewers (sprites, tiles, background layers, palettes, sound channels, memory) should work for every system, not only the
NES. A viewer therefore reads a console through a small set of optional interfaces in `src/NesCore/Inspect` (namespace
`NesCore.Inspect`; not `Debug`, which would shadow `System.Diagnostics.Debug` inside `NesCore`). A core implements the interfaces
it has; a viewer asks `core is ISpriteInspector` and leaves the console out of its menu when the answer is no.

## The interfaces

| Interface | What it gives | Members |
|---|---|---|
| `IConsoleCore.Memory` (existing `MemorySpace`) | Memory regions: name, kind, size, base address; `Peek` / `PeekBlock` without side effects; `Poke` where the space allows it | the list the Lua, RAM search and achievements code already use |
| `ISpriteInspector` | The sprite table as it is now: position, size, tile, palette, bank, priority, flips; each entry rendered | `SpriteCount`, `GetSprite(i, out SpriteInfo)`, `RenderSprite(i, Span<uint>)` |
| `ITileInspector` | Tile sheets (for example both VRAM banks), rendered with a chosen palette | `TileSheetCount`, `GetTileSheet(i, out TileSheetInfo)`, `RenderTileSheet(i, palette, Span<uint>)` |
| `ILayerInspector` | Background layers: whole-map image, scroll, visible screen, window | `LayerCount`, `GetLayer(i, out LayerInfo)`, `RenderLayer(i, Span<uint>)` |
| `IPaletteInspector` | Palettes as RGB, with the raw stored value | `PaletteCount`, `ColorsPerPalette`, `PaletteName`, `PaletteColor`, `PaletteRawValue` |
| `ISoundInspector` | Sound channels: name, state in words, current digital level, debug mute | `SoundChannelCount`, `SoundChannelMaxLevel`, `SoundChannelName`, `SoundChannelState`, `SoundChannelLevel`, `SoundChannelMuted`, `SetSoundChannelMuted` |

Images are 0xAARRGGBB, row-major, and sized by the info struct the viewer asked for first. A transparent sprite pixel is 0.

## Rules

- **Peeks and renders never change the console.** Reading the memory spaces or any image leaves the save state, the state hash
  and the picture as they were. No read side effects, no open-bus updates, no timers, no register writes. The Game Boy's
  `Memory` peeks are the ones that go through the same decoding as the bus without the effects. `NesTest inspecttest` compares
  the full save state before and after every read.
- **Read between frames, under the emulation lock.** The viewer polls at most 10 to 30 times a second from the UI thread inside
  `lock (EmuLock)`, copying into buffers the viewer owns. Renders allocate nothing themselves; the viewer keeps its buffers.
- **No cost when no viewer is open.** The cores do no inspection work on the frame path. `inspecttest` runs 300 frames with no
  viewer and checks that they allocate nothing.
- **What is shown is the state now.** A layer or sprite image is the console's current memory, not a record of the frame. A
  game that changes scroll, palettes or tiles inside a frame (dmg-acid2 changes its horizontal scroll on many scanlines) shows
  its end-of-frame state in the layer view. Viewers say so where it matters.
- **Mute is debug only.** `SetSoundChannelMuted` leaves a channel out of the mix the host plays. It changes no state, is not in
  a save state or a movie, and hosts clear every mute when a netplay session starts and in hardcore mode (RetroAchievements). A
  viewer that offers the mute disables it there.
- **Layer hide** (planned, per layer) follows the same rule: it changes only what is drawn into the picture, never timing or
  state, and is off in hardcore mode and netplay.
- **Indices** are the core's own: a palette index is the viewer's list of `IPaletteInspector` palettes (the same index a tile
  sheet and a sprite's `Palette` use); an out-of-range index throws `ArgumentOutOfRangeException`.

## Status

| System | Sprites | Tiles | Layers | Palettes | Sound + mute | Memory |
|---|---|---|---|---|---|---|
| Game Boy, Game Boy Color | done | done (both banks) | done (background and window; no per-layer hide yet) | done (colour RAM, or BGP/OBP0/OBP1) | done (4 channels) | existing spaces (cpu, wram, hram, save, vram, oam) |
| NES | not yet | not yet | not yet | not yet | not yet | existing |
| Super NES, GBA and the rest | not yet | | | | | existing where the core has them |

The viewers themselves (desktop and Android) still read the NES directly; porting them to these interfaces is the next step.

## Tests

`NesTest inspecttest [--root <folder with testroms/>]` (run from the repository root, or pass `--root`): the Game Boy checks
above, the two fixed scenes in `tools/NesTest/fixtures/gb/inspect-scene.s` (DMG) and `inspect-scene-cgb.s` (Color), whose
background, window and sprite pixels must equal their picture exactly, and dmg-acid2 / cgb-acid2 sprite decoding.
