# RetroAchievements

[Manual contents](index.md)

BeamRacer can earn [RetroAchievements](https://retroachievements.org) (a free account on that site is needed) for every
system it runs: NES / Famicom (and FDS), Game Boy, Game Boy Color, Super NES, Game Boy Advance, SG-1000, Master System,
Game Gear, Mega Drive / Genesis, 32X, Sega CD / Mega-CD (console 9; the disc is identified by its first 512 bytes, as
RetroAchievements does), PC Engine / TurboGrafx-16 and SuperGrafx (both RetroAchievements console 8; the
hash skips a 512-byte copier header), plus plugin platforms that declare a RetroAchievements console.

## Logging in

- Desktop: **Tools > RetroAchievements > Log in…** opens "RetroAchievements login" with **Username** and **Password**.
  "Your password is sent once to retroachievements.org to get a login token; only the token is saved."
- Android: ☰ > **RetroAchievements** > **Log in…**.
- When logged in the menu reads "RetroAchievements: <user>", and its first line "Logged in as <user> - hardcore - <points>
  points (<n> softcore)".
- **Log out**, and **Switch user…**: "Log out and log in as someone else. Unlocks still waiting to be sent stay with the
  user who earned them."
- If the token expires: "RetroAchievements: please log in again (...)". Without a connection: "RetroAchievements: offline
  (...)". Unlocks earned offline are queued (`achievements\pending.json` in the data folder) and sent later.

When a game loads, BeamRacer identifies it by its hash and fetches its achievement set. A game without a set shows "No
achievements for this ROM (hash ...)" in the achievements window.

## Hardcore and softcore

**Tools > RetroAchievements > Hardcore mode** (Android: **Hardcore mode** toggle). Off means softcore.

From the menu: "Hardcore: unlocks count for the hardcore leaderboards. Save-state loading, rewind, cheats, slow motion,
frame advance, movie playback, the TAS editor, Lua memory writes, the debugger and memory tools are disabled. Turning it
on restarts the game." BeamRacer asks first: "Turning on hardcore mode restarts the game (power cycle). Unsaved progress is
lost."

In hardcore:

| Disabled | Still allowed |
|---|---|
| loading save states | saving states |
| rewind and frame rewind | fast-forward and speeds above 100% |
| slow motion and speeds below 100% | Run 50 Hz games at 60 Hz |
| frame advance | pause |
| cheats | screenshots and video recording |
| movie playback, the TAS editor | display settings, filters, frames |
| Lua: the Lua window cannot be opened; a running script's memory writes and state loads are refused | the PlayStation's picture enhancements (they change only the picture) |
| the debugger, code/data logger, memory viewer, RAM search | |
| the IDE debug server and the GDB server (stopped when hardcore starts), strict hardware mode, the profiler | |
| Overclock CPU (reduce slowdown) on the NES (turned off) | |
| netplay sessions below 100% | |

A refused action says "<feature> is disabled in RetroAchievements hardcore mode". The title bar shows "[RetroAchievements
hardcore]".

## The achievements window

**Tools > RetroAchievements > Achievements & leaderboards…** (Android: **Achievements…**).

![The achievements window: the game's achievements with their status and points, and the leaderboards tab](../img/manual/achievements-window.png)

- **Achievements**: Achievement, Description, Points, Status (Locked, Unlocked, Unlocked (hardcore), Softcore only,
  Unsupported).
- **Leaderboards**: each leaderboard and the current attempt.
- "Double-click an achievement or leaderboard (or right-click it) to open its page on RetroAchievements.org."
- **Your profile on RetroAchievements.org** and **Game page on RetroAchievements.org** in the menu (Android: **Profile
  (web)**, **Game page (web)**).

## Notifications

Windows app: **File > Settings… > Achievements** ([the Settings window](settings-window.md#achievements)):

- **Achievement notifications**: **Windows notifications** (default): unlocks, mastery, leaderboard entries and the game
  summary as Windows notifications (with the badge). Progress and leaderboard attempts stay in the game window. While a
  full-screen game or Do not disturb holds Windows notifications back, the popup is shown in the game window too. **In the
  game**: popups drawn over the picture. **Both**.
- **Unlock sound** (on by default) plays a sound on an unlock.
- **Tools > RetroAchievements > Remove Windows notification registration** deletes the one registry key BeamRacer writes
  for notifications (`HKCU\Software\Classes\AppUserModelId\...`); achievements then show in the game window.

Android shows achievement popups in the game screen.

The cross-platform desktop app (preview) has **Tools > RetroAchievements** with the user line, **Log in…** / **Log out**,
**Switch user…**, the profile and game pages, **Hardcore mode** and **Achievements & leaderboards…** (the same window as the
Windows app's) and **Notifications**: Windows notifications, In the game window, Both, and **Remove Windows notification
registration**. On Windows
its notifications are the same Windows notifications; on Linux and macOS popups show in the game window (the other choices
say "Windows only"). It has no **Unlock sound**.

## Netplay

Netplay works with RetroAchievements. Players in hardcore cannot play below 100% speed: a hardcore guest is refused by a
slower session, and the host cannot slow a session with a hardcore player below 100%.

Next: [Netplay](netplay.md)
