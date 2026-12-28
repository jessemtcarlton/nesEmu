# NSF player

[Manual contents](index.md)

NSF files hold NES and Famicom music ripped from games, with the game's own sound code. BeamRacer plays them on its NES
core, so they sound as the console played them, including the expansion sound chips.

Open an `.nsf` or `.nsfe` file like a game (File > Open ROM…, drag and drop, the library, or Android's Open ROM…). The
picture area becomes the player.

![The desktop NSF player: track list, transport buttons, repeat mode, the channel list for muting and the timeline](../img/manual/nsf-player.png)

## What it plays

- NSF, NSF2 and NSFe files; NTSC and PAL tunes.
- Expansion sound: VRC6, VRC7, FDS, MMC5, Namco 163, Sunsoft 5B.
- Title, artist and per-track names and lengths when the file has them ("Unknown artist" otherwise; tracks without names
  are "Song N").

## Desktop controls

- **⏮ Prev**, **▶ Play** / **⏸ Pause**, **Next ⏭**.
- Repeat: **Play list once**, **Repeat list**, **Repeat track**.
- **Channels (untick to mute)**: Pulse 1, Pulse 2, Triangle, Noise, DMC and the expansion chip's channels.
- Timeline: "Click or drag to seek; right-click for loop points; arrow keys move 5 s. Red marks: the output clips there."
  Home and End jump to the start and end.
- **A–B** loop: "the first click sets A here, the second sets B, the third clears. Right-click the bar to set A or B
  anywhere." **Clear A–B**.
- **CLIP** light: "lights when the output goes past full scale".
- **Export WAV…** saves the whole track as a WAV file; **Export clip…** saves the A–B part. **Cancel export** stops it.
- **Audio viewer…** opens the NES audio viewer on the music (the Windows app; the cross-platform app has no audio viewer
  yet, so its player leaves the button out).

## Android

The same player in the game screen: Previous, Play / Pause, Next, **Repeat: off** / **Repeat: list** / **Repeat: track**,
channel muting, A–B loop with **Set B** and **Clear A–B**, CLIP light, **Export WAV…** and **Export clip…**. The
music keeps playing in the background, with "NSF music player controls" in a media notification ("Music playback").

## Notes

- Rewind, run-ahead, Reduce slowdown and Run 50 Hz games at 60 Hz do not apply to NSF playback.
- Video recording is refused ("The NSF player has no picture to record"); use **Export WAV…** instead.

Playlists, and the other systems' music formats, are in the [music player](music-player.md). **Add to playlist...** (right of the seek bar) adds the
playing track to a playlist (a new one or an existing `.m3u`) for it.

Next: [Music player](music-player.md)
