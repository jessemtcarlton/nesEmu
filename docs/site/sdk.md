# The plugin SDK: adding a platform

[All platforms](index.md) · [the contract: docs/PLUGINS.md](../PLUGINS.md) · [tutorial: writing a plugin](tools/writing-a-plugin.md)

A **platform plugin** adds a console to BeamRacer without changing the app. It is a .NET assembly built against
`BeamRacer.Sdk` (`src/BeamRacer.Sdk`, about 40 small files, no dependencies). The plugin describes the console and provides
its emulator. The app then supplies everything else: opening files and zips, patches, the library, save states, rewind,
run-ahead, rollback netplay, movies, RAM search with freezes, RetroAchievements memory, a generated settings window,
controller bindings, the input display, filters and frames.

This page is a readable tour. [docs/PLUGINS.md](../PLUGINS.md) is the contract: when the two differ, the contract wins.
`samples/SamplePlatform` (Glimmer, a made-up handheld that runs small `.glim` scripts) implements every part of it.

## Where plugins come from

| | Windows | Android |
|---|---|---|
| How | A DLL beside `BeamRacer.exe`, in `plugins\`, or in `plugins\<Name>\` (recommended) | Compiled into the APK: put the DLL in `src/NesAndroid/plugins/` and build |
| When | Found at start-up, read without loading (PE metadata), loaded only after the user says yes | Registered at start-up (`Platforms.RegisterBuiltInPlugins`); no prompt, the builder chose them |
| Why the difference | | Google Play forbids loading code that is not in the APK, and the app is trimmed and compiled ahead of time |
| Managing | File > Settings… > Plugins: list, reasons, switch off / on (next start), open the plugins folder | Rebuild, sign and install the APK |

Each plugin runs in its own `AssemblyLoadContext` and gets the app's copy of the SDK, so a plugin must not ship
`BeamRacer.Sdk.dll` (reference it with `Private="false"`). The loader is `src/BeamRacer.Host/PluginLoader.cs`; trust decisions are
stored by path and SHA-256 in `settings.json` (`src/BeamRacer.Host/PluginTrustSettings.cs`). A plugin whose bytes change is asked
about again.

**Trust.** A plugin is ordinary .NET code with the user's rights; there is no sandbox. The app shows the name, version,
author, path and SHA-256 and runs nothing of the plugin (not even a static constructor) before the user agrees.
BeamRacer never downloads plugins.

## Versions

The SDK version is the assembly version `major.minor` (now 1.0, `SdkVersion.Current`). Additions raise the minor version
(old plugins keep working); changes or removals raise the major version (old plugins stop loading). A plugin built for
`M.m` loads in an app with `M.n` when `m <= n`. The check reads metadata only, and File > Settings… > Plugins explains a refusal in
words the user can act on.

## The shape of a plugin

```
[assembly: BeamRacerPlugin(typeof(MyPlugin))]

IPlugin              Info (name, version, author), Initialize(IPluginHost) -> the platforms
  IPlatform          Info (PlatformInfo), Probe(head, fileName, fileSize), CreateCore(),
                     optional: Settings, Controller, Frame, Commands, Translate
    IPlatformCore    Load, RunFrame, SetInput, video, audio, states, battery RAM, memory, Reset, PowerOn
```

`IPluginHost` gives the plugin the host's name, the SDK version, its own data folder, the UI language and a log.

### PlatformInfo: what the console is

`PlatformInfo` (`src/BeamRacer.Sdk/PlatformInfo.cs`) is a record of plain data:

| Field | Meaning |
|---|---|
| `Id` | Stable, lower case, must contain a dot (`sample.glimmer`). States, movies, settings, saves, the library cache and netplay find the platform by it. Built-in consoles have dotless ids, so they never clash. |
| `Name`, `ShortName`, `Manufacturer`, `SortName` | Menus, the library, messages |
| `Extensions`, `LibraryFolders`, `ProbeBytes`, `MaxRomBytes`, `ContentHeaderBytes` | File detection, library folders, size bound, a dump header to skip when hashing |
| `NominalFrameRate` | The rate before a game loads (the core's `FrameRate` is the exact one) |
| `Display` | `Pixels` (square or television), `Frame` (television, handheld or none), `CrtFilters` (false for an LCD), `Vertical` |
| `Input` | The `InputLayoutSpec`: ports, buttons with standard roles, other controls |
| `Bios` | BIOS files the platform can use, their sizes, known CRCs, whether it has a built-in replacement |
| `Saves`, `Achievements`, `Netplay`, `Icon`, `Touch` | Save file extension and sizes, the RetroAchievements console id, whether netplay is allowed, a 16 x 16 icon, the Android touch pad hint |

### IPlatformCore: the emulator

```
Load(LoadRequest)           image (unzipped, patched), file name, BIOS bytes or null, settings, host sample rate
per frame:
  SetInput(12 bytes)
  RunFrame()                exactly one video frame
  VideoBuffer / VideoWidth / VideoHeight      0xAARRGGBB
  ReadAudio(span) until 0   interleaved floats, AudioSampleRate, AudioChannels
