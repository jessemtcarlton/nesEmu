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
  on the machine the first pass ran on) and deleted afterwards.
- Firmware a reference core needs comes from the user's own files, copied into a temporary system folder for the run, never
  into the repository. A system whose reference core needs firmware we do not have is skipped and listed below.
- A difference is a question, not an answer: the reference core can be the one that is wrong. Each one is triaged (ours,
  theirs, boot timing, unknown) from evidence that anyone can repeat; see the compare pages of the site.

## Source

Windows x64 nightly builds from the libretro buildbot, `https://buildbot.libretro.com/nightly/windows/x86_64/latest/`, and the
core information files from `https://buildbot.libretro.com/assets/frontend/info.zip` (name, version, licence below are from
those `.info` files and the buildbot listing; downloaded 2026-12-22). Sega CD games: CHD images from the user's collection,
converted to .cue / .bin with MAME's chdman into the temporary folder (CHD is not read by BeamRacer).

| System(s) | Core | DLL | Version (.info) | Build date (buildbot) | Licence (.info) | Firmware used |
|---|---|---|---|---|---|---|
| NES | Mesen | `mesen_libretro.dll` | 0.9.9 | 2026-12-21 | GPLv3 | none |
| Game Boy | Gambatte | `gambatte_libretro.dll` | v0.5.0 | 2026-12-21 | GPL-2.0-only | none (starts without a boot ROM) |
| Game Boy Color | SameBoy | `sameboy_libretro.dll` | 0.14.7 | 2026-12-21 | MIT | none (its own boot ROMs) |
| Super NES | bsnes | `bsnes_libretro.dll` | 115 | 2026-12-21 | GPLv3 | none |
| Super NES (second opinion, not in the first pass) | Mesen-S | `mesen-s_libretro.dll` | 0.4.0 | 2026-12-21 | GPLv3 | none |
| GBA | mGBA | `mgba_libretro.dll` | 0.10-dev | 2026-12-21 | MPL-2.0 | none (its own high-level BIOS) |
| SG-1000, Master System, Game Gear, Mega Drive, Sega CD | Genesis Plus GX | `genesis_plus_gx_libretro.dll` | v1.7.4 | 2026-12-21 | Non-commercial | Sega CD: `bios_CD_U.bin`, `bios_CD_E.bin`, `bios_CD_J.bin` (the user's, from the "BIOS Files" folder of the Sega CD collection on X:) |
| 32X | PicoDrive | `picodrive_libretro.dll` | 1.99 | 2026-12-21 | MAME | none |
| PC Engine | Beetle PCE | `mednafen_pce_libretro.dll` | v0.9.38.7 | 2026-12-21 | GPL-2.0-or-later | none (HuCards) |
| SuperGrafx | Beetle SuperGrafx | `mednafen_supergrafx_libretro.dll` | v1.23.0 | 2026-12-21 | GPL-2.0-or-later | none (HuCards) |
| Virtual Boy | Beetle VB | `mednafen_vb_libretro.dll` | v0.9.36.1 | 2026-12-21 | GPL-2.0-or-later | none |
| Pokémon Mini | PokeMini | `pokemini_libretro.dll` | v0.60 | 2026-12-21 | GPL-3.0-or-later | none (its own BIOS) |
| Atari 2600 | Stella | `stella_libretro.dll` | 6.6 | 2026-12-21 | GPL-2.0-or-later | none |
| Atari 7800 | ProSystem | `prosystem_libretro.dll` | 1.3e | 2026-12-21 | GPL-2.0-or-later | none (BIOS optional, not used) |
| Atari Lynx | Handy | `handy_libretro.dll` | 0.95 | 2026-12-21 | Zlib | `lynxboot.img` (the user's, from the No-Intro BIOS zip) |
| Atari Lynx (alternative, needs the boot ROM) | Beetle Lynx | `mednafen_lynx_libretro.dll` | v1.24.0 | 2026-12-21 | Zlib / GPLv2 | not used in the first pass |
| Atari 5200 | Atari800 | `atari800_libretro.dll` | 7.3.0 | 2026-12-21 | GPL-2.0-or-later | `5200.rom` (the user's, from the No-Intro BIOS zip) |
| Commodore 64 | VICE x64 | `vice_x64_libretro.dll` | 3.10 | 2026-12-21 | GPLv2 | none (VICE carries its own ROMs) |
| VIC-20 | VICE xvic | `vice_xvic_libretro.dll` | 3.10 | 2026-12-21 | GPLv2 | none |
| MSX, MSX2 | blueMSX | `bluemsx_libretro.dll` | SVN | 2026-12-21 | GPLv2 | its system files (`Machines`, `Databases`) from the buildbot's `assets/system/blueMSX.zip`, copied whole into the temporary system folder |

Not compared: Game & Watch (the libretro `gw` core runs its own simulator format, not ROM dumps of the SM5xx programs BeamRacer
loads), PC Engine CD (no BeamRacer libretro export for it yet), the Atari 8-bit computers (not a BeamRacer core yet).

## What "the same input" means

Both sides start from power-on and get the compat sweep's scripted pad (`CompatTest.ScriptedInput`: Start taps from frame
600, A taps, walking right) on player 1. BeamRacer gets the same system folder as the reference core, so where the user's firmware is staged (Lynx, 5200, Sega
CD) both run it; elsewhere BeamRacer runs its own built-in firmware. BeamRacer's buttons are found on the RetroPad by `PadMap` (the same table the
exported libretro cores use); the reference core's by its input descriptors (RETRO_ENVIRONMENT_SET_INPUT_DESCRIPTORS):
the RetroPad id whose description names our button (for example the Mega Drive's "C", the PC Engine's "I"). Where a core
names nothing that matches, the same RetroPad id is used, and the report says so (`inputMap` in each game's JSON).
For the computers, Start is also the Return key and Select the space bar.

## What is compared

See `tools/NesTest/Libretro/LrCompare.cs`. In short: system RAM per frame (the reference core's
`retro_get_memory_data(SYSTEM_RAM)`, else its memory map's system-RAM descriptors, against our work RAM of the same size,
with the 16-bit byte order detected), the picture per frame (SSIM of the luma at 160x120, exact and palette-exact where both
output the same size), and the sound per second (correlation of 64 log-spaced band levels at 16 kHz mono; envelope lag). Each
is lined up at the best offset within ±10 frames, since emulators disagree by a few frames on when a console's first frame
starts.
