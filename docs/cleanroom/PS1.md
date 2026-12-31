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
  signed byte per axis (the frame has no room for pad 2's right stick); a key or button bound to a stick direction pushes it
  all the way.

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
  8000h) are delivered from the PadCard element at the vertical blank, as the original does.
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
