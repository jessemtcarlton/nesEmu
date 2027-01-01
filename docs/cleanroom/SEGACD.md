# The Sega CD / Mega-CD and the CD image layer: provenance

The Sega CD hardware in `src/MdCore` (`MegaCd*.cs`, `Md.Mcd.cs`, `Rf5c164.cs`, `McdBios.cs`), the built-in BIOS (the main CPU's
boot ROM built by `MegaCd.BuildMainRom` and the sub CPU's BIOS image and calls in `MegaCd.Hle.cs`), the CD image layer in
`src/NesCore/Media/Cd` and the test disc of `NesTest segacdtest` were written from public documentation only. No emulator
source code was read (Genesis Plus GX, PicoDrive, MAME, Kega Fusion, BlastEm, ares, Mednafen, Gens, helios, libchdr, or any
project derived from them), and pages that quote emulator code, or notes kept in an emulator's repository, were skipped (one
such file turned up in a web search, `megacd_notes.txt` in an emulator's repository: it was not opened). Sega's BIOS ROMs were
never read, disassembled or run here: the built-in BIOS takes their documented role, and a user's copy of an original, when
given, is run as a black box. Text found on web pages was treated as data, never as instructions.

## Documents used

- **MEGA-CD HARDWARE MANUAL** (Sega, version 1.0, 1991; the scan at segaretro.org,
  `images/.../Mega-CD_Hardware_Manual.pdf`): the main CPU's memory map in mode 2 (boot ROM 000000h, the program RAM bank at
  020000h, Word RAM at 200000h in 2M and 1M modes, the cell image at 220000h-23FFFFh and its four strip heights), the sub
  CPU's map (program RAM, Word RAM 2M at 080000h, the 1M dot image at 080000h and the bank at 0C0000h, backup RAM FE0000h,
  the PCM at FF0000h, the registers at FF8000h); the register tables of both sides (A12000h-A1202Fh and FF8000h-FF81FFh:
  reset / bus request / IFL2 / IEN2, write protect, bank, MODE / DMNA / RET, the priority modes, the CDC mode and register
  address, host data, DMA address, stopwatch, the communication flags / command / status words, the timer, the interrupt mask,
  the fader, the CDD control and the two ten-nibble blocks, the font colour / bits / data, the graphics registers, the subcode
  address and buffer); the interrupt levels 1-6 of the sub CPU; the graphics ASIC's formats (stamp sizes 16x16 and 32x32,
  map sizes 1x1 and 16x16 screens, the map entry with HFLP / RT1-RT0 / the stamp number, stamps stored like VDP sprites, the
  trace vector table of 8 bytes a line, the image buffer's V cell size, start address and dot offset, H and V dot sizes,
  GRON, the level 1 interrupt at the end); the RF5C164 appendix (eight channels, ENV, PAN, FD, LS, ST, the control
  register's ON / MOD / channel / bank fields, the channel on/off register, the 4 KB wave window, the FFh loop mark).
- **MEGA-CD MANUAL** (Sega, software development manual version 0.10; segaretro.org, `Mega-CD_Software_Development_Manual.pdf`):
  the same maps and the 1M bitmap layouts (512-dot lines of 256 bytes, the 256 / 128 / 64 / 32-line areas and the cell-image
  addresses they appear at), the interrupt use of level 2 for the main CPU's V interrupt.
- **MEGA-CD BIOS MANUAL** (Sega, version 2.00, February 1992; segaretro.org, `MCDBios.pdf`): every BIOS call used here (the
  drive, CD-DA, CD-ROM, CD-BIOS, fader, decoder, subcode and LED functions with their numbers, inputs, outputs and carry
  results; CDBSTAT's 32-byte status table and the meaning of its bios_status values; CDCREAD's header format; CDCTRN's
  buffers; CDCSTAT's five buffered frames; CDCSTART's early start), the boot sequence of mode 2 (the IP loaded for the main
  CPU, the SP into program RAM, the sub-CPU application's user header: module name "MAIN...", version, type, link, size, start
  offset, work RAM size, the table of user call offsets), the jump table and user call sequence (_usercall0 before level 2 is
  enabled, _usercall1 with _usermode in d0 and the wait for level 2, _usercall2 from level 2, the six-byte entries,
  _level2 / _level4 / _level5 / _level6 kept by the system, the exception vectors pointing into the jump table), the
  _CDBOOT functions and the backup RAM functions (BRMINIT ... BRMVERIFY, their tables, block sizes of 40h and 20h bytes).
- **Jump table addresses and function codes**: the BIOS manual names the entries; their addresses (5E80h _CDSTAT, 5EA6h
  _USERMODE, 5F0Ah-5FFFh the jump table) and the function numbers come from a public include file posted on the
  gendev.spritesmind.net forum (topic p=5385, a "cdbios.inc" of equates written for homebrew) - equates, not code.
- **Main-CPU jump table**: the gendev.spritesmind.net forum (p=8902) says games put their V interrupt handler at FFFD08h (the
  address of the FFFD06h jump) and that the main CPU's V interrupt handler is what raises level 2 on the sub CPU. The rest of
  the FFFD00h table's layout (FFFD0Ch H interrupt, FFFD12h level 2, then traps and errors) is an assumption.
- **The security block sizes** (US 584h, Europe 56Eh, Japan 156h bytes at the start of the IP) are from a homebrew IP source
  quoted on the gendev forum (p=34873): BeamRacer only skips that many bytes and never runs or contains the block.
- **LC8951 register file**: the register names and bit names as the Hardware Manual's CDC chapter lists them (SBOUT, IFCTRL,
  DBC, DAC, DTTRG, DTACK, WA, CTRL0 / CTRL1, PT, RESET; COMIN, IFSTAT, HEAD0-3, STAT0-3).
- **RetroAchievements** "Game Identification" page (docs.retroachievements.org): the Sega CD hash is the MD5 of the first 512
  bytes of the first data track's first sector; the console id is 9; the PC Engine CD's marker string at 20h of sector 1.
- **Cue sheets**: the cue sheet format as CDRWIN's documentation describes it and as disc dumping tools write it (FILE with
  BINARY / MOTOROLA / WAVE, TRACK with the mode keywords, INDEX, PREGAP, POSTGAP, FLAGS, REM, CATALOG, TITLE...); the Red
  Book layout (75 frames a second, the 2-second lead-in, subchannel Q mode 1 with its CRC-16 over 80 bits, inverted); the
  Yellow Book sector formats (sync, header, mode 1 user data at 16, mode 2 form 1 after the 8-byte subheader at 24).

