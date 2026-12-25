# Game & Watch artwork from .mgw packages: provenance

`src/NesCore/GameAndWatch` (the bzip2 decoder, the .mgw reader, the .rle picture decoder, the artwork map format and the compositor),
the maps in `src/NesCore/Resources/GwArt` (see the end) and the Game & Watch core's use of them were written without reading any emulator's or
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

The segment numbers were found with `NesTest gwarttest --segments <rom> --hold <button>@<from>-<to>... [--line <hex>@<from>-<to>]
[--levels]`, which runs the game's program on BeamRacer's core and prints which segment outputs turn on and off frame by frame
(with `--levels`, every output's share of every frame; `--line` presses a raw input line in place of a button, to find what a
line the button table leaves out does). What was run for each mapped game:

- the lamp test after ACL (every wired output lit, or nearly: a few digit outputs stay dark in it);
- the clock for 12 hours of game time (AM turning to PM at 12:00, the hours' leading 1 going out at 1:00, the minute digit
  counting 0 to 9, which gives each digit's a-g wiring: the units wire the decoder's lines to the glass differently);
- the alarm display (Alarm), an Alarm press there (the alarm set and cleared), and the alarm ringing at its time;
- Game A and Game B (their labels), each movement key (which figure poses follow it), objects left to fall (their steps in
  order, the miss figures, the miss marks), objects caught (the score counting), and the clock's demo (figures the game did
  not show while playing).

Each output was then matched to the picture whose name fits what it did (`im_enemy_nw1`..`5` for an egg's five steps on one
ramp, `im_miss_*` for the broken egg and the chick, `im_number_*` for the digits). `NesTest gwarttest --mgw <dir> --roms <dir>`
builds each map from the user's package, plays a scripted run and fails when an output it lights is not mapped; without the
user's files, `gwarttest` checks each map against the core's segment table for its dump's chip.

## What the maps show

| ROM | Package | Outputs | Notes |
|---|---|---|---|
| Mickey Mouse ~ Egg (World), SM-5A | Mickey Mouse (Nintendo, Wide Screen) | all 72 mapped | Output 31 is lit only by the lamp test (taken as Minnie's second arm, unverified). The core never scores a catch: with Mickey at any of his four places, every egg reaching a ramp's end breaks, so which ramp of a side a key reaches is not shown; Up and Right are drawn at the upper ramps (a guess). The package's second bell picture has no output. |
| Parachute (World), SM-5A | Parachute (Nintendo, Wide Screen) | all 72 mapped | The rotor runs through three outputs, two lit at a time, for the package's two rotor pictures (drawn: 7 one, 35 or 71 the other; unverified); the MISS label is drawn with the first miss mark (no output lights only after a miss). The boat moves left on beta and right on alpha (the Right button was R3 / K4, which lights the alarm figures and output 57; Right is now alpha, and the boat walks to both ends and back); lane x1 and the palm swing were seen only in the clock's demo. |
| Turtle Bridge (World), SM510 | Turtle Bridge (Nintendo, Wide Screen) | 129 of 132 mapped (24, 57, 58 never lit) | The Left button was S1 K1, which walks the hero right like K2 and K3; S1 K4 walks him left (Left is now S1 K4, checked by `gwtest --roms`'s walk). Each of the hero's six places has two poses, each with its own bag output; the hero alone (on the walks back) shows which output of a pair is the hero, except miss 5's pair. Outputs 1, 34, 36, 41 and 55 light only in the lamp test and are drawn as the package's fifth alarm picture, which nothing else lights (a guess). The right-hand tourist (two bs outputs, H1 and H4) blinks every 4 seconds in play and in the clock; MISS lights with the first fall and in the clock. Turtle 3's dive and fish were seen only in the clock's demo; the alarm's second wing only while the S3 K4 line (no button) is held. The score counted 0 to 6 in scripted play (single digits only); three falls end the game. |

Positions are judged by eye against the background's printed scenery (an egg on its printed ramp, a figure's feet on the
grass, the boat on the water), by laying the decoded pictures over the background in the scratch folder; they are this
project's judgement, not the unit's measured layout (unverified).

## Mickey Mouse ~ Egg's catch: what was ruled out (open)

The core still never scores a catch. Black-box runs of the game's own program on the core (instruction traces, RAM watches,
and forcing one RAM bit or one skip at a time; no other emulator or simulator was read) found:

- The display RAM: file 1 / file 0 words 9, A, B, C, 8, 4 drive columns 0-4 and 8 of H1 / H2, bit n on line n + 1. Mickey's
  arms are 0A.3 (output 64, Up), 1A.3 (28, Left), 0A.1 (46, Right), 1A.0 (1, Down); his bodies 0A.2 (55) and 1A.1 (10).
  The four keys reach these correctly: the key routine (page 3) reads R3 with KTA, accepts one key at a time (1, 2, 4, 8),
  keeps it in word 47h and redraws the arms from it.
