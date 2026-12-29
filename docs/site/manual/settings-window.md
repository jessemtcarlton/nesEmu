# The Settings window

[Manual contents](index.md)

The Windows app has one window with every setting: **File > Settings…** (Ctrl+,). It also opens at a page from
**Emulation > <running system> settings…** (the running system's page; **System settings…** with no game, at the NES page),
**View > Picture settings…** (the Video page), and the "(moved to Settings > …)" entries described
[below](#where-the-old-items-went). The cross-platform app and Android get the same pages from the same model
(`src/BeamRacer.Host`, `SettingsModel`) in later steps of the menu plan ([UX audit](../ux-audit.md#migration-plan)).

![The Settings window at the Video page: the page list with the search box on the left, the picture's rows on the right, Reset this page, OK and Cancel at the bottom](../img/manual/settings-window.png)

## How it works

- **The page list** is on the left. The running system's page comes first and says "(running)"; every system's page is
  always there, whatever runs. A plugin platform has a page of its own after the system pages.
- **The search box** over the list ("Search settings") keeps the pages with a matching row and hides the other rows. It
  finds a row by its name, its description, its choices and its other names, with accents and case ignored. "No setting
  matches." when none does.
- **Changes show at once.** **OK** keeps them. **Cancel**, Esc or the window's close box put every page back as it was when
  the window opened (including changes made in the windows opened from it, such as the Controllers window). **Reset this
  page** sets the shown page's own rows to a new settings file's values.
- **Rows that need a new console** (a region, a model, a BIOS) say "Restarts the game." under the row. They wait for OK,
  which restarts the game once for all of them; the line beside the buttons says "The game restarts when you press OK.".
  Cancel forgets them.
- **A greyed row says why** under it: "Off in hardcore mode.", "Off in netplay.", "Off while a movie plays or records.",
  "Set by the host." or the menu's own reason (such as "Vs. System games only.").
- **The window is not modal**: the game and the hotkeys keep running while it is open, so a change can be judged in play.
- **Tooltips**: every row has its description as a tooltip.
- **F1** opens this page of the help at the heading of the page shown.

Each row is drawn by its kind: a drop-down list, a tick box, a slider with its value, a number box, a file or folder with
**Choose…** and **Clear**, or a button. A button whose label ends with "…" opens another window.

## Where the old items went

For one release the menus keep an entry where each moved item was; it opens the Settings window at the page and closes the
menu. The quick picks (View > Filter, Video signal, TV frame and the others, Emulation > Speed, Run-ahead, Sound and each
system's submenu) stay in the menus.

| Menu entry | Opens |
|---|---|
| View > Display settings (moved to Settings > Video) | [Video](#video) |
| View > On-screen display > Input display look > Display settings (moved to Settings > On-screen display) | [On-screen display](#on-screen-display) |
| Emulation > Rewind settings (moved to Settings > Speed and rewind) | [Speed and rewind](#speed-and-rewind) |
| File > Video options (moved to Settings > Recording) | [Recording](#recording) |
| File > Auto states > Auto state settings (moved to Settings > Saves and states) | [Saves and states](#saves-and-states) |
| Help > Plugins (moved to Settings > Plugins) | [Plugins](#plugins) |
| Emulation > Platforms > <platform> settings (moved to Settings > <platform>) | [the platform's page](#plugin-platforms) |

The old Display settings dialog is still reachable from the Video page's **Display settings window…** button.

## The pages

The rows below are the ones the Windows window draws, in order; the rows of other pages that a page also shows are marked
"(also)". A system's row shown on another page is named with its system there ("Game Boy Advance: BIOS" on the Firmware
page, "Mega Drive / Genesis: Low-pass filter (Model 1 sound)" on the Sound page).

### Video

Window scale, Aspect ratio, Integer scaling, Video signal, Blend alternate fields, TV tint, TV colour and TV sharpness,
Filter, CRT: curved screen, Scanline darkness, CRT glow, CRT mask strength and CRT phosphor mask, Rotation, CRT mounting,
Overscan crop (top, bottom, left, right, with the **No crop**, **TV-like (8 top/bottom)** and **8 on all sides** buttons),
TV frame, Glass over the picture, Handheld games' frame, Handheld shell, Backlit screen, Game Boy colours, NES palette,
Palette file (.pal), the NTSC hue, saturation, brightness, contrast and gamma, 3-D glasses games, and the **Display
settings window…** button. See [Display](display.md).

### Video output

Renderer, Sync, HDR displays and HDR brightness. See [Display](display.md#hdr-displays-desktop).

### On-screen display

Show FPS, the slowdown indicator, Frame counter, Lag counter, Input display, Rerecord count, Movie mode, and the input
display's look (Input display, its corner, size and opacity).

### Sound

Sound (stereo or mono), Volume, Mute, Pitch-corrected audio at other speeds, and (also) the Mega Drive's Low-pass filter
and Ladder effect. See [Sound](sound.md).

### Speed and rewind

Game speed, Fast-forward speed, Frameskip, Run 50 Hz games at 60 Hz, Run-ahead, Rewind, Rewind speed and Rewind history
length. See [Speed](speed.md).

### Enhancements

Overclock CPU (NES, reduce slowdown), Remove sprite limit (NES, less flicker), and each other system's sprite limit,
overclock and colour correction. See [Enhancements](enhancements.md).

### Input

**Controllers, buttons & hotkeys…** (the Controllers window), **Hold key = fast-forward…** (its Hotkeys tab), NES port 1,
NES port 2, Expansion port (Famicom), Four Score (4 players), Choose devices by the game, Turbo rate, and Type characters
(symbolic keyboard). See [Controls](controls.md).

### NES

CPU revision, PPU revision, Region, Use the game's suggested revisions, FDS BIOS and **Set disksys.rom…**, the Vs. System
DIP switches (Vs. System games only), Emulate OAM corruption, Use HD packs, and (also) NES palette, Overclock CPU, Remove
sprite limit and 3-D glasses games.

### Game Boy

Model, Start-up, Original Game Boy boot ROM, Game Boy Color boot ROM, Camera sees, **Tilt controls…**, and (also) Game Boy
colours and the Game Boy's colour correction, sprite limit and overclock.

### Super NES

Video standard, Super FX timing, Sufami Turbo / Satellaview BIOS with its two Set buttons, Sufami Turbo slot B and Empty
slot B, and (also) the sprite limit and overclock.

### Game Boy Advance

BIOS and **Set the BIOS file…**, and (also) colour correction, sprite limit and overclock.

### Master System / Game Gear

Video standard, Console region, FM sound unit, Light Phaser, and (also) the sprite limit, overclock and 3-D glasses games.

### Virtual Boy

Display.

### Pokémon Mini

BIOS, **Set the BIOS file…** and Rumble on the controller.

### Game & Watch

Artwork folder.

### Mega Drive / Genesis

Console, Six-button pads, Low-pass filter (Model 1 sound), Ladder effect (Model 1 FM), and (also) the sprite limit and
overclock.

### PC Engine / TurboGrafx-16

Console, Multitap (5 players), Six-button pads, and (also) the sprite limit and overclock.

### 32X

BIOS and **Set the 32X BIOS files…**.

### Sega CD

BIOS, the three **Set the BIOS** buttons (one per region) and RAM cartridge.

### Commodore (VIC-20 / C64)

Video standard, Firmware, Set VIC-20 ROMs, Set C64 ROMs, Set 1541 drive ROM, Forget the original ROMs, C64 SID, VIC-20
memory, Border and Joystick in port 1 (C64).

### MSX / MSX2

Machine, Region, Video, BIOS, Set the main ROM, Set the sub ROM (MSX2), Set the disk ROM, Forget the original ROMs, FM unit
(MSX-MUSIC), Mouse in port 1 (MSX2), and (also) the sprite limit and overclock.

### FM Towns

Firmware, Set the ROMs, Forget the ROMs and Mouse in pad port 2.

### Atari computers

Model, Video standard, Operating system, Set the original ROMs, Forget the original ROMs, and (also) the overclock.

### Firmware

Every system's BIOS or boot ROM choice in one page, with its Set button (the system pages show their own rows too). See
[Firmware](firmware.md).

### Saves and states

Save a state when the game closes, Resume when a game opens, Autosave every, Save states keep rewind history, Sync folder,
**Sync now** and **Stop syncing**. See [Saves and states](saves-and-states.md).

### Recording

Picture, Size, Quality and Record sound: what **File > Record video…** records. See [Recording](recording.md).

### Library and folders

Library folder, Show the library at start, Box art, Game names from No-Intro DATs, and (also) the Game & Watch artwork
folder. See [The library](library.md).

### Achievements

**RetroAchievements account…** (log in, or log out when logged in), Hardcore mode (it asks first, as the menu does),
Unlock sound and Achievement notifications. See [RetroAchievements](achievements.md).

### Netplay

Allow sending games to players (host), and (also) Game names from No-Intro DATs. See [Netplay](netplay.md).

### VR

**VR settings…**, and (also) 3-D glasses games and the Virtual Boy's display. See [VR and Cardboard](vr.md).

### Debugging

IDE debug server, GDB server and Strict hardware mode.

### Plugins

The list of plugins found at start-up (loaded, switched off, not allowed, incompatible or failed, with the reason) and of
the built-in platforms, with the chosen plugin's details, **Switch off** / **Switch on** (from the next start; switching
one on asks first) and **Open plugins folder**; and **Plugin platform settings**, which shows the running plugin
platform's page.

### Interface

This page has no row in the Windows app (Pause while the menu is open is Android's); the window leaves it out.

### Plugin platforms

Each plugin platform has a page, made from the settings the plugin declares (check boxes, lists, numbers, colours, files
and folders with **Browse…** and **Clear**), with each setting's help under it and as its tooltip. **Settings for** chooses
"All <platform> games" or, with a game of the platform running, "This game only: <game>" for the settings the plugin lets a
game keep; there **Own value for this game** says whether the game has its own value (changing the value ticks it). A
setting the plugin applies when the game starts says "Restarts the game." and restarts it on OK. Reset this page sets the
platform's defaults and drops the running game's own values. See the [SDK guide](../sdk.md).