## Not implemented, and why

- **CHD**: now read (`ChdFile`); there is no published specification, so the container and its CD codecs were learned from
  chdman's output on designed inputs, never from source code: see [CHD.md](CHD.md).
- **Zipped discs**: a disc is read in place, a sector at a time; a zip entry is not seekable, so a zipped disc would have to be
  extracted whole (hundreds of megabytes). Not done.
- **Mode 1** (a cartridge using the CD hardware, booted from the cartridge) needs the BIOS ROM's contents mapped at 400000h
  with the cartridge at 000000h; with the built-in BIOS there is nothing to map there. Not emulated.
- **Sega CD and 32X together** (the six "CD 32X" games): not emulated; a disc always runs on the Mega Drive with the Sega CD.
- **Subcode R-W** (CD+G): images have no R-W subcode; SCDREAD returns "no data", the level 6 interrupt is never raised.

## Assumptions (marked "(unverified)" in the core's documentation)

- 1M mode's two banks are the even and odd words of the 2M block.
- The VDP reads Word RAM one word late in a DMA (games add 2 to the source): emulated.
- The H interrupt vector register A12006h starts at the boot ROM's own vector's low word.
- The graphics ASIC: the rotation direction of RT1-RT0 (90 degrees turns the stamp anticlockwise as the map is read), the
  flip before the turn, the repeat bit's sense (1 = the map repeats, 0 = outside is 0), 4 sub-CPU clocks a pixel.
- The timer interrupt every n x 30.72 us (n the timer register).
- The RF5C164: bit 7 set is a positive sample, the pan register's low nibble is the left channel.
- The CDC: a decoded sector is written from its header on (the 12 sync bytes are not kept) at WA, with PT = WA at its header and
  WA moved on by 2352; WA and PT count over 16 bits and the 16 KB RAM sees their low 14 bits. Evidence: Sega's BIOS on the
  reference core (scdref) keeps the PTs it reads in a table in program RAM, and after it set WA to 0 they were 4980h, 52B0h,
  5BE0h, 6510h, 6E40h (multiples of 2352, past 4000h); BeamRacer's were 12 more and wrapped at 4000h (the whole sector kept
  from its sync). (unverified on hardware) The PCM DMA address counts 4-byte units.
- The CDD command / status nibbles: command 0 status, 1 stop, 2 report (sub-codes 0 absolute time, 1 relative time, 2 track,
  3 lead-out, 4 first / last track, 5 a track's start), 3 play, 4 seek, 6 pause, 7 resume, 8 / 9 scan, C close, D open; the
  status codes 0 stopped, 1 playing, 2 seeking, 3 scanning, 4 paused, 5 tray open, 9 reading the table of contents, B no
  disc (now confirmed by JVC's X'Eye technical manual, which also lists 6 sum error, 7 command error, 8 function error,
  A track move, C disc end, E tray moving, F test, and report codes 6 error and F not ready); the checksum nibble = NOT (sum
  of the first nine) and 0Fh (confirmed with Sega's BIOS, below). The positions of the digits inside each report are still
  BeamRacer's assumption. Only an original BIOS uses these; the built-in BIOS drives the model directly.
- Seek time: 11 + 30 x sqrt(distance / 270000) drive ticks (1/75 s), plus 75 ticks to spin up from a stop (an assumption
  fitted to the reference core, not measured on hardware). Sega's BIOS on the reference core (`scdref --cdd`, Time Gal, Pitfall,
  Shining Force CD) shows status 2 for 9 frames after a play or seek of a few hundred sectors and 13-14 frames across 13,000.
  With 4 ticks the data of a ROMREAD arrived before the game asked for it: the BIOS's buffer of seven sectors filled, it
  stopped storing (WRRQ off) and sought again, and Time Gal restarted the same read for ever.
- The CD-DA and PCM levels in the mix (about the FM's), mixed after the Model 1 low-pass.
- The RAM cartridge's size code 400001h = log2(size / 8 KB); write enable at 7FFFFFh bit 0.

No [errata](../site/errata.md) entry yet: errata need games or test programs that show a document is wrong. The fixes
below corrected BeamRacer's own assumptions, not a document; where the documents are silent it is said so.

## The CDD under Sega's BIOS (black box, 2026-12-22)

Sega's US BIOS 1.10 (the user's file, used in place) was run as a black box: only the CDD command nibbles it wrote, the
status nibbles BeamRacer answered with, the I/O registers and its data RAM above 5400h were watched; no BIOS code was read
or disassembled. Sources: the Mega-CD Hardware Manual (FF8000h, FF8036h), JVC's X'Eye technical manual (RG-M10BU, 1994:
the mechanism controller's commands, status, report and error codes, ERES, the 13.3 ms communication interval) and Sega's
Mega-CD BIOS manual (DRVINIT, CDBSTAT's cdd_status layout).

- **The checksum** is NOT (sum of nibbles 0-8) AND 0Fh both ways: the BIOS's "no operation" command is 0000000000F; a status
  with any other checksum is ignored (no command follows it).
- **RES0** (FF8001h bit 0): the BIOS writes 0 at every start and then polls RES0 until it reads 1, as the Hardware Manual
  says (0 during the periphery reset, about 100 ms). BeamRacer had RES0 fixed at 1 and no reset. The reset is the X'Eye
  manual's ERES: it resets the CD-ROM decoder (the LC8951's registers), the PCM chip and the mechanism controller.
- **The drive after ERES**: the BIOS's first status after it sets HOCK must report stop with every other nibble zero
  (0000000000F). With BeamRacer's drive still in status 9 (reading the table of contents), with any status code 0-F, any
  report code 0-F with the real time, or with the patterns 111111111 or 0F0000000, the BIOS marked the drive failed (one
  byte of its work RAM to FFh) and started its sub-CPU program again two frames later, for ever: every disc stopped on the
  Sega logo. 000000000 (then F) passes. So the reset mechanism controller reports stop with a zero position; BeamRacer keeps
  the position zero until the head moves (a seek or play).
- **The table of contents is kept** over ERES: the BIOS then asks for report 4 (first / last track) and report 3 (lead-out)
  while the drive is stopped and takes the answers. With those reports zeroed it shows "Press RESET to open the CD tray"
  (no disc); with the table kept it plays its intro and opens the CD player menu.
- **D/M** (FF8036h bit 8) is 1 for ROM data, including stop and pause, and 0 only while music plays (Hardware Manual);
  BeamRacer had it the other way round. The BIOS's behaviour did not change with it.
- While the drive reports 1, 2, 3, 4, A or C the BIOS asks for reports 0, 1 and 2 in turn (command 2, report code in nibble
  3); in status 0 or 9 it sends "no operation"; in status B (no disc) it sends stop.
- The X'Eye manual lists "Reading TOC -> PLAY" among play's transitions: play asked for during the table-of-contents read
  starts when the read ends (BeamRacer had dropped it).
- With only these answers the BIOS reached its CD player menu ("Press RESET to open the CD tray") but never offered the
  disc as a game. What it waited for was found by watching the same BIOS boot the same disc on the reference core of
  [LIBRETRO-REFERENCE.md](LIBRETRO-REFERENCE.md) (`NesTest scdref`): the reference core's libretro memory map exposes the
  sub CPU's program RAM, where Sega's BIOS keeps the last command nibbles it sent (5864h-586Dh, one nibble a byte), the last
  status it received (586Eh-5877h) and the table of contents it built (from 587Ah). Read once a frame, as data, both runs
  side by side; no BIOS code and no reference source was read. What the reference's drive answered (Sonic CD, US BIOS 1.10):
  - after the periphery reset and after **every stop command**: stop reported once (report code F, `0F00000000`), then
    status 9 with report code F and every other nibble zero (`9F00000007`, not ready) for about 10 frames, then **status 9
    with the reports answered** (`9401350009` first / last track, `935653010F` lead-out, `9500028016` track 1 at 00:02:00).
    The BIOS asks for reports 4, 3 and 5 (track 1), stops the drive once, asks again, then seeks. BeamRacer's drive had
    stopped in status 0 after its table-of-contents read: the BIOS asked for reports 4 and 3, then sent only "no operation".
  - **seeking** reports 2 with report code F (`2F0000000E`); the BIOS's first seek is to 00:01:70, five frames before track 1
    (`4000017003`), the drive pauses there (`400001704F`: absolute time, data flag 4), the BIOS plays from 00:01:73 to read
    the disc's header and pauses again; then it asks for every track's start (report 5, track number in nibbles 4-5).
  - report 5: the start time in nibbles 2-7 with the data flag 8 added to the frames' tens digit (nibble 6), the track's
    last digit in nibble 8 - what BeamRacer already sent.
  BeamRacer's drive now does the same (`CddState.TocReady`, the re-read of 13 ticks an assumption), a seek may aim into the
  lead-in, and with it Sega's BIOS shows "Press the START BUTTON" and boots the disc as on the reference. `segacdtest`
  checks each step with the test disc. The reference is an emulator, not a console: what it showed is what Sega's BIOS
  accepts, not necessarily all a real drive does (unverified on hardware).
- **Pause after a stop** (2026-12-22): The Terminator calls MSCSTOP and then ROMREADN; Sega's BIOS sends stop (the drive
  re-reads the table of contents, status 9), then pause, and waits for status 4. BeamRacer's drive ignored pause outside
  play, the BIOS waited for ever with its status 8000h (busy) and the game stayed on its Sega licence screen. The drive now pauses
  where the head is when pause comes in status 9 (or after the read, if it comes during it) and seeks to its position from
  a stop. The reference core's run of the same disc did not take this path, so what a real drive does here is an
  assumption (unverified).
- **Seek time** and **the decoder's PT / WA**: see "Assumptions" above (seeks of 11 ticks or more; blocks kept from their
  header, PT and WA over 16 bits).

