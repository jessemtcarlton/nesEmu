# Game Boy Advance core

The Game Boy Advance core emulates Nintendo's Game Boy Advance (one model, no regions). The console class is `GbaCore.Gba`
(`src/GbaCore/Gba.cs`, with the `IConsoleCore` / `ICartridgeCore` / `IBiosCore` side in `src/GbaCore/Gba.Core.cs`). It contains
an ARM7TDMI CPU (`Arm7`), the memory bus with wait states and an approximate game pak prefetch buffer, four DMA channels, four
timers, a per-line PPU (`GbaPpu`), the sound unit (`GbaApu`: the four Game Boy channels plus two Direct Sound FIFOs), cartridge
backup memory (`GbaSave`), the GPIO real-time clock (`GbaGpio`) and a built-in clean-room BIOS (`GbaBios`). The core was written
from GBATEK, the ARM manuals and test data only. The clean-room record is in
[docs/cleanroom/GBACORE.md](../../cleanroom/GBACORE.md). For how the cores are built in general, see
[How we build cores](../how-we-build-cores.md). Compatibility is on [the GBA compatibility page](../compat/gba.md).

Game Boy and Game Boy Color games do **not** run on this core. A GBA cartridge must have the fixed header byte 96h at B2h or an
ARM branch at the entry point (`GbaCartridge.Parse`). GB/GBC games run on the Game Boy core, whose models are only `Auto`, `Dmg`
and `Cgb` (`src/GbCore/GameBoy.cs`, `enum GbModel`). No GBA-mode (AGB) behaviour of Game Boy games is emulated.

![Game Boy Advance core: the ARM7TDMI, BIOS and DMA on the bus with work RAM, I/O, PPU, APU and the cartridge (ROM, save memory, clock)](../img/diagrams/core-gba.png)

Diagram source: [`diagrams/core-gba.txt`](../diagrams/core-gba.txt); the code it was drawn from is listed under the picture.

## At a glance

| Item | Value | Source |
|---|---|---|
| CPU | ARM7TDMI (ARMv4T: ARM and THUMB), 16.78 MHz (2^24 = 16777216 Hz) | `Gba.ClockRate`, `src/GbaCore/Arm7.cs` |
| Master clock | The CPU cycle. Everything counts in it (`_now`, a `long`) | `src/GbaCore/Gba.cs` |
| Line / frame | 1232 cycles a line, 228 lines (160 visible), 280896 cycles a frame | `GbaPpu.LineCycles`, `Gba.CyclesPerFrame` |
| Frame rate | 59.7275 Hz (no NTSC/PAL split; `RegionName` is empty) | `Gba.FrameRateHz`, `Gba.Core.cs` |
| Resolution | 240 x 160, square pixels, 15-bit BGR expanded to ARGB | `Gba.ScreenWidth/Height`, `GbaPpu.Render.cs` `BuildRgb` |
| Memory | 256 KiB EWRAM, 32 KiB IWRAM, 96 KiB VRAM, 1 KiB palette, 1 KiB OAM | `Gba.cs`, `GbaPpu.cs` |
| Audio | 4 PSG channels + Direct Sound A/B (8-bit FIFOs), mixed at 32768 Hz, resampled to the host rate (default 48000), stereo float | `GbaApu.cs`, `GbaApu.Output.cs` |
| Media | `.gba` cartridge images up to 32 MiB | `GbaCartridge.MaxRomSize` |
| Saves | SRAM 32 KiB, Flash 64/128 KiB, EEPROM 512 B / 8 KiB, all as `.sav` | `GbaSave.cs` |
| Input | One pad, 10 buttons (A, B, Select, Start, Right, Left, Up, Down, R, L) | `GbaInputLayout` in `Gba.Core.cs` |

## Timing and scheduling

The core is **driven by the CPU, with an event table**. Time is counted in CPU cycles in `Gba._now`.

- **Bus accesses add their own time.** Every CPU memory access goes through `Gba.Read*/Write*/Fetch*` (`src/GbaCore/Gba.Bus.cs`).
  Each one adds 1 cycle plus the region's wait states (`Tick`) before it returns. Internal (I) cycles go through `Gba.Idle(n)`.
  This means the CPU core itself does not count cycles. Its time is whatever the bus charges for each N, S and I access.
- **Event table.** `Gba.cs` keeps six event slots: `EvPpu`, four timers (`EvTimer0..3`) and `EvApu`. `_nextEvent` is the
  earliest of them. After each step, `StepInstruction` calls `RunEvents` once `_now >= _nextEvent`. `RunEvents` always runs the
  earliest event first, "so a timer that overflows before a line ends is seen before it". Events therefore run between CPU
  instructions and take the time they were due, not the current time.
- **One step** (`Gba.StepInstruction`) does one of three things: pending DMA (`RunPendingDma`), one CPU instruction
  (`Arm7.Step`), or, while halted, a jump of `_now` straight to the next event.
- **PPU.** Each line has two phases (`GbaPpu.RunEvent`). At cycle 1006 of the line, H-blank starts: the whole visible line is
  rendered, the affine reference points step, and the H-blank IRQ, H-blank DMA and video-capture DMA are triggered. At cycle 1232
  the next line starts: VCOUNT advances, and at line 160 the V-blank IRQ and DMA run and the frame completes. The VCOUNT match
  is also checked there.
