# MSX and MSX2: sources

The MSX core (`src/MsxCore`) was written from public documentation only. No emulator's source code was read (openMSX, blueMSX,
fMSX, MAME, WebMSX, NLMSX or any other). No BIOS replacement's source was read either (C-BIOS or any other). No MSX ROM was
disassembled or read. BeamRacer's BIOS, SUB-ROM, disk ROM and DOS are independent implementations of the documented entry
points, work area and behaviour. When the user selects the original MSX ROMs, they run as black boxes.

Reused BeamRacer parts: the Z80 (`src/Z80Core`, docs/cleanroom/SMSCORE.md), the TMS9918A of the Sega core (`SmsVdp` in its
SG-1000 mode) for the MSX1's video, and the YM2413 of the Sega core for the FM unit (MSX-MUSIC).

**What was read for this core.** Fetched and read while building it: map.grauw.nl's "MSX BIOS calls" (msxbios.php), "System
variables" (msxsystemvars.php), "MSX2 SUB-ROM BIOS calls" (subrom.php), "VDP commands speed" (vdp_commands_speed.php) and "VDP
programming guide" (vdp_guide.php); Konamiman's GitHub transcription of the MSX2 Technical Handbook: chapter 3 (MSX-DOS),
chapter 4 (VDP, parts a and b) and appendix 4 (work area); the msx.org wiki's "MegaROM Mappers" page; RetroAchievements'
"Game Identification" page. The other documents in the table (the MSX Technical Handbook for the MSX1, the AY-3-8910, RP5C01 and
WD279x data sheets) are cited for facts that are widely published in them, but they were not re-read for this core: the rows
that rest on them are unverified until checked against the documents.

