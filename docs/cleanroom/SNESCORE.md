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
- PAL master clock 21.28137 MHz; 312 lines of 1364 clocks = 425568 clocks: **50.0070 Hz**.
- The sound module runs from its own 24.576 MHz crystal: the SPC700 at 1.024 MHz, one DSP sample per 32 SPC700 clocks
  (32000 Hz). The ratio to the master clock is 5632 / 118125 (NTSC) and 102400 / 2128137 (PAL).

## Picture size and aspect

`FrameWidth` is 256, or 512 when any line of the frame used hi-res (modes 5 / 6, pseudo hi-res; normal lines are then doubled),
and `FrameHeight` is 224 or 239 (overscan), doubled when interlaced. Hosts should show the picture at 4:3 (the standard pixel
aspect ratio of a 256-pixel line is 8:7).

## MSU-1 (the add-on chip, `SnesMsu1*.cs`, `SnesMsuMedia.cs`)

The MSU-1 chip is the cartridge add-on that plays a data file and CD-quality PCM tracks. It was written from the published
MSU-1 specification of the format and nothing else. No emulator source was read, and no game's files were copied or printed.

**Documents used.** The MSU-1 register description and PCM file format as published for the format (the SNES development
wiki's MSU-1 page and the specification it links), used from the author's knowledge of their contents. This run had no way to
re-read them, so every register detail below is marked (unverified) where it was not checked against the document text in this
run. Nothing was checked against real hardware.

**From the specification (as used; unverified against the text):**

- Registers, in banks 00-3F and 80-BF, $2000-$2007. Reads: $2000 is the status, $2001 the data port, $2002-$2007 the ID
  "S-MSU1". Writes: $2000-$2003 the 32-bit data seek address (the seek starts with the $2003 write), $2004-$2005 the 16-bit
  track number (the track is selected by the $2005 write), $2006 the volume, $2007 the control (bit 0 play, bit 1 repeat).
- Status bits: 7 data busy, 6 audio busy, 5 repeat, 4 playing, 3 error (track missing), bits 0-2 the revision (1).
- Data port: each read returns the byte at the pointer and moves the pointer on by one. (unverified: the value a read returns
  while the data is busy.)
- Track files: "<game>-<n>.pcm" beside the game, n the track number in decimal.
- PCM file: the signature "MSU1", a 32-bit little-endian loop point in samples, then 44.1 kHz 16-bit stereo little-endian
  frames. A track that loops returns to the loop point at its end.

**Chosen or inferred (not in the specification as far as the author knows; see the notes):**

- Busy times: a data seek sets the data-busy bit for 3 ms (96 sound samples) and a track open sets the audio-busy bit for 10 ms
  (320 sound samples). Estimates of a slow medium, not figures from the specification (unverified).
- The volume register scales the track linearly: 255 is full, 0 is silent. The specification's curve was not checked
  (unverified).
- A track select rewinds the track to its start; clearing the play bit pauses at the current position; setting it again plays
  from there (unverified: inferred from the register descriptions).
- The resume bit of later revisions of the control register is not implemented (its exact rule was not in the copy of the text
  the author had). The chip ignores bit 2.
- A missing or unreadable track sets the error bit and plays silence; the play bit still shows as set, so the game can see that
  it asked for a track that is not there.
- The track is mixed into the output at the sound module's host rate by linear interpolation of the 44.1 kHz frames at the
  moment of each host sample. The chip's clock is the sound module's 32 kHz sample count, so the position and the busy times
  are part of the emulated state and a discarded (speculative) frame changes nothing.
- Netplay: the chip's files are not checked against the peer's (the netplay offer has no field for them), so a host with them
  refuses to host the game, and a joiner's copy runs without them. This is a design decision, not a property of the format.

**How it was checked.** `NesTest msutest` runs the chip on synthetic files the test writes (never a game's): the ID and
status; the data seek across the 4 KiB window edge and the end of the file; the track select's busy bit, the loop point
arithmetic, the stop at the end and the stop by the play bit; the error bit and silence for a missing track; the linear volume
scale; the level of a 441 Hz sine after resampling to 48 kHz (A / sqrt 2) and the absence of any step larger than the sine's
steepest where the track wraps; a zip with a stored and a deflated entry; the bus at $2000 through the CPU; a save state taken
mid-track and loaded back, playing the same sound again. The register map as a whole was not checked against a document
text in this run (see above).

**Open questions for the next reader:** the busy times, the volume curve, the resume bit and the value a data read returns
while busy are the points to check against the specification text.
