# Differential testing against Mesen 2

`NesTest diff` runs every ROM in Mesen 2 (the accuracy reference) and in our core with the same scripted input and compares, frame by
frame, a hash of CPU RAM and a hash of the picture as PPU color indices. This document describes the setup, how to run it, the
results of a full run over the 646 top-level games of the local library, and the emulator bugs the divergences point to.
The regression baselines (`NesTest baseline`) and the CI workflow are described at the end.

## Mesen setup

* **Version:** MesenCE 2.2.1 since December 2026 (see "MesenCE 2.2.1 as the reference" below); the results section further down
  is the earlier run against Mesen 2.1.1 (official Windows release `Mesen_2.1.1_Windows.zip`, a single self-contained `Mesen.exe`; it
  runs on the installed .NET 8 desktop runtime, nothing is installed system-wide). Unpack either into its own folder, outside the
  repository; both use the same test runner and settings.
* **Portable config:** `NesTest diff` writes `settings.json` next to `Mesen.exe` on first use. A `settings.json` there switches Mesen to
  portable mode, so the harness never reads or changes a Mesen install elsewhere. If a `settings.json` exists that is not the harness
  config, the tool refuses to overwrite it unless you pass `--force-config`. The settings are:
  * `Nes.UserPalette` = 512 entries, entry *i* = `0xFF000000 | i`. Mesen's NES video filter maps each 9-bit pixel
    (emphasis<<6 | palette value) through this table, so `emu.getScreenBuffer()` returns the raw **color index** and nothing about
    palettes, NTSC filtering or emphasis tinting gets in the way. Our side compares `Ppu.IndexBuffer`, which holds the same 9-bit value.
  * `NtscOverscan`/`PalOverscan` all 0 (full 256x240 picture), `EnableHdPacks` off, audio off.
  * `RamPowerOnState = AllZeros` (Mesen's default; our `Nes.PowerOn` also clears RAM). Mesen applies it to secondary OAM too, so the
    harness sets our `Ppu.PowerOnSecondaryOam = 0` (default `$FF`). `RandomizeCpuPpuAlignment = false` and
    `RandomizeMapperPowerOnState = false` (both Mesen defaults), so Mesen uses its fixed default CPU/PPU alignment (see below).
  * `AutoConfigureInput = false`, standard controllers in ports 1 and 2, nothing in the expansion port, no key bindings
    (no host keyboard input can leak in).
  * `Debug.ScriptWindow.AllowIoOsAccess = true` so the Lua script may write its result file.
  * Everything else is Mesen's default (region Auto, game database enabled, `RestrictPpuAccessOnFirstFrame` off, no OAM decay, ...).
* **Test runner:** `Mesen.exe --testrunner <script.lua> <rom> --timeout=<s> --enablestdout` (Mesen 2's `TestRunner.cs`: headless,
  maximum speed, process exit code = `emu.stop(code)`). Its stdout carries the ROM loader log, from which the harness takes the mapper
  and submapper Mesen actually used (after its game-database override).
* **Zips:** the test runner cannot open zip archives (it returns -1 without output), so the harness extracts the ROM entry (the same
  entry our `Cartridge.ExtractZip` picks) to a temporary work folder (`%TEMP%\nesdiff-<pid>`, deleted afterwards). Every Mesen run uses
  a fresh file name, so a battery save Mesen writes on exit is never loaded by the next run. Zips that contain an IPS/UPS/BPS patch are
  skipped (we would apply it, Mesen would not).

### What is compared, and when

The generated Lua script hooks two events:

* `inputPolled` (Mesen polls the pads at scanline 241 dot 0): `emu.setInput(...)` with the scripted pad-1 byte for frame *n*, where *n*
  is the number of `endFrame` events seen so far.
* `endFrame` (scanline 240 dot 0, *in the middle of a CPU cycle*): hash RAM ($0000-$07FF, FNV-1a over little-endian 32-bit words read with
  `emu.read32(.., nesInternalRam)`) and the screen (FNV-1a over the 61440 indices), and write `n ramhash screenhash`.

Our side (`DiffTest.RunOurs`) uses a new zero-cost hook, `Ppu.FrameEndHook`, raised by the PPU at scanline 240 dot 0, i.e. at exactly
the same PPU position and also mid-CPU-cycle, and sets pad 1 for frame *n* when the frame starts (scanline 241 dot 1; Mesen switches one dot
earlier, which only matters for a `$4016` read in that very dot). Frame 1 is not compared (`--from`, default 2): our PPU starts at scanline
0 dot 0 and never writes the first ~25 pixels of the first frame.

The default input (`DiffTest.DefaultInput`) is: Start for 6 frames at 120, 300 and 480; from frame 600 hold Right and tap A (6 of every 48
frames). `--press <hex>@<from>-<to>` (the `shot`/`InputOpts` syntax, pad 1) replaces it.

### Power-on CPU/PPU alignment (an allowed difference, normalized by default)

Mesen starts its CPU master clock at one CPU cycle (12 master clocks NTSC, 16 PAL), runs **8** reset cycles and puts the PPU at
scanline -1 dot 340; we start at master clock 0, run **7** reset cycles, PPU at scanline 0 dot 0. Both report the same CPU cycle count at
the reset vector, but Mesen's PPU is 2 CPU cycles minus 1 dot further along: **5 dots** (NTSC; 5.4 dots PAL). Both emulators use the same
sub-cycle offset (`PpuOffset` = Mesen's `_ppuOffset` = 1 master clock). The real power-on relationship varies between consoles and power
cycles, so this is a legitimate choice, not a bug, but it makes almost every game diverge within a few frames as soon as code polls
`$2002` or races the NMI (with our native alignment only **17 of 642** games stay identical for 3000 frames, against 316 aligned).

The harness therefore runs our core with `nes.PpuOffset = 1 - (2*cpuDivider - ppuDivider)` (`DiffTest.MesenPpuOffset`, -19 master
clocks NTSC, -26 PAL) by default (`--align mesen`); with that, CPU traces line up to the cycle *and* PPU dot. The CSV keeps the first
divergence under our native alignment in the extra column `native_align_first_diff`; `--align native` swaps the two.

Other legitimate differences seen in this run:

* **Region:** we run each game in the region Mesen picked (from its game database; ours comes from the header, a file-name tag or a
  small CRC table). Mesen chose PAL for 8 games, Dendy for 2 (skipped, we have no Dendy timing).
* **Mapper/submapper:** Mesen's game database overrides iNES 1.0 headers. For 161 of the 642 games the submapper Mesen used differs from
  ours, but in 119 cases that is only "x.2" (bus conflicts) or 7.1/7.2 (AxROM bus conflicts) which made no difference; 42 games run on a
  genuinely different board (table below).
* **Things Mesen does not emulate by default:** PPU warm-up (`RestrictPpuAccessOnFirstFrame` off; our `Ppu.EmulateWarmup` is off by
  default too), OAM decay, OAM row corruption.

## MesenCE 2.2.1 as the reference (December 2026)

The reference was switched from Mesen 2.1.1 to **MesenCE 2.2.1**, the community fork (github.com/nesdev-org/MesenCE, tag `2.2.1`,
June 2026; same `--testrunner`, same portable `settings.json`). Against it the full library at first gave only **330** identical games
(Mesen 2.1.1: 550); 222 games went from identical to diverged (214 screen only, 8 RAM). Two MesenCE changes explain almost all of them:

1. **Delayed `$2007` accesses (PPU DATA state machine).** 100thCoin's commits `4adc78cc` ("Various accuracy improvements", read buffer
   refilled later), `eb334d9f` ("Added a State Machine for PPUDATA Writes": `_ppuMemoryDataWriteStateMachine = 5`, the write and the
   read are performed 5 PPU cycles after the register access) and `baa31e5e` (V is incremented one dot after that) in
   `Core/NES/NesPpu.cpp` (`WriteRam`/`ReadRam`/`UpdateState`). Mesen 2.1.1 and we performed a `$2007` write at once. The difference is
   visible whenever a game writes the palette with rendering off and V in `$3Fxx` (the PPU then outputs palette[V]): every "palette
   streak" pixel run is 5 pixels further right in MesenCE (Adventures of Lolo frame 4, Galaga frame 3, Super Mario Bros. 3 frame 11...);
   a few MMC3 games also see the V increment's A12 edge 5 dots later.
   **Hardware evidence: MesenCE is right.** The 2C02 die (Visual 2C02) has a small state machine (SR latch + 5 D latches) that starts
   when the CPU's `$2007` access ends (M2 falls): ALE for one PPU cycle at t2, then `/WR` at t3.1-t4.0 for a write, `/RD` at t4.0-t4.1
   for a read (timelines in `AccuracyCoin.asm`, "$2007 Stress Test" comments; lidnariq gives the same sequence from Visual 2C02 in
   forums.nesdev.org/viewtopic.php?t=13640: 1 7/8 px `/WR2007`, 1 1/8 px idle, 1 px ALE, 1/2 px idle, 1 px `/WR`). The read timing is
   what AccuracyCoin's "$2007 Stress Test" measures, and our `RdDelay` (6 dots from the register access to the read, V incremented at
   the end of that dot) already matched MesenCE's 5-counter exactly. The write pulse is half a dot earlier than the read pulse, so it
   lands on the same dot. **Fix:** `$2007` writes now go through the same delay (`Ppu.WrDelay = RdDelay`, `DataWriteFires`), and reads
   use the state machine with rendering off too (they used it only while rendering). Whether rendering is on, and the address, are
   taken when the access fires. Back-to-back writes (RMW on `$2007`, 3 dots apart) are unverified on hardware (AccuracyCoin's
   "RMW $2007 Extra Write" test is disabled, "more research required"); we land the pending write early so both writes still happen,
   MesenCE keeps only the second.
