# PlayStation core: clean-room record

This file records how `src/Ps1Core` (the Sony PlayStation) was written: every source used, what was learned by running the
user's own BIOS and discs as black boxes, what is simplified or unverified, and how BeamRacer's own BIOS was written.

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
| [PBP] | the PSP / PS3 developer wiki pages "PBP" and "PSISOIMG0000" (psdevwiki.com), as remembered: the wiki refused automated reads during this sitting (HTTP 403), so every field was checked on eboots made from discs (black box, below) | `CdImage.Pbp.cs`: the PBP header, DATA.PSAR, PSISOIMG0000 / PSTITLEIMG000000, the block index, the TOC |
| [RA] | docs.retroachievements.org, "Game Identification" (PlayStation: SYSTEM.CNF's BOOT= line names the primary executable; its name and path, then its contents, are hashed) | `Ps1Disc.AchievementsHash`; which form of the name (with the "cdrom:" device or the ";1" version) is not said: the core uses the BOOT= value without "cdrom:" and its leading backslash, with the version (unverified) |

## The BIOS

The core runs the user's BIOS (recommended), or BeamRacer's own (see "BeamRacer's built-in BIOS" below). It finds the user's
file by its CRC32 among the known images below (the region of the disc first, then any), from the setting (a file read in
place, never copied), the library's firmware store, the app's settings folder, or the disc's folder. The table lists only names, sizes and hashes; the files themselves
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
- **DICR's channel flags without the master enable.** [SPX] gives bits 16-22 as each channel's interrupt enable and bit 23 as
  the master enable, which only lets the flags (24-30) raise bit 31. The core had set a channel's flag only when bit 23 was
  on as well, so a program that polls the flag with the master off never saw its transfer end. The flag is now set by the
  channel's own enable bit (`Dma.Finish`; `ps1test` "DMA: without the master enable..."). No disc at hand was seen to
  depend on it (the twelve discs re-run before and after the change gave the same numbers). Our misreading, not a document error.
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

## BeamRacer's built-in BIOS

Settings > PlayStation > BIOS: "Your BIOS file" (the default, recommended) or "BeamRacer's built-in". The built-in BIOS is a
real 512 KB ROM image (`Ps1BuiltInBios`, id 0) built from the MIPS sources in `src/Ps1Core/Ps1Boot` and a C# half
(`Ps1Kernel*.cs`), the hybrid the Sega CD's boot ROM uses ([MCD.md](MCD.md)).

**Sources.** Only [SPX]: the chapters Kernel (BIOS) ("BIOS Overview", "BIOS Memory Map", "BIOS Function Summary", the
A/B/C function chapters, "BIOS File Functions", "BIOS File Execute and Flush Cache", "BIOS CDROM Functions", "BIOS Memory
Card Functions", "BIOS Interrupt/Exception Handling", "BIOS Event Functions", "BIOS Event Summary", "BIOS Thread Functions",
"BIOS Timer Functions", "BIOS Joypad Functions", "BIOS GPU Functions", "BIOS Memory Allocation", "BIOS Memory Fill/Copy/Compare",
"BIOS String Functions", "BIOS Number/String/Character Conversion", "BIOS Misc Functions", "BIOS Internal Boot Functions",
"BIOS More Internal Functions", "BIOS PC File Server", "BIOS TTY Console", "BIOS Character Sets", "BIOS Control Blocks",
"BIOS Versions", "BIOS Patches"), Memory Map, CDROM File Formats (SYSTEM.CNF, the PS-X EXE) and Controllers and Memory Cards
("Memory Card Data Format"). No other BIOS replacement's code, no emulator's code, and no byte of Sony's BIOS was looked at.
Sony's BIOS was only run, as a black box, by `NesTest ps1bios --bios <file>`, which makes the same calls on both BIOSes and
lists where the results differ; no BIOS byte is printed or recorded.

**What is real memory, with real code.** Games read, patch and hook the kernel, so these are where [SPX] puts them, in RAM:
- the exception vector at 80000080h (`lui k0,0 / addiu k0,k0,0C80h / jr k0`, and its copy at 0) and the exception handler at
  C80h (C(06h)), whose first fourteen words are those [SPX] "BIOS Patches" writes for the missing cop0r13 read, with the early
  card call at +70h (written by InitCARD2) and four free words at +80h for a light gun call;
- the A0h, B0h and C0h stubs, the A table at 200h, the B and C tables in kernel RAM below 8000h (B(57h) GetB0Table and B(56h)
  GetC0Table give them), the table of tables at 100h, the kernel memory at A000E000h (ExCB, PCB, TCB, EvCB, allocated by
  SetConf), the FCBs and DCBs, the TCB register layout the exception handler saves to;
- ChangeClearPAD (B(5Bh)) at the base of the pad code, with the words at +3D8h, +4E0h, +594h, +62Ch, +7A0h, +884h, +894h,
  +9C8h and +1988h that [SPX] "BIOS Patches" changes, each laid out as the patches expect (the assembly checks the offsets);
- GetConf (A(9Dh)) starting with `lui` and a load 8 bytes past the boot values, as set_conf_without_realloc reads them.

**Written in MIPS** (fast, or inspected by games): the exception handler and the four priority chains, the syscall element
(Enter/ExitCriticalSection, ChangeThread), the timer and vertical blank elements, the default interrupt handler, the events
(OpenEvent ... UnDeliverEvent), the threads (OpenTh, CloseTh, ChangeTh), the timers, the heap (malloc, free, calloc, realloc,
InitHeap, the kernel memory), the C library (strings, memory, numbers, setjmp / longjmp, rand, qsort, lsearch, bsearch), the
GPU functions, the pad handler (InitPAD2, StartPAD2, PAD_init2, PAD_dr) and the reset, the kernel's start and the shell.

**Answered by a reserved trap.** A stub executes `hle n` (SPECIAL function 01h, a reserved instruction on the R3000A; with the
user's BIOS it stays a reserved instruction exception) and C# does the work (`Ps1Kernel.Call`). The choice of each:
- SYSTEM.CNF, Load / LoadTest / Exec's loading, the CD file system and the file functions on cdrom: (open, lseek, read, close,
  getc, firstfile, nextfile, CdGetLbn, CdReadSector): ISO 9660 directory walking and sector reads are long in MIPS and nothing
  a game inspects. The FCBs and DCBs they fill are in RAM where [SPX] says.
- The memory card file system on bu00: / bu10: (open with create, read, write, close, firstfile / nextfile, rename, erase,
  undelete, format) and the low-level card functions (_card_read, _card_write, _card_info, _card_load, _card_status,
  _card_wait, _new_card, _card_chan, _bu_init): the directory and the blocks are kept exactly as [SPX] "Memory Card Data
  Format" lays them out (frame 0 "MC", the fifteen directory frames with their states 51h / 52h / 53h / A0h / A1h-A3h, size,
  next block and name, the XOR checksum at 7Fh, the broken sector list, the write test frame), so a card written by either BIOS
  is read by the other (checked both ways by `ps1bios --bios`). The card's events (F0000011h, F4000001h with 4, 100h, 2000h,
  8000h) are delivered from the PadCard element at the vertical blank, as the original does, and which of them each function
  gives is the black box's (below). The card's "fresh" state is the card's own FLAG bit 3 (`Sio.CardFlag`), so the BIOS and
  a game talking to the card directly see the same flag.