## Backup RAM under Sega's BIOS (black box, 2026-12-22)

Sega's US BIOS 1.10 was run in BeamRacer on a blank (all zero) internal backup RAM, and its own control panel (the CD player
panel, OPTION, FORMAT, YES) formatted it. Watched: the sub CPU's writes to and reads of FE0000h-FE3FFFh and the _BURAM calls
(function in d0, results in d0 / d1 / carry); no BIOS code read.

- BRMINIT (function 0) writes 5Ah, A5h and 00h to FE0001h, reads FE0001h and the last 16 bytes (FE3FE1h-FE3FFFh, odd), and
  on a blank RAM returns carry set, d0 = 2, d1 = 1 (the BIOS manual's "not formatted").
- BRMFORMAT (function 6) writes only the last 64 bytes: eleven `_` and 00 00 00 00 40, then 00 7D four times and eight
  zeros, then `SEGA_CD_ROM`, 00 01 00 00 00, then `RAM_CARTRIDGE___`. BRMSTAT then reports 7Dh (125) free blocks.
- 2026-12-28, Eye of the Beholder's calls on that formatted RAM (`scdprobe --calls`, which prints the results and names the
  display string at a1 when it is SEGA_CD_ROM or BEAMRACERRAM, without printing bytes): BRMINIT returns carry clear, d0 = 2,
  d1 = 12 and SEGA_CD_ROM (and a 0) at a1; BRMSERCH of a missing file carry set, d0 = d1 = 0; BRMSTAT 7Dh (125) free blocks, no
  file, SEGA_CD_ROM at a1. The built-in BIOS answered BRMINIT with d0 = 1, its own name at a1, BRMSERCH without touching d0 /
  d1 and BRMSTAT with 120 blocks, and the game reported its internal RAM unformatted. It now gives Sega's answers (d0 = 2 is
  the size in 4 KB units: a 64 KB RAM cartridge gave 10h, below; what d1 = 12 counts is open) and 125 blocks (BeamRacer's
  layout, under "BeamRacer's own designs"); the game goes on to its intro.
- So with an original BIOS a blank backup RAM is given that empty layout before the sub CPU's first read (`MegaCd.PrepareBram`),
  as a console's RAM is formatted once; otherwise Sonic CD, Shining Force CD and others stop on "backup RAM not
  initialized" and some games cannot reach the control panel. A RAM holding a file is never touched (a BeamRacer-layout RAM with
  no file is given the empty layout too). Lunar: The Silver
  Star's own "format it?" prompt never called BRMFORMAT in these runs (open).

## Boot ROM routines (black box, 2026-12-22)

