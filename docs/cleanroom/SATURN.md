# Sega Saturn core: clean-room record

This file records how `src/SaturnCore` (the Sega Saturn) is being written: every source used, what was learned and how,
what is simplified or unverified, and what a BeamRacer BIOS would have to provide.

**Rule followed.** No emulator's source code was opened (not Mednafen / Beetle Saturn, Yabause / Kronos / YabaSanshiro,
SSF, MAME, ares, or any other). The core was written from Sega's own hardware manuals and the public sources below. No Saturn
BIOS and no Saturn disc was on the development PC in the first sitting; every unit check of `NesTest saturntest` is a
hand-worked case on a program or a disc image the test builds itself. In the second sitting the user's own BIOS images and
discs were run black-box (`saturntest --part boot`): what the BIOS did was watched only from outside (which CD block
commands it sent and what it read back, which device registers and memory ranges it touched, where the SH-2s' program
counters were, the pictures); no BIOS or game code was disassembled, printed or kept. No public test program was used, and
nothing from a BIOS or a disc is in the repository.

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
| [CDC] | Sega, *System Library User's Manual*, ST-162-062094, its part "CD Communication Interface" (chapters 6-8) | the CD block's file system: the file information table (self, parent, up to 254 files, the file identifiers), change directory, hold file information, the file scope, get file information (the 12 bytes: FAD, size, unit and gap sizes, file number, attribute bits), read file (the filter set up by the block, the partition emptied first, EFLS at the end), abort; the pause when the buffer is full |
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

[DAT] gives no region for them. The user's set (eleven files) names them; hashed in the second sitting (CRC32 and SHA-1 of
each file, nothing else read):

| The user's file | CRC32 | Same as |
|---|---|---|
| Bios Saturn 1.00 (J) | 2ABA43C2 | sega_100.bin |
| Bios Saturn 1.01 (J) | 224B752C | sega_101.bin |
| Sega Saturn BIOS (1.003) (J), and "Sega Saturn BIOS (Oct 12, 1994)" (the same bytes) | B3C63C25 | sega1003.bin |
| Bios Saturn 1.00a (U) | F90F0089 | sega_100a.bin |
| Bios Saturn 1.01a (U), and "Sega Saturn BIOS (EUR)" (the same bytes) | 4AFCF0FA | mpr-17933.bin |
| Bios HI-Saturn 1.01 (J) | 721E1B60 | hisaturn.bin |
| Bios Hi-Saturn 1.02 (J) | 3408DBF4 | mpr-18100.bin |
| Bios V-Saturn 1.01 (J) | E4D61811 | vsaturn.bin |
| Bios GameNavi HiSaturn 1.03 | 6ABFEFEA (SHA-1 8c031bf9908fd0142fdd10a9cdd79389f8a3f2fc) | not in [DAT]: added to the catalogue as hisaturn_gamenavi.bin |

The regions in `SaturnBios.Models` are these file names' (unverified against the consoles). The European file being the
American 1.01a image matches the European console booting American discs (unverified).

## What the BIOS showed (black-box, second sitting)

- **Session information (CD block 03h).** With the single session's start reported as FAD 150, the BIOS read its IP at FAD
  300; reported as 0 it reads at 150. The core answers 0 (the BIOS adds the 2-second lead-in itself; unverified what the
  block really answers: [CDC] describes the library's view only).
- **The boot.** After the disc check (E0h / E1h) the BIOS moves to the root (70h), takes the file scope (72h), reads the IP
  (16 sectors from FAD 150), then starts read file (74h) on file 2 in the background while the Saturn logo shows, gets its
  file information (73h), takes the sectors and runs the game. With file 2 counted from the directory's start and the scope
  answered as 0-based (first 0, all records), the BIOS never started the read; answered as [CDC] says (the first file held
  is 2, self and parent not counted) it does.
- **Buffer full.** The first file of some games is bigger than the 200-sector buffer: the drive has to wait on the sector
  until the host frees one ([CDC] 6.2.2), not drop it.
- **Clock change.** After CKCHG352 the BIOS waits for the NMI pin to read high in the SH-2's ICR (NMIL); the SMPC's NMI is
  a pulse, so NMIL reads 1.
- **The slave.** The BIOS's reset code tells the slave from the master by BCR1's MASTER bit (the MD5 pin): with it reading
  0 on both, the slave ran the master's boot (the Saturn logo again) after SSHON.
- **The clock.** With the SMPC's clock unset (OREG0 STE clear) every BIOS opens its settings (the language, then the
  clock); with it set it goes to the Saturn logo and the CD player.
- **End of a file.** EFLS is raised when the read file ends (the end of the file, or abort 75h). Raised also at file
  information (73h) or the file scope (72h), Area 51 took the read as ended after the first 200 sectors.
- **The slave's interrupts.** With the V-blank-in and H-blank-in also on the slave's interrupt lines (an assumption of the
  first sitting), the slave of Area 51, Astal and Battle Arena Toshinden Remix stayed in the BIOS with its interrupt mask
  raised and the game waited for it; without them the slave runs the game's code. ST-202 (4.4) says the boot ROM enables only
  the FRT input capture interrupt on the slave, so the core gives the slave no blank interrupts.
