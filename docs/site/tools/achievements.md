# RetroAchievements: hardcore and softcore

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

BeamRacer earns RetroAchievements.org achievements and leaderboard entries. You play in **softcore** (everything allowed) or
**hardcore** (no tools that would make it easier; unlocks count for the hardcore rankings). This page lists exactly what
hardcore changes, from the code: `src/NesCore/Achievements/AchievementSession.cs`, `src/NesEmu/MainForm.Achievements.cs`,
`src/BeamRacer.Host/EmulatorHost*.cs`, `src/NesAndroid/MainActivity.Achievements.cs` and `src/NesAndroid/EmulatorHost*.cs`.

## Getting started

Desktop: Tools > RetroAchievements > Log in… (the dialog "RetroAchievements login" asks for **Username** and the password;
only the API token the server returns is kept). Then load a game. The menu then reads "RetroAchievements: <user>" and offers
Switch user…, Your profile on RetroAchievements.org, Game page on RetroAchievements.org, **Hardcore mode**, Remove Windows
notification registration and Achievements & leaderboards… (the Windows app; the unlock sound and where notifications
show are on File > Settings… > Achievements; the cross-platform app has a Notifications submenu instead).

Android: Menu > RetroAchievements: **Log in…**, Switch user…, **Achievements…**, Profile (web), Game page (web) and the
**Hardcore mode** switch.

## Softcore versus hardcore

| | Softcore | Hardcore |
|---|---|---|
| Achievements | unlock (softcore) | unlock (hardcore) |
| Leaderboards | not submitted (listed as "hardcore only") | submitted |
| Mastery popup | "Completed <game>" | "Mastered <game>" |
| Tools | all | restricted (below) |

Achievements already unlocked in hardcore also count as unlocked in softcore, not the other way round.

## When hardcore rules apply

Hardcore is **active** only when all of these hold (`AchievementSession.HardcoreActive`):

1. the Hardcore mode setting is on,
2. you are logged in,
3. a game with achievements is loaded (or still loading).

So a game without an achievement set, or playing while logged out, runs without restrictions even with the setting on.

Turning hardcore **on** while such a game runs restarts it after a confirmation that starts with the caption quoted below,
then "Unsaved progress is lost." On the desktop it also closes the Debugger, Code/Data Logger, RAM
Search, Memory Viewer, TAS Editor and Lua windows, stops a running Lua script and a movie, and puts slow motion back to 100%.
The notice "Hardcore mode: the game was restarted" follows. The window title gets "[RetroAchievements hardcore]".

## Exactly what hardcore blocks

| Feature | Desktop | Android | What you see |
|---|---|---|---|
| Loading save states | blocked (saving still works) | blocked | "Loading save states is disabled in RetroAchievements hardcore mode" |
| Rewind (hold) | off (no rewind buffer) | off | - |
| Frame rewind (Shift+F6) | blocked | (no such key) | "Frame rewind is disabled in RetroAchievements hardcore mode" |
| Frame advance | blocked | blocked (also the TAS bar) | "Frame advance is disabled in ..." |
| Slow motion (speed below 100%) | blocked; a running slow speed is raised to 100% | blocked | "Slow motion is disabled in ..." |
| Fast-forward | allowed | allowed | - |
| Run 50 Hz games at 60 Hz | allowed (it only speeds up) | allowed | - |
| Cheats (window) | blocked | blocked | "Cheats is disabled in ..." |
| Cheat codes and freezes already set | not applied (ROM codes, RAM codes and RAM-search freezes) | not applied | - |
| RAM search | blocked | blocked | "RAM search is disabled in ..." |
| Memory viewer and memory editing | blocked | blocked (whole Debug screen) | "The memory viewer is disabled in ...", "Memory editing ..." |
| Debugger, Code/Data Logger | blocked | blocked | "The debugger is disabled in ..." |
| Pattern, nametable, status, audio viewers | allowed (read-only) | blocked (part of the Debug screen) | - |
| Lua script window | blocked | blocked | "Lua scripting is disabled in ..." |
| Lua memory writes and state loads (from a script) | refused | refused | "disabled in RetroAchievements hardcore mode" |
| Movie playback | blocked | blocked | "Movie playback is disabled in ..." |
| TAS editor | blocked | (no TAS editor) | "The TAS editor is disabled in ..." |
| Overclock CPU (reduce slowdown) (NES) | turned off | turned off | - |
| Overclock CPU | turned off | turned off | "Overclock CPU - off in hardcore mode" (the menu label) |
| Netplay below 100% | the host cannot pick it; a hardcore guest is refused by a slower session | same | "Speeds below 100% are not allowed in RetroAchievements hardcore mode" |
| Plugin commands that change the emulation | blocked | *(unverified on Android)* | "<command> is disabled in RetroAchievements hardcore mode" |

The desktop messages appear in the status bar ("... is disabled in RetroAchievements hardcore mode"), and the achievement
overlay shows "Hardcore mode: <feature> is disabled in hardcore mode".

The one caption, shared by the desktop confirmation and Android's switch (`HardcoreRules.Caption` in `NesCore`):
"Hardcore: no save-state loading, rewind, slow motion, frame advance, cheats, movie playback, Lua, RAM search, the TAS editor, the debugger, the memory viewer, the code/data logger, overclock, reduce slowdown and plugin commands that change the game. Turning it on restarts the game."

On the desktop the menu items that hardcore turns off are greyed out while it is on, with " - off in hardcore mode" added to
their labels (Tools, Debug, File > Load state, Emulation > Frame advance, Frame rewind, Rewind and the speeds below 100%,
Movie > Play, Play from start and the TAS editor, Emulation > Speed > Slow motion); in the Settings window the Overclock
CPU rows are greyed with "Off in hardcore mode.". Ctrl+F, Ctrl+L and Ctrl+D are refused with the same message. Their menu description says the rest.

## Also true in softcore

- Nothing unlocks while a movie plays or the TAS editor drives the game: recorded input is not evaluated.
- Run-ahead and netplay rollback re-simulations are not evaluated either (only real frames are).
- Logging out ends the game's achievements at once; unlocks earned offline wait in a queue
  (`achievements/pending.json`) and are only sent while the user who earned them is logged in.

## Tips

- Want to practise a hard part with save states, then go for the unlock? Practise in softcore, switch hardcore on (the game
  restarts), and play the real run.
- Recording a movie is not blocked; playing one back is.
- Saving a state in hardcore is allowed; you can load it after switching hardcore off.
