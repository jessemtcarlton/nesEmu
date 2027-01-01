# Controls

[Manual contents](index.md)

BeamRacer reads the keyboard, Xbox-compatible (XInput) controllers, PlayStation controllers (DualShock 4, DualSense) and
other HID gamepads on the desktop, and touch, Bluetooth / USB controllers, keyboards and mice on Android. Every binding
can be changed. Hotkeys (save state, fast-forward and so on) are on their own page: [Hotkeys](hotkeys.md).

The VIC-20, the Commodore 64, the MSX and the Atari 400/800/XL/XE have a keyboard of their own: see [Computer keyboards](#computer-keyboards). On the MSX the
pad is the joystick (A and B its two triggers); Select presses the space bar and Start the return key, and player 1's
d-pad also works the cursor keys, which many MSX games read instead of the joystick.

## Desktop keyboard defaults

BeamRacer has two keyboard profiles. Player 1 uses profile 1. Two players can share one keyboard by giving player 2
profile 2 (Input > Controllers, buttons & hotkeys… > Players).

The button names are the NES ones; the other systems map their buttons onto them (see [Per-system buttons](#per-system-buttons)).

| Button | Profile 1 | Profile 2 |
|---|---|---|
| Up / Down / Left / Right | arrow keys | W / S / A / D |
| A | X | H |
| B | Z | G |
| Select | Right Shift or Space | Q |
| Start | Enter | E |
| Turbo A | S | Y |
| Turbo B | A | T |
| Super NES Y | A | T |
| Super NES X | S | Y |
| L | Q | R |
| R | W | U |

On profile 1 the Super NES Y and X share the keys of Turbo A / Turbo B with the NES turbo buttons: which one a key acts as
depends on the system running.

## Desktop controller defaults

Names below use the Xbox layout; a PlayStation controller's buttons sit in the same places (Cross = A, Circle = B,
Square = X, Triangle = Y, L1 / R1 = LB / RB, Share or Create = Back, Options = Start).

| Button | Controller |
|---|---|
| Up / Down / Left / Right | d-pad or left stick |
| NES A | A |
| NES B | B or X |
| Select | Back |
| Start | Start |
| Turbo A | Y |
| Turbo B | RB |
| Super NES B / A / Y / X | A / B / X / Y (by position: the button in the same place) |
| L | LB or LT |
| R | RB or RT |

Every player has "Any unassigned controller" by default: the first controller not taken by another player drives the
next player. Controllers keep working while BeamRacer is in the background; the keyboard and mouse never do.

## Per-system buttons

The binding table has one row per NES button plus the extra buttons of the Super NES and Mega Drive; each system reads the
rows it needs. The Buttons tab's **Console** list shows the rows under each system's own names.

| System | Its buttons | Bound as |
|---|---|---|
| NES / Famicom | A, B, Select, Start (+ Turbo A, Turbo B) | A, B, Select, Start |
| Game Boy / Game Boy Color | A, B, Select, Start | the NES rows |
| Super NES | B, A, Y, X, L, R, Select, Start | B, A, the Super NES Y / X rows, L, R |
| Game Boy Advance | A, B, L, R, Select, Start | the NES rows plus L, R |
| SG-1000 / Master System | button 1, button 2, Pause | B = button 1, A = button 2, Start = Pause (Select also works as Pause) |
| Game Gear | button 1, button 2, Start | B = button 1, A = button 2, Start = Start |
| Mega Drive / Genesis, 32X, Sega CD | A, B, C, X, Y, Z, Mode, Start | A / B / C on the Super NES Y / B / A rows; X / Y / Z on L / X / R; Mode on Select |
| PlayStation | Cross, Circle, Square, Triangle, L1, R1, L2, R2, L3, R3, Select, Start, Analog, both sticks | Cross, Circle, Square and Triangle on the Super NES B / A / Y / X rows (the same places on the pad); L1 to R3, Analog and the eight stick directions on rows of their own (on a pad: the shoulders, triggers, stick clicks and sticks; on the desktop keyboard Q W E R D F for L1 to R3, C for Analog, the numeric keypad 8 5 4 6 (up, down, left, right) for the left stick and I K J L for the right; on Android Q E R T F G and B, I K J L for the right stick). A stick bound to a stick follows it; a key or button pushes it all the way. Pads 1 and 2 have both sticks; pads 3-8 (on multitaps) are digital |
| Nintendo 64 | A, B, Z, L, R, Start, the d-pad, the stick, C Up / Down / Left / Right (four controllers) | A / B on the Super NES B / Y rows (on a pad: A and X), Z on the PlayStation L2 row (the left trigger), L / R on the L1 / R1 rows (the shoulders), the stick on the PlayStation left-stick rows (the left stick; on the desktop keyboard the numeric keypad 8 5 4 6), the C buttons on the right-stick rows (the right stick, pushed past half way; on the desktop keyboard I K J L). A stick bound to the stick follows it; a key or button pushes it all the way. On Android's touch controls the Virtual Boy layout: the left d-pad is the stick, the right one the C buttons, A / B, L is Z, R, Select is L, Start. A Rumble Pak's motor runs the player's controller's motors (Xbox-compatible and PlayStation pads; on Android player 1's on the phone's vibrator) |
| Saturn | A, B, C, X, Y, Z, L, R, Start, the d-pad (two pads) | A / B on the Super NES B / A rows (on a pad: A and B), C on the PlayStation R1 row (the right shoulder), X / Y on the Super NES Y / X rows (on a pad: X and Y), Z on the L1 row (the left shoulder), L / R on the L2 / R2 rows (the triggers). On Android's touch controls the Mega Drive's six-button layout: A B C below, X Y Z above, Start, and the Mode button as L (R only on a controller) |
| Jissen Mahjong controller (Famicom) | 14 tile buttons A-N, Select, Start, Kan, Pon, Chii, Riichi, Ron | player 1's rows while the controller is plugged in: the 19 Mahjong rows (Mahjong A ... Mahjong Ron) plus Select and Start; pad 1 then reads nothing |
| Atari 2600 | joystick: Fire, Trigger (booster grip), console Select, Reset | Fire = A, Trigger = B, Select = Select, Reset = Start |
| Atari 5200 | controller: Bottom button, Top button, Start, Pause, Reset, keypad 1-9, *, 0, # (four controllers; 3 and 4 have keypad 1-7) | Bottom = A, Top = B, Start = Start, Pause = Select, Reset = the Super NES X row, keypad 1 / 2 / 3 = the Y, L and R rows; the other keys can be bound in the controller setup |
| Atari 7800 | joystick: left button, right button, console Select, Reset, Pause | left = A, right = B, Select = Select, Reset = Start, Pause = the Super NES X row |
| Atari Lynx | A, B, Option 1, Option 2, Pause | A, B, Option 1 = Select, Option 2 = the Super NES X row, Pause = Start |
| Atari Jaguar | controller: A, B, C, Pause, Option, keypad 1-9, *, 0, # (two controllers) | A = the Super NES Y row, B = A, C = B, Pause = Select, Option = Start, keypad 1 / 2 / 3 = the L, R and X rows; the other keys can be bound in the controller setup |
| PC Engine / TurboGrafx-16, SuperGrafx | I, II, Select, Run (+ III, IV, V, VI with six-button pads) | I / II on the Super NES A / B rows; III / IV on the Super NES Y / X rows; V / VI on L / R; Run on Start |
| Plugin platforms | the plugin's own buttons | mapped by the plugin onto the same rows |

The Atari 2600's paddles, keypads and booster grips are extra controls of the 2600 platform (`Atari2600Platform.Layout`:
four paddle positions, two 12-key keypads, two booster grip buttons). The 5200's analog stick follows the d-pad: a
direction pushes the stick to its edge (the pot reads 6 or 222, 114 at rest); there is no gradual or proportional stick. A Lynx game held on its side (Gauntlet, Klax, Lexis,
NFL Football, or a .lnx header that says so) turns the picture and the d-pad with it, so Up stays up on the screen.

**Six-button pads** (Emulation > Mega Drive / Genesis) is on by default; turn it off for the few older games that misread
a six-button pad.

**Six-button pads** (Emulation > PC Engine / TurboGrafx-16) is off by default: two-button pads suit every game, six-button
pads (the Avenue Pad 6) add III-VI for the games that use them. **Multitap (5 players)** (on by default) plugs in a
TurboTap / MultiTap: players 2-5 answer only with it. Players 1-4 are bound in the Controllers dialog; netplay and movies
carry all five pads.

## The Controllers dialog

**Input > Controllers, buttons & hotkeys…** has three tabs.

![The Players tab: console ports, Four Score, auto-select, the player list with Swap, and the live device list](../img/manual/controllers-players.png)

### Players

- **Console ports** (NES): Port 1 and Port 2 (Controller, Zapper (mouse: left = shoot, right = shoot off-screen),
  Arkanoid paddle (mouse X, left click = button), Power Pad side A / side B (keys 1-4 / Q-R / A-F)), Expansion (None,
  Famicom 4-player adapter (players 3/4), Arkanoid paddle (Famicom), Family BASIC keyboard and Data Recorder, Bandai Hyper Shot
  (with the Zapper in port 2), Jissen Mahjong controller, Family Trainer, Oeka Kids, Konami Hyper Shot, Punching bag, Party
  Tap, Pachinko), **Four Score (4 players)** and **Auto-select
  devices from the ROM**.
- **Players: which device drives each player**: for each of the eight players (5-8 play on the multitaps) a controller ("Any unassigned controller", a specific
  pad or none) and a keyboard profile (Keyboard 1, Keyboard 2 or none). **Press a button…** assigns the next device you
  press; **Swap** exchanges two players.
- **Devices: press a button and watch its row light up**: every connected device. **Identify (rumble)** shakes the
  selected Xbox-compatible or PlayStation controller.
- **Controllers keep working while BeamRacer is in the background (keyboard and mouse never do)**: on by default.
- **PlayStation controllers: the light bar shows the player's colour**.

If Steam presents a PlayStation controller a second time as a virtual Xbox pad, an amber hint says so; nothing is
hidden, you choose which of the two drives a player.

### Buttons

![The Buttons tab with a DualSense: the controller drawing, the binding table with keyboard and controller columns, and PlayStation button names](../img/manual/controllers-buttons-dualsense.png)

- **Player** and **Console** lists (NES and Game Boy, Super NES, Game Boy Advance, Master System (NES buttons), Game Gear
  (NES buttons), Mega Drive / Genesis, Virtual Boy, Pokémon Mini (NES buttons), Game & Watch (NES buttons), PC Engine /
  TurboGrafx-16), Jissen Mahjong controller (Famicom)).
