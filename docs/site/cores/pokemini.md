# Pokémon Mini core

The Pokémon Mini is `PmCore.Pm` (`src/PmCore`): the Minx CPU (an Epson S1C88), the PRC that draws the picture, the LCD
controller, the timers, the sound, the EEPROM and a built-in BIOS, written from public documents only. Sources and
provenance: [`docs/cleanroom/PMCORE.md`](../../cleanroom/PMCORE.md). General method: [`../how-we-build-cores.md`](../how-we-build-cores.md).

![Pokémon Mini core: the Minx CPU on a 24-bit bus with the BIOS, RAM, cartridge, PRC, LCD controller and the registers (timers, interrupts, sound, I/O port, keys)](../img/diagrams/core-pokemini.png)

Diagram source: [`diagrams/core-pokemini.txt`](../diagrams/core-pokemini.txt), drawn from `src/PmCore/Pm*.cs`, `Minx*.cs`,
`PmBios.cs`, `PmBuiltInBios.cs` and `PmInputLayout.cs`.

## At a glance

| Part | Class | Notes |
|---|---|---|
| CPU | `Minx` (`Minx*.cs`) | Epson S1C88 core in its maximum mode, 4 MHz |
| Bus | `Pm.Memory.cs` | 24 bits: BIOS 000000h-000FFFh, RAM 001000h-001FFFh, registers 002000h-0020FFh, the cartridge from 002100h |
| Video | `Pm.Prc.cs`, `Pm.Lcd.cs` | the PRC renders the map and sprites (holding the CPU off the bus) and copies the frame to the LCD controller, an SED1565-like chip at 20FEh / 20FFh showing 96 x 64; the picture averages the last 6 frames |
| Timers, interrupts | `Pm.Timers.cs`, `Pm.Irq.cs` | three general timers, the 256 Hz timer, the second counter; the interrupt controller with priorities |
| Sound | `Pm.Audio.cs` | one square wave from timer 3, at the volume AUD_VOL sets (0, 50 % or 100 %) |
| I/O port | `Pm.Eeprom.cs` | the EEPROM (saves), the rumble motor, the IR port (no partner) |
| Keys | `Pm.Input.cs`, `PmInputLayout.cs` | A, B, C, the d-pad, Power; the input frame's Shake bit is one shake of the shock sensor |
| Firmware | `PmBuiltInBios.cs`, `PmBios.cs` | BeamRacer's own 4 KB BIOS, or the user's original (`bios.min`); `IBiosCore` carries its identity in states, movies and netplay |

## Viewers

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `Pm.Inspect.cs`: map and sprite tiles, the 24 sprites, the map with its scroll and the frame buffer, the shades and the square channel. They read the console without side effects, a debug mute changes only what is mixed, and none of it is in the save state; `NesTest inspecttest` checks it, and that the main layer, the sprites and the palettes hold what the core drew.

## Layer switches

None: the PRC renders the map and sprites into RAM the game reads, and the LCD controller's memory is state, so a hidden layer would change the game.
