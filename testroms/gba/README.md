# Game Boy Advance test data

`scripts/fetch-gba-testroms.sh` downloads these into this folder; `NesTest gbatest` runs them (headless, inside GbaCore only;
the single-step files are read by the test runner). Only this README is committed: the ROMs and test data stay with their
authors. Nothing downloaded is executed on the host: the ROMs only run inside the emulated console.

| Folder | What | Source | Licence |
|---|---|---|---|
| `singlestep/arm7tdmi/` | SingleStepTests ARM7TDMI: single-instruction tests per encoding class (all registers of every mode, the prefetched opcodes, every bus transaction with its N/S kind and cycle) | `https://github.com/SingleStepTests/ARM7TDMI` (`v1/*.json.bin`, stored gzipped) | MIT (`singlestep/arm7tdmi/LICENSE`) |
| `jsmolka/` | gba-tests: `arm`, `thumb`, `memory`, `bios`, `unsafe`, `nes`, `save/*` (none, SRAM, flash 64K / 128K), `ppu/*` | `https://github.com/jsmolka/gba-tests` (built ROMs of the repository) | MIT (`jsmolka/LICENSE`) |
| `fuzzarm/` | FuzzARM: generated ARM / THUMB instruction tests (ARM_Any, ARM_DataProcessing, THUMB_Any, THUMB_DataProcessing, FuzzARM) | `https://github.com/DenSinH/FuzzARM` | GPL-3.0 (`fuzzarm/LICENSE`; data only, nothing linked) |
| `armwrestler/` | ARMWrestler (by Mic), the corrected build: ARM / THUMB instruction tests shown on screen | `https://github.com/destoer/armwrestler-gba-fixed` | none stated: not redistributed |

Not used: the mGBA test suite (no built ROM is published, and its source is kept alongside an emulator, which the clean-room
rules keep us from reading); Nintendo's AGS aging cartridge (Nintendo's software).

How each is judged: the single-step tests compare registers and the bus transaction list after one instruction; jsmolka's ROMs
end in an idle loop with the number of the first failed test in R12 (0 = all passed), as their sources document; FuzzARM
prints "End of testing" when every test passed; ARMWrestler shows its results on screen (recorded by picture hash).
