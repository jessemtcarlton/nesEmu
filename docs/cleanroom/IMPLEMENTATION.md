# Clean-room implementation notes

This is the implementation of the stubs listed in [SPEC.md](SPEC.md). It was written from the specification and the public
documentation listed below, and checked against the results in [BASELINE.md](BASELINE.md).

## Design

**Clock split (`Nes.cs`).** A CPU cycle is split into the master clocks before its bus access and those after it, with
one split for reads and one for writes per region (the table in SPEC.md section 1). `StartCycle` advances the master clock by
the first part, counts the cycle, catches the PPU up and clocks the strobe pin, the mapper and the APU; `EndCycle` adds the
rest, catches the PPU up again and lets the CPU sample its interrupt inputs. Only `_ppuDiv` is serialized. The split itself
is a pure function of `Region`, kept in `[NonState]` fields that `InitClocks` and every state load (`AfterStateLoad`) derive
again, so states from older builds need nothing new. `ClocksAreConsistent` checks the divider against the region.

**DMA unit (`Nes.Dma.cs`).** A request only sets a bit (OAM / DMC) in one byte, so the check made before every CPU read is one
field test. When something is pending, the unit takes the bus on that read and runs whole cycles itself until nothing is left.
Each cycle is, in priority order: the DMC fetch (once the DMC has had its halt and dummy cycles, on a get cycle), an OAM read
(get cycle, nothing latched) or an OAM write to $2004 (put cycle, byte latched), or an idle cycle on which the halted CPU repeats
its read. The DMC's halt and dummy cycles are just a count of halted cycles after the cycle that requested it. They can overlap
OAM cycles, which is where the documented 1/2/3-cycle cost of a DMC fetch during an OAM DMA comes from. A stop cancels the fetch
only until its halt cycle is over: a stop during the halt cycle leaves that one cycle stolen, and a later one lets the DMA
finish. Register conflicts are handled in one read helper. While the CPU is halted on $4000-$401F, the low five bits of the DMA
address select $4015/$4016/$4017. Outside that case, a DMA address in that range reaches nothing. A small "which joypad register
had /OE asserted on the previous cycle" tracker makes a run of reads of the same joypad register clock it once. The DMC fetch
puts its byte on the external bus only. On PAL the unit waits for an opcode fetch.

**Interrupts (`Cpu.cs`).** At the end of every cycle the CPU shifts its view of the inputs: the NMI edge detector's latch and
the unmasked IRQ level are kept for the current and the previous cycle, and an instruction acts on the previous cycle's view
(its second-to-last cycle). DMA cycles are polled like any other cycle, with one exception: a DMC IRQ raised by the DMC
fetch of a cycle is set after the CPU sampled its IRQ input in that cycle, so it is first seen at the end of the next one.
An IRQ from a fetch that halts an instruction's last read is therefore taken one instruction later. Two stored hashes pin
this down together: `dpcmletterbox` (test ROMs) needs the late DMC IRQ, and Batman Returns (library, MMC3)
needs DMA cycles to count as IRQ polls. Treating all halted cycles as non-CPU cycles matched the first and broke the second.
The vector is chosen from the NMI latch itself at the hijack point, which also acknowledges the NMI.
A taken branch records its first IRQ poll and switches the end-of-instruction decision to "that poll only" or, if the branch
crosses a page, "that poll or the one before the last cycle".

**Sprite evaluation (`Ppu.cs`).** OAMADDR is used directly as the evaluation counter (sprite index in bits 7-2, byte index in
bits 1-0). Every step is an addition to it, and a carry out of bit 7 ends the evaluation. This gives misaligned addresses,
the overflow bug's n+1/m+1 walk, the realignment on an out-of-range Y or X byte and the after-the-end +4 steps without special
cases. The state that survives across dots is a phase (searching / done), the bytes still to copy or skip, the number of sprites
found, and whether the first sprite examined was in range (sprite 0 for hits).

**Frame counter and length counters (`Apu.cs`).** The sequencer counts CPU cycles since its last restart and compares the count
with a per-region table. A $4017 write schedules the restart 3 or 4 cycles later, from the cycle's parity. The 5-step
immediate clock fires at the restart, and a frame clock directly after another one is dropped. The IRQ flag is set on the last
three cycles of the 4-step sequence, and on the third of them it follows the inhibit bit. A $4015 read that saw the flag set
marks it for clearing at the start of the next get cycle. A reset leaves the sequence as if it had restarted one cycle before
the reset sequence (the letterless RP2A03 keeps it running). Length-counter register writes are latched and taken in the next
cycle's `EndOfCycle`, after that cycle's frame step. A reload is dropped when the counter changed since the write, meaning a
length clock just decremented it. The implicit DMC abort detects a completed fetch for a 1-byte, non-looping sample whose byte
is needed at once. It reloads the shift register and the sample, then arms the existing explicit-disable path 3 cycles later.
Two `[NonState]` shortcuts keep the per-cycle cost down without changing any result: the sequencer remembers the next count at
which a step can happen (`_seqNextStep`, reset to 0, meaning "check now", whenever the count, mode or timing changes), and the
four `EndOfCycle` calls run only in the cycle after a channel register write (`_lengthWritePending`). Both are set to their safe
values after every state load (`Apu.AfterStateLoad`).

**RAMBO-1 IRQ (`A12Mappers.cs`).** The counter has a clock source flag, a 4-cycle prescaler, a "leaving cycle mode" flag (the
prescaler delivers one last clock before A12 mode takes over) and an IRQ delay countdown run from `CpuCycle` (1 cycle after a
cycle-mode clock, 2 after an A12 clock). A requested reload loads latch + 1 for latch values above 1.

All new state is in plain serializable fields (bools, bytes, ints, longs). Old save states lack the new fields and load with
their defaults, which mean "nothing pending". The netplay protocol version was bumped because the state layout changed.

## Sources

- docs/cleanroom/SPEC.md (contracts, paraphrased hardware behaviour, accuracy decisions).
- NESdev wiki: "DMA", "APU Frame Counter" (read during this work), and the pages SPEC.md cites for the CPU interrupts, sprite
  evaluation, length counter, DMC and RAMBO-1, as summarised in SPEC.md.
- AccuracyCoin README and the test commentary in `AccuracyCoin.asm` (Frame Counter IRQ, Explicit DMA Abort, Interrupt Flag
  Latency test descriptions and answer key).
- The test ROM suites' own documentation, through SPEC.md (blargg APU 2005, apu_reset, cpu_interrupts_v2,
  sprite_overflow_tests, dmc_dma_during_read4).

## Clean-room statement

This code was written without looking at Mesen, Mesen 2, MesenCE or any other emulator's source code, and without looking at
the previous implementation of these files: no git history, diffs, blame or old commits of the affected files, no other
worktree, and no files outside this worktree except the test ROMs and their documentation under `C:\repos\nes\testroms`
(read-only). The identifiers and the structure are my own.

## Famicom expansion devices (`src/NesCore/FamicomDevices.cs`)

From the NESdev wiki pages "Family Trainer Mat", "Oeka Kids tablet", "Konami Hyper Shot", "Exciting Boxing Punching Bag",
"Party Tap" and "Coconuts Pachinko Controller". The Oeka Kids tablet follows the wiki's read routine (bit 2 high while the
strobe is low or the clock is low), where the page's one-line summary of the handshake reads differently; the routine is what
games run. Unverified: the punching bag's and the Party Tap's polarity (a hit or a press reads 0 / 1 as written in the code),
the Hyper Shot's (active high, inferred). The Top Rider bike is not built: the page leaves its clocking open.
