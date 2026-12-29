# Commodore 64 VIC-II (`src/CommodoreCore/VicII*.cs`): sources

Written from public documentation only. No emulator's source code was read (VICE, Frodo, Hoxs64, CCS64, MAME, Denise, micro64
or any other), and no Commodore ROM was read.

| Source | Used for |
|---|---|
| Christian Bauer, "The MOS 6567/6569 video controller (VIC-II) and its application in the Commodore 64" (1996), <https://www.zimmers.net/cbmpics/cbm/c64/vic-ii.txt> | Everything about the chip's behaviour: the register map and the bits that read 1 (3.2), display window and border positions, lines / cycles / first X coordinate / visible area of each chip (3.4), Bad Line Condition (3.5), the X coordinates and the per-cycle access diagrams of the 6569, 6567R56A and 6567R8 (3.6), the display / idle states and VC / VCBASE / RC / VMLI rules (3.7.1, 3.7.2), the address and colour scheme of every graphics mode including the invalid ones and the idle state (3.7.3), sprite DMA / MC / MCBASE / expansion flip-flop rules, sprite data format, priority and collisions (3.8), the border flip-flops and their comparison values (3.9), DEN (3.10), the light pen (3.11), the interrupt register semantics and the raster compare cycle (3.12), DRAM refresh addresses (3.13), the border, FLD / FLI / linecrunch / DMA-delay effects (3.14), BA / AEC take-over (2.4.3) and the open-bus behaviour (4) |
| Philip "Pepto" Timmermann, "Calculating the colors of the VIC-II" (2001), <https://www.pepto.de/projects/colorvic/2001/> | The 16 palette colours (`VicII.Palette`) |
| Commodore 64 Programmer's Reference Guide, chapter 3 (sprites) and appendix N (6566/6567 data sheet) | Sprite coordinate conventions (X 24 / Y 50 at the top left of the display window), register names |

## Decisions where the sources are silent

- **Numbering.** Cycles count from 1 as in Bauer's diagrams; a line starts with the raster interrupt. Line 0 steps RASTER and
  compares it in cycle 2 (Bauer 3.6.3).
- **Raster interrupt.** Flagged when RASTER becomes equal to the compare line, either because RASTER stepped or because the CPU
  wrote $D011 / $D012; a match lasting the whole line flags once.
- **Picture position.** Cycle N shows the pixels between the X counter at the start of cycle N-1 and at the start of cycle N
  (8 pixels; none in the 6567R8's held cycle). A register write in cycle N counts from cycle N+1. With this, the graphics
  fetched in cycle 16 appear at X $18 (Bauer's "Graph." line) and the side border opens only when CSEL is cleared in cycle 56
  and stays shut only when it is set in cycle 17, as Bauer 3.14.1 states; `viciitest` checks both.
- **XSCROLL.** The sequencer loads the g-access byte where X mod 8 equals XSCROLL (so XSCROLL 0-3 uses the byte fetched one
  cycle earlier, 4-7 the one two cycles earlier). Before the first and after the last load of a line the shift register is
  empty and shows background colour 0 (black in the invalid modes).
- **6567 timing.** Bauer gives the internal events (MC load, display start, RC / VCBASE update, "cycle 58") for the 6569 only.
  On the 6567s they are placed with sprite 0's pointer fetch (cycle 59 on the R56A, 60 on the R8), where the 6569 has them.
  The vertical border's once-a-line check is in the last cycle of the line. The 6567R8 has 65 cycles but 512 X positions:
  the X counter holds for one cycle in the horizontal blank (cycle 64), where Bauer's R8 diagram repeats $18C.
- **The three cycles after BA falls mid-line** (DMA delay, FLI): the c-access reads FFh as the character and the low nibble of
  `VicII.CpuData` (the CPU's data bus, which the machine may keep current) as the colour (Bauer 3.14.6). Sprite s-accesses
  in Φ2 without the bus read FFh as well.
- **The CPU's held read.** Bauer 2.4.3: the 6510's "p" accesses after BA falls are "only performed if they are write
  accesses". The read the CPU is held on is not performed until RDY is high again, so the held cycles (with AEC still high,
  the processor's address on the bus) clear nothing a read clears (CIA ICR, the collision registers); only the last read
  counts. Before this the held cycles performed the read: a loop polling DC0Dh with the screen on lost a FLAG edge that fell
  just before one (Silent Service's tape loader, one edge in 4,000; `cbmtest`: "a loop polling DC0Dh with the screen on sees
  every FLAG edge of the tape").
- **The last sprite line.** Read literally, rule 8 turns a sprite's display off in cycle 16 of the line that should show its
  21st line, before the beam reaches most X positions. The sprite is 21 lines tall on the machine, so here a line of sprite
  data fetched (its third s-access) while the display is on is shown at the next X match, and dropped at that sprite's next
  pointer fetch if the beam never reached its X. Recorded in `docs/site/errata.md` ("Commodore 64 VIC-II: the last line of a
  sprite").
- **Light pen.** LPX is the X counter at the end of the cycle of the edge, halved (Bauer's example: cycle 20 gives $1E). One
  edge per frame; the trigger is released at the start of vertical blanking.
- **Frame buffer areas.** Full = Bauer's unblanked area (6569: X $1E0-$17B, lines 16-299, 404 x 284; 6567R56A: X $1E8-$183,
  lines 41-12, 412 x 234; 6567R8: X $1E8-$18B, 420 x 235). Normal = 384 pixels (32 either side of the display window), 272
  lines on PAL (16-287), all unblanked lines on NTSC. Cropped = the 320 x 200 display window. A picture is complete (FrameReady)
  at the first vblank line (300 PAL, 13 NTSC).
- **Not modelled.** Sprite crunching (changing MxYE in cycle 15), the 6566's RES bit, the grey dots of the 8565 / 8562 when a
  colour register is written, and the colour RAM's open upper nibble (the machine's business).