- A drawing of the controller: click a button on it, or a binding in the table, then press the key or controller button.
  "Esc cancels, Delete clears." Each row has keyboard and controller columns.
- Keyboard columns edit the player's keyboard profile, shared by every player that uses it.
- **Keyboard** tab: click a key, then press the PC key for it. Esc cancels; every PC key binds, Delete and the Menu key included. Right-click a key for **Clear** (no PC key) or **Default**. With no key waiting, the Menu key or Shift+F10 does the same for the key under the pointer.
- Controller names follow the pad: PlayStation pads show Cross, Circle, Square, Triangle, L1, R1, Options, Create /
  Share, PS, the touchpad click and (DualSense) the mute button.
- **Reset keyboard 1** (**Reset keyboard: none** with no profile), **Reset controller to defaults**, **Stick deadzone** (percent).

### Hotkeys

![The Hotkeys tab: the shoulder buttons' roles on consoles without them, every hotkey with two key slots, controller combinations and the reset button](../img/manual/controllers-hotkeys.png)

Every hotkey with its bindings. "Keys may use Ctrl / Alt / Shift. Controller hotkeys may be a combination: hold the first
button, press the second (e.g. Back + RB)." Mouse buttons can be bound too. "Held hotkeys act while held; the others fire
on press." **Reset hotkeys to defaults**. The full list is in [Hotkeys](hotkeys.md).

Above the hotkeys, two lists set what the shoulder buttons do on consoles whose pad has none: **LB / RB on consoles without
them** and **LT / RT on consoles without them**, each Nothing, Rewind (LB / LT) / fast-forward (RB / RT) or Load state (LB /
LT) / save state (RB / RT). See [Shoulder buttons](#shoulder-buttons-on-consoles-without-them).

## PlayStation controllers

DualShock 4 and DualSense, over USB or Bluetooth, on the desktop:

- Button names (Cross, Circle, L1, Options, PS ...) in controller setup and the input display.
- The touchpad click works as a button; the DualSense mute button too.
- The light bar shows the player's colour: player 1 cyan, 2 magenta, 3 amber, 4 green; a pad that drives nobody is dim
  blue. Turn it off with "PlayStation controllers: the light bar shows the player's colour".
- **Identify (rumble)** rumbles the pad. Games' rumble is not sent to controllers (in either app).
- The motion sensor tilts tilt cartridges (below).

On Android, binding names follow the connected controllers: when all connected pads are of one family (for example
PlayStation or Nintendo), setup uses that family's button names; with a mix, generic names.

## Tilt and camera

**Tilt cartridges** (Kirby Tilt 'n' Tumble, Command Master and other Game Boy tilt cartridges):

- Desktop, **Emulation > Game Boy > Tilt controls…** ("Keys, a controller stick or the mouse tilt Kirby Tilt 'n'
  Tumble and other tilt cartridges."): keys Tilt up (top edge down) = I, Tilt down = K, Tilt left = J, Tilt right = L;
  Controller stick: Right stick (default), Left stick or None; "Mouse tilts while held" (a key or mouse button, none by
  default); "Full tilt (g)" (default 1.0); "Mouse travel for full tilt (px)" (default 200).
- **Tilt with the controller's motion sensor** (on by default): "A PlayStation controller (DualSense, DualShock 4) driving
  player 1 tilts the cartridge as you tilt it." **Set controller level**: "Hold the controller the way you want to play,
  then choose this: that pose becomes level."
- Android: the phone's motion sensor tilts the cartridge. ☰ > **Settings…** > **Game Boy** > **Set current position as level** and
  **Tilt sensitivity**.

**Game Boy Camera**:

- Desktop, **Emulation > Game Boy > Camera**: Webcam, Picture file…, Test pattern; Webcam device; Mirror the webcam
  picture; Switch the webcam off while minimised. "The webcam is only switched on while a camera game takes pictures." The
  status bar shows "Camera in use" while it is on. "Pictures stay in the game's save memory; nothing is uploaded or saved
  elsewhere."
- Android: ☰ > **Settings…** > **Game Boy** > **Camera sees** (Phone camera, Picture, Test pattern), **Which camera** (Front, Back),
  **Mirror the front camera**, **Choose picture…**. Android asks for camera permission the first time.
- The cross-platform desktop app (preview) has the same items under **Emulation > Game Boy: camera and tilt** (Camera,
  Tilt controls…, the motion sensor switch, Set controller level). Its webcam works on Windows only; on Linux and macOS
  use a picture file or the test pattern (the Webcam item says why). Its motion sensor comes through SDL from any pad that
  has one (DualSense, DualShock 4, Switch Pro; unverified on a real pad).
- During netplay every player's game sees the test pattern.

## Light guns, paddles and mats

| Device | System | Desktop | Android |
|---|---|---|---|
| Zapper | NES | Input > Port 1 / Port 2 > Zapper: aim with the mouse, left click shoots, right click shoots off-screen | Port 1 / Port 2 > Zapper (tap to shoot) |
| Arkanoid paddle | NES / Famicom | Port > Arkanoid paddle, or Expansion port (Famicom) > Arkanoid paddle (Famicom): mouse X, left click = button | Arkanoid paddle (drag, tap) |
| Bandai Hyper Shot | Famicom | Expansion port (Famicom) > Bandai Hyper Shot with Port 2 > Zapper: the gun is the Zapper (mouse), its built-in controller is player 1's buttons (its A never registers) | Expansion port > Hyper Shot with Port 2 > Zapper |
| Power Pad | NES | Power Pad side A / side B: keys 1-4, Q-R, A-F (12 pads) | a touch grid |
| Famicom microphone | Famicom | hold M (player 2's mic) | the MIC touch button (☰ > Input > Microphone button) |
| Light Phaser | Master System | Emulation > Master System / Game Gear > Light Phaser on port 1 (mouse): aim with the mouse, left click fires, right click fires off-screen | not offered |
| Family Trainer | Famicom | Expansion port (Famicom) > Family Trainer: the Power Pad's keys (1-4, Q-R, A-F) | the touch grid |
| Oeka Kids tablet | Famicom | Expansion port (Famicom) > Oeka Kids: the mouse over the picture is the pen, the left button holds it down, the right button clicks | not offered |
| Konami Hyper Shot | Famicom | Expansion port (Famicom) > Konami Hyper Shot: players 1 and 2's B (Run) and A (Jump) | Expansion port > Konami Hyper Shot |
| Exciting Boxing punching bag | Famicom | Expansion port (Famicom) > Punching bag: its eight sensors on the Power Pad's keys 1-8 | the touch grid |
| Party Tap | Famicom | Expansion port (Famicom) > Party Tap: its six buttons on the Power Pad's keys 1-6 | the touch grid |
| Pachinko controller | Famicom | Expansion port (Famicom) > Pachinko: player 1's buttons, the lever on the mouse X | Expansion port > Pachinko |

With **Choose devices by the game** (Settings > **Input**) on (the default), NES games that need a Zapper, paddle, Power Pad, Hyper Shot, Jissen
Mahjong controller or Four Score get it when they load (from the NES 2.0 header's expansion device byte, or the game database).
The NES 2.0 header's device numbers also pick the Family Trainer (0Dh, 0Eh), the Konami Hyper Shot (12h), the Pachinko
controller (13h), the punching bag (14h), the Party Tap (16h) and the Oeka Kids tablet (17h); by name, the database knows
Oeka Kids, Hyper Olympic and Hyper Sports (Japan), Exciting Boxing, Pachinko Daisakusen and the Family Trainer games (Japan).
The Famicom 3D System is the glasses' setting (Emulation > NES). The Top Rider bike is not built: the public description
leaves its read protocol open.

## Light guns, mice and multitaps on the other consoles

Each of these consoles has **Controller ports** in its Emulation menu (desktop) and its Settings page: one list of choices
per port. A change takes effect on the next frame. With **Choose devices by the game** on, a game that a public list ties
to a device gets it when it loads. A choice made in the menu is saved: it is used by games that have no device of their
own, and wins over the game's until the game is loaded again.
On Android the lists are in Settings > **Input** > **Controller ports** (the running game's system), saved per system as on
the desktop. Plugin platforms (the Atari 2600, the Atari 5200) list their ports in Emulation > **Platforms**.

| System | Port | Choices | How the game is matched |
|---|---|---|---|
| Super NES | Port 1 | Pad, Mouse | Mario Paint: the mouse |
| Super NES | Port 2 | Pad, Mouse, Multiplayer 5, Super Scope, Justifier, Two Justifiers | fullsnes's Super Scope titles (Super Scope 6, Battle Clash, T2 Arcade, Yoshi's Safari, ...); Lethal Enforcers: two Justifiers; a game with "START OF MULTI5 BIOS": the Multiplayer 5 |
| Mega Drive / Sega CD / 32X | Port 1 | Pad, Mega Mouse, Team Player, EA 4-Way Play | the header's I/O field: "4" a Team Player, "M" alone a mouse |
| Mega Drive / Sega CD / 32X | Port 2 | Pad, Mega Mouse, Team Player, Menacer, Justifier, Two Justifiers | Menacer 6-in-1, T2: The Arcade Game, Body Count: the Menacer; Lethal Enforcers: two Justifiers |
| PC Engine | Port | Pad, Mouse | (none; the multitap stays Emulation > PC Engine > Multitap) |
| PlayStation | Port 1 / Port 2 | Pad, Mouse, GunCon, Justifier, Multitap, NeGcon, Analog joystick | (none yet) |
| Commodore 64 | Port 1 / Port 2 | Joystick, 1351 Mouse, Paddles, Koala Pad | (none) |
| SG-1000 / Master System | Port A / Port B | Pad, Paddle Control | Alex Kidd BMX Trial, Galactic Protector, Megumi Rescue, Woody Pop: the Paddle Control in port A (unverified list) |
| Atari 400 / 800 / XL / XE | Port 1-4 (XL / XE: 1-2) | Joystick, Paddles, Trak-Ball (joystick mode), Trak-Ball | (none) |
| Atari 2600 (plugin) | Left / Right port | Automatic, Joystick, Paddles, Driving controller, Keypad, Booster grip, Trak-Ball (joystick mode), Trak-Ball | Automatic: the platform's Controllers settings, else its game list (Breakout, Kaboom!, Warlords, ... paddles; Indy 500 the driving controller; the keypad games) |
| Atari 5200 (plugin) | Controller 1-4 | Controller, Trak-Ball | (none) |

How you play them:

- **Light guns** (Super Scope, Justifier, Menacer, GunCon): aim with the mouse over the picture; the left button pulls the
  trigger, the right button shoots off the screen (a reload). A pad aims too: its d-pad moves the aim from the centre, B
  fires, Select shoots off the screen, A / Y / X are the gun's other buttons, Start its Start or Pause. On Android a tap on
  the picture aims there and fires, a tap beside the picture shoots off the screen.
- **Mice**: the mouse over the picture moves the console's mouse (left, right and middle buttons). A pad's d-pad moves it
  too, B and A are its buttons. On Android a drag on the picture moves it and a tap clicks.
- **Multitaps**: players 3-8 are the pads of the extra players (Input > Controllers binds all eight players on one machine,
  as do netplay and scripts). On Android the player list follows what is plugged in: two players without a multitap, five
  with one, eight with two (Super NES: five with the Multiplayer 5; Mega Drive: four with the 4-Way Play). The Super NES Multiplayer 5 takes players 2-5 in port 2. On the Mega Drive and the PlayStation a
  multitap in port 1 takes players 1-4 and port 2 the next ones; in port 2 alone it takes players 2-5.
- The pointer drives player 1's device; when player 1 has none of that kind (a mouse in port 2 only), the first one there is.
- **Paddles, wheels and axes** (the Atari paddles, the C64's, the Paddle Control, the neGcon's twist, a pedal): the mouse's
  X across the picture sets player 1's; a pad's left stick sets its player's first two axes (X, then Y) and its right
  trigger the third; Left / Right (and Up / Down for the second axis) turn it at **Paddle and dial speed** (Settings >
  Input). On Android a finger on the picture sets it by its X and a tap presses its button, or, with **Tilt turns paddles**,
  tilting the phone turns it.
- **Dials, driving controllers and spinners** take the mouse's X movement; **trackballs** the mouse (the Trak-Ball in
  joystick mode reads as a joystick pushed the way it rolls). On Android a drag moves them. Keys turn a dial at the same
  speed setting.
- **The Koala Pad** is aimed like a light gun: the mouse over the picture is the pen on the pad, the left button its left
  button, the right button its right button.

What the consoles read (from the public documents; the details are in each core's page):

| Device | Read as | Source |
|---|---|---|
| Super NES Mouse | the 32-bit stream: buttons, sensitivity (a clock with the latch high steps slow, normal, fast), ID 0001, Y then X motion | fullsnes "Mouse Bits" |
| Super Scope | Fire, Cursor, Turbo, Pause, Offscreen; latches the PPU counters at X+40, Y+1 through IOBit when it sees a bright spot | fullsnes "Super Scope" |
| Justifier (Super NES) | ID 1110 and 55h, both guns' trigger and Start; the gun on IOBit changes each strobe | fullsnes "Justifier" |
| Multiplayer 5 | pads 2-5 on data lines 1 / 2, chosen by IOBit | fullsnes "Multiplayer 5" |
| Mega Mouse | the TH / TR handshake's nine nibbles (ID 1011, sign and overflow, buttons, X, Y) | Plutiedev "Mouse" |
| Team Player | the handshake's header (each socket's kind) and the pads' nibbles (three- or six-button) | Plutiedev "Sega multitap" |
| EA 4-Way Play | port 2's bits 6-4 pick the pad port 1 reads; 7 reads the adapter's ID | Plutiedev "EA multitap" |
| Menacer | Start, C, A (trigger), B on bits 3-0; TH falls on the line it sees, with HL the level-2 interrupt and the HV counter latch | Eke-Eke's Genesis light gun notes (gen_lightgun.pdf) |
| Justifier (Mega Drive) | TR picks the gun, TL enables it; Start and trigger on bits 1-0 | Eke-Eke's Genesis light gun notes |
| PC Engine Mouse | four scans: Delta X and Delta Y nibbles with SEL high, the buttons with SEL low | pce-devel PCE_Controller_Info |
| PlayStation mouse | ID 5A12h, buttons, X and Y motion | psx-spx "Controllers - Mouse" |
| GunCon | ID 5A63h, buttons, X in 8 MHz clocks since HSYNC and Y in lines from the display range | psx-spx "Namco (GunCon)" |
| Justifier (PlayStation) | ID 5A31h, buttons; IRQ10 on the lines its sensor sees, the game reads the timers | psx-spx "Konami Justifier/Hyperblaster" |
| PlayStation multitap | ID 5A80h; method 1 (all four sockets after a request) and method 2 (address 0nh) | psx-spx "Multitap" |
| Commodore 1351 | proportional mode: POT X / POT Y = position mod 64 times 2, left button fire, right button up | its commonly published description (unverified) |
| Commodore paddles | POT X / POT Y of the port the CIA selects: 255 anticlockwise to 0 clockwise (the guide: 0 at the pot's least resistance, 255 at its most; that clockwise is the least resistance is from a measured paddle, not a primary document: unverified); the X paddle's button on the left line, the Y paddle's on the right | Commodore 64 Programmer's Reference Guide (Appendix O, POTX / POTY; the game ports) |
| Koala Pad | POT X / POT Y = the pen's position; left button on the left line, right on the right; off the pad reads 255 | its commonly published description (unverified) |
| Paddle Control (HPD-200) | the knob's 8 bits as two nibbles on bits 0-3, the button on bit 4, TR (bit 5) says which nibble: Japanese mode toggles TR itself (period unverified), export mode follows TH from port 3Fh | SMS Power "Paddle" |
| Atari 8-bit paddles | POT0-7 (228 anticlockwise to 1 clockwise; the direction is unverified: no public document read states it), the triggers on the stick lines (bits 2 and 3) | the Atari OS manual (POT, PTRIG) |
| Trak-Ball (CX-22 / CX-80) | trackball mode: up = X direction, down = X motion, left = Y direction, right = Y motion, the motion lines toggling with the beam through the frame; joystick mode: the way it rolls | the Atari interface pinout and the Trak-Ball FAQ (X high = right unverified) |
| 2600 paddles | INPT0-3's capacitor charges in 1-201 lines by the knob (longer anticlockwise; the guide gives no direction: unverified), the buttons on SWCHA bits 7 / 6 (3 / 2) | the Stella Programmer's Guide |
| 2600 driving controller | the wheel's two-bit Gray code on SWCHA up / down, one step a frame | the Stella Programmer's Guide |
| 5200 Trak-Ball | the pots pushed from the centre by the speed of the roll (scale unverified) | the 5200 controller description (unverified) |
| NeGcon | ID 5A23h, the digital buttons, then twist, I, II, L (0-255) | psx-spx "neGcon" |
| Analog joystick (flight stick, digital mode off) | ID 5A53h, the buttons in its own order, then right X, right Y, left X, left Y | psx-spx "Analog Joystick" |
| Family Trainer | the Power Pad's matrix on $4017 D1-D4 by the row $4016 selects | NESdev wiki "Family Trainer Mat" |
| Oeka Kids | an 18-bit report (X, Y, touch, click) shifted out on $4017 D3 with the handshake on D2 | NESdev wiki "Oeka Kids tablet" |
| Konami Hyper Shot | players 1 and 2's Run and Jump on $4017 D1-D4, enabled by $4016 D1 / D2 | NESdev wiki "Konami Hyper Shot" |
| Exciting Boxing | two groups of four sensors on $4017 D1-D4, chosen by $4016 D1 | NESdev wiki "Exciting Boxing Punching Bag" |
| Party Tap | three reads of three buttons, then the 14h detection value | NESdev wiki "Party Tap" (polarity unverified) |
| Pachinko controller | a 16-bit report on $4016 D1: the pad, then the lever's 7 bits inverted | NESdev wiki "Coconuts Pachinko Controller" |

Not built, for want of a public description of the protocol: the Master System's Sports Pad, the Mega Drive's XE-1 AP and
Sega Activator, the Famicom's Top Rider.

Not verified on real hardware or a real game: the Super NES mouse's normal and fast sensitivity curves, the Justifier's latch
offsets on both consoles, the guns' brightness thresholds, the PC Engine mouse's sign, the PlayStation multitap's long reply
for DualShock pads (each socket answers as a digital pad).

## Arcade panel (JAMMA)

The arcade layout for arcade cores, used now by the NES Vs. System and ready for arcade cores: up to four players, each
with an 8-way stick (with **4-way joystick (arcade)** on in Settings > Input, the apps pass it through a 4-way restrictor
before the frame is made, for games built for a 4-way stick: a direction joining a held one takes over), six buttons (the
CPS kick harness) and Start; per player a spinner (the mouse's X), a trackball (the mouse) and three axes (an analog
stick's X and Y and a pedal: the pad's left stick and right trigger, or keys at the paddle speed); Coin 1-4, Service, Test and Tilt;
DIP switches as the game's settings (the Vs. System's are in Emulation > NES > Vs. System DIP switches). The Vs. System
uses Coin 1, Coin 2 and Service; its sticks are not restricted.

| Switch | Desktop default | Note |
|---|---|---|
| Coin 1 | F2 | held while the key is down |
| Coin 2 | F3 | |
| Coin 3 | Shift+F2 | |
| Coin 4 | Shift+F3 | |
| Service | F4 | |
| Test | Shift+F4 | |
| Tilt | (none) | |
| Start, player 1-4 | the player's Start | |

MAME's defaults (5 / 6 for coins, 1 / 2 for Start, 9 for Service, F2 for Test) clash with BeamRacer's hotkeys (the digits
pick save-state slots, F1 is Help), so the coins keep the Vs. System's keys. The coins and the Service switch travel in the
input frame, so movies, netplay and rewind replay them. The PlayChoice-10 has no coin input here: its Z80 menu side is not
emulated.

## Jissen Mahjong controller

The Famicom mahjong controller of the two *Ide Yousuke Meijin no Jissen Mahjong* games: 14 tile buttons (A-N, one per tile in
the hand, A at the left), Select, Start and the calls Kan, Pon, Chii, Riichi and Ron. Plug it in with Input > Expansion port
(Famicom) > Jissen Mahjong controller (Android: ☰ > Input > Expansion port > Jissen Mahjong), or let **Choose devices by the
game** do it from the header. While it is plugged in, player 1's bindings drive it instead of controller 1. Bind its buttons
under **Console: Jissen Mahjong controller (Famicom)** in the Controllers dialog (Android: the **Jissen Mahjong** chip on the
Buttons tab). Desktop keyboard defaults (profile 1): the tiles on the letter keys A-N, except tile M on O (M is the microphone);
Kan Q, Pon W, Chii T, Riichi R, Ron U; Select and Start as for the NES. The buttons are read in the order the NESdev wiki lists them; the games start
with Start (unverified: that tile A is the leftmost tile in every hand).

## Datach barcodes

The Bandai Datach Joint ROM System (mapper 157) has a barcode reader: its games ask you to swipe a card's barcode. Input >
**Datach barcode…** (desktop and cross-platform; Android: ☰ > Input > **Datach barcode…**) opens a window that stays open while
the game runs: type the number printed under the bars (13 or 8 digits; with 12 or 7 the check digit is added), or pick one you
swiped before, or press **Made-up number**, then **Swipe** when the game asks for a card. The window says "Barcode
<number> swiped." or why not (a wrong check digit, the wrong length, no Datach game, netplay). The item is greyed out unless a
Datach game runs. Scripts swipe with [`barcode.swipe`](../lua/reference.md#barcode). Swipes are not recorded in movies or sent
in netplay (they are refused during netplay). While a Power Pad is plugged in, the digit keys and Q-R / A-F go to the mat, not to hotkeys.

## Computer keyboards

The VIC-20, the C64, the MSX and the FM Towns have a keyboard (the FM Towns' is the JIS layout). The keys the machine sees travel with the frame's input, so movies,
netplay, rewind and run-ahead carry them like the joystick.

Desktop:

- Without capture, PC keys that no pad or hotkey uses reach the machine by position (the key in the same place on the
  machine's keyboard).
- **Input > Keyboard capture** (or **Scroll Lock**) sends every key to the machine. The status bar shows **KEYBOARD** while it is
  on, and Scroll Lock gives the keys back. The Input Method Editor is turned off while capture is positional.
- FM Towns: with **Emulation > FM Towns > Mouse in pad port 2** on, capture also takes the mouse: the pointer is hidden and
  held in the picture, and its movement and buttons go to the Towns mouse.
- **Input > Type characters (symbolic keyboard)**: while capturing, a typed character is typed with the machine's own keys
  (`"` is Shift+2 on a C64) instead of the key in the same place. Arrows, function keys and Return stay positional.
- **Input > Paste text into the machine** (Ctrl+Shift+V) types the clipboard's text one key at a time, slowly enough for the
  firmware's keyboard scan. **Input > Stop typing** cancels it.
- The Controllers dialog has a **Keyboard** tab while a computer runs: a drawing of the machine's keyboard; click a key, then
  press the PC key for it. The map is kept per system.

Android:

- An on-screen keyboard drawn from the machine's layout covers the bottom of the screen. Drag the bar on its top edge to resize
  it. Shift, Ctrl and the Commodore key stay down until the next key (sticky modifiers). A tap holds a key for at least three frames, so the machine's keyboard scan sees even a quick tap.
- ☰ > **Keyboard & media**: **On-screen keyboard** (show / hide), **Paste text** (the clipboard), **Stop
  typing**. Its opacity is ☰ > **Settings…** > **Input** > **On-screen keyboard opacity**.
- FM Towns: with **Mouse in pad port 2** on (☰ > **Settings…** > **FM Towns**), a finger dragged on the picture moves the Towns mouse and a
  short tap clicks its left button; a USB or Bluetooth mouse over the picture moves it with both buttons.
- A Bluetooth or USB keyboard types by key position. Keys that a gamepad also has stay with the pad when they come from a
  gamepad.

The input display shows the keys held.

Atari 400/800/XL/XE: the keys sit where they are on the Atari keyboard; the keys the PC lacks are F2 **Option**, F3 **Select**,
F4 **Start**, F5 **Reset** (warm start), F6 **Help**, F7 **Break**, End the Atari (inverse video) key; the PC's arrow keys
give the Atari's cursor keys (Control with - = + *); < and > are on the PC's - and =, the Atari's - and = on [ and ]. The joystick is the pad: A or B is the fire button, the pad's Select and Start
press the console's SELECT and START.



- Turbo A and Turbo B press A or B repeatedly while held. Settings > **Input** > **Turbo rate**: 30, 20, 15 (default) or
  10 presses / second. The **Cycle turbo rate** hotkey (unbound by default) steps through them. On the desktop the row under
  it, **Player 1's turbo keys**, names the keys and pad buttons bound to player 1's Turbo A and Turbo B.
- **Input > Autofire / autohold (TAS)**: hold or alternate a button on every frame, per player, without holding a key.

## Android controls

### Touch

On-screen controls cover the picture's sides. They change with the system:

- NES and Game Boy: d-pad, A, B, SELECT, START; turbo buttons (☰ > **Settings…** > **Input** > **Show turbo buttons**; not on the Super
  NES, GBA or Mega Drive layouts); MIC (Famicom, if enabled); the Power Pad grid when a Power Pad is plugged in.
- Super NES: a diamond of A, B, X, Y, and L / R.
- Game Boy Advance: A, B, L, R, SELECT, START.
- Mega Drive: A, B, C, with X, Y, Z when six-button pads are on, and MODE.
- PC Engine: I, II, SELECT, RUN; with six-button pads on, two rows of three: III, II, I below and IV, V, VI above.
- Master System / Game Gear: buttons 1 and 2, and PAUSE (Master System) or START (Game Gear).
- Rewind (◀◀) and fast-forward buttons: hold, or slide up off the button to lock it on; tap again to release.
- **Touch d-pad**: 8-way (diagonals) or 4-way.
- "Touch always drives player 1, together with player 1's controller and keyboard."
- **Keep clear of camera cutout & rounded corners** moves the controls and picture away from the edges.

### Controllers and keyboards

| Button | Controller default | Keyboard default (player 1) |
|---|---|---|
| Up / Down / Left / Right | d-pad, hat or left stick | arrows or W / A / S / D |
| NES A | B or Y | X |
| NES B | A or X | Z |
| Start | Start | Enter |
| Select | Select | Shift or Space |
| Super NES X / Y | by position | V / C |
| L / R | L2 / R2 triggers | Q / E |

"L and R are on the triggers (L2 / R2): L1 / R1 are the rewind and fast-forward hotkeys. Rebind them here, or change the
hotkeys."

### Shoulder buttons on consoles without them

The NES, Game Boy, Sega 8-bit consoles, Pokémon Mini and the other consoles whose pad has no L / R leave a controller's
shoulder buttons free. Each pair can do one of three things there, set separately for L1 / R1 (LB / RB) and L2 / R2 (LT /
RT, the triggers):

| Choice | Left button | Right button |
|---|---|---|
| Nothing | | |
| Rewind / fast-forward | rewind (hold) | fast-forward (hold) |
| Load / save state | load state | save state |

- Defaults: L2 / R2 rewind / fast-forward; L1 / R1 nothing (on Android L1 / R1 already are the rewind / fast-forward
  hotkeys).
- A button keeps its own binding where it has one: a button the running console reads (the NES's turbo B on RB on the
  desktop, the Super NES's and GBA's L / R, the Mega Drive's X / Z, the PC Engine's V / VI) or a hotkey. So the roles never
  take a button away from a game.
- Save and load use the current state slot. A trigger that sends both a button and an axis saves or loads once per press.
- Desktop: **Input > Controllers, buttons & hotkeys > Hotkeys**, the two lists at the top ("LB / RB on consoles without
  them", "LT / RT on consoles without them"). Cross-platform app: the same Hotkeys tab. Android: ☰ > Input >
  **Controllers, buttons & hotkeys…** > **Hotkeys**, "L1 / R1 on consoles without L / R buttons" and "L2 / R2 (triggers) on consoles
  without L / R buttons".

### Android controller setup

☰ > Input > **Controllers, buttons & hotkeys…**. Tabs:

- **Players**: which controller and which keyboard / mouse drive each player ("Controller: any unassigned controller"),
  detection ("press any button on the controller or a key on the keyboard that should be player N"), **Swap with**,
  **Connected devices** (press buttons to see them light up), **Forget device**, **On-screen controls**: Hide when a
  controller is used, Always show, Never show (the default on a TV or a device without a touch screen; otherwise Hide when
  a controller is used), and **TV remote**: Plays as player 1 (default) or Menus only (see
  [Google TV and Android TV](tv.md#the-remote)). "Select Four Score or Famicom 4-player in Menu > Input to use players 3
  and 4."
- **Buttons**: per player and per system (NES / Game Boy, Super NES, Master System, Game Gear, Mega Drive, Virtual Boy, Pokémon Mini, Game & Watch,
  PC Engine, Jissen Mahjong). "Tap a
  binding (or +), then press the input. ✕ clears a row." **Analog dead zone (sticks and triggers)**. A "Conflicts (both
  happen)" list shows clashes.
- **Hotkeys**: see [Hotkeys](hotkeys.md#android). "Hotkeys work from every controller and keyboard." At the top, the
  shoulder buttons' roles on consoles without L / R (see [Shoulder buttons](#shoulder-buttons-on-consoles-without-them)).

A mouse on Android aims a Zapper ("the mouse aims at the pointer on the game picture and the left button fires") and moves
an Arkanoid paddle.

Next: [Hotkeys](hotkeys.md)
