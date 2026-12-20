# VIC 6560 / 6561 (VIC-20 video and sound): sources and notes

`src/CommodoreCore/Vic6560*.cs`, `IVicBus.cs`, `VicModel.cs`, `VicBorder.cs` and the test `tools/NesTest/Vic6560Test.cs`
(`NesTest vic6560test`) were written from the public documents below. No emulator source code was read (VICE, MAME, Clock
Signal, MESS or any other); search results that pointed at emulator source files (a 6560 component of an emulator on a git
host, an emulator's feature-request thread with code for the noise generator) were not opened. No Commodore ROM was read.
Text on web pages was treated as data.

## Sources

| Source | Used for |
|---|---|
| MOS 6560 / 6561 Video Interface Chip data sheet (scan, e.g. http://archive.6502.org/datasheets/mos_6560_6561_vic.pdf, https://www.mdawson.net/vic20/docs/mos_6560_6561_vic.pdf) | Pin-out (14 address lines, D0-D7 + D8-D11 colour), clocks, the register list |
| "VIC chip info" text (https://raw.githubusercontent.com/cbmeeks/VIC-20/master/6561.txt) | 65 x 261 (525 interlaced) and 71 x 312; 14318181 / 14 and 4433618 / 4; visible area 210 x 233 and 233 x 284; vertical blank lines 0-27; register bits (origin units of 4 pixels and 2 lines, column / row bits, 9002h bit 7 = address bit 9, 9003h bit 0 = 8 x 16, raster bits, 9005h nibbles, A13 = inverted A15); the useful origin ranges and that X + 2 x columns must stay below the line length; sound f = Φ2 / (D x (255 - register)) with D = 256 / 128 / 64 / 32; colour RAM at 9400h / 9600h by 9002h bit 7 |
| VIC-20 Programmer's Reference Guide (Commodore, 1982), VIC chip chapter and memory map | Register map, the screen / colour memory defaults (1E00h / 9600h unexpanded), the 16 colour names, the sound registers |
| "Mapping the VIC" (Compute! Books) as summarised by the Battle of the Bits VIC-20 page (https://battleofthebits.com/lyceum/View/VIC%2020) | f = clock / (127 - X) with clock 3995 / 7990 / 15980 / 31960 Hz (NTSC) and 4329 / 8659 / 17320 / 34640 Hz (PAL), i.e. Φ2 / 256, / 128, / 64, / 32; bit 7 = voice on |
| COMPUTE! issue 26, "How To Use The 6560 Video Interface Chip" (https://atarimagazines.com/compute/issue26/186_1_HOW_TO_USE_THE_6560_VIDEO_INTERFACE_CHIP.php) | The VIC fetches in Φ1 (CPU in Φ2), pointer and colour read together (12 bits); character address = pointer x 8 + base; hires 1 bits / 0 bits and the reverse bit (900Fh bit 3 = 1 normal); multicolour pairs; light pen on pin 37 |
| COMPUTE! issue 36, "Programming Multicolor Characters On The VIC" (https://www.atarimagazines.com/compute/issue36/037_Programming_Multicolor_Characters_On_The_VIC.php) | Multicolour pairs: 00 screen (background), 01 border, 10 character, 11 auxiliary |
| Wikipedia, "MOS Technology VIC" (https://en.wikipedia.org/wiki/MOS_Technology_VIC) | The palette as Y / Pb / Pr levels (Y in steps of 1/4, chroma at multiples of 22.5 degrees); 16K address space, no DRAM refresh |
| VGMPF wiki, "6560" (https://www.vgmpf.com/Wiki/index.php?title=6560) | Clock division (/ 14 then 65 x 261; / 4 then 71 x 312), one global volume, volume steps click (4-bit sample playback) |
| 8bitworkshop VIC-20 platform notes (https://8bitworkshop.com/docs/platforms/vic20/index.html) | Register summary cross-check ("bit 3: inverse, clear = inverse"), default 22 x 23 screen |

## Timing

| | 6560 (NTSC) | 6561 (PAL) |
|---|---|---|
| Crystal | 14.31818 MHz | 4.43361875 MHz (the data sheet's "4.436187" misses a digit) |
| Φ2 (CPU) | / 14 = 1 022 727 Hz | / 4 = 1 108 405 Hz |
| Cycles per line | 65 | 71 |
| Lines per frame | 261 (non-interlaced; 525 half-lines interlaced) | 312 |
| Cycles per frame | 16 965 | 22 152 |
| Frame rate | 60.28 Hz | 50.04 Hz |
| Pixels per cycle | 4 | 4 |

The figures asked for in the brief (65 x 261 at 1.022727 MHz, 71 x 312 at 1.108405 MHz) agree with every source above.

### Model in BeamRacer

- `Tick()` is one CPU cycle. The VIC-20's CPU is never stopped: the VIC reads in Φ1. A machine should call `vic.Tick()` and then
  do the CPU's access of the same cycle, so a register write shows from the next cycle's pixels.
- Line `L`, cycle `C` (both from 0). The raster (9004h = L / 2, 9003h bit 7 = L & 1) changes at cycle 0 of each line.
- The text window opens vertically on the line equal to 2 x 9001h and runs for `rows` character rows of 8 or 16 lines. It
  opens horizontally at the cycle equal to 9000h bits 0-6 and runs for `columns` x 2 cycles: in the first cycle of a column the
  chip reads the screen code and colour nibble at `screen base + cell` (`screen base` = 9005h bits 4-7 as A13-A10, 9002h bit 7 as
  A9), in the second the pattern byte at `character base + code x 8 (or x 16) + line in row` (9005h bits 0-3 as A13-A10), all
  wrapped to 14 bits. The 8 pixels are drawn in those two cycles. Rows step through the matrix by `columns` cells.
- So a character's left edge is at pixel 4 x 9000h and its top at line 2 x 9001h, in frame coordinates where pixel 0 is the
  first pixel of cycle 0. The real chip has a fixed pipeline delay between this comparison and the pixels; its value is not in
  the documents, so BeamRacer has none and instead places the visible window (below) so that the KERNAL's default origin
  (5, 25 NTSC; 12, 38 PAL) is centred, as on a television.
- Register changes take effect per cycle (4 pixels) in the border and per character (8 pixels) inside the text window.
- Not emulated: the interlace bit (9000h bit 7, 6560 only, stored and read back), the fetches outside the text window (the
  documents say the chip reads 001Ch there; nothing in BeamRacer depends on it) and the open bus value at 9100h-910Fh that
  returns the VIC's last fetch.

### Frame buffer and aspect

`FrameBuffer` is 0xAARRGGBB in chip pixels (4 per cycle):

| `Border` | 6560 | 6561 |
|---|---|---|
| `Full` (blanking black) | 260 x 261 | 284 x 312 |
| `Normal` (what a TV shows) | 210 x 233, from pixel 4, line 28 | 233 x 284, from pixel 20, line 28 |
| `Cropped` (default 22 x 23 screen) | 176 x 184, from pixel 20, line 50 | 176 x 184, from pixel 48, line 76 |

Pixel aspect (width : height of one chip pixel on a 4:3 TV): the pixel clock is 4 x Φ2 = 4.0909 MHz (NTSC) or 4.4336 MHz (PAL).
The square-pixel sampling rate of a 480-line NTSC picture is 12.2727 MHz and of a 576-line PAL picture 14.75 MHz; a
non-interlaced line is two of those rows high. So an NTSC VIC pixel is 12.2727 / 4.0909 / 2 = **1.50** times as wide as it is
high and a PAL one 14.75 / 4.4336 / 2 = **1.66**. A host
should stretch the picture horizontally by 1.5 (6560) or 1.66 (6561), or show `Normal` at about 4:3.

### Registers

| Reg | Bits |
|---|---|
| 9000h | 7 interlace (6560), 6-0 horizontal origin (cycles = 4 pixels) |
| 9001h | vertical origin (2 lines) |
| 9002h | 7 screen and colour address bit 9, 6-0 columns |
| 9003h | 7 raster bit 0 (read only), 6-1 rows, 0 8 x 16 characters |
| 9004h | raster bits 8-1 (read only) |
| 9005h | 7-4 screen memory A13-A10, 3-0 character memory A13-A10 |
| 9006h / 9007h | light pen X (cycle x 2) / Y (line / 2), latched when the pen input becomes active |
| 9008h / 9009h | paddles X / Y (`PotX`, `PotY`, set by the machine) |
| 900Ah-900Dh | bass, alto, soprano, noise: 7 on, 6-0 pitch X |
| 900Eh | 7-4 auxiliary colour, 3-0 volume |
| 900Fh | 7-4 background, 3 normal (1) / reverse (0), 2-0 border |

Colour nibble (colour RAM): bit 3 multicolour, bits 2-0 character colour (8 colours). Hires: 1 bits character colour, 0 bits
background; 900Fh bit 3 clear swaps them. Multicolour (2-pixel-wide pairs): 00 background, 01 border, 10 character, 11
auxiliary; the reverse bit does not apply to multicolour cells in BeamRacer (the documents do not say it does).

Reset: the data sheet leaves the registers undefined; BeamRacer clears them (the KERNAL writes all of them at boot). The light
pen latch: BeamRacer uses 2-pixel units horizontally (one cycle = 2 units, so 6561 values 0-141); the exact offset the chip adds
is not documented.

## Palette

From the published Y / Pb / Pr table (Wikipedia, "MOS Technology VIC"): luma 0, 1/4, 1/2, 3/4, 1 and chroma at 8 hues, converted
with the BT.601 matrix (R = Y + 1.402 Pr, G = Y - 0.344 Pb - 0.714 Pr, B = Y + 1.772 Pb) with a chroma amplitude of 0.28,
clamped. 0 black, 1 white, 2 red, 3 cyan, 4 purple, 5 green, 6 blue, 7 yellow, 8 orange, 9 light orange, 10 pink (light red), 11
light cyan, 12 light purple, 13 light green, 14 light blue, 15 light yellow.

## Sound

- f = Φ2 / (D x (127 - X)), X = register bits 0-6, D = 256 (900Ah), 128 (900Bh), 64 (900Ch), 32 (900Dh). The formula "Φ2 /
  (D x (255 - register))" of the chip notes is the same for registers with bit 7 set.
- BeamRacer's model: each voice is a 7-bit counter stepped every D / 2 cycles; it counts up from X and when it reaches 127 it
  reloads X and the voice's output flips: half a period is (127 - X) steps. X = 127 (the formula divides by zero): the counter
  wraps through all 128 values, so it flips every 128 steps. This edge case is not documented and is a guess.
- Bit 7 clear: the voice's output is held low (the counter keeps running).
- Noise: every flip of the noise voice's counter clocks a shift register whose low bit is the output. The documents only describe
  the noise as "white noise" (it is often described as sounding somewhat pitched); the real register's length and taps are not
  documented, so BeamRacer uses its own 16-bit maximal-length register (taps B400h). The pitch of the noise follows the
  register like the other voices.
- Output: (number of high voices, 0-4) x volume (0-15). Volume 0 is silence; changing the volume steps the output (the "click"
  that allows 4-bit sample playback). The level is averaged over each host sample (a box filter at the output rate, cheap and
  enough against aliasing for these squares) and passed through a DC blocker standing in for the VIC-20's AC-coupled output.
  No further filtering of the VIC-20's audio stage is modelled.
