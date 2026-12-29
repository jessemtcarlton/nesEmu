# TAS editor

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

The TAS editor is a piano-roll input editor in the style of BizHawk's TAStudio and the FCEUX TAS Editor: one row per frame, one
column per button. The game follows the input you draw; clicking any frame jumps there at once through the **greenzone**, a
store of save states for every frame emulated with the current input.

Code: `src/NesEmu/Viewers/TasEditorForm.cs` (window), `src/NesEmu/Viewers/PianoRoll.cs` (grid), `src/NesCore/Tas/TasEditor.cs`
(model), `src/NesCore/Tas/TasLayout.cs` (the columns of each system), `src/NesCore/Tas/Greenzone.cs`, `src/NesCore/Movie*.cs`
(movie files), `src/NesCore/Bk2Platforms.cs` (BizHawk's input names per system).

## Where and which systems

- **Desktop, every system with a game.** Tools > TAS Editor…, File > Movie > TAS Editor…, or the hotkey **Ctrl+Shift+T**
  ("TAS Editor" in Input > Controllers, buttons & hotkeys…). The music player (NSF and other music files) has none: the
  hotkey says "The TAS editor is for games, not the music player". Window title: "TAS Editor - <file>" ("(new project)" before
  the first save, `*` when there are unsaved changes). The columns, the console commands and the copy / paste rows follow the
  running system (see [Systems](#systems)).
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
frame) - **Frame** box and **Seek** (or Enter) - **Record** - **P1**..**P5** (which controllers recording overwrites: one box
per controller shown in the piano roll, so P3/P4 on the NES only with a Four Score, P2-P5 on the PC Engine only with the
multitap) - **Follow cursor** (keep the playback cursor in view).

The main window's hotkeys keep working while the editor has the focus (except while typing in a text box): Pause **P**, Frame
advance **F6** (repeats while held), Frame rewind **Shift+F6**, and the OSD keys.

### The piano roll

- Columns: **Frame**, **C** (console command: `r` reset, `P` power), then per controller **P1**.. one column per button of
  that system's controller (the NES: `U D L R S s B A`, Up, Down, Left, Right, Start, Select, B, A; the other systems in
  [Systems](#systems)). Pointing at a column header or cell names the button in a tip (Windows app).
- **Other** (only when the game has inputs that are not buttons): light guns, paddles, mats, tilt, keyboard keys and disc
  changes, as read-only text (the device's name and values, "Keys" and the keys held, "media change"). They are recorded from the live input like the buttons (the
  status line says which), but drawn, not edited.
- Row colours: **green** = greenzone (emulated with the current input), **red** = lag frame (the game did not read the
  controller), **blue** = the playback cursor (the next frame to run), white = not emulated yet. Markers show a yellow frame cell
  and their note (`◆ note`) on the right.
- **Click a button cell** to toggle it; **drag up or down** to paint the same state over many frames (one undo step).
- **Click the C column** to toggle a reset on that frame (the console's reset: the Game Boy, Lynx and others without a reset
  button take a power cycle there; see [Systems](#systems)).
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
60th frame, then every 600th, ...) while the frames just before the cursor stay every-frame. Frame 0 is always kept. Raise the
budget for long movies if seeks feel slow.

The every-frame window is sized from the system's state size: up to 600 frames, but no more than half the budget (at least
30 frames). The status line shows the size of one state and how many fit, for example "Greenzone: 240 states, 61.5 MB (262 KB a
state, about 2001 fit)". State sizes measured by `NesTest tasall` with the default 512 MB budget:

| System | One state | Frames kept every frame | States that fit |
|---|---|---|---|
| NES (Super Mario Bros.) | 15.4 KB | 600 | about 34,000 |
| Super NES (Gradius III) | 259 KB | 600 | about 2,000 |
| Mega Drive (Sonic 2) | 138 KB | 600 | about 3,800 |
| 32X (Space Harrier) | 663 KB | 395 | about 790 |
| Master System, Game Gear, SG-1000 | 57 KB | 600 | about 9,200 |
| PC Engine (R-Type) | 141 KB | 600 | about 3,700 |
| Game Boy (Tetris) / Color (Pokémon Gold) | 49 KB / 81 KB | 600 | about 10,700 / 6,500 |
| Game Boy Advance (Metroid Fusion) | 420 KB | 600 | about 1,250 |
| Virtual Boy (Wario Land) | 329 KB | 600 | about 1,600 |
| Pokémon Mini (Pokémon Party Mini) | 18 KB | 600 | about 29,000 |
| Atari 2600 / 7800 / Lynx | 0.7 KB / 5 KB / 65 KB | 600 | 790,000 / 104,000 / 8,100 |

Other systems (computers, Jaguar, CD systems) work the same way; their state sizes were not measured here (unverified).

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
| `.nesmov` (BeamRacer) | yes, every system | Save / Save as | Record from power on… / Record from now… / Play |
| `.fm2` (FCEUX) | yes, NES | Export FCEUX .fm2… (NES; "- NES games only" elsewhere) | Play; Export last movie as FCEUX .fm2… |
| `.bk2` (BizHawk) | yes, the NES and the systems in [the .bk2 table](#bizhawk-bk2-per-system) | Export BizHawk .bk2… | Play; Export last movie as BizHawk .bk2… |

`.nesmov` version 2 stores markers, lag flags and branches (version 1 files still load). Opening an fm2 or bk2 lists any
warnings in the status bar. A project opened from fm2 / bk2 is saved as `.nesmov` (Save asks for a name).

Copy and paste use text rows: on the NES fm2 rows `|0|RLDUTSBA|...` or bk2 rows `|..|UDLRSsBA|...`; on the systems in the
.bk2 table that system's bk2 rows (a Super NES row is `|..|UDLRsSYBXAlr|............|`, BizHawk's order and letters), so you
can paste input from BizHawk; on the other systems rows of the piano roll's own letters (`|r.|A......P.|` on the Pokémon Mini: reset
and power, then one character per column, the label's first letter when pressed, `.` released). If the clipboard has none: "Clipboard has no input rows (...)" with an
example row of the running system.

Movie menu extras: **Play from start** (Ctrl+Shift+P), **Read-only playback** (Ctrl+Shift+R toggles), **Stop**. The native `.nesmov`
works on every system: it keeps the system, the content's CRC, the BIOS, the enhancements, every byte of each frame's input
(devices and keys too), markers, lag flags and branches. fm2 is the NES's only.

## Systems

The piano roll's columns come from the running core's own controllers (its input layout): one group per controller that is
connected, in the order BizHawk logs them where BizHawk's names are known (see below), with short labels. Lag frames are the
core's own (a frame in which the game did not read its controls) on every system. Reset (`r` in the C column) is the console's
reset button; power (`P`) a power cycle. Measured with `NesTest tasall` (the labels as the piano roll shows them):

| System | Columns per controller |
|---|---|
| NES | P1, P2 (P3, P4 with a Four Score): `U D L R S s B A` |
| Super NES | P1, P2: `U D L R s S Y B X A l r` (Up, Down, Left, Right, Select, Start, Y, B, X, A, L, R) |
| Mega Drive, 32X | P1, P2: `U D L R A B C S X Y Z M` (S Start, M Mode) |
| Master System, SG-1000 | P1 `p U D L R 1 2` (p is the console's Pause button), P2 `U D L R 1 2` |
| Game Gear | `U D L R 1 2 S` |
| PC Engine | P1 (P2-P5 with the multitap): `U D L R s Ru 4 5 6 3 2 1 T1 T2` (Select, Run, buttons IV-I, Turbo I / II) |
| Game Boy, Game Boy Color | `U D L R S s B A` |
| Game Boy Advance | `U D L R S s B A l r` |
| Virtual Boy | `U D L R s S B A u d l r LT RT` (the left pad in capitals, the right pad in small letters, LT / RT the shoulders) |
| Pokémon Mini | `A B C U D L R P Sh` (P the power button, Sh the shake sensor) |
| Atari 2600 | P1 `r s U D L R B T` (r s the console's Reset and Select), P2 `U D L R B T s Rs` |
| Atari 7800 | P1 `r s p U D L R 1 2` (Reset, Select, Pause, the two buttons), P2 `U D L R 1 2 s Rs p` |
| Atari Lynx | `U D L R A B 1 2 P` (Option 1, Option 2, Pause) |
| Others (computers, Jaguar, Game & Watch, CD systems) | the core's buttons the same way, labels from their names (unverified: not run by `tasall`) |

Keyboards, light guns, mice, paddles, tilt and disc changes are not columns: they show in the **Other** column and are
recorded from the live input. Analog values cannot be drawn in the piano roll.

## BizHawk .bk2 per system

The .bk2 export and import use BizHawk's own names for each system's inputs (the LogKey line of the input log) and its header
lines. They come from BizHawk movies published on TASVideos (their `Header.txt` and `Input Log.txt`) and the format's public
description (tasvideos.org/Bizhawk/BK2Format), not from BizHawk's code. `NesTest tasall` checks each export's LogKey against
the published one, imports it again and replays it frame for frame. Whether BizHawk itself plays an exported file back in sync
is unverified (BizHawk is not run here; no SyncSettings are written, so BizHawk uses its defaults).

| System | Platform / Core written | Header marks | Not carried (the export names what is lost) |
|---|---|---|---|
| Super NES | SNES / BSNESv115+ | | |
| Mega Drive | GEN / Genplus-gx | | |
| 32X | GEN / PicoDrive | Is32X 1 | |
| Sega CD | GEN / Genplus-gx | IsSegaCDMode 1 | disc changes (unverified: not run by `tasall`) |
| Game Boy, Color | GB / Gambatte | IsCGBMode 1 (Color) | no reset column (BizHawk logs power only) |
| Game Boy Advance | GBA / mGBA | | tilt and light sensor (written as 0) |
| Master System | SMS / SMSHawk | | the Light Phaser; no power column |
| Game Gear | GG / SMSHawk | IsGGMode 1 | no power column |
| SG-1000 | SG / SMSHawk | IsSGMode 1 | no power column |
| PC Engine | PCE / TurboNyma | | Turbo I / II; pads 2-5 only with the multitap |
| SuperGrafx | SGX / TurboNyma | | the platform and core names are unverified (no published SuperGrafx movie of this core was found) |
| PC Engine CD | PCECD / TurboNyma | | disc changes (unverified: not run by `tasall`) |
| Virtual Boy | VB / Virtual Boyee | | the battery switches (written released) |
| Atari 2600 | A26 / Atari2600Hawk | | the difficulty switches; the second button (Trigger) and P2's Reset / Select |
| Atari 7800 | A78 / A7800Hawk | | BW and difficulty switches; P2's Reset / Select / Pause |
| Atari Lynx | Lynx / Handy | | no reset column |
| Atari Jaguar | Jaguar / Virtual Jaguar | | no reset column (unverified: not run by `tasall`) |

Import needs the game loaded (the .bk2 names its system, and the input is mapped onto the running core); a .bk2 of another
system is refused ("This BizHawk movie is for the ..."), and so is one that starts from a savestate. Columns that BeamRacer
does not have are listed in the status line ("Ignored: ..."). On the systems without a row (the computers, Pokémon Mini, Game &
Watch, ...) the export says "BizHawk .bk2 is not available for the ... (its input names are not known here)".

## On-screen display

View > On-screen display, with hotkeys: frame counter **.** (period), lag counter **Shift+.**, input display **,** (comma),
rerecord count **Shift+,**, movie mode **/**. Input > Autofire / autohold (TAS) sets per-button autofire and autohold that are
baked into recordings.

## Interaction with other features

- Achievements are never evaluated while the TAS editor or movie playback drives the game.
- Overclock CPU (reduce slowdown) on the NES is turned off while the editor is open.
- Turning on RetroAchievements hardcore closes the editor and restarts the game.
- Lua: `emu.lagged()`, `emu.lagcount()` and the `movie.*` functions; see the [Lua manual](../lua/index.md).
