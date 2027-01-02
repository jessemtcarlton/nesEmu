# Opening games

[Manual contents](index.md)

## Ways to open a game

Desktop:

- **File > Open game…** (Ctrl+O). The dialog's first filter, "Games", lists every type below; the others list one
  system each, then "Music" (the rips and playlists of the [music player](music-player.md)) and "All files".
- **File > Library…** (Ctrl+Shift+O): see [The library](library.md).
- **File > Recent games**: the last games you opened, numbered 1 to 9 for the keyboard. A game whose file is gone is
  shown with " (missing)" and greyed out. **Clear list** at the bottom empties the list. A patched game is listed under
  its own name, with the patch in its tooltip.
- **Drag and drop** one or more files onto the window (see [Patches](#patches) for dropping a ROM and a patch together).
- **Command line**: `BeamRacer.exe <game file>`.

Android:

- ☰ > **Game** > **Open game…**, or the **Open game…** button shown while no game is loaded. Files are picked with the
  Android file picker.
- ☰ > **Game** > **Library…**: folders you added, recently played games and patched games. See [The library](library.md).
- The last game is opened again when the app starts.

## File types per system

The system is chosen from the file name, and for a zip from the names of its entries. A file whose name says nothing
(a `.bin`) is recognised by its content.

| System | Extensions | Notes |
|---|---|---|
| NES / Famicom | `.nes`, `.unf`, `.unif` | iNES, NES 2.0 and UNIF images |
| Famicom Disk System | `.fds`, `.qd` | `.fds` with or without the 16-byte header, any number of sides; `.qd` disk images |
| NES music | `.nsf`, `.nsfe` | opens the [NSF player](nsf-player.md) instead of a game |
| Music rips of other systems, playlists | `.gbs`, `.vgm`, `.vgz`, `.spc`, `.sid`, `.hes`, `.kss`, `.sap`, `.gsf`, `.minigsf`, `.m3u` | open the [music player](music-player.md); an `.m3u` opens there when its lines name music files (a list of disc images opens its discs) |
| Game Boy | `.gb` | also Super Game Boy enhanced games (they run as Game Boy games) |
| Game Boy Color | `.gbc` | |
| Super NES / Super Famicom | `.sfc`, `.smc`, `.swc`, `.fig`, `.st`, `.bs` | a 512-byte copier header is removed automatically; `.st` is a Sufami Turbo cartridge, `.bs` a Satellaview one |
| Game Boy Advance | `.gba`, `.agb` | |
| SG-1000 / SC-3000 | `.sg`, `.sc` | |
| Master System / Mark III | `.sms`, `.mk3` | |
| Game Gear | `.gg` | a Game Gear header's region code also tells a Game Gear game from a Master System one |
| Mega Drive / Genesis | `.md`, `.gen`, `.smd`, `.bin` | `.smd` interleaved dumps are read; a `.bin` is a Mega Drive game only if its content says so ("SEGA" at 100h) |
| 32X | `.32x`, `.bin` | a `.bin` is a 32X game when its header names the 32X |
| Sega CD / Mega-CD | `.cue`, `.ccd`, `.iso`, `.chd` | a cue sheet with its track files (`.bin`, one for the disc or one per track) beside it, a CHD (MAME's compressed disc format), or an `.iso` of the data track; see "Discs" below |
| PC Engine / TurboGrafx-16 | `.pce` | a 512-byte copier header is removed and a bit-reversed TurboGrafx-16 dump is turned back automatically |
| SuperGrafx | `.sgx` | a game from a "NEC - PC Engine SuperGrafx" folder runs on a SuperGrafx too |
| PC Engine CD-ROM² / TurboGrafx-CD | `.cue`, `.ccd`, `.iso`, `.chd`, `.zip` | a cue sheet with its track files, a CHD, or a zip holding either (a Redump set's zips open as they are); runs on BeamRacer's own System Card (see "Discs" below) |
| VIC-20 | `.a0`, `.b0`, `.20`, `.40`, `.60`, `.70`, `.crt`, `.prg`, `.tap`, `.d64` | cartridge ROMs named by their address; a 16 KB `.60` / `.20` / `.40` holds two chips (the second at A000h). A `.prg`, `.crt`, `.tap` or `.d64` is a VIC-20 one by its content (VIC-20 load address or cartridge header) or a "VIC-20" in its path |
| Commodore 64 | `.crt`, `.prg`, `.p00`, `.t64`, `.tap`, `.d64`, `.g64`, `.nib` | cartridges, programs, tape archives, tape signal recordings, disks (`.g64` / `.nib` with their copy protection kept for the true drive); a zip of a `.bin` in a folder named "Commodore - 64" or "Commodore - Commodore 64" is a C64 cartridge. 1571 and 1581 disks (`.d71`, `.d81`) open on the virtual drive (no true 1571 / 1581) |
| Atari 400/800/XL/XE | `.atr`, `.atx`, `.xex`, `.cas`, `.car`, `.rom`, `.bin` | disks (`.atx` track images keep their copy protection), binary load files, tapes, cartridges (`.car` with its header; a raw `.rom` / `.bin` of 8 or 16 KB, or 32-128 KB XEGS, when the Atari filter of the Open dialog is used or the file is in a folder named "Atari - 8-bit Family"). A "disk" holding a cartridge dump opens as the cartridge. A zip of KryoFlux flux dumps (the "00.0.raw" ... track files of a "(Kryoflux)" set, in a folder named "Atari - 8-bit Family ...") opens as the single-density disk it holds |
| MSX, MSX2 | `.rom`, `.mx1`, `.mx2`, `.cas`, `.dsk` | cartridges (`.mx1` / `.mx2` name the machine; a `.rom` is an MSX2 one in a folder whose path names "MSX2"), tapes (`.cas`) and disks (`.dsk`, MSX2 unless the folder names the MSX; a zip of several disks is one set). The mapper of a large cartridge is found from the game's own bank writes |
| FM Towns | `.cue`, `.ccd`, `.iso`, `.chd`, `.d88`, `.d77`, `.hdm`, `.xdf` | CD images (a `.cue` with `.bin` tracks, a CloneCD `.ccd` with its `.img`, an `.iso`, a `.chd`) and floppy images; the game's floppies in the same folder with the same title (a user disk) go into the floppy drives, the first one into drive A at the start (some games wait for it, and some start from it). Writes to a floppy go to an overlay file beside the saves, never into the image. A disc opens on the FM Towns by its boot sector ("IPL4"), or for a disc without one by its folder ("Fujitsu - FM Towns", or a folder with "FM Towns" in its name). On Android, open a CD from the library folder that holds its track files (one disc, no swaps). The original ROMs are needed (see [Firmware](firmware.md)) |
| PlayStation | `.cue`, `.ccd`, `.iso`, `.chd`, `.pbp`, `.m3u`, `.psx` | a `.cue` with its `.bin` tracks, a CloneCD `.ccd` with its `.img` (and `.sub`), an `.iso` (2048- or 2352-byte sectors), a `.chd`, a zip or 7z holding one; a PSP eboot (`EBOOT.PBP`) made from a disc, with all of its discs; an `.m3u` listing a game's discs; a PS-X EXE program (`.psx`). Needs your BIOS ([Firmware](firmware.md)). Eboots bought on the PlayStation Store are encrypted and are refused with a message (see "Discs" below) |
| Saturn | `.cue`, `.ccd`, `.iso`, `.chd`, `.m3u` | a `.cue` with its `.bin` tracks, a CloneCD `.ccd` with its `.img`, an `.iso`, a `.chd`, a zip holding one (a Redump set's zips open as they are); an `.m3u` listing a game's discs. A disc is a Saturn one by its first sector ("SEGA SEGASATURN "). The other discs of a "(Disc n)" set in the same folder are in **Media**. Needs your BIOS ([Firmware](firmware.md)). In progress: many games stop before their title, see the [core page](../cores/saturn.md) |
| Nintendo 64 | `.z64`, `.v64`, `.n64` | cartridge dumps in any of the three byte orders (big-endian, byte-swapped, little-endian), found by the header's first word whatever the extension, and a zip holding one. No BIOS is needed. In progress: see the [core page](../cores/n64.md) |
| Game & Watch | `.bin`, `.zip` | program ROM dumps (1,856 bytes: SM-5A; 4,096 bytes: SM510), recognised by their size and page layout or a "Nintendo - Game & Watch" folder. Mapped games show the unit's artwork from your `.mgw` file, see "Game & Watch artwork" below |
| Plugin platforms | each plugin's own | added to the Open dialog's "Games" filter and as a filter of their own |
| Any of the above | `.zip`, `.7z` | see below |

Source: `NesCore.Systems.RomFiles` and the Open dialog filter in `src/NesEmu/MainForm.cs`.

## Discs (Sega CD / Mega-CD, PC Engine CD-ROM², PlayStation)

- Open the **`.cue`** (not its `.bin` track files): the tracks are read from the files the cue sheet names, in the same
  folder (names are matched without regard to case). A **`.chd`** (made by MAME's `chdman createcd`) holds the whole disc in
  one file and plays the same as its cue / bin: the same sectors, CD audio, achievements and netplay identity (a player with
  the CHD can join a player with the cue / bin). CHDs that need a parent CHD, CHDs older than version 5 and the `zstd`
  codec are refused with a message (`chdman copy` makes a plain version 5 CHD). An **`.iso`** of the data track also
  works, without CD audio. A **`.zip`** holding a disc (its `.cue` and track files, or a `.chd`; Redump's set zips) is read
  in place: nothing is extracted, a seek back in a compressed track costs at most about 1 MB of decompressing, and the first
  start of a large zip takes a few seconds while the disc is identified. A **`.7z`** holding a disc (the same files) is
  unpacked as it opens, into temporary files in the system's temporary folder (`BeamRacer\unpacked`; on Android the app's
  cache) that are deleted when the disc is closed: opening takes some seconds per 100 MB, and needs that much free space on
  the drive (the app says so when it is missing). Only the files the cue sheet names are kept.
- A cue sheet with one track file that names a file that is not there (the file was renamed after the sheet, and the sheet
  still names the old one, e.g. `RPG-LKBO.BIN`) opens the `.bin` or `.img` named like the sheet; in a zip or 7z, also the only
  `.bin` / `.img` beside it. A sheet whose INDEX 00 time lies before the track before it (a mistyped time) opens with that
  gap left in the track before. A track file kept ECM-packed (`.ecm`) is refused, saying so: unpack it with an ECM tool first.
- A **PSP eboot** (`EBOOT.PBP`, a PlayStation game packed for the PSP) opens as its discs: a multi-disc eboot gives all of them
  in the Media menu's CD drive. The library lists it by the title inside it. Eboots made from a disc (popstation-style) work;
  eboots sold on the PlayStation Store are encrypted and refused ("... is encrypted (a PlayStation Store download)").
- A disc is read from its files while it plays, never copied into memory. On Android, open discs from the library folder
  (the file picker gives the app the cue sheet but not its track files; an `.iso` or a `.chd` works from the picker). A CHD
  is decoded a few sectors at a time as the drive reads them; a damaged part of a CHD reads like a scratched disc.
- A disc is a Sega CD disc when its first sector starts "SEGADISCSYSTEM", and a PC Engine CD-ROM² / TurboGrafx-CD disc when
  the second sector of its data track has "PC Engine CD-ROM SYSTEM" (a disc in a "NEC - PC Engine CD-ROM2" folder is listed as
  one by the library before it is opened), and a PlayStation disc when the volume descriptor in its sector 16 names the system
  "PLAYSTATION". Any other disc is refused with a message.
- A PlayStation game on several discs: the other discs named like it ("(Disc 1)", "(Disc 2)", "CD1", "CD2") in the same folder,
  or the discs an `.m3u` lists, are in the Media menu's CD drive to swap when the game asks.
- A PC Engine CD-ROM² disc runs on BeamRacer's own System Card, built in: no original System Card is used (there is no
  setting for one yet). It is a System Card 3.0 with the Super CD-ROM² RAM and the Arcade Card's, so CD-ROM² and Super CD-ROM²
  discs start on it (Arcade CD-ROM² discs should too: unverified, none has been tried). Its backup RAM (the game saves) is saved like a battery save. A game that calls a
  System Card routine BeamRacer's card does not have yet shows a message naming it (see the [PC Engine core](../cores/pce.md)
  page for what is done).
- **Multi-disc games:** the other discs of a set named "(Disc 1)", "(Disc 2)", ... in the same folder (desktop: also an
  `.m3u` list of the discs) come with it. Swap discs in the **Media** menu (Insert, Eject, Next disc): the drive opens and
  closes its tray as when you change the disc on the console. The swap is part of the input, so it replays in movies,
  rewind and netplay.
- The console's region comes from the disc header and the file name like a Mega Drive cartridge's (the Mega Drive's region
  setting applies), and picks which original BIOS is used when you have several.

## Game & Watch artwork (.mgw)

A Game & Watch game normally shows a grid of its LCD segments. For games BeamRacer has an artwork map for, it shows the
real unit instead (the case, the printed scenery and the LCD figures) when it finds that game's `.mgw` file: a package of
pictures of the unit made by another Game & Watch simulator project. BeamRacer does not come with any pictures: it reads
them from your file each time the game starts and keeps them in memory only.

Four games have a map so far; each needs the `.mgw` file named here (the other Game & Watch games show the grid):

| Game (program dump) | `.mgw` file |
|---|---|
| Mickey Mouse ~ Egg | `Mickey Mouse (Nintendo, Wide Screen).mgw` |
| Parachute | `Parachute (Nintendo, Wide Screen).mgw` |
| Turtle Bridge | `Turtle Bridge (Nintendo, Wide Screen).mgw` |
| Lifeboat | `Lifeboat (Nintendo, Multi Screen).mgw` (both screens side by side) |

Where each figure sits on the unit's picture was judged by eye against the printed scenery, not measured on a real unit
(unverified), so a figure can sit a few pixels off its place.

Put the `.mgw` file, with its name unchanged, in one of these places (searched in this order; in each, its
`Nintendo - Game & Watch` subfolder is searched right after the folder itself):

- the folder set in **Emulation > Game & Watch > Artwork folder** (Windows app) or **Settings > Game & Watch > Artwork
  folder** (Avalonia app);
- the game's own folder;
- the library folder.

On Android the file is opened through the library: put it beside the game in a library folder, at the top of a library
folder, or in its `Nintendo - Game & Watch` folder. The libretro core looks beside the game, then in the frontend's system
folder.

When a mapped game starts, the status line (a message on Android) says where the artwork came from, or which file was
not found; the game then shows the segment grid. A file that cannot be read (damaged, or not a package) is reported the
same way. Games without a map always show the grid.

Source: `NesCore.GameAndWatch.GwArtwork` and the maps in `src/NesCore/Resources/GwArt`.

## Zip and 7z files

A `.zip` or a `.7z` opens like the file inside it:

- The game is the first entry with one of the system's extensions (an earlier extension of the system's list wins over
  a later one), else the largest entry that is not a patch.
- If the zip also holds an `.ips`, `.ups` or `.bps` file, the first one is applied automatically (see below).
- The library lists a zip under the system of the first game inside it. Zips holding nothing BeamRacer runs (another
  system's game, a zip of zips, a damaged zip) are not listed.
- A 7z is read by BeamRacer's own 7z reader: LZMA and LZMA2 (7-Zip's default), Deflate, Delta and stored files, solid archives
  too. A cartridge game in a 7z is unpacked into memory (at most 256 MB together); a disc is unpacked to temporary files (see
  "Discs"). Refused with a message: encrypted (password-protected) archives, and archives packed with PPMd, BZip2, Deflate64 or
  the executable filters (BCJ, BCJ2); repack those with 7-Zip's default method. A damaged archive (a CRC that does not match)
  is refused, never opened half-read. On the desktop the library lists a 7z like a zip, by its first game (an NES game's
  mapper read from its header unless 4 MB of a solid archive would have to be unpacked first). On Android the library lists a 7z by its set folder's name ("Sony - Playstation", "Nintendo - Game Boy"), since it cannot look inside without copying it; a 7z elsewhere is not listed but still opens.

## Super NES MSU-1 files

Some Super NES games use the MSU-1 add-on: their music and sound come from files beside the game, not from the console's
sound chip. Put the files in the game's folder with the game's name (without its extension):

- **`Game.msu`**: the data file the game reads while it runs.
- **`Game-1.pcm`, `Game-2.pcm`, ...**: the tracks (44.1 kHz, 16-bit stereo, with a loop point in each file's header).

A game with a `.msu` file beside it runs with the add-on, and a game without one runs as it always did. The files are read
where they are, as the game asks for them: a track is open only while it plays, and the files are never copied. A track
that is missing plays as silence. In a zip, put the `.msu` and `.pcm` files in the same folder of the zip as the game. Store
the tracks uncompressed in the zip: a compressed (deflated) file over 8 MB is refused, so its track is missing, and the app says why
when the game opens (a compressed track is unpacked once, into memory, so the cap is the size it may take). The library lists the game once, and the files themselves are not listed as
games. A save state made with the files loads only with the files beside the game; without them it says so and is not loaded. On Android, open the game from the library
folder (as with discs): the picker does not list the folder, so a game opened from it runs without its files.

Netplay: a host whose game uses the files is refused ("... can't be hosted"), since the two players could then hear different
music. A joiner whose own copy has the files plays it without them, which keeps both sides the same.

## Playlists (.m3u) and disk sets

Desktop: an `.m3u` file lists a game's disks, tapes or CDs in play order, one per line (lines starting with `#` are
comments). Open the list; its disks go into the Media menu.

- **A line is a file name in the list's own folder**, or a relative path inside that folder (`Disk 1.d64`, or
  `disks\Disk 2.d64`). **Absolute paths (`C:\Games\Disk 1.d64`) no longer work**: a list written with them stops opening
  with a message that names the line. Move the disks next to the list and write their names.
- Also refused: a `..` part, a network path, a folder, a link or a junction on the way to the file, and a file of another
  kind than the game's (a disk in a tape list). A refused line refuses the whole list; the message names it.
- A CD (`.cue`, `.chd`, `.iso`) in a list is read where it is, so its size does not matter.
- A zip of disks gives at most 16 disks, and their images hold at most 256 MB together. The rest are not read, and the
  message says how many were read ("Only the first 16 of the 40 images in ... were read").
- Disk changes are kept next to the saves, per game, as `<game>.<image CRC>.ovl`. A damaged one is not loaded: it is renamed
  `<game>.<image CRC>.ovl.bad` (then `.2.bad`, `.3.bad`, ...), the game starts from the original disk, and the message says
  where the file was kept. The next save writes a new `.ovl` and leaves the kept file alone, so earlier changes stay on disk.

## Patches

BeamRacer applies IPS, UPS and BPS patches (translations, fixes, hacks). There are three ways a patch is applied:

1. **Automatically, by name.** A patch with the same name as the ROM next to it (`Game.nes` and `Game.ips`, `.ups` or
   `.bps`) is applied when the ROM opens. So is a patch inside the ROM's zip. If such a patch does not fit, the game opens
   unpatched and the status bar says "Patch not applied: ...". An automatic patch is part of the ROM: it does not make a
   separate "patched game". On Android, ROMs are opened through the system picker, which gives the app no path to look
   next to (unverified whether same-name patches are found there; a patch inside a zip is).
2. **Chosen explicitly** (desktop): **File > Patch > Open a game with a patch…** (no game running: choose the ROM, then the
   patch) or **File > Patch > Apply patch…** (restarts the running game with the patch). On Android: ☰ > **Game** >
   **Apply patch…**, and in the library a long-press on a game offers **Apply patch…**.
3. **By drag and drop** (desktop): drop a ROM and a patch together to open the ROM patched; drop a patch alone to apply it
   to the running game (with no game running, BeamRacer asks for the ROM).

An explicitly chosen patch makes a **patched game**: the ROM + patch combination is remembered as its own entry in the
recent list and the library, under its own name, with its own battery save, states and cheats. Applying a patch asks
first, because it restarts the game: "Applying a patch restarts the game. Unsaved progress is lost (battery saves are
kept)." If the game has a battery save, BeamRacer offers to copy it to the patched game ("translations usually work with
the original's save, ROM hacks often do not").

If an explicit patch does not fit, nothing changes and you are told why: "Patches are made for one exact ROM version
(region, revision, with or without the 16-byte header); check the patch's readme." Super NES patches are tried on the file
as it is, and a BPS or UPS patch whose checksum does not match is then tried on the ROM without its copier header.

**File > Patch** also lists "Remembered patches of this ROM:" so you can switch between them, and **Remove patch**
restarts the game without its patch. On Android the same choice is the **Play as** row in ☰ > **Game** (with "None
(unpatched)").

## What you are told when a game cannot run

| Message (desktop) | Meaning |
|---|---|
| "This ROM uses an unsupported mapper." | An NES cartridge board BeamRacer does not emulate. |
| "This Super NES game cannot run in BeamRacer yet." (window title "BeamRacer - enhancement chip not supported") | The cartridge needs an enhancement chip the Super NES core lacks; the message names it. |
| "This Game Boy Advance cartridge cannot run in BeamRacer." | An unsupported GBA cartridge, for example the e-Reader ("The e-Reader needs its card scanner, which is not emulated"). |
| "FDS BIOS required", "Game Boy Advance BIOS required", "32X BIOS required", "Sega CD BIOS required" | The BIOS setting is "original only" and the file was not found. See [Firmware](firmware.md). |
| "Could not load ..." | The file could not be read or is not a game. A recent entry whose file is gone is removed. |

On Android the window is titled "Cannot run this game" with the same text. In every case the game that was running keeps
running. More in [Troubleshooting](troubleshooting.md).

## After a game opens

- Devices are chosen for the game when **Choose devices by the game** (Settings > **Input**) is on (NES: Zapper, Arkanoid paddle, Four Score
  and so on, from the header and a database of known games). The status bar says "Input devices: ...".
- The window resizes for the system's picture (desktop).
- Menus that do not apply hide (desktop) or are left out of the menu panel (Android).
- With a save sync folder set, the newest battery save and states of that game are fetched first.

Next: [The library](library.md)
