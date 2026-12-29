# Atari Jaguar core

The Jaguar lives in `src/AtariCore/Jaguar`, beside the other Atari consoles, and is registered by `AtariPlugin` as the
platform `atari.jaguar`. That gives it the desktop app, the Android app and the libretro core without further wiring. The
68000 is the shared `src/M68kCore`. Everything was written from Atari's manuals and from black-box observation:
provenance and sources are in [`docs/cleanroom/JAGUAR.md`](../../cleanroom/JAGUAR.md). The general method is in
[`../how-we-build-cores.md`](../how-we-build-cores.md).

Status: **in progress** (branch `jaguar`). Most commercial games reach their title screens and menus, and many reach play.
See the compatibility page for the sweep.

![Atari Jaguar: the shared 68000 and boot ROM on the Jaguar bus with DRAM, Tom (Object Processor, GPU, blitter), Jerry (DSP, I2S, timers, UART) and the cartridge](../img/diagrams/core-jaguar.png)

Diagram source: [`diagrams/core-jaguar.txt`](../diagrams/core-jaguar.txt); the code it was drawn from is listed under the picture.

## At a glance

| Item | Jaguar |
|---|---|
| CPUs | 68000 at 13.3 MHz (half the 26.59 MHz system clock); the GPU (Tom) and DSP (Jerry) RISC processors at the system clock |
| Line / frame | HP + 1 clocks a half line (1690 clocks a line NTSC as the boot ROM sets it), VP + 1 half lines a field (262 lines NTSC, 312 PAL) |
| Picture | the 4:3 screen is 1424 clocks of the line centred on its middle: 356 columns for four-clock pixels (PWIDTH 3), 285 for five, twice the pixels for six to eight clocks, resampled to 512 for one or two; each line at its own PWIDTH (Doom's view has eight-clock pixels, its status bar four), the border colour outside HDB1-HDE; the lines from VDB to VBB / VDE |
| Colour | CRY (the manual's red / green / blue tables times the intensity), RGB16, RGB24, mixed CRY / RGB |
| Sound | the DSP's I2S output (the two DAC registers) sampled at 48 kHz, stereo; muted until JOYSTICK bit 8 is set |
| Media | `.j64` / `.jag` (cartridge images), `.rom` (cartridge images without the 8 KB signature block, recognised by size), `.abs` (DRI / COFF programs, loaded into DRAM) |
| Firmware | built-in boot (the state the boot ROM leaves, observed black-box); the original boot ROM (`jagboot.rom`, 128 KB) optional, which then runs with its logo and cartridge check |
| Saves | the cartridge's 93C46 serial EEPROM (128 bytes) |

## The machine loop

`Jaguar.RunFrame` runs a field a display line at a time. At the start of each line it raises the video interrupt (VI), and
on lines from VDB to VDE it runs the Object Processor into the line buffer being written and converts the finished line
to the picture. Then the 68000, the GPU and the DSP share the line's clocks in 64-clock slices. Between slices the PIT, the
Jerry timers, the I2S word strobe and the UART are checked, and the 68000's interrupt level is set from Tom's INT1. A GPU
object interrupts the GPU and runs it ahead until it writes OBF (at most to the end of the line).

The bus follows the manual's priorities in a simple form. The Object Processor's time on the line (two clocks a phrase, a
row change where its reads jump, the line buffer's rate) holds the 68000, delays a running blit and makes a GPU or DSP
access outside its local bus wait. A blit's time (two clocks a DRAM cycle, a clock a pointer update, a row change) holds
the 68000 unless it is under interrupt (from an interrupt until INT2 is written), and a GPU or DSP access delays the blit.
The GPU and DSP run an instruction a clock with the scoreboard's wait states: a tick when an instruction reads the register
the one before it computes (or the flags, for a conditional jump), a tick when it reads two registers while a third is
written back, and the divide unit's sixteen ticks before its quotient can be read.

## Parts

- `Jaguar.Bus.cs`: the memory map. DRAM is 2 MB mirrored below 800000h, the cartridge is at 800000h-DFFFFFh, the boot ROM is at
  E00000h (and fills the space until MEMCON1 is written), Tom is at F00000h and Jerry at F10000h. It has the 8, 16, 32 and
  64-bit paths and the RISCs' local buses.
- `JaguarRisc.cs`: the GPU and the DSP, one interpreter with the processor-specific instructions selected by a flag. It has
  both register banks, the delay slot, interrupts, the divider, the MAC and the DSP's 40-bit accumulator, modulo
  addressing and MMULT.
- `Tom.cs`, `Tom.Objects.cs`: the video registers, INT1 / INT2, the PIT, the CLUT, the line buffers, the 16-bit doorway to
  the GPU's 32-bit registers and RAM, and the Object Processor (bit-mapped, scaled, GPU, branch and stop objects).
- `Blitter.cs`: A1 / A2 windows (pixel sizes 1-32 bits, the width float, pitch, the fractional A1 increments, clipping, the
  A2 mask), the inner / outer loops with their steps, the LFU, pattern data, the bit and data comparators, Z compare and
  write, Gouraud intensities and Z, source shading and the saturating adder. A blit is done at once when B_CMD is written.
  Its status stays busy for an estimate of its time, so games that wait for it get the right pace.
- `Jerry.cs`, `JaguarEeprom.cs`: the timers, J_INT, the joystick registers, the I2S output and its interrupt, the UART (with
  nothing connected: Club Drive and Doom's link modes poll it), the DSP's doorway, BeamRacer's own wave tables, and the EEPROM.
- `JaguarColour.cs`: CRY and RGB16 to the host's colours.
- `JaguarBoot.cs`, `JaguarCart.cs`: the built-in boot and the file formats.

## Tools

- `NesTest jaguartest [--part risc|video|cart|core|bus]`: checks built from the manual: the GPU and DSP instructions, the Object
  Processor, the colour tables, the blitter's fill / copy / LFU, the file formats and the probe, the whole machine (the
  picture's columns, PWIDTH per line), the UART, the cartridge window, IINC's sign, the bus timing and the scoreboard.
- `NesTest jagprobe <rom|zip>... [--frames N] [--shots dir] [--bios file] [--trace] [--builtin] [--every N]`: runs games and prints
  where the processors are, the picture's size and colours and the speed. `--trace` logs the I/O writes the boot ROM makes
  before it starts the cartridge, and the vectors and interrupt enables the game sets (the black-box observation behind the
  built-in boot). `--every N` prints the processors, the video mode, the interrupts and the picture's colours every N frames.
- `NesTest compat <dir> --json <dir>`: the boot sweep (`docs/site/data/compat/jaguar.json`).
- `NesTest consolebench <zip>...`: frames per second.

## Viewers

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `Jaguar/Jaguar.Inspect.cs` and `Tom.Inspect.cs`: from the first viewer request the Object Processor notes each bit-mapped object it draws (its phrases and the picture row it began on), and the viewers draw them whole and unscaled in the video mode's colours; the largest object is the layer, the CLUT is 16 palettes, and the DAC's left and right are the channels. They read the console without side effects, a debug mute changes only what is mixed, and none of it is in the save state; `NesTest inspecttest` checks it, and that the main layer, the sprites and the palettes hold what the core drew.

## Not built yet / known gaps

- Timing is approximate: the processors run in 64-clock slices, and the bus is shared in the simple form described above
  (DRAM row changes and a RISC's external access are BeamRacer's estimates). Checkered Flag depends on it closely.
- Rayman's world-preview colours and Kasumi Ninja's menu stripes are wrong; causes not traced (unverified).
- Not modelled: blitter collision stops, phrase-mode edge pixels written back from the destination, interlace (both fields
  are drawn the same), and anything on the far end of the UART (no JagLink or CatBox).
- The wave table ROM holds BeamRacer's own tables of the documented shapes, not the console's values.
- The Jaguar CD is not built.
- The cartridge EEPROM's wiring is BeamRacer's reading (unverified).
- No layer switches: the object processor's line buffer is readable state (read-modify-write objects, GPU objects), so a hidden object would change what the game can read.
