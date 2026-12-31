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
| PC Engine / SuperGrafx / PC Engine CD, PlayStation, C64, VIC-20 | Versioned format, as for the NES: states from older versions load, back to the first states of each system on main (v1.0.1294 included; checked with states that version made of test programs, a test disc, and on the PlayStation a real disc, which then run on the same frames, picture and sound, as in that version, except where an older C64 version ran the program differently from power on too); a state from a newer version loads too, without what that version added, unless its format version is newer ("This save state was made by a newer version of the emulator"). A state of a build made from a branch of the source, not a release or main, is refused ("This save state was made by an incompatible emulator build"). |
| Game Boy, GBA, Master System / Game Gear, Mega Drive / 32X / Sega CD | The state records its layout; a state made by a build whose layout differs is refused ("Save state is from another build"). |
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

Mirrors battery saves and states with a folder you choose, for example a Google Drive, OneDrive or Syncthing folder,
so two PCs, or a PC and a phone, share saves.

- Desktop: **File > Settings… > Saves and states** > **Sync folder** (**Choose…** and **Clear**), **Sync now** and **Stop
  syncing**; **File > Battery Save > Sync now** is in the menu too.
- Android: ☰ > **Settings…** > **Saves and states** > **Choose sync folder…**, **Sync now**, **Stop syncing** (the folder is granted through
  the Android folder picker).

What it does:

- Copies battery saves (`.sav`, `.srm`, `.fds.sav`) and states (with their `.png` thumbnails and `.mv` markers) both
  ways. The file names are the same on both apps, so one folder can serve both.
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
