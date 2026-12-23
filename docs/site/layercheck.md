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
| NES | BG, sprites, sprites (behind BG) | The sprite priority quirk (a behind-BG sprite earlier in OAM covers a front sprite) |
| Super NES | BG1-BG4, OBJ by priority 0-3 | Priority 3 OBJ not masked by a window but covered by a BG (other than mode 1's BG3 on top) |
| Mega Drive / 32X | Planes A and B (low, high), window, sprites (low, high), the 32X picture | Front sprites covered by the 32X picture |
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

The Atari 2600 (TIA), the FM Towns and the cores without layers (Game & Watch, Pokemon Mini) have no report; Sega CD games use the Mega Drive VDP's.

## What the sweeps flag

`NesTest compat`, `snessweep` and `gbatest --part library` turn the report on for one frame in four (`LayerCheck.cs`) and add
three statuses, after the existing ones (a crash or a blank screen still wins):

- **cutout**: front sprite pixels that show a layer from behind. Flagged when at least 10 sampled frames have 64 or more front
  sprite pixels and in at least half of them half of those pixels are holes.
- **hidden-layer**: a sprite layer with substantial content (at least 1% of the picture's pixels, or 64) in at least a quarter
  of the sampled frames, of which under 10% reached the screen in three quarters of those frames. Backgrounds are not checked:
  a plane under another opaque plane is how the hardware works, and games leave pictures in covered planes (the 32X's Doom and
  Zaxxon's Motherbase 2000 keep one in plane B). Parts the hardware puts behind on purpose ("sprites (behind BG)", the Super
  NES's OBJ priorities 0-2) are not checked either.
- **layer-missing**: a background layer the game switched on in 90% of the sampled frames that never drew a pixel while the other layers drew
  a picture in at least half of them, with a tenth of the screen or more left to the backdrop in half of them (an empty layer
  under full-screen layers, such as a text layer kept on, changes nothing on screen). Sprite layers are not checked: games switch sprites on with nothing in them (title
  screens, adventure games without sprites, the 5200's players left empty). Layers the hardware has no switch for are never
  "on".

The numbers are kept in the compat data (`layers` per game in `data/compat/<set>.json`), the flags are on the compatibility
pages, and the baselines keep each game's flags: `NesTest baseline check` reports a flag that appears or goes away as a change.

The mode log of each sweep (`data/modes/<set>.json`, pages under [modes](modes/index.md)) lists every rare mode, the games that
use it, how long, and whether those games are flagged, so a mode only a few games depend on can be reviewed.

## Commands

- `NesTest layertest`: the bookkeeping, the SuperGrafx regression (1941 Counter Attack must be flagged "cutout" with the VPC order
  sgxtech.txt gives, through the test-only switch `Pce.DocumentedVpcOrder`, and not with the corrected one) and, for one game
  of every covered set, the same pictures with the report on every frame as with it off.
- `NesTest layertest game <rom> [--seconds S] [--documented-vpc] [--film <dir> [--every N]]`: one game as the sweep runs it,
  with the per-layer table and the modes; `--film` writes a picture every N frames, named with that frame's holes and least-shown
  layer, and a contact sheet.
- `NesTest compat <set> --no-layers`: the sweep without the check (for speed comparisons).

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

Swept in December 2026, 60 s per game (Super NES, Game Boy Advance, Game Boy and Game Boy Color 30 s; the Super NES and Game
Boy Advance 300 games each), two workers.

- **SuperGrafx**: 1941 Counter Attack is flagged with the VPC order sgxtech.txt gives and passes with the corrected order
  (`layertest`). With the correction, nothing in the set is flagged.
- **No flag** in the NES (1,392), Mega Drive (932, apart from the two below), 32X, Master System, Game Gear, SG-1000, PC Engine,
  SuperGrafx, Atari 5200, Atari 7800, Atari 400/800/XL/XE (5), Lynx, Virtual Boy, Commodore 64, VIC-20, MSX and MSX2 sets.
- No real emulation bug was found. The flags that remain are false positives, kept because the rules that would drop them
  would also drop the bugs they are for:

| Set | Game | Flag | Why it is not a bug |
|---|---|---|---|
| Mega Drive | Raiden Trad | hidden-layer: sprites | The attract mode's low-priority sprites sit behind a high-priority full-screen window on the title. |
| Mega Drive | VS Puyo Puyo Sun | hidden-layer: sprites | Low-priority sprites behind high-priority planes on the title and tutorial; the pictures are right. |
| Super NES | Elfaria II | layer-missing: BG3 | BG3 is the text layer; no text box opens in the first 30 s. |
| Super NES | Super Back to the Future Part II | layer-missing: BG2 | The game switches every layer on (also the empty OBJ priorities 1 and 2); logos and title are complete. |
| Game Boy Advance | Classic NES Series / Famicom Mini (Bomberman, Ice Climber, Xevious, Clu Clu Land, Makaimura, Palthena no Kagami) | layer-missing: BG0 | Nintendo's NES emulator keeps BG0 on and empty and draws the NES picture in BG3; the pictures are right. |
| Game Boy Advance | Mega Man Battle Network 4 Blue Moon | layer-missing: BG0 | An empty text layer during the intro. |
| Game Boy | Mikeneko Holmes no Kishidou | layer-missing: BG | For the first 30 s the BG shows only colour 0 beside the text window; a 60 s run draws it. |
| Game Boy Color | Bakukyuu Renpatsu!! Super B-Daman: Gekitan! Rising Valkyrie!! | layer-missing: BG | A name-entry screen and portrait in the window and sprites; the BG shows only colour 0 in the first 30 s. |

### Flags in the stored baselines

The baselines run each game 3000 frames with their own scripted input (the Sufami Turbo and Satellaview sets with the add-on
script), so a few games are flagged there that the sweeps pass, and the reverse. Every baseline was checked with
`baseline check --update-flags` in December 2026: all hashes held, and these entries carry flags (judged on contact sheets from
`layertest game --film` and, for the Sufami Turbo, `addontest --part st --shots`):

| Baseline | Game | Flag | Verdict |
|---|---|---|---|
| md-set | Raiden Trad | hidden-layer: sprites | False positive (above). |
| md-set | Crusader of Centy | hidden-layer: sprites | False positive: low-priority sprites under high-priority planes in the intro; the file-select screen is complete. |
| md-set | Ultimate Soccer | hidden-layer: sprites | False positive: low-priority sprites under the high-priority plane B of the menus; the menus are complete. |
| nes-set | I Love Softball | cutout | Every hole comes from the sprite priority quirk (a behind-BG sprite earlier in OAM covering a front sprite; the mode log has it in 117 of 752 sampled frames), documented hardware behaviour the game relies on; the menus and map look complete. That the picture matches the console is unverified. |
| bs-set | Mario Paint - BS Ban, Mario Paint - Yuushou Naizou Ban | layer-missing: BG1, BG2 | Deliberate: the title's letters are sprites on the backdrop; BG1 and BG2 are on and empty. |
| bs-set | Chrono Trigger - Character Zukan | layer-missing: BG1 | Deliberate: the menu is in BG2, BG3 and sprites; BG1 is on and empty. |
| bs-set | BS Zelda no Densetsu - Inishie no Sekiban - Dai-4-wa (SoundLink) | layer-missing: BG1, BG2 | Known gap, not a video bug: the episode waits for the satellite broadcast, which the built-in BIOS does not reproduce (`docs/cleanroom/SNESADDONS.md`); only the clock and status line show. |
| st-set | Crayon Shin-chan - Nagagutsu Dobon!! | layer-missing: BG1, BG3 | Known gap, not a video bug: after the opening (Shin-chan over the water, frame 200) the screen stays black; BG1 and BG3 are on and empty, consistent with text drawn with the Sufami Turbo BIOS's character functions, which the built-in BIOS answers with blank characters (`docs/cleanroom/SNESADDONS.md`). That this is the cause is unverified (no original BIOS run). |

Flags the tuning removed (each checked on a contact sheet):

- Master System and Game Gear "cutout" (Taz-Mania, Zillion, Mickey's Ultimate Challenge): priority tiles in front of sprites
  are the hardware's design, so they are no longer holes; the mode log lists them.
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