2. **Sprites on line 0 from stale secondary OAM.** Fiskbit's `1000562e` ("Implement accurate sprite shifters & allow sprites on
   scanline 0") makes MesenCE fetch and draw the sprites left in OAM2 on the pre-render line, as we already did (AccuracyCoin "Sprites On
   Scanline 0"). Mesen initializes OAM2 from `RamPowerOnState` (all zeros in the harness config: sprite Y=0 tile 0 is in range of the
   pre-render line, 261 & 255 - 0 = 5, so 8 copies of tile 0 row 5 appear at x=0 on line 0); our power-on OAM2 is `$FF` (no sprite).
   84 of the 222 games differed only on row 0 of a boot frame for this reason (10-Yard Fight frame 4: x=2,3,5,6 colour `03`). Power-on
   OAM2 contents are undefined on hardware, so this is an allowed difference: the core keeps `$FF` by default and the harness sets the new
   `Ppu.PowerOnSecondaryOam = 0`, like it normalizes the power-on alignment.
   On odd frames with rendering on, the skipped pre-render dot also changes line 0's sprites; this was modelled wrongly until
   December 2026 (all 8 pixels at x = 0, see "Line-0 sprites on skipped-dot frames" below).

**Classification of the 222 lost games** (from the first diverging frame of the MesenCE run, then re-run with both fixes):

| cause (first difference) | games | identical after the fixes |
|---|---:|---:|
| palette streaks / `$2007` timing (screen, rows other than 0) | 130 | 98 |
| row 0 only: stale OAM2 sprites on line 0 | 84 | 73 |
| RAM (MMC3 / RAMBO-1 IRQ: stack bytes; the V increment's A12 edge moved) | 8 | 4 (Hudson's Adventure Island III, Jackie Chan, Jetsons, Super Donkey Kong 2) |
| **total** | **222** | **175** |

The 47 that still diverge are MesenCE behaviour we consider wrong or unverified:

* **MesenCE 2.2.1 fails 6 AccuracyCoin tests we pass** (run headless with `--testrunner`, results read from `$0400-$04FF`):
  "BG Serial In", "Stale Sprite Shift Regs", "Frozen OAM2 Increment", "ALE + Read", "Hybrid Addresses" and "DMC Reload Timing".
  The single-pixel differences where rendering is re-enabled mid-line (Bubble Bobble, Superman, Solomon's Key, Bonk's Adventure,
  Legendary Wings, Mutant Virus, Alpha Mission: one pixel, ours a stale BG shifter colour, MesenCE the backdrop) are the BG shifter
  serial input / stale shifter behaviour those tests check.
* **Row 0 on later frames** (Gun Smoke, Lemmings, Overlord, Ironsword, Slalom, Puzznic, ...): our bug, fixed in December 2026
  (next section).