- **End of a frame.** `Gba.RunFrame` steps until `FrameComplete` sets `_frameDone`, which happens when the PPU enters V-blank at
  line 160. A safety limit of two frames of cycles exists so stop mode with the display off still returns. The audio is then
  flushed (`Apu.EndFrame`).
- **Timers are lazy.** A running timer keeps the cycle at which its count was last taken (`_tmStamp`). Reads compute the count
  from the elapsed cycles and the prescaler (`TimerCounter`). Overflows are scheduled as events (`ScheduleTimer`). Count-up
  timers advance from the previous timer's overflow in `Overflowed` (`src/GbaCore/Gba.Timers.cs`).
- **Audio is catch-up.** The PSG runs up to the present (`GbaApu.CatchUp`) on every sound register access and at each 32768 Hz
  sample event (`EvApu`, every 512 cycles). The PSG counts in 4-cycle "dots", the Game Boy's 4.19 MHz.
- **Registers kept apart from the I/O array** (IE, WAITCNT, IME, KEYCNT, held in their own fields) take an 8-bit write into
  their own value, so the other byte stays as it was (GBATEK's memory map gives the I/O registers 8, 16 and 32-bit access).
  Konchuu Monster - Battle Master and Battle Stadium set IE's upper byte with a byte store after the title; when the write
  merged with a stale zero the V-blank and serial enables went off and the game waited for a V-blank count forever (an empty
  text box). `gbatest --part hw` checks it.
- **DMA steals time.** A triggered DMA sets a bit in `_dmaPending`. The next `StepInstruction` runs it to completion before
  any CPU instruction, lowest channel first. DMA uses the same timed bus accesses, plus 2 internal cycles (4 when both ends
  are in the game pak) (`src/GbaCore/Gba.Dma.cs`). Events due during a DMA run between channels.
- **Interrupts** are checked between instructions (`Arm7.Step`: `IrqLine && !I && IrqReady`). `UpdateIrq` sets `IrqLine` from
  IME and (IE AND IF). Any pending (IE AND IF) bit clears `Halted`. A new request is taken only from 3 cycles after it was
  raised (`IrqSyncCycles`, timed from the event that raised it), standing for the ARM7TDMI's interrupt synchronizer: 3 is
  the minimum the ARM7TDMI Technical Reference Manual gives (section 2.9, "Interrupt latencies": Tsyncmin + Tfiq = 5 cycles
  with Tfiq = 2; Tsyncmax is 4). It was not measured on a console (unverified). An instruction that starts inside that window
  still runs. James Pond - Codename Robocod, Winter Sports and Majokko Cream-chan
  no Gokko Series 2 - Kisekae Angel poll VCOUNT for 160 with the V-blank IRQ on and a handler that outlasts the vertical blank;
  they get past the poll only because a read slips in before the IRQ (any delay from 1 to 12 cycles lets them through, so
  they do not fix the count). A CPU woken from halt takes the IRQ at once.
- **Wait states** come from WAITCNT (`SetWaitcnt`) and the internal memory control register at 4000800h (`SetMemoryControl`,
  which sets EWRAM waits). Game pak accesses are 16 bits wide. A 32-bit access costs an N or S half plus an S half, and an access
  at every 128 KiB boundary is non-sequential (`RomCycles`).
- **Prefetch buffer (approximation).** While prefetch is enabled and code runs from ROM, the buffer fills one halfword per
  S-access time during cycles the CPU does not use the game pak, up to 8 halfwords. A fetch that hits costs 1 cycle. A fetch that
  waits for the halfword in flight pays the rest of that access. Any data access to the game pak empties the buffer. The
  "prefetch disable bug" is modelled: with prefetch off, a ROM opcode fetch after an internal cycle is non-sequential
  (`FetchRom`, `_idleSinceFetch`).
- **Not modelled:** the extra cycle when the CPU and PPU access VRAM at the same time (`Gba.Bus.cs` class notes).

## Memory map and buses

Decoding is by address bits 24-31 in `Gba.Read32/16/8`, `Write32/16/8` and `Fetch32/16` (`src/GbaCore/Gba.Bus.cs`). Access
times are in cycles for a 16-bit (32-bit) access.

| Range | Region | Mirror / mask | Timing | Notes |
|---|---|---|---|---|
| 00000000-00003FFF | BIOS (16 KiB) | none | 1 | Readable only while PC is in the BIOS. Otherwise reads return the last opcode fetched there (`BiosRead32`, `_biosLatch`) |
| 00004000-01FFFFFF | unused | | 1 | open bus |
| 02xxxxxx | EWRAM 256 KiB | `& 0x3FFFF` | 3 (6) by default, set by 4000800h | |
| 03xxxxxx | IWRAM 32 KiB | `& 0x7FFF` | 1 | |
| 04xxxxxx | I/O | 000-3FF; 800h mirrors every 64 KiB (`(off & 0xFFFC) == 0x800`) | 1 | see below |
| 05xxxxxx | Palette 1 KiB | `& 0x3FF` | 1 (2) | 8-bit writes store the byte in both halves |
| 06xxxxxx | VRAM 96 KiB | 128 KiB window, 18000h-1FFFFh fold to 10000h-17FFFh (`VramOffset`) | 1 (2) | 8-bit writes reach BG VRAM only (both halves); OBJ VRAM ignores them |
| 07xxxxxx | OAM 1 KiB | `& 0x3FF` | 1 | 8-bit writes ignored |
| 08-09, 0A-0B, 0C-0D | Game pak ROM, wait states 0/1/2 | 32 MiB per window | WAITCNT N/S per window | GPIO at C4h-C9h, EEPROM in 0Dxxxxxx |
| 0E-0F | Backup (SRAM/Flash) | `& 0xFFFF` | WAITCNT SRAM | 8-bit bus: wider reads repeat the byte (`* 0x01010101`) |
| others | unused | | 1 | open bus (GBATEK says the upper 4 address bits are unused; see "Open" below) |

- **Open bus** (`Gba.OpenBus`). In ARM state it is the last fetched opcode. In THUMB state the value depends on the PC's region:
  BIOS and OAM combine two halfwords of the fetched word, IWRAM combines the previous and last fetch, and other regions repeat
  the last halfword. While a DMA runs, and in the CPU's first instruction after a transfer, open bus is the last value the DMA
  moved (`_dmaLatch`, `_dmaBusHeld`): a transfer here runs between two instructions, so the next instruction's read stands for
  a read that waited for the DMA on the console, which a black-box run showed returns the DMA's value (Hello Kitty Collection,
  below; `gbatest --part hw` "open bus after a DMA").
