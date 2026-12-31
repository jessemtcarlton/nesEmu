# Feasibility of heavier systems

[All platforms](index.md) · [How we build cores](how-we-build-cores.md)

This page asks which later consoles BeamRacer could emulate at full speed (60 frames per second), and what limits it: .NET
and C#, our architecture, or the hardware itself. It does not plan any platforms. Platforms that are planned are listed on
the [index](index.md) with status `queued`.

The answers come from stubs and benchmarks in `tools/FeasibilityKernels`, `tools/Feasibility` (desktop) and
`tools/FeasibilityAndroid` (a separate test APK). None of them ship in the apps. They measure:

- **CPU kernels.** Each guest CPU (R3000A, VR4300, R5900, SH-2, SH-4, Gekko, ARM60, Jaguar RISC) has a decoder for its real
  instruction encodings. Each runs on three engines:
  - a decode-per-instruction interpreter;
  - a decode cache (blocks decoded once, then executed from the cache);
  - an IL recompiler (`DynamicMethod` per basic block).

  All three run synthetic programs with an instruction mix modelled on published integer and floating-point profiles. Three
  real BeamRacer cores (Sh2Core, the V810 of VbCore, M68kCore) run the same kind of program. The 68020 and the Nuon have no
  kernel.
- **Scheduler cost.** The R3000A kernel runs in slices, with 1 to 8 stub devices caught up after each slice. Two Sh2Cores
  also run in lockstep.
- **Render kernels.**
  - On the CPU, one thread: N64 RDP-style triangles, PS2 GS-style triangles and sprites, Saturn VDP1 distorted quads and 3DO
    CEL quads.
  - On the GPU: the same work as D3D11 compute shaders on an offscreen device.
- **An MPEG-1 video decode kernel** at 352 x 240, the size of CD-i Digital Video and Video CD.

Every figure on this page is labelled **measured** (on this machine, by these tools) or **estimate** (reasoning or
published figures, not run here). The raw output is in `docs/site/data/feasibility/`:

- `desktop.json` and `desktop-run1.txt` to `desktop-run3.txt`;
- `android-emulator.txt`.

## Summary

| System | Desktop | Android | What decides it |
|---|---|---|---|
| PC Engine CD | yes | yes | Firmware (System Card) and CD timing; CPU cost is trivial |
| Neo Geo CD | yes | yes | Firmware (CD BIOS); CPU cost is trivial |
| 3DO | yes | yes (estimate) | Firmware/OS (the BIOS and Portfolio OS) and documentation of the CEL engine |
| CD-i | yes | yes (estimate) | Firmware/OS (CD-RTOS); MPEG-1 decode costs about 7 % of one desktop core |
| PC-FX | yes | yes (estimate) | Documentation (the HuC6272 "KING" chip and its video decoder) |
| Amiga CD32 | yes (estimate) | borderline (estimate) | Accuracy: chipset DMA timing at colour-clock granularity; Kickstart ROM |
| Jaguar / Jaguar CD | yes | borderline (estimate) | Accuracy: the RISCs, blitter and object processor share the bus |
| PS1 | yes | yes, with a cached interpreter (estimate) | Speed on Android; GTE and GPU accuracy |
| Pippin | yes | borderline (estimate) | Firmware/OS (Mac OS based) and documentation |
| Saturn | borderline (needs a faster SH-2 than Sh2Core) | borderline to no (estimate) | Synchronising two SH-2s, the SCU and the VDPs; documentation |
| N64 | yes for four of seven games measured: cached interpreters, the RDP on its own CPU thread, the RSP vector unit on SSE (64-167 fps headless; GoldenEye 007, Ocarina of Time and Banjo-Kazooie 31-55 fps, held by the RDP thread) | needs recompilers and GPU RDP (estimate) | RDP and RSP accuracy; the RDP's speed per pixel on one thread |
| Dreamcast | yes, with a recompiler | borderline (estimate) | Speed (SH-4 at 200 MHz); the PowerVR2 on the GPU |
| GameCube | no, not with our recompiler design | no | Speed: our IL recompiler runs the Gekko at 0.9x |
| Wii | no | no | Speed: 0.6x |
| PS2 | no, not with our design | no | Speed: the EE alone reaches 1.1x, with nothing left for VU0, VU1, the IOP or the GS |
| Nuon | unknown (not measured) | no (estimate) | Documentation; four VLIW processors |

**The limit is mostly our architecture, then the hardware, and only slightly .NET.** Code emitted through `DynamicMethod`
is compiled by the same JIT as C#. It ran 300 to 1200 million guest instructions per second (MIPS) here. What holds it
back is our design:

- guest registers sit in arrays and are loaded and stored at every block boundary;
- every memory access goes through a page table;
- floating-point and vector work goes through helper calls;
- per-instruction synchronisation (see "Scheduler").

