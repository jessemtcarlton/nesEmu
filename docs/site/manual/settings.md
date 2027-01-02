# Settings

[Manual contents](index.md)

Every setting takes effect at once and is saved at once (desktop: `settings.json` in the data folder, see
[Installing](installing.md#what-is-in-the-data-folder); Android: the app's preferences). The Windows app and the
cross-platform desktop app (preview) have one Settings window with every setting, **File > Settings…** (Ctrl+,): see [The
Settings window](settings-window.md); the Android app has the same pages on its Settings screen (☰ > **Settings…**). The
menus keep only what you pick or press while you play (the speed, the filter, the state slot, ...); see [Desktop
menus](menus-desktop.md) and [Android menu](menus-android.md). This page lists the other dialogs and screens that hold
several settings together, and where the settings of the old dialogs went.

## Desktop dialogs

### Display settings

The old Display settings dialog is gone: its rows (aspect ratio, video signal, filter, integer scaling, rotation, CRT
mounting, TV frame, glass, the handheld frame and shell, the overscan crop with its presets, the scanline, CRT and TV
sliders, blend alternate fields, Game Boy colours) are the Settings window's [Video](settings-window.md#video) page, which
**View > Picture settings…** opens, and the input display's look is its [On-screen display](settings-window.md#on-screen-display)
page. The renderer, the sync and HDR are its [Video output](settings-window.md#video-output) page.

### Controllers, buttons & hotkeys

**Input > Controllers, buttons & hotkeys…**. Three tabs: **Players**, **Buttons**, **Hotkeys**, and a fourth, **Keyboard**, while a computer with a keyboard runs. Fully described in
[Controls](controls.md#the-controllers-dialog) and [Hotkeys](hotkeys.md). The Hotkeys tab also sets what the shoulder
buttons do on consoles without them ([Shoulder buttons](controls.md#shoulder-buttons-on-consoles-without-them)).

### Rewind settings

Settings > [Speed and rewind](settings-window.md#speed-and-rewind): **Rewind
speed** (1×, 2×, 4×, 8×) and **Rewind history length** (30 s to 10 min); **Save states keep rewind history** is on the
[Saves and states](settings-window.md#saves-and-states) page. Android: ☰ > **Settings…** > **Speed and rewind** (and **Saves and states** for the history in states). See [Speed](speed.md#rewind).

### NTSC adjust

Settings > [Video](settings-window.md#video) (NES): the **NTSC hue**, **saturation**, **brightness**, **contrast** and
**gamma** of the generated NTSC palette and the NES's composite video signal, with the **NTSC palette preview** under
them: the 64 colours as the sliders make them, redrawn as one moves (the NTSC adjust dialog of the Palette menu, and its
strip of colours, is gone). The Android Settings screen has them on its Video page.

### Tilt controls

**Emulation > Game Boy > Tilt controls…**: the keys for tilting, the controller stick, "Full tilt (g)" and "Mouse
travel for full tilt (px)". See [Controls](controls.md#tilt-and-camera).

### Vs. System DIP switches

**Emulation > Vs. System DIP switches…** (Vs. System games only). The window title reminds you of the coin keys: "Vs. DIP
switches (F2/F3 = coin 1/2, F4 = service)". Eight numbered check boxes, 1 to 8, are the cabinet's DIP switches;
**OK** applies them.

### Video options and Render movie to video

Settings > [Recording](settings-window.md#recording) and **File > Render movie to
video…** (a dialog with the same picture, size, quality and sound choices). See [Recording](recording.md).

### RetroAchievements login

**Tools > RetroAchievements > Log in…**: the "RetroAchievements login" dialog, with Username and Password. "Your password
is sent once to retroachievements.org to get a login token; only the token is saved." See
[RetroAchievements](achievements.md).

### Netplay host and join

**Netplay > Host game…** and **Netplay > Join game…**. See [Netplay](netplay.md).

### Plugin platform settings

A page of the Settings window for each plugin platform ([Plugin platforms](settings-window.md#plugin-platforms)), built from the settings the plugin declares (check boxes, lists, numbers).
See the [SDK guide](../sdk.md).

### Plugins

Settings > [Plugins](settings-window.md#plugins): switch plugins on or off (applies at the
next start), open the plugins folder.

### Library

The Library window's folder button holds the library settings: the folder, **Show library when BeamRacer starts without
a game**, and box art; its **View ▾** button holds **Group versions of a game** and **Preferred regions** (also in
Settings > Library and folders). See [The library](library.md). The library scan also finds BIOS files for the BIOS settings' **From
library** choice ([Firmware](firmware.md#bios-files-in-the-library)).

### Auto states

Settings > [Saves and states](settings-window.md#saves-and-states) (desktop; **File > Auto states** lists the states) and ☰ > **Settings…** > **Saves and states** (Android): **Save a state when the game closes** (on),
**Resume when a game opens** (Ask, Always, Never; default Ask) and **Autosave every** (Off, 1, 2, 5, 10 minutes; default 5).
See [Auto states](saves-and-states.md#auto-states).

### Tool windows

- **Lua Script Window**: toolbar toggles **Auto-reload** ("Restart the script when its file changes on disk (an external
  editor saved it)") and **Overlay in screenshots** ("Burn the script's drawing into screenshots"). See the
  [Lua manual](../lua/index.md).
- **TAS editor > Options**: Pause at the end of the input log, Re-sync the emulation after editing the past
  (auto-restore), Greenzone memory (128 MB to 2048 MB, default 512 MB), Autosave (Off, every 1, 2, 5 or 10 minutes; default
  2). See the [tool tutorials](../tools/index.md).
- **RAM Search**: Signed, BCD, Hex, Include PRG-RAM ($6000).

## Android screens

### Android Settings screen

☰ > **Settings…**: the desktop's Settings pages (Video, Video output, On-screen display, Sound, Speed and rewind,
Enhancements, Input, each system, Firmware, Saves and states, Recording, Library and folders, Achievements, VR, Debugging,
Interface) with the rows the Android app has, a search field, **Reset this page**, **Cancel** and **Done**. What used to be
the Display screen is its Video and Video output pages. Every row and its choices are in
[The Settings screen](menus-android.md#the-settings-screen).

### Android controller setup

☰ > **Input** > **Controllers, buttons & hotkeys…**: tabs **Players**, **Buttons**, **Hotkeys**. See
[Controls](controls.md#android-controller-setup).

### Android netplay screen

☰ > **Movie & netplay** > **Netplay…**. See [Netplay](netplay.md).

### Other Android dialogs

The RetroAchievements login, **Cheats…**, **RAM search…**, **Lua script…** and **Debugger / viewers…** open their own
screens from the menu. The NTSC palette's knobs and the Vs. System DIP switches are rows of the Settings screen (Video, NES).

Next: [The Settings window](settings-window.md)
