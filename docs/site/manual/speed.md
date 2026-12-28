# Speed

[Manual contents](index.md)

Rewind, fast-forward, slow motion, frame advance, run-ahead and the two NES-era timing helpers, Reduce slowdown and Run
50 Hz games at 60 Hz.

## Rewind

- Desktop: hold **Backspace** (the "Rewind (hold)" hotkey). **Emulation > Rewind (hold Backspace)** turns rewind on or off
  (on by default). **Shift+F6** steps back exactly one frame ("Frame rewind (step back one frame)"); hold it to keep
  stepping.
- Android: hold the ◀◀ touch button (slide up off it to lock it on), or the L1 hotkey on a controller. ☰ > **Speed &
  audio** > **Rewind enabled**.
- About 30 seconds of history, capped by a memory budget. Systems with large states (Super NES, GBA and the like) take a
  snapshot every second or third frame instead of every frame, within a larger budget on the desktop.
- Reverse playback shows the original pictures; the sound is muted while rewinding. The title bar shows "[rewinding]".
- Not available in RetroAchievements hardcore, during netplay, during movie recording or playback, in the TAS editor (it
  has its own history) or while the debugger is attached.

## Fast-forward

- Hold **Tab** (desktop), hold the fast-forward touch button or **R1** (Android).
- Toggle: **`** (backtick) or **Shift+Tab** (desktop, "Toggle fast-forward"); **Fast-forward (toggle)** on Android
  (unbound by default).
- Speed: **Emulation > Speed > Fast-forward speed**: 2x, 3x, 4x, 8x, Unlimited (default Unlimited). Android: ☰ > **Speed &
  audio** > **Fast-forward speed (hold)**: 2x, 3x, 4x, Max.
- **Emulation > Speed > Frameskip**: Auto, 0 to 9 (Android: Auto, 0 to 3). Skipping frames draws fewer pictures, so
  fast-forward goes faster on a slow machine.
- Sound: with **Pitch-corrected audio at non-1x speed** on (the default), fast-forward and slow motion keep the music's
  pitch (time-stretched); off, they are muted.
- Fast-forward is allowed in RetroAchievements hardcore. It is off during netplay (the host's session speed applies).

## Game speed and slow motion

- **Emulation > Speed**: 25% (slow motion), 50% (slow motion), 75% (slow motion), 100%, 200%, Unlimited.
- **\\** (backslash, "Toggle slow motion") switches between 100% and the last slow-motion speed (50% at first).
- Android: ☰ > **Speed & audio** > **Game speed**: 25%, 50%, 75%, 100%, 125%, 150%, 200%, 300%.
- Speeds below 100% are refused in RetroAchievements hardcore ("Slow motion is disabled in RetroAchievements hardcore
  mode"). Speeds above are allowed.
- In netplay the host sets the session speed for everyone (see [Netplay](netplay.md#session-speed)).

## Pause and frame advance

- **P** pauses and resumes. The title shows "[paused]".
- **F6** ("Frame advance") pauses if the game is running, then advances one frame per press; hold it to keep advancing.
  Android: ☰ > **TAS tools** > **Frame advance**, or the on-screen pause / frame-advance bar (**Pause / frame-advance bar
  on screen**).
- Frame advance is refused in RetroAchievements hardcore and not available during netplay.
- The on-screen frame and lag counters (View > On-screen display) help when stepping. See also the TAS editor in the
  [tool tutorials](../tools/index.md).

## Run-ahead

Cuts input lag: each frame you see is emulated N frames ahead and rolled back, so a button press shows up N frames
sooner. From the menu's tooltip: "1 suits almost every game; 2+ can show glitches in games that react to input within a
frame. Off in netplay, fast-forward and while debugging."

- Desktop: **Emulation > Run-ahead**: Off, 1 frame (default), 2 frames, 3 frames, 4 frames.
- Android: ☰ > **Speed & audio** > **Run-ahead (frames)**: Off (default), 1, 2, 3, 4.
- Each run-ahead frame costs one more emulated frame per displayed frame (N + 1 in all), so it needs a faster CPU. If you
  see the red slowdown mark, lower it.

How rewind, run-ahead and rollback netplay use the same snapshots of the running game:

![Rewind, run-ahead and rollback netplay: three features over one mechanism, the core's raw snapshot](../img/diagrams/time-travel.png)

## Reduce slowdown (NES)

Gives NES games extra processing time so they slow down less than on a real NES. Off by default.

- Desktop: **Emulation > Speed > Reduce slowdown**: Off (real NES), Adaptive (only while the game slows down), Fixed:
  +25% CPU time, Fixed: +50% CPU time, Fixed: +100% CPU time.
- Android: ☰ > **Speed & audio** > **Reduce slowdown**: Off, Adaptive, +25%, +50%, +100%.

How it works: once per frame, after the picture is drawn, the CPU runs alone for a while; the picture, the music and the
frame rate stay as they were. Adaptive adds time only while the game is lagging and removes it after two seconds without.
Games whose logic runs at 30 frames a second by design cannot be helped. It is turned off for netplay, movies, the TAS
editor, RetroAchievements hardcore, the NSF player and the debugger. The fixed amounts cost CPU (and battery) on every
frame; Adaptive only while a game slows down.

The other consoles have the same kind of help as **Overclock CPU (reduce slowdown)** in their own menus: see
[Enhancements](enhancements.md#overclock-cpu-reduce-slowdown).

## Run 50 Hz games at 60 Hz

Runs 50 Hz games (PAL and Dendy NES games, any game on a PAL or Dendy console revision or region, and other systems' PAL
games) at the NTSC rate of about 60 frames a
second instead of 50: about 20% faster, and vsync-locked on a 60 Hz display. Off by default.

- Desktop: **Emulation > Speed > Run 50 Hz games at 60 Hz**. Android: ☰ > **Speed & audio** > **Run 50 Hz games at 60
  Hz**.
- The console's own timing is kept: every frame is exactly what the PAL console makes, only more of them per second. The
  music plays faster but keeps its pitch.
- Speed and fast-forward apply on top of it (100% means 60 Hz). The FPS display shows "PAL at 60 Hz".
- Allowed in RetroAchievements hardcore. In netplay the host's choice applies to everyone; a guest sees "(netplay: set by
  the host)".
- It applies to whatever runs at about 50 frames a second: the code checks the running console's frame rate, not the
  system, so a Super NES, Master System or Mega Drive game in PAL mode is paced at 60 Hz too. The NSF player is never
  affected.

Next: [Display](display.md)
