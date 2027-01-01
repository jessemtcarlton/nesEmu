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

## NES: the Datach barcode reader's level and speed

- **Document**: NESdev wiki, "INES Mapper 157", the read register at $6000-$7FFF ("Serial data out from Barcode scanner").
- **Says**: the scanner "just returns a sequence of light and dark periods from a one-dimesional barcode"; the page gives no
  polarity, no level for an empty reader and no speed.
- **Shown**: D3 reads 1 while light (a space or the quiet zone) is under the sensor and 0 while dark (a bar) is; with no card
  it reads 0. With an empty reader reading 1 the games sit in their reading loop for good; with light as 0 they never answer a
  swipe. The games take a module (the narrowest bar) of about 1700 to 4500 CPU cycles (Dragon Ball Z: not at 1500 or 5200),
  either direction, and need a light quiet zone before the bars (8 modules work, 5 do not). Seen black-box: swipes of EAN-13
  numbers at the games' card prompts, with these settings varied one at a time.
- **Evidence**:
  - Dragon Ball Z - Gekitou Tenkaichi Budoukai, SD Gundam - Gundam Wars, J.League Super Top Players, Ultraman Club - Supokon
    Fight! and Yu Yu Hakusho - Bakutou Ankoku Bujutsukai show a character, team or schedule after a swipe at their card
    prompt; each takes some numbers and ignores others (which numbers is not documented).
  - Repeat: `NesTest datachtest <folder of the NES set>`; change `DatachBarcode.Level` (swap 1 and 0) or `CyclesPerModule`
    (1500 or 5200) and the games stop answering.
- **Proposed correction**: add "D3 is 1 while the sensor sees light (white) and 0 while it sees a bar; with no card in the
  slot it reads 0. The games accept a swipe at roughly 1700-4500 CPU cycles per module, in either direction, with a light
  quiet zone before the bars. (Seen in five Datach games; unverified on hardware.)"
- **In BeamRacer**: `src/NesCore/DatachBarcode.cs` (`Level`, `CyclesPerModule = 2500`, `QuietModules = 12`); spec in
  `docs/cleanroom/SPEC.md` section 7e.
- **Confidence**: likely. Five games agree; no hardware measurement.
- **Status**: drafted (2026-12-28).

---

## NES: the Jissen Mahjong controller's read order

