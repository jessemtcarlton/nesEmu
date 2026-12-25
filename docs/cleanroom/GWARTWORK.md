# Game & Watch artwork from .mgw packages: provenance

`src/NesCore/GameAndWatch` (the bzip2 decoder, the .mgw reader, the .rle picture decoder, the artwork map format and the compositor),
the maps in `src/NesCore/Resources/GwArt` (none yet, see the end) and the Game & Watch core's use of them were written without reading any emulator's or
simulator's source code. In particular nothing of gw-libretro, of the project that made the .mgw packages, of MAME (its
`hh_sm510` / `sm510` drivers, its layout or artwork files) or of any Game & Watch port was looked at. The package format was
inferred from the user's own files by inspecting them and checking each guess against the decoded pictures; the maps were
worked out black-box by running the games' program ROMs on BeamRacer's core.

The pictures in the packages are Nintendo's artwork as photographed or drawn by the package's maker. None of them, and no
other file from a package, is copied into the repository, the documentation, the tests or the app: the app reads the user's
.mgw at run time and keeps the decoded pictures in memory only. The tests make their own synthetic pictures and packages. While
working out the format and the maps, decoded pictures were written only to a scratch folder outside the repository (deleted
afterwards); nothing beyond the header fields documented below was printed.

## The files looked at

The user's folder `X:\Emulators\ROMs\Nintendo - Game & Watch` (read only): 59 .mgw packages of Game & Watch and other LCD
games, and 12 program ROM dumps (No-Intro style zips).

## The .mgw package

| Layer | What it is | How it was shown |
|---|---|---|
| Compression | A bzip2 stream: the files start with `BZh` and a block size digit. | Python's `bz2` module decompresses all 59; BeamRacer's own decoder (`Bzip2.cs`, written from the published bzip2 stream format, block and stream CRCs checked) gives the same bytes. |
| Archive | 512-byte headers as in tar: the name in bytes 0-99 (NUL-terminated ASCII), the size in octal ASCII in bytes 124-135; each file's data follows its header, padded to a multiple of 512. The mode, uid, gid and mtime fields hold zeros, the checksum field `0000000` (not a valid checksum), the type byte a space. An all-zero header ends the archive. | Walking the headers by their size fields lands exactly on the next header in all 59 packages. |
| Twin headers | After every file comes a second header with the same name and size 0; its bytes 157-172 (tar's link name) repeat the start of the name. | Seen after every file in every package; such entries hold no data and are skipped (the first non-empty file of a name is kept). |
| Contents | `main.bs`, `unit1.bs` (scripts, scrambled), `*.pcm` (sounds, scrambled), `*.rle` (pictures). 6,534 pictures, 505 sounds, 118 scripts in the 59 packages. | File names. The scripts and sounds are not decoded or used. |

The reader (`MgwArchive.cs`) caps the package at 32 MB, the archive after bzip2 at 64 MB, a file at 16 MB and the count at
4,096 files; it refuses a name with a control character or a path separator, a size field that is not octal, and an entry that
runs past the end. A picture is decoded into width x height words whatever its size in the package, so a picture over 4 Mpx
(`RlePicture.MaxPixels`; the biggest real one has about 0.6 Mpx) and a map whose pictures add up to more than 32 Mpx
(`GwArtwork.MaxDecodedPixels`) are refused before their pixels are allocated, and each picture is dropped once resampled. A
header past 4096 a side is not counted against that total but left to the decoder, whose message names the size. The layers
kept are sized by the background's scale, not by the pictures' bytes, so a package of a few hundred bytes (a 300 x 240
background and 200 items of a 256 x 240 picture) once kept about 400 MB: `Resample` counts the layers' pixels before it
allocates each, and a map whose layers would pass 8 Mpx (`GwArtwork.MaxLayerPixels`) is refused. A scratch map placing every one
of the Mickey Mouse (Wide Screen) package's 90 element and button pictures mid-background keeps 0.87 Mpx (measured with
`gwarttest --map`; the line reports each map's layer pixels), so real maps sit well under the cap. A console picture 256 pixels
wide or narrower (`GwArtwork.NarrowArtwork`) is shown as it is, so no HD layers are made for it.

## The .rle picture

Big-endian throughout:

| Offset | Size | Field |
|---|---|---|
| 0 | 2 | width |
| 2 | 2 | height |
| 4 | 4 | the number of opaque pixels |
| 8 | 4 x height | per row, the offset of its data from the end of this table (the first row's is 0) |
| then | | the rows |

A row is a 16-bit field that is 1 in every row seen (182,125 rows in 59 packages; its meaning is unknown, BeamRacer ignores it),
a 16-bit count of runs, then the runs. A run is a 16-bit word: with bit 15 set, the low 15 bits are a count of pixels that
follow it, each a 16-bit RGB565 colour; with bit 15 clear, the count is of transparent pixels. Every row's runs add up to the
picture's width exactly.

How it was checked:

- The first guess (a run count, then skip / length pairs) failed on the first picture. Looking at the control words of the first
  rows of one 7-pixel-wide digit picture showed the bit-15 split above.
- With that reading, all 6,534 pictures of the 59 packages decode with every row ending exactly at the next row's offset, every
  row exactly as wide as the picture, and the count of literal pixels equal to the header's opaque count.
- RGB565 was confirmed by looking at decoded pictures: a background is a photograph of the whole unit (case, buttons, the LCD
  window with the printed scenery), with natural colours; element pictures are the LCD's dark segments (for example a figure
  in dark green-grey).
- Backgrounds are 300-1,073 pixels wide; the Wide Screen units' are about 654 x 396. Element pictures are small (an egg 11 x
  12, a figure 66 x 91) with transparent surroundings.

