# Super NES test data

`scripts/fetch-snes-testroms.sh` downloads these into this folder; `NesTest snestest` runs them (headless, inside SnesCore
only; the JSON tests are read by the test runner). Only this README is committed: the ROMs and test data stay with their
authors. Nothing downloaded is executed on the host: the ROMs only run inside the emulated console.

| Folder | What | Source | Licence |
|---|---|---|---|
| `singlestep/65816/` | SingleStepTests 65816: 10,000 single-instruction tests per opcode and mode (native, emulation), with every bus cycle | `https://github.com/SingleStepTests/65816` (`v1/*.json`, stored gzipped) | MIT (`singlestep/65816/LICENCE`) |
| `singlestep/spc700/` | SingleStepTests SPC700: single-instruction tests per opcode with every bus cycle | `https://github.com/SingleStepTests/spc700` (`v1/*.json`, stored gzipped) | MIT (`singlestep/spc700/LICENSE`) |
| `gilyon/` | snes-tests v1.4: `cputest-full.sfc` / `cputest-basic.sfc` (65C816 instructions in every addressing mode, run on the console) and `spctest.sfc` (SPC700) | `https://github.com/gilyon/snes-tests` (release zip) | MIT (`gilyon/LICENSE`) |
| `undisbeliever/` | snes-test-roms 20210217: INIDISP, HDMA and DMA behaviour tests (picture tests) | `https://github.com/undisbeliever/snes-test-roms` (release zip) | zlib (`undisbeliever/LICENSE`) |
| `peterlemon/` | PeterLemon (krom) SNES: CPU and SPC700 instruction tests, PPU, DMA/HDMA, Mode 7 and bank-mapping demos (the built `.sfc` files of the repository) | `https://github.com/PeterLemon/SNES` | none stated: not redistributed |

How each is judged: the single-step tests compare registers, memory and the bus cycle list after one instruction; gilyon's
ROMs and krom's CPU tests show PASS/FAIL on screen (snestest reads the result from the picture or from work RAM as their
sources document); the picture tests are checked for a stable, non-blank picture and recorded by hash.
