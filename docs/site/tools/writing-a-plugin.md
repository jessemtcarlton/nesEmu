# Writing a platform plugin

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

A platform plugin adds a console BeamRacer does not ship. It is a .NET assembly built against the small public SDK in
`src/BeamRacer.Sdk`; the plugin describes the console (files, picture, pad, settings, BIOS, controller drawing, frame) and
provides the emulator, and the app does the rest: opening files and zips, the library, save states, rewind, run-ahead, rollback
netplay, movies, RAM search, achievements memory, the settings window, controller bindings, the input display, filters and
frames.

This page is a short guided path. The full contract is in [docs/PLUGINS.md](../../PLUGINS.md); the SDK reference is
[the SDK page](../sdk.md). The worked example throughout is the sample plugin in `samples/SamplePlatform` ("Glimmer", a made-up
handheld).

## 1. Build and run the sample

```
dotnet build samples/SamplePlatform -c Release
mkdir <BeamRacer folder>\plugins\Glimmer
copy samples\SamplePlatform\bin\Release\net11.0\Glimmer.dll <BeamRacer folder>\plugins\Glimmer\
```

Start BeamRacer. It asks once whether to load the plugin, showing its name, version, author and SHA-256. Allow it, then open
`samples/SamplePlatform/roms/starcatch.glim`. File > Settings… > Plugins lists the plugin; the Settings window's Glimmer page (Emulation > Platforms > Glimmer
settings opens it) shows the settings BeamRacer builds from the plugin's schema (as the sample's README says).

Where the app looks for plugins (Windows): `*.dll` next to `BeamRacer.exe`, in `plugins\`, and one level below it
(`plugins\Glimmer\Glimmer.dll`, the recommended layout). Nothing else is searched. On Android a plugin is compiled into the APK
(copy the DLL to `src/NesAndroid/plugins/` and build).

## 2. Read the sample in this order

| File | What to look at |
|---|---|
| `SamplePlatform.csproj` | `net11.0`; `Product`, `Company`, `Version` (shown in the trust prompt before any plugin code runs); a reference to `src/BeamRacer.Sdk` with `Private="false"` (never ship your own `BeamRacer.Sdk.dll`); trimming / AOT flags for Android |
| `GlimmerPlugin.cs` | `[assembly: BeamRacerPlugin(typeof(GlimmerPlugin))]`, `Info`, `Initialize` returning the platform |
| `GlimmerPlatform.cs` | Identity (`Id`, extensions, library folder, probe), display, input, BIOS, settings schema, a command with a shortcut, translations |
| `GlimmerCore.cs` | The emulator: `Load`, `RunFrame` (picture and stereo sound), `SaveState` / `LoadState`, memory regions for RAM search and achievements |
| `GlimmerFrame.cs` | The drawn handheld frame around the screen |
| `GlimmerScript.cs` | The cartridge format (a tiny script language compiled at load) |

## 3. Make your own

1. Copy `samples/SamplePlatform` to a new folder, rename the assembly, and give the platform its own `Id` and extensions.
2. Replace `GlimmerCore` with your emulator. Keep `RunFrame` deterministic (no clock, no unseeded random numbers): rewind,
   run-ahead, movies and rollback netplay all rely on it.
3. Make `SaveState` / `LoadState` complete: everything that affects the next frame goes in the state; `LoadState` validates
   every value before it commits.
4. Mark work RAM and cartridge RAM as searchable memory regions: that is what [RAM search](ram-search.md) and freezes use.
5. Declare your pad with roles so the user's existing bindings work.
6. Build, drop the DLL in `plugins\<Name>\`, start BeamRacer, allow it.

## 4. Test it

The repository's `NesTest plugintest` builds the sample and checks the whole contract through the app's own code (discovery and
trust, SDK version refusal, a plugin that throws, probing, library, states, determinism, rewind, run-ahead, rollback netplay,
movies, settings, BIOS, input, drawing). Use it as the model for your plugin's tests; see the "Worked example: Glimmer" and
"Rules: what a plugin must not do" sections of [docs/PLUGINS.md](../../PLUGINS.md).

## What tools work with a plugin platform

From the contract in `docs/PLUGINS.md` and the app's menus:

- [RAM search](ram-search.md) and freezes: yes, over the memory regions you mark searchable.
- [Cheat codes](cheat-codes.md) window: raw RAM codes `ADDR=VV`, written each frame through your `Bus` memory region (none without one; no ROM codes, no database) *(unverified with a plugin)*.
- [Netplay](netplay.md): yes when the platform declares netplay support.
- [RetroAchievements](achievements.md): the plugin provides an achievements memory map; whether a set exists for a plugin
  console depends on RetroAchievements.org *(unverified end to end)*.
- [TAS editor](tas-editor.md): yes, with the platform's input layout as the piano roll's columns (the built-in Atari consoles are run by `NesTest tasall`); BizHawk .bk2 only for the platforms in its table.
- [Debugger](debugger.md), Lua: no (NES only).
- Plugin commands that change the emulation are refused during netplay, while a movie records or plays, and in hardcore mode.
