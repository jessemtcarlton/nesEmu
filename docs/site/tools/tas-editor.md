# TAS editor

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

The TAS editor is a piano-roll input editor in the style of BizHawk's TAStudio and the FCEUX TAS Editor: one row per frame, one
column per button. The game follows the input you draw; clicking any frame jumps there at once through the **greenzone**, a
store of save states for every frame emulated with the current input.

Code: `src/NesEmu/Viewers/TasEditorForm.cs` (window), `src/NesEmu/Viewers/PianoRoll.cs` (grid), `src/NesCore/Tas/TasEditor.cs`
(model), `src/NesCore/Tas/Greenzone.cs`, `src/NesCore/Movie*.cs` (movie files).

## Where and which systems

- **Desktop only, NES only.** Tools > TAS Editor…, File > Movie > TAS Editor…, or the hotkey **Ctrl+Shift+T** ("TAS
  Editor" in Input > Controllers, buttons & hotkeys…). With another system loaded the hotkey says "The TAS editor is for NES
  games" and the menu entries are hidden. Window title: "TAS Editor - <file>" ("(new project)" before the first save, `*` when
  there are unsaved changes).
- Not available in RetroAchievements hardcore mode ("The TAS editor is disabled in RetroAchievements hardcore mode"), and not
  during netplay ("Not available during netplay").
- The cross-platform desktop app (preview) has the same editor under Tools > TAS editor… and the same hotkey: the same
  menus, toolbar, piano roll, markers, branches, greenzone and autosave choices (the project, its files and its texts are
  shared, `src/BeamRacer.Host/TasProject.cs`). Two differences: closing or replacing a project with unsaved changes asks
  "Discard the changes...?" (File > Save keeps them) instead of offering to save, and there is no File > Movie > TAS Editor
  item there. Copy and paste use the system clipboard (unverified on Linux and macOS).
- Android has movies and TAS helpers (frame counter, lag counter, input display, Pause, Frame advance, an on-screen
  pause / frame-advance bar under Menu > TAS tools) but no piano roll.

When the window opens with no project it continues the movie session's movie for this game (File > Movie) if there is one,
otherwise it starts a new power-on project.

## The window

### Menus

| Menu | Items (shortcut) |
|---|---|
| **File** | New project (from power on) - New project from the current state - New project from the last movie (Movie menu) - Open movie (.nesmov / .fm2 / .bk2)… (Ctrl+O) - Save (Ctrl+S) - Save as… - Export FCEUX .fm2… - Export BizHawk .bk2… - Close |
| **Edit** | Undo (Ctrl+Z) - Redo (Ctrl+Y) - Copy (Ctrl+C) - Paste (overwrite) (Ctrl+V) - Paste insert (Ctrl+Shift+V) - Cut (Ctrl+X) - Insert frame(s) (Insert) - Insert # frames… - Delete frame(s) (Ctrl+Delete) - Clone frame(s) (Ctrl+Insert) - Clear input (Delete) - Truncate movie after selection - Set marker… - Seek here - Select all (Ctrl+A) |
| **Markers** | Set marker / edit note… (Ctrl+M) - Remove marker - Next marker (Ctrl+PageDown) - Previous marker (Ctrl+PageUp) |
| **Branches** | Save branch… (Ctrl+B) - Load selected branch - Delete selected branch |
| **Options** | Pause at the end of the input log (on) - Re-sync the emulation after editing the past (auto-restore) (on) - Greenzone memory (128 / 256 / 512 / 1024 / 2048 MB; default 512 MB) - Autosave (Off / Every 1 / 2 / 5 / 10 min; default every 2 min) |

Undo and Redo name the step they undo (for example "Undo Draw input"). The same editing items are on the grid's right-click
menu.

### Toolbar

`|◀ Start` (pause and seek to frame 0) - `◀ Frame` (frame rewind) - **Play** / **Pause** - `Frame ▶` (pause and advance one
frame) - **Frame** box and **Seek** (or Enter) - **Record** - **P1**..**P4** (which pads recording overwrites; P3/P4 only with
a Four Score) - **Follow cursor** (keep the playback cursor in view).

The main window's hotkeys keep working while the editor has the focus (except while typing in a text box): Pause **P**, Frame
advance **F6** (repeats while held), Frame rewind **Shift+F6**, and the OSD keys.

### The piano roll

- Columns: **Frame**, **C** (console command), then per pad **P1**.. with the buttons `U D L R S s B A` (Up, Down, Left, Right,
  Start, Select, B, A).
