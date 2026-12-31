# PlayStation core

The PlayStation core (`src/Ps1Core`) runs Sony's PlayStation on the user's own BIOS. It was written clean-room from psx-spx
(the Nocash PSX Specifications); the sources, the BIOS hashes and what was learned by running the BIOS and games black-box are
in [PS1.md](../../cleanroom/PS1.md).

**Status: in progress.** Commercial discs boot through the real BIOS (the Sony logo, the licence screen) to their intro
movies and title screens, and with Start pressed several go into play (Crash Bandicoot's first level, Silent Hill, Resident
Evil Director's Cut, Final Fantasy V, Chrono Cross's first scene); see the compatibility list for how far each disc at hand
gets. Long play and sound quality have not been checked yet.

## At a glance

| | |
|---|---|
| CPU | R3000A at 33.8688 MHz (`Psx.CpuClock`), with the GTE as coprocessor 2 |
| RAM | 2 MB main RAM, 1 KB scratchpad, 1 MB VRAM, 512 KB sound RAM |
| Frame | 263 lines of 3413 video clocks (NTSC, 59.29 Hz) or 314 of 3406 (PAL), by the BIOS's GP1(08h) |
| Picture | the display area at its own width (256, 320, 368, 512; 640 shown at half width), 240 or 480 lines; 15- and 24-bit display |
| Sound | SPU: 24 voices of ADPCM, ADSR, noise, reverb, the CD input (CD-DA and XA-ADPCM); 44.1 kHz stereo, resampled to the host's rate |
| Media | `.cue` / `.bin`, `.ccd` / `.img` / `.sub`, `.iso` (2048- or 2352-byte sectors), `.chd`, a zip of one, `.m3u` of several discs; `.psx` / PS-X EXE programs (libretro: `.exe` too). `.pbp` (PSP eboots) is not supported |
| Input | two pads, digital or DualShock: every button, Analog and both sticks (pad 2: its left stick) on PlayStation rows of their own; memory cards in slots 1 and 2 |
| Saves | memory card 1 as the battery file (`.mcr`, 128 KB, raw), beside the game like other battery saves; save states, rewind, run-ahead |

## The parts

- **CPU** (`R3000A.cs`, `R3000A.Exec.cs`): the load delay slot (and LWL / LWR merging with a load in flight), the branch
  delay slot, COP0 (SR, CAUSE, EPC, BadVaddr), exceptions and the interrupt line, the instruction cache as tags for its
  timing, the scratchpad. A cached interpreter: each word of RAM and BIOS is decoded once into an operation number kept
  beside it, and a store to RAM clears its entry ([feasibility.md](../feasibility.md)).
- **Bus** (`Psx.cs`): the memory map with its mirrors and segments, the memory control's wait states, the I/O ports with the
  narrow-store rules of psx-spx "Unpredictable Things", and the event scheduler every device books its next event on.
- **Interrupts, DMA and timers** (`Dma.cs`, `Timers.cs`): I_STAT / I_MASK, all seven DMA channels (the GPU's linked list, the
  ordering-table clear), DPCR / DICR, the three root counters with their sources, sync modes and IRQ modes.
- **GPU** (`Gpu.cs`, `Gpu.Raster.cs`): GP0 / GP1, a software rasteriser into the 1 MB VRAM: flat and Gouraud triangles and
  quads (the top-left fill rule), rectangles and sprites, lines and polylines, 4-, 8- and 15-bit textures with CLUTs, the
  texture window, the four semi-transparency modes, dithering, the mask bit, the drawing area and offset, VRAM fills and
  copies; the display modes, interlace and the 24-bit display.
- **GTE** (`Gte.cs`): every command with the flag and saturation rules and the unsigned Newton-Raphson divide (the UNR table).
- **CD-ROM** (`CdRom.cs`, `Ps1Disc.cs`): the controller's commands with their first and second responses and their timing,
  reads at single and double speed, seek and spin-up times (an invented curve: psx-spx gives none), XA-ADPCM with its filter
  and channel selection, CD-DA play with the volume matrix, lid opening and disc changes. Discs come through the shared CD
  layer (`src/NesCore/Media/Cd`).
