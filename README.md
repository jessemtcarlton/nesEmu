# NesEmu — cycle-accurate NES emulator (C# / .NET 11)

Built "from the chips up": each chip is its own class, wired together by a master-clock-driven motherboard.

| Chip | File | Notes |
|---|---|---|
| Motherboard / bus | `src/NesCore/Nes.cs` | 21.47 MHz master clock; each CPU bus access = 1 cycle, PPU run 3 dots/cycle split around the access; OAM + DMC DMA unit |
| 2A03 CPU | `src/NesCore/Cpu.cs` | All 256 opcodes, every dummy read/write, Mesen-style interrupt polling, NMI hijack |
| 2C02 PPU | `src/NesCore/Ppu.cs` | Dot-accurate fetch pipeline, sprite evaluation incl. overflow bug, VBL races, open-bus decay |
| 2A03 APU | `src/NesCore/Apu.cs` | Pulse/triangle/noise/DMC, exact frame counter, non-linear mixer, filtered 44.1 kHz output |
| Mappers | `src/NesCore/Mappers/` | 0-5,7,9-11,15,16,19,21-26,28,33,34,41,46,48,58,61,64-66,68-73,75-80,82,85-89,92-97,113,118,119,140,152,154,159,180,184,185,189,191,192,194,200-207,210,212,213,225-233,235,240,242,243,246,250 (MMC5 incl. vertical split mode) |
| Expansion audio | `src/NesCore/Audio/` | VRC6 (24/26), MMC5 (5), Namco 163 (19), Sunsoft 5B (69), VRC7 FM (85); mixed into the APU output via `Mapper.ExpansionAudio`; levels documented in each class |
| Frontend | `src/NesEmu/` | WinForms, waveOut audio, keyboard + XInput |

## Run
    dotnet build -c Release
    src\NesEmu\bin\Release\net11.0-windows\NesEmu.exe testroms\240pee\240pee.nes

ROMs can be loaded from `.nes` or `.zip` (first `.nes` entry, else the largest entry).

Keys: arrows, X = A, Z = B, Enter = Start, Right Shift/Space = Select, P = pause, F6 = frame advance, F5 = save state, F7 = load state, 0-9 / F8 = select state slot (files `<rom>.ss<N>` next to the battery saves), Tab = fast-forward, Ctrl+R = reset.
**Debug menu:** Memory Viewer (CPU/PPU/OAM/palette/CHR/PRG, live, editable), Pattern Tables & Sprites, Nametable (background) viewer with scroll rectangle, CPU/PPU status with disassembly.
Hold Backspace to rewind (Emulation > Rewind toggles it; 30 s of history).
**Debugger** (Debug > Debugger, Ctrl+D): disassembly with breakpoint margin, editable registers/flags, stack, breakpoint and read/write watchpoint list, break on NMI/IRQ/BRK, nestest-format trace log. Keys in the debugger window: F6 continue, F10 step over, F11 step into, Shift+F11 step out, F4 run to cursor, F9 toggle breakpoint; toolbar also steps one scanline or frame. Breaks stop mid-frame on an instruction boundary and resume exactly; with no debugger attached the cost is one null check per frame. Rewind is suspended while the debugger is attached.

