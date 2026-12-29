# HD packs

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

An HD pack replaces a game's 8 x 8 tiles with pictures drawn at 2, 3 or 4 times the size. BeamRacer reads the pack format of
Mesen's public HD pack documentation (`hires.txt` plus PNG pictures). That documentation describes the NES only; BeamRacer
uses the same format for the Super NES, the Game Boy / Color, the Game Boy Advance and the Master System / Game Gear, with
the small, documented extension below, so a NES pack reads exactly as before.

| System | Packs | Record HD pack | Where the code is |
|---|---|---|---|
| NES | the whole Mesen format: tiles, conditions, backgrounds, additions, fallbacks, music, patches | yes (desktop) | `src/NesCore/HdPacks/HdPack.cs`, `HdRenderer.cs`, `src/NesCore/Ppu.Hd.cs` |
| Super NES | `<tile>` rules (with `<fallback>`), backgrounds 2 / 4 / 8 bpp, sprites, mode 7 | yes | `src/SnesCore/SnesPpu.Hd.cs` |
| Game Boy and Game Boy Color | `<tile>` rules (with `<fallback>`), background, window, objects | yes | `src/GbCore/GbPpu.Hd.cs` |
| Game Boy Advance | `<tile>` rules (with `<fallback>`) in the tile modes 0-2: text and rotation/scaling backgrounds, sprites | yes | `src/GbaCore/GbaPpu.Hd.cs` |
| Master System and Game Gear | `<tile>` rules (with `<fallback>`) in mode 4: background and sprites | yes | `src/SmsCore/SmsVdp.Hd.cs` |
| Mega Drive, PC Engine | not yet (see [What is left](#what-is-left)) | | |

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
rule's brightness and (Super NES) the line's master brightness applied. Everywhere else the console's own pixel is drawn. Only
the pixels where the tile won the picture are replaced: where another layer covers it, or where the tile is transparent, the
console's pixel stays.

The pack is used only for pictures 256 pixels wide or less and 240 lines or less: Super NES hi-res and interlaced frames show
the console's own picture, and so do frames of the Game Boy Advance's bitmap modes and the Master System's TMS9918A modes.

## The format on the other systems

A pack for these systems is a Mesen-format `hires.txt` with three differences:

- **`<system>`** names the console: `snes`, `gb` (Game Boy and Game Boy Color), `gba`, `sms` (Master System, and SG-1000 in
  mode 4) or `gg` (Game Gear). Record HD pack writes it. A pack without `<system>` is a NES pack, and a pack for another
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

The Game Boy's shade setting (classic green or grey) is not part of the palette, so a pack fits either.

A Super NES pixel changed by colour math (or forced to black by a window), and a Game Boy Advance pixel changed by blending,
brightness or green swap, record no tile and show the console's own colour. A rotated or scaled pixel (mode 7, Game Boy Advance
rotation/scaling, the latter unverified: no test covers it) is drawn from the tile pixel it samples. The Game Gear's pack covers the 160 x 144 it shows.
On the Game Boy, pixels drawn with layer switches on, pixels of a Game Boy game's switched-off background, and objects beyond
the 10 per line (with the sprite limit removed) record no tile.

## How it is tested

`NesTest hdtiletest` runs public test programs and small pictures it builds itself (flipped tiles, sprites, palettes) on every
system above. For each it checks that the picture is the same with the capture on; records a pack and checks that it loads,
draws exactly the console's picture at 2x, and that every recorded pixel agrees with its tile's bytes as the system's
documentation lays tiles out; then replaces one tile with a picture whose every pixel is different and checks that the
picture shows it, flipped as the tile is, at exactly the pixels where the tile is drawn, and that no other pixel changed.

## Cost

With no pack loaded and no recording, the cores only test one empty field per drawn line or pixel, and draw exactly the same
picture (`NesTest hdtiletest` compares the pictures with the capture on and off).

## What is left

- Mega Drive and PC Engine: each core needs its own tile capture (`NesCore.Systems.IHdTileCore`), and the hosts need the HD
  picture at their 320-pixel and other widths (the capture and the compositor take pictures up to 256 x 240 now).
- Record HD pack on the NES in the Android app.
- Conditions, backgrounds and additions on the systems other than the NES.
- Super NES hi-res (512-pixel) and interlaced frames.
