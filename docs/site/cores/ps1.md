# PlayStation core

The PlayStation core (`src/Ps1Core`) runs Sony's PlayStation on the user's own BIOS. It was written clean-room from psx-spx
(the Nocash PSX Specifications); the sources, the BIOS hashes and what was learned by running the BIOS and games black-box are
in [PS1.md](../../cleanroom/PS1.md).

**Status: in progress.** Commercial discs boot through the real BIOS (the Sony logo, the licence screen) to their intro
movies and title screens, and with Start pressed several go into play (Crash Bandicoot's first level, Silent Hill, Resident
Evil Director's Cut, Final Fantasy V); see the compatibility list for how far each disc at hand gets. Long play, sound quality
and the debugger tools have not been checked yet.

## At a glance

| | |
|---|---|
| CPU | R3000A at 33.8688 MHz (`Psx.CpuClock`), with the GTE as coprocessor 2 |
| RAM | 2 MB main RAM, 1 KB scratchpad, 1 MB VRAM, 512 KB sound RAM |
| Frame | 263 lines of 3413 video clocks (NTSC, 59.29 Hz) or 314 of 3406 (PAL), by the BIOS's GP1(08h) |
| Picture | the display area at its own width (256, 320, 368, 512; 640 shown at half width), 240 or 480 lines; 15- and 24-bit display |
| Sound | SPU: 24 voices of ADPCM, ADSR, noise, reverb, the CD input (CD-DA and XA-ADPCM); 44.1 kHz stereo, resampled to the host's rate |
| Media | `.cue` / `.bin`, `.ccd` / `.img` / `.sub`, `.iso` (2048- or 2352-byte sectors), `.chd`, a zip of one, `.m3u` of several discs; `.psx` / PS-X EXE programs (libretro: `.exe` too). `.pbp` (PSP eboots) is not supported |
| Input | two digital pads (or DualShock in digital mode) on the Super NES rows; memory card in slot 1 |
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
- **SIO** (`Sio.cs`, `Sio.Devices.cs`): the pads (digital and DualShock, with the analog mode and config commands), the memory
  card protocol, and what each port holds (Settings > PlayStation > Controller ports): the mouse (5A12h), the GunCon (5A63h: X
  in 8 MHz clocks and Y in lines of the aimed point, from the display range), the Konami Justifier (5A31h: IRQ10 at the aimed
  dot on the lines it sees, for the game to read the timers; the number of lines is unverified), the multitap (5A80h, method 1
  and method 2; up to eight pads with two, each socket a digital pad). The frame carries eight pads (`Ps1InputLayout`).
- **SPU** (`Spu.cs`): see the table above; the SPU IRQ on its address (voice reads, transfers, capture).
- **MDEC** (`Mdec.cs`): the run-length / DCT decoding of the movies into 15- or 24-bit pixels, fed and drained by DMA 0 / 1.

## Save states

`Playstation.SaveState` (`Playstation.cs`) writes a header (magic "PSSX", format version 2, content CRC, layout signature,
BIOS CRC), then, Brotli-compressed, the state in the named format the NES and Super NES cores use (`src/NesCore/StateFormat.cs`:
the field layout of every saved class, then the values, applied by field name) followed by the large memories as 4 KB pages
(main RAM, VRAM, sound RAM, the memory cards, the MDEC's buffers; a zero page is a bit). A field the state lacks gets its
power-on value and a field this build lacks is skipped, so states of later builds load too; a later format version is
refused ("made by a newer version of the emulator").

Version 1 states (the raw body with only a hash of its layout: every build up to v1.0.1294 and main 20b519de) load through
the layouts of the builds that wrote them: the 5 commits on main since the core began (8813b287) hold 2 distinct layouts
(`src/Ps1Core/Resources/state-layouts.txt.gz`, `scripts/state-layouts.sh`; `state-layouts.md` lists the commits). The pages
have not changed. A version 1 state of a build not among them is refused ("an incompatible emulator build"). Rewind, run-ahead
and netplay keep the running build's raw snapshot (`SaveStateRaw`).

The states hold BIOS and disc data, so none is kept in the repository: `NesTest statecompat --earlier <dir> --ps1disc <cue>`
(with `PS1_BIOS`) has an earlier build's cores boot the disc, save a state at frame 900 and run on 60 frames from it, and checks
that this build loads that state and runs the same 60 frames, picture and sound. v1.0.1294's state of Crash Bandicoot (USA) on
SCPH-1001 passes (1.15 MB, save 8.9 ms and load 11.6 ms here, 8.5 ms and 10.7 ms in that build).

## BIOS

The core needs the user's BIOS (512 KB). The apps find it by its CRC32 among the known images (the disc's region first):
the file chosen in Settings > PlayStation (read where it is, never copied), the library's firmware folder, the settings
folder, or the disc's folder. Without one the game does not open and the app says what is needed (and on the desktop asks
for the file). The libretro core reads `scph1001.bin`, `scph5501.bin`, `scph5502.bin`, `scph5500.bin` and the other names in
`Ps1Bios.KnownFileNames` from the frontend's system directory.

**Fast boot** starts the disc's boot program where the BIOS would start its shell, skipping the intro; no BIOS code is
changed ([PS1.md](../../cleanroom/PS1.md)).

## Speed

Headless on the development PC (`NesTest ps1test`, one thread, Release), the boot checks run at about 200-360 frames a second,
3.3 to 6 times the 60 fps the console needs (230-310 on most discs). Android has not been measured.

## Not done yet

- `.pbp` eboots: no public description of the format was used, so they are not supported.
- The memory card in slot 2.
- DualShock pads on a multitap's sockets (each answers as a digital pad).
- L2, R2, L3, R3 and the analog sticks in the apps' controller settings (the core reads them; the apps have no rows for them).
- The viewers and the processor debugger (no disassembler for the R3000A yet).
- RetroAchievements (the PlayStation hash is not written yet).
- A BeamRacer BIOS.

## Tests

`NesTest ps1test` runs hand-worked checks of the CPU (delay slots, exceptions), the GTE, the rasteriser's pixels, DMA, the
timers and the vertical blank's period, CD command sequences on a disc image it builds, the pad and memory card protocol, and
save states; with `--bios` and `--disc` it boots each disc for a bounded number of frames and records how far it got
(`--json docs/site/data/compat/ps1.json`; `--press N` presses Start and Cross in turn from frame N to get past title screens,
`--notes` adds what a person saw in the `--shots` pictures, `--fastboot` boots with fast boot). `NesTest coretest` checks determinism, rewind, run-ahead, netplay and movies with
`PS1_BIOS` set.
