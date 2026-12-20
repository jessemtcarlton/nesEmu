# Lua scripting manual

[Documentation home](../index.md) | [User manual](../manual/index.md) | [Tools](../tools/index.md)

BeamRacer runs Lua scripts alongside the game. A script can draw over the picture (text, boxes, lines, graphs, the
controller), draw in canvases of its own outside the picture, read and write memory, run code when the CPU reads, writes or
executes an address, press buttons, and save and load states in memory. Its API follows the names of FCEUX, BizHawk and
Mesen, so most scripts written for those emulators run unchanged.

The interpreter is MoonSharp, a managed implementation of Lua 5.2. It runs the same way on the desktop app, on Android and
in the headless test tool, and every drawing is rasterized by the same code on all three, so a script looks identical
everywhere.

**Systems.** Lua scripts run on NES games (and Famicom Disk System and NSF files, which use the NES core). The script host
is attached to the NES core: its memory, PPU, OAM, joypad, save state and debugger functions all address the NES. The Lua
window is not offered while a game for another system runs, and loading such a game stops the script. Two parts of
the API are written for every system: `inputdisplay.*` and `input.layout()` describe and draw the running console's own
controllers; the test suite checks them with the NES, Game Boy, Super NES and Game Boy Advance layouts. See
[Which systems](reference.md#which-systems) for the details.

## Contents

| page | what it covers |
|---|---|
| [Getting started](getting-started.md) | Opening the Lua window (desktop and Android), the first script, the execution model, errors, the command line and the headless test tool |
| [The script editor](editor.md) | The desktop editor (line numbers, highlighting, Save & Run, auto-reload, error lines) and the Android editor |
| [Drawing and canvases](canvas.md) | How overlay drawing works: coordinates, resolution, clipping, colours, text, HUD anchors, the screen space, persistence, canvases, and what ends up in screenshots and recordings |
| [API reference](reference.md) | Every native function: `emu`, `debugger`, `memory`, `ppu`, `oam`, `joypad`, `savestate`, `gui`, colours, `inputdisplay`, `input.layout`, canvases, `movie` and the lag counter |
| [BizHawk and FCEUX compatibility](reference-compat.md) | `mainmemory`, memory domains, `event`, `client`, `console`, `bizstring`, `memorysavestate`, the BizHawk `gui.draw*` functions, FCEUX globals and stubs |
| [Mesen compatibility](reference-mesen.md) | The Mesen 0.9 / Mesen 2 / MesenCE functions on `emu`: memory types, events, memory callbacks, drawing, state, execution control, labels, access counters, CDL, cheats |
| [Examples](examples.md) | Seven example scripts explained: a HUD, hitboxes, an input recorder, a memory watch, a menu bot, a canvas and TAS helpers |

## Example scripts

The examples live in [examples/](examples/). Each one is run by the test suite (`NesTest luatest`) on the nestest ROM and
must finish its frames without a Lua error, so they stay in step with the API.

| script | shows |
|---|---|
| [hud.lua](examples/hud.lua) | anchored HUD text, a rolling graph, the controller display |
| [hitboxes.lua](examples/hitboxes.lua) | sprite boxes from OAM, grouping sprites into objects, a mouse inspector |
| [input_recorder.lua](examples/input_recorder.lua) | recording input into a table and replaying it from a save state |
| [memory_watch.lua](examples/memory_watch.lua) | a RAM watch list, write hooks, an exit callback |
| [bot.lua](examples/bot.lua) | a deterministic bot that drives a menu and reads the result from the nametable |
| [canvas.lua](examples/canvas.lua) | a RAM map drawn in a canvas window, canvas mouse input |
| [tas_helpers.lua](examples/tas_helpers.lua) | frame and lag counters, a save-state search for the earliest frame an input is accepted |

More scripts ship in the repository's `scripts/` folder (Super Mario Bros. HUD, RAM watch, sprite boxes, input display, and
scripts written in BizHawk, FCEUX and Mesen style).
