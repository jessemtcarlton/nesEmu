# Desktop menus

[Manual contents](index.md)

Every item of the desktop app's menu bar, in order, as built by `MainForm.BuildMenu` and its partial files
(`src/NesEmu/MainForm*.cs`, `BatteryMenu.cs`, `PaletteUi.cs`). Captions are quoted as the code has them, without the `&`
access-key markers. Shortcuts shown in the menus follow your bindings; the defaults are given here. Each system's items
(the Game Boy menu, "NES only" items, ...) hide while another system's game runs and all show with no game loaded (see
[Items that hide per system](#items-that-hide-per-system)).

The menu bar: **File, Emulation, Disk** (NES only), **Media** (while a game with drives runs, [below](#media-computers-discs)), **View, Input, Tools, Netplay, Debug**, **Help**.

The cross-platform (Avalonia) app's menu bar is **File, Emulation, Media, View, Input, Tools, Debug, Netplay, Help**. Its
settings are in one window, [the Settings window](settings-window.md): **File > Settings…** (Ctrl+,), the **Emulation**
menu's item named after the running system ("NES settings…"; "System settings…" with no game) and **View > Picture
settings…** (the Video page) open it. Its **Media** menu holds the Famicom Disk System's sides (Eject disk, Insert disk n
side A/B, Switch side / next disk) above the drives that the Windows app's Media menu lists. Its **Emulation** menu has
Pause, Frame advance, Frame rewind, Reset, Power cycle, Fast-forward, Slow motion, Speed (the speeds), Rewind, the plugin
platform's commands (Platforms) and Game Boy: camera and tilt. **File** has **Battery Save** (Export, Import, the saves
folder, Sync now), **Auto states** (this game's states), **Open screenshots folder** and **Settings…**; **View** has
**Fullscreen**, Filter, Video signal, Aspect ratio, Layers, TV frame, Show FPS, On-screen display, **HD pack**, **VR
headset** and **Recenter VR view** (Windows only) and **Picture settings…**; **Input** has the Family BASIC keyboard mode and tape, keyboard capture, Paste text into the
machine, Stop typing and Autofire / autohold (TAS); **Help** has **Licences…**. Its Tools and Debug menus have the same
tools as below (Lua Script Window… with line numbers and the same syntax colours; Chip Studio…; Debugger…, Code/Data
Logger…, CPU / PPU Status, Audio viewer, Chip Debugger, the IDE and GDB servers and strict hardware mode). What it still
lacks is listed in the repository's docs/AVALONIA.md.

The menus hold what you pick or press while you play; every other setting is a row of [the Settings
window](settings-window.md) only. The items that were in the menus before and are now only there (the integer scaling,
the renderer and sync, Rewind settings, Video options, the auto state settings, Four Score, Turbo rate, Help > Plugins and
the rest) are listed, with the page each is on, in [Menu items that moved here](settings-window.md#menu-items-that-moved-here).
The search box at the top of the Settings window finds any of them by name. In the cross-platform app Run-ahead, Sound,
the per-system settings (Console revision, Super NES, ...), Vs. System DIP switches and On-screen display > Input display
look are in the Settings window too; the Windows app keeps them in its menus.

In the windows and dialogs the menus open, every button, check box, slider and drop-down, and every list's column
heading, shows a tooltip saying what it does when you rest the pointer on it (the selftest lists any that has none). Menu
items show their description in the status line instead.

In fullscreen the menu bar is hidden until the mouse touches the top edge of the screen.

The lists you try one choice after another stay open when you pick a choice, so you can watch the game change and pick
the next: File > State slot; Emulation > Speed, Run-ahead and Sound; View > Scale, Aspect ratio, Video signal, Filter, TV
frame, Palette, On-screen display and Layers; Input > Autofire / autohold (TAS). In the cross-platform app: File > State
slot; Emulation > Speed; View > Filter, Video signal, Aspect ratio, Layers, TV frame and On-screen display; Input >
Autofire / autohold (TAS) (its Run-ahead, Sound, Game Boy colours and Vs. System DIP switches are in the Settings window).
The tick moves and the setting applies at once. Esc or a click outside closes the menu; an item that opens a window (its
name ends in "…") closes it as before.

## File

| Item | Shortcut | What it does |
|---|---|---|
| Open game… | Ctrl+O | open a game ([Opening games](opening-games.md)) |
| Patch | | submenu, below |
| Library… | Ctrl+Shift+O | the Library window ([The library](library.md)) |
| Recent games | | the last games, `1` to `9` numbered; "(missing)" for files that are gone; **Clear list** at the end. Greyed out when empty |
| Close game | Ctrl+W | close the running game and go back to the library, on its Systems view when the library holds more than one system ([Close game](saves-and-states.md#close-game)). Greyed out with no game |
| Save state | F5 | save to the current slot |
| Load state | F7 | load from the current slot |
| Auto states | | submenu, below |
| State slot | | Slot 0 ... Slot 9, each with its thumbnail and the time it was saved ("(empty)" otherwise); shortcuts 0 ... 9 |
| Battery Save | | submenu, below |
| Memory cards… | | the memory card manager: every game's PlayStation cards, Sega CD and PC Engine backup RAM, side by side ([Memory cards](saves-and-states.md#memory-cards)) |
| Movie | | submenu, below |
| Screenshot | F12 | save the game's picture as PNG |
| Screenshot (as displayed) | Shift+F12 | save the picture as displayed (filter, frame) |
| Open screenshots folder | | |
| Record video… / Stop video recording | Ctrl+F12 (the hotkey records to the videos folder without asking) | [Recording](recording.md) |
| Render movie to video… | | play a movie into an MP4 as fast as possible |
| Open videos folder | | |
| Settings… | Ctrl+, | [the Settings window](settings-window.md): every setting on a page |
| Exit | | |

### File > Patch

The items depend on whether a game is running:

| Item | When |
|---|---|
| Open a game with a patch… | no game running: choose the ROM, then the patch |
| Apply patch… | a game is running: restart it with an IPS / UPS / BPS patch |
| Remove patch (<patch name>) | the game runs with a patch |
| Remembered patches of this ROM: (label), then one item per remembered patch | the ROM has patched games; "(patch missing)" if a file is gone |
| Tip: drop a patch file on the window to apply it (label) | always |

### File > Auto states

[Auto states](saves-and-states.md#auto-states) are kept apart from the ten slots.

| Item | What it does |
|---|---|
| Load Auto (on close) - <time> | load the state written when the game was last closed (Shift+F7) |
| Load Autosave 1 ... 3 - <time> | load a periodic autosave; newest first. "(no auto states for this game yet)" or "(no game loaded)" otherwise |

When they are written is set in the Settings window at [Saves and states](settings-window.md#saves-and-states): **Save a
state when the game closes** (on by default: Close game, opening another game and quitting write "Auto (on close)"),
**Resume when a game opens** (Ask (default), Always, Never) and **Autosave every** (Off, 1 minute, 2 minutes, 5 minutes
(default), 10 minutes of running time).

### File > Battery Save

| Item | What it does |
|---|---|
| Export… | save the game's battery RAM to a file ("This game has no battery save" otherwise) |
| Import… | load a `.sav` / `.srm` into the game (asks, then resets the game); the size must match |
| Open saves folder | |
| Sync now | sync at once with the sync folder (greyed out, "- no sync folder", until one is chosen in the Settings window at [Saves and states](settings-window.md#saves-and-states), **Sync folder**) |

### File > Movie

| Item | Shortcut | What it does |
|---|---|---|
| Record from power on… | | record a `.nesmov` from a power cycle |
| Record from now… | | record from the current state |
| Play (.nesmov / FCEUX .fm2 / BizHawk .bk2)… | | play a movie |
| Play from start | Ctrl+Shift+P | replay the last movie (or the TAS editor's) from its start |
| Stop | | stop recording or playback |
| Read-only playback | Ctrl+Shift+R | playback stays read-only; off = loading a state during playback continues recording (rerecording) |
| Export last movie as FCEUX .fm2… | | |
| Export last movie as BizHawk .bk2… | | the NES and the systems in the [.bk2 table](../tools/tas-editor.md#bizhawk-bk2-per-system); other systems say why not |
| TAS Editor… | Ctrl+Shift+T | every system with a game (not the music player); [TAS editor](../tools/tas-editor.md) |

Movies, recording and playback are not available during netplay ("Not available during netplay").

## Emulation

| Item | Shortcut | What it does |
|---|---|---|
| Pause / Resume | P | the caption shows what a click does |
| Reset | Ctrl+R | soft reset |
| Power cycle | (none by default) | power off and on |
| Frame advance | F6 | pauses, then steps one frame per press; holding repeats |
| Frame rewind (step back one frame) | Shift+F6 | |
| Speed | | submenu, below |
| Run-ahead | | Off, 1 frame, 2 frames, 3 frames, 4 frames |
| Rewind (hold Backspace) | | check item: rewind on or off. The caption names the bound key, or "(hotkey not bound)" |
| Sound | | Stereo, Mono (one speaker), **Volume** (100% to 0% in steps of 10%; the caption shows the level, or "muted") and **Mute**. The volume is the sound you hear only: video recordings, states and movies are not changed. Hotkeys: Volume up, Volume down, Mute / unmute |
| <running system> settings… | | the Settings window at the running system's page (**NES settings…**, **Game Boy settings…** and so on; **System settings…** with no game, at the NES page) |
| Console revision | | NES only; submenu, below |
| Vs. System DIP switches… | | NES only; greyed out unless a Vs. System game runs |
| Game Boy | | submenu, below |
| Super NES | | Auto (the cartridge's region), NTSC (60 Hz), PAL (50 Hz); Sufami Turbo / Satellaview BIOS ([Firmware](firmware.md)); Sufami Turbo slot B (**Choose a game…**, **Empty slot B**: the second mini-cartridge a game can link with); Controller ports ([Controls](controls.md)); Super FX timing: Match emulators (Mesen, bsnes), the default, or Match documentation (Nintendo's manual), see below; Sound interpolation: Gaussian (console), the default, Cubic, Sinc, None / linear ([Sound](sound.md#super-nes-and-playstation-sound-interpolation)) |
| Game Boy Advance | | BIOS submenu, below |
| Master System / Game Gear | | submenu, below |
| Virtual Boy | | Display submenu, below |
| 3-D glasses | | below |
| Pokémon Mini | | BIOS submenu and rumble, below |
| Game & Watch | | below |
| Mega Drive / Genesis | | submenu, below |
| PC Engine / TurboGrafx-16 | | submenu, below |
| 32X | | BIOS submenu, below |
| Sega CD | | BIOS and RAM cartridge submenus, below |
| Commodore (VIC-20 / C64) | | below |
| MSX / MSX2 | | below |
| FM Towns | | below |
| PlayStation | | below |
| Nintendo 64 | | below |
| Atari computers (400 / 800 / XL / XE) | | below |
| Platforms | | shown only while a plugin platform's game runs that has commands, below |

**Super NES > Super FX timing**: how long the Super FX chip's loads from its RAM and its pixel cache's writes take. *Match
emulators* (the default) times them as Mesen 2, Mesen-S and bsnes do (measured with a test cartridge: the three agree);
*Match documentation* follows Nintendo's SNES Development Manual, where loads take longer and the pixel cache writes in the
background (a Super FX 2 game measured drew about 6% slower). Which one a console matches has not been measured. A change restarts a
running Super FX game; a save state and a movie keep the timing they were made with.

Each system's submenu shows only while that system's game runs (the Mega Drive's also for the 32X and Sega CD), and all of
them with no game loaded ([Items that hide per system](#items-that-hide-per-system)).

### Emulation > Speed

| Item | Notes |
|---|---|
| 25% (slow motion), 50% (slow motion), 75% (slow motion), 100%, 150%, 200%, 300%, Unlimited | radio, stays open on a choice; slow motion is refused in RetroAchievements hardcore |
| Fast-forward | ` (backtick) or Shift+Tab |
| Slow motion | \\ (backslash): between 100% and the last slow-motion speed (50% at first) |

The fast-forward speed, frameskip, the hold key's behaviour, pitch-corrected audio and Run 50 Hz games at 60 Hz are rows of
the Settings window's [Speed and rewind](settings-window.md#speed-and-rewind) page, and the NES's Overclock CPU (reduce
slowdown) of its [Enhancements](settings-window.md#enhancements) page. See [Speed](speed.md).

### Emulation > Console revision (NES only)

- A greyed-out first line summarises the console in use.
- **CPU**: Auto, RP2A03 (letterless), RP2A03E, RP2A03G, RP2A03H, RP2A07 (PAL), UA6527P (Dendy). Each has a tooltip
  describing what it changes.
- **PPU**: Auto, RP2C02 (letterless), RP2C02A, RP2C02B, RP2C02C, RP2C02D, RP2C02E, RP2C02G, RP2C02H, RP2C03B (RGB),
  RP2C04-0001 (RGB) ... RP2C04-0004 (RGB), RC2C05-01 (RGB) ... RC2C05-05 (RGB), RC2C05-99 (RGB), RP2C07 (PAL), UA6538 (Dendy).
- **Region (with Auto revisions)**: Auto (header / database / file name), NTSC, PAL, Dendy.
- **Use the game's suggested revisions**: with CPU and PPU on Auto, Vs. System games get the RGB PPU their header names and
  Dendy-only games the Dendy chips. Off by default.

A change restarts the game. A chip that exists in one region only also sets the timing.

Each console's menu below ends with its enhancements (off by default): **Remove sprite limit (less flicker)**, **Overclock
CPU (reduce slowdown)** (Off (the real console), +25% CPU time, +50% CPU time, +100% CPU time) and, for the Game Boy and the
Game Boy Advance, **Colour correction (LCD colours)**; for the Super NES **High-resolution Mode 7** (Off (the console's
resolution), 2x, 3x, 4x) and **Smooth Mode 7 perspective**, for the Game Boy Advance **High-resolution rotation** (the same
choices). The overclock is greyed out in RetroAchievements hardcore mode; the
sprite limit and the overclock are greyed out during netplay and while a movie records or plays. See [Enhancements](enhancements.md).

### Emulation > Game Boy

- **Auto (Game Boy Color for Color games)**, **Game Boy**, **Game Boy Color**: the model. A change restarts a running
  Game Boy game.
- **Start games without a boot ROM** (default) / **Start games with BeamRacer's own boot intro**.
- **Original Game Boy boot ROM (none)…** and **Original Game Boy Color boot ROM (none)…**: pick a 256-byte or
  2304-byte boot ROM; the caption shows the chosen file's name.
- **Camera**: Webcam, Picture file…, Test pattern, then Webcam device (a list), Mirror the webcam picture, Switch the
  webcam off while minimised. For the Game Boy Camera.
- **Tilt controls…**: keys, a controller stick or the mouse tilt Kirby Tilt 'n' Tumble and other tilt cartridges.
- **Tilt with the controller's motion sensor**: a PlayStation controller driving player 1 tilts the cartridge.
- **Set controller level**: hold the controller the way you want to play, then choose this.

See [Controls](controls.md#tilt-and-camera) and [Firmware](firmware.md).

Every BIOS menu's **From library** item is greyed out, with a tooltip saying why, while the library holds no usable copy
([BIOS files in the library](firmware.md#bios-files-in-the-library)).

### Emulation > Game Boy Advance > BIOS

**Automatic (gba_bios.bin if found, else built-in)**, **Built-in (BeamRacer's own)**, **Original gba_bios.bin only**,
**From library (the copy found in the library folders)**, then **Set gba_bios.bin…**. A change restarts a running GBA game.

### Emulation > Master System / Game Gear

- **Video standard**: Auto (by the game), NTSC (60 Hz), PAL (50 Hz). The Game Gear always runs at 60 Hz.
- **Console region**: Auto (by the game), Japan, Export (USA, Europe).
- **FM sound unit**: the Japanese Master System's FM unit (on by default).
- **Light Phaser on port 1 (mouse)**: Master System light gun games; aim with the mouse, left click fires, right click
  fires off-screen.

Changing the video standard, region or FM unit restarts a running game.

### Emulation > Virtual Boy > Display

**Anaglyph (red / cyan glasses)** (default), **Left eye only (red on black)**, **Side by side (parallel viewing)**,
**Cross-eye (crossed viewing)**. Takes effect at once; the two side-by-side modes make the window twice as wide. In a VR
headset the Virtual Boy is always shown in 3-D, whatever is chosen here.

### Emulation > Pokémon Mini

**BIOS**: **Automatic (bios.min if found, else built-in)** (default), **Built-in (BeamRacer's own)**, **Original bios.min
only**, **From library (the copy found in the library folders)**, then **Set the BIOS file (bios.min)…** ([Firmware](firmware.md)).
**Rumble on the controller**: rumble-motor games shake player 1's controller. The last line shows the key of the shake
hotkey (the shock sensor).

### Emulation > Game & Watch

| Item | What it does |
|---|---|
| Artwork folder… | The folder searched first for a game's `.mgw` file (the unit's pictures, see [Opening games](opening-games.md#game--watch-artwork-mgw)). Applies at the next start of the game |
| Clear the artwork folder | Search only the game's folder and the library folder |
| Folder: … | The folder set, and what the running game shows (artwork from which file, or why not) |

The Avalonia app has the folder in its Settings window only (Settings > Game & Watch > Artwork folder, with Choose… and
Clear).

### Emulation > 3-D glasses

For Famicom 3D System and Master System 3-D glasses games, which show the left and right eye's pictures on alternate frames:
**Off (frames as the console sends them)** (default), **Anaglyph (red / cyan glasses)**, **Left eye only**, **Side by side
(parallel viewing)**, **Cross-eye (crossed viewing)**. Used only while a game drives the glasses (its 3-D mode chosen in the
game); the window changes shape when it starts or stops. Recordings, movies and netplay keep the console's own frames. See
[VR and Cardboard](vr.md).

### Emulation > Mega Drive / Genesis

- **Console**: Auto (by the game), USA (Genesis, 60 Hz), Japan (60 Hz), Europe (50 Hz).
- **Six-button pads** (on by default). Off: three-button pads, for the few older games that misread a six-button pad.
- **Low-pass filter (Model 1 sound)** (on by default).
- **Ladder effect (Model 1 FM)** (on by default).

Console and pads restart a running game; the two sound options apply at once. The 32X uses these settings too.

### Emulation > PC Engine / TurboGrafx-16

- **Console**: Auto (by the game), PC Engine (Japan), TurboGrafx-16 (USA). Auto puts a "(Japan)" game on a PC Engine and
  others on a TurboGrafx-16 (a few games refuse the other one).
- **Multitap (5 players)** (on by default): players 2-5 answer only with it.
- **Six-button pads** (off by default): Avenue Pad 6 pads (buttons III-VI). Off: two-button pads, which every game reads.

Each change restarts a running game. The SuperGrafx uses these settings too.

### Emulation > 32X > BIOS

**Automatic (the original files if found, else built-in)**, **Built-in (BeamRacer's own)**, **Original files only**,
**From library (all three files found in the library folders)**, then **Set the 32X BIOS files…** (select all three files). A change restarts a running 32X game.

### Emulation > Sega CD

- **BIOS**: **Automatic (the original for the disc's region if found, else built-in)**, **Built-in (BeamRacer's own)**,
  **Original files only**, **From library (the disc's region first)**, then **Set the USA (Sega CD) BIOS…**, **Set the Europe (Mega-CD) BIOS…**, **Set the Japan
  (Mega-CD) BIOS…** (a 128 KB file, copied into the data folder as `bios_CD_U.bin`, `bios_CD_E.bin` or `bios_CD_J.bin`).
- **RAM cartridge**: **None**, **8 KB**, **32 KB**, **128 KB**, **512 KB**: the backup RAM cartridge in the cartridge slot.
  Its contents are saved with the console's own 8 KB backup RAM in the game's save file.

A change restarts a running disc. The Sega CD uses the Mega Drive's region and pad settings.

### Emulation > Commodore (VIC-20 / C64)

- **Video standard**: Auto (by the file name: PAL for European releases), NTSC (60 Hz), PAL (50 Hz).
- **Firmware**: Automatic (the originals if set, else built-in), Built-in (BeamRacer's own), Original ROMs only; **Set VIC-20 ROMs
  (zip or folder)…**, **Set C64 ROMs (zip or folder)…**, **Set 1541 drive ROM (zip or file)…**, **Forget the original
  ROMs**. See [Firmware](firmware.md).
- **C64 SID**: 6581 (original), 8580 (later C64s).
- **VIC-20 memory**: Auto (the expansion the program or cartridge needs), None (5 KB), 3 KB, 8 KB, 16 KB, 24 KB, 32 KB (with BLK5).
- **Border**: Normal (as a TV showed it), Full, None (the picture only).
- **Joystick in port 1 (C64)**: most C64 games read port 2; turn this on for the few that read port 1.

Every item except the joystick port restarts a running game.

### Emulation > MSX / MSX2

- **Machine**: Auto (MSX2 for games in an MSX2 folder or named `.mx2`, else MSX), MSX, MSX2 (an MSX2 also runs MSX games).
- **Region**: Auto (by the file name: Japan unless it names Europe or the USA), Japan (JIS keyboard, yen sign), Europe, USA
  (international keyboard). It sets the keyboard layout the game reads and, with Video on Auto, 50 Hz for Europe.
- **Video**: Auto (by the region), 60 Hz, 50 Hz.
- **BIOS**: Automatic (the originals if set, else built-in), Built-in (BeamRacer's own), Original ROMs only, From library (the ROMs found in the library folders); **Set main ROM
  (32 KB)…**, **Set MSX2 SUB-ROM (16 KB)…**, **Set disk ROM (16 KB)…**, **Forget the original ROMs**. See [Firmware](firmware.md).
- **FM unit (MSX-MUSIC)**: the YM2413 sound cartridge (on by default).
- **Mouse in port 1 (MSX2)**: a mouse instead of joystick 1, moved by the PC mouse while the keyboard is captured.

Every item restarts a running MSX game.

### Emulation > FM Towns

- **Firmware**: Automatic (your ROMs, else the library's), Original ROMs only, From the library; **Set the FM Towns ROMs (folder
  or zip)…**, **Forget the ROMs**. BeamRacer has no FM Towns boot ROM of its own yet, so a game needs the ROMs. See [Firmware](firmware.md).
- **Mouse in pad port 2**: the Towns mouse in the second pad port. It follows your mouse while the keyboard is captured
  (**Scroll Lock**); the pointer is then hidden and held in the picture.

### Emulation > Nintendo 64

- **Save type**: **Automatic (the game list)**, **EEPROM 4 Kbit**, **EEPROM 16 Kbit**, **SRAM (32 KB)**, **FlashRAM (128 KB)**.
  The game list knows most games' chip; otherwise the game's first access decides. Pick one for a game that saves wrongly.
- **Expansion Pak (8 MB)** (on by default): 4 MB more memory, as with the Expansion Pak plugged in.
- **Controllers plugged in**: 1 to 4 (4 by default): how many controllers the games find.
- **Pak in controller 1** to **4**: **Controller Pak**, **Rumble Pak** or **None** (controller 1 has a Controller Pak by
  default, the others none). A Controller Pak's contents are kept in the game's save file after the cartridge's save; a
  Rumble Pak's motor runs that player's controller's motors.

Each of them restarts a running Nintendo 64 game (the game finds them at power on); its saves are kept.

### Emulation > Saturn

- **Set the BIOS file…**: picks a Saturn BIOS (512 KB) used for every region, read where it is (its name is shown once set).
  **Use the library's BIOS (forget the file)** goes back to the BIOS found in the library folders, the disc's region first
  (1.01 for Japan, 1.01a for North America and Europe). BeamRacer has no Saturn BIOS of its own. See [Firmware](firmware.md).
- **Region**: **Automatic (the disc's)**, **Japan**, **North America**, **Europe (50 Hz)**. Automatic runs a disc made for
  North America as North American, else a Japanese one as Japanese, else a European one as European (by the areas its first
  sector lists).
- **Set the clock at power on** (on by default): the console's clock starts at your computer's time. Off, the clock is unset,
  as on a console with a flat battery, and the BIOS asks for the language and the date and time first.

Each of them restarts a running Saturn game.

### Emulation > PlayStation

- **BIOS**: **Your BIOS file (recommended)** or **BeamRacer's built-in (no file needed; fewer games run)**. **Set the BIOS
  file…** picks a BIOS (512 KB) used for every region, read where it is (its name is shown once set); **Use the library's BIOS
  (forget the file)** goes back to the BIOS found in the library folders for the disc's region. The built-in BIOS boots the
  disc at once (no logo or intro) and shows a plain screen without a disc. See [Firmware](firmware.md).
- **Fast boot (skip the BIOS intro)**: the game starts where the BIOS would show its intro.
- **Precise geometry (PGXP, less wobble)**: 3D vertices keep the GTE's full precision and depth, so models wobble and jitter
  less. On its own the vertices are still rounded to whole pixels.
- **Perspective-correct textures**: textures on 3D polygons follow their depth instead of warping. Needs precise geometry.
- **Subpixel rasterising**: 3D edges fall between pixels instead of snapping to them. Needs precise geometry.
- **Internal resolution**: **1x (the console's resolution)**, **2x** to **8x**: the picture drawn at that many times the
  console's resolution.
- **True colour (no dithering)**: 24-bit colour, no dither; off keeps the console's 15-bit look.
- **Widescreen (16:9)**: 3D drawn narrower and the picture shown 16:9; 2D is stretched. Needs precise geometry.
- **Texture filtering (bilinear)**, with **Keep 2D sharp** (on by default): textures blended smoothly; sprites and 2D screens
  keep their sharp texels.
- **Memory card in slot 2**: a second memory card (saved with the first in the game's save once anything is on it).
- **Every game uses the shared memory cards**: one pair of cards for every game, as on a console, instead of each game's own;
  a game can still choose its own in [File > Memory cards](saves-and-states.md#memory-cards). Applies at the next start of
  the game.
- **Pads start in analog mode (DualShock)**: the pads come up in analog mode, as if Analog were pressed (the Analog row
  still switches it).
- **Sound interpolation**: Gaussian (console), the default, Cubic, Sinc, None / linear: how the voices read between their
  samples for what you hear ([Sound](sound.md#super-nes-and-playstation-sound-interpolation)). Applies at once.

The BIOS and fast boot restart a running PlayStation game; the card is put in or taken out at once, the analog mode applies at
the next reset, and the picture switches and the sound interpolation apply at once. The picture switches change only the
picture (the game runs exactly as on the console), so they work in netplay, movies and hardcore mode. See
[Enhancements](enhancements.md#playstation-picture-enhancements).

### Emulation > Atari computers (400 / 800 / XL / XE)

- **Model**: 400 / 800 (48 KB), 800XL (64 KB), 130XE (128 KB, banked).
- **Video standard**: Auto (by the file name), NTSC (60 Hz), PAL (50 Hz).
- **Operating system**: Automatic (your originals if set, else the library's, else built-in), Built-in (BeamRacer's own),
  From the library (the OS and BASIC the library scan found); **Set the original ROMs
  (zip, folder or file)…**, **Forget the original ROMs**. See [Firmware](firmware.md).
- **Overclock CPU (reduce slowdown)**: Off (the real computer), +25%, +50%, +100% CPU time; greyed out in hardcore mode and
  during netplay and while a movie records or plays. Applies at once. See [Enhancements](enhancements.md).

Every other item restarts a running game.

### Emulation > Platforms

Shown only while a plugin platform's game runs and the platform has commands: the commands, with their shortcuts (plugin
shortcuts always need Ctrl, Alt or Shift). A plugin platform's settings are its [page of the Settings
window](settings-window.md#plugin-platforms).

## Media (computers, discs)

Shown while a game of a system with drives runs: the VIC-20, C64, MSX, Atari computers, FM Towns, Sega CD and PlayStation. For the Sega CD it has one drive, **CD drive**, with the game's discs (the
disc opened and its "(Disc n)" siblings), **Next disk** and **Eject**; a swap opens and closes the drive's tray.
For the computers: One submenu per drive (the datasette, disk drive 8 or the MSX's drive A or the Atari's disk drive 1 and program recorder, the cartridge port): the images of
the game's set (pick one to insert it), **Next disk**, the sides of a two-sided disk, **Eject**, **Write protect** and **Revert
disk to the original…**. Disk writes go to a copy kept with the game's saves, never into your image; Revert throws that copy
away. In netplay only the host changes disks; during a movie the changes come from the movie. **Next disk** is also the Switch
disk side hotkey.

## Disk (NES only)

Rebuilt each time it opens:

| Item | Shortcut | What it does |
|---|---|---|
| Eject disk | | checked while no disk is in the drive |
| Insert disk 1 side A, Insert disk 1 side B, ... | | one item per side of the loaded disk image |
| Switch side / next disk | F9 | |

The FDS BIOS (disksys.rom or BeamRacer's own) is chosen in the Settings window's [NES](settings-window.md#nes) page; it
applies from the next disk game loaded.

## View

| Item | Shortcut | What it does |
|---|---|---|
| Scale | | 1x ... 5x (window size; default 3x) |
| Show FPS | | |
| On-screen display | | submenu, below |
| Aspect ratio | | Square pixels (1:1), NTSC pixel aspect (8:7), 4:3 stretch |
| Video signal | | RGB (the console's pixels), S-Video (soft colour), Composite (colour bleed, artifacts, dot crawl), RF (composite with aerial noise); then Blend alternate fields (as seen on a CRT) |
| Filter | | Nearest (sharp), Sharp bilinear (clean, even pixels), Smooth (bilinear), Scanlines, CRT (scanlines + bloom + phosphor mask); then CRT: curved screen (Direct3D) |
| TV frame | | None, 70s wood console, 80s silver portable, 90s black TV, Arcade cabinet, Grey brick handheld, Pocket colour handheld, Wide handheld, Tiny handheld (the list stays open on a choice); Glass over the picture (off = pure pixels); Handheld games (Game Boy, Color, Advance) submenu |
| Picture settings… | | the Settings window at [Video](settings-window.md#video) |
| Fullscreen | F11, Alt+Enter | Esc also leaves fullscreen |
| Palette | | NES only, below |
| Layers | | submenu, below: hide layers, change their order, the sprite limit |
| HD pack | | NES, Super NES, Game Boy / Color, Game Boy Advance, Master System, Game Gear, Mega Drive (Sega CD, 32X) and PC Engine (CD-ROM², SuperGrafx), below |
| VR headset | | starts or ends the VR view ([VR and Cardboard](vr.md)) |
| Recenter VR view | Ctrl+Shift+R | puts the screen straight in front of you again |

Integer scaling, the rotation and CRT mounting, the renderer, the sync and HDR are rows of the Settings window's
[Video](settings-window.md#video) and [Video output](settings-window.md#video-output) pages, the slowdown indicator of its
[On-screen display](settings-window.md#on-screen-display) page, the NES's
Emulate OAM corruption of its [NES](settings-window.md#nes) page and the VR view's settings of its [VR](settings-window.md#vr)
page.

**TV frame > Handheld games (Game Boy, Color, Advance)**: Auto (the matching handheld), None, Same as the TV frame, Grey
brick handheld, Pocket colour handheld, Wide handheld; **Shell colour (pocket and wide)**: Indigo, Red, Sea blue, Yellow,
Lime, Clear purple, Clear smoke; **Backlit screen (pocket and wide handhelds)**.

### View > On-screen display

| Item | Shortcut |
|---|---|
| Frame counter | . (period) |
| Lag counter (red on a lag frame) | Shift+. |
| Input display | , (comma) |
| Rerecord count | Shift+, |
| Movie mode (REC / PLAY RO / RW) | / (on by default) |
| Input display look | submenu: Text (button names), Diagram (controller drawing) (Ctrl+Shift+,), Corner (Top left, Top right, Bottom left, Bottom right), Size (Small, Medium, Large), Opacity (100%, 75%, 50%, 25%), Players (Player 1 ... Player 5) |

### View > Layers

The running game's layers, as the old emulators' layer switches: hide a background or the sprites, put one layer in front of
all others, or change a priority rule. Only the picture changes: the game reads the same collision, sprite 0 and overflow
flags and runs exactly as on the console, and save states are the same. The menu is built for the running system when it
opens. See [Display > Layers](display.md#layers) for each system's list.

| Item | What it does |
|---|---|
| one item per layer (ticked: shown) | shows or hides that layer |
| In front | The console's order, or one layer drawn in front of all others wherever it has a pixel |
| the priority options (ticked: on) | the system's own: ignore the tile priority bits, put plane B in front of plane A and the like |
| Reset all | every layer shown, the console's order, every option off |
| Remove sprite limit (less flicker) | the running system's sprite limit (the NES's own setting, or the system's enhancement, the same one as in its Emulation menu) |

The switches are kept for each system until the app closes; they are not saved. They are greyed out ("- off in netplay",
"- off while a movie records or plays", "- off in hardcore mode") in netplay, while a movie or the TAS editor records or
plays, and in RetroAchievements hardcore mode: the picture is then the console's, and the choice comes back afterwards.
Lua scripts change the same switches ([layers](../lua/reference.md#layers)). Hotkeys can show or hide the first eight
layers and reset all ("Layers: show / hide layer 1" ... "Layers: reset all", unbound until you bind them in
[Hotkeys](hotkeys.md)); the menu shows a bound key next to its item.

### View > Palette (NES only)

Default (2C02), NTSC composite (generated), RGB 2C03/2C05, RGB 2C04-0001, RGB 2C04-0002, RGB 2C04-0003, RGB 2C04-0004,
Greyscale, Classic green, Custom: (none) (enabled once a file is loaded). The .pal file and the NTSC palette's Hue,
Saturation, Brightness, Contrast and Gamma are rows of the Settings window's [Video](settings-window.md#video) page.

### View > HD pack

**Use HD pack** (on by default), **Load HD pack for this game…**, **Forget chosen pack (use the HdPacks folder)**, a
status line ("No HD pack active" or "Active: <name> (<n>x, last frame <ms> ms)"), **Open HdPacks folder**; then
**Record HD pack** (NES, Super NES, Game Boy / Color, Game Boy Advance, Master System, Game Gear, Mega Drive and PC Engine games; "Stop recording HD pack (<n> tiles)" while recording) and **Recording
scale** (1x, 2x, 3x, 4x). See the [HD packs tutorial](../tools/hd-packs.md).

## Input

| Item | What it does |
|---|---|
| Controllers, buttons & hotkeys… | the Controllers dialog ([Controls](controls.md)) |
| Port 1, Port 2 | NES only: Controller, Zapper (mouse: left = shoot, right = shoot off-screen), Arkanoid paddle (mouse X, left click = button), Power Pad side A (keys 1-4 / Q-R / A-F), Power Pad side B (keys 1-4 / Q-R / A-F) |
| Expansion port (Famicom) | NES only: None, Famicom 4-player adapter (players 3/4), Arkanoid paddle (Famicom), Family BASIC keyboard and Data Recorder, Bandai Hyper Shot (with the Zapper in port 2), Jissen Mahjong controller |
| Datach barcode… | NES only; greyed out unless a Datach game runs: the barcode window (number, Swipe, Made-up number, Close; the cross-platform app lists the numbers swiped before under the box, the Windows app in its drop-down) ([Datach barcodes](controls.md#datach-barcodes)) |
| Autofire / autohold (TAS) | Autohold (held every frame) and Autofire (pressed every other frame), each with Player 1 ... (A, B, Select, Start, Up, Down, Left, Right); Autofire on odd frames (instead of even); Clear all |
| Microphone: hold M (Famicom player 2 mic) | NES only: label naming the microphone key |
| Keyboard capture | computers (shown with no game and while a system with a keyboard runs): every PC key goes to the emulated keyboard ([Computer keyboards](controls.md#computer-keyboards)) |
| Type characters (symbolic keyboard) | computers: while capturing, typed characters are typed with the machine's own keys |
| Paste text into the machine | computers: types the clipboard's text |
| Stop typing | cancels a paste |

The Four Score, Choose devices by the game and the turbo rate are rows of the Settings window's [Input](settings-window.md#input)
page.

## Tools

| Item | Shortcut | Notes |
|---|---|---|
| RetroAchievements | | submenu, below. Reads "RetroAchievements: <user>" when logged in |
| Cheats… | | all systems (the running system's codes, [Cheat codes](../tools/cheat-codes.md#which-systems)); blocked in hardcore |
| RAM Search… | Ctrl+F | all systems; blocked in hardcore |
| Lua Script Window… | Ctrl+L | all systems (hooks, registers and the Mesen API on every system; the few NES-only functions raise an error elsewhere); blocked in hardcore |
| TAS Editor… | Ctrl+Shift+T | every system with a game (not the music player); blocked in hardcore and netplay |
| Chip Studio… | | all systems, with or without a game: a tracker for any emulated sound chip ([Chip studio](../tools/chip-studio.md)) |

See the [tool tutorials](../tools/index.md) and the [Lua manual](../lua/index.md).

### Tools > RetroAchievements

| Item | Notes |
|---|---|
| Not logged in / Logged in as <user> - hardcore - <points> | greyed-out status line |
| Log in… / Log out | |
| Switch user… | "Unlocks still waiting to be sent stay with the user who earned them." |
| Your profile on RetroAchievements.org | |
| Game page on RetroAchievements.org | |
| Hardcore mode | turning it on restarts the game |
| Remove Windows notification registration | greyed out ("- nothing is registered") until a Windows notification was shown |
| Achievements & leaderboards… | the achievements window |

The unlock sound and where the notifications show are rows of the Settings window's [Achievements](settings-window.md#achievements)
page. See [RetroAchievements](achievements.md).

## Netplay

| Item | Notes |
|---|---|
| Host game… | needs a game loaded |
| Join game… | |
| Disconnect | |
| Session speed | 50%, 75%, 100%, 125%, 150%, 200%, 250%, 300%; host only; below 100% refused if a player is in hardcore |
| Statistics… | live window: player, ping, input delay, netcode, session speed, rollbacks |

Allow sending games to players is a row of the Settings window's [Netplay](settings-window.md#netplay) page, and the No-Intro
DAT folder of its [Library and folders](settings-window.md#library-and-folders) page. See [Netplay](netplay.md).

## Debug

| Item | Shortcut | Systems | Notes |
|---|---|---|---|
| Debugger… | Ctrl+D | NES; the processor debugger on the Super NES (with the SA-1 and the Super FX), Game Boy, Game Boy Color, GBA, Mega Drive (with the Sega CD and the 32X's two SH-2s), Master System, Game Gear, SG-1000, PC Engine, SuperGrafx, MSX, Commodore 64, VIC-20, PlayStation, Nintendo 64 (the VR4300 and the RSP), Saturn (its two SH-2s), Virtual Boy, Pokémon mini, FM Towns, Game & Watch and the Atari systems (2600, 7800, 5200, 8-bit, Lynx, Jaguar) ([Debugger](../tools/debugger.md)) | blocked in hardcore and during netplay; rewind and run-ahead are off while it is open |
| Code/Data Logger… | | NES; the processor debugger's logger on the Super NES, Game Boy, GBA, Mega Drive (cartridges, 32X included), Master System, Game Gear, SG-1000, PC Engine, MSX, Virtual Boy, Pokémon mini, Game & Watch, Atari 2600 and Jaguar ([Debugger](../tools/debugger.md#codedata-logger-systems-other-than-the-nes)) | blocked in hardcore and during netplay |
| Memory Viewer | | every core that lists its memory | blocked in hardcore |
| Pattern Tables & Sprites | | NES, Game Boy, Game Boy Color, Super NES, GBA, Mega Drive, 32X, Sega CD, Master System, Game Gear, SG-1000, PC Engine, SuperGrafx, Virtual Boy, Pokémon mini, Game & Watch, MSX, MSX2, Commodore 64, VIC-20, Atari 2600, 5200, 7800, 400/800/XL/XE, Lynx, Jaguar, FM Towns, Nintendo 64 (TMEM as tiles, the framebuffer as a layer) ([which viewer each has](../tools/viewers.md#which-systems)) | the tiles, the palettes and the sprites; two Sheet boxes on systems with more than two sheets |
| Nametable (Background) Viewer | | the systems of Pattern Tables & Sprites | the NES's four nametables; other systems' layers in a Layer box (BG1-BG4 and mode 7, the GBA's BG0-BG3, the Mega Drive's planes and window, the 32X's frame buffers, the Virtual Boy's frame buffers and BG maps, the 2600's objects, the Lynx's buffers...) |
| CPU / PPU Status | | NES | |
| Audio Viewer | | the systems of Pattern Tables & Sprites | one row per channel, with Mute and Solo; muting is refused in hardcore mode and during netplay |
| IDE debug server | | the systems of the Debugger | the Debug Adapter Protocol for VS Code and other IDEs, on 127.0.0.1 only (port 4711, `DebugServerPort`); off until turned on, remembered; the status bar shows it while on; blocked in hardcore and during netplay ([Debugging from an IDE](../tools/ide-debugging.md)) |
| GDB server | | the systems of the Debugger | GDB's remote protocol for GDB, Visual Studio, CLion, Ghidra, IDA, on 127.0.0.1 only (port 2345, `GdbServerPort`); as above |
| Strict hardware mode | | the systems of the Debugger | warnings about what real hardware punishes (uninitialised RAM, video writes while drawing, open bus, DMA races, sprite limits, ROM writes, misaligned accesses, unofficial opcodes; the harmless ones, such as sprite limits and ROM writes, marked information); remembered; blocked in hardcore and during netplay |
| Strict hardware warnings & profiler… | | the systems of the Debugger | the warnings, and the cycle profiler by function |
| Chip Debugger | | NES (with its expansion chip), Game Boy / Color, Master System / Game Gear, Mega Drive, PC Engine, Super NES, MSX, C64, Atari 8-bit and 5200 | the sound chip's registers and writes; capture the writes and play them in a loop on the chip alone ([Chip studio](../tools/chip-studio.md#the-chip-debugger)) |

A viewer is listed only for a running system that offers it (with no game loaded, all of them are listed). See
[Debugger and viewers](../tools/debugger.md).

## Help

A menu item's description shows in the status line at the bottom of the window while the pointer is on it (beside the
menu in full screen), so it never covers the items under it.

| Item | What it does |
|---|---|
| BeamRacer Help… (F1) | the help window: this user manual, the tool tutorials and the Lua manual, with search; works offline (see [BeamRacer help](#beamracer-help) below) |
| Licences… | BeamRacer's MIT licence and the third-party notices |
| About BeamRacer… | the version, build and commit: **BeamRacer 1.0.587** is build 587, the 587th commit of the repository, and the commit (such as c30bed5) is the exact source it was built from (-modified when built with uncommitted changes); **Copy** puts "BeamRacer 1.0.587 (build 587, commit c30bed5)" on the clipboard for a bug report, **View commit** opens it on GitHub |

### BeamRacer help

The help window shows the pages of this manual, the [tool tutorials](../tools/index.md) and the [Lua manual](../lua/index.md),
built into the app, so it works offline and always matches the version you run.

- **Contents** (left): the three parts in their own order, each page with its sections. Click a page or section to open it.
  The tree never scrolls sideways: a title too long for the pane ends in "…" and shows whole when you point at it (drag
  the divider to widen the pane).
- **Search**: type words in the search box (Ctrl+F or F3 goes there) and press Enter, or pause typing. Every result holds
  all the words and shows its page, its section and a snippet with the words in bold. Click a result to open it.
- **Back** and **Forward** (Alt+Left, Alt+Right, Backspace, or the mouse's back and forward buttons) walk the pages you
  opened; **Contents** (Alt+Home) goes to the start of the manual.
- Links: a link to another page or section opens it in the window. A link to a web address shows the address in the
  status line and opens in your browser only when you click it.
- Keys in the page: Tab and Shift+Tab move between links and Enter follows one; the arrows, Page Up, Page Down, Space,
  Home and End scroll; Ctrl+C copies the page's text. Right-click for **Copy code**, **Copy link address** and **Copy page
  text**. Esc closes the window.

**Context help**: F1 in a window opens the help at that window's page. In Controllers it opens the page of the tab on show
(Players, Buttons, Hotkeys, Keyboard); in the Library, the library page (or the systems view's section); in the main
window while the NSF player or music player shows, the player's page; elsewhere, the start of the manual. The windows
with their own page are Controllers, Library, Cheats, the cheat database, RAM Search, the Debugger, the Code/Data Logger,
the memory, pattern, nametable, audio and status viewers, the Lua window and its canvases, the TAS editor, Netplay (host,
join, statistics), RetroAchievements and its login, Render to video, Display, NTSC adjust, Tilt controls, Vs. System DIP
switches, platform settings, Plugins and VR settings. While a window captures keys (a button being set in Controllers,
or the computer keyboard captured for a game), F1 goes there instead.

## Items that hide per system

While a game is loaded, only the running system's items show; the other systems' are hidden and disabled. With no game
loaded (at start, or after **Close game**) every system's items show, so you can set them up before opening a game. Each
item is tagged with the systems it belongs to (`ForSystems` in the code); a family counts as one.

| Item | Shown for |
|---|---|
| Emulation > Game Boy | Game Boy, Game Boy Color |
| Emulation > Super NES | Super NES (also Sufami Turbo and Satellaview games, which run on it) |
| Emulation > Game Boy Advance | Game Boy Advance |
| Emulation > Master System / Game Gear | SG-1000, Master System, Game Gear |
| Emulation > Virtual Boy | Virtual Boy |
| Emulation > 3-D glasses | NES, Master System |
| Emulation > Pokémon Mini | Pokémon Mini |
| Emulation > Game & Watch | Game & Watch |
| Emulation > Mega Drive / Genesis | Mega Drive, 32X, Sega CD |
| Emulation > PC Engine / TurboGrafx-16 | PC Engine, SuperGrafx, PC Engine CD |
| Emulation > 32X | 32X |
| Emulation > Sega CD | Sega CD |
| Emulation > Commodore | VIC-20, Commodore 64 |
| Emulation > MSX / MSX2 | MSX, MSX2 |
| Emulation > PlayStation | PlayStation |
| Emulation > Nintendo 64 | Nintendo 64 |
| Emulation > Saturn | Saturn |
| Emulation > Platforms | a plugin platform whose game runs and has commands |
| View > TV frame > Handheld games | Game Boy, Game Boy Color, Game Boy Advance |
| View > HD pack | NES, Super NES, Game Boy, Game Boy Color, Game Boy Advance, Master System, Game Gear, Mega Drive, Sega CD, 32X, PC Engine, PC Engine CD, SuperGrafx |
| Input > Keyboard capture, Type characters, Paste text, Stop typing | systems with a keyboard |
| the items below | NES only |

When a game of another system starts, the Debugger, the code/data logger and the CPU / PPU status windows close at once (the
processor debugger closes when any other game starts).
The shared viewers (memory, pattern, nametable and audio) close at their next refresh on any change of system, and the
audio viewer unmutes its channels when it closes. The RAM Search window stays open.
NES only:

- the **Disk** menu, and the Debug item for the CPU / PPU status (the debugger and the code/data logger also open on the systems
  in [their table](../tools/debugger.md#which-systems))
- Emulation > **Console revision**
- View > **Palette** (View > **Layers** is for every system with layer switches)
- Input > **Port 1**, **Port 2**, **Expansion port (Famicom)**, **Microphone**, the Family BASIC keyboard mode, **Tape** and **Datach barcode…**
- Emulation > **Vs. System DIP switches…** (greyed out unless a Vs. System game runs)

![The main window while a Mega Drive game runs: the menu bar has File, Emulation, View, Input, Tools, Netplay and Help](../img/manual/main-window-mega-drive.png)

## Other windows' menus

- **TAS editor**: File (New project (from power on), New project from the current state, New project from the last movie
  (Movie menu), Open movie (.nesmov / .fm2 / .bk2)… Ctrl+O, Save Ctrl+S, Save as…, Export FCEUX .fm2… (NES; "- NES games only"
  elsewhere), Export BizHawk .bk2…, Close), Edit, Markers, Branches, Options (Pause at the end of the input log, Re-sync the emulation after editing
  the past (auto-restore), Greenzone memory 128 MB ... 2048 MB, Autosave Off / Every 1, 2, 5, 10 min). Keys in
  [Hotkeys](hotkeys.md#tas-editor).
- **Library**: see [The library](library.md).

Next: [Android menu](menus-android.md)
