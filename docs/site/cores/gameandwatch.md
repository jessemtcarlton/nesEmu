# Game & Watch core

The Game & Watch is `GwCore.Gw` (`src/GwCore`): one Sharp SM510 or SM-5A 4-bit LCD microcontroller, its segment LCD, the key
matrix and the piezo buzzer. Sources: [`docs/cleanroom/GWCORE.md`](../../cleanroom/GWCORE.md) (the chips, from Sharp's data
books) and [`docs/cleanroom/GWARTWORK.md`](../../cleanroom/GWARTWORK.md) (the artwork from the user's .mgw files).

![Game & Watch core: the Sharp SM510 or SM-5A (CPU, program ROM, data RAM, divider) with the key matrix, LCD latches, buzzer and the artwork](../img/diagrams/core-gw.png)

Diagram source: [`diagrams/core-gw.txt`](../diagrams/core-gw.txt); the code it was drawn from is listed under the picture.

## At a glance

| Part | Class | Notes |
|---|---|---|
| CPU | `GwCpu` (`GwCpu.Sm510.cs`, `GwCpu.Sm5a.cs`) | SM510 (4,096-byte dumps) or SM-5A (1,856-byte dumps), chosen by the ROM's size; 61 us instruction cycle from the 32.768 kHz crystal |
| LCD | `Gw.Display.cs` | the segment outputs sampled 8 times a frame; a segment's darkness is the share of the frame it was driven (SM510: 132 outputs, SM-5A: 72) |
| Picture | `Gw.Display.cs`, `NesCore.GameAndWatch.GwArtwork` | the unit's artwork when BeamRacer has a map for the game and finds its .mgw file; else a generic grid of every segment output (288 x 152) |
| Keys | `GwKeyMap` | which matrix line each button closes, per game, found by pressing each on the running game (inferred by trying; which of a movement pair is left is a guess) |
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

| Game | Chip | `.mgw` | Segments mapped |
|---|---|---|---|
| Mickey Mouse ~ Egg | SM-5A | Mickey Mouse (Nintendo, Wide Screen) | all 72 |
| Parachute | SM-5A | Parachute (Nintendo, Wide Screen) | all 72 |
| Turtle Bridge | SM510 | Turtle Bridge (Nintendo, Wide Screen) | 129 of 132 (24, 57, 58 never lit) |
| Lifeboat | SM510 | Lifeboat (Nintendo, Multi Screen), both screens side by side | 128 of 132 (the four bs outputs never lit) |

The other games show the segment grid. Donkey Kong, whose package is in the user's folder, is not mapped: on this core
its Mario does not walk in play (see "Known gaps"). Chef, Green House, Octopus, Oil Panic, Rain Shower, Squish and Tropical Fish have no package there.

Each map was worked out black-box by running the game's program on this core and watching which segment outputs follow
the player, the falling objects, the misses, the score and the clock (`NesTest gwarttest --segments`, see
[`GWARTWORK.md`](../../cleanroom/GWARTWORK.md#the-maps)): every output got a role from what it does, then the package
picture whose name fits it. The digits are found from the clock's minute digit counting 0 to 9: the two units wire the
decoder's lines to the glass differently. The places of the pictures are BeamRacer's own judgement against the
background's printed scenery (the pictures carry no position), not a measured layout of the unit (unverified). Outputs
with no role to show (lit only by the lamp test after ACL, or lit all the time) are listed on a map's `none` line: they
count as mapped and draw nothing.

Findings from the black-box runs, in the core or its button table, not in the maps (details in GWARTWORK.md):

- **Mickey Mouse ~ Egg** never scores a catch: with Mickey at any of his four places, every egg that reaches the end of a
  ramp breaks. So which ramp of a side each key reaches is not shown by the game; the map draws Up and Right reaching the
  upper ramps (a guess).
- **Parachute's** boat moves right on the alpha line, which no button closed: the Right button was R3 / K4, which lights
  the alarm figures. Right is now alpha (fixed): Left (beta) and Right walk the boat to either end and back, checked by
  `NesTest gwtest --roms <dir>` ("boat: Parachute's boat goes both ways").
- **Turtle Bridge's** Left button was S1 K1, which walks the hero right like K2 and K3; S1 K4 walks him left. Left is
  now S1 K4 (fixed), checked by `gwtest --roms` ("walk: Turtle Bridge's hero goes both ways"). Five outputs (1, 34, 36,
  41, 55) light only in the lamp test (a `none` line, no picture); the right-hand
  tourist, on two bs outputs, blinks every 4 seconds in play and in the clock (unverified against a unit).
- **Lifeboat** has a boat on each screen, moved together by Left and Right: what looked like one boat lit in two places
  at once is the pair (each screen's falls land at its own places, the left boat sets passengers down at the island and
  the right one at the cliff). `gwtest --roms` walks both boats right and back.

Two earlier findings that stopped this work were core bugs, both in LB (load BL from the instruction), now corrected
(details and evidence in [`GWCORE.md`](../../cleanroom/GWCORE.md), proposed corrections in the [errata](../errata.md)):
Mickey Mouse ~ Egg never lit Mickey (LB loaded words 0-3 instead of 0, 9, 10, 11), and Turtle Bridge, Oil Panic and Rain
Shower never started a game (the data book's circled plus in LB read as XOR). With both, all 12 dumps start from Game A
and move on Left and Right (`NesTest gwtest --part games --roms <dir>`).

## Formats

The .mgw package (bzip2, then a tar-like archive whose checksums are not valid) and the .rle picture (run-length RGB565
with transparent runs) are described in [`GWARTWORK.md`](../../cleanroom/GWARTWORK.md), with how each was checked. The
reader caps sizes (a picture at 4 Mpx, a map's pictures at 32 Mpx in all, the scaled layers it keeps at 8 Mpx) and refuses damaged data with a message; the game
then shows the grid. Artwork 256 pixels wide or narrower (a Multi Screen unit's tall picture, 194 x 240) gets an HD
picture at 3 times its own size, which the apps place where the picture's columns are and draw sharp at its aspect (a raw HD
screenshot holds only that part). No built-in map uses a narrow picture yet: the four mapped units' pictures are all wide; a
Donkey Kong map, on its tall open picture, would be the first.

## Tests

- `NesTest gwtest`: instruction checks on tiny fake ROMs (LB's words on both chips, the SM-5A decoder halves, the button
  tables), the set's sweep, states and rewind. With `--roms <dir>`, each game is also played: Time, then Game A must start it
  (sound, a changing picture), and Left and Right must each change the picture against a run without them (Donkey Kong, whose
  Mario does not walk on this core, must instead never light his walk's outputs 7, 88, 87 and 5, so a fix shows: a press
  there does change the picture, but what that shows is not known); Parachute's
  boat, Turtle Bridge's hero and both of Lifeboat's boats must be walked both ways with the unit's buttons.
- `NesTest gwarttest`: the bzip2 decoder (a stream made by Python's `bz2` and the test's own encoder; truncated, damaged and
  oversized data refused), .rle pictures and .mgw archives made by the test (and hostile ones), maps, compositing (lit,
  half-lit, digits, buttons, `none` lines drawing nothing, a narrow picture's own HD picture and its place in the hosts'
  HD buffer with its edges repeated and the rest cleared, no allocation per frame), and the fallback to the grid; `none`
  outputs another item draws are refused. Each built-in map is checked against the core's segment table for its dump's chip (every output mapped, or listed by the test as not wired), its CRC against
  the dump's, and its picture names against a package made of exactly those names. `--mgw <dir> --roms <dir>` checks the
  built-in maps against the user's files: per game, the segments a scripted run lights (the lamp test, then play) must all
  be mapped; with `--shots <dir>` it also saves pictures of the scripted run and of the clock at 10:58.
- `NesTest frontendtest`: a headless desktop host starts a wide synthetic unit, then a narrow one: the narrow one's raw HD
  screenshot is its own size and equals the core's HD picture, and nothing of the wide one's is left in the HD buffer. The
  Android host places the picture with the same `FrontFrame.PlaceNarrowHd`; its screenshot crop (`GrabHdFrame`) is not run
  by a test (unverified).

## Viewers

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `Gw.Inspect.cs`: the LCD segment grid (the segment under the pointer named) and the artwork as layers, the segment colours and the buzzer; there are no tiles or sprites. They read the console without side effects, a debug mute changes only what is mixed, and none of it is in the save state; `NesTest inspecttest` checks it, and that the main layer, the sprites and the palettes hold what the core drew.

## Known gaps

- Four games have a map (see "Mapped games"); the others show the segment grid.
- Mickey Mouse ~ Egg never scores a catch on the core (see "Mapped games").
- Donkey Kong's Mario does not walk in play: the program reads the cross (S2 with S4 and S8, the table's lines) and drops
  it; only after a jump does one cross line move him, along the path the clock's demo walks. Whether that is the unit's
  rule or a core fault the data book's tables do not settle (open; what was ruled out is in GWARTWORK.md), so Donkey Kong
  has no map and shows the segment grid.
- The button wiring is inferred by trying (no public document gives it): which of Game A / Game B is which rests on the
  K2 game stepping faster, and which of a movement pair is left is a guess.
- Element places are judged by eye (unverified against a real unit).
- The .mgw's scripts and sounds are not used: the sound is the core's buzzer.
