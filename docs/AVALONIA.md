# The cross-platform desktop app (Avalonia, preview)

`src/BeamRacer.Avalonia` is the start of a desktop app that runs on Linux and macOS as well as Windows. It is a **preview**.
The Windows app (`src/NesEmu`, WinForms + Direct3D 11, `BeamRacer.exe`) stays the shipping Windows app until the
cross-platform one reaches parity. Both desktop apps run the same emulation host (`src/BeamRacer.Host`), so a game behaves the
same in both. The windows, the presentation and the devices differ.

## Status

| | Windows (win-x64) | Linux (linux-x64) | macOS (osx-arm64) |
|---|---|---|---|
| Builds and publishes with 0 warnings | yes | yes | yes |
| Headless `--selftest` | passes | not run: WSL is not installed on the build machine (unverified) | not run: no Mac (unverified) |
| Window, menus, picture, keys | built; never run interactively by the agents (unverified) | unverified | unverified |
| Sound and controllers (SDL 3) | SDL's dummy sound driver in the selftest; real devices unverified | unverified | unverified |

The selftest on Windows (`--selftest` with `--also`) covers the NES (nestest, Super Mario Bros.), Game Boy, Mega Drive,
Sega CD (a `.chd` disc on the built-in BIOS), PC Engine, Super NES, Game Boy Advance, the Atari 800XL (`hello8.xex`, the
NesTest fixture) and the Atari 2600 (the built-in plugin). The other cores load through the same host
code as in the Windows app, but this app has not run them yet (unverified).

## How it is put together

```
BeamRacer.exe (src/NesEmu, Windows)           BeamRacer.Avalonia (src/BeamRacer.Avalonia, any OS)
  WinForms windows, WASAPI, XInput,             Avalonia windows, SDL 3 sound and controllers;
  Raw Input HID, Media Foundation               the picture: Direct3D 11 on Windows, Skia elsewhere
  WindowsPlatform : IHostPlatform               AvaloniaPlatform : IHostPlatform
                 \                             /
                  src/BeamRacer.D3D (Windows: the Direct3D 11 game view, HDR output, the OpenXR headset view)
                 \                             /
                  src/BeamRacer.Host (no WinForms, no OS calls except guarded Windows timing):
                  EmulatorHost (emulation thread, pacing, every feature), Input / InputMap / tilt / pad model,
                  Settings, plugin loader, HostStartup (firmware choices, plugin loading at start-up)
                                       |
                  src/NesCore + the cores + BeamRacer.Sdk
```

`IHostPlatform` (`src/BeamRacer.Host/IHostPlatform.cs`) is what a desktop app gives the host:

