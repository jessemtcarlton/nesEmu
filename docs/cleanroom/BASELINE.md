# Clean-room baseline

Results of the emulator **before** the derived code was removed (commit `742ae7b`), recorded 2026-12-18 with NesTest built
from that commit (Release) and run from `C:\repos\nes` (so `testroms\` resolves), `NES_TEST_THREADS=8`, below-normal priority,
one run at a time. The clean-room implementation is done when every line below is reproduced.

## Summary lines

| Command | Result |
|---|---|
| `NesTest testsuite` | `total 375 pass, 0 fail, 0 known` / `testsuite: OK` (39 s) |
| `NesTest accuracycoin testroms\accuracycoin\AccuracyCoin.nes --quiet` | `AccuracyCoin: 147/147 passed` |
| `NesTest mappertest` | `mappertest: 1454 checks passed, 0 failed` |
| `NesTest revisiontest` | `revisiontest: 262 passed, 0 failed` |
| `NesTest statetest testroms\other\nestest.nes` | `PASS testroms\other\nestest.nes (state 8473 bytes, 4 lag frames)` / `1 passed, 0 failed` |
| `NesTest debugtest testroms\other\nestest.nes testroms\other\nestest.log` | `debugtest: 45 checks passed, 0 failed`; `400 stops; plain hash C7DA4834, debugger hash C7DA4834` |
| `NesTest runaheadtest` | `runaheadtest: 18 passed, 0 failed` |
| `NesTest baseline check <worktree>\tools\NesTest\baselines\testroms.json --jobs 8` | `290 same, 0 changed, 0 missing` |
| `NesTest baseline check <worktree>\tools\NesTest\baselines\library.json --jobs 8` | `300 same, 0 changed, 0 missing` |
| `NesTest statecompat` | `statecompat: 104 passed, 0 failed` |
| `NesTest netplaytest` | `netplaytest: all passed` |
| `NesTest rollbacktest` | `rollbacktest: all passed` (its INFO timing lines are machine-dependent) |
| `NesTest nsftest` | `nsftest: all passed` |
| `NesTest fdstest` | `ALL PASS` |
| `NesTest spritetest` | `spritetest: all checks passed` |

`statetest` reports a state size: removing/adding state fields changes the 8473-byte figure, which is fine; the PASS is what
counts. Everything else should match exactly.

## testsuite table

```
suite                           pass  fail  known
instr_test-v5                     16     0      0
instr_timing                       2     0      0
instr_misc                         4     0      0
cpu_interrupts_v2                  5     0      0
cpu_dummy_writes                   2     0      0
cpu_dummy_reads                    1     0      0
cpu_exec_space                     2     0      0
cpu_reset                          2     0      0
cpu_timing_test6                   1     0      0
branch_timing_tests                3     0      0
blargg_nes_cpu_test5               2     0      0
apu_test                           8     0      0
apu_reset                          6     0      0
blargg_apu_2005.07.30             11     0      0
ppu_vbl_nmi                       10     0      0
vbl_nmi_timing                     7     0      0
ppu_open_bus                       1     0      0
ppu_read_buffer                    1     0      0
blargg_ppu_tests_2005.09.15b       5     0      0
oam_read                           1     0      0
oam_stress                         1     0      0
sprite_hit_tests_2005.10.05       11     0      0
sprite_overflow_tests              5     0      0
dmc_dma_during_read4               5     0      0
sprdma_and_dmc_dma                 2     0      0
mmc3_test_2                        6     0      0
mmc3_irq_tests                     6     0      0
mmc3_test (v1)                     6     0      0
instr_test-v3                     15     0      0
nes_instr_test                    11     0      0
read_joy3                          1     0      0
pal_apu_tests (PAL)               10     0      0
ppu_sprite_hit                    10     0      0
ppu_sprite_overflow                5     0      0
cpu_flag_concurrency               1     0      0
holy_mapperel                     40     0      0
saxtest                            1     0      0
n163_rammirroringtest              1     0      0
nestest (log)                      1     0      0
AccuracyCoin                     147     0      0
total                            375     0      0
```

## runaheadtest throughput (headless, includes snapshot + restore)

```
SMB3                     run-ahead 0:     457 fps (2.19 ms per host frame)
SMB3                     run-ahead 1:     211 fps (4.74 ms per host frame)
SMB3                     run-ahead 2:     105 fps (9.57 ms per host frame)
SMB3                     run-ahead 4:      66 fps (15.09 ms per host frame)
Castlevania III (MMC5)   run-ahead 0:     254 fps (3.93 ms per host frame)
Castlevania III (MMC5)   run-ahead 1:     127 fps (7.84 ms per host frame)
Castlevania III (MMC5)   run-ahead 2:      86 fps (11.65 ms per host frame)
Castlevania III (MMC5)   run-ahead 4:      51 fps (19.46 ms per host frame)
```

These ran while other NesTest work was idle but the machine was otherwise in use; treat them as a rough reference (the DMA
check on every read and the per-cycle stubs are on the hot path, so a large drop is worth investigating).

## Per-ROM hashes

The per-ROM hashes are the stored baselines, which the pre-clean-room build reproduces exactly (see the two `baseline check`
rows above), so no separate copy is kept here:

- `tools/NesTest/baselines/testroms.json` (290 test ROMs under `C:\repos\nes\testroms`, list in `testroms.txt`),
- `tools/NesTest/baselines/library.json` (300 games from the read-only library `X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)`, list in
  `library.txt`; includes the RAMBO-1 games Klax, Skull & Crossbones, Shinobi and Alien Syndrome).

Each entry is the FNV-1a hash of CPU RAM and of the screen colour indices at scanline 240 dot 0 of frames 600, 1800 and 3000
under the diff harness's scripted pad-1 input. Verify with (from `C:\repos\nes`, one at a time):

```
NesTest baseline check <repo>\tools\NesTest\baselines\testroms.json --jobs 8
NesTest baseline check <repo>\tools\NesTest\baselines\library.json --jobs 8
```

`baseline check` exits 1 when any present ROM's hashes changed. Do not `baseline record` over these files until the
clean-room code reproduces them; a hash change means a timing difference somewhere in sections 1-7 of SPEC.md.
