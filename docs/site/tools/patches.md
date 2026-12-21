# Patches: IPS, UPS and BPS

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

Translations, bug fixes and ROM hacks are distributed as patches. BeamRacer applies IPS, UPS and BPS patches when a game
loads; the ROM file on disk is never changed.

Code: `src/NesCore/RomPatcher.cs` (the three formats), `src/NesCore/Cartridge.cs` (NES loading),
`src/NesCore/Systems/RomImage.cs` (Game Boy, Super NES, Game Boy Advance and the other cartridge cores),
`src/NesCore/Library/PatchedGame.cs`, `src/NesEmu/MainForm.Patch.cs`, `src/NesAndroid/MainActivity.Patch.cs`.

## The formats

The format is detected from the patch's first bytes (otherwise "Unknown patch format (expected IPS, UPS or BPS)").

| Format | Checks | Notes |
|---|---|---|
| IPS | none: it cannot tell whether it was made for your ROM | Records with offsets and data, RLE runs, an optional truncation size after `EOF`. A patch without the `EOF` marker is refused. |
| UPS | input size and CRC32, output CRC32, patch CRC32 | "This patch is not for this ROM (UPS input CRC/size mismatch)" when the ROM is a different dump. |
| BPS | source size and CRC32, target CRC32, patch CRC32 | "This patch is not for this ROM (BPS source CRC/size mismatch)" for a wrong ROM. |

Every format is checked before anything is allocated: a patch that would make a result over 64 MB is refused, and every
offset is bounds-checked. A malformed patch is refused with a message; it never crashes the app.

Because IPS has no checksum, an IPS patch for another revision of the game applies anyway and usually gives a broken game. Prefer
BPS or UPS when the patch author offers them, and check which ROM revision (and, for the NES, whether a header) the patch expects.

## Three ways a patch is found

When a game loads, the first of these that exists is used:

1. **A patch you chose**: File > Patch > Apply patch..., dropping a patch file on the window, the library's Apply patch...,
   or (Android) Menu > Game > Patch (IPS / UPS / BPS) > Apply patch…. If it does not fit the ROM, loading stops with the error.
2. **A patch inside the zip**: a zip holding the ROM and an `.ips`, `.ups` or `.bps` file. The first patch entry in the zip is
   used.
3. **A patch with the same name next to the ROM**: for `Game (USA).nes`, the files `Game (USA).ips`, `Game (USA).ups` or
   `Game (USA).bps` (checked in that order) in the same folder. For a zipped ROM, both the zip's name and the name of the ROM
   inside are tried. This works only for files opened from a real folder path (desktop) *(on Android, where games are opened
   through the system file picker, same-name lookup is unverified)*.

An automatically found patch (2 or 3) that does not fit is skipped: the game runs unpatched and the status bar says "Patch not
applied: <patch>: <reason>". When a patch is used it says "Patched with <patch>", and the desktop status bar shows
"Patch: <file>".

## Patched games are their own games

A patch you choose is remembered as a **patched game**: the combination ROM + patch gets its own name ("Title [patch]" by
default, renamable), its own library and recent-files entry, and its **own battery saves, save states and cheats**. The unpatched
game's files are untouched.

When you apply a patch to a running game with a battery save, BeamRacer offers to copy the current save to the patched game
("Copy the current save to the patched game ...? The patched game keeps its own save file; translations usually work with the
original's save, ROM hacks often do not."). Applying or removing a patch restarts the game; if you played for more than a minute
it asks first ("... restarts the game. Unsaved progress is lost (battery saves are kept).").

Desktop File > Patch menu:

- **Apply patch...** (no game loaded: **Open ROM with patch...**, which asks for the ROM, then the patch),
- **Remove patch (<file>)**,
- **Remembered patches of this ROM:** one entry per patched game, to switch between them ("(patch missing)" when the file is
  gone),
- "Tip: drop a patch file on the window to apply it".

Dropping files on the window: a ROM opens it, a patch applies it to the running game (or asks for the ROM), a ROM and a patch
together open the patched game.

## Super NES copier headers

Many Super NES dumps start with a 512-byte header added by old copier devices. A file whose size is 512 bytes past a multiple of
1 KB has one. BeamRacer handles it like this (`RomImage.Prepare`):

1. The patch is applied to the file **as it is**, because patches made for headered dumps count the header in their offsets.
2. If that fails (a BPS or UPS checksum does not match, for example a patch made for the unheadered ROM), the patch is tried
   again on the ROM **without** the header.
3. After patching, the header is removed, so the core always runs the plain cartridge ROM whichever dump you have.

So both headered and unheadered patches work with a headered dump. For IPS, which has no checksum, step 2 never triggers: an IPS
patch made for the unheadered ROM applied to a headered dump lands 512 bytes off. Remove the header first or use the matching
dump. *(Behaviour for an unheadered dump with a patch made for a headered one: the patch is applied as is, and BPS / UPS then
refuse it; unverified in the app.)*

Netplay uses the same steps to rebuild the host's patched image on the joiner's own copy.

## Worked example: a same-name patch

1. Put `MyGame.nes` (a ROM you may use, for example homebrew) and a patch for it in the same folder and rename the patch to
   `MyGame.bps`.
2. Open `MyGame.nes`. The status bar shows "Patched with MyGame.bps".
3. Rename the patch to something else and open the ROM again: it runs unpatched.
4. Instead, use File > Patch > Apply patch... and choose the patch: the game restarts as a patched game with its own saves and
   appears in the library and recent files under its own name.
5. File > Patch > Remove patch (MyGame.bps) goes back to the plain ROM.

## Patches and other features

- RetroAchievements hashes the patched image, so achievements for a patched game are looked up for that image.
- Netplay: a host's patch (up to 16 MB) is sent to joiners and applied to their own copy; the result must hash to the host's
  image. See [Netplay](netplay.md).
- HD packs (NES) can carry their own patches, applied when the ROM's PRG+CHR SHA-1 matches.