- **ROM past its end** reads the halfword address, because the address lines double as data lines (`RomRead16`), except on
  the Classic NES Series and Famicom Mini (game code starting with F, a power-of-two ROM): their 8 Mbit mask ROM ignores the
  upper address lines, so the ROM repeats through the pak area (`GbaCartridge.Mirrored`, applied in `RomRead16` and
  `PeekByte`, so the memory viewer and the BIOS see what the CPU sees). Classic NES Series - Metroid needs it: it takes the pad
  only when a ROM byte equals the one 3 MB above it. The board is from the gbhwdb database (MR27V810F), not from GBATEK, which
  lists cartridges as not mirrored (errata entry drafted in `docs/site/errata.md`).
- **EEPROM addressing.** ROMs of 16 MiB or less answer the EEPROM anywhere in 0D000000-0DFFFFFF. Larger ones answer only in the
  top 256 bytes (`GbaCartridge.IsEepromAddress`).
- **I/O register model** (`src/GbaCore/Gba.Io.cs`). Every 8/16/32-bit access becomes halfword accesses with a byte mask. Those
  are dispatched to the PPU (000-05F), the APU (060-0AF), DMA (0B0-0DF), timers (100-10F), serial (128) and system registers.
  A static `ReadMask` table holds the readable bits of each halfword. Write-only or unused halfwords read as 0 when the other
  half of their 32-bit word is readable, and as open bus otherwise. Registers kept "as written" live in `_io[0x200]`.
- **DMA** (`src/GbaCore/Gba.Dma.cs`). Four channels with immediate, V-blank, H-blank (lines 0-159) or special timing. Special
  timing is the sound FIFO for channels 1/2 (4 words each time) and video capture for channel 3 (lines 2-161, stopping at
  line 162). Repeat reloads the count, and the destination too with increment/reload. Sources below 02000000h read the DMA
  latch. Channel 0 source and channels 0-2 destination are masked to 27 bits. DMA3's transfer length to the EEPROM tells the
  EEPROM's size.
- **Debugger access.** `PeekByte` / `PokeByte` touch memory without timing or side effects. Memory spaces exposed to tools are
  `bus`, `ewram`, `iwram`, `save`, `vram`, `palette`, `oam` and `achievements`, the RetroAchievements map: IWRAM at 0, EWRAM at
  8000h, save at 48000h (`Gba.Core.cs` `Memory`).

## CPU: ARM7TDMI

- **Files.** `src/GbaCore/Arm7.cs` holds registers, modes, the pipeline and exceptions. `Arm7.Arm.cs` is the ARM set and
  `Arm7.Thumb.cs` the THUMB set.
- **Style: per instruction, with bus-timed accesses.** `Step` executes one instruction. Each memory access tells the bus its
  width and whether it is N or S, and the bus adds the wait states. Internal cycles are `Idle` calls. Multiply internal cycles
  are 1-4, depending on the top bytes of the multiplier (`MulCycles`).
- **Decoding.** ARM uses a 4096-entry table indexed by bits 27-20 and 7-4 (`ArmTable`, enum `ArmOp`). THUMB uses a switch on the
  top bits that covers the 19 formats. Coprocessor opcodes take the undefined-instruction trap. BLX and other ARMv5 forms are
  undefined.
- **Pipeline.** R15 is the address being fetched: the executing instruction + 8 in ARM, + 4 in THUMB. There are two
  prefetched opcodes (`_pipe0`, `_pipe1`). A write to R15 refills them with one N and one S fetch (`Jump`). After a data
  store the next fetch is non-sequential (`_nextSeq`). `LastFetched` / `PrevFetched` feed open bus.
