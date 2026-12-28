# Display

[Manual contents](index.md)

Picture settings are in the **View** menu and the **Display settings** dialog (desktop), and in ☰ > **Display &
palette** and the **Display…** screen (Android). The full lists of choices are in [Settings](settings.md#display-settings).

## Window size and scaling

- **View > Scale**: 1x to 5x the console's picture (default 3x). The window resizes for each system's picture size.
- **View > Integer scaling** (Android: **Integer scaling** on the Display screen): only whole multiples of the picture, with
  black bars around it, so every pixel is the same size.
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

**View > Video signal** (Android: **Video signal (with any filter)** on the Display screen):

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

- **Blend alternate fields (as seen on a CRT)** (Android: "Composite: blend alternate fields (CRT look)"): averages the two
  alternating carrier phases of consecutive frames, as the eye does on a CRT. Off shows the dot crawl.
- In Display settings, **TV tint** (-45° to +45°), **TV colour** (0 to 200 %) and **TV sharpness** (0 to 100 %, default
  50 %: the old composite filter's look): the TV's knobs, for S-Video, composite and RF.

Settings made before the video signal existed, with the old **NTSC composite** filter, read as the composite signal with
the Nearest filter: the picture looks as it did.

**View > Filter**:

| Filter | What you see |
|---|---|
| Nearest (sharp) | hard square pixels |
| Sharp bilinear (clean, even pixels) | sharp pixels without uneven widths at non-integer sizes |
| Smooth (bilinear) | soft, blended pixels |
| Scanlines | dark lines between the picture's lines; **Scanline darkness** in Display settings |
| CRT (scanlines + bloom + phosphor mask) | a CRT look: scanlines, glow and a phosphor mask; **CRT glow (bloom)**, **CRT mask strength** and **CRT phosphor mask** (Auto (the TV frame's era), Aperture grille, Slot mask, Dot (shadow mask), None) in Display settings |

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
System's scrambled RGB palettes), Greyscale, Classic green, a custom palette after **Load .pal file…** (a `.pal` file of 192 bytes, 64 colours with
emphasis approximated, or 1536 bytes, 512 colours with exact emphasis), and **NTSC adjust…** (Hue, Saturation, Brightness, Contrast, Gamma).

**Game Boy colours** (Display settings): Greyscale or Classic green (the original screen), for original Game Boy games.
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

**View > Rotation**: None, 90° clockwise (vertical arcade games), 180° (upside down), 270° clockwise (90° anticlockwise).

**Monitor on its side (scanlines and phosphor mask run down the screen)** (Display settings: CRT mounting): as on the
monitor of a vertical arcade cabinet. "With the picture turned 90° too, a vertical game gets one scanline per line it
draws."

## Overscan

**Display settings > Overscan crop (px)**: Top, Bottom, Left, Right, with the buttons **No crop**, **TV-like (8 top/bottom)**
and **8 on all sides**. Many NES games draw garbage at the edges that a TV hid.

## NES picture options

- **View > Remove sprite limit (less flicker)**: draws all sprites on a line instead of the hardware's 8, removing
  flicker in many games (and some intended effects).
- **View > Emulate OAM corruption (hardware-accurate sprite glitches)**: reproduces a real-console sprite glitch a few
  games show.

The other consoles' sprite limit and the Game Boy Color and Game Boy Advance colour correction are in each system's menu:
see [Enhancements](enhancements.md).

## Renderer and sync (desktop)

**View > Renderer**:

- **Direct3D 11 (GPU shaders, vsync)** (default) or **GDI (CPU)**.
- Sync (Direct3D only):
  - **Sync: automatic - exact console speed (VRR pacing on variable-refresh displays)** (default).
  - **Sync: lock to display refresh (smoothest on a 60 Hz display; speed follows the display, can hitch with window
    moves)**.
  - **Sync: timer (exact speed, no VRR)**.
  - **Sync: variable refresh (G-Sync / FreeSync)**.
- **Flash a red mark when the emulation slows down or drops time**: see [Troubleshooting](troubleshooting.md#the-red-slowdown-mark).

Cross-platform app (preview): **View > Renderer** has **GPU shaders (Skia, preview)** and **CPU filters** (default). The GPU
shaders are the same filter programs, run by Skia where it draws on a GPU; without a GPU the CPU filters draw. There is no
sync choice: the timer paces it. Running the shaders on a GPU is not yet tested (unverified).

Android: the Display screen's **Renderer** (OpenGL ES (GPU shaders), Canvas (fallback)) and **Lock to display refresh
(smooth, audio rate control)**. On Android 11 and newer the app asks the display for the game's refresh rate.

## HDR displays (desktop)

When the window's monitor is in Windows HDR mode, BeamRacer by default outputs scRGB that looks exactly like SDR:

- **HDR displays: scRGB output that looks exactly like SDR (no Windows Auto HDR)** (default).
- **HDR displays: always 8-bit SDR output (Windows Auto HDR may apply)**.
- **HDR brightness**: Match Windows SDR content brightness, or 80 to 480 nits.

A greyed-out line in the menu shows whether HDR is in use. Screenshots stay 8-bit sRGB.

## HD packs (NES)

HD packs replace a game's graphics (and optionally its music) with high-resolution artwork. BeamRacer reads packs in the
Mesen format (`hires.txt` plus PNGs).

- Put a pack in `HdPacks\<ROM file name>\` or `HdPacks\<ROM file name>.zip`, next to `BeamRacer.exe`, in the data folder,
  or next to the ROM; or choose one per game with **View > HD pack > Load HD pack for this game…**.
- **View > HD pack > Use HD pack** turns packs on or off (on by default). **Forget chosen pack (use the HdPacks folder)**
  goes back to the folder search. **Open HdPacks folder** opens the data folder's `HdPacks`.
- The menu shows "No HD pack active" or the active pack, its scale and how long the last frame took.
- Android: ☰ > **Display & palette** > **Use HD pack** and **Load HD pack (zip)…**.
- HD packs are not recorded in "As displayed" video recordings.

## On-screen display

**View > On-screen display** draws information over the picture: frame counter (.), lag counter (Shift+.), input display
(,), rerecord count (Shift+,), movie mode (/). **Input display look** sets text or a controller drawing, corner, size,
opacity and how many players. **Show FPS** puts the frame rate in the title bar (desktop) or on screen (Android).

Next: [Sound](sound.md)