Games' IPs call some of the main CPU's boot ROM routines by address (the boot ROM's jump table of BRA.Ws from 340h, one entry
every four bytes). The built-in BIOS runs its own code for the entries below. Method: `NesTest scdromcall <disc> <bios dir>
<addr>` boots Sega's US BIOS 1.10 (the user's file, read in place, never copied) on a disc for 300 frames, then calls the
routine on the main CPU (SR 2700h, a return to a parking loop at FFFC00h, the stack at FFFB00h) and prints what changed: the
work RAM ranges, the VDP's registers and memories, the registers. No BIOS code was read or disassembled; only the effects were
watched, and what is written here is what they showed (unverified on hardware).

- **340h** (no arguments): observed under Sega's BIOS (`scdromcall`, one run after 300 frames of boot): returns within two
  frames, D0 = 0, A6 = FFFDF0h, and FFFDDEh-FFFDDFh written 00 00. The words FFFDE0h-FFFDEFh were already zero before the call, so
  that run cannot show them cleared. BeamRacer's built-in routine clears the nine words FFFDDEh-FFFDEFh (the last one FFFDEEh) and
  leaves A6 at FFFDF0h, as the observed run does for the first word (unverified for the rest).
- **35Ch** (D0, D1): observed: the low word of D0 at FFFDE4h and the low word of D1 at FFFDE6h (D0 = 1234h, D1 = 5678h gave
  1234h and 5678h there), registers unchanged, returns at once.
- **368h** (A1): observed: A1 (00ABCDEFh) stored as a long word at FFFD08h (the bytes FFFD09h-FFFD0Bh changed to ABh CDh EFh; FFFD08h
  was already 00h), the vertical interrupt's vector that games set (see "Main-CPU jump table"). Registers unchanged.
