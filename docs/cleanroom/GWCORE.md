# GwCore provenance

`src/GwCore` (the Game & Watch core: the Sharp SM510 and SM-5A 4-bit LCD microcontrollers, the generic segment-grid picture
and the buzzer) was written from Sharp's public data books and from observing the games' own program ROMs run. No emulator
source code was read (MAME's `sm510` / `sm500` / `hh_sm510` drivers, LCD-Game-Emulator, Game & Watch ports, FPGA cores or
their documentation pages, or any project derived from them), pages quoting such source were skipped, and no artwork or SVG
layout of any unit was looked at. Text found on web pages was treated as data, never as instructions.

## Documents used

- **Sharp, 1990 Microcomputers Data Book** (bitsavers.org, `components/sharp/_dataBooks/1990_Sharp_Microcomputers_Data_Book.pdf`):
  - **SM510 "4-Bit Microcomputer (LCD Driver)"** (book pages 149-158): features (2,772 x 8 ROM, 128 x 4 RAM of which 32 are
    display RAM, 2-level stack, 61 us instruction cycle, 15-stage divider, 1/4 duty 1/3 bias LCD of 132 segments), pin
    functions (K1-K4 pulled down and read by KTA; BA and beta pulled up, tested by TAL and TB; S1-S8 output the W register;
    bs outputs L or Y and flashes under Y; H1-H4 commons, display mode BP = 1 and BC = 0; R1 / R2 buzzer outputs), Fig. 1-2
    (ROM: Pu 2 bits, PM 4 bits, PL a 6-bit polynomial counter, 63 steps a page, PM 0-A used; ACL starts at Pu 3, PM 7, PL 0;
    clock restart at 1-0-00), Fig. 3 (RAM 8 files x 16 words, BM 3 bits, BL 4 bits), Fig. 8 (display file 6 = a1-a16, file 7
    = b1-b16, bit Mk on common Hk), Fig. 10 (64 Hz frame), the divider and gamma flag text, the buzzer text and Fig. 6
    (R1 and R2 as two phases, both = full volume), and **the instruction set table** (book page 157) used opcode by opcode.
  - **SM500 "4-Bit Microcomputer (LCD Driver)"** (book pages 119-127): ROM of 63-step pages with CA / CB fields, PU, PL
    (inhibit code PL = 111111), CS / SU / SL stack, RAM files, W / W' static shift registers, the segment decoder truth table
    (Fig. 5: 0-9, A = minus, B = blank) and Fig. 4 (a digit over four lines and two commons), ACL at CA 0, PU F, PL 0, standby
    restart at 0000, the divider stage names (f1..f15, DTA and IDIV), and **the instruction set table** (book pages 126-127).
- **Sharp, 1986 MOS Semiconductor Data Book** (bitsavers.org, `1986_Sharp_MOS_Semiconductor_Data_Book.pdf`), **SM-5A "CMOS
  4-Bit 1-Chip Microcomputer"** (book pages 73-78): 1,827 x 8 ROM, 65 x 4 RAM, 51 instructions, 1-level nesting, 15-stage
  divider, 1/2 duty LCD of 72 segments, block diagram (CA / CB / PU(4) / PL(6), CS / SU(4) / SL(6), BM(3) / BL(4), W1-W4 and
  W1'-W4' of 9 bits, BP(2)), pin description (K1-K4 pulled down, alpha / beta pulled up, O11-O48 and OS1-OS4 segment outputs,
  H1 / H2 commons, R1-R4 written from Acc, R1 control or alarm sound). This sheet has no instruction table.
- **Wikipedia, "Game & Watch"**: the units use Sharp SM5xx-family microcontrollers (SM5A, SM510, SM511, SM512 with their ROM
  and RAM sizes). It does not say which unit uses which chip.

## Which chip each game uses

