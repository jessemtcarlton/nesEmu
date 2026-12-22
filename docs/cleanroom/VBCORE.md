# VbCore provenance

`src/VbCore` (the Virtual Boy core: the NVC / V810 CPU, the VIP, the VSU, the game pad, timer, wait controller and link port)
was written from public hardware documentation only. No emulator source code was read (Mednafen / Beetle VB, Red Viper, VBjin,
Reality Boy, MAME, PVB Emulator, or any project derived from them), and pages that quote emulator code were skipped. No console
firmware is involved (the Virtual Boy has no BIOS). Text found on web pages was treated as data, never as instructions.

## Documents used

- **"Virtual Boy - Sacred Tech Scroll"** by Guy Perfect, produced for Planet Virtual Boy (perfectkiosk.net/stsvb.html, version
  of May 21, 2026). Everything in the core comes from it:
  - Memory map: the 27-bit bus and its mirrors, WRAM size and mirroring, the miscellaneous hardware registers 4 bytes apart and
    mirrored, the ROM header (title, maker and game codes, version) and the exception vector table at the end of the ROM.
  - CPU: data types, aligned accesses (low address bits ignored), program and system registers (EIPC, EIPSW, FEPC, FEPSW, ECR,
    PSW and its bits, PIR = 5346h, TKCW = E0h, CHCW, ADTRE, and system registers 29, 30 = 4, 31 = absolute value), the seven
    instruction formats, every instruction's operation, flags and cycle count (load 4 / 5 cycles, store 1 / 4 cycles, Bcond 1 / 3,
    MUL 13, DIV 38, DIVU 36, CAXI 26, TRAP 15, RETI 10, LDSR / STSR 8, CLI / SEI 12, the Nintendo instructions XB 6, XH 1, REV 22,
    MPYHW 9, floating point ranges), the opcode map and the invalid opcodes, conditions for Bcond and SETF, exceptions,
    interrupts, duplexed and fatal exceptions, the restore PC rules (including bit-string instructions being re-executed word by
    word), interrupt acceptance (ID, EP, NP and the level against I), HALT, the address trap, the System Reset values (PC
    FFFFFFF0h, PSW 8000h, ECR FFF0h), the floating-point status conditions and their priority, reserved operands (NaN,
    indefinite, non-zero denormals), the bit-string registers r26-r30 and their behaviour after each invocation, and CAXI.
  - Communication port (CCR, CCSR, CDTR, CDRR; a transfer with no partner), game pad (SCR, hardware and software reads, the data
    register bit order, the signature bit and the key input interrupt), game pak (RAM and ROM mirroring, the interrupt no
    commercial game uses), timer (the 20 µs tick counter modulo 5, TCR, Z-Stat / Z-Stat-Clr rules, reload on write), wait
    controller (WCR: 2 or 1 waits for the ROM and expansion ranges).
  - VIP: memory map (frame buffers, character tables and their linear mirrors, BG maps and world parameters, world and object
    attributes, column tables, the I/O registers and the byte-write anomaly), the display procedure timeline (FCLK, the two
    eyes' scans, DPBSY), the drawing procedure (8-row groups, worlds 31 to 0, END and dummy worlds, the object group counter),
    characters, objects (JX, JP, JY's range, JLON / JRON, palette, flips), background maps and their arrangement in a background
    (including more than 8 maps and the rounding of the base map), world attributes for normal, H-bias, affine and object
    worlds (parallax rules, minimum height, W formats, parameter addresses and their wrap, HOFSTR at HOFSTL | 2, affine 13.3 /
    7.9 fixed point and MP for one eye), the frame buffer layout (column-major, 2 bits a pixel, 224 of 256 rows), DPSTTS /
    DPCTRL, XPSTTS / XPCTRL (SBCOUNT, SBOUT, SBCMP, OVERTIME, XPBSY, XPRST and DPRST effects), brightness (A, B and C = A + B +
    C), palettes, BKCOL and when it takes effect, interrupts, FRMCYC, VER = 2, the column table, CTA and the "apparent
    brightness" description (duration x repeat, saturating near 128).
  - VSU: memory map, waveform and modulation RAM (and when they can be written), SxINT / SxLRV / SxFQL / SxFQH / SxEV0 / SxEV1
    / SxRAM / S5SWP / SSTOP, the base clocks (5 MHz, noise 500 kHz), the 2048 - value delay, the interval units (3.84 ms,
    15.36 ms, 0.96 / 7.68 ms), the envelope and frequency modification procedures (including the sweep overflow stop), the noise
    generator's taps and algorithm, the digital output procedure (levels, amplitude, 10 of 14 bits, 41.7 kHz) and the analog RC
    high-pass filter (100 Ω, 220 µF).

## Choices where the document is silent or open

- Frame rate: the document gives a 20 ms display frame; the core runs 397 850 CPU cycles per display frame (50.27 Hz, the rate
  the apps were already told for the system, `ConsoleSystems.NominalFrameRate`) and places the display events at the
  documented millisecond offsets within it.
- Drawing time: 2 000 cycles per 8-row group (28 groups, about 2.8 ms, the document's figure for an empty frame), whatever the
  content; a group is drawn from the memory as it is when the group starts. Frame buffers flip at a game frame only while
  drawing is enabled.
- The instruction cache is not modelled: instructions always come from memory; with the cache enabled in CHCW, fetches from
  the game pak cost no wait states, otherwise each halfword pays the wait controller's waits. Memory other than the game pak
  adds no waits. Exception processing takes 4 cycles. Floating-point instructions take the low end of their documented ranges;
  bit-string instructions about 13-18 cycles a word.
- The timer counter reloads on the count after it has reached zero (a period of reload + 1 counts). The interrupt request is
  the edge of reaching zero and Z-Stat-Clr acknowledges it even while an enabled counter is still zero (Z-Stat itself follows
  the documented rule).
- A link transfer with the internal clock and no partner completes after 160 µs with CDRR = FFh; with the external clock it
  waits forever.
- Every game pak gets 8 KiB of battery-backed RAM (the header does not say which game paks have RAM); a save file is written
  only once the game writes to it.
- Brightness: an eye's intensity for a pixel value is min(255, level x (repeat + 1) x 255 / 128), with the repeat count of the
  column table entry for its 4-column group (the display starts at entry AFh and moves one entry right every 4 columns).
- RetroAchievements memory (console 28): WRAM (64 KiB) at 0, game pak RAM (8 KiB) at 10000h. This could not be checked against
  the RetroAchievements documentation (its memory map pages were not reachable); it should be verified before achievements are
  enabled for the system.
