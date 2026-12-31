# PlayStation core: clean-room record

This file records how `src/Ps1Core` (the Sony PlayStation) was written: every source used, what was learned by running the
user's own BIOS and discs as black boxes, what is simplified or unverified, and what a BeamRacer BIOS would have to provide.

**Rule followed.** No emulator's source code was opened (not DuckStation, Mednafen / Beetle PSX, PCSX / PCSX-ReARMed,
ePSXe, no$psx, PSX-Redux, Avocado, or any other). The user's BIOS images and discs were used only as black boxes: they run on
the core, and what they do at the I/O ports was watched (port traces, the order of commands, which interrupts they wait for).
The BIOS was not disassembled and no BIOS, disc or game byte is in the repository. No public test program was used in this
sitting (none is in `testroms`); the checks of `NesTest ps1test` are hand-worked cases written for it.

## Sources

| Tag | Source | Used for |
|---|---|---|
| [SPX] | psx-spx, the community-maintained edition of Martin Korth's *Nocash PSX Specifications* (psx-spx.consoledev.net): the chapters Memory Map, Memory Control, I/O Map, Interrupts, DMA Channels, Timers, CPU Specifications, Geometry Transformation Engine (GTE), Graphics Processing Unit (GPU), Macroblock Decoder (MDEC), Sound Processing Unit (SPU), CDROM Drive, CDROM Format, CDROM File Formats, Controllers and Memory Cards, Serial Interfaces (SIO), Kernel (BIOS) (the PS-X EXE header and the boot sequence only), Unpredictable Things | every part of the core |
| [ECMA] | ECMA-119 (ISO 9660) | the disc's volume descriptor and directory records (`Ps1Disc.cs`: SYSTEM.CNF, the boot file, the licence string) |
| [CDXA] | the CD-ROM XA sector layout as [SPX] describes it (subheader file / channel / submode / coding) | XA-ADPCM sectors |
| [CUE] | the shared CD layer (`src/NesCore/Media/Cd`: CueSheet, CloneCdSheet, CHD), already documented in [CHD.md](CHD.md) | opening the discs |
| [RA] | docs.retroachievements.org, "Game Identification" (PlayStation: SYSTEM.CNF's BOOT= line names the primary executable; its name and path, then its contents, are hashed) | `Ps1Disc.AchievementsHash`; which form of the name (with the "cdrom:" device or the ";1" version) is not said: the core uses the BOOT= value without "cdrom:" and its leading backslash, with the version (unverified) |

## The BIOS

BeamRacer has no PlayStation BIOS of its own. The core runs the user's file, found by its CRC32 among the known images below
(the region of the disc first, then any), from the setting (a file read in place, never copied), the library's firmware
store, the app's settings folder, or the disc's folder. The table lists only names, sizes and hashes; the files themselves
were run in place from the user's read-only folder.

| File | Size | CRC32 | SHA-1 | Region used |
|---|---|---|---|---|
| SCPH1001.BIN (and DTL-H3000, the same image) | 524288 | 37157331 | 10155d8d6e6e832d6ea66db9bc098321fb5e8ebf | U |
| SCPH101.BIN | 524288 | 171BDCEC | dcffe16bd90a723499ad46c641424981338d8378 | U |
| SCPH7001.BIN | 524288 | 502224B6 | 14df4f6c1e367ce097c11deae21566b4fe5647a9 | U |
| SCPH7003.BIN | 524288 | 8D8CB7E4 | 0555c6fae8906f3f09baf5988f00e55f88e9f30b | U (unverified) |
| DTLH3002.BIN | 524288 | 1E26792F | b6a11579caef3875504fcf3831b8e3922746df2c | E |
| SCPH5502.BIN | 524288 | 4D9E7C86 | f8de9325fc36fcfa4b29124d291c9251094f2e54 | E |
| SCPH7502.BIN | 524288 | 318178BF | 8d5de56a79954f29e9006929ba3fed9b6a418c1d | E |
| SCPH5000.BIN | 524288 | 8C93A399 | e340db2696274dda5fdc25e434a914db71e8b02b | J |
| SCPH5500.BIN | 524288 | FF3EEB8C | b05def971d8ec59f346f2d9ac21fb742e3eb6917 | J |
| SCPH7000.BIN | 524288 | EC541CD0 | 77b10118d21ac7ffa9b35f9c4fd814da240eb3e9 | J |

The region of each is the model number's (SCPH-xxx0 Japan, xxx1 America, xxx2 Europe). SCPH-7003 breaks that pattern; it is
listed as America (unverified). The disc's region comes from its licence string in sector 4 ("Sony Computer Entertainment
Amer[ica]" / "Euro[pe]" / "Inc." for Japan) ([SPX] CDROM Format).

**Fast boot** (Settings > PlayStation) changes no BIOS code: when the BIOS's own start-up jumps to the shell's entry
(80030000h, where [SPX] Kernel says the shell is started), the core loads the disc's boot file named in SYSTEM.CNF (the
PS-X EXE header's addresses, [SPX]) and starts it there instead, as a loaded EXE is started.

## Found by running the BIOS and the games (black box)

- **8- and 16-bit stores to 32-bit I/O ports.** [SPX] "Unpredictable Things" lists, for each I/O area, what a narrow write
  does. For the memory control, interrupt, DMA (except the length registers) and timer registers it says the CPU writes the
  full 32 bits, shifted left by the byte offset. Final Fantasy Tactics and several others store a byte to 1F8010F6h (DICR's
  channel enable byte) and stall unless the byte lands in bits 16-23. The core follows the table (`Psx.IoWrite`). SIO's ports
  are 16-bit there: an odd-byte store is shifted into the high byte of the 16-bit port.
- **DICR bit 31.** A write that changes nothing in the flags must not make bit 31 (the master flag) rise again; the IRQ line
  takes its edge from the old value. When the bit was recomputed from zero on every write, the BIOS shell had an interrupt storm.
- **The vertical blank at power on.** If the GPU starts outside vertical blank, the first blank interrupt comes one line in and
  the first frame is short; starting in blank gives the 263-line frame from the start. [SPX] does not say where the beam is
  at reset; the core starts in blank (unverified on hardware).
- **GPUSTAT bit 31 in 480-line mode.** [SPX] says the bit is always 0 in vertical blanking. Chrono Cross's vertical blank
  callback (after New Game) waits for the bit to differ from the value it saw at the previous vertical blank; with the bit at
  0 in blanking every second callback waits a whole field, the next blank is pending when it returns, and the game never
  leaves its interrupt handler (a black screen). The core keeps the field in the bit through blanking in 480-line mode and
  zeroes it only in 240-line mode. Found by tracing the game's exceptions, its callback and its GPUSTAT reads; recorded in
  [errata](../site/errata.md) (likely, unverified on hardware).
- **A byte store to DICR's enable byte.** Tail Concerto's movie player sets and clears enable bits with a byte store to
  1F8010F6h between starting the MDEC-out transfer and its interrupt. The core had treated DICR (F4h) as a DMA length register
  (whose lanes merge with the register) because of its address; the merge wrote the pending flags back as 1 and so
  acknowledged them, the MDEC-out interrupt was lost and the movie froze after one column (the player's timeout restarted it
  every ten seconds). DICR now takes the [SPX] "(w32)" rule like the other DMA registers: the byte shifted to its lane, zero
  elsewhere, so pending flags stay pending. Our misreading, not a document error.
- **Drawing in 480-line mode.** GP0(E1h) bit 10 ("drawing to display area allowed") is not modelled: the BIOS's Sony logo is
  drawn in interlaced mode on every field, and skipping the displayed field's lines striped it. (unverified)

## Simplifications (all unverified against hardware)

- The CPU's instruction cache is kept as tags for timing only; code run from a cached line after a store to it runs the new
  word, not the stale cached one.
- DMA transfers, GPU commands and MDEC decoding take no time (a transfer completes where it starts; its interrupt is raised
  at once).
- The CD-ROM's seek time is an invented curve (a fixed part plus a part by distance, at most a third of a second); spin-up is
  half a second. [SPX] gives the command responses and the sector rate but no seek times.
- XA-ADPCM is resampled to 44.1 kHz linearly (the hardware's 25-point zigzag filter is not modelled).
- The SPU's reverb follows the [SPX] formula at 22050 Hz without its 39-tap resampling filter.
- The picture is the display area at its own width (256, 320, 368 or 512 dots); the 640-dot mode is shown at half width
  (every second dot), as the apps' picture is at most 512 wide. The display's horizontal range (GP1(06h)) is not used to
  crop or pad the picture.
- The card in slot 2 is inserted only when Settings > PlayStation says so; both cards are the game's battery save (card 1
  alone until card 2 holds anything). Muting a voice in the audio viewer leaves it running and only takes it out of the mix.
- The DualShock's analog mode, rumble and the config commands answer as [SPX] describes. The apps send each stick as a
  signed byte per axis (pad 1's in frame bytes 5-8, pad 2's left stick in 9-10 and its right stick in 51-52, which frames of
  earlier builds leave zero, the centre); a key or button bound to a stick direction pushes it
  all the way.

## Picture enhancements (precise geometry, perspective correction, subpixel)

Three optional enhancements, off by default (Settings > PlayStation; `Psx.Enhance.cs`, `Pgxp.cs`, `Gte.Pgxp.cs`,
`R3000A.Pgxp.cs`, `Gpu.Enhance.cs`). **Where the idea comes from:** only public descriptions of the technique, never code.
The general idea, "keep the GTE's full-precision vertex output, follow it through the CPU's moves to the GPU, and draw from it",
is how the PlayStation enhancement known as PGXP is described in public (emulator feature lists, articles and forum
explanations of why PlayStation polygons wobble); no implementation of it was read. The wobble itself is in [SPX] GTE: RTPS
stores SX / SY as 16-bit integers and SZ as an integer depth. Perspective-correct interpolation (interpolating attribute / depth
and 1 / depth linearly on the screen) is textbook computer graphics (for example Heckbert and Moreton, *Interpolation for
Polygon Texture Mapping and Shading*, 1991). The design below is BeamRacer's own.

- **Precise vertices.** RTPS / RTPT also compute X = H * IR1 / SZ3 + OFX in floating point from MAC1-3 before they are cut to
  integers, with an exact division. The copy is not made where the hardware result is not a plain projection (the divide's
  overflow, IR1 / IR2 saturated, SX / SY clamped) or where it is more than 8 pixels from the integer (a guard; the integer SZ3
  and the Newton-Raphson divide differ from the exact ones by at most a few pixels close to the camera).
- **Tracking by tag and word.** Each copy gets a tag; the tag follows the 32-bit word through the SXY FIFO, MFC2 / SWC2,
  LW / SW (RAM and scratchpad), register moves (ADDU / OR with r0, ADDIU / ORI of 0), MTC2 / LWC2, and SW or DMA (block and
  linked list) to GP0. The GPU uses a copy only when the word it receives still equals the word the copy was made for; anything
  else keeps the integer vertex. Other instructions leave a register's tag alone: if the value changed the word test fails.
  The tracking costs one test of a field per load, store and move while the enhancement is off.
- **What the CPU sees does not change.** The real VRAM is always drawn exactly as before; the enhanced picture is drawn into
  a second VRAM that gets every write too, and the picture is made from it. So GPUREAD and VRAM-to-CPU transfers, the state
  and its hash are the same with the enhancements on or off (checked by `NesTest ps1test --determinism`). The tables and the
  second VRAM are not saved in states; the second VRAM is kept in memory beside the last 8 states saved (run-ahead, rewind and
  rollbacks load those), else it restarts as a copy of the real VRAM.
- **Rasterising.** Fractional vertices are drawn with the console's rules: pixel (x, y) is drawn when the point (x, y) is
  inside or on a top or left edge, so whole-number vertices cover the same pixels as the console's rasteriser. Attributes come
  from barycentric weights, rounded as the console's 16.16 interpolation rounds. Without subpixel rasterising the precise
  positions are rounded to whole pixels. Quads are two triangles (1-2-3, 2-3-4) as on the console. A polygon with both kinds of
  vertex moves its integer ones by the precise ones' mean offset: Silent Hill draws each snowflake as a triangle from one
  RTPS point and two corners it adds to that point's integer word, and the mixed triangle shrank or vanished (found by
  logging the small polygons of one frame). A particle-sized triangle (at most 2 x 2 pixels on the console's grid) that
  would cover fewer pixels from its precise vertices than from the integer ones is drawn from the integer ones. (Drawing
  every thin triangle that covers no pixel from its integers was tried and dropped: inside a model it put slivers over the
  neighbours.)
- Unverified: how often real games' vertex words reach the GPU unchanged (the tracking covers the moves above only); games
  that add an offset to the GTE's words on the CPU keep the integer vertex.

## Picture enhancements (internal resolution, true colour, widescreen, texture filtering)

Four more optional enhancements, off by default (Settings > PlayStation; `PictureOptions.cs`, `Gpu.Enhance.cs`, `Gpu.Hd.cs`).
**Where the ideas come from:** drawing a console's picture at a multiple of its resolution, leaving out the dither, showing
3D at 16:9 and filtering textures are described in public as features of PlayStation emulators (feature lists, articles,
forum explanations); no implementation was read. Bilinear filtering and sampling a primitive at a finer grid are textbook
computer graphics. The 15-bit colour, the 4 x 4 dither, the fill rule and the texture formats are [SPX] GPU. The design below
is BeamRacer's own.

- **One enhanced VRAM.** With any enhancement on, an enhanced VRAM of 1024 N x 512 N pixels (N = 1-8) with 8 bits a colour
  channel and the mask bit gets every write the real VRAM gets (polygons, lines, rectangles, fills, VRAM copies, CPU
  uploads), drawn by its own rasteriser; the real VRAM is drawn exactly as before and is what the CPU reads back. Memory: 8 MB
  times N squared (128 MB at 8x); a scale is used only when it, its picture and one kept copy fit in a quarter of the memory
  the process may use, and Android holds it to 4x. Copies kept beside the last states saved: as many as fit in 128 MB (8 at
  1x and 2x, 4 at 4x, 1 at 8x).
- **The finer grid.** Console pixel (x, y) is the block of N x N enhanced pixels from (xN, yN). An enhanced pixel is covered
  when its top-left point, (x / N, y / N) in console pixels, is inside the primitive (the console's top-left rule on edges),
  so at 1x it is the console's rule and at N x on whole-number vertices it covers exactly the console's blocks with N times
  finer edges. Colours and texture coordinates are taken at (x + 1/2) / N - 1/2: an N x N block of a 1:1 texture shows the
  console's own texel. At 1x on whole-number vertices the attribute planes are the console's 16.16 ones, so the result is the
  console's, pixel for pixel. Lines are one console pixel (N enhanced pixels) thick through the centres of their end pixels;
  at 1x on whole-number ends they are the console's. Rectangles are N x N blocks of their texel's sub-texels.
- **Textures.** 4- and 8-bit texels and CLUT colours come from the real VRAM (uploaded data, exact); 15-bit texels from the
  enhanced VRAM at the sub-texel under the point, so a texture the game drew (render to texture) keeps the finer detail. A
  15-bit texel whose colour has no bit left at 5 bits a channel and no mask is the console's transparent 0000h.
- **Colour.** The 15-bit look (true colour off) cuts every result to 5 bits a channel with the console's dither (by console
  pixel: the console's 4 x 4 pattern at its size) and stores it widened back (c << 3 | c >> 2), so the picture is the
  console's colours; modulation and semi-transparency are worked in 5 bits as the console does. True colour leaves out the
  dither and keeps 8 bits through Gouraud shading, modulation (texel x colour / 128) and the four semi-transparency modes;
  fills keep the command's 24-bit colour. 24-bit display (movies) is made from the real VRAM's bytes, made larger.
- **Widescreen: picture only.** Widening the GTE's projection (its H or OFX, or the CPU's maths) would change the numbers the
  game reads back, its culling and its state: not picture only. Instead, the enhanced pass draws the polygons whose vertices
  came from the GTE (precise geometry) narrowed by 3/4 about the centre of the projection they were made with (the GTE's OFX,
  kept with each precise vertex), and the apps show the picture 4/3 as wide (16:9). The game's maths are untouched, so the CPU,
  GTE, RAM and real VRAM are the same as without it (ps1test checks the registers and memory). Consequences: what the game
  culled at the console's screen edges is still missing at the sides (it sends only what it would show); 2D (rectangles,
  polygons without precise vertices, the HUD, pre-rendered backgrounds) is stretched; 3D over a pre-rendered background
  (Resident Evil) no longer lines up with it. A sprite made from one precise point keeps its size and moves to the narrowed
  place. Netplay, movies and hardcore mode are not affected, as with the other enhancements.
