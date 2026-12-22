# Library and the scan cache

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

The library lists the games in a folder you choose, with search, filters, favourites and play history. A folder with an
`index.csv` is read as is; any other folder is **scanned**, and what the scan learnt is kept in a **scan cache** so the next
open is instant.

Code: `src/NesCore/Library/RomIndex.cs` (index and scan), `src/NesCore/Library/ScanCache.cs`,
`src/NesCore/Library/PatchedGame.cs`, `src/NesCore/Library/BoxArt.cs`, `src/NesEmu/LibraryForm.cs`,
`src/NesAndroid/LibraryActivity.cs`.

## Opening it

- Desktop: File > Library... (Ctrl+Shift+O). Window title "Library". The folder button at the bottom right ("Choose library
  folder…" or "Folder: <path>") has Change folder…, Reload (F5), Open in Explorer, "Show library when BeamRacer starts without a
  game" and "Download box art (libretro-thumbnails on GitHub)".
- Android: Menu > Game > Library…, with **Open file…**, **+ Add folder…**, **Box art** and **Close**. Android keeps several
  folders.

## Two kinds of folder

| Folder | What happens |
|---|---|
| Has `index.csv` | Loaded directly (about 10 ms for 3000+ games). Columns: category, game, file, source, region, verified, note, mapper, crc32, crc32_no_header, size (written by `tools/romset/definitive.py`). Titles, categories, regions and mappers come from it. |
| No `index.csv` | Scanned: every file is probed from its first bytes to find its system (and mapper, for the NES); a zip by the first game inside it. |

Scanned folders follow these rules (`RomIndex.Scan`):

- Recognised extensions: `.nes .unf .unif .fds .zip .nsf .nsfe .gb .gbc .sfc .smc .swc .fig .gba .agb .sms .mk3 .gg .sg .sc .md
  .gen .smd .bin .32x .cue .iso` (a Sega CD disc is listed by its `.cue`, not by its track files), plus the extensions of installed platform plugins *(plugin extensions: unverified for the scan)*.
- A zip with nothing BeamRacer runs inside (another system's game, a zip of zips, a damaged zip) is not listed.
- Folders named after systems BeamRacer does not run, in the No-Intro / Redump style (for example "Nintendo - Virtual Boy"), are
  skipped without being opened.
- The category is the top-level subfolder name ("Games" for files at the top).

## The scan cache

What a scan learns about each file (relative path, size, modification time and the probe result) is stored in the app's own
data, never in the ROM folder:

- Desktop: `library-cache\` in the settings folder (`%AppData%\BeamRacer\library-cache` on a normal install), one file per
  library folder, named by a hash of the folder path.
- Android: in the app's files *(exact location unverified)*.

How it is used:

1. Opening a scanned folder shows the cached list at once, with "checking for changes…" in the status line.
2. A background rescan runs at below-normal priority (two probe threads on the desktop). It opens only files that are new or
   whose size or time changed; files that are gone drop out; non-game files are remembered too, so they are not opened again.
3. The status line shows progress, e.g. "scanning… 1200 of 3400 files, N games". On a first scan, games appear in batches as
   they are found.
4. The final list replaces the cached one, and the cache is saved (also when you close the window part way: what was probed
   stays valid). The file is written to a temporary file first, so a crash never leaves half a cache.

A damaged cache, or one written for another folder, is ignored and the folder is scanned again. Press **F5** (Reload) after
moving many files.

## Using the list (desktop)

- **Search** box ("Search titles  (Ctrl+F)"; also F3). Escape clears it, a second Escape closes the window.
- **View buttons** along the top: ★ Favourites, Recent, All, and the categories of the folder (Games, _Translations, _Homebrew,
  ...). Ctrl+1 .. Ctrl+9 select them.
- **Filters**: system (All systems, NES, Game Boy, Game Boy Color, Super NES, Game Boy Advance, SG-1000, Master System, Game
  Gear, Mega Drive / Genesis, and plugin platforms), region, mapper (All mappers, then mapper numbers with names such as NROM,
  MMC1, MMC3).
- **Columns**: ★, Title, Version / tags, System, Category, Region, ✓, Mapper, Last played. Click a header to sort.
- **Enter** plays the selected game, **Ctrl+D** toggles favourite, **F2** renames a patched game.
- The details pane shows the file, mapper, "CRC32 ... (without header)", notes, "Last played ..." or "Never played", and a
  screenshot or box art.
- Right-click: Play (Enter) - Add to favourites / Remove from favourites (Ctrl+D) - Remove from recently played - Apply
  patch... - Open containing folder - Copy path. For a patched game: Rename... (F2), Remove from library, Show patch file in
  Explorer, Open containing folder (ROM), Copy paths.

Favourites and history are keyed by the CRC32 without header when known, so they follow a game across renames.

## Patched games in the library

**Apply patch...** (right-click) plays a ROM with an IPS / UPS / BPS patch and remembers the combination as its own library entry
with its own saves. Removing it ("Remove from library") forgets only the combination; the ROM, the patch and the saves stay on
disk. See [Patches](patches.md).

## Box art

Off by default. When switched on, the library asks first ("Only the name of the selected game is sent ..."), then fetches covers
from the libretro-thumbnails collection on GitHub by No-Intro name and caches them in BeamRacer's settings folder.

## Worked example: a folder of homebrew and test ROMs

1. Put a few freely distributable ROMs in a folder, for example some of the public test ROMs from `testroms/` (see
   `testroms/SOURCES.md`) in a subfolder `_Homebrew`, and a Game Boy homebrew `.gb` at the top.
2. File > Library..., then "Choose library folder…" and pick the folder.
3. The status line shows "scanning…" and the games appear. The `_Homebrew` view button holds the subfolder's games; the
   top-level files are under "Games".
4. Close the library and open it again: the list is there at once from the cache, and "checking for changes…" finishes
   without reopening the files.
5. Add another ROM to the folder and press F5: only the new file is probed.
