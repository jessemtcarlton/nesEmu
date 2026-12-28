# Clean-room specification

This document is the only input for the clean-room implementation of the stubs listed below. Every stub currently throws
`NotImplementedException("cleanroom: <name>")`. It states, per stub:

1. the **contract** with the surrounding code (who calls it, when, what it must read/write),
2. the **hardware behaviour** to implement, paraphrased from public documentation (sources linked in each section),
3. **requirements** where our accuracy targets pin down something the documentation leaves open (each with the test that
   checks it), and
4. the **tests** that exercise it.

Do not consult the git history of these files or other emulators' source code. The pre-clean-room results that the new code
must reproduce are in [BASELINE.md](BASELINE.md).

Conventions used below:

- "Cycle n" is a CPU cycle numbered by `Nes.CycleCount` **after** `StartCycle` has incremented it for that cycle.
- **APU parity**: an odd-numbered cycle is an APU *get* cycle, an even-numbered cycle a *put* cycle. This alignment is fixed
  (power-on alignment is random on hardware; ours is not). Requirement: everything that depends on get/put (DMA, $4016 strobe,
  frame counter, $4015 acknowledge) uses this same parity. Checked by AccuracyCoin (Controller Strobing 3/4, Frame Counter IRQ
  6/7/A-D, DMA Landing on Write 5/7/8) and by the stored baselines.
