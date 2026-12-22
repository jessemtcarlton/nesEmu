# Errata in the public hardware documentation

BeamRacer's cores are built from public documentation only (see [how we build cores](how-we-build-cores.md)). Where games
or test programs show that a widely used document is wrong, or leaves out something games depend on, the finding is recorded
here with its evidence and a proposed correction, worded so it could be offered to the document's maintainers.

Nothing here has been sent anywhere: each entry's **Status** says whether a correction was offered, to whom, and when.

Each entry gives:

- **Document**: the document and the passage.
- **Says**: what the document states (or leaves open).
- **Shown**: what games or test programs need, and how it was seen (never by reading another emulator's code).
- **Evidence**: the games and the BeamRacer commands that show it, so anyone can repeat it.
- **Proposed correction**: replacement wording for the document.
- **In BeamRacer**: the code that follows the correction.
- **Confidence**: `confirmed` (several games, or a test program, agree), `likely` (one game, no contradiction), or
  `open` (games disagree or the evidence is thin).
- **Status**: `drafted`, `offered` (where and when), `accepted` or `declined`.

---

## NES: RAMBO-1 IRQ reload value

- **Document**: NESdev wiki, "RAMBO-1", the IRQ counter's reload.
- **Says**: a non-zero reload value is "ORed with 1"; "It's still unknown how the extra kick works. Klax still requires +1."
  The page leaves the rule open.
- **Shown**: a reload that was asked for through $C001 loads latch + 1 for latch values above 1, and loads 0 and 1 as they
  are. A reload because the counter reached 0 (no request) loads the latch as it is. "ORed with 1" and "+1" give different
  counts for odd latch values; the stored game results follow "+1".
- **Evidence**:
  - Klax, Skull & Crossbones, Shinobi (mapper 64) and Alien Syndrome (mapper 158) keep their stored results with this rule.
    Those results were recorded before the clean-room rewrite, so they show that the rule matches the earlier
    implementation, not that it matches hardware (unverified on hardware).
  - Repeat: `NesTest mappertest` (case "64 RAMBO-1 cycle IRQ": after $C000 = 3, $C001 = 1, $E001 the IRQ must be off after
    20 CPU cycles and on after the 21st); `NesTest baseline check tools\NesTest\baselines\library.json`.
- **Proposed correction**: "A reload requested through $C001 loads the latch value plus 1 when the latch is 2 or more, and the
  latch value itself when it is 0 or 1. A reload because the counter reached 0 loads the latch value unchanged. (Needs
  confirmation on hardware.)"
- **In BeamRacer**: `src/NesCore/Mappers/A12Mappers.cs` (`Mapper064.ClockCounter`); spec in `docs/cleanroom/SPEC.md`
  section 7.
- **Confidence**: open. The games agree with the rule, but the evidence is earlier recorded results, not hardware.
- **Status**: drafted (2026-12-22).

---

## FDS BIOS: which loads below $2000 are kept

- **Document**: NESdev wiki, "FDS BIOS", the file load ("dummy" loads).
- **Says** (paraphrased): files whose load address is below $2000 are skipped, except in $0200-$07FF and its mirror
  $1200-$17FF; the wiki calls the $2000 bound "likely a bug" ($6000 was intended).
- **Shown**: only the start address is tested, and the test is "start address AND $07FF is $0200 or more" for addresses below
  $2000. So files starting in $0A00-$0FFF and $1A00-$1FFF load too (all mirrors of console RAM outside its first $200 bytes),
  and a file that starts in range keeps writing past the range's end; the original hangs when such a file runs on into zero
  page.
- **Evidence**:
  - Seen by running the original BIOS as a black box (`fdsbiostest call` with chosen load addresses, comparing the RAM bytes
    each call changed), never by reading its code.
  - Games depend on the start-address rule: the licence-screen bypass loads a small file to $2000 (PPUCTRL) to switch NMIs on
    during loading, and others load to the RAM mirrors.
  - Repeat: `NesTest fdsbiostest` (unit run through both BIOSes; the original from NES_FDS_BIOS or `--bios`),
    `NesTest fdsbiostest compat <dir>`.
- **Proposed correction**: "Below $2000 only the start address is checked: the file is loaded when (start AND $07FF) >= $0200,
  i.e. into any mirror of console RAM above its first $200 bytes, and skipped otherwise. The end is not checked, so a file
  can run past the end of the mirror."
- **In BeamRacer**: `src/NesCore/Fds/Bios/disk.s` (`CpuDestination`); clean-room note in `docs/cleanroom/FDSBIOS.md`.
- **Confidence**: confirmed (the original BIOS observed directly; games rely on the start-address rule).
- **Status**: drafted (2026-12-22).

---

## FDS BIOS: details the documents leave open

These are gaps rather than errors; the original BIOS was run as a black box (`NesTest fdsbiostest survey <dir>`, `probe`,
`call`) and the games named needed each detail (details in `docs/cleanroom/FDSBIOS.md`). In BeamRacer: `src/NesCore/Fds/Bios`.

- **Entry points the call list does not name**: $E3E7, $E68F and $E4F9 (Tobidase Daisakusen's own loader), $E778 (ends a disk
  access; Xevious, Pac-Man, Galaxian and others), $E8DB (PrepareVRAMString without inline arguments; Big Challenge! Dogfight
  Spirit) and $EE24 (the reset entry). Proposed addition: a table of these entries with the behaviour given in
  `docs/cleanroom/FDSBIOS.md`. Confidence: confirmed (the survey found games jumping to each). Status: drafted (2026-12-22).
- **UploadObject leaves X = 0** after drawing (X = the object's Y when the object is left alone). Cocona World keeps using X
  after the call and stalls otherwise. Confidence: likely. Status: drafted (2026-12-22).
- **The game starts only once the drive has run to the end of the side** (it is idle when the game first reads $4032). Super
  Lode Runner I and II and Mahjong Kazoku load with their own code and misread the disk otherwise. Confidence: confirmed.
  Status: drafted (2026-12-22).
- **A checksum that reads one byte past $DFFF includes $E000, the BIOS's first byte**; the same three games refuse to start
  unless their sum holds with $00 there (worked out from the games' memory at the check, not from the original BIOS's bytes).
  Confidence: confirmed. Status: drafted (2026-12-22).
- **The IRQ's disk-byte skip mode** ($0101 bits 7-6 = 00) returns to the waiting caller with A = 0, I clear, Z, V and C set, X
  and Y kept. Mahjong Kazoku writes that A to the drive and Super Lode Runner tests the flags. Confidence: confirmed. Status:
  drafted (2026-12-22).

---

## Game Boy Camera: where the picture is written

- **Document**: Pan Docs, "Game Boy Camera"; A. Niño Díaz, "Game Boy Camera" hardware write-up v1.1.1.
- **Says**: the prose gives the capture, the registers and the 128 x 112 picture, but not where in cartridge RAM the picture
  goes. The address appears only in the sample C code at the end of both documents, which is taken from an emulator and was
  not used here.
- **Shown**: the picture is in RAM bank 0 at $0100-$0EFF as 16 x 14 tiles in row order, in the normal Game Boy 2-bit tile
  format (black = 3).
- **Evidence**:
  - The Pocket Camera's viewfinder shows a test pattern or a chosen picture written there, and a photo taken from it is
    stored in its album (the shots-left counter goes down).
  - Repeat: `NesTest gbsensorshot "<Pocket Camera>.gb" <script> <outdir> --picture <image.png>`; `NesTest gbsensortest`.
- **Proposed correction**: add to the prose: "When a capture ends, the picture is in RAM bank 0 at A100h-AEFFh (offset
  0100h-0EFFh): 16 x 14 tiles, row by row, in the normal 2-bit tile format."
- **In BeamRacer**: `src/GbCore/Mbcs/PocketCamera.cs` (`PictureOffset`); clean-room note in `docs/cleanroom/GBSENSORS.md`.
- **Confidence**: likely (one program, the Pocket Camera itself; no contradiction).
- **Status**: drafted (2026-12-22).

---

## Game Boy Advance BIOS: details GBATEK leaves open

These are gaps rather than errors; they were measured by running the user's own BIOS as a black box with the same calls on
both BIOSes (`NesTest gbatest --part bios --bios <gba_bios.bin>`; details in `docs/cleanroom/GBACORE.md`). In BeamRacer:
`src/GbaCore/Gba.Bios.cs` (`SpendInterruptible`) and `src/GbaCore/GbaBios.cs`.

- **Which functions take interrupts while they run**: GBATEK says only "In some cases the BIOS may allow interrupts to be
  executed from inside of the SWI procedure". Measured with a timer interrupt every 1024 cycles: the copy, unpacking,
  decompression and affine functions do; Div, Sqrt and GetBiosChecksum do not. The Muppets: On with the Show! runs its sound
  mixer in an interrupt and crashes when a long decompression holds interrupts off. Proposed addition: that list.
  Confidence: confirmed (measured, and one game depends on it). Status: drafted (2026-12-22).
- **Registers the functions leave behind**: RegisterRamReset leaves r0 20h below the caller's stack and r1 at the end of the
  IWRAM clear; CpuFastSet leaves r3 holding the second word of the last block of eight; ArcTan2, CpuSet, RL and the Diff
  filters leave r3 = 170h; IntrWait, BitUnPack and LZ77 r3 = 0; Sqrt leaves the result in r1 too; ArcTan leaves
  r1 = -(x*x >> 14); copies end with r0 / r1 past the source and destination. Confidence: confirmed (measured). Status: drafted
  (2026-12-22).
- **Decompressors refuse a source in the BIOS region** and write nothing (r0 moved past the header except for BitUnPack and
  Huffman). Super Mario Advance 3 decompresses "from address 0" and overwrote its graphics without this. Confidence: likely
  (one game). Status: drafted (2026-12-22).

---

## Super NES DSP-1: the azimuth's zero and direction

- **Document**: SNES Development Manual, Book II (Nintendo, 1993), section 3 "DSP1", the projection commands' azimuth Aas.
- **Says**: "east is 0° and positive toward the north".
- **Shown**: Aas 0 looks up the BG map (towards -Y, north on the map) and grows clockwise: 90° looks towards +X, 180° towards
  +Y.
- **Evidence**:
  - Super Mario Kart builds its per-angle mode 7 tables at power-on from Raster at Aas = 0, 100h, 200h, ... and reads them
    back for the kart's heading. With Aas 0 looking east its track view is turned by 90°. Tracing the Parameter calls while
    holding Right shows the kart moving towards +X with Aas near 90° and towards +Y near 180°. With the corrected convention
    the track, the karts placed by Project and the course map line up.
  - Repeat: `NesTest sneschips trace "<Super Mario Kart>.sfc" <frame> --script <frame:buttons,...> --png <out.png>`;
    `NesTest sneschips sweep <dir> <outdir>`.
- **Proposed correction**: "The azimuth Aas is 0° looking north (towards -Y on the BG map) and increases clockwise (90° looks
  east)." (Unverified whether the manual's figures, as opposed to its text, already show this.)
