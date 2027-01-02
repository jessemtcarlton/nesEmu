# The library

[Manual contents](index.md)

The library lists the games in a folder of yours, with search, filters, favourites, recently played games and patched
games. It never changes or moves your files: what it learns is kept in BeamRacer's own data folder.

## Desktop: the Library window

Open it with **File > Library…** (Ctrl+Shift+O). It is a separate window; the main window keeps running.

### Choosing the folder

The button at the bottom right reads "Choose library folder…" until a folder is set, then "Folder: <path>". Its menu:

| Item | What it does |
|---|---|
| Change folder… | pick the folder that holds your games |
| Reload (F5) | read the folder again |
| Open in Explorer | open the folder |
| Show library when BeamRacer starts without a game | open this window at start when no game was given on the command line (on by default) |
| Download box art (libretro-thumbnails on GitHub) | show cover pictures in the preview (off by default; see below) |

### Two kinds of folder

- **A folder with an `index.csv`** (for example a "Definitive" set made by `tools/romset/definitive.py`) is used as it is.
  The index gives titles, version tags, categories (Games, Translations, Homebrew, Asia Unlicensed, Arcade, Prototypes…),
  regions, a "verified good dump" mark and mappers. Loading it takes milliseconds.
- **Any other folder is scanned.** Each file's system (and for NES games the mapper) comes from its first bytes; a zip's
  from the first game inside it. Files that are not games are skipped, and so are folders named in the No-Intro / Redump
  style after systems BeamRacer does not run (for example "Nintendo - Virtual Boy" or "Nintendo - Nintendo 64"), without
  being opened. Folders named after systems it runs ("Sega - Mega Drive - Genesis", "Sega - 32X", "Sega - Mega-CD - Sega CD", "NEC - PC Engine - TurboGrafx-16",
  "NEC - PC Engine SuperGrafx", "NEC - PC Engine CD-ROM2", ...) are scanned.

### The scan cache

