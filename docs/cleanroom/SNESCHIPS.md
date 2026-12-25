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

## SA-1 (`src/SnesCore/SnesSa1.cs`, `SnesSa1.Io.cs`, `SnesSa1.Dma.cs`, `SnesSa1Math.cs`, `SnesSa1BitReader.cs`)

The SA-1 is a second 65C816 at 10.74 MHz with its own memory controller, 2 KB of I-RAM, BW-RAM with bitmap views, DMA,
an arithmetic unit and a variable-length bit reader. It was built in two sittings: first the arithmetic unit and the bit reader
as units, then the chip on the cartridge (map, second CPU, ports, interrupts, timer, DMA, character conversion, saves). Games
run; the timing is coarse (below) and is the next step.

### Documents used

- **fullsnes** (nocash, the HTML page at problemkaputt.de/fullsnes.htm, read as text on 2026-12-24), chapter "SNES Cart SA-1
  (programmable 65C816 CPU)": the memory maps (SNES side and SA-1 side), the write-only and read-only I/O maps, the
  interrupt and control registers on each side, the timer, the memory control (Super MMC banks, BW-RAM mapping, bitmap
  format, write enables and write protection), the DMA registers, the arithmetic registers and the variable-length bit
  registers, with their reset values and notes.
- The same chapter's notes that the timings and some arithmetic and bit-processing details are in pages of a Nintendo
  document that fullsnes cites but does not reproduce ("XXX pg 62..66 timings"). Those pages are not read yet.
- Second sitting (2026-12-25): the rest of the same fullsnes chapter (the character conversion, the DMA transfers, the timer and
  the timing notes), and the **SNES Development Manual, book II, section 1 (the SA-1)**, the public scan on archive.org
  (SNESDevManual, read as its OCR text): chapter 2 (the system and the memory speeds, page 1-2-3), chapter 3 (the memory maps
  and the backup-data protection), chapter 4 (every register, with initial values), chapter 5 (control: reset, interrupts,
  messages, vectors), chapter 6 (character conversion types 1 and 2, the step lists), chapter 8 (the variable-length bit
  reader), chapter 9 (normal DMA, its priority and its transfer times, table 1-9-3) and the timing pages (1-5-5).

No emulator source was read.

### What the second sitting builds

- **Detection** (`SnesCartridge.DetectChip`): map mode x3h with chipset 3xh. Checked: the synthetic cartridge (map 23h,
  chipset 35h) loads as SA-1; Contra III (map 53h, chipset 00h) is not an SA-1 cartridge (a check builds the same header).
  The refusal before the chip took map mode x3h or chipset 3xh for SA-1, so Contra III was refused as an SA-1 game; it now
  loads as a plain LoROM cartridge (a baseline of 46 games recorded before the change shows it moving from refused to running,
  three SA-1 games moving from refused to running too, and the 42 others unchanged).
- **Map, both CPUs** (manual chapter 3, fullsnes memory maps): Super MMC banks (CXB-FXB: the LoROM 00-1F/20-3F/80-9F/A0-BF
  areas and the HiROM C0-FF banks; bit 7 maps the register's 1 MiB block in the LoROM area, otherwise the area keeps block
  0-3), BW-RAM in 40-4F and the 6000-7FFF windows (BMAPS / BMAP), the SA-1's bitmap view in 60-6F and in its window with
  BMAP bit 7 (4-bit pixels two to a byte or 2-bit four to a byte, BBF bit 7, the left pixel in the low bits), I-RAM at
  3000-37FF (and 0000-07FF for the SA-1), I-RAM write protection per 256-byte chunk (SIWP / CIWP), the console's NMI and IRQ
  vectors replaced by SNV / SIV (SCNT bits 4 / 6), the SA-1's vectors CRV / CNV / CIV. Checked by sa1test with a synthetic
  4 MiB cartridge whose blocks carry markers.
- **BW-RAM write protection** (manual 4.1.22-4.1.24, fullsnes): BWPA protects 256 shl n bytes from the start of BW-RAM.
  **Inferred:** the area is open to both CPUs while either SBWE or CBWE bit 7 is set. The manual says each bit "cancels BW-RAM
  write protection from" its CPU, which reads as one bit per CPU; but Kirby's Dream Land 3 sets SBWE = 80h, CBWE = 00h,
  BWPA = 02h and then has the SA-1 write BW-RAM 0014h (the flag the console waits for after the intro starts). With one bit per
  CPU the write is lost and the game stays on a white screen; with either bit opening the area the intro runs. How checked:
  `NesTest snesrun ... --watch-bw 14` showed the byte never changing, and the intro's pictures after the change. (unverified on
  hardware)