- printf, puts, putchar (the TTY), Krom2RawAdd / Krom2Offset, GetSystemInfo, FlushCache, SystemError's record.

**Pacing.** A trap that takes time returns BUSY; the MIPS stub repeats a step trap until the result comes, so interrupts are
taken while it waits, and each step lets time pass up to the next scheduled event (the CPU would only wait). A CD read takes
1/15 s for the seek and the first sector, then 1/150 s a sector (a 2x drive); a memory card sector takes a frame ([SPX] "Poor
Memcard Performance"). These figures are BeamRacer's choice (unverified against the original's timing).

**Disc boot.** No licence check, no logo, no intro: the shell (80030000h) asks the C# side whether a PlayStation disc is in
the drive, reads SYSTEM.CNF (BOOT with its argument at 180h, TCB, EVENT, STACK; without the file PSX.EXE, 4, 10h, 801FFF00h),
calls SetConf, loads the boot file and runs Exec with SYSTEM.CNF's stack, interrupts on. Without a disc (or with another
console's disc) it shows a plain BeamRacer screen that says so, and boots when a disc is put in. Fast boot does nothing with
the built-in BIOS (there is no intro to skip).

**Fonts.** The character sets games read through Krom2RawAdd are BeamRacer's: set 2 (BFC66000h, the 524 defined 16x15
cells of JIS X 0208 rows 1 to 8, 30 bytes each) and set 3 (BFC69D68h, rows 16 to 47, 2965 kanji) from the Shinonome 16-dot font
the PC Engine core already uses (public domain, THIRD-PARTY-NOTICES.txt), set 4 (BFC7F8DEh, ASCII 20h-7Eh, 8x15, the 95 cells up to set 5 at BFC7FE6Fh) drawn from
BeamRacer's own 5x7 font at double height. The cell counts and the row ranges are derived from the addresses [SPX] gives
(each set ends where the next begins); [SPX] does not say which characters each set holds (errata.md). The version text at
BFC7FF32h reads "BeamRacer System ROM Version 1.0 12/31/26 A" (E, J for those regions).

