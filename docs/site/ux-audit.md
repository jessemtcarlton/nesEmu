# Menus and settings: an audit and a proposal

[All platforms](index.md)

Written on 2026-12-28 after this report: "some of the menus are clunky to navigate and it's hard to try different options
since they close immediately. Who decided that display settings should be a separate page, and the others should be menus?
Has anyone audited those decisions?"

The findings below describe the apps before any change; the plan's steps 1 to 5 and the cleanup after them are done ([Step 1
done](#step-1-done), [Step 2 done](#step-2-done), [Step 3 done](#step-3-done), [Step 4 done](#step-4-done), [Step 5
done](#step-5-done), [Cleanup done](#cleanup-done)). The data behind it is
[`data/ux/inventory.json`](data/ux/inventory.json): one entry per setting or action in the three apps (the Windows app
`src/NesEmu`, the cross-platform Avalonia app `src/BeamRacer.Avalonia`, the Android app `src/NesAndroid`).

## Short answer

Nobody decided. There was never a plan for where settings go:

- **Display settings became a window by accident of timing.** It was added on 2026-12-13 (commit ab0949b, "Display
  options: aspect, integer scaling, overscan crop, filters...") because overscan crop needs four number boxes and the CRT
  look needs sliders, which a menu cannot hold. It has since grown to 28 rows (`DisplaySettingsModel.Rows`), including the
  input display's look, which is not a display setting.
- **Everything else became a menu item because each feature was built by its own job**, and the quickest way to add a
  setting to the Windows app is one more `ToolStripMenuItem` in `MainForm.<Feature>.cs`. The Windows menu code now makes
  about 345 menu items (counted as `new ToolStripMenuItem(` in `MainForm*.cs`, `BatteryMenu.cs` and `PaletteUi.cs`), spread
  over 40 partial files.
- **The Avalonia app copied the Windows menus** item by item (`AppMenus*.cs`, about 225 `MenuNode`s, "round 5 audit" in
  docs/AVALONIA.md was a parity check against Windows, not a design review).
- **Android grew its own design**, a single scrolling panel ("Pit stop", `MainActivity.Menu.cs`) of about 180 rows, which
  happens to avoid the worst problem: its rows do not close the panel.
- The manual says it outright: "There is no separate "options" window: every setting is reachable from the menus."
  ([Settings](manual/settings.md)).

No audit of these choices has been made before this page.

## How the audit was done

- The menus were read from the code: `MainForm.BuildMenu` and its partial files, `AppMenus*.cs` with `MenuBuilder.cs`,
  `MainActivity.Menu.cs` with the files it calls, and the shared models in `src/BeamRacer.Host` (`DisplaySettingsModel`,
  `SystemMenusModel`, `MediaMenuModel`, `KeyboardMenuModel`). The manual's [Desktop menus](manual/menus-desktop.md) and
  [Android menu](manual/menus-android.md) pages, which list every item, were checked against the code where they disagree.
- No app was run for this audit. The Display settings picture is [the manual's](img/manual/display-settings.png).
- **Steps** count what you click or tap to reach a control from the game window: the menu name, each submenu, the item. A
  row in a window counts the window's menu item as well. On Android: ☰, the section tab, the row.
- **Closes** means choosing the item closes the menu. Every desktop menu item does: neither desktop app sets `AutoClose`,
  cancels `ToolStripDropDown.Closing` or sets `StaysOpenOnClick` anywhere (searched in `src/NesEmu` and
  `src/BeamRacer.Avalonia`). The Android panel stays open for its toggles, choices, steppers and drop-downs; it closes only
  for rows wrapped in `Leave(...)` (they open a screen or a file picker) and for loading a state.

One entry is one setting or action: a radio list such as Filter is one entry, not five. That gives 176 entries: 164 in
the Windows app, 149 in Avalonia, 143 on Android.

## Findings

### 1. Settings people try out close the menu on every click

Of the Windows app's 94 settings (switches, choices and values), **88 sit in menus that close on each click**. The settings
that people try one after another, comparing the picture or the sound, are among them:

| What you compare | Where (Windows) | Steps per try | Closes |
|---|---|---|---|
| NES palette (10 choices) | View > Palette > (choice) | 3 | yes |
| Filter (5) | View > Filter > (choice) | 3 | yes |
| Video signal (4) | View > Video signal > (choice) | 3 | yes |
| TV frame (9) | View > TV frame > (choice) | 3 | yes |
| Handheld shell colour (7) | View > TV frame > Handheld games > Shell colour > (choice) | 5 | yes |
| Aspect ratio (3) | View > Aspect ratio > (choice) | 3 | yes |
| Sound: stereo or mono | Emulation > Sound > (choice) | 3 | yes |
| Speed (6) | Emulation > Speed > (choice) | 3 | yes |
| Run-ahead (5) | Emulation > Run-ahead > (choice) | 3 | yes |
| Overclock CPU (4) | Emulation > <system> > Overclock CPU > (choice) | 4 | yes |
| Remove sprite limit, colour correction | Emulation > <system> > (switch) | 3 | yes |
| Layers (each layer, In front, options) | View > Layers > (switch) | 3 | yes |
| Input display corner (4) | View > On-screen display > Input display look > Corner > (choice) | 5 | yes |

Trying all ten NES palettes takes 30 clicks, and the menu covers part of the picture each time it opens. The same choices
in Display settings take one click each and show at once, which is why that window feels better: it is the only place in
the desktop apps where you can try options.

On average a Windows setting is 3.2 steps away, and 30 of the 94 need 4 or more.

### 2. Display settings is half a settings window

- It holds 28 rows, and 12 of them are also View menu items (aspect, video signal, filter, integer scaling, rotation, CRT
  mounting, TV frame, glass, handheld frame, shell, backlight, blend fields). The menu and the window change the same
  setting under different names ("Monitor on its side" in the menu, "CRT mounting" in the window).
- It has things that are not display settings (the input display's mode, corner, size and opacity; the players are only in
  the menu) and lacks things that are (the NES palette and NTSC adjust, the renderer and sync, HDR, CRT curvature, scale,
  the Game Boy's colour correction, which sits in Emulation > Game Boy).
- Its menu caption, "Display settings (overscan, scanlines, Game Boy colours)…", names three of its 28 rows. Android's is
  "Display… (aspect, filter, renderer)".
- Desktop: OK and Cancel, with Cancel putting everything back. Android: Reset to defaults and Done, no Cancel. Neither has
  both.
- The Windows dialog is modal (`ShowDialog`), so the menus and hotkeys wait while it is open. Whether the game keeps running
  behind it was not checked (unverified).
- The manual's picture of it is older than the video signal and TV knob rows.

### 3. Duplicates and things in the wrong menu

22 entries have a second home, and 78 differ between the apps (the `duplicates` and `differs` fields of the data). The
ones that cost people time:

- **Sound is two radio items under Emulation.** Pitch correction is under Emulation > Speed; the Mega Drive's two sound
  filters are under Emulation > Mega Drive. **No app has a volume or mute setting** (searched for "Volume" in the three
  apps' menu code: only the Chip Studio, Lua and the Android keyboard's opacity have one).
- **Slowdown is fixed in two places under two names**: the NES's "Reduce slowdown" in Emulation > Speed, every other
  console's "Overclock CPU (reduce slowdown)" in its own system menu.
- **Remove sprite limit** is in View > Layers and in each console's Emulation submenu (the same setting).
- **Picture settings under Emulation**: 3-D glasses, Virtual Boy display, Game Boy colour correction.
- **Accuracy under View**: Emulate OAM corruption (Windows: View; Avalonia: Emulation; Android: Display).
- **Paths and library settings scattered**: the Game & Watch artwork folder in Emulation, the No-Intro DAT folder in
  Netplay, the sync folder in File > Battery Save, the library folder behind a button in the Library window, box art on
  Android next to the sync folder.
- **Settings in Help**: Help > Plugins… switches plugins on and off.
- **The FDS BIOS** is in the Disk menu (Windows), the Media menu and Emulation (Avalonia), and the Game section (Android).
- **The TAS editor** is in File > Movie and in Tools (Windows).
- **The input display's look** is in View > On-screen display > Input display look and in Display settings.

### 4. Deep nesting

- 5 steps: View > TV frame > Handheld games > Shell colour > (colour); View > On-screen display > Input display look >
  Corner / Size / Opacity / Players > (choice); Input > Autofire / autohold (TAS) > Autohold > Player 1 > (button).
- 4 steps: every BIOS choice (Emulation > Sega CD > BIOS > ...), every system's region and model, Overclock CPU, Rewind
  speed and length, fast-forward speed, frameskip, the Game Boy webcam device.
- With no game loaded the Emulation menu shows 19 system submenus at once; while a game runs, every other system's items
  are hidden, so a setting can be found only while that system's game runs or with no game at all.

### 5. One thing, several names

The house rule is "A thing has one label everywhere" (docs/STYLE.md, "One name"). Departures found:

| Thing | Names |
|---|---|
| Open a game | Open ROM… (Windows, Android), Open game… (Avalonia) |
| The recent list | Recent ROMs (Windows), Recent games (Avalonia) |
| Choose NES devices by the game | Choose devices by the game (Windows, Android), Auto-select devices for known games (Avalonia) |
| Aspect | Aspect ratio (Windows, dialogs), Aspect (Avalonia View menu) |
| Rewind on / off | Rewind (hold Backspace), Rewind (hold the rewind key), Rewind enabled |
| Slowdown mark | Flash a red mark when the emulation slows down or drops time, Slowdown indicator |
| Read-only playback | Read-only, Read-only (playback never records over the movie), Read-only playback |
| Display window | Display settings (overscan, scanlines, Game Boy colours)…, Display… (aspect, filter, renderer) |
| CRT on its side | Monitor on its side, CRT mounting: On its side |
| Fast-forward | Toggle fast-forward, Fast forward |
| Picking a BIOS | Set gba_bios.bin… (desktop), Import gba_bios.bin… (Android); Automatic / Auto |
| Controllers | Controllers, buttons & hotkeys… (desktop), Controllers / remap… (Android) |
| Blend fields | Blend alternate fields (as seen on a CRT), Composite: blend alternate fields (CRT look) |

### 6. The choices differ between the apps

- Speed: Windows 25, 50, 75, 100, 200 % and Unlimited; Avalonia adds 150 and 300 %; Android has 125, 150 and 300 % and no
  Unlimited.
- Fast-forward speed: 2x, 3x, 4x, 8x, Unlimited on the desktop; 2x, 3x, 4x, Max on Android.
- Frameskip: Auto and 0 to 9 on the desktop, Auto and 0 to 3 on Android.
- Input display players: Player 1 to Player 5 on the desktop; Player 1, Players 1-2, All on Android.
- Overscan presets: three on the desktop, two on Android.
- Missing from Avalonia (no item found in `AppMenus*.cs` or `DisplaySettingsModel`): window scale, NES palette, .pal files
  and NTSC adjust, Reduce slowdown, CRT curvature (docs/AVALONIA.md says it is in Display settings; it is not), HDR, VR,
  Screenshot (filtered), Frame rewind as a menu item, notifications, plugin platform settings.
- Missing from Android: power cycle, frame rewind, autofire / autohold, the TAS editor, Screenshot (filtered), unlock sound,
  notifications, the No-Intro DATs, plugins.

### 7. Hotkeys cover play, not settings

The 57 desktop hotkeys (`enum Hotkey` in `src/BeamRacer.Host/InputMap.cs`) cover pausing, speed toggles, states, slots,
screenshots, the disk side, movies, the on-screen display, keyboard capture and layers 1 to 8. None changes the filter, the
video signal, the palette, the TV frame, the scale, the aspect, the volume (there is none), rewind on / off, run-ahead or the
speed in steps, and none opens Display settings. Android has 14 hotkey actions (`HotkeyAction`), none for settings.

### 8. Hard to discover

- System settings are hidden while another system's game runs, and all 19 show with no game: neither state says where a
  setting will be.
- Settings that restart the game (region, model, BIOS, memory) and settings that apply at once sit side by side in the same
  submenus; only the manual says which is which.
- The Android manual page has no Pokémon Mini section, though the app has one (`MainActivity.Consoles.cs`); the desktop
  page's Emulation table leaves out Pokémon Mini, Game & Watch, Commodore, MSX, FM Towns and Atari (they have sections
  further down).
- Two shared models exist but are not shared: `SystemMenusModel` says it is "the same in the Windows app and the
  cross-platform app", but only Avalonia uses it; the Windows app still has its own copy in `MainForm.Consoles.cs` and the
  others (docs/AVALONIA.md says so too). Android uses neither `SystemMenusModel` nor `DisplaySettingsModel`.

## The inventory

Each cell: the path, then the steps, then "closes" when choosing it closes the menu. "-": the app does not have it. A
control in a window is in [brackets]. "Applies": at once, restarts the game, or at the next start. The full data, with the
proposed place of every entry, is in [`data/ux/inventory.json`](data/ux/inventory.json).

| Setting or action | Kind | Systems | Windows | Avalonia | Android | Applies | Limits | Duplicated / differs |
|---|---|---|---|---|---|---|---|---|
| Open game | file | all | File > Open ROM… (2, closes) | File > Open game… (2, closes) | ☰ > Game > Open ROM… (3, closes) | at once | - | Named Open ROM… (Windows, Android) and Open game… (Avalonia). |
| Open an Atari computer cartridge | file | Atari 8-bit | - | File > Open an Atari computer cartridge (.rom / .bin)… (2, closes) | - | at once | - | Avalonia only. |
| Patch (open with, apply, remove, remembered) | file | all | File > Patch > Apply patch… (3, closes) | File > Patch > Apply patch… (3, closes) | ☰ > Game > Patch (IPS / UPS / BPS) > Apply patch… (4, closes) | at once | - | Android shows Play as with each remembered patch. |
| Library | window | all | File > Library… (2, closes) | File > Library… (2, closes) | ☰ > Game > Library… (3, closes) | at once | - | - |
| Recent games | action | all | File > Recent ROMs > (game) (3, closes) | File > Recent games > (game) (3, closes) | - | at once | - | Recent ROMs (Windows) and Recent games (Avalonia); Android has the library's Recent view instead. |
| Close game | action | all | File > Close game (2, closes) | File > Close game (2, closes) | ☰ > Game > Close game (3, closes) | at once | - | - |
| Exit | action | all | File > Exit (2, closes) | File > Exit (2, closes) | ☰ > Game > Quit BeamRacer… (TV only) (3) | at once | - | - |
| Save state | action | all | File > Save State (2, closes) | File > Save state (2, closes) | ☰ > Save / load state > Save to slot N (3) | at once | netplay (Android: not available during netplay) | - |
| Load state | action | all | File > Load State (2, closes) | File > Load state (2, closes) | ☰ > Save / load state > Load slot N (3) | at once | hardcore mode | - |
| State slot | choice among 10 | all | File > State Slot > Slot n (3, closes) | File > State slot > Slot n (3, closes) | ☰ > Save / load state > (slot card) (3) | at once | - | - |
| Load an auto state | action | all | File > Auto states > Load Auto (on close) (3, closes) | File > Auto states > Load … (3, closes) | ☰ > Save / load state > (auto state card) (3) | at once | hardcore mode | - |
| Save a state when the game closes | toggle | all | File > Auto states > Save a state when the game closes (3, closes) | File > Auto states > Save a state when the game closes (3, closes) | ☰ > Save / load state > Save a state when the game closes (3) | at once | - | - |
| Resume when a game opens | choice among 3 | all | File > Auto states > Resume when a game opens > (choice) (4, closes) | File > Auto states > Resume when a game opens > (choice) (4, closes) | ☰ > Save / load state > Resume when a game opens (3) | at once | - | - |
| Autosave every | choice among 5 | all | File > Auto states > Autosave every > (choice) (4, closes) | File > Auto states > Autosave every > (choice) (4, closes) | ☰ > Save / load state > Autosave every (3) | at once | - | - |
| Export battery save | file | all | File > Battery Save > Export… (3, closes) | File > Battery Save > Export… (3, closes) | ☰ > Game > Export battery save… (3, closes) | at once | - | - |
| Import battery save | file | all | File > Battery Save > Import… (3, closes) | File > Battery Save > Import… (3, closes) | ☰ > Game > Import battery save… (3, closes) | resets the game | - | - |
| Export / import all saves (.zip) | file | all | - | - | ☰ > Game > Export all saves (.zip)… (3, closes) | at once | - | Android only. |
| Open saves folder | action | all | File > Battery Save > Open saves folder (3, closes) | File > Battery Save > Open saves folder (3, closes) | - | at once | - | - |
| Sync folder | file | all | File > Battery Save > Sync folder… (3, closes) | File > Battery Save > Sync folder… (3, closes) | ☰ > Sync & box art > Choose sync folder… (3, closes) | at once | - | - |
| Sync now | action | all | File > Battery Save > Sync now (3, closes) | File > Battery Save > Sync now (3, closes) | ☰ > Sync & box art > Sync now (3) | at once | - | - |
| Stop syncing | action | all | File > Battery Save > Stop syncing (3, closes) | File > Battery Save > Stop syncing (3, closes) | ☰ > Sync & box art > Stop syncing (3) | at once | - | - |
| Record a movie (from power on / from now) | file | all | File > Movie > Record from power on… (3, closes) | File > Movie > Record from power on… (3, closes) | ☰ > Movie & netplay > Record from power on… (3, closes) | at once | netplay | - |
| Play a movie | file | all | File > Movie > Play (.nesmov / FCEUX .fm2 / BizHawk .bk2)… (3, closes) | File > Movie > Play (.nesmov / FCEUX .fm2 / BizHawk .bk2)… (3, closes) | ☰ > Movie & netplay > Play (.nesmov / .fm2)… (3, closes) | at once | netplay, hardcore mode | Android: Play movie… on systems other than the NES. |
| Play from start | action | all | File > Movie > Play from start (3, closes) | File > Movie > Play from start (3, closes) | - | at once | - | - |
| Stop movie | action | all | File > Movie > Stop (3, closes) | File > Movie > Stop (3, closes) | ☰ > Movie & netplay > Stop (3) | at once | - | - |
| Read-only playback | toggle | all | File > Movie > Read-only (3, closes) | File > Movie > Read-only (playback never records over the movie) (3, closes) | ☰ > Movie & netplay > Read-only playback (3) | at once | - | Three captions for one setting. |
| Export last movie (.fm2 / .bk2) | file | all | File > Movie > Export last movie as FCEUX .fm2… (3, closes) | File > Movie > Export last movie as FCEUX .fm2… (3, closes) | ☰ > Movie & netplay > Export last movie as .fm2 (NES)… (3, closes) | at once | - | No .bk2 export in Avalonia or Android. |
| TAS editor | window | NES | Tools > TAS Editor… (2, closes) | Tools > TAS editor… (2, closes) | - | at once | hardcore mode | File > Movie > TAS Editor… (Windows); Not on Android. |
| Screenshot | action | all | File > Screenshot (2, closes) | File > Screenshot (2, closes) | ☰ > Game > Screenshot (3, closes) | at once | - | - |
| Screenshot (as displayed) | action | all | File > Screenshot (filtered) (2, closes) | - | - | at once | - | No menu item in Avalonia; its Screenshot (filtered) hotkey takes a plain screenshot (AppCommands.cs). |
| Open screenshots folder | action | all | File > Open screenshots folder (2, closes) | File > Open screenshots folder (2, closes) | - | at once | - | - |
| Record video / stop | action | all | File > Record video… (2, closes) | File > Record video… (2, closes) | ☰ > Video recording > Record video (3) | at once | - | - |
| Render movie to video | window | all | File > Render movie to video… (2, closes) | File > Render movie to video… (2, closes) | - | at once | - | - |
| Video recording: picture (raw / as displayed) | choice among 2 | all | File > Video options > Raw pixels (3, closes) | File > Video options > Raw pixels (3, closes) | ☰ > Video recording > Picture (3) | at once | - | - |
| Video recording: size | choice among 4 | all | File > Video options > Size 2x (3, closes) | File > Video options > Size 2x (3, closes) | ☰ > Video recording > Size (3) | at once | - | - |
| Video recording: quality | choice among 4 | all | File > Video options > Quality: Good (3, closes) | File > Video options > Quality: Good (3, closes) | ☰ > Video recording > Quality (3) | at once | - | - |
| Video recording: record sound | toggle | all | File > Video options > Record sound (3, closes) | File > Video options > Record sound (3, closes) | ☰ > Video recording > Record sound (3) | at once | - | - |
| Open videos folder | action | all | File > Open videos folder (2, closes) | File > Open videos folder (2, closes) | - | at once | - | - |
| Pause / resume | action | all | Emulation > Pause / Resume (2, closes) | Emulation > Pause (2, closes) | ☰ > Game > Pause (3) | at once | - | Android: also ☰ > TAS tools > Pause; Windows changes the caption; Avalonia ticks the item. |
| Pause while the menu is open | toggle | all | - | - | ☰ > Pause while menu is open (2) | at once | - | Android only. |
| Reset | action | all | Emulation > Reset (2, closes) | Emulation > Reset (2, closes) | ☰ > Game > Reset (3) | at once | - | - |
| Power cycle | action | all | Emulation > Power cycle (2, closes) | Emulation > Power cycle (2, closes) | - | at once | - | Not on Android. |
| Frame advance | action | all | Emulation > Frame advance (2, closes) | Emulation > Frame advance (2, closes) | ☰ > TAS tools > Frame advance (3) | at once | hardcore mode | - |
| Frame rewind (step back one frame) | action | all | Emulation > Frame rewind (step back one frame) (2, closes) | - | - | at once | hardcore mode | Windows only in the menus. |
| Pause / frame-advance bar on screen | toggle | all | - | - | ☰ > TAS tools > Pause / frame-advance bar on screen (3) | at once | - | Android only. |
| Insert coin (Vs.) | action | NES (Vs. System) | - | - | ☰ > Game > Insert coin (Vs.) (3) | at once | - | A hotkey only on the desktop. |
| Vs. System DIP switches | window | NES (Vs. System) | Emulation > Vs. System DIP switches… (2, closes) | Emulation > Vs. System DIP switches > (switch n) (3, closes) | ☰ > Game > Vs. System DIP switches… (3, closes) | at once | - | A dialog on Windows and Android; eight tick items in Avalonia. |
| Game speed | choice among 6 | all | Emulation > Speed > (25% … Unlimited) (3, closes) | Emulation > Speed > (25% … Unlimited) (3, closes) | ☰ > Speed & audio > Game speed (3) | at once | below 100% in hardcore mode | Windows 25/50/75/100/200/Unlimited; Avalonia 25/50/75/100/150/200/300/Unlimited; Android 25/50/75/100/125/150/200/300. |
| Toggle fast-forward | action | all | Emulation > Speed > Toggle fast-forward (3, closes) | Emulation > Fast forward (2, closes) | - | at once | - | Fast-forward / Fast forward; under Speed on Windows, at the top on Avalonia. |
| Toggle slow motion | action | all | Emulation > Speed > Toggle slow motion (3, closes) | Emulation > Slow motion (2, closes) | - | at once | hardcore mode | - |
| Fast-forward speed | choice among 5 | all | Emulation > Speed > Fast-forward speed > (choice) (4, closes) | Emulation > Speed > Fast-forward speed > (choice) (4, closes) | ☰ > Speed & audio > Fast-forward speed (hold) (3) | at once | - | Android: 2x, 3x, 4x, Max (no 8x). |
| Frameskip | choice among 11 | all | Emulation > Speed > Frameskip > (choice) (4, closes) | Emulation > Speed > Frameskip > (choice) (4, closes) | ☰ > Speed & audio > Frameskip (3) | at once | - | Android: Auto, 0-3; desktop Auto, 0-9. |
| Hold key = fast-forward (label) | status | all | Emulation > Speed > Hold Tab = fast-forward (3, closes) | - | - | at once | - | A label in a menu on Windows only. |
| Pitch-corrected audio at non-1x speed | toggle | all | Emulation > Speed > Pitch-corrected audio at non-1x speed (3, closes) | Emulation > Speed > Pitch-corrected audio at non-1x speed (3, closes) | ☰ > Speed & audio > Pitch-corrected audio at non-1x speed (3) | at once | - | - |
| Run 50 Hz games at 60 Hz | toggle | all | Emulation > Speed > Run 50 Hz games at 60 Hz (3, closes) | Emulation > Run 50 Hz games at 60 Hz (2, closes) | ☰ > Speed & audio > Run 50 Hz games at 60 Hz (3) | at once | netplay guest (set by the host) | Under Speed on Windows, at the top of Emulation on Avalonia. |
| Reduce slowdown (NES) | choice among 5 | NES | Emulation > Speed > Reduce slowdown > (choice) (4, closes) | - | ☰ > Speed & audio > Reduce slowdown (NES) (3) | at once | hardcore mode | The same idea as each system's Overclock CPU (reduce slowdown), which sits in that system's menu; No menu item in Avalonia (the setting is read from settings.json). |
| Run-ahead | choice among 5 | all | Emulation > Run-ahead > (choice) (3, closes) | Emulation > Run-ahead > (choice) (3, closes) | ☰ > Speed & audio > Run-ahead (frames) (3) | at once | netplay (unverified); off while the debugger is open | - |
| Rewind on / off | toggle | all | Emulation > Rewind (hold Backspace) (2, closes) | Emulation > Rewind (hold the rewind key) (2, closes) | ☰ > Speed & audio > Rewind enabled (3) | at once | hardcore mode | Three captions. |
| Rewind speed | choice among 4 | all | Emulation > Rewind settings > Speed > (choice) (4, closes) | Emulation > Rewind settings > Speed > (choice) (4, closes) | ☰ > Speed & audio > Rewind speed (3) | at once | - | - |
| Rewind history length | choice among 5 | all | Emulation > Rewind settings > History length > (choice) (4, closes) | Emulation > Rewind settings > History length > (choice) (4, closes) | ☰ > Speed & audio > Rewind length (3) | at once | - | - |
| Save states keep rewind history | toggle | all | Emulation > Rewind settings > Save states keep rewind history (3, closes) | Emulation > Rewind settings > Save states keep rewind history (3, closes) | ☰ > Speed & audio > Save states keep rewind history (3) | at once | - | - |
| Sound: stereo / mono | choice among 2 | all | Emulation > Sound > Stereo (3, closes) | Emulation > Sound > Stereo (3, closes) | ☰ > Speed & audio > Sound (3) | at once | - | - |
| Volume and mute | value | all | - | - | - | - | - | None of the three apps has a volume or mute setting (searched for Volume in the three apps' menus). |
| Low-pass filter (Model 1 sound) | toggle | Mega Drive, 32X, Sega CD | Emulation > Mega Drive / Genesis > Low-pass filter (Model 1 sound) (3, closes) | Emulation > Mega Drive / Genesis > Low-pass filter (Model 1 sound) (3, closes) | ☰ > Mega Drive / Genesis > Low-pass filter (Model 1 sound) (3) | at once | - | - |
| Ladder effect (Model 1 FM) | toggle | Mega Drive, 32X, Sega CD | Emulation > Mega Drive / Genesis > Ladder effect (Model 1 FM) (3, closes) | Emulation > Mega Drive / Genesis > Ladder effect (Model 1 FM) (3, closes) | ☰ > Mega Drive / Genesis > Ladder effect (Model 1 FM) (3) | at once | - | - |
| Window scale | choice among 5 | all | View > Scale > (1x-5x) (3, closes) | - | - | at once | - | No window scale item in Avalonia; Android fills the screen. |
| Fullscreen | toggle | all | View > Fullscreen (2, closes) | View > Fullscreen (2, closes) | - | at once | - | - |
| Integer scaling | toggle | all | View > Integer scaling (2, closes) | View > Integer scaling (2, closes) | ☰ > Display > Display… > [Integer scaling] (4) | at once | - | View > Display settings… > [Integer scaling] (Windows, Avalonia) |
| Aspect ratio | choice among 3 | all | View > Aspect ratio > (choice) (3, closes) | View > Aspect > (choice) (3, closes) | ☰ > Display > Display… > [Aspect ratio] (4) | at once | - | View > Display settings… > [Aspect ratio]; Aspect ratio / Aspect. |
| Video signal | choice among 4 | all | View > Video signal > (choice) (3, closes) | View > Video signal > (choice) (3, closes) | ☰ > Display > Display… > [Video signal (with any filter)] (4) | at once | - | View > Display settings… > [Video signal] |
| Blend alternate fields | toggle | all | View > Video signal > Blend alternate fields (as seen on a CRT) (3, closes) | View > Display settings… > [Blend alternate fields] (3) | ☰ > Display > Display… > [Composite: blend alternate fields (CRT look)] (4) | at once | - | View > Display settings… > [Blend alternate fields] (Windows); No menu item in Avalonia; a different caption on Android. |
| TV tint, colour, sharpness | value | all | View > Display settings… > [TV tint] (3) | View > Display settings… > [TV tint] (3) | ☰ > Display > Display… > [TV tint] (4) | at once | - | - |
| Filter | choice among 5 | all | View > Filter > (choice) (3, closes) | View > Filter > (choice) (3, closes) | ☰ > Display > Display… > [Filter] (4) | at once | - | View > Display settings… > [Filter] |
| CRT: curved screen | toggle | all | View > Filter > CRT: curved screen (Direct3D) (3, closes) | - | ☰ > Display > Display… > [CRT: curved screen (OpenGL)] (4) | at once | - | No control in Avalonia: docs/AVALONIA.md says it is in Display settings, but DisplaySettingsModel has no curvature row and AppMenus has no item; the renderer reads the setting. |
| Scanline darkness | value | all | View > Display settings… > [Scanline darkness] (3) | View > Display settings… > [Scanline darkness] (3) | ☰ > Display > Display… > [Scanline darkness] (4) | at once | - | - |
| CRT glow (bloom) | value | all | View > Display settings… > [CRT glow (bloom)] (3) | View > Display settings… > [CRT glow (bloom)] (3) | ☰ > Display > Display… > [CRT glow (bloom)] (4) | at once | - | - |
| CRT mask strength and type | value | all | View > Display settings… > [CRT mask strength] (3) | View > Display settings… > [CRT mask strength] (3) | ☰ > Display > Display… > [CRT phosphor mask strength] (4) | at once | - | Mask strength / CRT phosphor mask strength. |
| Rotation | choice among 4 | all | View > Rotation > (choice) (3, closes) | View > Display settings… > [Rotation] (3) | ☰ > Display > Display… > [Rotation] (4) | at once | - | View > Display settings… > [Rotation] (Windows) |
| CRT mounting (monitor on its side) | toggle | all | View > Rotation > Monitor on its side (3, closes) | View > Display settings… > [CRT mounting] (3) | ☰ > Display > Display… > [CRT mounting] (4) | at once | - | View > Display settings… > [CRT mounting] (Windows); Monitor on its side (menu) / CRT mounting (dialogs). |
| Overscan crop | value | all | View > Display settings… > [Overscan crop] (3) | View > Display settings… > [Overscan crop] (3) | ☰ > Display > Display… > [Overscan crop] (4) | at once | - | Android has two presets (no 8 on all sides). |
| TV frame | choice among 9 | all | View > TV frame > (choice) (3, closes) | View > TV frame > (choice) (3, closes) | ☰ > Display > Display… > [TV frame (with any filter)] (4) | at once | - | View > Display settings… > [TV frame] |
| Glass over the picture | toggle | all | View > TV frame > Glass over the picture (3, closes) | View > TV frame > Glass over the picture (3, closes) | ☰ > Display > Display… > [Frame: glass over the picture] (4) | at once | - | View > Display settings… > [Glass over the picture] |
| Handheld games' frame | choice among 6 | Game Boy, Color, Advance | View > TV frame > Handheld games > (choice) (4, closes) | View > TV frame > Handheld games > (choice) (4, closes) | ☰ > Display > Display… > [Handheld games' frame] (4) | at once | - | View > Display settings… > [Handheld games' frame] |
| Handheld shell colour | choice among 7 | Game Boy, Color, Advance | View > TV frame > Handheld games > Shell colour > (choice) (5, closes) | View > TV frame > Handheld games > Shell colour > (choice) (5, closes) | ☰ > Display > Display… > [Handheld shell] (4) | at once | - | View > Display settings… > [Handheld shell] |
| Backlit screen (handhelds) | toggle | Game Boy, Color, Advance | View > TV frame > Handheld games > Backlit screen (4, closes) | View > TV frame > Handheld games > Backlit screen (4, closes) | ☰ > Display > Display… > [Handheld: backlit screen] (4) | at once | - | View > Display settings… > [Backlit screen] |
| Game Boy colours | choice among 2 | Game Boy | View > Display settings… > [Game Boy colours] (3) | View > Game Boy colours > (choice) (3, closes) | ☰ > Display > Display… > [Game Boy colours] (4) | at once | - | View > Display settings… > [Game Boy colours] (Avalonia: also the View menu) |
| Colour correction (LCD colours) | toggle | Game Boy Color, GBA | Emulation > Game Boy > Colour correction (LCD colours) (3, closes) | Emulation > Game Boy > Colour correction (LCD colours) (3, closes) | ☰ > Game Boy > Colour correction (LCD colours) (3) | at once | - | GBA menu too; A colour setting in the Emulation menu while Game Boy colours is in Display settings. |
| NES palette | choice among 10 | NES | View > Palette > (choice) (3, closes) | - | ☰ > Display > Palette (3) | at once | - | No palette menu found in Avalonia. |
| Load .pal file | file | NES | View > Palette > Load .pal file… (3, closes) | - | ☰ > Display > Load .pal file… (3, closes) | at once | - | - |
| NTSC adjust (hue, saturation, brightness, contrast, gamma) | window | NES | View > Palette > NTSC adjust… (3, closes) | - | ☰ > Display > NTSC adjust… (3, closes) | at once | - | - |
| Display settings window | window | all | View > Display settings (overscan, scanlines, Game Boy colours)… (2, closes) | View > Display settings (overscan, scanlines, Game Boy colours)… (2, closes) | ☰ > Display > Display… (aspect, filter, renderer) (3, closes) | at once | - | View > On-screen display > Input display look > Display settings… (Windows); Android's screen has Reset to defaults and Done, no Cancel; the desktop has OK and Cancel, no reset. |
| Renderer | choice among 2 | all | View > Renderer > (Direct3D 11 / GDI) (3, closes) | View > Renderer > (GPU shaders / CPU filters) (3, closes) | ☰ > Display > Display… > [Renderer] (4) | at once | - | - |
| Sync (pacing) | choice among 4 | all | View > Renderer > Sync: … (3, closes) | View > Renderer > (sync choice) (3, closes) | ☰ > Display > Display… > [Lock to display refresh] (4) | at once | - | Four choices on Windows; one switch on Android. |
| HDR output and brightness | choice among 2 | all | View > Renderer > HDR displays: … (3, closes) | - | - | at once | - | Windows only. |
| Flash a red mark when the emulation slows down | toggle | all | View > Renderer > Flash a red mark when the emulation slows down or drops time (3, closes) | View > Slowdown indicator (2, closes) | ☰ > Display > Flash a red mark when the emulation slows down or drops time (3) | at once | - | Slowdown indicator (Avalonia). |
| Show FPS | toggle | all | View > Show FPS (2, closes) | View > Show FPS (2, closes) | ☰ > Display > Show FPS (3) | at once | - | - |
| Keep clear of camera cutout & rounded corners | toggle | all | - | - | ☰ > Display > Keep clear of camera cutout & rounded corners (3) | at once | - | Android only. |
| On-screen display: frame counter, lag counter, input display, rerecord count, movie mode | toggle | all | View > On-screen display > (item) (3, closes) | View > On-screen display > (item) (3, closes) | ☰ > TAS tools > (toggle) (3) | at once | - | - |
| Input display look (mode, corner, size, opacity, players) | choice | all | View > On-screen display > Input display look > Corner > (choice) (5, closes) | View > On-screen display > Input display look > Corner > (choice) (5, closes) | ☰ > TAS tools > Input display corner (3) | at once | - | View > Display settings… > [Input display corner] (mode, corner, size, opacity; players only in the menu); Android players: Player 1, Players 1-2, All; desktop Player 1 ... Player 5. |
| Layers (show / hide, in front, priority options, reset) | toggle | all | View > Layers > (layer) (3, closes) | View > Layers > (layer) (3, closes) | ☰ > Layers > (switch) (3) | at once | netplay, hardcore mode, movies | - |
| Remove sprite limit (less flicker) | toggle | all | View > Layers > Remove sprite limit (less flicker) (3, closes) | View > Layers > Remove sprite limit (less flicker) (3, closes) | ☰ > Layers > Remove sprite limit (less flicker) (3) | at once | netplay, movies | Emulation > <system> > Remove sprite limit (each console), Android each system's section |
| Emulate OAM corruption | toggle | NES | View > Emulate OAM corruption (hardware-accurate sprite glitches) (2, closes) | Emulation > NES: emulate OAM corruption (2, closes) | ☰ > Display > Emulate OAM corruption (accurate sprite glitches) (3) | at once | - | View (Windows), Emulation (Avalonia), Display (Android). |
| HD pack (use, load, forget, folder) | toggle | NES | View > HD pack > Use HD pack (3, closes) | View > HD pack > Use HD pack (3, closes) | ☰ > Display > Use HD pack (3) | at once | - | - |
| VR headset (start / end) | action | all | View > VR headset (2, closes) | - | ☰ > Cardboard & 3-D > Cardboard view (3) | at once | - | Windows OpenXR; Android Cardboard; none in Avalonia. |
| VR settings | window | all | View > VR settings… (2, closes) | - | ☰ > Cardboard & 3-D > Cardboard viewer… (3, closes) | at once | - | - |
| Recenter VR view | action | all | View > Recenter VR view (2, closes) | - | - | at once | - | - |
| 3-D glasses games | choice among 5 | NES, Master System | Emulation > 3-D glasses > (choice) (3, closes) | Emulation > 3-D glasses > (choice) (3, closes) | ☰ > Cardboard & 3-D > 3-D glasses games (3) | at once | - | A picture setting under Emulation on the desktop. |
| Red / blue 3-D pictures in Cardboard | choice among 3 | all | - | - | ☰ > Cardboard & 3-D > Red / blue 3-D pictures in Cardboard (3) | at once | - | - |
| Controllers, buttons & hotkeys | window | all | Input > Controllers, buttons & hotkeys… (2, closes) | Input > Controllers, buttons & hotkeys… (2, closes) | ☰ > Input > Controllers / remap… (3, closes) | at once | - | Controllers / remap… on Android. |
| NES ports 1 and 2 | choice among 5 | NES | Input > Port 1 > (device) (3, closes) | Input > Port 1 > (device) (3, closes) | ☰ > Input > Port 1 (3) | at once | - | - |
| Expansion port (Famicom) | choice among 5 | NES | Input > Expansion port (Famicom) > (device) (3, closes) | Input > Expansion port (Famicom) > (device) (3, closes) | ☰ > Input > Expansion port (3) | at once | - | - |
| Four Score (4 players) | toggle | NES | Input > Four Score (4 players, NES) (2, closes) | Input > Four Score (4 players, NES) (2, closes) | ☰ > Input > Four Score (4 players) (3) | at once | - | - |
| Choose devices by the game | toggle | NES | Input > Choose devices by the game (2, closes) | Input > Auto-select devices for known games (2, closes) | ☰ > Input > Choose devices by the game (3) | at once | - | Two captions. |
| Turbo rate | choice among 4 | all | Input > Turbo rate > (choice) (3, closes) | Input > Turbo rate > (choice) (3, closes) | ☰ > Input > Turbo rate (3) | at once | - | Android: a stepper. |
| Autofire / autohold (TAS) | toggle | all | Input > Autofire / autohold (TAS) > Autohold > Player 1 > A (5, closes) | Input > Autofire / autohold (TAS) > Autohold > Player 1 > A (5, closes) | - | at once | - | Not on Android. |
| Microphone (Famicom) | action | NES | Input > Microphone: hold M (label) (2, closes) | - | ☰ > Input > Microphone button (Famicom) (3) | at once | - | A label on Windows; an on-screen button switch on Android. |
| Touch d-pad (8-way / 4-way) | choice among 2 | all | - | - | ☰ > Input > Touch d-pad (3) | at once | - | Android only. |
| Show turbo buttons | toggle | all | - | - | ☰ > Input > Show turbo buttons (3) | at once | - | Android only. |
| Keyboard capture | toggle | computers | Input > Keyboard capture (2, closes) | Input > Keyboard capture (2, closes) | ☰ > Keyboard & media > On-screen keyboard (3) | at once | - | - |
| Type characters (symbolic keyboard) | toggle | computers | Input > Type characters (symbolic keyboard) (2, closes) | Input > Type characters (symbolic keyboard) (2, closes) | - | at once | - | - |
| Paste text / stop typing | action | computers | Input > Paste text into the machine (2, closes) | Input > Paste text into the machine (2, closes) | ☰ > Keyboard & media > Paste text (3) | at once | - | - |
| On-screen keyboard opacity | value | computers | - | - | ☰ > Keyboard & media > Keyboard opacity (3) | at once | - | Android only. |
| Family BASIC keyboard mode and tape | toggle | NES | Input > Family BASIC keyboard mode (2, closes) | Input > Family BASIC keyboard mode (2, closes) | - | at once | - | - |
| Media (disks, tapes, cartridges, CD: insert, next, eject, write protect, revert) | action | computers, Sega CD | Media > (drive) > (image) (3, closes) | Media > (drive) > (image) (3, closes) | ☰ > Keyboard & media > (drive) (3) | at once | netplay guest; movies | - |
| FDS disk sides (eject, insert, switch) | action | NES (FDS) | Disk > Insert disk 1 side A (2, closes) | Media > Insert disk 1 side A (2, closes) | ☰ > Game > FDS disk (3) | at once | - | Disk menu (Windows), Media menu (Avalonia), Game section (Android). |
| FDS BIOS | choice among 4 | NES (FDS) | Disk > FDS BIOS > (choice) (3, closes) | Media > FDS BIOS > (choice) (3, closes) | ☰ > Game > FDS BIOS (3) | next disk game | - | Avalonia: also Emulation > FDS BIOS; Disk (Windows), Media and Emulation (Avalonia), Game (Android). |
| NES console revision: CPU, PPU, region, suggested revisions | choice among 7 | NES | Emulation > Console revision > CPU > (choice) (4, closes) | Emulation > Console revision > CPU > (choice) (4, closes) | ☰ > NES console revision > CPU (3) | restarts the game | - | - |
| Game Boy model | choice among 3 | Game Boy, Color | Emulation > Game Boy > (model) (3, closes) | Emulation > Game Boy > (model) (3, closes) | ☰ > Game Boy > Model (3) | restarts the game | - | - |
| Game Boy start-up and boot ROMs | file | Game Boy, Color | Emulation > Game Boy > Original Game Boy boot ROM… (3, closes) | Emulation > Game Boy > Original Game Boy boot ROM… (3, closes) | ☰ > Game Boy > Original Game Boy boot ROM… (3, closes) | restarts the game | - | Android also has Forget the original boot ROMs. |
| Game Boy Camera source | choice among 3 | Game Boy | Emulation > Game Boy > Camera > (source) (4, closes) | Emulation > Game Boy: camera and tilt > (source) (3, closes) | ☰ > Game Boy > Camera sees (3) | at once | - | Webcam device list on the desktop, front / back camera on Android. |
| Tilt controls and level | window | Game Boy | Emulation > Game Boy > Tilt controls… (3, closes) | Emulation > Game Boy: camera and tilt > (tilt) (3, closes) | ☰ > Game Boy > Set current position as level (3, closes) | at once | - | Android has Tilt sensitivity; the desktop has a Tilt controls dialog. |
| Super NES video standard | choice among 3 | Super NES | Emulation > Super NES > (choice) (3, closes) | Emulation > Super NES > (choice) (3, closes) | ☰ > Super NES > Video standard (3) | restarts the game | - | - |
| GBA BIOS | choice among 4 | GBA | Emulation > Game Boy Advance > BIOS > (choice) (4, closes) | Emulation > Game Boy Advance > BIOS > (choice) (4, closes) | ☰ > Game Boy Advance > BIOS (3) | restarts the game | - | Set gba_bios.bin… (desktop) / Import gba_bios.bin… (Android). |
| Master System / Game Gear: video, region, FM unit, Light Phaser | choice among 3 | SG-1000, Master System, Game Gear | Emulation > Master System / Game Gear > Video standard > (choice) (4, closes) | Emulation > Master System / Game Gear > Video standard > (choice) (4, closes) | ☰ > Master System / Game Gear > Video standard (3) | restarts the game | - | Light Phaser on port 1: desktop only. |
| Virtual Boy display | choice among 4 | Virtual Boy | Emulation > Virtual Boy > Display > (choice) (4, closes) | Emulation > Virtual Boy > Display > (choice) (4, closes) | ☰ > Virtual Boy > Display (3) | at once | - | A picture setting under Emulation. |
| Pokémon Mini BIOS and rumble | choice among 4 | Pokémon Mini | Emulation > Pokémon Mini > BIOS > (choice) (4, closes) | Emulation > Pokémon Mini > BIOS > (choice) (4, closes) | ☰ > Pokémon Mini > BIOS (3) | restarts the game | - | The manual's Android menu page has no Pokémon Mini section, though the app has one (MainActivity.Consoles.cs). |
| Game & Watch artwork folder | file | Game & Watch | Emulation > Game & Watch > Artwork folder… (3, closes) | Emulation > Game & Watch: artwork folder… (2, closes) | - | next start of the game | - | A path in the Emulation menu; Avalonia flattens it into Emulation. |
| Mega Drive console and six-button pads | choice among 4 | Mega Drive, 32X, Sega CD | Emulation > Mega Drive / Genesis > Console > (choice) (4, closes) | Emulation > Mega Drive / Genesis > Console > (choice) (4, closes) | ☰ > Mega Drive / Genesis > Console (3) | restarts the game | - | - |
| PC Engine console, multitap, six-button pads | choice among 3 | PC Engine, SuperGrafx, PC Engine CD | Emulation > PC Engine / TurboGrafx-16 > Console > (choice) (4, closes) | Emulation > PC Engine / TurboGrafx-16 > Console > (choice) (4, closes) | ☰ > PC Engine / TurboGrafx-16 > Console (3) | restarts the game | - | - |
| 32X BIOS | choice among 4 | 32X | Emulation > 32X > BIOS > (choice) (4, closes) | Emulation > 32X > BIOS > (choice) (4, closes) | ☰ > 32X > BIOS (3) | restarts the game | - | Avalonia picks the three files one at a time. |
| Sega CD BIOS | choice among 4 | Sega CD | Emulation > Sega CD > BIOS > (choice) (4, closes) | Emulation > Sega CD > BIOS > (choice) (4, closes) | ☰ > Sega CD / Mega-CD > BIOS (3) | restarts the game | - | - |
| Sega CD RAM cartridge | choice among 5 | Sega CD | Emulation > Sega CD > RAM cartridge > (choice) (4, closes) | Emulation > Sega CD > RAM cartridge > (choice) (4, closes) | ☰ > Sega CD / Mega-CD > RAM cartridge (3) | restarts the game | - | - |
| Commodore: video, firmware, SID, VIC-20 memory, border, joystick port | choice among 2 | VIC-20, C64 | Emulation > Commodore > C64 SID > (choice) (4, closes) | Emulation > Commodore > C64 SID > (choice) (4, closes) | ☰ > Commodore VIC-20 / 64 > C64 SID (3) | restarts the game | netplay (Android) | Android lacks Forget the original ROMs. |
| MSX: machine, region, video, BIOS, FM unit, mouse | choice among 3 | MSX, MSX2 | Emulation > MSX / MSX2 > Machine > (choice) (4, closes) | Emulation > MSX / MSX2 > Machine > (choice) (4, closes) | ☰ > MSX / MSX2 > Machine (3) | restarts the game | netplay (Android) | - |
| FM Towns firmware and mouse | choice among 3 | FM Towns | Emulation > FM Towns > Firmware > (choice) (4, closes) | Emulation > FM Towns > Firmware > (choice) (4, closes) | ☰ > FM Towns > Firmware (3) | next game | - | - |
| Atari computers: model, video, OS | choice among 3 | Atari 8-bit | Emulation > Atari computers > Model > (choice) (4, closes) | Emulation > Atari computers (400 / 800 / XL / XE) > Model > (choice) (4, closes) | ☰ > Atari 400 / 800 / XL / XE > Model (3) | restarts the game | netplay (Android) | - |
| Overclock CPU (reduce slowdown) | choice among 4 | every console but the NES | Emulation > <system> > Overclock CPU (reduce slowdown) > (choice) (4, closes) | Emulation > <system> > Overclock CPU (reduce slowdown; off in hardcore mode) > (choice) (4, closes) | ☰ > <system> > Overclock CPU (reduce slowdown) (3) | at once | hardcore mode, netplay, movies | The NES's Emulation > Speed > Reduce slowdown |
| Plugin platform settings | window | plugin platforms | Emulation > Platforms > <platform> settings… (3, closes) | - | - | restarts the game | - | Windows only (docs/AVALONIA.md). |
| Plugins window (switch on / off) | window | all | Help > Plugins… (2, closes) | Help > Plugins… (2, closes) | - | next start | - | Settings in the Help menu; none on Android. |
| Cheats | window | NES | Tools > Cheats… (2, closes) | Tools > Cheats… (2, closes) | ☰ > Game > Cheats… (3, closes) | at once | hardcore mode | - |
| RAM search | window | all | Tools > RAM Search… (2, closes) | Tools > RAM search… (2, closes) | ☰ > Game > RAM search… (3, closes) | at once | hardcore mode | - |
| Lua script window | window | all | Tools > Lua Script Window… (2, closes) | Tools > Lua Script Window… (2, closes) | ☰ > Game > Lua script… (3, closes) | at once | hardcore mode | - |
| Chip studio | window | all | Tools > Chip Studio… (2, closes) | Tools > Chip Studio… (2, closes) | ☰ > Debugger and viewers > Chip studio… (3, closes) | at once | - | - |
| Debugger | window | many | Debug > Debugger… (2, closes) | Debug > Debugger… (2, closes) | ☰ > Debugger and viewers > Debugger / viewers… (3, closes) | at once | hardcore mode, netplay | Android: tabs of one Debug screen. |
| Code/Data Logger | window | NES | Debug > Code/Data Logger… (2, closes) | Debug > Code/Data Logger… (2, closes) | ☰ > Debugger and viewers > Debugger / viewers… (3, closes) | at once | hardcore mode, netplay | Android: tabs of one Debug screen. |
| Memory, pattern, nametable, CPU / PPU status, audio viewers | window | many | Debug > Memory Viewer (2, closes) | Debug > Memory viewer (2, closes) | ☰ > Debugger and viewers > Debugger / viewers… (3, closes) | at once | hardcore mode (memory viewer, muting) | Android: tabs of one Debug screen. |
| Chip debugger | window | many | Debug > Chip Debugger (2, closes) | Debug > Chip Debugger (2, closes) | ☰ > Debugger and viewers > Debugger / viewers… (3, closes) | at once | - | Android: tabs of one Debug screen. |
| IDE debug server and GDB server | toggle | all | Debug > IDE debug server (2, closes) | Debug > IDE debug server (2, closes) | - | at once | hardcore mode, netplay | - |
| Strict hardware mode | toggle | all | Debug > Strict hardware mode (2, closes) | Debug > Strict hardware mode (2, closes) | ☰ > Debugger and viewers > Debugger / viewers… > [Strict] (4) | at once | hardcore mode, netplay | - |
| Run / restart / stop a Lua script | action | all | - | Tools > Run a Lua script… (2, closes) | - | at once | hardcore mode | Avalonia only. |
| TAS editor options | choice | NES | Tools > TAS Editor… > Options > (item) (4, closes) | - | - | at once | - | - |
| RetroAchievements log in / out / switch user | window | all | Tools > RetroAchievements > Log in… (3, closes) | Tools > RetroAchievements > Log in… (3, closes) | ☰ > RetroAchievements > Log in… (3, closes) | at once | - | - |
| Hardcore mode | toggle | all | Tools > RetroAchievements > Hardcore mode (3, closes) | Tools > RetroAchievements > Hardcore mode (3, closes) | ☰ > RetroAchievements > Hardcore mode (3) | restarts the game | - | - |
| Unlock sound | toggle | all | Tools > RetroAchievements > Unlock sound (3, closes) | Tools > RetroAchievements > Unlock sound (3, closes) | - | at once | - | Not on Android. |
| Achievement notifications | choice among 3 | all | Tools > RetroAchievements > Notifications > (choice) (4, closes) | - | - | at once | - | Windows only. |
| Achievements & leaderboards | window | all | Tools > RetroAchievements > Achievements & leaderboards… (3, closes) | Tools > RetroAchievements > Achievements & leaderboards… (3, closes) | ☰ > RetroAchievements > Achievements… (3, closes) | at once | - | - |
| Profile and game page on RetroAchievements.org | action | all | Tools > RetroAchievements > Your profile on RetroAchievements.org (3, closes) | Tools > RetroAchievements > Your profile on RetroAchievements.org (3, closes) | ☰ > RetroAchievements > Profile (web) (3) | at once | - | - |
| Netplay host / join / disconnect | window | all | Netplay > Host game… (2, closes) | Netplay > Host game… (2, closes) | ☰ > Movie & netplay > Netplay… (3, closes) | at once | - | One Netplay screen on Android. |
| Netplay session speed | choice among 8 | all | Netplay > Session speed > (choice) (3, closes) | Netplay > Session speed > (choice) (3, closes) | ☰ > Speed & audio > Netplay session speed (host) (3) | at once | host only; below 100% with a hardcore player | In Speed & audio on Android, in the Netplay menu on the desktop. |
| Netplay statistics | window | all | Netplay > Statistics… (2, closes) | Netplay > Statistics… (2, closes) | - | at once | - | - |
| Allow sending games to players (host) | toggle | all | Netplay > Allow sending games to players (host) (2, closes) | Netplay > Allow sending games to players (host) (2, closes) | - | at once | - | - |
| Game names from No-Intro DATs | file | all | Netplay > Game names from No-Intro DATs… (2, closes) | Netplay > Game names from No-Intro DATs… (2, closes) | - | at once | - | A library naming setting in the Netplay menu. |
| Library folder, show library at start, box art | file | all | File > Library… > [folder button] (3) | File > Library… > [folder button] (unverified) (3) | ☰ > Sync & box art > Box art in the library (downloads covers) (3, closes) | at once | - | Box art: a library setting on the desktop, beside the sync folder on Android. |
| BeamRacer help | window | all | Help > BeamRacer Help… (2, closes) | Help > BeamRacer help… (2, closes) | ☰ > Help & about > BeamRacer help… (3, closes) | at once | - | - |
| Licences | window | all | Help > Licences… (2, closes) | Help > Licences… (2, closes) | ☰ > Help & about > Licences… (3, closes) | at once | - | - |
| About BeamRacer | window | all | Help > About BeamRacer… (2, closes) | Help > About BeamRacer (2, closes) | ☰ > Help & about > About BeamRacer… (3, closes) | at once | - | Avalonia shows a status line, not a window. |

## Proposal

### What stays in the menus

Menus keep what you do while playing and the switches you flip during a game. Choosing one of these should still close
the menu, as now:

- **File**: Open game, Library, Recent games, Close game, Save state, Load state, State slot, the auto states' Load items,
  Battery save (Export, Import, Open saves folder, Sync now), Movie (record, play, play from start, stop, read-only, export,
  render to video), Screenshot, Screenshot (as displayed), Record video, the screenshots and videos folders, **Settings…**
  (new, Ctrl+,), Exit.
- **Emulation**: Pause, Reset, Power cycle, Frame advance, Frame rewind, Fast-forward, Slow motion, Speed, Rewind on / off,
  Insert coin, and one **<running system> settings…** item that opens the Settings window at that system's page (in place
  of the 19 submenus).
- **Media**: the drives, disks, sides, tapes and CDs (the Windows Disk menu folds into it, as in Avalonia).
- **View**: Fullscreen, Scale, Filter, Video signal, TV frame, NES palette (quick picks), Show FPS, On-screen display,
  Layers, VR headset, Recenter VR view, **Picture settings…** (opens Settings at Video).
- **Input**: Controllers…, the NES ports and expansion port (quick picks), Autofire / autohold, keyboard capture, typing,
  paste, Family BASIC.
- **Tools**, **Debug**, **Netplay** (Host, Join, Disconnect, Session speed, Statistics), **Help**: as now, without the
  settings listed below.

**These lists stay open on click** (a tick moves, the menu stays), so you can try each choice and watch the game: View >
Filter, Video signal, TV frame, Aspect ratio, Scale, NES palette, On-screen display, Layers; Input > Autofire / autohold;
File > State slot; Avalonia's Vs. System DIP switches. Esc or a click outside closes them. In WinForms this is
`ToolStripDropDown.Closing` cancelled when `CloseReason` is `ItemClicked` on an item marked to stay; in Avalonia
`MenuItem.StaysOpenOnClick` (in Avalonia 11; to confirm on 11.3.24). Android's panel already behaves this way.

### One Settings window

One window, **Settings**, with a list of pages on the left and the page on the right, opened by File > Settings… (Ctrl+,),
by each menu's "... settings…" item at its page, and from the Android panel. It replaces Display settings, Rewind
settings, Video options, Auto states' settings, the Controllers dialog (as the Input page), Help > Plugins… and the
plugin platform settings windows.

| Page | What it holds |
|---|---|
| Video | scale, aspect, integer scaling, rotation, CRT mounting, overscan crop, video signal and TV knobs, blend fields, filter, scanline darkness, CRT glow, mask, curvature, TV frame, glass, handheld frame, shell, backlight, NES palette with the NTSC adjust sliders and .pal files, Game Boy colours, 3-D glasses, Virtual Boy display, camera cutout (Android) |
| Video output | renderer, sync, HDR, (Android) lock to refresh |
| On-screen display | Show FPS, slowdown mark, frame and lag counters, input display and its look, rerecord count, movie mode, the TAS bar (Android) |
| Sound | volume and mute (new), stereo or mono, pitch correction, and links to the Mega Drive's filters |
| Speed and rewind | game speed, fast-forward speed, frameskip, run 50 Hz games at 60 Hz, run-ahead, rewind on / off, speed and length |
| Enhancements | every system's Remove sprite limit, Overclock CPU (with the NES's Reduce slowdown, one name for both) and colour correction, in one table by system |
| Input | the Controllers dialog's Players, Buttons and Hotkeys tabs; turbo rate; NES devices; computer keyboards; touch controls (Android) |
| One page per system | NES (console revision, FDS BIOS, Vs. System DIP switches, OAM corruption, HD pack), Game Boy, Super NES, GBA, Master System / Game Gear, Virtual Boy, Pokémon Mini, Game & Watch, Mega Drive, PC Engine, 32X, Sega CD, Commodore, MSX, FM Towns, Atari computers, each plugin platform |
| Firmware | every BIOS choice in one table, with what was found, and the Set / Forget buttons (the system pages show their own row too) |
| Saves and states | auto states, save states keep rewind history, the sync folder, all saves as a zip (Android) |
| Recording | video picture, size, quality, sound |
| Library and folders | library folder, show library at start, box art, No-Intro DATs, Game & Watch artwork folder, screenshots / videos / saves / HD packs folders |
| Achievements | log in, hardcore mode, unlock sound, notifications |
| Netplay | allow sending games to players |
| VR | VR settings (Windows), Cardboard viewer and red / blue 3-D (Android) |
| Debugging | IDE and GDB servers, strict hardware mode |
| Plugins | the Plugins window's list |
| Interface | pause while the menu is open (Android) |

How it behaves:

- **Every system's page is always there**, whatever runs, so a setting has one place. The running system's page is first
  and marked "(running)".
- **Live with Cancel, as Display settings does now**: a change shows at once; **Cancel** (and Esc) puts everything on every
  page back; **OK** keeps it; **Reset this page** sets the page's defaults. Android gets the same three (its Display screen
  today has Reset and Done only).
- **Settings that need a new console** (region, model, BIOS, memory, pads) say "Restarts the game." beside the row and are
  applied together on OK: one restart for several changes, where today each click restarts.
- **Not modal**: the game keeps running and hotkeys keep working while the window is open, so a change can be judged
  while playing.
- **Greyed rows say why**, with the house wording ("Off in hardcore mode.", "Off in netplay.", "Off while a movie plays or
  records.", "Set by the host."), as the menus do now.
- **A search box** over the page list finds a row by its words (the help window's search code can be reused).
- **New hotkeys** (unbound by default unless noted): next / previous filter, video signal, NES palette and TV frame (each
  shows the new name on screen for a moment), speed up / down, mute (M is taken by the microphone, so unbound), volume up /
  down, rewind on / off, Show FPS, Settings (Ctrl+,).

### Android

The panel keeps its play-time sections (Game, Save / load state, Layers, Keyboard & media, Movie & netplay, TAS tools,
Speed quick row) and gains a **Settings…** row at the top. Settings opens a screen with the same pages as the desktop:
the Display screen becomes its Video and Video output pages, the system sections (Game Boy ... Atari) move to the system
pages, Speed & audio splits into Speed and rewind and Sound, Sync & box art into Saves and states and Library and folders.
The `Choice`, `Toggle`, `Dropdown` and `Stepper` helpers it already has draw the rows; on a TV the page list is the first
focus column. `MenuScope.cs` keeps scoping the panel, and the settings screen shows every system.

### Where every entry goes

"Now" is the Windows path (or the first app that has it). The `proposed` field of each entry in the data says the same.

| Setting or action | Now (Windows) | Proposed |
|---|---|---|
| Open game | File > Open ROM… | File > Open game… |
| Open an Atari computer cartridge | File > Open an Atari computer cartridge (.rom / .bin)… | File > Open game… (the file type decides) |
| Patch (open with, apply, remove, remembered) | File > Patch > Apply patch… | File > Patch (unchanged) |
| Library | File > Library… | File > Library… |
| Recent games | File > Recent ROMs > (game) | File > Recent games |
| Close game | File > Close game | File > Close game |
| Exit | File > Exit | File > Exit |
| Save state | File > Save State | File > Save state |
| Load state | File > Load State | File > Load state |
| State slot | File > State Slot > Slot n | File > State slot (stays open: thumbnails) |
| Load an auto state | File > Auto states > Load Auto (on close) | File > Auto states > Load … |
| Save a state when the game closes | File > Auto states > Save a state when the game closes | Settings > Saves and states |
| Resume when a game opens | File > Auto states > Resume when a game opens > (choice) | Settings > Saves and states |
| Autosave every | File > Auto states > Autosave every > (choice) | Settings > Saves and states |
| Export battery save | File > Battery Save > Export… | File > Battery save > Export… |
| Import battery save | File > Battery Save > Import… | File > Battery save > Import… |
| Export / import all saves (.zip) | ☰ > Game > Export all saves (.zip)… | Settings > Saves and states |
| Open saves folder | File > Battery Save > Open saves folder | File > Battery save > Open saves folder |
| Sync folder | File > Battery Save > Sync folder… | Settings > Saves and states |
| Sync now | File > Battery Save > Sync now | File > Battery save > Sync now (and a button in Settings > Saves and states) |
| Stop syncing | File > Battery Save > Stop syncing | Settings > Saves and states |
| Record a movie (from power on / from now) | File > Movie > Record from power on… | File > Movie > Record… |
| Play a movie | File > Movie > Play (.nesmov / FCEUX .fm2 / BizHawk .bk2)… | File > Movie > Play… |
| Play from start | File > Movie > Play from start | File > Movie > Play from start |
| Stop movie | File > Movie > Stop | File > Movie > Stop |
| Read-only playback | File > Movie > Read-only | File > Movie > Read-only |
| Export last movie (.fm2 / .bk2) | File > Movie > Export last movie as FCEUX .fm2… | File > Movie > Export… |
| TAS editor | Tools > TAS Editor… | Tools > TAS editor… |
| Screenshot | File > Screenshot | File > Screenshot |
| Screenshot (as displayed) | File > Screenshot (filtered) | File > Screenshot (as displayed) |
| Open screenshots folder | File > Open screenshots folder | File > Open screenshots folder |
| Record video / stop | File > Record video… | File > Record video… |
| Render movie to video | File > Render movie to video… | File > Movie > Render to video… |
| Video recording: picture (raw / as displayed) | File > Video options > Raw pixels | Settings > Recording |
| Video recording: size | File > Video options > Size 2x | Settings > Recording |
| Video recording: quality | File > Video options > Quality: Good | Settings > Recording |
| Video recording: record sound | File > Video options > Record sound | Settings > Recording |
| Open videos folder | File > Open videos folder | File > Open videos folder |
| Pause / resume | Emulation > Pause / Resume | Emulation > Pause |
| Pause while the menu is open | ☰ > Pause while menu is open | Settings > Interface (Android: stays at the top of the panel) |
| Reset | Emulation > Reset | Emulation > Reset |
| Power cycle | Emulation > Power cycle | Emulation > Power cycle |
| Frame advance | Emulation > Frame advance | Emulation > Frame advance |
| Frame rewind (step back one frame) | Emulation > Frame rewind (step back one frame) | Emulation > Frame rewind |
| Pause / frame-advance bar on screen | ☰ > TAS tools > Pause / frame-advance bar on screen | Settings > On-screen display |
| Insert coin (Vs.) | ☰ > Game > Insert coin (Vs.) | Emulation > Insert coin (hotkey stays) |
| Vs. System DIP switches | Emulation > Vs. System DIP switches… | Settings > NES > Vs. System DIP switches |
| Game speed | Emulation > Speed > (25% … Unlimited) | Emulation > Speed (stays) and Settings > Speed and rewind |
| Toggle fast-forward | Emulation > Speed > Toggle fast-forward | Emulation > Fast-forward |
| Toggle slow motion | Emulation > Speed > Toggle slow motion | Emulation > Slow motion |
| Fast-forward speed | Emulation > Speed > Fast-forward speed > (choice) | Settings > Speed and rewind |
| Frameskip | Emulation > Speed > Frameskip > (choice) | Settings > Speed and rewind |
| Hold key = fast-forward (label) | Emulation > Speed > Hold Tab = fast-forward | Settings > Input > Hotkeys (shown there) |
| Pitch-corrected audio at non-1x speed | Emulation > Speed > Pitch-corrected audio at non-1x speed | Settings > Sound |
| Run 50 Hz games at 60 Hz | Emulation > Speed > Run 50 Hz games at 60 Hz | Settings > Speed and rewind |
| Reduce slowdown (NES) | Emulation > Speed > Reduce slowdown > (choice) | Settings > Enhancements (with every system's overclock) |
| Run-ahead | Emulation > Run-ahead > (choice) | Settings > Speed and rewind |
| Rewind on / off | Emulation > Rewind (hold Backspace) | Emulation > Rewind (stays; play-time) and Settings > Speed and rewind |
| Rewind speed | Emulation > Rewind settings > Speed > (choice) | Settings > Speed and rewind |
| Rewind history length | Emulation > Rewind settings > History length > (choice) | Settings > Speed and rewind |
| Save states keep rewind history | Emulation > Rewind settings > Save states keep rewind history | Settings > Saves and states |
| Sound: stereo / mono | Emulation > Sound > Stereo | Settings > Sound |
| Volume and mute | (none) | Settings > Sound (new) and a Mute hotkey (new) |
| Low-pass filter (Model 1 sound) | Emulation > Mega Drive / Genesis > Low-pass filter (Model 1 sound) | Settings > Mega Drive (also listed in Settings > Sound) |
| Ladder effect (Model 1 FM) | Emulation > Mega Drive / Genesis > Ladder effect (Model 1 FM) | Settings > Mega Drive (also listed in Settings > Sound) |
| Window scale | View > Scale > (1x-5x) | View > Scale (stays) and Settings > Video |
| Fullscreen | View > Fullscreen | View > Fullscreen |
| Integer scaling | View > Integer scaling | Settings > Video |
| Aspect ratio | View > Aspect ratio > (choice) | Settings > Video |
| Video signal | View > Video signal > (choice) | Settings > Video |
| Blend alternate fields | View > Video signal > Blend alternate fields (as seen on a CRT) | Settings > Video |
| TV tint, colour, sharpness | View > Display settings… > [TV tint] | Settings > Video |
| Filter | View > Filter > (choice) | Settings > Video (and View > Filter, stays open) |
| CRT: curved screen | View > Filter > CRT: curved screen (Direct3D) | Settings > Video |
| Scanline darkness | View > Display settings… > [Scanline darkness] | Settings > Video |
| CRT glow (bloom) | View > Display settings… > [CRT glow (bloom)] | Settings > Video |
| CRT mask strength and type | View > Display settings… > [CRT mask strength] | Settings > Video |
| Rotation | View > Rotation > (choice) | Settings > Video |
| CRT mounting (monitor on its side) | View > Rotation > Monitor on its side | Settings > Video |
| Overscan crop | View > Display settings… > [Overscan crop] | Settings > Video |
| TV frame | View > TV frame > (choice) | Settings > Video |
| Glass over the picture | View > TV frame > Glass over the picture | Settings > Video |
| Handheld games' frame | View > TV frame > Handheld games > (choice) | Settings > Video |
| Handheld shell colour | View > TV frame > Handheld games > Shell colour > (choice) | Settings > Video |
| Backlit screen (handhelds) | View > TV frame > Handheld games > Backlit screen | Settings > Video |
| Game Boy colours | View > Display settings… > [Game Boy colours] | Settings > Game Boy (and Settings > Video) |
| Colour correction (LCD colours) | Emulation > Game Boy > Colour correction (LCD colours) | Settings > Enhancements (and the system's page) |
| NES palette | View > Palette > (choice) | Settings > Video > NES palette (and View > Palette, stays open) |
| Load .pal file | View > Palette > Load .pal file… | Settings > Video > NES palette |
| NTSC adjust (hue, saturation, brightness, contrast, gamma) | View > Palette > NTSC adjust… | Settings > Video > NES palette (sliders inline) |
| Display settings window | View > Display settings (overscan, scanlines, Game Boy colours)… | Settings > Video |
| Renderer | View > Renderer > (Direct3D 11 / GDI) | Settings > Video output |
| Sync (pacing) | View > Renderer > Sync: … | Settings > Video output |
| HDR output and brightness | View > Renderer > HDR displays: … | Settings > Video output |
| Flash a red mark when the emulation slows down | View > Renderer > Flash a red mark when the emulation slows down or drops time | Settings > On-screen display |
| Show FPS | View > Show FPS | View > Show FPS (stays) and Settings > On-screen display |
| Keep clear of camera cutout & rounded corners | ☰ > Display > Keep clear of camera cutout & rounded corners | Settings > Video |
| On-screen display: frame counter, lag counter, input display, rerecord count, movie mode | View > On-screen display > (item) | View > On-screen display (stays open) and Settings > On-screen display |
| Input display look (mode, corner, size, opacity, players) | View > On-screen display > Input display look > Corner > (choice) | Settings > On-screen display |
| Layers (show / hide, in front, priority options, reset) | View > Layers > (layer) | View > Layers (stays open) |
| Remove sprite limit (less flicker) | View > Layers > Remove sprite limit (less flicker) | Settings > Enhancements (View > Layers keeps a copy) |
| Emulate OAM corruption | View > Emulate OAM corruption (hardware-accurate sprite glitches) | Settings > NES |
| HD pack (use, load, forget, folder) | View > HD pack > Use HD pack | Settings > NES > HD pack |
| VR headset (start / end) | View > VR headset | View > VR headset |
| VR settings | View > VR settings… | Settings > VR |
| Recenter VR view | View > Recenter VR view | View > Recenter VR view |
| 3-D glasses games | Emulation > 3-D glasses > (choice) | Settings > Video > 3-D |
| Red / blue 3-D pictures in Cardboard | ☰ > Cardboard & 3-D > Red / blue 3-D pictures in Cardboard | Settings > VR |
| Controllers, buttons & hotkeys | Input > Controllers, buttons & hotkeys… | Settings > Input (its tabs become the page's tabs) |
| NES ports 1 and 2 | Input > Port 1 > (device) | Settings > Input > NES devices (Input menu keeps a copy) |
| Expansion port (Famicom) | Input > Expansion port (Famicom) > (device) | Settings > Input > NES devices |
| Four Score (4 players) | Input > Four Score (4 players, NES) | Settings > Input > NES devices |
| Choose devices by the game | Input > Choose devices by the game | Settings > Input > NES devices |
| Turbo rate | Input > Turbo rate > (choice) | Settings > Input |
| Autofire / autohold (TAS) | Input > Autofire / autohold (TAS) > Autohold > Player 1 > A | Input > Autofire / autohold (stays open) |
| Microphone (Famicom) | Input > Microphone: hold M (label) | Input > Microphone |
| Touch d-pad (8-way / 4-way) | ☰ > Input > Touch d-pad | Settings > Input |
| Show turbo buttons | ☰ > Input > Show turbo buttons | Settings > Input |
| Keyboard capture | Input > Keyboard capture | Input > Keyboard capture |
| Type characters (symbolic keyboard) | Input > Type characters (symbolic keyboard) | Settings > Input > Computer keyboards |
| Paste text / stop typing | Input > Paste text into the machine | Input > Paste text |
| On-screen keyboard opacity | ☰ > Keyboard & media > Keyboard opacity | Settings > Input > Computer keyboards |
| Family BASIC keyboard mode and tape | Input > Family BASIC keyboard mode | Input > Family BASIC |
| Media (disks, tapes, cartridges, CD: insert, next, eject, write protect, revert) | Media > (drive) > (image) | Media (unchanged) |
| FDS disk sides (eject, insert, switch) | Disk > Insert disk 1 side A | Media > Disk |
| FDS BIOS | Disk > FDS BIOS > (choice) | Settings > NES |
| NES console revision: CPU, PPU, region, suggested revisions | Emulation > Console revision > CPU > (choice) | Settings > NES |
| Game Boy model | Emulation > Game Boy > (model) | Settings > Game Boy |
| Game Boy start-up and boot ROMs | Emulation > Game Boy > Original Game Boy boot ROM… | Settings > Game Boy |
| Game Boy Camera source | Emulation > Game Boy > Camera > (source) | Settings > Game Boy |
| Tilt controls and level | Emulation > Game Boy > Tilt controls… | Settings > Game Boy |
| Super NES video standard | Emulation > Super NES > (choice) | Settings > Super NES |
| GBA BIOS | Emulation > Game Boy Advance > BIOS > (choice) | Settings > Game Boy Advance |
| Master System / Game Gear: video, region, FM unit, Light Phaser | Emulation > Master System / Game Gear > Video standard > (choice) | Settings > Master System / Game Gear |
| Virtual Boy display | Emulation > Virtual Boy > Display > (choice) | Settings > Virtual Boy |
| Pokémon Mini BIOS and rumble | Emulation > Pokémon Mini > BIOS > (choice) | Settings > Pokémon Mini |
| Game & Watch artwork folder | Emulation > Game & Watch > Artwork folder… | Settings > Game & Watch |
| Mega Drive console and six-button pads | Emulation > Mega Drive / Genesis > Console > (choice) | Settings > Mega Drive |
| PC Engine console, multitap, six-button pads | Emulation > PC Engine / TurboGrafx-16 > Console > (choice) | Settings > PC Engine |
| 32X BIOS | Emulation > 32X > BIOS > (choice) | Settings > 32X |
| Sega CD BIOS | Emulation > Sega CD > BIOS > (choice) | Settings > Sega CD |
| Sega CD RAM cartridge | Emulation > Sega CD > RAM cartridge > (choice) | Settings > Sega CD |
| Commodore: video, firmware, SID, VIC-20 memory, border, joystick port | Emulation > Commodore > C64 SID > (choice) | Settings > Commodore |
| MSX: machine, region, video, BIOS, FM unit, mouse | Emulation > MSX / MSX2 > Machine > (choice) | Settings > MSX |
| FM Towns firmware and mouse | Emulation > FM Towns > Firmware > (choice) | Settings > FM Towns |
| Atari computers: model, video, OS | Emulation > Atari computers > Model > (choice) | Settings > Atari computers |
| Overclock CPU (reduce slowdown) | Emulation > <system> > Overclock CPU (reduce slowdown) > (choice) | Settings > Enhancements |
| Plugin platform settings | Emulation > Platforms > <platform> settings… | Settings > Plugins |
| Plugins window (switch on / off) | Help > Plugins… | Settings > Plugins |
| Cheats | Tools > Cheats… | Tools (unchanged) |
| RAM search | Tools > RAM Search… | Tools (unchanged) |
| Lua script window | Tools > Lua Script Window… | Tools (unchanged) |
| Chip studio | Tools > Chip Studio… | Tools (unchanged) |
| Debugger | Debug > Debugger… | Debug (unchanged) |
| Code/Data Logger | Debug > Code/Data Logger… | Debug (unchanged) |
| Memory, pattern, nametable, CPU / PPU status, audio viewers | Debug > Memory Viewer | Debug (unchanged) |
| Chip debugger | Debug > Chip Debugger | Debug (unchanged) |
| IDE debug server and GDB server | Debug > IDE debug server | Settings > Debugging (Debug menu keeps the switch) |
| Strict hardware mode | Debug > Strict hardware mode | Settings > Debugging (Debug menu keeps the switch) |
| Run / restart / stop a Lua script | Tools > Run a Lua script… | Tools > Lua (submenu) |
| TAS editor options | Tools > TAS Editor… > Options > (item) | TAS editor > Options (unchanged) |
| RetroAchievements log in / out / switch user | Tools > RetroAchievements > Log in… | Settings > Achievements |
| Hardcore mode | Tools > RetroAchievements > Hardcore mode | Settings > Achievements (Tools > RetroAchievements keeps the switch) |
| Unlock sound | Tools > RetroAchievements > Unlock sound | Settings > Achievements |
| Achievement notifications | Tools > RetroAchievements > Notifications > (choice) | Settings > Achievements |
| Achievements & leaderboards | Tools > RetroAchievements > Achievements & leaderboards… | Tools > RetroAchievements > Achievements… |
| Profile and game page on RetroAchievements.org | Tools > RetroAchievements > Your profile on RetroAchievements.org | Tools > RetroAchievements (unchanged) |
| Netplay host / join / disconnect | Netplay > Host game… | Netplay (unchanged) |
| Netplay session speed | Netplay > Session speed > (choice) | Netplay > Session speed |
| Netplay statistics | Netplay > Statistics… | Netplay > Statistics… |
| Allow sending games to players (host) | Netplay > Allow sending games to players (host) | Settings > Netplay |
| Game names from No-Intro DATs | Netplay > Game names from No-Intro DATs… | Settings > Library and folders |
| Library folder, show library at start, box art | File > Library… > [folder button] | Settings > Library and folders (the Library window keeps its button) |
| BeamRacer help | Help > BeamRacer Help… | Help > BeamRacer help… |
| Licences | Help > Licences… | Help > Licences… |
| About BeamRacer | Help > About BeamRacer… | Help > About BeamRacer… |

### Migration plan

1. **Quick wins, no new window** (one small change each): the stay-open lists above in both desktop apps; one name for
   each thing in finding 5; volume and mute; the cycle hotkeys; the same speed, fast-forward and frameskip lists in the three
   apps; the manual's missing sections and a new Display settings picture. These answer most of the complaint on their own.
2. **A shared settings model** in `src/BeamRacer.Host`: pages of rows (choice, switch, slider, number, file, button), each
   row with its get / set over `Settings`, its systems, "restarts the game", its limits and the reason when off; a snapshot
   for Cancel. `DisplaySettingsModel.Rows` is already this shape for one page; `SystemMenusModel`'s radio groups turn into
   choice rows. First move the Windows Emulation submenus onto `SystemMenusModel` (docs/AVALONIA.md, milestone 5), so one
   copy feeds both desktop apps. A `NesTest` command checks that every entry of `data/ux/inventory.json` that the proposal
   puts in Settings has exactly one row, that every row round-trips through settings.json, and that Cancel restores.
3. **Avalonia first**: `DisplaySettingsWindow` grows into the Settings window (it already draws the shared rows and reverts
   on Cancel). Its selftest opens every page.
4. **Windows**: the same window over the same model (`DisplayDialog`'s row drawing generalised); View > Display settings…
   opens it at Video. The duplicate menu items go, the quick picks stay.
5. **Android**: the Settings screen from the same model (`DisplayActivity`'s rows generalised); the panel's system sections
   move into it.
6. **Each step updates** the manual pages that name menu paths (about 120 bold menu paths in 42 pages under `docs/site`),
   the help's context topics (each page gets its own), the selftests, and runs `NesTest docsite`.

### Risks

- **Muscle memory**: people who know View > Filter will look there. The quick picks stay where they are; for one release
  the removed items stay as "(moved to Settings > ...)" entries that open the page, then go.
- **The manual and help**: many pages quote menu paths, and the help's context topics follow windows. Each step must
  change them with the code (CLAUDE.md), or the help points to menus that are gone.
- **Selftests**: the desktop selftests walk the menus (`MenuRootsForTest`, the menu description checks,
  `Program.HardcoreMenus.cs`), the Avalonia selftest checks the `MenuNode` tree, and `NesTest androidinputtest` and
  `menuaudit` check the Android panel's scoping. They must learn the Settings window's rows, not just lose the menu items.
- **Hotkeys**: a menu item shows its bound key; a setting moved into the window loses that hint, so the Hotkeys page must
  name the new cycle hotkeys and the menu's quick picks keep showing theirs.
- **Live apply and restarts**: applying region or BIOS changes live would restart the game on every click; they wait for OK,
  which is a new behaviour to explain beside each such row.
- **Netplay, hardcore mode and movies**: every limit the menus enforce (the `blocked` field) must carry over to the rows,
  greyed with the reason, never refused after a click.
- **settings.json**: unchanged; the window reads and writes the same keys, so old files keep working.

## Step 1 done

Approved on 2026-12-28 ("yes, start step 1 of the menu plan") and built the same day. Each entry of the inventory has a
`step1` field saying what changed; its paths are the names after step 1.

- **Lists that stay open on a choice** (finding 1), in both desktop apps: File > State slot; Emulation > Speed, Run-ahead
  and Sound; View > Scale, Aspect ratio, Video signal, Filter, TV frame (with Handheld games and Shell colour), Palette,
  On-screen display (with Input display look) and Layers; Input > Autofire / autohold (TAS); in Avalonia also View > Game
  Boy colours and Emulation > Vs. System DIP switches. The tick moves and the setting applies at once; an item that opens a
  window ("…") still closes the menu. Windows: `src/NesEmu/MenuStaysOpen.cs` cancels the submenu's `Closing` when its
  reason is `ItemClicked` and the item is a choice (no submenu, not a window item, not marked to close); lists made again
  on open (Layers, Autofire) copy their ticks back in place. Avalonia 11.3.24 has `MenuItem.StaysOpenOnClick`: a
  `MenuNode` with `StaysOpen` sets it on its choices (`MenuBuilder.cs`), and the list's ticks are refreshed after the click.
  The Super NES submenu was left alone (another change is adding to it).
- **One name per thing** (finding 5 and the slowdown pair in finding 3): Open game…, Open a game with a patch…, Recent
  games, Choose devices by the game, Aspect ratio, Rewind (hold <key>) on the desktop and Rewind (hold the rewind button)
  on Android, Slowdown indicator (a red mark when the emulation slows down), Read-only playback, Display settings…, CRT
  mounting: on its side (scanlines down the screen), Fast-forward and Slow motion (the hotkeys: Fast-forward on / off, Slow
  motion on / off), Screenshot (as displayed), Set gba_bios.bin… and Set the BIOS file (bios.min)… on Android, Controllers,
  buttons & hotkeys…, Blend alternate fields (as seen on a CRT), CRT mask strength, and Overclock CPU (reduce slowdown)
  for the NES's Reduce slowdown, with the hardcore reason after the label as every other item. The filter, video signal
  and aspect choices have the same names in both desktop apps (`NesCore/Display/DisplayChoices.cs`). The old names are
  listed in `src/BeamRacer.Host/MenuNames.cs`; `NesTest menunames` fails if one comes back in an app's strings or the
  manual, and both desktop selftests walk their menus for them. settings.json keys are unchanged.
- **Volume and mute** (finding 3): Emulation > Sound > Volume (100% to 0% in steps of 10%) and Mute on the desktop,
  Speed & audio > Volume and Mute on Android, saved in the settings (`Volume`, `Muted`; Android preferences `volume`,
  `muted`), applied to the samples the sound device gets only (`NesCore/Audio/MasterVolume.cs`; recordings, states and
  movies are unchanged). Hotkeys Volume up, Volume down and Mute / unmute.
- **Cycle hotkeys** (finding 7): Next / Previous filter, video signal, NES palette and TV frame in the three apps,
  unbound by default. Each names the new choice: in the picture for two seconds on the desktop (a new on-screen message,
  `EmulatorHost.ShowMessage`) and in a toast on Android.
- **The same lists** (finding 6): Speed 25, 50, 75, 100, 150, 200, 300 % and Unlimited; Fast-forward speed 2x, 3x, 4x, 8x
  and Unlimited; Frameskip Auto and 0 to 9, in the three apps (`NesCore/Pacing/SpeedChoices.cs`). Android gained
  Unlimited and lost 125 %. The TV frame lists no longer offer "The platform's own frame", which the settings never kept.
- **The manual** (finding 8): a Pokémon Mini section on the Android page, a Volume and mute section in Sound, the stay-open
  lists in Desktop menus, the new hotkeys in Hotkeys, the new names everywhere, and a new Display settings picture made by
  the Windows selftest.
- **Left for step 2**: no item was removed (none of the duplicates is a pure duplicate without a muscle-memory cost);
  Avalonia still has no NES palette or Scale menu (the palette hotkeys work there); the NES's overclock is still under
  Speed; "There is no separate options window" stays in the Settings page until the Settings window exists.

Tests: the Windows selftest's menu pass (`Program.Menus.cs`) and the Avalonia selftest's (`SelfTest.Menus.cs`) check that
the lists stay open after a choice, apply it and move the tick, that window items and ordinary menu items close the menu,
the names, the volume (in Avalonia on the samples the sound device gets: half at 50%, none muted) and every cycle hotkey's
wrap; `NesTest frontendtest` checks the volume's scaling and the choice lists; `NesTest inputmaptest` checks the new hotkeys
are unbound, named and free of conflicts on both desktop and Android; `NesTest menunames` checks the names.

## Step 2 done

Done 2026-12-29 (branch `settings-model`): the shared model the three Settings windows will draw, and one copy of the
per-system menus.

- **One copy of the Emulation submenus**: the Windows app's console revision, Run-ahead, FDS BIOS (Disk menu), Game Boy,
  Super NES, Game Boy Advance, Master System / Game Gear, Virtual Boy, 3-D glasses, Pokémon Mini, Mega Drive, PC Engine, 32X,
  Sega CD, Commodore, MSX, FM Towns and Atari computers menus, with every system's enhancements, are now made by
  `SystemMenusModel` (`src/BeamRacer.Host`), as the cross-platform app's already were (docs/AVALONIA.md, the old milestone
  5). The texts, ticks, tips and order are the model's, which had the same texts; Run-ahead stays open on a choice as in
  step 1. The Game Boy's camera and tilt items and the Game & Watch menu stay the Windows app's own. Seven `MainForm` files
  went (Consoles, Console, Msx, Commodore, SegaCd, Atari8, RunAhead).
- **The model** (`src/BeamRacer.Host/SettingsModel.cs`, `SettingsModel.Rows.cs`; docs/ARCHITECTURE.md, "The Settings
  window's model"): 33 pages, the table above in its order (Video, Video output, On-screen display, Sound, Speed and rewind,
  Enhancements, Input, a page for each system, Firmware, Saves and states, Recording, Library and folders, Achievements,
  Netplay, VR, Debugging, Plugins, Interface), of rows (choice, switch, slider, number, file, button). Each row has its get
  and set over `Settings` and the host, the systems it applies to, "Restarts the game.", its limits and the reason when it
  is off ("Off in hardcore mode.", "Off in netplay.", "Off while a movie plays or records.", "Set by the host.", or the
  menu's own reason such as "Vs. System games only."), the inventory entry it stands for and the apps that offer it. A
  system page's rows are the Emulation menu's own items (`SettingsMenuItem.Row`), so a choice in the window is the menu's
  click; the picture rows are `DisplaySettingsModel.Rows`. `TakeSnapshot` / `Restore` are Cancel, `Commit` is OK (one
  restart for every change that needs a new console), `ResetPage` is Reset this page, `Search` finds rows by their label,
  description, choices, page and other names (accents and case ignored). The Controllers window, the VR settings, the
  RetroAchievements log-in and the plugins are button rows that open them for now; the rows only Android has are listed
  for its screen to bind by key (Android does not reference `BeamRacer.Host`).
- **Separators** (asked for during this step): one rule for the three apps (`src/BeamRacer.Host/MenuTidy.cs`): among what
  shows, no separator at the start or the end of a menu, none next to another separator or a blank, and no blank at the
  start or the end. It hides, never moves, each time a menu opens and after other systems' items are hidden: the Windows
  app on each drop-down's opening (`MenuTidyHook.cs`), the cross-platform app in `MenuBuilder`, and the Android panel hides
  a section whose rows are all hidden (it has no separators inside a section). Before it, the Windows app ended
  Emulation > Speed and Input with a separator, and doubled one in Input, while a system other than the NES ran (the NES's
  own items around them hide); File > Movie ended with one for a music file.
- **Two fixes found by the checks**: a change to the NES's console revision re-inserted the running game even when it was
  not an NES game (now only an NES game restarts); and a settings.json write that the file system refused for a moment
  (a scanner holding the file, as far as could be seen: unverified) was dropped silently, so a change could be lost; the
  save now tries again three times, 20 ms apart.
- **Left for steps 3 to 5**: the windows themselves; the Android screen must bind the model's keys in its own code (or
  link the model's files) because Android does not reference `BeamRacer.Host`; the netplay, movie and netplay-guest
  reasons are read from the host's state as the menus do, but the checks could only put the host in hardcore mode
  (netplay and movies were not started: unverified there).

Tests: `NesTest settingsmodel` checks the rule, that each of the 112 entries the proposal puts in Settings has exactly one
row, that every row's value goes through settings.json to a new host and back (in both desktop apps' windows), that
Cancel puts back every row (one at a time and all at once, and settings.json), that Reset this page gives a new file's
values, that a row asks for a restart exactly when it says "Restarts the game." (with an NES and a Game Boy game running),
that a greyed row gives a reason (the house wording in hardcore mode) and that the search finds every row by its label and
other names. Both desktop selftests open every menu and submenu for each system and for no game and check the separators;
`NesTest androidinputtest` checks that the panel hides empty sections and `menuaudit` reports a blank section in a dump.

## Step 3 done

Done 2026-12-29 (branch `settings-avalonia`): the cross-platform app's Settings window, with step 6's documentation for it.

- **The window** (`src/BeamRacer.Avalonia/SettingsWindow.cs`, in place of `DisplaySettingsWindow.cs`): the page list on the
  left with a search box over it, the running system's page first and marked "(running)"; the page on the right, each row
  drawn by its kind (a drop-down, a check box, a slider with its value, a number box, a path with Choose… and Clear, a
  button), with its description as the tooltip and a callout beside it: "Restarts the game." or the reason it is greyed.
  Changes apply at once; OK keeps them and restarts the game once for the rows that need it (a note beside OK says one
  waits); Cancel, Esc or closing the window puts every page back (`Restore`); Reset this page sets the page's defaults
  (`ResetPage`). It is not modal and there is one: the game and the hotkeys keep running, the rows follow menu and hotkey
  changes (a refresh every half second), and opening it again brings it to the page asked for. The search shows only the
  pages with a hit, with their counts, marks the hits and says how many were found. F1 opens the page's own heading of the
  new manual page [The Settings window](manual/settings-window.md) (`HelpTopics.SettingsPage`, one heading per page). The
  rows this app applies itself (the on-screen display, the Game Boy camera, hardcore mode, the debug servers, the sync
  folder, the renderer) are applied by `SettingsApp.cs`, the window's `SettingsModel.IApp`; turning hardcore mode on during
  a game with achievements asks first, as the menu does. Two rows of the model are not drawn here: the Display settings
  window (this window replaced it) and the unlock sound (this app has none).
- **The ways in**: File > Settings… (Ctrl+,), one Emulation item named after the running system's page ("NES settings…";
  "System settings…" with no game) in place of the per-system submenus, and View > Picture settings… at Video.
- **The moved items** (Risks: muscle memory): for one release each item that moved stays where it was as "item (moved to
  Settings > page)…", which closes the menu and opens the page: 43 entries in File (the sync folder, the auto state
  settings, Video options), Emulation (Run-ahead, Rewind settings, Sound, Run 50 Hz games at 60 Hz, the speed extras, OAM
  corruption, FDS BIOS and every per-system submenu, each still shown for its systems), Media (FDS BIOS), View (Integer
  scaling, Game Boy colours, Display settings, Renderer, Slowdown indicator, Input display look), Input (Four Score,
  Choose devices by the game, Turbo rate, Type characters), Netplay (sending games, the No-Intro DATs) and Help
  (Plugins). The quick picks stay: State slot, Speed, Filter, Video signal, Aspect ratio, Layers, TV frame, On-screen
  display, the NES ports, Autofire. The separator rule holds in every menu for every system and for no game.
- **Ctrl+,** was the default of the input display's text / diagram hotkey: that default is now Ctrl+Shift+, (in the shared
  `InputMap`, so in all three apps), and Ctrl+, opens Settings. A hotkey list saved before keeps its own binding, and a
  hotkey bound to Ctrl+, wins in the main window, as with F1.
- **A fix found by the checks**: Cancel put strict hardware mode back in the settings but not in the host's debug tools,
  which kept the processor debugger's session open; the app now puts the host back too (`SettingsApp.Changed(null)`; the
  Windows and Android windows need the same).
- **Left out**: the information lines of the old submenus (the rewind history's memory and state size, the NES's running
  revisions, the Super NES's slot B game, the Pokémon Mini's shake key) are not rows of the model, so the window does
  not show them; the "(moved to …)" entries go in a later release; the Windows and Android windows are steps 4 and 5.

Tests: the Avalonia selftest (`SelfTest.Settings.cs`) opens every page of the window and checks every row is drawn and
the page's F1 topic, changes one row on each page through its control (28 rows on 32 pages; video output, Game & Watch,
achievements and plugins have only rows the walk leaves alone: the renderer, sync, a folder, hardcore mode, buttons),
then Cancel puts every value and settings.json back and the host's strict mode with them; a row that restarts says so
and waits for OK; a greyed row shows its reason; the search; Reset this page; a crop preset and the tint; Esc; OK keeps a
change; every moved entry opens its page; the main window opens one window, not modal, at the page asked for, and Ctrl+,
opens it at the running system's page; shots and the tooltip rules. Its menu pass checks the separator rule for every
system and no game, and the help pass opens every page's topic at its heading; `NesTest helptest` checks every page of
the model has its heading.

## Step 4 done

Done 2026-12-29 (branch `settings-windows`): the Windows app's Settings window, over the step 2 model
([The Settings window](manual/settings-window.md)).

- **The window** (`src/NesEmu/SettingsForm.cs`): File > Settings… (Ctrl+,), not modal. The page list on the left with the
  running system's page first and "(running)", a search box over it (the model's `Search`: the pages with a match stay, the
  other rows hide); the page on the right, each row drawn from its kind (drop-down, tick box, slider with its value, number,
  file or folder with Choose… and Clear, button), its description as a tooltip, "Restarts the game." or the reason it is
  greyed under it (a run of rows greyed for one reason, such as the eight Vs. System switches, says it once). Changes are
  live; OK keeps them (one restart for the rows that need it), Cancel, Esc and the close box put every page back (the
  model's snapshot; the host's strict hardware mode too, which the model leaves to the app), Reset this page sets
  the page's defaults. One label column for every page, so the controls stay in place as the list moves; a page scrolls down, never sideways. Each page has its own F1 heading on
  `manual/settings-window.md` (step 3's `HelpTopics.SettingsPage`; the plugin platforms' pages share "Plugin platforms").
