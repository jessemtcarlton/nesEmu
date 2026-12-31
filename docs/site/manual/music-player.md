# Music player

[Manual contents](index.md)

Game music rips hold a game's own sound code and data, with a small header that says how to start each song. BeamRacer plays
them on its own sound chips and processors, the same ones its consoles use. Single NSF files keep the richer
[NSF player](nsf-player.md); every other format, and every playlist (NSF tracks included), opens in the music player.

Open a rip or a playlist like a game (File > Open game..., drag and drop, the library; on Android, Open game... or the
library). The picture area becomes the player.

## Formats

| Format | Extensions | System | Played on | Tags read | Notes |
|---|---|---|---|---|---|
| NSF / NSFe | `.nsf`, `.nsfe` | NES / Famicom | the NES core (with its expansion chips) | title, artist, copyright, track names and lengths (NSFe) | a single file opens the [NSF player](nsf-player.md); in a playlist it plays in the music player |
| GBS | `.gbs` | Game Boy (Color) | the Game Boy core with a small driver | title, author, copyright | the timer or the frame (vertical blank) rate; double-speed (Game Boy Color) rips |
| VGM / VGZ | `.vgm`, `.vgz` | the console the log's chips name | the chips themselves | GD3: track, game, system, author, date, ripper, notes (English, else Japanese) | chips played: SN76489 (with the Game Gear's stereo), YM2612 (with its DAC and the DAC streams), YM2413, AY-3-8910, HuC6280, NES APU (without DPCM), Game Boy, POKEY, K051649 (SCC). Other chips are listed as "not played" in the tags and skipped, as are second chips of a kind. Length from the header (one more loop for a looping log, then a 4 s fade) |
| SPC | `.spc` | Super NES | the SPC700 and S-DSP of the Super NES core | ID666 (text or binary): title, game, artist, dumper, comment, length, fade | the snapshot's RAM, DSP registers and timers are restored as saved |
| SID | `.sid` | Commodore 64 | the 6510 and SID of the Commodore core, in a small C64 of the player's own | name, author, released; the SID model and PAL / NTSC | PSID and RSID; 6581 or 8580 as the file asks; up to three SIDs (the first toward the left, the second and third toward the right); see "SID tunes" below |
| HES | `.hes` | PC Engine | the HuC6280 and its sound of the PC Engine core | none (the format has no tags) | 256 song numbers (the format has no count): set titles and lengths in a playlist |
| KSS | `.kss` | MSX, Master System, Game Gear | the Z80 with the AY-3-8910, SCC and FM-PAC (MSX), or the SN76489 and FM unit (Sega) | none | MSX-AUDIO (Y8950) is not played; 16 KB and 8 KB banks |
| SAP | `.sap` | Atari 8-bit | the 6502 and POKEY (two for stereo rips) | name, author, date, song count, per-song time and LOOP | types B and C; types D, S and R are refused with a message |
| GSF / miniGSF | `.gsf`, `.minigsf` (libraries `.gsflib`) | Game Boy Advance | the Game Boy Advance core | title, artist, game, year, copyright, gsfby, comment, length, fade | the `_lib` files must be next to the miniGSF (see "Path rules") |