## Where the elements go: not in the pictures

The headers have no position, and the element pictures are cropped to their own size, so an element's place on the background
is not in its picture (it may be in the scrambled scripts, which were not decoded). The element pictures have no light pixels
around their edges (no blending with the LCD's colour that could be matched against the background), so they cannot be placed
by matching either. BeamRacer's maps therefore carry each element's position, worked out by eye against the background's
printed scenery (an egg sits on its ramp, a figure's feet on the ground), with the help of the games' timing on the core. The
positions are this project's judgement, not the unit's measured layout (unverified against a real unit).

Digit pictures (`im_number_<position>_<digit>.rle`) are whole glyphs of the same size for one position, so one position serves
all ten glyphs; the map names the seven segments a-g, and the compositor draws the glyph whose 7-segment pattern is lit.

## The maps

A map (`src/NesCore/Resources/GwArt/*.gwart`, format in `GwArtMap.cs`) names the ROM CRC32s it is for, the .mgw file, the
background, and per element its picture, its position and the core's segment numbers that light it.

The segment numbers were found with `NesTest gwarttest --segments <rom> --hold <button>@<from>-<to>...`, which runs the game's
program on BeamRacer's core and prints which segment outputs turn on and off frame by frame: the clock after power on (time
digits, colon, AM / PM), Game A (the score digits, the game's figures), each movement button (which figure poses follow it), and
letting objects fall (their positions in order, the miss figures and the miss counter). Each segment was then matched to the
picture whose name and place fit what it did. `NesTest gwarttest --mgw <dir> --roms <dir>` reports per map how many of the
segments the scripted run lights are mapped, and lists those that are not.

## Why no map ships yet

A map can only be worked out when the core plays the game as the unit does. The two games tried:

| ROM | Package | What the core showed (`gwarttest --segments ... --levels`) |
|---|---|---|
| Mickey Mouse ~ Egg (World), SM-5A | Mickey Mouse (Nintendo, Wide Screen) | After ACL every segment is lit (the lamp test) until a key; Game A then starts a game: eggs advance one output at a time every 9-10 frames and one digit column (H1 / H2 O1-O3 of output 8) holds a 0. No output that could be Mickey (two of the package's six figure pictures must always be lit) is ever on, and while any movement key is held every H2 output changes from sample to sample (levels 1-3 of 8): the core puts the W' shift register on H2, and the program shifts it continually while a key is down. |
| Turtle Bridge (World), SM510 | Turtle Bridge (Nintendo, Wide Screen) | The lamp test after ACL, then on a key the clock (four outputs change every 64 frames, three flicker at about 20 Hz). No button, pressed for 10 or 80 frames, at any time tried, starts a game: the set of lit outputs stays among the same 46. |

Both point at the core (the SM-5A's display registers and the SM510 game's key or timer handling), not at the package or the
maps, and fixing the core is outside this work. Mapping the elements of games the core does not play correctly would only
record guesses, so no map is shipped; the reader, the decoder, the compositor and the hosts' search are in place and tested on
synthetic data, and a map added under `src/NesCore/Resources/GwArt` is picked up with no other change. Other pairs in the
user's folder: Parachute (SM-5A) and Donkey Kong and Lifeboat (SM510, Multi Screen: two backgrounds of 606 x 748 / 974 x 532,
taller than the 240-line wide picture; not tried). Chef, Green House, Octopus, Oil Panic, Rain Shower, Squish and Tropical Fish
have no package there.
