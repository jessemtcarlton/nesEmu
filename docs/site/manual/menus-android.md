# Android menu ("Pit stop")

[Manual contents](index.md)

The Android app has one slide-out menu panel, headed "Pit stop", with what is used while playing, and a **Settings** screen
with every setting, page by page: the same pages as the desktop apps' Settings window. The panel is built by `BuildPanel` in
`src/NesAndroid/MainActivity.Menu.cs` and the files it calls; the Settings screen by `src/NesAndroid/MainActivity.Settings.cs`
from the shared model's pages (see [The Settings screen](#the-settings-screen)). Labels are quoted as the code has them.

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

At the top: **Settings…** (opens [the Settings screen](#the-settings-screen)) and **Pause while menu is open** (a toggle;
during netplay the game keeps running: "pausing one side would stall the other player").

The NES rows of the shared sections (NES ports, NES picture and palette, .fm2 export, Reset lag count) and the HD pack rows
of the other tile-based systems are left out while a game of another system runs, and captions speak of the running system
only; a family counts as one (Game Boy for Game Boy and Game Boy Color, Mega Drive for the 32X and the Sega CD). With no game
loaded, everything is shown. Each system's own settings are its page of the Settings screen, which shows every system
whatever runs.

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
- **Insert coin (Vs.)**, **Vs. System DIP switches…** (Vs. System games; opens the Settings screen at its NES page, where the
  eight switches are)
- **Battery saves**: **Export battery save…**, **Import battery save…** (games with a battery). Every game's saves in one
  zip (export and import) are in Settings > **Saves and states**. **Memory cards…** opens the memory card manager: every
  game's PlayStation cards, Sega CD and PC Engine backup RAM ([Memory cards](saves-and-states.md#memory-cards)).

## RetroAchievements

**Log in…** / **Log out**, **Switch user…**, **Achievements…**, **Profile (web)**, **Game page (web)**, **Hardcore
mode**. Caption: "Hardcore: no save-state loading, rewind, slow motion, frame advance, cheats, movie playback, Lua, RAM search, the TAS editor, the debugger, the memory viewer, the code/data logger, overclock, reduce slowdown and plugin commands that change the game. Turning it on restarts the game." See [RetroAchievements](achievements.md).

## Save / load state

A strip of ten slot cards (Slot 0 to Slot 9), each with its thumbnail and the date and time it was saved ("empty"
otherwise); the chosen slot is outlined. Below: **Save to slot N** and **Load slot N**. "Load a game first." without a
game; "Save states are not available during netplay." in netplay. Loading is refused in hardcore.

**Auto states**: a card per auto state of the game ("On close" and "Autosave 1" to "Autosave 3", each with its thumbnail and
time; tap to load; "No auto states for this game yet." otherwise). Their settings are in Settings > **Saves and states**. See
[Auto states](saves-and-states.md#auto-states).

## Input

- A caption lists the connected controllers.
- **Controllers, buttons & hotkeys…**: the controller setup screen (see [Controls](controls.md#android-controller-setup)).
- **NES ports** (NES only): **Port 1**, **Port 2**: Controller, Zapper (tap to shoot), Arkanoid paddle (drag, tap), Power Pad side A,
  Power Pad side B.
- **Expansion port** (NES only): None, Famicom 4-player, Arkanoid (FC), Family BASIC, Hyper Shot (with Port 2 > Zapper), Jissen Mahjong.
- **Datach barcode…** (NES only; greyed out unless a Datach game runs, "Only Datach games have a barcode reader."): type a barcode
  number or tap one swiped before, then **Swipe**; **Made-up number**, **Close** (see [Datach barcodes](controls.md#datach-barcodes)).
- **Microphone button (Famicom)** (NES only).
- The Four Score, the turbo rate, the touch d-pad, the turbo buttons and **Choose devices by the game** are in Settings >
  **Input**.

## Display

The picture's settings (what the old Display screen held, the palette's NTSC knobs, the renderer) are on the Settings
screen's **Video** and **Video output** pages. Here:

- **Show FPS** (the slowdown indicator is in Settings > **On-screen display**)
- **NES picture and palette** (NES only): **Use HD pack**, **Load HD pack (zip)…** (with a status caption), **Palette** (a list)
- **HD pack** (Super NES, Game Boy / Color, Game Boy Advance, Master System, Game Gear, Mega Drive (Sega CD, 32X) and PC Engine
  (CD-ROM², SuperGrafx)): **Use HD pack**, **Load HD pack (zip)…**, **Record HD
  pack** ("Stop recording HD pack (<n> tiles)" while recording), **Recording scale** (1x to 4x), a status caption

The systems' enhancements (Remove sprite limit, Overclock CPU, Colour correction, High-resolution Mode 7 or rotation) are on
the Settings screen's **Enhancements** page and each system's page. See [Enhancements](enhancements.md).

## Layers

With a game of a system that has layer switches (see [Display > Layers](display.md#layers)): a caption ("Only the picture
changes; the game runs as on the console. Not saved.", or why the switches are off), one switch per layer (on: shown),
**In front** (Console's order, or one layer), the system's priority options, **Reset all** and **Remove sprite limit (less flicker)**
(the NES's own setting, or the system's enhancement). In netplay, while a movie records or plays and in hardcore mode the
switches are greyed out, the caption says why ("Layer switches off in netplay.") and the picture is the console's.

## Cardboard & 3-D

For every system, right after Display: **Cardboard view** (with a game loaded). The viewer's lens profile (scan its QR
code, or type its numbers) is Settings > **VR** > **Cardboard viewer…**; the caption names it ("Viewer: ... (Settings >
VR)") and says what the view shows for the running game: "This Virtual Boy
game shows in 3-D, each eye its own picture", "This game is driving its 3-D glasses: it shows in 3-D", "This game's red / blue
picture is split between the eyes: it shows in 3-D" or "This game shows on a big flat screen." The 3-D glasses games' view is
in Settings > **Video**, the red / blue pictures in Settings > **VR**. See [VR and Cardboard](vr.md).

## Keyboard & media

Shown while a computer or a disc system with drives runs (FM Towns, Sega CD, PlayStation; the Sega CD: only its CD drive, with the game's discs, next disc and eject): **On-screen keyboard**, **Paste text**, **Stop typing** (see
[Computer keyboards](controls.md#computer-keyboards)), then one row per drive with its images, next disk, eject, write protect
and revert.

## Music player

The music player is not in this menu: it replaces the picture while a music rip or a playlist plays, and its controls are on the
player's screen (the track list, the transport, Shuffle and Repeat, the list's **Up**, **Down**, **Remove**, **Rename**, **Add to
playlist**, **Save list** and **Open list** buttons). See [Music player](music-player.md#android-controls). The playlist buttons and
their refusals are compiled and checked by their shared rules, not yet run on a device (unverified).

## Speed

**Game speed** (25%, 50%, 75%, 100%, 150%, 200%, 300%, Unlimited; below 100% refused in hardcore), **Netplay session speed
(host)** (50% to 300%, while hosting) and **Rewind (hold the rewind button)**. The other speed and sound settings are on the
Settings screen's **Speed and rewind** and **Sound** pages. See [Speed](speed.md) and [Sound](sound.md).

## Movie & netplay

**Record from power on…**, **Record from now…**, **Play (.nesmov / .fm2)…** (NES; **Play movie…** for the other
systems; not in hardcore), **Stop** (shows what
is running), **Read-only playback**, **Export last movie as .fm2 (NES)…** (NES only), **Netplay…** (reads "Netplay…
(connected)" in a session; see [Netplay](netplay.md)).

## Video recording

**Record video** / **Stop recording (m:ss)**. "Saved to Movies/BeamRacer as MP4 when you stop; the picture, size, quality and
sound are in Settings > Recording." See [Recording](recording.md).

## TAS tools

- On-screen display toggles: **Frame counter**, **Lag counter (red on a lag frame)**, **Input display**, **Rerecord
  count**, **Movie mode (REC / PLAY)**.
- **Pause**, **Frame advance**, **Reset lag count** (NES only: the other systems count a movie's lag frames).
- The input display's look and the **Pause / frame-advance bar on screen** are in Settings > **On-screen display**.

## Debugger and viewers

Shown on every system. **Debugger / viewers…**:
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

Context help: the Settings, Controllers, Netplay, Cheats, RetroAchievements, Library and Debug screens and the Lua
script and editor dialogs have a **Help** button that opens the help at that screen's page (in Debug, the RAM search tab
opens the RAM search page, the Chips tab the chip studio page and the Strict tab the strict mode page; the chip studio has its
own Help).

**About BeamRacer…**: the version, build and commit (BeamRacer 1.0.587 is build 587, the 587th commit of the
repository; the commit, such as c30bed5, is the exact source it was built from). **Copy** puts the line on the clipboard for
a bug report; **View commit** opens the commit on GitHub. The app's version code on the device is the same build number.

**Licences…**

## The Settings screen

☰ > **Settings…** opens it over the game (the game pauses while it is open if **Pause while menu is open** is on). It has
the pages of the desktop's Settings window, in the same order, with the rows the Android app offers: every system's page
whatever runs, the running system's first and marked "(running)", a search, **Reset this page**, **Cancel** and **Done**.
How it works, and where its pages differ from the desktop's, is in [The Settings window: On Android](settings-window.md#on-android);
its **Help** button opens the shown page there. A row that opens a file picker or another screen (a BIOS, the controller
setup, the library) comes back to the screen, which shows what changed ("(set)").

The rows, page by page, as the screen shows them:

### Video

**Aspect ratio** (Square 1:1, NTSC 8:7, 4:3 stretch), **Integer scaling (largest whole multiple, black bars)**, **Video
signal** (RGB, S-Video, Composite, RF), **Blend alternate fields (as seen on a CRT; off = stronger dot crawl)** (composite and RF),
**TV tint**, **TV colour**, **TV sharpness** (sliders; S-Video, composite and RF), **Filter** (Nearest, Smooth, Scanlines, CRT,
Sharp bilinear), **CRT: curved screen (OpenGL)**, **Scanline darkness**, **CRT glow (bloom)**, **CRT mask strength** (sliders),
**CRT phosphor mask** (Auto, Aperture grille, Slot, Dot (shadow mask), None), **Rotation** (None, 90°, 180°, 270°), **CRT
mounting** (Standing, On its side), **Overscan crop (pixels)**: **Top**, **Bottom**, **Left**, **Right** (− / +), **TV-like:
crop 8 top and bottom**, **No crop**; **TV frame** (None, 70s wood, 80s silver, 90s black, Arcade, Brick handheld, Pocket, Wide,
Tiny), **Glass over the picture (reflections, LCD grid; off = pure pixels)**, **Handheld games' frame** (Auto, None, Same as TV,
Brick, Pocket, Wide, Tiny), **Handheld shell** (Indigo, Red, Sea blue, Yellow, Lime, Clear purple, Clear smoke), **Backlit screen
(pocket and wide handhelds)**, **Game Boy colours** (Greyscale, Classic green), **NES palette** (a list), **Load .pal file…**,
**NTSC hue**, **NTSC saturation**, **NTSC brightness**, **NTSC contrast**, **NTSC gamma** (sliders; a change selects the
generated NTSC palette), **NTSC palette preview** (the 64 colours as the sliders make them, redrawn as one moves), **3-D glasses games** (Off, Anaglyph, Left eye, Side by side, Cross-eye: how Famicom 3D System and Master
System 3-D glasses games show while they drive the glasses), **Keep clear of camera cutout & rounded corners**.

### Video output

**Renderer** (OpenGL ES (GPU shaders), Canvas (fallback)) and **Lock to display refresh (smooth, audio rate control)**.

### On-screen display

**Show FPS**, **Slowdown indicator (a red mark when the emulation slows down)**, **Slowdown counts** ("So far: slowed …x, dropped
…x (… ms), audio gaps …"), **Frame counter**, **Lag
counter (red on a lag frame)**, **Input display**, **Rerecord count**, **Movie mode (REC / PLAY)**, the input display's look:
**Input display look** (Text, Diagram), **Input display players** (Player 1, Players 1-2, All), **Input display corner**, **Input
display size**, **Input display opacity** (100%, 75%, 50%, 25%); **Pause / frame-advance bar on screen**.

### Sound

**Sound** (Stereo, Mono; the caption says whether the running system's sound is stereo), **Volume** (100% to 0% (silent) in
steps of 10%), **Mute**, **Pitch-corrected audio at other speeds**; also the Mega Drive's **Low-pass filter (Model 1 sound)** and
**Ladder effect (Model 1 FM)**, **Sound interpolation (Super NES)** and **Sound interpolation (PlayStation)**.

### Speed and rewind

| Row | Choices |
|---|---|
| Game speed | 25%, 50%, 75%, 100%, 150%, 200%, 300%, Unlimited (below 100% refused in hardcore; off in netplay) |
| Fast-forward speed (hold) | 2x, 3x, 4x, 8x, Unlimited (off in netplay) |
| Frameskip | Auto, 0 to 9 |
| Run 50 Hz games at 60 Hz | toggle ("Set by the host." for a netplay guest) |
| Run-ahead (frames) | Off, 1, 2, 3, 4 (default Off on Android) |
| Rewind (hold the rewind button) | toggle |
| Rewind speed | 1×, 2×, 4×, 8× |
| Rewind history length | 30 s, 1 min, 2 min, 5 min, 10 min; the caption says what the length takes for the running game |

### Enhancements

The NES's **Overclock CPU (reduce slowdown)** (Off, Adaptive, +25%, +50%, +100%; off in hardcore mode) and **Remove sprite
limit (NES, less flicker)**, then each family's **Remove sprite limit (...)** (Master System / Game Gear, Mega Drive, PC Engine,
Game Boy, Super NES, Game Boy Advance, MSX), **Overclock CPU (...)** (Off, +25%, +50%, +100%; the same families and the Atari
computers; off in hardcore mode, and for 32X and Sega CD games), **Colour correction (...)** (Game Boy, Game Boy Advance),
**High-resolution Mode 7** (Off, 2x, 3x, 4x) with **Smooth Mode 7 perspective** (Super NES) and **High-resolution rotation**
(Off, 2x, 3x, 4x; Game Boy Advance). The sprite limit and overclock are off in netplay and movies. Each system's page shows its family's rows too. See
[Enhancements](enhancements.md).

### Input

**Controllers, buttons & hotkeys…** (the controller setup screen; the caption lists the connected controllers), **NES port 1**,
**NES port 2** (Controller, Zapper, Arkanoid paddle, Power Pad side A, Power Pad side B; greyed while the Four Score is in),
**Expansion port (Famicom)** (None, Famicom 4-player, Arkanoid (FC), Family BASIC, Hyper Shot, Jissen Mahjong), **Four Score (4
players)**, **Choose devices by the game**, **Controller ports** (what each port of the running game's system holds, see
[Controls](controls.md)), **Paddle and dial speed (keys and pads)**, **Tilt turns paddles**, **4-way joystick (arcade)**, **Turbo rate** (− / +, "N / s"), **Touch d-pad** (8-way (diagonals), 4-way), **Show
turbo buttons**, **On-screen keyboard opacity** (a slider, 20% to 100%).

### NES

**CPU revision**, **PPU revision** (the same lists as on the desktop, see
[Desktop menus](menus-desktop.md#emulation--console-revision-nes-only)), **Region (with Auto revisions)** (Auto, NTSC, PAL, Dendy),
**Use the game's suggested revisions (Vs. System, Dendy)** (these four restart the game), **FDS BIOS** (Auto, Built-in, Original
only, Library), **Set disksys.rom…** ("(set)" once a file is installed), **DIP switch 1** to **DIP switch 8** (the running Vs.
System game's board; greyed with "Vs. System games only: the switches of the running game's board." otherwise), **Emulate OAM
corruption (accurate sprite glitches)**, **Use HD packs**; also the NES palette, the NES overclock and sprite limit and the 3-D
glasses games.

### Game Boy

- **Model**: Auto, Game Boy, Game Boy Color.
- **Start-up**: Start the game, BeamRacer intro.
- **Original Game Boy boot ROM…**, **Original Game Boy Color boot ROM…**, **Forget the original boot ROMs**.
- **Camera sees** (Phone camera, Picture, Test pattern), **Which camera** (Front, Back), **Mirror the front camera**,
  **Choose picture…** (the Game Boy Camera).
- **Tilt controls (Kirby Tilt 'n' Tumble, Command Master)**: **Set current position as level**, **Tilt sensitivity** (0.5×, 1×,
  1.5×, 2×). "This device has no motion sensor: tilt games stay level." when it has none.
- Also the Game Boy colours and the Game Boy's enhancements.

Model, start-up and the boot ROMs restart a running Game Boy game.

### Super NES

**Video standard** (Auto, NTSC (60 Hz), PAL (50 Hz); "Auto: the one the cartridge was made for."), **Super FX timing** (Match
emulators (the default), Match documentation: how long the Super FX's loads from its RAM and its pixel cache's writes take: as
Mesen 2, Mesen-S and bsnes give them (measured, they agree), or as Nintendo's SNES Development Manual gives them (a Super FX 2
game measured drew about 6% slower); a save state and a movie keep the timing they were made with), **Sufami Turbo / Satellaview
BIOS** (Auto, Built-in, Original, Library), **Import Sufami Turbo BIOS…**, **Import BS-X BIOS…**, **Sufami Turbo slot B…**,
**Sound interpolation (Super NES)** (Gaussian (console), the default, Cubic, Sinc, None / linear; applies at once, see
[Sound](sound.md#super-nes-and-playstation-sound-interpolation))
(names the game in it), **Empty slot B**. Each restarts a running game it concerns.

### Game Boy Advance

**BIOS**: Auto, Built-in, gba_bios.bin, Library; **Set gba_bios.bin…** ("(set)" once set). Both restart a running GBA game.

### Master System / Game Gear

**Video standard** (Auto, NTSC (60 Hz), PAL (50 Hz)), **Console region** (Auto, Japan, Export), **FM sound unit (Japanese
consoles)**. Each restarts a running game.

### Virtual Boy

**Display** (Anaglyph, Left eye, Side by side, Cross-eye). Takes effect at once.

### Pokémon Mini

**BIOS** (Auto, Built-in, bios.min, Library), **Set the BIOS file (bios.min)…** ("(set)" once set; Auto uses your bios.min
when set, else BeamRacer's built-in BIOS; both restart a running Pokémon Mini game), **Rumble on the phone's vibrator**, **Shake
the phone to shake the game** (switches). Games with a shock sensor react to a firm flick of the phone or the on-screen SHAKE
button; a device without an accelerometer says so in the caption.

### Mega Drive / Genesis

**Console** (Auto, USA (60 Hz), Japan (60 Hz), Europe (50 Hz)), **Six-button pads** (both restart a running game; the 32X and the
Sega CD use them too), **Low-pass filter (Model 1 sound)**, **Ladder effect (Model 1 FM)**.

### PC Engine / TurboGrafx-16

**Console** (Auto, PC Engine (Japan), TurboGrafx-16 (USA); "Auto: a "(Japan)" game on a PC Engine, others on a
TurboGrafx-16."), **Multitap (5 players)**, **Six-button pads**. Each restarts a running game.

### 32X

**BIOS**: Auto, Built-in, Original files, Library (all three found in the library); **Import the 32X BIOS files…** (choose all
three: `32X_G_BIOS.BIN`, `32X_M_BIOS.BIN`, `32X_S_BIOS.BIN`). The 32X uses the Mega Drive's settings too.

### Sega CD

**BIOS**: Auto, Built-in, Original files, Library (the disc's region first); **Import a Sega CD BIOS (USA)…**, **Import a
Mega-CD BIOS (Europe)…**, **Import a Mega-CD BIOS (Japan)…** (a 128 KB file each); **RAM cartridge** (None, 8 KB, 32 KB, 128 KB,
512 KB). The caption names the regions whose BIOS was imported. Each restarts a running disc. Discs open from the library folder;
the Sega CD uses the Mega Drive's settings.

### Commodore (VIC-20 / C64)

**Video standard** (Auto, NTSC (60 Hz), PAL (50 Hz)), **Firmware** (Auto, Built-in, Original ROMs), **Import VIC-20 ROM set
(zip)…**, **Import C64 ROM set (zip)…**, **Import 1541 drive ROM (zip)…**, **Forget the original ROMs** (deletes the three
imported sets), **C64 SID** (6581 (original), 8580 (later)), **VIC-20 memory** (Auto, None, 3 KB, 8 KB, 16 KB, 24 KB, 32 KB),
**Border** (Normal, Full, None), **Joystick in port 1 (C64)**. All but the joystick port restart a running game.

### MSX / MSX2

**Machine** (Auto, MSX, MSX2), **Region (keyboard)** (Auto, Japan, Europe, USA), **Video** (Auto, 60 Hz, 50 Hz), **BIOS** (Auto,
Built-in, Original ROMs, Library), **Import MSX main ROM (32 KB)…**, **Import MSX2 SUB-ROM (16 KB)…**, **Import disk ROM (16
KB)…**, **Forget the original ROMs**, **FM unit (MSX-MUSIC)**, **Mouse in port 1 (MSX2)**. All restart a running MSX game.

### FM Towns

**Firmware** (Auto, Original ROMs, From library), **Import FM Towns ROM set (zip)…**, **Forget the ROMs** (these three restart a
running FM Towns game), **Mouse in pad port 2 (drag on the picture, tap to click)**. The FM Towns needs your own ROMs. Floppy
images (`.d88`, `.d77`, `.hdm`) and CD images (`.cue`, `.ccd`, `.iso`, `.chd`) open; open a CD from the library folder that holds
its track files.

### PlayStation

**BIOS** (Your BIOS file, the default and recommended, or BeamRacer's built-in, which needs no file but runs fewer games),
**Import a PlayStation BIOS…** (a 512 KB BIOS file, kept in the app's files and used for every region), **Forget the imported
BIOS**, **Fast boot (skip the BIOS intro)** (each restarts a running PlayStation game), **Memory card in slot 2** (at once), **Every game uses the shared memory cards** (at the next start of a game),
**Pads start in analog mode (DualShock)** (at the next reset) and **Sound interpolation (PlayStation)** (Gaussian (console), the
default, Cubic, Sinc, None / linear; applies at once: [Sound](sound.md#super-nes-and-playstation-sound-interpolation)).
**Precise geometry (PGXP, less wobble)**, **Perspective-correct textures** and **Subpixel rasterising** (the last two need the
first), **Internal resolution** (1x-4x), **True colour (no dithering)**, **Widescreen (16:9)** (needs precise geometry),
**Texture filtering (bilinear)** and **Keep 2D sharp** apply at once and change only the picture; see
[Enhancements](enhancements.md#playstation-picture-enhancements). Without an imported BIOS one in a library
folder is used, the disc's region first. Discs (`.cue`, `.ccd`, `.iso`, `.chd`) open from the library folder that holds their
track files.

### Nintendo 64

**Save type** (Automatic (the game list), EEPROM 4 Kbit, EEPROM 16 Kbit, SRAM (32 KB), FlashRAM (128 KB)), **Expansion Pak (8
MB)**, **Controllers plugged in** (1-4), **Pak in controller 1** to **4** (Controller Pak, Rumble Pak, None). Each restarts a
running Nintendo 64 game. The touch controls use the Virtual Boy's layout: the left d-pad is the stick, the right one the C
buttons, L is Z and Select is L. A Rumble Pak in controller 1 runs the phone's vibrator.

### Saturn

**Import a Saturn BIOS…** (kept in the app's files; used for every region) and **Forget the imported BIOS**, **Region**
(Automatic (the disc's), Japan, North America, Europe (50 Hz)) and **Set the clock at power on** (the phone's time; off, the
BIOS asks for the date and time). Each restarts a running Saturn game. Without an imported BIOS one in a library folder is
used, the disc's region first. Discs (`.cue`, `.ccd`, `.iso`, `.chd`, or a zip of one) open from the library folder that holds
their track files. The touch controls use the Mega Drive's six-button layout, with the Mode button as L.

### Atari computers

**Model** (400 / 800, 800XL, 130XE), **Video standard** (Auto, NTSC (60 Hz), PAL (50 Hz)), **Operating system** (Auto, Built-in,
From library), **Import Atari OS / BASIC ROMs (zip or file)…**, **Forget the original ROMs**. Each restarts a running game. Also
**Overclock CPU (Atari computers)**.

### Firmware

Every system's BIOS rows in one place: the FDS, Game Boy, Super NES add-on, Game Boy Advance, Pokémon Mini, 32X, Sega CD,
Commodore, MSX, FM Towns, PlayStation and Atari rows above. See [Firmware](firmware.md).

### Saves and states

**Save a state when the game closes** (on by default), **Resume when a game opens** (Ask, Always, Never), **Autosave every**
(Off, 1, 2, 5, 10 min), **Save states keep rewind history** (off by default; the caption says what it adds to each state),
**Export all saves (.zip)…**, **Import all saves (.zip)…**, the sync folder (a caption names it and the last result; **Choose sync
folder…**), **Sync now**, **Stop syncing**. See [Saves and states](saves-and-states.md#save-sync-folder).

### Recording

**Picture** (Raw pixels, As displayed), **Size** (1x, 2x, 3x, 4x), **Quality** (Small file, Good, High, Best), **Record sound**:
fixed while a video records ("Fixed while a video records."). See [Recording](recording.md).

### Library and folders

**Library…** (the library's folders are chosen in the library itself, its **+ Add folder…**), **Box art in the library
(downloads covers)** (turning it on asks first), **Group versions of a game** (on by default) and **Preferred regions**
(see [Games and their versions](library.md#games-and-their-versions)).

### Achievements

**Log in…** / **Log out**, **Switch user…** (with the login state above them) and **Hardcore mode** (with the hardcore caption).
See [RetroAchievements](achievements.md).

### VR

**Cardboard viewer…** (the viewer's lenses and the virtual screen's size) and **Red / blue 3-D pictures in Cardboard** (Off, Auto,
Split; Auto by default, and it acts only on the games on the list in [VR and Cardboard](vr.md)); also the 3-D glasses games and
the Virtual Boy's display.

### Debugging

**Strict hardware mode** (off in hardcore mode and netplay). See
[Debugging from an IDE](../tools/ide-debugging.md#android-strict-mode-and-the-profiler).

### Interface

**Pause while the menu is open** (the same switch as at the top of the menu).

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

The Settings screen has a hook of its own: the `settings_dump` extra (no game needed) opens the screen, shows every page in turn
and logs its rows (tag `BeamRacerSettings`: the page, then each text, "(greyed)" before a greyed one), then a search, and closes
it with Cancel:

```
adb shell am start -S -n io.github.jessemtcarlton.beamracer/crc64434e84a370b8ef2f.MainActivity --ez settings_dump true
adb logcat -d -s BeamRacerSettings > settings.txt
```

`NesTest settingspages` (part of `androidinputtest`) checks that the screen's pages are the model's, that every row the model
offers on Android has exactly one `Bind("key", ...)` in the app and that every binding names one of those rows.

Next: [Settings](settings.md)