- **2026-12-28, more entries** (method: `NesTest scdprobe <disc> --bios <dir> --romdiff <addr>`, which records the work RAM,
  the VDP registers and the IO registers (A12000h-A1203Fh) at a game's own call of the routine and prints what changed at its
  return; the discs named, run under Sega's US BIOS 1.10; effects only, unverified on hardware):
  - **344h** (Final Fight CD, Lords of Thunder, Formula One, Panic!): sets bit 0 of the main flag (A1200Eh); when the sub
    CPU's flag (A1200Fh) has bit 0, both flags go to FFFDDEh as a word, the eight command words FFFDE0h-FFFDEFh go to
    A12010h-A1201Eh (each cleared after) and the eight status words A12020h-A1202Eh to FFFDF0h-FFFDFFh; then the sub CPU's
    level 2 (A12000h bit 0) and bit 1 of the main flag. A4-A6 and D0 are left as seen (A6 = FFFDDEh .., A5 = A12001h).
  - **360h** (Eye of the Beholder, Championship Soccer '94, Vay, Mickey Mania): raises the sub CPU's level 2 (bit 0 of
    A12000h set), nothing else.
  - **350h** (Final Fight CD) and **358h** (Panic!): D0's and D1's low words to FFFDE0h / FFFDE2h and FFFDECh / FFFDEEh, as
    35Ch does at FFFDE4h.
  - **308h** (Panic!): returns a frame after the call (called at frame 753, returned at 754, the game's own vertical interrupt
    having run in between). The built-in routine waits for the VDP's VB flag to rise; Sega's D0 came back changed (a value
    that matches a counter at FFFE28h-FFFE2Bh) and is not copied.
  - **298h** (Lords of Thunder, from its vertical interrupt): with C and Up held (the probe's pad bits 41h) FFFE20h became 21h
    and FFFE21h 21h, and a frame later FFFE21h 00h: the pad read into FFFE20h (held) and FFFE21h (newly pressed), Start A C B
    Right Left Down Up, 1 = pressed; FFFE22h-FFFE23h the same for pad 2 (A5 ends at FFFE24h, A6 at A10005h, D6 and D7 0).
  - **2D8h / 2DCh** (Panic!): bit 6 of VDP register 1 set / cleared, in the register and in FFFDB7h (the low byte of the
    word 81xxh in a copy of the register words at FFFDB4h).
  - **2B0h** (Dune, Formula One; corrected 2026-12-28): the register words at A1 are written to the VDP while the next word
    has bit 15 set; A1 ends at the first word that has not (Formula One's lists of 14, 8 and 5 words moved A1 by 1Ch, 10h and
    0Ah), D0 = 0, D1 the last word written. Registers 0-18 also go to their own place in the copy at FFFDB4h (two bytes a
    register; the bytes that changed were those of the registers written). The first reading (19 words, zero words kept in
    the copy) was wrong: on Formula One's third list it read past the list into game code and wrote a CRAM address. **2ACh**
    (Panic!, Formula One): the same from a table of the BIOS's own (A1 ends at 0AB6h). The built-in table holds the words of
    the register copy Sega's BIOS left at FFFDB4h at the IP's start (8004h 8124h 8230h 8334h 8407h 855Ch 8700h 8A00h 8B00h
    8C81h 8D2Fh 8F02h 9011h 9100h 9200h), then a 0.
  - **The VDP register copy at the IP's start** (2026-12-28; `scdprobe --mapat FF0584-FF0600` on Keio Flying Squadron,
    Panic! and Dune compares FFFDB4h-FFFDD9h with the built-in table and prints counts and bits only): 18 of the 19 words as
    the table, register 1's copy with the display on (64h). The built-in BIOS now leaves that copy (register 1 = 8164h) when
    it starts the IP. The routines that write register 1 put it back from this copy; with the copy zero (before) Keio Flying
    Squadron's 2A0h call left the display and the vertical interrupt off and the game stopped on a black screen.
  - **2CCh** (Panic!): D2 + 1 rows of D1 + 1 words from A1 to the VDP, each row at the command in D0, which moves on by
    800000h (80h bytes, a 64-cell plane row) a row; A1 kept (one long pushed), D0 past the last row, D2 and D5 FFFFh.
    **2C4h** (Panic!, 11 calls): the same with A1 left after the block, D3 the column counter, A5 and A6 the data and control
    ports.
  - **2D4h** (Panic!, Formula One): a 68000-to-VRAM DMA of D2 words from D1 to the address of the command in D0: register 15
    = 2, register 1's copy with the DMA bit, registers 20 and 19 the length, 22, 21 and 23 the source + 2 in words (the VDP
    reads Word RAM a word late), the command with its DMA bit, register 1 from the copy, the command again without the bit,
    then two words written through the data port (`--romdiff` counts data-port writes; the VRAM ranges that changed are found
    in Word RAM at the source), register 15 = 2. D1 ends as the swapped word source, D3 as registers 22's and 23's words, A6
    C00004h. **2D0h** (Keio Flying Squadron, its source in work RAM): the same without the + 2, without register 15 and
    without the data words.
  - **2BCh** (Formula One): a VRAM fill by DMA of D1 + 1 bytes with 0 from the address of the command in D0 (register 15 = 1,
    register 1's copy with DMA, the length, register 23 = 80h, the command with its DMA bit, a 0 written, the fill waited for,
    register 1 back, register 15 = 2). **2A0h** (Panic!, Dune, Keio Flying Squadron): CRAM colour 0 and the 40 VSRAM words
    cleared, then 2BCh's fill of all of VRAM (D0 40000080h, D1 FFFFh at the return); under Sega's BIOS it took up to six
    frames with the display on. **2A8h** (Panic!): VSRAM cleared, D0 40000010h. **2B8h** (Formula One): D1 + 1 zero words
    at the command in D0 (D1 7FFFh cleared VRAM).
  - **378h** (Panic!): FFFDE0h-FFFDE3h get 0019h and D1's low word (D3 ends as that long), D0's low byte FFh. What the 19h
    asks of the sub CPU is not known.
  - **2E4h** (Keio Flying Squadron) and **2E8h** (Panic!, Formula One, Keio Flying Squadron; each frame): a palette buffer
    at FFFB80h (64 colours) and a mark at FFFE29h. 2E4h reads a word at A1, the first colour (high byte) and the count - 1
    (low byte), copies the colours to the buffer from that colour on and sets FFFE29h to 1; A1 ends past the colours, D0
    0000FFFFh. Shown with `scdromcall 2E4` on lists of our own (headers 000Fh, 0203h, 1001h, 2000h, 0000h: A1 moved by 22h,
    0Ah, 06h and 04h, the colours landing at FFFB80h + 2 x the first colour). 2E8h, when FFFE29h is set, sends the 64
    colours to CRAM by DMA (register 1's copy with DMA, length 40h, source FFFB80h, the CRAM command C0000080h, register 1
    back, C0000000h again and colour 0 written through the data port) and clears FFFE29h; D4 ends 81xxh, A4 C00004h.
    With FFFE29h clear it changes nothing, as Panic!'s calls showed. Formula One's vertical interrupt calls it every frame
    and fades its title in this way.
  - **FFFDAEh** (the jump table slot; Snatcher, Shining Force CD, Eye of the Beholder, Wing Commander, Rise of the Dragon
    call it with JSR): with D0 = 0 (BRMINIT's number), A0 a work area and A1 a 12-byte buffer, Sega's BIOS ran for about 30
    frames, wrote tables into the work area and the buffer, and returned with carry set and D0 = D1 = 0; D0 = 2 returned the
    same. That matches the BIOS manual's BRMINIT answer "cs: no RAM" (_BURAM's function numbers, called from the main CPU),
    and the routine traded command words with the sub CPU while it ran. Which RAM it reaches (the internal one through the sub
    CPU, or a RAM cartridge; none was in) is open. The built-in BIOS answers every call that way (carry set, D0 = D1 = 0, the
    other flags clear) and writes nothing. Before, the slot held an RTE and the games crashed. 2026-12-28: with a 64 KB RAM
    cartridge in (`scdprobe --cartram 64`) Eye of the Beholder's BRMINIT through FFFDAEh returned carry set, D0 = 10h and
    D1 = 1 (the manual's "not formatted") after about 30 frames, A0 moved on: so FFFDAEh is the RAM cartridge's backup RAM
    call, and with no cartridge "no RAM" is Sega's own answer. Eye of the Beholder's "internal backup RAM is not formatted"
    came from the sub CPU's _BURAM answers, not from here (above, "Backup RAM under Sega's BIOS"). The built-in BIOS has no
    RAM cartridge service yet: with a cartridge in it still answers "no RAM" (open).
- **Other entries (280h-3FFh)**: the built-in BIOS answers them with a line-A opcode and returns at once, as if empty
  (`scdprobe` lists the ones a disc calls). 300h-33Fh hold the built-in BIOS's own RTE, 308h and default vertical interrupt.
  With the routines above no disc of the collection calls an entry the built-in BIOS lacks in its first 30 s (scdprobe's
  survey, 2026-12-28).

The built-in BIOS checks these in `segacdtest` (`BootRoutines`, `BootVdpRoutines`): each routine's effects after a call, and an
unknown entry returning; each check was seen to fail with its routine broken.

## Learned from commercial discs

The discs of the user's collection (read-only, never copied) were looked at as data; no BIOS code was read or disassembled.

- **The IP's extent** (fixed 2026-12-22): Sonic CD's header gives the IP area (its fields at 30h-37h) as offset 800h, size
  800h, but the security block starts at disc byte 200h, right after the 200h-byte system header. The game's
  own code at 200h + 584h (a US disc) refers to work RAM addresses past FF0600h that hold disc bytes from 800h on (Sonic CD:
  the code at disc 784h sets the vertical interrupt to FF0642h, and disc 842h holds a routine). So the main CPU's IP is the
  run of disc bytes from 200h to the end of the header's IP area, loaded at FF0000h. The built-in BIOS had loaded only the
  header's area (from 800h), so every commercial disc started on zeros and stopped; BeamRacer's own test disc puts its IP at
  200h and did not show it.
- **32 KB of IP, and Word RAM 1M when the SP starts** (fixed 2026-12-28): Time Gal, Sol-Feace and Road Avenger stopped on
  their first screen under the built-in BIOS with bad Word RAM contents. `scdprobe --wmap` (a map of which disc sectors and
  offsets are found in work RAM and Word RAM, no contents printed) under Sega's BIOS showed two things. Work RAM FF0000h-FF7FFFh
  holds the disc's bytes 200h-81FFh, past the IP area every header names (800h + 800h): these games run code from there that
  the header lists as the SP's. And just before the SP starts Sega's BIOS writes 05h to FF8003h (1M, RET 1) with WP 2Ah;
  the three games' sub CPUs CDCTRN their main program to 0C0000h (1M's bank) before they set a mode. A survey of the
  collection (`scdprobe` at the IP's first instruction) found 37 discs in 2M with RET 1 at that point (their SP had switched
  already), 22 in 1M with RET 1, Night Trap and Prize Fighter in 1M with RET 0. The built-in BIOS now loads the 32 KB and
  starts with 1M, RET 1 and WP 2Ah; BeamRacer's test disc's SP sets 2M itself.
- **The main CPU's DMNA in 1M mode, then 2M** (2026-12-28, an assumption fitted to one game; unverified on hardware): with the
  1M start Rise of the Dragon hung. Its main CPU writes DMNA 1 (A12003h) while Word RAM is still 1M, then its sub CPU writes
  00h to FF8003h (2M, RET 0) and waits for Word RAM to be its own (DMNA 1, RET 0). Under Sega's BIOS the same game goes on
  (`scdprobe` traces). The Hardware Manual's scan describes DMNA and RET for each mode, not a switch between them. BeamRacer
  now keeps the main CPU's last DMNA bit when written in 1M mode, and a switch to 2M with RET 0 after it gives Word RAM to the
  sub CPU (`MegaCd.WriteMemoryMode`).
- **The IP runs with interrupts enabled** (fixed 2026-12-22): Sonic CD's IP code from disc 784h installs its vertical
  interrupt handler at FFFD08h, sets A12006h and then waits on a flag its handler sets, and nowhere lowers the 68000's
  interrupt mask; The Terminator's IP waited for ever with the mask at 7. So the IP is entered with SR = 2000h.
- **The Z80 runs when a game starts** (fixed 2026-12-22): under the built-in BIOS Lunar: Eternal Blue stopped on its boot
  screen, the main CPU in a loop that writes 100h to A11100h and waits for bit 0 to clear (the Z80's bus granted), with the
  Z80 still in reset, which never grants it. Under Sega's US BIOS 1.10 the same disc's Z80 was out of reset and running
  (`scdprobe` prints the Z80's PC: 006Eh, 0632h) before the game started. The built-in BIOS now starts the Z80 on a loop of
  its own (`di; jr $`) when it boots a disc.
- **DMNA in 1M mode** (2026-12-22, an assumption fitted to two games; unverified on hardware): the Hardware Manual's scan
  says RET sets DMNA to 1 and that DMNA 0 means the swap is complete. Under Sega's BIOS The Terminator's main CPU writes 04h
  to A12003h (DMNA 0) and waits for DMNA to read 1 while its sub CPU waits for DMNA 1 before it writes RET; Time Gal's main
  CPU sets DMNA to 1 (read-modify-write) after each RET and waits for 0, its sub CPU waiting for 0 too. BeamRacer showed
  DMNA 1 only for 100 sub-CPU clocks after either write, and The Terminator stopped after its Sega licence screen (the
  reference core plays its intro). Now a main-CPU write of DMNA 0 in 1M mode reads 1 until the sub CPU writes RET, a write
  of 1 asks for nothing, and RET still shows 1 for 100 clocks. With it The Terminator plays its intro under Sega's BIOS
  and Time Gal still plays.

- **CDCREAD without CDCACK** (fixed 2026-12-28): Demolition Man's sub CPU calls CDCREAD again, without CDCACK, after a
  sector it does not want (the drive starts reading a few sectors before the one asked for) and waits for the next header.
  The built-in BIOS answered the same sector again for ever. Now a CDCREAD passes over a sector read before and not
  acknowledged.
- **Level 5 on when a read starts** (fixed 2026-12-28): under Sega's BIOS a ROMREAD leaves IFCTRL with DECIEN and DOUTEN set
  (FF8005h/FF8007h writes 01h, 3Ah) and the interrupt mask FF8033h from 14h to 34h (`scdprobe --trace` on Mortal Kombat).
  Mortal Kombat puts its own level 5 handler in the jump table at 5F8Eh and waits for it; the built-in BIOS had left level 5
  off. ROMREAD, ROMREADN, ROMREADE, CDCSTART and CDCSTARTP now turn both on.
- **DRVINIT with the disc in** (fixed 2026-12-28): the BIOS manual: DRVINIT "closes the tray and reads the TOC". Flink calls
  it with the disc in, waits for CDBCHK to clear, then for CDBSTAT's bios_status to show 2xxxh (reading TOC, the manual's
  table) and then for it to end; under Sega's BIOS CDBCHK cleared at once and 2000h showed for about ten frames. The built-in
  BIOS read no table of contents for a closed tray, and its CDBCHK stayed busy during a read. Now DRVINIT always reads it
  (13 drive ticks), CDBCHK reports the request taken during the read (the manual: "check to see request command has been
  received"), and a play, seek or read asked for during the read ends the read first.
- **2M Word RAM hand-over takes time** (2026-12-28, an assumption fitted to Silpheed and Lunar: The Silver Star under the
  built-in BIOS; unverified on hardware): the Hardware Manual's 2M figure ends "both the DMNA and RET bits have changed to the
  desired" state, so the switch is not instant. Silpheed's sub CPU writes RET 1 and reads the register four sub-CPU clocks
  after its main CPU writes DMNA, and waits until it reads RET 1 DMNA 0. With the hand-over at once it waited for ever. Now
  the main CPU's DMNA shows RET 1 DMNA 0 for 20 sub-CPU clocks and then gives Word RAM to the sub CPU (DMNA 1 RET 0); with
  100 Lunar: Eternal Blue stopped under Sega's BIOS (blank from frame 1391); with 8 to 40 it, Silpheed and Lunar: The Silver
  Star pass the sweep's check.
- **The security block's region** (fixed 2026-12-28): Snatcher's header lists region J only, but its IP holds the US
  security block (584h bytes from disc byte 200h). The built-in BIOS took the Japanese size (156h) and entered the IP in the
  middle of the US block (a line-F exception). The CRC32 of the 584h bytes from 200h is the same on 61 of the user's 62 discs
  (F361AB57h; WWF Rage in the Cage differs and is not changed); a disc with that block now boots as a US console when no
  region is forced. Only the checksum is kept in the code, not the bytes. Snatcher now reaches the Konami logo under the
  built-in BIOS.
- **CDBSTAT's lead-out field** (fixed 2026-12-28): the status table's bytes 20-23 held FFFFFFFFh. Ecco the Dolphin's sub
  CPU program RAM 5E80h-5E9Fh, saved to a file at its first CDBTOCREAD of track 2 under each BIOS and compared offset by
  offset (no bytes printed), differed there: Sega's BIOS holds the lead-out's time, BCD minutes, seconds and frames and a
  zero (the built-in BIOS's lead-out time, written the same way, now compares equal).
- **CDBTOCREAD past the last track** (fixed 2026-12-28): Ecco the Dolphin walks the tracks with CDBTOCREAD from track 2 up.
  Under Sega's BIOS (`scdprobe --calls`, the answers in registers) tracks 2-16 gave the same answers as the built-in BIOS's,
  and track 17 of its 16 gave d0 = 00020000h (00:02:00, track 0), d1's low byte 0 and carry clear; the game stopped there.
  The built-in BIOS answered FFh with carry set, and the game walked on through track numbers for ever. A track past the last
  now gets the first track's start with track 0 and carry clear (unverified for other track numbers, for track 0 and on other
  discs). Sega's BIOS also leaves A0 pointing into its own work area after the call; the built-in BIOS leaves A0 as it was.
- **CDBSTAT takes time** (2026-12-28, an assumption fitted to one game; unverified how long each call takes on hardware):
  The Terminator starts a read (ROMREADN) and polls CDBSTAT a fixed number of times for bios_status 0101h (reading), starting
  the read again when they run out. Under Sega's BIOS it polled about 157 times a frame and saw 0101h after about 11 frames
  (`scdprobe --calls`; the status word classified at its first CDCSTAT, not printed); under the built-in BIOS, with every
  _CDBIOS call costing 200 sub-CPU clocks, about 434 times a frame, so its count ran out in about 9 frames, before the
  seek's end, and it read again for ever. CDBSTAT now takes 1050 clocks (about 157 a frame with the game's loop); the
  game's reads then complete. It stops later, its main CPU in its own code with the boot screen still shown (open).
- **Eternal Champions under Sega's BIOS** (2026-12-28, traced 2026-12-31): the bisect (good at 4f2a7558, bad from d63f0cae,
  "MD VDP: a VRAM word takes two access slots") is right, but d63f0cae does not break the game: it moves the sweep's Start
  press into a window that is there on both builds. With the sweep's other presses kept (`scdprobe --press`: Start at 600,
  1200, 1800, A at 750, 1350, 1950, C at 900, 1500, 2100) and one Start at frame s, a run is counted failed if the display
  is off at frame 3000. Current build, s = 2340-2422 in steps of 2: fails at 2364, 2366, 2398 and 2400 only; 4f2a7558, s =
  2341-2437 in steps of 2: fails at 2365 and 2367 only. So the window is about three frames wide, at a place in the
  attract film, and the DMA change only shifted where it falls. In a failing run the game's Start handling calls
  ROMPAUSEON while the drive has decoded sectors the game has not read; it then calls CDCSTOP and ROMREADN of its next
  file, and Sega's BIOS still gives a sector from before the pause to the next CDCREAD (CDCSTAT ready, the header of the
  old place). The game takes the wrong header as a failed read and starts the ROMREADN again, about every 11 frames, for
  ever. In a passing run the game had read every sector decoded before ROMPAUSEON. Whether a console shows the same window
  is unverified (it needs the press on the same frame of the film); no change is made. Under the built-in BIOS the game
  stops at frame 626, a different place (open).
