# The hidden-layer check

[All platforms](index.md) · [Priority and mixing modes](modes/index.md) · [Errata](errata.md)

A game can run, draw pictures and still look wrong: a priority setting read the wrong way round hides the player behind the
background. The compatibility sweeps used to call such a game "ok". In December 2026 the SuperGrafx core followed sgxtech.txt's
description of the VPC's priority settings, which has two settings swapped ([errata](errata.md#supergrafx-vpc-priority-settings-01b-and-10b-are-swapped));
1941 Counter Attack's plane, score and status bar showed as sprite-shaped holes in the sea, and the sweep said "ok". The
hidden-layer check catches this class of bug.

## What the cores report

Every core with layered video can fill a per-frame layer report (`ILayerStats` and `LayerStats` in
`src/NesCore/Systems`). It is off by default: the drawing code tests one reference per line or pixel and does nothing else, so
the apps run as fast as before (measured below). When it is on, each core counts, per layer:

- the opaque pixels the layer drew before mixing, and how many of them reached the screen;
- the lines the layer was switched on (layers the hardware has no switch for, such as the Mega Drive's planes and sprites,
  are only counted);
- front sprite pixels, and the holes among them: pixels where the screen shows a layer from behind exactly where a sprite the
  hardware puts in front drew;
- the rarely used priority, mixing, blending and window modes in effect, with their lines.

