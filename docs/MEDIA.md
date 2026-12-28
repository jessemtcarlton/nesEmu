# Removable media

Disks, tapes, CDs and hard disks of the home computers (Commodore VIC-20 / 64 1541 drive and Datasette, the MSX's disk drive and cassette, Atari 8-bit SIO drives
and cassette, later the Atari ST and FM Towns) go through one small layer in `src/NesCore/Media`, instead of each core growing
its own. The drive itself (a 1541 with its 6502 and GCR head, an SIO drive, a cassette deck's signal) stays in the core: the layer
only says which medium is in which slot, keeps the machine's writes away from the user's files, and makes media changes replay.

| Type | What it is |
|---|---|
| `MediaKind` | Floppy, Tape, Cartridge, CdRom, HardDisk |
| `MediaSlot` | one place a core takes media: id (`drive8`), name for menus, kind, extensions, `Writable`, `Removable` |
| `MediaImage` | one image: a working copy of the file's bytes, its CRC, sides, and the **write overlay** (the 256-byte blocks the machine changed) |
| `MediaSet` | the game's images in order: one file, a zip of several, an `.m3u`, plus "(Disk n of m)" / "(Side A)" siblings in the same folder |
| `MediaBay` | what a core owns: its slots, the set, what is inserted (image, side, write-protect switch), commands, state |
| `MediaCommand` | a change (insert image n, eject, next, side, write-protect, tape buttons) as two bytes of the input frame |
| `MediaQueue` | the host's side: menu and hotkey requests, one per frame into the frame |
| `MediaOverlay` | the per-game overlay files next to the saves (`<game>.<CRC>.ovl`) |
| `IMediaCore` | a core with media: `MediaBay? Media` |

## Rules

**The user's image is never written.** `MediaImage.Data` is a copy; the machine writes through `MediaImage.Write`, which marks
blocks. The changed blocks are saved as `<save folder>/<game>.<image CRC>.ovl` (atomically, every few seconds and when the game
closes, `MediaOverlay.SaveModified`) and applied to a fresh copy when the game opens again (`MediaOverlay.LoadAll`; a damaged or
mismatched file is reported and skipped). "Revert disk" (`MediaImage.Revert`) goes back to the original and removes the file.
This is the FDS rule (`.fds.sav`) for every machine.

**Media changes are input.** A change the user asks for (Media menu, hotkey) is queued (`MediaQueue.Post`) and goes into bytes
30-31 of the next input frame (`InputFrame.MediaOffset`; keyboards end before them). The core passes each frame to
`MediaBay.Apply`, so the change happens on the same frame in a movie's playback, on every netplay peer, after a rewind and in
run-ahead. Nothing outside the frame changes a running game's media (a direct `Insert` is only for the load and power-on).

**Media are state.** A core writes `MediaBay.WriteState` into its save states before its drive state: per slot the inserted
image (index and CRC), side and switch, then each image's overlay (changed blocks only, so rewind snapshots stay small). Loading
checks everything first (the same images by CRC, in the same order: otherwise "*open the same set of files*", naming the
image), then applies; a refused state changes nothing. Bay events (`Changed`) are not raised by a state load: the core's own
drive state, read after the bay, holds what the drive knew.

**Netplay and movies.** The start state carries the bay, so a joiner needs the same images: a single-image game is the game
file netplay already matches or sends; for a multi-disk set the joiner must open the same set (the state check names a missing
image). Movies from power on start with the set's first image in the first slot of its kind (the core's load rule) and replay
the recorded commands.

## Formats

The layer reads bytes; the cores understand formats. Plain sector images (`.d64`, `.atr`) are the priority; track-level images
(`.g64`, `.atx`) are the core's business (an image's `Data` is whatever the file holds, the overlay works on any bytes). An image
is at most 64 MiB in memory; a CD is read from its files instead (see "CD images" below: the bay's image for a disc holds its
identity, the core reads sectors through `CdImage`).

## Music files and playlists

