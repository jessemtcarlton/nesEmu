# Test ROM sources and licences

`testroms/` is not part of the repository (only this file is). It holds freely available NES test ROMs written for emulator
and hardware testing. Commercial ROMs never go here. `NesTest testsuite` runs the machine-checkable ones,
`NesTest scoreboard` all of them (results: `docs/accuracy/scoreboard.md`). `scripts/fetch-extra-testroms.sh` downloads everything
listed under "Added" below into an existing `testroms/`.

"No explicit licence" means the author published the ROM for emulator authors to use without stating terms. Such ROMs are fetched
from the author's own site (or an archive of it) and are never redistributed by this project.

## christopherpow/nes-test-roms (base collection)

<https://github.com/christopherpow/nes-test-roms> (the CI pins commit `95d8f621ae55cee0d09b91519a8989ae0e64753b`). Everything in
`testroms/` except the folders listed further down comes from there. The collection has no licence file of its own; terms per author:

| Folders | Author | Licence |
|---|---|---|
| apu_mixer, apu_reset, apu_test, blargg_apu_2005.07.30, blargg_litewall, blargg_nes_cpu_test5, blargg_ppu_tests_2005.09.15b, branch_timing_tests, cpu_dummy_reads, cpu_interrupts_v2, cpu_reset, cpu_timing_test6, dmc_dma_during_read4, dmc_tests, full_palette, instr_misc, instr_test-v3, instr_test-v5, instr_timing, mmc3_irq_tests, mmc3_test, mmc3_test_2, nes_instr_test, nmi_sync, oam_read, oam_stress, pal_apu_tests, ppu_open_bus, ppu_vbl_nmi, read_joy3, sprdma_and_dmc_dma, sprite_hit_tests_2005.10.05, sprite_overflow_tests, vbl_nmi_timing | Shay Green (blargg) | No explicit licence (published on blargg's site for emulator authors) |
| cpu_dummy_writes, cpu_exec_space, ppu_read_buffer | Joel Yliluoma (bisqwit) | No explicit licence |
| dpcmletterbox | Damian Yerrick (tepples) | GNU all-permissive (README.txt) |
| volume_tests | Damian Yerrick | zlib (README.txt) |
| vaus-test | Damian Yerrick | GNU all-permissive variant (README.txt) |
| tvpassfail | Damian Yerrick | README.txt: "Do not distribute this quick and dirty preview version to the public until it has been tested on an NES" (kept local only) |
| 240pee | Damian Yerrick | 240p test suite, zlib (upstream pinobatch/240p-test-mini) |
| nes15-1.0.0 | Mathew Brenaman | BSD-style (LICENSE) |
| exram, scanline, scanline-a1, stomper | Quietust | No explicit licence |
| mmc5test | Drag | No explicit licence |
| mmc5test_v2 | AWJ | No explicit licence |
| fdsirqtests | Sour | No explicit licence (needs the FDS BIOS, not included) |
| MMC1_A12, PaddleTest3, m22chrbankingtest, nrom368, ny2011, scrolltest, soundtest, spritecans-2011, stars_se, stress (NEStress, Flubba), tutor, window5, other/ (nestest by kevtris, demos) | various | No explicit licence unless stated in the folder (other/minipack.txt, other/snow.txt) |

## Added

| Folder | What | Source URL | Licence |
|---|---|---|---|
| accuracycoin | AccuracyCoin (100thCoin), 147 tests on one NROM cart | <https://github.com/100thCoin/AccuracyCoin>, pinned to commit `df7b38b` | MIT at that commit. From commit 8fcf360 (2026-12-24) on, the author's "MIT + NO CLAUDE" licence withholds every right from Anthropic and its AI systems, so later versions are not used here |
| holy_mapperel | Holy Mapperel v0.02 (Damian Yerrick): 40 board-test ROMs for mappers 0, 1, 2, 3, 4, 7, 9, 10, 11, 28, 34, 66, 69, 78.3, 118, 180 | <https://github.com/pinobatch/holy-mapperel/releases/download/v0.02/holy-mapperel-bin-0.02.7z> | zlib (README.md "Legal") |
| allpads | allpads v0.09 (Damian Yerrick): controller identification | <https://github.com/pinobatch/allpads-nes/releases/download/v0.09/allpads.nes> | zlib |
| heemin_famicom_tests | saxtest, n163_rammirroringtest (Heemin) | <https://github.com/HeeminTV/Famicom-Tests> (raw files from `main`) | "Don't Be a Dick" Public License 1.1 (LICENSE.md, permissive) |
| cpu_flag_concurrency | test_cpu_flag_concurrency (bisqwit), source included | <http://bisqwit.iki.fi/kala/test1.zip> | No explicit licence |
| ppu_sprite_hit | blargg's 2010 sprite 0 hit tests (rom_singles + combined) | <https://web.archive.org/web/20140314184537id_/http://blargg.8bitalley.com/parodius/nes-tests/ppu_sprite_hit.zip> | No explicit licence |
| ppu_sprite_overflow | blargg's 2010 sprite overflow tests | <https://web.archive.org/web/20140314184537id_/http://blargg.8bitalley.com/parodius/nes-tests/ppu_sprite_overflow.zip> | No explicit licence |
| time_nes_latency | blargg's audio/video latency tools | <https://web.archive.org/web/20140314184537id_/http://blargg.8bitalley.com/parodius/nes-tests/time_nes_latency.zip> | No explicit licence |
| blargg_apu_older | blargg's older APU tests with reference recordings: square_timer_div2, test_apu_env, test_apu_sweep, test_apu_timers, test_tri_lin_ctr | `.../parodius/nes-tests/older/<name>.zip` (same archive snapshot) | No explicit licence |

## Looked at, not added

| Test | Why not |
|---|---|
| little-things-nes (bntest, mmc1a test, tellinglys; tepples, zlib) | Source only, no prebuilt ROMs; needs cc65 to build |
| FDS-Mirroring-Test, FDS-4023-Test, FDS-Audio-Registers, FDS-4030D1-Addr (TakuikaNinja) | No licence stated; also need the FDS BIOS |
| NES-INC2007Alignment, NES-RMW2007, NES-PaletteCorruption (100thCoin) | No licence stated in the repositories |
| n163_addresswrappingtest (Heemin) | Hot-swap test (boot on NROM, swap in an N163 cart): cannot be emulated |
| nesdev forum attachments (apu_phase_reset, test_apu_2, dma_sync_test_v2, oamtest3, vrc24test, fme7acktest/ramtest, mmc3bigchrram, serom, mmc3irqtest, characterize-vs, ...) | forums.nesdev.org refuses automated downloads (HTTP 403) |
| vrc6test, mmc5 Heemin tests | Hosted on MediaFire / Google Drive only |
| nes-audio-tests (rainwarrior) | Listening tests only (no machine-readable result) |
| mmc5/ (split_*.nes + .png, already present) | Provenance not recorded; kept as a picture test |