- **Filtering.** Bilinear: the four nearest texels (texel centres at whole coordinates), weighted by distance; transparent
  ones are left out, and a pixel more than half of whose weight is transparent is not drawn (sprite edges stay clean). The
  semi-transparency bit is the heaviest opaque texel's. "Keep 2D sharp" (on by default) leaves the console's nearest texel on
  rectangles and on polygons without precise vertices whose texture lies 1:1 on the screen (u steps by one a pixel across,
  v down). xBR-style smoothing of 2D is not done.
- **Speed: helper threads.** At 2x and above, a primitive whose bounds hold at least 4096 enhanced pixels has its rows shared
  among helper threads (a quarter of the processors, at most 3) and the emulation thread, which waits for them before the next
  primitive, so the order of drawing is the console's. Each pixel is worked out from the primitive's planes alone, so the
  picture is the same however the rows are shared (ps1test compares it with one thread); a 15-bit texture whose page meets the
  area drawn is drawn on one thread.
- Unverified: which games draw their 2D with polygons whose texture is not 1:1 (those are filtered with "keep 2D sharp" on).

## What a BeamRacer BIOS would need

A replacement would have to provide the kernel's A0h / B0h / C0h function tables, the exception handler and the event /
thread / file APIs games call ([SPX] Kernel lists them), the CD boot (SYSTEM.CNF, the EXE loader), the memory card file system
and the controller drivers; the shell and the intro are optional. That is a large job, queued, not started.

