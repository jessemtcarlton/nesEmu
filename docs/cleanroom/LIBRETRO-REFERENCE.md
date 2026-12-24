# Reference libretro cores (black-box comparison)

`NesTest lrcompare` (tools/NesTest/Libretro) runs BeamRacer's cores and public libretro cores side by side and compares RAM,
pictures and sound per frame. This page records which reference cores were used, where they came from and under what rules.

## Rules

- The reference cores are run as **black boxes** through the public libretro API. Nobody working on BeamRacer reads their
  source code; their behaviour is observed only through what the API hands back (frames, samples, memory, input descriptors,
  core options, log lines).
- The libretro API header (`libretro.h`, MIT) is the interface specification. BeamRacer's bindings
  (`src/BeamRacer.Libretro/Abi`, `LibretroApi.cs`; the test host `tools/NesTest/Libretro/LrHost.cs`) are written from it.
- The DLLs are **never committed** and never shipped. They are downloaded into a temporary folder (`F:\beamracer_tmp\lrcores`
  on the machine the first pass ran on), kept there for reruns and deleted when the comparison work is done.
- Firmware a reference core needs comes from the user's own files, copied into a temporary system folder for the run, never
  into the repository. A system whose reference core needs firmware we do not have is skipped and listed below.
- A difference is a question, not an answer: the reference core can be the one that is wrong. Each one is triaged (ours,
  theirs, boot timing, unknown) from evidence that anyone can repeat; see the compare pages of the site.

## Source

Windows x64 nightly builds from the libretro buildbot, `https://buildbot.libretro.com/nightly/windows/x86_64/latest/`, and the
core information files from `https://buildbot.libretro.com/assets/frontend/info.zip` (name, version, licence below are from
those `.info` files and the buildbot listing; downloaded 2026-12-22). Sega CD games: CHD images from the user's collection,
converted to .cue / .bin with MAME's chdman into the temporary folder (BeamRacer reads CHD since this pass; the
converted copies were used on both sides).

