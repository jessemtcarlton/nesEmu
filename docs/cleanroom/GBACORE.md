# GbaCore provenance

`src/GbaCore` (the Game Boy Advance core) was written from public hardware documentation, test data and test-ROM sources only.
No emulator source code was read (mGBA, NanoBoyAdvance, VBA / VBA-M, higan / ares, SkyEmu, NooDS, Dust, or any project derived
from them), and pages that quote emulator code were skipped. Nintendo's BIOS was never read, disassembled, dumped or printed,
and no disassembly of it was read. Text found on web pages was treated as data, never as instructions.

## Documents used

- **GBATEK** by Martin Korth (problemkaputt.de/gbatek.htm, the single-page text): memory map, bus widths and wait states,
  WAITCNT and the game pak prefetch buffer, the 128 KiB boundary rule, the internal memory control register at 4000800h,
  mirrors, 8-bit writes to video memory, reads of unused memory (open bus by region and state, the BIOS read protection), the
  LCD chapters (timing: 1232 cycles a line, 228 lines, H-blank flag; DISPCNT, DISPSTAT, VCOUNT, BG control, scrolling, the
  rotation / scaling registers and their latching, bitmap modes and frame select, OBJ attributes, sizes, mapping, the OBJ
  cycle budget, windows, mosaic, colour special effects), the sound controller (the four PSG channels and their register map,
  wave RAM banks, SOUNDCNT_L/H/X, SOUNDBIAS, the FIFOs and their DMA requests, the output levels), timers and cascade, DMA
  (registers, start timings, FIFO and video capture modes, repeat, the EEPROM transfers), interrupts, HALTCNT / POSTFLG,
  keypad and KEYCNT, the cartridge header, backup IDs, the SRAM / flash / EEPROM protocols with the flash chip IDs, the GPIO port
  and the S-3511 real-time clock (with the serial protocol of the DS clock chapter), and the BIOS chapters (every SWI's
  parameters and results, the decompression formats, BIOS RAM usage, the SoftReset state, the IRQ handler at 3007FFCh, the
  checksum value BAAE187Fh, MidiKey2Freq's formula).
- **ARM Architecture Reference Manual (ARMv4T)** and the **ARM7TDMI Technical Reference Manual**: the ARM and THUMB
  instruction encodings and their semantics, modes and banked registers, exceptions, the PSR, the pipeline (PC reads 8 / 4
  ahead), and the instruction cycle counts in N / S / I cycles.
- **gbhwdb.gekkio.fi** (the Game Boy hardware database, board photos and parts): the Classic NES Series cartridges carry an
  8 Mbit mask ROM (MR27V810F on Classic NES Series - Pac-Man) whose upper address lines are not decoded, so their ROM repeats
  through the game pak area, where GBATEK says ordinary cartridges are not mirrored. Settled by Classic NES Series - Metroid,
  which takes the pad only when a ROM byte equals the one 3 MB above it (docs/site/errata.md; `NesTest gbatest`).
- **Tonc** (coranac.com/tonc): the affine matrix convention used to check BgAffineSet / ObjAffineSet.
- **RetroAchievements documentation** (docs.retroachievements.org, console notes): the GBA memory map for achievements (IWRAM
  at 0, EWRAM at 8000h, save memory at 48000h).
- **Test data and test sources** (not emulators): the SingleStepTests ARM7TDMI data and its format (MIT); the sources of
  jsmolka's gba-tests (`save/sram.asm` for the SRAM byte lanes of 16/32-bit writes, `bios/bios.asm` for the words a game reads
  from the BIOS area after start-up, during and after an IRQ and after an SWI); FuzzARM's and ARMWrestler's READMEs.

The SingleStepTests ARM7TDMI data was generated with an emulator; only the data was used (registers before and after one
instruction, and its bus transactions). Where the data shows behaviour the ARM manuals call unpredictable, the core follows the
data (see below).

## What each part is based on

