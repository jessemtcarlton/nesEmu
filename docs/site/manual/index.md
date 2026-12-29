# BeamRacer user manual

This manual covers the two BeamRacer apps: the Windows desktop app (`BeamRacer.exe`) and the Android app. Both play the
same systems with the same emulation cores (`src/NesCore` and the other core projects); they differ in their menus, their
input and a few desktop-only tools.

A third app, for Linux and macOS as well as Windows, is in preview (`src/BeamRacer.Avalonia`): it opens games, runs them on
the same emulation host as the Windows app, and has the main menus, save states and speed controls, but not yet the dialogs
and tools. This manual describes the Windows and Android apps; the preview's status is in [the cross-platform
app](installing.md#linux-and-macos-preview).

Every menu caption, setting label and key in this manual is taken from the app's source code. Where something could not
be checked against the code it is marked "(unverified)".

## Systems

| System | Desktop | Android | Core page | Compatibility |
|---|---|---|---|---|
| NES / Famicom, Famicom Disk System, NSF music | yes | yes | [NES core](../cores/nes.md) | [NES](../compat/nes.md) |
| Game Boy, Game Boy Color | yes | yes | [Game Boy core](../cores/gb.md) | [Game Boy](../compat/gb.md) |
| Super NES / Super Famicom | yes | yes | [Super NES core](../cores/snes.md) | [Super NES](../compat/snes.md) |
| Game Boy Advance | yes | yes | [GBA core](../cores/gba.md) | [GBA](../compat/gba.md) |
| SG-1000, Master System, Game Gear | yes | yes | [Sega 8-bit core](../cores/sega8.md) | [Sega 8-bit](../compat/sega8.md) |
| Mega Drive / Genesis, 32X, Sega CD / Mega-CD | yes | yes | [Mega Drive core](../cores/md.md) | [Mega Drive](../compat/md.md) |
| PC Engine / TurboGrafx-16, SuperGrafx, CD-ROM² / TurboGrafx-CD | yes | yes | [PC Engine core](../cores/pce.md) | [PC Engine](../compat/pce.md) |
| Plugin platforms | yes (DLLs in `plugins\`) | built in at build time only | see the [SDK guide](../sdk.md) | - |

No games are included. Use your own legally obtained game backups.

## Contents

Getting started

- [Installing](installing.md): the desktop build or zip, portable mode, the settings folder, the Android APK
- [Google TV and Android TV](tv.md): sideloading, the remote, controllers, TV settings and layout
- [First run](first-run.md): what you see the first time, and the first five minutes
- [Opening games](opening-games.md): file types per system, zips, IPS / UPS / BPS patches, the recent list, drag and drop
- [The library](library.md): folders, the scan cache, box art, the system filter

Reference

- [Desktop menus](menus-desktop.md): every menu and submenu item, with its shortcut, and which items hide per system
- [Android menu ("Pit stop")](menus-android.md): every section and row of the slide-out menu
- [The Settings window](settings-window.md): File > Settings… (Ctrl+,) on Windows: every setting on a page, live, with OK and Cancel
- [Settings](settings.md): every settings dialog and screen
- [The Settings window](settings-window.md): the desktop apps' one window for every setting, page by page, and the menu items that moved into it
- [Controls](controls.md): keyboard defaults, controllers, controller setup, PlayStation pads, touch controls, tilt, camera, light guns
- [Hotkeys](hotkeys.md): the complete table of keys, desktop and Android

Using the app

- [Saves and states](saves-and-states.md): battery saves, state slots and thumbnails, the save sync folder, compatibility across versions
- [Enhancements](enhancements.md): the other consoles' sprite limit, CPU overclock and LCD colours (all off by default)
- [Speed](speed.md): rewind, fast-forward, slow motion, frame advance, run-ahead, Overclock CPU (reduce slowdown), Run 50 Hz games at 60 Hz
- [Display](display.md): filters, CRT, NTSC, palettes, TV and handheld frames, rotation, scaling, HDR, HD packs
- [VR and Cardboard](vr.md): Virtual Boy and 3-D glasses games in 3-D, a VR headset on the desktop (OpenXR), a Cardboard viewer on Android
- [Sound](sound.md): stereo / mono, pitch correction, latency
- [Firmware (BIOS and boot ROMs)](firmware.md): what each system needs (mostly nothing) and how BIOS identity travels with states and netplay
- [libretro cores](libretro.md): BeamRacer's cores as RetroArch / libretro cores: building, installing, options, limitations
- [RetroAchievements](achievements.md): login, hardcore and softcore, notifications
- [Netplay](netplay.md): hosting, joining, rollback, input delay, game matching, patches, session speed
- [Recording](recording.md): video recording, screenshots, rendering a movie to video
- [NSF player](nsf-player.md): NES music files
- [Music player](music-player.md): the other systems' music rips (GBS, VGM, SPC, SID, HES, KSS, SAP, GSF) and playlists
- [Troubleshooting](troubleshooting.md): the red slowdown mark, pacing, audio crackle, controllers, BIOS and unsupported-cartridge messages

Elsewhere on this site

- [Site index](../index.md)
- [App overview](../app.md)
- [Lua scripting manual](../lua/index.md)
- [Tool tutorials](../tools/index.md) (cheat finding with RAM search, the debugger, the TAS editor)
- [Plugin SDK guide](../sdk.md)

## Conventions

- Menu paths are written with `>`: **View > Filter > Scanlines** means the View menu, its Filter submenu, and the item
  "Scanlines". **Settings > Video** means the Video page of the Settings window (**File > Settings…**) or, on Android, of
  ☰ > **Settings…**.
- Desktop menu captions are quoted without the `&` access-key markers the code uses (the code's `S&tate Slot` is shown
  as "State Slot"; underlined letters still work with Alt).
- Default keys are the defaults. Almost every key can be rebound in **Input > Controllers, buttons & hotkeys…**
  (desktop) or **Input > Controllers, buttons & hotkeys…** (Android); the menus always show the current binding.
- Keyboard capture for home computer systems (typing on an emulated keyboard) is planned; it is not in this version.