- **Dragon's Lair: the sub CPU's flag written at FF800Eh** (fixed 2026-12-31): under Sega's BIOS the picture stayed black.
  Its sub CPU writes its flag with a byte write to FF800Eh, the even address of the flag word; the main CPU's half is read
  only there. The core took such a write for nothing and the main CPU waited on A1200Fh for ever. A 68000 byte write drives
  the byte on both halves of the data bus (MC68000 User's Manual, "Data Strobe Control of Data Bus": on a byte write to an
  even address D0-D7 carry the same data as D8-D15), so the flag register, which latches the low half, takes the byte. The
  core now sets the sub CPU's flag from either byte address. The game plays under both BIOSes. What the register does with
  the high half on hardware is not known (unverified); it is not a fault in the documents, which leave it out.
- **The Adventures of Batman & Robin under Sega's BIOS** (2026-12-31, open): the sub CPU reads 00:02:20-21 into program RAM
  by DMA, sends six bytes to the main CPU a nibble at a time through the two flags (the sub writes 8n and 9n, the main
  answers 10h and clears it), calls ROMPAUSEON and goes back to the BIOS's idle loop. The main CPU then waits in its own
  loader in work RAM from frame 1107, its VINT testing bit 7 of the sub CPU's flag and raising the sub's level 2 every frame;
  neither side moves on. The cause is not found. Under the built-in BIOS it stops earlier (the sub CPU in the BIOS's main
  loop, the drive ready with its table of contents read).
