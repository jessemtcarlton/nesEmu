# Examples

[Lua manual](index.md) | [API reference](reference.md) | [Documentation home](../index.md)

Nine scripts in [examples/](examples/). Seven show one kind of tool each; they are written for any NES game and set up for
**nestest** (a widely used 6502 CPU test ROM with a menu), because that is the ROM the test suite runs them on:
`NesTest luatest` loads every `examples/*.lua` against `testroms/other/nestest.nes`, runs 300 to 360 frames with a little
controller input, stops the script and fails if a Lua error occurred or a script did not produce its expected result
(listed under each example). Change the addresses at the top of a script to use it with another game. The other two are
complete helpers for particular games: [smrpg-battle.lua](#smrpg-battlelua-a-battle-helper-for-super-mario-rpg) for one
Super NES game, and [fighting-moves.lua](#fighting-moveslua-move-lists-beside-the-picture) for twelve fighting games on
the Super NES and the Mega Drive.

To try one: open the Lua window (Tools > Lua Script Window, or Game > Lua script… on Android), open the file, and it starts.

## hud.lua: a heads-up display

[hud.lua](examples/hud.lua) draws, every frame:

* the frame counter and the lag counter in the top left, with `gui.hudbox` (text on a translucent box). The lag line turns red
  on a lag frame (`emu.lagged()`).
* the CPU registers and the PPU scroll in the top right with `gui.hud`. Calls to the same anchor stack, so there are no
  y coordinates to manage.
* a rolling graph of one RAM byte (`gui.graph`): one sample per frame, the last 96 frames, with the current value as its
  label. Set `GRAPH_ADDR` to a byte of your game.
* player 1's controller in the bottom right with `inputdisplay.draw`; `inputdisplay.size` gives its size so it can be
  right-aligned. The script turns the app's own input display off with `inputdisplay.set{ enabled = false }`; the user's
  setting returns when the script stops.

Test: runs 300 frames without an error.

## hitboxes.lua: sprite and object boxes

[hitboxes.lua](examples/hitboxes.lua) reads all 64 sprites with `oam.sprites()` and boxes every visible one in the colour of
its palette. A game builds most characters from several sprites, so the script then groups sprites that touch or overlap
(closer than `GAP` pixels) with a small union-find and draws a red box around each group of two or more: usually close to the
game's own hitbox. `ppu.spritesize()` tells 8x8 from 8x16 sprites.

Point the mouse at a sprite: `emu.getMouseState()` gives the pointer in NES pixels, and the sprite under it is highlighted
with a translucent fill (`gui.box` with a `#RRGGBBAA` colour) and its OAM entry (index, tile, attributes, position, palette,
flip and priority flags) is shown with `gui.textbox`.

Test: runs 300 frames with the mouse over the picture, without an error.

## input_recorder.lua: record and replay input

[input_recorder.lua](examples/input_recorder.lua):

1. saves a state in memory when it starts (`savestate.create`, `savestate.save`),
2. records 120 frames of player 1's input into a Lua table, one byte per frame (`joypad.readbyte(1)` after each
   `emu.frameadvance()`: what the game received in that frame),
3. loads the state and plays the recording back with `joypad.set`, naming all eight buttons every frame so that nothing the
   player holds can add to it, and compares what the game received with the recording,
4. prints `replayed 120 frames, 0 mismatches` and the recording as Lua source (`local recording = { 0x00, ... }`) to paste
   into another script.

The important detail: `joypad.set` applies to the **next** frame, so the script sets the buttons and then advances.

Test: the test feeds Right on frames 10-19 and A + Down on frames 40-43; the script must report 0 mismatches and its printed
recording must contain `0x80` (Right) and `0x21` (A + Down).

## memory_watch.lua: a RAM watch with write counters

[memory_watch.lua](examples/memory_watch.lua) shows a list of addresses in the top right (`gui.hud`), formatted as hex bytes,
words or signed numbers; a value that changed flashes yellow for 20 frames.

It also registers a write hook on every watched address with `memory.registerwrite(addr, len, fn)`. The hook counts every
write, including writes of the same value that a plain watch cannot see, and records the CPU's PC at the time of the write
(`emu.getregisters().pc` inside the hook), which points just past the writing instruction: where to look in the debugger.
When the script stops, an `emu.registerexit` callback prints the counts:

```
zp $00    $0000  12 writes
```

Test: the test presses Start on frames 60-61 (nestest then runs its tests, which write to zero page), runs 300 frames and
stops the script; the exit callback must print a count line for each of the five addresses, and at least one count must not
be zero (the hooks saw the writes).

## bot.lua: a deterministic menu bot

[bot.lua](examples/bot.lua) plays nestest's menu by itself: it waits for the title screen, presses Start (run all official
opcode tests), waits, presses Select (switch to the unofficial page), presses Start again, and reports both results.

The plan is a table of steps (`wait`, `hold` buttons for n frames, `check`), executed one frame at a time with two helpers,
`hold` (calls `joypad.set` before every frame, since it only lasts one frame) and `wait`. After every press it waits two
frames with nothing held, so the next press is seen as a new press.