| Core | Layers | Holes counted for |
|---|---|---|
| NES | BG, sprites, sprites (behind BG) | None: the sprite priority quirk (a behind-BG sprite earlier in OAM covers a front sprite) is logged as the mode "sprite priority quirk", as the priority tiles of the other cores are |
| Super NES | BG1-BG4, OBJ by priority 0-3 | Priority 3 OBJ not masked by a window but covered by a BG (other than mode 1's BG3 on top) |
| Mega Drive / 32X | Planes A and B (low, high), window, sprites (behind high planes), sprites (high), the 32X picture | Front (high-priority) sprites covered by the 32X picture; high-priority sprite pixels the mixer does not show with no 32X dot over them (a guard: zero while the mixer gives high sprites their pixels) |
| SG-1000 / Master System / Game Gear | BG, BG (priority tiles), sprites (mode 4; the TMS9918A modes log their modes only) | None (priority tiles are in front by design; the mode log names them) |
| PC Engine / SuperGrafx | Each VDC's BG, sprites, sprites (behind BG) | VDC 1's front sprites covered by VDC 2 (the VPC's choice) |
| Game Boy / Color | BG (not on where the window covers the line), window (counted; games mask lines with it), OBJ, OBJ (behind BG) | None (Color BG-priority tiles are in front by design; the mode log names them) |
| Game Boy Advance | BG0-BG3, OBJ | OBJ that should be in front by priority but is not, inside an OBJ-visible window |
| Virtual Boy | Worlds (normal, H-bias, affine), objects | None (worlds are painted back to front) |
| Atari 7800 | MARIA objects (direct, characters) | None (painter's order) |
| Atari 5200, Atari 400/800/XL/XE (GTIA) | Playfield, players, missiles | Players set in front of the whole playfield (PRIOR bit 0) that show playfield |
| Lynx | Suzy sprites: the background (types 0 and 1, painted first), other sprites, XOR sprites | None (painter's order) |
| Commodore 64 | Graphics, sprites, sprites (behind graphics) | The VIC-II priority quirk |
| VIC-20 | Characters | None |
| MSX2 (V9938) | BG, sprites | None (sprites are always in front); MSX1 (TMS9918A) logs its modes only |

The Atari 2600 (TIA), the FM Towns and the cores without layers (Game & Watch, Pokemon Mini) have no report. Sega CD discs have none
either: the Sega CD core reports no layers, so `layertest` skips the set and its compat data has no layer figures (a gap, not
checked).

## What the sweeps flag

`NesTest compat`, `snessweep` and `gbatest --part library` turn the report on for one frame in four (`LayerCheck.cs`) and add
three statuses, after the existing ones (a crash or a blank screen still wins):

- **cutout**: front sprite pixels that show a layer from behind. Flagged when at least 10 sampled frames have 64 or more front
  sprite pixels and in at least half of them half of those pixels are holes.
- **hidden-layer**: a sprite layer with substantial content (at least 1% of the picture's pixels, or 64) in at least a quarter
  of the sampled frames, of which under 10% reached the screen in three quarters of those frames. Backgrounds are not checked:
  a plane under another opaque plane is how the hardware works, and games leave pictures in covered planes (the 32X's Doom and
  Zaxxon's Motherbase 2000 keep one in plane B). Parts the hardware puts behind on purpose ("sprites (behind BG)", "sprites
  (behind high planes)" on the Mega Drive, the Super NES's OBJ priorities 0-2) are not checked either.
- **layer-missing**: a background layer the game switched on in 90% of the sampled frames that never drew a pixel while the other layers drew
  a picture in at least half of them, with a tenth of the screen or more left to the backdrop in half of them (an empty layer
  under full-screen layers, such as a text layer kept on, changes nothing on screen). Sprite layers are not checked: games switch sprites on with nothing in them (title
  screens, adventure games without sprites, the 5200's players left empty). Layers the hardware has no switch for are never
  "on".

A flag looked at by eye and shown to be the game's own picture is listed with its reason in `LayerCheck.Explained`
(`tools/NesTest/LayerCheck.cs`), by the game's exact No-Intro title and the exact flag; the sweeps pass it over (the game keeps
the status it has without it) and keep it in the compat data as `explained`. Another dump, another game or another flag of the
same game is still reported, and the baselines report every flag (they name no game). The list and its evidence are under
[Triage](#triage-of-2026-12-28) below.

The numbers are kept in the compat data (`layers` per game in `data/compat/<set>.json`), the flags are on the compatibility
pages, and the baselines keep each game's flags: `NesTest baseline check` reports a flag that appears or goes away as a change.

The mode log of each sweep (`data/modes/<set>.json`, pages under [modes](modes/index.md)) lists every rare mode, the games that
use it, how long, and whether those games are flagged, so a mode only a few games depend on can be reviewed.

## Commands

- `NesTest layertest`: the bookkeeping; the three rules on made-up frames, each threshold tested on both sides (a fake core feeds
  the check: a sprite layer drawing 5% with 0% shown is hidden-layer, at 20% shown it is not, a "(behind ...)" part and a
  background never are; an empty background under 20% backdrop is layer-missing, at 5% backdrop it is not, a sprite layer never;
  50% holes in 10 sampled frames is cutout, at 40% or over 9 frames it is not); the explained list (a listed game's listed flag
  is passed over and kept as "explained", another title, another flag and a run naming no game are still flagged; every listed
  game has a reason and an entry on this page); the baseline `--update-flags` decision; the
  SuperGrafx regression (1941 Counter Attack must be flagged "cutout" with the VPC order sgxtech.txt gives, through the
  test-only switch `Pce.DocumentedVpcOrder`, and not with the corrected one); a sampled frame starting clean (Commodore 64 and
  VIC-20: the frame after a reported one reports the same counts); the Mega Drive's high-priority sprite holes (none without a
  32X); and, for one game of every covered set, the same pictures with the report on every frame as with it off. A set that is
  not unpacked, or whose core reports no layers, is printed as `skipped` with the reason. The zip-only sets (Microsoft MSX and
  MSX2, Commodore 64 and VIC-20, Atari 8-bit Family) are looked for unpacked under `NES_EXTRA_SETS`.

  `layertest` is part of the normal test list ([STYLE.md](../STYLE.md#before-you-commit), [testing](how-we-build-cores.md#9-testing)):
  run it after any change to a core's video mixing, priorities or windows. It needs no options; the ROM sets are read in
  place (`NES_ROMSETS`, default `X:\Emulators\Roms`) and a missing set is skipped, never failed. On 2026-12-27 (after the merge
  of main eab1aac, a shared machine) it took 70 s with the zip-only sets skipped and 80 s with every covered set unpacked under
  `NES_EXTRA_SETS`; exit code 0 when everything passed, 1 otherwise.
- `NesTest layertest game <rom> [--seconds S] [--documented-vpc] [--film <dir> [--every N]]`: one game as the sweep runs it,
  with the per-layer table, the modes and the flags passed over as explained (Super NES games get `snessweep`'s buttons, Start
  then A every two seconds from frame 180, so a sweep's flag shows here; Game Boy Advance games get the default script, not
  `gbatest`'s); `--film` writes a picture every N frames, named with that frame's holes and least-shown
  layer, and a contact sheet.
- `NesTest compat <set> --no-layers`: the sweep without the check (for speed comparisons).
- `NesTest baseline check <baseline.json> --no-layers`: the baseline without the check, so no flags are compared; a hash change
  seen with and without it is not the check's doing. After the merge of main eab1aac, `st-set` shows 11 of 13 entries changed
  both ways (the Super NES timing work main merged after it re-recorded that baseline on 2026-12-26 is the likely cause,
  unverified: not run on a clean main build); `sgx-set` (5) and `pce-set` (297) hold with the check on.

## Speed

Measured with the report off (`compat --no-layers` on this branch against `compat` on the commit before the check), 3600
frames per game, three runs each; the machine was shared with other work, so single runs vary by a few tenths of a second.

| Game | Before (s) | After (s) |
|---|---|---|
| Super Mario Bros. 3 (NES) | 10.0, 10.0, 9.3 | 11.6, 9.8, 9.3 |
| Sonic the Hedgehog 2 (Mega Drive) | 5.4, 5.2, 4.8 | 5.8, 4.7, 4.6 |
| Knuckles' Chaotix (32X) | 5.8, 4.7, 4.6 | 5.8, 4.7, 4.6 |
| Sonic the Hedgehog (Master System) | 2.7, 1.9, 1.9 | 2.3, 1.8, 1.8 |
| 1941 Counter Attack (SuperGrafx) | 8.5, 6.4, 5.0 | 6.6, 5.5, 5.5 |
| Bonk's Adventure (PC Engine) | 5.5, 5.5, 5.5 | 5.5, 5.5, 5.5 |
| Ms. Pac-Man (7800) | 3.5, 2.2, 2.2 | 4.8, 2.5, 2.3 |
| Pac-Man (5200) | 7.8, 7.0, 6.6 | 7.4, 7.1, 6.7 |
| Myth (Commodore 64) | 8.4, 7.1, 4.6 | 6.4, 4.9, 5.2 |
| Wario Land 3 (Game Boy Color), after the last Game Boy change, five runs | 6.8, 7.5, 7.3, 8.5, 8.3 | 7.7, 7.0, 7.0, 8.8, 8.2 |
| California Games (Lynx) | 4.1, 3.9, 4.5, 4.1 | 4.3, 3.7, 4.3, 3.9 |

`consolebench`, milliseconds per frame: Super Metroid (Super NES) 2.23, 1.66, 1.64, 1.73 before and 2.04, 1.59, 1.68, 1.66
after; Mario Kart Super Circuit (Game Boy Advance) 1.85, 1.67, 1.61, 1.71 before and 1.75, 1.61, 1.68, 1.72 after. No
difference beyond noise.

## Results and false positives

The sweeps of 2026-12-22 ran with the check on (their mode logs in `data/modes/` say so): the Super NES with `snessweep` at 30 s
per game (300 games in the compat data), Game Boy and Game Boy Color with `compat` at 30 s (1,049 and 922 games in their mode logs),
Game Boy Advance with `gbatest --part library` at 30 s (300 games), the other sets at 60 s, two workers. The compat data
(`data/compat/<set>.json`) carries the layer figures for every set above except Game Boy, Game Boy Color (committed 2026-12-19, no
figures), Game Boy Advance (no file yet), Commodore 64 and VIC-20 (no figures), Virtual Boy and Sega CD (no figures; the Sega CD
core reports no layers). Where the compat data is missing, the flags below come from the mode logs, which list only the flagged games
that used a mode: unverified for every other game of those sets.

- **SuperGrafx**: 1941 Counter Attack is flagged with the VPC order sgxtech.txt gives and passes with the corrected order
  (`layertest`). With the correction, nothing in the set is flagged.
- **No flag** in the NES (1,385 with a layer report), 32X (34), Master System (348), Game Gear (354), SG-1000 (73), PC Engine (297),
  SuperGrafx (5), Atari 5200 (71), Atari 7800 (59), Atari 400/800/XL/XE (5), Lynx (74), MSX (545) and MSX2 (149) sets. The Mega
  Drive (931) has the two flags in the table below (in its compat data as swept, before the rename of its sprite layer). Commodore 64
  and VIC-20: no flagged game in their mode logs (unverified: no layer figures in their compat data).
- Super NES (300 games, 2026-12-22): 262 ok, 28 flagged (26 "boots (blank at the end)", which are not layer flags, and the two
  layer flags below), 3 fails, 7 unsupported. Ace o Nerae! boots and is ok in this sweep. "Sufami Turbo (Japan)" is in the sample as
  "fails: not loaded": it is the add-on's BIOS, firmware and not a game, so the 3 fails are two games and a BIOS. It is not
  taken out of the sample (the sweep is not re-run: unverified).
- No real emulation bug was found. The flags that remain are false positives, kept because the rules that would drop them
  would also drop the bugs they are for:

| Set | Game | Flag | Why it is not a bug |
|---|---|---|---|
| Mega Drive | Raiden Trad | hidden-layer: sprites | The attract mode's low-priority sprites sit behind a high-priority full-screen window on the title. Removed by the rename of the sprite layer to "sprites (behind high planes)" on this branch; the compat data still has the flag until the sweep is re-run (unverified). |
| Mega Drive | VS Puyo Puyo Sun | hidden-layer: sprites | Low-priority sprites behind high-priority planes on the title and tutorial; the pictures are right. Removed by the same rename (unverified: compat data not re-swept). |
| Super NES | Elfaria II | layer-missing: BG3 | BG3 is the text layer; no text box opens in the first 30 s. Explained since 2026-12-28. |
| Super NES | Super Back to the Future Part II | layer-missing: BG2 | The game switches every layer on (also the empty OBJ priorities 1 and 2); logos and title are complete. Explained since 2026-12-28. |
| Game Boy Advance | Classic NES Series / Famicom Mini (26 games) | layer-missing: BG0 | Shown by the whole-set sweep of 2026-12-28 (branch gba-fixes-3): the NES picture is BG3; BG0 holds the game's tiles in a 256x512 map scrolled onto its blank rows. Explained since then (see the GBA triage below). |
| Game Boy Advance | Mega Man Battle Network 4 Blue Moon and Red Sun | layer-missing: BG0 | Reproduced by the whole-set sweep of 2026-12-28 (`gbatest`'s buttons, which reach the first text box later than the default script): BG0 is the text layer, one blank tile until about 45 s. Explained since then (see the GBA triage below). |
| Game Boy | Mikeneko Holmes no Kishidou | layer-missing: BG | In the 2026-12-22 mode log (30 s run); the gb compat file is 2026-12-19 without figures. For the first 30 s the BG shows only colour 0 beside the text window. Seen again 2026-12-28 (below) and explained. |
| Game Boy Color | Bakukyuu Renpatsu!! Super B-Daman: Gekitan! Rising Valkyrie!! | layer-missing: BG | In the 2026-12-22 mode log (30 s run); the gbc compat file is 2026-12-19 without figures. A name-entry screen and portrait in the window and sprites; the BG shows only colour 0 in the first 30 s. Seen again 2026-12-28 (below) and explained. |

### After the merge of main eab1aac (2026-12-27)

main swept nine sets again on 2026-12-27 without the check (32X, Atari 7800, Atari 400/800/XL/XE, Lynx, MSX, MSX2, SG-1000,
SuperGrafx and the Super NES, now 1,746 games). The merge keeps main's compat files for them. Five were swept again with the
check after the merge (`compat --jobs 2 --json`, 60 s per game, 246 games in 16 minutes): SuperGrafx (5), Atari 7800 (59),
Lynx (74), SG-1000 (73) and 32X (34). Every status is the same as in main's sweep, every game has its layer figures again, and
no game is flagged. The other four (Atari 400/800/XL/XE, MSX, MSX2, Super NES) have main's newer statuses but no layer figures:
their figures above are from the 2026-12-22 sweeps until they are swept again with the check (unverified for the current cores). main also re-recorded ten baselines (32x-set, bs-set, c64-set, c64-tapes, md-set, msx-set,
msx2-set, segacd-set, st-set, vic20-set). An entry keeps its `layers` field only where its hashes are the same on main as when
the flags were taken; 2,195 entries whose hashes main changed have no field, and `baseline check` compares no flags for an entry
without one, until `baseline check --update-flags` is run on that set (not run in the merge: unverified). Eight flags of the
table below went that way: the four bs-set entries, the st-set entry and the three md-set entries (which were stale already, see
the table).

### Flags in the stored baselines

The baselines run each game 3000 frames with their own scripted input (the Sufami Turbo and Satellaview sets with the add-on
script), so a few games are flagged there that the sweeps pass, and the reverse. Every baseline was checked with
`baseline check --update-flags` in December 2026: all hashes held, and these entries carry flags (judged on contact sheets from
`layertest game --film` and, for the Sufami Turbo, `addontest --part st --shots`):

| Baseline | Game | Flag | Verdict |
|---|---|---|---|
| md-set | Raiden Trad | hidden-layer: sprites | False positive (above). The rename of the sprite layer to "sprites (behind high planes)" removes this flag; the baseline's `layers` field is stale until `baseline check --update-flags` is run (not run for this change: unverified). |
| md-set | Crusader of Centy | hidden-layer: sprites | False positive: low-priority sprites under high-priority planes in the intro; the file-select screen is complete. Removed by the rename (field stale, unverified, as above). |
| md-set | Ultimate Soccer | hidden-layer: sprites | False positive: low-priority sprites under the high-priority plane B of the menus; the menus are complete. Removed by the rename (field stale, unverified, as above). |
| nes-set | I Love Softball | cutout | No longer a flag on this branch: its holes were the sprite priority quirk, which is now the mode "sprite priority quirk" only (the 60 s sweep's mode log counts it in 117 of 902 sampled frames; that the picture matches the console is unverified). The baseline's `layers` field still says "cutout" until `baseline check --update-flags` is run (not run for this change: unverified). |
| bs-set | Mario Paint - BS Ban, Mario Paint - Yuushou Naizou Ban | layer-missing: BG1, BG2 | Deliberate: the title's letters are sprites on the backdrop; BG1 and BG2 are on and empty. |
| bs-set | Chrono Trigger - Character Zukan | layer-missing: BG1 | Deliberate: the menu is in BG2, BG3 and sprites; BG1 is on and empty. |
| bs-set | BS Zelda no Densetsu - Inishie no Sekiban - Dai-4-wa (SoundLink) | layer-missing: BG1, BG2 | Known gap, not a video bug: the episode waits for the satellite broadcast, which the built-in BIOS does not reproduce (`docs/cleanroom/SNESADDONS.md`); only the clock and status line show. |
| st-set | Crayon Shin-chan - Nagagutsu Dobon!! | layer-missing: BG1, BG3 | Known gap, not a video bug: after the opening (Shin-chan over the water, frame 200) the screen stays black; BG1 and BG3 are on and empty, consistent with text drawn with the Sufami Turbo BIOS's character functions, which the built-in BIOS answers with blank characters (`docs/cleanroom/SNESADDONS.md`). That this is the cause is unverified (no original BIOS run). |

Flags the tuning removed (each checked on a contact sheet):

- Master System and Game Gear "cutout" (Taz-Mania, Zillion, Mickey's Ultimate Challenge): priority tiles in front of sprites
  are the hardware's design, so they are no longer holes; the mode log lists them.
- NES "cutout" (I Love Softball, the baseline's flag): the sprite priority quirk is logged as the mode "sprite priority quirk"
  and no longer counted as holes, like the priority tiles above. The NES compat data still has the old hole figure (32.1% in
  its mode log, 11% in the compat file) until the sweep is re-run (unverified).
- Mega Drive "hidden-layer: sprites" (Raiden Trad, VS Puyo Puyo Sun, Crusader of Centy, Ultimate Soccer): the low-priority sprite
  layer is named "sprites (behind high planes)", a part the hardware puts behind, so it is not checked. A high-priority sprite
  pixel the mixer does not show, with no 32X dot over it, is still counted as a hole ("sprites (high)"), as a guard: it is zero
  in the current mixer, and `layertest` checks that on a game.
- 5200 "layer-missing: players" (Beamrider, Popeye, Congo Bongo, Star Trek) and PC Engine "layer-missing: VDC1 sprites"
  (Nazo no Masquerade, Pac-Land, Daichi-kun Crisis, Cyber Cross): games switch sprites on with nothing in them; only
  backgrounds are checked now.
- 32X "hidden-layer: plane B" (Doom, Zaxxon's Motherbase 2000) and plane A under the 32X picture (BC Racers): backgrounds
  are no longer checked for hidden-layer, and Mega Drive pixels under a shown 32X pixel are not counted as drawn.
- Mega Drive "layer-missing: window" (Powerball): games mask lines with a window over blank tiles; the window is counted,
  never "on". The Game Boy's window likewise (Skate or Die: Bad 'N Rad, The Fish Files), and its BG is not "on" on lines the
  window covers from the left edge.
- Lynx "hidden-layer: sprites" (Tournament Cyberball): background-type sprites are the background.
- Game Boy Advance and Super NES "layer-missing" for empty layers under full-screen layers (Tringo, Legends of Wrestling II,
  Soreyuke Ebisumaru and others): the backdrop rule.

## Triage of 2026-12-28

Branch layer-triage looked at every flag in the compat data and the mode logs: the 11 layer flags of the Super NES sweep of
branch snes-fixes-2 (300 games, 30 s, 2026-12-28; main's 1,746-game file has no layer figures), the two Mega Drive flags (stale,
removed by the rename above) and the Game Boy, Game Boy Color and Game Boy Advance games of the mode logs. Each game was run with
`layertest game --film` (the sweep's buttons; every flag of the sweep was reproduced) and looked at on its contact sheet; for
each empty or hidden layer a probe outside the repository read the PPU's map and tile addresses and VRAM through the debug
viewers' interface (`ILayerInspector`, `Ppu.Vram`) and counted the map entries, their priority bits and whether the tiles they
name hold any data, and replayed frames with layers hidden or the mode 1 BG3 priority ignored (`LayerView`). The question for
each was whether the layer has content the picture loses (a core bug) or has none to show (the game's picture). **No core bug
was found**: every flag is the game's picture, and all are in the explained list.

| Set | Game | Flag | Evidence | Verdict |
|---|---|---|---|---|
| Super NES | Wizardry V - Heart of the Maelstrom (USA) | hidden-layer: OBJ (priority 3) | The castle picture is priority-3 sprites. On the roster screens (frames 1050-1650) BG3 is a full-screen window: 960 of its 1,024 map entries have the priority bit, its tiles are opaque (black and white), and the mode is 1 with BG3 on top ($2105 bit 3). Hiding BG3, or ignoring the mode 1 BG3 priority (View > Layers), shows the whole castle under the roster. | False alarm. fullsnes and the SNES development manual put mode 1's BG3 priority tiles in front of every sprite when $2105 bit 3 is set; the game covers the picture instead of switching the sprites off. |
| Super NES | Paladin's Quest (USA) | layer-missing: BG1, BG2 | Title, menu and intro text are BG3 alone. For 100 s of the sweep's buttons BG1's and BG2's maps hold only tile 0 and their tile area ($0000) is all zero. With the default script (New Game) both draw the world by frame 3000 (a town with a text box at frame 6000). | False alarm: the layers have nothing until the game starts. |
| Super NES | Shiroi Ring e - Twinkle Little Star (Japan) | layer-missing: BG1, BG3 | BG1 (sub screen only) has an all-zero tile area throughout. BG3 is a text canvas: 724 map entries name different tiles, none with data, until the menu (途中から, はじめから, 対戦) is written at frame 1830, 30 frames after the sweep's 30 s; it shows correctly then. | False alarm. |
| Super NES | Spanky's Quest (USA) | layer-missing: BG3 | BG3's 64 x 64 map is all tile 0, empty, on the title; in a 150 s run BG3 draws 14 million pixels, 92% shown. | False alarm: the title does not use BG3. |
| Super NES | Tintin - Prisoners of the Sun (Europe) (En,Fr,De,Es) | layer-missing: BG1 | The sweep's buttons leave the game on its language menu (flags in BG2); BG1's map is all tile 0 there. With the default script the game goes on and BG1 draws (693 map entries with data, frame 1800). | False alarm. |
| Super NES | Yadamon - Wonderland Dreams (Japan) | layer-missing: BG3 | The title waits for its hand pointer to be moved onto it and pressed (Start does nothing); BG3 is a canvas of 148 priority entries whose tiles are blank. Moving the pointer with the d-pad and pressing A opens the file screen (ゆめのいずみ, FILE 1-3), where BG3 draws. | False alarm. |
| Super NES | Daikaijuu Monogatari (Japan) (Rev 1) | layer-missing: BG3 (status "boots (blank at the end)") | BG3's map is one blank tile with the priority bit in all 2,048 entries during the dark intro; it draws in a 150 s run. | False alarm. |
| Super NES | Genghis Khan II - Clan of the Gray Wolf (USA) | layer-missing: BG3 (status "boots (blank at the end)") | Logos and title (PUSH START); BG3's map is all tile 0; it draws in a 150 s run. | False alarm. |
| Super NES | Mario Paint (Japan, USA) (En) | layer-missing: BG1, BG2 | The title's letters and Mario are sprites on the white backdrop; the game needs the mouse to go on. The same as the bs-set entries below. | False alarm. |
| Super NES | Elfaria II - The Quest of the Meld (Japan), Super Back to the Future Part II (Japan) | layer-missing: BG3, BG2 | As in the table above; the pictures of 2026-12-28 are the same. | False alarm. |
| Game Boy | Mikeneko Holmes no Kishidou (Japan) | layer-missing: BG | Reproduced; the scenes and text are complete in the window. | False alarm. |
| Game Boy Color | Bakukyuu Renpatsu!! Super B-Daman - Gekitan! Rising Valkyrie!! (Japan) (SGB Enhanced) (GB Compatible) | layer-missing: BG | Reproduced; portrait, text and name entry complete in the window and sprites. | False alarm. |
| Mega Drive | Raiden Trad, VS Puyo Puyo Sun | hidden-layer: sprites | In `data/compat/md.json` (2026-12-22) only: the rename of the low-priority sprite layer removed these flags; the set was not swept again (unverified). | Not listed (not raised any more). |

The Super NES flags were checked on main's core (the Super NES changes of snes-fixes-2 are in the sound processor, the DMA and
the CPU, not the PPU). `snessweep --list` of the 11 games with the list in place: every flag is passed over and each game keeps
its status without it (below). The SNES compat data on main is not replaced: main's file is the 1,746-game sweep without layer
figures, and the next sweep with the check (after snes-fixes-2 merges) writes the `explained` field.

## Game Boy Advance triage of 2026-12-28

The first whole-set GBA sweep with the check (branch gba-fixes-3, `gbatest --part library`, 1,543 games, 30 s, two workers)
flagged 35 games, all "layer-missing". For each flagged layer a probe outside the repository (through the debug viewers'
interfaces: `ILayerInspector` for the map, scroll and settings, the PPU's VRAM read without side effects) counted, at frames
600, 1200 and 1790 of the sweep's buttons, the map cells inside the 240x160 view whose tile holds any data; for Classic NES
Series - Bomberman and Metroid and Back to Stone it also drew the whole map with the view box. Nothing from the ROMs was printed.

| Games | Flag | Evidence | Verdict |
|---|---|---|---|
| Classic NES Series (12) and Famicom Mini (14) | layer-missing: BG0 (Bomberman also BG2) | The NES picture is BG3 (256 colours). BG0 is a 256x512 map whose upper rows hold the game's tiles and whose view (VOFS 192) is over blank rows; Bomberman's BG2 tiles start below the 160 lines shown. | False alarm (explained). |
| Mega Man Battle Network 4 Blue Moon, Red Sun | layer-missing: BG0 | All 1,024 entries name one blank tile until frame 2700 with the sweep's buttons (1800 with the default script), then the text box. | False alarm (explained). |
| Back to Stone, Mario Tennis - Power Tour, Samurai Evolution - Oukoku Geist, Touhai Densetsu Akagi, Wizardry Summoner | layer-missing: one or two BGs | No cell in view names a tile with data at any of the three frames (Back to Stone's BG3 has tiles only below line 160). | False alarm (explained). |
| Konchuu Monster - Battle Master, Battle Stadium | layer-missing: BG0 | After the title both stay for 90 s on a frame with an empty black window and an empty text box (also on the console's BIOS); BG0 names one blank tile. The game sits in a loop with only the game pak and DMA 0 interrupts enabled and the serial port in multiplayer mode. | A real stop, fixed: the game sets IE's upper byte with a byte store, and the core merged that write with a stale zero, turning V-blank off while the loop waited for a V-blank count. Both now run on into the story (branch gba-fixes-3). |

The explained list holds these titles exactly as the set names them (the check matches each title on this page):

- Classic NES Series - Bomberman
- Classic NES Series - Castlevania
- Classic NES Series - Donkey Kong
- Classic NES Series - Dr. Mario
- Classic NES Series - Excitebike
- Classic NES Series - Ice Climber
- Classic NES Series - Metroid
- Classic NES Series - Pac-Man
- Classic NES Series - Super Mario Bros.
- Classic NES Series - The Legend of Zelda
- Classic NES Series - Xevious
- Classic NES Series - Zelda II - The Adventure of Link
- Famicom Mini 08 - Mappy
- Famicom Mini 11 - Mario Bros.
- Famicom Mini 12 - Clu Clu Land
- Famicom Mini 13 - Balloon Fight
- Famicom Mini 14 - Wrecking Crew
- Famicom Mini 16 - Dig Dug
- Famicom Mini 17 - Takahashi Meijin no Bouken-jima
- Famicom Mini 18 - Makaimura
- Famicom Mini 21 - Super Mario Bros. 2
- Famicom Mini 22 - Nazo no Murasame Jou
- Famicom Mini 24 - Hikari Shinwa - Palthena no Kagami
- Famicom Mini 27 - Famicom Tantei Club - Kieta Koukeisha - Zen, Kouhen
- Famicom Mini 28 - Famicom Tantei Club Part II - Ushiro ni Tatsu Shoujo - Zen, Kouhen
- Famicom Mini 30 - SD Gundam World - Gachapon Senshi Scramble Wars
- Megaman - Battle Network 4 - Blue Moon
- Megaman - Battle Network 4 - Red Sun
- Touhai Densetsu Akagi - Yami ni Mai Orita Tensai

