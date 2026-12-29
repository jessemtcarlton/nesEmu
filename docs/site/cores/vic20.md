# Commodore VIC-20 core

The VIC-20 is `CommodoreCore.Vic20` (`src/CommodoreCore/Vic20.cs`) on the machine it shares with the C64 (`CbmMachine`). The
CPU, the keyboard layer, the datasette, the 1541 drive, the media bay, the firmware design, the states and the tests are
described on the [C64 page](c64.md). Sources: [`docs/cleanroom/COMMODORE.md`](../../cleanroom/COMMODORE.md). Compatibility:
[`../compat/vic20.md`](../compat/vic20.md).

![VIC-20 core: the 6502 and firmware on the bus with RAM and expansions, the VIC chip, two VIAs and the cartridge; datasette and serial bus as on the C64](../img/diagrams/core-vic20.png)

Diagram source: [`diagrams/core-vic20.txt`](../diagrams/core-vic20.txt); the code it was drawn from is listed under the picture.

## At a glance

| Part | Class | Notes |
|---|---|---|
| CPU | `Mos6502Core` (6502) | cycle by cycle, one bus access per Φ2 cycle |
| Video and sound | `Vic6560` (`Vic6560*.cs`) | 6560 (NTSC: 1,022,727 Hz, 65 cycles x 261 lines) and 6561 (PAL: 1,108,405 Hz, 71 x 312); three tone voices, noise, volume |
| I/O | two `Via6522` | VIA 1 at 9110h (joystick, RESTORE NMI, serial bus, tape sense), VIA 2 at 9120h (keyboard matrix, joystick right, tape read on CA1) |
| Memory | `Vic20.cs` | 5 KB RAM, expansions of 3 KB (0400h) and blocks 1, 2, 3 and 5 (8 KB each) |
| Cartridges | `Vic20.cs` | raw ROMs named by address (.a0 .b0 .20 .40 .60 .70), VIC-20 .crt, .prg |

## Memory expansion

**VIC-20 memory** (Auto, None, 3 KB, 8 KB, 16 KB, 24 KB, 32 KB with BLK5). Auto picks the expansion that the cartridge or
program needs from its load address and size. Block 5 (A000h) is RAM only when no cartridge is there. A 16 KB dump of a
two-chip cartridge is split: the first half goes to its own address, the second to A000h (when the first half would run
past 8000h, or the second half holds the A0CBM autostart signature). The screen and colour RAM move as on the machine: an
unexpanded or 3 KB machine has its screen at 1E00h, an 8 KB or larger one at 1000h.

## Keyboard

The 64-key matrix on VIA 2: columns are port B (9120h), rows are port A (9121h), as in the Programmer's Reference Guide. Plus
RESTORE on VIA 1's CA1 (NMI). The firmware's key number in CBh is drive line (port B bit) * 8 + sense line (port A bit), as
the original KERNAL gives it (A = 11h).

## Firmware

The built-in KERNAL uses the VIC-20's entry addresses. Its jump table starts at FF8Ah: CINT, IOINIT and RAMTAS (FF81h-FF87h)
exist only on the C64. The routines that cartridges call behind the table have their documented addresses (RAMTAS FD8Dh,
RESTOR FD52h, IOINIT FDF9h, CINT E518h, clear screen E55Fh), plus the VIC set-up at E5C3h and the colour pointer at EAB2h,
whose effects were taken from the original KERNAL run as a black box (see the clean-room notes). The power-on screen is the
documented white with a cyan border and blue text. Disk programs load relocated (`LOAD"*",8`) at the start of BASIC.

## Viewers

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `Vic20.Inspect.cs` and `Vic6560.Inspect.cs`: the character set as hi-res and multicolour, the screen as the VIC's registers lay it out, the colours and the four sound channels (the VIC has no sprites). They read the console without side effects, a debug mute changes only what is mixed, and none of it is in the save state; `NesTest inspecttest` checks it, and that the main layer, the sprites and the palettes hold what the core drew.

## Layer switches

View > Layers: the characters (`Vic6560.View.cs`); hidden, the screen shows the background colour.

## Known gaps

- The 6560's interlace bit, open bus at 9100h-910Fh and light-pen timing beyond the latch are not modelled.
- Keyboard ghosting is not modelled.
- Programs that run code inside the original BASIC ROM, call the original KERNAL's internal routines or read ROM bytes need the
  original ROMs (VIC Graph, Titan, Space Snake, Predator, Space Ric-O-Shay; see the clean-room notes).
- Whether the VIAs answer at 9200h-93FFh is open: the core selects them anywhere in 9100h-93FFh, and Defender's random stars then
  hit VIA 1 (see the clean-room notes).