**Found by running SCPH-1001 as a black box** (`NesTest ps1bios --bios <file>`; the built-in BIOS follows the black box):
- ChangeClearRCnt's flags are all 1 at the shell (timers 0, 1, 2 and the vertical blank).
- StartPAD2 / StartCARD2 set the vertical blank's flag to 0 (the PadCard element acknowledges it) and enable IRQ 0 in I_MASK.
- memmove copies backward (len+1 bytes) only when the regions overlap with dst above src; without an overlap it copies len
  bytes forward. [SPX] says the backward copy is used "only when dst>=src+len" (errata.md).
- strtok with a one-character list starts the next call one byte past the first non-separator: ",,TEXT,,,END" with ","
  gives "", "EXT", "ND", and "A,BC,D" gives "A", "C". [SPX]'s example says "", "TEXT", "END" (errata.md). With two or more
  separators in the list it matches [SPX] ("", "", "TEXT", "", "", "END").
- The memory card events (`ps1bios` "card events", 16 cases on no card, an unformatted and a formatted card; sitting 2):
  _card_info (A(ABh)), _card_load (A(ACh)) and card_write_test (A(AFh)) deliver their result to SwCARD (F4000001h) and to
  HwCARD (F0000011h) with the same spec; _card_info_subfunc (B(4Dh)), _card_read and _card_write only to HwCARD. No card:
  100h. A card whose FLAG bit 3 is set ("fresh", as every card is at power on) answers 2000h to a read, a write and
  _card_info, and the write is not made; _new_card makes the next operation ignore the flag (4), card_write_test and a real
  write clear it. _bu_init clears it at once on a formatted card (its write test; the test frame is written) and leaves it on
  an unformatted one, so a blank card keeps answering 2000h. _card_load on a missing or unformatted card answers at once
  (100h, 2000h), on a formatted card after the directory (status 2 meanwhile). Before this the built-in BIOS gave _card_info's
  result to HwCARD only, and six of the discs at hand stopped there (Tail Concerto, Resident Evil 3, Final Fantasy
  Anthology VI and Chrono Trigger in Final Fantasy Chronicles on their "checking memory card" screen, Final Fantasy Tactics
  on a black screen after its intro movie, Silent Hill on the KCET logo); with the fix each ends on the picture SCPH-1001
  gives (`ps1bios discs`).
  Not reproduced: SCPH-1001's HwCARD event for each directory sector during _card_load (the built-in BIOS gives one at the
  end), and its timing (one frame later for a missing card). Whether a read of a fresh card moves any data is not known
  (the built-in BIOS moves none: unverified).
