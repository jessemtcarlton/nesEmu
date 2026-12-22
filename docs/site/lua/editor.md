# The script editor

[Lua manual](index.md) | [Getting started](getting-started.md) | [Documentation home](../index.md)

## Desktop

**Tools > Lua Script Window...** (Ctrl+L) opens a window with a toolbar, a path box, the editor and the console. The divider
between editor and console can be dragged.

When the window opens, the most recent script that still exists is shown in the editor but not started (if it is the
script already running, the window treats it as the loaded script). With no recent script the editor holds a starting
script:

```lua
-- New script: runs once per frame. F5 = save & run.

while true do
  gui.text(8, 8, "frame " .. emu.framecount())
  emu.frameadvance()
end
```

### Toolbar and keys

| button | key | what it does |
|---|---|---|
| New | Ctrl+N | A new untitled script with the starting text (asks about unsaved changes first) |
| Open... | Ctrl+O | Pick a `.lua` file: it is loaded into the editor **and started** |
| Save | Ctrl+S | Save; an untitled script asks for a name |
| Save As... | Ctrl+Shift+S | Save under a new name |
| Save & Run | F5 | Saves the script if it has a file and changes, then (re)starts it. An **untitled** script runs straight from the editor without being saved (the console shows `--- untitled.lua (not saved) ---`) |
| Stop | Shift+F5 | Stops the script |
| Restart | | Reads the file from disk again (when the editor has no unsaved changes) and restarts it |
| Clear console | | Empties the console |
| Auto-reload | | When on (the default), a script whose file is changed by another program is restarted; see below |
| Overlay in screenshots | | When on (the default), screenshots include the script's drawing; see [Drawing and canvases](canvas.md#screenshots-and-recordings) |

The toolbar also shows whether a script is running and the caret position (`Ln 12, Col 5`). The window title shows the
file name and `*` when there are unsaved changes.

The **path box** above the editor lists the 10 most recent scripts; choosing one opens and starts it. Typing a path and
pressing Enter does the same, and so does the **...** button next to it (the file dialog). A `.lua` file dropped on the
window is opened and started.

Before New, Open and closing the window, unsaved changes are asked about (Yes saves, No discards, Cancel goes back).

### Editing

* Monospace text without word wrap, with a line-number gutter.
* Syntax highlighting of keywords, strings (including long `[[...]]` strings), comments (including `--[[...]]`), numbers and
  the API's global names (`emu`, `memory`, `gui`, `joypad`, `savestate`, `ppu`, `oam`, `inputdisplay`, the compatibility
  tables and the Lua standard library). Only the visible lines are coloured, a moment after typing or scrolling stops, so
  large files stay fast; the colouring is kept out of the undo history, so Ctrl+Z only undoes edits.
* **Tab** inserts two spaces (when nothing is selected).
* **Enter** keeps the indentation of the current line.
* Paste inserts plain text.

### Errors

When the running script fails, the console shows the error, and if the error is in the file shown in the editor (or the
untitled script), the editor selects the error line and marks it red in the gutter. The mark is cleared when the script is
started again.

### Auto-reload

With **Auto-reload** on, the window checks the running script's file a few times per second. When another program (an
external editor) saves it, the script is restarted, and the editor reloads the file. If the editor has unsaved changes of
its own, the file is not reloaded and the script is not restarted; the console says so. Saving from the built-in editor
does not trigger a second restart: Save & Run restarts the script exactly once.

### Console

`print(...)`, `emu.print`, `emu.message`, `console.log` and the Mesen `emu.log` / `emu.displayMessage` write to the
console. It keeps the last 2000 lines. The script's start (`--- name.lua ---`), its stop and its errors are shown there too.

## Android

**Menu > Game > Lua script...** shows the console and the buttons **Load...**, **Restart**, **Stop**, **Edit script** and
**New script**.

**Edit script** opens the loaded script (or a new one when none was loaded) in a full-screen editor: a monospace text field
with **Save**, **Save & run**, **Stop** and **Close**, and a status line (running, stopped, or the error). A new script's
Save asks where to save it (the system's create-document picker). If the file cannot be written, Save & run runs the edited
text without saving and says so. When the script fails, the cursor moves to the error line. Close asks about unsaved
changes (Save, Discard, Cancel).

**New script** opens the editor with a starting script that runs without being saved.

The Android editor has no syntax highlighting or line numbers.

## Headless

There is no editor in the test tool: `NesTest luashot` runs a file (see [Getting started](getting-started.md#opening-the-lua-window)).