- **Pages of the Windows app's own**: the Plugins list (it was Help > Plugins…; `PluginsPanel.cs`) and a page for each plugin
  platform, made from its settings schema (it was the Platforms menu's settings windows; `PlatformSettingsPanel.cs`), edited
  live like the rest; a setting the plugin applies at the next load restarts the game on OK. The Controllers window, the
  VR settings, tilt controls, the RetroAchievements log-in and the old Display settings dialog are button rows that open them.
- **The menus**: File > Settings… (Ctrl+,, free since step 3 moved the input display's text / diagram hotkey to
  Ctrl+Shift+,); Emulation > <running system> settings… (System settings… with no game) at that
  system's page; View > Picture settings… at Video. For one release (the "Risks" above) the items that moved stay as
  "(moved to Settings > …)" entries that open the page and close the menu: View > Display settings, the input display look's
  Display settings, Emulation > Rewind settings, File > Video options, the auto states' three settings (one entry), Help >
  Plugins and each Platforms > <platform> settings. The quick picks stay, and so do the per-system Emulation submenus (the
  same `SystemMenusModel` lists the cross-platform app shows; their rows are also the system pages). The separator rule holds
  with the new items. The menus' ticks follow what the window changes (`MainForm.Settings.cs`).
- **Left**: the Emulation submenus and the duplicated menu items go after the release with the "(moved to …)" entries; the
  per-system submenus stay until the plan's next review. A settings file made before this change keeps Ctrl+, on the input
  display's hotkey, and the hotkey then wins over File > Settings… (rebind it in the Hotkeys tab).

Tests: the Windows selftest's settings pass (`Program.Settings.cs`) opens the window from File > Settings… and with Ctrl+,,
checks it is not modal, the game runs under it, the NES page is first and says "(running)", then opens every page, shoots
each (`settings-<page>.png`) through the theme audit, checks each page's F1 heading and that no page is wider than the window;
changes a tick box, a drop-down and a slider and checks Cancel puts each back (on the host too), and that Cancel turns
strict hardware mode off again on the host, that closing the window does
the same, OK keeps a change and Reset this page gives the default; that a row that restarts says so and waits for OK and
Cancel forgets it; that every greyed row says its reason; the search; that Emulation > NES settings…, View > Picture
settings… and every "(moved to Settings > …)" entry open their pages and close the menu; and the separators with and without a
game. `NesTest helptest` checks that every page of the model has a heading of its own in the help.

## Step 5 done

Done 2026-12-29 (branch `settings-android`): the Android Settings screen.

- **The panel** keeps what is used while playing (Game, RetroAchievements, Save / load state, Input, Keyboard & media,
  Display, Layers, Cardboard & 3-D, the plugin platform's commands, Speed, Movie & netplay, Video recording, TAS tools,
  Debugger and viewers, Help & about) and gains **Settings…** at the top. The system sections (Game Boy ... Atari, NES
  console revision) left it for the system pages; Speed & audio became the panel's **Speed** (game speed, the netplay
  session's speed, rewind on / off) and the Speed and rewind and Sound pages; Sync & box art went to Saves and states and
  Library and folders; the Display screen (`DisplayActivity`, gone) is the Video and Video output pages, with the NTSC
  palette's knobs (no longer a dialog). The Vs. System DIP switches are rows of the NES page (the panel's **Vs. System DIP
  switches…** opens the screen there). `MenuScope.cs` scopes what is left (15 sections, 7 rows).
