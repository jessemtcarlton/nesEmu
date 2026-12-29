# Glimmer: a sample BeamRacer platform plugin

Glimmer is a tiny fantasy handheld made up for this sample: a 160 x 144 screen of 16 colours, two square-wave voices (one per
stereo side), an eight-button pad and 64 bytes of battery RAM. It has no CPU: a cartridge is a short text script that runs once
per frame. It exists to show every part of the plugin contract (`docs/PLUGINS.md`) in a few hundred lines:

| Part of the contract | Where |
| --- | --- |
| Entry point, `[assembly: BeamRacerPlugin]` | `GlimmerPlugin.cs` |
| Identity, files, library folder, icon, BIOS, saves, touch hints | `GlimmerPlatform.Info` |
| Probe (by content and by name) | `GlimmerPlatform.Probe` |
| Settings schema (choice, colour, bool, int; per-game; applied at once) | `GlimmerPlatform.Settings` |
| Controller drawing (setup screen, input display) | `GlimmerPlatform.Controller` |
| Its own handheld frame | `GlimmerFrame.cs` |
| A menu command with a shortcut | `GlimmerPlatform.Commands` |
| Translations | `GlimmerPlatform.Translate` |
| The emulator: picture, stereo sound, input, states, battery RAM, memory for RAM search and achievements, run-ahead | `GlimmerCore.cs` |
| The cartridge format (compiled when loaded) | `GlimmerScript.cs` |

The sample cartridge `roms/starcatch.glim` is original and MIT-licensed like the rest of BeamRacer.

## Build and try it

```
dotnet build samples/SamplePlatform -c Release
mkdir <BeamRacer folder>\plugins\Glimmer
copy samples\SamplePlatform\bin\Release\net11.0\Glimmer.dll <BeamRacer folder>\plugins\Glimmer\
```

Start BeamRacer: it asks once whether to load the plugin (showing its name, version, author and SHA-256). Then open
`roms/starcatch.glim`. On Windows, File > Settings… has a Glimmer page that BeamRacer makes from the settings schema
(Emulation > Platforms > Glimmer settings opens it), and its Plugins page lists the plugin.

## The cartridge language

The first line is `#!glimmer 1`. Then one instruction per line, `name:` labels, `; comments`, and an optional `title "..."`.
A cartridge needs the labels `init:` (run once at power-on) and `frame:` (run every frame until `end`). There are 26 integer
variables, `a` to `z`. An operand `x` is a number (decimal or `0x` hex) or a variable; `v` is a variable to write; `L` a label.

| Instruction | Does |
| --- | --- |
| `set v x`, `add v x`, `sub v x`, `mul v x`, `div v x`, `mod v x`, `and v x`, `or v x` | arithmetic (division by 0 gives 0) |
| `rnd v x` | a random number 0 to x-1 (deterministic: the generator is in the save state) |
| `lt v x y`, `eq v x y` | v = 1 when x < y (x = y), else 0 |
| `jmp L`, `jz x L`, `jnz x L` | jump; jump when x is zero; when it is not |
| `cls c`, `rect x y w h c`, `pix x y c`, `digits x y n c` | draw in colour c (0-15); `digits` draws a number |
| `tone ch hz vol` | voice 0 (left) or 1 (right): a square wave, volume 0-15, 0 Hz = silent |
| `input v` | v = the pad: 1 Up, 2 Down, 4 Left, 8 Right, 16 A, 32 B, 64 Start, 128 Select |
| `peek v i`, `poke i x` | battery RAM byte i (0-63) |
| `end` | ends the frame (or `init`) |

A frame runs at most 200 000 instructions, so a loop that never ends only ends that frame.

## The BIOS

Glimmer declares an optional BIOS, `glimmer.bin` (64 bytes: `GLIMBIOS`, 8 reserved bytes, then 16 colours as R, G, B). Without
one the plugin's built-in colours are used. BeamRacer's own BIOS settings (Built-in / Auto / Original only, and a file) are added
to the settings window for any platform that declares a BIOS.