- **Modes and banks.** User/System, FIQ (R8-R14 banked), IRQ, SVC, ABT and UND (R13/R14/SPSR banked). Mode bit 4 is always set.
- **Following the single-step data where the manuals say "unpredictable".** R15 keeps the low bits of a value written to it,
  while fetches are aligned. A load or store whose written-back base is R15 jumps there. MSR can change the T bit. THUMB
  condition 1110 branches. All of this is listed in `docs/cleanroom/GBACORE.md`.
- **Known divergence.** A multiply with S set leaves C unchanged. The ARM manuals call that value meaningless.
  GBACORE.md reports that 14288 of about 2.25 million single-step tests differ only in this flag. `gbatest` counts them as
  `GbaCpuTest.KnownDivergent`.
- **Test harness hook.** `Arm7.TestBus` (`IArmBus`) replaces the system bus for single-step tests and records every
  transaction with its kind, width, address, data, N/S flag and cycle.
- **Validation.** `NesTest gbatest --part cpu` runs the SingleStepTests ARM7TDMI data (`tools/NesTest/GbaCpuTest.cs`). Each test
  compares all registers of all modes and every bus transaction with its cycle. `--part roms` also runs jsmolka `arm` / `thumb`,
  FuzzARM (`ARM_Any`, `ARM_DataProcessing`, `THUMB_Any`, `THUMB_DataProcessing`, `FuzzARM`) and ARMWrestler
  (`tools/NesTest/GbaTest.Roms.cs`).

## Video

`src/GbaCore/GbaPpu.cs` handles timing and registers. `src/GbaCore/GbaPpu.Render.cs` is the renderer.

- **Model: a line renderer.** Each visible line is drawn whole at the start of its H-blank (cycle 1006), from the registers as
  they are at that moment. A register change in the middle of a line shows from the next line.
- **Per line.** Each enabled BG goes into its own line buffer: text, affine or bitmap, depending on the mode. Sprites go into
  colour, priority, semi-transparent and OBJ-window buffers. Windows are built next (WIN0, WIN1, OBJ window, outside). Then
  `Compose` picks the top two opaque layers by priority for each pixel and applies alpha blending or brightness up/down.
- **Modes 0-5.** Valid BG masks per mode: 0: BG0-3; 1: BG0-2 (BG2 affine); 2: BG2-3 affine; 3/4/5: BG2 bitmap. Forced blank
  fills the line white.
- **Affine.** Reference points are latched on write and stepped by PB/PD at each visible line. They reload at line 160.
- **Sprites.** All 128 OAM entries, all 12 shapes/sizes, affine and double-size, semi-transparent, OBJ window, 1D/2D mapping,
  OBJ tiles at 14000h in bitmap modes. The per-line **OBJ cycle budget** is 1210 cycles, or 954 with "H-blank interval free"
  (DISPCNT bit 5). It costs width for normal sprites and 10 + 2 x width for affine ones (`RenderSprites`).
- **Mosaic** applies to text BGs and sprites, horizontally and vertically.

| Address | Register | Status | Notes |
|---|---|---|---|
| 4000000h | DISPCNT | implemented | mode, frame select, OBJ mapping, forced blank, layer and window enables |
| 4000002h | Green swap | done | the green of each pixel pair of the final picture exchanged (GBATEK); `gbatest --part hw` |
| 4000004h | DISPSTAT | implemented | V-blank / H-blank / VCOUNT match flags, IRQ enables, LYC |
| 4000006h | VCOUNT | implemented | |
| 4000008h-0Eh | BG0-3CNT | implemented | priority, char/screen base, mosaic, 256-colour, size, wrap |
| 4000010h-1Eh | BGxHOFS/VOFS | implemented | 9 bits, write-only |
| 4000020h-3Eh | BG2/3 PA-PD, X/Y | implemented | 28-bit signed reference points, internal copies step per line |
| 4000040h-46h | WIN0/1 H/V | implemented | |
| 4000048h/4Ah | WININ/WINOUT | implemented | |
| 400004Ch | MOSAIC | done | vertical mosaic on affine and bitmap BGs steps the reference point back to the block's first line (a reference point rewritten inside a block is not undone); `gbatest --part hw` |
| 4000050h-54h | BLDCNT/BLDALPHA/BLDY | implemented | |

## Audio

`src/GbaCore/GbaApu.cs` and `src/GbaCore/GbaApu.Output.cs`.

- **PSG.** The four Game Boy channels (two pulse, one with sweep; wave; noise) follow the design of this project's GbCore
  `GbApu`, with the GBA register layout. Wave RAM has two banks of 16 bytes, and the CPU accesses the bank not being played. The
  frame sequencer runs at 512 Hz.
- **Direct Sound.** Two 32-byte FIFOs (A, B). A timer 0 or 1 overflow (`GbaApu.TimerOverflow`) moves a FIFO to its next 8-bit
  sample. When 16 or fewer bytes remain, the FIFO requests DMA 1/2 (`DmaFifoRequest`).
- **Mixing** (`MixSample`) follows GBATEK "Max Output Levels". The PSG sum is scaled by NR50 volume and the SOUNDCNT_H ratio
  (25/50/100 %). The FIFOs count at 100 % or 50 %, are routed by SOUNDCNT_H, and are added to the SOUNDBIAS level, then clipped
  to 0-3FFh.
