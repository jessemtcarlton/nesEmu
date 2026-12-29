# First run

[Manual contents](index.md)

## Desktop

Start `BeamRacer.exe`. The window is titled "BeamRacer" and shows an empty picture, the menu bar and a status bar.

![The main window with an NES game loaded: the menu bar has File, Emulation, Disk, View, Input, Tools, Netplay, Debug and Help; the status bar shows the sync mode and "State slot 0 (F5 save, F7 load, 0-9 / F8 select)"](../img/manual/main-window-nes.png)

- The menu bar is **File, Emulation, Disk, View, Input, Tools, Netplay, Debug, Help** while an NES game (or nothing) is
  loaded. **Disk** and **Debug** are NES-only and disappear while a game of another system runs, together with the other
  NES-only items (see [Desktop menus](menus-desktop.md#items-that-hide-per-system)).
- The status bar shows messages on the left and the current state slot with its keys on the right, for example
  "State slot 0  (F5 save, F7 load, 0-9 / F8 select)". While a movie plays or netplay runs, a line about it appears there
  too; while recording video, a magenta "REC" time.
- The title bar shows the game, the frame rate (for example "[60.1 fps]"), "[paused]", "[rewinding]" and
  "[RetroAchievements hardcore]" when they apply.

If you have chosen a library folder before and **Show library when BeamRacer starts without a game** is on (it is by
default), the Library window opens at start. On a first run there is no folder yet, so nothing opens.

![The main window while a Mega Drive game runs: Disk and Debug are hidden](../img/manual/main-window-mega-drive.png)

### The first five minutes

1. **Open a game.** **File > Open game…** (Ctrl+O), drag a file onto the window, or **File > Library…**
   (Ctrl+Shift+O) and choose a folder. See [Opening games](opening-games.md).
2. **Play with the keyboard.** Arrows move, X is A, Z is B, Enter is Start, Right Shift or Space is Select. Other systems
   use the same keys for their buttons (see [Controls](controls.md)).
3. **Plug in a controller.** Xbox-compatible controllers, PlayStation controllers (DualShock 4, DualSense) and other
   HID gamepads work without setup: player 1 takes the first one. To check or change it, open **Input > Controllers,
   buttons & hotkeys…**.
4. **Save your place.** F5 saves a state to the current slot, F7 loads it, 0-9 pick a slot. Battery saves (the game's own
   save) are written automatically.
5. **Speed.** Hold Tab to fast-forward, hold Backspace to rewind, P pauses.
6. **Look.** View > Filter, View > TV frame and View > Display settings… change the picture. F11 or Alt+Enter is
   fullscreen; Esc leaves it.

### Defaults worth knowing

| Setting | Default |
|---|---|
| Window scale | 3x (View > Scale) |
| Renderer | Direct3D 11, sync automatic (View > Renderer) |
| Red slowdown mark | on (View > Renderer > Slowdown indicator (a red mark when the emulation slows down)) |
| Rewind | on, hold Backspace |
| Run-ahead | 1 frame |
| Pitch-corrected audio at non-1x speed | on |
| Sound | Stereo |
| Fast-forward speed | Unlimited |
| Choose devices by the game | on |
| Turbo rate | 15 presses / second |
| FDS BIOS, GBA BIOS, 32X BIOS | Automatic (your file if found, else BeamRacer's built-in one) |

## Android

Install the APK (see [Installing](installing.md)) and open BeamRacer.

- With no game loaded the screen shows an **Open game…** button. Tap it to pick a file, or open the menu (the ☰ button) and
  choose **Library…** to add a folder of games.
- The ☰ button opens the slide-out menu, called "Pit stop". From a controller, the **Open menu** hotkey opens it (the
  controller's Mode / Home / PS / Xbox button by default). See [Android menu](menus-android.md).
- The last game you played is opened again the next time the app starts.
- On-screen controls appear over the picture. They hide while a controller is used and come back when you touch the
  screen (this can be changed in **Input > Controllers, buttons & hotkeys…**, Players tab, "On-screen controls").

### The first five minutes on Android

1. ☰ > **Library…** > **+ Add folder…**, pick the folder holding your games (Android asks for access once). Or ☰ >
   **Open game…** for a single file.
2. Tap a game to play it.
3. Hold the ◀◀ touch button to rewind (the **Rewind (hold the rewind button)** switch is in the menu's **Speed** section); hold the fast-forward
   touch button to fast-forward. Slide a finger up off either button to lock it on.
4. Save and load states in ☰ > **Save / load state**: tap a slot, then **Save to slot N** / **Load slot N**.

Next: [Opening games](opening-games.md)
