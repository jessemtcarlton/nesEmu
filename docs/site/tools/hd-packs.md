# HD packs

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

An HD pack replaces a game's 8 x 8 tiles with pictures drawn at 2, 3 or 4 times the size. BeamRacer reads the pack format of
Mesen's public HD pack documentation (`hires.txt` plus PNG pictures). That documentation describes the NES only; BeamRacer
uses the same format for the Super NES, the Game Boy / Color, the Game Boy Advance, the Master System / Game Gear, the Mega
Drive (with the Sega CD and the 32X) and the PC Engine (with the CD-ROM² and the SuperGrafx), with the small, documented
extension below, so a NES pack reads exactly as before.

| System | Packs | Record HD pack | Where the code is |
|---|---|---|---|
| NES | the whole Mesen format: tiles, conditions, backgrounds, additions, fallbacks, music, patches | yes (desktop) | `src/NesCore/HdPacks/HdPack.cs`, `HdRenderer.cs`, `src/NesCore/Ppu.Hd.cs` |
| Super NES | `<tile>` rules (with `<fallback>`), backgrounds 2 / 4 / 8 bpp, sprites, mode 7 | yes | `src/SnesCore/SnesPpu.Hd.cs` |
| Game Boy and Game Boy Color | `<tile>` rules (with `<fallback>`), background, window, objects | yes | `src/GbCore/GbPpu.Hd.cs` |
| Game Boy Advance | `<tile>` rules (with `<fallback>`) in the tile modes 0-2: text and rotation/scaling backgrounds, sprites | yes | `src/GbaCore/GbaPpu.Hd.cs` |
| Master System and Game Gear | `<tile>` rules (with `<fallback>`) in mode 4: background and sprites | yes | `src/SmsCore/SmsVdp.Hd.cs` |
| Mega Drive, Sega CD, 32X | `<tile>` rules (with `<fallback>`): planes A and B, the window, sprites, H32 and H40, shadow and highlight, double-resolution interlace (8 x 16 tiles as two 8 x 8 halves) | yes | `src/MdCore/MdVdp.Hd.cs` |
| PC Engine, CD-ROM², SuperGrafx | `<tile>` rules (with `<fallback>`): background characters, sprites (each 16 x 16 cell as four 8 x 8 tiles), both VDCs of the SuperGrafx, all three dot clocks | yes | `src/PceCore/Vdc.Hd.cs`, `Pce.Hd.cs` |

Both desktop apps and Android take packs on all of them.

## Using a pack