- **Output.** Samples are taken at 32768 Hz (the default SOUNDBIAS rate), linearly interpolated to the host rate and run
  through a DC-removing high-pass. They go into a 16384-frame stereo ring. The other SOUNDBIAS rates and lower PWM bit depths
  are not modelled. During run-ahead the output is discarded (`DiscardOutput`).

| Address | Register | Status |
|---|---|---|
| 4000060h-7Dh | Channels 1-4 (NR10-NR44 equivalents) | implemented |
| 4000080h | SOUNDCNT_L (NR50/NR51) | implemented |
| 4000082h | SOUNDCNT_H (PSG ratio, DMA volumes, routing, timer select, FIFO reset) | implemented |
| 4000084h | SOUNDCNT_X (master enable, channel on flags) | implemented |
| 4000088h | SOUNDBIAS | partial: the level is used; the rate/resolution bits are stored, not modelled |
| 4000090h-9Fh | Wave RAM (banked) | implemented |
| 40000A0h/A4h | FIFO A/B | implemented |

## Other I/O

- **Timers** run at F/1, F/64, F/256 or F/1024, with count-up, IRQ and reload. Timers 0/1 step the sound FIFOs.
- **Interrupts**: IE, IF (write 1 to acknowledge), IME.
- **HALTCNT** (4000301h) halts until (IE AND IF) is non-zero. Stop mode is treated as halt (`Gba.Io.cs` `Halt`).
- **Keypad**: KEYINPUT and the KEYCNT IRQ (AND/OR). A frame that never reads KEYINPUT is a lag frame (`LagFrame`).
- **Serial / link port is not emulated.** A started transfer completes at once as if no partner were connected. Received data
  reads all ones; in multiplayer mode, absent players read FFFFh. The serial IRQ fires if enabled (`SerialControl`).

## Cartridges, save types and add-on hardware

`src/GbaCore/GbaCartridge.cs`, `src/GbaCore/GbaSave.cs`, `src/GbaCore/GbaGpio.cs`.

| Item | Support | How it is found |
|---|---|---|
| ROM up to 32 MiB | yes | header byte 96h at B2h, or an ARM branch at 0 for homebrew |
| SRAM 32 KiB | yes | `SRAM_V` / `SRAM_F_V` ID string |
| Flash 64 KiB (Panasonic ID) | yes | `FLASH_V` / `FLASH512_V` |
| Flash 128 KiB (Sanyo ID), bank switch | yes | `FLASH1M_V` |
| EEPROM 512 B / 8 KiB | yes | `EEPROM_V`. Size is learnt from the first DMA3 length (9/73 bits = 512 B, 17/81 = 8 KiB) or from the `.sav` size |
| No ID string | detected by access | first flash command, a plain write to backup, or a DMA to the EEPROM address (`Save.Detecting`) |
| GPIO + Seiko S-3511 RTC | yes | `SIIRTC_V` string, or game codes AXV, AXP, BPE, U3I, U32, U33, BR4, BKA |
| Solar sensor (Boktai) | no | loads with a notice |
| Tilt (KHP, KYG) | no | loads with a notice |
| Gyro + rumble (RZW), rumble (V49) | no | loads with a notice |
| e-Reader (PSA, PEA) | refused | `GbaUnsupportedCartException` |

Flash supports the command protocol: ID mode, byte program, 4 KiB sector erase, chip erase and 64 KiB bank switch. Writes and
erases finish at once. Each 16/32-bit write to the 8-bit backup bus stores one byte, the one selected by the address.

The RTC clock starts at the host's clock when the game loads (`RtcStartTime`, which tests fix for repeatable runs). It then
advances with emulated time, plus any offset the game sets. The base time is part of the save state, so every netplay peer
sees the same time (`GbaGpio` class notes).

## Firmware (BIOS)

- **Built-in clean-room replacement (default).** `src/GbaCore/GbaBios.cs` builds a 16 KiB image of hand-assembled ARM code.
  It holds the exception vectors, an IRQ handler that saves R0-R3, R12 and LR and calls the game's handler at 3007FFCh, and an
  SWI dispatcher. The dispatcher runs a trap opcode from the ARM undefined space, which is honoured only while executing from
  the built-in image. The trap performs the function in C# (`src/GbaCore/Gba.Bios.cs`, `HleTrap` / `Swi`), and memory goes
  through the timed bus.
  - IntrWait / VBlankIntrWait wait in a real loop with IRQs on, so the game's handler runs while they wait. As on the console
    (seen by running its BIOS), they wait with r11 = 1Fh and r12 = 04000000h, and keep 16 bytes below the caller's stack
    pointer: the caller's LR, 0, 170h and r4. Bubble Bobble - Old & New and Elevator Action - Old & New store their flags
    through r12 in their handler, and both Tennis no Ouji-sama 2004 games read a word of that frame.
  - The decompressors (10h-18h) refuse a source whose address bits 25-27 are clear, and (all but Huffman) one whose end wraps
    past 0FFFFFFFh: they write nothing and leave r0 and r3 as the console does (`DecompressRefused`). GBATEK does not say this;
    it was found by running the console's BIOS (errata entry in `docs/site/errata.md`). Riviera - The Promised Land and Samurai
    Evolution - Oukoku Geist call LZ77 with FFFFFFFFh.
  - The copy, decompression and affine functions do their work at once. They then spend the measured time with the caller's
    interrupt setting, so interrupts are serviced during them, as on the console.
  - The registers the console's BIOS leaves behind are reproduced for the cases listed in GBACORE.md. For example,
    RegisterRamReset's r0/r1, CpuFastSet's r3, and r3 = 170h after several functions.
  - Boot skips the intro and logo. The CPU starts at 08000000h in system mode with the documented stacks, POSTFLG = 1 and
    SOUNDBIAS = 200h (`Boot`, `StartAt`).
