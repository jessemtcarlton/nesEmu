# Installing

[Manual contents](index.md)

BeamRacer comes as a Windows desktop app and an Android app, with a cross-platform desktop app in preview. None includes
any games.

## Windows desktop

### Requirements

- Windows 10 or 11, 64-bit. The project targets `net11.0-windows` (`src/NesEmu/NesEmu.csproj`).
- A Direct3D 11 graphics card for the GPU renderer. Without one the app switches to the GDI (CPU) renderer and says so in
  the status bar: "Direct3D 11 unavailable (...) - using GDI".
- Video recording uses Windows Media Foundation's built-in H.264 encoder. Windows N and KN editions need the Media Feature
  Pack for it (see [Recording](recording.md)).

### Building from source

From the repository root:

    dotnet build -c Release

The app is then `src\NesEmu\bin\Release\net11.0-windows\BeamRacer.exe`. You can pass a game on the command line:

    BeamRacer.exe path\to\game.nes

`--debug-server <port>` and `--gdb-server <port>` start the IDE debug servers on 127.0.0.1 (see
[Debugging from an IDE](../tools/ide-debugging.md)).

### The zip and portable mode

BeamRacer keeps its settings, saves, states, screenshots and other data in one folder:

| Mode | When | Data folder |
|---|---|---|
| Installed (default) | no `portable.txt` next to `BeamRacer.exe` | `%APPDATA%\BeamRacer` |
| Portable | a file named `portable.txt` is next to `BeamRacer.exe` | a `UserData` folder next to `BeamRacer.exe` |

The code notes that the portable zip ships with `portable.txt`, so unzipping it anywhere (a USB stick, a games folder)
gives a self-contained copy. The repository has no packaging script for that zip (unverified how it is produced). To make
any copy portable, create an empty `portable.txt` beside `BeamRacer.exe`.

An install from before the app was renamed keeps using its old `%APPDATA%\NesEmu` folder as long as there is no
`%APPDATA%\BeamRacer` folder. Nothing is moved.

### What is in the data folder

