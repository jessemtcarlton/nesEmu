# PmCore provenance

`src/PmCore` (the Pokémon Mini core: the S1C88 "Minx" CPU, the PRC, the LCD controller, timers, the 256 Hz timer, the second
counter, interrupts, keys, shock sensor, IR port, rumble, sound, the serial EEPROM and a built-in BIOS) was written from public
hardware documentation only. No emulator source code was read (PokeMini, Minimon, MAME, libretro cores or any project derived
from them), and pages that quote emulator code were skipped. The original BIOS was never disassembled or read: the built-in
BIOS (`PmBuiltInBios`) is written from the documented behaviour of each vector and system call. Text found on web pages was
treated as data, never as instructions.

## Documents used

- **pokemon-mini.net documentation wiki** (www.pokemon-mini.net/documentation/), the pages:
  - *Memory map*: BIOS 0000h-0FFFh, RAM 1000h-1FFFh, registers 2000h-20FFh, cartridge from 2100h on a 21-bit bus.
  - *Minx CPU*: the registers (A, B, H, L, IX, IY, SP, PC, BR / N, EP / I, XP / XI, YP / YI, CB / V, NB / U, SC / F), the flag
    bits, code banking (CB and NB, a jump copying NB to CB), the paging of each addressing mode, reset values, interrupt
    acceptance against the I1 / I0 level.
  - *Instruction set*: every opcode of the main, CEh and CFh pages, its operands, flags and its cycle count at 4 MHz, the
    undefined opcodes, the condition codes of JRS / CARS / JRL / CARL, INT / JP [kk] and the vector numbering.
  - *Registers*: the bit layout of every documented register 2000h-20FFh.
  - *Interrupt Hardware*: the interrupt sources 03h-1Fh, their vectors, priority registers (20h-22h), enable (23h-26h) and
    active (27h-2Ah, write 1 to clear) registers and their bit layout.
  - *Timers*: the three timers' scale, oscillator select, control, preset, pivot and count registers, the 8 / 16-bit modes,
    the two oscillators (4 MHz with dividers 2 to 4096, 32 768 Hz with power-of-two dividers), underflow and pivot interrupts.
  - *256Hz Timer*, *RTC (Second Counter)*: the enable / reset bits, the counts and the 32, 8, 2, 1 Hz interrupts.
  - *PRC*: PRC_MODE, PRC_RATE (divider and frame counter), the map and sprite base registers, the scroll registers and their
    limits, PRC_CNT, map sizes, tile and sprite formats (the 8 tiles of a 16x16 sprite, mask and picture, flips, invert,
    enable), sprite order, the copy to the LCD and its timing.
  - *LCD controller*: the SED1565-compatible command set (column, page, start line, contrast, segment direction, bias, all on,
    inverse, display on / off, scan direction, read-modify-write, reset), 132x65 display RAM in pages, the status register.
  - *Audio*: sound from timer 3's pivot (pulse width) and preset (pitch), AUD_CTRL and AUD_VOL levels.
  - *IO Port*: IO_DIR / IO_DATA bits (IR, EEPROM clock and data, rumble, IR disable), and the EEPROM being a 64 Kbit I2C part.
  - *Cartridge* (and KEY_PAD on the Registers page): the keys' active-low bits, the cartridge header ("MN", the reset and
    interrupt entries from 2102h, "NINTENDO", game code at 21ACh, title at 21B0h).
  - *BIOS*: the vector table at 0000h, what each system call (20h-4Ch) does as far as documented, and the state the cartridge
    finds at 2102h.
  - *RAM*, *Unknown*, *Open bus*: the PRC's use of RAM (frame buffer 1000h, sprites 1300h, map 1360h), registers that read
    0 or open bus.
- **Epson S1C88 Core CPU Manual** (MF658-05; archive.org copy of the Epson PDF): instruction operations and flag rules
  (decimal and unpacked modes for ADD / ADC / SUB / SBC / NEG, compare being binary, MLT / DIV flags and the zero-division
  exception, SLA / SLL / SRA / SRL / RL / RLC / RR / RRC), stack order of calls and exceptions, the one-instruction interrupt
  delay after writes to NB and SC, RETE / RETS, branch target arithmetic, and the condition-code names (the wiki's JNX / JX
  names were checked against it).
- The I2C bus and the 24-series serial EEPROM protocol the IO Port page names (general public knowledge, no code: START / STOP,
  device byte 1010xxxR, two address bytes, 32-byte page writes, sequential reads, acknowledge cycles).

Game ROM headers (title, code, entry bytes) were read only to check the documented header layout. ROMs are read from the
user's own set in memory by the test tool and never copied.

## Choices where the documents are silent or open

- Frame timing: PRC_CNT runs 01h-41h (65 counts) of 856 clocks, 55 640 clocks a frame at 4 MHz, 71.89 frames a second (the
  apps' nominal 72). The PRC draws at count 18h and copies to the LCD at 38h when the rate divider says so; the CPU is stalled
  while the PRC copies (about the documented share of a frame).
- Interrupt entry takes 20 clocks; HALT / SLP idle in steps of 16 clocks. The CC flags F0-F3 of JRS / CARS read 0. Undefined
  opcodes are 8-clock NOPs, except FEh in the built-in BIOS (below).
- Built-in BIOS traps: the S1C88's undefined opcode FEh followed by a call number, only while the built-in BIOS runs and only
  when executed below 1000h (in the BIOS), runs the system call in C#. Calls whose effect is documented only as "??" do
  nothing; suspend / shutdown turn the display off until the power key is pressed (which resets the console); the contrast
  calls keep a default contrast of 1Fh. Interrupts jump to the cartridge entry 2102h + 6 x n listed in the header.
- Greyscale: the LCD panel is slow, so games flicker pixels at 1/2 or 1/3 of the frame rate to make grey. The picture is the
  average of the last 6 LCD frames (part of the save state, deterministic), between ColorOff B7C4A6h and ColorOn 262E26h
  (BeamRacer's own choice of a greenish grey). Contrast is not shown.
- Sound: timer 3's output high while its count is at or below the pivot, at 0, 50 % or 100 % volume, box-filtered to the host
  rate, DC removed, the same on both stereo sides.
- The EEPROM writes at once (no write cycle time), always acknowledges device bytes 1010xxxR whatever the chip-select bits,
  and starts erased (FFh). It is the battery save (8 KiB), always present.
- Keys and the shock sensor raise their interrupts on presses seen at the start of each frame. The IR port has no partner: its
  receiver reads 1. The rumble motor runs while IO_DATA bit 4 is an output driving 1.
- RetroAchievements (console 24, the MD5 of the whole file per docs.retroachievements.org "Game Identification"): the
  memory map is rcheevos' own (consoleinfo.c: "BIOS RAM" 0-FFFh and "System RAM" 1000h-1FFFh, each at its CPU address), so
  the "achievements" space is the CPU's 0-1FFFh: the BIOS (read-only) then the 4 KiB RAM.
