# Saves and states

[Manual contents](index.md)

BeamRacer keeps two kinds of save:

- **Battery saves**: the game's own save, as the cartridge kept it (save files, high scores, Pokémon teams). Written
  automatically.
- **Save states**: a snapshot of the whole console at one moment, in ten slots per game. Made and loaded by you.

## Battery saves

- Saved automatically: the app checks every few seconds whether the game's save memory changed and writes it if so; it
  also writes it when the game is closed, another game opens, or the app exits.
- File: `saves\<game>.sav` in the data folder (`.srm` for Super NES games; plugin platforms may use their own extension).
  A changed Famicom Disk System disk is kept as `<game>.fds.sav`; the original `.fds` file is never written.
  A Nintendo 64 game's `.sav` holds the cartridge's EEPROM, SRAM or FlashRAM, then its Controller Paks once one is written.
  A Saturn game's `.sav` is the console's 32 KB backup RAM (the one every game on that console shares; here each game has its own).
- A Sega CD save file can be in the built-in BIOS's layout or Sega's. When a save changes from one layout to the other, the
  file as it was is kept beside it: `<game>.sav.sega.bak` for Sega's layout, `<game>.sav.beamracer.bak` for the built-in one.
  There is one copy per layout, and a change back never replaces the copy of the other layout. An earlier version kept one `<game>.sav.bak` for every layout; this version neither reads nor changes it, so keep it or delete it by hand.
- If a save cannot be written (a file locked by another program, a full disk, a backup that cannot be copied), the app shows
  one notice for each file that fails, and keeps trying every few seconds while it runs. Closing a game, opening another or quitting
  writes what is pending at once. The save is written once the write works.
  See [Troubleshooting](troubleshooting.md#a-save-could-not-be-written).
- A patched game (ROM + patch chosen in the menu or library) has its own battery save, under the patched game's name.
- **File > Battery Save > Export…** writes the current game's save to a file of your choice; **Import…** loads a `.sav`
  or `.srm` file into it. Import checks the size ("the size must match"), asks before overwriting and resets the game.
  **Open saves folder** opens `saves`.
- Android: ☰ > **Game** > **Battery saves**: **Export battery save…** and **Import battery save…**. ☰ > **Settings…** >
  **Saves and states** has **Export all saves (.zip)…** / **Import all saves (.zip)…** for moving everything to another
  phone.
- In netplay, a game received from the host keeps its battery save in memory for the session only.

## Memory cards

The memory card manager shows the saves on memory cards and backup RAM, two cards side by side, and copies saves between
them. Desktop: **File > Memory cards…**; Android: ☰ > **Game** > **Memory cards…** (the two cards are side by side on a wide
screen, one above the other on a narrow one).

- **System**: PlayStation memory cards, Sega CD backup RAM or PC Engine backup RAM. It opens on the running game's system.
- **Each side** shows one card, chosen in its list: this game's (the running game's), the shared PlayStation cards, another
  game's (every battery save of the system in the saves folder), or a file (**Open file…**). A PlayStation game's file holds
  slot 1 and slot 2; a Sega CD game's holds the internal RAM and, when the game has one, the RAM cartridge.
- **The list** shows each save: its icon (animated, as the PlayStation BIOS shows it), its title (the PlayStation title as
  the game wrote it, in Shift-JIS; full-width letters are shown as ordinary ones), the product code (`SLUS-00067`) or file
  name, its size in blocks (bytes on the PC Engine), and its region, mode or date. A save that takes several blocks is one row.
  Under the list: how many saves and free blocks the card has.
- **Copy →** / **← Copy** copy the picked save to the other side's card; **Move** copies it, then deletes it here. A copy is
  refused when the other card has no room or already holds a save of that name.
- **Delete** asks first. On a PlayStation card a deleted save stays listed (dimmed) and **Undelete** brings it back as long
  as none of its blocks was used by a newer save (a new save takes free blocks before deleted ones).
- **Format…** erases the card and writes an empty one (asks first). For the Sega CD's internal RAM, **Format for Sega's
  BIOS…** writes the empty layout an original BIOS uses instead of the built-in BIOS's.
- **Check** reads the card's checksums and links and says what is damaged: a wrong checksum, a broken chain of blocks, a
  block in two saves, a size that does not match, a sector the card replaced. Nothing is repaired.
- **Import card…** replaces the whole card with a file (asks first); **Export card…** saves it to a file. PlayStation cards:
  raw `.mcr`, `.mcd`, `.mc` (128 KB, also `.ddf`, `.ps`, `.psm`), DexDrive `.gme` and Connectix `.mem` are read; `.mcr` /
  `.mcd` and `.gme` are written. The Sega CD and PC Engine RAM and the Saturn's memory are read and written as they are.
