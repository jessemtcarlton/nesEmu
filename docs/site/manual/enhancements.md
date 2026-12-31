# Enhancements (the other consoles)

[Manual contents](index.md)

Optional changes to how the Master System family, Mega Drive (with the 32X and the Sega CD), PC Engine, Game Boy, Super
NES, Game Boy Advance, MSX and the Atari 400 / 800 / XL / XE computers run: fewer vanishing sprites, less slowdown, the
colours of a handheld's own screen, sharper rotated and scaled pictures (the Super NES's Mode 7, the Game Boy Advance's
rotation). The PlayStation has its own picture enhancements ([below](#playstation-picture-enhancements)). All of them are off by default: off is the real console. The NES has its own options for the same things (**Remove sprite limit**
in [Display](display.md#nes-picture-options), View > Layers and **Overclock CPU (reduce slowdown)** in [Speed](speed.md#overclock-cpu-on-the-nes-reduce-slowdown)).

## Where

- Windows: at the end of each system's own menu in **Emulation** (shown while one of its games runs, or always when no
  game is loaded): **Remove sprite limit (less flicker)**, **Overclock CPU (reduce slowdown)** with Off (the real console),
  +25% CPU time, +50% CPU time, +100% CPU time, and, for the Game Boy and the Game Boy Advance, **Colour correction (LCD
  colours)**. The running system's **Remove sprite limit** is also in **View > Layers**.
- Android: ☰ > **Settings…** > **Enhancements** (and the system's page): **Remove sprite limit (*system*)**, **Overclock
  CPU (*system*)** (Off, +25%, +50%, +100%), **Colour correction (*system*)**, and for the Super NES **High-resolution
  Mode 7** (Off, 2x, 3x, 4x) and **Smooth Mode 7 perspective**, for the Game Boy Advance **High-resolution rotation** (Off,
  2x, 3x, 4x).
- Both desktop apps: **File > Settings… > Enhancements** (and the system's page), the same settings; the cross-platform
  app (preview) has them there only. **High-resolution Mode 7**, **Smooth Mode 7 perspective** and **High-resolution
  rotation** are in Settings only.
- The Atari computers (Windows: Emulation > Atari computers; Settings > **Atari computers**) have **Overclock CPU** only
  (see below).
- libretro cores: "Sprite limit", "Colour correction", "High-resolution Mode 7", "Smooth Mode 7 perspective" and
  "High-resolution rotation" core options ([libretro](libretro.md#core-options)); no overclock.

Each family has its own setting: the Master System, Game Gear and SG-1000 share one, the Mega Drive, 32X and Sega CD share
one, the PC Engine and SuperGrafx share one, the Game Boy and Game Boy Color share one, MSX and MSX2 share one, the Atari
400 / 800, XL and XE share one. A change applies at once to a running game.

## Remove sprite limit

Every console here draws only so many sprites on one line of the picture; past that, sprites vanish on that line. Games
that put more on a line show sprites missing or, when they move their sprites around each frame on purpose, flickering.
With this option every sprite of a line is drawn.

| System | The console's limit |
|---|---|
| SG-1000, MSX (TMS9918 modes) | 4 sprites a line |
| Master System, Game Gear, MSX2 sprite mode 2 | 8 sprites a line |
| Mega Drive, 32X, Sega CD | 20 sprites and 320 dots a line (H40), 16 and 256 (H32) |
| PC Engine, SuperGrafx | 16 sprites a line |
| Game Boy, Game Boy Color | 10 sprites a line |
| Super NES | 32 sprites and 34 8-dot tiles a line |
| Game Boy Advance | the sprite drawing time of a line |

The game itself runs exactly as on the console: the chip's sprite overflow and collision flags, and its timing, are the
real chip's, so no game behaves differently; only the picture has more in it. A game that cycles its sprites to share the
line (the flicker you see in many shooters) still cycles them, so some flicker stays in such games; the option removes the
sprites that vanish because a line is full.

Sonic's lost rings on the Mega Drive are both kinds. When Sonic is hit, a burst of rings shares a line: the console's
limit (20 sprites a line, or the dot limit) drops whole rows of them, and with the option those rings are drawn (unverified: the lines report below does not show this with its
defaults). The
rings spread out within a few frames, after which the picture is the same with and without the option. The blinking of the
scattered rings after that is drawn by the game itself and stays.

To see it for yourself, run the scripted Mega Drive game (Sonic the Hedgehog, or Sonic 2 from the same folder of the ROM set)
with the lines report (from the NesTest folder, a ROM file or a zip of one):

    NesTest enhancetest lines "<Sonic.zip>" --out <folder for the report>

It plays the game with the title's Start and then holding right (defaults: 3600 frames, right from frame 900, Start at 700),
once on the real console and once with the option, and writes `lines.csv` (one row a frame: the sprites in the list, the most
on one line, the lines over the limit, the pixels that differ) and the picture pairs of the frames that differ most. Add
`--poke F:ADDR=VALUE` to set a RAM byte (for example a ring count) at a frame, `--hold-right-from`, `--start-at` or
`--jump-every` to change the script, `--dump F` to list the sprites of one frame. With the defaults, on the Sonic 1 ROM of
the December 2026 check: 223 of the 3600 frames had lines over the limit (most sprites on one line: 13; the most sprites
in the list: 53, at frame 613), and no frame's picture differed with the option. Sonic 2 with the same arguments had no line
over the limit (the most sprites in the list: 51, at frame 701). The earlier figures in this manual (15 lines of Sonic 1's
picture and 17 of Sonic 2's over the limit at the burst, and 20 of 1500 and 19 of 2600 frames that looked different) were not
reproduced with these arguments, and the arguments of that run were not recorded; until they are, the figures are
unverified.

Some games use the limit on purpose to hide part of a sprite. On the Mega Drive the usual way is to put sprites off the
picture on the lines to hide, using up the line (Sonic the Hedgehog's title screen hides Sonic's lower half behind the
emblem this way); a line whose budget is mostly used by sprites off the picture keeps the console's limit. Games known to
need the limit for something else are listed in `src/NesCore/Systems/SpriteLimitExceptions.cs` and keep it.

## Overclock CPU (reduce slowdown)

Gives the main CPU extra time each frame so games slow down less than on the console (Super NES and Mega Drive shooters
with many objects, for example). Once a frame, after the last line of the picture and before the console's vertical-blank
interrupt, the CPU runs alone for the chosen share of a frame's time while the rest of the console waits: the picture, the
sound and the frame rate stay as they were. The extra time ends early when the CPU waits for an interrupt (a game that has
finished its frame's work), so games that do not slow down are not changed much.

- Off by default: the real console.
- It starts 3 seconds after the console is switched on: some games measure the CPU's speed while they boot (to tell a 50 Hz
  console from a 60 Hz one, for example) and would hang or choose wrongly with extra time.
- Not available in RetroAchievements hardcore mode (it changes how a game plays).
- A game that times something by counting how long it runs between two frames may run too fast or behave differently with
  it; turn it off for such a game. Games found to break with +100% were found by a sweep of the ROM sets, one game after
  another, with the option off and on, for 25 s each in December 2026 (965 games), then the 49 that ended differently or
  looked wrong again for 30 s with the 3-second start-up rule. A single game can be checked the same way:

      NesTest enhancetest sweep "<game zip>" --frames 1800 --oc 100 --jobs 2 --csv <file>

  (`--frames 1800` is 30 s of the game; `--csv` writes one row a game; `--shots <folder>` writes the picture pairs.) On the
  December 2026 check, Adventures of Mighty Max came out blank, as the table says; Cannon Fodder and BreakThru! came out
  frozen, which the table words differently (the screens were not compared by eye, unverified). The sweep's full list was
  not re-run. They hang, go black or stop reading the controller.

  | System | Game | What happens with the overclock |
  |---|---|---|
  | Mega Drive | The Adventures of Mighty Max (USA) | black screen |
  | Mega Drive | Cannon Fodder (Europe) | stops on the recruit screen |
  | Game Boy | BreakThru! (USA) | stays on the publisher's logo |
  | Game Boy | Konami GB Collection Vol.3 (Japan) | stops reading the controller |
  | Game Boy Color | NBA Hoopz (USA) | stops reading the controller |
  | Game Boy Color | The Powerpuff Girls - Paint the Townsville Green (USA) (Rev 2) | shows its "Game Boy Color only" screen |
  | SG-1000 | Elevator Action (Japan) | freezes in play |
  | Super NES | Aero the Acro-Bat (USA) | stays on the Iguana logo with +50% (found later, December 2026; +25% and +100% get past it) |

  '96 Zenkoku Koukou Soccer Senshuken (Super NES), Champion Ice Hockey (SG-1000) and Genghis Khan (MSX) ended on a
  different picture but kept reading the controller (whether they misbehave is unverified). The 39 other games of the first
  sweep's list ended as without the overclock once it waited 3 seconds after power-on.
- The Game Boy's overclock is the CPU only: the Game Boy Color's double-speed mode in a game that does not ask for it would
  also speed its timers up, so BeamRacer keeps the timers at the console's speed.
- Mega Drive cartridges only: 32X and Sega CD games do their heavy work on the 32X's SH-2s or the Sega CD's own 68000, which
  the extra time does not run, so the item is greyed out for them.
- The Super NES's extra time is the main CPU's (and its DMA); the coprocessors in some cartridges (SA-1, Super FX) run at
  their own speed.
- Atari computers: the extra time comes at the start of line 248, before the vertical-blank interrupt; ANTIC's DMA does not
  slow the CPU during it, and it ends early when the program writes WSYNC (it waits for the beam) or an interrupt is due.
  A program that waits for the frame by watching the clock (RTCLOK) or VCOUNT just waits out the extra time.

The Atari computers have no **Remove sprite limit**: their player-missile graphics are four players and four missiles that
GTIA always draws, with no per-line limit to lift; games that show more objects reuse the players down the screen or on
alternate frames, which only the game itself could change.

## Colour correction (LCD colours)

The Game Boy Color and the Game Boy Advance screens did not show colours the way a modern monitor does: games were drawn
for screens with paler, mixed colours and a darker middle range. With this option their colours are mapped to look like
those screens (the Game Boy Color mapping uses the formula in the Pan Docs; the Game Boy Advance mapping is BeamRacer's own
model of its unlit screen (unverified against measurements)). Original Game Boy games keep their palette choice (**Game Boy
colours** in [Display](display.md)).

## PlayStation picture enhancements

The PlayStation draws 3D with integer screen positions and maps textures without perspective, so models wobble and jitter
as they move and textures on large polygons warp and swim. **Settings > PlayStation** (Windows: **Emulation > PlayStation**;
libretro: core options) has three switches against this, all off by default:

- **Precise geometry (PGXP, less wobble)**: the geometry chip's vertices keep their full precision and depth on their way to
  the drawing chip. On its own the positions are still rounded to whole pixels; it is what the other two need.
- **Perspective-correct textures**: textures (and shading) on 3D polygons follow the polygon's depth: no warping.
- **Subpixel rasterising**: 3D edges fall between pixels instead of snapping to them, so slow movement is smooth.

Only polygons whose vertices came straight from the geometry chip change; 2D pictures, text and the interface are drawn as on
the console. A game that changes its vertices on the main CPU before drawing them keeps the console's positions there.

More switches in the same place, also off by default:

- **Internal resolution** (1x (the console's resolution) to 8x; Android: up to 4x): the whole picture is drawn 2 to 8 times as
  wide and as tall, so 3D edges and textures are sharp on a large screen. With precise geometry 3D lands between the console's
  pixels too. Effects that draw into a picture and reuse it (render to texture) are drawn at the higher resolution as well.
  Each step costs memory (8 MB times the scale squared: 32 MB at 4x, 128 MB at 8x) and speed (see the
  [core page](../cores/ps1.md#speed)); when there is not enough memory a lower scale is used.
- **True colour (no dithering)**: the PlayStation draws in 15-bit colour with a fine dither pattern over its shading. With this
  on, colours keep 24 bits and there is no dither: smooth gradients. Off keeps the console's 15-bit look at any resolution.
- **Widescreen (16:9)** (needs precise geometry): 3D is drawn narrower and the picture is shown 16:9, so 3D games show more
  at the sides. The game itself is not changed, so it still leaves out what it would not show on a 4:3 screen: things can be
  missing or pop in at the far sides. 2D (the HUD, menus, text, pre-rendered backgrounds) is stretched to the wider picture,
  and in games with pre-rendered backgrounds (Resident Evil, for one) the 3D characters no longer line up with
  the background: leave it off for those.
- **Texture filtering (bilinear)**: textures are blended smoothly between their texels instead of showing blocky texels up close.
  **Keep 2D sharp** (on by default, with filtering) leaves sprites, text and 2D screens drawn texel for pixel with the console's
  sharp texels.

The game itself runs exactly as on the console (the enhanced picture is drawn into a VRAM of its own), so all the switches
apply at once, are each player's own in netplay, are not recorded in movies and are allowed in RetroAchievements hardcore
mode. With a higher internal resolution, run-ahead and rewind copy the larger picture's VRAM with each state they keep, which
costs speed at 4x and above. The scanline and CRT filters, thumbnails and the video recorder show the console's resolution
(with the enhancements' colours and shapes).

## High-resolution Mode 7 and rotation

The Super NES's Mode 7 (the floors of F-Zero, Super Mario Kart and Pilotwings, the maps and title screens of many games)
and the Game Boy Advance's rotated and scaled backgrounds and sprites (Mario Kart: Super Circuit, F-Zero: Maximum Velocity)
turn, shrink and tilt a picture. The console works out one point of that picture for each pixel of its screen, so a far-off
floor breaks up into shimmering dots and stair-steps. With **High-resolution Mode 7** (Super NES) or **High-resolution
rotation** (Game Boy Advance) at 2x, 3x or 4x, BeamRacer works out a point for each pixel of a picture 2, 3 or 4 times as
wide and as tall: the same scene, with the detail between the console's pixels filled in.

- Only the rotated layer is drawn finer: on the Super NES, BG1 in Mode 7; on the Game Boy Advance, the rotation backgrounds
  (BG2 in mode 1, BG2 and BG3 in mode 2) and the rotated sprites. Everything else (other backgrounds, sprites, text, the
  windows, colour effects and brightness) is the console's own pixels made bigger, and each finer pixel is mixed with them
  as the console mixes its own, so transparency, priorities and colour effects stay right.
- A layer with mosaic on shows big blocks on the console too, so it stays as it is.
- **Smooth Mode 7 perspective** (Super NES): games tilt their Mode 7 floor by changing it on every line of the screen, so
  the finer lines between two console lines would show small steps. With this on, those in-between lines blend one line's
  view into the next, for a smooth floor. Lines where the view jumps (a split screen's two halves) are not blended. It only
  shows with High-resolution Mode 7 on.
- A Super NES frame with a hi-res (512-dot) or interlaced line keeps the console's picture, as does a game with an
  [HD pack](../tools/hd-packs.md) attached (the pack's picture is shown).
- The game runs exactly as on the console: only the picture changes, never what the game sees, so save states, movies,
  netplay and RetroAchievements (hardcore mode too) are as with the option off. It is not recorded in movies and each
  netplay player chooses their own.
- What still shows the console's resolution: the scanline and CRT filters (they draw the console's picture, one line per
  console line), the video recorder, thumbnails and the layer viewers. Screenshots (the raw kind) save the larger picture.
- The layer switches (View > Layers) work with it on: a hidden layer is hidden at the higher resolution too.
- Speed: see the [Super NES core page](../cores/snes.md) and the [GBA core page](../cores/gba.md).

## Netplay, movies and states

- Netplay: every player runs the host's sprite-limit and overclock settings (they travel with the game when a player joins),
  so the games stay in step; the items are greyed out during a session. Colour correction and the high-resolution layers
  are each player's own.
  A session with a player in RetroAchievements hardcore mode runs no overclock on any peer.
- Movies record the sprite-limit and overclock settings, and play them back the same; colour correction and the
  high-resolution layers are not recorded.
  A movie stores what the console ran: a recording made in RetroAchievements hardcore mode has no overclock, since none ran.
  The sprite-limit and overclock items are greyed out while a movie records or plays (the movie sets them; the desktop,
  Android and cross-platform menus alike), so a change cannot seem to apply to a movie that ignores it. Colour correction stays
  available, as it is not part of a movie.
- Save states keep the game's state; the settings are not part of a state, so a state made with an overclock loads without
  one if it is off.