| Path (inside the data folder) | Contents |
|---|---|
| `settings.json` | every setting, including key bindings |
| `saves\` | battery saves (`.sav`, `.srm` for the Super NES, `.fds.sav` for changed FDS disks), save states (`.ss0` to `.ss9`) and their thumbnails (`.ss0.png` ...), cheat lists (`.cht`), RAM watch lists (`.ramwatch.json`) |
| `saves\sync-conflicts\` | older copies kept when the save sync folder had a conflict |
| `Screenshots\` | screenshots |
| `HdPacks\` | one place HD packs are looked for |
| `library-cache\` | the library's scan cache, one file per folder |
| `boxart\` | downloaded box art |
| `achievements\` | RetroAchievements offline unlock queue (`pending.json`), badge and avatar caches |
| `netplay-patches\` | patches received from a netplay host that you chose to keep |
| `disksys.rom`, `gba_bios.bin`, `32X_G_BIOS.BIN`, `32X_M_BIOS.BIN`, `32X_S_BIOS.BIN` | firmware you chose to install (optional, see [Firmware](firmware.md)) |
| `sync-manifest.tsv` | bookkeeping of the save sync folder |

Video recordings go to `Videos\BeamRacer` in your user folder unless you pick another folder when recording.

Shortcuts to some of these folders are in the menus: **File > Battery Save > Open saves folder**, **File > Open
screenshots folder**, **File > Open videos folder**, **View > HD pack > Open HdPacks folder**.

### Plugins

Platform plugins are DLLs in a `plugins` folder beside `BeamRacer.exe`. BeamRacer asks once before it loads a new or changed
plugin DLL. See [Desktop menus](menus-desktop.md#help) (Help > Plugins…) and the [SDK guide](../sdk.md).

### Uninstalling

Delete the app's folder. To remove your data too, delete `%APPDATA%\BeamRacer` (or the `UserData` folder in portable
mode). If you used Windows notifications for RetroAchievements, choose **Tools > RetroAchievements > Notifications >
Remove Windows notification registration** first: it deletes the one registry key BeamRacer writes
(`HKCU\Software\Classes\AppUserModelId\BeamRacer.Emulator`).


## Linux and macOS (preview)

`src/BeamRacer.Avalonia` is a desktop app for Windows, Linux and macOS, built with Avalonia UI and SDL 3. It is a preview:
it opens games (File > Open game…, File > Library…, or a game on the command line), runs the games through the same
emulation host, cores and settings as the Windows app (its selftest has run the NES, Game Boy, Mega Drive, Sega CD, PC
Engine, Super NES, Game Boy Advance, Atari 800XL and Atari 2600; the other systems are unverified in this app), and has the
File, Emulation, View, Input, Tools and Help menus: the full Library (the Systems view, favourites, recent games, the firmware
box, box art, filters and sorting), File > Recent games, File > Patch (IPS / BPS / UPS), save states and slots, the auto state, Close game, pause, frame advance, reset, fast
forward, slow motion, speed, rewind, the picture filters and scaling, View > Show FPS and View > On-screen display (the
counters and the input display, with their hotkeys), Input > Port 1 / Port 2 / Expansion port / Four Score (the Zapper, the
Master System Light Phaser and the Arkanoid paddle follow the mouse), Auto-select devices and Turbo rate, Input > Controllers,
buttons & hotkeys (the Players, Buttons, Hotkeys and, while a computer runs, Keyboard tabs as in the Windows app), Emulation > Sound,
View > TV frame, View > Display settings, View > Renderer (the GPU shaders through Skia, a preview, or the CPU filters), File > Movie and Tools > TAS
editor, File > Record video and Render movie to video (Windows only in this app), Tools > RetroAchievements (popups in the game window), Tools > Cheats (every system: the code list, a pasted list, a
`.cht` file and the cheat database) and Tools > RAM search, the Debug menu's Memory viewer, Pattern tables & sprites and
Nametable (background) viewer (no debugger, code/data logger or audio viewer yet), the music player (GBS, VGM, SPC, SID,
HES, KSS, SAP, GSF and playlists) and the NSF player (with Add to playlist; no Audio viewer button), Netplay, the Atari computers' model, video and OS choices,
Tools > Run a Lua script… (pick a `.lua` file; the script runs on any system and draws over the picture; errors go to the
status line), Restart and Stop the Lua script (see [Lua: getting started](../lua/getting-started.md); there is no script
editor or console window here), and Help > BeamRacer help (F1): the same built-in help as the Windows app, with its contents, search, links, **Back** and
**Forward** (Alt+Left, Alt+Right or the mouse's back and forward buttons; Alt+Home goes to the contents, Ctrl+F to the
search box). Tab and Shift+Tab move between the page's links and Enter follows one. F1 in the Library opens this section;
elsewhere it opens the start of the manual.
Keys and controller buttons follow the bindings in the settings; SDL gamepads are read, with rumble (unverified: no
controller tested yet). It has no dialogs for display or firmware yet, no netplay, movies, achievements,
Lua editor, debugger or video recording.

Build it with the .NET 11 SDK from the repository root (`-r linux-x64`, `-r osx-arm64` or `-r win-x64`):

    dotnet publish src/BeamRacer.Avalonia -c Release -r linux-x64 --self-contained true -o out/linux-x64

The app is `out/linux-x64/BeamRacer.Avalonia`. It keeps its data in the same folder as the Windows app on Windows
(`%APPDATA%\BeamRacer`) and in `~/.config/BeamRacer` on Linux (unverified; macOS unverified). It has been checked on Windows
only, by its headless selftest; Linux and macOS builds are built but not yet run (unverified). The full status and the
parity checklist are in [AVALONIA.md](../../AVALONIA.md).

## Android

### Requirements

- Android 7.0 (API 24) or newer; arm64, x64 or 32-bit ARM.
- Optional: a USB or Bluetooth controller, keyboard or mouse.
- The same APK runs on Google TV and Android TV: see [Google TV and Android TV](tv.md).

### Installing the APK

The APK is built from source as described in the repository's README (the .NET Android workload is needed; the Android
app is not part of the Windows solution). The installable file is

    src/NesAndroid/bin/Release/net11.0-android/io.github.jessemtcarlton.beamracer-Signed.apk

Install it with `adb install <file>`, or copy it to the device and open it (Android asks you to allow installing from
that source).

A store build is made with `-p:NetplayRomReceive=false`: in that build the app cannot receive a game file from a netplay
host (matching the host's game and receiving its patch still work). See [Netplay](netplay.md).

### Where Android keeps data

- Battery saves, states and settings: the app's private storage. Use the menu's **Battery saves** rows to export and
  import saves, and the **Sync & box art** section to mirror them with a folder you choose (see
  [Saves and states](saves-and-states.md)).
- Screenshots: `Pictures/BeamRacer` (Android 10 and newer; older versions: the app's own pictures folder).
- Video recordings: `Movies/BeamRacer` (Android 10 and newer; Android 7 to 9: the app's own Movies folder).
- Firmware you import (FDS `disksys.rom`, `gba_bios.bin`, the 32X files) is copied into the app's storage.

### No games included

Neither app includes games. On Android, open a game with **Open ROM…** or add a folder in the library (see
[Opening games](opening-games.md) and [The library](library.md)).

Next: [First run](first-run.md)
