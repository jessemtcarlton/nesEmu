# Enhancements (the other consoles)

[Manual contents](index.md)

Optional changes to how the Master System family, Mega Drive (with the 32X and the Sega CD), PC Engine, Game Boy, Super
NES, Game Boy Advance and MSX run: fewer vanishing sprites, less slowdown, the colours of a handheld's own screen. All of
them are off by default: off is the real console. The NES has its own options for the same things (**Remove sprite limit**
in [Display](display.md#nes-picture-options) and **Reduce slowdown** in [Speed](speed.md#reduce-slowdown-nes)).

## Where

- Desktop: at the end of each system's own menu in **Emulation** (shown while one of its games runs, or always when no
  game is loaded): **Remove sprite limit (less flicker)**, **Overclock CPU (reduce slowdown)** with Off (the real console),
  +25% CPU time, +50% CPU time, +100% CPU time, and, for the Game Boy and the Game Boy Advance, **Colour correction (LCD
  colours)**.
- Android: ☰ > the system's section: **Remove sprite limit (less flicker)**, **Overclock CPU (reduce slowdown)** (Off, +25%,
  +50%, +100%) and **Colour correction (LCD colours)**.

Each family has its own setting: the Master System, Game Gear and SG-1000 share one, the Mega Drive, 32X and Sega CD share
one, the PC Engine and SuperGrafx share one, the Game Boy and Game Boy Color share one, MSX and MSX2 share one. A change
applies at once to a running game.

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
  it; turn it off for such a game.
- The Game Boy's overclock is the CPU only: the Game Boy Color's double-speed mode in a game that does not ask for it would
  also speed its timers up, so BeamRacer keeps the timers at the console's speed.
- Mega Drive cartridges only: 32X and Sega CD games do their heavy work on the 32X's SH-2s or the Sega CD's own 68000, which
  the extra time does not run, so the item is greyed out for them.
- The Super NES's extra time is the main CPU's (and its DMA); the coprocessors in some cartridges (SA-1, Super FX) run at
  their own speed.

## Colour correction (LCD colours)

The Game Boy Color and the Game Boy Advance screens did not show colours the way a modern monitor does: games were drawn
for screens with paler, mixed colours and a darker middle range. With this option their colours are mapped to look like
those screens (the Game Boy Color mapping uses the formula in the Pan Docs; the Game Boy Advance mapping is BeamRacer's own
model of its unlit screen (unverified against measurements)). Original Game Boy games keep their palette choice (**Game Boy
colours** in [Display](display.md)).

## Netplay, movies and states

- Netplay: every player runs the host's sprite-limit and overclock settings (they travel with the game when a player joins),
  so the games stay in step; the items are greyed out during a session. Colour correction is each player's own.
- Movies record the sprite-limit and overclock settings, and play them back the same; colour correction is not recorded.
- Save states keep the game's state; the settings are not part of a state, so a state made with an overclock loads without
  one if it is off.
