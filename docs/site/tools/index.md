# Tool tutorials

Step-by-step guides to BeamRacer's power tools, with worked examples. Menu names, window titles, buttons and keys are quoted
as the app shows them. Where a step could not be checked against the code it is marked *(unverified)*.

Back to the [documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

## Finding and changing values

| Tutorial | What it covers | Systems |
|---|---|---|
| [RAM search](ram-search.md) | Find a lives / health value, the address list, freezing values, turning an address into a cheat | Desktop and Android; every system with searchable memory (NES, Game Boy / Color and the other cores, plugin platforms) |
| [Cheat codes](cheat-codes.md) | Game Genie, raw ROM codes, RAM codes, Pro Action Replay RAM writes, multi-codes, the cheat database, `.cht` import | NES only |
| [Cheat finder](cheat-finder.md) | The whole workflow end to end: search, watch, freeze, save as a cheat | NES (cheat export); search and freeze on all systems |

## Recording and replaying input

| Tutorial | What it covers | Systems |
|---|---|---|
| [TAS editor](tas-editor.md) | Piano roll, greenzone, markers, branches, recording, frame advance, `.nesmov` / `.fm2` / `.bk2` | Desktop, every system with a game |

## Looking inside a game

| Tutorial | What it covers | Systems |
|---|---|---|
| [Debugger](debugger.md) | Breakpoints, watchpoints, conditions and logpoints, stepping keys, trace log, symbols, code/data logger, status and the NES's PPU viewers | NES only (desktop window; Android debug screen) |
| [Debugging from an IDE](ide-debugging.md) | VS Code (Debug Adapter Protocol), Visual Studio, GDB, CLion, Ghidra and IDA; source lines from ca65, ELF/DWARF, RGBDS, WLA-DX, SDCC symbols; strict-hardware mode and the cycle profiler | Desktop; the systems of the debugger |
| [Viewers](viewers.md) | Memory, pattern and sprite, nametable or background layer, and audio viewers, for every system that offers them | NES, Game Boy, Game Boy Color (desktop) |
| [Chip studio](chip-studio.md) | The chip debugger (registers, writes, capture and loop), the chip studio tracker with its mixer and exports, and MIDI import | Desktop; the chips of the NES (and its expansions), Game Boy, Master System, Mega Drive, PC Engine, Super NES, MSX, C64 and Atari |
| [HD packs](hd-packs.md) | Using a pack, Record HD pack, the format beyond the NES, what is drawn where | NES, Super NES, Game Boy / Color, Game Boy Advance, Master System, Game Gear, Mega Drive (Sega CD, 32X) and PC Engine (CD-ROM², SuperGrafx) (desktop and Android) |

## Playing with others

| Tutorial | What it covers |
|---|---|
| [RetroAchievements](achievements.md) | Hardcore and softcore, and exactly what hardcore turns off |
| [Netplay](netplay.md) | Rollback window, input delay (auto), the statistics window, session speed, tuning |

## Managing games

| Tutorial | What it covers |
|---|---|
| [Library](library.md) | Library folders, index.csv versus scanned folders, the scan cache, filters and keys |
| [Patches](patches.md) | IPS / UPS / BPS, automatic same-name patches, patches inside zips, Super NES copier headers |

## Extending BeamRacer

| Tutorial | What it covers |
|---|---|
| [Writing a plugin](writing-a-plugin.md) | A short path through the platform plugin SDK using the Glimmer sample |

## Which tool runs where

Summary from the menus in the code (`src/NesEmu/MainForm.cs`, `src/NesAndroid/MainActivity.Menu.cs`). "NES only" items are hidden
while another system's game runs.

| Tool | Desktop menu | Android | Systems |
|---|---|---|---|
| RAM Search | Tools > RAM Search… (Ctrl+F) | Menu > Game > RAM search… | All (searchable memory) |
| Cheats | Tools > Cheats… | Menu > Game > Cheats… | All (the running system's codes, see [Cheat codes](cheat-codes.md#which-systems)) |
| Lua | Tools > Lua Script Window… (Ctrl+L) | Menu > Game > Lua script… | All (a few NES-only functions raise an error elsewhere) |
| TAS Editor | Tools > TAS Editor… and File > Movie > TAS Editor… (hotkey Ctrl+Shift+T) | none | All with a game (not the music player) |
| Movies | File > Movie | Menu > Movie & netplay | All (fm2 / bk2: see [TAS editor](tas-editor.md)) |
| Debugger | Debug > Debugger… (Ctrl+D) | Menu > Debug > Debugger / viewers… | NES; the processor debugger on the other systems ([Debug menu](../manual/menus-desktop.md#debug)) |
| Viewers | Debug > Memory, Pattern, Nametable and Audio viewers | Menu > Debug > Debugger / viewers… | The systems listed in the [Debug menu](../manual/menus-desktop.md#debug) |
| Chip Debugger | Debug > Chip Debugger | Menu > Debug > Debugger / viewers…, the Chips tab | NES, Game Boy / Color, Master System / Game Gear, Mega Drive, PC Engine, Super NES, MSX, C64, Atari 8-bit / 5200 |
| Chip Studio | Tools > Chip Studio… | Menu > Debug > Chip studio… | Independent of the game |
| Netplay | Netplay menu | Menu > Movie & netplay > Netplay… | See [Netplay](netplay.md) |
| RetroAchievements | Tools > RetroAchievements | Menu > RetroAchievements | See [RetroAchievements](achievements.md) |
| Library | File > Library… (Ctrl+Shift+O) | Menu > Game > Library… | All |
| Patches | File > Patch | Menu > Game > Patch (IPS / UPS / BPS) | All loaded through the ROM loader |
