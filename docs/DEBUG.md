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
| `ILayerInspector` | Background layers: whole-map image, scroll, visible screen, window, attribute block and a note; the text for a map cell under the pointer | `LayerCount`, `GetLayer(i, out LayerInfo)`, `RenderLayer(i, Span<uint>)`, `DescribeMapPosition(i, x, y)` |
| `IPaletteInspector` | Palettes as RGB, with the raw stored value | `PaletteCount`, `ColorsPerPalette`, `PaletteName`, `PaletteColor`, `PaletteRawValue` |
| `ISoundInspector` | Sound channels: name, state in words, current level (per channel maximum), debug mute, waveform history (off until a viewer asks), the register text | `SoundChannelCount`, `SoundChannelMaxLevel(ch)`, `SoundChannelName`, `SoundChannelState`, `SoundChannelLevel`, `SoundChannelMuted`, `SetSoundChannelMuted`, `SetSoundHistory`, `SoundChannelHistory`, `SoundDescription` |

Images are 0xAARRGGBB, row-major, and sized by the info struct the viewer asked for first. A transparent sprite pixel is 0.

## Rules

- **Peeks and renders never change the console.** Reading the memory spaces or any image leaves the save state, the state hash
  and the picture as they were. No read side effects, no open-bus updates, no timers, no register writes. The Game Boy's
  `Memory` peeks are the ones that go through the same decoding as the bus without the effects. `NesTest inspecttest` compares
  the full save state before and after every read.
- **Read between frames, under the emulation lock.** A shared viewer refreshes once per presented frame (when a frame arrives;
  every 200 ms when none does, paused or stopped), never more than 10 to 30 times a second. Its whole refresh (`ViewerForm.SafeRefresh`) runs inside `lock (EmuLock)`, so no frame changes a size or a buffer between two
  reads (a sprite that changes size after `GetSprite` still renders into the span it was sized for: `RenderSprite` fills at most
  `dest.Length` pixels). The viewer copies into buffers it owns and keeps them: a refresh allocates nothing (the NES background
  render keeps its scratch on the PPU, `[NonState]`; the palette strip reuses its arrays while the palette size holds).
- **Index arguments are checked.** A negative index, or one past the count, throws `ArgumentOutOfRangeException` on every
  interface method (`inspecttest` checks both cores).
- **No cost when no viewer is open.** The cores do no inspection work on the frame path. `inspecttest` runs 300 frames with no
  viewer and checks that they allocate nothing.
- **What is shown is the state now.** A layer or sprite image is the console's current memory, not a record of the frame. A
  game that changes scroll, palettes or tiles inside a frame (dmg-acid2 changes its horizontal scroll on many scanlines) shows
  its end-of-frame state in the layer view. Viewers say so where it matters.
- **Mute is debug only.** `SetSoundChannelMuted` leaves a channel out of the mix the host plays. It changes no state, is not in
  a save state or a movie. `NesCore.Inspect.DebugMutes` holds the rules and is the only way a viewer sets one (through `EmulatorHost.SetDebugSoundMutes`
  on the desktop, and through the same rules in the Android debug screen's audio panel). A mute is refused while RetroAchievements
  hardcore mode or a netplay session applies (one notice per refused click), a netplay session starts with every mute cleared,
  and while hardcore mode is on every mute is cleared after each frame. A mute only ever applies to the core that is running: a
  viewer closing on another core unmutes its own core. Unmuting always works. The mute and the
  waveform history are `[NonState]` fields (a state load leaves them alone).
- **Writes are a viewer's, in their own space.** The NES's `vram` space is read-only, as it is on the main build; palette RAM and,
  where the cartridge's CHR is RAM, CHR have their own writable spaces. A region with a console address says so (the NES palette
  at `$3F00`); the viewers show the address.
- **Layer hide** (planned, per layer) follows the same rule: it changes only what is drawn into the picture, never timing or
  state, and is off in hardcore mode and netplay.
- **Indices** are the core's own: a palette index is the viewer's list of `IPaletteInspector` palettes (the same index a tile
  sheet and a sprite's `Palette` use); an out-of-range index throws `ArgumentOutOfRangeException`.

## Status

| System | Sprites | Tiles | Layers | Palettes | Sound + mute | Memory |
|---|---|---|---|---|---|---|
| Game Boy, Game Boy Color | done | done (both banks) | done (background and window; no per-layer hide yet) | done (colour RAM, or BGP/OBP0/OBP1) | done (4 channels, history, mute) | existing spaces (cpu, wram, hram, save, vram, oam) |
| NES | done (64 sprites) | done (both pattern tables, palette choice) | done (four nametables, scroll; no per-layer hide yet) | done (8 palettes, palette RAM) | done (2A03 channels, expansion row, master, history, mute) | existing spaces, plus prg and chr (cartridge) |
| Super NES, GBA and the rest | not yet | | | | | existing where the core has them |

The desktop Pattern, Nametable, Audio and Memory viewers read only these interfaces, so they work for every core that has them
(the Debug menu shows each one only for a running core that offers it). The NES's debugger, status and code/data logger stay
NES only, and the Android Debug screens still read the NES directly (the next phase).

The chip debugger (Debug > Chip Debugger, `src/NesEmu/ChipStudio`) does not use these interfaces: it listens to the sound chip
class itself. Each core's chip class has a `WriteSink` (`NesCore.ChipStudio.IChipWriteSink`, not state, a null check when no
debugger is attached) told every register write; the NES has `Nes.SoundWriteSink`, told every CPU write, which
`MusicCore.Studio.LiveChips` narrows to the 2A03 and the board's expansion chip. Its mute, solo and scopes act on a standalone
copy of the chip playing a capture (`SoundChip`), never on the game. See [the chip studio tutorial](site/tools/chip-studio.md).

## Tests

`NesTest inspecttest [--root <folder with testroms/>]` (run from the repository root, or pass `--root`): the NES checks (the
per-read side-effect check on both NES test ROMs, the viewer images against the hashes main's viewer code gave for two ROMs,
the mute, the history and the allocation check on nestest), the host's hardcore and netplay mute rules on both cores, the Game Boy
checks above, the two fixed scenes in `tools/NesTest/fixtures/gb/inspect-scene.s` (DMG) and `inspect-scene-cgb.s` (Color), whose
background, window and sprite pixels must equal their picture exactly, and dmg-acid2 / cgb-acid2 sprite decoding.
