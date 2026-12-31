# Sound

[Manual contents](index.md)

## Stereo or mono

- Settings > **Sound** > **Sound**: Stereo (default) or Mono (desktop: **File > Settings…**; Android: ☰ > **Settings…**).
- The Windows app also has **Emulation > Sound > Stereo** or **Mono (one speaker)**.

| System | Sound |
|---|---|
| NES / Famicom, FDS, NSF | mono (the console is mono either way) |
| Game Boy, Game Boy Color | stereo |
| Super NES | stereo |
| Game Boy Advance | stereo |
| Game Gear | stereo (its sound chip can place each channel left, right or both) |
| SG-1000, Master System | mono (FM unit included) |
| Mega Drive / Genesis, 32X | stereo |
| Sega CD / Mega-CD | stereo: the Mega Drive's sound plus the PCM chip's eight channels and CD audio |
| Plugin platforms | as the plugin produces it |

**Stereo** plays the left and right channels as the console made them. **Mono** mixes left and right to the middle:
"nothing is lost on a single speaker or one earphone". Video recordings keep the console's own channels whatever you choose.

## Volume and mute

- Settings > **Sound** > **Volume** and **Mute** (desktop and Android).
- The Windows app also has **Emulation > Sound > Volume** (100% to 0% in steps of 10%; the menu shows the level) and
  **Mute**. The Sound menu stays open on a choice, so levels can be tried while the game plays.
- Hotkeys (unbound by default): **Volume up**, **Volume down** and **Mute / unmute**. The new level shows in the picture
  for two seconds on the desktop and in a short message on Android.

The volume and mute are kept in the settings. They change only the sound you hear: video recordings, save states and
movies are the same at any volume. Mute keeps the volume, so unmuting brings back the same level.

## Speed and pitch

**Pitch-corrected audio at other speeds** (Settings > **Sound**), on by default: "Away from 100% speed the sound keeps
its pitch instead of speeding up or slowing down." Fast-forward and slow motion are time-stretched; off, they are muted.

- With **Run 50 Hz games at 60 Hz**, the music plays faster but keeps its pitch, even with pitch correction off.
- In a netplay session at another speed, the music keeps its pitch.
- Sound is muted while rewinding.

## Mega Drive and Master System sound options

- **Emulation > Mega Drive / Genesis > Low-pass filter (Model 1 sound)** (on by default): the first Mega Drive model's
  softer, filtered sound.
- **Ladder effect (Model 1 FM)** (on by default): the Model 1's FM chip distortion that some music relies on.
- **Emulation > Master System / Game Gear > FM sound unit** (on by default): the Japanese Master System's FM sound, for games
  that support it.

## Super NES and PlayStation sound interpolation

The Super NES's sound chip (the S-DSP) and the PlayStation's (the SPU) read between a sample's points with a 4-point Gaussian
filter, which rolls off the highs: part of their soft, slightly muffled sound. **Sound interpolation** chooses how the voices
read between their samples for what you hear:

- **Gaussian (console)**, the default: the console's own filter, bit for bit.
- **Cubic**: a curve through the samples (Catmull-Rom); crisper.
- **Sinc**: an 8-tap windowed sinc; keeps the most of the highs the samples hold and filters out their mirror images.
- **None / linear**: a straight line between the samples; crisp, but its extra highs above about 12 kHz are partly mirror
  images of the samples rather than their own sound (unverified: from the theory, not measured apart; on ActRaiser it adds 4.2 dB at 12-16 kHz where sinc adds 2.2 dB).

Where: **Emulation > Super NES > Sound interpolation** and **Emulation > PlayStation > Sound interpolation** on the desktop;
Settings > **Super NES**, **PlayStation** or **Sound** in the Settings window and on Android; the libretro cores' **Sound
interpolation** option. The Super NES choice also plays in the [music player](music-player.md) for SPC files. In the apps a
change is heard at once; the libretro option applies at the next game load.

Only the sound you hear changes. What the game can read stays as the console makes it with the Gaussian filter: the voices'
output and envelope registers, the pitch modulation, and the echo (Super NES) or reverb (PlayStation), whose buffer is in
the sound chip's memory, so the echo and reverb are heard as the console made them. Save states, movies, netplay and
RetroAchievements hardcore mode are unaffected and the setting is allowed in all of them.

On games measured (ActRaiser, Crash Bandicoot), the bands below 2 kHz stay within 0.6 dB; sinc raises 4-8 kHz by about
1.5-2.7 dB and 8-16 kHz by 2-4 dB over Gaussian.

## Channels and mixing (NES)

The NES APU's channels (and the Game Boy's four) can be watched in **Debug > Audio Viewer**, which can also mute a channel for the host's output (refused in hardcore mode and during netplay). In the [NSF player](nsf-player.md), "Channels (untick to
mute)" mutes single channels.

## Latency

There is no latency setting in either app: it is tuned automatically.

- **Desktop**: WASAPI shared mode, event-driven (one device period, typically 10 ms). The emulation is paced to keep a
  small queue; if the sound breaks up during play, the target grows by one period (at most 100 ms), and after 30 seconds
  without a gap it shrinks again. When the default output device changes, the stream reopens on the new one. If WASAPI cannot
  open, BeamRacer falls back to the older waveOut path with a longer queue (about 93 ms).
- **Android**: a low-latency AudioTrack with the same kind of automatic tuner. **Lock to display refresh (smooth, audio
  rate control)** (Settings > **Video output**) keeps the picture locked to the display and adjusts the sound rate slightly.

Run-ahead does not add sound latency; it reduces the delay between a button press and the picture and sound reacting to it
(see [Speed](speed.md#run-ahead)).

If the sound crackles, see [Troubleshooting](troubleshooting.md#audio-crackle-or-gaps).

Next: [Firmware](firmware.md)