nestest writes its menu as ASCII text into the first nametable, and each line starts with a two-character status: `--` before
the test ran, `OK` when it passed, an error code otherwise. The bot reads that status with `ppu.readbyte($2000 + row * 32 +
column)`, the way a player reads it from the screen. Reading the screen this way works for any game that prints numbers or
text with tiles.

Nothing in the bot depends on time or randomness, so every run presses the same buttons on the same frames and gets the same
result. It prints:

```
bot: official opcodes (before): not run
bot: official opcodes: passed
bot: unofficial opcodes: passed
bot: done at frame 172
```

Test: runs 360 frames; both `passed` lines and the `done` line must be printed.

## canvas.lua: drawing in a canvas window

[canvas.lua](examples/canvas.lua) opens a 256x200 canvas with `gui.canvas` and draws a live map of the 2 KB of internal RAM:
one 4x4 cell per byte, 48 bytes per row, its grey level the byte's value (a colour table `{v, v, v}`), and cells that changed
since the last frame in red. A graph below counts the changed bytes per frame (`c:graph`), and pointing the mouse at a cell
shows its address and value (`c:getmouse()`, in canvas pixels). `c:settitle` puts the frame number in the window title.

A canvas keeps its picture until it is cleared, so the script calls `c:clear()` at the start of every frame. On the desktop
the canvas is a separate window; on Android a panel next to the game. Canvases do not appear in screenshots or recordings;
`NesTest luashot` saves them as separate PNG files.

Test: runs 300 frames with the canvas mouse over the map; one canvas must be open at the end.

## tas_helpers.lua: counters and a save-state search

[tas_helpers.lua](examples/tas_helpers.lua) has two parts.

**Counters.** An `emu.registerafter` callback draws the frame counter, the lag counter (a lag frame is a frame in which the
game did not read the controller: input given in it is lost), a lag marker and the number of state loads ("rerecords") in the
bottom left, and the search status in the top right. Because it is a callback it keeps drawing while the main body is busy.

**Search.** "What is the earliest frame at which pressing Start does anything?" After letting the game boot for 20 frames the
script saves a state, then:

1. plays a baseline from the state with nothing pressed for `MAX_DELAY + 1 + SETTLE` frames and keeps the 2 KB of RAM
   (`memory.readbyterange(0, 0x800)`),
2. for every delay `d` from 0 to `MAX_DELAY`: loads the state, waits `d` frames, presses Start for one frame, plays on to the
   same end frame and compares the RAM with the baseline,
3. reports the delays at which the press changed the RAM; the earliest one wins,
4. loads the state once more and plays the winning input for real.

Every trial starts from the same state and runs the same number of frames, so any difference in RAM is caused by the press,
and the search gives the same answer every time. The same loop finds the first frame a jump, a menu choice or a pause is
accepted in a game; for longer searches replace the RAM comparison with a score (a position, a timer) and keep the best.
On nestest it prints:

```
search: start is accepted after 0 frame(s), i.e. on frame 21 (accepted delays: 0 1 2 3 4 5 6 7 8 9 10; 12 state loads)
```

Test: runs 360 frames; the `search: start is accepted after` line must be printed.

## smrpg-battle.lua: a battle helper for Super Mario RPG

[smrpg-battle.lua](examples/smrpg-battle.lua) is written for one game: **Super Mario RPG: Legend of the Seven Stars** (Super
NES, USA). Load the game, open the Lua window and open the script; it checks the cartridge's title and does nothing on any
other game. It only reads memory, so it changes nothing in the game.

During a battle it draws:

* **a panel at the top left**, under Mario's HP box, over the back wall: one line per party member (`Mario 20/20`), the
  party's flower points (`FP 10/10`), then two lines per enemy: `E1 10/10` (HP and max HP; orange, red below a quarter, grey
  when defeated) and ` A1 D8 M0/1 S10 E0` (attack, defence, magic attack / magic defence, speed, evade %). The game's
  damage is attack minus defence before the timed-hit bonus: Mario's attack 20 against a Terrapin's defence 8 is the 12 on
  screen.
* **a timed-hit cue at the top right**: a flashing **PRESS A** while the timing window of a timed hit is open, then the
  game's own result: **PERFECT! x2**, **Timed hit! x1.5** or **missed**.

How the cue works: the game records the joypad in a ring buffer in the cartridge's BW-RAM (`$40:3E00`) and checks it when
the hit lands; it restarts the ring (the index at I-RAM `$4C`, `$304C` on the bus, back to 0) when the window opens and
again when the hit lands. The script shows **PRESS A** from the first restart to the second and then reads the result byte
(`$7E00B0`: `$FF` none, `$00` good, `$01` perfect).

What was checked, in BeamRacer with the USA cartridge, driving the first battle in Bowser's Keep (three Terrapins) with
`NesTest luarun` and a driver script that presses A on a chosen frame, and looking at the saved pictures:

| press A | damage on screen | result byte | the script shows |
|---|---|---|---|
| in the middle of the window (its 9th to 15th frame of 23) | 24 | `$01` | PERFECT! x2 |
| early in the window (first to 8th frame) or late (16th to 23rd) | 18 | `$00` | Timed hit! x1.5 |
| before the window or after the hit | 12 | `$FF` | missed |

