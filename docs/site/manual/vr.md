# VR and Cardboard

[Manual contents](index.md)

Some games were made to be seen in 3-D: every Virtual Boy game, and the games for the Famicom 3D System and the Master System
3-D glasses. BeamRacer shows them in 3-D in a VR headset (desktop) or a Cardboard-style phone viewer (Android), and as an
anaglyph or a side-by-side pair on an ordinary screen. Every other game can be played on a big virtual screen in the
headset or the viewer, the same picture to both eyes.

## 3-D games

| Games | How they pick the eye | In the window / on the phone |
|---|---|---|
| Virtual Boy | two displays, one per eye | Emulation > Virtual Boy > Display (desktop), ☰ > Settings… > Virtual Boy > Display (Android) |
| Famicom 3D System (Famicom Grand Prix II: 3D Hot Rally, JJ, Highway Star, Falsion, Attack Animal Gakuen, Cosmic Epsilon) | each frame is for the eye the game selects through `$4016` | Emulation > 3-D glasses (desktop), ☰ > Settings… > Video > 3-D glasses games (Android) |
| Master System 3-D glasses (SegaScope 3-D games) | each frame is for the eye the game selects through `$FFF8-$FFFB` | as above |
| Red / blue 3-D modes drawn by the game (the US Rad Racer, The 3-D Battles of WorldRunner: Select while playing) | both eyes in one picture, the left eye's in red, the right eye's in blue | Android Cardboard view only: ☰ > Cardboard & 3-D > Red / blue 3-D pictures in Cardboard |

The 3-D glasses games show their two eyes on alternate frames. With **3-D glasses** set to **Off** (the default) you see
them as the console sends them, which flickers. Any other choice shows both eyes at once: **Anaglyph** (red / cyan
glasses), **Left eye only**, **Side by side** (parallel viewing) or **Cross-eye**. BeamRacer only does this while the game
is actually driving the glasses (most of these games have a 2-D mode, and every other game is left alone): it notices the
game alternating the eyes, and goes back to the normal picture about half a second after the game stops. Which of the listed
Famicom games drive the glasses in their 3-D mode is taken from the NESdev wiki (unverified against each game).

Recordings, movies and netplay always carry the console's own frames, whatever view is chosen.

## VR headset (desktop)

**View > VR headset** (the Windows app, and the cross-platform app on Windows) shows the game in any headset with an OpenXR runtime: SteamVR (also for PlayStation VR2 on PC),
Windows Mixed Reality, the Oculus / Meta app, and others. Start the runtime (for SteamVR, start SteamVR) and make it the
active OpenXR runtime, then choose View > VR headset. The game keeps running in the window as well.

- The game appears on a big screen in front of you, with the TV or handheld frame around it when the window shows one.
  Virtual Boy and 3-D glasses games are in 3-D; everything else is flat.
- Play with the gamepad or the keyboard, as in the window. A VR controller's **menu** button pauses and resumes.
- **View > Recenter VR view** (Ctrl+Shift+R) puts the screen straight in front of you again.
- Taking the headset off, or opening the runtime's own menu, pauses the game; it resumes when you come back.
- Choose View > VR headset again to leave VR. Quitting VR from the runtime (or closing SteamVR) also returns to the window.
- Without a runtime BeamRacer says "No VR runtime found: install SteamVR (or another OpenXR runtime) and set it as the
  active one". With a runtime but no headset connected, it waits for one.

**File > Settings… > VR** > **VR settings…** (both desktop apps on Windows):

| Setting | Default | What it does |
|---|---|---|
| Screen width (metres) | 3.00 | how wide the virtual screen is (0.3 to 20) |
| Distance (metres) | 2.50 | how far away it is (0.5 to 20) |
| Height (metres) | 0.00 | how far above (below: negative) eye level its centre is |
| Screen follows the head (head-locked) | off | off: the screen stays where it was put (world-locked); on: it moves with your head |
| Dim room behind the screen (else black) | off | a dark wall behind the screen instead of black |
| TV / handheld frame around the screen | on | the frame chosen in View > TV frame |
| Light scanlines (CRT-lite) | off | the only picture effect in VR |