- **Import save…** / **Export save…** (PlayStation): one save as a `.mcs` file (the save's directory frame and its blocks).
  PlayStation 3 `.psv` saves are not supported: there is no public description of them to follow.
- Every change is written to the card's file at once. A card opened from an Android document is changed in the manager only:
  **Export card…** saves it.

**The running game's memory is read-only.** While a game runs, its card (and the shared cards, when it uses them) is shown
from the console, and every change to it is refused: "This is the running game's memory: it is read-only while the game runs.
Close the game to change it." The console keeps the card in its own memory and writes it back over the file, so a change made
beside it would be lost or would corrupt the game's save. Copying a save **from** it to another card works. Close the game
(**File > Close game**), change the card, and start the game again: it reads the changed card. A save state keeps its own copy
of the cards, as before: loading an older state puts its cards back.

### Shared PlayStation cards

By default each PlayStation game has its own cards (`saves\<game>.mcr`). **Every game uses the shared memory cards**
(Settings > PlayStation, and in the manager) gives every game one pair of cards instead, as on a console:
`saves\PlayStation shared memory cards.mcr` (slot 1, then slot 2 once it holds anything). A game can choose otherwise in the
manager (**Cards for <game>**: As in Settings, Its own cards, The shared cards), for the running game or the game shown on the
left. Both apply at the next start of the game. With the shared cards a state of one game loads its own copy of the cards: a
save another game wrote after that state is lost when the cards are written again, so use states and shared cards with care.

### Sega CD and PC Engine

- **Sega CD**: the built-in BIOS's layout is listed and edited file by file (name, size in blocks, protected mode). A RAM in
  the layout of Sega's own BIOS shows how many files and free blocks it has, but not the files: that layout's directory is
  not in the public documents BeamRacer follows, so it is copied only as a whole (export and import). The RAM cartridge is
  given the built-in BIOS's layout here when it is formatted, but the built-in BIOS does not use the cartridge yet.
- **PC Engine**: the 2 KB backup RAM (the CD unit's, or a Tennokoe Bank's or backup booster's for HuCard games): each file
  with its name, its two id bytes and its size in bytes; copy, delete, format, import and export.
- The Saturn's backup memory is read by the same code, but the manager offers it only once the Saturn is in the apps.

## Save states

- **Save state**: F5 (desktop), **File > Save State**, or ☰ > **Save / load state** > **Save to slot N** (Android).
- **Load state**: F7, **File > Load State**, or **Load slot N**.
- **Slots 0 to 9**: number keys 0-9 select a slot, F8 steps to the next; **File > State Slot** shows each slot's
  thumbnail and the time it was saved, or "(empty)". The status bar shows the slot: "State slot 0 (F5 save, F7 load,
  0-9 / F8 select)". Android shows the slots as cards with thumbnails.
- Files: `saves\<game>.ss0` ... `.ss9`, each with a thumbnail `<game>.ss0.png` (the same format on both apps). A state made
  while a movie was recording or playing also has a `.mv` marker.
- With **Save states keep rewind history** on, a state also holds the rewind history, so after loading it you can rewind
  past the save point. See [Speed](speed.md#save-states-that-keep-the-rewind-history).

Not available:

- during netplay ("Save states are not available during netplay." on Android);
- loading in RetroAchievements hardcore (saving is allowed; loading, rewind and frame advance are not). See
  [RetroAchievements](achievements.md).

### What a state carries

- The whole console, including the console revision (NES), the Game Boy model and the BIOS in use.
- **BIOS identity** (GBA and FDS): a state records which BIOS was running (BeamRacer's built-in one, or the CRC32 of your
  file). Loading it switches the running game to that BIOS (the built-in one is always there; an original one only if your
  file has the same CRC), or the load is refused with a message naming the BIOS. Loading with another BIOS is refused on
  purpose: the game is usually inside BIOS code when a frame ends, and a different BIOS at the same place would crash it.
  See [Firmware](firmware.md).

### States across versions

| System | Rule (from the code) |
|---|---|
| NES / Famicom / FDS | Versioned format: states from older versions load; a state from a newer version is refused ("This save state was made by a newer version of the emulator"). |
| Super NES | Versioned format, as for the NES: states from older versions load, back to the first Super NES states (checked with a state of each of the 11 earlier save-state layouts; the game then runs on as this version runs it, which can differ from the version that saved it where the timing was fixed); a state from a newer version loads too, without what that version added, unless its format version is newer ("This save state was made by a newer version of the emulator"). |
| PC Engine / SuperGrafx / PC Engine CD, PlayStation, C64, VIC-20, Nintendo 64 | Versioned format, as for the NES: states from older versions load, back to the first states of each system on main (v1.0.1294 included; checked with states that version made of test programs, a test disc, and on the PlayStation a real disc, which then run on the same frames, picture and sound, as in that version, except where an older C64 version ran the program differently from power on too); a state from a newer version loads too, without what that version added, unless its format version is newer ("This save state was made by a newer version of the emulator"). A state of a build made from a branch of the source, not a release or main, is refused ("This save state was made by an incompatible emulator build"). |
| Game Boy / Game Boy Color | Versioned format, as for the NES: states from older versions load, back to the first Game Boy states on main (checked with states of a test program made on a DMG and a Color by the last version before the change, which then run on with the same picture and work RAM); a state from a newer version loads too, without what that version added, unless its format version is newer ("This save state was made by a newer version of the emulator"). A state of a build made from a branch of the source is refused ("This save state was made by an incompatible emulator build"). |
| Saturn | Versioned format, as for the NES: a state from a newer version loads, without what that version added, unless its format version is newer ("This save state was made by a newer version of the emulator"). The states of test builds made before the apps opened Saturn discs are refused ("... whose layout is incompatible"). A state records the BIOS it was made with; a state of a BIOS that is not found is refused. |
| GBA, Master System / Game Gear, Mega Drive / 32X / Sega CD | The state records its layout; a state made by a build whose layout differs is refused ("Save state is from another build"). |
| Plugin platforms | A state from a newer plugin version is refused ("This save state was made by a newer ... plugin (...): update the plugin"). |
| All | A state of another game is refused ("Save state is for another game" / "This save state belongs to a different ROM"). |

A Sega CD state made by a build from before the drive and decoder change does not load, auto states included: it is refused
with "This Sega CD save state was made by an earlier build". The game's battery save is kept, so the game's own saves still load.

Battery saves do not change between versions. Before updating BeamRacer in the middle of a game, make sure the game's own
save is up to date; do not rely on states to carry progress across updates.

States are the same files on desktop and Android, so a state made in one app loads in the other when both are the same
version.

## Auto states

Besides the ten slots, BeamRacer keeps automatic states of each game, in files of their own that never take a slot:

- **Auto (on close)** (`<game>.ssauto`): written when the game is closed: **Close game**, opening another game, quitting the
  app, and on Android also when the app leaves the screen (Android may end it in the background). Setting **Save a state
  when the game closes**, on by default (desktop **File > Auto states**; Android ☰ > **Settings…** > **Saves and states**).
- **Autosave 1 to 3** (`<game>.ssauto1` ... `.ssauto3`): written every few minutes of running time (**Autosave every**:
  Off, 1, 2, 5 (default) or 10 minutes; paused time does not count), the empty or oldest of the three each time.
- **Resume when a game opens**: Ask (default: "Resume where you left off?"), Always (loads the "on close" state at once) or
  Never.
- Load them from **File > Auto states** (the "on close" one also with Shift+F7) or the auto state cards on Android, each
  with its time and thumbnail.

They are ordinary states: the same format, versioned the same way, with the same thumbnail, written through a temporary
file that then replaces the old one, so a failed write keeps the previous state. None is written in RetroAchievements
hardcore, as a netplay guest, while a movie plays, for an NSF file (it plays in the NSF player, which keeps no states) or a
game kept in memory only; Close game then says why ("No auto state: ..."). A music file in the music player has them like
any other game: its auto states keep the track and the position, and Resume loads them (a playlist's state names the entry
and the track, so it also resumes after the app restarts).

## Close game

Desktop **File > Close game** (Ctrl+W); Android ☰ > **Game** > **Close game**. In order, it:

1. writes the "on close" auto state (when on) and waits for a periodic autosave still being written;
2. ends a video recording, leaves a netplay session (telling the other side), ends the RetroAchievements game session;
3. stops a movie recording or playback (a recording is saved), the TAS editor session (desktop) and Lua scripts, and clears the cheats
   and RAM watches;
4. writes the battery save, the Famicom Disk System disk, computer disk and tape changes and other non-volatile memory;
5. releases the camera, tilt and keyboard capture, drops the rewind history and run-ahead state, and clears the picture;
6. opens the library: on its Systems view when the library holds games of more than one system.

## Save sync folder

Mirrors battery saves, memory cards and states with a folder you choose, for example a Google Drive, OneDrive or Syncthing folder,
so two PCs, or a PC and a phone, share saves.

- Desktop: **File > Settings… > Saves and states** > **Sync folder** (**Choose…** and **Clear**), **Sync now** and **Stop
  syncing**; **File > Battery Save > Sync now** is in the menu too.
- Android: ☰ > **Settings…** > **Saves and states** > **Choose sync folder…**, **Sync now**, **Stop syncing** (the folder is granted through
  the Android folder picker).

What it does:

- Copies battery saves (`.sav`, `.srm`, `.fds.sav`, the PlayStation's memory cards `.mcr`, the shared cards' file
  `PlayStation shared memory cards.mcr` included) and states (with their `.png` thumbnails and `.mv` markers) both
  ways. A sync for one game also takes the shared cards' file, which any PlayStation game may use. The file names are the same on both apps, so one folder can serve both.
- A file changed on one side is copied to the other. Changed on both sides: the newest wins and the older copy is kept in
  `sync-conflicts`.
- Deletions are not mirrored.
- Runs before a game loads (for that game), after a save state, on exit or when the app goes to the background, and on
  **Sync now**.
- The bookkeeping is in `sync-manifest.tsv` in the data folder.

## Cheats and RAM watch files

Cheat lists (`.cht`) and RAM watch lists (`.ramwatch.json`) are kept per game in `saves` too. See the
[tool tutorials](../tools/index.md).

Next: [Speed](speed.md)
