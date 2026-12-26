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
- **The SM510's LB**: the table prints BL3, BL2 <- x(I3) (+) x(I2) with a circled plus. Read as XOR (the core's first
  reading), LB 4Ch-4Fh load word 3; read as OR, word F (BM1, BM0 <- I1, I0 and BM2 unchanged either way). The core uses OR,
  so LB reaches words 0, D, E, F. Evidence, from the games' code:
  - Turtle Bridge's ACL routine clears file 7 with LBL 7F and a "LAX 0, EXCD, T back" loop that runs down to word 0, then
    clears the other files with the same loop started by LB 4Eh (and EXC's BM changes). With XOR it clears words 0-3 of
    each file only, display file 6 included, while file 7 is cleared whole; with OR every file is cleared whole.
  - With XOR, Turtle Bridge, Oil Panic and Rain Shower never start a game: Game A and Game B do nothing (no sound, the
    lit set stays among the same segments). Turtle Bridge's game code is gated on a word (file 1, word C) that only the
    unreached code writes. With OR, all three start from Game A / Game B with sound, their figures move, and the five
    other SM510 games (whose loops start at words 0, D or E, where both readings agree) still play.
  - The SM-5A's LB (below) needs the same OR to reach its display words.
  The circled plus is therefore taken as inclusive OR here (a correction proposal is in `docs/site/errata.md`).
  TF1 / TF4 test the divider's last and fourth-from-last stages (the SM500 book's f1..f4 numbering, where DTA puts f1..f4
  into Acc3..Acc0).
- **The SM510's buzzer**: the games toggle R1 and R2 themselves, a few cycles apart, at audio rate; the core outputs their sum
  (Fig. 6: both outputs = full volume) rather than a 4 kHz carrier.
- **The SM-5A** (no instruction table published): the SM500's table is used, with the subroutine call (TRS without SSR)
  landing in field 1, page 0 (the games' RAM-clear routine is only there), 02h as SBM (it always comes right before a memory
  instruction, and the RAM has a fifth file), 6Bh as ROT, INCB / EXCI skipping at BL = 7 tested before the step (as DECB
  must, for the RAM clear to reach word 0), LBL loading three BM bits (operands 40h-4Ch address the fifth file), keys
  strobed by R3 / R4 being 0 (every KTA runs with R = 1011b or 0111b).
