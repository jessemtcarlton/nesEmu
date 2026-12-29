# Getting started

[Lua manual](index.md) | [Documentation home](../index.md) | [User manual](../manual/index.md)

## Opening the Lua window

**Desktop.** Load a game (any system), then choose **Tools > Lua Script Window…** or press **Ctrl+L**. Loading a game
for another system than the script was started on stops the script; the window stays open. The window has the script editor on top and the console below it (see
[The script editor](editor.md)). Open a `.lua` file with **Open…** (Ctrl+O): it is loaded into the editor and started.
You can also drop a `.lua` file on the window, or pick one from the recent list in the path box.

**Android.** Load a game (any system), open the menu and choose **Game > Lua script…**. The dialog shows the console and has
**Load…** (pick a file with the system's document picker; the script starts), **Restart** (reads the last loaded file
again and restarts it), **Stop**, **Edit script** (a full-screen editor for the loaded script) and **New script** (an
editor with a starting script that runs without being saved).

**Cross-platform app (Avalonia).** **Tools > Lua Script Window…** (Ctrl+L) opens the same editor and console as the desktop
app's, with the same buttons, keys, recent scripts, auto-reload and error line, line numbers in the margin and the same syntax colours (the
line and column are shown under it). A script's canvases open in windows of their own.
**Tools > Run a Lua script…** starts a `.lua` file without the window (its errors show on the status line); **Restart the Lua script**
runs the last file again and **Stop the Lua script** stops it.

On both, the Lua window is closed and the script stopped when RetroAchievements hardcore mode is turned on; while hardcore
mode is on the window cannot be opened.

**Command line (desktop).** `BeamRacer.exe <rom> --lua <script.lua>` loads the game (any system) and starts the script.

**Headless.** The test tool renders a script without a window:

```
NesTest luashot <rom> <script.lua> <frames> <out.png> [--scale N] [--press <hex>@<from>-<to>]
```

It runs `<frames>` frames with the script, then saves the last frame with the overlay at `--scale` (default 4) as a PNG, and
each canvas as `<out>-canvas<n>.png`. Console output is printed with a `[lua]` prefix. `luashot` runs NES games only; for
any system use `luarun`:

```
NesTest luarun <rom> <script.lua>... [--frames N] [--out DIR] [--scale K] [--state FILE] [--view WxH]
               [--superfx-timing emulators|documentation]
```

It runs every script given against the game (all of them each frame, in order, like the apps run one), for `N` frames
(default 600; when every script's main body has ended and they run on callbacks, as Mesen scripts do, up to 216000 frames
until they stop, for example with `emu.stop()`), starting from the save state `FILE` if given. `--superfx-timing` sets the Super NES > Super FX timing (default emulators). Scripts may open files with
`io.open` here (the apps do not allow it). A script controls the run by printing: `@png NAME` saves the
picture with every script's overlay as `DIR/NAME.png` (scaled `K` times, default 2) and `DIR/NAME-1x.png`, `@save FILE` and
`@load FILE` write and read a save state in `DIR`, and `@quit` ends the run. Other console lines are printed with the frame
number. With `--view WxH` the pictures are a whole W x H window (the picture fitted as the apps fit it, black bars
beside it, and what scripts draw in them with `gui.margin`). A driver script that presses buttons (`joypad.set`) can so play a game to the point another script is about.
`NesTest luatest [rom]` runs the scripting test suite.

## A first script

```lua
-- runs once per frame
while true do
  gui.text(8, 8, "frame " .. emu.framecount())
  emu.frameadvance()
end
```

This is the script the desktop editor starts with (New). Press **F5** (Save & Run): the frame number appears in the top
left corner of the game.

## How a script runs

The script's main body is a coroutine. It starts when the script is loaded and runs up to its first
`emu.frameadvance()`. After that it is resumed once per emulated frame: every `emu.frameadvance()` emulates one frame and
continues after the call.

Each frame the host does, in this order:

1. clears the drawing list (unless `gui.persist(true)` was called),
2. runs the `emu.registerbefore` / `event.onframestart` callbacks, then Mesen `inputPolled` callbacks,
3. applies the buttons set with `joypad.set` / `emu.setInput` to this frame,
4. emulates the frame (memory and execution hooks run here, during the frame),
5. runs the `emu.registerafter` / `event.onframeend` callbacks and the `gui.register` function,
6. resumes the main body,
7. publishes the drawing list, which is shown with this frame.

A script whose main body ends (no loop) stays loaded: its callbacks keep running until it is stopped. Scripts do not run
while the emulation is paused, stopped in the debugger or rewinding; the last overlay stays on the screen.

`emu.frameadvance()` (and its alias `emu.yield()`) can only be called from the main body. Calling it from a callback is an
error.

Scripts are stopped when a game is loaded, when netplay starts, and when hardcore mode is turned on.

## Errors

A syntax error, a runtime error or an `error()` call, in the main body or in any callback, stops the script. The console
shows

```
Lua error: myscript.lua:(12,5-9): attempt to index a nil value
Script stopped due to an error.
```

and the overlay is cleared. The emulator itself is not affected. In the desktop editor the error line is selected and marked
red in the gutter; in the Android editor the cursor moves to it.

A watchdog stops a script that spends more than 250 ms of Lua time in one frame without calling `emu.frameadvance()` (an
endless loop): `script used more than 250 ms in one frame without calling emu.frameadvance() (infinite loop?)`.

## Restrictions

* **Netplay**: memory hooks do not fire, and `joypad.set`, `emu.setInput`, memory writes, `savestate.load`, `emu.reset` and
  the other functions that change the game raise an error (`... is disabled during netplay`).
* **RetroAchievements hardcore mode**: the Lua window cannot be opened.
* **Movies and the TAS editor**: while a movie plays or records, or the TAS editor is open, loading a state from a script is
  refused. While a movie plays, its input replaces the buttons set with `joypad.set`; while one records, the script's buttons
  are recorded.
* **Sandbox**: there is no `io` library, no `os.execute` and no file access. `os.time`, `os.clock` and `os.date` work.
  `require` and `dofile` load only `.lua` files from the script's own folder (desktop and `luashot`; not on Android, where
  scripts come from the document picker). `load` / `loadstring` compile strings.
* **Numbers**: Lua 5.2 numbers are doubles. Use `bit32` (alias `bit`) or the FCEUX globals `AND`, `OR`, `XOR`, `SHIFT`,
  `BIT` for bit operations. There is no `goto`.

## Where next

* [The script editor](editor.md)
* [Drawing and canvases](canvas.md)
* [API reference](reference.md)
* [Examples](examples.md)
