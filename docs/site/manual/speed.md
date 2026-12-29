# Speed

[Manual contents](index.md)

Rewind, fast-forward, slow motion, frame advance, run-ahead and the two NES-era timing helpers, Overclock CPU (reduce slowdown) and Run
50 Hz games at 60 Hz.

## Rewind

- Desktop: hold **Backspace** (the "Rewind (hold)" hotkey). **Emulation > Rewind (hold Backspace)** turns rewind on or off
  (on by default). **Shift+F6** steps back exactly one frame ("Frame rewind (step back one frame)"); hold it to keep
  stepping.
- Android: hold the ◀◀ touch button (slide up off it to lock it on), or the L1 hotkey on a controller. ☰ > **Speed** >
  **Rewind (hold the rewind button)** (also in Settings > **Speed and rewind**).
- On a controller, the shoulder buttons a console has no use for can rewind too: by default LT / RT (L2 / R2) rewind and
  fast-forward on the NES, Game Boy, Sega 8-bit consoles and the others whose pad has no L / R. See
  [Shoulder buttons](controls.md#shoulder-buttons-on-consoles-without-them).
- **Speed**: 1×, 2×, 4× or 8× (frames stepped back per frame shown; default 1×, as fast as the game ran). Holding
  fast-forward while rewinding goes 4 times faster again (scrubbing): 8× with fast-forward held steps back 32 frames per
  frame shown. While rewinding, fast-forward does not speed up the pace itself, only the steps.
- **History length**: 30 s, 1 min, 2 min, 5 min or 10 min (default 30 s). A shorter length drops the oldest history and
  keeps the rest. The menu shows what the length costs for the running game: "This game: about 12 MB for 5 min (snapshot
  15 KB, 310 bytes each compressed)". Each frame of history is stored as what changed since the next frame (the newest
  frame whole), so a NES game takes a few hundred bytes a frame instead of its whole state. The history may take at most
  256 MB on the desktop and 96 MB on Android; past that the oldest history goes, and the line says how long the history can
  be for that game ("capped at 256 MB: keeps about 3 min").
- The 32X, Sega CD and FM Towns, whose states are near a megabyte, take a snapshot every second frame (desktop) or third
  frame (Android; every third / fourth on the FM Towns), so their rewind goes faster than the game ran.
- Windows: **File > Settings… > Speed and rewind** (**Emulation > Rewind settings** opens it): **Rewind speed** and
  **Rewind history length**. The cross-platform app: **Emulation > Rewind settings** > **Speed**, **History length**, and the
  memory line under them. Android: ☰ >
  **Settings…** > **Speed and rewind** > **Rewind speed**, **Rewind history length**, and the caption under them.
- Reverse playback shows the original pictures, and the sound plays backwards. The title bar shows "[rewinding]".

### Save states that keep the rewind history

**Save states keep rewind history** (Windows: **File > Settings… > Saves and states**; the cross-platform app: **Emulation > Rewind settings**; Android: ☰ > **Settings…** > **Saves and states**; off by
default) stores the rewind history in every save state you make. After loading such a state, rewind goes back past the
moment it was saved: if you saved at a bad spot, load the state and rewind a minute or two. The line under the setting says
what it adds to each state of the running game now ("Each state of this game adds up to 4.2 MB now"; the file is smaller,
as the history is compressed once more).

- Only the history the length setting keeps is stored, and loading keeps at most the length set when you load.
- The history fits only the build of BeamRacer that made it (it holds the console's internal snapshots, not the portable
  state). Another build, another console or a damaged file loads the state without its history and says so: "This state's
  rewind history was not loaded: it was made by another build of BeamRacer".
- Older states, and states made with the setting off, are unchanged. A state with history is the ordinary state followed
  by a separate section, so a tool that reads only the state reads it as before.
- Auto states (on close and the periodic ones) do not keep the history.
- Not available in RetroAchievements hardcore, during netplay, during movie recording or playback, in the TAS editor (it
  has its own history) or while the debugger is attached.

## Fast-forward

