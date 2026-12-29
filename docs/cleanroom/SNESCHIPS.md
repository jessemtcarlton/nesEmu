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
  (https://archive.org/details/SNESDevManual, the text layer of book II, read 2026-12-25): chapter 2 (the system and the memory speeds, page 1-2-3), chapter 3 (the memory maps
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
  is fixed at 2.68 MHz (manual 3.3.6.1, page 1-3-3: no high-speed mode), so MEMSEL is ignored. Checked: loops counted per frame in I-RAM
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
- **Bit reader start**: what a game shows is only that the start must land inside the ROM. Jumpin' Derby (2 MiB ROM) writes
  DXB = 81h at its first frame and every VDA in bank D7 (D73F7Ch, D73A3Ch). The first wiring read VDA as an unfolded offset,
  past the end of the ROM, and the reader returned zeros (menus on white, the lower half of the screen empty). Now the start is
  folded into the ROM: through the Super MMC, D7:3F7C with DXB 81h is ROM 173F7Ch, and fullsnes's plain offset ("probably
  originated at 000000h") folded into 2 MiB is 173F7Ch too, so the game does not tell the two apart. The only other game of the
  set that writes VDA, Mini Yonku Shining Scorpion, writes 00:0000 (offset 0 either way). **Untested choice:** VDA is taken
  as a CPU address through the Super MMC, like the DMA source (unverified). How checked: `sneschips trace --sa1` port logs of
  the 34 games (60 s each, no input); sa1test reads D7:3F7C on a 2 MiB cartridge with DXB 81h as ROM 173F7Ch, and a second check (C1:0010 with CXB 1
  reads ROM 110010h) pins the untested choice; a third (DXB 87h: D7:3F7C maps to 773F7Ch, past the 2 MiB ROM, and reads
  173F7Ch) pins the fold (unverified on hardware).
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
- RetroAchievements' Super NES memory map: whether it maps the SA-1's I-RAM into the achievements space was not checked
  (no access to the rcheevos memory-map documentation in this sitting), so the "achievements" space keeps work RAM and
  cartridge RAM only (unverified).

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

## Super FX, GSU-1 and GSU-2 (`src/SnesCore/SnesSuperFx*.cs`, `Snes.SuperFx.cs`, `SnesCartridge.SuperFx.cs`)

Status: supported. The chip runs the cartridge's own GSU program (low-level emulation of the instruction set), so no
firmware is needed; the chip has no data ROM of its own. Built in four steps on the `snes-superfx` branch: the chip itself
(step 1), the pixel instructions and the pixel cache (step 2), the cartridge wiring (step 3) and the schedule and save
states (step 4).

### Documents used

- **fullsnes** (nocash), <https://problemkaputt.de/fullsnes.htm>, the plain-text "SNES Cart GSU-n" chapters, from a copy
  fetched on 2026-12-24: the GSU's memory map and its two buses ("GSU Busses"), the I/O map with its mirrors (R0-R15 at
  3000-301F, SFR 3030, BRAMR 3033, PBR 3034, ROMBR 3036, CFGR 3037, SCBR 3038, CLSR 3039, SCMR 303A, VCR 303B, RAMBR 303C,
  CBR 303E, the cache at 3100-32FF), the general I/O port notes (the LATCH rule for R0-R15, the GO bit set by the write to
  301F), the flag bits of SFR, the "Uncached ROM/RAM-Read-Timings" paragraph, the opcode tables (and the book II errata it
  lists: BGE / BLT, MOVES operands and LJMP operands are as the errata correct them), the code cache ("Code-Cache Loading
  Notes"), the ROM-read and RAM-write caches ("Other Caches"), the bitmap ports, "Tile Number" and "Pixel-Cache".
- **SNES Development Manual, book II** (Nintendo), the Super FX chapters, public on archive.org (https://archive.org/details/SNESDevManual, the
  text layer of book II, read 2026-12-24 and 2026-12-25): 5.2.1 (R15 after STOP), 5.2.2 (a forced stop clears the cache and CBR), 5.4.1 and 5.4.2 (the
  ROM / RAM ownership by RON / RAN, the Super NES's reads of the dummy vector bytes, table 2-5-2; the IRQ flag in SFR bit 15
  and its clear by the read), 6.1.2 (code in the cache runs without the buses), 8.1 (the plot and pixel caches, the character
  address), 9.28 (CMODE), 9.36 and 9.37 (GETBH, GETBL) and the cycle counts of the PLOT, RPIX and CMODE pages.
- No emulator source was read. Commercial games were run (never disassembled for a behaviour) to find where the emulation
  failed; each finding below names the document passage that settled it.

### How faithful

Instruction set: every opcode in the fullsnes tables is decoded with its ALT1 / ALT2 / ALT3 variant (3Dh, 3Eh, 3Fh), and an
ALT prefix on an opcode without that variant is ignored, with ALT3 falling back to ALT1 and then to the plain opcode, as the
"Ignored Prefixes" paragraph says. The TO, WITH and FROM prefixes choose Dreg and Sreg (R0 when none), WITH sets the B flag
so that 1n and Bn become MOVE and MOVES, and every other opcode resets the prefixes, the jumps included. Flags follow the
column of each table: V, S, CY, Z. LSR clears S; LOB and HIB take S from bit 7; SEX, SWAP, NOT, ASR, ROL, ROR and DIV2 set S
and Z from their result. GETBH and GETBL keep the other byte of Sreg (manual 9.36 and 9.37: Sreg R2 = 4ABDh and the byte 75h
give 75BDh and 4A75h); step 1 took it from Dreg, which hung Yoshi's Island in its decompressor.

Jumps: a branch, JMP, LOOP or a write to R15 by any opcode takes effect after the next opcode byte, which is still read from
the address after the jump ("Jump Notes", the first case). That byte is one whole opcode; if it has operands they come from
the jump target (the third case; implemented as the notes say, not checked by a test, unverified on hardware).

STOP clears GO, raises the IRQ and leaves R15 at the STOP's address plus 1, or at the jump target plus 1 when the STOP was a
jump's delay byte (manual 5.2.1; fullsnes only notes "R15 after STOP ... yes, it is"). The IRQ flag is SFR bit 15 and a read
of 3031h (SFR's high byte) clears it (manual 5.4.2); a read of 3030h does not. CFGR bit 7 masks the IRQ to the Super NES;
the flag is still set. A Super NES write that leaves GO clear sets CBR to 0 and empties the cache (manual 5.2.2).

Code cache: 512 bytes at CBR, 32 lines of 16 bytes, filled a whole line at a time on a miss while the chip runs there.
CACHE sets CBR to R15 AND FFF0h and empties every line; LJMP does the same and changes PBR. A Super NES write to the last
byte of a line (3xxFh) marks the line as holding code. The cache has no bank: a change of PBR keeps the lines, and with
CBR = 0 the lines are the code at PBR:0000-01FF in any bank (fullsnes "Code-Cache Loading Notes" says one must clear the
cache by writing GO = 0 after a change of PBR, which only makes sense if the lines do not follow the bank). Step 1 tied the
lines to the bank they were loaded from; Star Fox runs its main loop from lines loaded under another PBR and stayed on a
black screen until that was dropped. A line fill is charged at the miss as 16 bytes from ROM or RAM (the uncached figure
below for each): the hardware loads the line as the code runs through it, and after a jump the rest of the line and the
bytes before the target (fullsnes "Code-Cache Loading Notes"); charging it at once is a simplification (unverified). Until
branch `gsu-timing` a fill cost two clocks.

ROM and RAM: ROM at 00-3F is LoROM (0000-7FFF mirrors 8000-FFFF, the GSU memory map), at 40-5F HiROM, and the image wraps
when the address is past its end (unverified for the real wiring). RAM is bank 70h or 71h (RAMBR), wrapped to its size. A
word at an odd address reads the aligned word with its bytes swapped (fullsnes "GSU MOV Opcodes").

ROM buffer: the byte at [ROMBR:R14] is fetched when R14 changes (any opcode that writes R14, INC and DEC included), and the
GETx opcodes read that byte; a change of ROMBR alone does not refetch, so a GETx after ROMB still gets the old bank's byte
(fullsnes "ROM-Read-Data Cache": "following GETxx will receive [OldROMBR:R14]"). The fetch takes 3 clocks at 10.7 MHz and 5 at
21.4 MHz; a GETx that comes earlier waits. Step 1 read ROM at GETx time with the current ROMBR; Doom sets R14 before ROMB and
drew its wall textures from the wrong bank until the buffer was fetched at the R14 write. Whether a Super NES write of R14
(301Ch-301Dh) also fetches is not documented (fullsnes asks); it does here (unverified). ROMB waits for the buffer's
fetch (book II 7.1.1), and so does an opcode fetch from ROM (book II 7.1.2: running from ROM, the instruction after an R14
change waits).

Instruction timing (branch `gsu-timing`; SNES Development Manual book II, the instruction pages of chapter 9 and the
examples of chapter 7, read from the text layer of archive.org's SNESDevManual):
- The tables' figures are for the 10.7 MHz chip of that manual (cache / ROM / RAM columns), and an opcode's figure counts
  its ALT / WITH prefix byte: ADC Rn (3D 5n) is 2 from the cache and 6 from ROM (two bytes at 3). Each prefix costs its
  own clock when it is read, so the opcode is charged its figure less one; until branch `gsu-timing` the prefix was
  charged twice (ADC 3, MOVE 3, LM 12).
- At 21.4 MHz a cached opcode takes the same number of clocks. An opcode byte from ROM or RAM costs 3 at 10.7 MHz (the
  pages) and is taken as the 5-clock ROM read at 21.4 MHz (book II 7.1.1; fullsnes asks whether it is 3 at both; book II's
  "six times as fast" for the cache fits 5 at 21.4 MHz better; unverified).
- RAM write buffer (book II 7.2.1): a store hands its data to the buffer and goes on; a second store, a load, RAMB, a pixel
  cache row and an opcode fetch from RAM wait until the buffer has written. A word takes 10 clocks at 21.4 MHz (example 3:
  STW right after STW 10 clocks; example 4: 7 when three clocks come between) and 6 at 10.7 MHz (the pages' STW "1-6",
  SM "4-9"); a byte 5 / 3 (fullsnes's guess, unverified). That loads wait for it is not stated (fullsnes asks; unverified).
- Loads at 10.7 MHz take the pages' figures (LDW 7, LDB 6, LM 11, LMS 10). At 21.4 MHz the opcode's bytes plus the RAM
  read, 10 for a word and 5 for a byte: example 5 gives LM 14 clocks at 21.4 MHz (LM 14, INC 1, SM 4 = 19), and example 6
  (LM, INC, SBK = 16) agrees; LDW, LDB and LMS at 21.4 MHz follow the same rule (unverified).
- The figures above are the "Match documentation" timing. The default, "Match emulators" (Emulation > Super NES > Super FX
  timing, `SuperFxTiming`), differs in two places, fitted to Mesen 2, Mesen-S and bsnes measured as black boxes: a load costs
  only its opcode bytes, and a pixel cache row stalls the GSU until it is written (docs/cleanroom/SNESCORE.md "Super FX
  timing against other emulators"). The chip's timing is kept in its save state.
- Every figure above has a check in `tools/NesTest/SuperFxTest.Timing.cs`, the six examples of chapter 7 among them.
- fullsnes's tables give the same figures without saying which clock or that the prefix is counted, and ask about the RAM
  timings; an erratum entry is drafted (docs/site/errata.md "Super FX: the opcode table's clocks ..."). The comparison with
  three other emulators measured as black boxes is in docs/cleanroom/SNESCORE.md "Super FX timing against other emulators".

Multiplies: MULT, UMULT, FMULT and LMULT as the tables give; CFGR bit 5 (MS0) selects the fast figures (an inference,
unverified). Chosen here (unverified on hardware): FMULT and LMULT set CY from bit 15 of the low word. FMULT with Dreg = R4
writes R4 like any other register: fullsnes says it "reportedly" leaves R4 unchanged, which step 1 followed, but the public
GSUFMULT test program expects the product in R4 (an erratum entry, docs/site/errata.md). MERGE's flags as the table gives
them.

Pixels (step 2): COLOR and GETC set COLR through POR: bit 2 puts the high nibble in the low nibble, bit 3 freezes the high
nibble (manual 9.28). PLOT writes the pixel at (R1, R2) (their low bytes) and increments R1. Dither (POR bit 1, 2 and 4 bpp
only) uses COLR's high nibble where bit 0 of X and Y differ; transparency (POR bit 0 clear) skips colour 0, tested on the
plotted colour's 2, 4 or 8 bits, and on the low 4 bits in 8 bpp with freeze-high (manual 9.28). POR bit 4 is OBJ mode.
The pixels go to RAM as Super NES character data: character address = SCBR x 400h + character number x (bpp x 8) +
(Y AND 7) x 2, with the planes in pairs at +0, +10h, +20h, +30h (+1 for the odd plane; manual 8.1.5); the character number
is X / 8 x 10h, 14h or 18h + Y / 8 for the 128, 160 and 192 line heights (SCMR HT0 / HT1), and the four 128 x 128 quarters of
the OBJ layout (fullsnes "Tile Number"). SCMR MD = 2 ("reserved") is taken as 4 bpp (unverified).

Pixel cache (manual 8.1.3): the primary cache holds one 8-pixel row of one character. A PLOT in another row or character, or
the eighth pixel of the row, moves it to the secondary cache, which writes it to RAM; a row with pixels missing is merged
with the RAM's bytes (a read and a write of each plane). The secondary cache is modelled by the end time of its RAM write
only: the bytes land at once, and the next row, a load or store, RAMB or RPIX waits for that time (the RAM write
buffer's time too, the bus they share). A plane byte costs the ROM read figure (3 or 5 clocks;
inferred from PLOT's worst case of 48 clocks in 8 bpp, unverified). RPIX flushes both caches, waits for them, and reads the
pixel from RAM, never from the cache (manual's caution); it is charged 20 clocks plus the waits (the manual gives 20 to 74).
RPIX sets S and Z from the 16-bit result, so S is always clear (unverified: fullsnes asks whether it ever is set). CMODE
stores POR (2 clocks).

The cartridge (step 3): chipset 13h, 14h, 15h or 1Ah in the header at 7FD6h is a Super FX; the ROM image over 1 MB is a
GSU-2 (VCR 4) and the others a GSU-1 (VCR 1; fullsnes gives 4 for the GSU-2 and not the GSU-1's value, unverified). The RAM
size is 1 KB << FFBDh when the extended header is present (FFDAh = 33h, FFBDh 1-7), else 32 KB (Star Fox has no extended
header; unverified for other boards). Chipsets 15h and 1Ah have a battery, so the RAM is saved as the .srm. The Super NES
sees the registers at 3000-34FF of banks 00-3F and 80-BF (the mirrors of the full I/O map: 3020-302F mirror 3030-303F,
3040-30FF and 3300-34FF mirror 3000-303F; 3500 and up is open bus; write-only and unused registers read 00h), the RAM at
6000-7FFF (its first 8 KB) and at 70-71, and the ROM at 00-3F (LoROM) and 40-5F (HiROM), mirrored at 80-DF. BRAMR (3033h) is
stored; the battery RAM is not write-protected by it (unverified).

Bus ownership (manual 5.4.1 and table 2-5-2): while GO is set and SCMR's RON bit gives the ROM to the GSU, the Super NES reads
the dummy bytes by the address's low 4 bits (4 gives 04h, A 08h, E 0Ch, odd 01h, others 00h: the vectors point at 0104h,
0108h and 010Ch in work RAM, where the games put their handlers); while GO and RAN are set, its RAM reads give open bus and
its writes are lost (unverified: the manual says only that the Super NES must not use it). When the GSU needs a bus it does
not hold (an opcode fetch outside the cache, a GETx, a load or store, a pixel cache write), it waits until the Super NES
gives it back; code in the cache runs without either bus (manual 6.1.2).

The schedule (step 4): the GSU's clock is the master clock at 21.4 MHz (CLSR bit 0) and half of it at 10.7 MHz. The chip is
caught up after every CPU step (an instruction, a DMA, an idle cycle of WAI) and before every Super NES access to its window,
ROM or RAM while it runs, so STOP's IRQ reaches the CPU before its next instruction. Catching up only at the window was
tried first and is wrong for a 16-bit poll of SFR, whose high byte would clear an IRQ raised by its low byte's catch-up. The
run is one loop over whole opcodes with no allocation; it ends at the first opcode past the target, so the chip can be up to
one opcode ahead of the CPU (a few clocks). Every register, flag, buffer, the code cache with its line bits and the pixel
caches are plain fields of the chip, saved and loaded in place by the state walker, so save states, rewind, run-ahead and
netplay carry them; the link to the console and the diagnostics hook are `[NonState]`.

Yoshi's Island's state check (`sneschips trace <game> 600 --count 0 --statecheck`) failed: a state saved at frame 300, 600 or
1200 and loaded into a second console gave a different picture 300 frames on. No Super FX field was missing. A comparison of
every field of both consoles after the load, the `[NonState]` ones and the GSU's caches included, found the saved fields
equal for 300 frames, and `StateHash` with them; only the picture differed. That is the console's renderer, which a state
does not save, and two things in it depended on what had been drawn before:

- The game enables layers in TM / TS that its mode does not have (the stale row buffers were BG2's, BG3's and BG4's). The
  renderer skipped drawing such a layer, but the main and sub screens still read its row buffer, which held the last line
  the layer had drawn, perhaps frames earlier; a console loaded from a state had an empty one. A layer the mode does not have
  is now transparent (unverified: fullsnes "BG Modes" lists which layers each mode has, BG4 only in mode 0, BG3 only in
  modes 0 and 1, BG2 not in mode 6, nor in mode 7 without EXTBG, but not what an enable bit for a missing layer shows, and
  its EXTBG passage is open, "replacing BG2???"). The evidence is the games' pictures: with the layer transparent, the
  review saw Art of Fighting's fight, NBA Hang Time's title and the Spectre and Ballz 3D floors drawn where the stale rows
  had hidden them on the main screen. The gap is an errata entry (docs/site/errata.md).
- After a 512-dot (hi-res) frame, the 256-dot frames left the old frame's pixels in the frame buffer past their end. The check
  compares the whole buffer, so it failed although the pictures were equal. `ComposeFrame` now clears the buffer past a
  smaller frame.

The check fails at all three frames with both fixes taken out; with only the layer fix it still fails at 600 and 1200,
and with only the buffer clear it fails at 300. The emulated state never diverged, so rewind, run-ahead and netplay stayed
in step; only the picture after a load could differ from an uninterrupted run's. Star Fox, Doom and Stunt Race FX passed the
check before and after the change. The checks are in `snestest --part state` (`tools/NesTest/SnesTest.Layers.cs`, synthetic
cartridge), mode 7's two missing-layer cases included.

Across the user's whole Super NES set (1,698 games, run by the review), 45 games change on screen, every one by losing
stale streaks or blocks; work RAM and the state hash are unchanged in all of them. 418 of the 1,698 enable a layer their
mode lacks at some point.

A core bug found by Vortex (not a Super FX behaviour): the H/V timer IRQ was checked on the CPU's clock steps only, so an
HTIME whose position falls in the 40 master clocks of the DRAM refresh (HTIME 83h-8Ch) never fired. The refresh now checks the timer
too (`Snes.RunEvents`). Vortex sets HTIME 8Ch and waited on a black screen.

### Games

Run headless with `NesTest snesrun` and `sneschips trace --pngs` (pictures every 300 frames, looked at by hand; the default
input presses Start and A now and then):

- Star Fox (USA) (Rev 2): title, controls, the map, the launch sequence and the first stage in 3D.
- Star Fox 2 (USA, Europe): title, the map, the pilot select (the hangar picture shows noise in one frame), the 3D fight.
- Super Mario World 2 - Yoshi's Island (USA) (Rev 1): logo, file menu, the intro story, the first level.
- Stunt Race FX (USA) (Rev 1): title, car select, the race in 3D, the retire menu.
- Doom (USA): title, the first level in 3D with its textures, the menu. The sweep flags it "blank at the end": its input
  opens the menu and picks Restart Level, and the 60 s mark falls in the reload's black screen (pictures every 60 frames).
- Vortex (USA) (En,Es): logos, title, the training level in 3D, the map.
- Dirt Trax FX (USA): title, menus, the race in 3D.
- Dirt Racer (Europe): title, name entry, the race in 3D.
- Winter Gold (Europe): title, the menu and the 3D attract demos; the scripted input did not start an event (the menu did not
  take A at the frames tried), so the events themselves were not seen.
- FX2 Tour (`fx2-tour-v2.sfc`, a homebrew Super FX demo made with ppu.toys): every slide seen draws (the 3D title, the 32-object swarm, the
  dungeon crawl).

### Test programs

PeterLemon's public Super FX test programs (`testroms/snes/peterlemon/CHIP/GSU`, fetched by
`scripts/fetch-snes-testroms.sh`), run with `NesTest sneschips trace <rom> 300 --count 0 --idle --pngs 300 --png <file>` and
looked at:

- **GSUTest** (31 programs, one per instruction group: ADC, ADD, AND, ASR, BIC, CACHEINJECT, CMP, DEC, DIV2, FMULT, HIB, IBT,
  INC, IWT, LMULT, LOB, LSR, MERGE, MOVE, MOVES, MULT, NOT, OR, ROL, ROR, SBC, SEX, SUB, SWAP, UMULT, XOR): every row PASS
  (the FMULT R4 row after the change above).
- **2BPP, 4BPP and 8BPP FillPoly, PlotLine and PlotPixel** at 256 x 128, 160 and 192 (27 programs): the GSU draws each
  shape where it belongs, but 26 of the 27 pictures come out nearly black. Each program enables HDMA on channel 1 to
  write INIDISP (brightness) from a table, and every frame also starts a general-purpose DMA with MDMAEN = 03h, which
  includes channel 1; fullsnes says only "Do not use channels for GP-DMA which are activated as H-DMA". The core runs that
  GP DMA (65535 bytes of the table into INIDISP, from the power-on byte counter), which dims the screen. With the GP DMA
  skipping HDMA-enabled channels (tried, not kept: it is a question for the console core, not the Super FX), all 27 show a
  blue screen with a white diamond, line or pixel. Which is right on a console is open.

### Checks

`NesTest gsutest` (212 checks, `tools/NesTest/SuperFxTest.cs`, `SuperFxTest.Bus.cs` and `SuperFxTest.Timing.cs`): the ALU and flags of each group,
the ALT prefixes, the branches with their delay byte, LOOP, LINK, JMP and LJMP, the code cache (CACHE and CBR, the cache with
no bank, the Super NES's reads and writes of the cache, the write of GO = 0), the ROM buffer (its wait at both clocks, the old
bank after ROMB, the refetch on INC / DEC R14), RAM words and bytes with odd addresses, RAMBR, the multiplies (FMULT into R4 too), STOP with
R15, the IRQ and its read, GETBH and GETBL; PLOT in 2, 4 and 8 bpp with the plane bytes, the heights and OBJ mode, dither,
transparency, the high-nibble and freeze-high options, the pixel cache's flush rules and merge, RPIX and its wait; the
header (chipsets, RAM size, battery, GSU-1 / GSU-2), the bus ownership (the dummy bytes, open bus and lost writes, the GSU's
waits for a bus, code from the cache without the buses), the window's mirrors, STOP's IRQ through the console (and masked
by CFGR) within two rounds of a counting loop, the H/V IRQ in the refresh, the battery RAM, CLSR's clock ratio, the
instruction timing (the six examples of book II chapter 7 at 21.4 MHz, the pages' figures at 10.7 MHz with their prefix,
loads, stores and the RAM write buffer, ROMB and RAMB waits, opcodes from ROM, a line fill), and a save
state in the middle of a program (the registers, the ROM buffer and the RAM after five more frames, the raw state too).
Every program is built by the test in its own image; no commercial ROM byte is used.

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

- **S-DD1, SPC7110, OBC-1, S-RTC, Satellaview, Sufami Turbo**: separate processors or mappers, not firmware;
  refused as before.

## Errata

Where games showed a public document wrong or incomplete, the finding, its evidence and the proposed correction are in
`docs/site/errata.md` ("Super NES DSP-1: the azimuth's zero and direction", "Super NES and add-ons: details the documents leave open"). Nothing was sent to the documents' maintainers.