The one real .NET constraint is that the runtime cannot recover from an access violation. That rules out "fastmem", where
the host MMU catches guest accesses outside RAM through fault handlers (estimate, from the runtime's documented behaviour).
Instead, a .NET recompiler must look addresses up or reserve the whole guest space. The heavier systems also need several
processors in step and GPU rendering, which is hardware complexity, not language.

## The machine and the load

- **Desktop:** AMD Ryzen 9 7900X3D (24 logical CPUs), 31 GB, Windows 11, .NET 11.0.1 x64 (CoreCLR with tiered JIT), and an
  AMD Radeon RX 9070 XT for the GPU stubs. The benchmarks ran on one thread at below-normal priority while other agents
  built and tested. The CPU load sampled before the runs was 0 to 8 %, with about 7 to 11 GB of memory free.
  - Each CPU figure is the median of the medians of three process runs (each process takes the median of 7 timed runs);
    the range across the three runs follows in brackets.
  - Recompiler results vary between processes by up to 2x, for example SH-4 752 to 1408 MIPS. Block layout and JIT code
    placement differ from run to run.
- **Android:** the Android emulator, AVD `nes`: Android 15, x86_64, 4 vCPUs, software GPU. It is a virtual machine on the
  same desktop CPU. **Its numbers show what works and roughly what it costs, not phone speed.** They come from one quick run
  (3 timed runs of 0.15 s per kernel).
  - Where the Android verdicts need phone speed, they assume a current phone's big core runs these kernels at a third of
    the desktop rate (estimate, not measured).
  - The command to run it on a phone is under "Running it" below.

## CPU kernels

Each kernel decodes the real instruction encodings of its CPU and counts cycles as its manual describes:

- one cycle per simple instruction;
- branch, multiply and divide latencies, the HI/LO interlock and wait states;
- no cache model.

The programs come from one seeded generator:

- an integer mix (ALU, loads and stores through the bus, branches, calls) modelled on the published SPECint-style
  instruction frequencies in Hennessy and Patterson's *Computer Architecture: A Quantitative Approach*, with about 25 %
  loads, 10 % stores and 15 % branches;
- floating-point and vector variants for the FPU and SIMD CPUs (SH-4 FIPR and FTRV, EE MMI and VU0 macro mode, Gekko
  paired singles).

Before measuring, the selftest checks that the decoders do what the manuals say:

- the three engines must end each kernel's program in the same registers, memory, cycle count and instruction count;
- the SH decoder must match Sh2Core, our 32X core's CPU, on the same program;
- hand-checked instruction sequences must give the right answers.

The selftest passes with 0 failures on the desktop and on Android.

Guest MIPS (millions of instructions per second), measured. The "cycles/s" column is guest megacycles per second at the
kernel's modelled cycles per instruction (CPI), so it can be compared directly with the CPU's clock.

| Kernel (CPU) | Clock to reach | CPI | Interpreter | Decode cache | IL recompiler | Best desktop cycles/s vs clock | Android emulator: interpreter / decode cache / recompiler |
|---|---|---|---|---|---|---|---|
| R3000A (PS1, PS2 IOP) | 33.87 MHz | 1.26 | 33.0 (31-35) | 167 (165-168) | 545 (505-648) | 687 MHz: 20x | 27.9 / 142 / 487 |
| VR4300 (N64) | 93.75 MHz | 1.54 | 30.7 (30-31) | 168 (164-173) | 525 (483-526) | 809 MHz: 8.6x (decode cache 2.8x) | 22.1 / 102 / 765 |
| R5900 (PS2 EE) | 294.9 MHz | 1.04 | 31.8 (12-33) | 155 (48-162) | 311 (298-312) | 323 MHz: 1.1x | 20.6 / 108 / 308 |
| SH-2 (Saturn, 32X) | 2 x 28.64 MHz | 1.12 | 33.5 (28-37) | 193 (179-211) | 750 (730-1049) | 840 MHz: 15x for both | 18.9 / 124 / 189 |
| SH-2, Sh2Core (real core) | | 1.10 | 72 (68-74) | | | 79 MHz: 1.4x for both | 66.0 |
| SH-4 (Dreamcast) | 200 MHz | 1.07 | 34.9 (33-37) | 202 (191-209) | 794 (752-1408) | 850 MHz: 4.2x (decode cache 1.1x) | 33.6 / 128 / 292 |
| Gekko (GameCube; Wii is 729 MHz) | 486 MHz | 1.09 | 31.6 (31-32) | 150 (144-154) | 410 (408-433) | 447 MHz: 0.92x (Wii 0.61x) | 26.2 / 70 / 152 |
| ARM60 (3DO) | 12.5 MHz | 1.81 | 31.9 (31-33) | 136 (132-138) | 404 (389-518) | 731 MHz: 58x | 17.5 / 112 / 102 |
| Jaguar GPU / DSP RISC | 2 x 26.59 MHz | 1.26 | 20.9 (20-29) | 154 (143-157) | 956 (955-1188) | 1205 MHz: 23x for both (decode cache 3.6x) | 17.3 / 107 / 231 |
| V810, VbCore (real core; PC-FX) | 21.48 MHz | 1.83 | 85 (82-92) | | | 156 MHz: 7x | 48.2 |
| 68000, M68kCore (real core; stand-in for the CD-i's 68070 and the CD32's 68EC020) | 15.5 / 14.2 / 12 MHz | 10.0 | 33.7 (33-38) | | | 337 MHz of 68000 cycles: 22x (CD-i) | 20.2 |

What the table shows (measured, unless marked):

- **Interpreters.** The decode-per-instruction interpreter runs 30 to 35 MIPS. It builds micro-operations and then executes
  them, so it is a pessimistic floor. BeamRacer's hand-written interpreters run 2 to 2.5 times faster on similar programs:
  Sh2Core 72 MIPS, the V810 85 MIPS. A decode cache runs 150 to 210 MIPS. The IL recompiler runs 300 to 1200 MIPS.
- **CPU-cheap systems.** For every CPU up to about 40 MHz, even the slowest engine is fast enough with room to spare. That
  covers the 3DO, CD-i, PC-FX, Neo Geo CD, the CD32 (estimate: no 68020 kernel), the Jaguar's 68000 and the PC Engine. For
  these systems the CPU is not the problem.
- **Recompiler payoff.** The recompiler gains least where the work is floating-point or vector: the EE's 128-bit MMI and VU0
  macro operations, and the Gekko's paired singles. Those go through helper methods on `Vector128`, and the recompiler
  reaches only 2 to 3 times the decode cache there. A recompiler that kept vector registers in host registers and emitted
  the SIMD operations inline would do better (estimate).
- **Compile time.** Code generation is cheap: 1 to 12 ms for 50 to 130 blocks on the desktop and 2 to 10 ms on the Android
  emulator. That is 10 to 100 µs per block.
- **Android emulator.** The Android emulator's recompiler figures for the ARM60 (102 MIPS) and the SH-2 (189 MIPS) are
  below its decode cache or far below the desktop. The single quick run was noisy. They are not evidence of a runtime
  difference without a repeat (unverified).
- **Tiered JIT.** Marking the big decoder switches `[MethodImpl(MethodImplOptions.AggressiveOptimization)]` roughly doubled
  the interpreters: decoding one instruction fell from 38 to 52 ns to 16 ns. Tiered compilation had not produced fully
  optimised code for those methods within the benchmark's warm-up. BeamRacer's own cores do not gain: with the attribute on
  the instruction dispatch of the Z80, 68000, SH-2, HuC6280, SM83, 65816, SPC700, ARM7 (ARM and THUMB) and the NES's 6502,
  `NesTest consolebench` (14 games, 3 alternating runs each, desktop, December 2026) was 4 to 22% slower a frame in the
  steady state for 12 of the 14 games (median), and the first 120 frames after start-up were within the runs' noise (-18 to
  +9%); the NES (`NesTest frames`) did not change beyond its noise. The attribute takes a method out of tiered compilation's
  profile-guided tier, which the cores reach within a second of play; the feasibility kernels measured too briefly to get
  there. On Android the attribute would also keep those methods out of the ReadyToRun image, so they would be compiled at
  start-up (.NET's documented behaviour; not measured on a device). The cores do not use it.

### Decode caches in the shipped cores (measured, desktop, December 2026)

BeamRacer's own interpreters already decode through tables keyed by the opcode's value (the 68000's 65,536-entry map, the
ARM7TDMI's 4096-entry ARM table), so their decoding is never stale and costs little. Measured with `NesTest dcachetest`,
which runs each game twice side by side, the plain and the cached interpreter frame by frame in alternating order, and
compares the picture, the sound and the state every frame:

- **68000 code pages (kept).** What the cache removes is the fetch through the console's bus: an interface call and the
  address decoding for every opcode and extension word. The bus hands the CPU 2 KB pages of plain memory (cartridge ROM,
  work RAM, the Sega CD's boot ROM, Word RAM and program RAM) and the CPU reads them directly (`M68k.Code.cs`). The CPU-bound
  `m68ktest --bench` program ran 45.0 -> 56.9 million instructions per second (+26%). Games ran 3.7 to 8.9% faster
  (18,000 frames each: Mega Drive, 7 games, +3.8 to +8.9%; Sega CD, 7 discs, +3.7 to +8.2%), with every frame identical. The
  rest of a Mega Drive frame is video and sound: a profile of Sonic The Hedgehog 2 put the VDP's line renderer at 45 to 50%,
  the sound chips at 19%, the Z80 at 11% and the 68000 at 20 to 25%.
- **ARM7TDMI decoded dispatch (tried, not kept).** An ARM table with the data-processing operations split by opcode and a
  1024-entry THUMB table measured within the noise on CPU-bound loops (ARM 42.6 -> 45.8 MIPS, while the unchanged THUMB
  path moved by as much, 56.2 -> 60.9), and 0 to 2% slower in all 7 GBA games (18,000 frames each, every frame identical).
  An ARM7TDMI instruction's cost is mostly its fetch and the wait states and prefetch buffer the bus works out for it, which a
  decode cache does not remove; and the PPU's line renderer is 57 to 72% of a GBA frame (Golden Sun, Mario Kart: Super
  Circuit), the CPU 20 to 33%.
- **Android.** Not measured on the Android emulator for these cores (unverified): the gain should be of the same order,
  since the work removed (interface calls and address decoding) is the same on ARM64 (estimate).

For both consoles a faster picture would gain more than a faster CPU.

#### The V810 and the 386 (tried, not kept)

The PS1's R3000A runs from a decode cache (Ps1Core: one operation number kept beside each instruction word). In December 2026
the same was tried on two more of BeamRacer's own CPUs, the V810 (VbCore) and the 386 (X86Core, the FM Towns), and measured
against their plain interpreters: desktop, headless, one thread, below-normal priority on a machine shared with other work;
each figure is the median of 30 paired rounds of 100 frames, the two runs of a game taken in turn. The experiment's code and its
own version of the test command were not merged (the `dcachetest` in NesTest is the 68000's).

| CPU | What the cache kept | Frame rate with the cache, against without | Measured on |
|---|---|---|---|
| V810 | Each instruction in ROM or WRAM (32 K slots by address, keyed by the instruction's bits): its bits and its immediate, already extended | 0.85-0.90x | 6 Virtual Boy games |
| 386 | Each instruction start in the fetch window (4 K slots by linear address, keyed by its bytes and CS's D bit): the prefixes, the opcode, ModR/M's fields and the effective address as a recipe of registers, shifts and displacement | 0.90-0.95x, with 98.6-100% of instruction starts found in the cache | 4 FM Towns discs |

Both caches were exact. Each game ran twice in lockstep, once with the cache and once without, and every frame's picture and
sound and every 30th frame's state were equal over 3000 frames, on 6 Virtual Boy games and 6 FM Towns discs (two of the discs
ended on the same picture and state, so they had not left the boot ROM; why was not looked into). Synthetic checks
covered self-modifying code on both CPUs, a fault inside a cached 386 instruction, and the 386 going from real mode to 16-bit and
32-bit protected mode with paging off and then on. The SingleStepTests 386 suite passed the same 1,758,659 of 1,758,699 tests
with the cache, without it, and with each test run twice so that the second run can find its instruction in the cache (that the
second run did find it was not checked separately: unverified). Both were slower, so neither is in the cores:

- **The decode is already cheap.** The V810's is a shift and a switch, and loading and checking a table entry costs more. Reading
  both halfwords of an instruction straight from ROM or WRAM, with no table, measured 0.86 to 1.08x depending on how the JIT laid
  out the code: no reliable gain either. The 386 already fetches from a window on the current code page, so its prefixes and
  ModR/M are a few array reads and a switch.
- **The CPU is not most of the frame.** The V810 took about 53 to 77% of a Virtual Boy frame (4 games). The 386 took 26 to 58% of an FM Towns
  frame (3 discs); the rest is the video, the sound and the catch-up of the other chips every 64 clocks. Where the 386's own time goes was
  not profiled per method. Its operand accesses (segment checks, the TLB, the physical page map, the debugger and Lua hook tests)
  are the likely part (estimate).
- **For scale.** Without the cache the desktop ran Virtual Boy games at 190 to 500 frames a second (real time is 50.27) and FM
  Towns discs at 130 to 380 (real time is 60), varying with the machine's load. Android was not measured (unverified).

## Scheduler

The R3000A kernel runs in slices: one instruction, 64 cycles, 1000 cycles, or one PS1 scanline (2148 cycles). After each
slice, 1, 4 or 8 stub devices are caught up. Each catch-up is a call, time arithmetic and an occasional event, as our timers
and video units do. Results are measured, as a percentage of the unsynchronised speed, desktop. Runs 1 and 2 were taken at
different moments of load.

| Slice | Interpreter, 1 / 4 / 8 devices | IL recompiler, 1 / 4 / 8 devices |
|---|---|---|
| Per instruction | 66-72 / 44-65 / 22-53 % | **3-8 %** (11-26 MIPS) |
| 64 cycles | 97-103 / 79-101 / 60-88 % | 69-125 % |
| 1000 cycles | 56-105 % | 99-143 % |
| Scanline | 96-105 / 86-105 / 58-103 % | 62-147 % |

Two Sh2Cores in lockstep (the Saturn), measured, desktop, over 2 runs:

| Slice | Speed | Share of unsynchronised |
|---|---|---|
| 1000 cycles | 69-72 MIPS | 95-116 % |
| 64 cycles | 65-69 MIPS | 90-111 % |
| 16 cycles | 56-61 MIPS | 78-98 % |
| 4 cycles | 50-53 MIPS | 73-81 % |
| 1 cycle | 39-42 MIPS | 58-63 % |

The same measurement on 2026-12-30, one run each, before and after Sh2Core's mapped instruction fetch (a flat decode table
and instruction fetch straight from the RAM and ROM a machine maps, `Sh2.MapFetch`; the Saturn core's first step). The
machine was busy with other work, so the numbers are noisy:

| Slice | Before | After |
|---|---|---|
| 100000 cycles | 83.5 MIPS | 78.4 MIPS |
| 1000 cycles | 76.5 MIPS | 84.2 MIPS |
| 64 cycles | 85.5 MIPS | 85.7 MIPS |
| 16 cycles | 70.0 MIPS | 67.2 MIPS |
| 4 cycles | 51.5 MIPS | 62.3 MIPS |
| 1 cycle | 42.6 MIPS | 55.9 MIPS |

A scratch benchmark of two Sh2Cores alone (no other device) ran 89-92 MIPS unsynchronised and 56-59 MIPS in 1-cycle
lockstep after the change. The gain is about 8 % unsynchronised and about 30 % in 1-cycle lockstep; two SH-2s at
28.6 MHz need about 2 x 25 MIPS, so the interpreter is enough for the CPUs alone, and block caching would be the next
step if the rest of the machine leaves too little time.

- **Per-instruction synchronisation cancels a recompiler.** A block of one instruction costs a dispatch and a delegate
  call, and the recompiler falls to 11 to 26 MIPS, below the interpreter. A recompiler needs slices of at least about 64
  cycles. Chips that must see the CPU at an exact cycle then need their next event predicted, so that the CPU runs exactly
  up to it.
- **Interpreters tolerate fine sync**, but per-instruction catch-up of 8 devices costs them half or more.
- **Ratios above 100 % are noise** from other work on the machine.

## Render kernels

CPU: one thread, measured, in millions of pixels per second. Triangles count the pixels they cover. Quads count every
pixel written.

| Kernel | Desktop | Android emulator | What it does per pixel |
|---|---|---|---|
| N64 RDP-style triangles, 320 x 240, 3000 x ~60 px | 32.0 (28-41) | 25.6 | Perspective-correct, bilinear RGBA5551 texture, shade modulate, alpha blend, 16-bit Z |
| PS2 GS-style triangles, 640 x 448, 10000 x ~100 px | 43.5 (39-48) | 37.0 | Perspective-correct, point-sampled 32-bit texture, modulate, alpha blend, 24-bit Z |
| PS2 GS-style sprites, 2000 x 32 x 32 | 245-257 | 171 | Textured, alpha blended, axis aligned |
| Saturn VDP1-style distorted quads, 1500 x ~32 x 32 | 229-265 | 154 | Drawn as lines from edge A-D to edge B-C, transparent texels skipped, half-transparency on half of them |
| 3DO CEL-style, 1500 x 32 x 32 source | 311-346 | 278 | Forward-mapped source pixels, 50 % blend, transparent zero skipped |

The triangle kernels test every pixel of the bounding box against the edges. An edge-walking rasteriser would be faster
(estimate: up to 2x).

GPU: D3D11 compute on the RX 9070 XT, measured. The device is offscreen and nothing is presented. Each test is at most 18
frames and 3 s, timed with GPU timestamp queries.

- Triangles are binned per 8 x 8 tile, then drawn per pixel in submission order. That gives the same order as drawing one
  after another, so the picture can be compared with the CPU kernel's.
- Quads are forward-mapped, one thread per line, and the last primitive wins.

| Test | GPU time per frame | Pixels differing from the CPU kernel |
|---|---|---|
| N64 RDP-style, 4000 tris x ~60 px (typical frame) | 0.13 ms | 16 of 76,800 |
| N64 RDP-style, 4000 tris x ~260 px (1-cycle peak fill, 1 Mpixel) | 0.16-0.21 ms | 10 |
| PS2 GS-style, 60000 tris x ~50 px (heavy game) | 0.96 ms | 153 of 286,720 |
| PS2 GS-style, 20000 tris x ~1000 px (textured peak fill, 20 Mpixels) | 0.95-0.98 ms | 60 |
| GameCube-style 640 x 480, 60000 tris x ~30 px | 0.89-0.93 ms | 195 |
| Saturn VDP1-style, 1500 quads | 0.03 ms | not compared (unordered) |
| 3DO CEL-style, 1500 cels | 0.04-0.06 ms | not compared (unordered) |

The few differing pixels lie on triangle edges, where the two kernels compute barycentrics in a different order. Exact
results need the same fixed-point setup on both. The GPU times leave out what an emulator also pays: uploading the frame's
commands, and reading results back when games read the frame buffer.

What the render results mean:

| System | Fill to reach | CPU, one thread | GPU |
|---|---|---|---|
| PS1 | Up to 33 Mpixel/s textured, 66 flat (published peak). Affine texturing, no Z | About 1x of peak with our heavier kernels; real games use a fraction of peak (estimate) | Not needed |
| Saturn VDP1 | About 14-28 Mpixel/s (estimate; no published fill rate) | 229-265 Mpixel/s: about 10x | Not needed |
| 3DO CEL | 9-16 Mpixel/s (published) | 311-346 Mpixel/s: about 20x | Not needed |
| N64 RDP | 62.5 Mpixel/s peak in 1-cycle mode (1 pixel per RCP clock, derived); a typical frame is about 14 Mpixel/s at 60 Hz (estimate) | 32 Mpixel/s: typical frames fit one thread (about 7.5 ms), peak does not | 0.13-0.21 ms |
| PS2 GS | 1.2 Gpixel/s textured peak, 20 Mpixels per frame; a heavy game is about 3 Mpixels per frame (estimate) | 43 Mpixel/s: 70 ms per heavy frame. Not feasible | About 1 ms |
| GameCube Flipper | 648 Mpixel/s peak (published) | Not feasible | About 0.9 ms for 3.6 M triangles/s |

## MPEG-1 (CD-i Digital Video, Video CD)

The kernel does the work of decoding 352 x 240 MPEG-1 video:

- **Coefficients:** variable-length decoding of (run, level) pairs. Exp-Golomb codes stand in for the standard's tables;
  the work per symbol is similar.
- **Inverse quantisation** with mismatch control.
- **IDCT:** a separable 8 x 8 inverse DCT that skips zero rows.
- **Motion compensation:** half-pel, forward for P pictures and averaged in both directions for B pictures.
- **Colour conversion** to RGB.

The bit budget follows the Video CD rate of 1.15 Mbit/s at 29.97 Hz, split I 100 / P 45 / B 25 kbit; that split is an
assumption. It measures the cost of the work. It is not a conforming decoder.

| Frame | Desktop | Android emulator |
|---|---|---|
| I | 3.4-3.5 ms | 3.4 ms |
| P | 2.5-2.7 ms | 1.9 ms |
| B | 2.1-2.3 ms | 1.7 ms |
| Average over IBBPBBPBBPBB | **2.4 ms** | 1.9 ms |

At 29.97 frames per second that is about 7 % of one desktop core. On a phone at a third of the speed it would be about 7 ms
per video frame, which fits (estimate). MPEG audio (Layer II) was not measured; it is much smaller (estimate).

## Per system

- **Clocks:** published figures, see "Sources".
- **Capacity:** measured on the desktop, from the tables above.
- **Android:** an estimate in every row (a third of desktop speed; see "The machine and the load").

| System | Processors to reach (published) | Fill / video | Sync granularity (estimate) | Measured capacity, desktop | Desktop | Android (estimate) | Dominant risk | The limit is |
|---|---|---|---|---|---|---|---|---|
| PS1 | R3000A 33.87 MHz; GTE; MDEC; SPU | Up to 33 Mpixel/s textured | Per scanline to per 1000 cycles; the root counters and DMA need events | Interpreter 1.2x, decode cache 6x, recompiler 20x; CPU render about 1x of peak | Yes | Yes with a cached or hand-written interpreter | Accuracy (GTE, GPU, CD timing) | Hardware detail; not speed |
| Saturn | 2 x SH-2 28.64 MHz; SCU DSP 14.3 MHz; 68EC000 11.3 MHz; SCSP + DSP 22.6 MHz; VDP1, VDP2 | VDP1 about 14-28 Mpixel/s; VDP2 layers | Tight: the SH-2s share a bus and talk through memory; 1-16 cycles (estimate) | Sh2Core 1.4x for both SH-2s, 0.8x in 1-cycle lockstep; decode cache 3.8x; VDP1 10x | Borderline: needs a cached SH-2 and coarse-but-safe sync | Borderline to no | Accuracy (sync) and documentation (VDP1 timing, SCU) | Our architecture (sync cost) and the hardware's complexity |
| N64 | VR4300 93.75 MHz; RSP 62.5 MHz (scalar + 8 x 16-bit vector); RDP | RDP 62.5 Mpixel/s peak | Per 1000 cycles or per event; RSP and RDP run from command lists | VR4300 decode cache 2.8x, recompiler 8.6x; RSP not measured; RDP CPU 2x typical, GPU 0.13 ms | Yes (cached interpreters; RDP on the GPU or its own thread) | Needs recompilers and GPU RDP; Android needs a GLES or Vulkan compute path, not measured | Accuracy (RDP bit-exactness, RSP microcode) | The hardware's complexity |
| Dreamcast | SH-4 200 MHz (360 MIPS, 1.4 GFLOPS); PowerVR2 100 MHz; AICA (ARM7 about 45 MHz) | More than 3 M polygons/s in games; tile-based deferred | Per 1000 cycles or per event | SH-4 decode cache 1.1x, recompiler 4.2x; ARM kernel more than 5x (estimate: the AICA's ARM7 is ARMv4) | Yes, with a recompiler | Borderline (recompiler 1.4x at a third of desktop speed) | Speed, then PowerVR2 accuracy | Our recompiler's speed; .NET is not the limit |
| GameCube | Gekko 486 MHz (paired singles); Flipper 162 MHz; DSP 81 MHz | 648 Mpixel/s; 6-12 M polygons/s in games | Per event | Gekko recompiler **0.92x**; GPU fine (0.9 ms) | No, not with our design | No | Speed | Our recompiler design (block-local registers, helper calls, page-table bus); .NET's lack of fastmem |
| Wii | Broadway 729 MHz; Hollywood 243 MHz; Starlet ARM | As GameCube, 1.5x clock | Per event | Recompiler **0.61x** | No | No | Speed | As GameCube |
| PS2 | EE R5900 294.9 MHz with VU0 and VU1 (2.4 and 3.1 GFLOPS); GS 147.5 MHz; IOP R3000A 36.9 MHz; SPU2 | GS 1.2 Gpixel/s textured, 2.4 untextured | Tight between the EE, VUs and GS through DMA | EE recompiler **1.1x** alone; IOP 20x; GS GPU about 1 ms, CPU infeasible | No, not with our design: needs recompilers for the EE, VU0 and VU1, the GS on the GPU and several threads | No | Speed | Our architecture, and the hardware's complexity |
| 3DO | ARM60 12.5 MHz; Madam and Clio, 2 CEL engines | 9-16 Mpixel/s | Per scanline | Interpreter 4.6x, decode cache 20x; CEL CPU 20x | Yes | Yes | Firmware/OS (BIOS, Portfolio OS) and documentation | Firmware and documentation |
| CD-i | SCC68070 15.5 MHz; MCD212 video; optional DV cartridge (MPEG-1 352 x 240 at 29.97 Hz or 352 x 288 at 25 Hz) | MCD212 planes; MPEG-1 video | Per scanline | 68000 core 22x; MPEG-1 2.4 ms per frame | Yes | Yes | Firmware/OS (CD-RTOS, per-model BIOS) and documentation (the Green Book is not freely published) | Firmware and documentation |
| PC-FX | V810 21.48 MHz; 2 x HuC6270, HuC6261, HuC6272 KING (JPEG-like video) | Low | Per scanline | V810 core 7x | Yes | Yes | Documentation (KING) | Documentation |
| Neo Geo CD | 68000 12 MHz; Z80 4 MHz; Neo Geo video | Sprite hardware | Per scanline | 68000 core 28x | Yes | Yes | Firmware (CD BIOS) and loading timing | Firmware |
| Amiga CD32 | 68EC020 14.18 MHz (PAL); AGA (copper, blitter, 8 bitplanes); Akiko | Bitplanes | Per colour clock (3.55 MHz) for the chipset DMA slots (estimate) | No 68020 kernel; the 68000 core stand-in is about 24x if the 020's cost per instruction is similar (estimate) | Yes (estimate) | Borderline (fine chipset sync) | Accuracy (cycle-exact chipset) and firmware (Kickstart) | The hardware's complexity |
| Jaguar / Jaguar CD | Tom GPU RISC 26.59 MHz, Jerry DSP RISC 26.59 MHz, 68000 13.3 MHz; blitter; object processor | Object processor and blitter | Tight: shared bus, blitter and OP contention | Jaguar RISC decode cache 3.6x for both, recompiler 23x; 68000 core 25x | Yes | Borderline (decode cache about 1.2x) | Accuracy (bus contention, documented RISC quirks) | The hardware's complexity |
| PC Engine CD | HuC6280 7.16 MHz; ADPCM; CD-DA | Low | Per instruction, as the existing core does | The PC Engine core measures 1.4-1.9 ms per frame (BeamRacer's own figure, not run here) | Yes | Yes | Firmware (System Card) and CD timing | Firmware |
| Pippin | PowerPC 603 66 MHz | Mac video | Per event | Gekko-style decode cache 2.5x, interpreter 0.5x | Yes | Borderline | Firmware/OS (Mac OS based ROM and system) and documentation | Firmware and documentation |
| Nuon | 4 MPEs, 128-bit VLIW, 54 or 108 MHz | MPE rendering | Per event | Not measured | Unknown (estimate: needs a recompiler per MPE) | No | Documentation (public documentation is thin, unverified) | Documentation, then the hardware's complexity |

## Generating code on Android

**Reflection.Emit and `DynamicMethod` work on .NET 11 Android (measured on the emulator).**

- The app's runtime is CoreCLR. That is the .NET 11 Android default, and `NesAndroid.csproj` does not set
  `UseMonoRuntime`.
- The test APK is built the same way: Release, CoreCLR, trimmed. It reports:
  - `RuntimeFeature.IsDynamicCodeSupported = True` and `IsDynamicCodeCompiled = True`, so generated IL is compiled by the
    JIT, not interpreted;
  - a `DynamicMethod` probe that returns the right answer, at 6.5 ns per delegate call (3.7 ns on the desktop).
- The IL recompiler ran all eight instruction sets and passed the same selftest as the interpreter.
- Release builds are precompiled ahead of time (ReadyToRun), but the JIT stays available for generated code.
- Not verified on an ARM64 phone: the emulator ran the x86_64 build. The command below checks it.

Two cautions:

1. A runtime that compiles everything ahead of time, with no JIT (NativeAOT, or Mono in full-AOT mode), would not run
   generated code. A recompiler must keep its interpreter as the fallback. The benchmark catches that case and reports
   "not available".
2. The note in `NesAndroid.csproj` says the app "loads no code at run time (Play policy)". That policy is about code
   downloaded from outside the store. Compiling a game's code into host code on the device is a different thing (estimate:
   our reading of the policy, unverified).

## Running it

Desktop, from the repository root (one thread, below-normal priority):

```
dotnet build tools/Feasibility -c Release -m:1 -nodeReuse:false -p:UseSharedCompilation=false
tools/Feasibility/bin/Release/net11.0-windows/Feasibility.exe all --json docs/site/data/feasibility/desktop.json
```

The parts are `selftest`, `cpu`, `sched`, `raster`, `mpeg` and `gpu`. `gpu` makes a D3D11 device with no window and runs
each test for at most 18 frames and 3 s. It stops if a frame takes over 100 ms or the GPU does not answer within 2 s.

Android: build the test APK (not the app):

```
DOTNET_ROOT=C:\Android\dotnet DOTNET_MULTILEVEL_LOOKUP=0 /c/Android/dotnet/dotnet.exe build tools/FeasibilityAndroid -c Release -nodeReuse:false -m:1 -p:UseSharedCompilation=false -p:AndroidSdkDirectory=C:\Android\sdk -p:JavaSdkDirectory=C:\Android\jdk
```

Copy `tools/FeasibilityAndroid/bin/Release/net11.0-android/io.github.jessemtcarlton.beamracer.feasibility-Signed.apk` to
`artifacts/BeamRacerFeasibility.apk`. Then, with a phone connected by USB debugging, run in one line:

```
adb install -r artifacts/BeamRacerFeasibility.apk && adb logcat -c && adb shell am start -n io.github.jessemtcarlton.beamracer.feasibility/.MainActivity --es part all && adb logcat -s Feasibility:I
```

The output appears on the screen and in logcat. The run ends with `FEASIBILITY DONE`, after a few minutes.

- Add `--es quick false` for the longer runs.
- Use `--es part cpu`, `sched`, `raster`, `mpeg` or `selftest` for one part only.
- The phone's numbers replace the "a third of desktop speed" estimate above.

## Sources

Clocks and workloads are published figures:

- Wikipedia's specification pages for each console:
  - PlayStation technical specifications (R3000A 33.8688 MHz, GTE, GPU fill 33 and 66 Mpixel/s);
  - Sega Saturn (2 x SH-2 28.6364 MHz, SCU DSP, 68EC000 11.3 MHz, SCSP);
  - Nintendo 64 technical specifications (VR4300 93.75 MHz, RCP 62.5 MHz);
  - Dreamcast (SH-4 200 MHz, 360 MIPS, 1.4 GFLOPS, PowerVR2 100 MHz);
  - GameCube technical specifications (Gekko 486 MHz, Flipper 162 MHz, 648 Mpixel/s);
  - Wii (Broadway 729 MHz, Hollywood 243 MHz);
  - PlayStation 2 technical specifications (EE 294.912 MHz, VU0 and VU1 GFLOPS, GS 147.456 MHz, 1.2 and 2.4 Gpixel/s, IOP);
  - 3DO Interactive Multiplayer (ARM60 12.5 MHz, CEL engines);
  - CD-i (SCC68070), PC-FX (V810 21.475 MHz), Neo Geo CD, Amiga CD32 (68EC020 14.18 / 14.32 MHz);
  - Atari Jaguar (Tom and Jerry 26.59 MHz, 68000 13.295 MHz), Apple Pippin (PowerPC 603 66 MHz) and Nuon.
- The RDP's 1 pixel per cycle in 1-cycle mode: the N64 RDP documentation summarised at ultra64.ca. The 62.5 Mpixel/s
  figure is derived from it.
- CD-i Digital Video at 352 x 240 at 29.97 Hz and 352 x 288 at 25 Hz, with a video rate of up to about 1.18 Mbit/s: the
  ICDIA CD-i pages (icdia.co.uk).
- MPEG-1's constrained parameters (at most 396 macroblocks per picture, 9900 per second, 1.856 Mbit/s): ISO/IEC 11172-2.
- Instruction mixes: Hennessy and Patterson, *Computer Architecture: A Quantitative Approach*, the SPEC integer and
  floating-point instruction frequency tables.
- Encodings and timings: the CPU manuals:
  - MIPS R3000 and R4000 user's manuals, and the NEC VR4300 user's manual;
  - Sony EE Core instruction set manual (MMI, LQ/SQ, COP2 macro; this subset follows our reading of it, unverified bit for
    bit);
  - Hitachi SH-2 and SH-4 programming manuals;
  - IBM PowerPC 750CL user's manual (paired singles);
  - the ARM60 data sheet and ARM Architecture Reference Manual (ARMv3);
  - the Atari Jaguar Technical Reference Manual;
  - NEC V810 architecture manual.

No emulator's source was read: the kernels follow these manuals only.