- **Approximations** (GBACORE.md, `Gba.Bios.cs` class notes):
  - ArcTan, ArcTan2 and MidiKey2Freq are exact where the console's BIOS is slightly off.
  - Div by zero returns (the console hangs).
  - SoundBias sets the level at once.
  - Stop and CustomHalt act as Halt.
  - The BIOS sound driver SWIs (1Ah-1Eh, 20h-24h, 28h-2Ah) do nothing.
  - MultiBoot always fails.
  - Some scratch register values are not reproduced.
  - Function timing is a fixed or per-byte cost.
- **Original BIOS is optional.** `GbaBiosFile` searches for `gba_bios.bin` (16 KiB) in this order: an override, the `GBA_BIOS`
  environment variable, host directories, the exe directory and the ROM directory. Modes are Auto, BuiltIn and Original;
  Original throws `GbaBiosMissingException` without the file. Its intro is not shown in practice. `Gba.RunBiosIntro` would run
  it from the reset vector, but nothing outside `src/GbaCore` sets it, so games still start at the cartridge entry point.
- **Identity.** `BiosId` is 0 for the built-in image, otherwise the CRC32 of the user's file. Save states (version 2), power-on
  movies and the netplay start state carry it. Loading a state made with another BIOS switches to that BIOS, or is refused with
  a message naming `gba_bios.bin` when that BIOS is not available (`Gba.Core.cs` `LoadState`, `UseBios`; see
  `docs/ARCHITECTURE.md` "BIOS and options").

## Save states

- **Format** (`Gba.Core.cs`). A 20-byte header holds the magic "GBAS" (53414247h), version 2, the ROM CRC32, the
  `StateSnapshot` layout signature and the BIOS id. The raw state follows, compressed with Brotli. Version 1 states (16-byte
  header, no BIOS id) still load.
- **Contents.** The state is reflected over the object graph (`StateSnapshot`). Fields marked `[NonState]` are left out: the
  cartridge ROM, the BIOS image, the frame buffer and the host audio ring. The backup memory and the GPIO clock base are
  included.
- **Checks.** A load is refused for the wrong game, another build's layout, truncation, a decompressed size over 8 MiB, or
  inconsistent values (`StateIsConsistent`: CPU mode, PPU line, DMA counts, prefetch counters, save and GPIO state). A failed
  load restores the previous state. After a load, the derived wait-state tables and the next event are recomputed
  (`AfterStateLoad`).
- **`StateHash`** is an FNV-1a hash over the CPU, the clock, all RAM, the backup memory and the I/O. It is used for determinism
  checks.
- **Rewind, run-ahead, rollback netplay and movies** are supported through `IConsoleCore`. During speculation the audio is
  discarded.

## Viewers and debugger

The shared viewer interfaces of `src/NesCore/Inspect` ([Viewers](../tools/viewers.md)) are implemented in `Gba.Inspect.cs`, `GbaPpu.Inspect.cs` and `GbaApu.Inspect.cs`: they read
the console without side effects (no register reads, no open bus or latch changes), and a debug mute changes only what is mixed,
never the chip's state. The processor debugger ([Debugger](../tools/debugger.md#the-processor-debugger-systems-other-than-the-nes))
sees the ARM7TDMI (ARM and Thumb, the disassembly following the T bit) through `Gba.Debug.cs` and `Arm7.Debug.cs`: each processor calls its hook (`CpuDebugHook`) before an instruction and, while a read or write
breakpoint is set, on each data access; with no debugger open the hook is null and costs one test an instruction. None of this is in
the save state. `NesTest inspecttest`, `cpudebugtest` and `disasmtest` check it.

## Testing

All of these live in `tools/NesTest`. The ROMs are fetched by `scripts/fetch-gba-testroms.sh`.