The emulator keeps its own timing: the headset shows the newest frame at its own refresh rate, and the sound is not
changed. The VR view draws little: the picture, the frame and the background are layers the VR runtime places itself.

BeamRacer uses the Khronos OpenXR loader (`openxr_loader.dll`, next to `BeamRacer.exe` and `BeamRacer.Avalonia.exe`; see
THIRD-PARTY-NOTICES.txt). If that file is missing it talks to the active runtime directly. Both apps run the same VR code; the
cross-platform app's headset view has not been tried in a headset yet (unverified).

### First run in a headset: checklist

The VR view was written and tested without a headset (the tests drive it with a stand-in runtime), so the first runs in a
real headset are the real test. Please try:

1. With SteamVR closed: View > VR headset should say SteamVR is not running or wait for the headset (SteamVR may start by
   itself), with no crash.
2. With SteamVR running and the headset on: View > VR headset. A Virtual Boy game should be in 3-D (depth, not a flat red
   picture); an NES game flat, at 4:3, in its TV frame.
3. Turn your head: the screen stays in place. View > Recenter VR view brings it back in front of you.
4. VR settings: change the width, the distance and the height; turn head-locked, dim room, the frame and the scanlines on
   and off while in VR.
5. The VR controller's menu button pauses and resumes; the gamepad still plays.
6. Take the headset off (or open the SteamVR dashboard): the game pauses; put it back on: it resumes.
7. Leave VR with View > VR headset; start it again. Quit from SteamVR instead: BeamRacer should return to the window and
   keep running.
8. A Famicom 3D System game in its 3-D mode, and a SegaScope 3-D game, should be in 3-D too.
9. Watch for: the picture's colours too dark or too bright, the picture upside down or mirrored, the left and right eyes
   swapped (depth inside out), stutter.

## Cardboard (Android)

The Cardboard view is for a phone in a Google Cardboard-style viewer, played with a controller. With a game loaded, open it
from any of these:

- **Cardboard** at the top of the menu (next to ✕), or **☰ > Cardboard & 3-D > Cardboard view**.
- The **3-D** button left of ☰ on the game screen. It shows while the game can be seen in 3-D: a Virtual Boy game, a 3-D
  glasses game with its 3-D mode on, or a red / blue 3-D picture (below). The first time in a game, a message says so:
  "3-D game: tap 3-D at the top, or open Menu > Cardboard & 3-D" (or "3-D glasses mode: ...", "Red / blue 3-D: ..."). The
  3-D button is for touch; with a controller or a TV remote, the menu has the view (Menu > Cardboard & 3-D).
- In the library, long-press a game (or press Y / Menu on it) and choose **Play in Cardboard (3-D viewer)**: the game opens
  straight in the view. If **Resume when a game opens** is Ask and the game has an "On close" state, the view waits until the
  "Resume where you left off?" question is answered (Resume or Start over), so the question is not seen flat in the viewer.

Then the phone turns to landscape, the touch controls and buttons go, and the
screen shows the two eyes' pictures side by side, each bent to suit the viewer's lenses so the picture looks flat through
them. Virtual Boy and 3-D glasses games are in 3-D, and so are red / blue pictures when they are split (below); everything
else is a big flat screen. There is no head tracking.

### Red / blue 3-D pictures

Some games have a 3-D mode of their own for red / blue paper glasses, drawn into the normal picture: the left eye's picture
in red, the right eye's in blue (the US **Rad Racer** and **The 3-D Battles of WorldRunner** turn it on with **Select**
while playing; tested with `NesTest anaglyphprobe`, below). The Famicom's Highway Star is the Japanese Rad Racer for the Famicom 3D System shutter glasses instead (a
3-D glasses game, above). **☰ > Settings… > VR > Red / blue 3-D pictures in Cardboard** chooses what the Cardboard view
does with such a picture:

