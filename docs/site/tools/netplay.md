# Netplay with rollback

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

BeamRacer's netplay is GGPO-style rollback netcode for 2-5 players over UDP (5 on the PC Engine, with its multitap). Each side predicts the other players' input
(the last known input repeated), runs the game at once, and when a real input differs from the prediction it loads the snapshot
of that frame and re-simulates to the present, silently. Only the newest frame is shown and heard.

Code: `src/NesCore/Netplay.cs`, `src/NesCore/NetplayTransport.cs`, `src/NesCore/Netplay.Content.cs`,
`src/NesEmu/MainForm.Movie.cs` (Netplay menu and dialogs), `src/NesEmu/MainForm.Pal60.cs` (session speed),
`src/NesAndroid/NetplayActivity.cs`.

## Which systems

Games of every built-in system can be carried except Virtual Boy, Pokemon mini and Game & Watch games, and plugin platforms
that do not declare netplay support (`NetplayGameOffer.Unsupported`). Every player needs the same system and, for the Game Boy,
the same model. Desktop and Android play together.

## Hosting (desktop)

1. Load the game. Netplay > Host game…. The dialog "Host netplay game" shows your LAN addresses.
2. Fill in:

   | Field | Choices |
   |---|---|
   | **UDP port** | default 7845 |
   | **Players** | 2 players - 3 players (needs Four Score) - 4 players (needs Four Score) |
   | **Netcode** | Rollback (up to 8 frames, recommended) - Rollback, deep (up to 15 frames, slow PCs stutter) - Delay-based lockstep (no rollback) |
   | **Input delay** | Auto (from ping) - 0 frames ... 8 frames |
   | **Speed** | 75% - 100% - 125% - 150% - 200%, or type a percentage 50-300 |

3. Optionally tick "Send the game to players who don't have it. I have the right to share this file (e.g. homebrew or my own
   work)." (shown when Settings > Netplay > Allow sending games to players (host) is on; it is unticked every session).
4. **Start**. Waiting players can be removed with **Turn away waiting players**.

For internet play only the host forwards the UDP port on the router; the host relays everyone's input.

## Joining (desktop)

Netplay > Join game…, enter the host's address (optionally `host:port`), **Connect**. You do not need the game loaded: the
host announces its game and BeamRacer looks for any dump of it (another header, no header, zipped) in your recent files and
library folder. A patch the host plays with is sent to you. Without a match you are told what you need:
`You need "Title" (Region) (Revision) for the NES to join this game - ...`. Your controller 1 becomes the player number the host
gives you (2-4).

Android: Menu > Movie & netplay > Netplay…, screen "Netplay (rollback, 2-5 players)" with buttons **Input delay**, **Netcode**,
**Players**, **Speed**, and **Host game** / **Join game**, **Disconnect**. The status line there shows the same statistics as the
desktop window.

## The settings, explained

### Rollback window

How many frames the game may run ahead of the confirmed input. When a late input arrives, up to that many frames are
re-simulated. Default **8** ("Rollback"), **15** ("Rollback, deep"), or **0** ("Delay-based lockstep": the game waits for
every input, like old netplay).

Each re-simulated frame costs a full emulated frame of CPU time. A deep window covers worse connections but a slow PC cannot
re-run 15 frames inside one 16.6 ms frame, hence "slow PCs stutter".

### Input delay

Your own input is applied this many frames later, on every side, which gives the network time to deliver it. More delay means
fewer rollbacks but more input lag.

**Auto (from ping)** picks the delay from the measured round-trip time when the session starts (`AutoDelay`):

- Rollback: hide about half the one-way latency with delay, but never leave more than about 3 frames for rollback to cover
  (fewer when the window is small). Minimum 1, maximum 8.
- Lockstep: delay covers the whole one-way latency plus one frame.

Worked numbers for an NTSC game (about 16.6 ms per frame) and the default window of 8:

| Ping (round trip) | One way, in frames | Auto delay (rollback) | Auto delay (lockstep) |
|---|---|---|---|
| 30 ms | 0.9 | 1 | 2 |
| 60 ms | 1.8 | 1 | 3 |
| 100 ms | 3.0 | 2 | 5 *(4 if the ping is a little under 100 ms)* |
| 200 ms | 6.0 | 4 | 8 (the maximum) |

### Session speed

The host picks one speed for everyone, 50-300% (Netplay > Session speed offers 50, 75, 100, 125, 150, 200, 250, 300%). The
host can change it while playing; the change is scheduled for a frame a little ahead of every player, and all of them switch
on that frame. Speed is pacing only, so rollback and the desync check are unaffected and the music keeps its pitch. The local
speed and fast-forward controls are off during netplay. Players in RetroAchievements hardcore cannot play below 100%. The
host's "Run 50 Hz games at 60 Hz" choice also applies to everyone.

## The statistics window

Netplay > Statistics… opens "Netplay statistics":

| Line | What it tells you |
|---|---|
| Player | your number of the total, "(host)" for the host |
| Playing with | the other player(s) |
| Ping | round trip in ms |
| Input delay | frames |
| Netcode | "rollback, window N frames" or "delay-based lockstep" |
| Session speed | percent, frames per second, a pending change and its frame |
| Rollback now | rolled-back frames per frame recently (last rollback depth) |
| Rollbacks | count, frames re-run, deepest |
| Rollback cost | average and worst time spent re-simulating, ms |
| Frame advantage | how far you run ahead of the others; "(slowing x%)" while time sync slows you down (up to 8%) |
| Stalls | times the game had to wait for input |
| Frame | current and confirmed frame |
| Packets | sent and received |
| In sync (N checks) / DESYNC at frame N! | the result of the desync check every 60 confirmed frames |

## Tuning advice

Grounded in the code above and the README:

1. **Start with the defaults**: Rollback (8), Input delay Auto. Auto already aims for "about 3 frames of rollback at most".
2. **Stutter or slow-down on one PC**: look at **Rollback cost** and **Rollback now**. If the worst cost approaches a frame
   (16 ms at 60 Hz), raise **Input delay** by 1-2 frames (fewer rollbacks), or stay off "Rollback, deep".
3. **Characters jump or teleport**: rollbacks are deep (see **Rollbacks**, "deepest"). One more frame of input delay trades
   a little lag for smoother motion.
4. **Many Stalls**: the other side is behind or packets are being lost; the window is too small for the connection. Raise the
   input delay, or choose the deep window on fast PCs.
5. **Frame advantage far from 0 for long**: one machine runs fast; time sync slows the side that runs ahead by up to 8%. Check
   that both PCs keep full speed outside netplay.
6. **Lockstep** is for very good LAN links or very slow devices; it never rolls back, but every frame waits for all inputs.
7. **DESYNC**: both sides must run the same game data (the session checks CRC and SHA-256 of the image after patches before it
   starts). Cheats and RAM-search freezes are switched off automatically during the session. Reconnect after a desync.

## What netplay turns off

From the checks in the desktop code: saving and loading states ("Save states are not available during netplay"), rewind,
movies, the TAS editor and frame rewind, the debugger and the code/data logger ("Not available during netplay"), Reset ("Reset
is not available during netplay"), changing the console revision, plugin commands that change the emulation, the local speed and
fast-forward, cheats and freezes (restored afterwards), and the NES's Overclock CPU (reduce slowdown). See also the [user manual](../manual/index.md).