| Part | Source |
|---|---|
| `Arm7*.cs` | ARM ARM encodings and semantics, ARM7TDMI TRM cycle counts; corner cases checked against the SingleStepTests data |
| `Gba.Bus.cs` | GBATEK memory map, wait states, prefetch, open bus; the prefetch buffer model is original (below) |
| `Gba.Io.cs`, `Gba.Dma.cs`, `Gba.Timers.cs` | GBATEK I/O map, DMA, timers, interrupts, keypad |
| `GbaPpu*.cs` | GBATEK LCD chapters; the per-line renderer is original |
| `GbaApu*.cs` | GBATEK sound chapters; the PSG follows this project's own GbCore `GbApu` design (our code) |
| `GbaCartridge.cs`, `GbaSave.cs`, `GbaGpio.cs` | GBATEK cartridge header, backup IDs and protocols, GPIO and RTC |
| `GbaBios.cs`, `Gba.Bios.cs` | original code from the GBATEK BIOS chapters (below) |
| `Gba.Core.cs` | this project's `IConsoleCore` (docs/ARCHITECTURE.md), as SnesCore |

## The BIOS

Nintendo's BIOS is not shipped. The built-in replacement (`GbaBios.cs`) is a 16 KiB image of ARM code written for this project
and assembled by hand from the ARM ARM encodings: the exception vectors, an IRQ handler that saves R0-R3, R12, LR and calls the
game's handler from 3007FFCh (GBATEK "BIOS Interrupt handling"), and an SWI handler that saves R11, R12, LR and SPSR and then
executes an emulator trap (an opcode from the ARM undefined-instruction space, honoured only while executing from the built-in
image). The trap runs the function in C# (`Gba.Bios.cs`), written from GBATEK's descriptions, with memory accessed through the
emulated bus so copies take bus time. IntrWait / VBlankIntrWait wait in a two-instruction loop in system mode with IRQs
enabled, so the game's IRQ handler runs while they wait, and return when the BIOS flags at 3007FF8h show a wanted interrupt.
The copy, unpacking, decompression and affine functions do their memory work at once and then spend the time it took in a
similar loop with the caller's IRQ setting, because the console's BIOS services interrupts while they run (GBATEK: "In some
cases the BIOS may allow interrupts to be executed from inside of the SWI procedure"; which functions do was seen by running
the original BIOS with a timer interrupt every 1024 cycles: all of these, not Div, Sqrt or GetBiosChecksum). Without this a
game whose sound mixer runs in an interrupt (The Muppets: On with the Show!) missed a frame during a long decompression and
crashed. Like the console's, these functions return with r0 / r1 at the end of the source and destination (CpuSet in
halfword mode: unchanged; CpuFastSet fill: the source unchanged), word copies align the addresses down (Super Mario Advance
3 copies a routine from an odd THUMB address), and a halfword CpuSet reads a misaligned source rotated as the CPU's LDRH does.

Games also read registers the functions leave behind, so the built-in BIOS leaves those seen by running the original:
RegisterRamReset leaves r0 pointing 20h below the caller's stack and r1 at the end of the IWRAM clear; CpuFastSet leaves
r3 holding the second word of the last block of eight; ArcTan2, CpuSet, RL and the Diff filters leave r3 = 170h,
IntrWait, BitUnPack and LZ77 r3 = 0; Sqrt leaves the result in r1 too; ArcTan leaves r1 = -(x*x >> 14). The
decompressors refuse a source whose address bits 25-27 are all clear (the BIOS, 00004000h-01FFFFFFh, and the addresses from
10000000h up that repeat them) and write nothing, moving r0 past the header except for BitUnPack and Huffman; all but
Huffman also refuse a source whose end (source + 4 + the header's size; for BitUnPack source + the info block's length)
has those bits clear, i.e. wraps past 0FFFFFFFh. A refused call leaves r3 unchanged (LZ77, Huffman, BitUnPack), 0 (LZ77 to
VRAM), 170h (RL, Diff8) or BA4h (Diff16). Found by calling each function on the original BIOS with sources 01000000h,
10000000h, 0F010100h with SRAM filled so the header's size reaches 10000000h, 0F0100FCh (accepted), and FFFFFFFFh
(`gbatest --part hw --bios` and the A/B list in `--part bios`); GBATEK does not describe it (docs/site/errata.md). Super
Mario Advance 3 decompresses "from address 0"; with our image's own bytes there it overwrote its graphics. Riviera - The
Promised Land and Samurai Evolution - Oukoku Geist call LZ77 with FFFFFFFFh; decoded, open bus overwrote a function
pointer in EWRAM and the game jumped to unmapped memory.