## Tests
`testroms/` is the public [nes-test-roms](https://github.com/christopherpow/nes-test-roms) collection (gitignored).

    dotnet run --project tools/NesTest -c Release -- nestest testroms/other/nestest.nes testroms/other/nestest.log
    dotnet run --project tools/NesTest -c Release -- mappertest     # fake-cartridge bank/mirroring checks for every added mapper
    dotnet run --project tools/NesTest -c Release -- blargg $(cat suite.txt)
    dotnet run --project tools/NesTest -c Release -- shot <rom> <frames> out.png
    dotnet run --project tools/NesTest -c Release -- wav <rom> <seconds> out.wav [--press <hex>@<from>-<to>]   # render audio to WAV
    dotnet run --project tools/NesTest -c Release -- audiotest   # pokes each expansion chip's registers and checks the output pitch
    dotnet run --project tools/NesTest -c Release -- debugtest testroms/other/nestest.nes testroms/other/nestest.log   # breakpoints/stepping/watchpoints vs the nestest log
    dotnet run --project tools/NesTest -c Release -- rewindtest <rom>...   # rewind K frames, replay, compare every frame hash + rewound pictures
    dotnet run --project tools/NesTest -c Release -- baseline check tools/NesTest/baselines/testroms.json   # regression: RAM+screen hashes at frames 600/1800/3000 (also run by CI)
    dotnet run --project tools/NesTest -c Release -- baseline check tools/NesTest/baselines/library.json    # same over ~300 games of the local library (--lib <dir>)
    dotnet run --project tools/NesTest -c Release -- diff <dir|roms> --mesen <Mesen.exe> [--frames N]      # differential test against Mesen 2

Differential testing against Mesen 2 and the regression baselines are described in [docs/accuracy/mesen-diff.md](docs/accuracy/mesen-diff.md).

PAL: region is taken from the header (NES 2.0 byte 12 / iNES byte 9), a `(E)`/`(PAL)` file-name tag, or a tiny known-ROM table; env `NES_REGION=pal|ntsc|dendy` overrides in the test runner. PAL = 16 master clocks per CPU cycle, 5 per dot, 312 lines, PAL APU tables.
Dendy (UMC famiclone timing): 15 master clocks per CPU cycle, 5 per dot, 312 lines, vblank NMI at line 291, NTSC APU tables; chosen by the region setting or the Dendy chip revisions (never automatically: Dendy-only games are only *suggested* the Dendy chips).

Console revisions (`src/NesCore/ConsoleRevision.cs`; desktop Emulation > Console revision, Android Menu > Console revision; saved in save states and, when not Auto, in movies; netplay syncs them through the start state). Auto = the long-standing default console (2A03G + 2C02G behaviour with the cartridge's region; Vs./PlayChoice palettes from the header), so nothing changes unless a revision is picked. A chip that exists in one region only also sets the timing (2A07/2C07 = PAL, UA6527P/UA6538 = Dendy, everything else NTSC). Emulated differences, all from the NESdev wiki ("PPU variants", "PPU registers", "PPU OAM", "CPU variants", "APU Noise"):
- RP2C02 letterless/A/B/C/D: `$2004` not readable (reads PPU open bus), palette RAM not readable (`$3F00+` reads go through the read buffer), no "OAMADDR >= 8 at render start" OAM copy. RP2C02E: same but with the OAMADDR copy ("added in revision E"). RP2C02G/H: the default behaviour.
- RGB PPUs: RP2C03B, RP2C04-0001..0004 (scrambled palettes), RC2C05-01..05: hardware RGB palette, unreadable OAM/palette, OAMADDR works as intended, no odd-frame skipped dot; the RC2C05-01..04 swap `$2000`/`$2001` and return an ID in `$2002` (`$1B`, `$3D` under mask `$3F`, `$1C`, `$1B`; the -05 ID is undocumented and left as open bus). RC2C05-99: 2C02 timing and registers, RGB palette, unreadable OAM/palette, OAMADDR copy present.
- RP2C07: PAL timing, red/green emphasis swapped, OAMADDR works, OAM refresh on lines 265-310 while rendering is on (OAMADDR advances every 2 dots, `$2004` writes ignored: OAM DMA must happen early in vblank). UA6538: Dendy timing, emphasis swapped, OAMADDR copy present.
- RP2A03 letterless: no tonal noise mode, noise period `$F` = 2046 cycles, reset does not restart the frame counter. RP2A03E/G/H: no documented differences. RP2A07: PAL. UA6527P: Dendy timing with NTSC APU tables.
- "Use the game's suggested revisions" (off by default) picks the RGB PPU named by a Vs. System NES 2.0 header (the 2C05 games check the `$2002` ID), RP2C03B for PlayChoice-10, and the Dendy chips for NES 2.0 timing 3 / database "Dendy" games.
`NesTest revisiontest [--accuracycoin testroms/accuracycoin/AccuracyCoin.nes]` checks every revision's distinguishing behaviours on a generated NROM program plus blargg `oam_read` / `palette_ram` under readable and unreadable PPUs; env `NES_CPU=<key>` / `NES_PPU=<key>` (e.g. `2a03`, `2c02e`, `2c05-02`, `2c07`, `ua6538`) run `blargg`, `shot` and `accuracycoin` on another console.

Status: nestest matches all 8991 lines (incl. cycle counts); 124/126 of the suite pass (the two failures, `6-MMC3_alt`
and `5.MMC3_rev_A`, test the old MMC3A IRQ revision; NES 2.0 submapper 4 selects that mode).

Expansion audio: no test ROMs for these chips are in the suite, so `audiotest` verifies pitch against the datasheet formulas
(VRC6 pulse/saw incl. $9003 frequency shift, MMC5 pulse + length counter, N163 with 1 and 4 channels, 5B tone, VRC7 sine at two
multipliers) and prints level/DC stats for the noise, envelope, PCM and the 15 VRC7 built-in patches.
Known gaps: VRC7 is an "accurate-enough" integer OPLL model (envelope/LFO timing follows the
OPLL documentation but is not die-accurate, no rhythm mode, register-write delays and the $E000 reset bit are ignored); 5B
noise/envelope rates are derived from the YM2149 datasheet and not verified against hardware; MMC5 PCM IRQ is basic; N163 output is the
smooth mean of the active channels (the real chip's 15 CPU-cycle channel multiplexing whine is not reproduced).

## Save states
`Nes.SaveState()` / `Nes.LoadState(byte[])` (`src/NesCore/SaveState.cs`) use a reflection walker over every instance field of NesCore objects (incl. private and base-class fields, structs, arrays; cycles/back-references handled), so new chip/mapper fields are saved automatically. Mark caches or buffers that must not be saved with `[NonState]` (ROM arrays and the APU audio ring already are; unsupported field types such as `List<T>` throw rather than being silently skipped). Header = magic, version, ROM CRC32 and a field-layout hash; the payload is Brotli-compressed. Check determinism with `dotnet run --project tools/NesTest -c Release -- statetest <rom>...` (save, replay, load, replay, compare hashes and final state); `ziptest <rom>` checks zip loading.

## Famicom Disk System
`.fds` (with or without the 16-byte fwNES header; any number of 65500-byte sides), `.qd` (65536-byte sides) and zips containing them load like ROMs. The BIOS is **not included**: supply `disksys.rom` (8 KB, or a `.nes` containing it, e.g. a GoodNES BIOS dump). The desktop app looks next to the exe, in `%APPDATA%\NesEmu` and next to the game, and otherwise asks you to locate it (copied into `%APPDATA%\NesEmu`; also Disk > Set FDS BIOS...); Android: menu > "Set FDS BIOS…". Env `NES_FDS_BIOS` overrides for the test tools.
`src/NesCore/Mappers/Fds.cs` is the RAM adapter (32 KB PRG RAM, 8 KB CHR RAM, timer IRQ, drive with ~149-cycle byte timing, start-mark/CRC handling, writes). Disks are kept as raw drive streams (gaps, 0x80 marks, CRC16) built by `src/NesCore/FdsDisk.cs`, so the BIOS sees real gaps and writes land physically. Modified disks are saved as a standard `.fds` sidecar `<name>.fds.sav` in the save dir (the original is never touched) and reloaded automatically. Disk menu (desktop; F9 = switch side/next disk) and "Disk side…" (Android) eject and insert sides (a swap ejects for ~0.5 s so the BIOS notices). Expansion audio: `src/NesCore/Audio/FdsAudio.cs` (wave RAM, envelopes, modulator, 2 kHz low-pass).
`NesTest fdstest` runs synthetic tests (parser/converter, a hand-assembled mini BIOS reading and writing a disk, timer IRQ timing, audio pitch); `NesTest fdstest scan <dir|files> --bios <bios> --frames N --out sheet.png [--press hex@a-b] [--side n@frame] [--text] [--export dir]` boots disks with a real BIOS and writes a contact sheet.

## Rewind
`RewindBuffer` (`src/NesCore/Rewind.cs`) keeps a ring of raw snapshots (`Nes.SaveStateRaw`: same serializer, uncompressed, without the frame buffer; ~15 KB, ~0.05 ms) taken every frame, with the controller input of that frame. 30 s by default, capped by a memory budget (64 MB desktop, 32 MB Android). Stepping back restores the previous snapshot and re-runs one frame with its original input to redraw it, so reverse playback shows exactly the original pictures. Audio is muted while rewinding.

## Other features
- **Input devices** (Input menu): standard pads, Four Score / Famicom 4-player adapter, Zapper (mouse / touch), Arkanoid paddle, Power Pad, Famicom mic; auto-selected per game from a small database. Turbo A/B with selectable rate.
- **Movies** (File > Movie; Android Menu > Movie): `.nesmov` record from power-on or from the current state, playback, read-only / read+write (rerecording via save states), FCEUX `.fm2` import/export. `NesTest movietest`.
- **TAS tools** (desktop): lag frames in the core (`Nes.LagFrame` / `LagCount`, in save states; logged per frame in movies); BizHawk `.bk2` import/export; **TAS Editor** (Tools > TAS Editor, Ctrl+Shift+T): piano roll for pads 1-2 (1-4 with Four Score), lag / greenzone / cursor highlighting, click-and-drag input drawing, insert / delete / clone / clear / copy / paste (fm2 or bk2 rows), undo/redo, greenzone (every-frame states with a memory budget) so clicking a frame seeks there instantly, markers with notes, branches, per-pad recording, autosave; projects are `.nesmov` v2 (markers, lag, branches; v1 files still load). OSD (View > On-screen display: frame counter `.`, lag counter Shift+`.`, input display `,`, rerecords Shift+`,`, movie mode `/`), autofire / autohold per button (Input menu, baked into recordings), frame advance F6 repeats while held, frame rewind Shift+F6, read-only toggle Ctrl+Shift+R, play movie from start Ctrl+Shift+P. Lua: `emu.lagged()`, `emu.lagcount()`, `movie.*`. `NesTest movietest` (tas section).
- **Netplay** (Netplay menu; Android Menu > Netplay…): 2-player deterministic lockstep over TCP (default port 7845), auto input delay from ping, state sync at start, desync detection every 60 frames, synced pause. Desktop and Android interoperate. `NesTest netplaytest`; `NesEmu.exe <rom> --netplay-host <port>` / `--netplay-join <host:port>` with `--np-frames N --out dir` for headless smoke tests.
- **Cheats** (Tools > Cheats; Android Menu > Game > Cheats): Game Genie, raw ROM patches, RAM freezes and multi-code cheats (`CODE+CODE`). Import RetroArch `.cht` files or paste code lists (GameHacking.org style: "description CODE", PAR `00AAAAVV` RAM writes). **Browse cheat database** lists the loaded game's cheats from the built-in libretro-database bundle (`src/NesCore/Resources/CheatDb`, matched by normalised No-Intro / GoodNES / plain file names, with a search box for other games). `NesTest cheattest`, `chtdbtest`, `chtmatch <folders>` (library match rate), `chtdbgen` (rebuilds the bundle).
- **Lua scripting** (Tools > Lua Script Window, Ctrl+L; Android Menu > Game > Lua script…): FCEUX/BizHawk-style API (`memory.*`, `registerwrite/read/exec`, `joypad.set`, `savestate.*`, `gui.*` overlays with text/boxes/lines/graphs/anchored HUD) on a pure-managed Lua 5.2 (MoonSharp), shared by desktop and Android; overlay is rasterized by `NesCore.Scripting.OverlayRenderer` at output resolution and is not part of the emulated frame. Example scripts and the API reference are in `scripts/` (`smb_hud.lua`, `ram_watch.lua`, `input_display.lua`, `sprite_boxes.lua`, `bizhawk_style_smb.lua`, `fceux_style_smb.lua`). A compatibility layer runs common BizHawk scripts (`mainmemory`, memory domains, `event.*`, `gui.draw*`, `client`/`console` basics, `joypad` "P1 A" names, `savestate.saveslot/loadslot`) and FCEUX scripts (`FCEU.*`, `AND/OR/SHIFT`, `gui.register`, `sound.get`, `require` of modules next to the script); see `scripts/README.md`. `NesTest luatest`, `NesTest luashot <rom> <script> <frames> out.png`.
- **Cheats & patches**: Game Genie / raw codes, IPS/UPS/BPS (explicit, inside a zip, or same-named next to the ROM, applied automatically).
- **Display**: palettes (several built-in, `.pal` files, NTSC generator), filters, aspect/integer scaling, overscan crop, screenshots (F12), sprite-limit removal.
- **HDR displays** (desktop, Direct3D): when the window's monitor is in Windows HDR mode the swap chain is FP16 scRGB and the finished 8-bit sRGB picture is converted exactly as Windows shows SDR apps (piecewise sRGB EOTF, white at the Windows "SDR content brightness"), so the game looks like SDR and Windows Auto HDR does not take over. View > Renderer: HDR brightness (match Windows, or 80-480 nits) or always-SDR output. Screenshots stay 8-bit sRGB. `NesEmu.exe --hdrtest` checks it without presenting (outputs, shader vs CPU reference, swap chain format switch, captures); `--pacing N --hdr sdr|auto`.
- **High DPI**: per-monitor DPI aware (v2); windows rescale when moved between monitors.
- **Vs. System / PlayChoice-10**: coins (F2-F4) and DIP switches; Vs. palettes.
- **Debugger extras**: expression breakpoints, symbol files, code/data logger, audio viewer.
- **Library / recent ROMs**, fast-forward / frameskip, battery-save import/export (Android).
- **Save-state thumbnails**: each state gets a 128x120 PNG sidecar `<game>.ss<N>.png` (`NesCore.StateThumbnail`; the state format itself is unchanged). Desktop File > State Slot shows them with the save times; Android Menu > Save / load state is a slot picker (slots 0-9, as on desktop).
- **Save sync folder** (desktop File > Battery Save > Sync folder...; Android Menu > Sync & box art): battery saves (`.sav`, `.fds.sav`) and save states (with their `.mv` / `.png` sidecars) are mirrored both ways with a folder you pick (a Google Drive / OneDrive / Syncthing folder; Android uses the Storage Access Framework). Same file names on both apps, so one folder can be shared. A file changed on one side is copied to the other; changed on both = newest wins and the older copy is kept in `sync-conflicts/`; deletions are not mirrored. Runs before a game loads (that game), after a save state, on exit / when the app goes to the background, and on "Sync now". `NesCore/Sync/SaveSync.cs`; `NesTest frontendtest`.
- **Box art** (optional, off by default; desktop Library > folder menu, Android Library > "Box art"): covers from the libretro-thumbnails service (thumbnails.libretro.com, "Nintendo - Nintendo Entertainment System/Named_Boxarts/<No-Intro name>.png"), names guessed from the library title + region (`NesCore.Library.BoxArt`), cached locally. Only game names are sent.
- **FDS**: F9 switches disk side.

## Android
`src/NesAndroid` is an Android frontend (net11.0-android, API 24+; arm64, x64 and arm). It is not part of `NesEmu.slnx`; it needs the .NET Android workload, so build it with an SDK that has it:

    $env:DOTNET_ROOT="C:\Android\dotnet"; $env:DOTNET_MULTILEVEL_LOOKUP="0"
    & C:\Android\dotnet\dotnet.exe build src\NesAndroid -c Release "-p:AndroidSdkDirectory=C:\Android\sdk" "-p:JavaSdkDirectory=C:\Android\jdk"

The installable APK is `src/NesAndroid/bin/Release/net11.0-android/com.example.nesemu-Signed.apk` (`adb install` it). No ROMs are bundled: use the menu (top-right) > Open ROM; the last ROM is reloaded on launch and battery saves live in the app's private files dir.
Controls: on-screen D-pad (with diagonals), A, B, Select, Start (multi-touch); gamepads (D-pad/hat, left stick, A/B/X/Y, Start, Select) and keyboards (arrows/WASD, X = A, Z = B, Enter = Start, Shift/Space = Select). The touch overlay hides while a gamepad is used and returns on touch. Menu also has Save/Load State (slots 0-9 with thumbnails), Reset, Pause/Resume, an FPS toggle and "Rewind enabled" (hold the ◀◀ button to rewind). Menu > TAS tools: frame counter / lag counter / input display / rerecords / movie mode on screen (the desktop OSD text, `NesCore.Osd`), Pause and Frame advance, and an optional on-screen ⏸ / ▶| bar (hold a touch button while advancing). Display: Android 11+ asks for the game's refresh (Surface.setFrameRate: 60 Hz NTSC, 50 Hz PAL or a multiple) with Choreographer vsync pacing; Android 6-10 picks a display mode whose refresh is a multiple of the game's rate when the screen has one.
Gamepads (USB or Bluetooth): the first pad used is player 1, the second player 2 (keyboard and touch always drive player 1). L1 = hold to rewind, Mode/Menu button = open the menu (D-pad + A navigate it). Menu > Controllers… shows the P1/P2 devices, swaps them, and remaps every action per player (saved in SharedPreferences `nesemu_pad`; unbound keys keep their defaults).
Menu > Debug opens a debug screen with tabs: CPU/PPU (registers, flags, PPU registers and scroll, mapper, disassembly at PC), Memory (hex view of CPU/PPU/OAM/palette with go-to), Patterns (both tables, tap a palette), Nametables (all four with the scroll viewport), Sprites (64 OAM entries plus palette RAM); Pause/Run and Step frame buttons. The game keeps running behind it unless paused.

## Credits / third-party data

- Cheat database: contains data from [libretro-database](https://github.com/libretro/libretro-database) (`cht/Nintendo - Nintendo Entertainment System`), licensed [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/); see `src/NesCore/Resources/CheatDb/LICENSE.txt` for the version and changes.
