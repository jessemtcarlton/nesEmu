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
- **Evidence**: the three games in `NesTest gbatest --part library` (Hello Kitty Collection is the one game still black at
  30, 40 and 60 s); the rule is in one place (`Gba.Bus.cs`, the `default` cases of the read and write switches), so each
  variant is a one-line change to try.
- **Proposed correction**: none yet. At most: "Which of the two applies is not settled; games have been found that need
  E5xxxxxxh to read 0 (or palette RAM) and others that need E3xxxxxxh not to reach IWRAM and E8xxxxxxh not to read the
  cartridge."
- **In BeamRacer**: open bus from 10000000h up, writes ignored (`src/GbaCore/Gba.Bus.cs`); clean-room note in
  `docs/cleanroom/GBACORE.md`.
- **Confidence**: open (the games disagree; no measurement on a console).
- **Status**: drafted (2026-12-27).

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