- **The screen** (`MainActivity.Settings.cs`, `MainActivity.SettingsRows.cs`) draws the model's pages for Android: 30 of its 33 pages,
  the desktop's order and names (the other three have no Android rows), from `SettingsPages.cs`, which `NesTest
  settingspages --write` generates from `SettingsModel` (Android does not reference `BeamRacer.Host`, whose model reads the
  desktop settings). Each key has one `Bind` in the app drawn with the panel's own `Choice`, `Toggle`, `Dropdown` and
  `Stepper` helpers, so the screen looks like the panel. Every system's page is there; the running system's comes first,
  marked "(running)". A page list (a column 200 dp wide on a screen at least 600 dp wide, a strip above the page on a phone
  held upright), the page, and **Reset this page**, **Cancel**, **Done** under it; a search field over all pages (the
  model's words, accents and case ignored). Rows that restart say "Restarts the game." and the console is rebuilt once, on
  Done, which then reads "Done (restarts the game)". Cancel puts every preference back and reloads them (the logins, the
  sync folder and imported files stay), strict mode, hardcore mode and the Vs. System DIP switches included. Greyed rows
  say why under them, in the house wording. On a TV the page list is the first focus column; B, Back and Start close it
  as Done. Help opens the shown page's heading of the Settings window's manual page (`HelpTopics.SettingsPage`), which
  has an "On Android" section with the differences.
- **Model changes** (`SettingsModel.Rows.cs`): `pm-shake` (Shake the phone to shake the game) added as an Android row of
  the Pokémon Mini page; `display-dialog` and `sms-phaser` are desktop only now (Android has no Display screen and no light
  gun); `idmode` is labelled "Input display look", as it repeated "Input display" (the switch above it) on the On-screen
  display page (`FromDisplay` takes a label).
- **A fix found on the way**: the Game Boy Advance's sprite-limit caption read "past the console's the sprite drawing
  time of a line".
- **Separators**: the panel still hides a section whose rows are all hidden; the screen has no separators, and its "Also
  here" heading shows only when a page has rows from other pages, with the name of each row's page where they come from
  several (the Firmware page's BIOS rows).

Tests: `NesTest settingspages` (new; also run by `androidinputtest`) checks that `SettingsPages.cs` is the model's output,
that every model row for Android is on a page and has exactly one binding, that every binding names such a row, that the
panel's first row is **Settings…**, that no console restart bypasses the screen's deferral, and that the search finds every
row by its label, any case and without accents. On the Android emulator (AVD, Android 15
image), the `settings_dump` hook opened all 30 pages with no game and with an NES game (the NES page first, "(running)"),
the search and Cancel, in portrait and landscape, with no crash; `menuaudit` on the panel's dump: 146 rows, Settings… first,
no leaks or blank sections. Not tried: a TV or a controller (the D-pad focus order is unverified), netplay and movies (the
greyed reasons there are read as on the panel, unverified), and Done's restart with a real change pending (the code path
runs `RestartConsole` once; unverified on a device).

## Cleanup done

Approved on 2026-12-29 ("yes now": not after a release, as the plan said) and done the same day (branch `menus-cleanup`).
The "(moved to Settings > …)" entries and the menu items that only repeated a Settings row are gone; the Settings window
(and its search) is the one place for them. `MenuNames.Removed` (`src/BeamRacer.Host/MenuNames.cs`) lists every path that
went, the page that holds it and words its search finds it by; the inventory's `cleanup` field says per entry what changed.

- **Windows** (`src/NesEmu`): File > Video options and Auto states > Auto state settings; Battery Save > Sync folder and
  Stop syncing (Sync now stays, greyed "- no sync folder" until one is set); Emulation > Rewind settings; Speed's
  Fast-forward speed, Frameskip, the Hold key label, Pitch-corrected audio, Run 50 Hz games at 60 Hz and the NES's Overclock
  CPU (Speed is now the speeds, Fast-forward and Slow motion); Platforms' "platform" settings (the menu shows only while a
  plugin platform with commands runs); Disk > FDS BIOS; View > Integer scaling, Rotation (and CRT mounting), Display
  settings, the Renderer submenu (renderer, sync, HDR, slowdown indicator), Emulate OAM corruption and VR settings…; Palette's
  Load .pal file… and NTSC adjust… (the NTSC adjust dialog is deleted); On-screen display > Input display look's Display
  settings entry; Input > Four Score, Choose devices by the game and Turbo rate; Tools > RetroAchievements > Unlock sound and
  Notifications (Remove Windows notification registration moved up into the RetroAchievements menu); Netplay > Allow sending
  games to players and Game names from No-Intro DATs; Help > Plugins. **The Display settings dialog** (`DisplayDialog.cs`)
  is deleted: `settingsmodel` shows each of `DisplaySettingsModel.Rows` on the Video or On-screen display page, and the
  window's Video page has the crop presets, so no row was lost; the Video page's **Display settings window…** button row
  went with it.
- **Cross-platform** (`src/BeamRacer.Avalonia`): every "(moved to …)" entry: File > Video options, Battery Save > Sync folder
  and Stop syncing, Auto states' three settings; Emulation's Run-ahead, Rewind settings, Sound, Run 50 Hz games at 60 Hz,
  Speed's Fast-forward speed, Frameskip and Pitch-corrected audio, NES: emulate OAM corruption, Console revision, Vs. System
  DIP switches, the per-system entries (Game Boy ... Atari computers, 3-D glasses) and Game & Watch: artwork folder; Media >
  FDS BIOS; View > Integer scaling, Game Boy colours, Display settings, Renderer, the slowdown indicator and On-screen
  display > Input display look; Input > Four Score, Choose devices by the game and Turbo rate; Netplay's two; Help >
  Plugins. **Input > Type characters** is a switch in the menu again (the plan keeps typing in the menus; step 3 had made it
  a moved entry).
- **Android** (`src/NesAndroid`): the panel's Export / Import all saves (.zip) (Settings > Saves and states), Four Score
  (Settings > Input), the slowdown indicator and its "So far" caption (Settings > On-screen display) and Cardboard viewer…
  (Settings > VR; the Cardboard caption names the viewer and the page).
- **Kept, though the audit called them duplicates**, because the plan's "What stays in the menus" keeps them or they are
  used while playing: the quick picks (with step 1's stay-open lists); the Windows app's per-system Emulation submenus
  (`SystemMenusModel`, with Console revision, 3-D glasses, Game & Watch), Run-ahead, Sound (volume and mute while playing)
  and Vs. System DIP switches…; View > HD pack (the pack actions for the running game have no rows); On-screen display >
  Input display look on Windows (its Players list is not a Settings row); Tools > RetroAchievements' Log in and Hardcore
  mode; Debug's switches; on Android the HD pack rows, Palette, Show FPS, Hardcore mode, Log in and Pause while the menu is
  open.
- **What the menus showed that is gone**: the sync item's "automatic" reason. The Run 50 Hz row now also sets a netplay
  host's session, as the menu item did.
- **Back as read-only rows** (the model's `Info` and `Preview` row kinds, so the three apps draw them from one place): the
  Windows Renderer submenu's greyed HDR status line (**HDR status**, Video output, Windows only: the other apps have no HDR
  output), the slowdown indicator's tooltip with its counts (**Slowdown counts**, On-screen display, all three apps), the
  turbo rate's caption naming player 1's turbo keys (**Player 1's turbo keys**, Input, both desktop apps: Android's turbo
  is the touch buttons) and the NTSC adjust dialog's palette preview (**NTSC palette preview**, Video, all three apps, live
  as the sliders move). `settingsmodel`, `settingspages` and both selftests' Settings passes check each shows its value.
- **The help**: `HelpTopics.Display` and `HelpTopics.NtscAdjust` went with their windows; every other context topic resolves
  (`helptest`).

Tests: the Windows selftest's Settings pass checks that no item says "(moved to Settings > …)", that none of the 29 Windows
paths of `MenuNames.Removed` is in the menus (with the NES running and with no game, the lists made on opening included),
and that each one's page opens and its search lists that page; the cross-platform selftest does the same for its 29 paths.
Its "chosen names" check dropped the slowdown indicator; the Windows palette check now asks that View > Palette list only
palettes. `NesTest settingsmodel` checks that every removed path's page exists and that the app's search finds the row
there (42 paths, 58 app and path pairs), and that the inventory's `display-dialog` entry names the page that replaced it.
`NesTest menunames` fails on any source string with "(moved to Settings > " and on any bold menu path in the manual, the
tools or the Lua manual that names a path gone from both desktop apps (38 paths in 49 pages). `NesTest settingspages`
fails if the Android panel's builders call the Four Score, slowdown indicator, Cardboard viewer or all-saves zip actions
again. Each new check was proved by breaking the code and putting it back: a "Plugins (moved to Settings > Plugins)" entry
in the cross-platform Help menu (3 failures), View > Integer scaling back in the Windows menu (2), Turbo rate's page set to
NES (2), a bold **Emulation > Rewind settings…** on a manual page and a moved string in the source (1 each), and a Four
Score toggle in the panel (1). The two selftests ("selftest ok"), `settingsmodel`, `settingspages`, `menunames`, `helptest`
(44 context topics), `frontendtest`, `inputmaptest`, `androidinputtest` (menu scope) and `menuaudit` on a made-up dump
(and on one with a Four Score row on the Game Boy, which it reports) pass, and the Android app builds. Not run on a device:
the Android panel without its removed rows (unverified on the AVD).

## Status

Audit 2026-12-28; step 1 done the same day, step 2 on 2026-12-29, steps 3 (the cross-platform app's Settings window), 4
(the Windows app's) and 5 (the Android Settings screen) the same day (above); step 6 (the manual, help and selftests) went
with each step. The user approved steps 2 to 6, and on 2026-12-29 the cleanup now rather than after a release: the
"(moved to Settings > …)" entries and the duplicated menu items are gone ([Cleanup done](#cleanup-done)). The menu plan is
complete. The inventory's paths are the names step 1 left; its `cleanup` field says what left the menus.
