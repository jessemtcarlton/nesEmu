# Super NES enhancement chips provenance

## DSP-1 (`src/SnesCore/SnesDsp1.cs`)

The DSP-1 is a NEC uPD77C25 signal processor running a program of Nintendo's. BeamRacer does not use that program: `SnesDsp1`
computes each command's results directly from the command's definition (high-level emulation), so the games run without a
firmware file. MIT licensed like the rest of BeamRacer.

### Documents used

- **SNES Development Manual, Book II** (Nintendo, 1993; the scanned copy on archive.org, item `SNESDevManual`, read as its
  OCR text and page images), section 3 "DSP1": the data types (angle, 1.15 fraction, integer, double integer with resolution
  1/2, 8.8), the command list with every command's parameters, results, units and equations (multiply, inverse, triangle,
  radius, range, distance, rotate, polar, attitude, objective, subjective, scalar, gyrate, parameter, raster, project, target),
  the figures of the projection geometry (base point, viewpoint, screen, azimuth and zenith angles), the register protocol
  (chapter 4) and the mapping of DR and SR on each board.
- **fullsnes** (nocash, the plain-text "SNES Cart DSP-n" chapters): the DSP mapping table per board, the status register bits,
  the command list and the list of games per chip.
- **SNESdev wiki** "DSP-1" and **sneslab.net** "DSP-1" pages: command summaries (checked against the manual).

No emulator source was read (bsnes, higan, snes9x, Mesen and others), and no DSP firmware was dumped, disassembled or run.
No firmware file was available on the test machine, so there is no black-box comparison against the real chip.

### How faithful

- The arithmetic commands follow the manual's equations: Multiply, Inverse, Triangle, Radius, Range, Distance (with the DSP-1B
  fix; the ROM-version command answers DSP-1B), Rotate, Polar, the three attitude matrices with Objective / Subjective /
  Scalar, and Gyrate. The manual does not give the chip's rounding, so a result can differ from the chip's in the last bit or
  two. Sine and cosine come from a table built with + - * / only, so results are identical on every machine (netplay, replays).
- The projection commands (Parameter, Raster, Project, Target) are given by the manual only as figures and a parameter list,
  not as equations. BeamRacer works them out from that geometry: the viewpoint sits Lfe from the base point at the zenith
  angle (0 = straight above it) on the side away from the azimuth, the screen is Les in front of it, and the ground is Z = 0
  in the game's coordinates (X to the right of the BG map, Y down it, as Target's description gives). Raster numbers and
  H / V count from the screen centre; Vva is the horizon's raster (negative above the centre), Vof 0 when the line of sight
  meets the ground; Raster's A-D are the mode 7 matrix that shows the ground plane on each raster; Project and Target are
  each other's inverses; M is Les / depth (8.8).
- The azimuth: the manual's text says "east is 0° and positive toward the north", but the games say otherwise. Super Mario
  Kart builds its per-angle mode 7 tables at power-on from Raster at Aas = 0, 100h, 200h, ... and reads them back for the
  kart's heading; with Aas 0 = looking east its track view was turned by 90° (and was a flat colour before the protocol fix
  below). Holding Right on the pad while tracing the Parameter calls shows the kart moving towards +X with Aas near 90° and
  towards +Y near 180°: Aas 0 looks up the map (-Y) and grows clockwise. With that, the track, the karts from Project and
  the course map line up (`NesTest sneschips trace` pictures).
- Raster ends when 8000h is written in place of element D (manual 5.4.2). A word written in place of A, B or C is taken as
  read, like any write while results are pending (the chip cannot tell a read from a write). Super Mario Kart and
  Pilotwings write 8000h four times after a whole line, so that one of the four lands on D; ending the command on the first
  write (as before) made the remaining bytes start a Multiply and lost the next command, which is what left Mario Kart's
  track view a flat colour. A read of D that happens to be 8000h does not end it (Pilotwings reads such values above the
  horizon and goes on).
- The chip cannot tell a read of DR from a write while it waits for a parameter (fullsnes), and bytes that are not commands
  (80h, which games write to resynchronise) leave it waiting for a command.
