# Settings

[Manual contents](index.md)

Most settings are menu items that take effect at once and are saved at once (desktop: `settings.json` in the data folder,
see [Installing](installing.md#what-is-in-the-data-folder); Android: the app's preferences). This page lists the dialogs
and screens that hold several settings together. For single menu items see [Desktop menus](menus-desktop.md) and
[Android menu](menus-android.md).

The Windows app and the cross-platform desktop app (preview) have one Settings window with every setting, **File >
Settings…** (Ctrl+,): see [The Settings window](settings-window.md). On Windows, Rewind settings, Video options, the auto
states' settings, the plugins list and the plugin platforms' settings are only there now; their old menu entries open its
page for one release. In the Android app every setting is reachable from the menu.

## Desktop dialogs

### Display settings

The picture's options in one dialog, as before the Settings window: its rows are now the Settings window's
[Video](settings-window.md#video) page, which **View > Picture settings…** opens, and the dialog opens from that page's
**Display settings window…** button. Changes show live; **Cancel** puts back what was there.

![The Display settings dialog: aspect ratio, video signal, filter, integer scaling, rotation, CRT mounting, TV frame, glass, handheld frame and shell, overscan crop with presets, scanline darkness, CRT glow, CRT mask strength and type, TV tint, colour and sharpness, blend alternate fields, Game Boy colours and the input display's look](../img/manual/display-settings.png)

| Row | Choices |
|---|---|
| Aspect ratio | Square pixels (1:1), NTSC pixel aspect (8:7), 4:3 stretch |
| Video signal | RGB (the console's pixels), S-Video (soft colour), Composite (colour bleed, dot crawl), RF (composite with aerial noise) |
| Filter | Nearest (sharp), Smooth (bilinear), Scanlines, CRT (scanlines + bloom + phosphor mask), Sharp bilinear (clean, even pixels) |
| (check box) | Integer scaling (largest whole multiple, black bars) |
| Rotation | None, 90° clockwise (vertical arcade games), 180° (upside down), 270° clockwise (90° anticlockwise) |
| CRT mounting | Standing (scanlines across the screen), On its side (scanlines down the screen) |
| TV frame | the TV frames (see [Display](display.md#tv-and-handheld-frames)) |
| (check box) | Glass over the picture (reflections, LCD grid; off = pure pixels) |
| Handheld games' frame | Auto (the matching handheld), None, Same as the TV frame, Grey brick handheld, Pocket colour handheld, Wide handheld |
| Handheld shell | Indigo, Red, Sea blue, Yellow, Lime, Clear purple, Clear smoke |
| (check box) | Backlit screen (pocket and wide handhelds) |
| Overscan crop (px) | Top, Bottom, Left, Right; buttons **No crop**, **TV-like (8 top/bottom)**, **8 on all sides** |
| Scanline darkness | slider |
| CRT glow (bloom) | slider |
| CRT mask strength | slider |
| CRT phosphor mask | Auto (the TV frame's era), Aperture grille, Slot mask, Dot (shadow mask), None |
| TV tint | slider, -45° to +45° (S-Video, composite and RF) |
| TV colour | slider, 0 to 200 % |
| TV sharpness | slider, 0 to 100 % (50 %: the old composite filter's look) |
| (check box) | Blend alternate fields (as seen on a CRT; off = stronger dot crawl) |
| Game Boy colours | Greyscale, Classic green (the original screen) (original Game Boy games only) |
| Input display | Text (button names in a line), Diagram (a drawing of each controller) |
| Input display corner | Top left, Top right, Bottom left, Bottom right |
| Input display size | Small, Medium, Large |
| Input display opacity | slider |

### Controllers, buttons & hotkeys

**Input > Controllers, buttons & hotkeys…**. Three tabs: **Players**, **Buttons**, **Hotkeys**. Fully described in
[Controls](controls.md#the-controllers-dialog) and [Hotkeys](hotkeys.md). The Hotkeys tab also sets what the shoulder
buttons do on consoles without them ([Shoulder buttons](controls.md#shoulder-buttons-on-consoles-without-them)).

### Rewind settings

Settings > [Speed and rewind](settings-window.md#speed-and-rewind) (**Emulation > Rewind settings** opens it): **Rewind
speed** (1×, 2×, 4×, 8×) and **Rewind history length** (30 s to 10 min); **Save states keep rewind history** is on the
[Saves and states](settings-window.md#saves-and-states) page. Android: ☰ > **Speed & audio**. See [Speed](speed.md#rewind).

### NTSC adjust

**View > Palette > NTSC adjust…** (NES). Sliders for **Hue**, **Saturation**, **Brightness**, **Contrast** and
**Gamma** of the generated NTSC palette and the NES's composite video signal.

### Tilt controls

**Emulation > Game Boy > Tilt controls…**: the keys for tilting, the controller stick, "Full tilt (g)" and "Mouse
travel for full tilt (px)". See [Controls](controls.md#tilt-and-camera).

### Vs. System DIP switches

**Emulation > Vs. System DIP switches…** (Vs. System games only). The window title reminds you of the coin keys: "Vs. DIP
switches (F2/F3 = coin 1/2, F4 = service)". Eight numbered check boxes, 1 to 8, are the cabinet's DIP switches;
**OK** applies them.

### Video options and Render movie to video

Settings > [Recording](settings-window.md#recording) (**File > Video options** opens it) and **File > Render movie to
video…** (a dialog with the same picture, size, quality and sound choices). See [Recording](recording.md).

### RetroAchievements login

**Tools > RetroAchievements > Log in…**: the "RetroAchievements login" dialog, with Username and Password. "Your password
is sent once to retroachievements.org to get a login token; only the token is saved." See
[RetroAchievements](achievements.md).

### Netplay host and join

**Netplay > Host game…** and **Netplay > Join game…**. See [Netplay](netplay.md).

### Plugin platform settings

A page of the Settings window for each plugin platform ([Plugin platforms](settings-window.md#plugin-platforms);
**Emulation > Platforms > <platform> settings** opens it), built from the settings the plugin declares (check boxes, lists, numbers).
See the [SDK guide](../sdk.md).

### Plugins

Settings > [Plugins](settings-window.md#plugins) (**Help > Plugins** opens it): switch plugins on or off (applies at the
next start), open the plugins folder.

### Library

The Library window's folder button holds the library settings: the folder, **Show library when BeamRacer starts without
a game**, and box art. See [The library](library.md). The library scan also finds BIOS files for the BIOS settings' **From
library** choice ([Firmware](firmware.md#bios-files-in-the-library)).

### Auto states

Settings > [Saves and states](settings-window.md#saves-and-states) (desktop; **File > Auto states** lists the states and
opens it) and ☰ > **Save / load state** (Android): **Save a state when the game closes** (on),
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

### Android display screen

☰ > **Display & palette** > **Display settings…**. Changes apply at once. **Reset to defaults**,
**Done**.

| Row | Choices |
|---|---|
| Aspect ratio | Square 1:1, NTSC 8:7, 4:3 stretch |
| Integer scaling | on / off |
| Rotation (90°: vertical arcade games upright) | None, 90°, 180°, 270° |
| CRT mounting (Scanlines and CRT filters) | Standing, On its side |
| Video signal (with any filter) | RGB, S-Video, Composite, RF |
| Blend alternate fields (as seen on a CRT) | on / off |
| TV tint, TV colour, TV sharpness | sliders (-45° to +45°, 0 to 200 %, 0 to 100 %) |
| (note) | "The cable between the console and the TV. S-Video softens the colour; composite adds colour bleed, rainbow fringes and dot crawl; RF adds the aerial's noise. The signal is decoded on the CPU every frame: the heaviest option, best on a fast phone. Any filter draws it, so composite goes with scanlines or CRT." |
| Filter | Nearest, Smooth, Scanlines, CRT, Sharp bilinear |
| CRT: curved screen (OpenGL) | on / off |
| TV frame (with any filter) | None and the TV frames, including Arcade |
| Frame: glass over the picture (reflections, LCD grid) | on / off |
| Handheld games' frame (Game Boy, Color, Advance) | Auto, None, Same as TV, Brick, Pocket, Wide |
| Handheld shell (pocket and wide) | Indigo, Red, Sea blue, Yellow, Lime, Clear purple, Clear smoke |
| Handheld: backlit screen | on / off |
| Scanline darkness, CRT glow (bloom), CRT mask strength | sliders |
| CRT phosphor mask (Auto: the TV frame's era) | Auto, Aperture grille, Slot, Dot (shadow mask), None |
| Game Boy colours | Greyscale, Classic green |
| Overscan crop (pixels) | Top, Bottom, Left, Right; **No crop**, **TV-like: crop 8 top and bottom** |
| Renderer and timing: Renderer | OpenGL ES (GPU shaders), Canvas (fallback) |
| Lock to display refresh (smooth, audio rate control) | on / off |

### Android controller setup

☰ > **Input** > **Controllers, buttons & hotkeys…**: tabs **Players**, **Buttons**, **Hotkeys**. See
[Controls](controls.md#android-controller-setup).

### Android netplay screen

☰ > **Movie & netplay** > **Netplay…**. See [Netplay](netplay.md).

### Other Android dialogs

**NTSC adjust…**, **Vs. System DIP switches…**, the RetroAchievements login, **Cheats…**, **RAM search…**, **Lua
script…** and **Debugger / viewers…** open their own screens from the menu.

Next: [The Settings window](settings-window.md)