* **Sprite rows on later frames** (Beauty and the Beast, Captain Skyhawk, Karate Kid, Pinball, California Games, Felix the Cat,
  Snake's Revenge, Rolling Thunder, ...: whole sprite rows present in one emulator only, all identical with Mesen 2.1.1): MesenCE
  rewrote sprite fetch and the sprite shifters (`1000562e`, `e33b929d`) and OAM2ADDR handling (`49eb0b33`); not traced game by game.
* **RAM:** Wario's Woods (frame 11) and Toki (frame 1403), MMC3 IRQ timing (stack bytes), not traced yet.

**Full library after the fixes** (642 compared, 3000 frames, same input): **506 identical** against MesenCE 2.2.1 (before: 330;
Mesen 2.1.1 with the old core: 550). 176 games became identical, none was lost; 136 diverge (113 screen only, 22 RAM, 1 both).
89 of the 92 games that already diverged against Mesen 2.1.1 still do (reasons further down; 3 now match); 47 of the 550 that were
identical against 2.1.1 now differ because of the MesenCE behaviour described above.

MesenCE's default power-on CPU/PPU alignment is unchanged from 2.1.1 (`NesConsole` / `NesCpu` start-up code untouched since the fork;
CPU traces still line up to the cycle and dot with `MesenPpuOffset`), so the harness alignment needed no change.

### The 136 remaining games (December 2026)

**Full library after the line-0 sprite fix below** (642 compared, 3000 frames, same input, 4 jobs): **519 identical** against MesenCE
2.2.1 (was 506): 13 gained, none lost; 123 diverge (99 screen only, 23 RAM, 1 both). Every one of the 123 is classified below.

Each group was confirmed by temporarily reproducing the MesenCE 2.2.1 behaviour in our core (environment-variable toggles, not
committed) and re-running the diff on the group: a game counts as explained when it becomes identical for 3000 frames. Register writes
around the first differing pixel were compared with the new `diff --regs` option (PPU, `$4014` and mapper writes with the PPU
position, both emulators), and the OAM and palette contents of the diverging frame with the new OAM/palette dump compare.

