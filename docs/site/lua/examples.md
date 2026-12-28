# Examples

[Lua manual](index.md) | [API reference](reference.md) | [Documentation home](../index.md)

Nine scripts in [examples/](examples/). Seven show one kind of tool each; they are written for any NES game and set up for
**nestest** (a widely used 6502 CPU test ROM with a menu), because that is the ROM the test suite runs them on:
`NesTest luatest` loads every `examples/*.lua` against `testroms/other/nestest.nes`, runs 300 to 360 frames with a little
controller input, stops the script and fails if a Lua error occurred or a script did not produce its expected result
(listed under each example). Change the addresses at the top of a script to use it with another game. The other two are
complete helpers for particular games: [smrpg-battle.lua](#smrpg-battlelua-a-battle-helper-for-super-mario-rpg) for one
Super NES game, and [fighting-moves.lua](#fighting-moveslua-move-lists-beside-the-picture-click-to-perform) for twelve fighting games on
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

During a battle it draws, in the app's smooth font ([Smooth text](canvas.md#smooth-text)):

* **a box above each enemy**: `HP 10/10` (white, red below a quarter, grey when defeated) and `A1 D8 M0/1 S10` (attack,
  defence, magic attack / magic defence, speed). The box sits above the enemy's sprites, stays on screen, and moves above
  (or below) another box it would cover. The game's damage is attack minus defence before the timed-hit bonus: Mario's
  attack 20 against a Terrapin's defence 8 is the 12 on screen.
* **the party** at the top left, under the game's HP boxes: `Mario 20/20` per member and `FP 10/10`.
* **a timing cue at the top** for every timed action it can see coming. It names the button (**PRESS A** for a weapon,
  **PRESS A / Y** for Jump, **SPECIAL: press Y on cue** for the other specials, **BLOCK: any button as the hit lands** while
  an enemy acts) and, for the actions it knows, it is coloured by what a press would give in the next frame: **red** too
  early or too late, **yellow** a timed hit (x1.5 weapon, x1.25 special), **green** the perfect frames (x2 / x1.5). A bar
  under it shows the whole window (red, yellow, green) with a white tick for now. When the action lands the game's result
  replaces it: **PERFECT x2** (green), **GOOD x1.5** (yellow) or **MISS x1** (red); x1.5 and x1.25 for specials.

The cue does not blink. The first version flashed PRESS A on purpose (four frames on, two off): that was the flicker.
Its window detection held steady through the whole window, and the apps keep a script's last drawing up until the next
frame's is ready, which `NesTest luatest` now checks.

How it works: the game records the joypad in a ring in the cartridge's BW-RAM (`$40:3E00`) and checks it when the hit lands.
For a weapon it restarts the ring (the index at I-RAM `$4C`, `$304C` on the bus, back to 0) when the attack's timing
starts and again when the hit lands; the window is a fixed number of frames after the first restart, different for each
weapon. A special starts when the party's FP drop (`$7E:FA0C`); Jump's window is a fixed time after that. The result is
`$7E00B0` (`$FF` none, `$00` timed, `$01` perfect). An enemy's turn sets bit 7 of I-RAM `$DE` (`$30DE`).

What was checked, in BeamRacer with the USA cartridge, driving the first battle in Bowser's Keep (three Terrapins) with
`NesTest luarun` and driver scripts that press a button in one chosen frame per run, every frame across the window, and
read the damage and the result byte (frame 0 = the frame of the first restart; weapons equipped by writing the field
equipment byte `$7F:F80C` before walking into the battle; the names are the cartridge's own, below):

| action | timed (yellow) | perfect (green) | damage none / timed / perfect |
|---|---|---|---|
| no weapon (punch) | frames 0-22 | 8-14 | 12 / 18 / 24 |
| Hammer (`$05`) and Ultra Hammer (`$1C`) | 8-38 | 14-20 | 22 / 33 / 44 and 84 / 126 / 168 |
| Froggie Stick (`$06`) | 8-36 | 18-24 | 33 / 49 / 66 |
| Nok Nok Shell (`$07`; its restart comes 2 frames earlier) | 20-36 | 25-31 | 33 / 49 / 66 |
| Punch Glove (`$08`) | 4-22 | 8-14 | 43 / 64 / 86 |
| Super Hammer (`$0E`) | 8-50 | 40-46 | 53 / 79 / 106 |
| Jump (A or Y; frames after the FP drop, two targets) | 48-93 | 88-91 | 34 / 42 / 51 |

In battle menus the button that opened a menu also confirms in it: Y opens Special, Y picks Jump and Y confirms the target
(A there starts an attack instead). The weapon cue names the weapon (**PRESS A (Hammer)**): the cartridge keeps the item
names in a table of 15 bytes an item (an icon byte and 14 letters) from `$FA:46EF`, found by searching the cartridge for
"Hammer" and "Punch Glove" and read in order from `$00` (Weapon) to `$23`. The enemy boxes' place comes from the enemy slot's feet position (`+$3B` X, `+$3C` Y,
found by searching RAM for the Terrapins' positions) and the sprites standing on it (OAM).

Not checked (marked in the script's header): blocks (bit 7 of `$30DE` marks the enemy's turn, but a press in every frame of
a Terrapin's attack, with A or Y, changed nothing in RAM, and its 1-point hits cannot show a halved hit, so the BLOCK cue
has no colours; raising a Terrapin's attack byte to 120 still gave 1 point, and a search of work RAM `$0000-$1FFF` and
`$F000-$FFFF` for a byte that changes only with a press during the hit found none; I-RAM and the rest of work RAM were
not searched); specials other than Jump (they get the plain cue; hold, mash and rotate inputs are not told apart);
weapons other than the seven above and allies' weapons (the cue without colours); boxes above enemies taller than a
Terrapin; the names of party members other than Mario.

Tests: `NesTest luatest` runs it on nestest like the other examples (it prints that it is for Super Mario RPG and ends)
and, when the cartridge is there (`BEAMRACER_SMRPG` or the default library path), plays the first battle headless with a
driver: a box above each Terrapin, on screen and apart, the cue on every frame of the window, green in the perfect part
and yellow in the rest, and PERFECT x2 when the driver presses in the perfect part.

## fighting-moves.lua: move lists beside the picture, click to perform

[fighting-moves.lua](examples/fighting-moves.lua) shows the moves of both players' characters while you play a fighting
game: player 1's list in the bar to the left of the picture, player 2's in the bar to the right, drawn with `gui.margin`
in the smooth font ([Smooth text](canvas.md#smooth-text)). It asks the app for bars at least 220 pixels wide on both sides
with `gui.reserve` (in a window that is not wide enough the picture shrinks a little; the room is given back when the
script stops). It reads the character numbers every frame, so the lists change when a player picks another character.
With a TV or handheld frame on, or a window too narrow for text, it shows only the two names over the picture.

**The lists.** Each list has up to three sections: **Specials**; **Finishers** (Mortal Kombat: Fatalities, Stage / Pit
finishers, Babality, Friendship, Animality, Mercy; Killer Instinct: No Mercy), each with the distance it needs (close,
sweep, far); and **Other** (throws, command moves, Killer Instinct's combo breakers). The text is as large as fits the bar
(10 to 17 output pixels); a list that is still too long is split into pages, which turn every 8 seconds, and a click on
the page line under the name turns them at once. The lists are ours, written in short form from the games' well-known
moves; a green dot marks a move that was performed in that game and confirmed (below); every other entry is unverified.
Directions are for a character facing right; the key at the bottom of each bar explains the notation.

**Click to perform.** A click on a move (the mouse on the desktop apps, a tap on Android) performs it for that player. The
script waits until the character is free (up to two seconds); for a throw or a move marked close it first walks the
character towards the other one (up to three seconds) until they are close. Then it feeds the input one frame at a time
with `joypad.set`, with left and right swapped when the character faces left. Where the game's "move came out" signal is
known (below), it first takes an in-memory save state (`savestate.save`); if the move does not come out within 45 frames
of the last input (150 for a finisher), it loads the state (the rewind) and tries again with other timings: 3 frames per
step with 1 or 3 neutral frames between the steps, the same with the buttons pressed after the last direction instead of
with it, 2 frames with 2 neutral, and 5 with 5. The line under the list says `Fireball: done`, `done on try 2` or `missed
after 6 tries`. In the games or for the moves where no signal is known it sends the input once (`sent`).

**Finishers.** Where the FINISH HIM / HER window is known (Mortal Kombat, Mortal Kombat II and Mortal Kombat 3 on the Super
NES, below), the finishers are grey under the header `Finishers (at FINISH HIM)` and a click on one says `wait for FINISH
HIM`; while the window is open the header reads `Finishers: NOW` in green and the finishers are white and clickable. In the
other games the finishers stay clickable and are only sent.

It is a practice tool: it refuses with a message during netplay, in RetroAchievements hardcore mode
(`emu.inputblocked`) and while a movie records or plays (`movie.mode`), and the app's own rules for Lua input still apply.
The pointer comes from the bars' `m:mouse()` ([reference](reference.md)).

It finds the game by the name in the cartridge header (Super NES `$00FFC0`, Mega Drive `$000150`); on another game it says
so and ends.

| system | game (cartridge tested) | P1 / P2 character byte | characters seen with their number |
|---|---|---|---|
| Super NES | Street Fighter II (USA) | `$7E0CD1` / `$7E0ED1` | all eight |
| Super NES | Street Fighter II Turbo (USA) (Rev 1) | `$7E05D1` / `$7E07D1` | all 12 (as player 1; player 2 only Zangief) |
| Super NES | Super Street Fighter II (USA) (Rev 1) | `$7E05D1` / `$7E0811` | all 16 (as player 1) |
| Super NES | Mortal Kombat (USA) (Rev 1) | `$7E0026` / `$7E0028` | all 7 |
| Super NES | Mortal Kombat II (USA) (Rev 1) | `$7E3332` / `$7E3334` | all 12 (as player 1) |
| Super NES | Mortal Kombat 3 (USA) | `$7E39AC` / `$7E39AE` | all 14 on the select screen (not Smoke, the locked centre cell) |
| Super NES | Ultimate Mortal Kombat 3 (USA) | `$7E52C8` / `$7E52CA` | the 21 selectable (not the locked cells or the bosses) |
| Super NES | Killer Instinct (USA) (Rev 1) | `$7E024E` / `$7E0252` | all 10 |
| Mega Drive | Street Fighter II' Special Champion Edition (USA) | `$FF81DB` / `$FF845B` | 9 of 12 |
| Mega Drive | Mortal Kombat (World) | `$FFABCD` / `$FFABCF` | all 7 |
| Mega Drive | Mortal Kombat II (World) | `$FFAB87` / `$FFAB89` | 10 of 12 |
| Mega Drive | Mortal Kombat 3 (USA) | `$FF9F19` / `$FF9F1B` | 10 |

**What was verified, and how.** Everything below was done black-box in BeamRacer with `NesTest luarun` and driver scripts:
a driver plays to a fight between two picked characters and saves the state, then the script runs in its verification
mode (`FM_VERIFY`, see the script): every move of the character from that same state, with the retries. Moves that
should not count (controls: a jab, half a fireball motion, a plain kick) were run the same way and had to miss.

*Street Fighter games.* Comparing work RAM between a fireball and a jab from the same save state found the player's state
byte (Super NES Street Fighter II: P1 `$7E0C03`, P2 `$7E0E03`; `$0C` while a special move runs) and the X position word.
A move counts as done when the state byte reads the special value, and a throw when the other player's thrown byte reads
`$FF`. Player 2's Ken, facing left, did his specials too, so the left-right swap works.

| game | specials and throws confirmed | not confirmed |
|---|---|---|
| Street Fighter II | 34 of 38 | Blanka's Head Bite; the air throws (Guile, Chun-Li, Zangief's Air Piledriver: not tried, they need a jump at the right moment) |
| Street Fighter II Turbo | 59 of 64 | the same, and Vega's Air Throw |
| Super Street Fighter II | 85 of 92 | the same, and Fei Long's Chicken Wing and Vega's Scarlet Terror |
| Street Fighter II' Special Champion Edition (Mega Drive) | every special in both modes (Champion Edition moves in Champion mode, Turbo moves in Hyper mode); E.Honda's Hundred Hand Slap with HP (LP missed in Champion mode) | Blanka's Head Bite, the air throws |

Zangief: the Spinning Piledriver needs to be close (the script walks in first) and the Spinning Clothesline is all three
punches at once; both came out that way.

*Mortal Kombat games.* No single state byte was found, so the script learns each move's *animation word*: a mirror match
(both players the same character doing the same thing) showed which word addresses follow the same values for P1 and
P2; then every control input is done from the save state and its values are recorded as "normal", and a move counts as
done when the word takes a value no control gave, for at least 8 frames. The first such value is stored in the script
(`LEARNED`) and checked when you click the move. Some games need several words (a projectile shows in one, a teleport in
another): the value is stored with the word's number. Finishers were learned in the FINISH window against close-up
controls and the character's own specials, then checked on screenshots (the stage darkens, the finisher is visible);
values that the pictures did not back up (a win pose after the finishing hit) were dropped.

| game | specials and throws confirmed | finishers confirmed | FINISH window |
|---|---|---|---|
| Mortal Kombat (Super NES) | 20 of 24 (not Cage's Shadow Kick, Kano's Cannonball, Sub-Zero's Slide, Sonya's Leg Grab) | 4 of 7: Kano's Heart Rip, Scorpion's Toasty, Sonya's Kiss of Death, Sub-Zero's Spine Rip | `$7E0453` = `$05` (`$03` while fighting) |
| Mortal Kombat II (Super NES) | 48 of 54 (not Kung Lao's Spin, Jax's Back Breaker, Scorpion's Teleport Punch, Air Throw and Leg Takedown, Raiden's Electric Grab) | 2 of 59: Reptile's Tongue (far), Baraka's Blade Lift | `$7E020A` = `$14` |
| Mortal Kombat 3 (Super NES) | 51 of 64 (not Sindel's Levitate, Jax's Gotcha Grab, Kano's Air Throw and Choke, Sonya's Leg Grab, Sub-Zero's Ice Clone and throw, Cyrax's bombs and throw, Sektor's Homing Missile, Sheeva's throw, Kung Lao's Spin) | none of 72 (Sonya's, Kano's and Nightwolf's were tried; the words changed but the pictures showed only the win pose) | `$7E39EA` = `$03` (checked on screenshots with three characters) |
| Ultimate Mortal Kombat 3 (Super NES) | 84 of 92 for the 21 selectable characters (not Rain's Roundhouse, Jax's Back Breaker, Jade's Flash, Kano's Air Throw, Scorpion's Air Throw and Leg Takedown, Cyrax's bombs) | not tried | not found |
| Mortal Kombat (Mega Drive) | 12 of 24 (the projectiles, Cage's Shadow Kick, Liu Kang's Flying Kick, Raiden's three, Scorpion's two, Sonya's Square Wave; no throw) | not tried | not found |

Character numbers on the select screens: Mortal Kombat 3's Sub-Zero is 8 and Nightwolf 11 (Smoke's cell is locked);
Ultimate Mortal Kombat 3's rows three and four are reached from the second column of row two (12 Shang Tsung, 13 Liu
Kang, 15 Kitana, 18 Scorpion), Ermac, Smoke and the bosses were not reached. Button layouts: Mortal Kombat on the Super
NES is B low punch, Y high punch, A low kick, X high kick, L or R block (no run); Mortal Kombat 3 adds R run and L block
(both seen in the animation trace). The Mega Drive Mortal Kombat moves came out with A low punch, B block, C low kick,
X high punch and Z high kick (a six-button pad; the layout of the other Mega Drive games is the manuals' default,
unverified).

Not verified: Killer Instinct (no signal looked for: its moves are only sent), Mortal Kombat II and 3 on the Mega Drive
(their moves are only sent), finishers in the games without a window byte, the moves listed as not confirmed above, and
the facing of the Mega Drive Mortal Kombat characters (no X word found: the script assumes player 1 faces right).

Tests: `NesTest luatest` runs it on nestest like the other examples (it prints that this is not a supported game and
ends) and, when the cartridges are there (`BEAMRACER_SF2`, `BEAMRACER_MK1`, `BEAMRACER_MK3` or the default library
paths), plays headless:

* Street Fighter II: a V.S. battle; Fireball in player 1's bar is done (the state byte), the Shoulder Throw walks in and
  is done (the thrown byte), a Fireball while the player is held in a hit is rewound and tried again, then reported
  `missed after 6 tries` (five loads), and a click while input is blocked is refused.
* Mortal Kombat: Kano against Sub-Zero; Knife Throw is done (its learned word); outside the FINISH window the finishers
  are grey under `Finishers (at FINISH HIM)` and Heart Rip is refused; with `$7E0453` held at `$05` the header says
  `Finishers: NOW`, the finishers are white and the click is taken.
* Mortal Kombat 3: Shang Tsung's Fireball is done (learned on the second animation word) and `$7E39EA` = `$03` opens the
  window.

## Writing your own

* Start from the closest example and change the addresses and labels at the top.
* Keep the main loop `while true do ... emu.frameadvance() end`; use callbacks (`emu.registerafter`, `memory.registerwrite`)
  for work that must happen at a particular moment.
* `print` is the quickest way to see a value; the console keeps the last 2000 lines.
* Run a script headless to check it: `NesTest luashot game.nes myscript.lua 600 out.png` saves the final frame with the
  overlay and prints the console.
