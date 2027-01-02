# Firmware (BIOS and boot ROMs)

[Manual contents](index.md)

No system needs a file of yours to run. Where a console had a BIOS or boot ROM, BeamRacer has its own replacement, written
for the project from public documentation. You can still give it the console's original file if you have one.

| System | Firmware | Needed? | File(s) |
|---|---|---|---|
| NES / Famicom | none | - | - |
| Famicom Disk System | the FDS BIOS (8 KB) | optional: a built-in BIOS is included | `disksys.rom` |
| Game Boy | boot ROM (the logo scroll) | optional: games start without one, or with BeamRacer's own intro | any file, 256 bytes |
| Game Boy Color | boot ROM | optional, as above | any file, 2304 bytes |
| Super NES | none (the sound CPU's small boot program is part of the emulation) | - | - |
| Sufami Turbo, Satellaview (Super NES add-ons) | the add-on's BIOS cartridge | optional: a built-in BIOS is included (it starts the game at once; the Satellaview town and the Sufami Turbo text font need the original) | `STBIOS.bin` (Sufami Turbo), `BS-X.bin` (Satellaview) |
| Game Boy Advance | the GBA BIOS (16 KB) | optional: a built-in BIOS is included | `gba_bios.bin` |
| Pokémon Mini | the BIOS (4 KB) | optional: a built-in BIOS is included | `bios.min` |
| SG-1000, Master System, Game Gear | none | - | - |
| Mega Drive / Genesis | none | - | - |
| PC Engine / TurboGrafx-16, SuperGrafx (HuCards) | none | - | - |
| PC Engine CD-ROM² / TurboGrafx-CD | the System Card | built in only: BeamRacer's own System Card (3.0, with the Super CD-ROM² RAM and the Arcade Card) is always used; the library's BIOS section lists original cards it finds as not used | - |
| 32X | three boot ROMs | optional: built-in boot programs are included | `32X_G_BIOS.BIN` (68000 vectors, 256 bytes), `32X_M_BIOS.BIN` (master SH-2), `32X_S_BIOS.BIN` (slave SH-2) |
| Sega CD / Mega-CD | the BIOS ROM (128 KB) | optional: a built-in BIOS is included | one per region: `bios_CD_U.bin` (USA), `bios_CD_E.bin` (Europe), `bios_CD_J.bin` (Japan); also found as `segacd_bios_us.bin`, `segacd_us.bin`, `mega-cd_bios_eu.bin`, `megacd_eu.bin`, `mega-cd_bios_jp.bin`, `megacd_jp.bin`; and as `us_scd1_9210.bin`, `eu_mcd1_9210.bin`, `jp_mcd1_9112.bin`, which are used only when the file's size and CRC32 match a known Sega CD BIOS (the match is unverified). These names are looked for in the settings folder (the data folder on desktop), BeamRacer's folder and the disc's folder |
| VIC-20 | KERNAL, BASIC and character ROM | optional: BeamRacer's own KERNAL, BASIC and font are included | a zip or folder of the three ROMs (8 KB KERNAL, 8 KB BASIC, 4 KB characters); a 1541 drive ROM (16 KB) for the true drive |
| Commodore 64 | KERNAL, BASIC and character ROM | optional, as above | a zip or folder of the three ROMs (8 KB each, 4 KB characters); a 1541 drive ROM (16 KB) |
| Atari 400/800/XL/XE | the OS ROM; BASIC | optional: BeamRacer's own OS is included (no BASIC) | a zip, folder or file: the 10 KB 400/800 OS, the 16 KB XL/XE OS, the 8 KB BASIC (told apart by size; unverified with real ROMs) |
| Atari Jaguar | the boot ROM (128 KB) | optional: a built-in boot is included (it starts the cartridge with the state the boot ROM leaves; no logo or cartridge check) | `jagboot.rom`; with the original, the console's logo and cartridge check run first |
| MSX, MSX2 | main ROM (BIOS and BASIC), MSX2 SUB-ROM, disk ROM | optional: BeamRacer's own BIOS, BASIC, SUB-ROM, disk ROM and DOS are included | the 32 KB main ROM; for the MSX2 the 16 KB SUB-ROM; a 16 KB disk ROM for the WD2793 interface |
| FM Towns | system ROM, OS ROM, font ROM (and dictionary ROM) | **required**: BeamRacer has no FM Towns boot ROM of its own yet | a zip or folder with `fmt_sys.rom` (256 KB), `fmt_dos.rom` (512 KB), `fmt_fnt.rom` (256 KB), optionally `fmt_dic.rom` (512 KB) |
| PlayStation | the BIOS ROM (512 KB) | recommended; optional with **BIOS: BeamRacer's built-in**, which runs fewer games so far | any known image, for example `SCPH1001.BIN` (USA), `SCPH5502.BIN` (Europe), `SCPH5500.BIN` (Japan); found by its hash whatever its name. The disc's region is used first, else any |
| Plugin platforms | as the plugin declares | depends on the plugin: some have a built-in replacement, some need the file | the plugin's file name |

## The BIOS setting: Auto, Built-in, Original, From library

The FDS, GBA, Super NES add-ons (Sufami Turbo, Satellaview), Pokémon Mini, 32X and Sega CD each have the same four choices
(the plugin platforms with a BIOS, such as the Atari 5200, 7800 and Lynx, have them in their settings window):

| Choice | Desktop caption | Android caption | Meaning |
|---|---|---|---|
| Automatic (default) | Automatic (disksys.rom if found, else built-in) / Automatic (gba_bios.bin if found, else built-in) / Automatic (the original files if found, else built-in) | Auto | your file when one is found, otherwise the built-in one |
| Built-in | Built-in (BeamRacer's own) | Built-in | always BeamRacer's |
| Original only | Original disksys.rom only / Original gba_bios.bin only / Original files only | Original only / gba_bios.bin / Original files | only your file; the game does not start without it |
| From library | From library (the copy found in the library folders) | Library | only a copy the library scan found ([BIOS files in the library](#bios-files-in-the-library)); the game does not start without it |

Automatic also uses a copy found in the library when no file of yours is found, before the built-in one. **From library** is
greyed out on the desktop (its label says why) while the library holds no usable copy; on Android choosing it then
shows a note and keeps the old choice.

Where the settings are:

- FDS: Settings > **NES** (or **Firmware**) > **FDS BIOS** and **Set disksys.rom** (desktop: **File > Settings…**; Android:
  ☰ > **Settings…**, where the button is **Set disksys.rom…**).
- GBA: desktop **Emulation > Game Boy Advance > BIOS**; Android ☰ > **Settings…** > **Game Boy Advance** > **BIOS** and
  **Set gba_bios.bin…**.
- Sufami Turbo and Satellaview: desktop **Emulation > Super NES > Sufami Turbo / Satellaview BIOS** (with **Set the Sufami Turbo
  BIOS…** and **Set the BS-X BIOS…**); Android ☰ > **Settings…** > **Super NES** > **Sufami Turbo / Satellaview BIOS**, **Import Sufami Turbo BIOS…** and
  **Import BS-X BIOS…**.
- Pokémon Mini: desktop **Emulation > Pokémon Mini > BIOS** (with **Set the BIOS file (bios.min)…**); Android ☰ > **Settings…** >
  **Pokémon Mini** > **BIOS** and **Set the BIOS file (bios.min)…**.
- 32X: desktop **Emulation > 32X > BIOS**; Android ☰ > **Settings…** > **32X** > **BIOS** and **Import the 32X BIOS files…**.
- Sega CD: desktop **Emulation > Sega CD > BIOS** (with **Set the USA / Europe / Japan BIOS…**); Android ☰ > **Settings…** >
  **Sega CD** > **BIOS** and the three **Import a ... BIOS (...)…** buttons. Automatic uses your BIOS for the disc's
  region, else another region's, else the built-in one.

- VIC-20 and C64: desktop **Emulation > Commodore > Firmware**; Android ☰ > **Settings…** > **Commodore (VIC-20 / C64)** >
  **Firmware**, the three **Import ... (zip)** buttons and **Forget the original ROMs**.

- Atari 400/800/XL/XE: desktop **Emulation > Atari computers > Operating system**; Android ☰ > **Settings…** > **Atari
  computers** > **Operating system** (Auto, Built-in, From library), **Import Atari OS / BASIC ROMs** and **Forget the
  original ROMs**. Automatic uses your ROMs, else the
  ones the library found, else BeamRacer's own OS.

BeamRacer's own Atari OS boots disks (`.atr`, `.atx`), tapes (`.cas`), binary load files (`.xex`) and cartridges, and gives
programs the documented OS interface: the vectors, CIO with the screen editor (E:), display (S:, graphics 0-15), keyboard (K:)
and cassette (C:) handlers, SIO and the disk interface, the vertical blank and its timers. DOS disks work (their D: handler
is DOS's own). It has no BASIC: programs written in BASIC need the original BASIC ROM, and programs that call undocumented OS
routines need the original OS.
- FM Towns: desktop **Emulation > FM Towns > Firmware** (Automatic, Original ROMs only, From the library; **Set the FM Towns
  ROMs (folder or zip)…**, **Forget the ROMs**); Android ☰ > **Settings…** > **FM Towns** > **Firmware** (Auto, Original
  ROMs, From library), **Import FM Towns ROM set (zip)…** and **Forget the ROMs**. Automatic uses your set, else the one the library found. Every choice needs the
  original ROMs for now.
- PlayStation: desktop **Emulation > PlayStation > BIOS** (**Your BIOS file (recommended)** or **BeamRacer's built-in**;
  **Set the BIOS file…**: used for every region and read where it is, never copied; **Use the library's BIOS (forget the
  file)**: the library's BIOS for the disc's region); Android ☰ > **Settings…** > **PlayStation** > **BIOS** (Your BIOS file,
  BeamRacer's built-in), **Import a PlayStation BIOS…** (kept in the app's files) and **Forget the imported BIOS**; libretro:
  the option BIOS (yours, built-in). The built-in BIOS boots the disc at once, with no logo, intro or licence check, and
  shows a plain screen when there is no disc; it is new and runs fewer games than Sony's, so your BIOS stays the
  recommended choice.
  Without a chosen file the BIOS is looked for in the library folders (by its hash), the settings folder and the disc's
  folder, the disc's region first. A disc opened with no BIOS found says so and, on the desktop, asks for the file.
  **Fast boot (skip the BIOS intro)** starts the game where the BIOS would show its intro (no BIOS code is changed).
- Saturn: desktop **Emulation > Saturn** (**Set the BIOS file…**: used for every region and read where it is, never copied;
  **Use the library's BIOS (forget the file)**); Android ☰ > **Settings…** > **Saturn** > **Import a Saturn BIOS…** (kept in
  the app's files) and **Forget the imported BIOS**; libretro: a known BIOS name (`sega_101.bin`, `mpr-17933.bin` and the
  others of `SaturnBios.KnownFileNames`) in the system directory. BeamRacer has no Saturn BIOS of its own, so every disc needs
  yours. Without a chosen file the BIOS is looked for in the library folders (by its hash), the settings folder and the
  disc's folder: the disc's region's usual one first (1.01 for Japan, 1.01a for North America and Europe), then another of
  the region, then any known one. A disc opened with no BIOS found says so and, on the desktop, asks for the file.

BeamRacer's own Commodore firmware loads and runs cartridges, programs (`.prg`), tapes and disks and has a small BASIC
(LOAD, RUN, LIST, PRINT, variables, FOR, GOSUB, DIM, POKE / PEEK and the common functions). Disk programs that bring their own
fast loader need the original KERNAL and a 1541 drive ROM: with the drive ROM set, drive 8 is a true 1541 with its own 6502;
without it, a faster virtual drive that answers the documented DOS commands. The original ROMs' identity travels with states
and netplay.

- MSX and MSX2: desktop **Emulation > MSX / MSX2 > BIOS**; Android ☰ > **Settings…** > **MSX / MSX2** > **BIOS**, the three
  **Import ...** buttons and **Forget the original ROMs**.

BeamRacer's own MSX BIOS starts cartridges, machine-code tapes (`.cas`: what `BLOAD"CAS:",R` loads) and disks (a disk's own
boot program, or BeamRacer DOS running the `.COM` program named in `AUTOEXEC.BAT` or the disk's only `.COM`). BASIC is built
in too: BASIC cartridges, BASIC programs on tape (the tape's first file is run, as `RUN"CAS:"` would) and a disk's
`AUTOEXEC.BAS` run in it, and their `BLOAD`, `LOAD` and `RUN` of further files work. It has no direct mode (no Ok prompt to type
at), and a few cartridges whose own BASIC extensions (CALL) use the inside of the original BASIC ROM still need your original
ROMs. When nothing takes over, the BIOS shows its own start screen. The MSX2 SUB-ROM is BeamRacer's own too (the screen modes, palette, clock and graphics calls games use).

A change restarts a running GBA, 32X or Sega CD game; the FDS choice applies from the next disk game loaded.

## BIOS files in the library

The library scan (desktop: opening the Library window; Android: the Library screen) also looks for firmware in the library
folders, up to eight folders deep:

- loose files whose size is that of a known firmware image are hashed; a file is recognised by its size, CRC32 and SHA-1,
  whatever its name ("✓" when the SHA-1 matched as well, "?" when only the CRC32 did);
- `.zip` files whose name or folder says "bios", "firmware", "system card", "syscard" or "boot rom" are looked into (the
  No-Intro `[BIOS]` sets, a "BIOS Files" folder);
- files named like firmware that match nothing known are listed as unrecognised and never used.

The known images are listed by platform and role in `src/NesCore/Firmware/FirmwareCatalog.cs`, with their hashes from the
public libretro-database `System.dat` list. Hashes are identifiers only: BeamRacer contains no firmware. The Atari
400/800/XL/XE's OS (400/800 OS-A or OS-B, XL/XE) and BASIC come from the library with **From the library** in its Operating
system menu, or with Automatic when no ROMs of yours are set (the 10 KB image for the 400/800 model, the 16 KB one for the
XL/XE). The FM Towns' system, OS, font and dictionary ROMs come
from the library with **From the library**, or with Automatic when no set of yours is chosen. The MSX's main ROM, SUB-ROM and disk ROM
come from the library with **From library** in its BIOS menu, or with Automatic when none of yours is set (an MSX2 main ROM
before an MSX one, with the SUB-ROM of the same model). The Commodore ROMs are not in that list:
set them in the Commodore menu as before.

Firmware files never appear as games. The list of what was found is kept (`firmware.json` in the data folder; Android: in the
app's storage) for the next start.

A platform's firmware has **roles**: one file (the GBA BIOS), several files that together form the firmware (the 32X's 68000,
master SH-2 and slave SH-2 boot ROMs), or variants of one role (the Sega CD BIOS per region, the Game Boy boot ROM per
model). Roles either combine freely or only as a **set**: the 32X runs the three originals together or the three built-in
programs, never a mix, so an incomplete set in the library is listed but not used. Among variants, the game decides: a US
Sega CD disc gets the U BIOS (else E, else J), a Japanese disc the J one; a Game Boy Color game the CGB boot ROM.

With the Game Boy's **Start games with BeamRacer's own boot intro** chosen and no original boot ROM set, a verified boot ROM
from the library runs instead of BeamRacer's intro.

## Where BeamRacer looks for your files

Desktop, in this order: a file you chose with **Set ...** (it is copied into the data folder), the data folder
(`%APPDATA%\BeamRacer` or `UserData`), the folder of `BeamRacer.exe`, the game's folder, and then (Automatic only) the
library's copy. For the 32X all three files
must be in the same folder, with the right sizes. The GBA BIOS is also found under the names `GBA_BIOS.bin`,
`GBA_BIOS.BIN`, `gba.bin` and `bios.gba`. Environment variables `NES_FDS_BIOS` and `GBA_BIOS` can also name a file
(meant for testing).

Android: the files you import are copied into the app's storage.

BeamRacer runs your original files as they are; it does not examine or change them.

**The Sega CD's built-in BIOS** shows BeamRacer's own start screen (no Sega logo) while the drive reads the disc, then
starts the game the way the original BIOS does: it loads the disc's initial program for the main 68000 and its system
program for the sub 68000, and answers the BIOS calls games make (CD drive, CD audio, the CD-ROM decoder, subcode, backup
RAM). It has no CD player or backup RAM manager screen: a music CD or a disc without a game shows a message. Its backup
RAM layout is BeamRacer's own, so saves made with the original BIOS and with the built-in one do not see each other (use
the same BIOS setting for a game).

An empty save memory (no saves in it) takes the layout of the BIOS that uses it next: the built-in BIOS formats it in its own
layout, an original BIOS in Sega's. A game's own format under one BIOS would erase the other BIOS's saves, so the built-in BIOS
refuses a format while saves in Sega's layout are present, and games then cannot save under the built-in BIOS. When a write
changes the layout of a Sega CD's save file, the file as it was is kept beside it as `<game>.sav.sega.bak` (Sega's layout) or
`<game>.sav.beamracer.bak` (the built-in BIOS's), one copy per layout (see [Saves and states](saves-and-states.md)).

## When the original is required but missing

With "Original only" chosen and no file found:

- Desktop: a dialog titled "BeamRacer - FDS BIOS required", "BeamRacer - Game Boy Advance BIOS required" or "BeamRacer -
  32X BIOS required" or "BeamRacer - Sega CD BIOS required". For the FDS it says to place `disksys.rom` next to `BeamRacer.exe` or the game, and offers to select
  it. Choose Automatic or Built-in to play with BeamRacer's own BIOS instead.
- Android: "Cannot run this game", for example "...Set it in the menu (Game Boy Advance > Set gba_bios.bin), or
  choose Auto or Built-in." For the FDS the app asks for the BIOS file.
- A plugin platform: "<platform> needs <description> (<file>): choose it in File > Settings… > <platform>, or
  put it next to the game." (The platform's settings are its page of **File > Settings…**, under **Plugin platforms** in the Windows app.)

## Game Boy boot ROMs

- **Emulation > Game Boy > Start games without a boot ROM** (default): the game starts at once, as after the boot ROM.
- **Start games with BeamRacer's own boot intro**: BeamRacer's own start-up animation.
- **Original Game Boy boot ROM (none)…** / **Original Game Boy Color boot ROM (none)…**: choose the original file (256
  or 2304 bytes); the caption then names it. Android: **Original Game Boy boot ROM…**, **Original Game Boy Color boot
  ROM…**, **Forget the original boot ROMs**.

## How BIOS identity travels

A BIOS is code the game runs, so a save state, a movie or a netplay session only replays exactly on the same BIOS.
BeamRacer gives every BIOS an identity: 0 for its built-in one, otherwise the CRC32 of your file (for the 32X, of the three
files together).

- **Save states** (GBA, FDS, 32X, Sega CD and plugin platforms with a BIOS) record the identity. Loading a state made with another BIOS switches the running game to
  that BIOS: the built-in one is always available, an original one only if your file has the same CRC. Otherwise the load
  is refused with a message naming the BIOS, for example "BeamRacer's built-in BIOS" or "the original BIOS (gba_bios.bin,
  CRC ...)". After such a switch your setting applies again at the next game load. States from before this was recorded
  load as they did.
- **Movies** recorded from power-on store the BIOS in the movie, and playback uses it.
- **Netplay**: the host's choice wins. The joiner switches to the host's BIOS, or leaves with "Cannot start from the
  host's game: ..." naming the file it lacks.

The refusal is on purpose: a game is usually inside BIOS code at the end of a frame, and a different BIOS at the same
addresses would crash it.

Next: [RetroAchievements](achievements.md)