- **Second 65C816** (the existing `Cpu65816`, no copy, on the chip's own bus). Time: the SA-1 keeps a master-clock count; the
  console runs it to its own time after each CPU instruction and before each console access to the ports, I-RAM or BW-RAM, so
  the two CPUs are at most one SA-1 instruction apart (the stated granularity). Bus cycles: 2 master clocks for I-RAM, ports and
  internal cycles, 4 for BW-RAM, ROM 2, or 4 while the console's CPU runs its program from ROM (manual 1-2-3). The console's CPU
  is fixed at 2.68 MHz (manual 3.3.6.1: no high-speed mode), so MEMSEL is ignored. Checked: loops counted per frame in I-RAM
  (16245 against 16244 computed), in ROM with the console on ROM (11168 / 11168) and in BW-RAM (11912 / 11912).
- **Control and interrupts** (manual chapter 5): CCNT's reset bit (initial 20h) holds the SA-1 CPU, clearing it starts it at
  CRV; wait and stop bits; messages both ways (SCNT / CCNT low nibbles, read in SFR / CFR); IRQs both ways and the SA-1's NMI;
  flags set while masked, cleared by SIC / CIC; the SA-1's NMI an edge. Checked by sa1test programs that answer each other.
- **H/V timer** (manual 4.1.14-4.1.15, fullsnes): HV mode with H 0-340 and V 0-261 / 311, linear mode with an 18-bit count;
  the latch on reading H. Checked: HEN 2620 interrupts in 10 frames (262 lines), HEN+VEN 10, linear 1745 against 1745.
- **Normal DMA** (manual chapter 9): ROM / BW-RAM / I-RAM to I-RAM / BW-RAM, started by the DDA write (2236h to I-RAM, 2237h
  to BW-RAM), the completion flag after the transfer time (table 1-9-3: 2 master clocks a byte ROM to I-RAM, 4 the others);
  with the priority bit the SA-1 CPU waits. Copied at once at the start (coarse).
- **Character conversion** (manual chapter 6): type 1 (the console's DMA from bank 40-4F reads the packed bitmap at SDA as
  bit-planed characters of 2, 4 or 8 bits, width 1-32 characters from CDMA; the chip flags CHDMA and the console ends with CDMA
  bit 7) and type 2 (the SA-1 writes eight pixels a row to BRF 2240h-224Fh; every row goes to I-RAM at DDA, two buffers in
  turn). Checked against a planar conversion computed by the test.
- **Bit reader start**: **inferred:** VDA is a CPU address in a ROM area, taken through the Super MMC like the DMA source.
  fullsnes guesses a plain ROM offset ("probably originated at 000000h"); Jumpin' Derby writes D73F7Ch and D73A3Ch, which are
  HiROM bank addresses past the end of a plain offset. How checked: `sneschips trace --sa1` port log; a sa1test check reads
  C1:0010 with CXB 1 as ROM 110010h. (unverified on hardware)
- **Saves**: BW-RAM is the battery RAM when the chipset says battery (35h), written to the .srm file. Save states carry the
  SA-1 CPU, I-RAM, ports, timer and DMA state through the state walker (the layout signature follows the fields); checked: a
  second console loaded from a state runs on alike for 60 frames, and the raw state (rewind, run-ahead, netplay) replays alike.

### Unverified in the second sitting (each marked in the code)

- (unverified) Both sides answer every read port (2300h-230Eh): the documents name one reader for each.
- (unverified) The timer with VEN alone matches V at H = 0.
- (unverified) The SA-1's emulation-mode BRK takes CIV (the emulation IRQ vector is shared with BRK).
- (unverified) The unused high bits of a bitmap-view read are 0.
- (unverified) DTC = 0 moves nothing; SDA and DDA are not moved on by a DMA.
- (unverified) CDMA's reserved bpp value 3 is taken as 2 bits.
- (unverified) A DCNT write restarts a type 2 conversion from its first row and buffer.
- (unverified) The bit reader's auto-increment moves on after the read of 230Dh (the high byte, the second of a 16-bit read).
- (unverified) VC (230Eh) reads as open bus: its value is not known.
- (unverified) DMA writes ignore the BW-RAM and I-RAM write protection.
- (unverified) The timer counts 341 dots of 4 master clocks; the PPU's short line is not followed, so the timer can drift
  against the picture by a few dots a frame.
- Not modelled: the manual's finer wait rules (1-5-5), the console's DMA against the SA-1's priority, the holds when both CPUs
  access BW-RAM or I-RAM in the same cycle, and the arithmetic unit's execution time (results are ready at once).

### Documents disagree

- The bit reader: the manual's chapter 8 example counts bits from the word boundary of the start address, the fullsnes
  pseudo-code keeps a cumulative bit position from the start. The fullsnes model is kept; Jumpin' Derby, which uses the reader,
  runs its menus with it.

### What the first step builds

- **Arithmetic** (`SnesSa1Math`, registers 2250h-2254h and 2306h-230Bh). Behaviours taken from fullsnes, and how each was
  checked (`NesTest sa1test`, against values computed here independently):
  - MCNT bits 0-1 select multiply (0), divide (1) or multiply-sum (2). Checked: the multiply of signed values, including a
    negative A (sign taken from both operands), and the most negative product (-32768 x -32768 = 2^30).
  - Writing 2254h starts the operation. Checked: the result is read after the high byte is written.
  - Division: signed dividend, unsigned divisor (checked with a divisor of 40000, which is negative as a signed value), quotient
    signed 16-bit (checked with -1000 / 7 = -142), division by zero gives 0 and 0 (checked).
  - Multiply-sum: a 40-bit signed accumulator (checked against a reference sum over 2200 products that crosses the 40-bit
    range and comes back down).
  - Overflow flag 230Bh bit 7: set when the 40-bit sum leaves its range (checked against the reference after each product).
  - MCNT bit 1 set resets the sum (fullsnes: "Writing Bit1=1 does reset the Sum"); checked, and it clears the overflow flag too.
    What MR (2306h-230Ah) reads between the reset and the next product is not stated; the check is on the next product.
  - Cycle counts 5, 5 and 6 (10.74 MHz units) for multiply, divide and multiply-sum: fullsnes, not yet used by the timing.
- **Variable-length bit reader** (`SnesSa1BitReader`, registers 2258h-225Bh and 230Ch-230Dh). Built from the fullsnes
  pseudo-code: the position starts at the 24-bit ROM address times eight; the window is the dword at (position / 16) * 2
  shifted right by (position and 15) and truncated to 16 bits; the advance is ((length - 1) and 15) + 1 bits, so length 0
  means 16. Checked: the window at several positions against a direct computation, the advance for lengths 0, 1, 8 and 15,
  the 24-bit address, and a window past the end of the ROM (checked as zero, see unverified below).

### Unverified (marked, and not decided by fullsnes)

- (unverified) The bytes 32-39 of the result (230Ah) for a plain multiply and for a divide: the model gives the sign
  extension of the 32-bit product, and zero for a divide. Not tested.
- (unverified) The overflow flag's clearing: the model keeps it until the sum is reset with MCNT bit 1 (fullsnes: "Unknown
  when this bit gets cleared").
- (unverified) The remainder of a division with a negative dividend: the model stores the C remainder (sign of the
  dividend) in 16 bits. fullsnes says only that the remainder is unsigned. Not tested.
- (unverified) The window past the end of the ROM: the model reads zero; fullsnes does not say.
- (unverified) Which bus access reads the window, and when the advance runs. fullsnes says the auto-increment happens "after
  reading VDP" and that the increment "reportedly always" follows writing VBD, but "SHOULD be ONLY when inc=off": not decided,
  and left to the chip's wiring step.
- (unverified) MR's value right after an MCNT bit-1 reset (the model keeps the last result until the next product).
- (unverified) The reset value of the bit reader's length (the model uses 16 before VBD is written; fullsnes marks it N/A).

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

- **Super FX, S-DD1, SPC7110, OBC-1, S-RTC, Satellaview, Sufami Turbo**: separate processors or mappers, not firmware;
  refused as before.