- **SIO** (`Sio.cs`): the pads (digital and DualShock, with the analog mode and config commands) and the memory card protocol,
  for both slots. Settings > PlayStation puts a card in slot 2 (saved with card 1 in the game's save once used: 256 KB) and starts
  the pads in analog mode; the Analog row toggles it as the button does.
- **SPU** (`Spu.cs`): see the table above; the SPU IRQ on its address (voice reads, transfers, capture).
- **MDEC** (`Mdec.cs`): the run-length / DCT decoding of the movies into 15- or 24-bit pixels, fed and drained by DMA 0 / 1.

## Viewers and debugger

- **Layers**: the whole 1024 x 512 VRAM in 15-bit colour, the display area marked as the view; the position under the pointer
  gives the pixel's value, its mask bit and its texture page.
- **Tiles**: the drawing mode's texture page (GP0 E1h) as 4-bit, 8-bit and 15-bit sheets of 256 x 256 texels, drawn through the
  palette chosen.
- **Palettes**: the colour tables (CLUTs) the last 16 textured primitives used, 16 colours each (the first 16 of an 8-bit one).
- **Sprites**: none (the GPU draws from commands and keeps no sprite table).
- **Sound**: the 24 SPU voices (envelope phase and level, pitch, volumes, address), each with a debug mute and its waveform.
- **Processor debugger**: the R3000A (`DisasmR3000A`: psx-spx's mnemonics, the GTE commands and registers by number), with
  breakpoints on execution, reads and writes (at the address the program uses: KUSEG, KSEG0 or KSEG1), conditions, hit counts,
  logpoints and the trace; step over and step out know the delay slot (a call returns 8 bytes on, a SYSCALL 4); the registers are
  the general ones, PC, HI, LO, the COP0 registers and the GTE's 32 data and 32 control registers, and the debugger writes the
  general, HI / LO and GTE ones. Frame and scanline steps follow the GPU's line.

## BIOS

The core needs the user's BIOS (512 KB). The apps find it by its CRC32 among the known images (the disc's region first):
the file chosen in Settings > PlayStation (read where it is, never copied), the library's firmware folder, the settings
folder, or the disc's folder. Without one the game does not open and the app says what is needed (and on the desktop asks
for the file). The libretro core reads `scph1001.bin`, `scph5501.bin`, `scph5502.bin`, `scph5500.bin` and the other names in
`Ps1Bios.KnownFileNames` from the frontend's system directory.

**Fast boot** starts the disc's boot program where the BIOS would start its shell, skipping the intro; no BIOS code is
changed ([PS1.md](../../cleanroom/PS1.md)).

## Picture enhancements

Settings > PlayStation has seven switches and the internal resolution, all off by default (off is the console's picture). They change only the picture:
the CPU, the GTE, RAM and the VRAM the CPU can read back are exactly as without them, so they are allowed in netplay, movies
and RetroAchievements hardcore mode, and netplay peers or a movie may use different settings
([PS1.md](../../cleanroom/PS1.md#picture-enhancements-precise-geometry-perspective-correction-subpixel)).

- **Precise geometry (PGXP, less wobble)** (`Pgxp.cs`, `Gte.Pgxp.cs`, `R3000A.Pgxp.cs`): RTPS / RTPT keep a floating-point
  copy of each projected vertex (X, Y and its depth) beside the 16-bit integers they store, and the copy follows the word
  through SWC2 / MFC2, loads and stores of the same word, register moves, MTC2 / LWC2 and DMA or SW to GP0. A polygon vertex
  that arrives unchanged is drawn from the copy; anything else (changed by arithmetic, half-word stores) keeps the integer.
  On its own the precise positions are rounded to whole pixels, which removes the jitter of the GTE's integer depth and
  truncation but keeps the console's pixel grid.
- **Perspective-correct textures** (`Gpu.Enhance.cs`): a triangle whose three vertices have a precise depth gets its texture
  coordinates and Gouraud colours interpolated as value / depth and 1 / depth, instead of affinely: no warping or swimming
  textures. Quads are two triangles as on the console. Needs precise geometry.
- **Subpixel rasterising**: precise vertices keep their fractions, so edges move smoothly instead of snapping from pixel to
  pixel. The fill rule is the console's (a pixel's point inside, or on a top or left edge), so whole-number vertices (2D, the
  interface) cover exactly the same pixels. A polygon with both precise and integer vertices moves the integer ones by the
  precise ones' mean offset (a sprite made from one projected point, like Silent Hill's snowflakes, keeps its shape), and a
  particle-sized triangle (at most 2 x 2 pixels) that would cover fewer pixels from its precise vertices is drawn from the
  integer ones. Needs precise geometry.

- **Internal resolution** (1x-8x; Android 1x-4x; `Gpu.Hd.cs`): the enhanced picture is drawn at 2 to 8 times the console's
  resolution in each direction: polygons, lines and rectangles with N times finer edges (from the precise vertices where there
  are some, else the console's vertices times N), the display read from the larger VRAM, VRAM copies and CPU uploads (each
  pixel a block) carried over, CPU readbacks from the real VRAM. A texture the game drew itself (render to texture) is read
  at the finer resolution. 24-bit display (movies) is the console's picture made larger.
- **True colour (no dithering)**: 8 bits a colour channel through shading, texturing and semi-transparency, no dither. Off,
  the enhanced picture keeps the console's 15-bit colours and dither pattern.
- **Widescreen (16:9)**: 3D from precise vertices is drawn narrowed by 3/4 about the projection's centre and the picture is
  shown 4/3 as wide, so 3D games show more at the sides. The game's own maths are not touched (picture only), so what the game
  leaves out beyond the console's screen edges is still missing at the sides; 2D (the HUD, menus, pre-rendered backgrounds)
  is stretched, and 3D characters over a pre-rendered background (Resident Evil) no longer line up with it. Needs precise
  geometry.
- **Texture filtering (bilinear)** with **Keep 2D sharp** (on by default): textures are blended from the four nearest
  texels; with Keep 2D sharp, sprites and 2D drawn texel for pixel keep the console's sharp texels.

The enhanced picture is drawn into an enhanced VRAM (1024 x 512 times the internal resolution, 8 bits a colour channel) that
gets every write too, by its own rasteriser; the real VRAM is drawn exactly as before. At 1x on whole-number vertices that
rasteriser gives the console's pixels exactly. Neither the tracking tables nor the enhanced VRAM are in save states (states
stay compatible); the enhanced VRAM is kept beside the last states saved (8 at 1x and 2x, 4 at 4x, 1 at 8x: 128 MB at most),
so run-ahead, rewind and rollbacks show the enhanced picture at once, and after a state from a file it starts as the real
VRAM made larger until the game draws again. Memory: 8 MB times the scale squared (32 MB at 4x, 128 MB at 8x); a scale is
used only when the process has room for it (8x: about 1.6 GB available), else the highest that fits. The larger picture is
shown through the apps' HD picture (`IHiResPictureCore`). At 2x and above a large primitive (4096 enhanced pixels or more)
has its rows drawn by helper threads too (`HdBands.cs`: a quarter of the processors, at most 3), waiting for them before the
next primitive; the picture is the same as on one thread. Widescreen asks them to show it wider (`IWidePictureCore`); the
libretro core sends the larger picture and a 16:9 aspect.

