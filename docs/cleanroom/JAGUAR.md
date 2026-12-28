# Atari Jaguar: clean-room provenance

The Jaguar core (`src/AtariCore/Jaguar`) was written from Atari's own documentation and from black-box observation only. No
emulator's source code was read (Virtual Jaguar, BigPEmu, MAME, Project Tempest and others), and the boot ROM was not
disassembled or copied: it was run on the core and only the I/O register writes it makes and the processor state it leaves
were recorded (see "Black-box observation" below). The 68000 is the shared `src/M68kCore` (see [MDCORE.md](MDCORE.md)).

## Sources

The documents are Atari's *Jaguar Technical Reference Manual* (revision 8, 1992-1993, and the revision 10 *Software
Reference*, released by Hasbro with the console's rights) as circulated publicly: the text of revision 8 and the
Markdown transcription of the manuals in the public `asterick/jag-docs` repository (built from Atari's documents, not from
emulators). "TRM" below is the revision 8 text.

| Part | Source |
| --- | --- |
| Memory map: DRAM at 0, the cartridge (ROM1) at 800000h-DFFFFFh, the boot ROM (ROM0) at E00000h, Tom at F00000h, Jerry at F10000h; the boot ROM throughout the space until MEMCON1 is written; MEMCON1 / MEMCON2 fields | TRM "Memory Map", "Memory Controller", MEMCON1 / MEMCON2 |
| Clocks: 26.590906 MHz NTSC, 26.593900 MHz PAL; the 68000 at half the system clock | TRM "System Clocks" |
| Video time base: HC / VC, HP (half-line period), HBB / HBE, HDB1 / HDB2 / HDE, VP (half-lines a field), VBB / VBE / VDB / VDE / VI, the VDE FFFFh advice; VMODE (VIDEN, MODE, BGEN, VARMOD, PWIDTH) | TRM "Video", the register list (F00004h-F0004Eh, F00028h) |
| Pixel formats: CRY (cyan and red nibbles, intensity byte), RGB16 (red 11-15, blue 6-10, green 0-5), RGB24 (the byte layout of a line buffer long), mixed mode (bit 0); the three CRY tables | TRM "VMODE", "LBUF", "Physical Implementation" (the red, green and blue tables, used as printed) |
| CPU interrupts: INT1 enables (bits 0-4: video, GPU, object, timer, Jerry) and clears (bits 8-12), INT2; PIT0 / PIT1 | TRM "INT1", "INT2", "PIT0", "PIT1" |
| Line buffers (A, B, the one being written; 360 longs each), CLUT (written to both copies) | TRM "LBUF", "CLUT" |
| Object Processor: the bit-mapped, scaled, GPU, branch and stop objects, every field and its bit position, the write-backs of HEIGHT / DATA / REMAINDER, OLP's word order, OBF restarting the list | TRM "Object Processor", "Object Definitions"; jag-docs `op.md` |
| Blitter: the register map, A1 / A2 flags (pitch, pixel size, Z offset, the width's six-bit float, X and Y add control, the signs, A2's mask), B_CMD bits, the LFU minterms, the data, bit and Z comparators, Gouraud intensity and Z values (integers in the pattern / source Z1 registers, fractions in source / source Z2), the I0-I3 and Z0-Z3 ports, the inner / outer counts, the Y add-control bug, status bit 0 | TRM "Blitter", "Register Description", "Blitter bugs", the Gouraud example |
| GPU and DSP: the instruction format (opcode 15-10, source 9-5, destination 4-0), all 64 instructions of each with their flags, the quick-value encodings (1-32, SHLQ as 32 - n, CMPQ signed), the delay slot after JUMP / JR, JR's offset from the next instruction, MOVEI's word order, MOVE PC, the condition codes, the interrupt sequence (the return address minus 2 on R31, IMASK, bank 0, the vector at RAM + 16n), G_FLAGS / G_CTRL / D_FLAGS / D_CTRL bits, G_HIDATA, the divider and its offset mode and remainder, the DSP's 40-bit accumulator, modulo addressing (D_MOD), MIRROR, SAT16S / SAT32S, PACK / UNPACK | TRM "Graphics Processor", "Instruction Set", "DSP", "PACK and UNPACK" |
| Jerry: the timers (prescaler and divider), J_INT (enables and clears), the serial clock and SMODE, the DAC registers (F1A148h / F1A14Ch), the wave table ROM's place and the shapes of its eight tables | TRM "Jerry", "Programmable Timers", "Synchronous Serial Interface", "Wave table ROM" |
| Jerry's UART: ASIDATA, ASICTRL / ASISTAT (TBE, RBF, the error bits, SERSIN, TXBRK), ASICLK (the clock / (N + 1) / 16 baud rate), its transmit interrupt through J_INT bit 4 | Software Reference "Asynchronous Serial interface (ComLynx and MIDI)" |
| Bus timing: the bus masters' priorities (Object Processor, DSP, CPU under interrupt, GPU, blitter, CPU), the reduced GPU / blitter priority after a CPU interrupt until INT2, DRAM page-mode cycles of two clocks and row changes of three to seven, the Object Processor's data rates (two pixels a clock unscaled at 16 bits or fewer, one scaled or at 24 bits, half for RMW), the blitter's one tick a pointer update and one to turn the bus round from a read to a write, B_CMD bit 7 ("prevents writes to the command register starting the Blitter") | Software Reference "Object Processor Performance", "Memory Controller", the bus priority list, INT2, B_CMD |
| GPU / DSP wait states: the scoreboard (a read of the register the previous instruction computes, of the flags by a conditional jump / ADDC / SUBC, of a divide's quotient), the register write-back clash (two register reads while a third is written), the divide unit's sixteen ticks | Software Reference "Register Score-Boarding", "Register Write-Back", "Divide Unit" |
| Border colour: BORD1 (red low byte, green high byte), BORD2 (blue), shown between the display window and the blanking | Software Reference BORD1 / BORD2, HDE |
| Joysticks: JOYSTICK / JOYBUTS, the row selects (port 2's in mirrored order), the button matrix, audio mute until JOYSTICK bit 8 is set, the NTSC bit | TRM "Joystick Interface"; jag-docs `controllers.md` |
| EEPROM: a 93C46 behind Jerry's GPIO decodes | 93C46 data sheets (the serial protocol); the wiring is from observation (unverified, see below) |
| Cartridge layout: the boot ROM's signature block before the program at 802000h, the start address at 800404h | Observation of the dumps (every one of the 46 has 802000h at 404h; counts only, no bytes printed) |
| .abs programs: DRI 601Ah / 601Bh and COFF 0150h headers | The public DRI (Atari ST) and COFF format descriptions (unverified against an assembler's output) |

## Black-box observation

The boot ROM was run on the core with a watcher on the I/O space (`jagprobe --trace`, or the scratch probe used while
building) on NTSC and PAL settings:

- It writes MEMCON1 1861h then 1865h, MEMCON2 35CCh; the time base (HP 34Ch / 352h, HBB 6B1h / 6AFh, HBE 7Dh / 9Eh, HS 6CDh /
  6D5h, HVS 28Bh / 259h, VP 20Bh / 26Fh, VBB 1F4h / 258h, VBE 18h / 22h, VS 205h / 26Ah, VEB 1FFh / 265h, VEE 6), then for
  the cartridge HEQ 30Eh, HDB1 / HDB2 CBh, HDE 681h, VDB 26h, VDE 206h, VI 207h, BG / BORD1 / BORD2 0, VMODE 6C1h, OLP
  1000h, JOYSTICK 8107h, the Jerry timers off and the interrupt enables 0.
- It starts the cartridge at the long at 800404h (802000h in every dump) with the 68000 in supervisor mode, SR 2000h, A7
  4000h, the GPU and DSP stopped; about 150-180 frames after power-on (its logo).
- Games then write the 68000 vector at 100h (vector 64) and enable INT1's sources: so Tom's interrupt is taken through
  vector 64. The level (2) is BeamRacer's choice: any level from 1 to 6 behaves the same while games run with SR 2000h
  (unverified).

`JaguarBoot.cs` reproduces that state (the built-in boot); with the boot ROM installed the real one runs.

## Unverified (BeamRacer's choices where the documents say nothing)

- The 68000 interrupt level (2) and that Tom answers the acknowledge with vector 64.
- The wave table ROM's values (the manual gives the shapes only; BeamRacer computes its own).
- MMULT's element order (register pairs high word first, RAM elements the low word of each long).
- Division by zero (quotient FFFFFFFFh), NORMI and MTOI edge cases, shifts by 32 or more.
- A RISC interrupt request while its enable is off is dropped, not latched.
- Which line buffer a GPU write to F01800h goes to while the Object Processor is between lines; the RGB24 background clear.
- The blitter's I0-I3 / Z0-Z3 lane order (I0 = the leftmost pixel of a phrase), collision stops, phrase-mode edge pixels (left
  as they were), timing: a blit's writes are done when B_CMD is written, and B_CMD's idle bit reads 0 until its time (above)
  has passed (games that start blits back to back, such as Fight for Life, wait on it).
- The Object Processor runs on every half-line pair from VDB to VDE, VDE FFFFh meaning to the end of the field (the manual's
  advice), so the vertical blank's lines run it too: Atari Karts puts its GPU object there. Lines are shown from VDB to
  the lesser of VBB and VDE.
- The +8000h copy of Tom's and Jerry's internal space (the manual's 32-bit path for the RISC RAM) answers reads as well as
  writes: Alien vs Predator and Double Dragon V copy GPU code there with the blitter at 8 bits a pixel, which reads the
  phrase back before it writes.
- A GPU object runs the GPU until it writes OBF, at most to the end of the line.
- The EEPROM wiring on GPIO0 / GPIO1 and JOYSTICK bit 0.
- Port 2's data lines in the same order as port 1's.
- The picture: the 4:3 screen shows 1424 clocks of the line centred on its middle (356 four-clock pixels; the boot ROM's own
  320-pixel window is centred there), the same on PAL; each line at its own PWIDTH; interlace (fields are drawn the same).
- The UART with nothing connected: TBE clear for one character time (11 bits) after a write, the receive line idle high.
- The cartridge answers across the 6 MB window with the image's size rounded up to a power of two (a 2 MB cartridge repeats
  at A00000h and C00000h): Flip Out! reads its own data 2 MB higher.
- Bus timing: a DRAM row change costs five clocks (the manual's three to seven); the Object Processor runs at the start of the
  line rather than at HDB; the 68000, which comes last, is held for the Object Processor's time and (unless it is under
  interrupt) for a blit's; a GPU or DSP access outside its local bus waits for the Object Processor and delays a blit by its
  DRAM cycle (two clocks; the access's six clocks are BeamRacer's estimate); a blit's time is two clocks a memory cycle, one
  to turn round after reading, one a pointer update and five a row. The 68000 is held only for the Object Processor's memory
  reads, not for the time it waits on the line buffer. Checkered Flag is sensitive to these: its GPU unpacker, started at a
  different point, writes over the exception vectors (seen with the blit time at exactly two clocks a cycle and no turnaround).

## Contradictions found in the documents

- The CRY bit layout: the Markdown transcription's colour page puts the intensity in the wrong byte; TRM revision 8 (LBUF,
  PACK / UNPACK, "Physical Implementation") has the colour in the upper byte and the intensity in the lower, which games
  confirm (the boot logo's red comes out right).
- The transcription's CRY tables differ from revision 8's in places (a value in the green table's second row; the blue table's
  middle rows garbled); BeamRacer uses revision 8's.
- TRM's appendix "Blitter Gouraud Z and Intensity ports" says the source data holds the intensity integers and the pattern data
  the fractions; the register descriptions and the Gouraud example in the same manual say the opposite (pattern = integers and
  colour, source = fractions). BeamRacer follows the register descriptions.

- B_IINC: the register description wants its top byte zero, the Gouraud example writes FFA9B66C. Games (Doom, Alien vs
  Predator) write negative increments as signed 8.16 in the low 24 bits (00E84000h = -23.75) with the top byte zero;
  BeamRacer takes bit 23 as the sign. Seen by logging the blitter's registers as the games start their blits.

These are recorded in [errata.md](../site/errata.md).