**Fixed: line-0 sprites on skipped-dot frames (our bug).** On an odd frame with rendering on, the pre-render line's dot 340 is skipped,
and with it the step that switches the sprite units from drawing to counting. We drew all 8 pixels of every sprite left in OAM2 at
x = 0-7 of line 0. On hardware the unit outputs and shifts only its *first* pixel at x = 0, then starts counting from X one dot late,
so the other 7 pixels land where they normally are (Fiskbit, forums.nesdev.org/viewtopic.php?t=26291: "the first pixel should
alternate between X=0 and the correct location. The other 7 pixels of each sprite are drawn as normal"; MesenCE 2.2.1 does the same
through `_dotSkipped`). `Ppu._sprSkipStart` / `SkippedDotSpriteStart` now does this; AccuracyCoin stays 147/147 ("Sprites On
Scanline 0" only checks the x = 0 pixel). 13 games became identical: Dragon Power, Lemmings, Overlord, Super Glove Ball, Gun.Smoke,
Puzznic, Hottaaman no Chitei Tanken, Super Spy Hunter, Remote Control, Ironsword, Slalom, Chip 'n Dale 2, To The Earth.

**MesenCE 2.2.1 behaviour that hardware tests show to be wrong:**

| MesenCE 2.2.1 behaviour | evidence that it is wrong | games identical when we copy it |
|---|---|---:|
| background shifters reloaded at dot 8k+1 and the attribute taken from a previous/current tile pair, shifters not fed 1s/0s | AccuracyCoin "BG Serial In" and "Stale BG/Sprite Shift Regs" (MesenCE fails, we pass); MesenCE's own post-2.2.1 commit `d76660c4` ("Fixed BG/Sprite shifter edge cases") moves the reload to the last dot of the 8-dot group, as we do | 41 |
| no hybrid nametable address when `$2006`/`$2007` changes V between the NT fetch's ALE dot and its read dot | AccuracyCoin "Hybrid Addresses" (MesenCE fails, we pass) | 15 |
| sprite output/shift gated by the later of its two `$2001` rendering flags (one dot later than ours) | AccuracyCoin "Stale Sprite Shift Regs" (MesenCE fails, we pass) | 4 |

The 41 (BG shifters): Dick Tracy, Solomon's Key, 3-D WorldRunner, Spelunker, Mechanized Attack, Sqoon, Star Force, Action 52,
Mission Cobra, F-15 City War, The Mutant Virus, G.I. Joe, Super Pitfall, Alpha Mission, Guerrilla War, Super Spike V'Ball + NWC,
Home Alone, Superman, Indiana Jones and the Temple of Doom, JJ, Quattro Adventure, Joust, Ring King, Bonk's Adventure, Terminator 2,
Road Runner, Bubble Bobble, Terra Cresta, RoadBlasters, Legendary Wings, Tiger-Heli, Legends of the Diamond, Linus Spacehead,
Cheetah Men II, Low G Man, Chubby Cherub, Silent Assault, City Connection, M.U.S.C.L.E., Sky Shark, Wolverine. They all enable
rendering (`$2001`) mid-line or toggle it during the visible frame, 1 to ~60 dots before the first differing pixel.
The 15 (hybrid addresses): Total Recall, Isolated Warrior, Rad Racer II, Twin Eagle, Rampart, Knight Rider, Fantasy Zone, Star Force
2010 (SF2010), TwinBee 3, Mission: Impossible, The Guardian Legend, Werewolf, North & South, Heavy Barrel, Yo! Noid (Demon Sword and
Stunt Kids move to a later frame). The 4 (sprite enable): Challenge of the Dragon, Star Soldier, Day Dreamin' Davey, Eliminator Boat
Duel. With the BG, hybrid and OAM-corruption toggles together 5 more match (Mega Man 3, Double Dragon II, Trojan, Seicross,
Snake's Revenge).

**Allowed / undecidable differences:**

* **OAM row corruption after rendering is turned off mid-frame** (Karate Kid, California Games, Felix the Cat, Pikachu Y2K, Captain
  Skyhawk, Fantastic Adventures of Dizzy: identical when we seed the corrupted row 3 dots after the `$2001` write instead of 2 and,
  like MesenCE's default config, do not corrupt when rendering comes back on a visible line). AccuracyCoin's "OAM Corruption" test
  says the delay depends on the CPU/PPU clock alignment (2 dots for alignments 0/3, 3 for 1/2), so neither emulator is wrong; we
  follow AccuracyCoin's synopsis that the corruption happens on the first dot rendering is back, on a visible line too.
* **Top Gun** (whole screen from frame 2, RAM identical for 3000 frames): its iNES header sets the VS System flag (byte 7 = `$01`);
  MesenCE runs it on a VS RGB PPU palette, we use the NES palette. A header/dump artifact.
* **RAM**, unchanged verdicts: `$4010` written on the DMC reload cycle (Blades of Steel, Fire Hawk, Journey to Silius, Days of
  Thunder, Galaxy 5000, Gremlins 2, Kirby's Adventure PAL, Lone Ranger, Sword Master, TMNT Tournament Fighters, TMNT II, Tiny Toon
  Cartoon Workshop: AccuracyCoin "DMC Reload Timing", MesenCE fails); Mickey's Safari (per-dot sprite pattern fetch, above); Final
  Fantasy II and Magic Darts (open-bus decay time, above); J.Y. Company 90/209/211 and 91 (Donkey Kong Country 4, Mortal Kombat 3,
  Super Contra 3, Super Mario World, Tekken 2, Street Fighter III: MesenCE clocks the IRQ prescaler while the counter is disabled and
  counts mapper 91 like MMC3's filtered counter; we follow the nesdev wiki, see commit `7ee6dfe`).

**Not explained yet** (the first difference is still there with all MesenCE behaviours above reproduced): sprite rows present in one
emulator only, with OAM contents that differ from a mid-frame `$2001`/`$4014` sequence (Rolling Thunder, Caveman Games, Elevator
Action, Paperboy, Pinball, Beetlejuice, Beauty and the Beast, Big Nose Freaks Out, Ultimate Stuntman, Silent Service, T&C Surf
Design, Magmax: rendering toggled near an OAM DMA, MesenCE's OAM2ADDR and corruption rules differ from ours in more than the seed
delay); single-pixel or short-run differences after mid-frame scroll/`$2007` writes (1943, Legend of Kage, 58-in-1, Commando, Rad
Gravity, Star Trek: 25th Anniversary, Ninja Gaiden II, Operation Wolf, Karnov, Ultimate Air Combat, Wacky Races); Alien Syndrome
(mapper 158, rows 227-239 after a `$2000` write at the status bar split); RAM: Mendel Palace (frame 16), Fist of the North Star
(1355), Wario's Woods (11), Toki (1403). None of these is backed by a failing test on our side.

## Usage

    # from the folder that contains testroms/ (only needed for test ROMs)
    dotnet tools/NesTest/bin/Release/net11.0/NesTest.dll diff <dir|rom|@list.txt>... --mesen <path>\Mesen.exe
        [--frames 3000] [--out diffout] [--jobs N] [--timeout 600] [--trace | --trace-frames K] [--ram-only]
        [--align mesen|native] [--from 2] [--press <hex>@<a>-<b> ... | --input <file>] [--keep] [--work dir] [--force-config] [--regs]
        [--at-oam] [--no-oam-corruption] [--rows a-b]

* Directories are scanned for `.nes/.zip/.unf/.fds` (top level only); `@list.txt` = one path per line. FDS images are skipped.
* One Mesen process per ROM, `--jobs` in parallel (default: cores - 2). A 3000-frame Mesen run takes 15-40 s under full load.
* Output (`--out`): `diff.csv` (one row per ROM: status, our mapper / Mesen's, region, first diverging frame overall / for RAM / for the
  screen, `kind` = ram|screen|both, differing RAM bytes and pixels at that frame, native-alignment first diff), and for each diverging ROM
  `<rom>.png` (ours | Mesen | difference in red) and `<rom>.txt` (the RAM bytes that differ, the first 24 differing pixels with both color
  indices, and with `--trace` a CPU trace comparison).
* Second pass: for each diverging ROM both emulators are re-run up to the first diverging frame *F* and dump full RAM and screen there.
  With `--trace` (or `--trace-frames K`) both also log every instruction (PC, A, X, Y, P, SP, CPU cycle, scanline, dot; Mesen via an `exec`
  memory callback + `emu.getState()`, ours with disassembly) from endFrame *F-K* to *F*; the report shows the first instruction where the
  timing (cycle/dot) or the registers disagree, with context. That usually names the culprit directly (an `LDA $4016` returning a
  different bit, an IRQ taken one instruction earlier, an `STA $4015` stalling a different number of cycles...).
* `--regs`: instead of the instruction trace, log the register writes of the traced frames in both emulators (`$2000-$3FFF`, `$4014`,
  `$4020-$5FFF`, `$8000+`) as `W addr=val SL:y DOT:x` (Mesen via a write memory callback). Ours are reported one dot later than Mesen's
  (end of the CPU cycle vs its middle), consistently. The diverging frame's report also lists differing OAM bytes and palette entries
  ("OAM differs", "palette differs"), and the header gives the first frame whose OAM differs (per-frame OAM hash); `--at-oam` dumps
  and traces at that frame instead of the first screen/RAM difference. `NESDIFF_TRACE_DIR=<dir>` keeps both full traces.
* `--ram-only` ignores screen hashes (useful when a harmless pixel difference hides the first RAM divergence).
* `--input <file>`: pad-1 input from a file, one byte per frame (`NesTest gamerig` writes its run as `input.bin`), for long game runs.
  `--no-oam-corruption` runs ours without OAM row corruption (Mesen's default, and the apps'). `--rows a-b` hashes only those picture
  rows on both sides (e.g. `8-231`, what a TV shows). A diverging ROM's report ends with every run of frames whose screen differs.
* Statuses: `identical`, `diverged`, `skip-ours` (we cannot load it: unsupported mapper, bad file), `skip-mesen` (Mesen's loader failed or
  no frame was produced), `skip-mesen-timeout`, `skip-dendy`, `skip-fds`, `skip-patched`, `error`.

## Results: 646 top-level zips, 3000 frames

Run of 2026-12-14 against Mesen 2.1.1, default input, Mesen-aligned power-on phase, `--trace`; RAM divergences re-run with
`--ram-only --trace-frames 2` for the trace buckets below.

| | games |
|---|---:|
| compared | 642 |
| **identical for 3000 frames (RAM + screen)** | **316** (49%) |
| diverged | 326 |
| &nbsp;&nbsp;screen only (RAM identical for all 3000 frames) | 219 |
| &nbsp;&nbsp;RAM diverged | 107 |
| skipped: Mesen failed to load (Deep Dungeon 4, Wrecking Crew [VS]) | 2 |
| skipped: Dendy per Mesen's DB (Dragon Quest VI, Super Contra 7 [pirate]) | 2 |
| skipped: unsupported by us | 0 |
| identical with our *native* power-on alignment | 17 |

First diverging frame (any kind): 2-10: 124, 11-60: 43, 61-300: 45, 301-1000: 81, 1001-3000: 33.
First RAM divergence: 2-10: 8, 11-60: 11, 61-300: 10, 301-1000: 39, 1001-3000: 39.
PAL (Mesen's choice): 8 compared, 5 diverged (Dr. Mario and Ufouria hit the PAL DMA difference below).

By mapper (ours; compared / identical / diverged / of which RAM diverged):

| mapper | compared | identical | diverged | RAM diverged |
|---|---:|---:|---:|---:|
| 4 MMC3 | 195 | 95 | 100 | 38 |
| 1 MMC1 | 184 | 99 | 85 | 26 |
| 2 UxROM | 71 | 33 | 38 | 10 |
| 3 CNROM | 51 | 30 | 21 | 2 |
| 0 NROM | 34 | 16 | 18 | 2 |
| 7 AxROM | 24 | 18 | 6 | 1 |
| 11 Color Dreams | 21 | 10 | 11 | 4 |
| 71 Camerica | 11 | 0 | 11 | 3 |
| 5 MMC5 | 7 | 1 | 6 | 6 |
| 79 NINA-03/06 | 6 | 3 | 3 | 0 |
| 90 J.Y. Company | 4 | 0 | 4 | 4 |
| 64 RAMBO-1 | 3 | 0 | 3 | 2 |
| 225 | 3 | 1 | 2 | 1 |
| 23, 66, 228, 232 | 2 each | 0 | 2 each | 2, 1, 0, 0 |
| 34, 118, 119 | 2 each | 1, 1, 2 | 1, 1, 0 | 0 |
| 9, 10, 19, 68, 69, 144 | 1 each | 1 each | 0 | 0 |
| 13, 22, 47, 91, 99, 113, 205, 211 | 1 each | 0 | 1 each | 22, 91, 99, 113, 211 |

### Screen-only divergences (219 games, RAM identical for 3000 frames)

Classified from the first diverging frame's pixel list:

| bucket | games | examples |
|---|---:|---|
| isolated single pixels spread over several rows, one per `$2007` write while rendering is off and V points into the palette | 100 | 1942 (f7), 1943, AD&D Heroes of the Lance, Adventures of Lolo 1/3, Elevator Action |
| short run of pixels (1-16) on 1-2 rows: a mid-scanline register write lands a few dots apart | 77 | Athena, Action 52, Barker Bill's Trick Shooting, Crystalis, Chubby Cherub |
| other small areas, incl. one 8x5 sprite on the Codemasters logo in **all 11** Camerica games | 29 | Micro Machines, Fire Hawk, Big Nose the Caveman, Dick Tracy, Karnov |
| exactly 2 pixels whose emphasis bits differ (`$2001` emphasis change) | 10 | Battle Chess, Indiana Jones, Ironsword, Punisher, Widget |
| whole-picture difference | 3 | Top Gun (frame 2, backdrop 09 vs 00), Commando (f6), Digger |

### RAM divergences (107 games), classified from the CPU trace at the first RAM difference

| bucket | games | examples |
|---|---:|---|
| `LDA $4016/$4017` returns a different bit 0 | 34 | Super C, Bomberman II, Castlevania II, Contra Force, TMNT, Batman, Snake's Revenge, Ultima V |
| board differs from Mesen's game DB (submapper/mapper) | 12 | StarTropics 1/2 (4 vs MMC6 4.1), Alien 3 / Crash Dummies / Mickey's Safari / Spider-Man (4 vs MC-ACC 4.3), Rolling Thunder (4 vs 64), Contra / Wai Wai World (23 vs 23.3), Deathbots (113 vs 79), 260-in-1 (7 vs 235), Dr. Mario (1 vs 1.5) |
| timing already off when the trace window starts (drift earlier; needs `--trace-frames` > 2) | 12 | Lemmings, Pinball, Deja Vu, Journey to Silius, Kirby's Adventure (PAL), L'Empereur, Uncharted Waters |
| IRQ taken one instruction later than Mesen | 9 | MMC3: Mega Man 5, Jungle Book, Gargoyle's Quest II, Nintendo World Cup, Wario's Woods; J.Y. 90: Super Mario World, Tekken 2, MK3; 91: Street Fighter III |
| IRQ taken one instruction earlier than Mesen | 8 | RAMBO-1 (64): Klax, Skull & Crossbones; MMC5: Castlevania III, Laser Invasion; MMC3: Hunt for Red October, Kid Klown; 211: DKC4; 90: Super Contra 3 |
| read of `$6000-$7FFF` returns 00 (our PRG-RAM) where Mesen returns open bus (`$7F`) | 8 | Castlevania, Ghosts'n Goblins, Ninja Gaiden 1/2, Rambo, Whomp'Em, Super Spy Hunter, Super Donkey Kong 2 |
| `$2002` value differs (sprite-0 hit / overflow / open-bus bits) | 7 | Bubble Bobble, Deathbots, Raid 2020, Pesterminator, Super Dodge Ball, T&C Surf Design, Final Fantasy II, Magic Darts |
| `$2002` read at pre-render dot 0-1: we still return sprite-0/overflow set, Mesen has cleared them | 6 | Cobra Command, Goonies II, Legacy of the Wizard, Shingen, Sunday Funday, TwinBee 3 |
| CPU stall after an APU write differs (DMC DMA) | 6 | Sword Master, Gremlins 2, TMNT III, TMNT Tournament Fighters, Ultimate Air Combat, Ufouria (PAL) |
| `$2004` read during rendering | 2 | Big Nose Freaks Out, Dizzy the Adventurer |
| MMC5 `$5204` in-frame flag | 2 | Gemfire, Nobunaga's Ambition 2 |
| back-to-back `$2007` reads | 1 | Ms. Pac-Man |

## Bug candidates

Ordered by the number of games affected. "Ours" refers to `src/NesCore`. None of these were fixed here (the core is being changed
concurrently for AccuracyCoin), except the one-line mapper 225/228 fix noted at the end.

1. **`$2007` access: VRAM address increment is immediate** (`Ppu.cs` `WriteRegister`/`ReadRegister` case 7 call `IncrementV()` at once).
   Mesen delays the increment by one PPU cycle (`_needVideoRamIncrement`, applied at the end of the next `UpdateState`, with the comment
   that the full_palette tests show single-pixel glitches with the old address on hardware). With rendering off and V in `$3F00-$3FFF` the
   pixel output is the palette entry at V, so at each write the pixel shows the *next* entry's old value with us and the freshly written
   entry with Mesen. ~100 games (all palette uploads that straddle visible lines), screen only.
2. **DMC DMA vs. controller / APU reads** (`Nes.cs` `ProcessPendingDma`, ported from an older Mesen). Mesen 2.1.1 additionally
   (a) skips the halt-cycle read of `$4016/7` when the DMC sample address has the same low 5 bits as the CPU read (`skipFirstInputClock`:
   /OE stays asserted, the pads see one read), (b) skips the halt-cycle dummy read of `$4016/7` when the DMA was aborted, and (c) on PAL
   only starts DMA on an opcode fetch (so PAL has no bit deletions). 34 games read a different controller bit (bit deletion vs none), and 6
   stall a different number of cycles right after `STA $4015`/`$4010`/`$4005` (Sword Master: Mesen steals 4 cycles at the instruction after
   `STA $4015`, we do not; TMNT III/Tournament Fighters: 1 cycle; Ufouria and Dr. Mario are PAL). Also check the DMC "load" DMA start delay
   after enabling the channel (Mesen `_transferStartDelay`).
3. **Phantom PRG-RAM on boards without it** (`Cartridge.PrgRamSize` defaults to 8 KB, `BankedMapper.CpuRead` maps it at `$6000` for every
   board). Mesen maps open bus there unless the header/game DB declares WRAM; games that read stray pointers into `$7Fxx` (Castlevania,
   Ninja Gaiden 1 and 2, Ghosts'n Goblins, Rambo, Whomp'Em, ...) get 00 instead of the open-bus high byte and take different paths.
   Needs a per-board WRAM decision (NES 2.0 RAM size, a board/CRC table) rather than a global default. 8 games.
4. **IRQ timing on scanline-counter mappers.** With identical cycle/dot traces, the IRQ is taken one instruction *later* than Mesen on
   MMC3 (Mega Man 5, Jungle Book, Gargoyle's Quest II, NWC, Wario's Woods: the IRQ hits around dot 260-290) and J.Y. 90/91, and one
   instruction *earlier* on RAMBO-1 64 (Klax, Skull & Crossbones: Mesen delays the RAMBO-1 IRQ by a CPU cycle), MMC5 (Castlevania III,
   Laser Invasion) and 211. For MMC3 compare the A12 rise detection/filter and the IRQ line latency in `Mappers/Mapper004.cs` and
   `A12Mappers.cs` against Mesen's `MMC3.h` (`_irqDelay`/A12 watcher). Kid Klown takes an MMC3 IRQ in vblank right after
   `STA $2006` = `$3F00` (A12 rise from a `$2006` write; Mesen applies `$2006` with a 3-dot delay and its A12 filter rejects it). 17 games.
5. **Game database / submapper detection for iNES 1.0 dumps** (no DB in `Cartridge.cs`). Mesen's DB turned 42 of these games into a
   different board; 25 of them diverge, 12 in RAM: MMC6 (StarTropics 1/2 read `$7xxx` with MMC6 RAM protection: we return open bus `$71`,
   Mesen 0; there is no MMC6 support at all), MMC3 MC-ACC 4.3 (Acclaim: Alien 3, Crash Dummies, Mickey's Safari, Spider-Man, T&C 2,
   Roger Clemens: IRQ fires a few dots later on the real board), Tengen RAMBO-1 dumped as mapper 4 (Rolling Thunder, Road Runner),
   Namco 206 dumped as 4 (Fantasy Zone, Ring King), VRC2/4 23.3 (Contra, Wai Wai World), 113 vs 79 (Deathbots), 7 vs 235 (260-in-1),
   1.5 (SEROM/SHROM: Dr. Mario, Palamedes, Sesame Street 123), 34.1 (Impossible Mission II), 118 vs 158 (Alien Syndrome).
   A CRC-keyed board table (or importing Mesen's `MesenNesDB.txt` format) would fix all of these.
   **Done:** `GameDb.cs` + `Resources/gamedb.csv.gz` (then generated by `NesTest dbgen` from `MesenNesDB.txt`; since replaced by a
   database built from MAME's CC0 software lists with `NesTest dbgen mame`, see `Resources/LICENSE-gamedb.txt`),
   applied to iNES 1.0 headers (NES 2.0 headers are trusted), plus MMC6 (4.1), MC-ACC (4.3), 158 and SEROM (1.5).
   `NesTest dbcheck <roms>` lists what the database changes; `NES_GAMEDB=0` disables it for A/B runs. StarTropics 1/2, Alien 3,
   Crash Dummies and Impossible Mission II are now identical. Mickey's Safari still diverges later than before (MC-ACC prescaler
   phase, it depends on the A12 edges our PPU emits in vblank), Rolling Thunder diverges on RAMBO-1 IRQ timing (bucket 4).
6. **`$2001` emphasis timing:** in 10 games exactly two pixels differ, always with the emphasis bits applied 2 dots later by us than by
   Mesen (in both directions: emphasis set and cleared). `Ppu.cs` applies `_emph` immediately on the write; Mesen latches it with
   `UpdateGrayscaleAndIntensifyBits` relative to its pixel pipeline. Probably the same 2-dot offset is behind part of the 77
   "short run of pixels" cases (mid-line `$2001`/`$2006` writes on rendering-off lines: Barker Bill, Crystalis, Athena, Action 52).
7. **Sprite-0 hit / `$2002` corner cases:** 7 games read a different sprite-0/overflow bit in mid-frame `$2002` polls (both directions:
   Bubble Bobble, Pesterminator and Deathbots miss a hit Mesen reports; Raid 2020 and Super Dodge Ball see one Mesen does not). 6 more
   read `$2002` in the first dots of the pre-render line: Mesen clears sprite-0/overflow at dot 0, we at dot 1 (nesdev says dot 1; this one
   is probably a Mesen simplification and could be accepted). `$2002` open-bus bits: Mesen decays an unrefreshed bit after 3 frames, we
   after 36 (~600 ms, closer to measured hardware) - Final Fantasy II and Magic Darts diverge on that; accept or align.
8. **Codemasters logo sprite (all 11 Camerica/mapper 71 games):** an 8x5 block next to the "Code Masters" logo is drawn from a sprite by us
   and from the background by Mesen (frames 33-69). RAM is identical, so it is OAM content/evaluation (the intro uses `$2003/$2004`
   tricks; Big Nose Freaks Out and Dizzy also read `$2004` mid-frame and get different N/V flags). Look at `$2004` reads/writes during
   rendering and the OAMADDR behaviour.
9. **MMC5 `$5204` in-frame flag:** Gemfire and Nobunaga's Ambition 2 poll `$5204` around scanline 0 dot 3-9; we already report
   "in frame", Mesen does not yet (`Mappers/Mapper005.cs` scanline detection timing). Castlevania III / Laser Invasion IRQ one
   instruction early is probably the same.
10. **Back-to-back `$2007` reads** (Ms. Pac-Man, `LDA $2007` twice 4 CPU cycles apart in vblank): we return the second read normally,
    Mesen returns open bus because its `_ignoreVramRead` window (6) counts PPU cycles from the first read differently.
11. **Mapper 225/228 nibble RAM** (`$5000-$5FFF`): we returned the 4-bit value with D4-D7 = 0; on hardware the upper bits float. Fixed
    here (`Mappers/Discrete.cs`, D4-D7 = open bus). Mesen has no RAM there at all (its multicart menus may behave differently; 58-in-1,
    72-in-1 still differ for that reason).

### Status of the PPU candidates (1, 4, 6, 7, 8, 10)

Fixed in `Ppu.cs` (AccuracyCoin unchanged at 136/147, `testsuite` OK):

* **1:** `$2007` read/write increments V at the end of the next dot. The delayed `$2006` V update is likewise applied at the *end* of
  the 3rd dot (it was the start), which removes the single-pixel diffs where a `$2006` write lands on a forced-blank line (Ironsword).
* **6:** grayscale/emphasis act on the video output, which trails the pixel pipeline by two dots: a `$2001` write recolours the last
  two pixels drawn (`RecolorLastPixels`, same rule as Mesen's `UpdateGrayscaleAndIntensifyBits`). The rendering-enable bits are
  pipelined as in Mesen: fetches/sprite evaluation/`$2004`/`$2007` behaviour see a `$2001` change one dot late, the V increments and
  copies two dots late; the pixel output's BG/sprite enable and clip bits act at once. The BG shifters are *not* clocked while
  rendering is off (AccuracyCoin "Stale BG Shift Registers"; Mesen keeps shifting).
* **7:** the mid-frame sprite-0/overflow polls (Bubble Bobble, Deathbots, Pesterminator, Raid 2020, Super Dodge Ball) were the
  rendering-enable pipeline above and are now identical; the pre-render dot-0 reads (Cobra Command, Goonies II, Legacy of the Wizard,
  Shingen, Sunday Funday, TwinBee 3) were already fixed by the AccuracyCoin "$2002 flag timing" masking (hardware: sprite-0/overflow
  clear at dot 1, but a read on dot 0 latches them after M2 falls, so it already sees them clear). Open-bus decay stays at ~36 frames
  (~600 ms, measured hardware; Mesen uses 3 frames): Final Fantasy II and Magic Darts keep diverging on that, accepted.
* **8:** the Codemasters logo sprite was the OAMADDR bug: if OAMADDR >= 8 when rendering runs on pre-render dots 1-8, the 8 bytes at
  OAMADDR & $F8 are copied over OAM 0-7 (NESdev wiki, OAMADDR). The Codemasters intro leaves rendering on while its OAM DMA runs into
  the pre-render line. 5 of the 11 Camerica games are now identical.
* **10 (Ms. Pac-Man):** not a `$2007` timing issue. Both reads happen 12 dots apart in both emulators; the second read returns the
  nametable byte at `$240C`, which is `$2D` for us and `$00` for Mesen, i.e. a nametable mirroring difference (Mesen's game DB), not PPU.

* **4 (MMC3 IRQ one instruction late/early, PPU side):** the PPU now puts V back on the address bus (`Mapper.PpuAddressChanged`)
  when rendering is switched off mid-frame (Mega Man 5 disables rendering with an odd fine Y: the MMC3 counts that A12 rise) and at
  the start of vblank (scanline 240, as Mesen; afterwards a `$2006` write to `$3F00` is no new A12 rise, Kid Klown). Mega Man 5,
  Kid Klown, Jungle Book and Gargoyle's Quest II are now identical, Nintendo World Cup diverges at frame 933 instead of 502.

Remaining known PPU-side differences, all Mesen simplifications: after rendering is re-enabled mid-line, the first pattern fetches use
the stale nametable latch; Mesen uses its `_tile.TileAddr`, which after dots 337/339 holds the raw tile index without the pattern table
base and fine Y (Crystalis, Athena, Barker Bill: one 8-pixel tile on the enable line).

**Accepted: `$4010` written on the DMC timer-reload cycle.** We give the timer the new period (AccuracyCoin "DMC Reload Timing",
hardware answer key: a write on the same cycle as the reload takes the new rate, one cycle later the old one); Mesen reloads with the
old period. The DMC timer phase then differs by the period difference, later DMA stalls land on other instructions and an NMI/IRQ is
eventually taken at a different point (stack bytes differ). Blades of Steel (2.2, `STA $4010` before `$81AF`, frame 2755, 106->84
cycles; RAM diff at 2759), Fire Hawk (71.1, before `$C4D3`, frames 362-401, 106->84; RAM diff at 402, first trace difference a 4-cycle
DMA stall ~22 cycles earlier than Mesen's) and Journey to Silius (1, before `$875E`, frames 924/1004/1374/2707 while a sample plays;
RAM diff at 1454). With the rule disabled all three are identical to Mesen for 3000 frames, so nothing else differs.

Not investigated further: the 12 games whose cycle drift starts before the trace window (rerun them with `--trace-frames 10`), Top Gun
(backdrop color index of frame 2), Commando and Digger (whole-screen color differences on a single early frame), and VS Duck Hunt
(different `$4016` VS bits, DIP switch defaults).

### Accepted: remaining MMC3 RAM divergences (after the sprite-unit / AccuracyCoin 147 PPU)

All ten MMC3 games that still diverged within 3000 frames are hardware-justified differences, none is an MMC3 IRQ bug:

* **`$4010` written on the DMC timer-reload cycle** takes the new rate at once (AccuracyCoin "DMC Reload Timing", answer key recorded
  on consoles; Mesen 2.1.1 reloads with the old rate). It shifts the DMC timer phase, so a later sample's DMA lands
  elsewhere and the stall moves (often across a `$4016` read loop or an IRQ entry: stack bytes differ). Days of Thunder (hit in frame
  1231, rate 253->285), Galaxy 5000 (336, DMC idle, shows at 483), Gremlins 2 (2681), Kirby's Adventure PAL (394), Lone Ranger (2621),
  Sword Master (1391), TMNT Tournament Fighters (1614), TMNT II (1379), Tiny Toon Cartoon Workshop (726). With the rule disabled all
  nine are identical to Mesen for 3000 frames (and AccuracyCoin drops to 146).
* **TMNT II, frame 9 (6 pixels of line 0, screen only):** a stale OAM2 sprite (Y=0, tile/attr/X=$FF, left from the frames that ran with
  rendering on) drawn on line 0 when rendering is enabled in vblank, as on a composite 2C02 (AccuracyCoin "Sprites On Scanline 0").
  Mesen never draws sprites on line 0.
* **Mickey's Safari in Letterland (MC-ACC 4.3), frame 986:** the IRQ handler turns rendering off, uploads the palette and re-enables it at
  line 191 dot ~300, inside sprite slot 5. We fetch that slot's high pattern plane on dots 303-304 (A12 rise, then the slot-6 garbage NT
  fetch makes a falling edge at 305); Mesen loads both planes of a slot at its dot 4 (its own comment calls this an approximation), so
  it skips the slot and sees one A12 falling edge fewer. The MC-ACC divide-by-8 prescaler is then one edge ahead and the IRQ fires one
  slot (8 dots, one instruction) earlier on line 206.

## Regression baselines (`NesTest baseline`)

A baseline is a JSON file with, per ROM, `ramhash:screenhash` at fixed frames (default 600, 1800, 3000) under `DiffTest.DefaultInput`
and our native power-on alignment (same hash functions as `diff`). ROMs are named `test:<path under the test ROM root>` or
`lib:<path under the library root>`; roots default to `./testroms` and `X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)` and are overridden with
`--testroms` / `--lib` or the environment variables `NES_TESTROMS` / `NES_LIB`. Missing files are reported as skipped.

    NesTest baseline check  tools/NesTest/baselines/testroms.json [--testroms dir]   # 290 test ROMs (nes-test-roms), ~2 min on 24 cores
    NesTest baseline check  tools/NesTest/baselines/library.json  [--lib dir]        # 300 games, ~3 min, local only
    NesTest baseline check  tools/NesTest/baselines/gb-library.json  [--roms dir]    # No-Intro Game Boy set, local only
    NesTest baseline check  tools/NesTest/baselines/gbc-library.json [--roms dir]    # No-Intro Game Boy Color set, local only
    NesTest baseline check  tools/NesTest/baselines/nes-set.json     [--roms dir]    # No-Intro NES (headered) set, local only
    NesTest baseline record <file.json> --set "Nintendo - Game Boy"                  # a new baseline of every game in one set folder
    NesTest baseline record <file.json> [--list roms.txt] [--frames 600,1800,3000]   # (re)record; without --list re-records the same ROMs
    NesTest baseline pick   roms.txt [--count 300]     # choose a mapper-diverse game list from the library
    NesTest baseline testlist roms.txt                  # every .nes under the test ROM root

`check` runs in parallel (`--jobs`), prints `CHANGED <rom>: frames 1800 (ram+screen), ...` for every ROM whose hashes changed (or that
now fails/stops failing to load) and exits with 1 if any did. After an intended behaviour change, run `baseline record <file>` and commit
the new JSON along with the change (the diff of the JSON shows which ROMs moved).

* `tools/NesTest/baselines/testroms.txt/.json`: all 290 `.nes` files of
  [christopherpow/nes-test-roms](https://github.com/christopherpow/nes-test-roms) at commit `95d8f621`, which is also the layout of the
  local `testroms/` folder (one ROM, `other/LINUSMUS.NES`, is not an iNES file and is recorded as an expected load error).
* `tools/NesTest/baselines/gb-library.json`, `gbc-library.json`, `nes-set.json`: every game of the No-Intro folders
  `Nintendo - Game Boy`, `Nintendo - Game Boy Color` and `Nintendo - Nintendo Entertainment System (Headered)`, named
  `set:<folder>/<file>.zip` under the ROM-set root (`--roms`, `NES_ROMSETS`, default `X:\Emulators\Roms`). Entries hold the
  system (`GB`/`GBC` by the model the header asks for, or the NES mapper) and `crc`, the CRC32 of the ROM without an iNES header, so a
  file replaced by another dump is reported as "ROM file differs" rather than as a behaviour change; no ROM data is stored. Game Boy
  hashes are of WRAM + HRAM (+ the Color's banks 2-7) and the ARGB picture after frame k, no boot ROM, model Auto.
* `tools/NesTest/baselines/library.txt/.json`: 300 games chosen by `baseline pick`: at least one game for each of the 100 mappers we
  support that occur in the library (top-level zips first, then GoodNES `[!]` dumps from
  `[NES] - GoodNES V3.23b\AlphaSorted` for mappers the top level lacks), the rest filled round-robin across mappers.
  This file is useful only on a machine with that library; run it from anywhere with `--lib <root>`.

## CI

`.github/workflows/ci.yml` (Windows runner, .NET 11): builds `NesEmu.slnx` (core, desktop, tools; Android is not built), fetches
nes-test-roms at the pinned commit, runs `nestest` against its golden log and `baseline check tools/NesTest/baselines/testroms.json`.
The library baseline and the Mesen diff are local-only (they need the ROM library, and the diff needs Mesen).

## Reproducing this run

    # Mesen: unpack Mesen_2.1.1_Windows.zip to e.g. %TEMP%\mesen (any folder outside the repo)
    cd C:\repos\nes
    dotnet <worktree>\tools\NesTest\bin\Release\net11.0\NesTest.dll diff "X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)" --mesen %TEMP%\mesen\Mesen.exe --frames 3000 --out diffout --trace
    # first RAM divergence with a longer trace, for the games that diverged in RAM:
    NesTest diff @ramdiv.txt --mesen ... --ram-only --trace-frames 2 --out diffout-ram

The full run took ~85 minutes on 24 cores (22 Mesen processes; the `--trace` second pass is the slow part, `emu.getState()` per
instruction). Without `--trace` it is roughly half.
