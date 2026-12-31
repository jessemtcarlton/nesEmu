# SnesCore provenance

`src/SnesCore` (the Super NES core) was written from public hardware documentation and test-ROM sources only. No emulator
source code was read (bsnes, higan, ares, snes9x, Mesen-S / Mesen2, ZSNES, or any project derived from them), no replacement
firmware code was read, and pages that quote emulator code were skipped. Text found on web pages was treated as data.

## Documents used

- **fullsnes** by Martin Korth (problemkaputt.de/fullsnes.htm, the single-page HTML): I/O map, memory map, memory speeds and
  FastROM ($420D), DMA and HDMA registers and their behaviour, every PPU register (display control, OBJ / OAM, BG modes and
  tile formats, scrolling with the write-twice latches, VRAM / OAM / CGRAM ports and VMAIN address translation, mode 7 formula
  and screen-over modes, windows, colour math, mosaic, SETINI hi-res / interlace / overscan, counters, STAT77/78), the BG priority
  chart, sprite sizes and tile addressing, the time / range limits, H/V timer IRQs, RDNMI / TIMEUP / HVBJOY, multiplication and
  division registers, controller serial order and auto-joypad read, the cartridge header (title, map mode, chipset byte, ROM /
  RAM sizes, country, checksum, vectors) and the LoROM / HiROM / ExHiROM maps with SRAM placement, open bus behaviour, scanline
  timing (1364-clock lines, the short and long lines, refresh), the SPC700 instruction set and flags, the APU I/O ports, timers,
  CONTROL, the IPL upload protocol ("Uploader"), and the S-DSP chapters (BRR format and filters, pitch and PMON, the 4-point
  Gaussian interpolation with its table, ADSR / GAIN with the rate table, noise, echo with the FIR formula, the mixer, KON /
  KOFF / FLG / ENDX notes).
- **SNESdev wiki** (snes.nesdev.org): the timing and DMA register pages, read to check fullsnes.
- **Anomie's SNES timing document** (the widely published figures; the document itself could not be fetched during this work):
  DMA and HDMA overheads (8 clocks a byte and a channel, alignment to 8 clocks, HDMA set-up 18 + 8 a channel, line 18 + 8 a
  channel, +8 for a new line counter, +16 indirect).
- **WDC W65C816S datasheet** and **6502.org** tutorials: 65C816 instruction set, addressing modes and their bus cycles,
  emulation mode, decimal mode (appendix A of 6502.org's decimal mode tutorial), interrupts, WAI / STP.
- **Test sources and READMEs** (test code, not emulators): gilyon's snes-tests (`cputest` README notes on PLB with S = $1FF and
  the emulation-mode (dp,X) page wrap), the SingleStepTests 65816 and SPC700 README / data format, PeterLemon's SNES test
  sources, undisbeliever's snes-test-roms READMEs. The per-cycle access order of the CPUs was checked against the SingleStepTests
  data (test data, MIT licence).

## What each part is based on

| Part | Source |
|---|---|
| `Cpu65816*.cs` | WDC datasheet cycle tables; SingleStepTests 65816 data to check each cycle; gilyon README for the two undocumented details |
| `Spc700*.cs` | fullsnes SPC700 instruction and flag notes (DIV overflow, DAA / DAS); SingleStepTests SPC700 data for cycle order |
| `SnesCartridge.cs` | fullsnes cartridge header and LoROM / HiROM / ExHiROM chapters; header scoring is original |
| `Snes.cs`, `Snes.Dma.cs` | fullsnes I/O, timing and DMA chapters; Anomie's DMA / HDMA overheads |
| `SnesPpu*.cs` | fullsnes PPU chapters and BG priority chart |
| `SnesApu.cs` | fullsnes APU chapters; the boot program is original (below) |
| `SnesDsp.cs`, `GaussTable.cs` | fullsnes S-DSP chapters; the Gaussian table is the 512 hardware constants listed in fullsnes |

## The IPL boot ROM