- Not included: the data ROM dump command (1Fh) answers zeros, because the chip's internal table is Nintendo's; the memory test
  (0Fh) reports success. Timing: results are ready at once (the chip needs some microseconds; no game is known to depend on
  waiting).

### Games

`NesTest sneschips sweep` over a No-Intro Super NES set (77 games whose header asks for a chip), 60 s each with Start / A
presses: before this change all 77 were refused; now the 16 DSP-1 games load and run (Ace o Nerae!, Ballz 3D, Battle Racers,
Bike Daisuki! Hashiriya Tamashii, Drift King Shutokou Battle '94 and 2, Final Stretch, Lock On, Michael Andretti's Indy Car
Challenge, Pilotwings, Soukou Kihei Votoms, Super Air Diver 2, Super Bases Loaded 2, Super F1 Circus Gaiden, Super Mario Kart,
Suzuka 8 Hours). Super Mario Kart's track view and course map are right since the Raster and azimuth fixes above. Pilotwings
reaches a flight with `sneschips trace --script` (Start presses only): the ground, the horizon, the runway and the glide-path
rings are drawn, but without any input the plane banks to about 34° and circles; the attitude commands (Attitude, Gyrate,
Objective, Subjective) follow the manual's equations, which do not settle which way round the attitude matrix is applied,
and this is the likely cause (open). Ace o Nerae! was on a black screen at the 60 s mark. DSP-2 (Dungeon Master), DSP-3 (SD Gundam GX) and DSP-4 (Top Gear 3000) are
told apart by title (the header does not distinguish them); the DSP-2 runs (below), the DSP-3 and DSP-4 are refused with a
message naming the chip.

## Cx4 (`src/SnesCore/SnesCx4.cs`)

The Cx4 is a Hitachi HG51B169, a 24-bit processor that Capcom programmed through the game ROM: Mega Man X2 and X3 keep the
chip's programs (wireframes, sprite scaling and rotation) in their own ROM and start them through I/O ports. `SnesCx4`
interprets the instruction set (low-level emulation of the processor, not of any routine), so the only part of the chip that
is not the games' own is its 3 KiB data ROM of tables, and that is rebuilt from formulas.

### Documents used

- **fullsnes** (nocash), "SNES Cart Capcom CX4" and its "I/O Ports", "Opcodes" and "Functions" chapters: the memory map
  (data RAM 6000-6BFF, ports 7F40-7FAF), DMA, program base and page, the start-by-writing-the-PC rule, the busy bit, the
  registers (A, MH:ML, ext_ptr/ext_dta, ram_ptr/ram_dta, rom_dta, P, R0-R15), the opcode table with operand selectors and
  constants, the flags, and the data ROM's formulas (800000h/N, 100000h*sqrt(N), 1000000h*sin, 800000h/90°*asin(N/128),
  10000h*tan, 1000000h*cos, 128 steps per quarter turn).
- **superfamicom.org wiki**, "Cx4" page and the "Cx4 opcode matrix": the matrix names the A0/A4 group XNOR and the 48/4C
  group a compare; the Cx4 page lists the games' function numbers (the "Functions" list). The Cx4 page also carries
  pseudo-code for some of the games' routines; it was not needed and nothing from it is in `SnesCx4` (the chip runs the
  games' own code).

No emulator source was read and no Cx4 data ROM was copied. The user has a dump of the chip's data ROM; it was used only for
an aggregate comparison (`NesTest sneschips cx4rom <file>`, which prints counts and the largest difference per table and
nothing of the file): all 1024 entries of the table built from the formulas are equal to the dump's.

### How faithful

- Every instruction the two games execute is decoded (a count by opcode over the X2 and X3 intros and first stage found no
  operand selector outside the documented ones). Where fullsnes leaves a detail open it was decided from the operation's name
  and checked against the games' pictures: the target of the 18/19 group's "nn = 2" form (taken as ram_ptr), the carry of a
  subtraction (set when there is no borrow) and the skip instruction's flag order (V, C, Z, N).
- Programs run to their stop instruction as soon as they are started: the chip's timing is not documented, and the games
  wait for the busy flag, which is then already clear. A program that runs away stops after 4,000,000 instructions.