- Everything else the checks compare is the same on both: the libc results listed in cores/ps1.md, the events, the
  interrupt chains, the card files. The file functions on cdrom: were not compared (Sony's BIOS needs its own CD state, which
  a call from its shell entry does not give: unverified), nor the synthetic disc's boot (Sony's BIOS rejects a disc without
  its licence data).

**Simplified (unverified).** atof / strtod (A(0Bh), A(32h)) are SystemError (the original's need a COP1, [SPX]); getchar,
gets and the TTY input return nothing; the device functions (A(5Bh..6Fh)), the CD's internal functions and the debug ones are
logged and return 0; Exec's result and Load's result values, GetSystemInfo's words past 5 and the rand seed at start (0) are
guesses; write() to cdrom: returns 0.

## What the built-in BIOS does not have yet

The list is in [cores/ps1.md](../site/cores/ps1.md) (made by `NesTest ps1bios coverage`). The PIO / expansion port shell,
the CD player and memory card shell screens, the boot logo and the intro are left out on purpose.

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

## PSP eboots (`src/NesCore/Media/Cd/CdImage.Pbp.cs`)

No eboot tool's or emulator's source was read (not popstation, PSX2PSP, PSXPackager, DuckStation's or any other). The layout
came from [PBP] as remembered and was confirmed field by field on the user's eboots made from discs (three single-disc eboots:
SCUS-00583, SLUS-00660, SLUS-00879), printing only the structure (magic strings, offsets, sizes, the TOC's points and times),
never a sector's content:

- The PBP header: "\0PBP", a version word, then eight 32-bit offsets; DATA.PSAR is the eighth. The first (PARAM.SFO) holds the
  title ("\0PSF", key table, data table, 16-byte index entries), which BeamRacer shows.
- DATA.PSAR starts "PSISOIMG0000" (one disc) or "PSTITLEIMG000000" (several: their offsets from DATA.PSAR's start at 200h, up
  to five, zero ending the list; no multi-disc eboot was at hand, so this part is from [PBP] only and tested on eboots the
  test writes: unverified on a real one).
- In a disc: the disc ID at 400h ("_SCUS_00583"); the TOC at 800h in 10-byte entries (control / ADR, 0, point, three bytes, 0,
  the point's minute, second and frame in BCD): the eboots' first three entries were A0h (first track 01, disc type 20h), A1h
  (last track), A2h (the lead-out), then track 01 at 00:02:00. The block index at 4000h, 32 bytes per block (the offset from
  the disc's data at 100000h, a 16-bit length, then bytes that were zero in these eboots); blocks lie one after another.
- A block is 16 raw sectors (9300h bytes): the eboots' blocks of length 9300h held the sectors as they are (sync pattern,
  header, mode 2, the ISO 9660 volume descriptor at sector 16), and shorter ones inflated (raw deflate, RFC 1951) to 9300h.
  One eboot's TOC gives a lead-out of 27:19:22 (122,797 sectors) while its index holds 191,232 sectors; the loose rip of the
  same disc has 191,230, and the sectors compared by hash are the same apart from 16 (sectors 12-15, the last one and a few
  scattered ones, presumably changed by the tool that made the eboot (unverified)). With the TOC's lead-out the game stopped on
  the licence screen; the longer of the two is taken now.
- The encrypted eboots (PlayStation Store downloads, 46 of the user's): "PSISOIMG0000" in the clear, but the TOC and the index
  are noise. BeamRacer refuses an eboot whose TOC does not start A0h / A1h / A2h with ADR 1, saying it is encrypted.
- Audio tracks: their sectors are in the image like a .bin's, at the TOC's times (none of the eboots had one; the test's own
  eboot does: unverified on a real one). Pregaps are not marked (index 0 is not reported).