- **In BeamRacer**: `src/SnesCore/SnesDsp1.cs` (`View`, `Parameter`); clean-room note in `docs/cleanroom/SNESCHIPS.md`.
- **Confidence**: likely. One game settles it clearly; Pilotwings, the other well-known DSP-1 game, still banks without input,
  which is put down to the attitude commands (open), not to the azimuth.
- **Status**: drafted (2026-12-22).

---

## Super NES and add-ons: details the documents leave open

These are gaps rather than errors; they are settled by what games or test programs need (details in
`docs/cleanroom/SNESCHIPS.md`, `SNESCORE.md` and `SNESADDONS.md`).

- **DSP-1 Raster ends only on a write of 8000h in place of element D** (manual 5.4.2). The manual does not say what a write in
  place of A, B or C does: it is taken as a read, like any write while results are pending (fullsnes: the chip cannot tell a
  read of DR from a write). Super Mario Kart and Pilotwings write 8000h four times after a whole line so that one lands on D;
  ending the command on the first 8000h made the rest start a Multiply and lost the next command (Mario Kart's track view was
  a flat colour). A result of D that happens to read 8000h does not end it (Pilotwings reads such values above the horizon).
  In BeamRacer: `src/SnesCore/SnesDsp1.cs` (`Write`). Repeat: `NesTest sneschips trace <rom> <frame> --raw`. Confidence:
  confirmed (two games). Status: drafted (2026-12-22).