What a scan learnt is saved in `library-cache\` inside the data folder, one file per library folder, keyed by each file's
relative path, size and date. The next time, the cached list appears at once and a background scan (two below-normal
threads) opens only new or changed files. Files that are gone drop out. Files that are not games are remembered too, so
they are not opened again. The status line shows the scan's progress.

### Finding a game

- **Search box** ("Search titles  (Ctrl+F)"). Ctrl+F or F3 jump to it; Esc clears it (Esc with an empty box closes the
  window). Typing while the list has the focus goes on editing the search, and Up at the top of the list returns to it.
- **System** ("System: All", "System: NES"), between the search box and the region filter and drawn like the drop-downs
  beside it: click it (or Ctrl+1) to choose the system in the [Systems view](#the-systems-view). It is the only system
  filter. Systems with games in the folder are offered, and a system with only its BIOS / firmware there (0 games). The
  system chosen is remembered: while the folder has none of its games (or a scan has not reached them yet) the list shows
  All systems, and it is filtered again when they are back. Enter on the focused System button opens the tiles (it does not
  play the selected game).
- **Region filter** ("All regions") next to the search box, and the **mapper filter** ("All mappers") while the NES is the
  system shown, or the folder holds NES games only (only NES games have mappers; the mapper chosen is kept and applies again
  when you come back to the NES). The Mapper column shows with the mapper filter.
- **Views** (the row of tabs): ★ Favourites, Recent, All (with the number of games of the system shown), then folder
  tabs where they say more than the system filter. A library kept one folder per system (a No-Intro or Redump tree, such
  as "Nintendo - Game Boy" and "Sega - Mega Drive - Genesis") shows no folder tabs: the system filter already does that.
  With a system chosen, its folders show as tabs when it has more than one (the NES with its cartridge, FDS and QD sets),
  each counted within that system; with all systems shown, folder tabs show only when a folder mixes systems (a flat
  "Games" folder). A folder tab you chose is kept while another system is shown, and comes back with its system.
  Ctrl+2 to Ctrl+9 select the first eight views.
- **Columns**: ★ (favourite), Title, Version / tags, System, Category, Region, ✓ (verified: the file matches a known good
  dump in the DAT, a [!] dump), Mapper, Last played. Point at a header for what its column is; click a header to sort. A
  column never gets narrower than its header (double-clicking a divider sizes the column to its cells, but not below its
  header). The Category column shows with the folder tabs, and the Mapper column with the mapper filter.
- The right-click menu's descriptions show in the status line while the pointer is on an item.
- The status line counts what is shown: "1,234 games, 5,678 files shown" while versions are grouped, "5,678 shown" without.

The right-hand pane shows a picture (box art when enabled, otherwise "No screenshot") and details: title, system,
category, region, mapper, CRC32 without header, size, when it was last played and the file name. For a patched game it
shows the ROM and patch files and the name its saves use.

### Keys in the Library window

| Key | Action |
|---|---|
| Enter or double-click | Play (a game's row plays its preferred version, a version's row that version) |
| Right | open the selected game's versions (pressed again: down into them) |
| Left | close the selected game's versions |
| Ctrl+D | add to / remove from favourites |
| F2 | rename a patched game |
| F5 | reload the folder |
| Ctrl+F, F3 | search box |
| Esc | clear the search, or close the window; in the Systems view, back to the list |
| Ctrl+1 | the Systems view (choose the system shown) |
| Ctrl+2 ... Ctrl+9 | select a view |

### Right-click menu

For a game: **Play** (Enter), **Add to favourites** / **Remove from favourites** (Ctrl+D), **Show the versions (N)** /
**Hide the versions** (a game of several files), **Set as this game's default** (on a version's row) / **Clear this game's
default** (once one is set), **Remove from recently played** (when it was played), **Apply patch…** ("Play this ROM with an IPS / UPS / BPS patch; the combination is
remembered as its own library entry with its own saves"), **Open containing folder**, **Copy path**.

For a patched game: **Play**, favourites, **Rename…** (F2), **Remove from library** (forgets the ROM + patch
combination; the ROM, the patch and the saves stay on disk), **Show patch file in Explorer**, **Open containing folder
(ROM)**, **Copy paths**.

### Games and their versions

The list shows one row per game: the versions of a game (its regions, revisions, good and bad dumps, prototypes, hacks and
translations, from a No-Intro set and a GoodTools set side by side) are one row, which plays the preferred version.
**View ▾** (after the mapper filter) holds **Group versions of a game** (on by default; off lists every file on its own
row, as before), **Preferred regions** and **Close every game's versions**.

- **What is one game.** Files of one system whose titles match once the tags are set aside: the region, languages,
  revision or version, date, the disc, (Proto), (Beta), (Demo), (Alt) and the GoodTools marks [!] [a] [b] [f] [h] [o] [p]
  [t] [T+…]. Letter case, punctuation and a moved article do not count ("Legend of Zelda, The" and "The Legend of Zelda",
  "Zelda II - The Adventure of Link" and "Zelda II: The Adventure of Link"), numbers do ("Mega Man" and "Mega Man 2" are
  two games, and so are "Final Fantasy" and "Final Fantasy II"). An index.csv's game column names the game where it has one.
  The discs of a set are one version ("Disc 1", "Disc 2" and a playlist of them): the version plays its playlist, or
  else its first disc. A title that a release in another region changed ("Abadox" and "Abadox - The Deadly Inner War") stays
  two games unless an index.csv says they are one. Patched games (a ROM with a patch) stay rows of their own.
- **The preferred version.** A release before a prototype, a prototype before a bad, overdumped or pirate dump, and all of
  those before a hack, translation or trainer; then the first of your **preferred regions** it came out in (a country counts
  for its region, one step after the region's own releases: a German release for Europe); then a verified good dump ([!],
  or a No-Intro name); then the latest revision (Rev B over Rev A, PRG1 over PRG0, v1.1 over v1.0, a later date); then no
  alternate or fixed mark. **Preferred regions** is **Auto** (your system's locale: in the USA "USA, World, Europe, Japan",
  in Germany "Germany, Europe, World, USA, Japan", in Japan "Japan, World, USA, Europe"), one of four orders with a home
  region first, or **Custom…** (type the regions in order, such as "Germany, Europe, World, USA"; GoodTools codes U, E, J,
  W work too). It is also in Settings > Library and folders.
- **The game's row** shows ▸ before the title and "N versions" after it when it has more than one file, the preferred
  version's tags, and in the Region column the regions of its versions as short tags in your order ("US EU JP"; hacks and
  translations left out). The star shows when any version is a favourite (Ctrl+D on the game's row then takes every version
  out of the favourites); Last played is its latest version's.
- **Opening a game**: click the ▸, or press Right (Right again goes down into the versions; Left closes the game). Each
  version's row shows its file name and what it is ("Europe, Rev 1, verified", "USA, hack", "Japan, bad dump"); bad dumps,
  hacks and translations are greyed and listed last. Enter or a double-click plays that version.
- **A game's default**: right-click a version > **Set as this game's default**; the game's row plays it from then on (it is
  first in the list, marked "(default)"), until **Clear this game's default**. Defaults are kept in the library settings,
  by the file's path.
- **Filters and search** work on files: a game shows with the versions that pass them. A search finds a game by any of its
  versions' names and tags ("T+Eng" shows the games that have an English translation, with that version), the Favourites
  view shows a game with its favourite versions, and the Region filter keeps that region's versions. Sorting is by game:
  by last played, a game comes where its most recently played version does. Favourites, play history, box art, saves and
  states stay per file.

Grouping a whole library is quick: the No-Intro and GoodTools NES folder's 25,621 games (files and the games in its
archives) make 8,947 game rows in about 60 ms the first time and 10 ms after that, against 1.7 seconds for a scan of the
folder from the disk cache and about three minutes for its first (`NesTest libtest` prints it).

### Box art

Off by default. Turning on **Download box art (libretro-thumbnails on GitHub)** asks first: "Only the name of the selected
game is sent (to find its picture); pictures are cached in BeamRacer's settings folder." Pictures come from the
libretro-thumbnails collection on GitHub and are kept in `boxart\` in the data folder.

### The Systems view

The System button (Ctrl+1) shows a tile per system that has games in the folder
(plugin platforms included) or only its BIOS / firmware ("0 games", so its [BIOS / firmware section](#bios--firmware-section)
can be reached), each with BeamRacer's own picture of the machine (no maker's logos), its name, its number of
games and, when the library holds its firmware, "BIOS ✓" or "BIOS: 2 of 3". **All systems** comes first, the size of the
others. The system shown now has the lit (cyan-tinted) tile, with a "✓ shown" line. Choosing a tile filters the list to that
system and the button takes its name; **All systems** removes the filter. Keys: arrows or Tab move between tiles (the focused tile has a cyan border), Enter or Space
chooses, Esc goes back to the list. **Close game** (File menu, Ctrl+W) opens the library on this view when the folder holds
games of more than one system.

![The desktop library's Systems view: the search box, the System button ("System: All") and the region filter in the top bar, the views below, and the tiles with All systems first ("✓ shown"), NES and Game Boy](../img/manual/library-systems-desktop.png)

### BIOS / firmware section

While the list is filtered to a system whose firmware was found in the folder, a **BIOS / firmware in the library** section
above the list names each part (role) with the variants found, where each file is, ✓ when verified, and for a set whether it
is complete and what is missing. It is hidden for systems with nothing found. See
[BIOS files in the library](firmware.md#bios-files-in-the-library).

## Android: the Library screen

Open it with ☰ > **Game** > **Library…**. **Help**, at the end of the **Library** heading, opens this section.

- **+ Add folder…** adds a folder (through the Android folder picker, which grants access). You can add several.
  Long-press a folder's row to remove it ("Stop scanning this folder? Your files are not touched.").
- **Open game…** opens a single file; **Close** goes back to the game.
- **Search the shelf** filters by title. The system chips under it filter by system: **All systems N** and one chip per
  system that has games, each with its number of games (the chosen one stays chosen the next time). These chips are the
  library's only system filter; there is no Systems button in the bar. Folder chips (**All folders N** and one per folder)
  show under them only where they say more than the system chips, by the same rule as the desktop's folder tabs: a
  system's own folders when it has more than one, or every folder when one mixes systems. The filter applies to Favourites and Recently played too: a recent game counts under the system
  it ran as, even when it was opened from outside the folders.
- **Order** (next to the search box) steps through **Order: A–Z** (by title, "The Legend of Zelda" under L), **Order:
  recent** (the games played last first) and **Order: most played** (the games played most often first); the rest follow in
  title order. The library counts each time a game is started from the library or opened as a file; the game the app
  resumes at start is not counted again, and a patched game counts under its own patch, apart from its base ROM. A game
  played before the counts were kept sorts by its last play in the recent list. The choice is kept.
- **The A–Z picker** down the shelf's right edge (in the A–Z order, with 20 games or more): tap or drag a letter to jump to
  the first game under it (# for titles starting with a digit or a sign); a large letter shows where the finger is, and
  letters with no game are faded. With several folders, a letter jumps to its first game in the list, so a letter that more
  than one folder has is reached in the first folder only: narrow the shelf with the search box to reach the others. With a
  D-pad or remote, press Right on the shelf to reach it, Up / Down to move the letter (the shelf follows at once) and Left to
  go back; a keyboard's letter keys jump too.

![The Android library filtered to NES: the bar (Open ROM, Add folder, Box art, Close), the search box and order, the system chips with their counts, Recently played and the folder's 1 of 3 games](../img/manual/android-library-filter.png)

![Dragging on the A–Z picker: the large letter I by the finger; the shelf jumped to the next title with a game, under L](../img/manual/android-library-letters.png)

- **Close game** in the menu opens the library on its Systems view ("pick a system") when the folders hold games of more
  than one system: a tile per system with games in the folders (or only its BIOS / firmware, with 0 games, and a chip
  for it too), with its picture, name, number of games and "BIOS ✓" /
  "BIOS: 2 of 3" when its firmware was found. Choosing a tile chooses the same system as its chip and shows the shelf; Back
  returns to it. On a TV every tile takes the focus ring and the remote moves between them.
- While the shelf is filtered to a system whose firmware was found, a **BIOS / firmware in the library** section above the
  shelf lists it (hidden otherwise; see [BIOS files in the library](firmware.md#bios-files-in-the-library)). Firmware files
  never show as games.
- Sections show **Recently played** and **Patched games** as well as the folders' games.
- **Games and their versions**: a folder's shelf shows one card per game, as the desktop's list does (the same rules: see
  [Games and their versions](#games-and-their-versions)). A game of several files has a chip with its number of versions at
  the card's end ("4 ▸"): tap it to list the versions under the card (each with what it is and its file name: "Europe, Rev
  1, verified · Game (Europe) (Rev 1).zip"), tap it again ("4 ▾") to close them. A game's details (long press) have **Show the
  versions (N)** / **Hide the versions**; a version's details have **Set as this game's default** (the game's card plays it
  from then on) or **Clear this game's default**. The folder's heading counts games and files ("1,234 games, 5,678 files of
  25,621"). ☰ > **Settings…** > **Library and folders** has **Group versions of a game** (on by default) and **Preferred
  regions**. Favourites and Recently played stay one card per file.
- Long-press a game (or press Y or Menu on it with a controller or remote) for its details: title, system, category,
  region, a verified dump, the file and folder, and how often and when it was played, with **Play**, **Play in Cardboard
  (3-D viewer)** (opens the game straight in the [Cardboard view](vr.md#cardboard-android)), **★ Add to favourites** /
  **Remove from favourites**, **Apply patch… (IPS / UPS / BPS)** and, in Recently played, **Remove from recently
  played**. A game played more than once shows "N× played" on its row. Long-press a patched game for **Open**, **Play in Cardboard
  (3-D viewer)**, **Rename…**, **Add to favourites** / **Remove from favourites** and **Remove from library**.

![A game's details: system, category, file, folder and plays, with Play, Play in Cardboard (3-D viewer), Add to favourites and Apply patch](../img/manual/android-library-details.png)

- **Box art** turns cover pictures on or off (the same switch is in ☰ > **Settings…** > **Library and folders** >
  "Box art in the library (downloads covers)"). Off by default; only game names are sent.
- An empty library shows: "Empty garage. Add a folder of your own game backups ("Add folder…") and they line up here,
  or open a single file with "Open game…"."

The scan cache works as on the desktop (kept in the app's own storage, never in your folder).

## Patched games in the library

A ROM opened with an explicitly chosen patch becomes a library entry of its own (see [Opening games](opening-games.md#patches)).
If its ROM or patch file is missing, the entry says so ("ROM not found: ...", "Patch not found: ...") and offers to
remove it; its saves are kept.

Next: [Desktop menus](menus-desktop.md)