| Command | What it checks |
|---|---|
| `NesTest gbatest` (or `--part cpu`) | SingleStepTests ARM7TDMI. Each test compares registers and every bus transaction with its cycle. Reports `passed/total` and the known multiply-C divergences |
| `NesTest gbatest --part roms` | jsmolka gba-tests (`arm`, `thumb`, `memory`, `bios`, `unsafe`, `nes`, `save/none`, `save/sram`, `save/flash64`, `save/flash128`, `ppu/hello`, `ppu/shades`, `ppu/stripes`), FuzzARM (5 ROMs, by picture hash) and ARMWrestler (5 pages, by hash). With `--bios <file>` it also runs on the original BIOS |
| `NesTest gbatest --part bios [--bios <file>]` | Built-in BIOS functions through real SWIs. With a user BIOS, an A/B comparison of results, registers left behind, interrupt servicing and cycle counts |
| `NesTest gbatest --part hw [--bios <file>]` | Rules games showed, with small programs: the IRQ synchronizer delay (a VCOUNT poll past a long V-blank handler, and the count: 3 cycles of 1-cycle instructions after a timer request), IntrWait's r11/r12 and stack frame, the decompressors' refused sources, the green swap bit, vertical mosaic on a bitmap background, byte writes to IE, WAITCNT and KEYCNT and the DS expansion cartridge. With a user BIOS the same checks also run on it |
| `NesTest gbatest --part save` / `--part state` | Save-type detection and `.sav` round trips; save states and determinism |
| `NesTest gbatest --part library --dir <zips> [--dat] [--sample 300] [--seconds 30] [--out] [--json] [--jobs N] [--list <file>] [--film N]` | Library smoke test, not run by default. Sorts games into boots / static (the picture never changed: often a hang) / blank / black / crash / unsupported. A game whose last picture is black or one colour after it showed pictures (a fade or a load caught at the end) runs on with the same buttons for up to a third of the time again and boots if a picture comes up (the reason gives the frames it took). `--list` runs only the zips named in a file; `--film N` (with `--out`) writes the picture every N frames and a contact sheet per game |
| `NesTest coretest` | The GBA through `IConsoleCore` (`CoreTest.Gba.cs`): determinism, rewind, run-ahead, rollback netplay, movies, RAM search and the achievements map. `CoreTest.Bios.cs` checks that the BIOS id travels with states, movies and netplay |

**Stated results.** GBACORE.md says that 14288 of about 2.25 million single-step tests differ, and only in the multiply C flag.
It also says jsmolka's `bios` test passes with the built-in BIOS. No pass totals for the ROM suites or the library run are
recorded in the repo: there is no GBA baseline in `tools/NesTest/baselines`, and the commit messages give none.

## Accuracy notes and known gaps

Approximations:
- **Line-based renderer.** Mid-line register changes show on the next line. Source: `GbaPpu.cs` class notes.
- **Prefetch buffer** is approximated. Source: `Gba.Bus.cs`, GBACORE.md.
- **VRAM access contention** (CPU + PPU extra cycle) is not modelled. Source: `Gba.Bus.cs`.
- **DMA** runs to completion between instructions, not interleaved with them. Source: GBACORE.md.
- **SOUNDBIAS** output rate and bit depth other than 32768 Hz are not modelled. Source: `GbaApu.cs`.
- **Multiply with S** leaves C unchanged; the hardware's value differs. Source: GBACORE.md, `GbaCpuTest.KnownDivergent`.
- **Built-in BIOS** gaps: no sound driver SWIs, MultiBoot fails, exact maths, fixed timings. Source: `Gba.Bios.cs`, GBACORE.md.