- **Cx4 details fullsnes leaves open**: the 18/19 group's "nn = 2" target (ram_ptr), the carry of a subtraction (set when
  there is no borrow) and the skip instruction's flag order (V, C, Z, N), decided from the operations' names and checked
  against Mega Man X2's and X3's pictures. In BeamRacer: `src/SnesCore/SnesCx4.cs`. Repeat:
  `NesTest sneschips trace <rom> <frame> --ops`. Confidence: likely (two games from one maker, one program style). Status:
  drafted (2026-12-22).
- **65C816 emulation mode**: the WDC data sheet does not cover two details that gilyon's cputest README gives and its test
  checks: (dp,X) takes the pointer's high byte from the same page even when DL is not zero, and PLB with S = $1FF (the pull
  is not kept to page 1). In BeamRacer: `src/SnesCore/Cpu65816.Ops.cs`. Repeat: `NesTest snestest --part roms` (gilyon
  `cputest-basic.sfc`, `cputest-full.sfc`). Confidence: confirmed (test program). Status: drafted (2026-12-22).
- **Sufami Turbo hand-over**: fullsnes gives the game header and the BIOS functions but not the CPU state the BIOS starts a
  game in. Observed on every game with the original BIOS run as a black box: native mode, P = 94h, A = entry - 1, X = 05h,
  Y = 80h, S = 1FF7h, D = 0, DB = 80h, WRAM 000000h-000002h = 01h. In BeamRacer: `src/SnesCore/SufamiBios.cs`. Repeat:
  `NesTest addontest --part probe --st-bios <file> --sets <dir>`. Confidence: confirmed (every game agrees). Status: drafted
  (2026-12-22).