1. Put the pack in `HdPacks\<ROM file name without extension>\` (a folder holding `hires.txt`) or
   `HdPacks\<ROM file name>.zip`, next to `BeamRacer.exe`, in the data folder or next to the ROM. Or start the game and choose
   **View > HD pack > Load HD pack for this game…** and pick the pack's `hires.txt` or `.zip`; BeamRacer remembers it.
2. **View > HD pack > Use HD pack** is on by default. The status line says "HD pack: <name> (<n>x, <n> tiles)", or why the
   pack was not loaded.
3. The greyed-out line in the menu shows "Active: <name> (<n>x, last frame <ms> ms)".

On Android: ☰ > **Display** > **HD pack** > **Use HD pack** and **Load HD pack (zip)…** (the NES has the same two rows under
**NES picture and palette**).

## Recording a pack

**Record HD pack** collects every tile the game shows and writes a pack an artist can edit. It works on every system in the
table above (on Android not yet for the NES).

1. Start the game. Choose the size of the pictures with **View > HD pack > Recording scale** (1x to 4x, 2x by default).
2. Choose **View > HD pack > Record HD pack**. Play through the parts of the game you want in the pack. The menu item reads
   "Stop recording HD pack (<n> tiles)" with the number of different tiles seen so far.
3. Choose **Stop recording HD pack**. BeamRacer writes the pack into `HdPacks\<ROM name>` in the data folder (Android: the
   app's HdPacks folder), or into `HdPacks\<ROM name> (recorded 2)` and on when a pack is already there, and says
   "HD pack recorded: <n> tiles in <folder>".
4. Edit the PNG pages (`tiles-0.png`, `tiles-1.png`...). Each holds 16 x 16 tiles, each tile drawn as the console showed it,
   at 8 x scale pixels square. A tile pixel the recording never saw (always behind another layer, or transparent) is
   transparent in the page.
5. Rename a recorded folder to `<ROM name>` (or pick its `hires.txt` with Load HD pack) and play: each tile you redrew is
   drawn from your picture.

A recorded pack draws the game exactly as the console does until you change a picture (`NesTest hdtiletest` checks this).
Loading another game ends a recording without saving it.

A NES recording is a plain Mesen pack (no `<system>` line): CHR ROM tiles by their tile index in hex, CHR RAM tiles by their
16 bytes, and the 4 palette bytes, as Mesen's documentation describes. Each pixel is recorded for the tile that shows there:
the first sprite with an opaque pixel unless it is behind an opaque background pixel, else the background tile. Note that
on the NES a replacement covers the tile's whole 8 x 8, its transparent pixels too (the NES compositor's rule), so leave
the recorded transparent pixels transparent.

## How the replacement is drawn

Every console pixel becomes a scale x scale block. Where the console drew a tile with a replacement, the matching block of
the replacement picture is drawn there, flipped as the tile is flipped, alpha blended over the console's own pixel, with the
rule's brightness and (Super NES) the line's master brightness applied, and (Mega Drive) shadowed or highlighted as the console
drew the tile there. Everywhere else the console's own pixel is drawn. Only
the pixels where the tile won the picture are replaced: where another layer covers it, or where the tile is transparent, the
console's pixel stays.

The pack is used for pictures up to 240 lines (480 for the Mega Drive's double-resolution interlace) and up to 512 pixels
wide on the PC Engine (320 on the Mega Drive, 256 on the rest): Super NES hi-res and interlaced frames show the console's own
picture, and so do frames of the Game Boy Advance's bitmap modes, the Master System's TMS9918A modes and a frame whose lines
change width (the Mega Drive switching between H32 and H40, the PC Engine changing dot clock in the middle of a frame). A
picture wider than 256 keeps its width at the pack's scale (a Mega Drive H40 pack at 2x is 640 x 448; in double-resolution
interlace 640 x 896).

## The format on the other systems

A pack for these systems is a Mesen-format `hires.txt` with three differences:

- **`<system>`** names the console: `snes`, `gb` (Game Boy and Game Boy Color), `gba`, `sms` (Master System, and SG-1000 in
  mode 4), `gg` (Game Gear), `md` (Mega Drive, Sega CD and 32X games) or `pce` (PC Engine, CD-ROM² and SuperGrafx games). Record HD pack writes it. A pack without `<system>` is a NES pack, and a pack for another
  system is refused ("the pack is for nes, not snes").
- **Tile data** (the second field of `<tile>`, and both fields of `<fallback>`) is the tile's bytes in hex as the console
  holds them in video memory, as a NES CHR RAM tile is written. A 16-byte tile is 32 hex digits, exactly as on the NES; a
  longer tile has 2 digits per byte (up to 64 bytes). BeamRacer looks a longer tile up by a 128-bit hash of its bytes.
- **Palette** (the third field of `<tile>`) is 8 hex digits, as on the NES, but holds a 32-bit FNV-1a hash of the colours
  the tile can use (below) instead of the colours themselves. Copy it from a recorded pack. With `Y` in the default field, a
  rule fits the tile whatever its palette.

`<ver>`, `<scale>` (1 to 4), `<img>`, `<tile>` with brightness and default, and `<fallback>` work as on the NES.
`<condition>`, `<background>`, `<addition>`, `<options>`, `<overscan>`, `<bgm>` / `<sfx>`, `<patch>` and `<supportedRom>`
are read but have no effect on these systems yet; a rule with conditions is never used.

| System | Tile bytes | Colours hashed for the palette |
|---|---|---|
| Super NES, 2 / 4 / 8 bpp tiles (backgrounds and sprites) | 16 / 32 / 64 bytes from the tile's first VRAM word, low byte first | the tile's colours in CGRAM (2 bytes each: 4, 16 or 256 colours); direct colour: the byte D8 and the tile's palette bits |
| Super NES, mode 7 | the tile's 64 pixel bytes | CGRAM colours 0-255 (EXTBG: 0-127); direct colour: the byte D7 |
| Game Boy Color (colour games) | 16 bytes | the 8 bytes of the tile's palette in background or object palette RAM |
| Game Boy, and Game Boy games on the Color | 16 bytes | the layer (0 background / window, 1 OBP0, 2 OBP1) and the palette register's value; on the Color also the 8 bytes of the palette it indexes |
| Game Boy Advance, 16 / 256 colours | 32 / 64 bytes from the tile's first byte in VRAM | the 16 colours of the tile's palette bank, or the 256 colours of the background or sprite palette (2 bytes each) |
| Master System, Game Gear | the tile's 32 pattern bytes | the 16 CRAM entries of its palette (background palette 0 or 1, sprites 1): 1 byte each on the Master System, 2 on the Game Gear |
| Mega Drive | the tile's 32 pattern bytes from VRAM (4 bytes a row, the left pixel in the high nibble); in double-resolution interlace each half of the 8 x 16 tile, its top 8 rows and its bottom 8 rows, is a tile of its own | the 16 CRAM words of its palette line (2 bytes each, low byte first) |
| PC Engine, background character | its 32 bytes from VRAM, low byte of each word first: 8 rows of planes 0 and 1, then 8 rows of planes 2 and 3 | the 16 VCE colours of its palette (background palettes, colours 0-255; 2 bytes each, low byte first) |
| PC Engine, sprite | each 8 x 8 quarter of a 16 x 16 cell, in the background character's layout (a byte for each plane and row of the quarter) | the 16 VCE colours of its palette (sprite palettes, colours 256-511) |

The Game Boy's shade setting (classic green or grey) is not part of the palette, so a pack fits either.

A Super NES pixel changed by colour math (or forced to black by a window), and a Game Boy Advance pixel changed by blending,
brightness or green swap, record no tile and show the console's own colour. A rotated or scaled pixel (mode 7, Game Boy Advance
rotation/scaling, the latter unverified: no test covers it) is drawn from the tile pixel it samples. The Game Gear's pack covers the 160 x 144 it shows.
On the Game Boy, pixels drawn with layer switches on, pixels of a Game Boy game's switched-off background, and objects beyond
the 10 per line (with the sprite limit removed) record no tile.

On the Mega Drive a pixel drawn at shadow or highlight intensity keeps its tile: draw the replacement at normal intensity and
BeamRacer shadows or highlights it where the console does (the planes shadowed, a shadow / highlight operator sprite over the
tile below it), through the VDP's own levels (of 14 steps a channel: normal 2n, shadow n, highlight 7 + n; colours of a
replacement between these levels are mapped along the line between them). Record HD pack records such a pixel at the normal
colour it was drawn from, so a tile seen only in shadow is recorded too. The masked left column and, in a 32X game, every pixel
where the 32X's picture is drawn over the Mega Drive's record no tile (the 32X's own frame buffer is a bitmap, which packs do
not cover). In double-resolution interlace a tile is 8 x 16: its top and bottom halves are separate 8 x 8 tiles in the pack,
and each field (one every frame) keeps the other field's rows replaced. A Mega Drive tile's priority bit is not part of its
key, so one replacement fits both. On the
PC Engine characters and sprites drawn in the two-plane dot width modes (MWR's CG modes) record no tile; on the SuperGrafx
each pixel records the tile of the VDC the HuC6202 shows there. On both, lines drawn with layer switches on record no tile.

## How it is tested

`NesTest hdtiletest` runs public test programs and small pictures it builds itself (flipped tiles, sprites, palettes) on every
system above. For each it checks that the picture is the same with the capture on; records a pack and checks that it loads,
draws exactly the console's picture at 2x, and that every recorded pixel agrees with its tile's bytes as the system's
documentation lays tiles out; then replaces one tile with a picture whose every pixel is different and checks that the
picture shows it, flipped as the tile is, at exactly the pixels where the tile is drawn, and that no other pixel changed. It
also checks, on scenes it builds through the consoles' ports: on the Mega Drive the shadow and highlight intensities each pixel
records (a shadowed plane, a high-priority tile, the shadow and highlight operator sprites) and that the compositor's levels
are the VDP's, sprite priority over a high-priority tile, and double-resolution interlace (both fields' rows, each 8 x 16 tile's
halves); on the PC Engine a sprite in front of and behind the background; on the SuperGrafx both VDCs and the HuC6202's
priority (VDC 1's sprite over VDC 2's character, and behind it); palette keying (a picture for one palette, another for a second,
the console's pixel in a third; then a default rule for any palette); a tile replaced at 2x and 4x on the Mega Drive and PC
Engine; and that a pack for another system (`pce` on the Mega Drive, `md` on the PC Engine) is refused. `NesTest hdpacktest`
records a pack on those scenes, the 240p suite, Sonic and Bonk, loads it from a zip and runs each again with it composing
every frame: the save state and the console's picture are the same byte for byte as without a pack. To look at a game,
`NesTest hdtiletest shot <rom> <md|pce|sgx> <frames> <folder>` records a pack from the game's own play (its demo), turns the
colours of every recorded tile round and writes the picture at 1x and with that pack at 2x into the folder. The real games it runs when the ROM sets are there: Sonic The Hedgehog (Mega Drive), Bonk's Adventure (PC Engine)
and Daimakaimura (SuperGrafx). The hosts' drawing of a wide (320, 342 or 512 pixel) HD picture is not covered by a test
(unverified on screen).

## Cost

With no pack loaded and no recording, the cores only test one empty field per drawn line or pixel, and draw exactly the same
picture (`NesTest hdtiletest` compares the pictures with the capture on and off).

## What is left

- The Sega CD's graphics chip output as such (it reaches the picture through the VDP's tiles, so its tiles are recorded as they
  are drawn), the 32X's frame buffer, the PC Engine's two-plane modes.
- Record HD pack on the NES in the Android app.
- Conditions, backgrounds and additions on the systems other than the NES.
- Super NES hi-res (512-pixel) and interlaced frames.
