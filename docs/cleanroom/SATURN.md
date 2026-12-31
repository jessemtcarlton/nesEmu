# Sega Saturn core: clean-room record

This file records how `src/SaturnCore` (the Sega Saturn) is being written: every source used, what was learned and how,
what is simplified or unverified, and what a BeamRacer BIOS would have to provide.

**Rule followed.** No emulator's source code was opened (not Mednafen / Beetle Saturn, Yabause / Kronos / YabaSanshiro,
SSF, MAME, ares, or any other). The core was written from Sega's own hardware manuals and the public sources below. No Saturn
BIOS and no Saturn disc was on the development PC in the first sitting, so nothing was learned from them yet; every check of
`NesTest saturntest` is a hand-worked case on a program or a disc image the test builds itself. No public test program was
used, and nothing from a BIOS or a disc is in the repository.

## Sources

| Tag | Source | Used for |
|---|---|---|
| [SCU] | Sega, *SCU User's Manual*, ST-097-R5-072694, and *SCU Final Specifications: Precautions*, ST-210-110194 | the memory map, the interrupt table (bits, vectors, levels), the three DMA levels (direct, indirect, start factors, address steps, the B-bus in 16-bit halves), timers 0 and 1, the SCU DSP (chapter 4: the instruction set, LPS / BTM, the D0-bus DMA, ENDI) |
| [SMPC] | Sega, *SMPC User's Manual*, ST-169-R1-072694; *Sega Saturn Technical Bulletin #42* (cautions on the SMPC) | the registers, the commands and their times, INTBACK (status, the clock, the area code, SMEM, the pads with continue / break), the digital pad's data format, SETTIME, NMIREQ, the reset button |
| [VDP1] | Sega, *VDP1 User's Manual*, ST-013-R3-061694, and its supplement ST-013-SP1-052794 | the command table, the sprites, polygons, polylines and lines, clipping, local coordinates, colour modes, colour calculation (shadow, half-luminance, half-transparency, Gouraud), mesh, MSB on, the frame buffers and the frame change modes (FBCR), the end of drawing (EDSR, the sprite draw end interrupt) |
| [VDP2] | Sega, *VDP2 User's Manual*, ST-058-R2-060194 | the register map, the scroll screens (cell and bitmap, the map address table 4.8, pattern names, character size), the line and vertical cell scroll tables, reduction, the rotation parameter table, the sprite data types, priority, colour calculation (ratio "31 : 1 to 0 : 32" and addition), the windows, colour offset, colour RAM modes, TV modes |
| [SCSP] | Sega, *Saturn SCSP User's Manual*, ST-077-R2-052594 | the slot registers, the envelope, the loop modes, pitch (OCT / FNS), the LFOs, FM through the sound stack, the common registers, the timers and the interrupt registers of the 68EC000 and the main CPU, DMA |
| [SH2] | Hitachi, *SH7604 Hardware Manual*, as already used for Sh2Core (the 32X) | the on-chip modules: the interrupt controller's external vector mode, the FRT's input capture, NMI |
| [DAT] | libretro's public *System.dat* (database, version 1.20.0) | the Saturn BIOS file names, sizes, CRC32 and SHA-1 values in `FirmwareCatalog` (no file was downloaded) |
| [CD] | public community descriptions of the CD block's host interface (command codes and their CR1-CR4 layout, HIRQ bits); no Sega manual of the CD block was found | `CdBlock.cs`; every detail of it is marked unverified |

The Sega manuals carry Sega's "confidential" notice of the time; they have been published openly for years at
antime.kapsi.fi/sega, which is where they were read.

## The BIOS

BeamRacer has no Saturn BIOS of its own and the core runs only the user's file (512 KB). These are the images the firmware
catalogue knows, all 524288 bytes, from [DAT] (names, sizes and hashes only):

