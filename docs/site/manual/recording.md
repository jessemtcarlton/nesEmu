# Recording

[Manual contents](index.md)

Screenshots, video recordings and input movies.

## Screenshots

- **F12** or **File > Screenshot**: the game's own picture as PNG (an HD pack's picture at its full resolution).
- **Shift+F12** or **File > Screenshot (as displayed)**: the picture as displayed, with filter and frame.
- Saved to `Screenshots` in the data folder as `<game>_<yyyyMMdd_HHmmss_fff>.png` (`_filtered` added for filtered ones);
  the status bar shows "Screenshot saved: <path>". **File > Open screenshots folder** opens it.
- With the Lua window's **Overlay in screenshots** on, a script's drawing is included.
- Screenshots stay 8-bit sRGB on HDR displays.
- Android: ☰ > **Game** > **Screenshot** (or the **Screenshot** hotkey); saved to `Pictures/BeamRacer` ("Screenshot
  saved: ...").

## Video recording

Both apps record the game to an MP4 (H.264 video, AAC sound) from the emulator's own pictures and sound, never from the
screen.

### Desktop

- **File > Record video…** chooses the file; **Stop video recording** ends it.
- **Ctrl+F12** ("Record video (start / stop)") starts a recording straight into `Videos\BeamRacer` with a dated name, or
  stops the running one.
- While recording, a magenta "REC 0:42" shows in the status bar (with dropped frames, if any).
- **File > Settings… > Recording** ([the Settings window](settings-window.md#recording); **File > Video options** opens it):
  - Picture: **Raw pixels** (sharp, scaled console picture) or **As displayed (filter and TV frame)**. "(As displayed uses
    the CPU filters: no CRT curvature; HD packs and script drawing are not recorded)".
  - **Size 1x** to **Size 4x** (default 3x).
  - **Quality: Small file**, **Good**, **High** (default), **Best**.
  - **Record sound** (on by default).
- **File > Open videos folder**.
- Windows N and KN editions need the Media Feature Pack for the H.264 encoder; without it BeamRacer says "Windows has no
  encoder for ... On Windows N / KN editions install the Media Feature Pack".
- The cross-platform desktop app (preview) has the same File menu items, hotkey, REC field and Render movie to video on
  Windows, with the same Media Foundation encoder; its video options are in **Settings > Recording** (File > Video options
  opens that page for one release). On Linux and macOS it has no video encoder yet: the items are greyed out
  with " - no video encoder on this system yet" (unverified: those builds are not run here).

### Android

☰ > **Video recording**: **Record video** / **Stop recording (m:ss)**. ☰ > **Settings…** > **Recording**: **Picture** (Raw
pixels, As displayed); **Size** (1x to 4x, default 2x); **Quality**; **Record sound** (fixed while a video records). "Saved to Movies/BeamRacer as MP4 when you stop." A REC indicator
shows under the menu button. Leaving the app stops and saves the recording. A **Record video (start / stop)** hotkey can be
bound to a controller.

### What is recorded

- One video frame per emulated frame, at the console's exact rate (for example 60.0988 fps for an NTSC NES). The sound is
  the console's own, before speed and pitch changes.
- So a recording made at fast-forward or in slow motion plays back at normal speed; frames shown while rewinding are not
  recorded; a pause is cut out; frame advance records each frame once.
- A recording stops and is saved when the game changes or the app closes.

## Render a movie to video

**File > Render movie to video…** plays an input movie (`.nesmov`, FCEUX `.fm2` or BizHawk `.bk2`) of the open game on a
console of its own, as fast as the machine allows, into an MP4. A progress window ("Movie render") shows "Frame N of M
(...%), ... frames a second; about ... left" with **Cancel**; a cancelled render deletes its partial file.

## Input movies

Movies record your controller input, so a play-through can be replayed exactly. Desktop **File > Movie**:

- **Record from power on…** and **Record from now…** write a `.nesmov`.
- **Play (.nesmov / FCEUX .fm2 / BizHawk .bk2)…**, **Play from start** (Ctrl+Shift+P), **Stop**.
- **Read-only playback** (Ctrl+Shift+R, on by default): off, loading a state during playback continues recording from there
  (rerecording).
- **Export last movie as FCEUX .fm2…**, **Export last movie as BizHawk .bk2…**.
- The status bar and the on-screen movie mode (/) show REC, PLAY RO or RW.

Android: ☰ > **Movie & netplay**: **Record from power on…**, **Record from now…**, **Play (.nesmov / .fm2)…**,
**Stop**, **Read-only playback**, **Export last movie as .fm2…** (NES).

Movies are not available during netplay, and playback is refused in RetroAchievements hardcore. Movies from power-on
store the console revision and the BIOS. For frame-by-frame editing see the TAS editor in the
[tool tutorials](../tools/index.md).

Next: [NSF player](nsf-player.md)
