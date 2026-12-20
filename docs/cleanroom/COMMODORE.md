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
| SID 6581 / 8580 (`Sid.cs`) | COMMODORE-SID.md: the 6581 data sheet, the Programmer's Reference Guide, the Yannes interview, codebase64 and C64-wiki articles, published filter measurements |