- Test ROMs live only in `C:\repos\nes\testroms` (gitignored, read-only). NesTest commands are run from `C:\repos\nes` so that
  `testroms\` resolves.
- NesTest commands that run any emulation at all (every command below except pure unit checks) go through `StartCycle`,
  `EndCycle`, `PollInterrupts`, the frame counter and the length counters on every cycle, so **all** of them fail until those
  stubs exist. The per-stub lists name the tests that are *sensitive* to the details of that stub.

## Source documents

| Short name | URL / location |
|---|---|
| NESdev DMA | https://www.nesdev.org/wiki/DMA |
| NESdev DMC | https://www.nesdev.org/wiki/APU_DMC |
| NESdev Frame Counter | https://www.nesdev.org/wiki/APU_Frame_Counter |
| NESdev Length Counter | https://www.nesdev.org/wiki/APU_Length_Counter |
| NESdev Sprite evaluation | https://www.nesdev.org/wiki/PPU_sprite_evaluation |
| NESdev CPU interrupts | https://www.nesdev.org/wiki/CPU_interrupts |
| NESdev Cycle reference chart | https://www.nesdev.org/wiki/Cycle_reference_chart |
| NESdev CPU pinout | https://www.nesdev.org/wiki/CPU_pinout |
| NESdev RAMBO-1 | https://www.nesdev.org/wiki/RAMBO-1 |
| blargg APU 2005 | `C:\repos\nes\testroms\blargg_apu_2005.07.30\readme.txt` and `tests.txt` (nes-test-roms, https://github.com/christopherpow/nes-test-roms) |
| apu_reset | `C:\repos\nes\testroms\apu_reset\readme.txt` |
| cpu_interrupts_v2 | `C:\repos\nes\testroms\cpu_interrupts_v2\readme.txt` |
| sprite_overflow_tests | `C:\repos\nes\testroms\sprite_overflow_tests\readme.txt` |
| dmc_dma_during_read4 | header comments of `C:\repos\nes\testroms\dmc_dma_during_read4\source\*.s` |
| AccuracyCoin | `C:\repos\nes\testroms\accuracycoin\README.md` (https://github.com/100thCoin/AccuracyCoin); `AccuracyCoin.asm` next to it documents each test |

---

## 1. CPU cycle and master clock split (`src/NesCore/Nes.cs`)

Stubs: `void InitClocks()`, `bool ClocksAreConsistent()`, `void StartCycle(bool forRead)`, `void EndCycle(bool forRead)`.

### Contract

- Every CPU bus cycle is `StartCycle(forRead)` → the bus access (`ReadBus`/`WriteBus`, or a DMA access) → `EndCycle(forRead)`.
  Callers: `CpuRead`, `CpuReadOpcode`, `CpuWrite`, and the DMA unit (section 2) for each cycle it steals.
- `StartCycle` must, in this order:
  1. set `CycleIsWrite = !forRead` (read by `Mapper.CpuCycle` implementations, e.g. J.Y. Company);
  2. advance `MasterClock` by the part of the cycle that precedes the bus access;
  3. increment `CycleCount`;
  4. call `RunPpu()` (catches the PPU up to `MasterClock - PpuOffset` in steps of `_ppuDiv`);
  5. call `UpdateStrobePin()` (controller strobe output; uses the new `CycleCount` parity);
  6. call `Mapper.CpuCycle()`;
  7. call `Apu.Step()`.
- `EndCycle` must advance `MasterClock` by the rest of the cycle, call `RunPpu()`, then `Cpu.PollInterrupts()`.
- `InitClocks()` is called from `PowerOn()` after `Region` is final and before the chips are reset. It must set `_ppuDiv`
  (master clocks per PPU dot) and whatever the split needs. `Region` can change only through `PowerOn` (cartridge load,
  `SetRevisions`) or a state load.
- Save states: `MasterClock`, `_ppuClock`, `_ppuDiv`, `PpuOffset` and `CycleCount` are serialized (reflection over all instance
  fields, see `SaveState.cs`; mark derived-only fields `[NonState]`). After a state load nothing calls `InitClocks()`, so any
  split value you keep in a field must be serialized or derived from `Region` when used. `ClocksAreConsistent()` is used by
  `StateIsConsistent()` (states from files and netplay peers are untrusted): return false when the divider state does not match
  `Region`, so a crafted state cannot make `RunFrame` loop forever.
- `PpuOffset` (default 1) is not part of the stub; keep using it as is.

### Hardware behaviour

- Master clock: NTSC 21.477272 MHz, PAL 26.601712 MHz, Dendy like PAL. CPU clock = master ÷ 12 (NTSC), ÷ 16 (PAL), ÷ 15
  (Dendy). PPU dot = master ÷ 4 (NTSC), ÷ 5 (PAL, Dendy). (NESdev Cycle reference chart.)
- A CPU cycle starts when M2 goes low; reads are sampled while M2 is high and write data is driven during φ2. M2 duty on
  2A03E/G/H is 15/24 (high for the last 5/8 of the cycle), on the letterless 2A03 17/24, on the PAL 2A07 19/32. (NESdev CPU
  pinout.) So the point at which the PPU "sees" a CPU access lies inside the cycle, not at its start.

### Requirements (accuracy decisions)

The point in the cycle at which the bus access happens, measured in master clocks from the start of the cycle (the remainder
of the cycle follows the access):

| Region | cycle length | read: before / after access | write: before / after access |
|---|---|---|---|
| NTSC | 12 | 5 / 7 | 7 / 5 |
| PAL | 16 | 7 / 9 | 9 / 7 |
| Dendy | 15 | 6 / 9 | 8 / 7 |

All DMA cycles (including the OAM DMA's $2004 writes) use the *read* split. These numbers, together with `PpuOffset = 1`,
fix the CPU/PPU phase that the VBL/NMI timing tests and every stored per-ROM hash depend on.

### Tests

- testsuite: ppu_vbl_nmi (all 10, esp. `02-vbl_set_time`, `03-vbl_clear_time`, `05-nmi_timing`, `06-suppression`,
  `07-nmi_on_timing`, `08-nmi_off_timing`), vbl_nmi_timing (7), blargg_ppu_tests_2005.09.15b, cpu_interrupts_v2,
  `C:\repos\nes\testroms\nmi_sync`, dmc_dma_during_read4 (`dma_2007_read`, `double_2007_read` print results that depend on
  CPU-PPU sync), pal_apu_tests (PAL split).
- accuracycoin (PPU timing pages, "$2002 Flag Timing", "$2007 Stress Test").
- revisiontest (PAL/Dendy region switching, Dendy timing), statetest, statecompat, netplaytest, rollbacktest, runaheadtest,
  debugtest (all need bit-identical repeatable timing), `baseline check` of both stored baselines.

---

## 2. DMA unit (`src/NesCore/Nes.cs`)

Stubs: `void ResetDma()`, `void StartOamDma(byte page)`, `public void StartDmcDma()`, `public void StopDmcDma()`,
`internal void ProcessPendingDma(ushort readAddress, bool opcodeFetch)`. Field kept as contract: `internal long DmaEndCycle`.

### Contract

- `ResetDma()`: from `PowerOn()` and `Reset()` (reset button); no DMA pending afterwards.
- `StartOamDma(page)`: from `WriteBus` during the $4014 write cycle (also from `DebugWriteWithSideEffects`, i.e. Lua writes;
  those happen outside CPU cycles). Schedules an OAM DMA from `page << 8`.
- `StartDmcDma()`: from `Apu` (inside `Apu.Step`, i.e. inside `StartCycle` of some cycle, possibly a cycle the DMA unit itself
  is running) when the DMC wants a sample byte. The address to fetch is `Apu.DmcReadAddress` *at the time of the fetch*.
  After the fetch the DMA unit must call `Apu.SetDmcReadBuffer(value)` (which advances the address and may request the next
  DMA or call `StopDmcDma`).
- `StopDmcDma()`: from `Apu` when a requested DMC fetch is cancelled (a $4015 disable that lands after its 2-3 cycle delay while
  a fetch is outstanding; also reached through the implicit abort of section 5). Must be harmless when nothing is pending.
- `ProcessPendingDma(readAddress, opcodeFetch)`: called at the start of **every** CPU read (`CpuRead` with `opcodeFetch=false`,
  `CpuReadOpcode` with `true`), before the read's own `StartCycle`, and on PAL also by `Cpu.Interrupt()` with
  `opcodeFetch=true` at the start of an interrupt sequence. It must return immediately (a single field test) when nothing is
  pending: it is on the hottest path of the emulator. When a DMA is pending and may halt here, it performs all the stolen
  cycles itself (each as `StartCycle(true)` / access / `EndCycle(true)`), and returns; the caller then performs the halted read
  as a normal cycle. Writes never call it: a pending DMA waits for the next read.
- Bus helpers available: `ReadBus(addr)` (full read with side effects; updates `OpenBus` and the internal data bus
  `_internalBus`), `WriteBus(addr, value)`, `OpenBus` (external data bus), `_internalBus` (2A03 internal bus, source of $4015
  bit 5), `ReadPort(line, peek:false)` (clocks a controller port, returns its low bits), `Apu.ReadStatus()` (the $4015 read
  with its frame-IRQ acknowledge), `Apu.DmcReadAddress`, `Apu.SetDmcReadBuffer`.
- `DmaEndCycle`: set to `CycleCount` at the end of every `ProcessPendingDma` call that stole cycles. The CPU's
  SHA/SHX/SHY/SHS emulation tests `DmaEndCycle == CycleCount - 1` to know that the halted read right before its write was
  preceded by a DMA (AccuracyCoin "Unofficial Instructions: SHA/SHS/SHX/SHY", error 7).
- Debugger / Lua: DMA accesses are not reported through `OnBusWatch` (only CPU accesses are). DMA cycles do count in
  `CycleCount` (debugger cycle stepping), and the PPU/APU/mapper/interrupt polling run on every DMA cycle through
  `StartCycle`/`EndCycle`.
- Save states are taken between instructions, so only *pending* DMA state (requested, not yet started) has to survive a
  state; it must be stored in plain serializable fields (primitives/arrays). Old save states carry DMA fields under names the
  new code will not have: they are skipped on load (`StateFormat.cs`), which is acceptable.

### Hardware behaviour (NESdev DMA, NESdev DMC, AccuracyCoin, blargg)

General:
- The DMA unit alternates get (read) and put (write) cycles. It can only halt the CPU on a CPU read cycle; on a write cycle it
  keeps retrying, so read-modify-write instructions can delay it by 2 cycles and interrupt sequences by up to 3.
- The halt costs one cycle. While halted, the 2A03 CPU repeats the read it was attempting on every no-op DMA cycle (halt,
  DMC dummy, alignment); these repeated reads have their side effects ($2002, $2007, $4015, $4016/$4017). When the DMA is done,
  the CPU performs its read.
- 2A07 (PAL): DMA only halts the CPU on the first cycle of an instruction (opcode fetch), which avoids the register conflicts;
  on 2A07, $4000-$401F registers are not activated by DMA addresses unless the CPU itself reads that range, and joypads are not
  clocked through the other joypad's low address bits. (NESdev DMC "2A07", NESdev DMA "Register conflicts".) Our PAL model:
  halt only where `opcodeFetch` is true (opcode fetch, or the first read of an interrupt sequence).

OAM DMA:
- A $4014 write schedules OAM DMA, halting the CPU on the first read cycle after the write. Structure: halt, optional
  alignment cycle, then 256 get/put pairs (read source byte, write it to $2004). 513 cycles, 514 with alignment.
- It copies from the most recently written page: two writes before the halt (`INC $4014`) produce one DMA using the second
  value (AccuracyCoin "INC $4014").
- OAM DMA yields to DMC DMA.

DMC DMA:
- Load DMA (after a $4015 enable with an empty buffer): halts on a get cycle; normally 3 cycles (halt, dummy, get), 4 if an
  alignment cycle is needed. Reload DMA (buffer emptied by the output unit): scheduled for a put cycle; normally 4 cycles (halt,
  dummy, alignment, get); if delayed by 1/2/3 cycles it takes 3/4/3. A dummy cycle always follows the halt; an alignment cycle
  follows only if the next cycle is not a get. Overall 3 or 4 cycles (2 in the OAM-overlap case).
- Explicit abort: clearing $4015 bit 4 during the APU cycle before a reload would be scheduled starts a DMA that is aborted
  after one cycle (a single halted cycle). If a write cycle delays the halt, that aborted DMA does not happen at all (no cycle
  is stolen). Implicit abort: see section 5. (NESdev DMA "DMC DMA bugs".)
- DMC DMA during OAM DMA: the two only interact when both want the bus on the same cycle; DMC wins and OAM retries the next
  cycle. Usually +2 cycles (one for the DMC get, one to realign OAM); 2 at the start of OAM DMA; 1 on the second-to-last OAM
  put; 3 beyond the end when it hits the last put. (NESdev DMA "DMC DMA during OAM DMA".)
- The DMC fetch drives the external data bus (`OpenBus`) but not the 2A03 internal bus (`_internalBus`) (AccuracyCoin
  "Internal Data Bus" 2; "DMA + Open Bus"; "Instruction Timing" 1).

Register conflicts (2A03):
- $4000-$401F decoding uses address bits 4-0 from the DMA address and bits 15-5 from the halted CPU's address. So while the CPU
  is halted on a read in $4000-$401F, every DMA read also selects the register `$4000 | (dmaAddress & $1F)`; when the CPU is
  halted elsewhere, a DMA read whose own address is in $4000-$401F reaches no register and returns open bus.
- $4015 selected that way: the status read happens (it acknowledges the frame IRQ, AccuracyCoin "DMC DMA Bus Conflicts" 3).
  For the OAM DMA the status byte is what gets copied (bit 5 is open bus) and becomes the bus value; for the DMC the sample byte
  comes from the external bus (AccuracyCoin "APU Register Activation" 6/7, "DMC DMA Bus Conflicts" 2).
- $4016/$4017 selected that way: the joypad is clocked and supplies bits 0-4, bits 5-7 come from the external bus (open bus
  when the DMA address is the register itself, otherwise the memory at the DMA address); the result becomes the bus value.
- Joypads are driven by /OE lines: on the NES-001 and AV Famicom a run of contiguous reads of the same joypad register clocks it
  only once (RF Famicom clocks on every read; we model NES-001). Consequences: the halt/dummy/alignment repeats of a CPU read of
  $4016/$4017 do not clock the controller again; a DMA read that selects the same register as the previous read does not clock
  it again; a DMC get that selects the same joypad register as the halted CPU read keeps /OE asserted so the whole sequence
  clocks once (AccuracyCoin "Controller Clocking" 4-7; dmc_dma_during_read4 `dma_4016_read`: output `08 08 07 08 08`).
- $2007 with a DMC collision: the halt/dummy/alignment repeats are extra $2007 reads (2-3 extra reads before the real one,
  depending on alignment), each advancing the VRAM address (dmc_dma_during_read4 `dma_2007_read`, `double_2007_read`;
  AccuracyCoin "DMA + $2007 Read"). A DMA landing on a $2007 *write* has no effect beyond the delay
  (`dma_2007_write`, AccuracyCoin "DMA + $2007 Write"). $2002 repeats clear the VBL flag (AccuracyCoin "DMA + $2002 Read").

### Requirements (accuracy decisions)

- Halt-cycle read: the halted CPU read is performed (with side effects) on the halt cycle, except (a) when the CPU is halted on
  $4016/$4017 and the pending DMC fetch selects the same joypad register (contiguous /OE, see above), and (b) when the pending
  DMC DMA is cancelled (`StopDmcDma` from `Apu.Step`) during the halt cycle itself while the CPU is halted on $4016/$4017: the
  controller then sees only the CPU's own read.
- An abort (`StopDmcDma`) that arrives before the halt cycle starts cancels the DMC DMA with no stolen cycle; one arriving during
  the halt cycle (from `Apu.Step` inside that cycle) leaves exactly that one stolen cycle, unless an OAM DMA is also pending, in
  which case the OAM DMA proceeds. AccuracyCoin "Explicit DMA Abort" 2 and "Implicit DMA Abort" 2/3 measure the exact counts.
- Cycle counts must match AccuracyCoin "DMC DMA + OAM DMA" 2, "DMA Landing on Write" 4-9 ("If the write to $4015 occurs on an
  APU Get cycle, the Load DMA should occur after 4 CPU cycles"; on a put cycle after 3), "Instruction Timing" 2,
  "Delta Modulation Channel" J/L/M/N, sprdma_and_dmc_dma (both ROMs print per-alignment cycle tables that must match),
  cpu_interrupts_v2 `4-irq_and_dma` (IRQ timing around an OAM DMA, table in its readme).
- `DmaEndCycle` must equal the number of the last stolen cycle (see contract).

### Tests

- testsuite: dmc_dma_during_read4 (5), sprdma_and_dmc_dma (2), cpu_interrupts_v2 (`4-irq_and_dma`), apu_test (`7-dmc_basics`,
  `8-dmc_rates`), read_joy3, oam_read, oam_stress, sprite_hit_tests_2005.10.05 (use OAM DMA), pal_apu_tests (PAL).
- accuracycoin: DMA + Open Bus, DMA + $2002/$2007 Read, DMA + $2007 Write, DMA + $4015/$4016 Read, DMC DMA Bus Conflicts,
  DMC DMA + OAM DMA, Explicit/Implicit DMA Abort, APU Register Activation, Controller Clocking, Internal Data Bus, DMA Landing on
  Write, Instruction Timing, Implied Dummy Reads 3, INC $4014, Misaligned OAM DMA, unofficial SH* tests.
- revisiontest (PAL halt rule), nsftest (DMC playback), fdstest, `baseline check` (both baselines).

---

## 3. PPU sprite evaluation (`src/NesCore/Ppu.cs`)

Stub: `void EvaluateSprites(int sl, int dot)`.

### Contract

- Called from `RenderDot` for dots 65-256 of visible lines 0-239 (never the pre-render line), only on dots where rendering is
  enabled as seen by the fetch logic (`_rend1`). Dots skipped while rendering is off are simply not called: there is no other
  start-of-line hook than dot 65, and state persists across lines and gaps.
- `sl` is the current scanline (the line being drawn); evaluation finds the sprites for the *next* line, so a sprite with OAM
  Y byte `y` is in range when `0 <= sl - y < height`, height 8 or 16 from `Ctrl` bit 5 as it is at that dot.
- Inputs/outputs it shares with the rest of the PPU:
  - `Oam` (256 bytes primary OAM) and `OamAddr` (OAMADDR; evaluation steps it, and its value after the line matters: OAM DMA
    of the next frame starts there).
  - `_sec` (32 bytes secondary OAM) and `_secAddr` (0-$20; $20 = full). Dots 1-64 clear `_sec` and leave `_secAddr = 0` at dot
    64 (existing code). At dot 256 (if rendering was already on at 255) the existing code resets `_secAddr` for the fetches.
  - `_oamCopyBuffer`: the OAM data latch; `$2004` reads during rendering return it (`ReadRegister` case 4).
  - `Status` bit 5: sprite overflow flag (set here; cleared at pre-render dot 1 by existing code).
  - At dot 256 publish `_evalCount` (number of sprites placed in secondary OAM, 0-8; 8 when secondary OAM became full, also
    when the last sprite was cut short by the end of OAM) and `_evalSprite0` (whether the sprite treated as sprite 0 is among
    them). `_evalCount == 8` is only used to decide whether the "remove sprite limit" option looks for extra sprites.
- Existing code outside the stub that interacts: disabling rendering during dots 65-256 increments OAMADDR once
  (`UpdateRenderEnable`); OAM row corruption seeding reads `_secAddr` (`SeedOamCorruption`); `$2004` writes during rendering
  bump OAMADDR (+4, & $FC).
- Save states: evaluation state lives across dots, and states are taken mid-frame, so keep it in serializable fields.

### Hardware behaviour (NESdev Sprite evaluation, sprite_overflow_tests, AccuracyCoin)

- Dots 1-64: secondary OAM is filled with $FF; $2004 reads return $FF (existing code).
- Dots 65-256: odd dots read primary OAM (at OAMADDR) into the latch; even dots write the latch to secondary OAM, or, when
  secondary OAM is full, read secondary OAM instead (the latch then holds the secondary OAM byte).
- Starting at sprite n (from OAMADDR), copy OAM[n][0] (Y) to the next free secondary slot. If Y is in range, copy bytes 1-3 as
  well. Then go to the next sprite. When n wraps to 0, evaluation ends. Once 8 sprites are found, secondary OAM writes are
  disabled.
- Overflow search (after 8 found): OAM[n][m] is tested as a Y value (m starts at 0). If in range, set the sprite overflow flag
  and read the next three bytes (m increments, carrying into n). If not in range, n and m both increment, m without carry into n
  (the hardware bug): later sprites' tile/attribute/X bytes are tested as Y. When n wraps, evaluation ends.
- After evaluation ends, the remaining even dots keep trying to copy OAM[n][0] and fail, incrementing n, until dot 256.
- The overflow pattern is the one in sprite_overflow_tests `4.Obscure`: with sprites 1-8 in range and 9 not, the second byte of
  #10, third of #11, fourth of #12, first of #13, second of #14 ... are treated as Y; the search stops at the first false/true
  Y in range or at the end of OAM.
- Evaluation runs with either background or sprites enabled (AccuracyCoin "Sprite Overflow Behavior" 4, "Rendering Flag
  Behavior" 3; sprite_overflow_tests `1.Basics` 7/8).
- Overflow flag timing: set at the dot where the 9th in-range Y is found (sprite_overflow_tests `3.Timing`, within a CPU
  cycle or two, including "9th sprite # way after 8th").

### Requirements (accuracy decisions; all from AccuracyCoin "Misaligned OAM Behavior", "Arbitrary Sprite Zero",
"$2004 Stress Test" and "Address $2004 Behavior")

- OAMADDR is one 8-bit counter (n = bits 7-2, m = bits 1-0) and evaluation starts from whatever OAMADDR holds at dot 65,
  misaligned or not. Its steps on even dots:
  - Y byte in range: +1 (start copying).
  - Y byte out of range while secondary OAM is not full: +4, then AND $FC (realigns a misaligned address).
  - Bytes 1 and 2 of a sprite being copied: +1.
  - The X byte (byte 3) of a copied sprite is also run through the range comparator: in range → +1 (a misaligned address stays
    misaligned); not in range → +1 then AND $FC.
  - Secondary OAM full and the tested byte out of range: +5 (n and m both increment, m wrapping within 0-3).
  - Secondary OAM full and in range (overflow found): +1 per dot for that byte and the following three; then evaluation ends with
    m = 0.
  - After evaluation has ended: +4 per even dot (n increments, m unchanged); the latch is reloaded from secondary OAM at
    `_secAddr`.
  - An increment that carries past $FF (n wraps) ends evaluation.
- Sprite 0 for hit purposes is the sprite whose Y comparison on the first even evaluation dot (dot 66) is in range, whatever
  its OAM index (AccuracyCoin "Arbitrary Sprite Zero" 1-3).
- `$2004` reads during dots 65-256 return the latch as described (AccuracyCoin "Address $2004 Behavior" 8, "$2004 Stress
  Test" 2/3).

### Tests

- testsuite: sprite_overflow_tests (5), ppu_sprite_overflow (5), sprite_hit_tests_2005.10.05 (11), ppu_sprite_hit (10),
  oam_read, oam_stress.
- accuracycoin: Sprite Overflow Behavior, Sprite 0 Hit Behavior, Arbitrary Sprite Zero, Misaligned OAM Behavior, Address $2004
  Behavior, $2004 Stress Test, OAM Corruption, Rendering Flag Behavior, Sprites On Scanline 0, Frozen OAM2 Increment,
  Misaligned OAM2 Address, Suddenly Resize Sprite.
- `NesTest spritetest` (remove-sprite-limit uses `_evalCount`), revisiontest (2C02 revisions), `baseline check`.

---

## 4. APU frame counter (`src/NesCore/Apu.cs`)

Stubs: `void ResetFrameCounter(bool hard)`, `void StepFrameCounter()`, `void WriteFrameCounter(byte value)`,
`void OnStatusRead()`, `public bool FrameIrqFlag`, `bool FrameIrqAsserted`, `public bool FrameCounterFiveStep`,
`public bool FrameIrqInhibit`, `public int FrameCounterCycle`, `internal bool StateIsConsistent()`.
Helpers kept: `QuarterFrame()` (envelopes + triangle linear counter), `HalfFrame()` (length counters + sweeps).

### Contract

- `StepFrameCounter()`: first thing in `Apu.Step()`, which runs once per CPU cycle inside `StartCycle` (before the bus access).
  After it, `Apu.Step` calls `EndOfCycle()` on the four length counters (section 5), then ticks the channels and the DMC.
  `_nes.CycleCount` already holds the current cycle's number. A quarter-frame step calls `QuarterFrame()`; a half-frame step
  calls `QuarterFrame()` and `HalfFrame()`.
- `WriteFrameCounter(value)`: from `WriteRegister` for $4017, during the write cycle (after that cycle's `Apu.Step`).
- `OnStatusRead()`: from `ReadStatus()` on every real $4015 read (CPU read or a DMA read that selects $4015), after the status
  byte was computed. `PeekStatus()` (debugger) does not call it.
- `FrameIrqFlag`: $4015 bit 6 (also shown by the debugger). `FrameIrqAsserted`: the frame counter's contribution to
  `Apu.Irq` → `Nes.IrqLine`.
- `FrameCounterFiveStep`, `FrameIrqInhibit`: debugger text. `FrameCounterCycle`: CPU cycles since the sequence last restarted
  (0 right after a restart); used by `revisiontest` ("reset restarts the frame counter" / letterless RP2A03 "does not") and the
  debugger.
- `ResetFrameCounter(hard)`: from `Apu.Reset` (power on: hard; reset button: soft), after the channels are reset. The APU is
  reset before the CPU's 7-cycle reset sequence (`PowerOn` / `Nes.Reset` order: mapper, PPU, APU, CPU). `_oldApu` (letterless
  RP2A03 selected as CPU revision) is already up to date. `Region` (`_nes.Region`) selects the PAL step timing; Dendy uses
  NTSC timing. Note: `Apu`'s constructor calls `Reset(true)`, so this runs while `Nes` is being constructed (no cartridge yet).
- `StateIsConsistent()`: called after a state load; return false for any frame counter state that could index out of range or
  hang (the state data is untrusted).
- Save states: all frame-counter fields must be serializable; they are restored between instructions.

### Hardware behaviour (NESdev Frame Counter; blargg APU 2005; apu_reset; AccuracyCoin)

- The sequencer runs at half the CPU clock (one APU cycle = 2 CPU cycles). $4017 bit 7 selects the 4-step (0) or 5-step (1)
  sequence; bit 6 inhibits the IRQ.
- Step timing in CPU cycles after the sequence (re)starts:

  | | NTSC 4-step | NTSC 5-step | PAL 4-step | PAL 5-step |
  |---|---|---|---|---|
  | quarter | 7457 | 7457 | 8313 | 8313 |
  | quarter + half | 14913 | 14913 | 16627 | 16627 |
  | quarter | 22371 | 22371 | 24939 | 24939 |
  | IRQ flag (4-step) | 29828 | — | 33252 | — |
  | quarter + half (+ IRQ flag in 4-step) | 29829 | 37281 | 33253 | 41565 |
  | IRQ flag (4-step); sequence wraps | 29830 | 37282 | 33254 | 41566 |

  In 5-step mode, step 4 (29829 NTSC / 33253 PAL) clocks nothing; the sequence wraps after 37282 / 41566. The 4-step sequence
  wraps after 29830 / 33254 (so the flag period is 29830 / 33254 cycles).
- The frame IRQ flag is set on three consecutive cycles at the end of the 4-step sequence; never in 5-step mode. It is cleared
  by a $4015 read and by a $4017 write with bit 6 set; writing $00/$80 does not affect it (blargg 03.irq_flag; apu_test
  3-irq_flag).
- $4017 write: the sequence restarts 3 CPU cycles after the write if the write happens during an APU cycle, 4 if between APU
  cycles (NESdev "Frame Counter"; blargg "Clock Jitter": mode changes only occur on even internal APU clocks). Writing with
  bit 7 set also generates an immediate quarter + half clock; with bit 7 clear it does not (blargg 01.len_ctr 4/5; AccuracyCoin
  "APU Length Counter" 4/5).
- blargg timing (relative to the $4017 write): 4-step: first quarter at 7459, quarter+half at 14915, quarter at 22373, flag at
  29830/29831/29832 with the quarter+half at 29831; 5-step: immediate quarter+half, then 7459, 14915, 22373, nothing at 29829,
  quarter+half at 37283. IRQ handler invoked at the earliest 29833 cycles after writing $00 (08.irq_timing).
- Power-up: as if $00 had been written to $4017 9 to 12 cycles before the first instruction (09.reset_timing; apu_reset
  `4017_timing`, usually 9 on hardware). Reset: the last value written to $4017 is written again (mode unchanged); the frame
  IRQ flag is cleared at power and reset (apu_reset `4017_written`, `irq_flag_cleared`). The letterless RP2A03 does not restart
  the frame counter on reset (NESdev "CPU variants").

### Requirements (accuracy decisions)

- Restart delay parity: a $4017 write in an odd-numbered cycle restarts the sequence 4 cycles later, in an even-numbered cycle
  3 cycles later (`FrameCounterCycle` is 0 after the restart cycle). Checked by blargg 04.clock_jitter, apu_test 4-jitter,
  AccuracyCoin "Frame Counter IRQ" A-D.
- IRQ flag edge cases (AccuracyCoin "Frame Counter IRQ"): the flag is visible at 29828 and 29829 cycles after the restart even
  when IRQs are inhibited (I-K), is no longer set at 29830 when inhibited (L), and the IRQ line is never asserted while inhibited
  (M). So: `FrameIrqAsserted` = flag && !inhibit.
- $4015 acknowledge timing (AccuracyCoin "Frame Counter IRQ" 6/7, E-H): a read that sees the flag set clears it at the start
  of the next *get* cycle (odd-numbered cycle) after the read, before the frame counter may set it again in that cycle; a read
  that sees the flag clear has no effect. So a read on the cycle before the flag is set, or on one of the cycles it is being
  set, does not leave it clear.
- Two frame clocks never land on consecutive CPU cycles: when the immediate clock of a 5-step $4017 write would follow a step
  clock in the next cycle (or the reverse), the second one is dropped. No known test ROM isolates this; it keeps the stored
  baselines identical.
- Power-on: at the start of the first instruction (right after the 7-cycle CPU reset sequence) `FrameCounterCycle` reads 8,
  i.e. the sequence restarted 8 cycles earlier in 4-step mode with inhibit clear. Soft reset: same timing with the previous
  mode and inhibit bit, the frame IRQ flag cleared, and no immediate clock even in 5-step mode. Letterless RP2A03 soft reset:
  the sequence keeps running (`revisiontest` "reset does not restart the frame counter"), only the flag is cleared.
  Checked by blargg 09.reset_timing, apu_reset (`4017_timing`, `4017_written`, `irq_flag_cleared`, `works_immediately`).

### Tests

- testsuite: blargg_apu_2005.07.30 (11), apu_test (1-6), apu_reset (6), cpu_interrupts_v2 (`1-cli_latency` uses the frame
  IRQ), pal_apu_tests (PAL, 10).
- accuracycoin: Frame Counter IRQ, Frame Counter 4-step, Frame Counter 5-step, APU Length Counter, APU Length Table, DMA +
  $4015 Read, DMC DMA Bus Conflicts 3, APU Register Activation 3.
- revisiontest (letterless RP2A03 reset, PAL/Dendy tables), nsftest, `baseline check`.

---

## 5. Length counter write/clock interaction and DMC implicit abort (`src/NesCore/Apu.cs`)

Stubs: `LengthCounter.Load(int index)`, `LengthCounter.SetHalt(bool halt)`, `LengthCounter.EndOfCycle()`,
`void CheckImplicitDmcAbort()`.

### Contract

- `LengthCounter` is a struct field of each channel (`Pulse`, `Triangle`, `Noise`); channel `Reset()` sets it to `default`
  (then `Apu.Reset` sets `Enabled = false`). Shared members: `Counter` (read by $4015 status, channel output, debugger),
  `Enabled` (set by `SetEnabled` from $4015 writes; disabling clears `Counter`), `Halt` (the halt flag *as the length clock
  sees it*; also passed as the loop flag to the envelopes in `QuarterFrame` and shown by the debugger), `Clock()` (half-frame
  decrement unless 0 or halted), `LengthTable` (static, kept in `Apu`).
- `Load(index)`: from the channel's register write ($4003/$4007/$400B/$400F, bits 7-3), during the write cycle.
- `SetHalt(halt)`: from $4000/$4004/$400C bit 5 and $4008 bit 7 writes, during the write cycle.
- `EndOfCycle()`: once per CPU cycle from `Apu.Step`, right after `StepFrameCounter()` (so after any half-frame clock of the
  cycle), before the channels tick. Register writes of a cycle happen after that cycle's `Apu.Step` (writes are on the bus
  after `StartCycle`), so a write in cycle n is seen by `EndOfCycle` of cycle n+1, after that cycle's frame step.
- `CheckImplicitDmcAbort()`: last statement of `SetDmcReadBuffer` (called by the DMA unit after every completed DMC fetch, after
  the byte is stored, the address advanced and the bytes-remaining counter decremented / looped / IRQ raised). It may use the
  DMC fields (`_dmcSampleLen`, `_dmcLoop`, `_dmcBits`, `_dmcTimer`, `_dmcShift`, `_dmcReadBuf`, `_dmcBufferEmpty`,
  `DmcInitSample()`), and the existing explicit-disable path (`_dmcDisableDelay`: when it counts down to 0 in `StepDmc`, the
  bytes-remaining counter is cleared and an outstanding fetch is cancelled through `StopDmcDma`).

### Hardware behaviour

Length counter (NESdev Length Counter; blargg APU 2005 "Length Halt", "Length Reload", tests 10/11):
- Load: only when the channel is enabled ($4015), the counter is loaded with `LengthTable[index]`. Disabled: forced to 0 and
  cannot change until re-enabled.
- Clocked (half-frame): decrements unless 0 or halted.
- Halt timing: a write to the halt flag takes effect *after* a length clock in the same cycle. Halting at 14914 (cycle before
  the clock) prevents the clock at 14915; halting at 14915 does not; un-halting at 14914 lets 14915 clock; un-halting at 14915
  does not (blargg 10.len_halt_timing, cycles relative to a $00 write to $4017).
- Reload timing: a reload written during the cycle the length counter is clocked is ignored if the counter was non-zero before
  the clock; if it was zero the reload works (and the clock does not decrement the new value). A reload one cycle before or
  after the clock works normally (blargg 11.len_reload_timing).

DMC implicit abort (NESdev DMA "DMC DMA bugs"; AccuracyCoin "Implicit DMA Abort"):
- Starting a non-looping 1-byte sample while the sample buffer is empty can produce the same one-cycle aborted DMA as an
  explicit stop; the starting write typically lands 8 or 9 CPU cycles before the reload. On RP2A03H and late RP2A03G an implicit
  stop on the same APU cycle as a reload causes an extra reload from the same address (the "unexpected DMA"); early RP2A03G and
  earlier chips do not have it. We model the early-G behaviour (AccuracyCoin is designed for an RP2A03G).

### Requirements (accuracy decisions)

- Implicit abort: when a fetch completes for a 1-byte, non-looping sample while the output unit is on the last bit of its
  current byte and its timer will expire within the next 2 cycles (timer value 0 or 1, i.e. the fetched byte is needed right
  away), then: the fetched byte is loaded into the output shift register at once (and stays in the sample buffer), the sample
  restarts (address and bytes-remaining reloaded from $4012/$4013), and 3 cycles later the explicit-disable path fires as if
  $4015 bit 4 had been cleared (bytes remaining forced to 0, the outstanding reload fetch cancelled through `StopDmcDma`), so
  the CPU loses a single halted cycle. AccuracyCoin "Implicit DMA Abort"
  1-4 measures the cycle counts (including 3: the 1-cycle DMA does not happen at all when it would land on a write cycle, and
  4: with looping set the normal timing applies).

### Tests

- testsuite: blargg_apu_2005.07.30 (`01.len_ctr`, `02.len_table`, `05`/`06` length timing, `10.len_halt_timing`,
  `11.len_reload_timing`), apu_test (`1-len_ctr`, `2-len_table`, `5-len_timing`, `7-dmc_basics`), apu_reset
  (`len_ctrs_enabled`), pal_apu_tests.
- accuracycoin: APU Length Counter, APU Length Table, Frame Counter 4-step/5-step, Implicit DMA Abort, Delta Modulation Channel.
- nsftest (audio), `baseline check` (RAM hashes of games polling $4015).

---

## 6. CPU interrupt polling (`src/NesCore/Cpu.cs`)

Stubs: `void ResetInterrupts()`, `public void PollInterrupts()`, `bool InterruptPending()`, `ushort SelectVector()`,
`void OnBranchTaken(bool pageCross)`.

### Contract

- `PollInterrupts()`: called by `Nes.EndCycle` at the end of **every** CPU cycle: instruction cycles, dummy cycles, the 7
  cycles of the reset sequence, the interrupt sequence, and DMA cycles. Inputs: `_nes.NmiLine` (true = NMI asserted; PPU NMI
  output or the NSF player's `ExtNmi`), `_nes.IrqLine` (true = IRQ asserted: APU frame/DMC or mapper), and the I flag
  (`P & FI`) as it is at that moment.
- `InterruptPending()`: evaluated once at the end of `Step()` after every instruction except BRK (BRK returns early: no
  interrupt check right after BRK) and except while jammed. If true, `Interrupt()` runs the 7-cycle sequence immediately.
- `SelectVector()`: called by `Interrupt()` and by BRK after the PCL push and before the status push. Returns $FFFA if an NMI is
  to be taken (and marks that NMI as serviced), else $FFFE. `Interrupt()` sets `IntrKind` (1 = NMI, 2 = IRQ) from the result
  (debugger).
- `OnBranchTaken(pageCross)`: called by a taken branch after its operand-fetch cycle (cycle 2) has ended and before its extra
  cycle(s) (cycle 3, and cycle 4 when `pageCross`).
- `ResetInterrupts()`: first thing in `Reset()` (power and reset button), before the reset sequence's bus cycles.
- PAL: `Interrupt()` lets a pending DMA start on its first read (existing code, section 2).
- Save states: interrupt detection state must be serialized (states are taken between instructions, while an NMI edge can be
  pending).

### Hardware behaviour (NESdev CPU interrupts; cpu_interrupts_v2; AccuracyCoin page 12)

- NMI is edge-sensitive: the line is sampled every cycle; an inactive→active transition sets an internal "NMI pending" signal
  (from the next cycle on) that stays set until the NMI is serviced. IRQ is level-sensitive: an active line with I clear makes
  the internal IRQ signal true for the next cycle only.
- An instruction checks these signals as they were at the end of its second-to-last cycle; if either is set the interrupt
  sequence follows the instruction. NMI wins over IRQ (the IRQ is simply detected again later if still asserted).
- The interrupt sequence itself does not poll, so at least one instruction of the handler runs before another interrupt.
- CLI, SEI, PLP change I after their poll point, so a pending IRQ is taken one instruction later than the change; RTI restores
  I before its poll, so an unmasked pending IRQ is taken right after RTI (cpu_interrupts_v2 `1-cli_latency`; AccuracyCoin
  "Interrupt Flag Latency").
- Branches: polled before cycle 2; a taken branch does not poll before cycle 3; a taken page-crossing branch also polls before
  cycle 4. Detection at any of the instruction's poll points triggers the interrupt (AccuracyCoin "Interrupt Flag Latency"
  9/A/B/E; cpu_interrupts_v2 `5-branch_delays_irq`: a taken non-page-crossing branch ignores an IRQ that arrives during its last
  clock, so the next instruction executes first).
- Hijacking: the vector is chosen after the PCL push based on the signals at that point. An NMI arriving during the first four
  cycles of BRK sends it to the NMI vector with B set on the stack; an NMI can also hijack an IRQ sequence (cpu_interrupts_v2
  `2-nmi_and_brk`, `3-nmi_and_irq` result tables; AccuracyCoin "NMI Overlap BRK", "NMI Overlap IRQ").

### Requirements (accuracy decisions)

- The branch rule applies to IRQ only. blargg notes NMI behaves the same on hardware, but our baselines (and NMI timing tests)
  were recorded with NMI not delayed by taken branches; treat NMI-on-branch as a possible later accuracy change, not part of
  this rewrite.
- An NMI that is detected after the vector selection of an interrupt sequence is serviced after the first handler instruction.

### Tests

- testsuite: cpu_interrupts_v2 (5), instr_test-v5/`instr_misc`/`cpu_timing_test6`/`branch_timing_tests` (interrupt-free but
  run through every path), ppu_vbl_nmi (`04-nmi_control`, `05-nmi_timing`, `06-suppression`, `07-nmi_on_timing`,
  `08-nmi_off_timing`), vbl_nmi_timing, apu_test `6-irq_flag_timing`, blargg_apu_2005.07.30 `08.irq_timing`, mmc3_test_2 /
  mmc3_irq_tests (IRQ timing), cpu_flag_concurrency, nestest (log).
- accuracycoin: Interrupt Flag Latency, NMI Overlap BRK, NMI Overlap IRQ, The B Flag, Frame Counter IRQ M-O.
- debugtest (`IntrKind`, stepping), nsftest (ExtNmi), mappertest (no), `baseline check`.

---

## 7. RAMBO-1 IRQ (`src/NesCore/Mappers/A12Mappers.cs`, class `Mapper064`, also used by `Mapper158`)

Stubs: `void WriteIrqReg(ushort reg, byte value)`, `public override void CpuCycle()`, `protected override void ClockIrq()`,
`protected override bool A12ClocksCounter`, `protected override int A12MinLowDots`.

### Contract

- Base class `A12IrqMapper` provides `IrqLatch`, `IrqCounter`, `IrqReload`, `IrqEnabled`, `IrqPending` (the latter drives
  `Mapper.Irq` → `Nes.IrqLine`) and an A12 rise filter: `PpuAddressChanged` calls `ClockIrq()` on a rising A12 when
  `A12ClocksCounter` is true and A12 had been low for at least `A12MinLowDots` PPU dots (`PpuDotTime`).
- `WriteIrqReg(reg, value)`: `reg` is $C000, $C001, $E000 or $E001 (address & $E001), from a CPU write cycle.
- `CpuCycle()`: once per CPU cycle from `Nes.StartCycle`, after that cycle's PPU catch-up and before `Apu.Step`.
- `ClockIrq()`: from the PPU catch-up (inside `StartCycle` or `EndCycle`) on a filtered A12 rise.
- Banking (`$8000/$8001/$A000`) is not part of the stub. Mapper state is power-on only (no `Reset` override); all fields
  serializable.

### Hardware behaviour (NESdev RAMBO-1)

- $C000: IRQ reload value. Copied into the counter when the counter is zero or a reload was requested through $C001.
- $C001: bit 0 selects the clock source: 0 = PPU A12 (scanline, MMC3-like), 1 = CPU cycles (one clock every 4 CPU cycles).
  Writing it clears the counter so that it reloads at the next clock; in CPU-cycle mode it also resets the prescaler (next clock
  4 cycles later).
- $E000: disable IRQs and acknowledge a pending one. $E001: enable IRQs (does not acknowledge).
- When the counter reaches 0 with IRQs enabled, an IRQ is raised; the IRQ is late compared with the MMC3: in scanline mode it
  is delayed until M2 has fallen twice after the A12 rise; in CPU mode it triggers one M2 cycle later than expected.
- Reload value: NESdev says a non-zero reload is "ORed with 1"; "It's still unknown how the extra kick works. Klax still
  requires +1".

### Requirements (accuracy decisions)

- Reload on a requested reload: latch values 0 and 1 load as is; larger values load latch + 1. A reload because the counter is
  0 (no request) loads the latch as is. Checked by `mappertest` "64 RAMBO-1 cycle IRQ": after `$C000=3`, `$C001=1`,
  `$E001`, `Irq` must still be false after 20 `CpuCycle()` calls and true after the 21st; `$E000` then clears it.
- IRQ delay: after a CPU-mode clock that leaves the counter at 0 (IRQs enabled), `Irq` becomes true on the next `CpuCycle()`
  call; after an A12 clock, on the second `CpuCycle()` call that follows (a call in the same CPU cycle as the A12 rise counts
  if the rise happened in that cycle's PPU catch-up before the mapper call).
- Switching from CPU-cycle mode to A12 mode by a $C001 write lets one more prescaler clock through: the prescaler keeps
  counting CPU cycles until its next clock, which still clocks the counter (with the CPU-mode IRQ delay), then stops (the switch
  takes effect "more than four CPU cycles" after the write, as reported by FHorse of puNES on the NESdev forum). The IRQ delay
  countdown runs in both modes.
- A12 filter: `A12MinLowDots` = 30 (the base MMC3-style filter uses 10); `A12ClocksCounter` = A12 mode selected.
- Library games that check all of this through `baseline check tools\NesTest\baselines\library.json`: Klax, Skull &
  Crossbones, Shinobi (mapper 64), Alien Syndrome (mapper 158). Hard Drivin' and Rolling Thunder are other RAMBO-1 users
  (manual check only, without running a GUI).

### Tests

- mappertest ("64 RAMBO-1 banking", "64 RAMBO-1 cycle IRQ"), `baseline check` of `library.json` (4 RAMBO-1 games),
  statetest/statecompat (state fields).

---

## 7a. Bandai Karaoke Studio (`src/NesCore/Mappers/Mapper188.cs`, mapper 188)

Source: NESdev wiki "INES Mapper 188". One register at $8000-$FFFF (`.LXR BBBB`): B = the 16 KB bank at $8000-$BFFF, R = 1
the console unit's own 128 KB ROM, 0 the song cartridge; X = CIRAM A10 from PPU A10 (0, vertical) or A11 (1, horizontal);
$C000-$FFFF is the unit's last bank; 8 KB CHR RAM. 256 KB dumps are the unit's ROM followed by a song cartridge; with a
128 KB dump the cartridge slot reads open bus (the wiki prefers open bus to the "last bank" fallback, so the game's own
check sees no cartridge). $6000-$7FFF reads the microphone unit: D0 = A, D1 = B (0 = pressed), D2 = the microphone's 1-bit
level, D3-D7 open bus. In BeamRacer the unit's A / B are player 2's A / B and the microphone is the Famicom microphone key
(the polarity of D2 is not given by the wiki: 1 while the key is held, unverified). Tests: mappertest ("188 Karaoke Studio ...").

## 7b. Konami QTa adapter, VRC5 (`src/NesCore/Mappers/Mapper547.cs`, NES 2.0 mapper 547)

Source: NESdev wiki "NES 2.0 Mapper 547". PRG ROM = the adapter's 128 KB then the cartridge's 512 KB; CHR ROM = the 128 KB
kanji ROM (1 bpp); 8 KB CHR RAM; PRG RAM = the cartridge's 8 KB (battery) then the adapter's 8 KB. Registers $D000-$DD00
(mask $FF00): 4 KB RAM banks at $6000 / $7000 (D0 = A12, D4 = 1 the adapter's RAM); 8 KB ROM banks at $8000 / $A000 / $C000
(D0-D5, D6 = 1 the cartridge's ROM), $E000 the cartridge's last bank; $D500 D0 = CHR RAM A12 for PPU $0000-$0FFF; a 16-bit
M2 IRQ counter (latch $D600 / $D700, $D800 ack with E = A, $D900 ack with A / E and a reload when E); $DA00 D0 = nametable
writes to the QTRAM, D1 = mirroring; the kanji translation: $DB00 glyph quarter (D0-D1) and attribute (D2), $DC00 the JIS
column, $DD00 the JIS row, read back at $DC00 (tile number for CIRAM) and $DD00 (QTRAM byte: tile >> 8, D6 set, D7 = the
attribute). Each background nametable fetch also reads the QTRAM byte at the same offset; the two pattern fetches after it
read CHR RAM bank D0 (D6 = 0, PPU A12 ignored) or the kanji ROM, banks D0-D5 (D6 = 1), the second plane being $00 or (D7) $FF.
The PPU-view address maps to the ROM as `((a & 7) << 1) | ((a & 0x10) >> 4) | ((a & 0x3FFE0) >> 1)`. Sprites and $2007 use the
normal banks (`Ppu.BackgroundFetchPhase`: rendering, outside dots 257-320).

The translation packs row and column into a 96 x 96 grid of 32-column thirds and 16-row sixths counted from **$20**, then maps
its 256-glyph pages through the wiki's 36-entry table. The wiki's code comment says "minus the $21 offset"; the games show
$20 (errata.md, "NES: VRC5 kanji translation counts from $20"). Tests: mappertest ("547 QTa ..."), the four games' screens
(compat sweep).

## 7c. FDS sound enable (`$4023` bit 1, `src/NesCore/Mappers/Fds.cs`, `Audio/FdsAudio.cs`)

Source: NESdev wiki "FDS audio" and "Family Computer Disk System". Bit 1 = 0 resets the wavetable unit: the volume envelope's
gain is zeroed, the wave accumulator and the mod counter are held at 0 and the output halts; the registers stay mapped, so
writes are taken (a gain or counter written meanwhile is zeroed again on the next cycle). Both BIOSes write $00 then $83 at
reset. Tests: fdstest ("$4023 bit 1 = 0 ...").

## 7d. Jissen Mahjong controller (`src/NesCore/JissenMahjong.cs`, NES 2.0 expansion device $15)

Source: NESdev wiki "Jissen Mahjong controller". A write to $4016 sets the strobe (D0) and the row (D1-D2); while the strobe is
high the row's buttons are loaded into a shift register, and each $4017 read returns its next bit on D1 (1 = held), then 1s
after the eighth read. Row 1 = buttons I-N and two empty bits, row 2 = A-H, row 3 = Select, Start, Kan, Pon, Chii, Riichi, Ron
and one empty bit, row 0 = rows 1 and 2 together (the wiki's "any of A-N"). The wiki lists each row's reads ("Row 2 returns: H, G, ... A"):
BeamRacer reads them in that order (H, the two empty bits of row 1 and the empty bit of row 3 first). Both games start only
with this order (Start is row 3's seventh read; with the reverse order they stay on their title screens, the sweep of
2026-12-28). Nothing on $4016's data lines; player
2's controller still answers on $4017 D0. In the apps player 1's bindings drive it while it is plugged in (its Select and
Start are the NES rows). Tests: inputtest ("Jissen Mahjong ...").

## 7e. Datach Joint ROM System (`src/NesCore/Mappers/Misc.cs` `Mapper016`, `I2cEeprom.cs`, `DatachBarcode.cs`, mapper 157)

Source: NESdev wiki "INES Mapper 157" and "Bandai FCG board". The FCG banking and IRQ of mapper 16; $8000-$8003 D3 is the
cartridge X24C01's SCL (Battle Rush only: NES 2.0 PRG-NVRAM 128 bytes); $800D D5 = the unit's 24C02 SCL, D6 = SDA (shared), D7
= direction; reads of $6000-$7FFF give D4 = SDA out (the two chips' outputs ANDed), D3 = the barcode reader's line, the rest
open bus. The 24C02 lives in the first 256 bytes of the battery RAM, the X24C01 in the next 128. The barcode is an EAN-13 or
EAN-8 (GS1 symbology: the L, G and R digit codes, the first digit chosen by the L / G pattern of the left half, the 101 and
01010 guards, the check digit from weights 3 and 1). The wiki gives no timing or polarity for the reader's line; swiping at the games showed
D3 = 1 for light, 0 for a bar and 0 with no card, a module of about 1700-4500 CPU cycles (BeamRacer: 2500) and a light quiet
zone of more than 5 modules before the bars (BeamRacer: 12), either direction (errata "Datach barcode reader"; `NesTest
datachtest`). Tests: mappertest ("157 ..."), luatest ("barcode.*").

## 8. Cross-cutting test commands

All run from `C:\repos\nes` with at most 8 threads at below-normal priority (NesTest sets this itself; set
`NES_TEST_THREADS<=8`), one NesTest at a time. Expected results are in [BASELINE.md](BASELINE.md).

| Command | Sensitive to |
|---|---|
| `NesTest testsuite` | everything (375 ROM results incl. AccuracyCoin) |
| `NesTest accuracycoin testroms\accuracycoin\AccuracyCoin.nes --quiet` | 1-6 |
| `NesTest mappertest` | 7 |
| `NesTest revisiontest` | 1, 2 (PAL), 4 (letterless reset, PAL/Dendy) |
| `NesTest statetest testroms\other\nestest.nes` | all (state round trip) |
| `NesTest statecompat` | all (old states load; fields renamed/removed are skipped) |
| `NesTest netplaytest`, `rollbacktest`, `runaheadtest` | all (determinism, state round trips) |
| `NesTest debugtest testroms\other\nestest.nes testroms\other\nestest.log` | 1, 6 (cycle counts, IntrKind) |
| `NesTest nsftest`, `NesTest fdstest` | 1, 2, 4, 5, 6 |
| `NesTest baseline check tools\NesTest\baselines\testroms.json` | all (290 test ROMs, RAM + screen hashes at frames 600/1800/3000) |
| `NesTest baseline check tools\NesTest\baselines\library.json` | all (300 games incl. 4 RAMBO-1); needs the ROM library, read-only |

## Errata

Where games showed a public document wrong or incomplete, the finding, its evidence and the proposed correction are in
`docs/site/errata.md` ("NES: RAMBO-1 IRQ reload value"). Nothing was sent to the documents' maintainers.