- **Auto** (the default): it acts only on the games the app knows to draw a red / blue 3-D mode (the list below). On the
  US **Rad Racer** (and the European one, see below) it splits the picture between the eyes while the picture looks red / blue (red and blue parts, hardly any
  green, yellow or orange): within about a second after its 3-D mode starts, and about a second after it stops. On **The 3-D
  Battles of WorldRunner** it always splits the picture (its colours do not pass the test, so it is not detected: that game
  is split whatever is on screen). Every other game is not split by Auto, so a picture that is mostly blue is never split by
  mistake. For such a game, choose Split yourself.
- **Split**: always, whatever the game shows, for any game.
- **Off**: both eyes see the picture as it is.

**The list** is in the app's code (`NesCore/Display/AnaglyphGames.cs`) and names each game by the CRC32 of its ROM after the
16-byte iNES header, so the same ROM matches whatever header it carries (GoodNES, No-Intro or NES 2.0). It lists the US Rad
Racer (`Rad Racer (U) [!]`, the verified dump), the European Rad Racer (`Rad Racer (E) [!p]`) and The 3-D Battles of
WorldRunner (`(U)`). A patched, overdumped or other-region copy has other bytes, so it does not match and Auto leaves it alone
unless its own CRC is listed; Split and On still apply. The list was measured with `NesTest anaglyphprobe`
(below), and its remarks say where each entry comes from and how a game is added. A game that is not on the list needs Split
chosen by hand.

How it was tested: `NesTest anaglyphprobe <rom> --select <frames>` runs an NES game with Start pressed through the title
screens, A held, and Select at the given frames, and prints every second how much of the picture is red, blue and other
colours, its CRC and whether Auto would split it (`--out <folder>` saves pictures). With the US Rad Racer (`Rad Racer (U) [!].nes`,
Select at frame 2400, again at 3000) the picture turned red and the detector on at the first sample after the first Select
(frame 2460), and off again by the sample after the second Select (frame 3060). The other dump in the library, `Rad Racer
(U) [b1]`, shows a solid green screen in the probe and is not used. With the European Rad Racer (`Rad Racer (E) [!p].nes`,
the same Select frames) the probe's detector is on for 608 of 3600 frames, the frames Auto splits. Both dumps draw their two eyes on alternate frames:
a red frame, then a blue or green one, every frame. The European dump is one frame out of step with the US one, so the probe's
once-a-second samples catch its blue frames, which is why its red share at those samples is under 1% (the US samples catch its
red frames, 17-26%). How this 3-D picture looks through a real viewer is unverified. `NesTest anaglyphsweep <folder> --count 50` plays a
sample of the library's NES games (read only, 2 workers, 3600 frames each) and fails when the detector turns on for a game
that is not on the list: the test that keeps Auto to the listed games. How the split pictures look through a real viewer is
unverified.

Split, the left eye sees the picture's red, the right eye its blue (and green), each in grey: what the paper glasses do. As
through the glasses, the colours are lost, and a game's red or blue 2-D parts look odd in Split. The other views (the
screen, recordings, movies, netplay) keep the game's own picture.

Leave with **Back** or a **long press** on the screen. Opening the menu (a controller's menu button) also leaves it.

### Your viewer

The lenses of each viewer differ. ☰ > **Settings…** > **VR** > **Cardboard viewer…** sets them:

- **Scan QR code…**: point the back camera at the QR code printed on the viewer. BeamRacer asks for the camera the first
  time and uses it only while the scanner is open; nothing is saved or uploaded. Most codes hold the viewer's profile
  itself. Older codes are short links: BeamRacer asks before it looks one up on the internet (one request to the link's
  site, following its redirects; nothing about you is sent). Old goo.gl links may no longer work (unverified).
- Or type the numbers from the viewer's maker: **Distance between the lenses (mm)**, **Screen to lens distance (mm)**,
  **Tray to lens centre (mm)**, **Lens distortion k1** and **k2**, and where the lenses sit (at the bottom on a tray,
  centred, at the top).
- **Picture size (%)**: how big the picture looks (100% by default).
- **Generic v2** goes back to the default profile for a Cardboard v2-style viewer (64 mm between the lenses, 39 mm from the
  screen; these defaults are estimates, unverified against a particular viewer).

If the picture looks curved, or the two eyes do not meet, try the viewer's own QR code first, then adjust k1 / k2 and the
lens distance.
