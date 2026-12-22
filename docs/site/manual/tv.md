# Google TV and Android TV

[Manual contents](index.md)

The Android app also runs on Google TV and Android TV devices (TVs, streaming sticks and boxes). It is the same APK as for
phones: on a TV it shows up on the home screen with its own banner, works with the remote and with controllers, and leaves
the touch controls off. The code is `src/NesAndroid/TvMode.cs` (the decisions), `Tv.cs` and `MainActivity.Tv.cs`.

## How the app knows it is on a TV

The app counts as running on a TV when Android reports the television UI mode, or when the device has the TV launcher
("leanback") feature. A device without a touch screen is not treated as a TV, but it does start with the on-screen controls
off.

## Installing (sideloading)

The app is not in a TV store; you install the APK yourself (see [Installing](installing.md#android) for where the APK is).

- **With adb** (from a computer on the same network): on the TV, turn on Developer options (Settings > System > About >
  press **Android TV OS build** seven times), then **USB debugging** or **Wireless debugging** in Settings > System >
  Developer options. Then `adb connect <TV address>` and `adb install <file>.apk`. The exact menu names differ between TV
  makers (unverified for any particular TV).
- **With a file manager or downloader app on the TV**: copy the APK to the TV (a USB stick, a network share, or a
  download), open it there and allow that app to install unknown apps when Android asks.

The APK holds code for 64-bit ARM, 32-bit ARM and x86-64. Many low-cost TV boxes and sticks run 32-bit ARM; the same APK
covers them, but they are slow: on such a box the 8-bit systems are the ones to expect full speed from (unverified per
device).

After installing, BeamRacer is on the TV's home screen (in the app row) with its banner. The manifest declares the TV
launcher feature as optional, so the same APK still installs on phones and tablets.

## Getting games onto the TV

Games are opened the same way as on a phone: **Open ROM...** or a folder in the [library](library.md) (**+ Add
folder...**). Both use Android's file picker, and most Google TV and Android TV devices come without it (the Google TV
emulator image has none, and only a stub that says "You don't have an app that can do this"). BeamRacer checks first:

- **Open ROM...** (and the other "open a file" buttons: patches, BIOS files, palettes, Lua scripts, ...) falls back to a
  file manager app that offers files to other apps, when one is installed. With none, it says "This device has no file
  picker. Install a file manager app, then try again."
- **+ Add folder...** needs the folder picker, which has no stand-in: without it the library says so, and games open one
  at a time.
- **Open with**: in a file manager on the TV, open a game file (`.nes`, `.zip`, `.gb`, ...) and choose BeamRacer (it is
  offered for files the file manager calls a ROM, a zip or plain binary data; which ones depends on the file manager). The
  game starts at once, replacing the one running, and is in the library's Recently played list afterwards.
- Saving files (exporting saves, recording a movie, saving a Lua script under a new name) needs the system file picker
  too; without it the app says so.

A game opened through a file manager may not reopen by itself after the TV restarts, because file managers do not all
grant lasting access (unverified per file manager); opening it again from the file manager works.

## The remote

| Remote key | With a game running | In menus and screens |
|---|---|---|
| D-pad | Player 1's d-pad (see **TV remote** below) | moves the focus |
| OK (centre) | Player 1's A | presses the focused control; held: the long-press action (library: the game's details, with Play in Cardboard, favourite and patch) |
| Play / Pause | Player 1's Start | - |
| Back | opens the in-game menu ("Pit stop") | closes the menu, the dialog or the screen |
| Back, held for 0.7 seconds or longer | asks "Quit BeamRacer?" (**Keep playing** is focused) | - |
| Menu (on remotes that have it) | opens the menu | closes the menu |

- The menu's Game section has **Close game** (back to the library, on its Systems view when the folders hold more than
  one system) and, on a TV, **Quit BeamRacer...** below it. Both save the game as "On close" first when **Save a state
  when the game closes** is on ([Auto states](saves-and-states.md#auto-states)); the quit question then says so.
- When a game with an "On close" state opens and **Resume when a game opens** is Ask, "Resume where you left off?" asks
  with **Resume** focused: OK resumes, Back or **Start over** runs the game from power on.
- The library's **Systems** view is a grid of tiles the remote moves through; OK chooses, Back returns to the shelf.
- The library's **A–Z picker** sits right of the shelf: Right reaches it, Up / Down move the letter (the shelf jumps along),
  Left returns to the shelf. In the menu panel, each section's band takes the focus too: OK folds or opens the section.
- With no game loaded the app starts in the library, with the focus on the first game (or on **Open file...** when the
  shelf is empty). Back from there shows the game screen with the focus on **Open ROM**; Back again leaves the app.
- While NES music (an NSF file) plays, the D-pad moves through the player's buttons and track list; on the position bar,
  left / right seek 5 seconds.
- The focused control always has a cyan outline (with a dark inner line on cyan and gradient buttons), so it stands out by
  at least 3:1 against what it is drawn on (checked by `NesTest tvtest` and `frontendtest`).

## Controllers

A controller is the best way to play on a TV. Pair it in the TV's Bluetooth settings, or plug it in by USB; BeamRacer
picks it up as player 1 when you press a button (see [Controls](controls.md#android-controls)).

- Open the menu with the controller's Mode / Home button, or by pressing **both sticks in (L3 + R3)**: many TVs keep the
  Home button for themselves. A controller's Back button (where it has one) opens the menu too.
- In menus, the d-pad or the left stick moves the focus and A presses. In the in-game menu B closes it; on the other
  screens B goes back through Android's own controller handling (unverified on TVs).

## Settings for TVs

In ☰ > Input > **Controllers / remap...** > **Players**:

- **On-screen controls**: on a TV the default is **Never show**. Choose **Hide when a controller is used** or **Always
  show** to bring them back (for a TV with a touch screen).
- **TV remote**: **Plays as player 1** (the default: the D-pad steers, OK is A and Play / Pause is Start, enough for
  simple games) or **Menus only** (the remote does nothing in the game; Back and Menu still open the menu).

## Screen layout on a TV

- The app runs in landscape only on a TV.
- Menus, settings screens and the overlays (the menu panel, FPS, messages, the NSF player) keep a margin of 48 by 27 dp from
  the screen's edges, clear of TV overscan. The game picture itself is not shrunk: it fills the screen as set in
  **Display...** (aspect, scaling, frames).
- Text in the app's own screens is 15% larger than on a phone, for reading from the sofa.

## Not on TVs

- The Family BASIC on-screen keyboard is touch only; on a TV, use a USB or Bluetooth keyboard (it types on the emulated
  keyboard).
- Tilt (MBC7 cartridges) needs an accelerometer, and Game Boy Camera games a camera: TVs usually have neither, so those
  games run without them.
- Cardboard (VR viewer) needs a phone.

Next: [Opening games](opening-games.md)