The music player's rips and playlists (`src/NesCore/Music`, `src/MusicCore`; manual: docs/site/manual/music-player.md) are not
media, but they follow the same hostile-input rules. `MusicLimits` caps them: a file 32 MiB, an inflated VGZ or GSF program
32 MiB, a playlist 1 MiB and 10000 entries, a line 4096 characters, a tag 512 characters, 256 tracks a file, 2 hours a track,
4 levels of PSF `_lib`, and per GSF open 16 libraries loaded (each name once) and 64 MiB read and inflated for them
(`MusicLimits.MaxLibLoads`, `MaxLibBytes`). A VGM's chip clock above its chip's range is refused (`VgmEngine.MaxClocks`), and a DAC stream's frequency (90h-95h) is held to
1 MHz (`VgmEngine.MaxStreamHz`), so a stream costs the same work a sample whatever the log says. Every
parser checks lengths against the bytes it has before it copies or allocates, every loop over file data has a bound, and a
damaged file is refused with `InvalidDataException` (`MusicEngines.Open` turns a parser's slip into that too). A player whose
engine throws in `Start` or `Render` ends that entry with its message and plays on.

Playlist lines and `_lib` names resolve only inside the list's folder through **`PathRules.PlaylistFile`** (`src/NesCore/Media`,
shared): no rooted, network or colon names, no `..` or empty parts, the extension the caller gives, a regular file, not a link
and not reached through one (every folder on the way is checked: a junction or a directory symbolic link in the middle is
refused, which the last-part check alone missed), and the caller's size cap if it has one. `MusicPlaylist.ResolveFile` passes
the music extensions and `MusicLimits.MaxFileBytes`; the disk lists' `MediaSet.PlaylistFile` calls the same helper with its slot's
extensions plus `.zip` and no size cap (a CD is read in place). On Android a list finds its names in its library folder (the
documents, through their ids): `PathRules.IsRelativeName` checks the text first and `MusicPlaylist.Bind` finds each file, so a name
that breaks the rules or is not there is kept as a missing entry. `MusicPlaylist.Text` writes a list back for the desktop and the
Android app alike. There is one copy of these rules, in `PathRules`: the helper's
message says "which is not a {what}", so the caller passes what the file has to be ("NES image", or the slot's extensions). `NesTest musictest`
mutates each format's synthetic rip and playlists (bounded, with an allocation budget of 8 MB) and checks that a steady
`Render` call allocates nothing after warm-up; its junction tests make and remove their own links.

## How a core adopts it

```csharp
// declare the slots once
_bay = new MediaBay([
    new MediaSlot("drive8", "Disk drive 8", MediaKind.Floppy, [".d64", ".g64"]) { Writable = true },
    new MediaSlot("tape", "Datasette", MediaKind.Tape, [".tap", ".t64"]),
]);
_bay.Changed += slot => { /* disk-change line, head position, tape counter */ };

// load: the host opens the set (MediaSet.Open(path, extensions)) and the overlays; the core inserts the first image
_bay.Load(set);
_bay.Insert(_bay.SlotFor(set[0].FileName), 0);

// every frame
public void ApplyInput(in InputFrame f) { ...; _bay.Apply(f); }

// the drive reads _bay.Image(0)?.Data, side _bay.Side(0); writes go through image.Write(offset, value) unless _bay.WriteProtected(0)

// states: _bay.WriteState(w) before the drive state; _bay.ReadState(r) (it checks, then applies)
```

The apps build the Media menu from `IMediaCore.Media.Slots`: per slot the set's images (insert), Eject, Next disk, Next side,
Write protect, Revert disk; desktop hotkey "Switch disk side" posts `Next`/`Side` for the first floppy slot.

## The FDS

The Famicom Disk System keeps its own code for now (`FdsDisk`, `FdsMapper`, `.fds.sav` sidecar, host-side `SwitchSide`, which
is not recorded as input). Moving it over means: the FDS mapper owns a `MediaBay` with one `Floppy` slot whose image `Sides` is
the disk's side count; `Eject` / `Side` commands replace `FdsMapper.Eject` / `SwitchSide` (so side changes finally replay in
movies and netplay); the `.fds.sav` file becomes an overlay of the 65 500-byte sides (a one-time conversion: apply the old file,
write the overlay); NES states keep their reflection layout by keeping the mapper's fields and adding the bay's state as an
extra field. That changes FDS states and movie timing of side swaps, so it waits until the FDS baselines and `testsuite` can be
compared before and after (not done in this change).

## CD images (`NesCore/Media/Cd`)

Discs are too large to hold in memory, so a CD is not a `MediaImage` of its bytes: `CdImage` reads sectors from the files as
the drive asks for them, and the bay's image for a disc is the disc's **identity** (below), small enough for states and netplay
to compare. The layer knows nothing of any console; the Sega CD and the FM Towns use it, a PC Engine CD core can later.