- **Sufami Turbo BIOS sound program**: the original BIOS leaves a sound program of its own running in the sound module, and
  Gegege no Kitarou talks to it directly instead of uploading its own (it waits forever without it). Unverified whether
  fullsnes mentions this program. Confidence: likely (one game). Status: drafted (2026-12-22).

---

## Sega 8-bit: details the documents leave open

These are gaps rather than errors; they are settled by what games need (details in `docs/cleanroom/SMSCORE.md`).

- **Game Gear link port with no cable**: SMS Power!'s Gear-to-Gear page gives port 05h's bits but not what an unconnected port
  reads. Pac-Attack waits for its enable bits to read back before it starts, so the mode bits read as written; the status bits
  read clear. In BeamRacer: `src/SmsCore/Sms.cs`. Confidence: likely (one game). Status: drafted (2026-12-22).
- **Game Gear baseball cartridges' EEPROM wiring**: SMS Power!'s forum says only that the 93C46 is switched in through FFFCh and
  driven through 8000h. The bits, read from the games' own driver: 08h / 00h to FFFCh around each access, 8000h bit 1 = CLK,
  bit 0 = DI, bit 2 = CS, DO read back in bit 0, and bit 1 reading 1 to select this three-wire driver. The Majors Pro
  Baseball, World Series Baseball and '95 and Pro Yakyuu GG League and '94 share it. In BeamRacer: `src/SmsCore/SmsEeprom.cs`.
  Confidence: confirmed (one driver in five games, and the command sequence matches the 93C46 data sheet). Status: drafted
  (2026-12-22).

---

## Mega Drive: details the documents leave open

These are gaps rather than errors (details in `docs/cleanroom/MDCORE.md`). Repeat with `NesTest mdtest --part roms --sets
<ROM-set root> --shots <dir>` and `NesTest baseline check tools\NesTest\baselines\md-set.json --roms <ROM-set root>`.

- **The VDP status F flag comes before the vertical interrupt**: it is set as the first blank line starts, and the 68000's
  interrupt follows at that line's picture time. Pac-Man 2 and Tyrants poll the flag with the interrupt enabled and must see
  it before the handler clears it. Unverified how genvdp.txt words the flag's timing. In BeamRacer: `src/MdCore/MdVdp.cs`
  (`VintFlag`). Confidence: confirmed (two games). Status: drafted (2026-12-22).
- **A11100h reads**: the documents give only the bus-grant bit. The other bits read the 68000's prefetched word, as open bus
  does; Time Killers waits on bit 0 of a word read (the low byte of the next opcode). In BeamRacer: `src/MdCore/Md.cs`
  (`ReadSystem16`). Confidence: likely (one game). Status: drafted (2026-12-22).
- **68000 details the Motorola manuals are brief on**: the address-error frame (info word with bits 15-5 of the opcode, R/W,
  I/N and the function code; stacked PC = prefetch address - 4; the per-instruction order of writes and faults), CHK's N, Z,
  V, C, DIVU / DIVS overflow flags, and a few cycle counts, all taken from the SingleStepTests 680x0 data. Unverified how that
  data was produced (it is test data, not a hardware capture that this repository documents). Repeat: `NesTest m68ktest`.
  Confidence: likely. Status: drafted (2026-12-22).

---

## 32X: details the documents leave open