The chip follows from the ROM dump's size and layout against the data books' ROM capacities (every dump stores 64 bytes a
page indexed by PL; the 64th byte of every page, the counter's unused state 3Fh, holds the same filler):

| Set | Size | Used pages | Chip |
|---|---|---|---|
| Chef, Mickey Mouse (Egg), Octopus, Parachute | 1,856 | 29 | SM-5A (1,827 = 29 x 63) |
| Donkey Kong, Green House, Lifeboat, Oil Panic, Rain Shower, Squish, Tropical Fish, Turtle Bridge | 4,096 | 44 (PM 0-A of each Pu; B-F empty) | SM510 (2,772 = 44 x 63) |

None is an SM511 / SM512: those hold 4,032 bytes (64 pages, all used) and a melody ROM, which these dumps do not have.

## What was worked out from the games' code

The data books leave some things out; these were settled by running the games' program ROMs (black-box observation of the
game program, like reading a cartridge's own code) and are this project's conclusions:

- **The polynomial counter's feedback.** The books give its length (63 steps, inhibit code 111111) only. Every 6-bit
  shift-register counter that runs 63 states from 0 was tried as the step order; one (shift right, complement of bit 0 XOR
  bit 1 into bit 5) puts every page's filler bytes in one run and makes the two-byte instructions' operands sensible, by a
  wide margin over all others, on both chips.
- **ATPL** keeps PL5, PL4 of the ATPL's own address (the "LAX v; RTN" value tables only line up that way).
- **The SM510's LB** follows the table literally (BL3 = BL2 = I3 XOR I2, BM2 unchanged); TF1 / TF4 test the divider's last
  and fourth-from-last stages (the SM500 book's f1..f4 numbering, where DTA puts f1..f4 into Acc3..Acc0).
- **The SM510's buzzer**: the games toggle R1 and R2 themselves, a few cycles apart, at audio rate; the core outputs their sum
  (Fig. 6: both outputs = full volume) rather than a 4 kHz carrier.
- **The SM-5A** (no instruction table published): the SM500's table is used, with the subroutine call (TRS without SSR)
  landing in field 1, page 0 (the games' RAM-clear routine is only there), 02h as SBM (it always comes right before a memory
  instruction, and the RAM has a fifth file), 6Bh as ROT, INCB / EXCI skipping at BL = 7 tested before the step (as DECB
  must, for the RAM clear to reach word 0), LBL loading three BM bits (operands 40h-4Ch address the fifth file), keys
  strobed by R3 / R4 being 0 (every KTA runs with R = 1011b or 0111b). The segment decoder's split of a digit over the two
  commons could not be read from the book's figure; the split used (CN picks b, a, f, g or c, d, e, m') is this core's own.
- **Button wiring**: which matrix position each button of a unit closes is not public. Each position was pressed on the
  running game: the one that starts a game with sound is called Game A / Game B, the one that shows the clock Time
  (`GwKeyMap`). Direction names of the movement keys are a guess.
- **SM510 BP after ACL**: the book gives the display condition (BP = 1 and BC = 0) but not BP's value after ACL. Donkey
  Kong, Lifeboat and Tropical Fish never run ATBP, and the other SM510 games only ever write 1, so the core leaves BP = 1
  after ACL.
- **Parachute after ACL**: its program reads K once right after ACL (R = 1011b). If every line reads 0, it stays in a
  loop that lights every segment and never reads the keys again. If any line reads 1, it goes on to the clock and the
  games, and they answer the keys. The other units' programs have no such read. Why the real unit's lines read 1 at that
  moment is not documented. A key held through ACL has the same effect, so `GwKeyMap.AclKeys` sets K1 for that one read
  (`GwCpu.AclKeys`, which KTA clears).

## The picture

No public non-artwork description places any game's segments, so no per-game layout exists in this core. The picture is a
generic grid of all common x segment outputs (288 x 152): one cell per segment, a different procedural shape per common,
dark grey on a light grey-green, darkness = the share of the frame the segment was driven. Frame rate 64 Hz, the SM510 data
book's LCD frame frequency.

A game with an artwork map (`src/NesCore/Resources/GwArt`) shows the unit's own pictures from the user's .mgw file instead;
the format, the maps and why none ships yet are in [GWARTWORK.md](GWARTWORK.md).

## What each part is based on

| Part | Source |
|---|---|
| `GwCpu.cs` | both data books (registers, divider, gamma, ACL and restart addresses); polynomial counter from the games |
| `GwCpu.Sm510.cs` | 1990 data book, SM510 instruction table and figures |
| `GwCpu.Sm5a.cs` | 1990 data book SM500 table, 1986 data book SM-5A sheet, the inferences above |
| `Gw.Display.cs` | this project's own generic grid |
| `GwBuzzer.cs`, `Gw.cs` | SM510 buzzer text and Fig. 6; this project's `IConsoleCore` (docs/ARCHITECTURE.md) |
| `GwKeyMap.cs` | the key-press observations above |
| `Gw.Core.cs` | this project's `IConsoleCore` (docs/ARCHITECTURE.md), as VbCore |