| Member | Windows app | Cross-platform app |
|---|---|---|
| `Keys` (key state by Windows virtual-key code), `AppActive`, `PositionalKeys` (keys by USB HID usage, for computer keyboards) | `GetAsyncKeyState`, the foreground window, Raw Input keyboard (`HidKeyboard`) | `Platform/KeyState.cs`, fed by the window's key events. `Platform/AvaloniaKeys.cs` maps Avalonia's physical keys to HID usages and to the US-layout virtual keys that the bindings use. All keys are released when the window loses focus. |
| `CursorPosition` | `GetCursorPos` (mouse tilt) | `Platform/KeyState.cs`: the pointer's last place over the game view, in device pixels |
| `Pads` (`IPadBackend`: devices, poll, player lights, rumble) | `InputDevices` (XInput, Raw Input HID, DualSense / DualShock 4 reports) | `Platform/SdlPads.cs` (SDL 3 gamepads: buttons, sticks, triggers, rumble, light bar colours) |
| `OpenAudio` (`IHostAudio`) | `AudioOutput` (WASAPI, waveOut) | `Platform/SdlAudio.cs` (an SDL 3 audio stream, float stereo, 50 ms target) |
| `CreateCamera` (`IHostCamera`, Pocket Camera) | Media Foundation (`MfCamera`) | Windows: the same `MfCamera` (in `src/BeamRacer.Host/Video`); Linux and macOS: `NoCamera` (picture file or test pattern) |
| `CreateVideoWriter` (MP4 recording) | Media Foundation (`MfVideoWriter`) | Windows: the same `MfVideoWriter` (moved to `src/BeamRacer.Host/Video`); Linux and macOS: not supported (throws `NotSupportedException`, the menu says why) |
| `CompositorRefresh` (vsync-locked pacing) | DWM (`DisplayTiming.DwmVBlank`) | none (the presenter below waits on the monitor's vblank instead) |
| `IFramePresenter` (the vsync lock) | the Direct3D 11 swap chain | Windows: the same Direct3D 11 swap chain (`Platform/D3DView.cs`) while the Direct3D 11 game view draws; with Skia, `VBlankPresenter` (gdi32 `D3DKMTWaitForVerticalBlankEvent` on the window's monitor, `DisplayTiming` now in the host), only while Sync is "lock to display refresh"; Linux and macOS: none |

The app's own parts:

- `AppSession`: the settings (the same `settings.json` as the Windows app: on Windows both apps share `%APPDATA%\BeamRacer`),
  firmware choices, plugins and the host, with the settings applied to the host.
- `AppCommands`: every command for the menus and the hotkeys (open, close, states, pause, speed, screenshot...), with no
  window types, so the selftest drives the same code. `IAppUi` is what a command needs from the window.
- `MenuNode` / `AppMenus`: the menus as data. A system-specific item carries the systems it is for, and `SystemScope.Shows`
  hides it while another system runs, the same rule as the Windows and Android menus. `MenuBuilder` turns the nodes into
  Avalonia menu items.
- The Direct3D 11 game view (Windows; Settings > Video output > Direct3D 11 game view, on by default): `Platform/D3DSurface.cs`
  is an Avalonia `NativeControlHost` holding a Win32 child window (`Platform/SurfaceWindow.cs`) over `GameView`;
  `Platform/D3DView.cs` draws into it with the Windows app's code from `src/BeamRacer.D3D`: `D3DRenderer` (flip-model swap
  chain, frame-latency waitable, the shared HLSL filter programs, the HDR pass), `GpuFrameBuilder` (the picture, the signal
  stage, the TV frame, the slowdown mark, the Lua overlay and the input display, as the Windows app's view builds them) and
  `HdrMonitor` (the monitor's HDR state and the output mode). It is the host's `IFramePresenter`, so the emulation thread
  presents each frame and, with Sync: lock to display refresh, waits on the swap chain, as in the Windows app. A native window
  hides whatever Avalonia draws beneath it (airspace), so everything over the picture is drawn by Direct3D; the HUD lines are
  drawn as Avalonia text into an image (`GameView.HudImage`) that Direct3D blends at the top left. The window answers the
  mouse's hit test with "transparent" (and so does the native control host's holder window between it and the Avalonia
  window), so the pointer reaches `GameView` as over the Skia picture, and it never takes the keyboard focus. Skia draws
  instead on Linux and macOS, with the setting off, on the headless platform (no native windows) and when Direct3D fails to
  start or loses its device (the status line says why; turning the setting off and on tries again).
- `PictureComposer`: the CPU picture path of the Windows app's `DisplayControl` (the frame and HD pictures under `FrontLock`,
  `FrameFilter.Apply` for the filters, `DisplayGeometry` for the destination rectangle). `GameView` copies the result into a
  `WriteableBitmap`, and Avalonia (Skia) scales it with nearest or smooth sampling.
- `LibraryWindow`: the library from `NesCore.Library` (`RomIndex`, `ScanCache`): the cached list at once, then a background
  rescan, with the cache saved in the data folder. Filter by title or system; Enter or a double click plays.
- `HelpWindow`: Help > BeamRacer help (F1): the built-in help (`NesCore.Help` reads the pages that `src/Help.props` embeds in
  `BeamRacer.Host`): the contents tree, search, Back and Forward (Alt+Left, Alt+Right, the mouse's side buttons), the page
  drawn as Avalonia text, tables, code and pictures, and Tab / Shift+Tab through the links with Enter to follow one.
  `ContextHelp` gives F1 its page from the shared map in `NesCore.Help.HelpTopics` (the Library window opens the
  cross-platform section, the main window the start of the manual).
- `SelfTest`: the headless check (below).

## Libraries

| Library | Used for | Licence |
|---|---|---|
| Avalonia 11.3.24 (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`) | windows, menus, dialogs, drawing (Skia) | MIT |
| SkiaSharp, HarfBuzzSharp, MicroCom.Runtime, Tmds.DBus.Protocol (with Avalonia) | drawing, text, the native interop, the Linux desktop bus | MIT (the native Skia and HarfBuzz under BSD 3-Clause and "Old MIT", with their own notices) |
| Vortice.Direct3D11, Vortice.DXGI, Vortice.D3DCompiler 3.8.3 (through `src/BeamRacer.D3D`) | the Direct3D 11 game view on Windows, as in the Windows app | MIT |
| Khronos OpenXR loader 1.1.65 (`openxr_loader.dll`, Windows builds) | View > VR headset | Apache-2.0 OR MIT (used under MIT) |
| ppy.SDL3-CS 2026.1217.0 | C# bindings for SDL 3, with SDL's native libraries for each runtime | MIT |
| SDL 3.5.0 (`SDL3.dll`, `libSDL3.so`, `libSDL3.dylib`) | sound output, gamepads | zlib |

All are listed in `THIRD-PARTY-NOTICES.txt`.

How the sound backend was chosen:

| Option | Sound | Gamepads | Licence | Notes |
|---|---|---|---|---|
| **SDL 3** (chosen) | yes (WASAPI, PulseAudio / PipeWire / ALSA, Core Audio) | yes, with a controller database, rumble, LEDs, motion sensors and DualSense effects | zlib | One library for both. ppy.SDL3-CS carries the native libraries for win-x64, linux-x64 and osx-arm64 (and more). |
| SDL 2 | yes | yes | zlib | Older API; SDL 3 replaces it. |
| OpenAL Soft (through Silk.NET) | yes | no | LGPL-2.1 (OpenAL Soft); Silk.NET MIT | LGPL needs dynamic linking and notices; a second library would be needed for gamepads. |
| miniaudio | yes | no | public domain or MIT-0 | No maintained .NET package with native libraries for all three systems; no gamepads. |

## Parity checklist

Legend: **done** (in the app, selftest-checked where it says so), **built** (in the app, not checked by the selftest:
unverified until someone runs it), **shared** (works through the shared host with no app code), **no** (not yet).

### Games and systems

| Feature | Status |
|---|---|
| Open a game from a file dialog (file types from the registered platforms: every system, plugins, .chd and the other CD images, .zip) | built (the selftest checks the type list) |
| Open a raw Atari computer cartridge (.rom / .bin) | built (File > Open an Atari computer cartridge...) |
| Open a game from the command line (`BeamRacer.Avalonia game.nes`) | built |
| Library: scan, cache, filter, play | done (selftest on a folder of its own: the scan, search, sort, Enter / double click; the scan and cache code is the shared library code, tested by `libtest`) |
| Library: games with their versions (one row per game, Right / Left, a default per game, View > Group versions of a game, preferred regions) | done (selftest: five versions of the selftest game: the rows and counts, Right / Left, the versions' order, a default, a version played, grouping off; the grouping is the shared `NesCore.Library.GameGroups`, tested by `libtest`) |
| Library: box art, favourites, systems sidebar, firmware box, patches | done (selftest: the Systems view's tiles with a firmware-only system, the system filter, the BIOS / firmware section, region and mapper filters, Favourites / Recent / All and folder views, Ctrl+1 to Ctrl+9, Ctrl+D, Esc, sortable columns, the preview from a screenshot, the right-click menu, a patched game's own entry, every tooltip; the box art download is the shared `BoxArtCache`, unverified here: the selftest never goes online) |
| Recent files menu | done (File > Recent games, a patched game by its name, Clear the list; a missing game warns and leaves the list; selftest) |
| Every built-in core | shared; selftest-checked: NES, Game Boy, Mega Drive, PC Engine, Super NES, Game Boy Advance |
| Plugin platforms (built-in Atari plugin, plugin DLLs) | shared; the selftest checks that the Atari platforms are registered and runs the Atari 2600. The Plugins window (Settings > Plugins; the shared `PluginsModel`, which the Windows app's window uses too) lists them and switches one on or off from the next start, asking first; there is still no trust question at start, so a new plugin DLL loads only once it is switched on there. The plugin platforms' commands are in Emulation > Platforms; their settings window is the Windows app's only. |
| Firmware (BIOS) and model / region choices | done: the system pages and the Firmware page of the Settings window, made of the shared `SystemMenusModel`'s items (BIOS modes and Set … files for FDS, GBA, Sufami Turbo / BS-X, Pokémon Mini, 32X, Sega CD; Game Boy model and boot ROMs; console revisions and regions; Commodore, MSX and FM Towns ROMs), applied at start by `SystemMenusModel.ApplySettings` (selftest: the scoping, the FDS BIOS choice). A game whose BIOS is set to "original only" and missing still only warns (the Windows app asks for the file) |
| Atari 400/800/XL/XE: model, video standard, operating system | built (Emulation > Atari computers, shown only while one runs); choosing the original ROM files is not in this app yet (a path set in the Windows app applies) |
| Close game (auto state, teardown order) | done (selftest) |
| Exit auto state ("on close"), File > Auto states (the list) and Settings > Saves and states (Save a state when the game closes, Resume when a game opens, Autosave every) | done (selftest: the on-close state listed, the resume question asked, Always loads it) |
| Multi-disc, FDS sides, Sega CD / FM Towns media menus | done: the Media menu (shown while the game has drives or FDS sides) lists every drive of the running core's `MediaBay` (disk drives, tape decks, CD drives, a multi-disc game's other discs: insert, Next disk, sides, Eject, Write protect, Revert) and, first, the Famicom Disk System's sides, which the Windows app has in its NES Disk menu. Both apps build them from the shared `NesEmu.MediaMenuModel`. Selftest: a two-disc Sega CD game made of the test disc, the second disc chosen and in the drive, the menu hidden for a cartridge |
| NSF player view | done (`NsfPlayerPanel` shows instead of the picture: header, track list, channel switches with level meters, the scrub bar with the level outline, clip marks, A–B and its right-click menu, transport, repeat, the clip light, Export WAV and Export clip; the lines, tips and actions are `NesEmu.NsfPlayerModel`, which the Windows app's view now uses too; no Audio viewer button until the audio viewer is ported. Selftest: a generated NSFe opens, header, 3 tracks and 6 channels, Next, a channel muted in the APU, A–B, a seek from the bar, Add to playlist, a shot, the picture back after a game) |
| Music player view (GBS, VGM, SPC, SID, HES, KSS, SAP, GSF, playlists) | done (`MusicPlayerPanel` shows instead of the picture; the list, its editing, Edit track, open and save a list, WAV export, seek and transport are `NesEmu.MusicPlayerModel`, which the Windows app's view now uses too; selftest: a generated SAP playlist plays, Next, a track edited, the list saved, a shot, the picture back after a game) |
| Add to playlist (NSF player) | done (the button beside the scrub bar; `NsfPlayerModel.AddToPlaylist`, the selftest reads the line back) |

### Picture

| Feature | Status |
|---|---|
| CPU path: Nearest, Smooth, Sharp bilinear, Scanlines, CRT, under any video signal (View > Video signal: RGB, S-Video, composite, RF) | done (selftest: every filter composes a picture that is not blank; composite under scanlines for every console) |
| Integer scaling, aspect modes | built (menu); the geometry is the shared `DisplayGeometry` |
| Crop, rotation, Game Boy palette | done (Settings > Video; the Game Boy colours also on Settings > Game Boy) |
| Settings window (every setting in one window: the page list with a search, the pages drawn from the shared `SettingsModel` rows, live changes, OK / Cancel / Reset this page, "Restarts the game." rows applied on OK, greyed rows with their reason, not modal; replaces the Display settings dialog) | done (`SettingsWindow.cs`, `SettingsApp.cs`; File > Settings… (Ctrl+,), Emulation > "system" settings…, View > Picture settings… (the "(moved to Settings > …)" entries went in the menu cleanup). Selftest: every page opens with every row drawn and its help topic, one row per page changed through its control and Cancel puts all back (the host's strict mode too), a restart row waits for OK, a greyed row's reason, the search, Reset this page, the crop presets and tint, Esc, OK keeps, no moved entry or removed path is left in the menus and each removed path's page opens and its search finds it, one non-modal window from the main window, Ctrl+, , shots and tips) |
| HD packs | done: View > HD pack (NES): Use HD pack, Load HD pack for this game…, Forget chosen pack, the active pack's line, Open HdPacks folder, on the shared `HdPackModel` the Windows app's menu now uses too (selftest: a scale-2 pack written by the test attaches through Load HD pack… and draws 512x480 frames, the line names it, Use off detaches it, Forget drops the choice) |
| Slowdown indicator | built |
| Direct3D 11 game view (Windows): the Windows app's renderer and shaders | built (Settings > Video output > Direct3D 11 game view, on by default): the same `D3DRenderer`, filter programs and frame builder as the Windows app (`src/BeamRacer.D3D`). Selftest: the view made on a window that is never shown, every filter program and the composite signal drawn off screen with the running game (a handful of frames, never presented), a shader switch changes the picture, the TV frame, the input display and the HUD drawn by Direct3D, no window gives the reason and Skia draws, a failure goes back to Skia and the setting tries again. On a real window and monitor (presenting, resizing, fullscreen, the mouse over it): unverified (the app is never run interactively here) |
| GPU shaders through Skia (Linux, macOS; Windows with the Direct3D view off) | built, a preview (Settings > Video output > Renderer > GPU): the Windows app's filter programs as Skia SkSL runtime effects from the same shader body (`ShaderSources.Sksl`), drawn where Skia has a GPU; without one (software rendering) the CPU filters draw. The selftest checks that every program compiles as SkSL and that the view falls back to the CPU picture; running the shaders on a GPU is unverified (the headless selftest has no GPU and the app is never run interactively here). TV frames (View > TV frame, with the handhelds' frames) are drawn in every path (selftest) |
| HDR output | built on Windows with the Direct3D view: the Windows app's scRGB FP16 swap chain and HDR pass (`HdrOutput`, `HdrMonitor`), Settings > Video output > HDR displays, HDR brightness, HDR status. Selftest: "always 8-bit SDR" leaves the swap chain 8-bit and the status line says what goes out. On an HDR monitor: unverified. Skia draws SDR |
| On-screen messages, input display | done: the HUD (FPS, frame and lag counters, re-record count, movie mode, achievement lines) is the shared `HudText` both apps draw; the input display (text or diagram, corner, size, opacity, players) is the shared `InputDisplayRenderer` overlay; View > On-screen display and its hotkeys (selftest: the lines, both looks, the hotkeys on and off, a shot) |
| Lua overlays | yes (GameView.DrawScriptOverlay) |
| VR (OpenXR) | built on Windows: View > VR headset and Recenter VR view, Settings > VR > VR settings, on the Windows app's `VrSession` and `OpenXrRuntime` (moved to `src/BeamRacer.D3D/Vr`; a Direct3D 11 device of their own on the runtime's adapter, as XR_KHR_D3D11_enable asks) and the shared `VrSettingsModel`. Selftest: the items (off without a session), the VR settings window keeps its values; the session machine is `NesTest vrtest`'s. A headset session: unverified (never started here: no runtime is run by a test). Linux and macOS: the items say Windows only |

### Sound

| Feature | Status |
|---|---|
| Sound output | done (selftest: SDL stream open, the frames reach it; at least one game is heard; a silent NES test ROM such as nestest counts when a pulse tone started on its APU reaches the device) |
| Stereo / mono, pitch correction, the shared audio chain | done: Emulation > Sound > Stereo / Mono, as the Windows app; pitch correction and the audio chain are shared host code |
| Device choice, latency setting, sound dialog | not applicable: the Windows app has none either (both play on the system's default device; the latency follows the host's pacing) |

### Input

| Feature | Status |
|---|---|
| Keyboard bindings (the shared `InputMap`) | built |
| Computer keyboards by key position (Family BASIC, C64, MSX, FM Towns) | built (HID usages from physical keys) |
| Hotkeys | done: every hotkey of the shared `Hotkey` list, with Fullscreen, Frame rewind (held: repeats), Keyboard capture, Paste text, the Family BASIC keyboard key (selftest: Fullscreen, capture refused without a keyboard) |
| Controller hotkeys | built (polled by the window's timer, as in the Windows app) |
| SDL gamepads: buttons, sticks, rumble, light bars | built |
| DualSense / DualShock 4 extras (motion tilt, light bar, touchpad click; the Windows app has no adaptive trigger effects either) | done: SDL's gamepad sensors are switched on for a pad with an accelerometer and gyro and read into the shared `PadMotion` each poll, so Game Boy tilt cartridges follow player 1's pad (Emulation > Game Boy: camera and tilt > motion sensor, Set controller level); light bars in the player colour and the touchpad click as a button were already there. A test run never switches a real pad's sensors on; the motion path is unverified on a real pad (none here) |
| Mouse buttons | built |
| Light guns, mouse aim, paddles, mouse tilt | done: the shared `PointerDevices` (BeamRacer.Host) drives the Zapper, the Master System Light Phaser, the Arkanoid paddle and the scripts' mouse in both apps; Input > Port 1 / Port 2 / Expansion port / Four Score / Auto-select devices / Turbo rate (the shared `InputSetup`); mouse tilt reads the pointer's place (selftest: Zapper aim and off-screen shot, paddle travel, the turbo hotkey, the pointer's place) |
| Controllers dialog (rebinding) | done: Input > Controllers, buttons & hotkeys, the Players, Buttons (with the controller diagram) and Hotkeys tabs over the shared `ControllersEditor` that the Windows app's dialog now uses too; keys from the window's own key events, SDL pads polled, the shared `CaptureTracker` (selftest: the three tabs shot, 217 tooltips, a key and a hotkey with Ctrl captured, Esc and Delete, a capture from the diagram, a conflict, swapping players, OK in effect and saved). The Keyboard tab (while a computer runs: Family BASIC, C64, MSX, FM Towns and the others with a keyboard) is done: `KeyboardBindingView` draws the machine's keys over the shared `NesEmu.KeyboardBindingEditor`, which the Windows app's KeyboardBindingControl now uses too; OK saves the map per system and the host reads it (before this, the app never handed the host the saved maps, so maps made in the Windows app did not apply here). Selftest: no tab without a keyboard, the C64 keyboard, a key bound by position from the window's key event and taken from the key that had it, Esc, Clear and Default, Reset all, a shot and tips |

### Time

| Feature | Status |
|---|---|
| Save states, ten slots | done (selftest: save, 60 frames, load, the same 60 frames give the same picture) |
| Load the auto state | built |
| Pause, frame advance, reset, power cycle | done (selftest uses pause and frame advance) |
| Fast forward (hold and toggle), slow motion, speed | built |
| Rewind (hold the key) | built (the rewind itself is shared host code) |
| Rewind settings: speed, history length, save states that keep the history; shoulder-button roles | built (Settings > Speed and rewind, and Saves and states; the shoulder roles on the Controllers window's Hotkeys tab. The history's memory line of the old Rewind settings submenu is not in the window: the model has no information rows) |
| Run-ahead, reduce slowdown, 50 Hz at 60 Hz, fast-forward speed, frameskip, pitch correction | done: Settings > Speed and rewind (Run-ahead, Fast-forward speed, Frameskip, Run 50 Hz games at 60 Hz) and Sound (Pitch-corrected audio) (selftest); reduce slowdown is the NES enhancement Overclock CPU |
| Enhancements of the other consoles (sprite limit, overclock, colour correction; docs/site/manual/enhancements.md) | built (Emulation > *system*: enhancements, one submenu per family, shown for its systems; the same `Settings.Enhancements` as the Windows app; the host applies them, `EnhancementGate`) |
| Layer switches (View > Layers; docs/site/manual/display.md#layers) | built (View > Layers: a check item per layer of the running system, In front, the priority options, Reset all and the running system's sprite limit, which left the Emulation menu; the same `LayerSettings` on the shared host; greyed out with the reason in netplay, movies and hardcore mode) |
| Vsync-locked pacing | built on Windows with the Direct3D view: the host presents every frame to the swap chain and, with Settings > Video output > Sync: lock to display refresh, waits on its frame-latency object, with VRR pacing and tearing presents as in the Windows app (selftest: the presenter is on only while the view shows). With Skia: "lock to display refresh" hands the host `VBlankPresenter`, so speed and sound lock to the monitor's vblank while the compositor still draws the frame (selftest: the choices, the clock handed over and taken back, no waits without a native window). On a real display both are unverified (no display tests); Linux and macOS have no clock |

### Everything else

| Feature | Status |
|---|---|
| Screenshots (PNG) | built |
| Built-in help (contents, search, pages, Back and Forward, links by keyboard, F1 context help) | done: the selftest opens the window headless (Avalonia.Headless with Skia), checks the search box's hint contrast, the context targets, Back, Forward, Alt+Left and Alt+Right, Tab between links and Enter on one, and F1 in the Library, and saves screenshots |
| Video recording | done on Windows: File > Record video (and its hotkey), Render movie to video (progress window), the video options (Settings > Recording), Open videos folder, the REC field; the Media Foundation writer and reader moved to `src/BeamRacer.Host/Video` and the texts to `EmulatorHost.Video.cs` for both apps. Selftest: a 2 s recording read back (size, rate, sound, every picture) and a movie rendered through the menu command and read back. Linux and macOS: no encoder yet (the items say so; see below) |
| Movies, TAS editor | movies done: File > Movie (record from power on or from now, play .nesmov / FCEUX .fm2 / BizHawk .bk2, play from start, stop, read-only, export as .fm2; the play-from-start and read-only hotkeys), the loader shared with the Windows app (`MovieFiles`); selftest records, stops, plays from the start, exports .fm2 and plays it back. The TAS editor: Tools > TAS editor and its hotkey (`TasEditorWindow`, `PianoRollView`), on the project shared with the Windows app (`NesEmu.TasProject`: new, open, save, export .fm2 / .bk2, autosave, markers, branches, the status lines and texts; `EmulatorHost.Bk2Bytes`). Selftest: a project opens, a painted stroke is one undo step, the demo's marker and branch, copy and paste, save, open and export read back, a shot and tips, closing ends the project. .bk2 export from File > Movie is not in this app (the TAS editor exports it) |
| Netplay | done: the Netplay menu (host, join, disconnect, session speed, statistics; sending games and the No-Intro DAT names are in the Settings window) and the Host / Join and statistics windows, on a model shared with the Windows app (`NetplayDialog`, `NetplayJoinProvider`). Selftest: the windows shot with their tips, the speed box's refusals, and a real loopback session (this app hosts, a second host in the process joins with its game found in its recent files), the statistics, session speed 125% on both sides, disconnect. Between two computers, and with the Windows app: unverified |
| RetroAchievements | done: Tools > RetroAchievements (user line, log in / out, switch user, profile and game pages, hardcore mode asked as in the Windows app) and the Achievements & leaderboards window (picture, badges, game line, rows that open their pages), texts shared with the Windows app (`AchievementTexts`); popups in the game window. Selftest against the shared in-process stand-in server (`RaStandIn`, also the Windows app's): login, token kept, set fetched, popup, the window's lines, badges, links, hardcore on and off, logout, shots. No Windows notifications or unlock sound (Windows app only) |
| Lua scripting | done: Tools > Lua Script Window… (Ctrl+L): the editor above the console, New / Open / Save / Save as, Save & Run (F5), Stop (Shift+F5), Restart, the recent scripts, auto-reload, overlay in screenshots, the error's line selected; canvases (gui.createcanvas) open in windows of their own; a script's break opens the debugger. The files, the watcher and the error line are the shared `NesEmu.LuaScriptModel`, which the Windows app's LuaForm now uses too. The editor is AvaloniaEdit (MIT) with line numbers, coloured by the shared lexer `NesCore.Scripting.LuaSyntax` (the one `NesTest luatest` checks) in the Windows app's colours; line and column shown. Run a Lua script…, Restart and Stop stay in the Tools menu. Selftest: a canvas script runs and its canvas window draws, an error on line 6 selects line 6 and closes the canvas, untitled text runs, Save keeps CR LF, the lexer colours keywords, API names, strings, numbers and comments, an outside change reloads and restarts |
| Memory viewer, pattern tables & sprites, nametable (background) viewer | done (Debug menu; `MemoryWindow`, `TilesWindow`, `LayersViewerWindow` read the shared `NesCore.Inspect` interfaces; texts in `NesEmu.ViewerTexts`; selftest: a RAM byte edited by typed hex digits, the tiles, palettes and 64 sprites, the four nametables, hovers, shots, tips) |
| RAM search | done (Tools > RAM search; the search, address list and texts are `NesEmu.RamSearchModel`, which the Windows app's window now uses too; selftest: first and next scan, a value typed, a frozen row held, a bad address refused) |
| Cheats | done (Tools > Cheats, NES; `NesEmu.CheatEditing` for both apps; the paste box and the cheat database; selftest: a bad code refused, a RAM code that holds its byte, ticked off and removed) |
| Debugger, code/data logger, CPU / PPU status, audio viewer | done: Debug > Debugger… (Ctrl+D): the NES debugger (disassembly with labels and a breakpoint margin, registers and flags you can edit, stack, beam, breakpoints and watches with conditions, NMI / IRQ / BRK breaks, step into / over / out, run to cursor, scanline and frame steps, trace log, symbols) and, for every other system with a `NesCore.Inspect.Cpu.ICpuDebugger`, the processor debugger on the shared `CpuDebugView` / `CpuDebugOwner` (as Android); Code/Data Logger…, CPU / PPU Status and the Audio viewer (mute, solo, scopes) for every `ISoundInspector` core. Texts, tips and the status, stack and CDL map are the shared `NesEmu.DebugToolsModel`, used by the Windows app's forms too. Selftest: break, step, frame, a breakpoint added, ticked and removed, a register set, a trace written (NES and Game Boy), the CDL map, the status text, Solo |
| Chip Studio (Tools) and Chip Debugger (Debug) | done: Tools > Chip Studio… (the tracker: several chips at once, the pattern grid with the piano keys, order list, instruments and their settings, envelope / arpeggio / wave, mixer, New song per chip, Open, Save, Import MIDI, Export WAV / VGM / NSF / chip logs, F5 / F6 / F8) and Debug > Chip Debugger (registers, the last writes, capture, loop with mute / solo / scopes, save as chip log or VGM, open a log or VGM). The editing is `MusicCore.Studio`; texts, file formats and the MIDI transcoding are the shared `NesEmu.ChipToolsModel`, and `StudioAudio` moved to the host, so both apps use them. The studio and the loop play through a sound output of their own (SDL; none in a test run, so their sound is unverified outside Windows). Selftest: a capture on the NES and the Game Boy, Solo, the scopes, a chip log saved and opened, a two-chip song rendered, a note entered and cleared, an order entry and a chip added, a setting typed, save and open, the WAV export, the MIDI import |
| Strict hardware mode and the profiler | done: Debug > IDE debug server, GDB server, Strict hardware mode and Strict hardware warnings & profiler…, with the servers and strict mode the settings ask for started at start-up. The toggles, texts and the window's text are the shared `NesEmu.IdeToolsModel`, used by the Windows app too. The servers are not started by the selftest (no port is opened in a test run), so they are unverified here. Selftest: the items, strict mode on with its setting, the warnings shown, the profiler's report, off again |
| Battery saves: export, import, saves folder; the save sync folder (Sync folder…, Sync now, Stop syncing, a sync before a game loads, after a state is saved and at exit) | done: File > Battery Save and Settings > Saves and states (the sync folder, Sync now, Stop syncing) on the shared `BatterySyncModel`, which the Windows app's menu and sync now use too (selftest: Export greyed out with the reason, the own save folder refused, the folder synced at once, a saved state copied to it, Stop syncing) |
| Patches (IPS / BPS / UPS) | done (File > Patch: apply, open a game with a patch, remove, the remembered patches of the game, the battery-save copy question, a patch dropped on the window; selftest opens a game with an IPS patch and removes it) |
| Pocket Camera, Game Boy sensors | done: Emulation > Game Boy: camera and tilt (Camera: webcam, picture file, test pattern, webcam device, mirror, off while minimised; Tilt controls… window; the motion sensor switch; Set controller level) and the "Camera in use" status, on the shared `NesEmu.GbSensorsModel` that the Windows app's menu and Tilt dialog now use too. The webcam is the shared Media Foundation `MfCamera` on Windows (a test run gets none); Linux and macOS have no webcam yet (picture file or test pattern; the item says why). Selftest: the test pattern, a generated PNG read into the camera picture, a bad file warns, the motion switch, the Tilt window binds, Esc, Delete, OK reaching the host, a shot and tips |
| Windows toasts (Tools > RetroAchievements > Notifications) | done on Windows: `WindowsToasts` moved to the host and the routing (what becomes a toast, the game window as well while Windows holds them back, the fallback when toasts fail, the registration and its removal) to the shared `NesEmu.AchievementToasts`, used by both apps; test runs never write the registry or show a toast. Linux and macOS: popups in the game window (the menu says why; desktop notifications there later). Selftest: the submenu's three choices, Both checked when chosen, no toast in a test run, Remove says why it is off. The Unlock sound is not in this app |
| Fullscreen | done: View > Fullscreen and its hotkey (the menu shows at the top edge) |
| Computer keyboards: capture, symbolic typing, paste, Family BASIC keyboard mode and tape; autofire / autohold, frame rewind | done on the shared `KeyboardMenuModel` (the Windows app's menus use it too); selftest: the items, capture refused without a keyboard. Turning the input method off during positional capture is the Windows app's only |
| Help > Licences…, the Plugins window (Settings > Plugins) | done (selftest: both windows shot, tips) |
| Themes, translations of the "Night Drive" look | Fluent dark theme for now |

## What stays Windows-only in `src/NesEmu`

| Area | Files | Cross-platform replacement |
|---|---|---|
| Presentation | `Controls/DisplayControl*.cs` (the WinForms control; `D3DRenderer`, `GpuFrame`, `GpuFrameBuilder`, `HdrOutput` and `HdrMonitor` are in `src/BeamRacer.D3D`, which both apps use on Windows; `DisplayTiming.cs` is in the host) | Windows: the same Direct3D 11 code (`Platform/D3DView.cs`); elsewhere `GameView`'s CPU path and `GpuPicture` (the same shaders in SkSL), SDR only |
| Sound | `AudioOutput.cs` (waveOut), `WasapiOutput.cs` | `SdlAudio` |
| Controllers | `InputDevices.cs`, `InputDevices.PlayStation.cs` (XInput, Raw Input HID, DualSense / DualShock 4 reports) | `SdlPads` |
| Keyboard | `Win32Keys.cs` (`GetAsyncKeyState`), `HidKeyboard.cs` (Raw Input), `MainForm.Keyboard.cs` | `KeyState`, `AvaloniaKeys` |
| Media | none (the Media Foundation writer, reader and webcam are in `src/BeamRacer.Host/Video`, used by both apps on Windows) | Linux and macOS: no encoder or webcam yet |
| VR | none (`Vr/OpenXr*.cs`, `VrScene.cs`, `VrSession.cs` are in `src/BeamRacer.D3D/Vr`; both apps use them on Windows) | Linux and macOS: none (OpenXR here runs on Direct3D 11) |
| Notifications | none (`WindowsToasts.cs` moved to the host; both apps use it on Windows) | Linux and macOS: the game window |
| Look | `Theme.cs` (embedded fonts, dark title bar), `BeamToolStripRenderer.cs`, `DpiUi.cs` | Avalonia styles |
| Windows and dialogs | `MainForm*.cs`, `LibraryForm*.cs`, `ControllersForm.cs`, every `*Form.cs` and the viewers | Avalonia windows, one at a time |
| Interop in editors | `Controls/LuaEditor.cs`, `LibraryForm.cs` (shell calls) | Avalonia controls |

Already shared (no change needed): everything in `src/NesCore` (cores, states, movies, netplay, RetroAchievements, Lua,
library, filters and geometry, video composer, PNG writer, audio chain), and now `src/BeamRacer.Host`.

## Shaders

The Windows app draws the frame through HLSL pixel shaders in Direct3D 11, Android through GLSL ES in OpenGL ES 3; both come
from one body (`src/NesCore/Display/Shaders/filters.fxh`) and a prelude per language. The cross-platform app adds a third
prelude, `prelude.sksl`, for Skia's runtime effects (SkSL): Avalonia draws with Skia, on OpenGL, Vulkan, Metal or Direct3D
(through ANGLE), and a custom draw operation (`ICustomDrawOperation` with `ISkiaSharpApiLeaseFeature`, `GpuPicture.cs`) runs
the program over the destination rectangle in device pixels. SkSL has no preprocessor, so `ShaderPreprocessor` expands the
body's `#define` and `#if` first; SkSL also takes no `int2` parameter and returns no struct, so the body keeps to that
(the CRT rows and weights come back through `out` parameters; the Windows app's GPU shots are unchanged by it).

SkiaSharp 2.88 cannot run a runtime effect on Skia's CPU backend (the process stops with an illegal instruction, even for an
empty effect), so the shaders run only where the lease has a GPU context; otherwise the view draws the CPU filters. The
signal stage (composite, S-Video, RF) stays on the CPU, as in the Windows app. Running the shaders on a GPU is unverified.

## Building

The .NET 11 SDK is needed. From the repository root:

    dotnet build src/BeamRacer.Avalonia -c Release
    dotnet publish src/BeamRacer.Avalonia -c Release -r win-x64 --self-contained true -o out/win-x64
    dotnet publish src/BeamRacer.Avalonia -c Release -r linux-x64 --self-contained true -o out/linux-x64
    dotnet publish src/BeamRacer.Avalonia -c Release -r osx-arm64 --self-contained true -o out/osx-arm64

Each publish is about 115-125 MB and carries the .NET runtime, so no .NET install is needed to run it. The app is
`BeamRacer.Avalonia.exe` on Windows and `BeamRacer.Avalonia` on Linux and macOS. macOS needs an app bundle and signing before it
can be handed to other people; neither is set up yet. On Linux, SDL needs the usual desktop sound server (PipeWire or
PulseAudio) and Avalonia needs X11 (unverified: not run on Linux yet).

The data folder is the same as the Windows app's: `%APPDATA%\BeamRacer` on Windows, and .NET's application data folder
elsewhere (`~/.config/BeamRacer` on Linux; unverified on macOS). `portable.txt` next to the app works as in the Windows app.

## The headless selftest

    BeamRacer.Avalonia --selftest <game> --out <folder> [--also <game>]...

It opens no window and needs no display, so it can run on a build machine. It uses a throwaway settings folder and SDL's
silent "dummy" sound driver. For each game it:

1. opens the game and runs 300 frames at full speed (and on, up to 1800 frames, while the picture is still black: a disc
   booting);
2. checks that the sound reaches the device (and, once over all the games, that some game is heard: a silent NES test ROM gets a pulse tone started on its APU, which must reach the device);
3. checks that the menus show exactly that system's items (and, once, that the Open game file types include every system,
   `.chd` and the Atari computers' files);
4. draws the picture through every CPU filter and checks it is not blank, saving a PNG to the out folder;
5. saves a state, runs 60 frames, loads the state, runs the same 60 frames and checks that the pictures match;
6. closes the game and checks the menus show every item again.

It prints one `selftest: ok` / `selftest: FAIL` line per check and ends with `selftest ok` (exit code 0) or the number of
failures (exit code 1).

## What the Windows app still has that this app lacks

The round 5 audit went through the Windows app's menus item by item, its settings dialogs and its hotkeys. What is left:

- **Screenshots through the shaders**: the Windows app's filtered screenshot is read back from its Direct3D view; this app's
  screenshots are drawn by the CPU filters, also while the Direct3D view shows the game.
- **Plugin platforms**: their settings window ("<platform> settings…") and their command shortcuts; at start there is no trust
  question, so a new plugin DLL loads only after the Plugins window (Settings > Plugins) switches it on.
- **Vs. System DIP switches**: eight switches on Settings > NES instead of the Windows app's dialog.
- **32X BIOS**: the files are picked one at a time (the file dialog here takes one file); the status line names those still missing.
- **View menu shortcuts**: Rotation, Blend alternate fields, Monitor on its side and CRT curvature are set in Settings >
  Video here; the Windows app also has them as View menu items.
- **Information lines**: the old submenus' lines that only showed something (the rewind history's memory, the NES's
  running revisions, the Super NES's slot B game, the Pokémon Mini's shake key) are not in the Settings window.
- **Help > About**: a status line here, a window in the Windows app.
- **Keyboard capture**: the Windows app turns the input method (IME) off during positional capture; this app does not.
- **Not run here**: Linux and macOS builds (they publish with 0 warnings), the Direct3D 11 view on a real window (present,
  resize, fullscreen, the mouse over it, HDR on an HDR monitor), a VR headset session, vsync lock, the TAS clipboard on Linux and macOS, pad
  motion, the webcam, the Chip Studio's sound and the IDE servers are unverified.

## Next milestones

1. Run the window on Windows, Linux and macOS by hand, then fix what that shows (focus, key repeat, menu shortcuts, HiDPI).
2. The plugin trust question at start and the plugin platforms' settings window.
3. Video recording on Linux and macOS (a choice to make: an encoder such as FFmpeg is LGPL or GPL; the platform encoders
   are VA-API / GStreamer on Linux and AVFoundation on macOS).
4. Packaging: a macOS app bundle, a Linux AppImage or Flatpak (Windows: `scripts/package-avalonia.sh`, the portable zip).

Done 2026-12-29: the Settings window over `SettingsModel` (docs/site/ux-audit.md, step 3; the parity row above);
`DisplaySettingsWindow` grew into it.

Done 2026-12-29 (was milestone 5): the Windows app's Emulation submenus (console revision, run-ahead, FDS BIOS, Game Boy,
Super NES, Game Boy Advance, Master System, Virtual Boy, 3-D glasses, Pokémon Mini, Mega Drive, PC Engine, 32X, Sega CD,
Commodore, MSX, FM Towns, Atari computers and every system's enhancements) are made by `SystemMenusModel`, which this app
already used: one copy serves both (`src/NesEmu/MainForm.SettingsMenus.cs` turns its items into menu items). The Game
Boy's camera and tilt items and the Game & Watch menu stay each app's own.
