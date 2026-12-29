# Netplay

[Manual contents](index.md)

Play with 2 to 5 players (5 only on the PC Engine, with its multitap) over a network or the internet. BeamRacer uses rollback netcode: each player's game runs
without waiting, predicts the other players' input, and corrects itself when the real input arrives. Desktop and Android
play together.

Systems: every system BeamRacer runs, except PC Engine CD-ROM² discs (not offered over netplay yet) and the music player:

| Systems | Notes |
|---|---|
| NES / Famicom | |
| Game Boy, Game Boy Color | both players run the host's model (a Color peer is refused by a Game Boy host) |
| Super NES | a game with MSU-1 files is refused as host; a joiner plays without them |
| Game Boy Advance | both sides need the same BIOS (the built-in one unless both chose their own) |
| SG-1000, Master System, Game Gear | |
| Mega Drive / Genesis, 32X | |
| Sega CD / Mega-CD | the disc is never sent (below) |
| PC Engine / TurboGrafx-16, SuperGrafx | up to 5 players with the multitap |
| Virtual Boy | the display mode (anaglyph, side by side...) is each player's own |
| Pokémon Mini | the host's BIOS is used when this side has it |
| Game & Watch | |
| MSX, MSX2 | the host's machine; region and FM unit come with the host's state |
| Commodore 64, VIC-20 | a disk set travels as its first disk |
| Atari 8-bit | a disk set travels as its first disk |
| FM Towns | nothing is sent: both sides open the same CD or floppy image |
| Plugin platforms (built in: Atari 2600, 5200, 7800, Lynx, Jaguar) | those whose plugin declares netplay support (`PlatformInfo.Netplay`, on unless the plugin turns it off) |

Every system above passes a rollback session on a simulated network with lag and lost packets in `NesTest coretest` (the
PC Engine with 5 players; the FM Towns only with the user's ROMs, FMTOWNS_ROMS), except two: the Sega CD, where only finding
the joiner's disc is checked (`NesTest segacdtest`), and the Jaguar, where netplay is untested (unverified). Play between two
apps over a real network is unverified for the systems from the Virtual Boy down.

A Sega CD disc is never sent: every player needs their own copy, found by the disc's identity (its table of contents and
first sectors) among the recent files and the library (desktop). An Android player can host a Sega CD game but cannot join
one yet.

## Hosting (desktop)

Load the game, then **Netplay > Host game…** ("Host netplay game"):

| Field | Choices |
|---|---|
| UDP port: | default 7845 |
| Players: | 2 players, 3 players (needs Four Score / multitap), 4 players (needs Four Score / multitap), 5 players (PC Engine multitap) |
| Netcode: | Rollback (up to 8 frames, recommended), Rollback, deep (up to 15 frames, slow PCs stutter), Delay-based lockstep (no rollback) |
| Input delay: | Auto (from ping), 0 frames ... 8 frames |
| Speed: | the session speed, a percentage (presets 75 / 100 / 125 / 150 / 200%) |
| (check box) | Send the game to players who don't have it. I have the right to share this file (e.g. homebrew or my own work). Shown when **Allow sending games to players (host)** (Settings > **Netplay**) is on; unticked every session. |

The dialog shows your LAN addresses: "For internet play forward the UDP port on your router and give your public IP to
the other players. ... You are player 1." Only the host needs to forward the port; the host relays everyone's input.

**Start** opens the lobby. Players who connect are listed; **Turn away waiting players** sends them away. The game starts
when all players are ready.

## Joining (desktop)

**Netplay > Join game…** ("Join netplay game"): **Host address** "Enter the host's IP address (optionally host:port).
The host's game is looked for in your library and recent files (any dump of it: header or zip do not matter) and loaded;
a patch the host plays with is sent to you. Your controller 1 becomes the player number the host gives you (2-4)." Then
**Connect**. You do not need to load the game first.

The cross-platform desktop app (preview) has the same **Netplay** menu and Host / Join windows, statistics and session
speed, and plays with the Windows app (the protocol is shared); it was tested against itself on one PC (unverified between
two computers, and between it and the Windows app).

## Android

