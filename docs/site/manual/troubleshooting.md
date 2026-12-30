# Troubleshooting

[Manual contents](index.md)

## The red slowdown mark

A small red mark at the top left of the picture lights for half a second whenever the emulation lost time:

- **a late frame**: a frame started late and the next one ran at once to catch up (a run of late frames counts once);
- **dropped time**: the app fell so far behind that it gave up catching up and restarted its schedule;
- **an audio gap**: the sound device ran dry.

BeamRacer's colour rules keep red for this one meaning ("red only ever means the emulation lost time", in the shared
theme `src/NesCore/Branding/Theme.cs`): red is never decoration, and the desktop app shows error text in amber.
So when you see the red mark, the emulation, not the game, slowed down. Video recording's REC label is magenta for that
reason. (The one other red on screen is the optional lag counter, which turns red on a frame where the game itself lagged.)
A game that slows down by itself, as on a real console, does not light the mark; the lag counter
(View > On-screen display > Lag counter) shows those frames.

- Turn it on or off: Settings > **On-screen display** > **Slowdown indicator (a red mark when the emulation slows
  down)** (File > Settings… on the desktop, ☰ > **Settings…** on Android). On by default. The counters run either way.
- See the counts: **Slowdown counts**, the row under it ("So far: slowed 3x, dropped 0x (0 ms), audio gaps 1": late frames,
  dropped time and audio gaps since the app started).

If it lights often:

1. Lower **Run-ahead** (Settings > **Speed and rewind**; the Windows app also has Emulation > Run-ahead): each frame of
   run-ahead costs one more emulated frame.
2. Use a lighter picture: a **Video signal** other than RGB is the heaviest (it decodes the signal on the CPU every frame); CRT
   curvature and HD packs cost too.
3. Turn off **Overclock CPU (reduce slowdown)**'s fixed amounts on the NES (or use Adaptive).
4. Close other heavy programs; on a laptop, plug in and choose a performance power mode.
5. On Android, try **Lock to display refresh** off or on, and the OpenGL ES renderer rather than Canvas.

## Stutter, tearing and pacing

Settings > **Video output** > **Sync** (desktop; in the Windows app with the Direct3D renderer):

| Sync | When to use |
|---|---|
| automatic - exact console speed (VRR pacing on variable-refresh displays) | the default; right for most setups |
| lock to display refresh | a 60 Hz display: smoothest, one frame per refresh; the game's speed follows the display (an NES runs at 60.0988 Hz, so very slightly slower); window moves can hitch |
| timer (exact speed, no VRR) | exact speed when vsync locking misbehaves |
| variable refresh (G-Sync / FreeSync) | a variable-refresh monitor with VRR enabled in the driver |

- PAL games (50 Hz) on a 60 Hz display cannot be smooth; **Run 50 Hz games at 60 Hz** (Settings > **Speed and rewind**) runs them at the
  NTSC rate, locked to the display.
- If Direct3D 11 is not available, BeamRacer switches to **GDI (CPU)** and says so: "Direct3D 11 unavailable (...) - using
  GDI". Update the graphics driver.
- On Android 11 and newer the app asks the display for the game's refresh rate (60 or 50 Hz, or a multiple).

## Audio crackle or gaps

- An audio gap also lights the red mark.
- BeamRacer tunes its sound latency automatically: after a gap the buffer grows by one device period (desktop: at most
  100 ms) and shrinks again after 30 seconds without one. A few gaps right after starting are normal while it settles.
- If gaps keep coming, the emulation is too slow: see the red mark section above.
- Bluetooth headphones add their own delay and may cut out; try wired output.
- Changing the Windows default output device is followed automatically.
- At non-1x speed, **Pitch-corrected audio at other speeds** (Settings > **Sound**) off mutes the sound instead of time-stretching it.

## Controller not detected

- Open **Input > Controllers, buttons & hotkeys… > Players** (Android: ☰ > Input > **Controllers, buttons & hotkeys…**) and press
  buttons: the device's row lights up in the device list. If no row lights, Windows (or Android) does not see the
  controller: reconnect it, check its batteries or pairing.
- Check which device drives each player. "Any unassigned controller" takes the first free one; a player set to a specific
  controller only listens to that one.
- **Identify (rumble)** shakes the selected Xbox-compatible or PlayStation controller so you know which one it is. Others:
  "press a button on it and watch the list instead."
- **Steam**: with Steam's PlayStation support on, a PlayStation pad can appear twice (the real pad and a virtual Xbox pad).
  BeamRacer shows a hint; choose one of the two for the player, or turn off Steam Input for BeamRacer.
- The keyboard and mouse only work while BeamRacer's window is in front. Controllers keep working in the background when
  "Controllers keep working while BeamRacer is in the background (keyboard and mouse never do)" is on.
- While a Power Pad is plugged in (NES), the number keys and Q-R / A-F are the mat, not hotkeys or slots.
- Android: "No controller, keyboard or mouse found. Plug one in or pair it over Bluetooth." With a controller, the
  on-screen controls hide (see **On-screen controls** on the Players tab).
- Android L / R: on controllers L1 / R1 are the rewind and fast-forward hotkeys; L and R are on L2 / R2 unless you rebind them.

