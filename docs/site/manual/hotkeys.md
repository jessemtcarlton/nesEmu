# Hotkeys

[Manual contents](index.md)

Every key the apps respond to outside the game's own buttons, from the code: `src/BeamRacer.Host/InputMap.cs`
(`DefaultHotkeys`, `HotkeyName`), `MainForm.Input.cs`, the menus' `ShortcutKeys`, the tool windows, and
`src/NesAndroid/InputMap.cs`. Game buttons are in [Controls](controls.md).

## Desktop hotkeys

Rebind them in **Input > Controllers, buttons & hotkeys… > Hotkeys**. Each hotkey has two key slots and can also be a
mouse button or a controller button or combination (hold the first button, press the second, for example Back + RB).
Keys may use Ctrl, Alt and Shift. "Held hotkeys act while held; the others fire on press." Menus show the current
binding next to their items.

| Hotkey (as named in the dialog) | Default | Notes |
|---|---|---|
| Fast-forward (hold) | Tab | speed from Settings > Speed and rewind > Fast-forward speed |
| Rewind (hold) | Backspace | when Emulation > Rewind is on; refused in hardcore |
| Fast-forward on / off | ` (backtick), Shift+Tab | |
| Slow motion on / off | \\ (backslash) | refused in hardcore |
| Pause / resume | P | |
| Frame advance | F6 | pauses first; hold to repeat; refused in hardcore |
| Reset | Ctrl+R | |
| Power cycle | (none) | |
| Save state | F5 | to the current slot |
| Load state | F7 | from the current slot; refused in hardcore |
| Load auto state (on close) | Shift+F7 | the state written when the game was last closed ([Auto states](saves-and-states.md#auto-states)); refused in hardcore |
| Close game (back to the library) | Ctrl+W | [Close game](saves-and-states.md#close-game) |
| Next state slot | F8 | |
| Previous state slot | (none) | |
| Select state slot 0 ... Select state slot 9 | 0 ... 9 | the number keys above the letters |
| Screenshot | F12 | |
| Screenshot (as displayed) | Shift+F12 | as displayed |
| Fullscreen | F11, Alt+Enter | |
| Switch disk side (FDS) / next disk | F9 | Famicom Disk System; on a system with drives, the first drive's next disk (Media menu) |
| Arcade: coin 1 (hold) | F2 | Vs. System games, arcade cores |
| Arcade: coin 2 (hold) | F3 | |
| Arcade: service (hold) | F4 | |
| Arcade: coin 3 (hold) | Shift+F2 | |
| Arcade: coin 4 (hold) | Shift+F3 | |
| Arcade: test (hold) | Shift+F4 | |
| Arcade: tilt (hold) | (none) | |
| Famicom microphone (hold) | M | player 2's microphone |
| Cycle turbo rate | (none) | 30 / 20 / 15 / 10 presses per second |
| Frame rewind (step back one frame) | Shift+F6 | hold to repeat; refused in hardcore |
| Movie: read-only playback on / off | Ctrl+Shift+R | |
| Movie: play from start | Ctrl+Shift+P | |
| TAS Editor | Ctrl+Shift+T | every system with a game (not the music player) |
| OSD: frame counter | . (period) | |
| OSD: lag counter | Shift+. | |
| OSD: input display | , (comma) | |
| OSD: rerecord count | Shift+, | |
| OSD: movie mode | / | |
| Record video (start / stop) | Ctrl+F12 | records to the videos folder with a dated name |
| OSD: input display text / diagram | Ctrl+Shift+, | |
| Keyboard mode on / off (Family BASIC; a computer's keyboard capture) | Scroll Lock | on a computer it turns [keyboard capture](controls.md#computer-keyboards) on and off; on the NES the Family BASIC keyboard mode |
| Computers: keyboard capture on / off (the keyboard-mode key does it too) | (none) | the same as Scroll Lock on a computer, for a second key |
| Computers: paste text into the machine | Ctrl+Shift+V | types the clipboard's text on the emulated keyboard |
| Pokémon Mini: shake (hold) | V | the Pokémon Mini's shock sensor |
| Layers: show / hide layer 1 ... Layers: show / hide layer 8 | (none) | the running system's first eight layers in [View > Layers](menus-desktop.md#view--layers)' order (layer 1 is the top item); the status line names the layer; refused in netplay, movies and hardcore mode, and for a layer the system does not have |
| Layers: reset all | (none) | View > Layers > Reset all: every layer shown, in the console's order |
| Volume up, Volume down | (none) | the master volume in steps of 10% (Settings > Sound > Volume; Windows: also Emulation > Sound > Volume); the picture says the level for two seconds |
| Mute / unmute | (none) | Settings > Sound > Mute (Windows: also Emulation > Sound > Mute); the volume is kept |
| Next filter, Previous filter | (none) | View > Filter's next or previous choice, round in a loop; the picture names it for two seconds |
| Next video signal, Previous video signal | (none) | View > Video signal, the same way |
| Next NES palette, Previous NES palette | (none) | View > Palette (NES only), the same way; a loaded .pal file is one of the stops |
| Next TV frame, Previous TV frame | (none) | View > TV frame, the same way |

Platform commands (Emulation > Platforms, desktop) have fixed shortcuts while their platform's game runs; they change the
game, so they are refused during netplay, movies and hardcore mode:

| Platform | Command | Shortcut |
|---|---|---|
| Atari 2600 | Flip the TV type switch (colour / black and white) | Ctrl+Shift+B |
| Atari 2600, Atari 7800 | Flip the left difficulty switch | Ctrl+Shift+1 |
| Atari 2600, Atari 7800 | Flip the right difficulty switch | Ctrl+Shift+2 |

While a Power Pad is plugged in, the keys 1-4, Q-R and A-F (without Ctrl / Alt / Shift) go to the mat and not to hotkeys.

![The Hotkeys tab of the Controllers dialog](../img/manual/controllers-hotkeys.png)

### Fixed keys and menu shortcuts (desktop)

These are not in the hotkey list and cannot be rebound.

| Key | Action |
|---|---|
| Esc | leave fullscreen |
| F1 | Help > BeamRacer Help…; in another window, that window's help page (a hotkey bound to F1 wins in the main window) |
| Ctrl+O | File > Open game… |
| Ctrl+Shift+O | File > Library… |
| Ctrl+F | Tools > RAM Search… |
| Ctrl+L | Tools > Lua Script Window… |
| Ctrl+D | Debug > Debugger… (the NES debugger, or the processor debugger on other systems) |
| Ctrl+, | File > Settings… (both desktop apps; a hotkey bound to Ctrl+, wins in the main window, so a hotkey list saved before this release, with the input display text / diagram hotkey on Ctrl+,, keeps it there until it is rebound) |
| Alt + underlined letter | open a menu (File, Emulation, ...) |
| 1 ... 9 in File > Recent games | open that recent game |

Mouse: with a Zapper, Light Phaser or Arkanoid paddle plugged in, the mouse aims (left click fires; right click fires
off-screen for the light guns). See [Controls](controls.md#light-guns-paddles-and-mats).

### Library window

| Key | Action |
|---|---|
| Enter | play the selected game |
| Ctrl+D | add to / remove from favourites |
| F2 | rename a patched game |
| F5 | reload the folder |
| Ctrl+F, F3 | search box |
| Esc | clear the search; with an empty search, close the window; in the Systems view, back to the list |
| Ctrl+1 | the Systems view (the System button's tiles, a tile per system): the library's system filter |
| Ctrl+2 ... Ctrl+9 | select a view (Favourites, Recent, All, categories) |
| Arrows, Tab, Enter, Space | in the Systems view: move between tiles, choose one |

### Debugger (the NES debugger and the processor debugger)

| Key | Action |
|---|---|
| F6 | continue |
| F10 | step over |
| F11 | step into |
| Shift+F11 | step out |
| F4 | run to cursor |
| F9 | toggle breakpoint |

### TAS editor

| Key | Action |
|---|---|
| Ctrl+O | open a movie |
| Ctrl+S | save |
| Ctrl+Z / Ctrl+Y | undo / redo |
| Ctrl+M | set a marker |
| Ctrl+PgDn / Ctrl+PgUp | next / previous marker |
| Ctrl+B | save a branch |
| Ctrl+C / Ctrl+X | copy / cut |
| Ctrl+V | paste (overwrite) |
| Ctrl+Shift+V | paste (insert) |
| Insert | insert frames |
| Ctrl+Insert | clone frames |
| Ctrl+Delete | delete frames |
| Delete | clear the input of the selected frames |
| Ctrl+A | select all |

The main window's hotkeys (frame advance, rewind, pause, ...) work in the TAS editor too.

### Lua Script Window

| Key | Action |
|---|---|
| F5 | save and run |
| Shift+F5 | stop |
| Ctrl+S | save |
| Ctrl+Shift+S | save as |
| Ctrl+O | open |
| Ctrl+N | new |

### NSF player

| Key | Action |
|---|---|
| Left / Right | seek back / forward 5 seconds |
| Home / End | start / end of the track |

### RAM Search

| Key | Action |
|---|---|
| Delete | remove the selected rows of the address list |

## Android

Hotkeys work from every controller and keyboard. Rebind them in ☰ > Input > **Controllers, buttons & hotkeys…** > **Hotkeys**. A
hotkey can be a combination (for example Select + R1): "the first button still reaches the game until the combo is
complete".

| Hotkey | Default |
|---|---|
| Open menu | Mode (the controller's Home / PS / Xbox button), or L3 + R3 (both sticks pressed in) |
| Fast-forward (hold) | R1 |
| Fast-forward on / off | (none) |
| Rewind (hold) | L1 |
| Pause / resume | (none) |
| Save state | (none) |
| Load state | (none) |
| Next state slot | (none) |
| Previous state slot | (none) |
| Screenshot | (none) |
| Reset | (none) |
| Insert coin (Vs.) | (none) |
| Microphone (hold) | (none) |
| Record video (start / stop) | (none) |
| Volume up, Volume down, Mute / unmute | (none) |
| Next filter, Previous filter, Next video signal, Previous video signal | (none) |
| Next NES palette, Previous NES palette, Next TV frame, Previous TV frame | (none) |

The volume and cycle hotkeys do what they do on the desktop and say the new choice in a short message.

Also on Android:

- A keyboard's Menu key opens the menu. On a TV, Back opens it too and holding Back asks to quit (see
  [Google TV and Android TV](tv.md)).
- In the menu panel: the d-pad moves, A presses, B, Start, Back or Mode close it.
- Touch: the ◀◀ rewind and fast-forward buttons (hold, or slide up to lock).

Because L1 and R1 are the rewind and fast-forward hotkeys, the Super NES and GBA L / R buttons default to the L2 / R2
triggers. On consoles without L / R, L2 / R2 rewind and fast-forward too, or save and load a state: see
[Shoulder buttons](controls.md#shoulder-buttons-on-consoles-without-them).

Next: [Saves and states](saves-and-states.md)