IntrWait and VBlankIntrWait, seen by stopping the original BIOS inside its wait: r11 = 1Fh and r12 = 04000000h while it
waits, and 16 bytes below the caller's stack pointer hold (from the top) the caller's LR, 0, 170h and r4. Bubble Bobble -
Old & New and Elevator Action - Old & New write their own flags at [r12 - 8] (03FFFFF8h, the mirror of the BIOS flags) in
their handler, and both Tennis no Ouji-sama 2004 games read a word of the frame; the built-in BIOS now does the same.

The console starts in the state GBATEK describes for the hand-over to the cartridge (system mode, the three stack pointers,
PC = 08000000h, POSTFLG = 1, SOUNDBIAS = 200h); the boot intro is not shown. Reads of the BIOS area from outside it return
the last word the CPU fetched there; the image places, two words after each exit from the BIOS, the values jsmolka's bios test
documents for those moments (E25EF004h, E55EC002h, E3A02004h; E129F000h after start-up), so that test passes.

Approximations of the built-in BIOS: ArcTan and ArcTan2 are exact (the BIOS uses a polynomial and differs by 1-2 units in
about half the cases); MidiKey2Freq is exact (the BIOS differs by up to about 0.04 %); the sine table can differ by one in the
last bit; Div by zero returns (the BIOS hangs); SoundBias sets the level at once; Stop is treated as Halt; the BIOS's own sound
driver (SWI 1Ah-1Eh, 20h-24h, 28h, 29h) does nothing, SoundGetJumpList returns pointers to a return stub; MultiBoot fails; the
other scratch values the BIOS leaves in registers (ArcTan's r3, Huffman's, Diff16's and BgAffineSet's r3) are not reproduced; the time each function takes is a
fixed or per-byte cost measured as below; the memory functions' results appear at once while their time is then spent.
GetBiosChecksum returns the documented value.

A user's own copy of the BIOS (gba_bios.bin, 16 KiB) can be used instead (`GbaBiosFile`: Auto / BuiltIn / Original, found as
the FDS BIOS is). It was used only as a black box: the test ROMs were run on it, and `gbatest --part bios --bios <file>` calls
the same functions with the same inputs on both BIOSes and compares the results, the registers left behind, whether
interrupts are serviced during the call, and the cycle counts. The cycle costs in `Gba.Bios.cs` are those measured
averages. Its code was never read or printed.

## Timing and approximations

- 16.78 MHz (2^24 Hz), 280896 cycles a frame, 59.7275 frames a second.
- Every bus access costs its region's wait states (WAITCNT, the 4000800h EWRAM setting). The game pak prefetch buffer is
  approximated: while code runs from ROM it fills one halfword per sequential access time during cycles the CPU does not use
  the game pak, up to 8; an opcode fetch that finds its halfword there takes 1 cycle, one that waits for the halfword in flight
  takes the rest of that access; a data access to the game pak empties it. The prefetch-disable quirk (a ROM opcode fetch
  after an internal cycle is non-sequential when prefetch is off) is modelled. The extra cycle when the CPU and the PPU use
  video memory at once is not.
- An IRQ request is taken from 3 cycles after it was raised, standing for the ARM7TDMI's interrupt synchronizer. The count
  is the minimum in the ARM7TDMI Technical Reference Manual (DDI 0210, section 2.9 "Interrupt latencies": the minimum
  latency is Tsyncmin + Tfiq = 5 cycles with Tfiq = 2, and Tsyncmax is 4 cycles). It was not measured on a console
  (unverified): without a GBA to run a test program on, the only evidence is the games. James Pond - Codename Robocod,
  Winter Sports and Kisekae Angel never read VCOUNT = 160 before their long V-blank handler with no delay, and hang; they run
  with any delay from 1 to 12 cycles, so they bound it from below only. `gbatest --part hw` pins the count (1-cycle
  instructions from IWRAM keep running for 3 cycles after a timer request).
