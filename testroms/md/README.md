# Mega Drive / 68000 test data

Fetched by `scripts/fetch-md-testroms.sh` into this folder; nothing here is committed except this file.

| Folder | What | Source | Licence | Used by |
|---|---|---|---|---|
| `singlestep/68000` | SingleStepTests 680x0, the 68000 set (v1): about 8000 single-instruction tests per operation, 1,000,060 in all, gzipped JSON (registers, SR, PC, prefetch queue, memory, clocks and bus transactions before and after) | https://github.com/SingleStepTests/680x0 | none stated in the repository: fetched for local testing, never redistributed | `NesTest m68ktest` |
| `240p` | 240p Test Suite 1.21 for the Mega Drive / Genesis by Artemio Urbina (`240pSuite-1.21.bin`): menus, test patterns, a controller test | https://sourceforge.net/projects/testsuite240p (OldFiles/Sega_Genesis-MegaDrive-SegaCD_MegaCD) | GPL-2.0 (a program run inside the emulator, never shipped) | `NesTest mdtest`, `coretest`, the desktop selftest |

`m68ktest` allows three tests of the set that disagree with every other test of their instruction (two ASL.b results whose
register's upper bytes change, one DIVU by zero that stacks the instruction's own address).
