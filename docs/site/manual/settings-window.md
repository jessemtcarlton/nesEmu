# The Settings window

[Manual contents](index.md)

The Windows app and the cross-platform desktop app (preview) keep their settings in one window, **Settings**, drawn from
the settings model the three apps share (`src/BeamRacer.Host/SettingsModel.cs`; the windows are `src/NesEmu/SettingsForm.cs`
and `src/BeamRacer.Avalonia/SettingsWindow.cs`). The two windows have the same pages, rows and buttons; where the Windows
one differs, this page says so ([In the Windows app](#in-the-windows-app)). The Android app has the same pages as its
**Settings** screen ([On Android](#on-android)).

![The Settings window at the NES page: the page list with its search box on the left, the NES's rows on the right with "Restarts the game." beside the revisions and the region, and Reset this page, OK and Cancel at the bottom](../img/manual/settings-window.png)

## Opening it

- **File > Settings…** (Ctrl+,): at the running system's page, or the first page with no game.
- **Emulation > "system" settings…**: named after the running system's page ("NES settings…", "Game Boy settings…"); with
  no game, or a system without a page, "System settings…" opens the NES page.
- **View > Picture settings…**: at the Video page.

The settings that were menu items before the window came are only here now ([Menu items that moved
here](#menu-items-that-moved-here)); type a name in the search box to find one.

There is one Settings window: opening it again brings it to the front at the page asked for. It is not modal: the game
keeps running, and the menus and hotkeys keep working while it is open, so a change can be judged while playing. Its rows
follow changes made in the menus or by a hotkey. F1 opens this page of the help at the heading of the page shown.

## How it works

- **The page list** on the left has every page that holds a setting of this app. The running system's page is first and
  marked "(running)"; every other system's page stays in the list, so a setting has one place whatever runs.
- **Search settings**: the box over the list finds a setting by its words (its name, its description, its choices and its
  other names; case and accents do not matter). The list then shows only the pages with a hit, each with its number of
  hits, the hits are marked with a bar beside their name, and the line under the box says how many were found ("No
  setting has these words." when none). Clear the box for every page again.
- **Rows**: a drop-down for a choice, a check box for a switch, a slider with its value beside it, a number box, a path
  with **Choose…** and **Clear** for a folder or file, or a button that opens a window (Controllers, buttons &
  hotkeys…, Tilt controls…, the RetroAchievements account, Plugins…) or does something (Sync now, Set disksys.rom). A few
  rows only show something: a line beside the label (**HDR status**, **Slowdown counts**, **Player 1's turbo keys**) or
  the **NTSC palette preview**'s colours; they follow what they show and Reset this page and Cancel leave them alone. Every
  row's tooltip says what it does. A page's rows that belong to another page too are under **Also on other pages**, with
  that page's name after the label when the label does not say it ("BIOS (Game Boy Advance)" on the Firmware page).
- **Changes apply at once** and are saved, as a menu item's are.
- **"Restarts the game."** beside a row (a console's region, model, revision, BIOS or memory) means the change needs a new
  console: it waits, and **OK** restarts the game once for every such change ("OK restarts the game to apply the changes
  that need it." shows beside OK while one waits).
- **Greyed rows** give the reason beside them, in the house wording: "Off in hardcore mode.", "Off in netplay.", "Off
  while a movie plays or records.", "Set by the host.", or the row's own reason.
- **OK** keeps the changes and closes the window. **Cancel**, Esc, or closing the window puts every setting on every page
  back as it was when the window opened (also what was changed in the menus meanwhile) and forgets a waiting restart.
- **Reset this page** puts the page's own rows (not those under "Also on other pages") back to a new settings file's
  values; a row that restarts the game still waits for OK. Rows that are greyed are left as they are.
- Turning on **Hardcore mode** while a game with achievements runs asks first, as the menu does.

The cross-platform app's window has no **Window scale**, **Achievement notifications**, **Hold key = fast-forward** or
**Plugin platform settings** rows: those are the Windows app's. Its **HDR** rows, **HDR status** and **VR settings** work
on Windows only (with the Direct3D 11 game view for HDR; elsewhere they say why they are greyed), and it has a row of its
own, **Direct3D 11 game view** (Video output). It has no **Unlock sound** row
either (that app plays no unlock sound).

### In the Windows app

![The Windows app's Settings window at the Video page: the page list with the search box on the left, the picture's rows on the right, Reset this page, OK and Cancel at the bottom](../img/manual/settings-window-windows.png)

- **Its own rows**: Window scale (Video), Hold key = fast-forward… (Input, the Controllers window's Hotkeys tab),
  Achievement notifications and the unlock sound (Achievements). HDR displays, HDR brightness and HDR status (Video output;
  see [Display](display.md#hdr-displays-desktop)) and VR settings… (VR) are in the cross-platform app too, on Windows.
- **Rows from other pages** follow the page's own rows, named with their system when the label does not say it ("Game
  Boy Advance: BIOS" on the Firmware page). A run of rows greyed for one reason (the eight Vs. System switches) gives the
  reason once, under the last of them.
- **The Plugins page** holds the plugins list itself (below), and every plugin platform has a page of its own after the
  system pages ([Plugin platforms](#plugin-platforms)).
- **Cancel** also puts back what was changed in the windows opened from the Settings window (such as the Controllers
  window), and strict hardware mode.
- The Interface page has no row in the Windows app, so its list leaves it out.

## On Android

☰ > **Settings…** opens the Settings screen over the game (`src/NesAndroid/MainActivity.Settings.cs`): the pages below, in
the same order and with the same names, with the rows the Android app has (from `src/NesAndroid/SettingsPages.cs`, written
from the model by `NesTest settingspages --write`). The panel's **Vs. System DIP switches…** opens it at the NES page. It
works as the window, with these differences:

- **The page list** is a column on the left on a screen at least 600 dp wide (a tablet, a phone held sideways, a TV) and a
  strip of page names over the page on a narrower one. On a TV or with a controller it is the first focus column: the
  d-pad moves through the pages and into the rows, A presses. A system's page that is not running says "Takes effect when
  a game of this system runs."
- **Search settings** lists the rows found under their page's name, and they work there as on their page. Back clears the
  search first.
- **Done** takes OK's place, under the page with **Reset this page** and **Cancel**; Back, B and Start on a controller are
  Done too. A change that restarts the game says "Restarts the game." under its row and waits for Done, which then reads
  "Done (restarts the game)". These rows are off in netplay.
- **Cancel** puts every setting back as it was when the screen opened (strict mode, hardcore mode and the Vs. System DIP
  switches too). What a row did rather than set stays done: a login, a file imported or forgotten, a sync folder chosen,
  saves exported or imported.
- **Greyed rows** say why under them.
- **Also here** heads the rows a page shows from other pages, under the name of their page where they come from several
  (the Firmware page).
- **Help** beside the title opens this page at the heading of the page shown (at this section while searching).

Where the pages differ: Android has no Game & Watch, Netplay or Plugins page, and its Video output **Sync** is one switch,
**Lock to display refresh (smooth, audio rate control)**. Its own rows are **Keep clear of camera cutout & rounded corners**
(Video), **Pause / frame-advance bar on screen** (On-screen display), **Controller ports**, **Tilt turns paddles**, **Touch
d-pad**, **Show turbo buttons** and **On-screen keyboard opacity** (Input), **Export / import all saves (.zip)** (Saves and states), **Shake the phone to shake the game** (Pokémon Mini), **Cardboard viewer…** and
**Red / blue 3-D pictures in Cardboard** (VR) and **Pause while the menu is open** (Interface); the NES's **Overclock CPU
(reduce slowdown)** is on its Enhancements and NES pages. It has no Light Phaser row (Master System), no Show the library at
start or DAT folder rows (Library and folders: **Library…** opens the library, whose folders are chosen there), and no
debug servers (Debugging: strict hardware mode only). Every row as the screen shows it is in
[Android menu](menus-android.md#the-settings-screen).

## The pages

### Video

The picture: aspect ratio, integer scaling, video signal and its tint, colour and sharpness, blend alternate fields, filter,
CRT curved screen, scanline darkness, CRT glow, CRT mask strength and type, rotation, CRT mounting, the overscan crop
(top, bottom, left, right, with the crop presets under them), TV frame, glass, handheld frame, shell colour and backlight,
Game Boy colours, the NES palette, a palette file (.pal) and the NTSC adjust sliders with the **NTSC palette preview** under
them, and 3-D glasses games. See [Display](display.md). The preview is the NES's 64 colours (16 hues on each of 4 lines, no
emphasis) as the sliders make them, redrawn as a slider moves; like the sliders it is greyed unless the NES palette is
NTSC composite (generated), and it still shows the sliders' colours then. The menus keep the quick picks (View > Filter, Video signal, Aspect ratio, TV frame).

### Video output

**Renderer** (GPU shaders or CPU filters) and **Sync** (how the emulation keeps time; lock to display refresh is greyed
where this system has no display clock yet). The cross-platform app adds **Direct3D 11 game view** (Windows, on by default:
the Windows app's Direct3D 11 view, its shaders, HDR and vsync; off: Skia draws the game; **Renderer** is greyed while it is
on, see [Display](display.md#renderer-and-sync-desktop)). Both desktop apps on Windows have **HDR displays**, **HDR
brightness** and **HDR status** (the cross-platform app with the Direct3D 11 game view),
one line on the window's monitor and what the picture goes out as: "Display: SDR - standard 8-bit output", "Display: HDR -
scRGB output, white 240 nits (Windows SDR content brightness)", "Display: HDR - SDR output forced (Windows Auto HDR may
apply)", "Display: HDR - scRGB unavailable (…), SDR output", or "HDR: needs the Direct3D 11 renderer" with the CPU renderer
("HDR: needs the Direct3D 11 game view" in the cross-platform app while Skia draws).
It follows a change of the HDR rows at once and a change of the display within two seconds.

### On-screen display

Show FPS, the slowdown indicator with **Slowdown counts** under it ("So far: slowed 3x, dropped 0x (0 ms), audio gaps 1":
the late frames, the times real time was dropped and the sound's gaps since the app started, read again at least once a second
on the desktop; see [Troubleshooting](troubleshooting.md#the-red-slowdown-mark)), the frame and lag counters, the input display, the rerecord count and the movie mode, and
the input display's look (**Input display look**: text or diagram; its corner, size and opacity). View > On-screen
display keeps the switches.

### Sound

Stereo or mono, **Volume**, **Mute**, and pitch-corrected audio at other speeds; the Mega Drive's low-pass filter and ladder
effect are under "Also on other pages". See [Sound](sound.md).

### Speed and rewind

Game speed, fast-forward speed, frameskip, Run 50 Hz games at 60 Hz, run-ahead, and rewind (on or off, its speed and its
history length). Emulation > Speed keeps the speeds. See [Speed](speed.md).

### Enhancements

Remove sprite limit for the NES, Master System / Game Gear, Mega Drive, PC Engine, Game Boy, Super NES, Game Boy Advance
and MSX; Overclock CPU for the same systems but the NES, and the Atari computers; colour correction for the Game Boy and
the Game Boy Advance. See [Enhancements](enhancements.md).

### Input

Controllers, buttons & hotkeys… (opens the Controllers window), the NES ports, the expansion port, the Four Score, Choose
devices by the game, **Paddle and dial speed (keys and pads)**, **4-way joystick (arcade)**, the turbo rate with **Player 1's turbo keys** under it on the desktop ("Turbo A = S, Pad Y; turbo B =
A, Pad RB", or "unbound": what drives player 1's turbo buttons, from the Controllers window), and typing characters on a
computer's keyboard. See [Controls](controls.md).

### NES

The CPU and PPU revisions, the region, the game's suggested revisions, the FDS BIOS and Set disksys.rom, the Vs. System
DIP switches 1 to 8 (greyed with "Vs. System games only." unless a Vs. game runs), Emulate OAM corruption and Use HD
packs, with the NES palette, Remove sprite limit and 3-D glasses under "Also on other pages". (The NES's Overclock CPU
(reduce slowdown) is the Windows and Android apps' row.)

### Game Boy

The model, the start-up (boot ROM or none), the original boot ROMs, what the camera sees and Tilt controls…, with the
Game Boy colours and the Game Boy's enhancements.

On the desktop, the Super NES, Master System, Mega Drive, PC Engine, Commodore, Atari computers and PlayStation pages also hold
the device in each controller port ([Controls](controls.md)); on Android these are in Input > **Controller ports**.

### Super NES

The video standard, Super FX timing, the Sufami Turbo / Satellaview BIOS and its Set buttons, the Sufami Turbo's slot
B and the sound interpolation (also on the Sound page), with the Super NES's enhancements.

### Game Boy Advance

The BIOS and Set the BIOS file, with the Game Boy Advance's enhancements.

### Master System / Game Gear

The video standard, console region, FM sound unit and Light Phaser, with the system's enhancements and 3-D glasses.

### Virtual Boy

How the Virtual Boy's two pictures are shown (**Display**). See [VR and Cardboard](vr.md).

### Pokémon Mini

The BIOS, Set the BIOS file and rumble on the controller.

### Game & Watch

The artwork folder searched first for a game's `.mgw` file (see
[Opening games](opening-games.md#game--watch-artwork-mgw)).

### Mega Drive / Genesis

The console (region), six-button pads, the low-pass filter and the ladder effect, with the Mega Drive's enhancements.

### PC Engine / TurboGrafx-16

The console (region), the multitap and six-button pads, with the PC Engine's enhancements.

### 32X

The BIOS and Set the 32X BIOS files.

### Sega CD

The BIOS, a Set button for each region's BIOS, and the RAM cartridge.

### Commodore (VIC-20 / C64)

The video standard, the firmware and the Set buttons for the original ROMs, Forget the original ROMs, the C64's SID, the
VIC-20's memory, the border and the C64's joystick port.

### MSX / MSX2

The machine, region, video, BIOS and the Set buttons for its ROMs, Forget the original ROMs, the FM unit and the mouse,
with the MSX's enhancements.

### FM Towns

The firmware, Set the ROMs, Forget the ROMs and the mouse in pad port 2.

### PlayStation

The BIOS (your file, or BeamRacer's built-in one), Set the BIOS file, Use the library's BIOS (forget the file), fast boot, and the three picture enhancements: Precise geometry
(PGXP, less wobble), Perspective-correct textures and Subpixel rasterising (the last two need the first; they apply at once).
Then Internal resolution (1x-8x), True colour (no dithering), Widescreen (16:9; needs precise geometry), Texture filtering
(bilinear) and Keep 2D sharp (with filtering), all applied at once. Then the memory card in slot 2, **Every game uses the shared
memory cards** (one pair of cards for every game unless a game chose its own in the [memory card
manager](saves-and-states.md#memory-cards); applies at the next start of the game), the pads starting in analog mode, the
sound interpolation (also on the Sound page) and the controller ports.
See [Enhancements](enhancements.md#playstation-picture-enhancements).

### Nintendo 64

The save type, the Expansion Pak, the controllers plugged in and the pak in each controller (Controller Pak, Rumble Pak or
none); each restarts a running Nintendo 64 game.

### Saturn

Set the BIOS file and Use the library's BIOS (forget the file), the region (Automatic (the disc's), Japan, North America,
Europe (50 Hz)) and Set the clock at power on; each restarts a running Saturn game. The BIOS is on the Firmware page too.

### Atari computers

The model, video standard, operating system, Set the original ROMs and Forget the original ROMs, with the overclock.

### Firmware

Every system's BIOS and boot ROM choice in one page, each also on its system's page. See
[Firmware](firmware.md).

### Saves and states

Save a state when the game closes, Resume when a game opens, Autosave every, save states keep rewind history, the sync
folder, Sync now and Stop syncing. See [Saves and states](saves-and-states.md).

### Recording

The recordings' picture, size, quality and sound. See [Recording](recording.md).

### Library and folders

The library folder, Show the library at start, box art, **Group versions of a game** (on by default) and **Preferred
regions** (Auto, the order of your system's locale, or a home region first), and the folder of No-Intro DATs, with the
Game & Watch artwork folder. See [The library](library.md) and [Games and their versions](library.md#games-and-their-versions).

### Achievements

The RetroAchievements account (log in, or the account window when logged in) and hardcore mode. See
[RetroAchievements](achievements.md).

### Netplay

Allow sending games to players (host), with the No-Intro DAT folder. See [Netplay](netplay.md).

### VR

3-D glasses games and the Virtual Boy display, both also on other pages, and the VR headset's settings (both desktop apps;
the cross-platform app on Windows only). The red / blue split is the Android app's row.

### Debugging

The IDE debug server, the GDB server and strict hardware mode (the servers are off in hardcore mode and netplay).

### Plugins

In the cross-platform app, **Plugins…** opens the Plugins window. In the Windows app the page is the list itself: the
plugins found at start-up (loaded, switched off, not allowed, incompatible or failed, with the reason) and the built-in
platforms, with the chosen plugin's details, **Switch off** / **Switch on** (from the next start; switching one on asks
first) and **Open plugins folder**; and **Plugin platform settings**, which shows the running plugin platform's page.

### Interface

The Android app's page (pause while the menu is open); the cross-platform app's list does not show it.

### Plugin platforms

The Windows app only. Each plugin platform has a page, made from the settings the plugin declares (check boxes, lists,
numbers, colours, files and folders with **Browse…** and **Clear**), with each setting's help under it and as its tooltip.
**Settings for** chooses "All <platform> games" or, with a game of the platform running, "This game only: <game>" for the
settings the plugin lets a game keep; there **Own value for this game** says whether the game has its own value (changing
the value ticks it). A setting the plugin applies when the game starts says "Restarts the game." and restarts it on OK.
Reset this page sets the platform's defaults and drops the running game's own values. See the [SDK guide](../sdk.md).

## Menu items that moved here

These settings were menu items, or windows of their own, before the Settings window; they are now only on its pages (the
"(moved to Settings > …)" entries that stood in their place for a while are gone too). The search box finds each by the
name it had. In both desktop apps:

- **File**: Video options (Recording); Battery Save > Sync folder and Stop syncing (Saves and states; **Sync now** stays in
  the menu); the auto states' settings: Save a state when the game closes, Resume when a game opens and Autosave every
  (Saves and states; **File > Auto states** keeps the states to load).
- **Emulation**: Rewind settings (Speed and rewind); Speed > Fast-forward speed and Frameskip (Speed and rewind) and
  Pitch-corrected audio at non-1x speed (Sound); Run 50 Hz games at 60 Hz (Speed and rewind); the FDS BIOS (NES).
- **View**: Integer scaling and the old Display settings window (Video); Renderer: the renderer, the sync, HDR and the
  slowdown indicator (Video output, On-screen display).
- **Input**: Four Score, Choose devices by the game and Turbo rate (Input).
- **Netplay**: Allow sending games to players (Netplay); Game names from No-Intro DATs (Library and folders).
- **Help**: Plugins (Plugins).

In the Windows app also: Emulation > Speed > Hold key = fast-forward (Input) and the NES's Overclock CPU (reduce
slowdown) (Enhancements); View > Rotation and CRT mounting (Video), Emulate OAM corruption (NES), VR settings… (VR), Palette >
Load .pal file… and NTSC adjust… (Video), On-screen display > Input display look > Display settings (On-screen display);
Tools > RetroAchievements > Unlock sound and Notifications (Achievements; **Remove Windows notification registration** is
now in Tools > RetroAchievements itself); Emulation > Platforms' "platform" settings (that platform's page: the Platforms
menu keeps the running platform's commands). The Windows app keeps every system's Emulation submenu (Console revision,
Game Boy, Super NES, ...), Run-ahead, Sound and Vs. System DIP switches… in its menus.

In the cross-platform app also: Emulation's Run-ahead (Speed and rewind), Sound (Sound), NES: emulate OAM corruption,
Console revision and Vs. System DIP switches (NES), the per-system submenus (their pages), 3-D glasses (Video) and Game &
Watch: artwork folder (Game & Watch); View > Game Boy colours (Video) and On-screen display > Input display look (On-screen
display). Its Input > **Type characters** is a switch in the menu again.

In both apps the menus keep what you do while playing and the quick picks: File > State slot and Auto states; Emulation >
Speed's speeds, Fast-forward, Slow motion, Rewind on / off and Game Boy: camera and tilt; View > Filter, Video signal,
Aspect ratio, Layers, TV frame, Show FPS, On-screen display and HD pack (and Scale and Palette in the Windows app); Input > the NES ports and expansion port,
Datach barcode, the keyboard items and Autofire / autohold; Tools > RetroAchievements; Netplay's Host, Join and session
items. The Android panel lost its duplicates the same way: Export / Import all saves (.zip) (Saves and states), Four Score
(Input), the slowdown mark (On-screen display) and Cardboard viewer… (VR) are on its Settings screen only.

Next: [Controls](controls.md)
