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
- A patched game (ROM + patch chosen in the menu or library) has its own battery save, under the patched game's name.
- **File > Battery Save > Export...** writes the current game's save to a file of your choice; **Import...** loads a `.sav`
  or `.srm` file into it. Import checks the size ("the size must match"), asks before overwriting and resets the game.
  **Open saves folder** opens `saves`.
- Android: ☰ > **Game** > **Battery saves**: **Export battery save...**, **Import battery save...**, and **Export all saves
  (.zip)...** / **Import all saves (.zip)...** for moving everything to another phone.
- In netplay, a game received from the host keeps its battery save in memory for the session only.

## Save states

- **Save state**: F5 (desktop), **File > Save State**, or ☰ > **Save / load state** > **Save to slot N** (Android).
- **Load state**: F7, **File > Load State**, or **Load slot N**.
- **Slots 0 to 9**: number keys 0-9 select a slot, F8 steps to the next; **File > State Slot** shows each slot's
  thumbnail and the time it was saved, or "(empty)". The status bar shows the slot: "State slot 0 (F5 save, F7 load,
  0-9 / F8 select)". Android shows the slots as cards with thumbnails.
- Files: `saves\<game>.ss0` ... `.ss9`, each with a thumbnail `<game>.ss0.png` (the same format on both apps). A state made
  while a movie was recording or playing also has a `.mv` marker.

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
| Game Boy, Super NES, GBA, Master System / Game Gear, Mega Drive / 32X / Sega CD | The state records its layout; a state made by a build whose layout differs is refused ("Save state is from another build"). |
| Plugin platforms | A state from a newer plugin version is refused ("This save state was made by a newer ... plugin (...): update the plugin"). |
| All | A state of another game is refused ("Save state is for another game" / "This save state belongs to a different ROM"). |

Battery saves do not change between versions. Before updating BeamRacer in the middle of a game, make sure the game's own
save is up to date; do not rely on states to carry progress across updates.

States are the same files on desktop and Android, so a state made in one app loads in the other when both are the same
version.

## Save sync folder

Mirrors battery saves and states with a folder you choose, for example a Google Drive, OneDrive or Syncthing folder,
so two PCs, or a PC and a phone, share saves.

- Desktop: **File > Battery Save > Sync folder...**, **Sync now**, **Stop syncing**.
- Android: ☰ > **Sync & box art** > **Choose sync folder...**, **Sync now**, **Stop syncing** (the folder is granted through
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