- Hold **Tab** (desktop), hold the fast-forward touch button or **R1** (Android).
- Toggle: **`** (backtick) or **Shift+Tab** (desktop, the hotkey "Fast-forward on / off", or Emulation > Speed >
  **Fast-forward**); **Fast-forward on / off** on Android (unbound by default).
- Speed: **Emulation > Speed > Fast-forward speed**: 2x, 3x, 4x, 8x, Unlimited (default Unlimited). Android: ☰ > **Settings…** >
  **Speed and rewind** > **Fast-forward speed (hold)**: the same list.
- **Emulation > Speed > Frameskip**: Auto, 0 to 9 (the same on Android). Skipping frames draws fewer pictures, so
  fast-forward goes faster on a slow machine.
- Sound: with **Pitch-corrected audio at non-1x speed** on (the default), fast-forward and slow motion keep the music's
  pitch (time-stretched); off, they are muted.
- Fast-forward is allowed in RetroAchievements hardcore. It is off during netplay (the host's session speed applies).

## Game speed and slow motion

- **Emulation > Speed**: 25% (slow motion), 50% (slow motion), 75% (slow motion), 100%, 150%, 200%, 300%, Unlimited. The list stays open on a choice, so speeds can be tried one after another.
- **\\** (backslash, the hotkey "Slow motion on / off") switches between 100% and the last slow-motion speed (50% at first).
- Android: ☰ > **Speed** > **Game speed** (also Settings > **Speed and rewind**): the same list (25% to 300% and Unlimited).
- Speeds below 100% are refused in RetroAchievements hardcore ("Slow motion is disabled in RetroAchievements hardcore
  mode"). Speeds above are allowed.
- In netplay the host sets the session speed for everyone (see [Netplay](netplay.md#session-speed)).

## Pause and frame advance

- **P** pauses and resumes. The title shows "[paused]".
- **F6** ("Frame advance") pauses if the game is running, then advances one frame per press; hold it to keep advancing.
  Android: ☰ > **TAS tools** > **Frame advance**, or the on-screen pause / frame-advance bar (Settings > **On-screen display** >
  **Pause / frame-advance bar on screen**).
- Frame advance is refused in RetroAchievements hardcore and not available during netplay.
- The on-screen frame and lag counters (View > On-screen display) help when stepping. See also the TAS editor in the
  [tool tutorials](../tools/index.md).

## Run-ahead

Cuts input lag: each frame you see is emulated N frames ahead and rolled back, so a button press shows up N frames
sooner. From the menu's tooltip: "1 suits almost every game; 2+ can show glitches in games that react to input within a
frame. Off in netplay, fast-forward and while debugging."

- Desktop: **Emulation > Run-ahead**: Off, 1 frame (default), 2 frames, 3 frames, 4 frames.
- Android: ☰ > **Settings…** > **Speed and rewind** > **Run-ahead (frames)**: Off (default), 1, 2, 3, 4.
- Each run-ahead frame costs one more emulated frame per displayed frame (N + 1 in all), so it needs a faster CPU. If you
  see the red slowdown mark, lower it.

How rewind, run-ahead and rollback netplay use the same snapshots of the running game:

![Rewind, run-ahead and rollback netplay: three features over one mechanism, the core's raw snapshot](../img/diagrams/time-travel.png)

## Overclock CPU on the NES (reduce slowdown)

Gives NES games extra processing time so they slow down less than on a real NES. Off by default.

- Desktop: **Emulation > Speed > Overclock CPU (reduce slowdown)**: Off (real NES), Adaptive (only while the game slows down), Fixed:
  +25% CPU time, Fixed: +50% CPU time, Fixed: +100% CPU time.
- Android: ☰ > **Settings…** > **Enhancements** (or **NES**) > **Overclock CPU (reduce slowdown)**: Off, Adaptive, +25%,
  +50%, +100%.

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

- Desktop: **Emulation > Speed > Run 50 Hz games at 60 Hz**. Android: ☰ > **Settings…** > **Speed and rewind** > **Run 50 Hz
  games at 60 Hz**.
- The console's own timing is kept: every frame is exactly what the PAL console makes, only more of them per second. The
  music plays faster but keeps its pitch.
- Speed and fast-forward apply on top of it (100% means 60 Hz). The FPS display shows "PAL at 60 Hz".
- Allowed in RetroAchievements hardcore. In netplay the host's choice applies to everyone; a guest sees "(netplay: set by
  the host)".
- It applies to whatever runs at about 50 frames a second: the code checks the running console's frame rate, not the
  system, so a Super NES, Master System or Mega Drive game in PAL mode is paced at 60 Hz too. The NSF player is never
  affected.

Next: [Display](display.md)