- **Document**: NESdev wiki, "Jissen Mahjong controller", the rows read from $4017 D1.
- **Says**: "Row 2 returns: H, G, F, E, D, C, B, A" (and row 1 "<empty>, <empty>, N, ... I", row 3 "<empty>, Ron, ... Start,
  Select"), without saying in words whether the list is in read order.
- **Shown**: the lists are in read order: the first read of row 3 is the empty bit and Start is the seventh. Read the other way
  round (Select first), neither Ide Yousuke Meijin no Jissen Mahjong game leaves its title screen on Start; read as listed,
  both do. Seen black-box with the compat sweep's Start on the controller.
- **Evidence**: `NesTest compat` on both games (the sweep notes press the controller's Start): "ok", the first game deals a
  hand. `NesTest inputtest` ("mahjong: row 3 = empty, Ron second ... Select eighth") holds the order.
- **Proposed correction**: add "Each list is in read order: the first $4017 read returns the first entry." (Rows 1 and 2 follow
  by the same reading; only row 3 is confirmed by the games.)
- **In BeamRacer**: `src/NesCore/JissenMahjong.cs` (`RowBits`); spec in `docs/cleanroom/SPEC.md` section 7d.
- **Confidence**: likely (row 3 confirmed by two games; the tile rows unverified).
- **Status**: drafted (2026-12-28).

---

## NES: VRC5 kanji translation counts from $20

- **Document**: NESdev wiki, "NES 2.0 Mapper 547", Character Translation Operation, the code comment on `row` and `col`.
- **Says**: "row" and "col" are the first and second 7-bit JIS X 0208 code byte, "each minus the $21 offset", before they are
  packed into 32-column thirds and 16-row sixths. The page table's own comments count from $20 ("JIS X 0208 rows $20-$4F.
  $20 is not a valid row number.").
- **Shown**: with $20 subtracted, the student-number screen of all four QTa games reads right ("受講者番号を入力して下さい。"
  with the digits 0-9 below it); with $21 subtracted the same screens show unrelated kanji, kana
  and symbols (seen on Sansu 5 Nen (Jou) and 6 Nen (Jou)). The games write the JIS row to $DD00 and the column to $DC00, as
  the register list says (seen by logging the games' writes: "RAM" is written as $2352, $2341, $234D).
- **Evidence**:
  - The four mapper 547 games of the No-Intro NES set (NHK Gakuen - Space School - Sansu 5 Nen (Jou), 6 Nen (Ge), 6 Nen (Jou),
    Idemitsu - Space College), black-box: `NesTest shot "<game>.zip" 600 out.png`; change the offset in
    `Mapper547.KanjiTile` to $21 and rebuild to see the other picture.
  - `NesTest mappertest` (case "547 QTa kanji translation and IRQ" holds the $20 rule; with $21 five of its checks fail).
- **Proposed correction**: "`row` and `col` are the first and second 7-bit JIS X 0208 code byte, respectively, each minus
  $20 (so that the 32-column and 16-row groups start at $20, as the page table's comments count them)."
- **In BeamRacer**: `src/NesCore/Mappers/Mapper547.cs` (`KanjiTile`); clean-room note in `docs/cleanroom/SPEC.md` section 7b.
- **Confidence**: confirmed (four games' screens read right with $20; two checked with $21 do not).
- **Status**: drafted (2026-12-28).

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

## Game Boy: the VRAM the boot ROMs leave, and SCY in the tile data fetch

- **Document**: Pan Docs, "Power Up Sequence" ("The monochrome boot ROMs read the logo from the header, unpack it into VRAM")
  and "Pixel FIFO", "Get Tile" ("(currentScanline + SCY) & 255").
- **Says**: that the logo is unpacked into VRAM, but not where, in which bitplane, or that the ® mark is left there too; and
  SCY is only named in the "Get Tile" step, so a reader takes the tile row once per tile.
- **Shown**: (1) test programs that use the boot ROM's leftovers: Mealybug Tearoom's objects all use tile 0x19 and show the ®
  mark; its pictures show the mark's pattern in tile 0x19 in colour 1 (bitplane 0 only): `m3_scx_low_3_bits` shows it
  through BGP = 0xFC and `m3_obp0_change` shows it light grey through OBP0 = 0x04 (colour 1 = shade 1). The logo itself
  goes in tiles 1-24 (24 tiles = the 48-byte logo doubled both ways). (2) SCY is read again for each bitplane: a write
  between the two reads mixes rows of the tile (`m3_scy_change`, `m3_scy_change2`; Mealybug's own notes say the same for
  DMG and CGB up to CPU CGB C).
- **Evidence**: `NesTest gbtest --only mealybug` with the Mealybug ROMs pinned in `scripts/fetch-gb-testroms.sh`: without
  the ® tile 7 more of its pictures differ; with the row taken only at "Get Tile", `m3_scy_change2` (CGB) fails and
  `m3_scy_change` differs in 6221 pixels instead of 495 (CGB) and 7472 instead of 855 (DMG). `NesTest gbtest --only boot`
  checks the unpacked tiles.
- **Proposed correction**: (1) add to "Power Up Sequence": "The logo is left in VRAM at 8010h-818Fh (tiles 1-24, each
  nibble doubled to a byte and each row written twice, in bitplane 0 only), followed by the ® mark in tile 19h (8190h-819Fh,
  bitplane 0: 3C 42 B9 A5 B9 A5 42 3C)." (2) add to "Get Tile Data Low" and "Get Tile Data High": "On DMG and CGB up to
  revision C the tile row is computed again from SCY in this step."
- **In BeamRacer**: `src/GbCore/GameBoy.Boot.cs` (`UnpackLogo`), `src/GbCore/GbPpu.Render.cs` (`TileDataAddress`); clean-room
  note in `docs/cleanroom/GBCORE.md`.
- **Confidence**: likely (test pictures from one author, made with his emulator and checked against photos of hardware; the
  order of the doubled rows within a tile and the logo's tile map are not shown by them: unverified).
- **Status**: drafted, not offered (2026-12-28).

---

## Game Boy Color: clearing the window enable does not reset the WY condition

- **Document**: Pan Docs, "Window", "Window rendering criteria", the note: "On GBC, clearing the Window enable bit in `LCDC`
  resets the *Y condition*; `WY` must be set to `LY` or greater for the Window to display again in the current frame."
- **Says**: on the Color, once LCDC bit 5 is cleared the window stays off for the rest of the frame unless WY is written.
- **Shown**: test programs that clear and set LCDC bit 5 on every line without touching WY show the window back on the same
  frame on a CPU CGB C: Mealybug Tearoom `m2_win_en_toggle` (cleared and set in mode 2) and `m3_lcdc_win_en_change_multiple`
  (cleared and set in mode 3, with WX moved ahead) have pictures for "CPU CGB C" in which the window is drawn again on later
  lines of the frame. With the reset these two pictures differ in 8894 and 9136 pixels; without it both match.
- **Evidence**: `NesTest gbtest --only mealybug` with the Mealybug ROMs and pictures at `70e88fb` (CGB against "CPU CGB C").
  The "CPU CGB D" pictures of the two tests differ from the CGB C ones; whether the D revision resets the condition was not
  tested (unverified).
- **Proposed correction**: "On CGB revision C, clearing the Window enable bit does not reset the Y condition: setting it
  again shows the Window on the same frame (Mealybug Tearoom `m2_win_en_toggle`). Other revisions: unverified."
- **In BeamRacer**: `src/GbCore/GbPpu.cs` (`WriteLcdc` no longer clears the WY condition on the Color); `GbPpu.Render.cs`
  (`FetchTileNumber`: the window switched off mid-line); clean-room note in `docs/cleanroom/GBCORE.md`.
- **Confidence**: likely (two test pictures from one author, made with his emulator and checked against photos of hardware;
  no game found that depends on it).
- **Status**: drafted, not offered (2026-12-31).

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
- **An interrupt enabled while pending is taken after the next instruction**: the documents say the VDP's interrupt pending
  state is kept while its enable bit is off, and the MC68000 manual that interrupts are recognised between instructions, but
  not at which instruction boundary an interrupt raised by an instruction's own last write is taken. Sesame Street: Counting
  Cafe writes VDP register 1 with IE0 set while a vertical interrupt is pending and needs the instruction after the write run
  before the handler; taken at the boundary right after the write, the game stayed in a loop with the display off. Repeat:
  `NesTest mdtest --part units` ("an interrupt enabled with one pending is taken after the next instruction") and `NesTest
  mdprobe "Sesame Street Counting Cafe (USA).zip" --frames 600 --vdpregs`. Proposed wording: "An interrupt that a write to the
  VDP's control port enables while it is pending is taken after the instruction that follows the write." In BeamRacer:
  `src/MdCore/Md.cs` (`UpdateIrqAfterWrite`), `src/M68kCore/M68k.cs` (`IrqRoseLate`). Confidence: likely (one game; unverified
  on hardware). Status: drafted (2026-12-28).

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

## Sega CD: details the BIOS manual leaves open

These come from discs of the user's collection run under the user's own Sega BIOS files as black boxes (only effects watched:
the IO registers, the work RAM, the sub CPU's program RAM data area; no BIOS code read) and under BeamRacer's built-in BIOS
(details in `docs/cleanroom/SEGACD.md`). Repeat with `NesTest scdprobe "<disc>" --bios "<BIOS dir>" --frames <n> --calls
--watch 5E80` and `NesTest compat "<disc dir>" --recursive --mcdbios "<BIOS dir>"`.

- **Document**: Mega-CD BIOS Manual (Ver 2.00, Feb. 24 '92), CDBCHK. **Says**: the summary table "Check to see request command
  has been received", the function's FUNC line "Checks to see if request commands to the CD-BIOS control (DRIVE, CD-DA, CD-ROM
  related) have been completed". **Shown**: after DRVINIT with the disc in, Sega's US BIOS 1.10 cleared CDBCHK's carry at once
  while CDBSTAT's bios_status showed 2xxxh (reading TOC) for about ten more frames; Flink waits for CDBCHK, then for 2xxxh to
  appear and then to end, so a CDBCHK that waits for the read's end hangs it. **Proposed correction**: "Checks whether the
  CD-BIOS has taken the last drive, CD-DA or CD-ROM request. A request still being carried out (a TOC read, a seek) is shown by
  CDBSTAT's bios_status, not by CDBCHK." **In BeamRacer**: `src/MdCore/MegaCd.Hle.cs` (CDBCHK, `DriveInit`). **Confidence**:
  likely (one game, the manual's two lines disagree). **Status**: drafted (2026-12-28).
- **Gap**: the main CPU's boot ROM routines games call by address (298h-368h) and the jump table slot FFFDAEh (a backup RAM
  call with _BURAM's function numbers, called from the main CPU) are not in the BIOS manual; games from several publishers
  use them (Final Fight CD, Lords of Thunder, Panic!, Dune, Snatcher, Shining Force CD and others). What each was seen to do is
  in `docs/cleanroom/SEGACD.md` ("Boot ROM routines"). **Confidence**: confirmed for 298h, 344h, 360h and FFFDAEh (several
  games), likely for the rest. **Status**: drafted (2026-12-28).
- **Gap**: CDBTOCREAD past the disc's last track. The manual gives the call's answer for a track on the disc only. Sega's US
  BIOS 1.10 answered Ecco the Dolphin's track 17 (of 16) with 00:02:00, track 0, carry clear, and the game ends its walk
  through the tracks on that answer (with carry set and FFh it walks on for ever). Repeat: `NesTest scdprobe "Ecco the
  Dolphin.chd" --bios "<BIOS dir>" --frames 1420 --calls`. **Proposed wording**: "For a track number past the last track, d0
  returns 00:02:00 with track number 0 and carry is clear." **In BeamRacer**: `src/MdCore/MegaCd.Hle.cs` (`TocRead`).
  **Confidence**: likely (one disc, one track number). **Status**: drafted (2026-12-28).
- **Gap**: CDBSTAT's bytes 20-23 (after first / last track, version and flags). Sega's BIOS keeps the lead-out's time there
  (BCD minutes, seconds, frames, 00h), seen by comparing Ecco the Dolphin's status area under Sega's BIOS with BeamRacer's
  offset by offset (`scdprobe --calls --snap`). **Proposed wording**: "+20: lead-out time (BCD mm ss ff 00)." **In
  BeamRacer**: `WriteStatusTable`. **Confidence**: likely (one disc). **Status**: drafted (2026-12-28).
- **Gap**: _BURAM's answers. BRMINIT returned d0 = 2 (the internal RAM's size in 4 KB units; a 64 KB RAM cartridge gave 10h
  through FFFDAEh), d1 = 12 and "SEGA_CD_ROM", 00h at a1; BRMSTAT on an empty internal RAM 125 free blocks; BRMSERCH of a
  missing file d0 = d1 = 0 with carry. Eye of the Beholder reports the internal RAM "not formatted" when BRMSTAT gives
  fewer free blocks. FFFDAEh on the main CPU is the RAM cartridge's backup RAM call (no cartridge: carry set, d0 = d1 = 0).
  Repeat: `NesTest scdprobe "<Eye of the Beholder>.chd" --bios "<BIOS dir>" --frames 1600 --calls` (and `--cartram 64`).
  **Proposed wording**: add the d0 / d1 values above to BRMINIT, BRMSTAT and BRMSERCH. **In BeamRacer**:
  `src/MdCore/MegaCd.Backup.cs`. **Confidence**: likely (one game). **Status**: drafted (2026-12-28).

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
- **HuC6270 status read in the instruction that runs across the vertical blank**: the read sees VD (and acknowledges it, so
  the interrupt is not taken) when it falls after the display's end. Games that poll VD with "BIT 0000h / BEQ" (or "LDA,
  AND #20h, BEQ") while the vertical blank interrupt is on depend on it: Dungeon Explorer, Busou Keiji - Cyber Cross and Lode
  Runner - Lost Labyrinth wait so; with the interrupt always first they never leave the loop. Evidence anyone can repeat: run
  one of these games in an emulator that raises the VDC's events only between instructions and it stops on its first
  screen with the CPU in that loop (`NesTest pcetest --film <game>` prints the loop). Proposed addition to the VDC status
  description: "The flags are set at the moment of the event; a status read in the same instruction, after the event, sees
  them and clears them before the CPU can take the interrupt." Code: `Pce.CatchUpLineEvents`. Confidence: likely (the exact
  cycle of the read within an instruction is BeamRacer's count of bus accesses). Status: drafted (2026-12-28).
- **HuC6280 interrupt disable register (1402h)**: a write that unmasks a pending request is followed by one more instruction
  before the interrupt is taken, as after CLI. After Burner II's timer handler unmasks its still-pending timer request and
  acknowledges it in the next instruction (STZ 1403h); taken at once, the handler nests until the stack runs into data.
  Proposed addition: "As with CLI, interrupts are polled before the write's last cycle: an interrupt unmasked by a write to
  1402h is taken after the next instruction." Code: `HuC6280.PollBeforeWrite`, `Pce.WriteIo`. Confidence: likely. Status:
  drafted (2026-12-28).
- **HuC6280 timer, reload 0**: "PC-Engine Documentation", page "Joypad, Timer and IRQ" (pce_doc), says the timer "generates
  the TIQ IRQ as soon as it reaches 0, and reloads the register immediately". Read literally a reload of 0 would mean 128
  counts between interrupts (the counter starts at 0 and wraps to 7Fh first). Games show reload 0 as the fastest rate (one
  interrupt per count, every 1024 cycles): 72 of the 297 HuCards of the set play D/A samples one per timer interrupt at
  reload 0 (`NesTest pcetest --timer-census <folder>`). The counter is not always 0 at reload 0 though: Battle Royale starts
  the timer with reload 0 and waits for a count that is not 0, which needs the wrap (7Fh) to show for a moment before the
  reload. Proposed wording: "The counter counts down once per 1024 CPU cycles; passing 0 it raises TIQ and reloads, so the
  interrupt comes every reload + 1 counts (reload 0: every count). The wrapped value (7Fh) can be read for a moment before
  the reload." Code: `Pce.TimerTick`, `Pce.TimerCountAtRead`. Confidence: likely for the rate, open for how long 7Fh shows
  (unverified). Status: drafted (2026-12-28).
- **384 KB HuCards**: answer as three 128 KB parts (first 256 KB at banks 00h-1Fh, last 128 KB at 20h-3Fh, 40h-4Fh and
  60h-6Fh, middle 128 KB again at 50h-5Fh and 70h-7Fh). Confidence: open. Dungeon Explorer's freeze, once blamed on the
  layout, was its vertical blank poll (above); with that fixed, the documented two-chip layout gives the same pictures for
  all 67 384 KB cards of the set over 60 s (2026-12-28), so no game seen tells the two apart. Status: drafted (2026-12-22).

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
  BeamRacer: `src/FmTownsCore/Towns.Cd.cs`. Confidence: likely (the boot ROM and the CD drivers of seven games accept them;
  commands they do not send are unknown). Status: drafted (2026-12-22, extended 2026-12-27).
- **CD-ROM transfer start (04C6h)**: the Databook lists 04C6h's DMA and programmed-I/O bits but not that each write starts the
  transfer of one sector. Games' CD drivers set the DMA channel up for each sector after its 22h status and then write 04C6h;
  a drive that carries the mode over to the next sector sends that sector to the last one's address. Proposed addition: "A
  write to 04C6h with bit 4 (or bit 3) set starts the transfer of the sector now ready; the next sector waits for its own
  write." Evidence: with the mode carried over, Image Fight runs a program of zeros and Nova stops at its logo; with one start
  per sector both reach their title screens (`NesTest fmtownssweep <discs> --roms <dir>`; the rule itself: `NesTest
  fmtownstest`). In BeamRacer: `Towns.Cd.cs` (CdSectorDone). Confidence: likely. Status: drafted (2026-12-27).
- **CD-ROM status interrupt**: the Databook gives 04C0h's interrupt bits but not when the drive raises the interrupt again.
  After the program acknowledges it (04C0h bit 7) the drive raises it again only for a further queued status packet, not for
  the packet being read. Proposed addition: "One interrupt per status packet; acknowledging it does not raise it again for the
  same packet." Evidence: raising it again leaves an interrupt with no status and Wrestle Angels Special's driver waits in its
  handler forever (`NesTest fmtownssweep`; `NesTest fmtownstest` checks the rule). In BeamRacer: `Towns.Cd.cs` (CdTick).
  Confidence: likely. Status: drafted (2026-12-27).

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

---

## MSX BIOS: SNSMAT leaves interrupts enabled

- **Document**: Grauw's "MSX BIOS calls" list (map.grauw.nl/resources/msxbios.php), the entry SNSMAT (0141h).
- **Says**: nothing about the interrupt state after the call.
- **Shown**: a game depends on SNSMAT ending with interrupts enabled. Exoide-Z disables interrupts, reads keyboard rows with
  SNSMAT and then waits for a counter its interrupt routine steps; it has no EI on that path. With interrupts left as the caller
  had them, the screen stays black; with SNSMAT enabling them, the game reaches its title and play. Seen by running the game
  (BeamRacer's own BIOS, `NesTest msxshot`). Making WRTPSG / RDPSG end with interrupts enabled as well starts Othello (Japan)
  but stops Replicart (Japan), so those two are left as they were.
- **Evidence**: `NesTest msxshot "Exoide-Z (Japan).zip" out.png --frames 1800 --press`; `NesTest msxtest` (SNSMAT returns with
  interrupts enabled).
- **Proposed correction**: add to the SNSMAT entry: "Interrupts are enabled on return."
- **In BeamRacer**: `src/MsxCore/MsxBios.cs` (`Snsmat`); clean-room note in `docs/cleanroom/MSX.md`.
- **Confidence**: likely. One game needs it and none contradicts.
- **Status**: drafted (2026-12-28).

---

## Commodore 64 / VIC-20 KERNAL: what cartridges need beyond the jump table

- **Document**: Commodore 64 Programmer's Reference Guide and VIC-20 Programmer's Reference Guide, chapter 5 ("Using the KERNAL"):
  the jump table FF81h-FFF3h and the cartridge autostart ("CBM80" at 8004h, "A0CBM" at A004h).
- **Says**: programs should use the jump table; nothing about the state the reset leaves for a cartridge, about CINT before
  RAMTAS, or about the routines behind the table.
- **Shown**: cartridges call routines behind the table and rely on the original's side effects. Seen from the cartridges' own
  code (`NesTest cbmprobe --trace`) and from small test cartridges run on Commodore's KERNAL as a black box
  (`cbmprobe --original <dir> --at <pc>`, which dumps RAM when the call returns). The full list with each effect is in
  `docs/cleanroom/COMMODORE.md` ("Entries behind the jump table"). The ones most games depend on:
  - the reset enters the cartridge with the chips as the reset line left them (CIA timers stopped, the processor port's DDR 0);
  - CINT called before RAMTAS (HIBASE 0 from the power-on RAM) clears the screen bottom row first at HIBASE as it is at each
    row, so the clear overwrites HIBASE at 0288h and moves to 2000h before it reaches the stack (Galaxian, Battlezone, Tapper);
  - C64 cartridges start at FCEFh (Miner 2049er), call E518h, E5A0h, EA87h and F6BCh, hook the IRQ to EA34h and copy the vector
    table at FD30h; VIC-20 cartridges call E5C3h and EAB2h;
  - CHROUT to the screen, and the CHRIN that reads a line from the keyboard, return with interrupts enabled even when called
    with them off (Trashman, VICMon); the guides' entries for CHROUT and CHRIN say nothing about the I flag;
  - cartridges that hold a BASIC program call BASIC's cold start in parts (C64 E453h, E3BFh, E422h, then E39Dh; VIC-20 E45Bh,
    E3A4h, E404h, then C474h: States and Capitals Tutorial, Kindercomp).
- **Evidence**: `NesTest cbmtest --roms <dir>` runs the same test cartridges on the user's original ROMs and on the built-in
  firmware and checks both against the recorded values (the lines marked "(original ROMs)"; anyone with the [BIOS] zips can
  repeat it); the C64 / VIC-20 compat sweeps (`docs/site/data/compat/c64.json`, `vic20.json`).
- **Proposed correction**: add to the autostart passage: "The cartridge is entered before IOINIT, RAMTAS, RESTOR and CINT: the
  I/O chips are as the reset left them and the RAM variables are not set. A cartridge that calls CINT first finds HIBASE
  (0288h) holding whatever the RAM powered up with." And to CHROUT and CHRIN: "Output to the screen, and input of a line from
  the keyboard, enable interrupts."
- **In BeamRacer**: `src/CommodoreCore/CbmFirmware.cs` (`ResetRoutine`, `BuildRom`), `CbmFirmware.Editor.cs` (`ClearScreen`,
  `KeyTables`, `StopKey`); clean-room note in `docs/cleanroom/COMMODORE.md`.
- **Confidence**: confirmed for the reset state and the CINT clear (several cartridges, black-box runs agree); likely for each
  internal entry (one or two cartridges each).
- **Status**: drafted (2026-12-23); not offered anywhere.
## MSX BIOS: the registers LDIRVM and the other VRAM routines return

- **Document**: Grauw's "MSX BIOS calls" list (map.grauw.nl/resources/msxbios.php), the entries LDIRVM (005Ch), LDIRMV
  (0059h), FILVRM (0056h), SETRD (0050h) and SETWRT (0053h); the MSX2 Technical Handbook's BIOS listing gives the same
  entries.
- **Says**: "Registers: All" (changed), with no values, so a program may not rely on any register after the call.
- **Shown**: a game relies on LDIRVM's results. Moai no Hibou copies its title graphics with a loop of `LD BC,180h /
  CALL LDIRVM / LD BC,800h / ADD HL,BC / EX DE,HL`: it expects HL to come back holding the VRAM address it passed in DE, so
  that adding 800h steps to the next third of the pattern table, and DE to come back past the source. With the registers left
  as they were the later copies go to wrapped addresses and the screen is garbled from the first frames; with the values
  below the title is drawn as on the console. The values were seen by running original BIOS images (supplied by the user,
  never bundled) in BeamRacer as black boxes and storing the registers after each call: the MSX1 BIOS A317E6B4, and the MSX2
  main ROM with SUB-ROM CE4C43DD and the Japanese MSX2 with SUB-ROM 72E67D23. On all three: LDIRVM returns HL = the VRAM
  address (DE in), DE = the source address + BC, BC = 0, A = 0, F = 44h; LDIRMV returns HL as it was, DE = the destination
  + BC, BC = 0, A = 0, F = 44h; FILVRM returns BC = 0 with HL and A kept; SETWRT returns A = (H & 3Fh) | 40h and SETRD A = H & 3Fh (the
  byte they sent to the VDP's address port last). FILVRM's F differs by model: on the MSX1 BIOS it is left as it was, on both
  MSX2 sets it is 43h (checked from 00h and from FFh before the call, since an earlier LDIRMV leaving 44h had hidden the case).
- **Evidence**: `NesTest lrcompare capture --side ours --rom "Moai no Hibou (Japan).zip" --frames 400 --out <dir>` with the
  built-in BIOS before and after the change, and the same game under `beamracer_msx_bios=original` and in blueMSX (the
  comparison's reference); `NesTest msxtest` ("LDIRVM returns HL = the VRAM address ...") checks the values on a synthetic
  cartridge, and its `VramRoutineFlags` sequence (F set to 00h, then FFh, before each routine; registers stored after) is
  how the original BIOS images were run: the same cartridge with the MSX firmware set to Original and the user's ROMs (CRCs
  above).
- **Proposed correction**: LDIRVM: "On return HL = the VRAM address given in DE, DE = the source address + BC, BC = 0, A = 0, F = 44h."
  LDIRMV: "On return DE = the destination + BC, BC = 0, A = 0, F = 44h; HL unchanged." FILVRM: "On return BC = 0, A and HL
  unchanged; F = 43h on the MSX2 (Z, N and C set; P/V clear), F unchanged on the MSX1."
- **In BeamRacer**: `src/MsxCore/MsxBios.Vdp.cs` (`Ldirvm`, `Ldirmv`, `Filvrm`, `Setrd`, `Setwrt`); clean-room note in
  `docs/cleanroom/MSX.md`.
- **Confidence**: likely for LDIRVM (one game depends on it, the original BIOS agrees); the other routines' values are what
  the original MSX1 BIOS gives, not yet needed by a game. The MSX2 question is answered by black-box runs of three ROM sets (the
  MSX1 BIOS A317E6B4; the MSX2 main ROM with SUB-ROM CE4C43DD; the Japanese MSX2 with SUB-ROM 72E67D23): the same registers
  after these routines as the MSX1 BIOS, except FILVRM's F (43h against the MSX1's unchanged F).
- **Status**: drafted (2026-12-22).

## MSX BIOS: the screen-mode routines keep the VDP's interrupt enable
- **Document**: Grauw's "MSX BIOS calls" list (map.grauw.nl/resources/msxbios.php), the entries SETTXT (0078h), SETT32
  (007Bh), SETGRP (007Eh), SETMLT (0081h), INITXT (006Ch), INIT32 (006Fh), INIGRP (0072h) and INIMLT (0075h); the MSX2
  Technical Handbook's BIOS listing gives the same entries.
- **Says**: "Switches to SCREEN 2" (and so on) with the table addresses used, and nothing about VDP register 1's other bits:
  the display, the interrupt enable (IE0) and the sprite size and magnification.
- **Shown**: a game depends on SETGRP leaving R1's interrupt enable as it was. Jyan Friend turns the VDP interrupt off with
  WRTVDP (R1 = 82h), installs its frame handler on H.TIMI, calls SETGRP and INIGRP, sets up its work area and only then turns
  the interrupt on. With SETGRP setting the interrupt enable, the handler ran at once on an unset work area (a count of FFh
  blocks to copy), took longer than a frame, nested every frame and left the screen black. Running the original MSX1 BIOS
  and an MSX2 main ROM with its SUB-ROM (as black boxes, in BeamRacer) on a test cartridge that sets R1 with WRTVDP and calls
  each routine gives: the SETxxx routines change only the mode bits (M1 = 10h for text, M2 = 08h for multicolour) and keep
  bit 7, the display, the interrupt enable and the sprite bits, on both machines; the MSX1's INIxxx routines do the same and
  turn the display on; the MSX2's INIxxx routines and CHGMOD leave R1 = 60h | mode bits | sprite bits (display and interrupt
  on, bit 7 clear) whatever R1 was.
- **Evidence**: `NesTest msxshot "Jyan Friend (Japan).zip" out.png --frames 600` before and after the change (black, then
  the TAITO title as in blueMSX); `NesTest msxtest` ("SETGRP / SETTXT / SETMLT keep R1's other bits ...") checks the values on
  a synthetic cartridge for both models.
- **Proposed correction**: SETTXT, SETT32, SETGRP, SETMLT: "Only the mode bits of VDP register 1 are changed; the display,
  interrupt-enable and sprite bits are kept." INITXT, INIT32, INIGRP, INIMLT: "MSX1: as SETxxx, and the display is turned on.
  MSX2: register 1 is set to display on, interrupt on, with the sprite size and magnification kept."
- **In BeamRacer**: `src/MsxCore/MsxBios.Vdp.cs` (`ModeR1`, `InitR1`, `BaseRegs`); clean-room note in `docs/cleanroom/MSX.md`.
- **Confidence**: likely (one game depends on it; the original BIOS images agree in every case tried: six R1 values for each
  MSX1 routine, four for each MSX2 routine and CHGMOD 4-8).
- **Status**: drafted (2026-12-22).

## GBA: the Classic NES Series cartridges repeat their ROM

- **Document**: GBATEK, "GBA Unpredictable Things" (problemkaputt.de/gbatek-gba-unpredictable-things.htm), the mirroring list.
- **Says**: "BIOS ROM, Normal ROM Cartridges, and I/O area are NOT mirrored", and with no cartridge the game pak area reads
  as "incrementing 16bit values (Address/2 AND FFFFh)"; it does not say what a cartridge with a ROM smaller than its address
  window returns past the ROM's end.
- **Shown**: the Famicom Mini / Classic NES Series cartridges (game codes starting with F) repeat their ROM through the game
  pak area, and a game depends on it. Classic NES Series - Metroid's handler for the emulated NES's joypad strobe copies the
  GBA keys into its latch only when the ROM byte at 08000000h + n equals the one at 08300000h + n (an ARM `eors` of the two,
  then `stmeq`; the game's own code at 03003454h in IWRAM, seen by tracing BeamRacer's bus accesses while it runs). With
  open bus past the 1 MB ROM the two seldom match, so Start was ignored on the title screen; with the ROM repeated every
  1 MB the press is taken at once (in mGBA, the comparison's reference, too). The board database at gbhwdb.gekkio.fi lists an
  OKI MR27V810F (8 Mbit) mask ROM on Classic NES Series - Pac-Man, whose upper address lines are not decoded.
- **Evidence**: `NesTest lrcompare run --system gba --game "Classic NES Series - Metroid"` before and after (docs/site/data/
  compare/gba.json); `NesTest gbatest` ("past the ROM's end: open bus ... on an ordinary cartridge, the ROM's mirror ... on a
  Classic NES Series one").
- **Proposed correction**: add to the mirroring list: "Exception: the Famicom Mini / Classic NES Series cartridges (game code
  Fxxx) use an 8 Mbit (or 32 Mbit) ROM whose upper address lines are not decoded, so the ROM repeats through 08000000h-
  09FFFFFFh (and the wait-state mirrors); at least Classic NES Series - Metroid checks this."
- **In BeamRacer**: `src/GbaCore/GbaCartridge.cs` (`Mirrored`), `src/GbaCore/Gba.Bus.cs` (`RomRead16`, and `PeekByte`, which the memory viewer and the BIOS read through); clean-room note in
  `docs/cleanroom/GBACORE.md`.
- **Confidence**: likely (one game shown to depend on it, the ROM chip agrees; whether every cartridge of the series repeats,
  and the 32 Mbit Famicom Disk System titles' period, are not checked).
- **Status**: drafted (2026-12-22).

---

## GBA BIOS: the decompressors refuse some source addresses

- **Document**: GBATEK, "BIOS Decompression Functions" (problemkaputt.de/gbatek-bios-decompression-functions.htm).
- **Says**: describes the source as "Source Address, pointing to data as such" and the header; it says nothing about
  sources the BIOS will not read.
- **Shown**: BitUnPack, LZ77, Huffman, RL and the Diff filters (SWI 10h-18h) write nothing when address bits 25-27 of the
  source are all clear (the BIOS, 00004000h-01FFFFFFh, and the addresses from 10000000h up that repeat them). All but Huffman
  also write nothing when the end of the source (source + 4 + the header's size; for BitUnPack source + the info block's
  length) has those bits clear, which happens when it wraps past 0FFFFFFFh. A refused call moves r0 past the header (not for
  BitUnPack and Huffman) and leaves r3 unchanged (BitUnPack, LZ77, Huffman), 0 (LZ77 to VRAM), 170h (RL, Diff8) or BA4h
  (Diff16). Seen by calling each function on the console's BIOS (a user's own copy, run as a black box) with chosen
  registers and memory: sources 01000000h, 10000000h, F0000000h and FFFFFFFFh are refused, 0F0100FCh is accepted and
  0F010100h (with SRAM filled with FEh, so the size reaches past 0FFFFFFFh) is refused, except by Huffman. Riviera - The
  Promised Land and Samurai Evolution - Oukoku Geist call LZ77 with FFFFFFFFh; decoded anyway, open-bus data overwrote a
  function pointer in work RAM and both jumped to unmapped memory.
- **Evidence**: `NesTest gbatest --part hw --bios <gba_bios.bin>` (the "writes nothing" checks pass on the console's BIOS and
  the built-in one); `NesTest gbatest --part bios --bios <gba_bios.bin>` (A/B list `FromBios*`, `FromEnd*`); the two games in
  `NesTest gbatest --part library`.
- **Proposed correction**: add to the decompression chapter: "The functions refuse a source whose address bits 25-27 are all
  zero (BIOS ROM, unused memory 00004000h-01FFFFFFh and its mirrors), and, except HuffUnComp, a source whose end (address +
  4 + data size) has bits 25-27 zero; then nothing is written and r0 is advanced by 4 (not for BitUnPack/HuffUnComp)."
- **In BeamRacer**: `src/GbaCore/Gba.Bios.cs` (`DecompressRefused`); clean-room note in `docs/cleanroom/GBACORE.md`.
- **Confidence**: confirmed for the addresses tried (every function, several sources each); BitUnPack's end check rests on one
  case (FFFFFFFFh + 108h).
- **Status**: drafted (2026-12-27).

---

## GBA BIOS: what IntrWait leaves in r11, r12 and below the stack pointer

- **Document**: GBATEK, "BIOS Halt Functions", IntrWait (problemkaputt.de/gbatek-bios-halt-functions.htm), and "BIOS RAM
  Usage".
- **Says**: the parameters, that the function waits in halt and that the handler must set the flags at 3007FF8h; nothing
  about the registers the game's handler sees during the wait or the stack the BIOS uses.
- **Shown**: while the console's BIOS waits in IntrWait / VBlankIntrWait, r11 = 1Fh and r12 = 04000000h, and the 16 bytes
  below the caller's stack pointer hold (from the top) the caller's LR, 0, 170h and r4. Seen by stopping the console's BIOS
  in its halt and reading registers and memory (black box). Bubble Bobble - Old & New and Elevator Action - Old & New write
  the BIOS flags in their handler through r12 ([r12 - 8] = 03FFFFF8h, the mirror of 03007FF8h): with another r12 the flag
  never reaches the BIOS and they wait forever at a black screen. Both Tennis no Ouji-sama 2004 games read a word of that
  frame that they never wrote, and without it loop in internal RAM.
- **Evidence**: `NesTest gbatest --part hw --bios <gba_bios.bin>` ("IntrWait waits with r12 = 04000000h, r11 = 1Fh", "keeps
  LR, 170h and r4 below the caller's stack pointer", "waits in system mode with the stack pointer 16 bytes down"); the four
  games in `NesTest gbatest --part library`.
- **Proposed correction**: add to IntrWait: "During the wait the user's IRQ handler is entered with R11 = 1Fh and R12 =
  04000000h (some games rely on R12 to reach IF / the BIOS flags at [R12-8]); the BIOS keeps 16 bytes on the caller's stack
  below SP (LR, 0, 170h, R4)."
- **In BeamRacer**: `src/GbaCore/Gba.Bios.cs` (`IntrWait`, `IntrWaitCheck`); clean-room note in `docs/cleanroom/GBACORE.md`.
- **Confidence**: confirmed (the console's BIOS shows it; four games depend on part of it).
- **Status**: drafted (2026-12-27).

---

## GBA: reads from 10000000h up

- **Document**: GBATEK, "GBA Memory Map" (problemkaputt.de/gbatek-gba-memory-map.htm) and "GBA Unpredictable Things"
  (problemkaputt.de/gbatek-gba-unpredictable-things.htm).
- **Says**: the memory map lists "10000000-FFFFFFFF Not used (upper 4bits of address bus unused)", which reads as the
  addresses repeating 00000000h-0FFFFFFFh; "Unpredictable Things" says that accessing 10000000h-FFFFFFFFh "returns the
  recently pre-fetched opcode" (open bus). The two do not agree, and neither says what writes there do.
- **Shown**: three games need different answers, so neither statement alone fits them. Hello Kitty Collection - Miracle
  Fashion Maker's heap allocator merges free blocks without checking for the end of the list: it reads block 0's fields
  from the BIOS region (the BIOS latch, E55EC002h after an IRQ, as GBATEK's BIOS section describes) and follows that pointer
  until [pointer + 1Ch] reads 0. Every opcode the BIOS latch can hold is E0000000h or above, so with open bus the loop never
  ends and the game stays black; with the upper 4 bits ignored, E55EC01Eh is palette RAM, still 0, and the game runs. Duel
  Masters (Japan) takes a pointer from past the end of a ROM table (E8400804h) and reads script bytes through it: with the
  upper bits ignored they are ROM data at 08400804h and the game goes black after its name entry; with open bus it plays
  on. The Powerpuff Girls - Mojo Jojo A-Go-Go starts its sound driver with a null work area, so it reads and writes
  through the BIOS latch (E3A02004h after a SWI): with the upper bits ignored the writes land in IWRAM and the game goes
  black entering the first level; if those reads return 0 (writes dropped) it resets; with open bus it plays on. Seen by
  running the games with each rule on the built-in BIOS, whose BIOS latch values follow GBATEK (Duel Masters and The
  Powerpuff Girls were also seen to break on the console's BIOS with the upper bits ignored).
- **Shown since (2026-12-31)**: Hello Kitty Collection does not need the upper bits ignored. Run black-box in Mesen 2
  (`--testrunner` with a Lua script: memory callbacks on the loop's addresses and the CPU registers, no source read), the
  loop runs 728 rounds with the same open bus values in its registers (D1E9D1E9h, 28002800h: its own THUMB opcodes), then
  one load takes 25 cycles instead of 7 and returns 0: it waited for a DMA (the sound FIFO's, moving silence) and got the
  DMA's last value. GBATEK's "Unpredictable Things" leaves this open ("Theoretically, this might also change if a DMA
  transfer occurs"). With open bus from 10000000h up and the DMA's value on the bus for the instruction after a transfer,
  all three games play.
- **Evidence**: the three games in `NesTest gbatest --part library --list <file>` (60 s: all boot; Hello Kitty Collection
  reaches its dialogue); `NesTest gbatest --part hw` "open bus after a DMA" (a DMA3 word, then two loads from 10000000h: the
  first gives the DMA's word, the second the prefetched opcode).
- **Proposed correction**: for "Unpredictable Things": "10000000h-FFFFFFFFh read as unused memory (the prefetched opcode),
  not as a mirror. A read that waits for a DMA returns the last value the DMA moved instead (unverified on a console; seen
  in a reference emulator and needed by Hello Kitty Collection - Miracle Fashion Maker)." For the memory map: "upper 4 bits
  of the address bus unused" should not be read as mirroring.
- **In BeamRacer**: open bus from 10000000h up, writes ignored (`src/GbaCore/Gba.Bus.cs`); the DMA's last value for the CPU's
  first instruction after a transfer (`_dmaBusHeld`, `src/GbaCore/Gba.Dma.cs`); clean-room note in `docs/cleanroom/GBACORE.md`.
- **Confidence**: medium (three games agree with the rule; the DMA case is seen in a reference emulator, not measured on a
  console).
- **Status**: drafted (2026-12-27), updated 2026-12-31; not offered anywhere.

---

## Super FX: FMULT with Dreg = R4 writes R4

- **Document**: fullsnes (nocash, problemkaputt.de/fullsnes.htm), "GSU Multiply Opcodes".
- **Says**: "Do not use FMULT with Dreg=R4 (this will reportedly leave R4 unchanged)."
- **Shown**: the public Super FX test program GSUFMULT (PeterLemon's GSU tests, `testroms/snes/peterlemon/CHIP/GSU/GSUTest/
  FMULT/GSUFMULT.sfc`) runs FMULT into each of R0-R15 and checks the result and flags; its R4 row expects the product's
  high word in R4, like every other register. With R4 left unchanged that row shows FAIL; with R4 written, all rows pass.
- **Evidence**: `NesTest sneschips trace testroms/snes/peterlemon/CHIP/GSU/GSUTest/FMULT/GSUFMULT.sfc 300 --count 0 --idle
  --pngs 300 --png <dir>/fmult.png` and look at the picture; `NesTest gsutest` ("FMULT with Dreg = R4 writes R4").
- **Proposed correction**: "FMULT with Dreg=R4 stores the result in R4 like any other register (a test program agrees); the
  report that R4 stays unchanged is not confirmed."
- **In BeamRacer**: `src/SnesCore/SnesSuperFx.Ops.cs` (the FMULT / LMULT case); clean-room note in `docs/cleanroom/SNESCHIPS.md`.
- **Confidence**: open. One test program shows it, and whether its expected values were taken from a console is not known;
  no game is known to use FMULT into R4.
- **Status**: drafted (2026-12-25).

---

## Super FX: the opcode table's clocks are 10.7 MHz figures with the prefix, and the RAM timings it asks about

- **Document**: fullsnes (nocash, problemkaputt.de/fullsnes.htm), the GSU opcode tables ("Clks") and "Uncached
  ROM/RAM-Read-Timings"; "Code-Cache" ("maybe 6 times refers to 21MHz mode, and 3 times to 10MHz mode?").
- **Says**: the tables give one clock figure per opcode without saying for which clock or whether the ALT / WITH prefix is
  in it (ADC Rn 3D 5n "2", LM "11"); "RAM Write: 10 cycles per word at 21MHz, or unknown at 10MHz?", "ROM/RAM
  Opcode-byte-read: 3 cycles at both 21MHz and 10MHz?", "Possibly ROM/RAM-byte read/write are all having the same timing".
- **Shown**: not by a game or a console; by the SNES Development Manual book II (archive.org SNESDevManual), which the
  tables come from. Its instruction pages are for the 10.7 MHz chip and give cache / ROM / RAM figures: ADC Rn 2 from the
  cache and 6 from ROM, two bytes at 3 each, so the figure counts the prefix byte. Chapter 7's examples are for 21.4 MHz:
  7.2.1 example 3 (STW right after STW: the second takes 10 clocks, waiting for the RAM write buffer) and example 4 (7 when
  three clocks come between); 7.3 example 5 (LM 14, INC 1, SM 4 = 19 clocks at 21.4 MHz), so a load at 21.4 MHz is not
  the 10.7 MHz figure. Three emulators measured as black boxes (Mesen-S, bsnes, Mesen 2) agree with the prefix rule
  (ADC 2.2 clocks) and the store figures (STW;STW 18), but take about 1 clock for a load (LDW, LM) at both speeds, which
  neither document gives.
- **Evidence**: book II's instruction pages in chapter 9 (ADC, LDW, LM, STW, SM) and chapter 7's examples 1-6; `NesTest gsutest` checks each figure;
  `NesTest gsutest --probe-rom <file>` writes a probe cartridge for any emulator or a console (results in WRAM 1C00h,
  `gsutest --probe-read <dump>`).
- **Proposed correction**: "The Clks column is the cache figure at 10.7 MHz (Development Manual), and includes the
  ALT1/ALT2/ALT3/WITH prefix byte. At 21.4 MHz: RAM word write 10 clocks (the RAM write buffer lets the GSU go on; a second
  store waits), LM 14 clocks (Development Manual 7.3 example 5)."
- **In BeamRacer**: the "Match documentation" Super FX timing (Emulation > Super NES > Super FX timing; the default, "Match
  emulators", follows the black boxes for loads and pixel writes): `src/SnesCore/SnesSuperFx.cs` (`LoadClocks`, `WriteClocks`,
  `UncachedExtra`, `RamWait`) and `SnesSuperFx.Ops.cs`; clean-room note in `docs/cleanroom/SNESCHIPS.md` ("Instruction timing") and the comparison in
  `docs/cleanroom/SNESCORE.md`.
- **Confidence**: likely for the prefix and the 10.7 MHz column (two documents agree, and so do the black boxes); open for
  the load figures at 21.4 MHz (one manual example; the black boxes disagree; no console measured).
- **Status**: drafted (2026-12-28).

---

## SA-1: either write enable opens the BW-RAM protected area to both CPUs

- **Document**: SNES Development Manual, book II, section 1, 4.1.22 SBWE and 4.1.23 CBWE (https://archive.org/details/SNESDevManual);
  fullsnes (nocash), "SA-1 Memory Control", 2226h-2228h.
- **Says**: SWEN (2226h bit 7) "cancels BW-RAM write protection from Super NES CPU" and CWEN (2227h bit 7) "from SA-1 CPU",
  which reads as one bit per CPU; fullsnes asks whether the protection can be disabled "via ports 2226h/2227h?".
- **Shown**: Kirby's Dream Land 3 (USA) sets SBWE = 80h, CBWE = 00h and BWPA = 02h (the first 1 KiB protected), then has the
  SA-1 write BW-RAM 0014h, the flag the console's loop at C1:0914 waits for. With one bit per CPU the write is lost and the game
  stays on a white screen; with either bit opening the area to both CPUs the intro runs.
- **Evidence**: `NesTest snesrun "Kirby's Dream Land 3 (USA).zip" --frames 1200 --watch-bw 14` (the byte changes only with the
  second reading) and `--png <file>` at frame 1200 (the intro's panels); `NesTest sa1test` ("either write enable opens the
  protected area to both CPUs").
- **Proposed correction**: add to 4.1.22-4.1.23: "The protected area is writable by both CPUs while either SWEN or CWEN is 1."
- **In BeamRacer**: `src/SnesCore/SnesSa1.cs` (`BwOpen`); clean-room note in `docs/cleanroom/SNESCHIPS.md`.
- **Confidence**: likely (one game, no contradiction).
- **Status**: drafted (2026-12-25).

---

## SA-1: the bit reader's start address (VDA) must wrap into the ROM

- **Document**: fullsnes (nocash), "SA-1 Variable-Length Bit Processing", 2259h-225Bh.
- **Says**: VDA is a 24-bit address that "probably originated at 000000h" (a plain ROM offset); nothing on addresses past the
  end of the ROM.
- **Shown**: Jumpin' Derby (Japan, 2 MiB ROM) writes DXB = 81h at its first frame and every VDA in bank D7 (D73F7Ch, D73A3Ch).
  Read as an unfolded offset the start is past the end of the ROM and the reader returns zeros: the menus draw on white with
  the lower half of the screen empty. Folded into the ROM the menus and the horse pictures draw. Taken through the Super MMC,
  D7:3F7C with DXB 81h is ROM 173F7Ch, the same as the plain offset folded into 2 MiB, so the game does not tell which of the
  two the chip does (unverified). The only other game of the set that writes VDA (Mini Yonku Shining Scorpion, 00:0000) reads
  offset 0 under either.
- **Evidence**: `NesTest sneschips trace "Jumpin' Derby (Japan).zip" 0 --sa1 --count 3000 --span 900` (the port log: 2221h = 81h
  at frame 1, VDA writes in bank D7) and `NesTest sneschips sweep <dir> <out> --chip Sa1 --pngs 900`; `NesTest sa1test` ("VDA
  D7:3F7C on a 2 MiB cartridge with DXB 81h reads ROM 173F7Ch", and with DXB 87h, past the ROM, the same
  bytes: the fold BeamRacer chose).
- **Proposed correction**: "VDA's start wraps into the ROM (Jumpin' Derby writes addresses in bank D7 on a 2 MiB ROM). Whether
  it is a plain offset or a CPU address mapped by the Super MMC is not known."
- **In BeamRacer**: `src/SnesCore/SnesSa1.Io.cs` (`BitReaderStart`: folded, through the Super MMC as an untested choice);
  clean-room note in `docs/cleanroom/SNESCHIPS.md`.
- **Confidence**: open (one game, and it does not decide the mapping).
- **Status**: drafted (2026-12-25).

---

## Sharp SM510 / SM-5A: LB's circled plus is OR, and the SM-5A's LB words

- **Document**: Sharp, 1990 Microcomputers Data Book, SM510 instruction set (book page 157), LB x (40h-4Fh); the same book's
  SM500 instruction set (book pages 126-127), LB, which the SM-5A (1986 MOS Semiconductor Data Book, no instruction table)
  shares.
- **Says**: SM510: "BL3, BL2 <- x(I3) (+) x(I2); BL1, BL0 <- x(I3, I2); BM1, BM0 <- x(I1, I0)", with a circled plus, which
  reads as exclusive OR. SM500: "BL <- x(I3, I2)" only.
- **Shown**: on the SM510, BL3 and BL2 take I3 OR I2: LB 4Ch-4Fh load word F, not word 3. On the SM-5A (13-word files), LB
  loads words 0, 9, 10, 11: BL3 = I3 OR I2, BL2 = 0, BL1, BL0 = I3, I2.
- **Evidence**:
  - Turtle Bridge's ACL routine clears file 7 from word F down with LBL, then the other files with the same loop started by
    LB 4Eh. Read as XOR it clears 4 words of each file, the display file included; read as OR, whole files. With XOR,
    Turtle Bridge, Oil Panic and Rain Shower never start a game; with OR they do, and the other five SM510 games still play.
  - In the four SM-5A games, LBL never addresses words 0, 9, 10 or 11 of files 0-3 and addresses every other word. Mickey
    Mouse ~ Egg's and Chef's display loops shift exactly 9 columns into the 9-bit W' starting from word 9 or 10, and 11-17
    columns starting from word 1 or 2, which loses Mickey's figure.
  - Repeat: `NesTest gwtest --part games --roms "<folder of the dumps>"` (every game starts from Game A and moves on Left /
    Right), and `NesTest gwarttest --segments "<game>.zip" --hold GameA@300-320` to watch the segments.
- **Proposed correction**: SM510 LB x: "BL3, BL2 <- x(I3) OR x(I2)" (the symbol being inclusive OR). SM-5A: "LB x: BL3 <-
  x(I3) OR x(I2), BL2 <- 0, BL1, BL0 <- x(I3, I2), BM1, BM0 <- x(I1, I0)" (unverified against Sharp's own SM-5A manual).
- **In BeamRacer**: `src/GwCore/GwCpu.Sm510.cs` and `src/GwCore/GwCpu.Sm5a.cs` (`LbWord`); clean-room note in
  `docs/cleanroom/GWCORE.md`.
- **Confidence**: likely. Eight SM510 and four SM-5A programs agree and none contradicts, but no Sharp document confirms it.
- **Status**: drafted (2026-12-25).

---

## Super NES PPU: what TM / TS show for a layer the BG mode does not have

- **Document**: fullsnes (nocash, problemkaputt.de/fullsnes.htm), "BG Modes" (the layers of each mode), 212Ch / 212Dh TM / TS
  (the layer enable bits) and 2133h SETINI bit 6 (EXTBG).
- **Says**: the mode table lists which layers each mode has (BG4 only in mode 0, BG3 in modes 0 and 1, BG2 in all but mode 6,
  and in mode 7 only with EXTBG), and TM / TS have one enable bit per layer, but nothing says what an enable bit shows for a
  layer the current mode does not have. The EXTBG passage leaves mode 7's BG2 open ("replacing BG2???").
- **Shown**: games set those bits, and their pictures are whole only if such a layer shows nothing (judged by eye, in a
  review of the pictures, not against a console). Of the 1,698 games
  in one Super NES set, 418 enable a layer their mode lacks at some point. Earlier, the BeamRacer renderer showed whatever
  that layer's row had last held. In 45 of those games that was visible as stale streaks or blocks. It hid Art of Fighting's
  fight, NBA Hang Time's title and the Spectre and Ballz 3D floors on the main screen. With the layer transparent, all 45
  draw cleanly, and work RAM is unchanged in every game.
- **Evidence**: run a game with `NesTest snesrun "<game>.zip" --frames <n> --png <file>` on a build before branch
  `gsu-state-fix` and on one after it, and compare the pictures. `NesTest snestest --part state` checks the rule on a
  synthetic cartridge (BG4 in modes 1 and 7, BG2 in mode 7 without EXTBG).
- **Proposed correction**: add to TM / TS: "An enable bit for a layer the current BG mode does not have (BG3 / BG4 outside
  the modes that have them, BG2 in mode 6, and BG2 in mode 7 with SETINI.6 off) shows nothing: the layer is transparent."
- **In BeamRacer**: `src/SnesCore/SnesPpu.Render.cs` (`RenderLine`, the `drawn` mask); clean-room note in
  `docs/cleanroom/SNESCORE.md` and `docs/cleanroom/SNESCHIPS.md`.
- **Confidence**: likely (many games agree and none contradicts, but no test program or document confirms it).
- **Status**: drafted, not offered (2026-12-25).

---

## Super NES: BGnHOFS keeps more than 10 bits between its two writes

- **Document**: fullsnes (nocash, problemkaputt.de/fullsnes.htm), "210Dh - BG1HOFS ... 2114h - BG4VOFS".
- **Says**: "1st Write: Lower 8bit; 2nd Write: Upper 2bit", and `BGnHOFS = (Current<<8) | (Prev&~7) | ((Reg>>8)&7)`.
- **Shown**: the formula is right only if Reg keeps bits 8-10 of the first write's result until the second write: the
  second write takes the scroll's low three bits from there. Read as a 10-bit register (as "Upper 2bit" suggests), bit 2 of
  the low byte is lost, and every horizontal scroll with bit 2 set is drawn 4 pixels to the left. Walking right in
  Earthworm Jim, BG1's scroll then reads 58h, 59h, 5Ah, 5Bh, 58h, 59h... instead of counting up, and the picture judders;
  Aladdin's street judders the same way. Kept whole, both scroll smoothly.
- **Evidence**: `NesTest snesscrolltest` ("BGnHOFS 5Ch then 00h: scrolled by 92"; with the register cut to 10 bits the
  column is found at the scroll of 88); `NesTest snesscrolltest --roms <Super NES set>` (Earthworm Jim and Super Mario World
  walking right: BG1's scroll never steps back; in Super Mario World it stepped back 77 times in 600 frames before).
- **Proposed correction**: add after the formula: "Reg here is the value the previous write left, including its bits 8-10
  (the low byte's three low bits after a 1st write); only bits 0-9 are used as the scroll offset."
- **In BeamRacer**: `src/SnesCore/SnesPpu.cs` (`Write`, $210D-$2114; the renderer cuts to 10 bits in `SnesPpu.Render.cs`);
  clean-room note in `docs/cleanroom/SNESCORE.md`.
- **Confidence**: confirmed (three games and the formula agree).
- **Status**: drafted (2026-12-25).

---

## Super NES: HDMA started mid-frame, case 1 begins without a transfer

- **Document**: fullsnes, "SNES DMA and HDMA Notes", "Starting HDMA midframe".
- **Says**: case 1 (420Ch still zero, the frame's first HDMA) "will behave as expected (src increases, and remain decreases
  from 02h downto 00h)"; case 2 (420Ch already nonzero) starts "with do_transfer=1", and "Case 2 may need more research".
  The lead-in says the starting point "seems to depend on whether any HDMA channels were already active in the current
  frame", while the two cases are named by 420Ch's value; which of the two decides is left open. Whether case 1's first
  line counts the remain count down or fetches an entry at once is not stated either; the recipe's "42xAh=01h ;remain
  count" (a count of 1 left to run out before the table at 43x8h is read) is the basis taken here.
- **Shown**: "as expected" means the channel starts with do_transfer=0: on its first line it only counts the line counter
  down, then reads the next entry from the table address. Aladdin (USA) sets its foreground channel's table address in
  vertical blank, leaves the line counter at 01h and enables the channel from an IRQ at line 8. Starting with a transfer,
  the table's line count 01h and first data byte go to BG2HOFS and the foreground awnings are drawn at the wrong scroll,
  jumping by 256 pixels every few frames; starting without one, the parallax bands come out right. BeamRacer picks the
  case by HDMAEN's value at the write (as the cases are named), so a game that clears HDMAEN mid-frame and enables a channel
  again later in the same frame is treated as case 1 even though channels were active earlier in the frame (untested: no
  game or test program seen doing it). That case 1's first line only counts down follows the recipe's remain count of 1.
- **Evidence**: `NesTest snesscrolltest` ("HDMA started mid-frame as the frame's first channel" and "HDMA channel added
  mid-frame beside a running one"); `NesTest snesscrolltest --roms <Super NES set>` (Aladdin, first street).
- **Proposed correction**: "Case 1 ... behaves as expected: the channel starts with do_transfer=0, so its first line only
  decrements the remain count (taken from 43xAh) and, when that reaches 0, fetches the next entry from 43x8h/43x9h."
- **In BeamRacer**: `src/SnesCore/Snes.cs` (`WriteIo`, $420C); clean-room note in `docs/cleanroom/SNESCORE.md`.
- **Confidence**: likely (one game; case 2 follows the document and no game is known to need it).
- **Status**: drafted (2026-12-25).

---

## Super NES: the V-IRQ is raised when $4200 or VTIME is written during line VTIME

- **Document**: fullsnes, "SNES PPU Interrupts" (4200h NMITIMEN bits 5-4 "2=At V=V + H=0", 4209h/420Ah "gets set when the
  V-Counter gets equal to the V-Count register value") and "SNES Timing H/V Events" ("H=2.5, V=VTIME V-IRQ"); the SNES
  Development Manual, book I, 4209H/420AH ("When the coordinate counter becomes the count value set, the IRQ will be
  applied") and 4211H TIMEUP ("Even if V-EN = 0 and H-EN = 0 are set ... this flag will be reset").
- **Says**: the V-IRQ is raised as the V counter reaches VTIME, at H=2.5, and turning the timer off acknowledges it. Neither
  document says what happens when the V-only IRQ is turned on, or VTIME is set to the current line, later in that line.
- **Shown**: RoboCop versus The Terminator (USA) needs the IRQ raised then. It splits the screen with V-IRQs at lines 8, 31
  and 32; the line-8 handler turns the screen on. Its line-31 handler sets VTIME to 32, waits for that line's H-blank flag,
  writes three PPU registers, and acknowledges by writing $4200 = 81h (timer off) and A1h (V-IRQ on) at about H=10 and H=22
  of line 32, after line 32's IRQ was raised at H=2.5 (with fullsnes' memory speeds, the H-blank flag at H=274 and the
  handler's 308 clocks after it). With the IRQ lost, the line-32 handler runs in the next frame, sets VTIME to 8 after line
  8 has passed, and that frame stays in forced blank: every second frame was black. Raised by the A1h write, the line-32
  handler runs at once and every frame is drawn. F-1 Grand Prix (Japan) does the same with a VTIME write: in its race
  demo the line-8 handler sometimes ends in line 9 and then sets VTIME to 9, about 62 dots into that line; without the IRQ
  raised there the frame's later splits (lines 71, 120, 164, 223) were lost and its speedometer and lap panel were not drawn
  in that picture. Seen with frame pictures and a log of the $4200 / $4209 / $4211 / $2100
  accesses with their line and dot (never by reading another emulator's code). The game is not known to flicker on
  consoles (unverified); bsnes' public change log lists it among the games fixed by "many critical errors in IRQ timing"
  (v0.018), a symptom only. The NMI follows the same rule in fullsnes ("4210h - RDNMI": raised when "[4200h].7 AND
  [4210h].7 changes from 0-to-1").
- **Evidence**: `NesTest snestest --part irq` (a synthetic program polling TIMEUP on line VTIME) and
  `NesTest snestest --part games --roms <Super NES set>` (RoboCop versus The Terminator: no black frame from 1500 to 2400
  with the baseline's input); `NesTest snesrun "RoboCop versus The Terminator (USA).zip" --frames 2402 --start --png <f>
  --png-at 2400,2401` before and after branch `snes-robocop-blink`; `NesTest snesrun "F-1 Grand Prix (Japan).zip" --frames
  2460 --start --png <f> --png-at 2460` (the speedometer and lap panel).
- **Proposed correction**: add to 4209h/420Ah: "In V-only mode (4200h bits 5-4 = 2) the condition holds from H=2.5 of line
  VTIME to the end of that line, and the flag is set when the condition becomes true: also when 4200h turns the V-IRQ on, or
  4209h/420Ah set VTIME to the current line, after H=2.5. Writing 4200h with the IRQ already on (the condition already true)
  sets nothing." Whether the H and H+V modes behave alike for a write within their one dot is not known.
- **In BeamRacer**: `src/SnesCore/Snes.cs` (`WriteIo`, `IrqConditionNow`); clean-room note in `docs/cleanroom/SNESCORE.md`.
- **Confidence**: likely (two games need it and none of 40 compared contradicts it; no test program or console
  measurement).
- **Status**: drafted, not offered (2026-12-26).

## Super NES: an NMI raised during a DMA waits for the instruction after it

- **Document**: fullsnes, "SNES PPU Interrupts", 4210h RDNMI.
- **Says**: the NMI is executed "around after the next opcode", and "if a DMA transfer is in progress, then it is somewhere
  after the DMA". Where exactly is left open.
- **Shown**: an NMI whose vblank starts while a general-purpose DMA runs is taken after the instruction that follows the
  $420B write, not between the DMA and that instruction. Popful Mail (Japan) fills 48 KiB of VRAM from its NMI handler (a
  DMA of 393216 master clocks, longer than a frame) and clears its fill request with the next instruction (STZ). Taken
  between the DMA and the STZ, the next NMI found the request still set and started the same fill again, for ever; the
  stack ran down through the direct page and the game never showed a picture. With the NMI taken after the STZ, the game
  runs. Zool (USA) went from black to running with the same change, and Chibi Maruko-chan - Harikiri 365-nichi no Maki
  (Japan) from black at the end of the 30 s sweep to booting. Seen with an instruction trace and the stack pointer's
  path (never by reading another emulator's code).
- **Evidence**: `NesTest snestest --part nmi` (a synthetic 64 KiB DMA across the vblank: the NMI handler must see the next
  instruction's count) and `NesTest snestest --part games --roms <Super NES set>` (Popful Mail and Zool run to frame 2400);
  `NesTest snesrun "Popful Mail (Japan).zip" --frames 200 --trace 3000000 --stop-at 00F6CE --stop-from 62` shows the nesting.
- **Proposed correction**: add to 4210h: "An NMI that becomes pending during a DMA started by 420Bh is executed after the
  opcode that follows the 420Bh write (the CPU looks for it at the end of that opcode)."
- **In BeamRacer**: `src/SnesCore/Snes.Dma.cs` (`RunGpDma`); clean-room note in `docs/cleanroom/SNESCORE.md`.
- **Confidence**: likely (three games need it; no game of the whole set (1746) got worse with it).
- **Status**: drafted, not offered (2026-12-27).

---

## Super NES: the 65C816 takes an IRQ waiting at a CLI after the next instruction

- **Document**: fullsnes, "CPU 65XX Microprocessor" opcode lists (CLI: "I=0").
- **Says**: nothing about when a cleared I flag lets a waiting IRQ in.
- **Shown**: as on the 6502 family, an IRQ already waiting when CLI runs is taken after the instruction that follows the CLI.
  Marko's Magic Football (Europe) ends its NMI handler with PLP, CLI, RTI. An H-IRQ that came during the handler was
  taken between the CLI and the RTI, with the main program's data bank (7Fh) still set; its IRQ handler then read 7F:4211
  (work RAM) instead of TIMEUP, did not acknowledge, and was taken again at its own CLI before its RTI, four stack bytes
  lower each time, until the stack ran out of page 1 and the CPU ran into data (around frame 1130). With the IRQ taken
  after the RTI, the game plays on. Seen with an instruction trace (never by reading another emulator's code).
- **Evidence**: `NesTest snestest --part irq` (an IRQ waiting through three frames with I set: after CLI, the handler must
  see the next instruction's count) and `NesTest snestest --part games --roms <Super NES set>` (Marko's Magic Football runs
  to frame 2400); `NesTest snesrun "Marko's Magic Football (Europe) (En,Fr,De,Es).zip" --frames 1140 --start --trace
  3000000` shows the descent.
- **Proposed correction**: add to the CLI description: "As on the 6502, an IRQ that is already pending is recognised only
  after the opcode that follows CLI." Whether PLP and REP behave alike on the 65C816 is not known (no game seen to depend
  on it).
- **In BeamRacer**: `src/SnesCore/Cpu65816.cs` (`IrqAfterCli`, `Step`); clean-room note in `docs/cleanroom/SNESCORE.md`.
- **Confidence**: likely (one game needs it, the 6502 family is documented to behave so, and no game of the whole set
  (1746) got worse with it).
- **Status**: drafted, not offered (2026-12-27).

---

## Super NES: a CONTROL port reset clears a console write the SPC700 has not seen yet

- **Document**: fullsnes, "SNES APU I/O Ports" (00F1h CONTROL bits 4-5, "Reset Port 00F4h/00F5h Input-Latches ... Reset to
  00h"; "The CPUIO inputs are latched inside of the SPC700 (at time when the Main CPU writes them)").
- **Says**: a write by the main CPU is latched when it is made, and the reset sets the latches to 00h. It does not say how
  a write made just before the reset, and a read of the port just after either, are ordered within the SPC700's cycles.
- **Shown**: a console write made in the SPC700 cycle before a CONTROL write that resets its port is cleared by it, while
  a read in that cycle would not have seen it yet; BeamRacer models this as a read taking the port at the start of its
  cycle and the reset acting at its end. Kishin Douji Zenki - Tenchi Meidou (Japan) needs it: its sound driver resets the
  ports and reads port 1 eight SPC700 cycles later, waiting for all four to read 00h, while the console writes 10h to port 1
  every 6 SPC700 cycles (7.9 across the DRAM refresh) until port 0 reads $AA. With the read and the reset at the same point
  of their cycles a write always falls between them, both sides wait for good and the game stays black; with the reset a
  cycle later than the read, the game boots. Rendering Ranger R2 (Japan) gets past a port-3 handshake where it had stopped
  at frame 900 with the same change. Seen with a log of the port accesses with the SPC700 cycle and the console's line and
  clock (never by reading another emulator's code).
- **Evidence**: `NesTest snestest --part ports` (a write in the cycle before a reset is cleared; one in its cycle or later
  is seen) and `NesTest snestest --part games --roms <Super NES set>` (both games run to frame 2400); `NesTest snesrun
  "Kishin Douji Zenki - Tenchi Meidou (Japan).zip" --frames 600 --ports 6000 --ports-from 1 --port-cycles` shows the
  loop: the console's writes of 10h to port 1 at DA:03D9 end after about 1400; with the read and the clear at the same
  point they go on to frame 600.
- **Proposed correction**: add to bits 4-5: "The reset also clears a value the main CPU wrote during the SPC700 cycle
  before the CONTROL write, which a read in that cycle would not yet return." The exact point within the cycle is not
  known; a console measurement would settle it.
- **In BeamRacer**: `src/SnesCore/SnesApu.cs` (`ReadLead`, `ApplyDue`, `ClearPortIn`); clean-room note in
  `docs/cleanroom/SNESCORE.md`.
- **Confidence**: open (two games need it and no game of the whole set got worse; the order within a cycle is inferred, not
  measured).
- **Status**: drafted, not offered (2026-12-27).

---

## Atari Jaguar: the CRY pixel's intensity is the low byte

- **Document**: the Markdown transcription of the Jaguar manuals in the public `asterick/jag-docs` repository, its colour
  page (the CRY pixel layout).
- **Says**: places the intensity in the CRY word's upper bits and the colour below it.
- **Shown**: the colour (cyan nibble, red nibble) is the upper byte and the intensity the lower byte, as the Technical
  Reference Manual revision 8 has it in three places (LBUF: "the less significant byte is the intensity"; PACK / UNPACK; the
  pixel data path: "the more significant eight bits specify the colour"). With that layout the boot ROM's red logo and the
  games' title screens (Cybermorph, Tempest 2000, Doom's status bar) come out in their colours.
  Seen in the pictures the core draws (never by reading another emulator's code).
- **Evidence**: `NesTest jagprobe "Cybermorph (World) (Rev B).zip" --frames 450 --shots <dir>` and, with the boot ROM,
  `NesTest jagprobe <game> --bios <boot ROM> --frames 150 --shots <dir>` (the logo); `NesTest jaguartest --part video`
  ("CRY red", "CRY blue").
- **Proposed correction**: "A CRY pixel is 16 bits: bits 15-12 the cyan component, bits 11-8 the red component (together the
  colour byte that indexes the red, green and blue tables), bits 7-0 the intensity."
- **In BeamRacer**: `src/AtariCore/Jaguar/JaguarColour.cs`; clean-room note in `docs/cleanroom/JAGUAR.md`.
- **Confidence**: confirmed (the manual itself, the boot ROM and several games agree).
- **Status**: drafted, not offered (2026-12-27).

## Atari Jaguar: which blitter registers hold the Gouraud intensity integers

- **Document**: Jaguar Technical Reference Manual revision 8, the appendix "Blitter Gouraud Z and Intensity ports" (page
  133).
- **Says**: the new intensity ports are "an alternative mapping of the existing source data (intensity integers), pattern
  data (intensity fractions)".
- **Shown**: the same manual's register list ("F02240 Source data, or computed intensity fractional parts", "F02268 Pattern
  data, or computed intensity integer parts"), the B_I0-B_I3 description ("the computed intensity integer parts (pattern
  data) and computed intensity fractional parts (source data)") and its Gouraud example (pattern 00DC00C700B1009C =
  intensity integers and colour, source = fractions) say the reverse; the appendix has the two swapped. Not yet tested by a
  game that shades through the ports (open).
- **Evidence**: the manual's pages; `NesTest jaguartest --part video` covers the blitter's data paths.
- **Proposed correction**: "... the existing pattern data (intensity integers and colour), source data (intensity
  fractions), source Z1 (Z integers) and source Z2 (Z fractions) registers."
- **In BeamRacer**: `src/AtariCore/Jaguar/Blitter.cs` (`SetIntensity`); clean-room note in `docs/cleanroom/JAGUAR.md`.
- **Confidence**: likely (three passages of the manual against one; no game evidence yet).
- **Status**: drafted, not offered (2026-12-27).

## Atari Jaguar: B_IINC's sign is bit 23, and its top byte stays clear

- **Document**: Jaguar Software Reference Manual (revision 10, as circulated with the Technical Reference Manual), B_IINC ("This
  32-bit register holds the integer and fractional parts of the intensity increment ... the top eight bits will modify the
  colour value, and should therefore normally be left set to zero") and the Gouraud example in "Gouraud Shading and
  Z-Buffering" ("I Inc FFA9B66C", a negative increment with its top byte set).
- **Says**: the register description wants the top byte clear; the example sign-extends a negative increment into it. Neither
  says how a negative increment is written with the top byte clear.
- **Shown**: games write negative increments as a signed 8.16 number in the low 24 bits, bit 23 the sign, with the top byte
  0: Doom's and Alien vs Predator's texture lighting (B_CMD 41802801h: SRCEN, GOURZ, DSTA2, the source LFU, SRCSHADE) writes
  B_IINC values such as 00E84000h (-23.75) and 00FA5000h (-5.69) to darken walls. Read as an unsigned 32-bit increment these
  brighten every texel to white (the washed-out 3D views BeamRacer showed before); read as signed 24-bit they darken, and the
  pictures come out as expected. Seen by logging the blitter's registers as games start blits (never by reading another
  emulator's code).
- **Evidence**: `NesTest jagprobe "Doom (World).zip" --frames 900 --shots <dir>` (the demo's 3D view); the B_IINC values from
  the blitter's start hook; `NesTest jaguartest --part bus` ("SRCSHADE with a negative IINC darkens", "Gouraud pixel 1").
- **Proposed correction**: "Bits 0-23 hold the increment as a signed 8.16 number (bit 23 the sign); bits 24-31 are added to
  the colour and should normally be zero. The example's FFA9B66C is the same increment as 00A9B66C when TOPBEN and TOPNEN are
  clear."
- **In BeamRacer**: `src/AtariCore/Jaguar/Blitter.cs` (`Run`, the IINC sign extension; `Shade`); clean-room note in
  `docs/cleanroom/JAGUAR.md`.
- **Confidence**: confirmed (two games, and the manual's example agrees once its top byte is ignored).
- **Status**: drafted, not offered (2026-12-27).

## PlayStation: GPUSTAT bit 31 in 480-line mode during vertical blanking

- **Document**: psx-spx (the Nocash PSX Specifications as kept at psx-spx.consoledev.net), "GPU Status Register", bit 31
  ("Drawing even/odd lines in interlace mode (0=Even or Vblank, 1=Odd)") and the note under it ("In 480-lines mode, bit31
  changes per frame. And in 240-lines mode, the bit changes per scanline. The bit is always zero during Vblank").
- **Says**: the bit reads 0 in vertical blanking in both modes.
- **Shown**: in 480-line interlaced mode Chrono Cross needs the bit to keep the field that was shown through vertical
  blanking. After New Game its vertical blank callback (run from the interrupt handler with interrupts off) waits until bit 31
  differs from the value it saw the previous time, then swaps the display. With the bit at 0 in blanking, two callbacks in a
  row both start at 0, the second waits a whole field, the next vertical blank is already pending when it returns, and the
  handler calls it again: the game never leaves its interrupt handler and the screen stays black. With the bit following the
  field through blanking, every callback finds a new value at once and the game goes on to its name entry and the first
  scene. Seen by tracing the game's exceptions, its callback's entry and exit and its GPUSTAT reads (never by reading another
  emulator's code). 240-line mode is unchanged (the per-line toggle, zero in blanking).
- **Evidence**: Chrono Cross (USA) disc 1: New Game; `NesTest ps1test --bios <file> --disc <Chrono Cross CD1> --frames 5400
  --press 2000` (before: a black screen after New Game; after: the name entry and the first scene);
  `NesTest ps1test` ("GPU: in 480-line mode GPUSTAT bit 31 is the field in vertical blanking").
- **Proposed correction**: "In 480-line mode bit 31 changes per frame (field) and keeps its value during Vblank; in 240-line
  mode it changes per scanline and is zero during Vblank."
- **In BeamRacer**: `src/Ps1Core/Gpu.cs` (`Status`); clean-room note in `docs/cleanroom/PS1.md`.
- **Confidence**: likely (one game depends on it; no game was seen to need the bit at 0 in blanking in 480-line mode; not
  measured on hardware). Where in blanking the field changes (BeamRacer: at line 0) is not known.

## Sega Saturn: which bits of the SCU DSP's ALU MOV ALH reads

- **Document**: Sega, *SCU User's Manual* (ST-097-R5-072694), chapter 4, "MOV [s],[d]" (D1-bus source codes 1001 "ALU LOW"
  and 1010 "ALU HIGH") and the ALU description ("able to output up to 48 bits").
- **Says**: the source codes name ALL and ALH as the ALU's low and high parts, and the ALU is 48 bits wide, but the passage
  does not say which bits ALH is: the upper 16 bits (47-32) or the upper 32 bits (47-16).
- **Shown**: nothing yet. No Saturn game or test program was at hand; this is a gap in the document, recorded so it can be
  settled when games run.
- **Evidence**: the manual's pages only. `NesTest saturntest` does not depend on ALH.
- **Proposed correction**: none until games or a test program show which is right.
- **In BeamRacer**: `src/SaturnCore/ScuDsp.cs` reads ALH as bits 47-32 (marked unverified); clean-room note in
  `docs/cleanroom/SATURN.md`.
- **Confidence**: open (no evidence).
- **Status**: drafted, not offered (2026-12-30).

## PlayStation: when the BIOS's memmove copies backward

- **Document**: psx-spx, "Kernel (BIOS)", "A(2Ch) - memmove(dst, src, len) - bugged".
- **Says**: memmove uses "a backwards transfer when src<dst (and, for some reason, only when dst>=src+len)", and the backwards
  variant transfers len+1 bytes.
- **Shown**: with SCPH-1001 run as a black box, memmove(S+1, S, 3) on "abcdef" gives "aabcdf" (a backward copy of 4 bytes:
  the regions overlap, dst < src+len), and memmove(D, S, 3) with D far above S gives "abc" followed by D's old bytes (3 bytes:
  no overlap, dst >= src+len). So the backward, len+1 transfer is taken when dst < src+len, the opposite of the parenthesis.
- **Evidence**: `NesTest ps1bios --bios <SCPH1001.BIN>`, the checks "memmove onto an overlap above copies len+1 bytes
  backward" and "memmove without an overlap copies len bytes"; both BIOSes give the same results (with the BIOS file the
  test lists any difference).
- **Proposed correction**: "... by using a backwards transfer when src<dst and the regions overlap (dst<src+len). BUG: the
  backwards variant transfers len+1 bytes from [src+len..src] down to [dst+len..dst]."
- **In BeamRacer**: `src/Ps1Core/Ps1Boot/libc.s` (`memmove`); clean-room note in `docs/cleanroom/PS1.md`.
- **Confidence**: likely (one BIOS version, SCPH-1001; others not run).
- **Status**: drafted (2026-12-31).

## PlayStation: where the BIOS's strtok starts its next call

- **Document**: psx-spx, "Kernel (BIOS)", "A(23h) - strtok(src, list)".
- **Says**: the function skips the separators that follow a separator and memorizes the address of the first non-separator
  for the next call; `",,TEXT,,,END" with list=","  returns "", "TEXT", "END"`.
- **Shown**: with SCPH-1001 run as a black box, that call sequence returns "", "EXT", "ND", and "A,BC,D" with "," returns
  "A", "C": the next call starts one byte past the first non-separator. With a list of two characters (",.") the results are
  as psx-spx gives them ("", "", "TEXT", "", "", "END").
- **Evidence**: `NesTest ps1bios --bios <SCPH1001.BIN>`, the three strtok checks.
- **Proposed correction**: replace the first example by `",,TEXT,,,END" with list="," returns "", "EXT", "ND"` and add: "the
  skipping (one-character lists only) memorizes the address one byte after the first non-separator, so that character is
  lost: "A,BC,D" returns "A", "C"."
- **In BeamRacer**: `src/Ps1Core/Ps1Boot/libc.s` (`strtok`); clean-room note in `docs/cleanroom/PS1.md`.
- **Confidence**: likely (one BIOS version; what happens when the string ends right after the separators is not known:
  BeamRacer stops at the end).
- **Status**: drafted (2026-12-31).

## PlayStation: which events the BIOS's memory card functions deliver

- **Document**: psx-spx, "Kernel (BIOS)", "BIOS Memory Card Functions" (A(ABh) _card_info, B(4Dh) _card_info_subfunc,
  A(55h) _bu_init, A(AFh) card_write_test, B(50h) _new_card) and "BIOS Event Summary" (F0000011h, F4000001h).
- **Says**: the event summary lists F4000001h (SwCARD) among the "higher level file/device events" and F0000011h (HwCARD)
  among the "lower level hardware I/O events", each with 4 (done), 100h, 2000h and 8000h; _card_info_subfunc "can be used to
  check if the most recent call to _card_write has completed okay"; card_write_test "resets the card changed flag"; _new_card
  makes the BIOS "ignore the card change flag on the next read/write operation". It leaves open which class each low-level
  function delivers to, and what the card changed flag does to a read or a write.
- **Shown**: with SCPH-1001 run as a black box (eight events opened, SwCARD and HwCARD with each spec, watched every frame
  after each call): _card_info, _card_load and card_write_test deliver their result to both SwCARD and HwCARD with the same
  spec; _card_info_subfunc, _card_read and _card_write only to HwCARD. Without a card the spec is 100h. While the card's FLAG
  bit 3 is set (every card at power on), a read, a write and _card_info answer 2000h and the write is not made; after
  _new_card the next one answers 4. _bu_init clears the flag on a formatted card (its write test writes sector 3Fh) and
  leaves it on an unformatted one. Games depend on the SwCARD event of _card_info: Tail Concerto, Resident Evil 3, Final
  Fantasy VI (Anthology), Chrono Trigger (Final Fantasy Chronicles), Final Fantasy Tactics and Silent Hill wait for it at
  their memory card check.
- **Evidence**: `NesTest ps1bios --bios <SCPH1001.BIN>`, the "card events" checks (16 cases; with the BIOS file the test
  lists any difference from the built-in BIOS, and there is none); `NesTest ps1bios discs --bios <SCPH1001.BIN> <discs>`
  with the built-in BIOS before and after the change.
- **Proposed correction**: add under "BIOS Memory Card Functions": "_card_info, _card_load and card_write_test deliver
  their result to both F4000001h (SwCARD) and F0000011h (HwCARD), with spec 4 (okay), 100h (no card) or 2000h (card
  changed, or for _card_load not formatted); _card_info_subfunc, _card_read and _card_write deliver to F0000011h only.
  While the card changed flag (the card's FLAG bit 3) is set, _card_read, _card_write and _card_info end with 2000h and
  the write is not done, unless _new_card was called before; _bu_init resets the flag on a formatted card."
- **In BeamRacer**: `src/Ps1Core/Ps1Kernel.Card.cs` (`CardTick`, `_bu_init`), `src/Ps1Core/Ps1Boot/card.s`
  (`card_info_sub`); clean-room note in `docs/cleanroom/PS1.md`.
- **Confidence**: likely (one BIOS version, SCPH-1001, on BeamRacer's emulated card; six games agree; not on a console).
- **Status**: drafted, not offered (2026-12-31).

## PlayStation: which characters the BIOS's character sets hold

- **Document**: psx-spx, "Kernel (BIOS)", "BIOS Character Sets" and "B(51h) - Krom2RawAdd(shiftjis_code)".
- **Says**: the ROM holds a 16x15 set at BFC66000h, another at BFC69D68h and an 8x15 set at BFC7F8DEh, each glyph 30 or 15
  bytes; Krom2RawAdd gives a glyph's address from its Shift-JIS code, for the codes 8140h..84BEh and 889Fh..9872h.
- **Leaves open**: which characters each set holds and in what order, the bit order of the rows, and what the 8x15 set covers.
- **Shown**: the address gaps fix the counts: (BFC69D68h - BFC66000h) / 30 = 524 glyphs, which is the number of defined cells
  of JIS X 0208 rows 1 to 8 (the symbols, digits, Latin, kana, Greek, Cyrillic and box drawing); 2965 glyphs for the second
  set fill the gap to the 8x15 set, which is JIS rows 16 to 47 (the level 1 kanji, 889Fh..9872h); 95 cells of 15 bytes fill
  the 8x15 set up to charset 5 at BFC7FE6Fh, which is ASCII 20h..7Eh. BeamRacer lays its own glyphs out that way (rows of 16 bits, most significant bit
  left). Whether games depend on it was not tested (no game in the test set was seen to draw text through Krom2RawAdd).
- **Evidence**: the arithmetic above; `NesTest ps1bios` ("font: ..." checks).
- **Proposed correction**: add "The first set holds the 524 defined characters of JIS X 0208 rows 1-8 (8140h..84BEh) in JIS
  order, without the undefined cells; the second the 2965 level 1 kanji (889Fh..9872h); charset 4 the 95 ASCII characters
  20h..7Eh." (as a derivation, until checked).
- **In BeamRacer**: `src/Ps1Core/Ps1Kanji.cs`, `src/Ps1Core/Ps1BuiltInBios.cs`.
- **Confidence**: open (derived from the addresses; not checked against a game or the original ROM's output).
- **Status**: drafted (2026-12-31).

## PlayStation: what StartPAD2 changes besides the pad handler

- **Document**: psx-spx, "Kernel (BIOS)", "B(13h) - StartPAD2()" and "C(0Ah) - ChangeClearRCnt(t,flag)".
- **Says**: StartPAD2 "enqueues the PadCardIrq handler, and does additionally initialize some flags"; ChangeClearRCnt's
  defaults are not given.
- **Shown**: with SCPH-1001 run as a black box, ChangeClearRCnt returns 1 for timers 0, 1, 2 and the vertical blank at the
  shell's start; after InitPAD2 and StartPAD2 the vertical blank's flag is 0 and I_MASK bit 0 (the vertical blank) is set. A
  replacement that leaves the flag at 1 never reaches the PadCard handler: the vertical blank element acknowledges the IRQ and
  ends the exception at priority 1.
- **Evidence**: `NesTest ps1bios --bios <SCPH1001.BIN>`, the checks "ChangeClearRCnt's defaults" and "after InitPAD2 and
  StartPAD2".
- **Proposed correction**: add to StartPAD2: "It sets ChangeClearRCnt(3,0) (so that the PadCardIrq handler receives, and
  acknowledges, the vblank IRQ) and enables the vblank IRQ in I_MASK"; add to ChangeClearRCnt: "All four flags are 1 after the
  kernel's start."
- **In BeamRacer**: `src/Ps1Core/Ps1Boot/card.s` (`start_pad2`), `data.s` (`clear_rcnt`).
- **Confidence**: likely (one BIOS version).
- **Status**: drafted (2026-12-31).

## Nintendo 64: which pixels the RDP blender treats as antialiased edges

- **Document**: n64brew wiki, "Reality Display Processor/Commands", Set Other Modes: the blender ("The blender computes either
  p⋅a+m⋅b or" a second formula, p⋅a+m⋅b over a+b as a fraction (read from the page's text; unverified in its typeset form),
  and "The latter is performed only when force_blend is disabled and anti-aliasing is enabled,
  where it is performed only on edge pixels") and antialias_en ("may enable blending on edge pixels").
- **Says**: blending with memory happens on "edge pixels", but the page does not say how the RDP tells an edge pixel from
  an inside one.
- **Shown**: blending every pixel with partial coverage leaves a light seam along every edge two triangles share: the second
  triangle's edge pixel is mixed with the first triangle's edge pixel, which was already mixed with the background. Blending
  only while the new coverage plus the memory's coverage does not overflow (a sum of at most eight eighths: the pixel's other
  part of the same surface) and writing the pixel unblended when it overflows (a new surface over an old one) removes every
  seam. Seen in the pictures the games draw (never by reading another emulator's code).
- **Evidence**: Super Mario 64 (Mario's face on the title screen) and Wave Race 64 (the rock arch in the attract scene):
  `NesTest n64test --part boot --romdir <dir> --list "Super Mario;Wave Race" --frames 900 --press 400 --shots <dir>`
  (before: a light line along every shared triangle edge; after: none).
- **Proposed correction**: add to antialias_en: "A pixel is blended as an edge pixel when the sum of its coverage and the
  coverage in memory does not overflow (is at most 8); when it overflows the new pixel is written without blending."
- **In BeamRacer**: `src/N64Core/Rdp.Raster.cs` (`Pixel`, the `overflow` rule; also the coverage written with cvg_dest
  clamp and color_on_cvg); clean-room note in `docs/cleanroom/N64.md`.
- **Confidence**: likely (two games agree; the exact overflow boundary at a sum of exactly 8 is not proven).
- **Status**: drafted, not offered (2026-12-31).

## Nintendo 64: the PIF runs the joybus frame at every read

- **Document**: n64brew wiki, "PIF-NUS", the command byte at PIF RAM 3Fh, bit 0 (joybus command processing).
- **Says**: setting bit 0 makes the PIF run the joybus commands in PIF RAM; the page does not say whether the frame runs
  once or at every SI read that follows.
- **Shown**: libultra's controller reads write the command frame (with bit 0 set) only for the first read, and afterwards
  only start SI reads of PIF RAM. If the frame runs once, those games read their pads once and never see a button: Super
  Mario 64, Mario Kart 64 and Wave Race 64 stayed on their titles with Start pressed. When the frame runs at every read until
  a write clears bit 0, the same games read their pads every frame and go past their titles into the game. Seen by counting
  the SI DMAs and the joybus commands each game issues (never by reading another emulator's code).
- **Evidence**: `NesTest n64test --part boot --romdir <dir> --list "Super Mario;Mario Kart;Wave Race" --frames 1800
  --press 600` (before: 2 to 6 pad reads in 1800 frames; after: about one a frame, and the games leave their titles);
  `NesTest n64test` ("Joybus: the frame runs at each read while the joybus bit was last written set").
- **Proposed correction**: add to bit 0: "Once set by a write, the PIF runs the joybus frame at each following PIF RAM read
  until a write leaves the bit clear."
- **In BeamRacer**: `src/N64Core/Pif.cs` (`AfterWrite`, `RunJoybus`); clean-room note in `docs/cleanroom/N64.md`.
- **Confidence**: likely (three games depend on it; whether the bit reads back as set is not known).
- **Status**: drafted, not offered (2026-12-31).