- Each ramp is a shift of its egg along its display bits; the egg leaving the last step sets bit 1 of word 3Ah. Nothing
  the program runs in play reads Mickey's arm bits except the display loop, and the code that scores (it writes the score
  digits 05h-07h and the catch flags in word 39h) is never reached: every conditional instruction that runs in play was
  flipped, one at a time, for a whole game, and none led to a score.
- One compare in play reads RAM the core places in a sixth file: 0Ah:39h-1Ch is LDA (word 17h), SBM, TAM with BM = 1, and
  page 14h compares words 20h-22h with BM = 2 and SBM. Addressing every SBM step at the fifth file (the data sheet's 65
  nibbles are five files) stops the eggs; doing it for BM = 1 alone stops them too. Treating 02h and 6Bh as the SM500
  table's EXKSA / EXKFA (exchanges with the K registers; 1990 data book, book page 126) changes nothing.
- Holding alpha or beta (Mickey's other inputs) does not score either; with alpha held from the game's start no egg breaks.

So the cause is in an SM-5A instruction or addressing rule that the published tables do not give (the SM-5A sheet has no
instruction table); the Mickey map's Up / Right at the upper ramps stays a guess until it is found.

## Not mapped yet

Donkey Kong and Lifeboat (SM510, Multi Screen: backgrounds of 606 x 748 and 974 x 532, taller than the 240-line wide
picture) have packages in the user's folder but no map yet. Two things stop them:

- Outputs that light only in the lamp test after ACL. Every lamp-lit output must be mapped for `gwarttest --mgw` to pass,
  and Lifeboat has 14 of them (0, 1, 12, 41, 42, 57, 58, 64, 67, 78, 79, 100, 108, 123) besides two lit all the time in play
  and in the clock (81, 99) and one in the alarm's ringing (127), with no picture left for any of them. Turtle Bridge's five
  are drawn on its one spare picture (a guess); for Lifeboat that would mean drawing pictures where nothing is shown.
- Donkey Kong's background is taller than wide: at 240 lines its console picture is 194 pixels wide, 256 or narrower, so
  no HD picture is made (`GwArtwork.NarrowArtwork`) and its two LCDs would be about 90 pixels wide each.

What Lifeboat's black-box runs showed so far (the clock's demo and scripted play, `gwarttest --segments`; unverified):
the digits of column n (n = 3, 4, 5: hours, minute tens, minute units) are a = H1 bn, b = H2 bn, c = H4 bn, d = H3 an,
e = H4 an, f = H1 an, g = H2 an; the hours' leading 1 is 50, AM 17, PM 16, the colon 34; Game A 82, Game B 31. The boat's
six places, left to right as the demo walks it: 71, 72, 89, 92, 77, 95; the four passengers at each place, in the order
they board: 86 104 85 83, 121 105 88 87, 106 122 73 107, 76 124 109 125, 126 110 93 94, 128 112 80 96; the four falls,
columns 2-5: 22 6 55 39, 23 7 56 40, 26 10 59 43, 11 27 44 60; the man in the water drifting, places 2-6: 90 74 25 9 15;
the shark, six steps: 66 24 8 91 75 97; ashore, left 84 116 49 and right 113 129 48; the two smokes, five steps each:
120 38 54 5 21 and 111 45 61 13 28; the two pairs taking turns on the left and right (114 / 130, 115 / 33); the miss
marks 30, 14, 29; the alarm 62, 47, 63 (set), with 46 and 127 taking turns with 47 and 63 while it rings. In play (not in
the demo) Right and Left (S1 K2, S1 K1) step the boat through three states only, each lighting two places at once (71 and
92, 72 and 77, 89 and 95); whether the unit does this or the core is wrong is not known. Chef, Green House, Octopus, Oil Panic,
Rain Shower, Squish and Tropical Fish have no package there.

## Earlier: why no map shipped at first

The first two games tried showed core bugs, since fixed (GWCORE.md, LB on both chips):

| ROM | Package | What the core showed then (`gwarttest --segments ... --levels`) |
|---|---|---|
| Mickey Mouse ~ Egg (World), SM-5A | Mickey Mouse (Nintendo, Wide Screen) | After ACL every segment is lit (the lamp test) until a key; Game A then starts a game: eggs advance one output at a time every 9-10 frames and one digit column (H1 / H2 O1-O3 of output 8) holds a 0. No output that could be Mickey (two of the package's six figure pictures must always be lit) is ever on, and while any movement key is held every H2 output changes from sample to sample (levels 1-3 of 8): the core puts the W' shift register on H2, and the program shifts it continually while a key is down. |
| Turtle Bridge (World), SM510 | Turtle Bridge (Nintendo, Wide Screen) | The lamp test after ACL, then on a key the clock (four outputs change every 64 frames, three flicker at about 20 Hz). No button, pressed for 10 or 80 frames, at any time tried, starts a game: the set of lit outputs stays among the same 46. |