HP values were checked against the hits (a Terrapin from 10 to 0, Mario from 20 to 19 and 18), the battle flag
(`$7E000F` = `$C2`) through a whole battle and back to the field, where the script draws nothing.

Left out or not checked (marked in the script's header): timed blocks while an enemy attacks (the game does not restart the
ring then, and the early enemies' 1-point hits cannot show a block), the special attacks and the other characters' weapons
(the cue should work for any timed action that uses the ring, but only Mario's punch was tested), and the names of party
members other than Mario.

Test: `NesTest luatest` runs it on nestest like the other examples, where it prints that it is for Super Mario RPG and ends.

## fighting-moves.lua: move lists beside the picture

[fighting-moves.lua](examples/fighting-moves.lua) shows the special moves of both players' characters while you play a
fighting game: player 1's list in the bar to the left of the picture, player 2's in the bar to the right, drawn with
`gui.margin`. It asks the app for bars at least 200 pixels wide on both sides with `gui.reserve` (in a window that is not
wide enough the picture shrinks a little; the room is given back when the script stops). It reads the character numbers
every frame, so the lists change when a player picks another character, and they stay with the player when the fighters
cross sides. With a TV or handheld frame on, or a window too narrow for text, it shows only the two names over the
picture. It only reads memory.

It finds the game by the name in the cartridge header (Super NES `$00FFC0`, Mega Drive `$000150`); on another game it says
so and ends.

| system | game (cartridge tested) | P1 / P2 character byte | characters seen with their number |
|---|---|---|---|
| Super NES | Street Fighter II (USA) | `$7E0CD1` / `$7E0ED1` | Ryu, E.Honda, Blanka, Guile, Ken, Dhalsim |
| Super NES | Street Fighter II Turbo (USA) (Rev 1) | `$7E05D1` / `$7E07D1` | all 12 (as player 1; player 2 only Zangief) |
| Super NES | Super Street Fighter II (USA) (Rev 1) | `$7E05D1` / `$7E0811` | 12 of 16 |
| Super NES | Mortal Kombat (USA) (Rev 1) | `$7E0026` / `$7E0028` | 6 of 7 (not Liu Kang) |
| Super NES | Mortal Kombat II (USA) (Rev 1) | `$7E3332` / `$7E3334` | 7 of 12 |
| Super NES | Mortal Kombat 3 (USA) | `$7E39AC` / `$7E39AE` | 12 of 15 (not Sub-Zero, Nightwolf, Smoke) |
| Super NES | Ultimate Mortal Kombat 3 (USA) | `$7E52C8` / `$7E52CA` | 13 (the select screen's top two rows) |
| Super NES | Killer Instinct (USA) (Rev 1) | `$7E024E` / `$7E0252` | all 10 |
| Mega Drive | Street Fighter II' Special Champion Edition (USA) | `$FF81DB` / `$FF845B` | 9 of 12 |
| Mega Drive | Mortal Kombat (World) | `$FFABCD` / `$FFABCF` | all 7 |
| Mega Drive | Mortal Kombat II (World) | `$FFAB87` / `$FFAB89` | 10 of 12 |
| Mega Drive | Mortal Kombat 3 (USA) | `$FF9F19` / `$FF9F1B` | 10 |

How the bytes were found, black-box in BeamRacer: `NesTest luarun` with a driver script that steps through the menus with
`joypad.set`, picks characters by moving the cursor (player 2 joins with Start in the 2-player modes), waits for the fight
and prints all of work RAM; a small comparison of the dumps kept the byte that matched the names in the game's health bars
in every fight. The table in the script's header lists, for each game, which numbers were seen and which follow the same
numbering in a sibling game (the Street Fighter games number their fighters alike, Mega Drive MK3 and Super NES UMK3
alike; Super NES MK3 numbers them differently). A character whose number is not in the table is shown as
`character n (not in the table)`.

The move lists are ours, written in short form from the games' best-known special moves; they were not each tried in the
games (unverified), and a list holds only the moves of that game's edition (Chun-Li's fireball from Turbo on, for
example). Directions are for a character facing right. Each bar ends with a key to the notation.

Not supported: Street Fighter Alpha 2 and the Mega Drive Super Street Fighter II and Ultimate Mortal Kombat 3 (not looked
at); bosses (Goro, Shao Kahn, Eyedol and the like), hidden characters and the MK3 / UMK3 fighters whose numbers were not
seen.

Test: `NesTest luatest` runs it on nestest like the other examples, where it prints that this is not a supported game and
ends. The pictures of the twelve games were checked by eye in `NesTest luarun ... --view 1280x720` runs.

## Writing your own

* Start from the closest example and change the addresses and labels at the top.
* Keep the main loop `while true do ... emu.frameadvance() end`; use callbacks (`emu.registerafter`, `memory.registerwrite`)
  for work that must happen at a particular moment.
* `print` is the quickest way to see a value; the console keeps the last 2000 lines.
* Run a script headless to check it: `NesTest luashot game.nes myscript.lua 600 out.png` saves the final frame with the
  overlay and prints the console.
