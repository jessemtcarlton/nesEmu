# libretro cores

[Manual contents](index.md)

BeamRacer's cores can also be built as **libretro cores**: DLLs that RetroArch and other libretro frontends load like any other
core. They run the same emulation code as the BeamRacer apps (`src/BeamRacer.Libretro` drives the same core classes); the
frontend supplies the window, sound, controllers, menus, shaders, save files and achievements. The cores are compiled ahead
of time with .NET NativeAOT, so the frontend needs no .NET runtime.

These cores are experimental. They are not published as downloads yet: build them as below.

## The cores

| DLL | Systems | File types | Firmware in the frontend's system directory (all optional) |
|---|---|---|---|
| `beamracer_nes_libretro.dll` | NES / Famicom, Famicom Disk System | nes, fds, unf, unif | `disksys.rom` |
| `beamracer_gb_libretro.dll` | Game Boy, Game Boy Color | gb, gbc, cgb, sgb | - |
| `beamracer_snes_libretro.dll` | Super NES | sfc, smc, swc, fig | - |
| `beamracer_gba_libretro.dll` | Game Boy Advance | gba, agb | `gba_bios.bin` |
| `beamracer_sms_libretro.dll` | SG-1000, Master System, Game Gear | sms, gg, sg, sc, mk3 | - |
| `beamracer_md_libretro.dll` | Mega Drive / Genesis, 32X, Sega CD / Mega-CD | md, gen, smd, bin, 32x, cue, ccd, iso, chd | `bios_CD_U.bin`, `bios_CD_E.bin`, `bios_CD_J.bin` (Sega CD) |
| `beamracer_ps1_libretro.dll` | PlayStation | cue, ccd, iso, chd, m3u, exe, psx | recommended: one of `scph1001.bin`, `scph5501.bin`, `scph5502.bin`, `scph5500.bin` (or another known BIOS name, `Ps1Bios.KnownFileNames`); with the BIOS option at built-in, none |
| `beamracer_n64_libretro.dll` | Nintendo 64 | z64, v64, n64 | - |
| `beamracer_saturn_libretro.dll` | Saturn | cue, ccd, iso, chd, m3u | required: one of `sega_101.bin` (Japan), `mpr-17933.bin` (North America, Europe) or another known BIOS name (`SaturnBios.KnownFileNames`): the disc's region's first |
| `beamracer_pce_libretro.dll` | PC Engine / TurboGrafx-16, SuperGrafx (HuCards) | pce, sgx | - |
| `beamracer_vb_libretro.dll` | Virtual Boy | vb, vboy | - |
| `beamracer_pm_libretro.dll` | Pokémon Mini | min | `bios.min` |
| `beamracer_gw_libretro.dll` | Game & Watch (program dumps) | bin | - (optional: a mapped game's `.mgw` beside the game or in the system folder gives the unit's artwork, see [Opening games](opening-games.md#game--watch-artwork-mgw)) |
| `beamracer_cbm_libretro.dll` | Commodore 64, VIC-20 | prg, crt, d64, g64, t64, tap, p00, 20, 40, 60, a0, b0 | - (BeamRacer's own KERNAL and BASIC) |
| `beamracer_msx_libretro.dll` | MSX, MSX2 | rom, mx1, mx2, cas, dsk | `MSX.ROM`; `MSX2.ROM` and `MSX2EXT.ROM`; `DISK.ROM` |
| `beamracer_atari_libretro.dll` | Atari 2600, 7800, 5200, Lynx, Jaguar | a26, a78, a52, lnx, lyx, j64, jag, abs | `5200.rom`, `lynxboot.img`, `jagboot.rom` |

One DLL per family keeps each core small: the build leaves out the other systems' code. Each DLL has a `.info` file of the
same name (`src/BeamRacer.Libretro/info`) that tells the frontend its name, file types and firmware.

## Building

You need the .NET 11 SDK and the C++ build tools of Visual Studio (NativeAOT links with them). From the repository root:

```
dotnet publish src/BeamRacer.Libretro -c Release -r win-x64 -p:PublishAot=true -p:LrFamily=nes
```

`LrFamily` is one of `nes gb snes gba sms md pce vb pm gw cbm msx atari ps1 n64 saturn` (or `all` for one DLL with every core). The DLL is
written to `src/BeamRacer.Libretro/bin/Release/<family>/net11.0/win-x64/publish/beamracer_<family>_libretro.dll`, with its
`.info` file in the `info` folder beside it. Only Windows x64 has been built and tested (other runtime identifiers are
untested).

## Installing into RetroArch

1. Copy `beamracer_<family>_libretro.dll` into RetroArch's `cores` folder and `beamracer_<family>_libretro.info` into its
   `info` folder.
2. Restart RetroArch. The core appears in Load Core as, for example, "Nintendo - Nintendo Entertainment System (BeamRacer)".
3. Optional firmware goes into RetroArch's system directory (Settings > Directory > System/BIOS) under the names in the table.
   Without it, BeamRacer's built-in firmware runs.

The cores were tested through BeamRacer's own libretro test host (`NesTest lrtest`), not inside RetroArch's user interface
(unverified there).

## Core options

| Option | Values (first = default) | When it applies |
|---|---|---|
| Region (NES) | auto, ntsc, pal, dendy | next game load |
| Sprite limit (8 per line) (NES) | on, off | next game load |
| FDS BIOS | auto, builtin, original | next game load |
| Model (Game Boy) | auto, dmg, cgb | next game load |
| Sprite limit, Colour correction (Game Boy) | on / off; off / on | next game load |
| Region (Super NES) | auto, ntsc, pal | next game load |
| Sprite limit, High-resolution Mode 7, Smooth Mode 7 perspective (Super NES) | on / off; off / 2x / 3x / 4x; off / on | next game load |
| Sound interpolation (Super NES) | gaussian, cubic, sinc, linear | next game load |
| BIOS (GBA) | auto, builtin, original | next game load |
| Sprite limit, Colour correction, High-resolution rotation (GBA) | on / off; off / on; off / 2x / 3x / 4x | next game load |
| Video standard, FM sound unit, Sprite limit (Sega 8-bit) | auto / ntsc / pal; on / off; on / off | next game load |
| Region, Six-button pads, Sega CD BIOS, Sprite limit (Mega Drive) | auto / usa / japan / europe; on / off; auto / builtin / original; on / off | next game load |
| Console, Six-button pads, Multitap, Sprite limit (PC Engine) | auto / pce / tg16; off / on; off / on; on / off | next game load |
| 3-D view (Virtual Boy) | anaglyph, left, side-by-side, cross-eye | next game load |
| BIOS (PlayStation) | yours, built-in | next game load |
| Fast boot (PlayStation) | off, on | next game load |
| Precise geometry (PGXP), Perspective-correct textures, Subpixel rasterising (PlayStation; the last two need the first) | off, on | next game load |
| Pads start in analog mode (PlayStation) | off, on | next game load |
| Internal resolution (PlayStation) | 1x-8x | next game load |
| True colour, Widescreen 16:9 (needs precise geometry), Texture filtering, Keep 2D sharp (PlayStation) | off / on; off / on; off / on; on / off | next game load |
| Sound interpolation (PlayStation) | gaussian, cubic, sinc, linear | next game load |
| Save type (Nintendo 64) | auto, eeprom4k, eeprom16k, sram, flash | next game load |
| Expansion Pak (Nintendo 64) | on, off | next game load |
| Pak in controller 1-4 (Nintendo 64) | controller, rumble, none (controller 1: a Controller Pak by default) | next game load |
| Region (Saturn) | auto (the disc's), jp, us, eu | next game load |
| Set the clock at power on (Saturn) | on, off (the BIOS asks for the date and time) | next game load |
| BIOS (Pokémon Mini) | auto, builtin, original | next game load |
| Machine, Video standard, C64 SID (Commodore) | auto / c64 / vic20; auto / pal / ntsc; 6581 / 8580 | next game load |
| Machine, BIOS, FM unit, Sprite limit (MSX) | auto / msx1 / msx2; auto / builtin / original; on / off; on / off | next game load |

"auto" for a BIOS uses the original file when it is in the system directory, else the built-in one; "original" refuses to
start without it.

"Sprite limit" off, "Colour correction" on and the high-resolution Mode 7 / rotation options are the apps'
[enhancements](enhancements.md) of the same names (picture only; games on the sprite-limit exception list keep the limit). With
high-resolution Mode 7 or rotation on, the core sends the larger picture (up to 1024 x 960 at 4x) on frames that have one and
the console's on the others (a hi-res or interlaced Super NES frame), changing the size it reports. "Sound interpolation" is the
apps' setting of that name (the sound only: see [Sound](sound.md#super-nes-and-playstation-sound-interpolation)); it is offered
because it leaves the emulated state alone. The apps' "Overclock CPU" is not a core option: it changes how a
game runs, and a libretro core cannot tell when the frontend is in RetroAchievements hardcore mode, where BeamRacer refuses it.

## What works

- **Video**: XRGB8888 (RGB565 when the frontend refuses that), the size following the console (Super NES hi-res, Mega Drive
  H32 / H40, PC Engine dot clocks); home consoles at 4:3, handhelds with square pixels.
- **Sound**: 16-bit stereo at 48 kHz (mono consoles on both sides).
- **Input**: the RetroPad with the usual libretro layouts (Super NES-style positions; Mega Drive A / B / C on Y / B / A;
  PC Engine I / II on A / B; Master System 1 / 2 on B / A; Virtual Boy right d-pad on the right stick), the left stick as the
  d-pad, input descriptors for the remapping screen, and the keyboard for the Commodore machines.
- **Save states**: deterministic and of one fixed size per game, so run-ahead and netplay work. In run-ahead the fast
  same-instance snapshot is used; otherwise the portable BeamRacer state.
- **Battery saves**: the cartridge's RAM through `retro_get_memory_data(SAVE_RAM)` (the frontend's `.srm` file).
- **Achievements and cheats**: the work RAM, save RAM and video RAM through `retro_get_memory_data` and a memory map
  (RETRO_ENVIRONMENT_SET_MEMORY_MAPS) at the console's addresses. Frontend cheats that write memory reach the core before
  the next frame. Whether every system's map lines up with RetroAchievements' address tables in RetroArch is unverified.

## Limitations

- Cheat codes typed into the frontend (`retro_cheat_set`) are ignored; memory cheats work.
- No light guns, paddles, mice or tilt through libretro yet; no Super Game Boy, Sufami Turbo or Satellaview; of the CD systems only the Sega CD and the PlayStation (no PC Engine CD or FM Towns core
  is exported yet, nor the Atari 8-bit computers).
- The Game Boy's real-time clock is not exposed as `RETRO_MEMORY_RTC`.
- Options apply when a game is loaded, not while it runs.
- Commodore and MSX disks and tapes run from the file given; a second disk of a set (disk control) is not offered.
- Super NES MSU-1 files (`Game.msu`, `Game-n.pcm`) beside the game are read as in the desktop app. A frontend's own netplay can't
  refuse a game with those files, so both players must have the same files (the desktop and Android apps refuse such a host).
- Sega CD discs are opened from their file (a .cue or .ccd with its track files, an .iso or a .chd): the core asks the frontend
  for the path (`cue\|ccd\|iso\|chd` need the full path). A CHD that needs a parent CHD is not read.
- The Sega CD core in a libretro frontend has no RAM cartridge option yet.
- PlayStation discs are opened from their file too (`m3u` also needs the full path); the core needs a BIOS in the system
  directory, unless the BIOS option is built-in. Only the first disc of an `.m3u` is in the drive (no disk control yet), the pads are digital (no analog sticks
  through libretro yet), and the core was built and its factory compiled but not run in a frontend (unverified).
