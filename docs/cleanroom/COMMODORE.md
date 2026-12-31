# Commodore VIC-20 and Commodore 64: sources

The Commodore core (`src/CommodoreCore`) is written from public documentation only. No emulator's source code was read (VICE,
Frodo, Hoxs64, CCS64, MAME, Denise, micro64 or any other), and no Commodore ROM was disassembled, and no ROM code or data is copied into BeamRacer: the user's original
KERNAL, BASIC, character and drive ROMs are run as black boxes when the user selects them. Where a test compares a built-in
routine with an original one, the CPU reads the original's bytes from the running machine into RAM for the comparison only
(`NesTest cbmtest --roms`); the bytes are never written into code, data files or docs, and the comparison's results are recorded. BeamRacer's own firmware is an
independent implementation of the documented KERNAL entry points, BASIC V2's documented language and token table and the
documented memory map, with a character set drawn for BeamRacer.

Per-part source lists: `COMMODORE-*.md` in this folder.

| Part | Sources |
|---|---|
| CPU | Mos6502Core (docs/cleanroom/MOS6502.md); the 6510's I/O port from the MOS 6510 data sheet and the Commodore 64 Programmer's Reference Guide (memory map, ch. 5) |
| VIA 6522 (`Via6522.cs`) | MOS 6522 VIA data sheet (registers, timer 1 / 2 modes and timing diagrams, shift register modes, PCR / ACR / IFR / IER) |
| CIA 6526 (`Cia6526.cs`) | MOS 6526 CIA data sheet (timers, control registers, time of day with alarm and latch, serial port, ICR); the Commodore 64 Programmer's Reference Guide appendix on the 6526 |
| VIC 6560 / 6561 (`Vic6560*.cs`) | MOS 6560 / 6561 data sheet, VIC-20 Programmer's Reference Guide, "Mapping the VIC", COMPUTE! articles and chip notes: see COMMODORE-VIC.md |
| SID 6581 / 8580 (`Sid.cs`) | COMMODORE-SID.md: the 6581 data sheet, the Programmer's Reference Guide, the Yannes interview, codebase64 and C64-wiki articles, published filter measurements |
| VIC-II (`VicII*.cs`) | Christian Bauer's VIC-II article, Pepto's colour measurements, the Programmer's Reference Guide (COMMODORE-VICII.md) |
| Keyboard matrix (`CbmKeyboard.cs`) | Commodore 64 Programmer's Reference Guide (keyboard matrix table, CIA 1 ports); VIC-20 Programmer's Reference Guide (VIA 2 keyboard wiring); C64-wiki "Keyboard" (key positions, legends). The layout drawing and positional PC mapping are BeamRacer's |
| Firmware: KERNAL (`CbmFirmware.cs`, `CbmFirmware.Editor.cs`) | Programmer's Reference Guides (KERNAL jump table FF81h-FFF3h with each routine's documented inputs, outputs and errors; the RAM vectors 0314h-0333h; the zero-page and page-2 locations and their meanings; the screen editor's control codes; the PETSCII tables; cartridge autostart: "CBM80" at 8004h on the C64, "A0CBM" at A004h on the VIC-20); C64-wiki "Memory Map", "KERNAL", "Zeropage" (the documented handler addresses: reset FCE2h, IRQ FF48h / EA31h / EA81h, NMI FE43h / FE47h / FEBCh, BRK FE66h) and the VIC-20 Programmer's Reference Guide's memory map for the VIC-20's. The routines are C# reached through small stubs at the documented addresses; no ROM code was read |
| Firmware: BASIC (`CbmFirmware.Basic.cs`) | Programmer's Reference Guides: BASIC V2's statements, functions, operators and precedence, error messages, the token table (80h-CBh, FFh), the program line format (link, line number, tokens, 0), the variable formats (two-letter names with type bits, 5-byte floating point, integers, string descriptors, arrays with their dimensions) and the pointers TXTTAB 2Bh, VARTAB 2Dh, ARYTAB 2Fh, STREND 31h, FRETOP 33h, MEMSIZ 37h, CURLIN 39h, DATPTR 41h, TXTPTR 7Ah; the 5-byte float layout from C64-wiki "Floating point arithmetic". Number printing follows the guides' description (9 digits, scientific outside 0.01 .. 999999999). The banner wording is BeamRacer's |
| Character set (`CbmFont.cs`) | BeamRacer's own 5x7 font (NesCore.Scripting.Font5x7) drawn bold in 8x8 cells, and graphics characters drawn procedurally at the screen codes the guides' screen-code table gives them |
| Formats (`CbmFormats.cs`, `C64Cartridge.cs`, `CbmContent.cs`) | .prg / .p00 (load address + data; PC64's 26-byte header); .t64 (the T64 format description: header, directory entries); .tap (the C64-TAPE-RAW description: v0 / v1 pulses in 8-cycle units, zero = pause); the KERNAL tape encoding (short / medium / long pulses, byte marker, bits, parity, the two copies of header and data blocks) from codebase64's tape format articles; .crt (the CRT format description: header, CHIP packets, the hardware type list) and each cartridge type's banking from the same list's descriptions; for the utility boards two details were added from the user's own cartridges run black-box with the original ROMs: the Action Replay writes 23h (Ultimax) to DE00h first and runs from its reset vector at FFFCh, so its one 8 KB ROM window also answers at E000h (and at A000h in 16K mode), and the Nordic Power writes 22h, which only reaches its menu with the bank at 8000h and RAM at A000h in 16K mode (the board's mode as described for the Atomic Power, unverified beyond that menu); VIC-20 cartridges by load address (the No-Intro set's naming: ".a0" = A000h etc.). Raw .bin dumps (`C64Cartridge.RawImage`): 8 KB or 16 KB at 8000h load as they are; a two-byte $8000 load address in front (a PRG-style header, seen in dumps of seven cartridges in the No-Intro set) is skipped when CBM80 follows it; a 4 KB image with CBM80 is shown twice in the 8 KB window at 8000h (unverified: the reasoning is that a 4 KB chip on an 8 KB ROML board with A12 unconnected appears at both halves; no published document was checked for it). Other sizes are refused with a message: their banking is not in the bytes. |
| Machines (`C64.cs`, `Vic20.cs`, `CbmMachine.cs`) | C64: Programmer's Reference Guide memory map and the PLA's LORAM / HIRAM / CHAREN / EXROM / GAME table (C64-wiki "Bank Switching"), CIA 2's VIC bank bits and serial lines, colour RAM; VIC-20: Programmer's Reference Guide memory map (RAM, expansion blocks, I/O at 9000h-9FFFh, colour RAM at 9400h), the two VIAs' port wiring (keyboard, joystick, cassette, serial bus, RESTORE on VIA 1 CA1) |
| Achievements | rcheevos' console ids (RC_CONSOLE_COMMODORE_64 = 30, RC_CONSOLE_VIC20 = 34) and its whole-file hash for C64 images, from its public header and test files |

The user's ROM sets are recognized by size and by where their last six bytes (the hardware vectors) point; nothing else in them is read.

## Design notes

**Machines.** `CbmMachine` holds what the two share: RAM, the 6502-family CPU (`Mos6502Core`), joysticks, the keyboard matrix
(`CbmKeyboard`: frame bytes 12-19 = the 64 matrix positions, plus RESTORE and SHIFT LOCK), the datasette, the media bay (slot 0
= drive 8, slot 1 = the tape), the firmware choice, save states (`StateSnapshot` + the bay's state; header "CMBM"), the
autostart and the power-on snapshot (a power cycle goes back to the state the content powered on with, so movies from power
on replay anywhere). `Vic20` and `C64` wire their chips cycle by cycle: every CPU bus access is one Φ2 cycle in which the
video chip, the VIAs / CIAs, the cartridge and the tape tick; the SID and the drives catch up lazily when touched.

**Built-in firmware.** `CbmFirmware` builds an 8 KB KERNAL image and an 8 KB BASIC image that hold only small stubs at the
documented addresses (`NOP` = the trap, `JMP` back to itself = wait, `RTS` = done); the machine runs the C# routine for a trap
before each CPU step while the KERNAL is visible. Programs therefore see the documented jump table, RAM vectors (0314h-0333h
can be hooked), zero-page and page-2 variables, the IRQ / NMI entry and exit code at the documented addresses, and the
keyboard buffer. BASIC runs as a statement interpreter between CPU steps (about 400 cycles a statement, so the interrupt and
the screen keep their pace) with the program, variables, arrays and strings stored in RAM in the documented V2 formats, so
programs that PEEK / POKE their own variables or LIST themselves work. LOAD from tape decodes the KERNAL's tape format from the
.tap pulses (or reads a .t64); LOAD / SAVE / OPEN on device 8 use the virtual drive's direct entries. Turbo loaders and fast
loaders need the original ROMs: with them the CPU runs the real KERNAL, the datasette delivers the accurate pulse train to the
CIA / VIA FLAG input, and the true 1541 runs its own DOS ROM over the IEC bus.

**Firmware choice** (Emulation > Commodore > Firmware; Android: Commodore rows): Auto = the user's original ROMs when set, else
built-in; Built-in; Original. The originals are recognized by size and hardware vectors only and run as black boxes; their CRC
is the `IBiosCore` identity in states and netplay (built-in = 0).

**Entries behind the jump table.** Cartridges call routines inside the KERNAL that the guides do not list, and expect the
original's side effects. Each was found from a cartridge's own code (its JSR / JMP targets and the vectors it stores, seen with
`NesTest cbmprobe --trace`) and its effect taken from the original KERNAL run as a black box on a small test cartridge: the
registers and RAM after the call (`cbmprobe --original <dir> --at <pc>` dumps 0000h-03FFh when the program gets back; with the original ROMs the RAM dump is not printed at all (its rows would be the ROM's own data), and the bytes and A, X and Y are blank for an instruction inside a firmware ROM, since they are the ROM's own data).
Nothing of the ROM was copied: the stubs are written from the calls and the effects seen as black boxes. The built-in KERNAL has a stub at each:

| Address | Called by | Effect observed with the original |
|---|---|---|
| C64 FCEFh | Miner 2049er, Lunar Leeper, Sammy Lightfoot (their start vector at 8000h) | the reset after the cartridge check: I/O, RAM, vectors, screen, then BASIC's cold start through A000h (the cartridge's ROMH) |
| C64 E518h | Kindercomp | the screen editor's start-up with the VIC-II set up; CIA 1's timer left alone (DC0E unchanged) |
| C64 FF81h / FF5Bh (CINT) | Galaxian and most cartridges | as E518h, then CIA 1's timer A started with its interrupt enabled; with HIBASE 0 (power-on RAM, no RAMTAS yet) the screen is cleared bottom row first, each row at HIBASE as it is then: 0280h-03E7h is cleared, HIBASE becomes 20h on the way and the rows above land at 2000h, so zero page and the stack survive |
| C64 EA31h / EA34h | Kindercomp (0314h = EA34h) | the IRQ routine is JSR UDTIM first; EA34h is the rest (the clock does not advance) |
| C64 EA87h, F6BCh | 64 Doctor | the keyboard scan (C5h / CBh, the buffer) and the STOP key update (91h) |
| C64 EB81h, EBC2h, EC03h, EC78h | 64 Doctor (EB81h) | the keyboard decode tables: PETSCII by key number (C64-wiki memory map for the places; the bytes are BeamRacer's own decoding, the codes the keyboard gives, below). Compared with the originals' bytes: EB81h, EBC2h and EC03h equal; EC78h differs at its four modifier entries (see the paragraph after the key codes) |
| C64 E5A0h | Fun Play / Power Play menus | the VIC-II registers alone (D011 1Bh, D016 C8h, D018 15h, D020 / D021 light blue / blue); HIBASE, CIAs and screen untouched |
| C64 FD30h | Action Replay cartridges (copy it to 0314h) | RESTOR's table of the RAM vectors 0314h-0333h (C64-wiki memory map for the place) |
| C64 EA24h, VIC-20 EAB2h | Menagerie (VIC-20) | F3h / F4h = D800h / 9400h + (D1h / D2h AND 3FFh) |
| VIC-20 E5C3h | Tomarc the Barbarian | the VIC registers to fixed defaults (9002h 16h, 9005h C0h, whatever HIBASE holds); CINT moves the screen to HIBASE afterwards |
| VIC-20 E518h (CINT) | most cartridges | the VIC and the editor; VIA 2's interrupts left off |
| C64 EA7Eh | BadLands, Cyberball (their IRQ handlers end JMP EA7Eh) | reads DC0Dh (acknowledging CIA 1), then the registers back and RTI; the handler is not entered again before the next timer underflow |
| C64 FE2Dh | Ninja Remix | MEMTOP's setting half: X / Y into 0283h / 0284h whatever the carry, X and Y kept |
| FFD2h (CHROUT), both machines | Trashman (VIC-20) | output to the screen returns with I clear (P 30h after SEI for printable and control characters alike); GETIN leaves I alone (36h) |
| FFCFh (CHRIN), both machines | VICMon (VIC-20, called from its BRK entry) | the line starts where the cursor was when the input began (C9h / CAh, LXSP, as the guides' memory maps name them: "A" printed, then "B" typed, gives "B" and RETURN); the call that takes a line from the keyboard returns with I clear even when called with I set (P 30h); the RETURN that ends it comes back with V set and I as the caller left it (74h after CLV, SEI) |
| C64 E453h, E3BFh, E422h, E39Dh; VIC-20 E45Bh, E3A4h, E404h, C474h | States and Capitals Tutorial (C64), Kindercomp (VIC-20): cartridges holding a BASIC program | BASIC's cold start in parts (C64-wiki memory map: initialize the BASIC vectors, initialize BASIC's RAM, print the start-up message) and the main loop the cold start ends in, which runs what the cartridge put in the keyboard buffer (RUN) on the program it pointed TXTTAB at |

The keyboard's codes with C= and CTRL come from the originals run as black boxes (`NesTest cbmtest --roms <dir>`: each key held
with the modifier while a BASIC loop runs, the code read from the keyboard buffer at 0277h, compared with the built-in's): C=
gives the graphics on the letter keys' fronts (A B0h, S AEh, ...), the C64's second eight colours on 1-8 (the VIC-20's shifted
characters there: it has eight colours), the shifted code on RETURN, INST/DEL, CLR/HOME, the cursor and function keys, 9 and the
punctuation, and a graphic on + - @ £ *; CTRL gives the colours and RVS on the digits, on the C64 the control codes on the
letters and on : @ £ ; = up-arrow (1Bh 00h 1Ch 1Dh 1Fh 1Eh), left-arrow 06h on both, and nothing on the other keys (on the
VIC-20 the letters too, but R, 12h). Two modifiers together: CTRL wins over SHIFT and C=; SHIFT and C= together give the
plain codes.

**Recorded comparison of the keyboard tables** (`NesTest cbmtest --roms <dir>`, run on the original ROM set). The codes that
cbmtest holds as constants (KeyCodesOriginal: one code per key bit, for each modifier, on both machines) are the originals' black-box
codes; with the originals run, the built-in gives the same code for every key that makes one, with each modifier and the
combinations. The four tables were compared byte for byte as well: a test cartridge's copy, run on the CPU of each firmware, reads
EB81h, EBC2h, EC03h and EC78h (65 bytes each, the modifier entries and the FFh fill included) into RAM at C000h. EB81h, EBC2h and
EC03h are equal to the original's in all 65 entries. EC78h (the CTRL table) is equal in 61 of 65: the four that differ are the
modifier keys, where the original has FFh (no code) and the built-in has its SHFLAG bit (LeftShift and RightShift 01h, CTRL 04h,
Commodore 02h). cbmtest names them (KnownTableDiffs), and fails on any other difference or when one of them agrees.
Why the tables are as they are: each key's code is the originals' black-box code (above, and the keyboard charts for the unshifted
and shifted codes), placed at the documented table addresses (C64-wiki memory map); the modifier entries are the SHFLAG bits the
documentation gives (01h SHIFT, 02h C=, 04h CTRL). That the original's CTRL table holds FFh for those keys is an observed difference;
what the original's 64 Doctor does with the modifier entries of that table is unverified. The original's bytes were read through the CPU
for the comparison only (black box); the tables were not made from them.

**SAVE stub (E008h).** The built-in KERNAL's SAVE entry (FFD8h) jumps to E008h, which holds STX AEh / STY AFh / TAX / LDA 00,X /
STA C1h / LDA 01,X / STA C2h / JMP (0332h). It was written from the documented SAVE contract (the C64 Programmer's Reference Guide
and memory map): A is the zero-page address of the start-address pointer, X and Y the end address (+1), the start and end kept at
C1h-C2h and AEh-AFh, and the SAVE vector at 0332h. The stub stores the end address, reads the start pointer through zero page at A,
and jumps to the vector. The equality with the originals was found afterwards, by comparison, and was not used to write the stub:
the 16 bytes at E008h are compared with the original KERNAL's SAVE stub at F5DDh (C64, R1-R3) and F675h (VIC-20, 901486-06/-07) by
`NesTest cbmtest --roms` (FirmwareOnOriginals). The built-in stub is also tested on its own: a cartridge hooks 0332h to RAM, calls FFD8h, and the hook is reached with C1h/C2h at the start address and AEh/AFh at the end address (SaveStubHook). The IRQ entry (C64 FF48h, VIC-20 FF72h, 19 bytes) is compared the same way: equal to the originals' on both. It was written from the
interrupt description in the Programmer's Reference Guides listed under Firmware: KERNAL in the table above (the IRQ vector at 0314h and
the registers it saves); the exact passage is not cited here (unverified). The jump table FFC0h-FFD5h (22 bytes) covers seven JMP (vector)
entries through 031Ah-0327h (FFC0h-FFD2h) and the opcode of LOAD's JMP at FFD5h, whose address bytes are not in the range; the 22 bytes are
equal to the originals' on both machines. The entries jump through the RAM vectors, so the targets are the vectors the firmware sets, not
ROM addresses.

Checkers (C64) is not started by the built-in firmware: after calling E453h and E3BFh it puts SYS32962 in the keyboard buffer
and returns with RTS from the code the reset jumped to, onto whatever the power-on stack holds; the original reaches BASIC's
main loop from there.

Other behaviour taken from the originals as black boxes: the reset enters a "CBM80" / "A0CBM" cartridge with the chips as
the reset line left them (processor port DDR 0, CIA 1's timers stopped and masked); the C64's keyboard scan keeps the highest
key number when several keys are down (`cbmtest --roms`: 23 key combinations give the same code on both, the eight row-0 keys
together "1", key 56). Joystick 1 on CIA 1's port B types as those keys would: down the left arrow, left CTRL + ";" (1Dh),
right "2", fire a shifted space, on both firmwares; but joystick 1 up types nothing on the original, while the built-in scan
gives "1" (which Congo Bongo's "1 for one player" prompt takes): an open difference, not yet explained by a black-box run
(the joystick holds the line low whatever column is driven, the keys only when theirs is); the key number in CBh is drive line * 8 + sense line on the VIC-20 as on the C64 (A = 11h); the
power-on colours (C64: border D020h = 0Eh light blue, background D021h = 06h blue, text colour 0286h = 0Eh; VIC-20: 900Fh =
1Bh, a white screen with a cyan border, text colour 0286h = 06h blue), read from the originals' registers and RAM after their
power on. The guides describe the registers themselves: the C64 Programmer's Reference Guide's memory map gives 53280 (D020h)
as the border colour and 53281 (D021h) as background colour 0, and the VIC-20 Programmer's Reference Guide gives 36879 (900Fh)
as the screen and border colour register, with 27 (1Bh) as the normal white screen and cyan border (the chapter and page of
each passage not checked against a copy here: unverified). The C64's processor port latch at reset: the reset clears the
direction register 00h; the output latch 01h holds 1s in LORAM and HIRAM (Pitfall II, which sets the direction to 2Fh before it
writes 01h and keeps running from its ROM, needs only those two); BeamRacer sets the whole latch to 37h, the value IOINIT
writes (unverified beyond LORAM / HIRAM).

## Known limitations

- Cartridges that run their own BASIC program through the original BASIC ROM's internals (C64 Tenpins: E453h, E3BFh, then the
  interpreter at A7AEh) and programs that checksum the ROMs (VIC-20 Predator sums A000h-C0FEh, the first page of BASIC included)
  need the original ROMs. Seen the same way on the VIC-20: VIC Graph, Titan and Space Snake call BASIC's set-up at E45Bh / E3A4h /
  E404h and then run code inside the BASIC ROM (C434h, C644h, CB47h ...); Space Ric-O-Shay builds a jump address from KERNAL ROM
  bytes (FF87h, FF55h, FD11h, FFAFh); Trashman, once past its title, copies KERNAL ROM bytes into 0000h-0007h (unverified that
  this is what still stops it).
- VIC-20 I/O decoding at 9200h-93FFh (open): the core selects VIA 1 / VIA 2 by A4 / A5 anywhere in 9100h-93FFh. Defender's
  starfield plots random stars through ($80),Y and some land at 92xxh / 93xxh; with the timing of the built-in KERNAL one of
  them writes VIA 1's ACR (93BBh = 53h, latching port A) and DDRA, and the game then reads its joystick as all pressed and
  stays on the title. With the original KERNAL the same code writes 13 such addresses but misses those registers. Whether the
  VIAs answer above 91FFh on the real machine is not settled by the sources used here (the schematic's decoding is to be
  checked); the core is unchanged until it is.
- Built-in BASIC: no REL files; floating point is .NET double rounded to
  the 5-byte format on store, so the last digit of some results differs from the original ROM's.
- Built-in KERNAL: the serial bus routines (TALK / LISTEN / ACPTR / CIOUT) talk to the virtual drive directly, not over the
  wires; programs that bit-bang the bus themselves need the original KERNAL and the true drive.
- Keyboard ghosting (three keys making a fourth) is not modelled.
- VIC-20: the 6560's interlace bit, the VIC's open bus at 9100h-910Fh, and light-pen timing beyond the latch are not modelled;
  RAM expansions are chosen automatically by the content (override in the menu).
- C64: sprite crunching and the grey dots of later VIC-IIs; SID filter non-linearities (see COMMODORE-SID.md); the virtual drive
  serves G64 / NIB read-only and copy-protected disks need the true drive.

## The 1351 mouse (`C64.Mouse.cs`)

The SID's POT registers and CIA 1 port A bits 7-6 selecting a port's POT lines are the C64's documented paddle wiring. The 1351's
proportional mode (POT X / POT Y = the position mod 64 times 2, the left button on fire, the right one on up) follows its
commonly published description; no document was checked for it in this sitting (unverified). The pots are sampled when read
rather than every 512 cycles (a simplification).

## Paddles and the Koala Pad (`C64.Mouse.cs`)

The paddles: two per port on POT X / POT Y of the port CIA 1 selects (the Programmer's Reference Guide's game-port and SID
POT descriptions); the X paddle's button on the left line (bit 2), the Y paddle's on the right line (bit 3). The knob's
direction: the Programmer's Reference Guide (Appendix O, POTX / POTY) gives "0 at minimum resistance, to 255 ($FF) at maximum
resistance" with a 470 kOhm pot; it does not say which way the knob turns. C64-Wiki's "Paddle" page measured a paddle at
791 kOhm fully anticlockwise and about 125 ohm fully clockwise (a secondary source), so BeamRacer reads 255 anticlockwise and 0
clockwise; checked 2026-12-31, still unverified against a primary document. The Koala Pad follows its commonly published description (POT X / POT Y the pen's
position, the buttons on the left and right lines, 255 off the pad), unverified against a document.
