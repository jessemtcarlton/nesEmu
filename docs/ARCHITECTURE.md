# Architecture

How the code is organised, what may depend on what, where that's not true yet, and the plan to get there. House rules for
writing code are in [STYLE.md](STYLE.md).

![How BeamRacer is built: front ends, hosts, NesCore services, the core contract and the cores](site/img/diagrams/app-overview.png)

![How a core plugs in, built in or as a plugin platform](site/img/diagrams/core-plugin.png)

The diagrams are drawn by `NesTest diagrams` from [`site/diagrams/`](site/diagrams/) (more in [the app page](site/app.md#how-it-fits-together):
one frame's path, time travel, each core, and which shared parts each platform uses). `NesTest docsite` fails when a picture is
older than its source.

## Projects

| Project | What it is | Size |
|---|---|---|
| `src/NesCore` | The consoles and everything that isn't about a platform: the system-neutral core interface (`Systems/`), the NES: chips, mappers, cartridges and file formats, save states, movies, netplay, rewind/run-ahead, debugger, cheats, HD packs, NSF player, Lua, RetroAchievements, library index, save sync, pacing maths. No UI and no OS calls (except file I/O). | ~33k lines |
| `src/BeamRacer.Host` | The platform-free half of the desktop front end, shared by the Windows app and the cross-platform app: `EmulatorHost` (the emulation thread, pacing, every feature file), the input hub (`Input`, `InputMap`, tilt, pad model), `Settings`, the plugin loader and `HostStartup`. No WinForms; its few Win32 calls (timer resolution, waitable timer, MMCSS) run only under `OperatingSystem.IsWindows()`; the platform comes in through `IHostPlatform` (keys, controllers, sound, camera, video writer, compositor clock). | ~7.4k lines |
| `src/NesEmu` | Windows front end (builds `BeamRacer.exe`; the product is BeamRacer, the C# projects keep their NesEmu / NesCore / NesAndroid names): WinForms, Direct3D 11 presentation, WASAPI/waveOut audio, Raw Input/XInput, Media Foundation, every dialog and viewer, and `WindowsPlatform` (its `IHostPlatform`). | ~24k lines |
| `src/BeamRacer.Avalonia` | The cross-platform desktop app (preview; `docs/AVALONIA.md`): Avalonia UI windows and menus, the CPU picture path into a bitmap, SDL 3 sound and controllers (`Platform/`), and a headless `--selftest`. References `BeamRacer.Host`. Builds for win-x64, linux-x64 and osx-arm64. | ~1.7k lines |
| `src/BeamRacer.D3D` | The Direct3D 11 game view both desktop apps draw with on Windows: `D3DRenderer` (flip-model swap chain, the shared HLSL filter programs, the HDR pass), `GpuFrame` / `GpuFrameBuilder` (what one draw needs from the host: the picture, signal stage, TV frame, slowdown mark, Lua overlay and input display), `HdrOutput` / `HdrMonitor` (scRGB output on HDR monitors) and the OpenXR headset view (`Vr/`). No UI framework: each app hands it a window handle and draws its own HUD text. Targets net11.0 with the assembly marked Windows-only, so the cross-platform app references it and calls it under `OperatingSystem.IsWindows()`. References `BeamRacer.Host` and Vortice. | ~2k lines |
| `src/NesAndroid` | Android front end: activities, GLES presentation, AudioTrack, gamepads and touch, SAF storage. | ~12k lines |
| `src/Z80Core` | A self-contained Zilog Z80 (`Z80Core.Z80` driven through `IZ80Bus`: memory, ports, interrupt acknowledge), every documented and undocumented opcode, exact T-states. No dependencies; shared by the Sega 8-bit core and the later Mega Drive core. Clean room: `docs/cleanroom/SMSCORE.md`. | ~0.9k lines |
| `src/SmsCore` | The Sega 8-bit core (`SmsCore.Sms`): SG-1000, Master System / Mark III and Game Gear as three models of one core (VDP, SN76489, YM2413, mappers). References `NesCore` and `Z80Core`. | ~2.3k lines |
| `src/M68kCore` | A self-contained Motorola 68000 (`M68kCore.M68k` driven through `IM68kBus`: byte / word reads and writes, interrupt acknowledge, the RESET line), every instruction and addressing mode, exceptions with the group 0 frame, the prefetch queue, cycle counts with bus waits. No dependencies besides `NesCore`'s `[NonState]`; for the Mega Drive and, later, the 32X. Clean room: `docs/cleanroom/MDCORE.md`. | ~3k lines |
| `src/MdCore` | The Mega Drive / Genesis core (`MdCore.Md`): VDP (line renderer, DMA, FIFO slots, HV counter), YM2612, the SN76489 from `SmsCore`, the Z80 subsystem, I/O with 3- / 6-button pads, cartridges (save RAM, serial EEPROM, the SSF2 mapper, .smd de-interleave). References `NesCore`, `M68kCore`, `Z80Core`, `SmsCore` and `Sh2Core`. Its 68000 bus is a plain address decoder in `Md.cs` (cartridge below 400000h, system A00000h-A1FFFFh, VDP C00000h, RAM E00000h+). The 32X add-on is part of it (`Mars*.cs`, `Md.Mars.cs`; `ConsoleSystem.Sega32X` when a 32X cartridge is loaded): two SH-2s with their memory maps, the system registers, communication ports, DREQ FIFO, interrupts, the frame buffers and palette composed over the VDP's lines, the PWM mixed into the Mega Drive's stereo, and BeamRacer's own boot ROMs (`MarsBoot/*.s`, assembled by `NesTest marsboot build` into `MarsBios.Data.cs`; the originals selectable as files). The Sega CD is part of it too (`MegaCd*.cs`, `Md.Mcd.cs`, `Rf5c164.cs`, `McdBios.cs`; `ConsoleSystem.SegaCd` when a disc is loaded): the sub 68000 caught up every quarter line, program and Word RAM (2M / 1M), the CD controller and drive reading discs through `NesCore.Media.Cd.CdImage`, the graphics ASIC, the RF5C164 PCM and CD audio in the stereo mix, backup RAM and the RAM cartridge, the discs as a media bay, and a high-level built-in BIOS (`MegaCd.Hle.cs`; originals selectable as files). Clean room: `docs/cleanroom/MDCORE.md`, `docs/cleanroom/32X.md`, `docs/cleanroom/SEGACD.md`. | ~7.5k lines |
| `src/MusicCore` | The music player's core (`MusicCore.MusicConsole`, `ConsoleSystem.Music`): the rip formats' engines on the other cores' chips and processors (NSF on the NES core, GBS on the Game Boy, SPC on the Super NES's SPC700 / S-DSP, SID on the Commodore core's 6510 and SID, VGM / VGZ on the chips of the Sega, MSX, PC Engine, Atari, NES and Game Boy cores, HES on the HuC6280, KSS on the Z80 with the MSX and Sega chips, SAP on the 6502 and POKEY, GSF on the Game Boy Advance) and `MusicEngines.Open`. The formats-independent parts (playlists, the player with gapless track changes, fades, shuffle and repeat, the limits) are in `src/NesCore/Music`. Clean room: `docs/cleanroom/MUSIC.md`. `MusicCore.Studio`: the chip studio (each core's sound chip driven alone through `SoundChip`, a register file, per-chip drivers from tracker voices to register writes, `SongPlayer` with its mixer, song / chip log / VGM / NSF / WAV files, the MIDI parser and transcoder, `LiveChips` for the chip debugger); `NesCore.ChipStudio` holds the register log and the write-tap interface the cores' chip classes call. | ~2k lines (and ~1k in `NesCore/Music`) |
| `src/Sh2Core` | A self-contained Hitachi SH-2 (SH7604: `Sh2Core.Sh2` driven through `ISh2Bus`): the whole instruction set with delay slots and timing, exceptions and interrupts, and the on-chip modules (cache control with the data array as RAM, interrupt controller, division unit, DMA controller with external requests, free-running timer, watchdog, serial port linked to another SH-2). No dependencies besides `NesCore`'s `[NonState]`; for the 32X. Tested by `NesTest sh2test`. Clean room: `docs/cleanroom/32X.md`. | ~1.3k lines |
| `src/PceCore` | The PC Engine / TurboGrafx-16 and SuperGrafx core (`PceCore.Pce`): the HuC6280 CPU as its own class (`HuC6280`: the 65C02 set, block transfers, MPR banking, T flag, both speeds) with the timer, interrupt controller and PSG, the HuC6270 VDC (`Vdc`), the HuC6260 VCE (`Vce`), the SuperGrafx's second VDC and HuC6202 mixer, HuCards (plain, Street Fighter II, Populous, bit-reversed and headered images), backup RAM, the joypad port (multitap, six-button pads, turbo) and `PceTestCard`, BeamRacer's own test program. A line-based scheduler: the CPU runs to the display's start, the line is drawn at its dot clock, the raster / vertical blanking events come at the display's end. References `NesCore` only. Clean room: `docs/cleanroom/PCENGINE.md`. | ~3k lines |
| `src/CommodoreCore` | The Commodore VIC-20 and C64 (`CommodoreCore.Vic20`, `CommodoreCore.C64` on the shared `CbmMachine`): the VIC 6560 / 6561, VIC-II, SID, VIA 6522, CIA 6526, the 6510 port and PLA, cartridges, the datasette, the IEC bus with a virtual drive and a true 1541 (its own 6502, VIAs and GCR head), and BeamRacer's own KERNAL / BASIC V2 / character set (`CbmFirmware*`, `CbmFont`; the user's original ROMs run instead when chosen). References `NesCore` and `Mos6502Core`. Clean room: `docs/cleanroom/COMMODORE*.md`. | ~15k lines |
| `src/MsxCore` | The MSX and MSX2 (`MsxCore.Msx`): slots and subslots, the PPI, the AY-3-8910, the V9938 (`V9938*`: all screen modes, sprite mode 2, the timed command engine; the MSX1 uses the Sega core's TMS9918A), the memory mapper, the RP5C01 clock, cartridge mappers with detection (`MsxCartridge`), Konami's SCC, the FM unit (the Sega core's YM2413), `.cas` tapes, a WD2793 disk interface with `.dsk` images, and BeamRacer's own BIOS / SUB-ROM / disk ROM / DOS (`MsxBios*`, `MsxDos`; no BASIC; the user's original ROMs run instead when chosen). References `NesCore`, `Z80Core` and `SmsCore`. Tested by `NesTest msxtest`. Clean room: `docs/cleanroom/MSX.md`. | ~6k lines |
| `src/BeamRacer.Sdk` | The public contract for platform plugins (`IPlugin`, `IPlatform`, `IPlatformCore`, settings schema, input layout, controller drawing, frame painter). No dependencies, versioned by its assembly version. `NesCore` references it; plugins reference only it. See `docs/PLUGINS.md`. | ~1k lines |
| `src/BeamRacer.Libretro` | BeamRacer's cores as libretro cores: the libretro C API exported with `[UnmanagedCallersOnly]` (`Exports.cs`, bindings written from the public `libretro.h` in `Abi/`), one NativeAOT DLL per core family (`-p:LrFamily=nes` ... `atari`, `CoreFamily.cs`), cores made as the apps make them (`CoreFactory.cs`), RetroPad layouts (`PadMap.cs`), fixed-address memory mirrors for `retro_get_memory_data` and memory maps (`MemoryMirror.cs`), fixed-size save-state envelope (`RetroCore.cs`). Also referenced by `tools/NesTest` (`lrtest`, `lrcompare`). See `docs/site/manual/libretro.md`. | ~1.4k lines |
| `samples/SamplePlatform` | Glimmer, the sample plugin (built separately, not shipped): the worked example of `docs/PLUGINS.md`. | ~0.8k lines |
| `tools/NesTest` | Headless test runner: one command per feature, test-ROM suites, baselines, fuzzer, tools (scoreboard, diff against Mesen). References `BeamRacer.Host` to test the desktop host's settings, input mapping and plugin loading. | ~28k lines |

The Android app references `NesCore` (and the cores); both desktop apps reference `BeamRacer.Host`, which references `NesCore`
and the cores, and `BeamRacer.D3D` (Windows drawing), which references `BeamRacer.Host`. `NesTest` references `NesCore` and `BeamRacer.Host`, and links the Media Foundation files of `NesEmu`.

### Look and feel ("Night Drive")

One theme source serves both apps: `src/NesCore/Branding/Theme.cs` holds the palette (Void, Night, Raised, Rim, Ink, Dim,
Cyan for anything interactive, the Magenta-Orange-Amber-Hot beam gradient for decoration, Amber for warnings, Green for
success), the shape constants (cut corners, slant) and the font file names; the fonts and their OFL licences are in
`src/NesCore/Branding/Fonts`. **Red is reserved for the slowdown mark** and is not used for anything else.
`src/NesCore/Branding/ControlTokens.cs` holds the one look of every standard control in both apps: heights (a one-line
control is a text box's height on the desktop, 48 dp touch targets on Android), gaps, border and focus ring, and the colour
of each state (rest, hover, pressed, on, disabled, focus); `frontendtest` checks every state against WCAG AA.

| Platform | Where the theme is applied |
|---|---|
| Desktop | `src/NesEmu/Theme.cs` maps the palette to WinForms (fonts embedded and loaded with `PrivateFontCollection`, dark title bar, a per-control-type `Theme.Apply(form)` walk called before `AutoScale96`); `Theme.Controls.cs` applies the control tokens (drop-downs, text box outlines, up-downs, sliders, check boxes and radio buttons drawn in the theme; tabs repainted whole) and `AlignRows`, which centres every label on the control beside it when a form loads; the selftest's `Theme.Audit` fails on any standard control the walk missed or left without the theme's drawing, a drop-down not as high as a text box, or a label off the centre of its control. `BeamToolStripRenderer.cs` draws every menu, drop-down and the status bar (set once as `ToolStripManager.Renderer`). Hex views and the piano roll stay light on purpose. |
| Android | `src/NesAndroid/UiUtil.cs` (colours, fonts from assets, cut-corner `CutDrawable`, chips, the gradient primary button, switches, dialogs, `BeamLine`, `PanelRim`; the control tokens through `Btn` / `StyleBtn`, `FilterChip`, `StyleInput`, `StyleSeek`, `StyleCheck`, `StyleSpinner` and `RowParams`, at least 48 dp each); `Resources/values/styles.xml` gives every activity the dark `BeamRacer` theme; the slide-out "Pit stop" menu is `MainActivity.Menu.cs`, the gamepad `TouchControlsView.cs`. |
| Art | `tools/branding/make_brand.py` copies the same hex values and draws the icons, launcher layers and store art. |

## Layers inside NesCore

```
 ┌──────────────────────────────────────────────────────────────────────────────────────┐
 │ System-neutral services (use IConsoleCore only)                                       │
 │  Rewind  RunAhead  Netplay (rollback)  MovieSession  Pacing (HostRate)               │
 │  RamSearch.ForCore  Achievements (memory map)                                         │
 ├──────────────────────────────────────────────────────────────────────────────────────┤
 │ NES-only services (take a Nes, or check `core is Nes`)                                │
 │  Scripting (Lua)  Tas  Debugger/Cdl/Symbols/DebugExpr  Cheats/WatchList  HdPacks  Nsf │
 │  Movie file NES fields, fm2/bk2   Library   Sync   Osd   Video (recorder, composer)   │
 ├──────────────────────────────────────────────────────────────────────────────────────┤
 │ Systems (the contract between services and consoles)                                  │
 │  IConsoleCore  InputFrame + InputLayout/InputPort  MemorySpace/MemoryKind             │
 │  ConsoleSystem/ConsoleSystems  RunAhead (generic speculation)                         │
 ├──────────────────────────────────────────────────────────────────────────────────────┤
 │ Media and formats                                                                     │
 │  Cartridge (iNES/NES2/UNIF/FDS/NSF/zip)  RomPatcher  GameDb  FdsDisk  Nsf/*            │
 │  SaveState + StateFormat   HdPacks/*   Display/* (palettes, TV signal, PNG, shaders)  │
 ├──────────────────────────────────────────────────────────────────────────────────────┤
 │ Console                                                                               │
 │  Nes (bus, clock, DMA)  Cpu  Ppu  Apu  Mapper + Mappers/*  Audio/* (expansion chips)  │
 │  Controller / InputDevices / Zapper / VsSystem   ConsoleRevision                        │
 └──────────────────────────────────────────────────────────────────────────────────────┘
```

### FDS BIOS

Disk games run on a BIOS at $E000-$FFFF. `FdsBios.Find` returns the one the "FDS BIOS" setting asks for (`FdsBiosChoice`:
Auto = the user's `disksys.rom` when one is found, else the built-in one; Built-in; Original only). The built-in BIOS is
BeamRacer's own (MIT): 6502 assembly in `src/NesCore/Fds/Bios/*.s`, assembled by `NesTest fdsbiostest build` into the
embedded `Resources/fdsbios.bin`. How it was written, and the original BIOS's quirks it keeps, are in
`docs/cleanroom/FDSBIOS.md`.

### Consoles and the core interface

Every emulated system implements `NesCore.Systems.IConsoleCore` (the NES: `Nes` itself, in `Nes.Core.cs`; the Game Boy /
Game Boy Color: `GbCore.GameBoy`, in `src/GbCore/GameBoy.Core.cs`; the Super NES: `SnesCore.Snes`, in `src/SnesCore/Snes.Core.cs`,
the Game Boy Advance: `GbaCore.Gba`, in `src/GbaCore/Gba.Core.cs`, and the SG-1000 / Master System / Game Gear: `SmsCore.Sms`,
in `src/SmsCore/Sms.Core.cs`, the Mega Drive / Genesis and 32X: `MdCore.Md`, in `src/MdCore/Md.Core.cs`, and the PC Engine / SuperGrafx: `PceCore.Pce`, in
`src/PceCore/Pce.Core.cs`; the small handhelds
will do the same). The interface is what the system-neutral services need and nothing more:

| Group | Members | Notes |
|---|---|---|
| Identity | `System`, `IsLoaded`, `ContentCrc` | `ContentCrc` is what movies, full states and netplay compare |
| Timing | `FrameRate`, `RegionName` | Hosts pace at `FrameRate` through `HostRate` (NES and Super NES 60.0988 / 50.007; GB and GBA 59.7275; Sega 8-bit and Mega Drive 59.9227 / 49.7015; PC Engine 59.82 with 263-line frames, 60.05 with 262) |
| Video | `FrameWidth`, `FrameHeight`, `FrameBuffer` | 0xAARRGGBB, size may change per frame (SNES hi-res) |
| Audio | `SampleRate`, `AudioChannels`, `ReadSamples`, `ClearAudio` | float samples, mono (NES, Master System, SG-1000) or interleaved left/right (Game Boy / Color, Super NES, GBA, Game Gear, Mega Drive); hosts play them as they come (see Sound below) |
| Input | `Input` (layout), `ApplyInput(InputFrame)`, `Get/SetPortButtons`, `LagFrame` | see below |
| Running | `RunFrame`, `Reset`, `PowerOn` | |
| Speculation | `CanRunAhead`, `Speculating`, `BeginSpeculation`, `EndSpeculation` | audio dropped and hooks detached while speculating; nests |
| States | `SaveState`/`LoadState` (portable file), `SaveStateRaw`/`LoadStateRaw` (fast, same build), `StateHash` | each core picks its format; the NES keeps `StateSerializer` |
| Battery | `BatteryRam` | live array or null; cartridge cores also implement `ICartridgeCore` (frame count, battery size check, load) |
| Memory | `Memory` (list of `MemorySpace`) | named spaces with peek/poke/read/write, `MemoryKind`, searchable flag, base address |

**Input.** One frame of input is an `InputFrame`: 32 raw bytes whose meaning the core's `InputLayout` gives: the ports, each a
button bitmask of 1-4 bytes at an offset with a name per bit (so mapping screens can be generated), plus the byte and bits that
ask for a reset / power cycle before the frame. Movies, netplay and rollback store and send frames without looking inside;
netplay asks the layout how players combine (`ForPlayer`, `Merge`). The NES's frame is exactly `PortInput`'s 12-byte
serialisation (`PortInput.ToFrame` / `FromFrame`, `NesInputLayout`), so NES movie files and netplay datagrams did not change.
Pads, devices and flags live in the first 12 bytes (Super NES: 5 ports x 2 bytes + flags; plugins see only these). Bytes 12-29
hold a computer's keyboard (`InputKeyboard`: one bit per key, declared by the core with its legends and drawing positions, passed
as `InputLayout`'s `keyboard`), bytes 30-31 a removable-media command (`NesCore.Media.MediaCommand`, docs/MEDIA.md). The host
carries bytes 12-31 as `PortInput.Tail`; movies store it in a "tail" block only when a movie has one, netplay sends all 32
(protocol 21), so NES files are unchanged. The host side of keyboards (positional / symbolic mapping, capture, paste, the
on-screen keyboard, Lua `input.presskey` / `input.type`) is `KeyboardInput`, `KeyboardTyper`, `KeyboardBindings`.
Devices that are not pads (the NES light gun, paddle, Power Pad, microphone; a tilt sensor) are described as `InputControl`s
(button, axis or "aimed" bits and bytes of the frame), and the layout says which ports and devices are plugged in
(`PortConnected` / `DeviceConnected`). The input display (`InputDisplay`, `InputDisplayDrawer`, `InputDisplayShape`) draws
only from that description: the text line or controller drawing per player, a plot per device, in the system's own buttons,
as an `OverlayFrame` cached per input state that both apps draw with the Lua overlay (so it is sharp at any size, on the GPU
and the CPU path alike, and left out of screenshots and recordings like the HUD). Scripts reach it through `inputdisplay.*` and
`input.layout()`. The controller setup screens draw the same pictures with each button's binding beside it (`BindingDiagram`).
The Family BASIC keyboard (`ExpansionDevice.FamilyBasicKeyboard`, `FamilyKeyboard`) carries up to 7 held key codes in
the frame bytes its setup leaves unused (ZapperX/Y, Paddle, PowerPad, Pad3, Pad4; `FamilyKeyboard.SetKeys` / `ReadKeys`), so
movies and netplay carry typing unchanged. Its Data Recorder (`Nes.Tape`, `FamilyTape`) is host data like a disk image: the
decoded WAV levels are `[NonState]`, the position, play state and tape CRC are state (another tape reads silence); netplay
doesn't send the tape (both apps refuse the deck during netplay). Hosts fill the keys through `InputSampler.SetFamilyKeys`
(`InputSampler.FamilyKeyboard` set while the keyboard is plugged in): the desktop's keyboard mode (`Hotkey.ToggleFamilyKeyboard`,
Scroll Lock; `FamilyKeyboardKeys` maps the PC keys and nothing else reads the keyboard meanwhile), Android's on-screen
`FamilyKeyboardView` plus a hardware keyboard while it is shown. `InputDb` plugs the keyboard in for the Family BASIC
cartridges (known CRCs or the name) when devices are auto-selected. Sources and choices: docs/cleanroom/FAMILYBASIC.md.

**What is generic and what is NES-only.** Generic: `RewindBuffer`, `Systems.RunAhead` (and `Nes.RunFrameAhead` / `RunSilently`
on top of it), `NetplaySession` (NES extras in Welcome - sprite limit, OAM corruption, `InputConfig` - and cheat suspension only
when `core is Nes`), `MovieSession` (the NES header fields only for a `Nes`; `Movie.System` is stored in a "system" block for
other systems), `HostRate` frame-rate overloads, `RamSearch.ForCore`, `AchievementSession.DoFrame` (reads the core's
`MemoryKind.Achievements` space), the TAS editor and greenzone (`TasEditor`, `Greenzone`, columns from the core's
`InputLayout` through `TasLayout`; the greenzone's every-frame window is sized from the core's state size) and BizHawk .bk2
import / export (`Bk2Platform` holds each system's BizHawk input names). NES-only by nature: mappers and cartridge formats, FDS, Zapper/Arkanoid/Power Pad, Family BASIC keyboard and tape, Vs. System,
NSF player, HD packs, PPU/APU viewers, debugger/disassembler/CDL, the NES Game Genie decoder and its bus-path cheat table,
fm2 import / export, "Reduce slowdown", chip revisions. `WatchList` freezes are generic: the NES re-writes them in `RunFrame`, the
hosts call `WatchList.ApplyTo(core)` before each frame of any other core. Cheats are generic the same way: `CheatSet.ApplyTo(core,
suspended)` writes the RAM codes before each frame of any other core and hands its ROM codes (`CheatPatches`) to cores that
implement `ICheatCore`, which apply them in their cartridge read path; each system's code formats are in `Cheats/CheatCodes*.cs`. NES-only for now (could be generic later): Lua (the
Mesen-compatible API is NES-shaped; `MemorySpace` is what a generic `memory.read` would use). The RetroAchievements game hash
and console id come from the system (`AchievementSession.GameHash` / `ConsoleId`: `rc_hash_nes` rules for the NES, the MD5 of
the whole file for the Game Boy, Color and GBA (consoles 4, 6, 5), the MD5 without a 512-byte copier header for the Super NES
(console 3)).

**Which core runs.** `NesCore.Systems.RomFiles` says which system a file is for (extension, or the entry inside a zip) and
extracts zip entries for every core's loader; a file with an unknown name is placed by its content (`SystemOfContent`: iNES/FDS/NSF
magic, the GB and GBA header logos, a Super NES internal header at 7FC0h / FFC0h, also behind a copier header).
`NesCore.Systems.RomImage` applies an IPS / BPS / UPS patch and, for the Super NES, removes the copier header afterwards (a patch
made for the headered file still fits; one made for the headerless file is retried there), so cores and content hashes always see
a headerless image. Each front end's `EmulatorHost` keeps one `Nes`, `GameBoy`, `Snes` and `Gba` for its whole
life and a `_core` field (`IConsoleCore`) naming the running one (`EmulatorHost.System.cs`): `LoadRom` picks the core,
`Nes.Eject()` empties the NES when a Game Boy game takes over, and the shared features (states, rewind, run-ahead, movies,
netplay, battery saves, achievements, RAM search, pacing) go through `_core`. NES-only code keeps using `Nes` and checks
`NesActive`; the windows hide NES-only menus while another core runs (desktop `MainForm.GameBoy.cs`, Android
`MainActivity.Menu.cs`; Super NES and GBA items in desktop `MainForm.Consoles.cs`, Android `MainActivity.Consoles.cs`). The
picture buffer stays 256x240 (stride 256): a smaller picture sits in its top-left corner and `DisplayOptions.ForSystem(system, w, h)`
gives the renderers the options for it (`ForSource`: no overscan crop, square pixels, the TV signal through the RGB encoder) and records the
system, from which `SystemFrames.For` picks the frame: the TV frame setting for home consoles, the handheld frame setting (Auto =
the matching handheld) for the Game Boy, Color and Advance. That one function is where a new system gets its frame. The Super NES keeps the
aspect choice (8:7 pixels at 256 wide, like the NES) and the TV frame and CRT; its 512-wide and interlaced (448 / 478 high)
pictures are halved into the front buffer (`FrontFrame.CopyHalf`, used by filters, thumbnails and recordings) and shown sharp
through the HD path at scale 2 (`FrontFrame.CopyDouble`; `HdIsConsolePicture`, so HD-pack options do not apply). The Mega Drive is
treated the same way: its picture is 8:7 pixels at 256 front pixels across in both widths (H32's 256 dots and H40's 320 dots fill
the same screen width on the console), a 320-wide picture is narrowed into the front buffer (`FrontFrame.CopyNarrow`, area-weighted)
and shown sharp through the HD path at its own resolution (`FrontFrame.CopyWide`: 320 texels across, so the renderers scale the
crop horizontally by `HdW / 256`, vertically by the HD scale; 480 lines for double-resolution interlace). The PC Engine's 342- and
512-dot pictures go the same way (`RomFiles.HasWidePicture`; a frame whose lines change dot clock is composed at its widest one). The VIC-20 and the C64
take the same path: their pictures (up to 420 dots wide with the full border) are cropped to at most 240 lines by the machine and
narrowed into the front buffer like the Mega Drive's. The GBA is
shown 240x160 with square pixels (3:2) in the wide handheld frame by default (a 4:3 television's glass would letterbox it).

**Debug viewers.** Sprites, tiles, background layers, palettes and sound channels reach a console through the optional
interfaces in `NesCore.Inspect` (`ISpriteInspector`, `ITileInspector`, `ILayerInspector`, `IPaletteInspector`, `ISoundInspector`;
memory regions are the `Memory` list above). They are read-only, leave the state alone and cost nothing while no viewer is open.
The NES, Game Boy and Game Boy Color implement them; the Super NES does not yet. The rules and the status per system are in docs/DEBUG.md.

**Layer switches.** View > Layers reaches a core through `NesCore.Systems.ILayerControl`: the core's layer names, the ones that
can be drawn in front, its priority options and a `LayerView` (hidden layers, options, the layer in front). Each core applies it
at its mixing step, after everything the game can read (sprite 0 hit, collision and overflow flags) is decided; with the default
view the renderer takes its normal path (one flag tested a line or a pixel). The view is `[NonState]`: the host's
`LayerSettings` keeps the user's choice per layer list and gives it to the core before each pass of frames, or the default while
netplay, a movie or hardcore mode runs. Where the chip draws into memory the game reads (the Virtual Boy's frame buffers, the
7800's line buffer) the view draws a copy that the picture is made from. `NesTest layerview` checks every covered set.

**Input per console.** The NES, Game Boy and GBA share the D-pad, A, B, Select and Start bindings; the Super NES adds X, Y, L and
R (desktop `NesButton.SnesA..R`, Android `GameAction.SnesA..R`) and the GBA uses L and R. Defaults: keyboard A / B / X / Y / L / R on X / Z / S / A / Q / W
(X and Y on the NES's turbo keys: no console reads both, so the conflict check skips such pairs), pads by position (the Super NES's
B is the bottom face button). On Android L / R default to L2 / R2 because L1 / R1 are the rewind and fast-forward hotkeys. Shoulder
buttons a console does not read get a role (`NesCore.ShoulderRole`: rewind / fast-forward or load / save state; desktop
`InputResolver.Shoulders`, Android `InputRouter.ShoulderOf`): a button bound to a row the console reads or to a hotkey keeps it. The
on-screen pad shows an X / Y / A / B diamond and L / R pills for the Super NES, L / R for the GBA, in the existing layout
(`TouchControlsView.ConsoleLayout`). The resolved bits are each core's own (`InputMap.Resolve(..., system)`,
`InputRouter.System`), split into the core's `InputFrame` bytes by the host.

**BIOS and options.** The GBA runs a built-in clean-room BIOS unless the user's `gba_bios.bin` (16 KB) is chosen (Auto / Built-in /
Original; found next to the game, in the BIOS folder, or imported on Android); the Super NES region is Auto / NTSC / PAL.
Sufami Turbo (.st) and Satellaview (.bs) games run on the Super NES core behind a `SnesBoard` (the adapter's or the BS-X
cartridge's memory controller, `Snes.Board`; a board answers every cartridge access, the $5000 area and the unused B-bus
registers) and a BIOS cartridge: BeamRacer's built-in ones (`SufamiBios`, `SatellaviewBios`: small 65C816 programs whose work is
done in C# behind WDM traps, `Cpu65816.WdmHook`) or the user's originals (`SnesAddOnBios`: Auto / Built-in / Original, found by
their headers); the Sufami Turbo's slot B game is a host setting with its own battery file. `Snes` implements `IBiosCore` for
them (null for plain cartridges); the BIOS id is a saved field of the board. See `docs/cleanroom/SNESADDONS.md`.
The BIOS is code the game runs but not emulated state, so its identity travels with everything that must replay exactly
(`Systems/IBiosCore.cs`; `Gba` and, for FDS disks, `Nes` implement it; 0 = built-in, else the CRC32 of the user's image). GBA
states (version 2) name it in the header and FDS states in a saved field of the FDS mapper; loading one made with another BIOS
switches the running game to that BIOS (the built-in one is always there, an original when the user's file has the same CRC; the
hosts show a note, and the setting applies again at the next game load), or is refused with a message naming the BIOS. Refusing
rather than loading with a warning is on purpose: a game is usually inside BIOS code at the end of a frame (VBlankIntrWait, the
FDS NMI), and another BIOS at the same addresses would crash it. States from before (GBA version 1, FDS states without the field)
load as they did. Power-on movies store it in a "bios" block (`MovieSession.UseMovieBios`). Netplay: the host's choice wins: its
start state names its BIOS, the joiner switches to it, or leaves with "Cannot start from the host's game: ... gba_bios.bin ..."
when it lacks that file (protocol 10, so an older joiner is told to update rather than desyncing). The host's game announcement
does not carry the BIOS: the start state already does, and the joiner checks it before the first frame. Game Boy games start directly,
through BeamRacer's own boot programs (`GbBootRoms`, an intro setting) or through the user's original boot ROM. The Super NES
DSP-1 runs as a high-level replacement of its firmware (`SnesDsp1`, a `SnesCoprocessor` the console reaches through the cartridge
map's chip pages and saves with its state); the Super FX (`SnesSuperFx`) runs the game's own GSU program, caught up to the master
clock after every CPU step. Games that need an enhancement chip the core lacks (S-DD1, DSP-3/4, ST011/018, ...) or an unsupported GBA cartridge stop with a message naming it instead of a black screen.

Netplay sends the system in Hello (protocol 7; protocol 9 added the Super NES and GBA, 15 plugin platforms by id, 16 the 32X (13 and 14 were left to other
branches), 19 the Sufami Turbo, Satellaview, Virtual Boy, Pokémon Mini and Game & Watch (17-18 are other branches'), 20 the PC Engine and five players (its multitap), 24 the Sega CD, whose disc is never sent but matched by its identity (21-22 added computer keyboards, media commands, the Commodore and Atari platforms; 23 the Atari 5200), and a version mismatch tells the older side to update; both sides build a Super NES image as the apps run it, `RomImage.Prepare`) and the host refuses a peer on another system or model. Protocol 8 adds the game
itself (`Netplay.Content.cs`, `NetplayContent/`): the joiner sends Join, the host answers with its game announcement (content
hash without headers or containers, names, patch, whether it offers the file), and the joiner's app finds, rebuilds or receives
the game through an `INetplayGameProvider` (desktop `MainForm.NetplayGame.cs`, Android `NetplayJoinProvider.cs`) before it
sends Hello. A game held only in memory is an "ephemeral" game in both hosts (`EmulatorHost.NetplayGame.cs`): no ROM path or
save base, so nothing keyed on those is written.

**Cartridge sensors** (Game Boy Camera, MBC7 tilt; `docs/cleanroom/GBSENSORS.md`). The cores see only two small interfaces in
`NesCore.Sensors`: `ICameraSource` (a 128x112 8-bit luminance picture on demand, asked for when the game starts a capture) and
the tilt as part of the input frame. Tilt is input: `GbInputLayout.SetTilt` puts X and Y (1/4096 g, int16) in frame bytes 1-4,
so movies record it and netplay sends it (the host's frame; no protocol change). Hosts fill it from an `ITiltSource` (desktop
`TiltInput`: keys, a stick, the mouse while a key is held, and an `Extra` slot for controller motion; Android `AndroidTilt`:
the gravity sensor through `TiltMath`). The camera is not input-sized, so `CameraFeed` (shared by both hosts) decides what a
capture sees: in netplay the built-in test pattern on every side (no picture is sent; the camera is never switched on), during
movie playback the picture recorded in the movie's "pictures" block for that frame (else the pattern), while recording the
live picture (stored in that block), otherwise the user's choice (camera / picture file / test pattern, falling back with one
notice). Speculative frames (run-ahead, rollback) never ask a device; the cartridge keeps the scene of the capture in progress
in its state, so states, rewind and rollback replay the same picture. Device code: desktop `Video/MfCamera.cs` (Media
Foundation source reader, opened on the first capture, closed on game change and when minimised), Android `AndroidCamera.cs`
(Camera2, permission asked when a camera game starts). Test and selftest runs force the test pattern.

**Stereo 3-D.** A core with two eye pictures implements `NesCore.Systems.IStereoCore` (`StereoActive`, `EyePicture(StereoEye)`,
`EyeWidth`/`EyeHeight`): the Virtual Boy always, the NES while a game drives the Famicom 3D System (`$4016` bit 1 selects the eye
of the next frame; `Nes.Glasses.cs`), the Master System while a game drives the 3-D glasses (writes to `$FFF8-$FFFB`, bit 0;
`Sms.Glasses.cs`). The NES and Master System keep the last frame of each eye in a `ShutterGlasses` latch, active while the eye
alternated within the last 30 frames, so a game that stops (or never starts) shows as usual; their `FrameBuffer` is unchanged
(movies, netplay, recordings and thumbnails carry the console's own alternating frames) and the latch is `[NonState]`. The
desktop host composes a glasses game with the chosen view (Emulation > 3-D glasses, off by default) through the Virtual Boy's
wide path (`EmulatorHost.Stereo.cs`; `FrameSource` is the composed size, `CoreSource` the console's for recordings). VR
(`NesCore.Vr`): `VrFeed` takes each shown frame from the emulation thread (both eyes of a stereo core, else the shown picture)
and a headset thread takes the newest, so the emulator keeps its own timing. Desktop OpenXR (`src/BeamRacer.D3D/Vr`, both desktop apps on Windows): own minimal
bindings (`OpenXr.cs`, every function through `xrGetInstanceProcAddr` of the Khronos loader `openxr_loader.dll` next to the exe,
else the active runtime directly), `OpenXrRuntime` (XR_KHR_D3D11_enable, a D3D11 device of its own on the runtime's adapter,
composition quad layers only: no shaders) behind `IXrRuntime`, driven by `XrSessionMachine` (headset off/on, focus loss pauses,
runtime exit, loss) which the tests run against a fake runtime (`NesTest vrtest`). Android Cardboard: `CardboardParams` (the
viewer QR's protobuf), `QrDecoder` + `ReedSolomon` (the scan), `CardboardDistortion` (the lens maths, a CPU reference and the
GLSL the Android renderer uses).

**The odd Nintendo handhelds.** The Virtual Boy (`VbCore.Vb`, `docs/cleanroom/VBCORE.md`, console 28) shows its two eyes by a
display mode the core renders (`NesCore.Display.StereoView`: red / cyan anaglyph by default, the left eye, side by side, cross-eye,
composed by `StereoComposer`); the mode is each player's own, not emulated state. Its 384- or 768-wide picture is squeezed into the 256-wide front buffer for the filters,
thumbnails and recordings (`FrontFrame.CopyWide`, averaging columns) and drawn exactly from a 3x HD copy (`FromWideHd`),
`DisplayOptions.SourceStretch` putting the width back; it sits in the TV frame. Its right d-pad is four appended buttons
(desktop `NesButton.VbRightUp..Right`, Android `GameAction.VbRight*`: I / K / J / L, the right stick, a second on-screen d-pad);
the rest reads the Super NES rows. The Pokémon Mini (`PmCore.Pm`, `docs/cleanroom/PMCORE.md`, console 24, MD5 of the file, the
rcheevos map: the CPU's 0-1FFFh) runs a built-in clean-room BIOS unless the user's `bios.min` is chosen (`PmBios`: Auto /
Built-in / Original, like the GBA's; `Pm` implements `IBiosCore`). It reads the NES rows (`PmNesPad`: A, B, Select = C, Start =
power) and its shock sensor travels as the microphone flag of the input frame, so movies and netplay carry it: a held hotkey on
the desktop (`Hotkey.PokemonMiniShake`, V), on Android the on-screen SHAKE button, keyboard V (`GameAction.PmShake`) or a jolt of
the phone (`AndroidMotion`, accelerometer, threshold and debounce; a setting turns it off). Its rumble motor (`Pm.RumbleChanged`,
never raised while speculating) runs player 1's XInput / PlayStation motors on the desktop (`Input.RumblePlayer1`) and the phone's
vibrator on Android, stopped while paused or in the menu. Its 96x64 picture has square pixels in an original tiny handheld frame
(`TvFrameStyle.HandheldTiny`) and opens at twice the usual window scale (`DisplayGeometry.WindowScaleFactor`). The Game & Watch
(`GwCore.Gw`, `docs/cleanroom/GWCORE.md`; no BIOS, no battery, no RetroAchievements: `AchievementSession.SupportsSystem` says so
and the session tells the player) loads headerless `.bin` program dumps, which `RomFiles.SystemOfName` never claims: a `.bin` is a
Game & Watch program by its size and page layout (`RomFiles.IsGameAndWatchProgram`, also in `RomProbe` for the library) or inside
the set's "Nintendo - Game & Watch" folder (`RomFiles.InGameAndWatchFolder`, `RomIndex.WithFolder`), and the desktop's open dialog
has a filter that says it. It reads the NES rows (`GwNesPad`: A = Action, B = Time, Start = Game A, Select = Game B, the turbo B
row = Alarm); its 288x152 segment grid goes through the Virtual Boy's wide path, square pixels and no frame.

`NesTest coretest` runs rewind, run-ahead, rollback netplay, movies, RAM search, achievement memory and pacing on `TestCore`, a
small deterministic console that is not a NES, through the interface only, and the same checks on the real Game Boy core
(`CoreTest.Gb.cs`: Game Boy and Game Boy Color, plus a netplay handshake between the two models that must be refused).

### Platform plugins

Platforms can also come from plugins (`docs/PLUGINS.md`): `NesCore.Systems.Platforms` is a registry of every platform, the
built-in consoles (ids, names, extensions, library folders) and the plugins' (`PlatformEntry`). Built-in code keeps its
`switch (ConsoleSystem)`; the registry answers in the `default` branches (file detection, library, names, display options and
frames, input rows, the drawing, achievements, netplay and movie ids), so new built-in consoles drop in unchanged. A plugin's
core (`BeamRacer.Sdk.IPlatformCore`) runs behind `PluginConsoleCore`, an `ICartridgeCore` / `IBiosCore` adapter that guards
every call (an exception stops that game: `PluginFaultException`), adds the state header and resamples audio. Plugin platforms
get `ConsoleSystem` values 128-250 at registration; anything stored or sent names them by id (byte 254 + id). The Windows app
loads plugin DLLs at start-up (`PluginLoader.cs`, own `AssemblyLoadContext`, trust prompt); the Android app compiles them in
(`src/NesAndroid/plugins`). `NesTest plugintest` checks the contract with the sample plugin.

### Dependency rules

1. **The console layer depends on nothing above it.** `Nes`, `Cpu`, `Ppu`, `Apu` and mappers know about each other and about
   expansion audio, nothing else. Extras that must reach into the frame loop (debugger, cheats, Lua, HD capture) do it through
   a narrow hook the console owns (`IBusHooks`, `Nes.AttachDebugger`, a nullable field checked once per access or frame).
2. **Formats** may use the console types they build (`Cartridge` makes a `Mapper`), never services.
3. **Services** use the console and formats, never each other's internals. A service that isn't about one system uses
   `IConsoleCore` only; NES-specific parts of it sit behind `core is Nes`. Two services that need each other talk through the
   host (`EmulatorHost`) or a small interface.
4. **Front ends** use NesCore; NesCore never calls back into a front end except through events or an interface the
   front end implements (`LuaHost` environment, `INetplayTransport`, `AchievementSession` callbacks).
5. **Code that both front ends need is in NesCore.** A front end's `EmulatorHost.<Feature>.cs` should be glue: threads,
   locks, UI notifications, platform storage. It shouldn't hold rules.
6. Everything reachable from `Nes` is save-state data unless it is `[NonState]` (STYLE.md, Save states). A service object
   hanging off `Nes` therefore has to be `[NonState]`.

### Where the code breaks the rules today

| Coupling | Where | Why it matters |
|---|---|---|
| Console → HD packs | `Ppu.Hd.cs` uses `NesCore.HdPacks` (capture of tile/palette per pixel); `Nes.HdAudio` field; `Apu.HdMix` | Ppu↔HdPacks is a cycle; HD audio is a service object living on the console. Works, but the PPU can't be built or tested without HD packs. |
| Other consoles → HD packs | `SnesPpu.Hd.cs`, `GbPpu.Hd.cs`, `GbaPpu.Hd.cs`, `SmsVdp.Hd.cs`, `MdVdp.Hd.cs`, `Vdc.Hd.cs` / `Pce.Hd.cs` fill a `NesCore.HdPacks.HdTileCapture` (the winning tile per pixel); the core exposes it through `NesCore.Systems.IHdTileCore`; `HdTileSession` / `HdTileRenderer` / `HdPackRecorder` are shared, attached by `EmulatorHost.HdTiles.cs` (desktop host and Android) | One capture type for every tile-based core, no cycle (the cores only fill it). Null when no pack or recording is attached. |
| Console → services | `Nes.Cheats`, `Nes.Watch` (and `Cheats.Watch = Watch` in the constructor), `Nes.Debugger`, `Cpu.IntrKind`, `CdlHook` | Debugger and cheats are compiled into the bus path. The bus checks are cheap (one null check), but the console types know service types. |
| Single-slot hooks | `Nes.Hooks` (Lua, TAS editor save and restore it), `Apu.Tap` (audio viewer and NSF player both set it), `Ppu.FrameEndHook` / `InputPollHook` (tests) | Two users of one slot silently take it from each other. The TAS editor and Lua work around this by save/restore. |
| Lag counting in `Nes.RunFrame` | `Nes.Lag.cs` | A TAS/movie concept in the console; harmless, but it should be documented as console-level "input was polled this frame". |
| `Apu.DiscardOutput` | set by rewind/run-ahead/rollback | A service flag on a chip. Fine as long as only the host sets it. |
| `Nes.ReduceSlowdownBlocked` | set by `MovieSession`, `NetplaySession` and the hosts (`EmulatorHost.ReduceSlowdown.cs`) | "Reduce slowdown" (`Nes.Slowdown.cs`) must be off whenever a timeline has to match another; three writers of one flag, the host's per-frame rule is the one that lifts it. |

None of these are wrong in behaviour; they make the core harder to reuse and test. They are steps 6-8 of the plan.

## Front ends

### Sound

Both hosts play frames: one sample for the NES, a left/right pair for the stereo consoles, interleaved. The chain, shared in
`NesCore/Audio`, is the same in both: `AudioFrames.Read` (the core's samples as they come) → the video recording takes its copy
(the console's own channels: mono AAC for the NES, stereo for the others) → `AudioFrames.FoldToMono` when the "Sound: Mono"
setting is on (default Stereo; for one speaker) → rewind reverses by frame (`AudioFrames.Reverse`, so left stays left) →
`SpeedAudio` / `TimeStretch` (speed and 50-at-60 Hz: one cut for both channels, the similarity search scores them together) →
`RateResampler` (dynamic rate control: both channels at the same read position) → the device, which is always stereo (desktop
WASAPI's ring and the waveOut fallback hold stereo frames, Android's AudioTrack is `CHANNEL_OUT_STEREO`), a mono frame going to
both sides; so changing consoles never reopens the device. Every count in the chain (queue fill, target, period, burst) is in
frames, so latency and rate control are the same for mono and stereo. The mono path computes exactly what it did before stereo
(the NES's sound is unchanged; NSF WAV export and the NSF meters stay mono). Run-ahead and rollback drop speculative audio at the
source, so they are not affected.

Frame pacing is shared maths in `NesCore.Pacing`, called by both hosts' `EmulatorHost.Pacing.cs`: `HostRate` decides the frame
rate the host paces at (the console's rate, or 60.0988 fps for a 50 Hz console with "Run 50 Hz games at 60 Hz") and the audio
time-stretch tempo that goes with it; `FramePacer` decides whether that rate locks to the display's vblank and steers the
audio resampling ratio (dynamic rate control); `SlowdownMonitor` counts the slips. In netplay the session decides the rate
instead of the local settings: `NetplaySession.SpeedPercent` and `Pal60` (the host's, switched on the same frame on every peer),
and `HostRate.Pal60Option` picks the session's choice. The console never sees the host's rate.

Both front ends are built around one `EmulatorHost` (partial class, one file per feature) that owns the consoles (`Nes`,
`Gb`, and `Core`, the running one), the emulation thread and the locks (`EmuLock`, `FrontLock`; see STYLE.md, Threads), plus a main window/activity split the same way
(`MainForm.<Feature>.cs`, `MainActivity.<Feature>.cs`). The desktop `EmulatorHost` is in `src/BeamRacer.Host` and serves both desktop
apps; the cross-platform app (`src/BeamRacer.Avalonia`, preview) has no per-feature window files yet (docs/AVALONIA.md).

| Desktop | Android | Content |
|---|---|---|
| `EmulatorHost.cs` (loop, frame, present) | `EmulatorHost.cs` | the frame loop |
| `EmulatorHost.Movie.cs` | `EmulatorHost.Movie.cs` | movies + netplay glue |
| `EmulatorHost.Battery/Cheats/Fds/HdPack/Nsf/Rewind/RunAhead/Tas/RamSearch/Achievements/Lua/Console/Display/Pacing.cs` | same names | one feature each |
| `EmulatorHost.Video.cs` + `Video/MfVideoWriter.cs` (Media Foundation) | `EmulatorHost.Video.cs` + `VideoSink.cs` (MediaCodec) | video recording: the host hands each finished frame and its samples to `NesCore.Video.VideoRecorder`, which composes (`VideoComposer`), times (`VideoTiming`) and feeds an `IVideoSink` on its own thread |

### Built-in help

The help is the documentation site's own Markdown: `src/Help.props` embeds `docs/site/manual`, `tools` and `lua` (and the
pictures in `docs/site/img`) as resources named `BeamRacer.Help/<path>` in `BeamRacer.Host` and in the Android app, at
build time, so it never drifts from the docs. `src/NesCore/Help` reads it with no dependency: `HelpMarkdown` (the subset the
docs use: headings, paragraphs, emphasis, code, fences and indented code, nested lists, pipe tables, links, pictures;
anything else is reported as a problem), `HelpLibrary` (pages, the contents from each part's `index.md`, link resolution,
search) and `HelpTopics` (the one map from a window or screen to its page and heading). Each app draws the platform-free
blocks with its own UI: `src/NesEmu/Controls/HelpView.cs` and `HelpForm.cs` (with `ContextHelp.cs` for F1 in every
window), `src/NesAndroid/HelpActivity.cs`, `src/BeamRacer.Avalonia/HelpWindow.cs` (with its own `ContextHelp.cs` for F1).
`NesTest helptest` checks every page,
link, anchor, picture and context target, and the search.

### Per-system menus (adding a system)

Every system-specific menu item is tagged with the systems it belongs to; while a game is loaded only the running system's items
show (and are enabled), with no game loaded all of them show, so settings can be made in advance. The families are named once,
in `NesCore/Systems/SystemScope.cs` (`SystemScope.MegaDrive` = Mega Drive, 32X and Sega CD; `GameBoy` = GB and GBC;
`Commodore` = VIC-20 and C64; ...), and `SystemScope.Shows(systems, running)` is the rule both apps use.

- Desktop (`MainForm.SystemMenus.cs`): wrap the item where it is built: `emu.DropDownItems.Add(ForSystems(new ToolStripMenuItem("&MSX"), ConsoleSystem.Msx))` (the MSX branch's id),
  `ForSystems(item, SystemScope.Commodore)` for a family, `ForPlatform(item, "atari.8bit")` for a plugin platform's id,
  `ForSystemsWhere(item, running => ...)` for any other rule (`null` = no game loaded), `NesOnly(item)` for the NES's own items.
  `ApplySystemScope()` runs on every system change (`UpdateSystemUi`). The selftest checks in every system pass that no other
  system's item is visible or enabled and none of its own is hidden (`Program.CloseGame.cs`, `SystemMenusScoped`): a new system's
  pass gets the check by calling `SystemMenusScoped(form, host, out var why)`.
- Android (`MainActivity.Menu.cs`): every section of the in-game menu is declared in `src/NesAndroid/MenuScope.cs` with the
  systems it is for (`MenuScope.Msx = S("MSX / MSX2", SystemScope.Msx)`), and is started with `Section(MenuScope.Msx)`: its
  band and rows are left out while another system's game runs. A system's rows inside a shared section are declared there too
  (`MenuScope.NesPicture`) and guarded with `if (Shows(MenuScope.NesPicture))`. androidinputtest compiles MenuScope.cs and
  checks that no section or row names another system than the ones it shows for and that no `Section("...")` is typed in
  place; `NesTest menuaudit <logcat dump>` checks what the app really showed (the `menu_dump` test hook,
  [Android menu](site/manual/menus-android.md#checking-the-menu)).

- Both desktop apps make the per-system submenus from one copy, `src/BeamRacer.Host/SystemMenusModel*.cs` (`SettingsMenuItem`
  trees: text, tick, enabled, click, tip, and the Settings window's `Row` key). The Windows app turns them into menu items in
  `MainForm.SettingsMenus.cs` (made again each time the menu opens), the cross-platform app in `AppMenus.Systems.cs`. A new
  system's choices go there once, with a `Row` key, and into `SettingsModel.Rows.cs`.

### Separators in menus

One rule for the three apps (`src/BeamRacer.Host/MenuTidy.cs`): among the entries that show, no separator at the start or
the end of a menu, none after another separator or a blank, and no blank at the start or the end. Separators are hidden,
never moved, each time a menu opens and after the system rule hid other systems' items: the Windows app on each drop-down's
`Opening` (`MenuTidyHook.cs`), the cross-platform app in `MenuBuilder.Refresh` and on a submenu's opening, the Android panel
by hiding a section whose rows are all hidden (`TidySections`; the panel has no separators inside a section). Both desktop
selftests open every menu and submenu for every system and for no game and check the rule; `NesTest settingsmodel` checks
the rule itself.

### The Settings window's model

`src/BeamRacer.Host/SettingsModel.cs` (and `.Rows.cs`) is the one model the three apps' Settings windows draw
(docs/site/ux-audit.md, "One Settings window"; the windows are steps 3 to 5). It holds pages (`SettingsPage`: Video, Video
output, On-screen display, Sound, Speed and rewind, Enhancements, Input, a page per system, Firmware, Saves and states,
Recording, Library and folders, Achievements, Netplay, VR, Debugging, Plugins, Interface) of rows (`SettingRow`: choice,
switch, slider, number, file, button), each with its systems, "restarts the game", its limits (hardcore mode, netplay, a
movie, a netplay guest) and the inventory entry it stands for. A row of a system's page is that system's menu item
(`SystemMenusModel`, by `Row` key): its value is the ticked item, a change is the item's click, so the menu and the window
cannot disagree. The picture rows are `DisplaySettingsModel.Rows`. One instance per open window: `TakeSnapshot` when it
opens, `Restore` on Cancel (settings.json, the host and the firmware choices as they were), `Commit` on OK (one restart for
every change that needs a new console: the model's menus defer it), `ResetPage`, `Search`. The window's own state (the
picture options, the renderer, the scale, the on-screen display, achievements, the debug servers) is applied by the app
through `SettingsModel.IApp.Changed`. `NesTest settingsmodel` checks the model against `docs/site/data/ux/inventory.json`.

The Android app does not reference `BeamRacer.Host` (the model reads the desktop settings and host). Its Settings screen
(`src/NesAndroid/MainActivity.Settings.cs`) draws `src/NesAndroid/SettingsPages.cs`, which `NesTest settingspages --write`
generates from the model's pages and the rows whose `Apps` include Android (key, label, other words, tip, "restarts the
game", limits; the records are `SettingsPages.Types.cs`). Each row's control is the app's own: one `Bind("key", build,
prefs, off, reset)` per key (`MainActivity.SettingsRows.cs` and the system files), drawn by the panel's `Choice`, `Toggle`,
`Dropdown` and `Stepper` helpers into the screen's page; `prefs` are the preferences Reset this page removes, `off` the
binding's own reason a row is greyed. While the screen is open a console change only marks a restart pending
(`RestartConsole`), and Done restarts once; Cancel puts every preference back as it was when the screen opened (but the
logins, imported files and the sync folder) and reloads them (`ReloadSettings`). `NesTest settingspages` (also run by
`androidinputtest`) fails when the generated file is stale, a model row for Android has no binding, a binding names no
such row or a key is bound twice.

The cross-platform app's window is `src/BeamRacer.Avalonia/SettingsWindow.cs` (step 3): it draws each row by its kind,
keeps no state of its own beyond the controls (every value is read back from the model after each change, and every half
second for changes made in the menus), and opens no dialog itself: its `SettingsModel.IApp` is `SettingsApp.cs`, which
reaches the app's dialogs and windows through `IAppUi`. A setting in the window has no menu entry (the "(moved to
Settings > page)…" entries went in the menu cleanup; `MenuNames.Removed` lists the paths, and the selftests and `NesTest
menunames` check that none comes back). Each page's help topic is its heading on
`manual/settings-window.md` (`HelpTopics.SettingsPage(title)`).

The Windows window is `src/NesEmu/SettingsForm.cs` (step 4): every page is built once when the window opens (one
`TableLayoutPanel` per page, as wide as the window; the search hides rows in place), each row drawn from its kind and read
again after every change, since one row can change another. `MainForm.Settings.cs` is its `IApp` (the menus' dialogs owned
by the window, the app's windows for the button rows) and makes the menus' ticks follow what the window changed. The
Windows app adds two kinds of page of its own: the Plugins list (`PluginsPanel`) and a page per plugin platform
(`PlatformSettingsPanel`, from the platform's settings schema, id `plugin:<platform id>`). Each page's F1 topic is
its heading on `manual/settings-window.md` (`HelpTopics.SettingsPage(title)`; every plugin platform's page: "Plugin
platforms").

### Close game and auto states

`EmulatorHost.Close.cs` (both apps) ends a game in a fixed order: the "on close" auto state (`NesCore.AutoStates`), the video
recording, netplay (the session's leave message), RetroAchievements (`UnloadGame`), then under the lock the movie, TAS session,
Lua, cheats and watches, the battery / disk / NVRAM writes, camera, tilt and keyboard capture, rewind and run-ahead buffers, and
the idle NES screen. The periodic autosave (`AutoSaveClock`) is serialised on the emulation thread and written by a task;
`LeavingGame()` writes the "on close" state whenever another game replaces the running one (not for a power-cycle reload,
`_reinserting`). A new core needs nothing extra if its battery and media writes go through `SaveBattery`.

### Library firmware

`NesCore/Firmware`: `FirmwareCatalog` declares each platform's firmware roles (one file, several forming a set, variants by
region or model) with the known images' sizes and hashes; `FirmwareIndex` is what the library scan found (kept as
`firmware.json`), and `Pick` / `ReadPick` choose a role's image by the game's region or model, refusing a non-separate role of an
incomplete set (`FirmwareCoupling.Set`). Each core's BIOS locator (`GbaBiosFile`, `McdBiosFile`, `MarsBiosFile`, `PmBios`,
`SnesAddOnBios`, `FdsBios`, `PluginBios`) has a `Library` mode and falls back to the library in Auto. A new platform adds its
roles and hashes to the catalog (the Atari 8-bit, MSX and FM Towns entries are there already) and a `FindLibrary` to its locator.
`FirmwareReport` makes the library's "BIOS / firmware" section and the Systems tiles' line for both apps.

### Drift between the two hosts

Found by comparing the pairs line by line. **Fixed** means fixed in this change.

| Behaviour | Desktop | Android | Status |
|---|---|---|---|
| Frame advance runs the per-frame bookkeeping (movie lag log, `Lua.AfterFrame`, achievements, `FramesRun`, FDS timing) | yes (same loop) | `StepFrame` ran a bare `RunFrame`; also stepped during netplay | **Fixed** (Android now does the same bookkeeping and refuses in netplay) |
| FDS disk side state | `CurrentSide`, -1 while a swap is pending; "next side" command | `PendingSide`; no "next side"; `FdsTick` also on unfinished (run-ahead) frames | open, step 2 |
| HD pack load | rejects packs with no tiles and no audio | accepts them | open, step 3 |
| HD capture after a state load | `HdValid = false` | `_hd.Capture.Valid = false` | same effect, different code; step 3 |
| Achievements "reset required" | stops TAS editor, not Lua | stops Lua | open, step 5 |
| Achievement popups | in the game window and/or Windows toasts (`WindowsToasts`, setting) | Android toasts only | by design (system notifications on Android are out of scope); account, links (`RaLinks`) and images (`RaImageCache`) are shared NesCore code |
| Hardcore refusal message | `HardcoreBlocks` → `NotifyBlocked` | skips `NotifyBlocked` | open, step 5 |
| Save-state slot that is empty | throws (shown as error) | returns false (silent) | open, step 1 |
| Battery/save file names from ROM names | not sanitised in `RomNameFor`; the same sanitiser is copied 4× elsewhere | sanitised | open, step 1 (changing desktop names would move existing saves: needs a migration) |
| "A newer battery was downloaded" check | only on "Sync now" | on every sync | open, step 4 |
| Lua environment | has `ReadModule`, `Movie` | lacks both | open (Lua files are being changed by other work) |
| Front-buffer copy under `FrontLock` | the same `BlockCopy` + extras pattern written out 7× | once | open, step 9 |

## Refactoring plan

Ordered by value for risk. Every step is behaviour-preserving for the console (the cycle-exact suites must not move) and
has a stated proof. "Tests" always includes building all three projects with zero warnings.

| # | Step | What moves where | Risk | Proof it changed nothing |
|---|---|---|---|---|
| 1 | **GameFiles** | Battery/state/movie/screenshot path rules and the name sanitiser (desktop `RomNameFor`, `LibraryForm` ×2, `MainForm.Display`, `NsfPlayerView`; Android `SaveBaseFor`; `BoxArt.Sanitize`) into `NesCore/Library/GameFiles.cs`. Empty-slot behaviour picked once. | Low for the move; **desktop names change** for ROM names with invalid filename characters, so it needs a one-time rename of old files | New `NesTest gamefilestest`: table of ROM names → expected file names for both hosts, incl. the legacy desktop names; `frontendtest` |
| 2 | **FdsControl** | Disk side state machine (insert/eject/next side/auto-swap timing) into `NesCore/FdsControl.cs`, both hosts call it once per finished frame | Medium (timing of auto swap) | `fdstest` + a new scripted swap sequence compared frame by frame before/after; `fdstest scan` contact sheet on the FDS library identical |
| 3 | **HdPackLoader** | Find/validate/load/attach HD pack + "invalidate capture after load" into NesCore | Low | `hdpacktest` (99 checks), plus "empty pack refused" check for both |
| 4 | **GamePersistence** | Battery, cheats, watch list, FDS disk save/load and the sync freshness check into NesCore with a storage interface (`File` on desktop, SAF on Android) | Medium (user data) | `patchtest`, `cheattest`, `ramsearchtest`, sync tests; round-trip of every file type through both storage adapters in a temp dir |
| 5 | **FrameStep / AchievementsGlue** | One `HostFrame` routine in NesCore: input → movie → Lua → frame → movie lag → Lua end → achievements → FDS → rewind capture, with the netplay variant. Hardcore checks and "reset required" in one place. | **High**: it is the frame loop. Do it after the pacing work in `EmulatorHost.cs` has merged | `movietest`, `luatest`, `ratest`, `rewindtest`, `runaheadtest` (fps within noise), `rollbacktest`, `netplaytest`; desktop and Android must call the same routine |
| 6 | **Multi-subscriber hooks** | `Nes.Hooks` and `Apu.Tap` become small lists (or a chain) so Lua, TAS editor, audio viewer and NSF player can't take the slot from each other | Medium (bus hot path: keep the single-subscriber fast path) | `luatest`, TAS tests, `audioviewtest`, `nsftest`; `frames` benchmark unchanged |
| 7 | **HD capture interface** | `Ppu.Hd.cs` writes into an `IHdCapture` owned by HdPacks; the PPU no longer names HdPacks types. `Nes.HdAudio` → host-owned, fed through `IBusHooks`-like write hook | Medium (per-dot path while HD is on) | `hdpacktest`, `testsuite`, library baseline; HD compose ms/frame unchanged |
| 8 | **Debugger out of the console** | `Nes.Debugger`/`CdlHook`/`Cpu.IntrKind` behind one `IDebugHooks` field | Medium | `debugtest`, `nestest` |
| 9 | **FrontBuffer** | The 7 copies of "copy the frame and extras under `FrontLock`" in the desktop host become one `FrontBuffer.Publish()` | Low, but in `EmulatorHost.cs` (pacing work in progress) | `--selftest` screenshots identical (rendered to textures, no screen) |
| 10 | **Split god methods** | `MainForm.BuildMenu` (~200 lines) into one builder per menu; `HdPack.ParseLine` into one method per tag; desktop `Loop` and Android `Loop` once step 5 has shrunk them; `LuaHost.RegisterCompat` / `RegisterMesen` per API table | Low (pure moves) | `frontendtest`, `hdpacktest`, `luatest` |

Steps 5, 9 and the Lua parts of 10 touch files that are under concurrent change (pacing, presentation, Lua). They wait until
that work has merged.

What this change already did towards the plan: the zip size limits moved into one place (`NesCore/ZipLimits.cs`, used by
cartridge loading, `.bk2` movies, HD packs and Android's battery import), Android frame advance now runs the same per-frame steps
as its loop, and `Settings.Load` gained a path overload so the settings parser is tested and fuzzed headless.

## Open findings

The findings in the pacing, audio, D3D and Lua files that the analyzer pass left alone have been fixed (shutdown waits for the
emulation loop before audio is released, waveOut/WASAPI results are checked and COM objects released on every path, MMCSS is
left when a thread ends, `D3DRenderer.Upload` checks sizes, the frame-latency handle is not closed under a waiter). Still open:

| File | Finding |
|---|---|
| `src/BeamRacer.Host/EmulatorHost.cs` | Frame-copy pattern repeated 7× (plan step 9). |
| `src/NesCore/GameDb.cs` | Being replaced by the MAME-based database; `.editorconfig` lowers its findings until then (TEMPORARY section). |
| `src/NesAndroid/EmulatorHost.cs` | `Stop` joins the emulation thread with a timeout and carries on if it is still running. Bitmaps for screenshots and the state list are not recycled (left to the GC). |

## Design decisions worth revisiting

These were deliberate and work, but each carries a risk.

- **Reflection save states.** No per-class serialisation code to forget, and the layout table makes old states loadable, but
  any new field is saved by default (forgetting `[NonState]` adds junk to states and to netplay hashes), a changed meaning under
  the same name goes unnoticed, and states are a big attack surface since they write any field of the graph, including array
  lengths. With the PPU's unchecked write gone, a hostile state can no longer corrupt memory, but it can still set any register
  to any value or resize an array, which a later access turns into an exception (shown as an emulation error).
- **Netplay trusts the host's state.** The client loads whatever state the host sends (`MWelcome`). That's needed for the
  design (the host is the authority) and the state goes through the same validation as files, but a malicious host can still
  hang or crash a client's emulated game. The lobby accepts any 8 addresses that send a valid header, so a spoofed flood can fill
  it until they time out. Malformed packets are dropped by catching `IndexOutOfRange`/`ArgumentException` around the parser,
  which also hides real parser bugs: an explicit length check per message would be better.
- **One big lock.** `EmuLock` serialises the UI and the emulation thread. Simple and correct, but a slow UI action
  (state save with thumbnail, cheat search) delays a frame, and every new feature must remember to take it.
- **Single-slot hooks** (`Nes.Hooks`, `Apu.Tap`): see the table above.
- **Desktop/Android duplication**: two hosts with the same feature files drift (table above). Moving rules into NesCore
  (plan steps 1-5) is the fix.
- **Rollback cost.** `rollbacktest` reports that a 10-frame rollback takes ~21 ms (over a 16.6 ms frame) on
  this machine. Re-running 10 frames is most of it; the reflection snapshot per re-run frame is the part that can be cut (a
  generated fast path for the raw same-build flavour). Profile before changing.
- **The game library baseline is the only end-to-end check for mappers on real games.** It is a hash of the picture after N
  frames; a change that only shows later in a game is not caught.