Reset(), PowerOn()
StateVersion, SaveState(Stream), LoadState(bytes, version), StateHash()
SaveRam, ExportSave(), ImportSave()
Memory                      MemoryRegions: RAM search, memory viewer, Lua, achievements
BeginSpeculation() / EndSpeculation()       run-ahead and rollback frames
SettingsChanged(view)       for "apply immediately" settings
```

The app calls a core from one thread at a time. Pictures can be 1 to 512 wide and up to 480 lines; a picture wider than 256 fills the same 4:3 frame (512 wide is taken as the Super NES's hi-res).
Audio can be any rate from 8 to 192 kHz, mono or stereo; the app resamples it.

The app wraps every plugin core in `PluginConsoleCore` (`src/NesCore/Systems`), the same internal interface the built-in
consoles implement (`IConsoleCore`). That is why every shared feature works on a plugin. The adapter catches exceptions: an
error in a core call stops that game with a message ("*Name* (plugin) stopped: ..."), never the app.

## The rules that matter most

- **Determinism.** The same state plus the same input frames must give the same states, pictures and samples on any PC or
  phone. Rewind, run-ahead, rollback netplay and movies depend on it. Keep everything that affects emulation in the state.
  Do not use wall-clock time, unseeded random numbers, file or settings reads during a frame, threads, or iteration order
  that can vary.
- **Speculation changes state as usual.** During run-ahead and rollback frames a core may skip making output, but its state
  must move on exactly as in a normal frame. (The sample's first version froze its voices' phase while speculating; rollback
  then drifted, and `NesTest plugintest` caught it.)
- **States are untrusted.** `LoadState` checks every length and value and throws `InvalidDataException` before changing
  anything. States come from files and from netplay peers.
- **No UI, no threads, no network, no file access** outside the plugin's data folder and what the app passes in. No
  reflection into BeamRacer's assemblies: only the SDK is a contract.
- **Your own designs.** Controller drawings and frames are drawn from parts the SDK offers: no logos or trademarks.

## What the app gives a platform for free

| Feature | What the plugin provides |
|---|---|
| Open dialog, drag and drop, zips, patches (IPS / UPS / BPS) | `Extensions`, `Probe` |
| Library listing and cache | `LibraryFolders`, `Probe` (the cache re-probes when the set of plugins changes) |
| A page of the Settings window (File > Settings… > *Name*), per-game values | A `SettingsSchema` of `SettingDef`s: `Bool`, `Choice`, `Int`, `File`, `Folder`, `Colour` |
| BIOS settings (Built-in / Auto / Original only) and file search | `PlatformInfo.Bios` |
| Controller bindings, input display, setup diagram | `InputLayoutSpec` with standard roles, an optional `ControllerDrawing` |
| Frames around the picture | `DisplayInfo.Frame`, an optional `IFramePainter` (`Layout`, `Paint`; cached per view size) |
| Save states with header, compression, game and BIOS checks | `SaveState` / `LoadState` / `StateVersion` |
| Rewind, run-ahead, rollback netplay, movies | Determinism and complete states |
| RAM search and its freezes, memory viewer, Lua memory, raw RAM cheat codes | `Memory` (cheat codes `ADDR=VV` are written through the `Bus` region: see [the cheat finder](tools/cheat-finder.md)) |
| RetroAchievements | `AchievementsInfo.ConsoleId` and a memory region of kind `Achievements` |
| Menu commands with shortcuts | `IPlatform.Commands` (`PlatformCommand`; those that change emulation are refused in netplay, movies and hardcore) |
| Translations | `IPlatform.Translate` |

![How a core plugs in: plugin platforms implement IPlatformCore from BeamRacer.Sdk and run behind PluginConsoleCore, which the host sees as an ICartridgeCore](img/diagrams/core-plugin.png)

Which shared parts and host features the platforms already in BeamRacer use (the Atari plugin's 2600, 5200, 7800, Lynx and
Jaguar among them) is drawn in [How we build cores](how-we-build-cores.md#where-the-cores-hook-together):

![Host features by platform: netplay, achievements, enhancements, 3-D eyes, firmware choice, graphics and sound viewers, Lua and the libretro cores](img/diagrams/hooks-features.png)

## Where it is stored and sent

Plugin platforms get internal `ConsoleSystem` values 128-250 at registration, but those values are never stored or sent.
States carry a `BRPS` header with the platform id, plugin and state versions, the game CRC and the BIOS id. Movies and netplay
(protocol 15) name the platform by id. Settings live under `PlatformSettings.Values[<id>]`. A state, movie or netplay game of
a platform that is not installed is refused with its id in the message.

## Known gaps in the SDK

The contract lists them under "Known gaps" (`docs/PLUGINS.md`). Among them:

- Buttons without a standard role and non-pad controls are not bound from keyboards or pads yet. They reach the core through
  movies, netplay, Lua and the TAS editor.
- Android has no settings screen for plugin schemas yet; plugin games use the two-button touch pad.
- The library lists a plugin platform by name; its icon and sort name are kept but not shown yet.

## Testing a plugin

`NesTest plugintest` loads `samples/SamplePlatform` through the real loader. It checks the contract: discovery, version
checks, trust, load contexts, faults, states, determinism under speculation, rollback, movies and netplay. Build the sample
with `dotnet build samples/SamplePlatform -c Release` and copy `Glimmer.dll` to `plugins\Glimmer\` beside `BeamRacer.exe`
to try it in the app. The step-by-step walk-through is in [writing a plugin](tools/writing-a-plugin.md).

## libretro cores (the other direction)

Plugins bring a console into BeamRacer. The opposite also exists: `src/BeamRacer.Libretro` exports BeamRacer's built-in cores
(and the Atari platforms, which are built like plugins) as libretro cores for RetroArch and other frontends, one NativeAOT DLL
per core family. It drives a core only through `IConsoleCore` (input by the core's `InputLayout`, memory by its `MemorySpace`s,
states by `SaveState` / `SaveStateRaw`), so a platform that implements the contract well also behaves as a libretro core. Plugin
DLLs loaded at run time are not exported. See [the libretro manual page](manual/libretro.md).
