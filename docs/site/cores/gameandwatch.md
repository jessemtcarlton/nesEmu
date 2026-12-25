# Game & Watch core

The Game & Watch is `GwCore.Gw` (`src/GwCore`): one Sharp SM510 or SM-5A 4-bit LCD microcontroller, its segment LCD, the key
matrix and the piezo buzzer. Sources: [`docs/cleanroom/GWCORE.md`](../../cleanroom/GWCORE.md) (the chips, from Sharp's data
books) and [`docs/cleanroom/GWARTWORK.md`](../../cleanroom/GWARTWORK.md) (the artwork from the user's .mgw files).

## At a glance

| Part | Class | Notes |
|---|---|---|
| CPU | `GwCpu` (`GwCpu.Sm510.cs`, `GwCpu.Sm5a.cs`) | SM510 (4,096-byte dumps) or SM-5A (1,856-byte dumps), chosen by the ROM's size; 61 us instruction cycle from the 32.768 kHz crystal |
| LCD | `Gw.Display.cs` | the segment outputs sampled 8 times a frame; a segment's darkness is the share of the frame it was driven (SM510: 132 outputs, SM-5A: 72) |
| Picture | `Gw.Display.cs`, `NesCore.GameAndWatch.GwArtwork` | the unit's artwork when BeamRacer has a map for the game and finds its .mgw file; else a generic grid of every segment output (288 x 152) |
| Keys | `GwKeyMap` | which matrix line each button closes, found by pressing each on the running game |
| Sound | `GwBuzzer` | R1 / R2 (SM510) or R1 (SM-5A) levels into a 1-bit buzzer stream |
| Frame | `Gw.cs` | 64 frames a second (the SM510 book's LCD frame frequency) |

## The picture

**With artwork.** The user's `.mgw` file (a package of another simulator project: pictures of the real unit) is read when the
game starts, through the folders described in the manual ([Opening games](../manual/opening-games.md#game--watch-artwork-mgw)).
BeamRacer's map for the game (`src/NesCore/Resources/GwArt/*.gwart`, its own data, see `GwArtMap.cs`) names the background
and, for each element picture, its place and the segment outputs that light it; a 7-segment digit is drawn as the glyph its
lit segments a-g show. Every picture is decoded (`RlePicture.cs`) and resampled once, to two sizes:

- the console picture: the background's aspect at 240 lines (a Wide Screen unit's 654 x 396 photo: 396 x 240), which the
  recorder, screenshots, thumbnails and the libretro core use;
- the HD picture: 768 x 720 (three lines per picture line), which the renderers draw over the squeezed front, as for the
  Virtual Boy's wide picture (`FrontFrame.SqueezeWide`'s layout).

A frame copies the background and blends each lit element over it by the share of the frame its segments were on. Nothing
is drawn again while no segment and no button changes. No picture is stored by BeamRacer: the pictures stay in memory while
the game runs.

**Without.** Games without a map, or whose .mgw is not found or cannot be read, show the generic grid: one cell per (common,
segment output) pair, a different shape per common, dark grey on a light grey-green.

### Mapped games

None yet. The maps are worked out black-box by running each game's program on this core and watching which segment outputs
follow the player, the falling objects, the misses and the score, and that needs the core to play the game as the unit does.
In this sitting (`NesTest gwarttest --segments`, see [`GWARTWORK.md`](../../cleanroom/GWARTWORK.md#why-no-map-ships-yet)):

- **Mickey Mouse ~ Egg** (SM-5A): the eggs roll and the score digit shows, but no segment for Mickey himself is ever lit,
  and while a movement key is held the H2 outputs (the W' shift register) change on every sample instead of holding a picture.
- **Turtle Bridge** (SM510): after ACL the lamp test and the clock run, but no button starts a game.

The places of elements, once maps exist, are BeamRacer's own judgement against the background's printed scenery (the
pictures carry no position), not a measured layout of the unit (unverified).

## Formats

The .mgw package (bzip2, then a tar-like archive whose checksums are not valid) and the .rle picture (run-length RGB565
with transparent runs) are described in [`GWARTWORK.md`](../../cleanroom/GWARTWORK.md), with how each was checked. The
reader caps sizes and refuses damaged data with a message; the game then shows the grid.

## Tests

- `NesTest gwtest`: instruction checks on tiny fake ROMs, the set's sweep, states and rewind.
- `NesTest gwarttest`: the bzip2 decoder (a stream made by Python's `bz2` and the test's own encoder; truncated, damaged and
  oversized data refused), .rle pictures and .mgw archives made by the test (and hostile ones), maps, compositing (lit,
  half-lit, digits, buttons, no allocation per frame), and the fallback to the grid. `--mgw <dir> --roms <dir>` checks the
  built-in maps against the user's files: per game, how many of the segments a scripted run lights are mapped.

## Known gaps

- No game has a map yet (see "Mapped games"): every game shows the segment grid until its map is added.
- Element places are judged by eye (unverified against a real unit).
- The .mgw's scripts and sounds are not used: the sound is the core's buzzer.
