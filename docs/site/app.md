# What the app does around the cores

[All platforms](index.md) · [user manual](manual/index.md) · [tool tutorials](tools/index.md) · [Lua manual](lua/index.md)

A core emulates a console. Everything else is the app's: services written once in `src/NesCore` against the
system-neutral interface `IConsoleCore` (see [ARCHITECTURE.md](../ARCHITECTURE.md#consoles-and-the-core-interface)), and two
front ends, Windows (`src/NesEmu`, WinForms + Direct3D 11) and Android (`src/NesAndroid`, GLES). Each front end is one
`EmulatorHost` split into a file per feature, kept in step with the other. A new core, and a [plugin](sdk.md), gets these
services without writing them.

A third front end, the cross-platform desktop app (`src/BeamRacer.Avalonia`, Avalonia UI and SDL 3, for Windows, Linux and
macOS), is in preview. It runs the desktop `EmulatorHost`, which moved to `src/BeamRacer.Host` so that both desktop apps
share it, and so far has the main menus, the library, save states and the speed controls; the tables below describe the
Windows and Android apps. Its status and parity checklist: [AVALONIA.md](../AVALONIA.md).

The tables mark what is system-neutral (works on every core that implements the interface) and what is NES-only today.
The [user manual](manual/index.md) explains how to use each one.

## How it fits together

The pictures below are drawn by `NesTest diagrams` from the text sources in [`diagrams/`](diagrams/); each lists the code it
was drawn from. Each core's own diagram is at the top of its page (for example [NES](cores/nes.md), [Mega Drive](cores/md.md));
which shared parts and host features each platform uses is in [How we build cores](how-we-build-cores.md#where-the-cores-hook-together).

![How BeamRacer is built: four front ends, the desktop, Android and libretro hosts, the NesCore services, the core contract and the cores that implement it, built in or through the plugin SDK](img/diagrams/app-overview.png)

![How a core plugs in: built-in cores implement the IConsoleCore family directly; plugin platforms implement IPlatformCore from BeamRacer.Sdk and run behind PluginConsoleCore](img/diagrams/core-plugin.png)

### One frame

A host frame starts with the input (pads, netplay, Lua, movies, freezes) and the core's `RunFrame`, then hands the picture and
the samples to their own chains. Rewind, run-ahead and rollback netplay all work through the core's raw snapshots
([Time travel](#time-travel)).

![One frame, part 1: pads, netplay, Lua and movies feed the input hub; freezes and ApplyInput; then the host runs the frame, with run-ahead around core.RunFrame](img/diagrams/frame-input.png)

![One frame, part 2: after RunFrame the bookkeeping, rewind capture and netplay end the frame; the picture goes through the front picture, HD pack, VR feed and display chain; the samples through the speed and rate stages to the audio device](img/diagrams/frame-output.png)

## Time travel

![Rewind, run-ahead and rollback netplay: three features over one mechanism, the core's raw snapshot (SaveStateRaw / LoadStateRaw)](img/diagrams/time-travel.png)

| Feature | What it does | Systems | Code |
|---|---|---|---|
| Save states | Ten slots per game with 128x120 thumbnails (`<game>.ss<N>.png`); states load in later builds; damaged, foreign or mismatched states are refused without touching the running game | all | `SaveState.cs`, `StateFormat.cs`, `StateSnapshot.cs`, `StateThumbnail.cs` |
| Rewind | Raw snapshots taken every frame with that frame's input: the newest whole, each older one as its XOR difference to the next with the zero runs left out (a NES frame costs a few hundred bytes). Stepping back undoes one difference, restores and re-runs one frame, so reverse play shows the original pictures; the sound plays backwards. Speed 1×-8× (fast-forward held: 4 times more), length 30 s to 10 min, at most 256 MB on the desktop and 96 MB on Android (oldest history dropped past it). Save states can carry the history (`StateHistoryChunk`) | all | `Rewind.cs`, `RewindPlan.cs`, `StateHistoryChunk.cs` |
| Run-ahead | Runs 0-4 frames ahead (default 1 on the desktop, off on Android) and shows the future frame, removing the game's own input lag; speculative frames drop their audio and hooks | all | `RunAhead.cs`, `Systems/RunAhead` |
| Fast-forward, slow motion, frame advance | Speed changes are pacing only; every frame is emulated the same | all | `Pacing/HostRate.cs` |
| Movies | `.nesmov` record and playback from power-on or a state, read-only or read+write (re-recording through states). The NES also imports and exports FCEUX `.fm2` and BizHawk `.bk2` | all; fm2 / bk2 NES | `Movie.cs`, `Movie.Bk2.cs` |
| TAS editor | Piano roll, greenzone (a state every frame within a memory budget), branches, markers, lag frames, autosave | NES | `Tas/`, desktop `Viewers/TasEditorForm*.cs` |
| Video recording | MP4 (H.264 + AAC) from the emulator's own pictures and samples, one frame per emulated frame at the exact console rate, so fast-forward, slow motion and pauses do not change the file; "Raw pixels" or "As displayed"; movies render to video offline | all | `Video/` (recorder, composer, timing), desktop Media Foundation, Android MediaCodec |
| Screenshots | PNG of the picture | all | `Display/PngWriter.cs` |

## Playing together

**Rollback netplay** (`Netplay.cs`, `Netplay.Content.cs`, `NetplayContent/`): GGPO-style rollback for 2-5 players (5 on the PC Engine) over UDP
(default port 7845; only the host forwards a port, and the host relays inputs).

- Remote input is predicted. A wrong prediction loads that frame's raw snapshot and re-simulates silently, so only the
  newest frame is shown and heard.
- The rollback window defaults to 8 frames (15 "deep", 0 = classic delay-based lockstep). Input delay is 0-8 frames or auto
  from the ping.
- Redundant input sending survives loss. A reliable channel carries the handshake, the start state, pause, chat and desync
  hashes. Time sync slows the side that runs ahead.
- **Game matching:** the host announces its game by system and a content hash that ignores headers and containers. A joiner
  needs no game loaded: its recent files and library are searched, and any equivalent dump matches. Patches the host uses
  are sent and applied. Desktop hosts can offer the game file itself after ticking "I have the right to share this file". A
  received game stays in memory only, with no file written.
- **Session speed** 50-300%, chosen by the host and switched on the same frame everywhere. The host's "Run 50 Hz games at
  60 Hz" choice is part of it.
- Both sides must run the same system, model and BIOS; the handshake refuses a mismatch with a message. Desktop and Android
  play together. The protocol version is in `Netplay.cs` (`ProtocolVersion`); an older build is told to update.
- Hardened against hostile peers: every length, offset and name is checked, text is stripped of control and invisible
  characters, transfers are bounded, and spoofed addresses get no amplification.

## Finding and changing things in memory

| Feature | Systems | Notes |
|---|---|---|
| RAM search and watch list with freezes | all (the searchable spaces each core lists) | `RamSearch.cs`, `RamSearch.ForCore`; see [the RAM search tutorial](tools/ram-search.md) |
| Cheats: Game Genie, raw ROM patches, RAM freezes, multi-code cheats; `.cht` import; a built-in cheat database (libretro-database, CC BY-SA 4.0) | NES | `Cheats.cs`, `CheatImport.cs`, `CheatDatabase.cs`; see [cheat codes](tools/cheat-codes.md) |
| Debugger: disassembly, breakpoints, read/write watchpoints, expression breakpoints, symbols, code/data logger, trace log; memory, pattern, nametable, sprite and PPU viewers; audio viewer | NES | `Debugger.cs`, `DebugExpr.cs`, `Symbols.cs`, `Cdl.cs`; see [the debugger tutorial](tools/debugger.md) |
| Lua scripting: FCEUX/BizHawk/Mesen-style API on MoonSharp (Lua 5.2), overlays drawn at output resolution | NES; `inputdisplay.*` and `input.layout()` on every system | `Scripting/`; see the [Lua manual](lua/index.md) |

## Achievements

RetroAchievements (`Achievements/`, with a port of the rcheevos runtime in `Achievements/Rcheevos`): achievements,
leaderboards, rich presence, hardcore and softcore, an offline queue per user, badge and avatar caches. The game hash and
console id come from each system (NES rules, MD5 of the file for the handhelds, the Super NES without its copier header). The
memory map is the core's `Achievements` memory space. Hardcore turns off what would give an advantage (loading save states,
rewind, slow motion, frame advance, cheats, Lua memory writes and state loads, and more; see [the achievements tutorial](tools/achievements.md) for the
exact list from the code). On Windows, unlocks can be Windows notifications.

## Picture

| Feature | Notes |
|---|---|
| Presentation | Direct3D 11 on Windows (GDI fallback), OpenGL ES on Android; HDR displays get the SDR picture converted the way Windows shows SDR apps, so it looks the same |
| Scaling | Aspect (the console's pixel shape: 8:7 for the NES, Super NES, Master System and Mega Drive; square for the handhelds), integer scaling, stretch, overscan crop (NES) |
| Filters | Video signal (RGB, S-Video, composite, RF; every console, the NES's from its palette indices) under any filter: nearest, sharp bilinear, smooth, scanlines, CRT (curvature, glass), shader presets; palettes for the NES |
| TV frames | A 70s wood console, an 80s silver portable, a 90s black TV or an arcade cabinet, drawn procedurally around the picture (`Display/TvFrame*.cs`) |
| Handheld frames | Game Boy, Color and Advance games in handheld cases of BeamRacer's own design (no makers' names or logos), with an LCD pixel grid; Auto picks the matching one per system (`Display/SystemFrames.cs`) |
| Rotation | 0, 90, 180, 270 degrees, with the tube's mounting (`PictureRotation`) |
| High resolutions | Super NES 512-wide and interlaced pictures and Mega Drive H40 / interlace are shown sharp through the HD path; a 256-wide copy feeds filters, thumbnails and recordings (`Display/FrontFrame.cs`) |
| HD packs | Mesen-format packs: replacement tiles, backgrounds, music (NES); replacement tiles on the tile-based systems (`HdPacks/`, `HdTileSession`) |
| Input display | Each player's controller as text or a drawing in the system's own buttons, devices as plots; drawn as an overlay, left out of screenshots and recordings (`InputDisplay*.cs`) |
| Slowdown mark | A small red square at the picture's top left for half a second whenever pacing fell behind real time. Red is used for nothing else in the app (`Display/SlowdownMark.cs`, `Pacing/SlowdownMonitor.cs`) |

## Sound and pacing

- **One stereo chain for every console** (`Audio/`): the core's samples (mono or stereo) go to the video recording, then an
  optional fold to mono, rewind reversal, the speed and 50-at-60 Hz time stretch, and dynamic rate control. The device is
  always stereo, so switching consoles never reopens it. All counts are in frames, so latency is the same for mono and
  stereo.
- **Pacing** (`Pacing/`): `HostRate` decides the rate (the console's exact rate, or 60.0988 Hz for a 50 Hz console with "Run 50
  Hz games at 60 Hz"). `FramePacer` decides whether to lock to the display's vsync (a display within a fraction of a percent
  of the console's rate) and steers the audio resampling. `SlowdownMonitor` counts slips. On Android 11+ the app asks the
  display for the game's refresh rate.
- **Reduce slowdown** (NES, `Nes.Slowdown.cs`): extra CPU time once a frame for games that lag, with everything else held.

## Input

- Keyboard and XInput pads on Windows; gamepads, keyboards and multi-touch controls on Android. Bindings are made once for a
  standard controller and applied to each console's buttons by role.
- **PlayStation pads** (Windows, [docs/PLAYSTATION.md](../PLAYSTATION.md)): DualShock 4 and DualSense over USB and Bluetooth,
  with their own button names, touchpad click, rumble, the light bar in the player's colour, and motion for tilt games.
- Controller setup screens draw each system's controller with the binding beside each button (`BindingDiagram.cs`).
- Devices: NES Zapper, Arkanoid paddle, Power Pad, Four Score / Famicom 4-player, Famicom microphone (auto-selected per game
  from `InputDb.cs`); the Sega Light Phaser; the Game Boy Camera (webcam, picture file or test pattern) and MBC7 tilt (keys,
  stick, mouse, phone sensor, PlayStation pad motion). Tilt is part of the input frame, so movies and netplay carry it.
- Turbo and autofire / autohold per button.

## Games and files

- **Opening**: `.zip` files and every system's extensions; files with unknown names are placed by content
  (`Systems/RomFiles.cs`). Patches (IPS, UPS, BPS) are applied when chosen, inside the zip, or named like the game
  (`RomPatcher.cs`, `Systems/RomImage.cs`). Super NES copier headers are removed after patching, so a patch made for either
  form fits.
- **Library** (`Library/`): folders are scanned by content. A per-folder scan cache in the app's own data (never in the ROM
  folder) shows the list at once and rescans in the background. No-Intro / Redump-style folder names map to systems; optional
  box art from libretro-thumbnails.
- **Battery saves** are written when they change and when the game closes. A **save sync folder** mirrors saves and states both
  ways with a folder you pick, such as a cloud drive (`Sync/`).
- **BIOS management**: each system that can use firmware has Auto / Built-in / Original. The built-in replacements are
  listed in the [index](index.md#platforms-and-variants), and the identity of the BIOS in use travels with states, movies
  and netplay.
- **NSF / NSFe player**: NES music files play in a player with a track list, per-channel mutes and meters, an oscilloscope, WAV
  export, and background playback with a media notification on Android (`Nsf/`).
- **Plugins** add platforms ([SDK guide](sdk.md)).

## Android specifics

- Built as one APK (arm64, x64, arm; API 24+). It is trimmed and compiled ahead of time, so plugins are compiled in, not loaded.
- Storage through the Storage Access Framework; battery saves in the app's private files; recordings go to
  `Movies/BeamRacer` through MediaStore.
- A slide-out menu ("Pit stop") in the Night Drive theme; touch controls per console layout; gamepad hotkeys (L1 rewind,
  R1 fast-forward, the Mode button opens the menu; L2 / R2 rewind and fast-forward on consoles without L / R).
- Refresh-rate matching (Surface.setFrameRate on Android 11+, display modes on 6-10) and Choreographer vsync pacing.
- Google TV / Android TV from the same APK: a home-screen banner, the remote (Back opens the menu, the D-pad moves a cyan
  focus ring through every screen or plays as player 1), touch controls off, landscape, overscan-safe margins and larger
  text ([manual](manual/tv.md)).
- A store build compiles out receiving game files over netplay (`-p:NetplayRomReceive=false`).

## Look and feel

One theme source (`src/NesCore/Branding/Theme.cs`, "Night Drive") serves both apps and this site's HTML build. Its text and
control colours are checked against WCAG 2.2 AA contrast by `NesTest frontendtest`. Every standard control (buttons, tabs,
text boxes, text areas, sliders, drop-downs, check boxes, up-downs, list headers) takes its height, outline, focus ring and
state colours from one set of control tokens (`src/NesCore/Branding/ControlTokens.cs`), also checked by `frontendtest`; on the
desktop the selftest fails on a window with a control left in Windows' own look, and labels are centred on the control beside
them. Android controls are at least 48 dp high.