These are gaps rather than errors; Sega's 32X Hardware Manual and its supplements do not describe them, and they were settled
by running games and the cartridges' own start-up code as black boxes (details in `docs/cleanroom/32X.md`). Repeat with
`NesTest marstest "<game>.32x" --frames <n> --trace --shot <png>` and `NesTest baseline check
tools\NesTest\baselines\32x-set.json --roms <ROM-set root>`.

- **A routine at C0h in the 68000 vector ROM**: Knuckles' Chaotix, Virtua Racing Deluxe, Golf Magazine 36 Great Holes and
  Sangokushi IV call it with A130F1h in A1, a value in D0 and the Z80 held; from those callers it writes D0 to (A1) from outside
  the cartridge's ROM. In BeamRacer: the built-in vector ROM (`src/MdCore/MarsBoot`). Confidence: confirmed (four games).
  Status: drafted (2026-12-22).
- **The H interrupt vector at 70h is writable** while the rest of the vector ROM is not: every cartridge's start-up code stores
  8802A2h there and some games store their own handler (NFL Quarterback Club waits for a flag its handler sets). In
  BeamRacer: `src/MdCore/Md.Mars.cs`, `src/MdCore/Mars.cs` (`WriteHintVector`). Confidence: confirmed. Status: drafted
  (2026-12-22).
- **GBR at the hand-over**: games read the system registers through GBR without setting it (RBI Baseball '95 waits on FM at
  @(0,GBR)), so the boot programs leave GBR at 20004000h. Confidence: likely (one game). Status: drafted (2026-12-22).
- **FEN reads 1 while a visible line is read out**, not only during an auto fill: Metal Head sets FM and waits for FEN to read
  1 before reading the frame buffer. In BeamRacer: `src/MdCore/Mars.Video.cs`. Confidence: likely (one game). Status: drafted
  (2026-12-22).
- **A PC-relative load or MOVA in a delay slot addresses from the branch destination**: After Burner Complete's routines load a
  mask in the slot from a literal pool after the common tail their BRAs jump to. Unverified whether the SH-1 / SH-2
  Programming Manual's delay-slot notes already say this; if they do, this item is not a gap. In BeamRacer:
  `src/Sh2Core/Sh2.Ops.cs` (`Delayed`). Confidence: likely (one game). Status: drafted (2026-12-22).

---

## SuperGrafx: VPC priority settings 01b and 10b are swapped

- **Document**: sgxtech.txt (Charles MacDonald, "SuperGrafx technical documentation"), the HuC6202 VPC's priority field.
- **Says**: "For 01b, VDC #1 sprites are shown behind the VDC #2 background. [...] For 10b, VDC #2 sprites are shown in
  front of the VDC #1 background and behind VDC #1 sprites."
- **Shown**: the two descriptions belong to the other values. 01b puts VDC #2's sprites in front of VDC #1's background and
  behind VDC #1's sprites; 10b puts VDC #1's sprites behind VDC #2's background.
- **Evidence**:
  - 1941 Counter Attack writes 77h to both priority registers ($0008 and $0009) and keeps them for the whole game, with the
    windows off. VDC #1 draws the player's plane, the score and the status bar (as sprites) with the clouds; VDC #2 draws
    the sea, the islands and the enemy planes. With the documented order the plane, score and status bar vanish behind
    the sea, leaving sprite-shaped holes; with the swap the game looks as it does on the console, enemies over clouds.
  - Daimakaimura's time and score display and Madou King Granzort's hero are hidden with the documented order and shown
    with the swap.
  - Others had already suspected the swap (nesdev forum, "SuperGrafx VPC emulation", 2017).
  - The sweeps' hidden-layer check flags 1941 "cutout" with the documented order (43% of the plane's and HUD's front
    sprite pixels show VDC #2's sea, in 255 of 390 sampled frames) and nothing with the swap: `NesTest layertest` (the
    regression test) or `NesTest layertest game "<1941>.sgx" [--documented-vpc]`.
  - Repeat: `NesTest pcetest --film "<game>.sgx" --every 300 --frames 3600 --shots <dir>`; the SuperGrafx stored results are
    `tools/NesTest/baselines/sgx-set.json`.
- **Proposed correction**: "For 01b, VDC #2 sprites are shown in front of the VDC #1 background and behind VDC #1 sprites.
  [...] For 10b, VDC #1 sprites are shown behind the VDC #2 background. However, the VDC #1 background has missing
  sprite-shaped areas where its sprites are, even though they are hidden behind both background layers." (The two
  paragraphs exchanged, nothing else changed.)