**Formats.** `.cue` sheets (`CueSheet`: `FILE` with `BINARY` or `MOTOROLA`, one file for the disc or one per track; `TRACK nn`
of `AUDIO`, `MODE1/2048`, `MODE1/2352`, `MODE2/2336`, `MODE2/2352`; `INDEX 00` / `INDEX 01`, `PREGAP`, `POSTGAP`, `FLAGS`
(`DCP`, `PRE`, `4CH`) read, other lines (`CATALOG`, `TITLE`, `REM`, ...) skipped; file names matched without
regard to case), CloneCD control files (`.ccd` with the `.img` of the same name, `CloneCdSheet`: each `[TRACK n]`'s `MODE`
(0 audio, 1, 2) and `INDEX 0` / `INDEX 1`, an `[Entry]`'s `PLBA` when a track has no `INDEX 1`, its `Control` for the copy and
pre-emphasis flags; read as a cue sheet over the image; the `.sub` file is not read, the subchannel Q is made from the layout)
and `.iso` (one mode 1 data track of 2048-byte sectors, or of raw 2352-byte sectors when the file starts with
a sync pattern). Refused with a message: `WAVE` / `MP3` / `AIFF` track files, unknown track modes, a track without `INDEX 01`,
tracks out of order, a bad time, a cue sheet over 256 KB, a track that starts past the end of its file, a missing track file. **CHD** (`.chd`, the
compressed format MAME's chdman writes; `ChdFile`, `CdImage.Chd.cs`): version 5, the codecs `cdlz` (LZMA), `cdzl` (deflate) and
`cdfl` (FLAC) with the sync and parity chdman leaves out of mode 1 sectors made again (`CdSectorEcc`, ECMA-130), plus `zlib`,
`lzma` and uncompressed hunks; the tracks from the `CHT2` / `CHTR` metadata. Hunks are decoded when the drive reaches them into a
cache of 8 (about 150 KB), each one's CRC-16 checked: a damaged hunk makes its sectors unreadable, like a scratch. Refused with a
message: parent CHDs, versions before 5 (`chdman copy` updates both), the `zstd`, `cdzs`, `huff` and raw `flac` codecs, GD-ROM
tables. How the format was learned without its source code: [cleanroom/CHD.md](cleanroom/CHD.md). `NesTest chdverify <dir>`
checks every hunk and both SHA-1s of a CHD set. **Not read: zipped
discs** (a zip entry cannot be read at a random sector without inflating it whole; a disc is hundreds of MB).

**Layout.** `CdImage.Tracks` gives each track's number, type, control nibble, start (the LBA of `INDEX 01`), pregap and length;
`LeadOut` the first LBA after the last track. A pregap in the file (`INDEX 00`) is read from it; a `PREGAP` or `POSTGAP` is
silence (or zeros) that takes no room in the file. LBA 0 is MSF 00:02:00 (`Msf`: 75 frames a second, the 150-frame lead-in,
BCD helpers).

**Reading.** `ReadRaw(lba, 2352 bytes)` gives a raw sector: data sectors stored as 2048 (or 2336) bytes get a sync pattern and
a header (MSF in BCD, mode) made up, the user data is not given an EDC / ECC; audio sectors are 588 stereo 16-bit samples,
little-endian (a `MOTOROLA` file is swapped); a gap is zeros. `ReadUser(lba, 2048 bytes)` gives a data sector's user data (false
for audio). `SubQ(lba, 12 bytes)` gives subchannel Q (mode 1: control / ADR, track, index, relative and absolute MSF, the CRC-16
inverted as the Red Book stores it; AAh in the lead-out). A 16-sector cache makes sequential reads cheap. Images are read-only.

**Identity.** `Identity()` is a ~40 KB blob: "BRCD", a version, the table of contents, the first 16 user sectors of the first
data track (the boot area every console reads first) and CRC32s of 32 raw sectors spread over the disc. `Id` is its CRC32: a
state, a movie and a netplay session name the disc by it (the Sega CD core's `ContentCrc` is the first disc's `Id`), and
`BootSector(identity)` gives back the first data sector (RetroAchievements hashes the Sega CD by its first 512 bytes). The
same disc as a cue / bin, as a CHD made from that cue sheet (chdman createcd) or as an .iso of its data track has the same boot
sector; the cue / bin and the CHD have the same identity too (so a netplay peer may hold either), the .iso not when the disc has
audio tracks.

