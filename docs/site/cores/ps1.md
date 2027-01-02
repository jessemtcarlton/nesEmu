# PlayStation core

The PlayStation core (`src/Ps1Core`) runs Sony's PlayStation on the user's own BIOS, or on BeamRacer's own built-in BIOS
(new; fewer games run on it). It was written clean-room from psx-spx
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
| Media | `.cue` / `.bin`, `.ccd` / `.img` / `.sub`, `.iso` (2048- or 2352-byte sectors), `.chd`, a zip or 7z of one (the shared CD layer; a 7z is unpacked to temporary files as it opens), `.m3u` of several discs, PSP eboots (`.pbp`, single and multi-disc; encrypted Store eboots refused); `.psx` / PS-X EXE programs (libretro: `.exe` too) |
| Input | two pads, digital or DualShock: every button, Analog and both sticks on PlayStation rows of their own (pads 1 and 2; pads 3-8 on multitaps are digital); memory cards in slots 1 and 2 |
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
  and method 2; up to eight pads with two, each socket a digital pad), the neGcon (5A23h: twist, I, II, L) and the analog
  joystick (5A53h: its own button order, then both sticks). The frame carries eight pads (`Ps1InputLayout`).
  Settings > PlayStation puts a card in slot 2 (saved with card 1 in the game's save once used: 256 KB) and starts the pads
  in analog mode; the Analog row toggles it as the button does.
- **SPU** (`Spu.cs`): see the table above; the SPU IRQ on its address (voice reads, transfers, capture). The main mix may
  read between samples another way, an output-only choice (below).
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

## Save states

`Playstation.SaveState` (`Playstation.cs`) writes a header (magic "PSSX", format version 2, content CRC, layout signature,
BIOS CRC), then, Brotli-compressed, the state in the named format the NES and Super NES cores use (`src/NesCore/StateFormat.cs`:
the field layout of every saved class, then the values, applied by field name) followed by the large memories as 4 KB pages
(main RAM, VRAM, sound RAM, the memory cards, the MDEC's buffers; a zero page is a bit). A field the state lacks gets its
power-on value and a field this build lacks is skipped, so states of later builds load too; a later format version is
refused ("made by a newer version of the emulator").

Version 1 states (the raw body with only a hash of its layout: every build up to v1.0.1294 and main ba2a5494) load through
the layouts of the builds that wrote them: the 7 commits on main since the core began (8813b287) hold 2 distinct layouts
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

## Sound interpolation

Settings > PlayStation > **Sound interpolation** ([manual](../manual/sound.md#super-nes-and-playstation-sound-interpolation)):
Gaussian (the console, the psx-spx table) by default; Cubic (Catmull-Rom), Sinc (8 taps, a Lanczos window, a = 4) or None /
linear for what is heard (`Spu.Interp.cs`, the tables shared with the Super NES in `NesCore/Audio/SampleInterpolator.cs`).
Only the voices' share of the main mix changes. The voice output used by pitch modulation and the capture buffers (voices 1
and 3), the reverb input (its work area is in sound RAM) and every register the CPU reads (ADSR volume, current volumes,
ENDX) stay the Gaussian result, so the emulated state is the same under every choice and the reverb is heard as the console
made it. The sinc decodes the next block ahead from sound RAM without touching the voice or the SPU IRQ, and keeps the
previous block's samples aside (not state; checked against the three the state keeps). `ps1test` checks Gaussian bit for bit
against hashes recorded before the choice existed (a synthetic eight-voice run and, with the BIOS, its intro,
re-recorded after GPUSTAT bit 31's 480-line change moved the intro's timing), the same
ports, sound RAM and state hash under every choice, samples worked by hand and that sinc keeps an 11.8 kHz tone 6.6 dB
louder than Gaussian (cubic 4.9 dB). On Crash Bandicoot's intro (`NesTest sndinterp`) sinc raises 2-4 kHz by 2.0 dB, 8-12 kHz by
2.5 dB and 12-16 kHz by 4.1 dB, below 2 kHz within 0.6 dB; the SPU alone takes about 130 ns more per sample with eight
voices playing (0.6% of a core; cubic and linear 60-70 ns), within the noise of the game's speed.

### BeamRacer's built-in BIOS

Settings > PlayStation > BIOS > **BeamRacer's built-in** (libretro: the option BIOS = built-in) runs discs without Sony's
BIOS. The user's BIOS stays the recommended choice until the built-in one matches it.

It is a real 512 KB ROM (`Ps1BuiltInBios`, BIOS id 0 in states and netplay) assembled from the MIPS sources in
`src/Ps1Core/Ps1Boot` by `NesTest ps1bios build` (the bytes are committed in `Ps1BuiltInBios.Data.cs`; `NesTest ps1bios`
checks that they are what the sources assemble to). Games find the kernel where psx-spx puts it: the exception vector and
the handler at C80h laid out for the known patches, the A0h / B0h / C0h stubs and tables, the table of tables, the control
blocks in kernel memory, ChangeClearPAD's patch offsets, GetConf's immediates. The light work is MIPS; the CD file system,
the memory card files, loading executables, the TTY and the font lookup are reserved `hle` instructions that C# answers
(`Ps1Kernel*.cs`), paced as the drive and the card would be. The memory card layout is the original's, so a card written by
either BIOS is read by the other, and the card functions deliver the events SCPH-1001 delivers (found by running it as a
black box: [errata](../errata.md)). The disc boots at once, with no logo, intro or licence check; without a disc a plain
BeamRacer screen says so. The character sets games read with Krom2RawAdd come from the Shinonome font. How it was written,
and what was learned by running SCPH-1001 as a black box: [PS1.md](../../cleanroom/PS1.md).

Function coverage (from `NesTest ps1bios coverage`; "MIPS" includes stubs that loop on a step trap, such as read, Load and
printf; "returns 0" are the entries psx-spx lists as dummies or that are not written yet; past B(5Dh) and C(1Dh) the tables
have no documented functions):

**A(00h..BFh)**, 192 entries:

- MIPS (74): 06h f_exit, 0Ah todigit, 0Ch strtoul, 0Dh strtol, 0Eh abs, 0Fh abs, 10h atoi, 11h atoi, 12h atob, 13h setjmp, 14h longjmp, 15h strcat, 16h strncat, 17h strcmp, 18h strncmp, 19h strcpy, 1Ah strncpy, 1Bh strlen, 1Ch index, 1Dh rindex, 1Eh index, 1Fh rindex, 20h strpbrk, 21h strspn, 22h strcspn, 23h strtok, 24h strstr, 25h toupper, 26h tolower, 27h bcopy, 28h bzero, 29h memcmp, 2Ah memcpy, 2Bh memset, 2Ch memmove, 2Dh memcmp, 2Eh memchr, 2Fh rand, 30h srand, 31h qsort, 33h malloc, 34h free, 35h lsearch, 36h bsearch, 37h calloc, 38h realloc, 39h init_heap, 3Ah sys_exit, 3Bh f_getchar, 3Dh f_gets, 3Fh printf, 40h unresolved_exception, 41h load_test, 42h load, 43h exec, 45h init_vectors, 46h gpu_dw, 47h gpu_send_dma, 48h gpu_gp1, 49h gpu_cw, 4Ah gpu_cwp, 4Bh gpu_send_list, 4Ch gpu_abort_dma, 4Dh gpu_status, 4Eh gpu_sync, 51h load_exec, 52h get_sys_sp, 54h cd_init, 71h cd_init, 9Ch set_conf, 9Dh get_conf, 9Fh set_mem, A0h boot_disc, B2h ioabort_raw
- SystemError (7): 0Bh, 32h, 4Fh, 50h, 53h, 9Ah, 9Bh
- none (a jump to 0, as in psx-spx) (11): B5h, B6h, B7h, B8h, B9h, BAh, BBh, BCh, BDh, BEh, BFh
- not written (logged, returns 0) (26): 5Bh, 5Ch, 5Dh, 5Eh, 5Fh, 60h, 61h, 62h, 63h, 64h, 65h, 66h, 67h, 68h, 69h, 6Ah, 6Bh, 6Ch, 6Dh, 6Eh, 6Fh, 78h, 7Ch, 7Eh, 81h, 94h
- returns 0 (51): 56h, 57h, 58h, 59h, 5Ah, 72h, 73h, 74h, 75h, 76h, 77h, 79h, 7Ah, 7Bh, 7Dh, 7Fh, 80h, 82h, 83h, 84h, 85h, 86h, 87h, 88h, 89h, 8Ah, 8Bh, 8Ch, 8Dh, 8Eh, 8Fh, 90h, 91h, 92h, 93h, 95h, 96h, 97h, 98h, 99h, 9Eh, A2h, A3h, A7h, A8h, A9h, AAh, AEh, B0h, B1h, B3h
- trap (C#) (23): 00h f_open, 01h f_lseek, 02h f_read, 03h f_write, 04h f_close, 05h f_ioctl, 07h f_isatty, 08h f_getc, 09h f_putc, 3Ch f_putchar, 3Eh f_puts, 44h flush_cache, 55h bu_init, 70h bu_init, A1h system_error, A4h cd_get_lbn, A5h cd_read_sector, A6h cd_get_status, ABh card_info, ACh card_load, ADh card_auto, AFh card_write_test, B4h get_system_info

**B(00h..FFh)**, 256 entries:

- MIPS (35): 00h alloc_kernel_memory, 01h free_kernel_memory, 02h init_timer, 03h get_timer, 04h enable_timer_irq, 05h disable_timer_irq, 06h restart_timer, 07h deliver_event, 08h open_event, 09h close_event, 0Ah wait_event, 0Bh test_event, 0Ch enable_event, 0Dh disable_event, 0Eh open_th, 0Fh close_th, 10h change_th, 12h init_pad2, 13h start_pad2, 14h stop_pad2, 15h pad_init2, 16h pad_dr, 17h return_from_exception, 18h reset_entry_int, 19h hook_entry_int, 20h undeliver_event, 38h f_exit, 3Ch f_getchar, 3Eh f_gets, 4Ah init_card2, 4Bh start_card2, 4Ch stop_card2, 56h get_c0_table, 57h get_b0_table, 5Bh change_clear_pad
- SystemError (13): 1Ah, 1Bh, 1Ch, 1Dh, 1Eh, 1Fh, 21h, 22h, 23h, 2Ah, 2Bh, 52h, 5Ah
- not written (logged, returns 0) (175): 11h, 24h, 25h, 26h, 27h, 28h, 29h, 2Ch, 2Dh, 2Eh, 2Fh, 30h, 31h, 5Eh, 5Fh, 60h, 61h, 62h, 63h, 64h, 65h, 66h, 67h, 68h, 69h, 6Ah, 6Bh, 6Ch, 6Dh, 6Eh, 6Fh, 70h, 71h, 72h, 73h, 74h, 75h, 76h, 77h, 78h, 79h, 7Ah, 7Bh, 7Ch, 7Dh, 7Eh, 7Fh, 80h, 81h, 82h, 83h, 84h, 85h, 86h, 87h, 88h, 89h, 8Ah, 8Bh, 8Ch, 8Dh, 8Eh, 8Fh, 90h, 91h, 92h, 93h, 94h, 95h, 96h, 97h, 98h, 99h, 9Ah, 9Bh, 9Ch, 9Dh, 9Eh, 9Fh, A0h, A1h, A2h, A3h, A4h, A5h, A6h, A7h, A8h, A9h, AAh, ABh, ACh, ADh, AEh, AFh, B0h, B1h, B2h, B3h, B4h, B5h, B6h, B7h, B8h, B9h, BAh, BBh, BCh, BDh, BEh, BFh, C0h, C1h, C2h, C3h, C4h, C5h, C6h, C7h, C8h, C9h, CAh, CBh, CCh, CDh, CEh, CFh, D0h, D1h, D2h, D3h, D4h, D5h, D6h, D7h, D8h, D9h, DAh, DBh, DCh, DDh, DEh, DFh, E0h, E1h, E2h, E3h, E4h, E5h, E6h, E7h, E8h, E9h, EAh, EBh, ECh, EDh, EEh, EFh, F0h, F1h, F2h, F3h, F4h, F5h, F6h, F7h, F8h, F9h, FAh, FBh, FCh, FDh, FEh, FFh
- returns 0 (3): 47h, 48h, 49h
- trap (C#) (30): 32h f_open, 33h f_lseek, 34h f_read, 35h f_write, 36h f_close, 37h f_ioctl, 39h f_isatty, 3Ah f_getc, 3Bh f_putc, 3Dh f_putchar, 3Fh f_puts, 40h f_cd, 41h f_format, 42h f_firstfile, 43h f_nextfile, 44h f_rename, 45h f_erase, 46h f_undelete, 4Dh card_info_sub, 4Eh card_write, 4Fh card_read, 50h new_card, 51h krom2raw, 53h krom2offset, 54h f_errno, 55h f_get_error, 58h card_chan, 59h f_testdevice, 5Ch card_status, 5Dh card_wait

**C(00h..7Fh)**, 128 entries:

- MIPS (15): 00h enqueue_timer_irqs, 01h enqueue_syscall, 02h sys_enq_int_rp, 03h sys_deq_int_rp, 04h get_free_evcb, 05h get_free_tcb, 06h exc_handler, 07h install_exc_handlers, 08h sys_init_memory, 0Ah change_clear_rcnt, 0Ch init_def_int, 0Dh set_irq_auto_ack, 1Ah set_card_find_mode, 1Ch adjust_a0_table, 1Dh get_card_find_mode
- SystemError (1): 0Bh
- not written (logged, returns 0) (102): 15h, 16h, 17h, 18h, 1Eh, 1Fh, 20h, 21h, 22h, 23h, 24h, 25h, 26h, 27h, 28h, 29h, 2Ah, 2Bh, 2Ch, 2Dh, 2Eh, 2Fh, 30h, 31h, 32h, 33h, 34h, 35h, 36h, 37h, 38h, 39h, 3Ah, 3Bh, 3Ch, 3Dh, 3Eh, 3Fh, 40h, 41h, 42h, 43h, 44h, 45h, 46h, 47h, 48h, 49h, 4Ah, 4Bh, 4Ch, 4Dh, 4Eh, 4Fh, 50h, 51h, 52h, 53h, 54h, 55h, 56h, 57h, 58h, 59h, 5Ah, 5Bh, 5Ch, 5Dh, 5Eh, 5Fh, 60h, 61h, 62h, 63h, 64h, 65h, 66h, 67h, 68h, 69h, 6Ah, 6Bh, 6Ch, 6Dh, 6Eh, 6Fh, 70h, 71h, 72h, 73h, 74h, 75h, 76h, 77h, 78h, 79h, 7Ah, 7Bh, 7Ch, 7Dh, 7Eh, 7Fh
- returns 0 (8): 09h, 0Eh, 0Fh, 10h, 11h, 13h, 14h, 1Bh
- trap (C#) (2): 12h install_devices, 19h ioabort

How far the discs at hand get on each BIOS (`NesTest ps1bios discs --bios <file> --frames 3600 --press 2000`) is in the
Tests section below.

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

- Encrypted `.pbp` eboots (PlayStation Store downloads): refused; a multi-disc eboot and one with CD audio are tested only on eboots the test writes.
- Games that stop on the user's BIOS but run on the built-in one (the full sweep's group A, below): Atari Collection 2 writes past
  the top of RAM about 100 frames into the game, over the exception vector, and jumps to address 0; the others go black or
  stop changing. The cause is not found.
- Games with no picture on the built-in BIOS that run on SCPH-1001 (group B): D, Policenauts, Vigilante 8; they call no
  missing function, and the cause is not found.
- DualShock pads on a multitap's sockets (each answers as a digital pad).
- The card in slot 2 in libretro (its save memory is card 1 only).
- RetroAchievements: the disc hash is written (`Ps1Disc.AchievementsHash`, from RetroAchievements' "Game Identification"), the
  memory map is not verified, so achievements stay off.
- .m3u disc sets on Android (an .m3u there is a music playlist; the "(Disc n)" files of a folder still make a set).
- Code/data logging in the debugger.
- The built-in BIOS: the functions listed as not written above, the shell's memory card manager and CD player, the PIO
  shell; games that use those, or that check the BIOS's own code, may not run on it.

## Tests

`NesTest ps1test` runs hand-worked checks of the CPU (delay slots, exceptions), the GTE, the rasteriser's pixels, DMA, the
timers and the vertical blank's period, CD command sequences on a disc image it builds, the pad and memory card protocol
(both slots, the analog start), save states, GPUSTAT bit 31 in 480-line blanking, byte stores to DICR, the RetroAchievements
hash, an .m3u disc swap on discs it builds, and PSP eboots it writes (single and multi-disc, stored and deflated blocks,
an audio track in the TOC, encrypted, cut short and damaged ones refused); with `--bios` and `--disc` it boots each disc for a bounded number of frames and records how far it got
(`--json docs/site/data/compat/ps1.json`; `--press N` presses Start and Cross in turn from frame N to get past title screens,
`--notes` adds what a person saw in the `--shots` pictures, `--fastboot` boots with fast boot). `NesTest coretest` checks determinism, rewind, run-ahead, netplay and movies with
`PS1_BIOS` set (and on the built-in BIOS without it). The debugger and the viewers run on a stand-in boot ROM of a few instructions (no BIOS): `disasmtest`,
`cpudebugtest --more ps1`, `inspecttest --only ps1` and `idedebugtest`; `inputmaptest` and `androidinputtest` cover the pads.

`NesTest ps1bios` checks the built-in BIOS: the committed image against its sources, the C library and the other simple
functions against hand-worked results, the events, the threads (ChangeTh both ways), the exception and interrupt chains
(the critical section, the vertical blank and timer events, an element queued with SysEnqIntRP, the registers kept through
an interrupt, an unknown SYSCALL), SYSTEM.CNF and EXE loading on a synthetic disc (BOOT in a directory, its argument, TCB,
EVENT, STACK, bss, PSX.EXE without the file), ISO file reads (open, read, lseek, firstfile / nextfile, CdGetLbn,
CdReadSector), the memory card files (create, write, read, firstfile, rename, erase, undelete, the sector functions), the
memory card events (which of SwCARD and HwCARD each low-level card function gives, with no card, an unformatted and a
formatted card, the card's fresh flag, _new_card; 16 cases, the same on SCPH-1001), the character sets, save states and
determinism. With `--bios <file>` the same calls are made on the user's BIOS as a black box
and a card written by each BIOS is read by the other. Each group was proven by breaking the code on purpose.
`NesTest ps1bios discs --bios <file> --frames 3600 --press 2000 <dirs>` boots each disc on both BIOSes (Start and Cross in
turn from frame 2000; "different at the end" counts the different pictures in the last 10 s, one a second; a game on the
built-in BIOS starts 100 to 900 frames earlier, so the two columns are not at the same point of the game). On 2026-12-31:

| Disc | Built-in BIOS | SCPH-1001 |
|---|---|---|
| Crash Bandicoot (USA) | boot program at frame 67; game code 3424, pictures 3101, 6 different at the end | boot program at frame 923; game code 3175, pictures 3390, 4 different at the end |
| Chrono.Cross.NTSC.US.CD1 | boot program at frame 129; game code 3431, pictures 2169, 4 different at the end | boot program at frame 983; game code 3186, pictures 3016, 4 different at the end |
| Chrono.Cross.NTSC.US.CD2 | boot program at frame 129; game code 3434, pictures 2185, 1 different at the end | boot program at frame 983; game code 3186, pictures 3032, 1 different at the end |
| Final Fantasy 5 | boot program at frame 58; game code 3511, pictures 2476, 5 different at the end | boot program at frame 912; game code 3259, pictures 3232, 5 different at the end |
| Final Fantasy Anthology  (VI) CD2 | boot program at frame 53; game code 3524, pictures 1923, 9 different at the end | boot program at frame 165; game code 3279, pictures 2726, 9 different at the end |
| FF5 | boot program at frame 58; game code 3530, pictures 2458, 5 different at the end | boot program at frame 912; game code 3269, pictures 3214, 5 different at the end |
| FF6 | boot program at frame 53; game code 3524, pictures 1923, 9 different at the end | boot program at frame 165; game code 3279, pictures 2726, 9 different at the end |
| FINALFANTASYTACTICS | boot program at frame 80; game code 3459, pictures 2547, 5 different at the end | boot program at frame 934; game code 3202, pictures 3183, 5 different at the end |
| psx final fantasy cronicles chrono trigger | boot program at frame 48; game code 3523, pictures 2555, 3 different at the end | boot program at frame 453; game code 3205, pictures 3260, 3 different at the end |
| Resident Evil 3 | boot program at frame 180; game code 3309, pictures 2417, 4 different at the end | boot program at frame 1037; game code 3065, pictures 3358, 3 different at the end |
| Silent Hill (USA) | boot program at frame 27; game code 3525, pictures 2595, 8 different at the end | boot program at frame 881; game code 3256, pictures 3390, 6 different at the end |
| Tail Concerto (USA) | boot program at frame 172; game code 3373, pictures 2460, 8 different at the end | boot program at frame 1027; game code 3114, pictures 3389, 8 different at the end |
| Resident Evil 1[Director's Cut] | boot program at frame 141; game code 3440, pictures 2580, 8 different at the end | boot program at frame 998; game code 3189, pictures 3375, 8 different at the end |

The two `.pbp` eboots were left out (they were not read then; the full sweep below has them). No disc called a function the built-in BIOS lacks, and none raised
SystemError. Every disc runs its own code on both BIOSes, and the last pictures (`--shots <dir>` saves the frame before the
first press and the last one) were looked at: on 2026-12-31, before the memory card events were fixed, Final Fantasy
Tactics, Chrono Trigger, Silent Hill, Tail Concerto, Final Fantasy VI (both copies) and Resident Evil 3 ended on one or two
pictures on the built-in BIOS: they were stuck, waiting at their memory card check for an event the built-in BIOS did not
deliver (SwCARD after _card_info; [errata](../errata.md)). Now each ends on the picture SCPH-1001 gives at frame 3600
(Tactics' name entry, Silent Hill in the street, Tail Concerto's and Resident Evil 3's card messages, Final Fantasy VI's
opening text). Two stay on one screen on both BIOSes, which is what the disc does there, not the BIOS: Chrono Cross disc 2
asks for disc 1, and Chrono Trigger stays on "Checking MEMORY CARD!" with the blank card the test inserts (also at frame
6000 on both, calling _card_info every four frames; whether it does so on a console with a blank card is unverified).

### The full library sweep (2027-01-02)

Every disc of the user's PlayStation set (143 files: 61 `.cue`, 7 `.ccd`, 1 `.iso`, 26 `.7z`, 48 `.pbp`; the set has no
`.chd`, `.m3u` or `.zip`; five with the title of another are counted once), 5400 frames each with Start and Cross pressed in turn from frame 2000, on SCPH-1001 and on the built-in
BIOS ([compatibility list](../compat/ps1.md), both BIOSes); "partial" is a disc that runs
its code but whose picture stops changing or stays black, and the last pictures were looked at:

| | SCPH-1001 | Built-in BIOS |
|---|---|---|
| Titles | 138 | 138 |
| Boot (the picture still changing at the end) | 53 | 61 |
| Partial | 36 | 19 |
| Fail | 49 | 58 |

What the failures are:

| Group | Titles | SCPH-1001 | Built-in BIOS | Reason |
|---|---|---|---|---|
| Encrypted eboots | 45 (NPxx Store downloads, Crash Bandicoot's SCUS94900) | refused | refused | PlayStation Store eboots are encrypted; only eboots made from a disc are read |
| Placeholders | 3 (SLUS-00594, SLUS-00776, SLUS-01066) | refused | refused | empty `.cue` files and a 0-byte `.bin` (Bleemsync folders, not discs) |
| ECM | 1 (Tomba 2 in a 7z) | refused | refused | the track is ECM-packed (`.img.ecm`); the message says to unpack it |
| Waits on a correct screen | 22 (BrainDead 13, D, Parasite Eve II and Chrono Cross later discs asking for disc 1; Chrono Cross disc 1's name entry; Lunar's and Xenogears' card menus; Gran Turismo 2's garage; Policenauts' and Road Rash 3D's titles) | partial | partial (D and Policenauts: no picture) | not a fault: the disc waits for the player there, as it does on SCPH-1001's pictures |
| Group A | 10 (Atari Collection 2, Blazing Dragons, Mortal Kombat Trilogy, Road Rash, each also in a 7z; Duke Nukem Total Meltdown; Blood Omen) | black or stuck | boot | Atari Collection 2 writes past the top of RAM over the exception vector about 100 frames into the game and jumps to 0; the others not traced; cause not found |
| Group B | 12 (D's three discs and Kagero, each also in a 7z; Policenauts' two discs; Vigilante 8; Tony Hawk's Pro Skater 2) | run | no picture (9) or stuck (3) | the built-in BIOS: they call no missing function; cause not found |
| BrainDead 13 disc 1 | 2 | black | black | a full-motion-video game; cause not found |

Crash Bandicoot (two copies, counted partial on SCPH-1001) ends in the first level with Crash jumping to the pressed Cross
button on both BIOSes (in play, not stuck),
and Chrono Cross disc 1 on its name entry screen (the pressed buttons type letters), so neither picture that stops changing
is a fault. Fixed in this sitting from the sweep: a sheet whose track file was renamed with the image (Blood Omen's
`RPG-LKBO.BIN`, Soul Reaver's `D:\` path, in a folder or an archive), an `INDEX 00` before the previous track's `INDEX 01`
(Mortal Kombat Trilogy's sheet), an eboot whose TOC lead-out is shorter than its data (it stopped on the licence screen;
the longer of the two is taken), ECM tracks named instead of "missing", and DICR's channel flags set without the master
enable (psx-spx; no disc at hand was seen to change).
