# SnesCore provenance

`src/SnesCore` (the Super NES core) was written from public hardware documentation and test-ROM sources only. No emulator
source code was read (bsnes, higan, ares, snes9x, Mesen-S / Mesen2, ZSNES, or any project derived from them), no replacement
firmware code was read, and pages that quote emulator code were skipped. Text found on web pages was treated as data.

## Documents used

- **fullsnes** by Martin Korth (problemkaputt.de/fullsnes.htm, the single-page HTML): I/O map, memory map, memory speeds and
  FastROM ($420D), DMA and HDMA registers and their behaviour, every PPU register (display control, OBJ / OAM, BG modes and
  tile formats, scrolling with the write-twice latches, VRAM / OAM / CGRAM ports and VMAIN address translation, mode 7 formula
  and screen-over modes, windows, colour math, mosaic, SETINI hi-res / interlace / overscan, counters, STAT77/78), the BG priority
  chart, sprite sizes and tile addressing, the time / range limits, H/V timer IRQs, RDNMI / TIMEUP / HVBJOY, multiplication and
  division registers, controller serial order and auto-joypad read, the cartridge header (title, map mode, chipset byte, ROM /
  RAM sizes, country, checksum, vectors) and the LoROM / HiROM / ExHiROM maps with SRAM placement, open bus behaviour, scanline
  timing (1364-clock lines, the short and long lines, refresh), the SPC700 instruction set and flags, the APU I/O ports, timers,
  CONTROL, the IPL upload protocol ("Uploader"), and the S-DSP chapters (BRR format and filters, pitch and PMON, the 4-point
  Gaussian interpolation with its table, ADSR / GAIN with the rate table, noise, echo with the FIR formula, the mixer, KON /
  KOFF / FLG / ENDX notes).
- **SNESdev wiki** (snes.nesdev.org): the timing and DMA register pages, read to check fullsnes.
- **Anomie's SNES timing document** (the widely published figures; the document itself could not be fetched during this work):
  DMA and HDMA overheads (8 clocks a byte and a channel, alignment to 8 clocks, HDMA set-up 18 + 8 a channel, line 18 + 8 a
  channel, +8 for a new line counter, +16 indirect).
- **WDC W65C816S datasheet** and **6502.org** tutorials: 65C816 instruction set, addressing modes and their bus cycles,
  emulation mode, decimal mode (appendix A of 6502.org's decimal mode tutorial), interrupts, WAI / STP.
- **Test sources and READMEs** (test code, not emulators): gilyon's snes-tests (`cputest` README notes on PLB with S = $1FF and
  the emulation-mode (dp,X) page wrap), the SingleStepTests 65816 and SPC700 README / data format, PeterLemon's SNES test
  sources, undisbeliever's snes-test-roms READMEs. The per-cycle access order of the CPUs was checked against the SingleStepTests
  data (test data, MIT licence).

## What each part is based on

| Part | Source |
|---|---|
| `Cpu65816*.cs` | WDC datasheet cycle tables; SingleStepTests 65816 data to check each cycle; gilyon README for the two undocumented details |
| `Spc700*.cs` | fullsnes SPC700 instruction and flag notes (DIV overflow, DAA / DAS); SingleStepTests SPC700 data for cycle order |
| `SnesCartridge.cs` | fullsnes cartridge header and LoROM / HiROM / ExHiROM chapters; header scoring is original |
| `Snes.cs`, `Snes.Dma.cs` | fullsnes I/O, timing and DMA chapters; Anomie's DMA / HDMA overheads |
| `SnesPpu*.cs` | fullsnes PPU chapters and BG priority chart |
| `SnesApu.cs` | fullsnes APU chapters; the boot program is original (below) |
| `SnesDsp.cs`, `GaussTable.cs` | fullsnes S-DSP chapters; the Gaussian table is the 512 hardware constants listed in fullsnes |

## The IPL boot ROM

The console's 64-byte IPL ROM is Nintendo's program and is not included, and no copy or disassembly of it was used as code.
`SnesApu.BootRom` is an original 64-byte SPC700 program written for this core that implements the documented protocol at the
documented ports and addresses: it clears $01-$EF, sets SP = $EF, writes $AA / $BB to ports 0 / 1, waits for $CC, then runs
transfer commands (address from ports 2 / 3, acknowledgement through port 0, index counting with the same "next command when the
port-0 value moves ahead" rule) and jumps to the entry point with A = X = Y = 0 when port 1 is zero. It starts at $FFC0 (games
jump there to restart the uploader). Entering the original ROM at another address (one homebrew demo uses $FFC9) is not
supported.

## Gaussian interpolation table

`GaussTable.cs` holds the 512 values printed in fullsnes ("4-Point Gaussian Interpolation"). They are measurements of the
hardware's constants (facts, not code); fullsnes is credited as the source.

## Timing constants

- NTSC master clock 945/44 MHz = 21.477272 MHz; a frame is 262 lines of 1364 clocks, and every second non-interlaced frame
  has one 1360-clock line (line 240 of field 1), so frames average 357366 clocks: **60.0988 Hz**.
- The DRAM refresh holds the CPU for 40 clocks from where the access that crossed dot 536 ended. The H/V timer is taken
  to keep counting through it (the refresh stops the CPU, not the dot counters; inferred, unverified on hardware), so an
  HTIME position inside it raises the IRQ at the refresh's end: HTIME 83h-8Ch always, up to about 8Fh depending on the
  crossing access. Shown by the gsutest check "an HTIME inside the DRAM refresh raises the H/V IRQ once a frame"
  (HTIME 8Ch) and by Ring ni Kakero (HTIME 8Eh), whose baseline result changed with the fix.
- PAL master clock 21.28137 MHz; 312 lines of 1364 clocks = 425568 clocks: **50.0070 Hz**.
- The sound module runs from its own 24.576 MHz crystal: the SPC700 at 1.024 MHz, one DSP sample per 32 SPC700 clocks
  (32000 Hz). The ratio to the master clock is 5632 / 118125 (NTSC) and 102400 / 2128137 (PAL).

## Picture size and aspect

`FrameWidth` is 256, or 512 when any line of the frame used hi-res (modes 5 / 6, pseudo hi-res; normal lines are then doubled),
and `FrameHeight` is 224 or 239 (overscan), doubled when interlaced. Hosts should show the picture at 4:3 (the standard pixel
aspect ratio of a 256-pixel line is 8:7).
