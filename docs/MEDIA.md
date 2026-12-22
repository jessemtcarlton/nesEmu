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
is at most 64 MiB in memory; a CD's data tracks will be read from their files instead (a later addition: `MediaImage` for a CD
would hold the table of contents, the core reads sectors through a reader the host gives it).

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
