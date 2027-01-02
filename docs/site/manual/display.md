# Display

[Manual contents](index.md)

The **View** menu has the quick picks (scale, aspect ratio, video signal, filter, TV frame, palette, layers, on-screen
display). Every picture setting is on the **Video** and **Video output** pages of the Settings window (**View > Picture
settings…** opens Video; see [The Settings window](settings-window.md#video)) and of ☰ > **Settings…** on Android
([The Settings screen](menus-android.md#the-settings-screen)). "Settings > **Video**" below means that page in every app.

## Window size and scaling

- **View > Scale**: 1x to 5x the console's picture (default 3x). The window resizes for each system's picture size.
- **Integer scaling (largest whole multiple, black bars)** (Settings > **Video**): only whole multiples of the picture,
  with black bars around it, so every pixel is the same size.
- **View > Aspect ratio**:
  - **Square pixels (1:1)**: each console pixel square.
  - **NTSC pixel aspect (8:7)**: the slightly wide pixels of an NTSC TV.
  - **4:3 stretch**: the picture fills a 4:3 TV shape.
- **View > Fullscreen** (F11 or Alt+Enter; Esc leaves). In fullscreen the menu bar appears when the mouse touches the top
  edge.
- Android: the picture fills the screen around the touch controls; **Keep clear of camera cutout & rounded corners** keeps
  it and the controls away from the edges.

## Video signal and filters

The picture goes through two stages, as it did between a console and a TV: the **video signal** (the cable) and the
**filter** (how the screen draws it). Any signal goes with any filter, so composite with scanlines or CRT works.

**View > Video signal** (Android: **Video signal** in Settings > **Video**):

| Signal | What you see |
|---|---|
| RGB (the console's pixels) | the picture as the console made it (the default) |
| S-Video (soft colour) | luma and colour on separate wires: the colour bleeds a little, fine detail never turns into colour |
| Composite (colour bleed, artifacts, dot crawl) | one wire: colour bleed, rainbow fringes on fine detail, dot crawl |
| RF (composite with aerial noise) | composite through an aerial lead: softer, with noise that changes every frame |

The NES's composite and RF signals are decoded from the PPU's own palette indices, as the NES generates its signal. Every
other console's picture goes through an RGB encoder with that console's colour-carrier timing (for example the Mega Drive's
artifacts stand still from line to line; the Super NES's move a third of a cycle a line); S-Video on the NES goes through
that encoder too. The decode runs on the CPU every frame, on every renderer. It is the heaviest choice: Android says "The
signal is decoded on the CPU every frame: the heaviest option, best on a fast phone."

Under the video signal:

- **Blend alternate fields (as seen on a CRT)**: averages the two
  alternating carrier phases of consecutive frames, as the eye does on a CRT. Off shows the dot crawl.
- In Settings > **Video**, **TV tint** (-45° to +45°), **TV colour** (0 to 200 %) and **TV sharpness** (0 to 100 %, default
  50 %: the old composite filter's look): the TV's knobs, for S-Video, composite and RF.

Settings made before the video signal existed, with the old **NTSC composite** filter, read as the composite signal with
the Nearest filter: the picture looks as it did.

**View > Filter**:

| Filter | What you see |
|---|---|
| Nearest (sharp) | hard square pixels |
| Sharp bilinear (clean, even pixels) | sharp pixels without uneven widths at non-integer sizes |
| Smooth (bilinear) | soft, blended pixels |
| Scanlines | dark lines between the picture's lines; **Scanline darkness** in Settings > **Video** |
| CRT (scanlines + bloom + phosphor mask) | a CRT look: scanlines, glow and a phosphor mask; **CRT glow (bloom)**, **CRT mask strength** and **CRT phosphor mask** (Auto (the TV frame's era), Aperture grille, Slot mask, Dot (shadow mask), None) in Settings > **Video** |

Over a decoded video signal (about 2.7 columns per console pixel) Nearest draws sharp bilinear, as the composite filter
always did, and Scanlines and CRT still draw one scanline per console line.

![The composite video signal on a game picture](../img/manual/filter-ntsc.png)

Extra switch in View > Filter:

- **CRT: curved screen (Direct3D)**: a curved tube (Direct3D renderer only; Android: "CRT: curved screen (OpenGL)").

On the GDI (CPU) renderer the filters are drawn on the CPU and there is no curvature.

Handheld systems (Game Boy, Color, Advance) shown in a handheld frame use the handheld's LCD look instead of the Scanlines
and CRT filters and the video signal (RGB).

## Palettes (NES)

**View > Palette**: Default (2C02), NTSC composite (generated), RGB 2C03/2C05, RGB 2C04-0001 to RGB 2C04-0004 (the Vs.
System's scrambled RGB palettes), Greyscale, Classic green, and Custom: the `.pal` file chosen in Settings > **Video** >
**Palette file (.pal)** (192 bytes, 64 colours with emphasis approximated, or 1536 bytes, 512 colours with exact
emphasis). The generated NTSC palette's knobs are the **NTSC hue**, **NTSC saturation**, **NTSC brightness**, **NTSC
contrast** and **NTSC gamma** sliders in Settings > **Video**, with the **NTSC palette preview** of the 64 colours under them,
redrawn as a slider moves.

**Game Boy colours** (Settings > **Video**, also on the **Game Boy** page): Greyscale or Classic green (the original
screen), for original Game Boy games.
Game Boy Color games use their own colours.

## TV and handheld frames

**View > TV frame** draws a TV or a handheld around the picture:

- TVs: None, 70s wood console, 80s silver portable, 90s black TV, Arcade cabinet.
- Handhelds: Grey brick handheld, Pocket colour handheld, Wide handheld.
- The platform's own frame: a plugin platform's own artwork.
- **Glass over the picture (off = pure pixels)**: reflections and the LCD grid on the frame's screen.

**View > TV frame > Handheld games (Game Boy, Color, Advance)** chooses the frame for handheld games separately:

- **Auto (the matching handheld)**: the grey brick for Game Boy games, the pocket handheld for Game Boy Color, the wide one
  for Game Boy Advance.
- None, Same as the TV frame, or one of the three handhelds.
- **Shell colour (pocket and wide)**: Indigo, Red, Sea blue, Yellow, Lime, Clear purple, Clear smoke.
- **Backlit screen (pocket and wide handhelds)**.

A rotated picture has no handheld frame.

## Rotation

**Rotation** (Settings > **Video**): None, 90° clockwise (vertical arcade games), 180° (upside down), 270° clockwise (90°
anticlockwise).

**CRT mounting** (Settings > **Video**), **On its side (scanlines down the screen)**: as on the monitor of a vertical
arcade cabinet. "With the picture turned 90° too, a vertical game gets one scanline per line it
draws."

## Overscan

Settings > **Video** > the crop rows **Top**, **Bottom**, **Left** and **Right** (pixels), with the buttons **No crop**,
**TV-like (8 top/bottom)** and **8 on all sides** under them. Many NES games draw garbage at the edges that a TV hid.

## NES picture options

- **View > Layers > Remove sprite limit (less flicker)** (☰ > Layers on Android): draws all sprites on a line instead of
  the hardware's 8, removing flicker in many games (and some intended effects).
- **Emulate OAM corruption** (Settings > **NES**): reproduces a real-console sprite glitch a few games show.

The other consoles' sprite limit and the Game Boy Color and Game Boy Advance colour correction are in each system's menu:
see [Enhancements](enhancements.md).

## Layers

**View > Layers** (desktop, both apps) and **☰ > Layers** (Android) are the old emulators' layer switches: hide a
background or the sprites, draw one layer in front of all others, or change a priority rule, to see how a game builds its
picture, find a hidden item or take a screenshot without the status bar. Only the picture changes. The game reads the same
sprite 0 hit, collision and overflow flags as on the console and runs exactly the same; save states, movies and netplay are
unchanged (a state saved with a layer hidden shows that picture when loaded, until the game draws its next frame). The switches are not saved: they are kept for each system until the app closes, and **Reset all** gives the
console's picture. Lua scripts use the same switches ([layers](../lua/reference.md#layers)).

| System | Layers | In front | Priority options |
|---|---|---|---|
| NES / Famicom | BG, sprites | either | |
| Super NES | BG1-BG4, OBJ, OBJ (priority 0-3), colour math, windows | BG1-BG4, OBJ | ignore BG tile priority, ignore mode 1 BG3 priority |
| Game Boy / Color | BG, window, OBJ | any | ignore OBJ behind-BG bit, ignore Color BG tile priority |
| Game Boy Advance | BG0-BG3, OBJ, OBJ (priority 0-3), windows, blending | BG0-BG3, OBJ | BG order by number (ignore BG priority) |
| Mega Drive / Genesis, Sega CD | plane A, plane B, window, sprites, sprites (low / high priority), shadow / highlight | plane A, plane B, window, sprites | ignore priority bits, plane B in front of plane A |
| 32X | the Mega Drive's, and 32X | the same, and 32X | the same, and 32X behind the Mega Drive |
| Master System, Game Gear | BG, sprites | either | ignore BG tile priority |
| SG-1000, MSX | BG, sprites | either | |
| MSX2 | BG, sprites | either | |
| PC Engine | BG, sprites | either | |
| SuperGrafx | VDC 1 BG, VDC 1 sprites, VDC 2 BG, VDC 2 sprites | any | VDC 2 in front of VDC 1 |
| Virtual Boy | normal, H-bias, affine and object worlds | object worlds | reverse world order (0 in front) |
| Atari 2600 | playfield, ball, player 0, player 1, missile 0, missile 1 | any | |
| Atari 7800 | direct objects, character objects | | |
| Atari 5200, 400 / 800 / XL / XE | playfield, players, missiles | playfield, players | |
| Commodore 64 | graphics, sprites | either | |
| VIC-20 | characters | | |
| FM Towns | layer 0, layer 1 (and sprites) | either | |

A hidden layer shows what is behind it (the next layer, or the backdrop colour). **In front** draws that layer's pixels over
every other layer wherever it has one. A hidden sprite group (OBJ priority 0-3 on the Super NES and the Game Boy Advance, the
Mega Drive's low and high priority sprites) hides only the sprites of that priority. **colour math**, **blending** and
**shadow / highlight** off show the layers without the colour effects; **windows** off draws every layer over the whole
screen.

The Lynx, Jaguar, Pokémon Mini and Game & Watch have no switches: their chips draw the picture into the console's memory,
which games read back, so a layer cannot be left out without changing the game (and the Game & Watch has no layers, only
its LCD segments).

The switches are greyed out ("- off in netplay", "- off while a movie records or plays", "- off in hardcore mode") in a
netplay session, while a movie or the TAS editor records or plays, and in RetroAchievements hardcore mode: the picture is then
the console's, and the choice comes back afterwards.

## Renderer and sync (desktop)

Settings > **Video output** (both desktop apps):

- **Renderer**: **GPU** or **CPU**. In the Windows app GPU is Direct3D 11 (shaders, vsync; the default) and CPU is GDI.
- **Sync** (Windows: Direct3D only):
  - **automatic - exact console speed (VRR pacing on variable-refresh displays)** (default).
  - **lock to display refresh (smoothest on a 60 Hz display; speed follows the display, can hitch with window moves)**.
  - **timer (exact speed, no VRR)**.
  - **variable refresh (G-Sync / FreeSync)**.

The red slowdown mark is a row of Settings > **On-screen display**: see
[Troubleshooting](troubleshooting.md#the-red-slowdown-mark).

In the cross-platform app (preview) on Windows, **Direct3D 11 game view** (on by default) draws the game with the Windows
app's own Direct3D 11 view: the same shaders, HDR output (below) and vsync-locked presents, with the same four **Sync**
choices. The TV frame, the slowdown mark, Lua drawing, the input display and the on-screen display are drawn over the picture
as in the Windows app. If Direct3D 11 cannot start (or the graphics card is lost) the status line says why and Skia draws the
game instead; turning **Direct3D 11 game view** off and on tries again. Turn it off to draw with Skia as on Linux and macOS.
The Direct3D view has not been run on a real window yet (unverified: present, resize, fullscreen and the mouse over it).

With Skia (Linux, macOS, or the Direct3D view off) **Renderer** **GPU** is Skia's shaders (preview) and **CPU** the CPU
filters (the default); on Windows the row is greyed while the Direct3D view is on. The GPU shaders are the same filter
programs, run by Skia where it draws on a GPU; without a GPU the CPU filters draw. Running the shaders on a GPU is not yet
tested (unverified). Its **Sync** row has the same four sync choices, with either renderer. **lock to display refresh**
waits for the vertical blank of the monitor the window is on (Windows only; elsewhere the choice is greyed out); the picture
is still drawn by the window, so this locks the game's speed and sound to the display but not each frame to one refresh
(unverified: it has not been run on a display yet). The variable-refresh choice paces by the timer there, as automatic and
timer do.

Android: Settings > **Video output** > **Renderer** (OpenGL ES (GPU shaders), Canvas (fallback)) and **Lock to display refresh
(smooth, audio rate control)**. On Android 11 and newer the app asks the display for the game's refresh rate.

## HDR displays (desktop)

When the window's monitor is in Windows HDR mode, BeamRacer by default outputs scRGB that looks exactly like SDR (Settings >
**Video output**, **HDR displays** and **HDR brightness**: the Windows app, and the cross-platform app on Windows with the
Direct3D 11 game view; unverified there on an HDR monitor):

- **HDR displays: scRGB output that looks exactly like SDR (no Windows Auto HDR)** (default).
- **HDR displays: always 8-bit SDR output (Windows Auto HDR may apply)**.
- **HDR brightness**: Match Windows SDR content brightness, or 80 to 480 nits.
- **HDR status**: one line on what the monitor takes and what the picture goes out as now ("Display: SDR - standard 8-bit
  output", "Display: HDR - scRGB output, white 240 nits", "HDR: needs the Direct3D 11 renderer"; the others are in
  [The Settings window](settings-window.md#video-output)).

Screenshots stay 8-bit sRGB.

## HD packs

HD packs replace a game's graphics (on the NES optionally its music too) with high-resolution artwork. BeamRacer reads packs
in the Mesen format (`hires.txt` plus PNGs); on the Super NES, Game Boy / Color, Game Boy Advance, Master System, Game Gear, Mega Drive (Sega CD, 32X) and PC Engine
(CD-ROM², SuperGrafx) with a small extension of it, and it
can record a pack from the game for an artist to edit (the [HD packs tutorial](../tools/hd-packs.md)).

- Put a pack in `HdPacks\<ROM file name>\` or `HdPacks\<ROM file name>.zip`, next to `BeamRacer.exe`, in the data folder,
  or next to the ROM; or choose one per game with **View > HD pack > Load HD pack for this game…**.
- **View > HD pack > Use HD pack** turns packs on or off (on by default). **Forget chosen pack (use the HdPacks folder)**
  goes back to the folder search. **Open HdPacks folder** opens the data folder's `HdPacks`.
- The menu shows "No HD pack active" or the active pack, its scale and how long the last frame took.
- **View > HD pack > Record HD pack** (the NES and the systems above) collects the tiles the game shows; **Stop recording HD
  pack (<n> tiles)** writes them as a pack into `HdPacks\<ROM name>`. **Recording scale** (1x to 4x) sets the size of the
  recorded pictures.
- Android: ☰ > **Display** > **Use HD pack** (also Settings > **NES** > **Use HD packs**) and **Load HD pack (zip)…** (under **NES picture and palette** for the NES,
  under **HD pack** for the other systems, with **Record HD pack** and **Recording scale**; recording on the NES is
  desktop only).
- HD packs are not recorded in "As displayed" video recordings.

## On-screen display

**View > On-screen display** draws information over the picture: frame counter (.), lag counter (Shift+.), input display
(,), rerecord count (Shift+,), movie mode (/). In the Windows app its **Input display look** submenu sets text or a
controller drawing, corner, size, opacity and how many players; the look (not the players) is also on Settings >
**On-screen display**, the cross-platform app's only place for it. **Show FPS** puts the frame rate in the title bar (desktop) or on screen (Android).

Next: [Sound](sound.md)