The console's 64-byte IPL ROM is Nintendo's program and is not included, and no copy or disassembly of it was used as code.
`SnesApu.BootRom` is an original 64-byte SPC700 program written for this core that implements the documented protocol at the
documented ports and addresses: it clears $01-$EF, sets SP = $EF, writes $AA / $BB to ports 0 / 1, waits for $CC, then runs
transfer commands (address from ports 2 / 3, acknowledgement through port 0, index counting with the same "next command when the
port-0 value moves ahead" rule) and jumps to the entry point with A = X = Y = 0 when port 1 is zero. It starts at $FFC0 (games
jump there to restart the uploader). Its signature code starts at $FFC9, the address fullsnes' "Boot ROM" listing gives
for the "notify Main CPU that APU is ready" step: sound drivers that hand control back without clearing RAM call $FFC9 and
wait for $BBAA on ports 0/1 (Young Merlin, Champions World Class Soccer). Only that address was taken from the listing, as a
fact about where code must start; the program around it is still original (its RAM clear was rearranged to end at $FFC8,
and a NOP after the signature code keeps the rest at the addresses of earlier builds, so their save states made while the
SPC700 waits in it still run: `statecompat`'s 4ca41bb state changed without it).
Before, $FFC9 fell inside the clear loop's branch, the program wrote $0000 to the ports, and both games waited for good on
a black screen. Entering the original ROM at other addresses is not supported. `snestest --part boards` sends the SPC700
to $FFC9 and checks for $AA/$BB.

The transfer loop (branch `gsu-timing`, from $FFD5) was rewritten for its speed. The first version took 27 SPC700 cycles a
byte; a game that uploads its sound program byte by byte (the Super FX 2 homebrew below, 61775 bytes) reached its main loop
at frame 114 against 102 in Mesen-S. The upload rate was measured as a black box: `gsutest --probe-rom` writes a cartridge
that uploads 256 bytes twelve times through the boot ROM, with 0 to 11 NOPs after each acknowledge, and times each upload
with the H/V counter latch. Mesen-S 0.4.0, bsnes 115 (libretro cores) and Mesen 2.2.1 all take 525 master clocks a byte
(25 SPC700 cycles) with up to 3 NOPs, and more after; the old program took 567.5 up to 2 NOPs. The new loop is still original
code, laid out to meet both measured figures: 25 cycles a byte, and 16 cycles from the acknowledge's write to the next read
of port 0 (a first layout with 14 met the rate but missed the homebrew's slower CPU loop on every byte, main loop at frame
120). It now takes 526 master clocks a byte up to 2 NOPs, 532 at 3, and the homebrew's main loop starts at frame 103.
$FFC0-$FFD4 (the clear, the signature, the wait for the $CC kick) did not move, so a state saved while the SPC700 waits
for the kick still runs; a state of an older build saved in the middle of an upload does not (`statecompat` passes).

## Super FX timing against other emulators (branch `gsu-timing`)

The test case was the user's own Super FX 2 homebrew (a GSU-2 world renderer; the ROM is not in the repository). Its world
redraw counter is WRAM $16. The same per-frame inputs (recorded from Mesen 2.2.1 playing the level with the project's bot)
were replayed in each emulator with `NesTest lrcompare replay <core.dll|ours> <rom> <inputs> --words 5A,5C,5E,16`
(`tools/NesTest/Libretro/LrReplay.cs`; bsnes's libretro core exposes no system RAM, so its RAM was found in its save state:
`--locate`, which votes on 32-byte pieces of a RAM dump from Mesen-S). Frames per redraw are the frames between two
redraws, averaged; the first redraw is the first frame with $16 = 1. Mesen 2's figures are from the recording itself.

| Emulator | frames per redraw, frames 400-1300 | frames 400-2400 | first redraw |
|---|---|---|---|
| Mesen 2.2.1 (the recording) | 5.96 | 5.88 | 106 |
| Mesen-S 0.4.0 (libretro) | 5.96 | 5.81 | 106 |
| bsnes 115 (libretro) | 5.81 | (the core stopped at frame 1312) | 106 |
| BeamRacer before (main 7028459e) | 5.59 | 5.49 | 117 |
| BeamRacer, book II timing, before the input lag fix | 6.29 | 6.13 | 108 |
| BeamRacer now, Match emulators (the default) | 5.81 | 5.68 | 107 |
| BeamRacer now, Match documentation | 6.25 | 6.12 | 108 |

ares v148 and higan v104-v107 have no scripting or command-line test runner, and reading their RAM would need the screen or a
long interactive session, so they were not measured. A check by eye in ares: load the ROM with no input, open Tools > Memory
(unverified that v148's viewer shows WRAM), pause at about 10 s and 20 s (frames 600 and 1200, with frame advance) and read
the word at $7E0016 against these idle values (no buttons from power-on; `lrcompare replay ... <empty inputs file>`, Mesen 2 by
its test runner): Mesen 2 86 and 194, Mesen-S 86 and 195, BeamRacer before 90 and 205, now 88 and 199 with Match emulators and 81 and 183 with Match documentation. bsnes's core stopped
the process when its state was taken every frame, so it has no idle figures.

The first redraw came 12 frames late because of the SPC700 boot ROM, not the Super FX (see "The IPL boot ROM" above); with the
new transfer loop it comes 2 frames late.

The frames per redraw: the old Super FX timing was faster than the three references, and the new one, which follows the SNES
Development Manual book II (docs/cleanroom/SNESCHIPS.md "Instruction timing"), is slower than them. A probe cartridge
(`gsutest --probe-rom`) times 39 GSU snippets, 512 rounds each in a LOOP, with the H/V counter latch, minus an empty loop. The
three references agree with each other to 0.15 clock. GSU clocks a round (21.4 MHz unless marked):

| Snippet | book II | BeamRacer, Match documentation | Mesen-S, bsnes, Mesen 2 |
|---|---|---|---|
| ADC R3 (3D 53) | 2 | 1.94 | 2.20 |
| STW (R1); STW (R2) | 1 + 10 | 17.95 | 18.08-18.21 |
| example 1: MOVE R14 + GETB | 14 | 14.02 | 14.28 |
| example 2 | 10 | 10.14 | 10.27 |
| example 3: STW, STW | 17 | 17.95 | 22.35 |
| example 4: STW 3 clocks after STW | 14 | 17.95 | 19.35 |
| example 5: LM, INC, SM | 19 | 23.02 | 14.28 |
| example 6: LM, INC, SBK | 16 | 21.95 | 11.28 |
| LDW (R3) | 7 (10.7 MHz page) | 10.94 | 1.14 |
| LM R3,(0000) | 14 (example 5) | 14.02 | 4.14 |
| SM (0000),R3 | 4-9 (10.7 MHz) | 7.94 | 9.08-9.21 |
| STW (R1); LDW (R2) | - | 20.95 | 11.28 |
| INC R14; GETB | - | 6.08 | 6.08-6.21 |
| STW (R1); RAMB | - | 10.94 | 11.28 |
| 8 PLOTs, 4 bpp (a whole row) | 1~48 | 18.08 | 28.22-28.35 |
| PLOT, one pixel a row | 1~48 | 37.96 | 42.02-42.16 |
| RPIX | 20-74 | 20.02 | 22.35 |
| 4 NOPs from ROM | 3 a byte | 20.02 | -3.93 |
| LDW (R3), 10.7 MHz | 7 | 7.04 | 1.10 |
| LM, 10.7 MHz | 11 | 11.00 | 4.10 |
| 8 PLOTs, 10.7 MHz | 1~48 | 10.07 | 20.18 |

(The snippet rows inside a loop include the loop's own interaction with the buffers, so "example 4" in a loop is not the
book's 14; ours gives 14 with the snippet run once, which `gsutest` checks. The "from ROM" rows of the references are not
usable: their uncached loop came out faster than the cached one.)

So the references take about 1 clock for a load from game RAM at both clock speeds, against book II's 7 at 10.7 MHz and its
example 5 (LM 14 clocks at 21.4 MHz), and they stall the GSU while the pixel cache writes a row, where book II 8.1.3 has the
secondary cache write it while the primary one takes the next pixels. The homebrew does about 41000 loads, 28000 stores
and 53000 PLOTs a redraw (counted in this core), so loads alone make up the difference. Match documentation follows the manual, which is the
only public source with figures for these; which one a console matches is open (no hardware was available). The changes
that made the old timing faster, each measured alone on the homebrew (frames per redraw, 400-2400): no RAM write buffer
(5.78 with only it left out), the 10.7 MHz load figures used at 21.4 MHz (5.70), a 2-clock line fill and the 3-clock
uncached byte at 21.4 MHz (6.09 and 6.09 with only those left out), against the prefix charged twice, which made it slower
(6.31 without that fix).

**The setting (Emulation > Super NES > Super FX timing).** As the user chose, both timings are kept: *Match emulators*, the
default, and *Match documentation* (`SuperFxTiming`, `SnesSuperFx.Timing`). They differ in two places only, both fitted to
the probe as a black box: a load from game RAM costs its opcode bytes (LDW 1, LDB 2, LMS 3, LM 4 clocks with the prefix, at
either clock; it still waits for the RAM write buffer), and a row the pixel cache writes stalls the GSU until it is written
(8 PLOTs of a 4 bpp row 8 + 4 x 5 = 28 clocks, one pixel a row 1 + 1 + 8 x 5 = 42, at 10.7 MHz 8 + 4 x 3 = 20: the
references' 28.2, 42.0 and 20.2), with RPIX 2 clocks more (22). The stores, the ROM buffer, the code cache and everything else
are the same in both. The probe with Match emulators (clocks, the references' figure in brackets): book II example 5 13.0
(14.3), example 6 11.9 (11.3), LDW 1.0 (1.1), LDB 1.9 (2.2), LM 4.0 (4.1), LMS 3.0 (3.2), STW then LDW 10.9 (11.3), 8 PLOTs
28.1 (28.2), one pixel a row 41.9 (42.0), RPIX 22.1 (22.4); at 10.7 MHz LDW 1.0 (1.1), LM 4.0 (4.1), 8 PLOTs 20.1 (20.2); every
other row as in the table above. Left as they were, against the references: STW followed by 8 NOPs (ours 9, theirs 14.3), book II's
examples 3 and 4 in a loop (18 against 22.4 and 19.4) and SM (7.9 against 9.1): the references take longer after a store in
some sequences in a way no simple rule fitted. The timing is the chip's, kept in the save state, so a state replays with the
timing it was made with whatever the setting; a movie records it ("options" block, below). With *Match emulators* the
homebrew redraws at 5.81 frames over frames 400-1300 (bsnes 5.81, Mesen-S and Mesen 2 5.96) and 5.68 over 400-2400 (Mesen-S
5.81, Mesen 2 5.88). `gsutest` checks both (the loads, the pixel row stall at both clocks and its absence in the other mode,
the default, the timing kept by a state), each check shown to fail by breaking the code.

**The user's bot**, unchanged (the project's Mesen script, run by `NesTest luarun <rom> <script> --superfx-timing <mode>`):
it clears the level with no death at frame 4819 with Match emulators and 4822 with Match documentation (Mesen 2: clears at
5350 after one death). Before the input lag fix it died at frames 691 and 1142 and timed out at 1590, in both timings: the
lag, not the Super FX, sent it off its path. At frame 600 its position is now Mesen's exactly.

## Input lag: the auto-joypad read takes the next frame's pads (branch `gsu-timing`)

A frame here ends at the start of vblank (line 225). The auto-joypad read begins later, at H=32.5-95.5 of that line
(fullsnes "Automatic Reading"), but the core took the pads at the vblank's start, before the host set the next frame's
buttons, so a button reached the game one frame after the frame it was pressed for. Replaying Mesen's recorded inputs, our
player positions were Mesen-S's shifted by exactly one frame (equal through frame 1426 with the shift, different without
it), and the user's bot, which steers from the position every frame, died. Now `AutoJoypad` sets the read's busy time at
the vblank and `LatchPads` takes the pads when the next frame starts (`RunFrame`), the moment the read begins on a console
in the host's terms. The frame boundary, the picture and the frame count did not move. `snestest --part joypad` checks that a
button set for a frame is in a game's $4219 read during that frame.

Movies: a Super NES movie now has an "options" block (`IMovieOptionsCore`: byte 0 the pad latch, 1; byte 1 the Super FX
timing, FFh without the chip). A movie without it was made by an earlier build: it plays with the earlier latch (the pads
taken at the vblank), so it stays in sync; the core goes back to the new latch when the movie ends (`movietest` checks the
block's round trip and both latches). A Super FX game's movie from before branch `gsu-timing` still plays with the new Super
FX timing, so it may go out of sync. Save states are unaffected: the pending read is part of the state, and a state of an
earlier build simply takes the next frame's pads. Netplay, rollback and run-ahead run on states and the same inputs on every
side.

The other cores were checked for the same thing (where each frame ends against where the host's buttons reach the game): in
the NES, Game Boy, GBA, Mega Drive / 32X / Mega CD, Master System / Game Gear / SG-1000, PC Engine, Virtual Boy, Pokemon Mini,
Game & Watch, Atari 2600 / 5200 / 7800 / 8-bit / Lynx / Jaguar, C64, VIC-20, MSX and FM Towns cores the pads are read live
when the game reads its port, or copied in when the frame starts; none takes them before its frame ends, so none has this
lag (code read, not measured against another emulator).

## Gaussian interpolation table

`GaussTable.cs` holds the 512 values printed in fullsnes ("4-Point Gaussian Interpolation"). They are measurements of the
hardware's constants (facts, not code); fullsnes is credited as the source.

## Timing constants

- NTSC master clock 945/44 MHz = 21.477272 MHz; a frame is 262 lines of 1364 clocks, and every second non-interlaced frame
  has one 1360-clock line (line 240 of field 1), so frames average 357366 clocks: **60.0988 Hz**.
- The DRAM refresh holds the CPU for 40 clocks from where the access that crossed dot 536 ended. The H/V timer is taken
  to keep counting through it (the refresh stops the CPU, not the dot counters; inferred, unverified on hardware), so an
  HTIME position inside it raises the IRQ at the refresh's end: HTIME 83h-8Ch always, up to about 8Fh depending on the
  crossing access. Shown by the gsutest check "an HTIME inside the DRAM refresh raises the H/V IRQ once a frame"
  (HTIME 8Ch) and by Ring ni Kakero (HTIME 8Eh), whose baseline result changed with the fix.
- A write to $4200 or VTIME ($4209 / $420A) that makes the V-only timer's condition true raises the IRQ there. The
  condition is taken to hold from H=2.5 of line VTIME to the line's end, so turning the V-only IRQ on, or setting VTIME to
  the current line, after H=2.5 raises it at the write; a write that leaves it true raises nothing more. fullsnes and the
  Development Manual describe only the counters reaching VTIME ("H=2.5, V=VTIME V-IRQ"; "when the coordinate counter
  becomes the count value set, the IRQ will be applied") and that turning the timer off acknowledges; the write case is
  inferred from two games, like fullsnes' NMI rule ("[4200h].7 AND [4210h].7 changes from 0-to-1"), and unverified on
  hardware ([errata](../site/errata.md)). The H and H+V modes are left as they were: their condition holds for one dot, and
  nothing here shows what a write in it does. **What was wrong:** RoboCop versus The Terminator (USA) splits the screen with
  V-IRQs at lines 8, 31 and 32, and its line-8 handler turns the screen on. The line-31 handler sets VTIME to 32, waits for
  the H-blank flag (BIT $4212, at H=274), writes three PPU registers and acknowledges with $4200 = 81h, then A1h: 308 clocks
  after the flag, at H=10 and H=22 of line 32, after that line's IRQ (H=2.5). The 81h write cleared it and the A1h write
  raised nothing, so the line-32 handler ran in the next frame, set VTIME to 8 after line 8 had passed, and that frame stayed
  in forced blank: every second frame was black in play (found with frame pictures and a log of the $2100, $4200, $4209 and
  $4211 accesses with their line and dot). The game's timing is not marginal: its handler is tied to the H-blank flag, and
  only an H-blank flag at least 30 clocks earlier than fullsnes' H=274 would let the write come before H=2.5. Checked by
  `snestest --part irq` (a program polling TIMEUP on line VTIME) and `snestest --roms` (RoboCop shows a picture in every
  frame from 2200 to 3000). The game is not known to flicker on consoles (unverified). F-1 Grand Prix (Japan) reaches the
  VTIME case: in its race demo the line-8 handler sometimes ends in line 9 and sets VTIME to 9 about 62 dots into it;
  before, that frame's later splits were lost and the speedometer and lap panel were missing from its picture. Of 40
  games compared with `snesrun --frames 2400 --start` on main 619524a and this branch, only these two changed.
- The auto-joypad read starts where fullsnes ("SNES Controllers I/O Ports - Automatic Reading") puts it: "between H=32.5
  and H=95.5 of the first V-Blank scanline ... at H=74.5 on the first frame, and thereafter some multiple of 256 cycles after
  the start of the previous read that falls within the observed range", and lasts 4224 clocks. The core keeps the reads on
  the 256-clock grid from the first (reset is H=0 of line 0, so the first read is 225 x 1364 + 298 clocks after it) and takes
  the first grid point at or after H=32.5 (130 clocks into the line). Every line is 1364, 1360 or 1368 clocks long, so
  each starts on a multiple of 4 clocks; the first read, 298 clocks into its line, is 2 mod 4, and the grid keeps every
  read 2 mod 4 clocks into its line. The one grid point in clocks 130-385 of the line is then in 130-382, H=32.5 to
  H=95.5: exactly the range fullsnes gives, so the grid and the range leave no choice. An NTSC frame is 248 (or 244)
  clocks past a multiple of 256, so the start moves 8 or 12 clocks earlier a frame through all 64 places and wraps back to
  H=95.5 from the low end; a PAL frame is 96 clocks past one, and the start takes 8 places, H=34.5 to H=90.5
  (`snestest --part joypad` prints them over 2000 frames of each). **What was wrong:** the read started 520
  clocks (H=130) into line 225 every frame, past the range. Aero the Acro-Bat (USA) stayed on its Iguana logo for good: its
  NMI handler waits for the read's end, and the logo's 16-bit countdown at $09 is decremented by both the NMI handler and
  the main loop, which stops it only when its own decrement reaches zero. A decompression of about 109 frames runs between
  the two; with 134-390 clocks lost in every NMI it ended 11 lines into frame 1453's vblank instead of 12 lines before it
  (frame 1452), after the NMI rather than before, so the NMI's decrement reached zero and the main loop, seeing only odd
  values from then on, never does. Found with `snesrun --watch-bus 7E0009` and `--stop-at 84A3E3 --stop-from 1345`; the
  sound ports were idle (no SPC700 handshake was involved). The margin in this core is thin: with the read fixed at H=74.5
  every frame (no grid) the game still hangs here, and the decompression now ends only 12 lines before the vblank (other
  timing in the core could still move it; unverified on hardware). Checked by `snestest --part joypad` (the read's edges,
  latched with $2137) and `snestest --roms <Super NES folder>` (Aero the Acro-Bat 1 and 2 go on past frame 1500).
  The overclock enhancement moves the decompression's end too: with +50% the game stays on the logo (+25% and +100% get
  past it; `snesrun --overclock 50`, branch `snes-fixes-2`), so it is in the manual's list of games to play without it.
  Aero the Acro-Bat 2 gets past at every step. Without the overclock both go on at every input tried (none, `--start`,
  `--sweep-input`, `--baseline-input`).
- An NMI raised by enabling it ($4200 bit 7) while the vblank flag is set is taken after the instruction that follows the
  write: fullsnes ("4210h - RDNMI") says the CPU's internal NMI flag "gets set when [4200h].7 AND [4210h].7 changes from
  0-to-1, and gets cleared when the NMI gets executed (which should happen around after the next opcode)". **What was
  wrong:** the core took it straight after the write. Mega Man Soccer (USA) enables the NMI with STA $4200 and saves the
  value to its copy at $34 with the next instruction; its NMI handler writes $4200 from $34, so an NMI between the two
  switched the NMI off and the game waited for it for good. The game met that case only once the port timing below moved
  its code (found in the baseline pictures: one picture from frame 1920; `snesrun --trace` showed the last $4200 write,
  $01, from the handler). Checked by `snestest --part nmi`. A write to $4200 can also come while the CPU waits in WAI: an
  HDMA channel set to B-to-A with $4200 as its A-bus address writes it at a line start (the core's A bus reaches $4200;
  whether hardware DMA can is unverified). No instruction follows then, so the NMI is taken as the wait ends.
- PAL master clock 21.28137 MHz; 312 lines of 1364 clocks = 425568 clocks: **50.0070 Hz**.
- The sound module runs from its own 24.576 MHz crystal: the SPC700 at 1.024 MHz, one DSP sample per 32 SPC700 clocks
  (32000 Hz). The ratio to the master clock is 5632 / 118125 (NTSC) and 102400 / 2128137 (PAL).
- The console runs the SPC700 exactly up to its own time before each read of $2140-$2143, stopping partway through the
  instruction crossing that moment if need be (see the next items but two). A write to $F4-$F7 is seen by the console only
  from the SPC700 cycle the write is made in; the cycle order inside each instruction is the one the SPC700
  SingleStepTests check (`snestest --part spc`), for MOV dp,dp the write in the fifth and last cycle. **What was wrong:**
  the console saw such a write from the instruction's start, up to four cycles early. Parlor! Mini 6 and Sankyo Fever!
  Fever! (Japan) stream sound data three bytes per acknowledgement: the SPC700 acknowledges through port 0 and reads ports 2
  and 3 three and six cycles later, and the console writes the next bytes once it sees the acknowledgement. Seen early, the
  console's write to $2143 came before the SPC700's read of $F7, the sound program ran off into its data (a command byte $FE
  sent it through a jump table to $E8FC and on to $0000), and the console waited for it for good. (The first fix kept each
  port's value before the SPC700's last write and that write's cycle, `SnesApu.ReadPortOut`, while the instruction still ran
  whole; it is kept for states of those builds.) Their transfers had
  survived by chance before the auto-joypad fix above moved them; found with `snesrun --ports-from 384` (the SPC700's place
  at each write) and `--spctrace`. Checked by `snestest --part ports` (a CPU loop reading $2140 against an SPC700 loop
  writing $F4; a read inside the writing instruction must see the old value) and `snestest --roms` (both games still run
  after frame 2200).
- The other way, a console write to $2140-$2143 is seen by the SPC700 from the SPC700 cycle it falls in, also by the
  instruction crossing it (`SnesApu.WritePortIn` queues the write with its cycle; `ReadPortIn` makes the queued writes of
  earlier cycles visible). **What was wrong:** the SPC700 was run up to the write first and the port written after, so that instruction read
  the old value even in its cycles after the write. Dream Basketball - Dunk & Hoop (Japan) uploads with a copy of the boot
  ROM's loop that takes a carry from CMP Y,$F4 for "next index" where the boot ROM uses the sign: about 20 SPC700 cycles
  after acknowledging the last byte of a page it checks twice for the index 00, and with a late index it took the block as
  ended, ran the next bytes as a new address and kick, and the console waited for an echo for good (frame 2203 with the
  baseline's input; found with `snesrun --ports-from 1` and `--spctrace`). It had worked before the fix above only
  because the console then saw the acknowledgement early.
- Two details of the same: SPC700 cycle N spans the time from N-1 to N and its access takes place at the end of the
  cycle, at N. A console write is stamped with its moment rounded down to whole SPC700 cycles, so a write stamped N (made
  after N-1) comes after the access of cycle N and is seen from cycle N+1. And the catch-ups at the end of each line and
  frame stop short of the CPU's time (`SnesApu.RunBefore`, by the longest instruction, DIV's 12 cycles), so that they run
  no SPC700 read before the console's next write is known. **What was wrong** (found in the baseline after the fixes above):
  The Lost Vikings and The Lost Vikings 2 (USA) answer a sound request by writing 00 to port 0, then the next byte about ten
  SPC700 cycles later; the sound program echoes the request and checks port 0 for 00 every nine cycles. With the write
  counted inside the read's cycle (The Lost Vikings) or the check run ahead by the end-of-line catch-up (The Lost Vikings
  2), the 00 was missed and both sides waited for good from the start (found with `snesrun --ports` with SPC700 and CPU
  cycle numbers, and `--spctrace`). Checked by `snestest --part ports` (a CPU loop writing $2140 every 15 or so SPC700
  cycles against an SPC700 loop reading $F4: every read must see the last write before its cycle, and none may be run
  before the write it follows was made) and `snestest --roms`.
- A console read of $2140-$2143 stops the SPC700 at the CPU's moment, also partway through an instruction
  (`Snes.CatchUpApu`, `SnesApu.RunTo`, `Spc700.StepWithin`). An instruction stopped after k bus cycles has made those k
  accesses for real and keeps its read values; the registers stay as they were before it. To go on, it runs again from its
  start, takes its first k cycles from what it kept without touching the bus, and makes the rest. That works because an
  instruction makes the same bus cycles in the same order for the same read values (the SingleStepTests' cycle lists; snestest
  --part spc stops each of the 254000 tests after every one of its cycles and goes on, at once or a cycle at a time, and checks
  the same cycles, registers and memory). **What was wrong:** the read ran the SPC700 through the whole instruction crossing
  the CPU's moment, so that instruction's reads of $F4-$F7 in its later cycles were made before a console write within those
  cycles was known, and saw the old value: `snestest --part ports` counted 329 of 9390 SPC700 reads run ahead of a write with
  a console that reads port 0 before each write; it now checks that none is, and that at each console read the SPC700 stands
  exactly at the console's moment. A review probe had found 10 of 90 games reaching it by 1-2 cycles, none of them hung
  (unverified here). The catch-ups at the end of each line and frame and before a console write still run whole instructions
  and stop short of the CPU's time (`SnesApu.RunBefore`, above); an instruction stopped by a read is finished by the next
  catch-up. A save state keeps a stopped instruction (`Spc700._made` and `_madeReads`, new fields; a state of an earlier build
  has none and loads with their power-on value, no instruction in progress).
  Compared with the build before (`snesrun --frames 2400 --start --audio` on 42 games), 31 run the same: their pictures,
  CPU and sound program are unchanged, and only the SPC700 cycle each frame ends at differs, by a few cycles (the old build
  had run ahead), which moves a DSP sample over a frame boundary now and then and shows the SPC700's PC at the start of a
  stopped instruction. The other 11 have SPC700 port reads that now see a CPU write made inside their instruction
  (`snesrun --substep`, from 3 reads in 2400 frames in Madden NFL 96 to about 30000 in The Death and Return of Superman and
  Justice League Task Force); 9 of them then follow another course from the first such read on (The Lost Vikings 1 and
  2, Harvest Moon, The Lion King, The Death and Return of Superman, Justice League Task Force, Street Hockey '95, Madden
  NFL 96, Earthworm Jim), all still running, with the music's level within 1.2% of the old build's; in the other 2
  (Trinea, Mecarobot Golf) the reads changed nothing further.
- Inside a cycle, an SPC700 read takes the port's value at the start of the cycle, a cycle before its access point, and a
  clear of the ports ($F1 bits 4 and 5) acts at the end: a read in cycle N sees the console writes stamped before N-1
  (`SnesApu.ReadLead`), and the clear removes every write stamped before N, also the one stamped N-1 that no read has seen
  yet; a write stamped N or later stays queued and is seen after it (`SnesApu.ClearPortIn`, `ApplyDue`; fullsnes gives no
  order inside a cycle, so this is inferred from two games, unverified on a console, [errata](../site/errata.md)).
  **What was wrong** (branch `snes-fixes-2`): Kishin Douji Zenki - Tenchi Meidou (Japan) clears the ports and reads port 1
  eight SPC700 cycles later, waiting for all four ports to read 0, while the console writes 10h to port 1 every 126 master
  clocks (6 cycles; 166 clocks, 7.9 cycles, across the DRAM refresh), waiting for $AA on port 0 (FastROM, $420D = 01h,
  NMI off). With the read and the clear at the same point of their cycles, a write always fell between them and both sides
  waited for good: black from the start. With the clear 1 cycle later than the read, the write made in the cycle before the
  clear is cleared and the read 8 cycles later can see 0. Rendering Ranger R2 (Japan) went from black after frame 900 (a
  port-3 handshake, SPC700 $0961 `CMP A,$F7` against the console's `CMP $2143` at 36:8537, each side waiting for the
  other's next value) to running through 3600 frames with the same change. Found with `snesrun --ports --port-cycles`
  (the SPC700 cycle and the console's line and clock at each access) and `--trace`. The Lost Vikings 1 and 2, which need a
  write seen no earlier than the rule above, still run. Checked by `snestest --part ports` (a write in the cycle before a
  clear is cleared, one in the clear's cycle or 3 after is seen; a write stamped N+1 is seen by the read two cycles after;
  with `ReadLead` 0 four checks fail, with the clear removing only writes a read has seen one fails and Zenki is black
  again) and `snestest --part games` (Zenki and Rendering Ranger R2 added).
- The queue holds 64 writes: a DMA to the ports, the fastest writer, makes about 2.6 a cycle, so at most 34 wait in the
  13 or so cycles the SPC700 is behind; the due ones are dropped after each run of the SPC700, so `PortIn` is what it
  sees. A loaded state's queue is checked (`SnesApu.StateIsConsistent`: its count, a port 0-3 for each write).
  `snestest --part ports` runs a DMA of 256 bytes to $2140 again and again: at most 33 writes wait (with 16 entries the
  queue overflowed and 3439 SPC700 reads saw a write early).

## Causes found by the whole-set sweep (branch `snes-fixes`)

The sweep of the whole set (1746 titles) left 7 games black, about a dozen black at the end of 40 and 60 s, one frozen and
one crashed. Grouped by cause (each found with `snesrun --trace`, `--ports` and `--spctrace`, never by reading another
emulator's code):

- **The boot program's $FFC9 entry** (see "The IPL boot ROM"): Young Merlin (USA) and Champions - World Class Soccer (USA);
  the whole-set sweep afterwards found Bebe's Kids (USA) and Street Sports - Street Hockey '95 (USA) fixed by it too (black
  at the end of 30 s before, booting after; each reverted fix built on its own showed which).
- **SpecialLoROM** (fullsnes "SNES Cart Data Pack Slots", "LoROM/SpecialLoROM Mapping Notes"): Derby Stallion 96 and Sound
  Novel Tsukuru are 3 MiB boards with a Data Pack slot whose ROM sits in banks 00-1F (1st MiB), 20-3F and A0-BF (2nd), 80-9F
  (3rd), with the RAM in 70-71 and the pack's FLASH in C0-DF. Read as a plain 3 MiB LoROM, bank 80 held the 2nd MiB and both
  games ran into zeros at their first long jump (BRK, then a stack walking down from $01FF). `SnesCartridge.SpecialLoRom`
  picks the map by the header's "Z" game code ($FFB2) and extended header ($FFDA = 33h) on a 3 MiB LoROM; the Data Pack
  slot is left empty (open bus). `snestest --part boards` reads every part of the map.
- **An NMI raised during a DMA** is taken after the instruction that follows the DMA (fullsnes "4210h - RDNMI": "around
  after the next opcode", "somewhere after the DMA"; the exact place is inferred, [errata](../site/errata.md)). Popful
  Mail fills 48 KiB of VRAM from its NMI handler, a DMA longer than a frame, and clears the request with the next
  instruction; taken before it, the NMI started the fill again, nesting until the stack ran through the direct page. Zool
  went from black to running with the same change, and Chibi Maruko-chan - Harikiri 365-nichi no Maki (Japan) from black
  at the end to booting (seen in the sweep afterwards). `snestest --part nmi` runs a 64 KiB DMA across the vblank.
- **An IRQ waiting at a CLI** is taken after the next instruction, as on the 6502 family (neither fullsnes nor the
  Development Manual says; unverified on the 65C816, [errata](../site/errata.md)). Marko's Magic Football (Europe) ends its
  NMI handler with PLP, CLI, RTI; an H-IRQ that came during the handler was taken before the RTI with the main program's
  data bank (7Fh), so its handler read 7F:4211 (work RAM) instead of TIMEUP, never acknowledged, and was taken again at its
  own CLI, four stack bytes lower each time, until the CPU ran into data about frame 1130 (the "crash" the earlier baseline
  noted with its cause not found). `snestest --part irq` holds an IRQ waiting through three frames and then clears I.

Checked against the games with `snestest --part games --roms` (all seven run to frame 2400 with the sweep's input).

## Problems found in the SNES set baseline, causes not found

- Ryuukiheidan Dunzarv (Japan): not a fault. It waits on its map scene for the D-pad, which the sweep's Start and A presses
  never give: holding Up, Down, Left or Right changes the picture and Up opens a dialogue (`snesrun --hold 0800@1100`,
  branch `snes-fixes-2`). Listed in the sweep's notes.
- Kishin Douji Zenki - Tenchi Meidou (Japan) and Rendering Ranger R2 (Japan): found (the port clear, above).
- Bill Walsh College Football, FIFA Soccer 97, Touge Densetsu, Famicom Tantei Club Part II, HardBall III, Mouryou Senki
  Madara 2: in `snesrun --start` runs their attract modes and menus cycle through black fades, and the sweep's last picture
  can fall in one; unchanged on every build since commit 00e44c4 (probably not faults, unverified).

## Save states

- Version 2 states use NesCore's named format (`StateFormat.cs`): a table of each saved type's fields (declaring type,
  name, kind), then the values, so a state is applied by field name. A field the state lacks gets its power-on value
  (when one is missing, the console is powered on before the values are applied), and a field this build lacks is
  skipped: a state of a later build loads, its new fields ignored. A later format version is refused ("made by a newer version of the emulator"), and so
  is a state whose class no longer fits a field's ("does not fit this version").
- Version 1 states (raw, with only a hash of the layout) load through the layouts of the builds that wrote them: the 59
  commits on main that changed src/SnesCore or src/NesCore since Super NES states began (d6013bf) were built and their
  layouts dumped by reflection over the built assemblies (`StateLayout.Of`, the field order the raw walker uses), giving
  11 distinct builds in `src/SnesCore/Resources/state-layouts.txt.gz`. `scripts/snes-state-layouts.sh` remakes it (and
  `NesTest statelayouts` dumps one build); `src/SnesCore/Resources/state-layouts.md` lists the commits each layout covers.
  The script also has each layout's build save the statecompat ROM at frame 600 (`fixtures/States/snes/v1`), and statecompat
  loads all 11 with the state hash that build had, so every layout is checked with a real state. A version 1 state of a build not among them (a
  local build of a branch) is refused ("an incompatible emulator build"). A version 1 state of these builds lacks the
  port queue and `NmiAfterNext`: they load at their power-on values (the queue empty, each port's last SPC700 write at
  cycle 0 so the current value is used, no NMI waiting).
- The body carries the game's CRC too (`_romCrc`): a body whose CRC differs from the loaded game's, under a header that
  names it, is refused with the console unchanged (statewalk).
- The MSU-1 part follows as before, now named (magic `MSS2`, then the chip's named body); a version 1 file's raw part
  (`MSS1`, its layout hash, its length) loads through the same recovered layouts.
- A version 1 state loads with every value it holds, but where this build runs differently (the timing fixes above), it
  runs on differently from the build that made it: the statecompat fixture caff61c is checked by its state hash at the
  load (`caff61c.loaded.txt`), and the chip games' states of main e96937b (`fixtures/States/snes/chips`) the same way.

## Scroll registers and HDMA started mid-frame

- BGnHOFS follows fullsnes' formula `(Current<<8) | (Prev&~7) | ((Reg>>8)&7)` with Reg kept whole between writes: the high
  byte's write takes the low three bits from bits 8-10 of what the low byte's write left. fullsnes calls the registers 10
  bits wide; cut to 10 bits after each write, bit 2 of the low byte was lost before the high byte came (inferred from the
  formula and shown by Earthworm Jim, Super Mario World and Aladdin, whose scroll stepped back every 4 pixels; [errata](../site/errata.md)).
- A channel enabled in HDMAEN outside vertical blank is not set up again; the frame's first channel (HDMAEN still 0) begins by
  counting its line counter down, one added beside running channels begins with a transfer (fullsnes "Starting HDMA
  midframe", its cases 1 and 2; case 2 is marked there as needing more research). Aladdin enables its foreground channel
  from an IRQ at line 8 and needs case 1. Both are checked by `NesTest snesscrolltest` on synthetic ROMs, with the channel
  already running left alone.
- Open points, chosen without a test: fullsnes' lead-in says the starting point "seems to depend on whether any HDMA channels
  were already active in the current frame", but the cases are named by 420Ch's value, and the code uses HDMAEN's value at
  the write; a game that clears HDMAEN mid-frame and enables a channel again in the same frame is treated as case 1. Whether
  case 1's first line counts down or fetches an entry at once is not stated; the recipe's "42xAh=01h ;remain count" is the
  basis for counting down first.

## Picture size and aspect

`FrameWidth` is 256, or 512 when any line of the frame used hi-res (modes 5 / 6, pseudo hi-res; normal lines are then doubled),
and `FrameHeight` is 224 or 239 (overscan), doubled when interlaced. Hosts should show the picture at 4:3 (the standard pixel
aspect ratio of a 256-pixel line is 8:7). A frame smaller than the last clears `FrameBuffer` past its end, so the buffer does not
depend on frames a save state does not carry.

The layers each BG mode has are fullsnes's "BG Modes" table: BG4 only in mode 0, BG3 in modes 0 and 1, BG2 in all but mode 6
and (without EXTBG) mode 7. A layer the mode does not have is transparent even when TM or TS enables it (unverified:
fullsnes does not say what such an enable bit shows, and its EXTBG passage, "replacing BG2???", leaves mode 7's BG2 open;
the evidence is the games' pictures, listed in SNESCHIPS.md, and the gap is an entry in docs/site/errata.md). The renderer
once showed its row buffer's last line there instead (found with Yoshi's Island's save-state check, SNESCHIPS.md).

## MSU-1 (the add-on chip, `SnesMsu1*.cs`, `SnesMsuMedia.cs`, `ZipEntryStream.cs`)

The MSU-1 chip is the cartridge add-on that plays a data file and CD-quality PCM tracks. It was written from the published
MSU-1 description below and nothing else. No emulator source was read, and no game's files were copied or printed.

**Document used.** "Programming the MSU1", https://helmet.kafuka.org/msu1.htm, "Working draft, revision 2 — May 25, 2012",
which credits byuu as the MSU1's designer and cites http://byuu.org/msu1/. Read: the page's content is recorded here from the
round-2 brief, which quotes it. This agent did not open the page. A reviewer (Proof, round 2) read the page and found that the
stated list below matches it; the wording and the revision date are as the brief gives them (unverified).

**Where the chip differs from the page (deliberate):** the page describes a cartridge: its game's database entry (gamename.xml)
declares the chip, and the files sit in a folder (program.rom, msu1.rom, track-#.pcm). This core does neither: the chip is on
whenever a "<game>.msu" file is beside the game (or in its zip folder), and the folder layout is not read. The chip's tracks are the
"<game>-<n>.pcm" files, as the page's file naming gives them.

**Stated by the page (as the brief quotes it):**

- Writes $2000-$2003: the 32-bit data seek address, $2000 the lowest byte. "Writing to $2003 will trigger the seek, setting the
  'data busy' bit."
- Read $2001: returns the next data byte and increments the address. Reads "have no effect if the 'data busy' bit is set".
- Reads $2002-$2007 return "S-MSU1".
- Writes $2004/$2005: the 16-bit track number. "Writing to $2005 will trigger the track change, setting the 'audio busy' bit ...
  The currently playing track is stopped."
- Status $2000: bit 7 data busy, bit 6 audio busy, bit 5 audio repeat, bit 4 audio playing, bit 3 track missing, bits 0-2 the
  revision (1).
- Volume $2006: a "linear scale": 0 silent, 127 50%, 255 100%.
- Control $2007: bit 0 play, bit 1 repeat; the upper six bits are reserved and must be zero; writes are ignored while the audio
  busy bit is set; play clear pauses.
- Files: "<game>.msu" (the data file) and "<game>-<n>.pcm" (track n) beside the game.
- .pcm: an 8-byte header, the signature "MSU1" then a 32-bit unsigned loop point in samples (4 bytes); then the samples, 44.1 kHz,
  16-bit stereo, left channel first, little-endian. The page says "unsigned PCM" (see the chosen items).
- The loop point is used when the repeat bit is set.

**Not stated by the page (chosen or inferred; each marked (unverified) in the code and here):**

- Busy times: a data seek sets the data-busy bit for 3 ms (96 sound samples); a track select sets the audio-busy bit for 10 ms
  (320 sound samples). Estimates of a slow medium (unverified).
- Data reads while busy: the page says "no effect"; the value such a read returns is not stated, and the chip returns 0 and does not
  move the pointer (unverified).
- Behaviour at the end of a track that does not repeat: the play bit clears and the track stays at its end (unverified).
- Power-on values: volume 0 (silent) and no track selected (unverified).
- Reset button effect on the chip: the chip returns to its power-on state (unverified).
- Pointer width: the address is 32 bits, so a read at $FFFFFFFF wraps to 0 (unverified).
- Samples: signed 16-bit is read, where the page says "unsigned PCM". Sound PCM is signed in the WAV and CD formats the tracks
  come from, and the test tracks written here are signed; the page's wording may refer only to the header (unverified).
- Volume: the gain is reached over 5 ms (a ramp, so a change does not click) and mixed linearly; the sum of the chip and the
  S-DSP is bent smoothly above 0.9 of full scale rather than clipped (unverified: a sound-quality choice, not a rule of the format).
- No resume bit (the page states none); the chip ignores bit 2 (unverified).
- A track select stops the playing track, as the page says; a repeat change keeps the place on the track (unverified: the position
  is taken before the setting changes).
- A loop point at or past the track's end loops from the start of the track (unverified).
- A missing, unreadable or damaged track (a deflated entry that breaks off) sets the error bit and plays silence; the play bit still
  shows as set (unverified: a choice; the page does not say what a missing track does to the play bit).
- A deflated track is inflated once, when it opens, into memory; a loop or a rewind inside it is then a seek in that copy. Deflated
  tracks over 8 MiB uncompressed are refused (the copy's size is the cap; the number is a choice, about 47 s of audio), and the zip
  should store the tracks uncompressed: a stored track is read in place, with no cap (unverified: a design choice).
- Netplay: the chip's files are not checked against the peer's (the netplay offer has no field for them), so a host with them
  refuses to host the game, and a joiner's copy runs without them. A design decision, not a property of the format.

**Save states.** The chip's registers and playback position are a section after the console's own snapshot, written only for a game
with the chip, so states of games without the chip (made before the chip existed) load as before (the named format since: see
"Save states" above). A state with the section loads only into a game that has the files; without them it is refused with the reason.
A state without the section, loaded into a game with the chip, leaves the chip at its power-on state.

**How it was checked.** `NesTest msutest` runs the chip on synthetic files the test writes (never a game's): the ID and status; the
data seek across the window edge, the busy bit, the reads while busy, the end of the file and the 32-bit wrap; the track select
and its busy bit; the stop by a track select and the control write ignored while busy; the loop point arithmetic, the stop at the
end, a repeat change keeping the place, a loop point past the end; the error bit and silence for a missing track; the ramped and
linear volume scale; the level of a 441 Hz sine after resampling to 48 kHz (A / sqrt 2) and no step larger than the sine's
steepest where the track wraps; the soft limit; a zip with a stored and a deflated entry read in any order; a 6 MB deflated track
played to its end (time per second and allocation), a deflated track over the cap refused, a damaged deflated track that breaks
off mid-file (through `RunFrame`, no exception); the bus at $2000 through the CPU; a save state taken mid-track, loaded into a fresh
console, and loaded into a game without the files (refused with the reason); the state hash with the chip's registers; a game loaded
without the files drops the chip; the library; the host (the netplay refusal, the movie render against live play, the movie flag,
closing the game frees the .msu). `statecompat` loads a SNES state written by the build before the chip (fixtures/States/snes), and
the MSU-1 game's state of main e96937b (fixtures/States/snes/chips), whose raw chip section it also damages five ways (each refused).

**Open questions for the next reader:** the busy times, the data read value while busy, the reset effect, the end-of-track rule, the
32-bit wrap, the sample signedness and the volume curve are the points to check against the page text (and the byuu page it cites).

## Errata

Where games showed a public document wrong or incomplete, the finding, its evidence and the proposed correction are in
`docs/site/errata.md` ("Super NES and add-ons: details the documents leave open"). Nothing was sent to the documents' maintainers.

## Controller-port devices (`Snes.Ports.cs`)

Written from fullsnes ("SNES Controllers": "Mouse", "Mouse Bits", "Mouse Sensitivity", "Multiplayer 5", "Super Scope",
"Justifier", "Light Pen/Gun I/O Ports" and the WRIO / OPHCT / OPVCT registers) only. Choices not given there (unverified):
the mouse's normal and fast curves (the motion times itself, capped at 3 and 6), the guns' latch offset (X+40, Y+1 here),
the brightness the sensor needs (G at 80h or B at C0h within two dots), the device each game wants (fullsnes' lists of Super
Scope and Justifier titles; Mario Paint the mouse; the "START OF MULTI5 BIOS" string the Multiplayer 5).
