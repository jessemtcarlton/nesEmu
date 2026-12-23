# Commodore VIC-20 and Commodore 64: sources

The Commodore core (`src/CommodoreCore`) is written from public documentation only. No emulator's source code was read (VICE,
Frodo, Hoxs64, CCS64, MAME, Denise, micro64 or any other), and no Commodore ROM was disassembled or read: the user's original
KERNAL, BASIC, character and drive ROMs are run as black boxes when the user selects them. BeamRacer's own firmware is an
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
| Formats (`CbmFormats.cs`, `C64Cartridge.cs`, `CbmContent.cs`) | .prg / .p00 (load address + data; PC64's 26-byte header); .t64 (the T64 format description: header, directory entries); .tap (the C64-TAPE-RAW description: v0 / v1 pulses in 8-cycle units, zero = pause); the KERNAL tape encoding (short / medium / long pulses, byte marker, bits, parity, the two copies of header and data blocks) from codebase64's tape format articles; .crt (the CRT format description: header, CHIP packets, the hardware type list) and each cartridge type's banking from the same list's descriptions; VIC-20 cartridges by load address (the No-Intro set's naming: ".a0" = A000h etc.) |  Raw .bin dumps (`C64Cartridge.RawImage`): 8 KB or 16 KB at 8000h load as they are; a two-byte $8000 load address in front (a PRG-style header, seen in dumps of seven cartridges in the No-Intro set) is skipped when CBM80 follows it; a 4 KB image with CBM80 is shown twice in the 8 KB window at 8000h (unverified: the reasoning is that a 4 KB chip on an 8 KB ROML board with A12 unconnected appears at both halves; no published document was checked for it). Other sizes are refused with a message: their banking is not in the bytes. |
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

## Known limitations

- Built-in BASIC: no REL files; floating point is .NET double rounded to
  the 5-byte format on store, so the last digit of some results differs from the original ROM's.
- Built-in KERNAL: the serial bus routines (TALK / LISTEN / ACPTR / CIOUT) talk to the virtual drive directly, not over the
  wires; programs that bit-bang the bus themselves need the original KERNAL and the true drive.
- Keyboard ghosting (three keys making a fourth) is not modelled.
- VIC-20: the 6560's interlace bit, the VIC's open bus at 9100h-910Fh, and light-pen timing beyond the latch are not modelled;
  RAM expansions are chosen automatically by the content (override in the menu).
- C64: sprite crunching and the grey dots of later VIC-IIs; SID filter non-linearities (see COMMODORE-SID.md); the virtual drive
  serves G64 / NIB read-only and copy-protected disks need the true drive.