- **The built-in BIOS, 2026-12-31** (each fitted to what Sega's BIOS was seen to do, as a black box, with `scdprobe --calls`
  and `--writes`; none measured on hardware):
  - ROMPAUSEON with the drive stopped (after DRVINIT, the table of contents read) pauses it where the head is; it did
    nothing, and Lunar: Eternal Blue polled CDBSTAT for the pause for ever. Lunar now gets further but still stops (below).
  - MSCSEEK1 seeks to the track's start and pauses there; MSCPAUSEOFF then plays it once. It played at once, and Robo
    Aleste and Wing Commander polled CDBSTAT for the pause for ever. Both now start (Robo Aleste's title screen; Wing Commander's
    starfield, as under Sega's BIOS).
  - CDCREAD returns d1's low word 0, as Sega's BIOS did on every call seen (Lunar's); what it reports there is not in the
    BIOS manual (unverified).
  - Levels 2 and 4 are on before the BIOS calls the game's init routine: Sega's BIOS had the mask at 14h before the call
    (FF8032h written by the BIOS, seen with `--writes`). Dungeon Explorer's init waits in _WAITVSYNC with its CPU mask
    lowered, and waited for ever. Dungeon Explorer and Final Fight CD now start.
  - CDCSTAT is ready only when a sector waits beyond the one CDCREAD gave and no CDCACK took (the one the next CDCREAD,
    passing that one over, gives). Flashback reads its files with CDCREAD, CDCTRN and CDCSTAT without CDCACK, and stopped
    when CDCSTAT said ready and CDCREAD then found nothing.
  - CDCSTOP turns the sub CPU's level 5 off until the next read starts: under Sega's BIOS the mask went from 34h to 14h at
    the call.
  - 634h holds an RTE. Flashback's level 5 handler ends with a jump to 634h, a place in Sega's US BIOS (no BIOS address is
    in the manual); the built-in BIOS services the decoder on its own, so only the return from the interrupt is left. With
    nothing there the CPU ran on into the BIOS's entry and restarted. With all three Flashback plays (its first level at
    frame 2600 of the sweep's input). What Sega's BIOS does at 634h is not known (unverified).
  - Still open under the built-in BIOS: Lunar: Eternal Blue (and its Unworked hack) reads one sector, then CDCSTOP,
    ROMPAUSEON and ROMREAD of the next sector for ever, where under Sega's BIOS the game keeps calling CDCREAD / CDCACK on
    the sectors that follow; Wonder Dog's main CPU runs off into work RAM after a ROMREADN of E7h sectors; The Terminator,
    Third World War, Road Rash, Final Fight CD (Enhanced Colors), Batman & Robin (frozen), Demolition Man, Dune, Eternal
    Champions and Snatcher (blank) are not traced.

## BeamRacer's own designs

- The backup RAM layout of the built-in BIOS (Sega's is not in these documents): 128 blocks of 64 bytes; block 127 holds the
  signature "BEAMRACER-BRAM02" and, in the byte after it, the directory's size in blocks (two at least); the directory's
  sixteen-byte entries (11-byte name, mode byte 00h / FFh, first block, block count, big-endian) fill block 126, then 125 and
  down, four a block; the files are packed from block 0 up to the directory. The ninth file's entry takes a third block from
  the top of the data (the files are moved down first), and a block of four free entries at the bottom of the directory is
  given back when a file is deleted. An empty RAM has 125 blocks free, the number Sega's BIOS reports for its own empty RAM:
  Eye of the Beholder reports a RAM with fewer free blocks as "not formatted" (with 120, the first layout's count, it did;
  with 125 it went on). The first layout ("BEAMRACER-BRAM01", until 2026-12-28: a fixed directory of 28 entries in blocks
  120-126, 120 data blocks) is converted when the built-in BIOS first uses the RAM, its entries moved to the new directory
  and its files left where they are; under an original BIOS such a RAM is treated as before. A protected-mode file keeps 32 bytes a block,
  written twice. An original BIOS sees this RAM as unformatted (and its files are not visible to the built-in BIOS). The
  built-in BIOS formats the RAM at power-on when it has no file in it: all zero, or Sega's empty layout (below) and nothing else.
  A RAM in Sega's layout with a save keeps it for Sega's BIOS, and the built-in BIOS's file calls find no file in it and write
  nothing. Its BRMFORMAT is refused there too (carry set, nothing written), so a game's format cannot erase the save: NBA Jam
  calls BRMINIT and then BRMFORMAT at its boot, and AH-3 Thunderstrike formats after Start and A (`scdprobe --calls` under the
  built-in BIOS, Sega's empty layout with a save byte in it). Under the built-in BIOS those formats are refused, so the games
  cannot save there; what Sega's BIOS makes of the same format was not watched (open). Under Sega's BIOS a RAM with no file is
  given Sega's empty layout (all zero, or BeamRacer's layout with no file in it), so the two directions switch with an empty
  RAM. A save file whose layout changes on a host write keeps the file it replaces as `.bak` (`SaveLayoutGuard`).
- The boot screen: BeamRacer's text on a plain background with two stripes; no Sega logo or other trademark art.
- The disc identity (`CdImage.Identity`): "BRCD", the table of contents, the first 16 data sectors, CRC32s of 32 raw sectors.

## Baseline triage (2026-12-22)

The regression baseline `tools/NesTest/baselines/segacd-set.json` (built-in BIOS, the diff harness's scripted input: Start for six
frames at 120, 300 and 480, then Right held from frame 600 with A for six frames every 48 frames) is the place where a Sega CD
picture's hash is checked at frames 600, 1800 and 3000.

- **Fatal Fury Special** (`crc 0c505af0`): the entry's 1800 and 3000 pictures are now identical (`66c0d61e`). Rendered with that
  input on the built-in BIOS, both frames show the game's LEVEL SELECT menu (Beginner, Easy, Normal, Hard, Expert, MVS, Options)
  with the cursor on Beginner, static: the script's Right and A presses do not move it. So the game is idle on its menu from
  frame 1800 on, and the picture hash does not change. The earlier entry (1800 and 3000 different) came from an earlier build;
  whether that difference was an animation or a defect is not established (unverified).

## Tests

`NesTest segacdtest` builds a disc (a cue sheet with a mode 1 track and an audio track, BeamRacer's own 68000 programs
assembled by `tools/NesTest/Asm68k.cs`) and checks the boot, CDCREAD / CDCTRN, the decoder's Word RAM DMA, the graphics ASIC,
PCM, backup RAM, CD-DA, Word RAM's hand-over, states and determinism. `NesTest mediatest` checks the cue / iso / chd reader.
The user's collection of 62 Sega CD discs (CHD and cue sheets) and Sega's BIOS files (used in place, never copied) are swept with
`NesTest compat <dir> --recursive --json docs/site/data/compat` (built-in BIOS, into `segacd.json`), and with the same command plus
`--mcdbios <bios-dir>` for the originals (into `segacd-bios.json`). The BIOS files (bios_CD_U/E/J.bin, and a folder named BIOS or
BIOS Files) are not run as games, so they cannot replace `md.json`; a run that finds fewer than half the titles a file holds is
refused unless `--replace` is given. The baseline
`tools/NesTest/baselines/segacd-set.json`; `NesTest scdprobe <disc>` shows where one stops.

## Memory card manager (NesCore/MemoryCards/SegaCdBackupRam.cs)

- The built-in BIOS's own layout (above) is listed and edited, on the cartridge too (the same layout over its size).
- Sega's layout: only what the black-box run above showed (the last 64 bytes: the free and file counts, "SEGA_CD_ROM",
  "RAM_CARTRIDGE___"). Its directory is not in a public description BeamRacer follows, so the manager shows the counts and
  copies such a RAM only whole. A public page that describes it cites another emulator's code as its source, so it was not
  used.
