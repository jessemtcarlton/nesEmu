# Game Boy test ROMs

`scripts/fetch-gb-testroms.sh` downloads these into this folder; `NesTest gbtest` runs them (headless, inside GbCore only).
Only this README is committed: the ROMs and pictures stay with their authors.

| Folder | What | Source | Licence |
|---|---|---|---|
| `blargg/` | blargg's cpu_instrs, instr_timing, mem_timing, mem_timing-2, dmg_sound, cgb_sound, oam_bug | `https://web.archive.org/web/2014/http://blargg.8bitalley.com/parodius/gb-tests/` (zips) | none stated: not redistributed |
| `blargg/halt_bug/` | blargg's halt_bug.gb | `https://github.com/retrio/gb-test-roms` (copy of the original single ROM) | none stated: not redistributed |
| `mooneye/` | Mooneye Test Suite, prebuilt `mts-20260714-0944-31510e1` | `https://gekkio.fi/files/mooneye-test-suite/` | MIT (`mooneye/LICENSE`) |
| `acid2/` | dmg-acid2 v1.0 and cgb-acid2 v1.1 with their reference pictures | `https://github.com/mattcurrie/dmg-acid2`, `https://github.com/mattcurrie/cgb-acid2` | MIT (`acid2/LICENSE-*`) |
| `mealybug/` | Mealybug Tearoom Tests (built ROMs from the repository's zip, expected pictures) | `https://github.com/mattcurrie/mealybug-tearoom-tests` | MIT (`mealybug/LICENSE`) |

How each is judged: blargg prints "Passed"/"Failed" on the serial port (or the `$A000` signature protocol); Mooneye executes
`LD B,B` with B, C, D, E, H, L = 3, 5, 8, 13, 21, 34 on success; acid2 and Mealybug compare the picture with the reference PNG.
