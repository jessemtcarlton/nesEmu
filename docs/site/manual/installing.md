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
plugin DLL. See [The Settings window](settings-window.md#plugins) (File > Settings… > Plugins) and the [SDK guide](../sdk.md).

### Uninstalling

Delete the app's folder. To remove your data too, delete `%APPDATA%\BeamRacer` (or the `UserData` folder in portable
mode). If you used Windows notifications for RetroAchievements, choose **Tools > RetroAchievements > Remove Windows notification
registration** first: it deletes the one registry key BeamRacer writes
(`HKCU\Software\Classes\AppUserModelId\BeamRacer.Emulator`).


## Linux and macOS (preview)

`src/BeamRacer.Avalonia` is a desktop app for Windows, Linux and macOS, built with Avalonia UI and SDL 3. It is a preview and
the planned replacement for the Windows app: it runs the games through the same emulation host, cores and settings (its
selftest has run the NES, Game Boy, Mega Drive, Sega CD, PC Engine, Super NES, Game Boy Advance, Atari 800XL and Atari 2600;
the other systems are unverified in this app), and its menus have what the Windows app's have, listed in
[Desktop menus](menus-desktop.md), except VR (OpenXR), which stays in the Windows app. Keys and controller buttons follow the
bindings in the settings; SDL gamepads are read, with rumble (unverified: no controller tested yet). The differences that
remain are listed in [AVALONIA.md](../../AVALONIA.md).

To try it on Windows without building it, `scripts/package-avalonia.sh` makes
`artifacts/BeamRacer-Avalonia-portable-win-x64.zip`: one self-contained `BeamRacer.Avalonia.exe` with `portable.txt` (its
data in a `UserData` folder beside it; delete the file to share `%APPDATA%\BeamRacer` with the Windows app), `README.txt`,
`LICENSE.txt` and `THIRD-PARTY-NOTICES.txt`.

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

The APKs on the project's GitHub releases are signed with BeamRacer's release key, so each new release installs over the
last one and keeps the app's saves and settings. An APK you build yourself is signed with the Android SDK's debug key
(unless you set up your own key, see the README), and Android refuses to install it over a release APK, or a release APK
over it: uninstall first, after exporting your saves.

A store build is made with `-p:NetplayRomReceive=false`: in that build the app cannot receive a game file from a netplay
host (matching the host's game and receiving its patch still work). See [Netplay](netplay.md).

### Where Android keeps data

- Battery saves, states and settings: the app's private storage. Use the menu's **Battery saves** rows to export and
  import saves, and ☰ > **Settings…** > **Saves and states** to mirror them with a folder you choose (see
  [Saves and states](saves-and-states.md)).
- Screenshots: `Pictures/BeamRacer` (Android 10 and newer; older versions: the app's own pictures folder).
- Video recordings: `Movies/BeamRacer` (Android 10 and newer; Android 7 to 9: the app's own Movies folder).
- Firmware you import (FDS `disksys.rom`, `gba_bios.bin`, the 32X files) is copied into the app's storage.

### No games included

Neither app includes games. On Android, open a game with **Open game…** or add a folder in the library (see
[Opening games](opening-games.md) and [The library](library.md)).

Next: [First run](first-run.md)