## BIOS missing messages

These appear only when the BIOS setting is "Original only" and your file is not found. Choose Automatic (or Built-in) to
use BeamRacer's own BIOS, or point it at your file. See [Firmware](firmware.md).

| Message | Fix |
|---|---|
| "BeamRacer - FDS BIOS required" | Settings > **NES** (or **Firmware**) > **Set disksys.rom**, or put `disksys.rom` next to `BeamRacer.exe` or the game |
| "BeamRacer - Game Boy Advance BIOS required" | Emulation > Game Boy Advance > BIOS > Set gba_bios.bin… (Android: Game Boy Advance > Set gba_bios.bin…) |
| "BeamRacer - 32X BIOS required" | Emulation > 32X > BIOS > Set the 32X BIOS files… (all three files) |
| a plugin's "... needs ... (file): choose it in ... or put it next to the game." | the platform's settings (Windows: its page of File > Settings…) |
| a state refused because of the BIOS | the state was made with another BIOS; install that BIOS file, or use a state made with yours |

## Games that cannot run

| Message | Meaning |
|---|---|
| "This ROM uses an unsupported mapper." | an NES cartridge board BeamRacer does not emulate. See the [NES compatibility page](../compat/nes.md). |
| "This Super NES game cannot run in BeamRacer yet." ("BeamRacer - enhancement chip not supported") with "... needs the <chip>, which this Super NES core does not emulate yet" | the cartridge has an enhancement chip the core lacks. Supported: DSP-1, DSP-2, Cx4, ST010, Super FX, SA-1. Not supported: DSP-3, DSP-4, ST011, ST018, OBC1, S-DD1, S-RTC, SPC7110, and the Super Game Boy, Satellaview and Sufami Turbo adapters. See the [Super NES compatibility page](../compat/snes.md). |
| "This Game Boy Advance cartridge cannot run in BeamRacer." | for example the e-Reader: "The e-Reader needs its card scanner, which is not emulated". See the [GBA compatibility page](../compat/gba.md). |
| "Could not load ..." | the file is damaged, not a game, or of a type BeamRacer does not run. |
| "Patch not applied: ..." (status bar) | an automatic same-name or in-zip patch did not fit this ROM; the game runs unpatched. |
| "The patch ... could not be applied to ..." ("BeamRacer - patch does not fit") | an explicitly chosen patch is for another version of the ROM (region, revision, header). Check the patch's readme. |

On Android these appear in a window titled "Cannot run this game". In every case the game that was running keeps
running.

## Save state will not load

| Message | Meaning |
|---|---|
| "Save state is for another game" / "This save state belongs to a different ROM" | the state was made with another game or ROM version |
| "This save state was made by a newer version of the emulator" | update BeamRacer |
| "Save state is from another build" | states of systems other than the NES do not carry across BeamRacer versions; use the game's own save |
| "This Sega CD save state was made by an earlier build (the drive and decoder changed); it cannot be loaded" | a Sega CD state made before this build does not load, auto states included. The game's battery save is kept, so its saves still load |
| "Loading save states is disabled in RetroAchievements hardcore mode" | turn off hardcore to load states |
| "Save state does not match this machine: the 1541 drive is on here ..." (VIC-20 or C64) | this machine runs the original firmware with a 1541 drive ROM, and the state was made without the drive: set the Firmware setting to the one the state was made with |
| "Save state does not match this machine: the 1541 drive is off here ..." (VIC-20 or C64) | the state was made with the 1541 drive, and this machine runs the built-in firmware or has no 1541 drive ROM: set the Firmware setting to the one the state was made with, and import the 1541 drive ROM (Firmware, Set 1541 drive ROM on the desktop; Import 1541 drive ROM on Android) if none is set |
| "This save state was made with ..., which was not found here. To use it, set those ROMs in the Firmware setting ..." (Commodore) | the state needs the original KERNAL, BASIC and character ROMs, which are not set here: set them (Firmware, Set C64 ROMs or Set VIC-20 ROMs on the desktop; Import C64 ROM set or Import VIC-20 ROM set on Android) |

See [Saves and states](saves-and-states.md#states-across-versions).

## Netplay problems

See [Netplay](netplay.md#what-is-refused). The most common: the host has not forwarded UDP port 7845 on its router, or the
two apps are different versions ("Protocol version mismatch").

## A save could not be written

The app says "Could not write <file>: <reason>" once, then keeps trying every few seconds while it runs. The usual causes:

- another program has the file open without sharing it (a sync tool, an antivirus scan, another emulator, a Windows Explorer
  preview); close it, and the next try writes the save;
- a Sega CD save's backup (`<game>.sav.sega.bak` or `<game>.sav.beamracer.bak`) is locked: the save is not written until the
  backup can be copied, so the save file keeps its old contents for then;
- the disk is full or read-only.

The app does not give up on the save while it runs. If you close the app while the save still cannot be written, the save
from that last try is lost, so keep a copy of the file (**File > Battery Save > Export…**) if the game matters.

## Where are my files?

`%APPDATA%\BeamRacer` (or `UserData` next to `BeamRacer.exe` in portable mode). See
[Installing](installing.md#what-is-in-the-data-folder).