| Part | Sources |
|---|---|
| Machine: slots, subslots, ports (`Msx.cs`) | MSX Technical Handbook (ASCII): the I/O map (98h-9Bh VDP, A0h-A2h PSG, A8h-ABh PPI, 7Ch-7Dh FM, B4h-B5h clock, FCh-FFh memory mapper), primary slots through PPI port A, the secondary slot register at FFFFh (read back inverted), the PPI's port C bits (keyboard row, cassette motor, CAPS lamp, key click); the MSX2 Technical Handbook (Konamiman's transcription on GitHub), chapters 1 and 5: the memory mapper, MSX2 slot use |
| Timing | 3.579545 MHz Z80 with one wait state on each M1 cycle (MSX Technical Handbook, hardware chapter); 228 CPU cycles a line, 262 / 313 lines |
| PSG (`Ay8910.cs`) | General Instrument AY-3-8910 data sheet: registers, tone / noise / envelope generators, the envelope shapes, the I/O ports; the MSX wiring of ports A / B (joystick pins, the select bit R15 bit 6, the keyboard layout bit, the cassette input) from the MSX Technical Handbook. The volume curve is a 3 dB-per-step approximation (unverified) |
| Keyboard (`MsxKeyboard.cs`) | MSX Technical Handbook: the 11-row keyboard matrix (international layout); the Japanese (JIS) layout's row 0-2 symbols from published MSX keyboard layout pictures (unverified in places) |
| MSX1 video | the Sega core's TMS9918A (docs/cleanroom/SMSCORE.md) |
| MSX2 video (`V9938*.cs`) | MSX2 Technical Handbook chapter 4 (VDP): register meanings, the screen modes' table address bits, TEXT 2's blink table and R12 / R13, sprite mode 2 (the colour table 512 bytes before the attribute table, EC / CC / IC, Y = 216 ends the list, eight a line, collision coordinates S3-S6 minus 12 / 8), the palette port and R16, the indirect port and R17, R19 / R23, interlace and alternate pages, the command engine (codes, registers, ARG bits, logical operations, CPU transfers with TR and S7, SRCH's EQ, the register values at a command's end: Table 4.7); Grauw's "VDP commands speed" article (map.grauw.nl: the measured bytes per frame of HMMV, HMMM, YMMM, LMMV and LMMM with sprites on, off and the screen off; the unit costs are derived from them); Grauw's "VDP programming guide" FAQ (SCREEN 8's blue levels 0, 2, 4, 7) |
| Clock chip (`Rp5c01.cs`) | Ricoh RP5C01 data sheet: the four register blocks, the mode register, BCD time and date fields; the MSX2 Technical Handbook's clock chapter (the block 2 / 3 RAM use) |
| SCC (`Scc.cs`) | the msx.org wiki "MegaROM Mappers" page (the SCC's registers at 9800h-98FFh, opened by bank 3Fh at 9000h); the register layout inside (waves at 9800h-987Fh, periods, volumes and the enable bits at 9880h-988Fh, channels 4 and 5 sharing a wave) as commonly described for the SCC (unverified: no page on it was read for this core) |
| Cartridges (`MsxCartridge.cs`) | msx.org wiki "MegaROM Mappers": ASCII 8 KB, ASCII 16 KB, Konami (without SCC) and Konami SCC bank switch addresses and their banks at reset, the ASCII boards with battery RAM (a high bank bit selects it, writable at 8000h-BFFFh), R-Type's board (segment 0Fh, the same as 17h on the 384 KB ROM, fixed at 4000h; 7000h-77FFh switches 8000h), the Harry Fox board (16 KB pages, 6000h switches 4000h, 7000h switches 8000h); the cartridge header ("AB", INIT, STATEMENT, DEVICE, TEXT at 4000h / 8000h: MSX Technical Handbook); mapper detection by counting bank-register writes is BeamRacer's own heuristic; the boards of the 16 cartridges in `MsxCartridge.Boards.cs`, whose bank stores the heuristic cannot see (indexed, computed or not reached in the first frames), were found black-box: each board tried with `NesTest msxshot --mapper` and the picture looked at; R-Type's bank bit masking and Harry Fox's register mirrors are unverified |
| BIOS (`MsxBios*.cs`) | MSX Technical Handbook chapter 2 (BIOS entries 0000h-0159h with their inputs and outputs) and appendix work area; the MSX2 Technical Handbook appendix 4 (work area and hooks, Konamiman's transcription: Appendix4.md); Grauw's MSX assembly page "MSX BIOS calls" and "System variables" (map.grauw.nl/resources/msxbios.php, msxsystemvars.php); the documented ROM ID bytes 002Bh-002Eh, CGTABL 0004h, VDP ports 0006h-0007h; the interrupt behaviour (H.KEYI, H.TIMI, STATFL, JIFFY, the key scan into KEYBUF / NEWKEY / OLDKEY); RDPRIM / WRPRIM / CLPRIM rebuilt from their documented purpose |
| SUB-ROM (`MsxBios.Sub.cs`) | Grauw's "MSX2 SUB-ROM BIOS calls" list (map.grauw.nl/resources/subrom.php): entry addresses, inputs, outputs; EXTROM / SUBROM (015Fh / 015Ch) from the MSX2 Technical Handbook |
| Font (`MsxFont.cs`) | BeamRacer's own 5x7 font (NesCore.Scripting.Font5x7) in 8x8 cells; graphic characters drawn procedurally |
| Japanese font (`MsxFont.Japanese.cs`) | Which character each code holds read off the MSX wiki's chart ("MSX Characters and Control Codes", msx.org, the MSX2+ / turbo R set; JIS X 0201 for A1h-DFh); every glyph drawn by hand for BeamRacer, none taken from the chart's pixels or a character ROM. Japanese machines use it (`MsxBios` CGTABL and the screen set-up) |
| Cassette (`MsxCassette.cs`, `MsxBios.Tape.cs`) | the .cas layout as commonly described (blocks after the 8-byte header mark 1F A6 DE BA CC 13 7D 74; the BLOAD / CLOAD header blocks: ten D0h / D3h / EAh bytes and a 6-character name; a binary file's start, end and run addresses; unverified: no page on it was read for this core); TAPION / TAPIN / TAPOON / TAPOUT / TAPIOF / TAPOOF from the MSX Technical Handbook |
| Disk (`MsxDiskInterface.cs`, `MsxDos.cs`) | MSX2 Technical Handbook chapter 3 (MSX-DOS): the boot process (sector 0 to C000h, the hook at C01Eh), the boot sector's fields, the DPB layout, the media IDs (Table 3.1), FAT12, the directory entry, the FCB layout, the system call list with registers (Table 3.11), 0005h / F37Dh, the TPA top at 0006h; the disk ROM driver entries DSKIO 4010h, DSKCHG 4013h, GETDPB 4016h, CHOICE 4019h, DSKFMT 401Ch and H.PHYD from the MSX disk interface descriptions (registers per the handbooks; unverified in details); the WD2793's commands and status bits from the Western Digital WD279x data sheet; the 7FF8h-7FFFh register layout of the common disk interface (unverified) |
| Achievements | docs.retroachievements.org "Game Identification" ("MSX / MSX2 uses the MD5 checksums of each disk"; whole file); the console id 29 (rcheevos' public console list) |

## Design notes

**Machine.** `Msx` runs in lines of 228 CPU cycles: at each line start the video chip draws the line and its interrupt flags
change; the PSG, the SCC and the FM unit catch up on access and at each line's end. Slots: MSX1 0 = BIOS, 1 = cartridge, 2 = the
disk interface (or the FM unit), 3 = 64 KB RAM; MSX2 0 = BIOS, 1 = cartridge, 3 expanded: 3-0 SUB-ROM, 3-1 disk interface,
3-2 256 KB memory mapper, 3-3 FM unit.

**Built-in firmware.** The BIOS image holds the documented jump table (each entry a `JP` to a small stub whose first byte is the
trap) and the real Z80 interrupt handler at 0038h (it calls H.KEYI and, on the VDP's frame interrupt, H.TIMI, then the key scan
and the timer). Before each CPU step the machine runs the C# routine of a trap address in a firmware ROM the CPU sees. A trap is
skipped while an interrupt will be accepted, so the order of events stays what it is on the hardware. Once the cartridges'
INIT routines have run, a BASIC cartridge runs in the built-in MSX-BASIC; otherwise the tape's first file starts (a BASIC
program as `RUN"CAS:"` would run it, machine code as `BLOAD"CAS:",R` does), or the BIOS shows its own start screen. If a disk
is in, its boot sector runs, or BeamRacer DOS starts the program named in AUTOEXEC.BAT, or the disk's only .COM file, or
AUTOEXEC.BAS runs in the built-in BASIC.

**Built-in MSX-BASIC.** Written from the MSX-BASIC reference manuals' statement and function descriptions, the MSX Technical
Handbook's description of the program text (the token table, the number forms 0Bh-1Fh, the line links), of the variable and
array layouts and of the work area's BASIC pointers (TXTTAB, VARTAB, ARYTAB, STREND, FRETOP, MEMSIZ, STKTOP), and of what a
cartridge's CALL handler is given (PROCNM, HL at the text, CHRGTR and SYNCHR, carry for "not mine"). No BASIC ROM was read or
run to write it. What games showed, and what is assumed:

- String constants and DATA strings are not copied: the variable's descriptor points into the program text, as programs that
  assign many literals with little string space (Renju & Ojama Dogs, Gang Master) need.
- `INTERVAL` is not a token: the tokenizer finds INT and VAL inside it, so it is stored as INT, "ER", VAL; `OUTPUT` is OUT, PUT.
  Seen in Pairs, Rotors and Scope On.
- `@` in PRINT USING is a whole-string field like `&` (Scope On's score line; unverified beyond that game).
- CINT and integer conversion truncate (unverified); each statement's cost in Z80 cycles is an estimate (unverified).
- Cartridge CALL handlers that jump into the original BASIC ROM's interior (Super Billiards jumps to 1C3Ah, which is not a
  documented entry) cannot run: those games need the original ROMs.

**V9938.** Commands run in the CPU's time, one byte or dot per unit, each unit costing the CPU cycles that Grauw's measured
throughput implies for that command (sprites on, off, screen off). LINE, SRCH, PSET and POINT are estimates (unverified). The
picture is 256 wide, or 512 when any line of the frame is in a 512-dot mode (TEXT 2, GRAPHIC 5, GRAPHIC 6); the 256-dot lines
are then doubled, the way the PC Engine core makes mixed-width frames. 192 or 212 lines, 424 with interlace and alternate pages.

**Settled by games** (docs/site/errata.md): the BIOS's VDP routines (WRTVDP, SETRD, SETWRT, RDVRM, WRTVRM, FILVRM, LDIRMV,
LDIRVM, DISSCR, ENASCR) end with interrupts enabled; LDIRVM returns HL = the VRAM address and DE past the source (Moai no
Hibou steps through the pattern table with them), LDIRMV / FILVRM return BC = 0, LDIRVM and LDIRMV leave F = 44h, FILVRM leaves
F = 43h on the MSX2 and F as it was on the MSX1 (black-box runs of the MSX1 BIOS A317E6B4, the MSX2 main ROM with SUB-ROM
CE4C43DD and the Japanese MSX2 with SUB-ROM 72E67D23 agree on the registers except FILVRM's F), SETRD / SETWRT the address port's last byte
in A (values seen by running the original MSX1 BIOS as a black box); the SETxxx screen routines change only R1's mode bits, keeping the display, the
interrupt enable and the sprite bits, the MSX1's INIxxx turn the display on as well, the MSX2's INIxxx and CHGMOD set R1 = 60h |
mode | sprite bits (seen the same way; Jyan Friend turns the VDP interrupt off around SETGRP); INIT is called the way CALSLT calls, so a cartridge whose INIT lies in
page 0 starts there (Sparkie, Crazy Train), with a plain cartridge shown again in page 0. SNSMAT ends with interrupts enabled as well (Exoide-Z disables them, reads the keyboard through SNSMAT and waits for its
interrupt counter); WRTPSG / RDPSG do not get the same treatment, because doing so starts Othello (Japan) but stops Replicart
(Japan). When INIT and H.STKE return, a cartridge with a BASIC program (TEXT) runs it whether or not it also has an INIT (Harryfox
Yki No Maoh's title is a BASIC program behind an INIT); H.STKE is called with its own return stub, so the BIOS can go on after it.

The msx-set re-record that came with FILVRM's MSX1 flags (9 titles, RAM hashes only) changes no game's path: run in lockstep
against the old 44h for 3000 frames, no bus read differs in any of the 9; the first differing write is a saved copy of F, pushed by
the built-in BIOS's interrupt handler (8 titles) or by the game's own PUSH AF (Formation Z), so a stale stack byte enters the
RAM hash.

**Unverified details** (marked in the code): the line interrupt's place in the line and its use of R23; sprites following R23;
GRAPHIC 5's sprite colour split; GRAPHIC 7's fixed sprite colours; the command unit costs of LINE, SRCH, PSET and POINT; the
R14 carry in the character modes; NX = 0 meaning the full width; the WD2793 register layout; the PSG's volume curve.