- **TVSTAT ODD.** [VDP2] says the field flag is "always 1" in the non-interlace mode; the core read 0 there, and
  Battle Arena Toshinden Remix polled it without end early in its start. It reads 1 now.
- **VRAM cycle patterns.** Mega Man X4 shows its 16M-colour movie on NBG0 with NBG1-3 also turned on (BGON) at a higher
  priority but given no slot in the cycle pattern registers; drawn anyway they covered the movie with stripes. [VDP2] has a
  screen read its VRAM only in the cycles the patterns give it, so the core draws a normal screen only when some slot names
  its pattern name or character data (timing within the patterns not modelled; all-zero patterns, as at power on, give
  every screen access: unverified).
- **Backup RAM.** An all-zero backup RAM is not formatted by the BIOS on the way to a disc: Mega Man 8, Mega Man X3 / X4,
  Road Rash, Sonic R, Quake and Gals Panic SS stop at their "system memory is not ready" screens. The core gives an empty
  backup RAM the format header at load (the format is in the backup memory section below, unverified).

## What the games showed (third sitting)

- **INTBACK time over.** The House of the Dead, Sonic Jam and Wipeout 2097 issue INTBACK with the status and the pads
  (IREG0 01h, IREG1 08h), take the status, never send the continue request, then wait for SF to read 0 before the next
  command. [SMPC] (section 3, "Termination Conditions for INTBACK Command that Acquires Peripheral Data") ends such a command
  when the data is not collected "by V-BLANK-IN (time over)". With SF held until a continue or break the three games waited
  on a black screen; with the command ended at V-blank-in they reach their titles.
- **VDP1 manual change.** SimCity 2000 and Quake set erase and change (TVMR VBE 1, FBCR FCM and FCT 1) just after the
  V-blank-in interrupt, clear VBE after V-blank-out, start drawing in the next field and wait for EDSR's CEF; Alone in the
  Dark does the same with the manual change (VBE 0). With every frame change at V-blank-in the change came a field early and
  cleared CEF while the game waited. [VDP1] has erase and change erase during the V-blank and "at the end of V-blank,
  erase/write is interrupted and the frame is changed", the manual change made "in the next specified field", and FBCR's FCM /
  FCT "updated at the time of a field change". The core makes the manual changes as V-blank ends, before the V-blank-out
  interrupt, and keeps the 1-cycle mode and manual erase at V-blank-in: with the 1-cycle mode also moved, Battle Arena
  Toshinden Remix and URA stayed on a black screen. The split is what these games showed (unverified against hardware).
- **SR's PDL.** Quake reads the pads by INTBACK of the pads only and left its backup question unanswered whatever was
  pressed while SR read 80h. [SMPC] figure 3.13 has bit 7 always 1 and PDL (bit 6) 1 for the first peripheral data; with
  SR C0h the game takes the pads and Start answers the question.
- **SH-2 direct mode pads.** Alone in the Dark reads its pad through PDR1 with IOSEL set (SH-2 direct mode), driving TH and
  TR; the pad now answers on D0-D3 by the TH / TR selection (the order from public descriptions of the pad, unverified). With
  this change alone it stayed black; it reaches its title once the manual change above moved.
- **Open.** Astal: after the SMPC's interrupt both SH-2s poll work RAM (the master a word the slave should write, the slave
  two words), no interrupt or I/O on either; the cause is not found. Lunar 2 (both discs): after reading its first files it
  plays 20 sectors at FAD 1014Ah into a range filter, the drive reads them and pauses, and the game then only asks for the
  status each frame with the display blank; the cause is not found.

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
- **CD block** ([CD], [CDC]): the file system reads the directory straight from the disc (no work selector or buffer sector
  used, no time taken) and keeps only the directory's place in a save state; file numbers are the directory's records from 0
  ("." 0, ".." 1). The commands listed in the core page, at 1500 master states each; the drive reads 75 or 150 sectors a
  second with no seek time; the file system commands, MPEG, put sector and copy / move between partitions beyond the basic
  ones answer as described or are refused. The CD block's interrupt goes to A-bus bit 16 of the SCU (assumed).
- **SCSP**: the DSP (effects) is not run; MIDI is not connected; the EG rates follow [SCSP]'s table only approximately.

## What a BeamRacer BIOS would need

A replacement would have to start both SH-2s, set up the SCU, VDP1, VDP2 and the SMPC as games expect, provide the BIOS
function table games call (the system calls documented in Sega's *System Library* manuals), check and boot a disc (the
CD block's authentication, the IP.BIN loading, the area code check), and run the backup RAM's file functions. It is a
possible later item, not started.

## Backup memory (NesCore/MemoryCards/SaturnBackupMemory.cs)

From a public reverse-engineering note of the format (unverified against a Saturn): 64-byte blocks inside, 512-byte blocks on
a cartridge, "BackUpRam Format" filling the first block; a save's first block tagged 80000000h with its 11-byte name, 10-byte
comment, language, date (minutes since 1980) and size, then its block list (16-bit numbers ending in 0) and its data, the
other blocks tagged 0. The two blocks kept back at the start are an assumption (unverified). The manager offers it now that
the Saturn is in the apps.
