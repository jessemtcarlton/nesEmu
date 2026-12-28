# Chip studio, chip debugger and MIDI import

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

BeamRacer's sound chips can be used on their own, without the game or the CPU around them:

- the **chip debugger** shows the sound chip of the running game: its registers, the writes the game makes to them, and a
  capture of those writes that plays in a loop on the chip alone;
- the **chip studio** is a tracker for any of the chips, several at once, with a mixer; it saves songs and exports WAV, VGM,
  NSF and chip logs;
- **MIDI import** turns a `.mid` file into a chip studio song, fitted to the chips' channels, ranges and volume steps.

Code: `src/MusicCore/Studio` (chips, drivers, player, files, MIDI, and `StudioEdit.cs`: the order list's edits, a cell's entry,
the chips offered, shared by both apps), `src/NesCore/ChipStudio` (the register log and the cores' write tap),
`src/NesEmu/ChipStudio` (the desktop windows), `src/BeamRacer.Host/ChipToolsModel.cs` and `StudioAudio.cs` (the desktop
apps' texts, files, MIDI transcoding and sound output, shared), `src/BeamRacer.Avalonia/ChipStudioWindow.cs`,
`PatternGridView.cs` and `ChipDebuggerWindow.cs` (the cross-platform app's windows, with the same menus, buttons and keys),
`src/NesAndroid/Debug/ChipDebugPanel.cs` and `src/NesAndroid/Studio/` (the Android screens). Tests: `NesTest chipstudio`
(`tools/NesTest/ChipStudioTest*.cs`), `NesTest androidtoolstest` and both desktop apps' `--selftest`.

Both are on Android too, simplified for a phone: see [Android](#android).

## The chips

| Chip | Systems it comes from | Tracks in the studio | VGM | Notes |
|---|---|---|---|---|
| 2A03 APU | NES, Famicom | Pulse 1, Pulse 2, Triangle, Noise | yes | with an expansion chip: VRC6 (2 pulses and a saw), MMC5 (2 pulses), Namco 163 (4 wave channels), Sunsoft 5B (3 tones), FDS (1 wave channel). VGM holds the 2A03 and the FDS only; the DMC is not played by the studio |
| Game Boy APU | Game Boy, Game Boy Color | Pulse 1, Pulse 2, Wave, Noise | yes | |
| SN76489 | Master System, Game Gear, Mega Drive | Tone 1-3, Noise | yes | |
| YM2612 | Mega Drive | FM 1-6 | yes | four-operator FM; the instrument holds the algorithm, feedback and each operator's settings |
| HuC6280 PSG | PC Engine | Wave 1-6 (5 and 6 can play noise) | yes | |
| S-DSP | Super NES | Voice 1-8 | no | each instrument's wave is turned into a short looped BRR sample |
| AY-3-8910 | MSX | Tone A-C (each can take the noise through the mixer) | yes | |
| SID 6581 / 8580 | Commodore 64 | Voice 1-3 | no | |
| POKEY | Atari 8-bit, 5200 | Channel 1-4, or (variant "POKEY (16-bit pairs)") Channels 1+2 and 3+4 for a wider range | yes | |

The YM2151 is not offered: BeamRacer has no core with one.

## The chip debugger

Debug > Chip Debugger (shown only for a system whose chip it knows; with no game loaded it is always listed).

1. Load a game and open the window. Pick the chip at the top (the Mega Drive has two: the YM2612 and the SN76489).
2. The left table is the register file: each register's name and the last value written to it (`--` until a write is seen;
   on the Super NES, MSX, C64 and Atari the registers that can be read back are filled in when the window opens). Registers
   behind a latch (the SN76489's tone and volume, the HuC6280's selected channel, the Namco 163's sound RAM, the 5B's
   registers) are shown as the chip holds them, not as the raw port writes.
3. The right pane is the write log: the last writes, newest first, each with the time it happened in seconds of the core's
   own clock.
4. Press **Start capture**, let the game play the stretch of music you want, and press **Stop capture**. The capture keeps
   every write in between with its time, and the registers as they stood when it started (so the loop starts from the same
   sound).
5. The lower half now lists the chip's channels, each with **Mute**, **Solo** and its own scope, and the mix's scope last.
   Press **Play loop**: the game pauses and the captured writes play on the chip alone, with no CPU, over and over (the chip
   is not reset between passes). Muting a channel here leaves the registers as they are: the heard chip simply stops being
   told that channel's writes, while each scope keeps its own copy of the chip playing that channel alone.
6. **Save log…** saves the capture as a `.chiplog` (BeamRacer's own register log); **Export VGM…** writes a VGM file of it
   for the chips VGM has a command for. **Open log…** opens a `.chiplog` or a VGM / VGZ file and plays it the same way (the
   first chip of a VGM with several).

The chip debugger only listens: it never changes the game or its sound. Muting the game's own channels is the
[Audio Viewer](viewers.md)'s job.

### Example: a loop of the Super Mario Bros. overworld theme *(unverified: steps checked in code, not on that game)*

1. Load the game, open Debug > Chip Debugger; the chip is "2A03".
2. Start the game, press **Start capture** as the music starts, and **Stop capture** when it has played once through.
3. Press **Play loop**, tick **Solo** on Triangle to hear the bass line alone, then untick it.
4. **Export VGM…** gives a file any VGM player opens.

## The chip studio

Tools > Chip Studio… opens the window; it does not need a game, and the game keeps running behind it.

| Part of the window | What it does |
|---|---|
| File > New song | a song of one chip (each chip and variant listed) |
| Chips > Add chip / Remove chip | up to 8 chips side by side; each adds its tracks to the right of the grid |
| Toolbar | **Play** (F5; again, or F8 / Esc, stops), **Play from row** (F6: from the cursor), **Ticks/s** (the drivers update the chips once a tick; 60 by default), **Speed** (ticks a row), **Rows** (of the pattern shown), **Octave** and **Step** (for note entry), title and author |
| Order | the patterns in the order they play; **New**, **Repeat**, **Copy**, **Remove**, **Up**, **Down**, **+1** / **-1** (which pattern the entry plays) and **Loop here** (the entry the song loops back to, marked ↻) |
| Mixer | each chip's volume, pan and mute; click a track's name in the grid to mute that track |
| Pattern grid | rows down, tracks across |
| Instruments | the list, **Add** (for the chip of the track the cursor is on), **Copy**, **Rename**; the selected instrument's settings (hover a setting for its meaning), its volume envelope, its arpeggio and, for the wave chips, its 32-step wave |

### Entering notes

A cell reads `C-4 01 F A04`: note, instrument (hex), volume (0-F), effect and its parameter.

| Key | In the note column | In the other columns |
|---|---|---|
| Z S X D C V G B H N J M | C to B at the toolbar's octave | |
| Q 2 W 3 E R 5 T 6 Y 7 U | C to B an octave up | |
| - (minus) | note off | |
| 0-9, A-F | | the instrument, volume, effect or parameter digit |
| Delete | clears the cell | clears that column |
| arrows, Tab / Shift+Tab, Page Up / Down, Home / End | move | |

A note takes the instrument chosen in the list. The cursor moves on by **Step** rows after a note (or a volume or effect).

### Effects

| Effect | Meaning |
|---|---|
| `0xy` | arpeggio: the note, +x and +y semitones, one a tick in turn |
| `1xx` / `2xx` | slide up / down by xx sixteenths of a semitone a tick (from the row's second tick; the slide stays until the next note) |
| `4xy` | vibrato: speed x, depth y sixteenths of a semitone |
| `Axy` | volume slide: up x and down y sixteenths of a volume step a tick |
| `Bxx` | jump to order entry xx after this row |
| `Dxx` | next pattern, from row xx |
| `Fxx` | speed xx (ticks a row) |

### Files and export

| Menu | What it writes |
|---|---|
| File > Save / Save as… | a BeamRacer song (`.brsong`, plain text: the chips, instruments, order and every cell) |
| File > Export > WAV… | the song once through its order, 44 100 Hz 16-bit stereo, with a second for the last notes to ring |
| File > Export > VGM… | the chips VGM has commands for, with the song's loop point; the SID and S-DSP (and the 2A03's VRC6, MMC5, Namco 163 and 5B) are left out and named |
| File > Export > NSF… | the song's first 2A03, with its expansion chip, as an NSF whose play rate is the song's tick rate (a small player of BeamRacer's own replays the register writes frame by frame) |
| File > Export > Chip logs… | a `.chiplog` per chip, for the chip debugger's **Open log…** |

### Example: a bass line and a melody on a 2A03 with a VRC6

1. File > New song > "2A03 + VRC6". The grid shows Pulse 1, Pulse 2, Triangle, Noise, VRC6 pulse 1, VRC6 pulse 2 and VRC6
   saw.
2. Set Octave to 2, click row 00 of Triangle and type Z, -, (cursor down twice), Z: a C, a note off, and another C.
3. Set Octave to 4, click row 00 of VRC6 saw and type Z X C V B N M: a scale.
4. Press F5 to hear it, F8 to stop. Click "VRC6 saw" in the grid's header to mute it, again to bring it back.
5. File > Export > NSF… writes an NSF any NSF player plays (VRC6 named in its header).

## MIDI import

File > Import MIDI… in the chip studio reads a Standard MIDI File (format 0, 1 or 2, and the RIFF `.rmi` wrapper) and makes a
new song for the chips of the current song (a 2A03 if it has none).

The window lists the file's parts (each track and MIDI channel): their name, the number of notes, their range and the most
notes they play at once. Each part goes to:

- **Auto**: the transcoder picks tracks whose range fits the part best, as many as the part plays at once when they are free;
  drums (MIDI channel 10) go to a noise track, each drum key to a noise pitch;
- **Leave out**;
- a track named in the list.

**Rows a beat** (4: a row is a sixteenth note) and **Transpose** shape the result; the song's tick rate follows from the
file's tempo so it plays at the right speed. **Preview** shows the report without leaving: how many notes were placed, left
out (a chord wider than its tracks keeps its highest notes) and moved by octaves into a track's range. **Import** opens the
song in the studio to edit, play and export.

Each part gets an instrument of its own per chip (its MIDI program is in the name), so the sound of a part is changed in one
place.

## Android

**The chip debugger** is the Debug screen's **Chips** tab (Menu > Debugger and viewers > Debugger / viewers…, then Chips), on
every system whose chip it knows. **‹ ›** picks the chip (the Mega Drive has two). The left list is the register file (each
register, the last value written, `--` until one is seen, and what it does); the right list is the newest writes with their
times. **Capture** starts and stops a capture; the stretch then loads as the loop, and the rows under the lists give each
channel a **Mute** and a **Solo** box and its scope, with the mix last. **Play loop** plays it on the chip alone and pauses the
game until **Stop loop**. **Share log** and **Share VGM** send the capture through the share sheet as a `.chiplog` or a `.vgm`
(VGM for the chips it has commands for); **Open…** plays a chip log or a VGM file from the device the same way. The tab gives the
chip back when the Debug screen closes.

**The chip studio**: Menu > Debugger and viewers > **Chip studio…** (any time, with or without a game). It has four pages:

| Page | What is on it |
|---|---|
| Pattern | The grid: rows down the screen and as many tracks across as fit (one or two in portrait, more in landscape). Tap a cell's note, instrument, volume, effect or parameter to put the cursor there; drag up and down to scroll and sideways for the other tracks; tap a track's name to mute it (×). Under the grid: **Oct− / Oct+** (the octave the keys play), **Step** (rows the cursor moves after an entry, 0-4), **Inst** (the instrument notes are entered with), the cursor keys, **Off** (note off) and **Del** (empties the column; on the note, the cell). In the note column a two-octave keyboard (the upper octave marked `'`), in the other columns a hex pad 0-F. **‹ ›** at the top go through the order's patterns. |
| Order | The order list (tap an entry to edit its pattern; ↻ marks the loop) and **New**, **Repeat**, **Copy**, **Remove**, **Up**, **Down**, **Loop here**, **Pattern +1**, **Pattern −1**, as on the desktop; **Speed**, **Ticks/s**, **Rows** (of the pattern shown) and **Title**. |
| Instruments | The instruments (tap to choose), **Add** (for the chip of the cursor's track), **Copy**, **Rename**; the chosen one's settings with what each does, its volume envelope and arpeggio, and its wave on the chips that have one. |
| Mixer | Each chip's **Mute**, volume (the middle is as it plays) and pan. |

**Play** plays the song from the start (again to stop), **From row** from the cursor's row; the grid follows the player.
**File…**: New song (for any of the chips of the table above), Open song and Save song (`.brsong`, through the file picker),
Import MIDI (a file from the picker; each part goes to Auto, Leave out or a track; rows a beat and a transposition; the
transcoder's report is shown after), Share as WAV, VGM or NSF, and Share chip logs (one `.chiplog`, or a `.zip` of one a chip).
**Chips…** adds a chip (up to eight) or removes one. The song is kept in the app's folder each time the screen is left, so it is
there next time.

`NesTest androidtoolstest` checks the studio's shared edits (`StudioEdit`) and the phone editor's cursor and pad
(`src/NesAndroid/Studio/StudioCursor.cs`) headless. Looked at on the Android emulator (no sound there): the Chips tab with the
Mega Drive 240p test suite (its menu writes nothing, so the capture was empty), the studio's four pages, notes from the keys,
Play, a MIDI import, Share as WAV and NSF, a chip added and the song kept after leaving. The sound on a device, Open song and
Save song, a capture with writes and Play loop on a device are unverified.

## Tests

`NesTest chipstudio` (parts: `pitch`, `mute`, `registers`, `taps`, `loop`, `song`, `export`, `midi`, `hostile`) checks, headless:

- every pitched track of every chip plays the pitch its driver claims, measured from the chip's samples at three notes;
- mute, solo and the scopes; register files that restore a chip;
- each core's chip class tells the debugger its writes; the NES core plays a studio song's NSF and the capture equals the
  song's writes; the loop plays the same every time and after a save and load;
- song files, WAV, VGM (read back write for write, and played by the music player) and NSF headers;
- the MIDI parser (running status, tempo, SMPTE division) and the transcoder (rows, drums, chords, octaves, the manual map);
- damaged chip logs, MIDI files, songs and VGM files are refused cleanly.
