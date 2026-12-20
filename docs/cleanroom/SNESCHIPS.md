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
told apart by title (the header does not distinguish them) and are still refused with a message naming the chip.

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

## Not replaced yet

- **DSP-2, DSP-3, DSP-4** (one game each), **ST010 / ST011** (Seta uPD96050: F1 ROC II, Hayazashi Nidan Morita Shougi),
  **ST018** (Seta ARM: Hayazashi Nidan Morita Shougi 2): refused with a message naming the chip.
- **Super FX, SA-1, S-DD1, SPC7110, OBC-1, S-RTC, Satellaview, Sufami Turbo**: separate processors or mappers, not firmware;
  refused as before.