| File | CRC32 | SHA-1 |
|---|---|---|
| sega_101.bin | 224B752C | df94c5b4d47eb3cc404d88b33a8fda237eaf4720 |
| mpr-17933.bin | 4AFCF0FA | faa8ea183a6d7bbe5d4e03bb1332519800d3fbc3 |
| sega_100.bin (also saturn_bios.bin) | 2ABA43C2 | 2b8cb4f87580683eb4d760e4ed210813d667f0a2 |
| sega_100a.bin | F90F0089 | 3bb41feb82838ab9a35601ac666de5aacfd17a58 |
| sega1003.bin | B3C63C25 | 7b23b53d62de0f29a23e423d0fe751dfb469c2fa |
| mpr-18100.bin | 3408DBF4 | 8a22710e09ce75f39625894366cafe503ed1942d |
| hisaturn.bin | 721E1B60 | 49d8493008fa715ca0c94d99817a5439d6f2c796 |
| vsaturn.bin | E4D61811 | 4154e11959f3d5639b11d7902b3a393a99fb5776 |

[DAT] gives no region for them. Which BIOS is Japanese and which is American or European is not recorded here (unverified).

## Simplifications (all unverified against hardware)

- **Instruction fetch and the cache.** Sh2Core keeps memory coherent: the SH-2's cache is modelled for its address and
  data arrays and its timing only, so code that relies on stale cache lines would behave differently.
- **Bus timing.** The SH-2s pay fixed wait states per region (BIOS 8, low work RAM 6, high work RAM 2 states a fetch;
  data accesses as `SaturnBus.CpuBus` gives them); the two SH-2s, the SCU DSP, the SMPC, the CD block and VDP1 are run in
  slices of 32 master states. Bus contention between the SH-2s, the SCU and the VDPs is not modelled.
- **SCU DMA** runs to its end when started and charges the master an estimated time; DSTA always reads idle. Whether the
  master's acceptance of an interrupt clears its IST bit is assumed from [SCU]'s description of the vector fetch.
- **SCU DSP** runs one instruction every two SH-2 states (its 14.3 MHz clock), and D0-bus DMA completes at once.
  [SCU] does not say which bits of the 48-bit ALU MOV ALH reads; the core takes bits 47-32 ([errata](../site/errata.md)).
- **SMPC** command times are estimates (INTBACK's status about 300 microseconds, SYSRES and CKCHG 100 ms, the rest about
  30 microseconds). The bits of OREG10 for inactive signals are assumed.
- **VDP2** draws a line at the H-blank as its registers stand; the VRAM cycle pattern registers are ignored (every access
  succeeds), and a zero coordinate increment is treated as 1.0. Not drawn yet: mosaic, the sprite window, shadow, line
  colour screen, gradation, RBG1, the rotation window and the per-dot rotation coefficient modes beyond the coefficient
  table's basic use.
- **VDP1** draws a command list at once when drawing starts, and reports the end of drawing after an estimated time (200
  states, plus 40 a command, plus 2 a dot). High-speed shrink, pre-clipping and the rotated frame buffer are not modelled.
  Half-transparency averages each component with its low bit dropped.
- **CD block** ([CD]): the commands listed in the core page, at 1500 master states each; the drive reads 75 or 150 sectors a
  second with no seek time; the file system commands, MPEG, put sector and copy / move between partitions beyond the basic
  ones answer as described or are refused. The CD block's interrupt goes to A-bus bit 16 of the SCU (assumed).
- **SCSP**: the DSP (effects) is not run; MIDI is not connected; the EG rates follow [SCSP]'s table only approximately.

## What a BeamRacer BIOS would need

A replacement would have to start both SH-2s, set up the SCU, VDP1, VDP2 and the SMPC as games expect, provide the BIOS
function table games call (the system calls documented in Sega's *System Library* manuals), check and boot a disc (the
CD block's authentication, the IP.BIN loading, the area code check), and run the backup RAM's file functions. It is a
possible later item, not started.

## Backup memory (NesCore/MemoryCards/SaturnBackupMemory.cs, tests only)

From a public reverse-engineering note of the format (unverified against a Saturn): 64-byte blocks inside, 512-byte blocks on
a cartridge, "BackUpRam Format" filling the first block; a save's first block tagged 80000000h with its 11-byte name, 10-byte
comment, language, date (minutes since 1980) and size, then its block list (16-bit numbers ending in 0) and its data, the
other blocks tagged 0. The two blocks kept back at the start are an assumption (unverified). The manager offers it only once
the Saturn is in the apps.
