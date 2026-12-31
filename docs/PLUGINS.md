# Platform plugins

BeamRacer runs consoles it does not ship: a **platform plugin** is a .NET assembly, built against the small public SDK in
`src/BeamRacer.Sdk`, that describes a console (its files, picture, pad, settings, BIOS, controller drawing, frame) and provides
its emulator. On Windows the plugin's DLL is dropped next to `BeamRacer.exe`; on Android it is compiled into the APK. The app
does the rest: opening files and zips, the library, save states, rewind, run-ahead, rollback netplay, movies, RAM search,
cheats by address, achievements memory, the settings window, controller bindings, the input display, filters and frames.

This document is the contract. `samples/SamplePlatform` (Glimmer, a made-up handheld) implements every part of it and is the
worked example at the end.

- [Packaging and discovery](#packaging-and-discovery) - [Versions](#versions) - [Trust](#trust) - [Failure](#failure)
- [Identity](#identity) - [Emulation](#emulation) - [Content](#content) - [Settings](#settings) - [Input](#input)
- [Display and frames](#display-and-frames) - [Library](#library) - [Netplay, movies, achievements](#netplay-movies-achievements)
- [Commands and hotkeys](#commands-and-hotkeys) - [Localisation](#localisation) - [Rules](#rules-what-a-plugin-must-not-do)
- [Android](#android) - [How the app is built around it](#how-the-app-is-built-around-it) - [Worked example](#worked-example-glimmer)

## Packaging and discovery

A plugin is one assembly (plus any dependencies of its own) that:

- targets `net11.0` (the app's runtime; no other framework is loaded),
- references `BeamRacer.Sdk` and nothing else of BeamRacer (not NesCore, not the app),
- carries `[assembly: BeamRacerPlugin(typeof(MyPlugin))]`, where `MyPlugin : IPlugin` has a public parameterless constructor,
- sets `Product`, `Company` and `Version` in its project file: the app shows them before it runs any of the plugin's code.

**Where the app looks (Windows).** At start-up, before the main window opens, BeamRacer looks at every `*.dll` in

1. the folder of `BeamRacer.exe` (`AppContext.BaseDirectory`, which is also right for the single-file build),
2. `plugins\` in that folder, and
3. each folder one level below `plugins\` (`plugins\Glimmer\Glimmer.dll`).

**Recommended:** `plugins\<Name>\<Name>.dll`, with the plugin's own dependencies next to it. Nothing else is searched (no
recursive scan, no PATH, no user folders): a plugin is something the user put there on purpose.

Each DLL is read with a PE metadata reader, without loading it: a DLL without the `BeamRacerPlugin` attribute (the app's own
native libraries, a stray file) is ignored. For a plugin the reader takes its name, company, version, the BeamRacer.Sdk version
it was built against and the SHA-256 of the file's bytes.

**Loading.** A plugin that passes the version check and that the user allowed (see [Trust](#trust)) is loaded from the bytes
that were hashed (a file that changed in between is not loaded) into an `AssemblyLoadContext` of its own. That context gives
the plugin the app's copy of `BeamRacer.Sdk` (one contract, one set of types: a plugin must not ship `BeamRacer.Sdk.dll`; build
with `Private="false"` on the reference), resolves the plugin's other dependencies from its own folder, and falls back to the
app for the framework. Plugins cannot see the app's other assemblies' types through the contract, and two plugins cannot clash
over a dependency's version.

The app creates the `IPlugin`, reads `Info`, calls `Initialize(IPluginHost)` once and registers the `IPlatform`s it returns. A
plugin is never unloaded while the app runs: switching it off takes effect at the next start.

**Enable / disable.** Help > Plugins lists every plugin found (loaded, switched off, not allowed, incompatible or failed, each
with the reason), its version, author, file and SHA-256, the platforms it added, and the built-in platforms. "Switch off" /
"Switch on" apply at the next start. "Open plugins folder" creates and opens `plugins\`.

## Versions

The SDK's version is the `BeamRacer.Sdk` assembly version, `major.minor.0.0` (now **1.1**), also `SdkVersion.Current`. 1.1 added the
devices and port choices of the input frame (`InputLayoutSpec.Bytes`, `Devices`, `Plugs`, `IPlatformCore.SuggestedPlugs`); a
plugin built for 1.0 loads unchanged and keeps its 12-byte frame.

- **minor** goes up when something is added (a new optional interface member with a default implementation, a new
  `PlatformInfo` property with a default, a new enum value at the end). Old plugins keep working.
- **major** goes up when something changes or goes away. Old plugins stop loading.

A plugin built against SDK `M.m` loads in an app with SDK `M.n` when `m <= n` (`SdkVersion.IsCompatible`). Otherwise it is not
loaded and Help > Plugins says why, in words the user can act on: *"Not loaded: it was built for plugin SDK 1.9, newer than this
BeamRacer's SDK 1.1: update BeamRacer"*, or *"... which this BeamRacer (SDK 2.0) no longer supports: update the plugin"*. The
check reads only metadata, so an incompatible plugin never runs.

A plugin's own version (`PluginInfo.Version`) is free text, semver recommended. It goes into save states (for messages) and
the library cache key.

## Trust

A plugin is ordinary .NET code with the same rights as BeamRacer: it can read and write the user's files and use the network.
There is no sandbox (.NET has none that would hold), so BeamRacer treats a plugin like a program the user installs:

- The first time the app finds a plugin (a new file, or a file whose **bytes changed**), it asks before loading it, showing the
  name, version, author, path and SHA-256: **Yes** loads it now and at every start until the file changes, **No** never loads
  it (until switched on in Help > Plugins), **Cancel** decides next time. The decisions are stored in `settings.json` by path
  and hash (`Plugins.Allowed`, `Plugins.Refused`, `Plugins.Disabled`).
- Nothing of a plugin runs before the user said yes: not a static constructor, not a module initializer.
- Test runs never ask: `--selftest` loads only plugins allowed before, or every plugin found with `--approve-plugins`.
- BeamRacer itself never downloads plugins.

## Failure

A plugin must not be able to take the app down with an ordinary bug.

- **Starting:** an exception from the plugin's constructor, `Info`, `Initialize`, a platform's `Info` (or an `Info` that does
  not validate: a bad id, an input layout that overlaps, a frame rate out of range) is caught; the plugin is listed as
  *Failed* with the message; the other plugins and the app carry on.
- **Opening a game:** `PlatformContentException` from `Load` is shown to the user as is ("Glimmer cartridge, line 12: unknown
  instruction"); any other exception is shown as "Glimmer failed to load the game: ..." Nothing changes in the running game.
- **Running:** an exception from any core call (`RunFrame`, `SetInput`, `ReadAudio`, states, memory, settings) stops that
  game: the app shows "*Glimmer (plugin) stopped: ...*. The game was stopped.", returns to an empty screen and never calls that
  core again (`PluginConsoleCore.Faulted`). The app keeps running; the user can open another game.
- **A plugin's picture** must be one of the supported sizes (below) and its arrays long enough; otherwise the same.
- **A frame painter** that throws or answers nonsense gives no frame (the picture alone).

What cannot be caught: a `StackOverflowException`, `Environment.FailFast`, an infinite loop in a core call (the emulation thread
hangs), native crashes from P/Invoke, memory exhaustion. Keep cores bounded (Glimmer stops a frame after 200 000 instructions).

## Identity

Every platform has:

| | |
| --- | --- |
| `Id` | stable, lower case, 3-64 characters, letters / digits / `.` `-` `_`, starting with a letter and **containing a dot** (`sample.glimmer`, `com.example.vectrex`). Never change it: states, movies, settings, saves, the library cache and netplay find the platform by it. The built-in consoles have dotless ids (`nes`, `gb`, `snes`, `md`...), so they never clash. |
| `Name`, `ShortName`, `Manufacturer`, `SortName` | for menus, the library and messages |

Inside the app a registered platform also gets a `ConsoleSystem` value from 128 to 250 (`Platforms.FirstPluginValue`...),
assigned in registration order. **That value is never stored or sent**: anything persistent uses the id.

| Where | Built-in console | Plugin platform |
| --- | --- | --- |
| Save state (`PluginConsoleCore.SaveState`) | the core's own format | `BRPS` header: platform id, plugin version, state version, game CRC, BIOS id, then the plugin's state (Brotli) |
| Movie file | `system` block (one byte) | `system` = 254 (`Platforms.WireExternal`) and a `platform` block with the id |
| Netplay (Hello, game announcement) | one byte | byte 254 + the id (protocol **15**) |
| Library cache | system number | `p:<id>`; the cache header carries `Platforms.Signature` (ids and versions) so a changed plugin set re-probes files that were "not a game" |
| Settings | `settings.json` fields | `PlatformSettings.Values[<id>]`, `PlatformSettings.PerGame["<id>|<game>"]` |
| Battery save | `<game>.sav` / `.srm` | `<game>` + `SaveInfo.Extension` (`.sav` by default) in the save folder |
| Lua `emu.system()` | `nes`, `gb`, ... | the id |

A movie, state or netplay game of a platform that is not installed is refused with its id in the message ("*this movie was
recorded on the platform "sample.glimmer" (a plugin that is not installed here)*").

## Emulation

The core is `IPlatformCore`, created by `IPlatform.CreateCore()` (the app keeps one core per platform for its life and loads game
after game into it, like the built-in cores; plus short-lived copies for movie renders). The app wraps it in an adapter
(`PluginConsoleCore`) that implements the app's internal core interface, so every system-neutral feature works on it.

### Threading

One thread at a time, always the app's emulation thread or under its lock: the app never calls a core from two threads, and a
core must not start threads that change emulation state (a worker for something that does not change the result, such as
decompressing a file in `Load`, is fine if it finishes before `Load` returns). No timers, no `async` continuations in a core.

### Life cycle

```
Load(LoadRequest)                 // image (unzipped, patched), file name, BIOS bytes or null, settings, host sample rate
loop per frame:
    SetInput(12 bytes)            // the frame's input (see Input)
    RunFrame()                    // exactly one video frame
    VideoBuffer / VideoWidth / VideoHeight are read
    ReadAudio(span) until 0       // interleaved floats
Reset()                           // the console's reset button (may be PowerOn for consoles without one)
PowerOn()                         // power cycle; battery RAM survives
Dispose()
```

`Load` is also called again for a power cycle that changes settings ("next load" settings) and to switch BIOS (below).
`PlatformContentException` from `Load` means "not a game this core can run" (a message for the user). The app reads `Memory`
and `SaveRam` again after each `Load`.

### Video

`VideoBuffer` is `0xAARRGGBB` (alpha ignored), rows of `VideoWidth`. The size may change between frames (a mode switch). The
supported sizes are **1 to 512 wide** and **1 to 480 lines**. A picture up to 256 wide is shown as it is; a wider one fills the
same 4:3 frame as a 256-wide one (as the Mega Drive's 320-wide mode does: 320, 356 or 403 pixels all span the screen), and 512
wide is taken as the Super NES's hi-res. A taller-than-240 picture is treated as double resolution (interlace). Anything larger
stops the game with a message. A picture larger than 256 x 240 is shown sharp through the HD path, with a 256-wide copy for
filters, thumbnails and video recording.

`FrameRate` is the exact frame rate (1-1000 Hz; `NominalFrameRate` in `PlatformInfo` is the one before a game loads).
`RegionName` is shown in the status bar (empty for none). Pixel shape: see [Display](#display-and-frames).

### Audio

`AudioSampleRate` (8 kHz - 192 kHz) and `AudioChannels` (1 or 2). `ReadAudio` moves the samples made so far into the span
(interleaved for stereo, about -1..1) and returns the number of floats written, a whole number of sample frames. The app
resamples to its output rate (linear, then its own speed / pitch / latency processing), so a core makes sound at whatever rate
is natural for it; one that can make any rate may follow `LoadRequest.HostSampleRate` and skip the resampler. Keep at most a
few frames of samples: the app reads after every frame. During speculative frames (below) the app drops the samples; a core may
also skip writing them, but not the state changes that making them brings.

### Input

See [Input](#input). `SetInput` is called before every frame with the 12-byte frame (SDK 1.1: `InputLayoutSpec.Bytes`
bytes, up to 62, when the layout asks for more). `LagFrame`: the last frame did not read
input (for movie tools; false if the core cannot tell).

### States

`SaveState(Stream)` writes the whole emulation state in the plugin's own layout; `LoadState(bytes, version)` restores it.
`StateVersion` is the layout's version: raise it when the layout changes and keep reading older versions when you can. A state
newer than the plugin is refused by the app ("*made by a newer version of the plugin: update it*"). `LoadState` must check
every length and value and throw `InvalidDataException` **before changing anything**: states come from files and from netplay
peers. The app adds the header (id, versions, game CRC, BIOS) and compression, and checks the game and platform before calling.

**Determinism** is required: the same state plus the same input frames must give the same next states, pictures and samples,
on any PC or phone. Rewind, run-ahead, rollback netplay and movies all depend on it. So:

- everything that affects emulation is in the state: chosen-at-load settings (a region, a model, a setting that changes the
  game), random generators, timers, the input of the last frame if it is latched;
- no wall-clock time, no `Random` without a seed in the state, no reading files or settings during a frame, no thread races,
  no `Dictionary` iteration order dependence, no floating-point that differs by CPU (prefer integers for emulation; `double`
  arithmetic in .NET is IEEE and deterministic, but avoid `Math` functions with platform-dependent precision in emulation
  paths);
- the picture is not part of the state: after `LoadState` the next `RunFrame` must make the right picture (or `LoadState`
  remakes it).

`StateHash()` may return a cheap hash of the state (netplay desync checks); the default is a CRC of `SaveState`.
**Speculation.** Run-ahead runs frames whose output is thrown away, and rollback netplay re-runs frames that then count but are
not heard. The app calls `BeginSpeculation()` before and `EndSpeculation()` after (calls nest): the core may skip work that only
makes output (writing samples, an expensive filter), but **the state must change exactly as in a normal frame**: a sound
generator's phase, a counter, anything in the state moves on as usual. The same goes for a full sample queue: generate, then
drop. (Glimmer's first version stopped its voices' phase while speculating; rollback then drifted from the reference run, and
`plugintest` caught it.) Still produce the picture: run-ahead shows the last speculative frame.

### Battery saves

`SaveRam` is the live battery memory (null for a game without). The app writes it to the save file when it changes (checked
once a second and when the game closes, never every frame) and loads it before the game starts. `ExportSave` / `ImportSave`
cover save files that hold more than the RAM (a clock); `SaveInfo.ValidSizes` lets the app refuse a wrong-size import with a
message. Battery RAM survives `PowerOn`.

### BIOS and firmware

`PlatformInfo.Bios` declares the files a platform can use: `FileName` (what the user looks for, e.g. `glimmer.bin`), a
description, `Size`, `KnownCrcs` (dumps the plugin knows; any file of the right size is accepted otherwise), and `HasBuiltIn`
(the plugin can run without it, with its own replacement). The app adds BIOS settings to the platform's settings window:
**BIOS: Built-in / Auto / Original only** (`bios.mode`) and **BIOS file** (`bios.file`). The app finds the file (the chosen file,
then next to the game, then the app's `bios` folder; on Android the app's files) and passes its bytes in
`LoadRequest.Bios` (null = use the built-in one). "Original only" without the file refuses to start the game with a message
naming the file.

The BIOS is part of the game's identity: states and netplay record its CRC (0 = built-in) and the app switches BIOS (by
reloading the game) when a state or the netplay host used another one, or refuses with the file name when it is missing
(as for the built-in GBA and FDS BIOS, `IBiosCore`).

### Memory

`Memory` lists the core's address spaces as `MemoryRegion`s (name, kind, size, peek, optional poke, base address for display,
searchable). The app uses them for RAM search (`Searchable` regions), the memory viewer, cheats by address and Lua memory
access. One region of kind `Achievements` is the RetroAchievements memory map (see below). `WorkRam`, `SaveRam`, `VideoRam`,
`Oam`, `Palette`, `Bus`, `Other` label the rest. Peek must not change state; poke may.

## Content

`PlatformInfo.Extensions` (lower case, with the dot) are the platform's file extensions: the Open dialog's filters, the
library, drag and drop. `.zip` and `.bin`, and the built-in consoles' extensions, cannot be claimed (a plugin's file with such
an extension is still found by its content).

`IPlatform.Probe(head, fileName, fileSize)` decides whether a file is the platform's:

- `head` is the first `ProbeBytes` bytes (16-4096, default 512) of the file, or of the file inside a zip (the app looks at the
  zip's largest entry, as for the built-in consoles); `fileSize` is the file's size, or -1 when unknown;
- return `ByContent` when a header or magic number says so (this wins over anything else, including the built-in consoles'
  extension guesses for a `.bin`), `ByName` when only the extension fits, `No` otherwise;
- be fast (the library probes thousands of files) and never throw (a throw counts as `No`).

The app unzips and applies patches (IPS, UPS, BPS, next to the game, inside its zip, or chosen) before `Load`; the plugin gets
the final image. `MaxRomBytes` (up to 256 MiB) bounds what the app reads.

**Hashing.** The game's identity for states and netplay is the CRC-32 and SHA-256 of the image the core runs.
`ContentHeaderBytes` (0-512) is a dump header that is not part of the content (like iNES's 16 bytes): skipped for netplay
matching (a headered and a headerless dump match) and for the RetroAchievements hash.

## Settings

A platform declares its settings as data (`IPlatform.Settings`, a `SettingsSchema` of `SettingDef`s); each app renders them:
the Windows app in Emulation > Platforms > *Name* settings (a generated window); the Android app stores them (see
[Android](#android)). A plugin needs no UI code.

| Kind | Value (string) | Editor |
| --- | --- | --- |
| `Bool` | `true` / `false` | tick box |
| `Choice` | one of `Choices[].Value` | list |
| `Int` | `Min`..`Max` | number |
| `File` | a path (`FileFilter`: an Open dialog filter) | path + Browse |
| `Folder` | a path | path + Browse |
| `Colour` | `#RRGGBB` | colour picker |

Every setting has a `Key` (stable, unique in the platform), a `Label`, a `Default`, optional `Help` (shown under the editor
and as a tooltip) and `Group` (a heading; settings of a group should be next to each other). The app keeps values in range and
falls back to the default for anything it cannot use.

- `PerGame = true`: the user may give a game its own value ("Settings for: This game only"). The game is identified like its
  save file (file name, plus patch).
- `Apply = Immediately`: the app calls `IPlatformCore.SettingsChanged(view)` with the new values while the game runs: only for
  settings that change how things look or sound, never what the game does (they are not in states, netplay or movies).
- `Apply = NextLoad` (default): the core reads them in `Load`; after a change the app offers a power cycle. Such a setting must
  be stored in the state if it changes emulation (see Determinism). For netplay both sides should use the same values: mark
  such settings `PerGame = false` and keep the defaults sensible.

The core receives an `ISettingsView` (`Get`, `GetBool`, `GetInt`, `GetColour`) in `LoadRequest.Settings`; it never reads
files or the registry for settings.

## Input

**The input frame** is 12 bytes, as for every console in BeamRacer (movies, netplay and rewind store it as is). Byte 11 bits 4
and 5 belong to the app (reset and power: the app calls `Reset` / `PowerOn` and clears them before `SetInput`). The rest is the
platform's, laid out by its `InputLayoutSpec`:

- **ports** (`PortSpec`): a name, a byte offset, a width (1-4 bytes) and up to 8 x width buttons, bit 0 first. Each button has
  a name and optionally a **role** (`StandardButton`: Up, Down, Left, Right, A, B, X, Y, L, R, Select, Start);
- **controls** (`ControlSpec`): other devices in the free bytes: extra buttons (`Button` with a mask), axes (`Axis`, 1 or 2 bytes,
  signed or not, min / max: a paddle, a stick, a light gun's X / Y) and "valid" flags.

- **devices** (`DeviceSpec`, SDK 1.1): a light gun (5 bytes: X, Y as fractions of the picture, buttons), a mouse or trackball
  (3: dx, dy, buttons), an axis (2: 0-255 and buttons: a paddle, a pedal) or a dial (2: a signed turn and buttons: a driving
  controller, a spinner) at a byte of the frame, for a player, live while a plug holds one of its choices. The app fills them
  from the mouse, touches, a pad's sticks and keys (the same as for the built-in consoles), movies and netplay carry them, and
  scripts set them (`input.set`).
- **plugs** (`PlugSpec`, SDK 1.1): what a port holds, a nibble of the frame with up to 16 choices (the first the default). The
  app lists them in Emulation > Platforms > Controller ports (desktop) and Settings > Input > Controller ports (Android), and
  plugs in the game's own choice from `IPlatformCore.SuggestedPlugs` (-1: no opinion) with "Choose devices by the game" on.

Devices and plugs may use bytes 12 to `Bytes - 1`; set `Bytes` to cover them. The app checks that nothing overlaps and refuses
the platform otherwise. The Atari 2600 and 5200 (`src/AtariCore`) are worked examples.

**Bindings.** The user binds keys and pads once, for a standard controller (d-pad, A, B, X, Y, L, R, Select, Start: the rows of
Input > Controllers). Each port gets the player's standard buttons by role: player 1 on port 1, player 2 on port 2. A
platform whose buttons use the X or Y role gets the Super NES rows (four face buttons, its A / B where a Super NES pad has
them), otherwise the two-button rows (A / B, as the NES and GBA). The setup screen shows the platform's own button names
(*"A"*, *"Fire"*) and its controller drawing. Buttons without a role and `ControlSpec` devices are not bound from the
keyboard or pads yet: they reach the core from movies, netplay, Lua (`joypad.set` by name) and the TAS editor (see the gaps
below). Default bindings are those of the standard controller.

**Controller drawing.** `IPlatform.Controller` returns a `ControllerDrawing`: a size in design units (1 unit = a game pixel at
the medium input display size, 60-90 units wide), parts (`Case`: rounded rectangle, `Capsule`, `Screen`, `Cross` behind a
d-pad) and button places (`Arm` for d-pad arms, `Face` round buttons, `Pill` for Select / Start, `Tab` shoulders) by button
name, each with an optional colour and label. The input display and the controller setup screen draw it in the app's theme.
Without a drawing (or for buttons it leaves out) the app draws labelled pills: a partial drawing still works. Draw your own
design: no logos or trademarks.

**Touch (Android).** `TouchLayoutHint` says which on-screen pad suits the platform (declared; the Android app shows the two-button pad for now): `TwoButtons` (A, B, Select, Start),
`FourButtons`, and whether it has shoulders.

## Display and frames

`DisplayInfo`:

- `Pixels`: `Square` (the picture is shown with square pixels) or `Television` (the user's aspect setting applies, as for the
  NES and Master System: 8:7 pixels or 4:3).
- `Frame`: which frame family the platform gets in the window (View > Frame): `Television` (the user's TV frame), `Handheld`
  (the user's handheld frame choice; **Auto** uses the platform's own frame when it has one) or `None` (never a frame).
- `CrtFilters`: false for an LCD console: the scanline and CRT filters are replaced by the sharp one, and the video signal by RGB.
- `Vertical`: the screen is taller than wide (a portrait handheld); declared for window sizing and phone layouts (not used yet).

**The platform's own frame.** `IPlatform.Frame` returns an `IFramePainter` with two methods the app calls when the view size
changes (never per frame; the result is cached):

- `Layout(viewWidth, viewHeight, pictureAspect)` returns where the screen opening and the body go in the view (pixels); empty
  for "too small, no frame". The app fits the picture into the opening with the user's scaling and aspect rules.
- `Paint(pixels, width, height, layout, picture)` paints the frame into a premultiplied `0xAARRGGBB` bitmap (transparent where
  nothing is painted). The picture's rectangle is cleared afterwards, so a frame never covers the game; the app draws the
  picture (with its filter) into it. Use your own design: no logos or trademarks.

The overscan crop of the NES never applies to plugins; a plugin's picture goes through the video signal's RGB encoder (S-Video, composite, RF) like every console but the NES. A plugin cannot draw over the picture or the app's
overlays (OSD, input display, achievements).

## Library

The library shows the platform's games: files with its extensions, zips probed by content, under its name and icon.
`LibraryFolders` are folder names that mean "this platform's games" (like the No-Intro set folders the built-in consoles use:
`Nintendo - Game Boy`): a folder with one of these names is listed as the platform's even for files the probe would not
claim. `SortName` and `Icon` (16 x 16 `0xAARRGGBB` pixels) are validated and kept for the library's system list and tiles (the
library does not show them yet: it lists the platform by `Name`). The library cache stores
plugin games by platform id and re-probes when the set of plugins changes, so adding a plugin makes its games appear and
removing one hides them, without a full rescan.

## Netplay, movies, achievements

- **Netplay** works when the core is deterministic and its states are complete; `PlatformInfo.Netplay = false` turns it off for
  a platform (a joiner is told why). Both sides need the same plugin (the id and the state version are checked; the
  plugin version should match) and the same BIOS. The host can offer the game file as for built-in consoles; `MaxRomBytes`
  bounds it. Protocol 15 carries plugin platforms by id.
- **Movies** record the 12-byte frames, the platform id and the game CRC; they play back only with that platform installed.
- **RetroAchievements**: set `Achievements = new AchievementsInfo { ConsoleId = n }` with rcheevos' console id, and provide a
  `MemoryRegion` of kind `Achievements` laid out like the RetroAchievements memory map for that console. The game hash is the
  MD5 of the image without `ContentHeaderBytes` (rcheevos' generic method; consoles that hash differently are not supported
  through plugins yet). Without `Achievements` no achievements are looked up.

## Commands and hotkeys

`IPlatform.Commands` adds items to Emulation > Platforms while the platform's game runs: a label, help, an action on the core,
an optional shortcut (`"Ctrl+Shift+G"`; must include Ctrl, Alt or Shift so it cannot steal a game key) and `ChangesEmulation`
(true for anything that changes what the game does: such a command is refused during netplay, movie recording / playback and in
achievements hardcore mode). The action runs on the emulation thread, under the app's lock, between frames.

## Localisation

Strings a plugin gives the app (names, setting labels, help, groups, choice labels, command labels) are in English.
`IPlatform.Translate(text, language)` may return a translation for the app's UI language (`IPluginHost.Language`, an IETF tag
such as `fr-CA`); null keeps the English.

## Rules: what a plugin must not do

- No UI of its own: no forms, windows, Android views or message boxes; no touching the app's UI objects (the app may run with
  no window at all: tests, `--selftest`). Ask the app through the contract (settings schema, commands, messages via exceptions).
- No threads that change emulation, no timers, no background work during a frame (see Threading).
- No file I/O outside `IPluginHost.DataFolder` (the plugin's own folder under the app's data folder) and what the app passes in
  (`LoadRequest.Image`, `Bios`; file and folder settings are paths the user chose). Never write next to the game or the exe.
- No network access in a core. No native code that is not needed (and none on Android: see below).
- No reflection into BeamRacer's assemblies: only the SDK is a contract; anything else changes without notice.
- Do not ship `BeamRacer.Sdk.dll`, and do not depend on another plugin.
- Do not keep a reference to the `LoadRequest.Image` and expect it to stay unchanged; copy what you keep.

## Android

The Android app cannot load a plugin at run time, and will not:

- Google Play forbids apps from downloading or loading executable code that is not in the APK;
- the app is fully trimmed (`TrimMode=full`) and compiled ahead of time: code the app was not built with cannot run, and code it
  was built with but does not reference is removed.

So on Android **a plugin is compiled into the app**:

1. Put the plugin's DLL in `src/NesAndroid/plugins/` (that folder is ignored by git, except its README).
2. Build the APK as usual. The build references every DLL in that folder, keeps it whole when trimming
   (`TrimmerRootAssembly`, as the built-in cores), names it in an `[assembly: AssemblyMetadata("BeamRacerPlugin", "<name>")]`
   attribute of the app, and checks that the DLL is a BeamRacer plugin built for this app's SDK version. A mismatch is a build
   error: *"BeamRacer plugin Glimmer.dll was built for plugin SDK 1.9, this app has SDK 1.1: update BeamRacer, or use a build of
   the plugin for SDK 1.1"*.
3. At start-up the app registers the plugins it was built with (`Platforms.RegisterBuiltInPlugins`): no trust prompt (the
   person who built the APK chose them).
4. Sign and install the APK. Adding or removing a plugin always means building, signing and installing again.

A plugin built into a published app is distributed with it: its licence must allow that (and allow the app's licence terms,
MIT for BeamRacer's own builds; a store release is also bound by the store's policies). A plugin meant for Android must be
trim-safe (`<IsTrimmable>true</IsTrimmable>`, no reflection over its own types, no `dynamic`) and pure managed code.

On Android, plugin games run with the two-button touch pad (A, B, Select, Start) and with gamepads (their
buttons by role, as on Windows); settings are kept in `plugin-settings.json` in the app's files with each platform's defaults
(the Android settings screen for plugin schemas is not written yet: see the gaps). The platform's BIOS file is looked for in
the app's files, like `gba_bios.bin`.

**From source instead of a DLL.** A platform can also be added to the app's source like the built-in cores: put the plugin
project in `src/`, add a `ProjectReference` and a `TrimmerRootAssembly` to `NesAndroid.csproj` (and to `NesEmu.csproj` for
Windows), and an `AssemblyMetadata("BeamRacerPlugin", "<assembly name>")` item; it then registers at start-up on both apps the
same way, with no DLL beside the exe.

## How the app is built around it

### Why a separate SDK and an adapter (not moving the core interface)

The built-in consoles implement NesCore's internal `IConsoleCore` (`ICartridgeCore`, `IBiosCore`). That interface was not made
public; it was wrapped:

- `IConsoleCore` carries host-internal decisions that would freeze if they became a public ABI: the `ConsoleSystem` enum
  stored in files, `MemoryStream`-based raw states for rewind, the speculation flags the NES debugger uses, a settable sample
  rate, the app's own input frame type. A plugin contract has to be small, versioned and able to stay the same while the app
  changes underneath.
- Moving the interface (or type-forwarding it into the SDK) would mean every core project, and the three other cores being
  written on other branches, depend on a public contract, and every internal change becomes a breaking SDK change.
- An adapter costs one indirection per frame and gives the app one place that guards every call into foreign code
  (`PluginConsoleCore` turns any exception into a stopped game), adds the state header, resamples audio and validates the
  picture.

So: `BeamRacer.Sdk` (namespace `BeamRacer.Sdk`, no dependencies) holds only the public contract; NesCore references it;
`PluginConsoleCore` adapts an `IPlatformCore` to `ICartridgeCore` / `IBiosCore`; the built-in consoles stay as they are and
appear in the registry as entries without a plugin. A built-in console could later move onto the SDK (write an `IPlatform` for
it) without changing the contract.

### The registry

`NesCore.Systems.Platforms` lists every platform: the built-in ones (id, name, extensions, library folders) and the plugins'
(`PlatformEntry`: the `IPlatform`, its validated info, input layout, drawing, settings schema with the BIOS settings, frame
painter, commands). It is additive: the built-in code paths keep their `switch (ConsoleSystem)`; the registry answers in the
`default` branches, so new built-in consoles from other branches drop in unchanged.

**Seams that go through the registry** (work for plugin platforms end to end):

| Seam | Where |
| --- | --- |
| File type detection and zip probing | `RomFiles.Detect`, `RomFiles.SystemOfName`, `RomProbe` (head size from `ProbeBytes`) |
| Open dialogs (Windows) | `MainForm.WithPluginExtensions` |
| Library: extensions, folder names, scan cache | `RomIndex.IsRom`, `RomIndex.FolderHint`, `ScanCache` (`p:<id>`, signature) |
| Names, frame rates | `ConsoleSystems.Name`, `ConsoleSystems.NominalFrameRate` |
| Loading, battery saves, BIOS | `EmulatorHost.LoadRom` → `InstallPlugin` (both apps), `RomFiles.BatteryExtension`, `CartridgeSaves.CheckImport`, `PluginBios`, `BiosIds` messages |
| Picture copy and size | `FrameSource`, `CopyCoreFrame` / `ConvertCoreFrame` (both apps), video recording and movie render |
| Display options, filters, frame choice | `DisplayOptions.ForSystem` (`ForPlugin`), `SystemFrames.For`, `TvFrameStyle.PlatformFrame` (`TvFrame.Platform.cs`) |
| Input | `InputMap.RowsFor` / `ButtonLabel`, `InputResolver.Resolve` / `Clean`, `Input.Apply`, `EmulatorHost.ForCore` → `PluginFrame` (both apps) |
| Input display and controller drawing | `InputDisplayShape.For` → the plugin's drawing |
| Settings | `PluginSettings` (Windows: `Settings.PlatformSettings`; Android: `plugin-settings.json`), `PlatformSettingsForm` |
| States, rewind, run-ahead | `PluginConsoleCore` (the `BRPS` state header) |
| Movies | `Movie` (`platform` block) |
| Netplay | `NetplayGameOffer`, Hello (`Platforms.WriteSystem` / `ReadSystem`), `GameContent.PrefixLength`, `NetplayGameMatcher`, protocol 15 |
| Achievements | `AchievementSession.ConsoleId` / `GameHash` / `MemoryMapSize`, `LoadGameAsync` |
| Lua | `emu.system()` id |
| Commands | Emulation > Platforms (Windows) |
| Failure | `PluginFaultException` → `StopFaultedPlugin` in both apps' emulation loops |

**Seams that stay built-in-only** (a plugin platform does not get them; most are per-console UI by nature):

- the per-console menus and Android settings screens (Emulation > Game Boy / Super NES / Mega Drive...): plugins have the
  generated settings window instead;
- NES-only tools: debugger, PPU / APU / nametable viewers, CDL, HD packs, NSF player, Famicom Disk System, Zapper, Power Pad,
  Arkanoid, Vs. System, Game Genie codes (cheats by address work);
- Game Boy sensors (camera, tilt), the GBA's solar sensor and rumble; the `ControlSpec` devices of plugins are not bound to the
  mouse or pads (the SDK 1.1 `DeviceSpec` devices are);
- No-Intro DAT matching for netplay (`NoIntroDat` knows the built-in consoles' DAT names; plugins match by CRC / SHA-256 and
  file name);
- RetroAchievements hashing schemes other than the generic MD5;
- the Android settings screen for plugin schemas, four-button touch layouts for plugins, and Android menu commands;
- the TAS editor's per-console button columns (it shows the layout's button names generically).

### Known gaps

- Keyboard and pad bindings cover players 1 and 2 on the first two ports, by role; buttons without a role and extra devices
  only come from movies, netplay and Lua.
- Picture sizes are limited to those of the existing display path (above).
- Plugins cannot be unloaded while the app runs.
- The library does not show plugin icons yet, and does not sort by `SortName`.
- `TouchLayoutHint` and `DisplayInfo.Vertical` are declared but not used by the apps yet.
- The Android app has no settings screen for plugin schemas yet (defaults, or values from `plugin-settings.json`), no plugin
  commands, and plugins get the two-button touch layout.

## Worked example: Glimmer

`samples/SamplePlatform` is a complete plugin for a made-up handheld, *Glimmer*: 160 x 144, 16 colours, two square-wave
voices (left / right), eight buttons, 64 bytes of battery RAM, no CPU: a cartridge is a text script (`#!glimmer 1`) compiled
to instructions when loaded, run once per frame. `roms/starcatch.glim` is a small original game (MIT).

1. **Project.** `SamplePlatform.csproj`: `net11.0`, `AssemblyName` Glimmer, `Product` / `Company` / `Version` for the trust
   prompt, a `ProjectReference` to `src/BeamRacer.Sdk` with `Private="false"`, `IsTrimmable` / `IsAotCompatible` so the same DLL
   works in the Android build.
2. **Entry point.** `GlimmerPlugin.cs`: `[assembly: BeamRacerPlugin(typeof(GlimmerPlugin))]`; `Info` (name, version, author,
   description, licence); `Initialize` logs through the host and returns one `GlimmerPlatform`.
3. **Identity and files.** `GlimmerPlatform.Info`: `Id = "sample.glimmer"`, `Extensions = [".glim"]`,
   `LibraryFolders = ["Glimmer"]`, `ProbeBytes = 64`, `MaxRomBytes` 256 KiB, an icon drawn in code, `TouchLayoutHint`.
   `Probe` returns `ByContent` for the magic line, `ByName` for a small `.glim` file.
4. **Picture and frame.** `Display = { Pixels = Square, Frame = Handheld, CrtFilters = false }`, and `Frame` returns a
   `GlimmerFrame`: `Layout` places a screen in a rounded case 1 x 1.55 units; `Paint` draws the case, bezel, d-pad, buttons and
   speaker slots with a few fill routines.
5. **Input.** One port, one byte: Up, Down, Left, Right, A, B, Start, Select, each with its role, so the user's existing
   bindings drive it. `Controller` draws a small pad for the setup screen and the input display.
6. **BIOS.** An optional `glimmer.bin` (64 bytes: `GLIMBIOS`, then 16 colours) with a built-in replacement (the plugin's own
   palette). The app adds the BIOS settings; the core checks the file in `Load`.
7. **Settings.** Colours (choice), backdrop colour (colour, per game), LCD ghosting (bool), volume (int, per game): all
   `Apply = Immediately` because they only change the look and the sound; the core applies them in `SettingsChanged` and in
   `Load`, and keeps them out of its state.
8. **The core** (`GlimmerCore.cs`): `Load` compiles the script (`PlatformContentException` with the line number for mistakes),
   checks the BIOS, builds the memory regions (variables as searchable work RAM and as the achievements map, battery RAM,
   screen), powers on. `RunFrame` runs the script with a budget, makes 533 stereo samples at 32 kHz (the app resamples), and
   converts the indexed screen to `0xAARRGGBB`. `SaveState` writes a fixed layout (frame count, generator, latched input,
   variables, voices, screen, battery RAM); `LoadState` reads it into locals, checks every value, then commits. Random numbers
   come from a generator in the state, so it is deterministic.
9. **A command.** "Clear the high score" (`Ctrl+Shift+G`, `ChangesEmulation`) clears the battery RAM.
10. **Translations.** `Translate` returns French for a few labels.

Build it, copy `Glimmer.dll` to `plugins\Glimmer\` beside `BeamRacer.exe`, start BeamRacer, allow the plugin, and open
`roms/starcatch.glim`. For Android copy the same DLL to `src/NesAndroid/plugins/` and build the APK.

**Tests.** `NesTest plugintest` builds the sample and checks the whole contract through the app's own code: discovery and trust,
SDK version refusal (it patches the sample's SDK reference to 1.9 and 2.0), a plugin that throws while starting (NesTest itself
carries such a plugin) and a core that throws while running, probing (also in a zip), the library, load / frames / states /
determinism, the shared coretest checks (rewind, run-ahead, rollback netplay, movies), settings round trip, BIOS choice, input
mapping, the drawing, the frame, and the netplay and movie ids with and without the plugin installed. The Windows selftest has a
plugin pass when the sample is beside the exe (`--approve-plugins`).