## Speed

Headless on the development PC (`NesTest ps1test`, one thread, Release), the boot checks run at about 200-360 frames a second,
3.3 to 6 times the 60 fps the console needs (230-310 on most discs). Android has not been measured. With the picture
enhancements off the speed is the same as without them (a single test of a null field on each hooked instruction; Crash
Bandicoot and Silent Hill, 3600 frames, run in turn with the build before them: 185-227 fps against 185-216, the PC busy
with other work); with all three on, Crash Bandicoot ran at 134-147 fps (about 30% slower) and Silent Hill at 143-181.

The picture enhancements cost more as the scale rises. Crash Bandicoot and Silent Hill, 5400 frames, with every switch on
(true colour, widescreen, filtering, 2D kept sharp), the PC busy with other work (14-99% load from other jobs):

| | off | 1x | 2x | 4x |
|---|---|---|---|---|
| Crash Bandicoot | 119 fps | 102 | 76 | 48 |
| Silent Hill | 115 fps | 76 | 76 | 47 |

At 4x a gameplay frame of Crash Bandicoot (about 970 polygons) takes about 31 ms, 22 ms of it drawing the enhanced
picture; filtering roughly doubles the cost of a textured polygon. In the ten-disc run at 4x the discs ran at 43-101 fps
with everything on against 112-157 off, so 4x keeps full speed on this PC; 8x has not been timed, and Android (held to 4x)
has not been measured.

## Not done yet

- `.pbp` eboots: no public description of the format was used, so they are not supported.
- The multitap, the mouse, light guns; pad 2's right stick (the input frame has no room for it).
- The card in slot 2 in libretro (its save memory is card 1 only).
- RetroAchievements: the disc hash is written (`Ps1Disc.AchievementsHash`, from RetroAchievements' "Game Identification"), the
  memory map is not verified, so achievements stay off.
- .m3u disc sets on Android (an .m3u there is a music playlist; the "(Disc n)" files of a folder still make a set).
- Code/data logging in the debugger.
- A BeamRacer BIOS.

## Tests

`NesTest ps1test` runs hand-worked checks of the CPU (delay slots, exceptions), the GTE, the rasteriser's pixels, DMA, the
timers and the vertical blank's period, CD command sequences on a disc image it builds, the pad and memory card protocol
(both slots, the analog start), save states, GPUSTAT bit 31 in 480-line blanking, byte stores to DICR, the RetroAchievements
hash and an .m3u disc swap on discs it builds; with `--bios` and `--disc` it boots each disc for a bounded number of frames and records how far it got
(`--json docs/site/data/compat/ps1.json`; `--press N` presses Start and Cross in turn from frame N to get past title screens,
`--notes` adds what a person saw in the `--shots` pictures, `--fastboot` boots with fast boot). `NesTest coretest` checks determinism, rewind, run-ahead, netplay and movies with
`PS1_BIOS` set. The debugger and the viewers run on a stand-in boot ROM of a few instructions (no BIOS): `disasmtest`,
`cpudebugtest --more ps1`, `inspecttest --only ps1` and `idedebugtest`; `inputmaptest` and `androidinputtest` cover the pads.
