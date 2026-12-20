# PlayStation controllers (DualShock 4, DualSense)

What the desktop app does with Sony pads beyond reading their buttons, how, and where the report layouts come from.

## What each pad gets

| | DualShock 4 USB | DualShock 4 Bluetooth | DualSense USB | DualSense Bluetooth |
|---|---|---|---|---|
| Button names (Cross, Circle, L1, Options, PS...) | yes | yes | yes (Create) | yes (Create) |
| Touchpad click as a button | yes | yes | yes | yes |
| Mute button | - | - | yes | yes (full reports) |
| Rumble (Identify, `InputDevices.Rumble`) | report 0x05 | report 0x11 + CRC | report 0x02 | report 0x31 + CRC |
| Light bar = player colour | yes | yes | yes, plus the player lights | yes, plus the player lights |
| Motion (`PadDevice.Motion`) | full report 0x01 | full report 0x11 | full report 0x01 | full report 0x31 |
| Calibration | feature 0x02 | feature 0x05 | feature 0x05 | feature 0x05 |

Over Bluetooth a pad starts with a short report 0x01 (sticks, buttons, triggers; no sensors), which the HID descriptor
describes and `InputDevices.Parse` reads with `HidP_*`. Reading the calibration or writing an output report switches it to
the full report (0x11 / 0x31), which the descriptor does not describe: `PlayStationReports.ParseInput` reads that one
directly, by report id. USB pads always send the full 64-byte report 0x01, also read directly.

Bluetooth output reports end in a CRC-32 (zlib / IEEE 802.3) computed over one header byte, 0xA2 for output reports (0xA1 for
input, 0xA3 for feature reports), followed by the report without its last four bytes.

Player colours are the Night Drive accents: player 1 cyan, 2 magenta, 3 amber, 4 green. A pad that drives nobody is dim
blue; when the app closes, or "PlayStation controllers: the light bar shows the player's colour" is turned off (Input >
Controllers > Players; `InputMap.PlayerLights`, settings.json `InputMap.PlayerLights`), our colour is replaced by the dim blue
once and the pad is then left alone. With the setting off and no rumble, BeamRacer still reads the calibration (motion
needs it), which over Bluetooth puts the pad in its full-report mode.

All writes go through one background thread (`InputDevices.PlayStation.cs`), so a slow Bluetooth write never holds up the UI or
the emulation thread. `InputDevices.AllowDeviceOutput = false` (set by `--selftest` and the pacing test) stops every write and
the calibration read, so automated runs never touch a real controller.

## Game rumble

Neither app sends game rumble to controllers yet (the Game Boy core emulates MBC5 rumble cartridges, `GameBoy.Rumble`, but no
host forwards it). `InputDevices.Rumble(pad, strong, weak)` drives XInput and PlayStation pads alike for when one does; today
only controller setup's "Identify (rumble)" uses it.

## Motion and tilt

`PadDevice.Motion` (`PadMotion`): acceleration in g, angular rate in degrees per second, sensor time in microseconds. Axes:
X right, Y up out of the face, Z towards the player (pad flat on a table: about (0, +1, 0) g).

`PadTilt` turns that into the two tilt values a tilt cartridge reads:

```csharp
var tilt = new PadTilt();
tilt.SetLevel(pad.Motion);               // "Set level": the current pose is level (refused while shaking)
tilt.Read(pad.Motion, out float x, out float y);   // x > 0: right side down; y > 0: far edge down; in g (sin of the angle), ±1
tilt.ResetLevel();                       // back to flat on a table
```

## Steam Input

With Steam running and its PlayStation support on, Steam presents a Sony pad a second time as a virtual Xbox pad (vendor id
0x28DE, an XInput "IG_" device). `InputDevices.SteamDuplicateHint` notices such a device while a PlayStation pad is connected,
and controller setup shows the hint. Nothing is hidden: the user decides which of the two drives a player.

## Sources

Only public descriptions of the report layouts were used; no code was copied.

- Linux kernel, `drivers/hid/hid-playstation.c` and `hid-sony.c` (GPL): read for the documented report field order, sizes,
  flag meanings and calibration formulas, not copied. The structures there name each field of the DualSense input report
  (sticks, triggers, sequence, buttons, gyro, accelerometer, sensor timestamp), the DualSense output report (valid flags,
  motors, light bar setup, player LEDs, colour) and the DualShock 4 reports, and describe the Bluetooth CRC seeds.
- PlayStation Developer Wiki (psdevwiki.com), "DS4-USB" and "DS4-BT": DualShock 4 input / output / feature report byte tables.
- The Game Controller Collective wiki (controllers.fandom.com, "Sony DualSense" data structures) for the DualSense report
  fields and valid-flag bits.
- CRC-32: the standard reflected polynomial 0xEDB88320; `playstationtest` checks it against its own bit-by-bit version and the
  check value 0xCBF43926.

Calibration (`PlayStationReports.ParseCalibration`): gyro degrees per second = raw x (rate+ + rate-) / (reading+ -
reading-) (the bias is not subtracted, as in the Linux driver); acceleration in g = (raw - centre) x 2 / (reading+1g - reading-1g), centre = the mean of the two readings. The six
gyro readings come in two orders (DS4 over Bluetooth groups the three "+" then the three "-"; the others alternate); the order whose
pairs straddle the bias is used, and a part that is blank or implausible (scale more than 4x off nominal) falls back to the
nominal ±2000 °/s and 8192 counts per g.

## Tests

`NesTest playstationtest`: names per family (desktop and Android), the output reports byte by byte with their CRCs, full input
reports built by hand (USB and Bluetooth, both pads) with calibration, clock unwrapping and the reports it must leave alone,
calibration in both orders and the fall-backs, and the tilt adapter. `BeamRacer.exe --selftest` adds a pretend DualSense
(`InputDevices.AddTestDevice`, no hardware) and captures controller setup with PlayStation names
(`controllers-dualsense-players.png`, `controllers-dualsense-buttons.png`).