Open:
- **Madden NFL 06 and 07** show vertical stripes on the coin-toss screen that follows the field scene. The field scene
  (mode 2) feeds BG2/BG3's rotation registers from a 160-row table in IWRAM (filled with CpuFastSet, 8C0h words) by channel
  0 H-blank DMA, 14 words to 4000020h a line, restarted in every V-blank from row 1 with row 0 copied by DMA 3. When the scene
  ends, the game clears its effect state just after a V-blank (so that V-blank had already restarted the DMA), fills VRAM
  with a 19200-word CpuSet, then switches to the mode 3 coin-toss picture and writes BG2PA-PD = identity and BG2X/Y (at line
  111 on the built-in BIOS, 94 on the console's). The DMA is still running: lines 111-159 write table rows over those
  values, and the transfer at line 159 reads the 18h zero bytes past the table's end, leaving BG2PD = 0; the next V-blank
  only stops the DMA. Written by hand, BG2PD = 100h and BG2Y = 0 give the right picture. So on the console either the DMA
  has stopped by then or the identity is written after the next V-blank, which would need that stretch to take at least
  60000 cycles longer. Tried and not the answer: no H-blank DMA on line 159 (dark screen), H-blank DMA in V-blank lines too
  (breaks the field), one extra cycle on each VRAM access while a line is drawn (not enough). Open (unverified). Source:
  compat/gba.json.
- **Hello Kitty Collection - Miracle Fashion Maker** runs since 2026-12-31. Its heap allocator (one "FREE" block of 30000h
  bytes at 02000010h) merges free blocks without checking for the end of the list: with the last block free it reads the
  "used" word and the "next" pointer of block 0, which come from the BIOS region (the BIOS latch, E55EC002h after an IRQ),
  and then follows that pointer through open bus until a read gives 0. The prefetched opcodes never are 0; what ends the
  loop is a sound FIFO DMA of silence: a load that waited for it returns the DMA's last value, 0. Seen black-box in Mesen 2
  (its Lua memory callbacks: the loop's registers, 728 rounds with the same open bus values, then one load that took 25
  cycles instead of 7 and gave 0); BeamRacer now keeps the DMA's value on the bus for the instruction after a transfer.
  Duel Masters (Japan) and The Powerpuff Girls - Mojo Jojo A-Go-Go, which need open bus from 10000000h up, still play (see the
  [errata](../errata.md)).

Rendering gaps:
- **Vertical mosaic on affine and bitmap BGs** shows each block's first line by stepping the reference point back by PB / PD;
  a reference point rewritten inside a block is not undone. Source: `GbaPpu.Render.cs` `AffineRef`.
- **Tiles past the end of BG VRAM** are transparent; the console shows map data there. Source: `GbaPpu.Render.cs`.

Not emulated:
- **Stop mode** is treated as halt. Source: `Gba.Io.cs` `Halt`.
- **Link cable**: transfers complete at once with no partner. Source: `Gba.Io.cs` `SerialControl`.
- **Solar, tilt, gyro and rumble** are not emulated; these games load with a notice. Source: `GbaCartridge.cs`.
- **e-Reader** and the **Daigassou! Band-Brothers DS expansion cartridge** (game code ZBBJ, song data for the DS) are refused.
  Source: `GbaCartridge.cs`.
- **GB Player detection and Play-Yan / video carts** are not emulated. Source: GBACORE.md.
- **Flash / EEPROM write timing**: writes and erases finish at once. Source: `GbaSave.cs`.

## Improvements on the original hardware

- **HD packs** ([HD packs](../tools/hd-packs.md)): in the tile modes 0-2, while a pack or Record HD pack is attached, the
  text and rotation/scaling backgrounds and the sprites note the tile source of each pixel and the composition records the
  winning layer (`GbaPpu.Hd.cs`; compositor and recorder shared, `NesCore/HdPacks`). Pixels changed by blending, brightness or
  green swap and the bitmap modes keep the console's picture. With nothing attached the picture is the same (`NesTest
  hdtiletest`, also with flipped tiles and sprites).
- **Cheat codes** ([Cheat codes](../tools/cheat-codes.md#game-boy-advance)): CodeBreaker, GameShark and Action Replay RAM codes
  are written before each frame; ROM patches replace the game pak halfwords the bus reads (`Gba.Cheats.cs`, `Gba.Bus.cs`).
- **Optional enhancements** ([manual](../manual/enhancements.md)), off by default: "Remove sprite limit" ignores the line's
  sprite cycle budget (`GbaPpu.Render.cs`); "Overclock CPU" gives the ARM7 extra time after the last visible line
  (`Gba.Enhance.cs`); "Colour correction" (`LcdColours.Gba`, BeamRacer's own model, unverified against measurements).
- **High-resolution rotation** (`GbaPpu.HiRes.cs`, off by default; 2x, 3x, 4x): an extra picture (`IHiResPictureCore`) next to
  the console's, which stays as it was. On a line in mode 1 or 2 with a rotation/scaling background or an affine sprite, the
  line is drawn S times: each affine background without mosaic sampled at sub-pixel (x + i/S, y + j/S) from the line's
  internal reference point, in 1/(256 S²) texel. Down the sub-lines it follows the change from the line before (the reference
  point's step and PA / PC's), because games draw a perspective floor by rewriting the reference point and PA every line by
  H-blank DMA and PB / PD then say nothing; for a picture only rotated or scaled that change is PB / PD, and after a jump (the
  point moved more than a few line widths, PA / PC's length more than doubled or halved) or a line without the background PB /
  PD are used. Each affine sprite without mosaic is sampled at its matrix times the sub-pixel's distance from its centre, in
  the same OAM order, cycle budget and priorities as `RenderSprites`; text backgrounds, plain sprites and the windows (the OBJ
  window too) are the console's pixels repeated. The sub-pixels are composed as `Compose` does (two top layers,
  semi-transparent sprites, blending, brightness), and the layer switches (hidden layers, a layer in front) apply. Modes 0 and
  3-5, forced blank, the green swap and an HD pack keep the console's pixels (or no picture). Speed over 600 frames (`NesTest
  hiresshot --bench 600`): 2.5 ms a frame off, 12.5 ms at 4x in F-Zero: Maximum Velocity.
- **No BIOS needed, and faster boot.** The built-in clean-room BIOS skips the logo intro and starts the game at once
  (`Gba.Bios.cs` `Boot`). The user's original BIOS can be used optionally (`GbaBiosFile`).
- **Automatic save type.** The save type comes from the library ID string. Without one, it is detected from the first access, or
  from the `.sav` file's size (`GbaSave.Configure`, `LoadBattery`, `DmaLength`).
- **Deterministic real-time clock.** The RTC starts from the host's clock and is kept in states, so netplay peers and replays
  see the same time (`GbaGpio`).
- **Clean audio output.** Samples are interpolated to the host rate with DC removal (`GbaApu.Output.cs`).
- **Debugging and tool support.** Lag-frame detection (`LagFrame`), side-effect-free memory peek/poke, searchable RAM spaces and a
  RetroAchievements memory map (`Gba.Core.cs`).
- **State safety.** States are validated and rolled back on failure. They carry the BIOS identity, which prevents desyncs
  between BIOSes (`Gba.Core.cs` `LoadState`).
- **Layer switches.** `GbaPpu.View.cs`: BG0-BG3, OBJ and its four priority groups, windows and blending, per line before `Compose`; a layer in front is a pass after it. The BG priorities `Compose` uses are a per-line copy, so the registers stay the game's.
