# Game Boy and Game Boy Color core

The Game Boy (DMG) and Game Boy Color (CGB) are emulated by one core, `GbCore.GameBoy` in `src/GbCore`. It covers the
original Game Boy, the Game Boy Color in CGB mode, and the Game Boy Color running original Game Boy games in its DMG
compatibility mode (colourised with a compatibility palette). It has an SM83 CPU stepped one M-cycle per bus access, a
dot-by-dot PPU with a pixel FIFO, the four-channel APU with stereo output, the timer, serial port, joypad, OAM DMA and CGB
VRAM DMA, eight cartridge controllers (including the Game Boy Camera and the MBC7 tilt cartridge), and its own boot programs
so no Nintendo boot ROM is needed. Super Game Boy is not emulated (see [Variants](#variants)). The core was written
clean-room from public documentation and test-ROM sources: see [GBCORE.md](../../cleanroom/GBCORE.md),
[GBBOOT.md](../../cleanroom/GBBOOT.md) and [GBSENSORS.md](../../cleanroom/GBSENSORS.md). Per-game results are on the
[compatibility page](../compat/gb.md); the shared design is described in [How we build cores](../how-we-build-cores.md).

![Game Boy core: the SM83, boot program and DMA on the bus with the PPU, APU, timer, serial port, RAM and the cartridge mappers, camera and tilt sensor](../img/diagrams/core-gb.png)

Diagram source: [`diagrams/core-gb.txt`](../diagrams/core-gb.txt); the code it was drawn from is listed under the picture.

## At a glance

| Item | Value | Source |
|---|---|---|
| CPU | Sharp SM83, 1.048576 MHz M-cycles (4.194304 MHz T-cycles); CGB double speed 2.097152 MHz M-cycles | `src/GbCore/Sm83.cs`, `GameBoy.cs` `Tick` |
| Base clock | 4.194304 MHz "dots"; 4 dots per M-cycle, 2 at CGB double speed | `GameBoy.cs` `Tick` |
| Frame | 154 lines x 456 dots = 70224 dots; 4194304 / 70224 = 59.7275 fps (no PAL variant) | `GameBoy.cs` `DotsPerFrame`, `FrameRate`; `GbPpu.cs` |
| Resolution | 160 x 144, ARGB32 frame buffer | `GbPpu.cs` `Width`, `Height` |
| DMG shades | Greyscale (default) or classic green, a host setting | `GbPpu.Render.cs` `Greyscale`, `ClassicGreen` |
| CGB colour | RGB555 palette RAM, 8 BG + 8 OBJ palettes, widened to 8 bits by repeating the top bits; optional LCD colour correction (`LcdColours.Gbc`) | `GbPpu.Render.cs` `Color` |
| Audio | 2 pulse (CH1 with sweep), wave, noise; stereo via NR50/NR51; output at the host's sample rate (default 44100 Hz) | `GbApu.cs`, `GbApu.Output.cs` |
| Media | `.gb`, `.gbc` (and zips holding one); cartridge types 0x00-0x1E (ROM, MBC1, MBC2, MBC3, MBC5), 0x22 (MBC7), 0xFC (Camera), 0xFF (HuC1) | `GbCartridgeHeader.cs` |
| Max ROM | 8 MiB; smaller ROMs are mirrored up to a power of two of at least 32 KiB | `Mbcs/Mbc.cs` `Pad` |
| Save states | Own file header "GBSS" version 2 (the named format), Brotli payload; version 1 states of earlier builds load | `GameBoy.State.cs` |

## Timing and scheduling

The CPU drives time, in lockstep per bus cycle. There is no event scheduler and no catch-up:

- Every memory access and every internal cycle of an SM83 instruction calls `CpuRead`, `CpuWrite` or `CpuIdle`
  (`GameBoy.Core.cs`), and each of these first runs `Tick()` (`GameBoy.cs`): one M-cycle of everything except the CPU.
- `Tick()` advances, in order: the OAM DMA (`StepOamDma`, one byte per M-cycle), the timer (`GbTimer.Tick`, the 16-bit
  system counter +4), the PPU (`GbPpu.Step(dots)`, dot by dot), the APU (`GbApu.Step(dots)`), and the cartridge's
  `MCycle(dots)` when the cartridge counts time (`Mbc.Clocked`: MBC3's clock and the camera). `dots` is 4, or 2 at CGB
  double speed, because the PPU and APU keep their 4.194304 MHz clock while the CPU doubles.
- The APU's frame sequencer (DIV-APU) and the serial clock are not separate timers: `GameBoy.CounterChanged` watches falling
  edges of system-counter bits (bit 12, or 13 at double speed, for the 512 Hz DIV-APU; bit 8, or 3 for the CGB fast serial
  clock). A DIV write that clears the counter can therefore clock TIMA, the APU and serial, as on hardware.
- A frame ends in `RunFrame` (`GameBoy.cs`) when the PPU reaches the start of VBlank (`GbPpu.FinishFrame` sets
  `FrameReady`), or after 70224 dots while the LCD is off. The PPU draws into a back buffer and copies it to `FrameBuffer`
  at VBlank, so a host never sees half a frame; the first frame after the LCD is switched on is shown blank.
- Interrupts are checked between instructions in `Sm83.Step`; dispatch takes 5 M-cycles, and the vector is chosen after the
  high byte of PC is pushed, so a push onto IE (SP = 0x0000) can cancel it (Mooneye `ie_push`). A timer overflow that
  happens in the last cycle of an instruction is seen at that boundary (`GbTimer.PendingInterrupt`).
- DMA steals time as follows: OAM DMA runs alongside the CPU and blocks the bus it is reading from (see below). CGB
  general-purpose VRAM DMA copies everything at once and runs 8 M-cycles (16 at double speed) of `Tick` per 16-byte block
  while the CPU waits. HBlank DMA (`RunPendingHdma`) copies one block between instructions after each visible line's HBlank
  starts, and not while the CPU is halted.
- HALT runs idle M-cycles until `IE & IF` is non-zero; STOP and the CPU lock-up after an undefined opcode are handled in
  `StoppedCycle`. In STOP the clocks do not run (only the host's frame counter advances); after an undefined opcode the CPU
  is locked but video and sound keep running. The CGB speed switch (`SpeedSwitch`) pauses the CPU for 2050 M-cycles in which
  DIV does not count.
- The PPU's LY register and the LY=LYC comparison change 4 dots before the line starts on DMG timing and at dot 0 in CGB
  mode (`GbPpu.StartLine`, `LateLineEvents`), following TCAGBD's per-model tables.

## Memory map and buses

Address decoding is in `GameBoy.Read` / `Write` (`src/GbCore/GameBoy.Bus.cs`):

| Range | Contents | Notes |
|---|---|---|
| 0000-00FF (and 0200-08FF on CGB) | Boot ROM while mapped | Unmapped for good by a write to FF50 |
| 0000-7FFF | Cartridge ROM | Two precomputed bank offsets (`Mbc.ReadRom`); writes go to the MBC's registers |
| 8000-9FFF | VRAM, 8 KiB (2 banks on CGB, VBK) | Reads 0xFF and writes are dropped while the PPU is in mode 3 (reads also the M-cycle before) |
| A000-BFFF | Cartridge RAM / MBC registers | Disabled or missing RAM reads 0xFF |
| C000-CFFF | Work RAM bank 0 | |
| D000-DFFF | Work RAM bank 1 (1-7 on CGB, SVBK at FF70; 0 selects 1) | |
| E000-FDFF | Echo of C000-DDFF | |
| FE00-FE9F | OAM | Blocked during OAM scan and mode 3 with separate read and write windows; 0xFF during OAM DMA |
| FEA0-FEFF | Unused | 0x00 on DMG; on CGB the high nibble of the low address byte twice (revision E behaviour) |
| FF00-FF7F | I/O registers | Unmapped registers and unused bits read as 1 |
| FF80-FFFE | High RAM | |
| FFFF | IE | |

Bus behaviour that is modelled:

- **Open bus.** The model is "the internal bus is precharged high" (GBCTR 3.1): unmapped I/O and unused register bits read
  1, disabled cartridge RAM reads 0xFF. There is no last-value-on-the-bus open bus.
- **OAM DMA bus conflicts** (`GameBoy.Dma.cs`). A write to FF46 starts the copy two M-cycles later; it copies 160 bytes,
  one per M-cycle. While it runs, a CPU access on the same bus as the DMA's source (external bus or VRAM bus; on CGB work
  RAM has its own bus) reads the byte the DMA is moving and writes are dropped. OAM itself reads 0xFF. A new write restarts
  the transfer.
- **VRAM DMA (CGB, HDMA1-5).** General-purpose and HBlank modes, cancel with the remaining length readable in HDMA5;
  sources in VRAM or at E000 and above read 0xFF.
- **DMG OAM corruption bug** (`GbPpu.OamBug.cs`): an OAM access, or the 16-bit increment/decrement unit putting an OAM
  address on the bus (`INC rr`, `DEC rr`, `PUSH`, `POP`, interrupt dispatch, `LD A,(HL+)`), during OAM scan corrupts the row
  the PPU is reading, with Pan Docs' read and write formulas. Not on CGB hardware.
- There are no memory wait states on this hardware beyond the fixed M-cycle per access, and the core has none.

## CPU

`Sm83` (`src/GbCore/Sm83.cs`, `Sm83.Ops.cs`) is an interpreter with one `switch` on the opcode, plus a decoded CB-prefix
group. It is per-M-cycle in the sense that matters: every operand fetch, memory access and internal cycle goes through
`CpuRead` / `CpuWrite` / `CpuIdle` in the order of GBCTR chapter 7, so the rest of the console sees each bus cycle at the
right time. The opcode fetch the hardware overlaps with the previous instruction's last cycle is counted at the start of
each instruction instead, which gives the same sequence on the bus.

Notable details in the code:

- `EI` takes effect after the next instruction; `RETI` sets IME at once.
- The HALT bug (IME = 0 with an interrupt pending: the next fetch does not advance PC), including the `EI; HALT` case in
  which the handler returns to the HALT.
- HALT ends on `IE & IF` regardless of IME.
- STOP is two bytes; with KEY1 armed in CGB mode it performs the speed switch, otherwise it waits for a joypad line.
- The 11 undefined opcodes (0xD3, 0xDB, 0xDD, 0xE3, 0xE4, 0xEB, 0xEC, 0xED, 0xF4, 0xFC, 0xFD) lock the CPU until reset.
- DAA, the half-carry rules of `ADD SP,e` / `LD HL,SP+e`, and the always-zero Z flag of `RLCA`/`RRCA`/`RLA`/`RRA`.

Validation: there is no single-step JSON test suite for the SM83 in `tools/NesTest` (unverified that none exists elsewhere).
The CPU is checked through test ROMs run by `NesTest gbtest`: blargg `cpu_instrs`, `instr_timing`, `mem_timing`,
`mem_timing-2`, `halt_bug`, and the Mooneye acceptance tests (`tools/NesTest/GbTest.cs`).

## Video

`GbPpu` (`src/GbCore/GbPpu.cs`, `GbPpu.Render.cs`) runs one dot at a time:

- **OAM scan** (dots 0-79): one object checked every 2 dots, up to 10 per line, skipped while OAM DMA runs.
- **Pixel transfer** (mode 3): a background fetcher, an 8-pixel BG FIFO and an object FIFO, one step per dot. Mode 3
  starts with a 6-dot dummy fetch; SCX's fine scroll is taken when it ends (dot 85 of the line) and that many pixels are
  dropped. Each tile takes 6 dots: the tile number is read on the third dot (on the first for the line's first tile), the
  low bitplane on the fifth, the high bitplane on the sixth, then the tile is pushed when the FIFO is empty, so a plain
  line's mode 3 is 172 dots. The tile row is worked out from SCY again for each bitplane read, so writes between the reads
  mix rows (Mealybug `m3_scy_change`). Mode 3's length comes out of this, not from a table.
- **Objects**: an object stalls output for 6 dots plus the wait for the current BG fetch (Pan Docs' OBJ penalty algorithm):
  the BG fetcher runs during the wait and pauses for the object's own 6 dots. The object's low bitplane is read on the last
  dot of the stall and its high bitplane on the next dot, as the pixels move again, each with the object size (LCDC bit 2)
  of its own dot. An object left of the line's first tile (X below 8 minus SCX mod 8) is fetched 5 dots into its stall and
  the BG fetcher waits through all of it. On DMG, clearing LCDC bit 1 during a stall cancels the fetch and the pixels move
  on at once (Mealybug `m3_lcdc_obj_size_change`, `m3_lcdc_obj_en_change_variant`).
- **Window**: the window starts when the pixel counter equals WX (a WX already passed does not start it). WX 1-6 start it
  while the first tile is fetched, so their first visible window pixel leaves when WX 7's does; WX 0 is switched to before
  the fine scroll, which then applies to the window, one dot late when SCX mod 8 is not 0. WX reached again while the window
  is drawn puts out one pixel of colour 0 ahead of the next tile (`m3_wx_4_change`). LCDC bit 5 cleared while the window is
  drawn ends it after the tile in the FIFO, and the background goes on from a tile boundary; set again with WX ahead, the
  window starts again on its next row (`m3_lcdc_win_en_change_multiple`). Clearing LCDC bit 5 does not reset the WY
  condition on the Color either (the CGB C pictures of `m2_win_en_toggle` show the window back; Pan Docs says otherwise, see
  [errata](../errata.md)).
- **When a register write is seen** (`GbPpu.History.cs`): writes to LCDC, SCX, SCY, BGP, OBP0, OBP1 and WX reach the PPU at
  the start of the write's M-cycle, and each stage reads the register as it was a few dots before, from a 16-dot history:
  tile map read 0 dots (Color 2), tile data reads 0 (Color 2 for the low bitplane, 1 for the high), the pixel mixer's LCDC
  bits 0-1 5 (Color 6; on DMG the line's first pixel 4), the colour lookup 4 (Color 5), the window trigger 2, the window
  switched off 0, the object check 4, the object size 1 and 0 for the two bitplanes (Color 4 and 2), the fine scroll 0.
  The numbers come from the Mealybug Tearoom pictures, not from a document. The history is not saved (a loaded state
  starts it from the registers; only mode 3 reads it, after OAM scan has refilled it).
- **LCD output delay**: a pixel's colour is looked up 6 dots after it leaves the FIFO, so palette writes in mode 3 land
  where they do on hardware. On DMG a palette written in the dot a pixel is coloured shows old OR new (Mealybug
  `m3_bgp_change`).
- **HBlank interrupt**: raised 3 dots before STAT reads mode 0, in the last dot of an M-cycle for SCX mod 8 = 0, so fine
  scroll moves it as Mooneye `hblank_ly_scx_timing-GS` measures.
- **HBlank, VBlank** (lines 144-153), with LY reading 153 briefly and then 0 on line 153.
- **STAT interrupt line**: the OR of the selected conditions; only a rising edge requests the interrupt ("STAT blocking").
  The DMG's spurious STAT interrupt on a STAT write is modelled; CGB does not have it.
- **LCD on/off**: switching off blanks the picture and ends the frame; the first line after switching on has no OAM scan and
  a slightly late start; the first frame after switching on is not shown.
- **CGB**: VRAM bank 1 attributes (palette, bank, flips, BG-over-OBJ priority), BG/OBJ priority rules with LCDC bit 0 as
  master priority, object priority by OAM order unless OPRI selects DMG-style X priority (set for compatibility mode).

Key registers (all in `GameBoy.Bus.cs` `ReadIo` / `WriteIo`):

| Address | Name | Status | Notes |
|---|---|---|---|
| FF40 | LCDC | Implemented | LCD on/off transitions, window disable on CGB resets the WY match |
| FF41 | STAT | Implemented | Mode, LY=LYC flag (frozen while the LCD is off), interrupt selects, DMG write glitch |
| FF42/43 | SCY/SCX | Implemented | Read live by the fetcher |
| FF44 | LY | Implemented | Model-specific change point |
| FF45 | LYC | Implemented | |
| FF46 | DMA | Implemented | See bus section |
| FF47-49 | BGP, OBP0, OBP1 | Implemented | DMG write glitch; on CGB hardware index the CGB palettes |
| FF4A/4B | WY/WX | Implemented | Window line counter, WX < 7 handling |
| FF4C | KEY0 | Implemented | Writable only while the boot ROM is mapped; bit 2 selects compatibility mode |
| FF4D | KEY1 | Implemented | Speed switch |
| FF4F | VBK | Implemented | Readable in compatibility mode too |
| FF51-55 | HDMA1-5 | Implemented | General-purpose and HBlank DMA |
| FF56 | RP (infrared) | Partial | Stored; always reports no light received |
| FF68-6B | BCPS/BCPD, OCPS/OCPD | Implemented | Auto-increment even when a write is blocked in mode 3 |
| FF6C | OPRI | Implemented | Writable only while the boot ROM is mapped |
| FF70 | SVBK | Implemented | |
| FF72-75 | Undocumented CGB registers | Implemented | Stored with their documented masks |
| FF76/77 | PCM12/PCM34 | Implemented | Channel digital outputs |

## Audio

`GbApu` (`src/GbCore/GbApu.cs`, `GbApu.Output.cs`) is stepped in `Tick` with the same dot count as the PPU:

- **Channels**: pulse dividers clocked every 4 dots, the wave divider every 2 dots, the noise timer by dots; all period
  dividers are up-counters reloaded from the period register on overflow. Length timers, envelopes and the CH1 sweep are
  clocked by the DIV-APU event (steps 0-7: length on even steps, sweep on 2 and 6, envelope on 7).
- **Obscure behaviour modelled**: a pulse channel outputs 0 until its first duty step after power on; the extra length clock
  on an NRx4 write when the next step does not clock lengths; the envelope timer adjustment when triggered just before step
  7; the CH1 sweep's negate-then-positive disable; DMG wave RAM corruption when CH3 is retriggered as it reads; the DMG's
  restricted CPU access to wave RAM while CH3 plays; the wave channel's start delay (`WaveTriggerDelay = 3`, a constant set
  from test results per GBCORE.md); NR52 power-off clearing registers but not wave RAM (and not DMG length timers).
- **Mixer**: each channel's 4-bit output goes through its DAC as an analog level (`1 - out / 7.5`), is panned by NR51 and
  scaled by NR50, then a high-pass filter per side removes the DC offset (charge factor 0.999958 per dot on DMG, 0.998943 on
  CGB, from Pan Docs).
- **Resampling**: the output is averaged over each host sample period (a box filter, `_sampleClock` against 4194304 Hz)
  and pushed into a 16384-frame stereo ring buffer. `ReadSamplesStereo` gives interleaved left/right; `ReadSamples` gives a
  mono mix. During speculative frames (run-ahead, rollback) output is discarded at the source.

The APU registers FF10-FF3F (NR10-NR52 and wave RAM) are all implemented, with a read mask for write-only and unused bits
(`GbApu.ReadMask`).

## Cartridges, mappers and save types

The header type byte (0x0147) picks the controller (`GbCartridgeHeader.Parse`, `Mbc.Create`). Any other type is refused
with "Unsupported Game Boy cartridge type 0xNN".

| Type bytes | Controller | Features | File |
|---|---|---|---|
| 0x00, 0x08, 0x09 | No MBC | Optional 8 KiB RAM, always mapped | `Mbcs/RomOnly.cs` |
| 0x01-0x03 | MBC1 | 5+2-bit banking, mode bit; MBC1M multicarts detected by the boot logo in each 256 KiB quarter | `Mbcs/Mbc1.cs` |
| 0x05, 0x06 | MBC2 | 512 x 4-bit built-in RAM, mirrored; upper nibble reads 1 | `Mbcs/Mbc2.cs` |
| 0x0F-0x13 | MBC3 (+TIMER), MBC30 | 7-bit ROM bank, RAM banks 0-3 (0-7 for 64 KiB MBC30 RAM), real-time clock with latch | `Mbcs/Mbc3.cs` |
| 0x19-0x1E | MBC5 (+rumble) | 9-bit ROM bank, 4-bit RAM bank; on rumble carts bit 3 drives the motor | `Mbcs/Mbc5.cs` |
| 0x22 | MBC7 | Two-axis accelerometer (tilt input) and a 93LC56 serial EEPROM (256 bytes) as the save | `Mbcs/Mbc7.cs` |
| 0xFC | Game Boy Camera / Pocket Camera | 128 KiB RAM, A000-A035 registers, M64282FP sensor processing, capture timing | `Mbcs/PocketCamera.cs`, `Mbcs/GbCameraSensor.cs` |
| 0xFF | HuC1 | 6-bit ROM bank, 2-bit RAM bank, infrared register (no light received) | `Mbcs/HuC1.cs` |

Save handling:

- Battery RAM is saved as a `.sav` (`GetBatteryRam` / `LoadBatteryRam`). MBC3 with a clock appends the common 48-byte RTC
  trailer (running and latched registers plus a Unix time), so saves from other emulators load.
- The MBC3 clock runs on emulated time (one second per 4194304 base clocks), so runs are deterministic; the host adds the
  time the game was closed with `AdvanceRtc` (capped at two day-counter wraps).
- A new cartridge's RAM, and RAM without a battery on a power cycle, holds 0xFF rather than zeros (a fix for Famista 3,
  whose plain-sum save checksum accepted all-zero RAM; commit `9bb8d46`, comment in `Mbcs/Mbc.cs`).
- Header RAM size code 0x01 (unused in Pan Docs) gets a 2 KiB bank for homebrew.
- Camera pictures come from the host through `NesCore.Sensors.ICameraSource` (the built-in test pattern by default, and
  always in netplay); tilt travels in input frame bytes 1-4 (`GbInputLayout`), so movies and netplay carry it. The
  choices made where the documents are silent are listed in [GBSENSORS.md](../../cleanroom/GBSENSORS.md).

## Firmware

No firmware is required. `GameBoy.Load(rom, bootRom)` supports three starts:

1. **Direct start (default).** `SetPostBootState` (`GameBoy.Boot.cs`) sets the CPU registers, I/O registers, DIV's internal
   counter (DMG 0xABC8, CGB game 0x1E98, DMG game on CGB 0x2674, each calibrated against Mooneye `boot_div`), the sound
   registers the boot chime leaves, the palettes and the PPU's position (line 153, LY = 0) as Pan Docs and TCAGBD give
   them, and the header's logo unpacked in VRAM tiles 1-24 with the ® mark in tile 0x19 (`UnpackLogo`; test programs
   such as Mealybug draw their objects with it; the boot ROM's logo tile map is not written, unverified), and starts at
   0x0100. For DMG games on CGB it sets KEY0 compatibility mode, OPRI and compatibility palette ID 0.
2. **BeamRacer's own boot programs** (`GbBootRoms`, sources `src/GbCore/Boot/dmg.s` 256 bytes and `cgb.s` 2304 bytes,
   assembled by `NesTest gbboot build` into `GbBootRoms.Data.cs`). They show a short BeamRacer intro and hand over in the
   same state. They do not show, read or check the Nintendo logo, do not lock up on a bad header checksum, and do not use
   the title-checksum palette table.
3. **The user's original boot ROM** (256-byte DMG or 2304-byte CGB), chosen per model in the apps' Game Boy settings; it
   then decides the model.

The boot ROM image is `[NonState]` and is not in save states; the post-boot state is. The README states the setting
locations (desktop Emulation > Game Boy, Android Menu > Game Boy).

## Save states

- `SaveStateRaw` / `LoadStateRaw` use NesCore's reflection serializer (`StateSnapshot`) over every field of the console,
  excluding the ROM array and fields marked `[NonState]` (frame buffers, host settings, the boot ROM image, the audio ring).
- The file format (`SaveState`) is a 16-byte header (magic "GBSS", version 2, ROM CRC32, layout signature) and a
  Brotli-compressed payload capped at 4 MiB when loading. Version 2 is NesCore's named format (`StateFormat.cs`): later
  builds load it by field name, a field the state lacks getting its power-on value. Version 1 files (the raw format of the
  builds before 2026-12-31) load through the layouts of those builds, recovered from the git history into
  `Resources/state-layouts.txt.gz` (52 commits, 9 layouts, `Resources/state-layouts.md`). A state for another game or a
  later format version is refused with a message; a damaged file is reported as "Damaged save state". `NesTest statecompat`
  loads DMG and Color states of the program `statecompat --makegbrom` writes, made by the last raw-format build
  (`fixtures/States/gb`), and checks that they run on with the same picture and work RAM.
- After loading, `StateIsConsistent` checks ranges (PPU line/dot, FIFO counters, DMA indices, APU steps, banking offsets,
  WRAM/VRAM banks); a state that fails is rolled back and refused.
- The camera keeps the scene of a capture in progress in its state, so a state loaded mid-capture finishes with the same
  picture.
- `StateHash` (netplay desync check) covers CPU, clocks, interrupt and timer registers, PPU position and palettes and every
  RAM, and leaves out the audio filter (which depends on the host's sample rate).

## Testing

| Command | What it runs | Stated result |
|---|---|---|
| `NesTest gbtest [--only x] [--boot builtin]` | blargg `cpu_instrs`, `instr_timing`, `mem_timing`, `mem_timing-2`, `halt_bug`, `dmg_sound`, `cgb_sound`, `oam_bug`; Mooneye acceptance, emulator-only and misc (model from the file name; DMG0, MGB, SGB, SGB2 and CGB0 tests are skipped as "model not emulated"); dmg-acid2 (DMG and CGB) and cgb-acid2; Mealybug Tearoom (DMG against "DMG-blob", CGB against "CPU CGB C"; the four CGB pictures that are a placeholder are skipped); post-boot VRAM; state round trip, determinism, MBC checks, camera and tilt checks | 2026-12-31, the fetcher and FIFO rework: 358 checks, 10 failed. blargg all pass except `oam_bug` 7/8; Mooneye acceptance 66/66, emulator-only 28/28, misc 5/5; acid2 3/3; Mealybug DMG 20/24, CGB 22/27; boot VRAM 6/6; states, determinism, MBC, camera and tilt all pass. Before the rework (main `6c36c25`): 33 failed, Mealybug DMG 6/24, CGB 13/27. Earlier Before (main `aa9c685`): 352 checks, 55 failed (Mooneye acceptance 65/66, Mealybug DMG 2/24, CGB 0/31). With `--boot builtin`: 358 checks, 41 failed (Mealybug DMG 3/24 and CGB 9/27, as the intro leaves its own tiles rather than the ® mark; Mooneye `hblank_ly_scx_timing-GS` fails, as the intro hands over 2 dots from the direct start). |
| `NesTest gbboot [--original dmg.bin cgb.bin]` | Built-in boot program bytes match their sources; state at 0x0100 compared field by field with the direct start for each model and cartridge kind | Commit `3ec274f`: 8 header cases, same state apart from VRAM, the PPU pixel pipeline, a 2-dot LCD position and silent channel timers (documented in GBBOOT.md) |
| `NesTest gbsensortest` | Camera registers, capture timing, sensor processing, MBC7 latch and EEPROM, states, movie determinism | No recorded counts |
| `NesTest coretest` (`CoreTest.Gb.cs`) | Rewind, run-ahead, rollback netplay, movies with a power cycle, RAM search, achievement memory, through `IConsoleCore`, on DMG and CGB; a netplay handshake between the two models must be refused | No recorded counts |
| `NesTest baseline check tools/NesTest/baselines/gb-library.json` (and `gbc-library.json`) | No-Intro set regression: hashes of work RAM and picture at frames 600, 1800, 3000 | Commit `41c83cd`: 1051 GB and 928 GBC entries, identical on a second run. The baselines record load errors for 2 GB and 6 GBC entries (unsupported cartridge types, below). |
| `NesTest compat --json docs/site/data/compat` on the No-Intro GB and GBC sets | 60 s per game with scripted input | 2026-12-31, after the fetcher and FIFO rework: GB 1048 of 1051 ok (2 unsupported, 1 frozen), GBC 918 of 928 ok (6 unsupported, 2 blank at the end, 2 frozen), the same statuses and layer checks as main `6c36c25` the same day; 5 GB and 5 GBC games end on slightly different pictures (mid-line timing; which is right is unverified). |
| `NesTest gbframes`, `gbshot`, `gbsensorshot` | Speed and screenshots | Tools, not pass/fail. 3600 frames, before (`6c36c25`) and after the rework: Tetris 551 / 574 fps, Super Mario Land 550 / 523, Pokemon Red 508 / 495, Pokemon Crystal 529 / 496, Wario Land 3 452 / 435 (a shared PC, so a few per cent is noise). |

## Accuracy notes and known gaps

- **Super Game Boy not emulated.** The header's SGB flag is parsed (`GbCartridgeHeader.SgbFlag`) but nothing uses it: no SGB
  borders, palettes or packet commands, and Mooneye SGB/SGB2 tests are skipped (`tools/NesTest/GbTest.cs` `MooneyeModel`).
- **Unsupported cartridge types**: HuC3 (0xFE), TAMA5 (0xFD), MBC6 (0x20), MMM01 and any other type are refused. The
  baselines name the affected games: Tamagotchi - Osutchi to Mesutchi (0xFD), Pocket Family GB and GB 2, Robopon Sun,
  Robot Poncots Comic Bom Bom / Moon / Star (0xFE), Net de Get (0x20) (`tools/NesTest/baselines/gb-library.json`,
  `gbc-library.json`).
- **No title-checksum compatibility palettes.** Every DMG game on a CGB gets palette ID 0 (colours from dmg-acid2's CGB
  reference), because the table's only published source is the boot ROM (`GbCompatPalettes.cs`, GBCORE.md, GBBOOT.md).
- **Model revisions.** DMG behaviour follows DMG ABC and CGB follows the CGB C/E documents (FEA0-FEFF as revision E,
  Mealybug against "CPU CGB C"); DMG0, MGB, SGB, CGB0 and the GBA's CGB mode are not separate models (`GbTest.cs`).
- **No link cable or infrared partner.** Serial transfers with the internal clock shift in 1s (SB ends 0xFF); with the
  external clock they wait forever; the CGB IR port and HuC1 IR never see light (`GbSerial.cs`, `GameBoy.Bus.cs`,
  `Mbcs/HuC1.cs`). No Game Boy Printer. Netplay is one console with only the host's buttons (README).
- **Wave RAM at power on** is zero, not the DMG's power-on pattern (comment in `GbApu.Reset`).
- **Rumble** is exposed by the core (`GameBoy.Rumble`) but no host code reads it (no references outside `src/GbCore`
  found by search).
- **CGB colours** are shown as raw RGB555 widened to 8 bits; there is no LCD colour-correction option in the core.
- **Speed switch pause**: the 2050 M-cycles of the speed switch do not call the cartridge's `MCycle`, so an MBC3 clock or a
  camera capture does not advance during them (`GameBoy.cs` `SpeedSwitch`; a few hundred microseconds per switch).
- **Camera**: gain, offset, zero calibration and Vref are stored but have no effect; the picture is written all at once when
  the capture ends; the EEPROM of MBC7 is ready instantly (GBSENSORS.md "Choices").
- **Boot programs vs. direct start**: VRAM holds the intro's tiles (not the logo and ® mark of the direct start) and the
  LCD position differs by 2 dots at hand-over (GBBOOT.md "What differs").
- **Test failures** (`gbtest`, 2026-12-31): blargg `oam_bug` `7-timing_effect` (the corruption pattern for some timings;
  the test prints its table and times out) and 9 Mealybug pictures: DMG 4 (`m3_lcdc_obj_en_change_variant` 32 pixels,
  `m3_lcdc_tile_sel_win_change` 64, `m3_lcdc_win_en_change_multiple_wx` 597, `m3_wx_6_change` 13810) and CGB 5
  (`m3_lcdc_tile_sel_change` 520, `m3_lcdc_tile_sel_change2` 408, `m3_lcdc_tile_sel_win_change` 260,
  `m3_lcdc_tile_sel_win_change2` 401, `m3_scy_change` 296). Not modelled: the Color's TILE_SEL glitches that Mealybug's
  notes describe (a bitplane read on the dot bit 4 changes returns the tile number or other data; a first try made the
  pictures worse and was left out), WX 6 changed mid-line, and the window that seems to start one dot later after an
  object at X 4 (unverified).
- **Audio**: the output is a box-filtered average per host sample with a simple high-pass; there is no band-limited
  synthesis (`GbApu.Output.cs`).

## Improvements on the original hardware

- **HD packs** ([HD packs](../tools/hd-packs.md)): while a pack or Record HD pack is attached, every pixel the fetchers push
  carries its tile source through the FIFOs and the LCD delay, and the winner of the mix is recorded (`GbPpu.Hd.cs`; the
  compositor and recorder are shared, `NesCore/HdPacks`). The palette key is the palette register or palette RAM, not the
  app's DMG shades. With nothing attached the PPU tests one field per pushed tile and per pixel and the picture is the same
  (`NesTest hdtiletest`).
- **Cheat codes** ([Cheat codes](../tools/cheat-codes.md#game-boy-and-game-boy-color)): GameShark RAM codes are written before
  each frame; Game Genie and raw ROM codes replace what the CPU and the OAM DMA read from the cartridge (`GameBoy.Cheats.cs`,
  `GameBoy.Bus.cs`, `GameBoy.Dma.cs`), with no cost when none is on.
- **Optional enhancements** ([manual](../manual/enhancements.md)), off by default: "Remove sprite limit" draws objects past
  the 10 a line (`GbPpu.ScanExtraObject`, `ExtraPixel`); "Overclock CPU" gives the CPU held extra time at line 143's HBlank,
  ending at an OAM DMA (`GameBoy.Enhance.cs`); "Colour correction" maps Color colours with the Pan Docs formula
  (`LcdColours.Gbc`).
- **No boot ROM needed, no logo check.** Games start directly in the documented post-boot state, or through BeamRacer's own
  intro; neither checks the Nintendo logo nor locks up on a bad header checksum (`GameBoy.Boot.cs`, `GbBootRoms.cs`).
- **Model choice.** Auto, DMG or CGB per user setting (`GbModel`, `GameBoy.RequestedModel`), so any DMG game can be run on
  the Color in compatibility mode, or a dual-mode game on the original Game Boy.
- **DMG shades.** Neutral greyscale by default, or the classic green (`GbPpu.Greyscale`, `ClassicGreen`; `DmgPalette`).
- **Stereo output** at the host's sample rate, with speculative-frame audio dropped (`GbApu.Output.cs`).
- **Deterministic real-time clock** on emulated time, advanced by the time the game was closed (`Mbc3.AdvanceRtc`), so
  movies and netplay stay in sync.
- **Camera and tilt from host devices.** A webcam, picture file or test pattern feeds the Game Boy Camera; keys, a stick,
  the mouse or a phone's gravity sensor feed MBC7 tilt (`NesCore.Sensors`, see ARCHITECTURE.md "Cartridge sensors").
- **No half-drawn frames.** The PPU presents complete frames at VBlank (`GbPpu.FinishFrame`).
- **Save states, rewind, run-ahead, rollback netplay, movies, RAM search and RetroAchievements** through `IConsoleCore`
  (`GameBoy.Core.cs`), with a lag-frame flag for movies (`LagFrame`: the frame never read P1).
- **Debug views through the shared interfaces.** Sprites (OAM), both VRAM tile banks, the background and window maps, colour RAM
  or the DMG palettes, the four sound channels with their waveform history and a debug mute, and the memory spaces
  (`GameBoy.Inspect.cs`, `GbPpu.Inspect.cs`, `GbApu.Inspect.cs`; see docs/DEBUG.md). The desktop Pattern, Nametable, Audio and
  Memory viewers show them ([Viewers](../tools/viewers.md)).
- **Safer battery RAM default.** Fresh cartridge RAM holds 0xFF so games format their save instead of trusting an all-zero
  one (`Mbcs/Mbc.cs`).
- **Layer switches.** `GbPpu.View.cs`: BG, window and OBJ hidden or in front, the OBJ behind-BG bit and the Color BG priority ignored, at the mix of each dot (`ViewMix`, taken only when a switch is set).