- **In BeamRacer**: `src/PceCore/Pce.Video.cs` (`MixVpc`); clean-room note in `docs/cleanroom/PCENGINE.md`.
- **Confidence**: likely. Three games agree and none contradicts, but no game using 10b has been identified yet, so 10b's
  behaviour rests on the swap alone. The "missing sprite-shaped areas" detail of 10b is unverified.
- **Status**: drafted (2026-12-22).

---

## PC Engine: details the documents leave open

These are gaps rather than errors; they are settled by what games need (details in `docs/cleanroom/PCENGINE.md`).

- **HuC6280 CLI and PLP**: take effect for interrupts one instruction late, as on the 6502 family. Without it, interrupt
  handlers that begin "push, CLI, read the VDC status" re-enter forever. Proposed addition to the HuC6280 instruction
  descriptions: "As on the 6502, clearing I with CLI or PLP lets a pending interrupt in only after the next instruction."
  Confidence: confirmed (several games). Status: drafted (2026-12-22).
- **HuC6270 raster compare**: matches the display's lines and the first line after it (that one a moment after the vertical
  blank interrupt), not further down the blank. Confidence: likely. Status: drafted (2026-12-22).
- **384 KB HuCards**: answer as three 128 KB parts (first 256 KB at banks 00h-1Fh, last 128 KB at 20h-3Fh, 40h-4Fh and
  60h-6Fh, middle 128 KB again at 50h-5Fh and 70h-7Fh). Confidence: open (one layout breaks Dungeon Explorer). Status: drafted
  (2026-12-22).

---

## Commodore 64 VIC-II: the last line of a sprite

- **Document**: C. Bauer, "The MOS 6567/6569 video controller (VIC-II) and its application in the Commodore 64", section
  3.8.1 (sprite rules), rule 8.
- **Says**: in the first phase of cycle 16 MCBASE is increased, and when it reaches 63 the sprite's DMA and display are
  switched off.
- **Shown**: read literally, the display goes off in cycle 16 of the line that should show the sprite's 21st line, before
  the beam reaches most X positions, so most sprites would be 20 lines tall. Sprites are 21 lines tall on the machine (every
  game's sprites, and the 21 lines of sprite DMA `viciitest` counts). BeamRacer shows a line of sprite data fetched while the
  display is on at the next X match, and drops it at that sprite's next pointer fetch if the beam never reached its X.
- **Evidence**:
  - Games' sprites keep their 21st line (the C64 set's stored results, `tools/NesTest/baselines/c64-set.json`).
  - Repeat: `NesTest viciitest` (the check "sprite DMA for 21 lines"); `NesTest baseline check tools\NesTest\baselines\c64-set.json`.
- **Proposed correction**: add to rule 8: "The sprite line fetched in the line where MCBASE reaches 63 is still shown when the
  beam reaches the sprite's X coordinate in that line; the display is switched off after it."
- **In BeamRacer**: `src/CommodoreCore/VicII.Sprites.cs`; clean-room note in `docs/cleanroom/COMMODORE-VICII.md`
  ("The last sprite line").
- **Confidence**: likely (the 21-line height is certain; the exact moment the display goes off is BeamRacer's model).
- **Status**: drafted (2026-12-22).

---

## Atari 2600: the RIOT timer at power-on

- **Document**: the 6532 RIOT data sheet and the 2600 programming guides' timer description.
- **Says**: nothing about the timer's state at power-on (it is undefined until a program writes TIM1T / TIM8T / TIM64T /
  T1024T).
- **Shown**: games that read the timer before ever setting it need it still counting at its slow rate: BeamRacer starts it at
  40h counting by 1024 cycles. Started past zero (counting every cycle), Activision's Boxing and Checkers do not start (named
  in the code; the clean-room note names Boxing and Pitfall II).
- **Evidence**:
  - Repeat: `NesTest compat "<2600 set>\Boxing (USA).zip"`; the stored results `tools/NesTest/baselines/a2600-set.json`.
- **Proposed correction**: add: "The timer's power-on state is undefined; programs should set it before reading it. Some
  released games read it first and work only if it is still counting at the 1024-cycle rate with a non-zero count."