- **The SM-5A's LB**: the SM500 table gives only BL <- x(I3, I2), which for the SM-5A's 13-word files (words 0-12) would
  load words 0-3. The core loads BL3 = I3 OR I2, BL2 = 0, BL1, BL0 = I3, I2: words 0, 9, 10, 11 (the SM510's OR rule cut to
  13 words). Evidence:
  - In all four SM-5A programs, LBL operands address every word of files 0-3 except 0, 9, 10 and 11: those are the words
    left to LB.
  - The display routines of Mickey Mouse ~ Egg (LB 45h) and Chef (LB 49h) step BL and shift one column into W' per step.
    Starting from word 9 or 10 they shift exactly W's 9 columns; starting from word 1 or 2 they shift 11-17 columns into a
    9-bit register, so the first columns (Mickey's figure among them) are pushed out before TW:
    the reported symptom (Mickey never lit, every H2 output changing while a direction is held).
  - With the old reading no key gave sound in Mickey; with this one the games start, and Parachute no longer needs a key
    "held" through ACL (below).
- **The SM-5A segment decoder's split**: the SM500 book's Fig. 4 shows one digit over output lines O1-O4 of a column and
  both commons: line 1 is b on H1 and the point on H2, line 2 a / f, line 3 g / e, line 4 c / d. The games' display routine
  runs COMCN, fills W' and copies it to W (shown on H1), then COMCN again and fills W' (H2), so CN = 1 gives the H1 half
  (b, a, g, c on lines 1-4) and CN = 0 the H2 half (m', f, e, d). (The core's first split, CN = 0: b, a, f, g, was its own
  guess.)
- **Button wiring** (`GwKeyMap`, all inferred by trying): which matrix position each button of a unit closes is not public
  (an SM-5A LCD game example with Left on R3 / K1, Right on R3 / K4 and the clock and game keys on R4 was noted from the 1986
  data book, but its page was not recorded: unverified). Each position
  was pressed on the running game program, after the LB corrections above:
  - the line that switches to the clock is Time (SM510 S2 K1, Donkey Kong and Green House S3 K1, SM-5A R4 K1);
  - two lines start a game with sound (K2, K3 of that strobe). The K2 game steps faster at the start (Mickey Mouse ~ Egg
    every 23 frames against 30, Octopus 12 against 14, Green House 47 against 99), so K2 is taken as Game B and K3 as
    Game A (Game B being the faster game; unverified against a unit). K4 shows a still clock-like picture and is taken as
    Alarm;
  - movement: the lines whose presses move a figure that stays moved. SM510: S1 K1 / K2 (Lifeboat, Squish, Tropical Fish),
    S1 K4 / K2 (Turtle Bridge: K1, K2 and K3 all walk the hero right and K4 walks him left, found while making its map,
    GWARTWORK.md), S1 K1 / K4 (Oil Panic), S1 K3 / K4 (Rain Shower), S2 (Donkey Kong, Green House; Donkey Kong's S1 K4
    also changes the picture and is taken as its jump; Donkey Kong reads S2 together with S4 and S8, and its Mario walks only
    after a jump, on S2 K1 alone: open, GWARTWORK.md). Lifeboat's S1 K1 / K2 move a boat on each of its two screens together
    (its map, GWARTWORK.md). SM-5A: R3 K1 / K4 (Mickey Mouse ~ Egg, whose four positions answer
    K1-K4), R3 K3 / K4 (Chef), beta and R3 K4 (Octopus), beta and alpha (Parachute: R3 K4 lights its alarm figures, and alpha
    moves the boat back the other way, found while making its map, GWARTWORK.md). Which of a pair is left and which is right is a guess;
  - Action: Donkey Kong's S1 K4 (a press makes the figure rise and come back: its jump); Green House's BA (a BA press
    changes the picture, S1 K4 does nothing); the other SM510 games keep BA. Chef, Octopus and Parachute have none: beta,
    their Action line before, is Left on Octopus and Parachute and does nothing on Chef; Mickey Mouse ~ Egg keeps beta.
  - Old movies and input recordings of these games replay the other mode or other moves, since Game A / Game B and some
    movement lines moved.
- **SM510 BP after ACL**: the book gives the display condition (BP = 1 and BC = 0) but not BP's value after ACL. Donkey
  Kong, Lifeboat and Tropical Fish never run ATBP, and the other SM510 games only ever write 1, so the core leaves BP = 1
  after ACL.
- **Parachute after ACL**: with the SM-5A's old LB reading, Parachute stayed in its all-segments loop unless K read 1 at
  its first key read, and the core set K1 for that read. With the LB correction it goes on to the clock and the games with
  no key, so the workaround is gone (`GwCpu.AclKeys` stays, always 0, so saved states keep their layout).

## The picture

No public non-artwork description places any game's segments, so no per-game layout exists in this core. The picture is a
generic grid of all common x segment outputs (288 x 152): one cell per segment, a different procedural shape per common,
dark grey on a light grey-green, darkness = the share of the frame the segment was driven. Frame rate 64 Hz, the SM510 data
book's LCD frame frequency.

A game with an artwork map (`src/NesCore/Resources/GwArt`) shows the unit's own pictures from the user's .mgw file instead;
the format, the maps and how they were worked out are in [GWARTWORK.md](GWARTWORK.md).

## What each part is based on

| Part | Source |
|---|---|
| `GwCpu.cs` | both data books (registers, divider, gamma, ACL and restart addresses); polynomial counter from the games |
| `GwCpu.Sm510.cs` | 1990 data book, SM510 instruction table and figures |
| `GwCpu.Sm5a.cs` | 1990 data book SM500 table, 1986 data book SM-5A sheet, the inferences above |
| `Gw.Display.cs` | this project's own generic grid |
| `GwBuzzer.cs`, `Gw.cs` | SM510 buzzer text and Fig. 6; this project's `IConsoleCore` (docs/ARCHITECTURE.md) |
| `GwKeyMap.cs` | the key-press observations above (inferred by trying) |
| `Gw.Core.cs` | this project's `IConsoleCore` (docs/ARCHITECTURE.md), as VbCore |
