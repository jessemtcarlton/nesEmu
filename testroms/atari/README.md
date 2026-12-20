# 6502 family and Atari test data

`scripts/fetch-atari-testroms.sh` downloads these into this folder; `NesTest mos6502test` runs them (headless, inside
Mos6502Core only; the JSON files are read by the test runner). Only this README is committed: the programs and data stay with
their authors. Nothing downloaded is executed on the host.

| Folder | What | Source | Licence |
|---|---|---|---|
| `singlestep/6502/`, `singlestep/synertek65c02/`, `singlestep/wdc65c02/`, `singlestep/rockwell65c02/` | SingleStepTests 65x02: 10 000 single-instruction tests per opcode with every bus cycle (stored gzipped) | `https://github.com/SingleStepTests/65x02` | MIT (`LICENSE` in each folder) |
| `dormann/` | Klaus Dormann's 6502 functional test, 65C02 extended-opcodes test (binaries) and decimal test (source) | `https://github.com/Klaus2m5/6502_65C02_functional_tests` | GPL-3.0 (`dormann/license.txt`; run as data, nothing linked) |