- Row colours: **green** = greenzone (emulated with the current input), **red** = lag frame (the game did not read the
  controller), **blue** = the playback cursor (the next frame to run), white = not emulated yet. Markers show a yellow frame cell
  and their note (`◆ note`) on the right.
- **Click a button cell** to toggle it; **drag up or down** to paint the same state over many frames (one undo step).
- **Click the C column** to toggle a reset on that frame.
- **Click the frame column** to select and seek there; **Shift+click** extends the selection without seeking. Up / Down /
  PageUp / PageDown / Home / End move the selection (Shift extends).
- **Right-click** for the editing menu.

The status bar shows "Frame N / length   lag L   rerecords R" (and "RECORDING"), and "Greenzone: N states, X MB".

## Greenzone

Every frame emulated with the current input leaves a state in the greenzone (state *f* is the console before frame *f* runs).
Seeking loads the nearest state at or before the target and emulates forward without sound or pictures. Editing frame *e*
drops every state after *e*; if the emulation is already past *e* and **auto-restore** is on, it is re-synchronised by seeking
back to the cursor.

When the memory budget (**Options > Greenzone memory**) is exceeded, states far from the cursor are thinned out in tiers (every
60th frame, then every 600th, ...) while the 600 frames before the cursor stay every-frame. Frame 0 is always kept. Raise the
budget for long movies if seeks feel slow.

## Worked example: a frame-perfect input on a homebrew ROM

Use any NES ROM you may use freely, for example a homebrew game or one of the public test ROMs listed in `testroms/SOURCES.md`
(nes15, `spritecans-2011`, ...).

1. Load the ROM. Press **Ctrl+Shift+T**. A power-on project opens.
2. Press **Play**. With **Record** off and **Pause at the end of the input log** on, the game pauses at the end of the (empty)
   log. Turn **Record** on and press **Play**: your controller input is written into the log frame by frame. Press **Pause**.
3. Click frame `120` in the frame column: the game seeks there instantly (green rows).
4. Press **Ctrl+M**, type a note ("before the jump") to set a marker.
5. Click the **A** cell of frame `130` and drag down to `135` to hold A for six frames.
6. Press **Ctrl+B** to save a branch ("Branch 1"): it keeps the input log and the state at the cursor.
7. Try a variant: change the A presses, play it, compare. Load the first attempt again from the **Branches** tab (double-click
   it, or **Load**).
8. **Ctrl+S** saves the project as `<rom>.nesmov`. **File > Export FCEUX .fm2…** or **Export BizHawk .bk2…** for other
   emulators.

Autosave writes `<rom>.autosave.nesmov` in the saves folder every 2 minutes by default ("Autosaved ... at ...").

## Movies and file formats

| Format | Open in the editor | Save / export | Movie menu (File > Movie) |
|---|---|---|---|
| `.nesmov` (BeamRacer) | yes | Save / Save as | Record from power on… / Record from now… / Play |
| `.fm2` (FCEUX) | yes | Export FCEUX .fm2… | Play; Export last movie as FCEUX .fm2… |
| `.bk2` (BizHawk) | yes | Export BizHawk .bk2… | Play; Export last movie as BizHawk .bk2… |

`.nesmov` version 2 stores markers, lag flags and branches (version 1 files still load). Opening an fm2 or bk2 lists any
warnings in the status bar. A project opened from fm2 / bk2 is saved as `.nesmov` (Save asks for a name).

Copy and paste use text rows: fm2 rows `|0|RLDUTSBA|...` or bk2 rows `|..|UDLRSsBA|...`, so you can paste input from other
tools. If the clipboard has none: "Clipboard has no input rows (fm2 "|0|RLDUTSBA|..." or bk2 "|..|UDLRSsBA|...")".

Movie menu extras: **Play from start** (Ctrl+Shift+P), **Read-only** (Ctrl+Shift+R toggles), **Stop**. Movies on systems other
than the NES use `.nesmov` (the README lists ".nesmov only" for the Game Boy); fm2 and bk2 are NES formats *(behaviour of fm2 /
bk2 on other systems unverified)*.

## On-screen display

View > On-screen display, with hotkeys: frame counter **.** (period), lag counter **Shift+.**, input display **,** (comma),
rerecord count **Shift+,**, movie mode **/**. Input > Autofire / autohold (TAS) sets per-button autofire and autohold that are
baked into recordings.

## Interaction with other features

- Achievements are never evaluated while the TAS editor or movie playback drives the game.
- Reduce slowdown is turned off while the editor is open.
- Turning on RetroAchievements hardcore closes the editor and restarts the game.
- Lua: `emu.lagged()`, `emu.lagcount()` and the `movie.*` functions; see the [Lua manual](../lua/index.md).
