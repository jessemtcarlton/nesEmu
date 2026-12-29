# Android menu ("Pit stop")

[Manual contents](index.md)

The Android app has one slide-out menu panel, headed "Pit stop". It is built by `BuildPanel` in
`src/NesAndroid/MainActivity.Menu.cs` and the files it calls. Labels are quoted as the code has them.

## Opening and closing

- Open: the ☰ button on the screen, the controller's Mode / Home button or both sticks pressed in (L3 + R3) (the **Open
  menu** hotkey, rebindable), or a keyboard's Menu key. On a TV, also Back (see [Google TV and Android TV](tv.md)).
- Close: the ✕ button, a tap outside the panel, Back, or B / Start on a controller.
- Under the heading, the panel shows the game's name ("No game loaded" without one) and its state: RUNNING, PAUSED,
  PAUSED WHILE THE MENU IS OPEN, NETPLAY (RUNNING), or OPEN A GAME FROM THE LIBRARY.
- **Cardboard** (next to ✕, with a game loaded) opens the [Cardboard view](vr.md#cardboard-android) at once.
- A strip of section tabs under the heading jumps to each section (a folded section opens). The tab of the section in view
  is underlined with the beam and scrolls into view as the list scrolls. With a controller, the d-pad moves through the
  tabs and rows and A presses.
- Each section starts with a band: a raised strip with the beam mark, the section's name in cyan capitals and a chevron.
  Tap the band (or press A on it) to fold the section to its band (▸) or open it again (▾); folded sections stay folded
  the next time the menu opens. While a section's band has scrolled out of sight, a copy of it stays pinned over the top of
  the list (with ▲: tap it to go back to the section's start). A row that the focus moves to (D-pad, pad) is scrolled to sit
  below the pinned band, never under it. The next section's band pushes it up out of the way. Names
  with "&" are spelt with "and" on the bands (the band's lettering has no "&").

![The menu panel with a Virtual Boy game: the Cardboard button next to ✕, the section tabs with SAVE / LOAD STATE underlined, and the Save / load state band at the top of the list](../img/manual/android-menu-sections.png)

At the top: **Pause while menu is open** (a toggle; during netplay the game keeps running: "pausing one side would stall
the other player").

Each system's section (Game Boy, Super NES, ..., Commodore, NES console revision, Debugger and viewers) and the NES rows of the shared
sections (NES ports, NES picture and palette, FDS BIOS, Overclock CPU (reduce slowdown), .fm2 export, Reset lag count) are
left out while a game of another system runs, and captions speak of the running system only (for example **Sound** says
whether the running system's sound is stereo); a family counts as one (the Mega Drive / Genesis section shows for Mega Drive, 32X and Sega CD games, Game Boy
for Game Boy and Game Boy Color, Master System / Game Gear for the SG-1000 too, PC Engine for the SuperGrafx and PC Engine
CD, MSX / MSX2 for both MSX models). With no game loaded, everything is shown, so settings can be made before a game is opened.

## Game

- **Open game…**, **Library…**
- **Close game** (with a game loaded): ends the game and opens the library, on its Systems view when the folders hold more
  than one system ([Close game](saves-and-states.md#close-game))
- **Quit BeamRacer…** (on a TV only, below Close game: asks "Quit BeamRacer?"; holding Back asks the same)
- **Reset**, **Pause** / **Resume ▶**, **Screenshot** (saved to Pictures/BeamRacer)
- **Cheats…**, **RAM search…**, **Lua script…** (all systems; Cheats takes the running system's codes). Cheats, RAM search and Lua are refused in
  hardcore.
- **Patch (IPS / UPS / BPS)**: **Play as** (None (unpatched) and each remembered patch, shown when the ROM has some),
  **Apply patch…**, **Remove patch**. A caption names the patch in use: "Patched with ...: its own saves, states and
  cheats."
- **FDS disk** (Famicom Disk System games): Eject, Disk 1A, Disk 1B, ...
- **FDS BIOS** (NES only): Auto, Built-in, Original only, Library; **Set disksys.rom…** (reads "Set disksys.rom… (set)" once a
  file is installed).
- **Insert coin (Vs.)**, **Vs. System DIP switches…** (Vs. System games)
- **Battery saves**: **Export battery save…**, **Import battery save…** (games with a battery), **Export all saves
  (.zip)…**, **Import all saves (.zip)…**

## RetroAchievements

**Log in…** / **Log out**, **Switch user…**, **Achievements…**, **Profile (web)**, **Game page (web)**, **Hardcore
mode**. Caption: "Hardcore: no save-state loading, rewind, slow motion, frame advance, cheats, movie playback, Lua, RAM search, the TAS editor, the debugger, the memory viewer, the code/data logger, overclock, reduce slowdown and plugin commands that change the game. Turning it on restarts the game." See [RetroAchievements](achievements.md).

## Save / load state

A strip of ten slot cards (Slot 0 to Slot 9), each with its thumbnail and the date and time it was saved ("empty"
otherwise); the chosen slot is outlined. Below: **Save to slot N** and **Load slot N**. "Load a game first." without a
game; "Save states are not available during netplay." in netplay. Loading is refused in hardcore.

**Auto states**: a card per auto state of the game ("On close" and "Autosave 1" to "Autosave 3", each with its thumbnail and
time; tap to load; "No auto states for this game yet." otherwise), then **Save a state when the game closes** (on by
default), **Resume when a game opens** (Ask, Always, Never) and **Autosave every** (Off, 1, 2, 5, 10 min). See
[Auto states](saves-and-states.md#auto-states).

## Input

- A caption lists the connected controllers.
- **Controllers, buttons & hotkeys…**: the controller setup screen (see [Controls](controls.md#android-controller-setup)).
- **NES ports** (NES only): **Port 1**, **Port 2**: Controller, Zapper (tap to shoot), Arkanoid paddle (drag, tap), Power Pad side A,
  Power Pad side B.
- **Expansion port** (NES only): None, Famicom 4-player, Arkanoid (FC), Family BASIC, Hyper Shot (with Port 2 > Zapper), Jissen Mahjong.
- **Datach barcode…** (NES only; greyed out unless a Datach game runs, "Only Datach games have a barcode reader."): type a barcode
  number or tap one swiped before, then **Swipe**; **Made-up number**, **Close** (see [Datach barcodes](controls.md#datach-barcodes)).
- **Four Score (4 players)** (NES only), **Choose devices by the game** (NES only).
- **Turbo rate** (a − / + stepper, "N / s").
- **Touch d-pad**: 8-way (diagonals), 4-way.
- **Show turbo buttons**, **Microphone button (Famicom)** (NES only).

## Display

- **Display settings…**: the Display screen (see [Settings](settings.md#android-display-screen)).
- **Keep clear of camera cutout & rounded corners**
- **Show FPS**
- **Slowdown indicator (a red mark when the emulation slows down)**
- **NES picture and palette** (NES only): **Emulate OAM corruption (accurate sprite glitches)**, **Use HD pack**,
  **Load HD pack (zip)…** (with a status caption), **Palette** (a list), **Load .pal file…**, **NTSC adjust…**
- **HD pack** (Super NES, Game Boy / Color, Game Boy Advance, Master System and Game Gear): **Use HD pack**, **Load HD pack (zip)…**, **Record HD
  pack** ("Stop recording HD pack (<n> tiles)" while recording), **Recording scale** (1x to 4x), a status caption

The sections of the Game Boy, Super NES, Game Boy Advance, Master System / Game Gear, Mega Drive / Genesis, PC Engine /
TurboGrafx-16 and MSX / MSX2 end with their enhancements (off by default; the sprite limit and overclock are greyed out during netplay and movies): **Remove sprite limit (less flicker)**, **Overclock
CPU (reduce slowdown)** (Off, +25%, +50%, +100%; greyed out in hardcore mode) and, for the Game Boy and the Game Boy
Advance, **Colour correction (LCD colours)**, with a caption. See [Enhancements](enhancements.md).

## Layers

With a game of a system that has layer switches (see [Display > Layers](display.md#layers)): a caption ("Only the picture
changes; the game runs as on the console. Not saved.", or why the switches are off), one switch per layer (on: shown),
**In front** (Console's order, or one layer), the system's priority options, **Reset all** and **Remove sprite limit (less flicker)**
(the NES's own setting, or the system's enhancement). In netplay, while a movie records or plays and in hardcore mode the
switches are greyed out, the caption says why ("Layer switches off in netplay.") and the picture is the console's.

## Cardboard & 3-D

![The Cardboard and 3-D section with an NES game: Cardboard view, Cardboard viewer…, the 3-D glasses games choice and the red / blue 3-D pictures choice](../img/manual/android-menu-cardboard.png)

For every system, right after Display:

- **Cardboard view** (with a game loaded) and **Cardboard viewer…** (the viewer's lens profile: scan its QR code, or type
  its numbers). The caption says what the view shows for the running game: "This Virtual Boy game shows in 3-D, each eye its
  own picture", "This game is driving its 3-D glasses: it shows in 3-D", "This game's red / blue picture is split between the
  eyes: it shows in 3-D" or "This game shows on a big flat screen."
- **3-D glasses games** (NES and Master System only: Off, Anaglyph, Left eye, Side by side, Cross-eye): how Famicom 3D System
  and Master System 3-D glasses games show while they drive the glasses.
- **Red / blue 3-D pictures in Cardboard** (every system but the Virtual Boy: Off, Auto, Split; Auto by default, and it acts only on
  the games on the list in [VR and Cardboard](vr.md)): for games
  that draw their own red / blue 3-D mode, such as the US Rad Racer.

See [VR and Cardboard](vr.md).

## Game Boy

- **Model**: Auto, Game Boy, Game Boy Color.
- **Start-up**: Start the game, BeamRacer intro.
- **Original Game Boy boot ROM…**, **Original Game Boy Color boot ROM…**, **Forget the original boot ROMs**.
- **Camera (Game Boy Camera)**: **Camera sees** (Phone camera, Picture, Test pattern), **Which camera** (Front, Back),
  **Mirror the front camera**, **Choose picture…**.
- **Tilt (Kirby Tilt 'n' Tumble, Command Master)**: **Set current position as level**, **Tilt sensitivity** (0.5×, 1×,
  1.5×, 2×). "This device has no motion sensor: tilt games stay level." when it has none.

## Super NES

**Video standard**: Auto, NTSC (60 Hz), PAL (50 Hz). "Auto: the one the cartridge was made for. A change restarts a
running Super NES game."

**Super FX timing**: Match emulators (the default), Match documentation. How long the Super FX's loads from its RAM and its
pixel cache's writes take: as Mesen 2, Mesen-S and bsnes give them (measured, they agree), or as Nintendo's SNES Development
Manual gives them (a Super FX 2 game measured drew about 6% slower). A change restarts a running Super FX game; a save state and a
movie keep the timing they were made with. Not during netplay.

## Game Boy Advance

**BIOS**: Auto, Built-in, gba_bios.bin, Library; **Set gba_bios.bin…** ("(set)" once set).

## Master System / Game Gear

**Video standard** (Auto, NTSC (60 Hz), PAL (50 Hz)), **Console region** (Auto, Japan, Export), **FM sound unit (Japanese
consoles)**. A change restarts a running game.

## Virtual Boy

**Display** (Anaglyph, Left eye, Side by side, Cross-eye). Takes effect at once.

## Pokémon Mini

**BIOS** (Auto, Built-in, bios.min, Library), **Set the BIOS file (bios.min)…** ("(set)" once set; Auto uses your bios.min
when set, else BeamRacer's built-in BIOS; a change restarts a running Pokémon Mini game), **Shake the phone to shake the
game** and **Rumble on the phone's vibrator** (switches). Games with a shock sensor react to a firm flick of the phone or
the on-screen SHAKE button; a device without an accelerometer says so in the caption.

## Mega Drive / Genesis

**Console** (Auto, USA (60 Hz), Japan (60 Hz), Europe (50 Hz)), **Six-button pads**, **Low-pass filter (Model 1 sound)**,
**Ladder effect (Model 1 FM)**. Console and pads restart a running game.

## PC Engine / TurboGrafx-16

**Console** (Auto, PC Engine (Japan), TurboGrafx-16 (USA)), **Multitap (5 players)**, **Six-button pads**. "Auto: a
"(Japan)" game on a PC Engine, others on a TurboGrafx-16." A change restarts a running game.

## 32X

**BIOS**: Auto, Built-in, Original files, Library (all three found in the library); **Import the 32X BIOS files…** (choose all three: `32X_G_BIOS.BIN`,
`32X_M_BIOS.BIN`, `32X_S_BIOS.BIN`). The 32X uses the Mega Drive settings above.

## Sega CD / Mega-CD

**BIOS**: Auto, Built-in, Original files, Library (the disc's region first); **Import a Sega CD BIOS (USA)…**, **(Europe)…**, **(Japan)…** (a 128 KB
file each); **RAM cartridge** (None, 8 KB, 32 KB, 128 KB, 512 KB). The caption names the regions whose BIOS was imported. A
change restarts a running disc. Discs open from the library folder; the Sega CD uses the Mega Drive settings above.

## Commodore VIC-20 / 64

**Video standard** (Auto, NTSC (60 Hz), PAL (50 Hz)), **Firmware** (Auto, Built-in, Original ROMs), **Import VIC-20 ROM set
(zip)…**, **Import C64 ROM set (zip)…**, **Import 1541 drive ROM (zip)…**, **C64 SID** (6581, 8580), **VIC-20 memory** (Auto,
None, 3 KB, 8 KB, 16 KB, 24 KB, 32 KB), **Border** (Normal, Full, None), **C64 joystick in port 1**. All but the joystick port
restart a running game; none can change during netplay.

## Atari 400 / 800 / XL / XE

**Model** (400 / 800, 800XL, 130XE), **Video standard** (Auto, NTSC (60 Hz), PAL (50 Hz)), **Operating system** (Auto, Built-in, From library),
**Import Atari OS / BASIC ROMs (zip or file)…**. Each restarts a running game; none can change during netplay. Then
**Overclock CPU (reduce slowdown)** (Off, +25%, +50%, +100%; greyed out in hardcore mode, during netplay and while a movie records or plays), which applies at once, with a
caption. See [Enhancements](enhancements.md).
## MSX / MSX2

**Machine** (Auto, MSX, MSX2), **Region (keyboard)** (Auto, Japan, Europe, USA), **Video** (Auto, 60 Hz, 50 Hz), **BIOS** (Auto,
Built-in, Original ROMs, Library), **Import MSX main ROM (32 KB)…**, **Import MSX2 SUB-ROM (16 KB)…**, **Import disk ROM (16 KB)…**,
**FM unit (MSX-MUSIC)**, **Mouse in port 1 (MSX2)**. All restart a running MSX game; the choices cannot change during netplay.

## FM Towns

**Firmware** (Auto, Original ROMs, From library), **Import FM Towns ROM set (zip)…**, **Mouse in pad port 2 (drag on the picture, tap to
click)**. The FM Towns needs your own ROMs. Floppy images (`.d88`, `.d77`, `.hdm`) and CD images (`.cue`, `.ccd`, `.iso`, `.chd`) open; open a CD
from the library folder that holds its track files. Changes apply to the next game.

## Keyboard & media

Shown while a computer or a Sega CD disc runs (the Sega CD: only its CD drive, with the game's discs, next disc and eject): **On-screen keyboard**, **Keyboard opacity**, **Paste text**, **Stop typing** (see
[Computer keyboards](controls.md#computer-keyboards)), then one row per drive with its images, next disk, eject, write protect
and revert.

## Music player

The music player is not in this menu: it replaces the picture while a music rip or a playlist plays, and its controls are on the
player's screen (the track list, the transport, Shuffle and Repeat, the list's **Up**, **Down**, **Remove**, **Rename**, **Add to
playlist**, **Save list** and **Open list** buttons). See [Music player](music-player.md#android-controls). The playlist buttons and
their refusals are compiled and checked by their shared rules, not yet run on a device (unverified).

## NES console revision

**CPU** and **PPU** (the same lists as on the desktop, see [Desktop menus](menus-desktop.md#emulation--console-revision-nes-only)),
**Region (with Auto revisions)** (Auto, NTSC, PAL, Dendy), **Use the game's suggested revisions (Vs. System, Dendy)**. A
change restarts the game.

## Speed & audio

| Row | Choices |
|---|---|
| Game speed | 25%, 50%, 75%, 100%, 150%, 200%, 300%, Unlimited (below 100% refused in hardcore) |
| Fast-forward speed (hold) | 2x, 3x, 4x, 8x, Unlimited |
| Netplay session speed (host) | 50%, 75%, 100%, 125%, 150%, 200%, 250%, 300%, while hosting |
| Frameskip | Auto, 0 to 9 |
| Run-ahead (frames) | Off, 1, 2, 3, 4 (default Off on Android) |
| Overclock CPU (reduce slowdown) | Off, Adaptive, +25%, +50%, +100% (NES only) |
| Pitch-corrected audio at non-1x speed | toggle |
| Sound | Stereo, Mono (the caption says whether the running system's sound is stereo) |
| Volume | 100% to 0% (silent) in steps of 10%; the sound the device plays only, never recordings, states or movies |
| Mute | toggle; the volume is kept |
| Run 50 Hz games at 60 Hz | toggle (a netplay guest follows the host) |
| Rewind (hold the rewind button) | toggle |
| Rewind speed | 1×, 2×, 4×, 8× |
| Rewind length | 30 s, 1 min, 2 min, 5 min, 10 min; the caption says what the length takes for the running game |
| Save states keep rewind history | toggle (off by default); the caption says what it adds to each state |

See [Speed](speed.md) and [Sound](sound.md).

## Movie & netplay

**Record from power on…**, **Record from now…**, **Play (.nesmov / .fm2)…** (NES; **Play movie…** for the other
systems; not in hardcore), **Stop** (shows what
is running), **Read-only playback**, **Export last movie as .fm2 (NES)…** (NES only), **Netplay…** (reads "Netplay…
(connected)" in a session; see [Netplay](netplay.md)).

## Video recording

**Record video** / **Stop recording (m:ss)**; **Picture** (Raw pixels, As displayed); **Size** (1x, 2x, 3x, 4x);
**Quality** (Small file, Good, High, Best); **Record sound**. "Saved to Movies/BeamRacer as MP4 when you stop." See
[Recording](recording.md).

## TAS tools

- On-screen display toggles: **Frame counter**, **Lag counter (red on a lag frame)**, **Input display**, **Rerecord
  count**, **Movie mode (REC / PLAY)**.
- **Input display** (Text, Diagram), **Input display corner** (Top left, Top right, Bottom left, Bottom right), **Input
  display size** (Small, Medium, Large), **Input display opacity** (100%, 75%, 50%, 25%), **Input display players** (Player 1, Players 1-2,
  All).
- **Pause**, **Frame advance**, **Reset lag count** (NES only: the other systems count a movie's lag frames).
- **Pause / frame-advance bar on screen**: a small bar over the game with these buttons.

## Sync & box art

A caption names the sync folder and the last result. **Choose sync folder…**, **Sync now**, **Stop syncing**, **Box art
in the library (downloads covers)**. See [Saves and states](saves-and-states.md#save-sync-folder).

## Debugger and viewers

Shown on the NES, Game Boy, Super NES, GBA, Mega Drive family, Master System family and PC Engine family. **Debugger / viewers…**:
on the NES the debugger and the memory, pattern, nametable and status viewers; on the other systems the shared tile, layer,
sprite, palette, sound and memory viewers ([Viewers](../tools/viewers.md#android)) and the processor debugger
([Debugger](../tools/debugger.md#android)); on every system the RAM search, the chip debugger (**Chips**,
[Chip studio](../tools/chip-studio.md#android)) and strict-hardware mode with the profiler (**Strict**,
[Debugging from an IDE](../tools/ide-debugging.md#android-strict-mode-and-the-profiler)). Refused in hardcore. Caption: "Processor
debugger, chip debugger and strict mode are tabs of the Debug screen."

**Chip studio…**: the tracker for any emulated sound chip, with or without a game ([Chip studio](../tools/chip-studio.md#android)).

## Help & about

**BeamRacer help…**: the help screen, with this manual, the [tool tutorials](../tools/index.md) and the
[Lua manual](../lua/index.md), built into the app, so it works offline. The start shows the contents (each part and its
pages); **Search** finds every page that has all your words and lists each result with its page, section and a snippet.
Links to other pages and sections open in the help, a web address opens in the browser only when you choose it, and
**Back** (or the system Back) goes to the page before. With a TV remote, the D-pad moves between the buttons, results and
links; the centre button opens one.

**This menu, explained…**: the help at this page. On a TV, **BeamRacer on a TV…** opens the [TV page](tv.md).

Context help: the Display, Controllers, Netplay, Cheats, RetroAchievements, Library and Debug screens and the Lua
script and editor dialogs have a **Help** button that opens the help at that screen's page (in Debug, the RAM search tab
opens the RAM search page, the Chips tab the chip studio page and the Strict tab the strict mode page; the chip studio has its
own Help).

**About BeamRacer…**: the version, build and commit (BeamRacer 1.0.587 is build 587, the 587th commit of the
repository; the commit, such as c30bed5, is the exact source it was built from). **Copy** puts the line on the clipboard for
a bug report; **View commit** opens the commit on GitHub. The app's version code on the device is the same build number.

**Licences…**

## Checking the menu

The menu's scoping is declared in `src/NesAndroid/MenuScope.cs` (every section and every system's row in a shared section,
with the systems it is for); `NesTest androidinputtest` checks it. To check what a build really shows, start it with a game
and the `menu_dump` extra; once the game runs, the app opens the menu and logs each row it shows (tag `BeamRacerMenu`):

```
adb push game.nes /sdcard/Android/data/io.github.jessemtcarlton.beamracer/files/game.nes
adb logcat -c
adb shell am start -S -n io.github.jessemtcarlton.beamracer/crc64434e84a370b8ef2f.MainActivity \
    -d file:///sdcard/Android/data/io.github.jessemtcarlton.beamracer/files/game.nes --ez open_with true --ez menu_dump true
adb logcat -d -s BeamRacerMenu > menu.txt
NesTest menuaudit menu.txt -v
```

`-S` is needed for a cold start: it stops a running app first, so the intent starts a new one. Without it, a running app takes the
intent in its new-intent handler, and the dump runs there too, once a game is loaded.

`menuaudit` fails when a running system's menu shows a section or row that names another system only. Several dumps can be
put in one file; it lists each system's sections with `-v`. (The activity's name comes from `adb shell cmd package
resolve-activity --brief io.github.jessemtcarlton.beamracer`.) On the branch that added it, 25 games of 22 systems on the
Android emulator gave 5280 rows and no leaks.

Next: [Settings](settings.md)