☰ > **Movie & netplay** > **Netplay…** opens "Netplay (rollback, 2-5 players)": **Host** / **Join**, the address
("Host address, e.g. 192.168.1.20:7845"), **Input delay**, **Netcode**, **Players**, **Speed**, **Turn away waiting
players** and **Disconnect**. Android hosts cannot offer to send the game, and the store build cannot receive one (see
[Installing](installing.md#installing-the-apk)).

## Game matching

The host announces its game by system and a content hash that ignores headers and containers, plus title, region and
revision.

- The joiner's recent files and library folder are searched for any equivalent dump (another header, no header, zipped).
- The joiner's copy is rebuilt to match the host's exactly, and checked (CRC and SHA-256) before the session starts.
- Names: with a folder in **Game names from No-Intro DATs** (Settings > **Library and folders**, also on the **Netplay**
  page: "A folder of No-Intro .dat files: netplay names the game the same on every side.") games are named from the DATs
  (title, region, revision); otherwise from the file name.
- Without a match the joiner is told what is needed, for example: You need "Title" (Region) (Revision) for the NES to
  join this game, with the host's file name.

## Patches

When the host plays a patched game (IPS / UPS / BPS: chosen, next to the ROM or in its zip), the patch (at most 16 MB) is
sent and applied to the joiner's own copy, and the result is checked against the host's. The joiner is asked "Keep the
patch?":

- **Yes**: "it is saved in BeamRacer's data folder (not next to your ROMs) and the patched game gets its own library entry
  and saves" (the `netplay-patches` folder).
- **No**: "use it for this session only (nothing is saved, the game is closed when the session ends)."

## Sending the game (desktop hosts)

With **Allow sending games to players (host)** (Settings > **Netplay**) on (the default) and the box ticked in the Host dialog, a joiner
without the game is shown the offer ("BeamRacer - netplay: receive the game?") with the game's name, file, system, size and
SHA-256, and "Only accept games you may play, for example homebrew the host made." A received game:

- is kept in memory for the session only: nothing of it is saved (no battery save either), no recent-files or library
  entry, no states, cheats or achievements;
- must match the announced SHA-256;
- has a size limit per system: NES 4 MB, Game Boy / Color 8 MB, Super NES 8 MB, GBA 32 MB, Sega 8-bit 4 MB, Mega Drive 10
  MB, 32X 8 MB (a Sega CD disc: never), Virtual Boy 4 MB, Pokémon Mini 2 MB, Game & Watch 64 KB, PC Engine and SuperGrafx 4 MB.

## Rollback window and input delay

- **Rollback (up to 8 frames, recommended)**: the game corrects up to 8 frames of wrong predictions.
- **Rollback, deep (up to 15 frames, slow PCs stutter)**: for long distances; each corrected frame costs a full emulated
  frame.
- **Delay-based lockstep (no rollback)**: every game waits for every input.
- **Input delay**: Auto (from ping) keeps rollbacks to about 3 frames; 0 to 8 frames by hand. More delay means fewer
  rollbacks but more lag.

**Netplay > Statistics…** shows: Player, Playing with, Input delay, Netcode, Session speed, Rollback now, Rollbacks,
Rollback cost, ping and frame advantage.

How a rollback re-runs frames from a snapshot is drawn in [Speed](speed.md#run-ahead) (the diagram under Run-ahead).

## Session speed

The host picks one speed for everyone, 50% to 300%: in the Host dialog, **Netplay > Session speed** (50%, 75%, 100%, 125%,
150%, 200%, 250%, 300%), or on Android in the Netplay screen and ☰ > **Speed** > **Netplay session speed (host)**.
The host can change it while playing; every player switches on the same frame. Music keeps its pitch. The host's **Run 50
Hz games at 60 Hz** choice applies to the whole session.

Local speed, fast-forward, slow motion and rewind are off during netplay.

## What is refused

- Speeds below 100% when a player is in RetroAchievements hardcore: "Speeds below 100% are not allowed in
  RetroAchievements hardcore mode".
- A different protocol version: "Protocol version mismatch (host X, you Y)". Both players need the same netplay protocol
  (this version uses protocol 30).
- A plugin platform the joiner does not have, or one without netplay support.
- A Super NES game with MSU-1 files beside it, on the host's side: "This Super NES game plays MSU-1 files beside it (...). Netplay
  can't check that both players have the same files, so this game can't be hosted." A joiner plays such a game without its
  files (see Opening games).
- During netplay: save states, movies, the TAS editor, the debugger and code/data logger, frame advance, rewind, local
  speed changes ("Not available during netplay").
- Other messages: "The host turned you away", "The host ended the game", "... is not responding".

During netplay, the Game Boy Camera sees the test pattern on every side, and the menu does not pause the game on Android
("pausing one side would stall the other player").

## Command line (desktop)

`BeamRacer.exe <game> --netplay-host <port>` or `--netplay-join <host:port>` start a session directly (meant for testing).

Next: [Recording](recording.md)