SPC files play with the Super NES's **Sound interpolation** setting (Gaussian, the console's, by default; see
[Sound](sound.md#super-nes-and-playstation-sound-interpolation)); a change is heard at once.

The library lists music files under their system (an SPC under Super NES, a VGM under the console its chips belong to), and
all of them together under the **Music** filter (desktop: the system list; Android: the system chips and tiles). Playlists are
listed under Music as their own entries (desktop and Android).

## Desktop controls

![The desktop music player: the playing track's tags, the list, the editing buttons, the seek bar and the transport](../img/manual/music-player.png)

- The header shows the playing track: title, artist and game, then the format, system, chips and copyright.
- The list shows every entry: title, file (and track number), length and fade. Double-click an entry to play it.
- **Add files...** adds music files (every track of each file) at the end of the list.
- **Remove**, **Up**, **Down** change the list.
- **Edit track...** sets an entry's title, length, loop, fade and loop count (times as `m:ss`, `h:mm:ss` or seconds, with
  optional `.fff`; empty: the file's own value, or the player's default).
- **Open list...** opens another playlist; **Save list...** saves this one (see "Path rules": save it in the music's folder).
- **Export WAV...** renders the playing track (with its length and fade) to a WAV file; click again to cancel.
- The seek bar moves within the track. A seek forward continues from the playing position: only the part between the two points is
  played in the background, so a jump of 10 seconds costs about 10 seconds of work. A seek back plays the track again from its start up
  to the point. In both cases the time shows "Seeking NN%" while it runs, and the output is silent until it is done; a paused player
  applies the seek when it plays again. A seek back in a long NSF or GBS track takes a while: those engines render about 8.5 times (NSF)
  and 10.5 times (GBS) faster than real time on the development machine (unverified on other machines), so a 10-minute seek back takes
  about 70 s (NSF) or 57 s (GBS). Another seek or a new track replaces a seek under way.
- The transport has previous (back to the track's start after 3 s), play / pause, next,
  **Shuffle** (a new order each time it is turned on; the playing entry stays first) and the repeat mode (play the list once,
  repeat the list, repeat the track).
- Tracks follow each other without a gap. A track with no known length plays 2:30 and fades for 8 s, and ends early after
  5 s of silence.
- Rewind, run-ahead, Overclock CPU (reduce slowdown) and video recording do not apply to the music player.

The cross-platform desktop app (preview) shows the same player, with the same buttons, list, edit dialog, seek bar and
transport (both apps share `src/BeamRacer.Host/MusicPlayerModel.cs`). Add files picks one file at a time there. Its selftest
plays a generated SAP rip and its playlist on Windows; Linux and macOS are unverified.

In the [NSF player](nsf-player.md), **Add to playlist...** adds the playing NSF track (its song number, name, length and fade)
to a playlist: pick an existing `.m3u` to add to it, or type a new name. Open the playlist to play NSF tracks mixed with
other formats.

## Android controls

Not verified on a device yet: the Android playlist behaviour below is compiled and checked by its shared rules (NesTest
musictest), not run on a phone (unverified).

- The screen shows the playing track's tags, the track list (tap to play; a track whose file cannot be found or read is marked
  "(missing or refused)" and skipped), the position with a seek bar, previous / play-pause / next, **Shuffle** and **Repeat**
  (unverified). Previous and next wrap around the list and skip the entries that cannot play, whatever Repeat is (only the end
  of a playing list, with Repeat off, stops the list); from the last entry next goes to the first playable one.
- Long-press a track to select it (the caption under the list says which one). **Up**, **Down**, **Remove** and **Rename**
  act on the selected track, or on the playing one when none is selected. Rename sets the track's title (empty: the file's
  own title), and changes the track that was chosen when its dialog opened. The list changes in memory until it is saved
  (unverified).
- **Add to playlist** adds the playing track to a playlist file: a new one, or an existing one, which is written in place. A
  rip with several tracks asks which track to add. The music must come from a library folder: a music file or playlist from
  outside every library folder is refused with a message to open it from the library. An existing file that is not a music
  playlist (a disk-set list, or any file that is not an .m3u of music) is refused and left as it was. A new file whose write
  is refused is removed again (unverified).
- **Save list** saves the list in the folder its files are in (the picker must show that folder, or the save is refused) and
  its name must end in `.m3u`. A list keeps its title. A list of more than 100 entries, or whose text would pass 1 MB (1,048,576
  bytes), is refused as full. Adding a track keeps the list's text exactly (its comments and any line it cannot read) and adds
  the track's line at the end. A new file whose save is refused is removed again (unverified).
- **Open list** opens a playlist: a `.m3u` from the library, or one picked as a file (Open game...). Its files are the files of
  the library folder the playlist is in, so that folder must be in the library (add it first); a playlist outside every
  library folder is refused. A playlist of disc images (a disk set) opens on the desktop app only. A list of more than 100
  entries shows a message while its files are found (unverified).
- Saving and adding use the system's document picker (the Storage Access Framework), as the WAV export and the battery saves
  do: the rips sit in folders the app reaches only through the picker, and the app's own folder cannot hold them beside a list.
- A file that cannot be opened when its entry plays (deleted, moved, or its access ended) refuses that entry with its message,
  and the list goes on (unverified).
- The ContentCrc is not set when a list is loaded: a known gap (its effect is unverified).
- Android opens one music file at a time (all its tracks) from the library or a file pick. A music file picked outside a
  library folder plays, but its tracks cannot be added to a playlist. A GSF that names `_lib` libraries needs the desktop app
  (the libraries are read from its folder).
- Background playback with the media notification is for NSF files only for now; other formats pause when the app leaves the
  screen.

## Playlists

A playlist is a text file with the `.m3u` extension, one entry a line, in UTF-8. Lines starting with `#` are comments. A line
is either a file name (all its tracks), or the extended line chiptune players use (it comes from NEZplug, the Winamp plug-in,
and is read by many players since):

```
file::FORMAT,track,title,length,loop,fade,loopcount
Mega Man 2.nsf::NSF,3,Dr. Wily Stage 1,2:10,,5
Castlevania.spc::SPC,0,Vampire Killer,1:45,,0:08
```

- **FORMAT**: `NSF`, `GBS`, `VGM`, `SPC`, `SID`, `HES`, `KSS`, `SAP`, `GSF` (the file's own type is used when it differs).
- **track**: the song number. NSF numbers are 1-based in a playlist, as NEZplug's documentation says ("for historical
  reason"); every other format's are 0-based, as NEZplug documents them for KSS, GBS, HES and the rest. `$` before a hex
  number makes it 0-based for every format (`$0A`). GBS numbering is disputed: some players read GBS lines as 1-based
  (unverified which is right); BeamRacer reads them 0-based, as NEZplug's text says.
- **title**: `\,` writes a comma.
- **length**: `m:ss`, `h:mm:ss` or seconds, with optional fractions (`2:10.500`). Empty: the file's own length, else 2:30.
- **loop**: `m:ss-` is where the loop starts, `m:ss` how long it lasts, `-` alone the whole track. With **loopcount** the
  track plays `loopcount` times its loop length past the first play.
- **fade**: the fade at the end; empty: the file's own, else 8 s.

Saved playlists start with `# BeamRacer playlist`, then a `# @TITLE` line when the list has a title.

### Path rules

A playlist names only files in its own folder or below it: a bare name or a relative path (`Mega Man 2.nsf`,
`snes/Castlevania.spc`). Lines with a drive or a root (`C:\...`, `/...`), a network path (`\\server\...`), a colon, a `..`
part or an empty part are refused, as are names without a music extension, folders, links, and files over 32 MB. A refused
or missing line is shown in the list with its reason and skipped when playing. **Save list...** refuses a list whose files
are outside its folder (save the list in the music's folder). A GSF's `_lib` files follow the same rules (with `.gsflib`,
`.gsf` or `.minigsf` names), at most four libraries deep.

On Android the list's folder is the library folder that holds the list (unverified on a device). A name is looked up among the
documents of that folder, by the folder's document id and the name: a library folder is a tree whose id is `volume:path`
(`primary:Music`), or a whole volume (`primary:`), and a file below it has an id `volume:path/name`. A file whose storage gives
no such id (an opaque id), or a file that is not a document of the storage (a `file://` or another app's uri, such as one from
"Open with"), has no folder that can be read, so it is refused and must be opened from the library. Folders that share a name's
start (`Music` and `Music2`) are told apart. The same name rules apply, and a missing file is shown and skipped as on the desktop.

## SID tunes

The music player runs SID tunes in a small C64 of its own: the 6510, 64 KB of RAM, the SID(s), CIA 1's timer A, the
VIC-II's raster line and raster interrupt, the processor port's banking, and a few bytes of KERNAL (the interrupt entry and
its exits at EA31h / EA81h). PSID tunes with a PLAY address are called at their speed (the video frame or the CIA timer);
tunes without one, and RSID tunes, run on their own interrupts. RSID tunes that need more of the machine (CIA 2 and its NMI,
the BASIC interpreter, the KERNAL's routines, exact bad-line timing) may play wrongly or not at all; RSID tunes that are BASIC
programs are refused. The Commodore 64 core itself (File > Open game... a `.prg`) is the fuller environment.

## Limits

Music files are read only up to 32 MB (a VGZ or a GSF program inflates to at most 32 MB), playlists up to 1 MB and 10000
entries, 256 tracks a file, 2 hours a track. A damaged file is refused with a message and does not stop the rest of a list.
A file that cannot be read (a read error, a file in use) is not kept as refused: starting it again tries it again. A list entry
that cannot play is shown with its reason and skipped: the next entry plays, as after a track that ends. With Repeat list the
list wraps to its first playable entry; with Repeat off or track the playing list does not pass its end, so a refused last entry
stops the list on that entry, with its reason shown (as when a list runs out). A stopped list plays nothing and has no length:
a seek on it does nothing. A saved position (the state) names its file by its path under the playlist's folder (with no playlist, its full path; a file in
a playlist's folder, its path under that folder, or its full path when it lies outside it; on Android, a music file opened alone (it has no folder) the document's
name, and a playlist's files their path under the list's library folder; upper and lower case are the same), so it finds the track after the app restarts, even when
the playlist's lines have since expanded into tracks, and after the list and its files are moved together. A track whose file is not open yet opens that file first, off the playing thread, and then
plays at the saved position. A state whose file cannot be opened (missing, moved, changed or in use) is refused with that file's name
and the reason; a state for a track the file no longer has is refused the same way, with the file's track count. The track that is
playing keeps playing.

Next: [Troubleshooting](troubleshooting.md)
