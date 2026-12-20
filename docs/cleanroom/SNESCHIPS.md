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
  angle (0 = straight above it) on the side away from the azimuth (0 = looking east, increasing towards north), the screen is
  Les in front of it, and the ground is Z = 0 in the game's coordinates (X east, Y south, as Target's description gives).
  Raster numbers and H / V count from the screen centre; Vva is the horizon's raster (negative above the centre), Vof 0 when
  the line of sight meets the ground; Raster's A-D are the mode 7 matrix that shows the ground plane on each raster; Project
  and Target are each other's inverses; M is Les / depth (8.8). Where the manual leaves a choice open (the scale of M, the
  numbering of rasters) it was settled by watching games: the commands they send (`NesTest sneschips trace`) and the picture.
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
Suzuka 8 Hours). Known differences: Super Mario Kart's 1-player top view shows a flat floor (the game computes that view's
matrix itself from values that differ from the chip's; the race, the karts and the lower view run); Pilotwings was not driven
past its lesson screens by the scripted input; Ace o Nerae! was on a black screen at the 60 s mark. DSP-2 (Dungeon Master), DSP-3 (SD Gundam GX) and DSP-4 (Top Gear 3000) are
told apart by title (the header does not distinguish them) and are still refused with a message naming the chip.

## Not replaced yet

- **DSP-2, DSP-3, DSP-4** (one game each), **ST010 / ST011** (Seta uPD96050: F1 ROC II, Hayazashi Nidan Morita Shougi),
  **ST018** (Seta ARM: Hayazashi Nidan Morita Shougi 2): refused with a message naming the chip.
- **Cx4** (Mega Man X2 / X3): its program comes from the game ROM; only a 3 KiB data table (reciprocals, square roots, sines,
  tangents, arcsines) is internal. fullsnes gives the table's formulas, so the table can be rebuilt without the chip, but the
  instruction set is only partly documented; refused for now.
- **Super FX, SA-1, S-DD1, SPC7110, OBC-1, S-RTC, Satellaview, Sufami Turbo**: separate processors or mappers, not firmware;
  refused as before.