- The data RAM, the ports and all registers are in save states; the data ROM is not (it is rebuilt).

### Games

Mega Man X2: the intro, the wireframe Mega Man head and the wireframe X of the title screen are drawn, and the attract demo
plays the first stage. Mega Man X3: the intro (the spinning Doppler "D"), the first stage's opening with the flying Maverick
and Zero, and the first stage are reached with scripted input (`sneschips trace --script`). The X3 boss fights were not
reached by script.

## DSP-2 (`src/SnesCore/SnesDsp2.cs`) and ST010 (`src/SnesCore/SnesSt010.cs`)

Both are uPD77C25 / uPD96050 chips running a program of the game maker's; BeamRacer computes each command from its public
description instead (high-level emulation).

### Documents used

- **fullsnes** (nocash): the command lists ("DSP2 Commands", "ST010 Commands"), the mapping (DSP-2 board SHVC-1B5B: DR at
  20-3F:8000-BFFF, SR at C000-FFFF; ST010: ports at 60-6x:0000/0001, 4 KiB battery RAM at 68-6F:0000-0FFF) and the header
  sub-type shared by ST010 and ST011.
- **The Snes9x DSP team's chip pages** ("DSP2", "DSP3", "DSP4", "ST-0010", "ST-0011"; Overload's pages at
  users.tpg.com.au/advlink/dsp/, linked from the Dungeon Master Encyclopaedia's Super NES page). These are documentation pages,
  not emulator source: for each command they give its parameters and results and its effect as a short C description. They
  were read as specifications; `SnesDsp2` and `SnesSt010` are written from them in BeamRacer's own form. The pages also print
  tables taken from the chips (the ST010's sine and line-scale tables, the DSP-3's data ROM); none of them is copied. The
  ST010's tables are built from formulas: sine = 32767 sin, rounded (240 of the 256 entries equal the printed ones, the rest
  differ by 1), line scale = 39424 / (5 i + 44), rounded (equal to all 176 printed entries); the arctangent table of command
  01, which the page does not print, is computed (atan2 in 1/256 turns).

No emulator source was read and no firmware was dumped or disassembled.

### How faithful