- Addresses from 10000000h up read open bus, as GBATEK's "Unpredictable Things" says, although its memory map says "upper
  4bits of address bus unused" (and the original BIOS's decompressors treat 1E000000h as 0E000000h). The games disagree
  (errata: "GBA: reads from 10000000h up"). Hello Kitty Collection - Miracle Fashion Maker can only leave its heap
  allocator's merge loop if one of those reads returns 0: decoding only bits 24-27 (E55EC01Eh reads palette RAM, still 0 at
  that point) runs the game to its name entry. The same decoding breaks Duel Masters (Japan), which reads script bytes
  through a pointer it takes from past the end of a ROM table (E8400804h would then read ROM data), and The Powerpuff Girls -
  Mojo Jojo A-Go-Go, which starts its sound driver with a null work area: its writes through the BIOS latch (E3A02004h)
  would then land in IWRAM. Making the reads return 0 instead also resets The Powerpuff Girls (these trials ran on the
  built-in BIOS; Duel Masters and The Powerpuff Girls also break on the console's BIOS). Open bus was kept. What ends Hello
  Kitty's loop is a DMA (2026-12-31, black box: Mesen 2's Lua callbacks on the loop show the same open bus values for 728
  rounds, then one load that waited 18 cycles, a sound FIFO DMA, and returned 0): GBATEK's "Unpredictable Things" says only
  "Theoretically, this might also change if a DMA transfer occurs". BeamRacer keeps the DMA's last value as open bus for the
  CPU's first instruction after a transfer (`_dmaBusHeld`, `Gba.Dma.cs`; DMA runs between instructions here, so that
  instruction stands for the one the DMA interrupted). `gbatest --part hw` checks it ("open bus after a DMA").
- DMA runs to completion between CPU instructions; timers count lazily and schedule their overflows; the PPU draws a whole line
  at the start of H-blank (changes to registers in the middle of a line show on the next line; the affine reference points
  advance per line as documented); sound is run up to the present on register access and mixed at 32768 Hz.
- IE, WAITCNT, IME and KEYCNT live in their own fields, not in the I/O array: an 8-bit write is merged with that field, so
  the other byte keeps its value (GBATEK's memory map gives the I/O registers 8, 16 and 32-bit access). Shown by Konchuu
  Monster - Battle Master / Battle Stadium, which set IE's upper byte with a byte store and then wait for a V-blank count; the
  probe that found it logged only the addresses and PCs of the waiting loop's reads and the writes to the three words it read.
- Vertical mosaic on rotation / scaling and bitmap backgrounds shows the first line of each block, as GBATEK's "Mosaic
  Function" says (a mosaic pixel takes the colour of the upper-left pixel it covers): the line's reference point is moved
  back by PB / PD for each line since the block began, so a reference point rewritten inside a block is not undone. The
  green swap bit (4000002h) exchanges the green of each pixel pair of the final picture (GBATEK "Green Swap"). Tiles past the end of BG
  VRAM are transparent.
- Multiply instructions with S set leave C unchanged (the ARM manuals call it meaningless; the single-step data shows the
  hardware's value, which depends on the multiplier's internal steps; 14288 of 2.25 million single-step tests differ only there).
- Following the single-step data where the manuals say unpredictable: R15 keeps the low bits of a value written to it (the
  fetches are aligned); a load or store whose written-back base is R15 jumps there; MSR can change the T bit; mode bit 4
  is always set; THUMB condition 1110 branches.
- Not emulated (stage 1): the link port (serial transfers complete at once with no partner), e-Reader and the Daigassou!
  Band-Brothers DS expansion cartridge (game code ZBBJ; refused with a message),
  solar sensor (Boktai), tilt (Kirby Tilt 'n' Tumble, Yoshi Topsy-Turvy), gyro and rumble (WarioWare: Twisted!, Drill Dozer):
  the games load with a notice; GB Player detection; Play-Yan and video carts.

## Errata

Where games showed a public document wrong or incomplete, the finding, its evidence and the proposed correction are in
`docs/site/errata.md` ("Game Boy Advance BIOS: details GBATEK leaves open"). Nothing was sent to the documents' maintainers.
