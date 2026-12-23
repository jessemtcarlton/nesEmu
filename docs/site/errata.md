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