- DSP-2: commands 01 (bitmap to tile), 03 / 05 (transparent colour and overlay), 06 (mirror), 07 / 08 (add, subtract), 09
  (multiply with the version 1.0 quirk) follow the descriptions. 0D (scale a row) has parameters but no description; it is
  done here as nearest-pixel scaling. Add and subtract take two 16-bit words (the page's "double" is ambiguous).
- ST010: commands 00-04 and 06-08 follow the descriptions. Command 05 (the computer-driven cars' movement) is not described
  anywhere public and does nothing here, so the other cars do not race.

### Games

Dungeon Master: the title, the entrance and the dungeon view draw, and a log of the DR traffic shows the command stream in
step (every command's parameter and result counts as described). F1 ROC II: the menus, the name entry and a qualifying lap
run with scripted input; the road turns and scales with the car (commands 07 and 08). Races against computer cars were not
tried; they need the undocumented command 05.

## Super FX, GSU-1 and GSU-2 (`src/SnesCore/SnesSuperFx.cs`, `.Ops.cs`, `.Ports.cs`)

Status: step 1 of 4 (the chip itself). The chip is not yet connected to a cartridge, so the games that need it are still
refused; the bus sharing (RON / RAN), the pixel instructions (PLOT, RPIX, COLOR, GETC, CMODE), the scheduler against the
main CPU, the save states and the sweeps are the later steps (see the core's plan in `docs/site/cores/snes.md`).

The GSU is a RISC processor of Argonaut / Nintendo's design that runs the game's own program from the cartridge's ROM or RAM.
BeamRacer runs that program (low-level emulation: the instruction set, not a routine), so no firmware is needed; the chip
has no data ROM of its own.

### Documents used

- **fullsnes** (nocash), the plain-text "SNES Cart GSU-n" chapters: the GSU's memory map and its two buses (the "GSU
  Busses" paragraph), the I/O map (R0-R15 at 3000-301F, SFR 3030, PBR 3034, ROMBR 3036, CFGR 3037, SCBR 3038, CLSR 3039,
  SCMR 303A, VCR 303B, RAMBR 303C, CBR 303E), the general I/O port notes (the LATCH rule for R0-R15, the GO bit set by the
  write to 301F), the flag bits of SFR, the ROM and RAM bank registers, the "Uncached ROM/RAM-Read-Timings" paragraph, the
  opcode tables (MOV, ALU, shifts, byte operations, multiplies, jumps, prefixes, pseudo opcodes, the "Undoc opcodes" note
  and the book2 errata it lists: BGE / BLT, MOVES operands and LJMP operands are as the errata correct them), the code
  cache, the pixel cache and the other caches. Read from a plain-text copy of fullsnes on the test machine (a copy the
  repository does not contain; the version of that copy is not recorded in the file).
- No other document was read for step 1. No emulator source was read, and no GSU program or game ROM was disassembled or
  run to find a behaviour.

### How faithful (step 1)

Instruction set: every opcode in the fullsnes tables is decoded with its ALT1 / ALT2 / ALT3 variant (3Dh, 3Eh, 3Fh), and an
ALT prefix on an opcode without that variant is ignored, with ALT3 falling back to ALT1 and then to the plain opcode, as the
"Ignored Prefixes" paragraph says. The TO, WITH and FROM prefixes choose Dreg and Sreg (R0 when none), WITH sets the B flag
so that 1n and Bn become MOVE and MOVES, and every other opcode resets the prefixes, the jumps included. Flags follow the
column of each table: V, S, CY, Z (the last four letters of the flag string). LSR clears S; LOB and HIB take S from bit 7;
SEX, SWAP, NOT, ASR, ROL, ROR and DIV2 set S and Z from their result. (The tests check each group; see below.)

Jumps: a branch, JMP, LOOP or a write to R15 by any opcode takes effect after the next opcode byte, which is still read from
the address after the jump ("Jump Notes", the first case). That byte is one whole opcode; if it has operands they come from
the jump target (the third case). The tests check a one-byte delay opcode (INC, a NOP) after BRA, BNE, BEQ, LOOP and JMP;
the multi-byte delay case is implemented as the notes say but is not checked by a test (unverified on hardware).
Prefixes stay pending across the branches (the "Bxx" row of the prefix table), and are reset by the opcode after them.

Code cache: 512 bytes at CBR, 32 lines of 16 bytes, filled a whole line at a time on a miss while the chip runs there
(the "Cache Area" and "Code-Cache Loading Notes" paragraphs). CACHE sets CBR to R15 AND FFF0h and empties every line; LJMP
does the same and changes PBR; the SNES's write of GO = 0 sets CBR to 0 and empties the cache. A SNES write to the last byte
of a 16-byte line at 3xxFh marks the line as holding code. The 512 bytes are the PBR:0000-01FF region too, which is read as
the cache RAM whatever the line state (fullsnes: "PBR:0000-01FF Code-Cache"; whether the valid bits apply there is
unverified). A line fill is charged two clocks; the timing of a fill during execution is not documented (unverified).

ROM and RAM: ROM at 00-3F is LoROM (the 0000-7FFF half mirrors 8000-FFFF, as the GSU memory map says), at 40-5F HiROM,
and the image wraps when the address is past its end (a mirror, unverified for the chips' real wiring). RAM is bank 70h or 71h
(RAMBR), 64 KB each, wrapped to the RAM's size. A word at an odd address reads the aligned word with its bytes swapped
(fullsnes "GSU MOV Opcodes"); the tests check the swap on a load (LDW at 11h) and on a store (STW at 21h).

ROM buffer: a write to R14 starts a load of [ROMBR:R14] that takes 3 clocks at 10.7 MHz and 5 at 21.4 MHz (CLSR bit 0,
fullsnes "Uncached ROM/RAM-Read-Timings" and "ROM Read-Data Cache"); a GETx that comes earlier waits for it. The tests check
the wait's clock count at both speeds (7 and 9 clocks for the same program). The RAM write buffer is not modelled: a store
costs the first figure of its table (1 or 2 clocks), so the stalls fullsnes describes for a second store or an opcode fetch
from RAM are missing (unverified). An opcode fetch outside the cache costs two clocks more than the table's figure (the
"3 cycles per byte" of the fetch note, unverified as a whole).

Multiplies: MULT, UMULT, FMULT and LMULT with their operands as the tables give (low bytes for MULT and UMULT; the 16 x 16
signed product for FMULT and LMULT, R6 as the multiplier, the high word in Rd and the low word in R4 for LMULT, and LMULT
with Dreg = R4 leaves the high word there). CFGR bit 5 (MS0) selects the fast clocks, the first figure of each pair in the
table (an inference: the table gives two figures and the register selects the speed; unverified). The tests check the
products and the one-clock difference that MS0 makes. Not documented, chosen here (unverified on hardware): FMULT and LMULT set
CY from bit 15 of the low word, and FMULT with Dreg = R4 leaves R4 unchanged (fullsnes says "reportedly"). MERGE's flags are
taken as the table gives them, including its Z (set when the masked result is nonzero, the table's own wording).

STOP clears GO, raises the IRQ and leaves R15 at the STOP's address plus 2 (fullsnes, "page 121: R15 after STOP (yes it is)").
Reading either byte of SFR clears the IRQ (fullsnes says "reset on read" without naming the byte; unverified). The SNES's
write to SFR changes bits 1-5 only; a write that leaves GO clear also sets CBR to 0 and empties the cache.

Not done in step 1: PLOT, RPIX, COLOR, GETC and CMODE (each counts in `SnesSuperFx.PixelStubs` and does nothing else; no check
program uses them, so the counter stays at zero in the tests); SCBR, SCMR and BRAMR are not stored; the mirrors of the full I/O map (the
"Full I/O Map with Mirrors") are not answered; the ROM and RAM buses are not shared with the SNES (RON, RAN and the
bus waits) and the Super NES does not read the ROM through the GSU; the VCR value is given by the caller (fullsnes lists
4 for the GSU-2 and does not give the GSU-1's, unverified).

### Checks

`NesTest gsutest` (78 checks, `tools/NesTest/SuperFxTest.cs`): the ALU and flags of each group (ADD and ADC with the carry
and overflow, SUB, SBC, CMP, AND, BIC, OR, XOR, the immediate forms, INC, DEC, NOT, SWAP, LSR, ROL, ROR, ASR, DIV2, SEX,
LOB, HIB, MERGE, IBT and the MOVE and MOVES of the WITH prefix, TO and FROM), the ALT prefixes (an ignored prefix runs the plain
opcode; ALT3 falling back to ALT1), the branches with their delay byte (BRA, BNE, BEQ), LOOP, LINK, JMP and LJMP (with the bank
change), the code cache (CACHE and CBR, the SNES's reads of the cache, the write of GO = 0, code run from the cache RAM),
the ROM buffer's wait at 10.7 and 21.4 MHz, RAM words and bytes with odd addresses, RAMBR, LM, SM, LMS and STW, the
multiplies and the CFGR clock difference, and STOP with the IRQ and its read. Every program is built by the test in its
own 32 KB image; no commercial ROM byte is used.

## Refused: DSP-3, DSP-4, ST011, ST018

- **DSP-3** (SD Gundam GX): the public page describes six of its commands, but command 1E (path finding) has no description,
  the bitstream decoder (38) is described only in outline, and the neighbour-cell command needs the chip's data ROM, which is
  firmware. Refused with a message naming the DSP-3.
- **DSP-4** (Top Gear 3000): no public description of its commands exists (fullsnes: "xxh Unknown"). Refused.
- **ST011** (Hayazashi Nidan Morita Shougi): the command list is "Not Available" (and "?" in fullsnes); the shogi engine is
  the chip's program. Refused with a message naming the ST011 (told from the ST010 by the title).
- **ST018** (Hayazashi Nidan Morita Shougi 2): an ARM processor running Seta's shogi program from its own ROM; no public
  description of that program. Refused.

## Not replaced yet

- **SA-1, S-DD1, SPC7110, OBC-1, S-RTC, Satellaview, Sufami Turbo**: separate processors or mappers, not firmware;
  refused as before.
