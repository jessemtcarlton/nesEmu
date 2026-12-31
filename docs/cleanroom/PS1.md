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
- The memory card in slot 2 is not inserted; the card in slot 1 is the game's battery save.
- The DualShock's analog mode, rumble and the config commands answer as [SPX] describes; the apps have no stick or L2 / R2 /
  L3 / R3 bindings yet.

## What a BeamRacer BIOS would need

A replacement would have to provide the kernel's A0h / B0h / C0h function tables, the exception handler and the event /
thread / file APIs games call ([SPX] Kernel lists them), the CD boot (SYSTEM.CNF, the EXE loader), the memory card file system
and the controller drivers; the shell and the intro are optional. That is a large job, queued, not started.

## Controller-port devices (`Sio.Devices.cs`)

Written from psx-spx ("Controllers - Mouse", "Controllers - Lightguns - Namco (GunCon)", "Controllers - Lightguns - Konami
Justifier/Hyperblaster", "Controllers - Multitap"). Choices not given there (unverified): the brightness the guns see (any
channel at 70h in the 15-bit VRAM pixel; a 24-bit display is taken as lit), the number of lines IRQ10 repeats on (8), the
long multitap reply for a DualShock (each socket answers as a digital pad).

The neGcon (ID 5A23h: the digital buttons, then twist, I, II, L, each 0-255) and the analog joystick (ID 5A53h: its own order
of the digital buttons, then right X, right Y, left X, left Y) are from psx-spx ("Controllers - NeGcon", "Controllers -
Analog Joystick"). The apps' choices (unverified only as a mapping, not a hardware fact): the twist from the mouse X or a pad's
stick, I / II / L from Cross / Square / L1 when no depth is given; the joystick's buttons rearranged from the pad's.