## Memory card manager (NesCore/MemoryCards)

- The card layout (header frame, the 15 directory frames, their states, sizes, links and XOR checksums, the broken-sector list,
  the title frame with its Shift-JIS title, CLUT and 4-bit icon frames) and the .gme and .mcs files: psx-spx, "Memory Card
  Data Format". The 4-bit pixel order (low nibble on the left) as psx-spx gives it for the GPU's 4-bit textures.
- .mem (Connectix): the 64-byte header psx-spx names, skipped. .psv (PlayStation 3) saves: psx-spx gives no field layout, so
  they are refused, not guessed.
- Undelete: a deleted entry keeps its state's low nibble (A1-A3) and its links, as psx-spx describes; BeamRacer brings it
  back only while every block of its chain is still deleted and in no other save (its own rule, not from a document).
- No card tool's or emulator's code was read.

## Controller-port devices (`Sio.Devices.cs`)

Written from psx-spx ("Controllers - Mouse", "Controllers - Lightguns - Namco (GunCon)", "Controllers - Lightguns - Konami
Justifier/Hyperblaster", "Controllers - Multitap"). Choices not given there (unverified): the brightness the guns see (any
channel at 70h in the 15-bit VRAM pixel; a 24-bit display is taken as lit), the number of lines IRQ10 repeats on (8), the
long multitap reply for a DualShock (each socket answers as a digital pad).

The neGcon (ID 5A23h: the digital buttons, then twist, I, II, L, each 0-255) and the analog joystick (ID 5A53h: its own order
of the digital buttons, then right X, right Y, left X, left Y) are from psx-spx ("Controllers - NeGcon", "Controllers -
Analog Joystick"). The apps' choices (unverified only as a mapping, not a hardware fact): the twist from the mouse X or a pad's
stick, I / II / L from Cross / Square / L1 when no depth is given; the joystick's buttons rearranged from the pad's.