**Multi-disc games.** The apps open the disc and its "(Disc n)" siblings in the same folder (or an `.m3u` list on the desktop)
and hand the core all of them; the core's bay has one `CdRom` slot and an image per disc (`ReadOnly`, no overlay). The Media
menu's Insert / Eject / Next commands travel in the input frame like every other media command, so a disc swap replays in
movies, rewind and netplay; the core opens and closes the tray (`MegaCd.Discs.cs`). A state records which disc was in the
drive by its index.

## Hostile input (limits)

Every file here comes from whoever made it: a zip, a CHD, a cue sheet, a playlist, an overlay, a netplay peer. What the readers take
and how much they may hold, in one place:

- **Zips.** The images of one zip share a byte budget (`ZipBudget`, 256 MiB: `ZipLimits.MaxZipBytes`) and a count (16 images:
  `ZipLimits.MaxZipImages`). An entry that does not fit stops the reading there; the images before it stay, and the set's
  `Problems` says how many were read (the apps show it). A damaged entry (bad deflate data or a CRC that does not match; an entry
  holding more than its header says fails its CRC) is an `InvalidDataException`, never a cut. An entry holding less than its header
  claims is read as it is (.NET stops at the data) and is accepted. Each entry is also capped at one image (64 MiB).
  The cores' zips (MSX, Commodore, Atari 8-bit) read through the same budget.
- **Copy on write.** `MediaImage` keeps the original file's bytes and makes its working copy (`Data`) at the first write. Until then
  `Data` is the original's array; after a write it is the working copy, so a holder of the array from before the write reads the
  original: read through the image (`Data` each time), as `AtxDisk` does. Revert and an overlay's apply restore the original.
- **Playlists (`.m3u`).** A line is a bare name or a relative path inside the list's folder, with `/` or `\` as the separator. Refused
  (the whole list): a drive, a rooted or network path, a `..` part, an empty part, a file of another format than the slot's (a zip is
  allowed), a folder, a missing file, a link, or a folder on the way that is a link or a junction (every folder is checked, not only
  the file). The Sega CD's list reader uses the same check, and has no size cap: a CD is read in place (a disk's size is checked when
  it is read into memory, `MediaSet.AddFile`).
- **Overlays.** A damaged `<game>.<CRC>.ovl` is renamed `<game>.<CRC>.ovl.bad` (then `.2.bad`, `.3.bad`, ...) and reported, so
  the next save does not write over the user's earlier changes.
- **Bay states.** An image index below -1 is a damaged state; a state cut short is an `InvalidDataException` ("cut short"), like
  any other damage.
- **Netplay.** A game received from a peer has no file here, so it has no siblings: the Atari, Commodore and MSX openers take
  `siblings: false` for it (on Android, always: a game there is a document). Its name is never looked up in the working folder. A
  received single disk is a one-image set, as a disk opened from a file is (the Atari and Commodore openers make it; the MSX core
  makes it when no set is given), and a state checks the image by its CRC, so the two sides' bays match.
- **CHD.** A disc's CHD may hold no more than a disc's sectors plus the track padding (`CdImage.MaxSectors`, `MaxTracks` 99): a
  larger header is refused before its map is read. The map is checked against the file before any array sized by the hunk count is
  made: a plain map is 4 bytes a hunk, so it must lie in the file; a compressed map of `n` hunks needs at least `n / 736` bytes (a
  hunk takes a bit, a run of up to 274 hunks at least three). A parent hunk is refused (parents are not read). A compressed hunk is at
  most one hunk plus 1 KB. More than 99 tracks is refused (the identity writes the count in a byte).
- **Atari track images (`.atx`).** A sector's data offset is summed in 64 bits; a sector whose bytes are not all in the file reads as
  record not found (10h), never as an exception.

The checks are in `NesTest mediatest` (the hostile part: `tools/NesTest/MediaTest.Hostile.cs`: a CHD header that claims 2^24 hunks,
structured random compressed maps with a valid CRC, a parent or oversized hunk, 100 tracks, a mutated cue sheet, a zip past its
budget, unsafe playlist lines, a bay state with index -2, a damaged overlay, a received game beside a same-named file, a damaged zip
entry, a zip's disk count and budget, a junction on a playlist's path, a 300 MB CHD in a list, the CHD map's bound with no size cap,
the copies of a state load, the netplay host's Atari, C64 and MSX disks) and
`ataritest` (a mutated `.atx`).
