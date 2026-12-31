# FM Towns core

The FM Towns core runs Fujitsu's FM Towns (the original Model 1 / 2 class: an 80386DX at 16 MHz with an 80387, 512 KB of
VRAM, 128 KB of sprite RAM) on the user's own ROMs. Two projects make it:

- `src/X86Core`: the 80386 and 80387 (`X86Core.Cpu386`, `Fpu387`), usable by any future x86 machine.
- `src/FmTownsCore`: the board (`FmTownsCore.Towns`, partial files by topic) and its `IConsoleCore` side (`FmTowns.cs`).

Both were written clean-room; the sources and what was learned by running the original firmware are in
[FMTOWNS.md](../../cleanroom/FMTOWNS.md).

**Status: partial.** The original boot ROMs start, boot floppies (MS-DOS 6.2 reaches its prompt and runs commands) and boot
CD games from the disc to their title screens and into play, with CD-DA: 7 of the 9 discs at hand start (the other two have
no boot sector, see the compatibility list). The CD drive's unpublished protocol was worked out black-box. BeamRacer has no
boot ROM of its own for the machine yet.

![FM Towns core: the 80386 and original ROMs on the Towns memory map and I/O ports, with RAM, video, sound (YM2612, RF5C68), system chips, CD-ROM drive, floppy and input](../img/diagrams/core-fmtowns.png)

Diagram source: [`diagrams/core-fmtowns.txt`](../diagrams/core-fmtowns.txt); the code it was drawn from is listed under the picture.

## At a glance