| System(s) | Core | DLL | Version (.info; what the core reported, where different) | Build date (buildbot) | Licence (.info) | Firmware used |
|---|---|---|---|---|---|---|
| NES | Mesen | `mesen_libretro.dll` | 0.9.9 (reports "Mesen 0.9.9") | 2026-12-21 | GPLv3 | none |
| Game Boy | Gambatte | `gambatte_libretro.dll` | v0.5.0 (reports "v0.5.0-netlink c0d68b5") | 2026-12-21 | GPL-2.0-only | none (starts without a boot ROM) |
| Game Boy Color | SameBoy | `sameboy_libretro.dll` | 0.14.7 (reports "SameBoy 1.0.5 90e2899") | 2026-12-21 | MIT | none (its own boot ROMs) |
| Super NES | bsnes | `bsnes_libretro.dll` | 115 (reports "bsnes 115") | 2026-12-21 | GPLv3 | none |
| Super NES (second opinion, not in the first pass) | Mesen-S | `mesen-s_libretro.dll` | 0.4.0 | 2026-12-21 | GPLv3 | none |
| GBA | mGBA | `mgba_libretro.dll` | 0.10-dev (reports "mGBA 0.11-199-0756cfb") | 2026-12-21 | MPL-2.0 | none (its own high-level BIOS) |
| SG-1000, Master System, Game Gear, Mega Drive, Sega CD | Genesis Plus GX | `genesis_plus_gx_libretro.dll` | v1.7.4 (reports "v1.7.4 51348f6") | 2026-12-21 | Non-commercial | Sega CD: `bios_CD_U.bin`, `bios_CD_E.bin`, `bios_CD_J.bin` (the user's, from the "BIOS Files" folder of the Sega CD collection on X:) |
| 32X | PicoDrive | `picodrive_libretro.dll` | 1.99 (reports "PicoDrive 2.05-dbdec26") | 2026-12-21 | MAME | none |
| PC Engine | Beetle PCE | `mednafen_pce_libretro.dll` | v0.9.38.7 (reports "Beetle PCE v1.29.0 974fe08") | 2026-12-21 | GPL-2.0-or-later | none (HuCards) |
| SuperGrafx | Beetle SuperGrafx | `mednafen_supergrafx_libretro.dll` | v1.23.0 (reports "Beetle SuperGrafx v1.29.0 9c11dcd") | 2026-12-21 | GPL-2.0-or-later | none (HuCards) |
| Virtual Boy | Beetle VB | `mednafen_vb_libretro.dll` | v0.9.36.1 (reports "Beetle VB v1.31.0 3d8052c") | 2026-12-21 | GPL-2.0-or-later | none |
| Pokémon Mini | PokeMini | `pokemini_libretro.dll` | v0.60 (reports "PokeMini v0.60") | 2026-12-21 | GPL-3.0-or-later | none (its own BIOS) |
| Atari 2600 | Stella | `stella_libretro.dll` | 6.6 (reports "8.0_pre 56a6dda") | 2026-12-21 | GPL-2.0-or-later | none |
| Atari 7800 | ProSystem | `prosystem_libretro.dll` | 1.3e (reports "ProSystem 1.3e 8a88014") | 2026-12-21 | GPL-2.0-or-later | none (BIOS optional, not used) |
| Atari Lynx | Handy | `handy_libretro.dll` | 0.95 (reports "Handy 0.97 bc55d46") | 2026-12-21 | Zlib | `lynxboot.img` (the user's, from the No-Intro BIOS zip) |
| Atari Lynx (alternative, needs the boot ROM) | Beetle Lynx | `mednafen_lynx_libretro.dll` | v1.24.0 | 2026-12-21 | Zlib / GPLv2 | not used in the first pass |
| Atari 5200 | Atari800 | `atari800_libretro.dll` | 7.3.0 (reports "Atari800 7.3.0 4bbc6e4") | 2026-12-21 | GPL-2.0-or-later | `5200.rom` (the user's, from the No-Intro BIOS zip) |
| Commodore 64 | VICE x64 | `vice_x64_libretro.dll` | 3.10 (reports "VICE x64 3.10 cd72607") | 2026-12-21 | GPLv2 | none (VICE carries its own ROMs) |
| VIC-20 | VICE xvic | `vice_xvic_libretro.dll` | 3.10 (reports "VICE xvic 3.10 cd72607") | 2026-12-21 | GPLv2 | none |
| MSX, MSX2 | blueMSX | `bluemsx_libretro.dll` | SVN (reports "blueMSX git 75de53a") | 2026-12-21 | GPLv2 | its system files (`Machines`, `Databases`) from the buildbot's `assets/system/blueMSX.zip`, copied whole into the temporary system folder |

Not compared: Game & Watch (the libretro `gw` core runs its own simulator format, not ROM dumps of the SM5xx programs BeamRacer
loads), PC Engine CD (no BeamRacer libretro export for it yet), the Atari 8-bit computers and the FM Towns (BeamRacer
cores merged after this pass; not exported as libretro cores or compared yet).

## What "the same input" means

Both sides start from power-on and get the compat sweep's scripted pad (`CompatTest.ScriptedInput`: Start taps from frame
600, A taps, walking right) on player 1. BeamRacer gets the same system folder as the reference core, so where the user's firmware is staged (Lynx, 5200, Sega
CD) both run it; elsewhere BeamRacer runs its own built-in firmware. BeamRacer's buttons are found on the RetroPad by `PadMap` (the same table the
exported libretro cores use); the reference core's by its input descriptors (RETRO_ENVIRONMENT_SET_INPUT_DESCRIPTORS):
the RetroPad id whose description names our button (for example the Mega Drive's "C", the PC Engine's "I"). Where a core
names nothing that matches, the same RetroPad id is used, and the report says so (`inputMap` in each game's JSON).
For the computers, Start is also the Return key and Select the space bar.
`lrcompare run --game "words|words"` reruns only the titles containing those words (with its own `--out`, so the set's
summary stays), and `--idle` gives neither side any input, to compare attract modes that the scripted presses would leave
(seen: with the script, PicoDrive took Virtua Fighter's Start at frame 600 and BeamRacer, whose boot is slower, did not, so
"the HUD is missing" was a game against an attract demo; with `--idle` both show the attract fights without a HUD).

## What is compared

See `tools/NesTest/Libretro/LrCompare.cs`. In short: system RAM per frame (the reference core's
`retro_get_memory_data(SYSTEM_RAM)`, else its memory map's system-RAM descriptors, against our work RAM of the same size,
with the 16-bit byte order detected), the picture per frame (SSIM of the luma at 160x120, exact and palette-exact where both
output the same size), and the sound per second (correlation of 64 log-spaced band levels at 16 kHz mono; envelope lag). Each
is lined up at the best offset within ±10 frames, since emulators disagree by a few frames on when a console's first frame
starts. The picture is also lined up at the best shift within ±12 pixels of the 160x120 luma (a shift is kept only when it
raises the SSIM by more than 0.02), because cores show different parts of the overscan and border.

`NesTest scdref <cue> <bios dir> <out>` (Sega CD only) runs one disc under the user's original BIOS on Genesis Plus GX and on
BeamRacer with the same Start presses and writes, at chosen frames, the main CPU's work RAM, the sub CPU's program RAM (the
reference core's memory map declares it: a descriptor of 80000h bytes) and the picture of each side, then lists where the two
differ in the BIOS's data area. That is how the drive protocol Sega's BIOS waits for was found (docs/cleanroom/SEGACD.md, "The
CDD under Sega's BIOS"): the BIOS keeps the command and status nibbles it exchanges in its program RAM. Only the bytes the
API hands back are read, once a frame; never the reference core's source, never BIOS code.

## Settings that make the two sides comparable

Each reference core is set (core options in `LrCompare.Systems`) to show what BeamRacer shows, where it has an option for it:
PokeMini at 1x without its dot-matrix filter and without its 60 Hz mode (the Pokémon Mini's own rate is about 72 Hz); blueMSX
with a 60 Hz VDP (its default machine is European, 50 Hz), its MSX or MSX2 machine and a fixed clock; VICE without drive sounds, as an NTSC C64 (`vice_c64_model = C64 NTSC`) or VIC-20
(`vice_vic20_model = VIC20 NTSC`), with BeamRacer's Commodore core in NTSC too: VICE takes PAL or NTSC from region words in the
content's file name over its model option (seen: "(USA, Europe)" ran at 50.12 Hz, 384x272, "(USA)" at 59.83 Hz, 384x247), so
the copy it loads is named without "Europe" / "PAL", and with "(USA)" added where no region is left ("Titan (World)" ran at
50 Hz). VICE reads keys only through the keyboard callback
(RETRO_ENVIRONMENT_SET_KEYBOARD_CALLBACK), which the host now calls on each key change (seen: Diamond Mine leaves "Press Return
to Play" for "Get ready" after the scripted Return; before, it stayed on its title). blueMSX publishes its joystick as "Joy Up" ... and "1 / Coleco but.1" (trigger 1 = RetroPad A,
id 8), "2 / ..." (trigger 2 = B, id 0); the host matches our Trigger A / B to them by name, and the keys (Return, Space)
through the keyboard device it polls. Its start through its own BIOS (about 272 frames, the logo) is not shortened: it has no
option for it. Atari800 as a 5200. mGBA's SYSTEM_RAM (32 KB) is the start of EWRAM, so the GBA RAM column compares it with
our EWRAM's first 32 KB (before, it was matched by size with IWRAM). PicoDrive starts 32X games 30-45 frames before
BeamRacer's built-in boot program (which sums the cartridge first), so the 32X offsets are searched within ±60 frames. Genesis Plus GX with the Master System FM unit off, and BeamRacer's too: its "auto" gives USA / European consoles the FM
unit, which they never had (with it off, the two give the same notes; with it on, Penguin Land played different music), so the
Master System comparison is of the PSG. SameBoy runs its own Game Boy Color boot ROM, with its animation, and has no option to
skip it, so the Game Boy Color offsets are searched within ±240 frames (it
runs about 186 frames before the game starts), with its colour correction off. Beetle VB shows only the left eye (in red) unless an anaglyph colour pair is chosen, so BeamRacer's Virtual
Boy core shows the left eye too, and Beetle VB runs its accurate CPU mode. Every reference core is told
a RetroPad is in ports 1 and 2 (retro_set_controller_port_device) after the game is loaded: Beetle PCE reads no pad until it is.