- **In BeamRacer**: `src/AtariCore/A2600/Riot.cs` (`Reset`); clean-room note in `docs/cleanroom/ATARI.md` ("What was observed
  instead of read").
- **Confidence**: likely (games depend on it; the real chip's state varies).
- **Status**: drafted (2026-12-22).

---

## FM Towns: details the documents leave open

Gaps in the FM TOWNS Technical Databook (Part I, English translation) and the FMTOWNS知識WIKI that the original firmware
depends on; settled by running the user's own boot ROMs and the MS-DOS 6.2 boot disk on the core as black boxes (details and
sources in `docs/cleanroom/FMTOWNS.md`).

- **FMR text and kanji VRAM**: the 4 KB windows at C8000h and CA000h are sprite RAM's first 4 KB and the 4 KB at 2000h (the
  boot ROM writes text through C8000h and reads it back at 81000000h). Proposed addition to the memory map: "C8000h-C8FFFh
  and CA000h-CAFFFh are views of sprite RAM offsets 0000h-0FFFh and 2000h-2FFFh." Evidence: MS-DOS 6.2's prompt is invisible
  without it, `NesTest fmtownstest --roms <dir>`. In BeamRacer: `src/FmTownsCore/Towns.cs` (MapC0). Confidence: likely (one
  ROM set and one OS). Status: drafted (2026-12-22).
- **FMR registers as I/O ports**: the memory-mapped registers at CFF80h-CFFDFh are also reached at I/O ports FF80h-FFDFh
  (MS-DOS uses the ports). In BeamRacer: `src/FmTownsCore/Towns.Io.cs`. Confidence: likely. Status: drafted (2026-12-22).
- **Keyboard key codes**: the Databook's key-address diagram is not translated. The main block's codes (Esc 01h, digits
  02h-0Bh, Tab 10h, Q row 11h-1Ch, Return 1Dh, A row 1Eh-29h, Z row 2Ah-34h, space 35h, keypad 36h-47h) match MS-DOS 6.2's
  own key table and typing at its prompt. In BeamRacer: `src/FmTownsCore/TownsKeyboard.cs`. Confidence: likely (main block
  only). Status: drafted (2026-12-22).
- **CD-ROM drive replies**: the Databook calls the command set unpublished. A seek with status answers 00h and later 04h; a
  read answers 22h per sector and 06h at the end (end MSF inclusive); the table of contents answers 16h / 17h pairs. In
  BeamRacer: `src/FmTownsCore/Towns.Cd.cs`. Confidence: open (the boot ROM and one game's IPL accept them; the rest of the
  protocol is unknown). Status: drafted (2026-12-22).

---

## MSX BIOS: the VDP routines leave interrupts enabled

- **Document**: Grauw's "MSX BIOS calls" list (map.grauw.nl/resources/msxbios.php), the entries WRTVDP (0047h), RDVRM
  (004Ah), WRTVRM (004Dh), SETRD (0050h), SETWRT (0053h), FILVRM (0056h), LDIRMV (0059h), LDIRVM (005Ch), DISSCR (0041h) and
  ENASCR (0044h).
- **Says**: nothing about the interrupt state after these calls (it does say that RDSLT turns interrupts off and leaves them
  off).
- **Shown**: a game depends on these routines ending with interrupts enabled (they write the VDP's two-byte address or
  register sequence, which must not be split by the interrupt handler's own VDP status read, so they disable interrupts
  around it and enable them at the end). Bosconian's INIT selects its second page with ENASLT, which leaves interrupts off,
  sets the VDP registers with WRTVDP, puts its game loop on H.KEYI and then waits in `JP $` forever; it contains no EI on that
  path. With interrupts left as the caller had them, the screen stays black; with the routines enabling them, the game runs.
  King & Balloon and Mappy start the same way. Seen by running the games (BeamRacer's own BIOS, `NesTest msxshot`).
- **Evidence**: `NesTest msxshot "Bosconian (Japan).zip" out.png --frames 1200 --press` (the stored results:
  `tools/NesTest/baselines/msx-set.json`).
- **Proposed correction**: add to each of these entries: "Interrupts are enabled on return."
- **In BeamRacer**: `src/MsxCore/MsxBios.Vdp.cs` (`VdpEi`); clean-room note in `docs/cleanroom/MSX.md`.
- **Confidence**: likely. Three games need it and none contradicts; which of the routines enable interrupts (all of them, or
  only some) is not settled by these games (open).
- **Status**: drafted (2026-12-22).