| | |
|---|---|
| CPU | 80386DX at 16 MHz (`Towns.CpuClock`) with an 80387 |
| RAM | 6 MB (`Towns.RamSize`: the largest original configuration) |
| Frame | the CRTC's own: lines of (HST + 1) dots at the selected dot clock, (VST + 1) / 2 lines (`Towns.UpdateTiming`); the apps pace at 59.94 Hz |
| Picture | 640 x 400 or 640 x 480 (and the 320-dot modes drawn doubled); two layers or one, sprites on layer 1 |
| Sound | YM2612 (MdCore's) at 8 MHz / 144, RF5C68 PCM at 8 MHz / 384, CD-DA at 44.1 kHz; stereo |
| Media | CD: `.cue`, `.ccd` + `.img`, `.iso` (the shared CD layer); floppy: `.d88`, `.d77`, `.hdm`, `.xdf`, raw 2HD / 1.44 MB / 720 KB by size |
| Input | two Towns pads (A, B, Run, Select), the mouse in pad port 2, the JIS keyboard |
| Saves | CMOS (2 KB) and learning RAM (8 KB) as the battery file; floppy writes to overlay files (docs/MEDIA.md) |

## The CPU

`Cpu386` is an interpreter: each instruction is decoded from the code bytes as it runs (prefixes, ModRM / SIB, the operand and
address size), executed, and charged its clocks from Intel's published 386 timings. Instruction fetch reads from a direct window
on the current code page (`Cpu386.Memory.cs`); there is no decoded-instruction cache and no JIT. On the desktop a frame of
MS-DOS takes about 2.5-4.3 ms against the 16.7 ms of real time; Android's speed has not been measured. A decode cache (the
prefixes, opcode and ModR/M of each instruction start, keyed by its bytes and CS's D bit) was built and measured in December
2026: exact, but 0.90-0.95x the plain interpreter's frame rate, because the CPU is only 26-58% of a frame and its decode from the
fetch window is already cheap, so it was not adopted ([feasibility](../feasibility.md#decode-caches-in-the-cores-measured)).

- Real mode, protected mode (descriptors, gates, privilege checks, task switches through TSS), virtual-8086 mode, the I/O
  permission bitmap, exceptions with double and triple fault (`Cpu386.Transfer.cs`, `Cpu386.Segments.cs`).
- Paging with a TLB of 256 entries; the board maps RAM, VRAM views and ROMs as pages of byte arrays, and anything else goes to
  the bus (`IX86Bus`).
- The 387 works on doubles with exact 80-bit conversions to and from memory; exceptions are masked only.

**Tests.** `NesTest x86test` runs the SingleStepTests 80386 real-mode suite (941 files, 1,758,699 tests): 1,758,659 pass. The 40
left are the 386EX's on-chip I/O (the test machine's own ports), an IDIV overflow case where the 386EX gives a result instead of
#DE, AAM 0's flags, and partial register state on faulting PUSHA / POPA and string instructions. No public protected-mode, V86
or 387 single-step data exists yet for the 386; those paths are checked by the firmware and MS-DOS running.

## The board

| Part | File | Notes |
|---|---|---|
| Memory map | `Towns.cs` | RAM, C0000h FMR windows or RAM (0404h), F8000h boot ROM or RAM (0480h), VRAM views at 80000000h (two-layer) and 80100000h (one layer), sprite RAM 81000000h, OS / dictionary / font ROMs and learning RAM at C2000000h, system ROM at FFFC0000h |
| Interrupts | `Pic8259.cs` | two 8259As; timer IR0, keyboard IR1, FDC IR6, CD IRQ9, VSYNC IRQ11, sound IRQ13 |
| Timers | `Pit8253.cs` | two 8253s at 307.2 kHz; interval timer II; the 1 MHz free-running counter |
| DMA | `Dmac71071.cs` | uPD71071; the FDC on channel 0, the CD on channel 3 |
| Clock | `Rtc58321.cs` | starts at 1994-01-01 and runs with emulated time (deterministic) |
| Video | `Towns.Video.cs` | CRTC timing and windows, the video output controller, 256 / 16 / 32768-colour layers, the FMR-compatible planes, sprites (1024, 16 x 16, rotation, palettes), rendered once a frame |
| Sound | `Towns.Sound.cs`, `Rf5c68.cs` | mixed and resampled to the host rate; mute and volume registers |
| Floppy | `Fdc8877.cs`, `FloppyDisk.cs` | MB8877A commands with seek / byte timing, two drives |
| CD-ROM | `Towns.Cd.cs` | the commands the firmware and games were seen to send and the replies they accept (see the clean-room record); reads by DMA or by port, one sector per transfer start at 04C6h, one interrupt per status packet; CD-DA playback |
| Keyboard, pads, mouse | `Towns.Input.cs`, `TownsKeyboard.cs` | 2-byte key events at keyboard speed; the pad's Run / Select as Left+Right / Up+Down; the mouse's nibbles on the COM line |

The drive reads discs through BeamRacer's shared CD image layer (`NesCore.Media.CdImage`: `.cue` + track files, `.ccd` +
`.img`, `.iso`; docs/MEDIA.md). A disc is an FM Towns one when its first data sector starts "IPL4" (`RomFiles.DetectCd`), so
a `.cue` opens on the FM Towns by its content; a disc without a boot sector (one started from a Towns OS floppy) is told by
its folder (a "Fujitsu - FM Towns" library folder, or one with "FM Towns" in its name). A `.chd` (the shared layer's CHD reader)
opens at load like an `.iso` and boots with the original ROMs (Nova, Deep, CG Syndicate and Secre in the sweep are `.chd`).
A game's own floppy beside its disc (its user disk, "Title (...)[UserDisk].d88") goes in drive A at the start: some games
wait for it, and some user disks are boot disks that start the game (Wrestle Angels Special's).

`NesTest fmtownsprobe --roms <dir> --disc <image>` is the tool the drive was worked out with: it logs each command, the status
bytes the program reads, the DMA channel at each transfer start, interrupts and faults, and can inject statuses or force 04C0h
bits. `NesTest fmtownssweep <dir> --roms <dir> --json <file>` boots every disc of a folder for 60 s and writes no pictures.

## Firmware

**Original** only: a folder or zip with `fmt_sys.rom` (256 KB), `fmt_dos.rom` (512 KB), `fmt_fnt.rom` (256 KB) and optionally
`fmt_dic.rom` (512 KB) (Emulation > FM Towns > Firmware), or the copies a library scan found by their hashes
(catalog platform `fmtowns`, `TownsRoms.FromLibrary`; From the library, or Automatic when no set is chosen). Without them a game does not start and the message says what is
missing. The clean-room record lists what a BeamRacer replacement must provide.

## Input frame

| Bytes | Content |
|---|---|
| 0, 1 | pads 1 and 2 in the NES pad's order (A, B, Select, Run, Up, Down, Left, Right), so the usual pad bindings apply |
| 4, 5 | mouse movement since the last frame (signed X, Y) |
| 6 | mouse buttons (bit 0 left, bit 1 right); bit 7: the mouse is plugged into pad port 2 |
| 11 | reset / power flags |
| 12-27 | the keyboard: one bit per key code |
| 30, 31 | media commands (floppy and CD swaps) |

## States, rewind, movies, netplay

States are the reflection snapshot of the machine (`FmTowns` and everything below it) with the media bay's state (what is
inserted, the floppies' written sectors). RAM, VRAM and sprite RAM (7 MB) are written after it as 4 KB pages, the all-zero
ones as one bit each (`FmTowns.SavePages`), so a raw state is about 0.4-1 MB; saved files are Brotli-compressed. Rewind keeps
every third frame on the desktop and every fourth on Android, in the shared rewind budget (256 MB / 96 MB of compressed
history, `NesCore.RewindPlan`). The CD reader and the parsed floppies are rebuilt after a load. A
power cycle goes back to the state right after loading. Netplay runs FM Towns games when both sides open the same image
(CD tracks are never sent; a floppy set travels as its first disk); protocol 27 (25 on its branch).

## Achievements

RetroAchievements names a console id for the FM Towns (58, rc_consoles.h) but publishes no hash method for its discs or
floppies, so achievements are off for it (`AchievementSession.SupportsSystem`).

## Viewers

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `FmTowns.Inspect.cs` and `Towns.Inspect.cs` (with `Rf5c68.Inspect.cs` in MdCore): the 1024 sprite patterns, the 1024 sprites, the VRAM layers from their start address (the two-layer interleave as the public register notes give it, unverified on hardware), 18 palettes and the YM2612 and RF5C68 channels. They read the console without side effects, a debug mute changes only what is mixed, and none of it is in the save state; `NesTest inspecttest` checks it, and that the main layer, the sprites and the palettes hold what the core drew.

## Layer switches

View > Layers: layer 0 and layer 1 (with the sprites), either in front (`Towns.View.cs`), at the mix of the two video layers.

## Known gaps

- The CD-ROM commands no game at hand was seen to rely on (sub-channel Q replies, error statuses) are guesses. Two discs with
  no IPL4 boot sector (Deep, Sensual Angels) do not start; whether they start on the machine from a Towns OS floppy is
  (unverified). The boot ROM's status line under its logo shows the wrong glyphs.
- No BeamRacer boot ROM; a `.chd` is not held in the media bay (opened at load only, like an `.iso`).
- No SCSI hard disk, no RS-232C, no printer, no IC memory card; no Marty / Car Marty / Towns II hardware (the 486 models,
  the new PCM, the hi-res modes).
- Keyboard codes checked at MS-DOS's prompt for the main block, cursor keys, Home, PF1 / PF3, CAPS and カタカナ; the other
  keys unverified; no Android on-screen keyboard layout of its own beyond the shared one.
- Android opens a CD from the library folder (its track files beside it) and puts only that disc in the drive: no disc swaps there.
- The 387's exceptions are masked only.
