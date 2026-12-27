# Commodore disks and drives: sources and notes

Part of the Commodore core (`src/CommodoreCore`): disk image formats, GCR, the CBM DOS file system, the IEC serial bus, a
ROM-less virtual drive and the true 1541. Written from public documentation only. No emulator's source code was read (VICE,
Frodo, Hoxs64, CCS64, MAME, Denise, micro64, nibtools' and other tools' source included), and no Commodore ROM was read or
disassembled: the user's 1541 ROM runs as a black box, and the tests only check that it boots (the program counter stays in a
small part of the ROM with the light off) and talks over the bus.

## Sources

| Source | Used for |
|---|---|
| Immers and Neufeld, "Inside Commodore DOS" (Datamost, 1984), https://archive.org/details/Inside_Commodore_DOS | GCR 4-to-5 table, sector header and data block layout, checksums, sync marks, gaps, speed zones and sectors per track, the BAM and directory layout, file chains, the DOS's interleave (10 for files, 3 for the directory), block allocation order, commands (N, S, R, C, V, I, U1/U2, B-P) and error codes |
| Commodore, "1541 User's Manual", https://archive.org/details/1541_Users_Manual | error channel messages and numbers, the directory listing's form, command channel syntax, file types and the `,S,W` open syntax |
| Commodore, "1541 Disk Drive Service Manual" (PN 314002-04) and the 1540/1541 schematics (251748, 1540008), https://archive.org/details/1541_Service_Manual and https://www.zimmers.net/anonftp/pub/cbm/schematics/drives/new/1541/ | the drive's memory map and address decoding, VIA 1 / VIA 2 port wiring (IEC lines through 7406 inverters, the ATN acknowledge XOR gate, device jumpers; stepper phases, motor, LED, write protect, bit rate select, SYNC, byte ready to CA1 and the CPU's SO pin gated by SOE on CA2, CB2 read/write mode), the 16 MHz clock divided by 13-16 for the four bit rates |
| Peter Schepers, "D64 (Electronic form of a physical 1541 disk)", http://unusedino.de/ec64/technical/formats/d64.html | D64 sizes (35/40/42 tracks, with or without the error bytes), the error byte codes, BAM layout including the A0h padding, the directory entry fields |
| Peter Schepers, "D71 (Electronic form of a double-sided 1571 disk)" and "D81 (Electronic form of a 1581 disk)", http://unusedino.de/ec64/technical/formats/d71.html and d81.html; Commodore "1571 User's Guide" and "1581 User's Guide" | D71: 70 tracks, the double-sided flag in 18/0 byte 3, the free counts of tracks 36-70 at 18/0 DDh, their bitmaps in 53/0, track 53 kept out of use; D81: 80 tracks of 40 sectors, header 40/0 (name at 04h, ID 16h, DOS type "3D"), the two BAM sectors 40/1 and 40/2 (6 bytes per track from 10h), the directory from 40/3; the drives' interleaves (1571: 6 for files; 1581: 1) and blocks free of a blank disk (1328, 3160) |
| Peter Schepers, "G64 (Raw GCR binary image of a 1541 disk)", http://unusedino.de/ec64/technical/formats/g64.html | G64 header, half-track offset and speed tables, speed zone maps, track length words |
| The No-Intro "Commodore 64 (PP)" .nib files themselves (read only, header bytes inspected), and the nibtools project page https://c64preservation.com/dp.php?pg=nibtools (not its source) | NIB header (signature, version, half track / density pairs from 10h), 8 KB raw track reads from 100h, byte-aligned after each sync |
| Jim Butterfield, "How the VIC/64 Serial Bus Works", Compute! issue 50 (July 1984), https://www.atarimagazines.com/compute/issue50/207_1_HOW_THE_VIC_64_SERIAL_BUS_WORKS.php | the IEC protocol at line level: talker / listener handshakes, bit timing, EOI by a 200 us delay and its 60 us acknowledge, the frame acknowledge within 1 ms, ATN and the command bytes, the talk turnaround |
| Commodore 64 Programmer's Reference Guide, ch. 6 (input/output: the serial bus) and appendix on CIA 2, https://archive.org/details/c64-programmer-ref | serial bus commands (LISTEN 20h+n, TALK 40h+n, UNLISTEN, UNTALK, secondary / OPEN / CLOSE), the C64's IEC wiring on CIA 2 PA3-PA7 |
| VIC-20 Programmer's Reference Guide (memory map and VIA pin tables), https://archive.org/details/VIC-20_Programmers_Reference_Guide_1983_Commodore | the VIC-20's IEC wiring on VIA 1 / VIA 2 |
| MOS 6522 VIA data sheet | CA2 / CB2 handshake and pulse output modes (the fix in `Via6522.cs`, below) |

## What is where

| File | What |
|---|---|
| `Gcr.cs` | GCR tables, block encode / decode, header and data blocks, speed zones and track capacities |
| `D64Format.cs` | D64 geometry and sizes |
| `GcrDisk.cs` | half-track GCR tracks from D64 / G64 / NIB, track decoding to sectors, G64 writer, writing a drive's track back to the image |
| `CbmGeometry.cs` | the 1541 / 1571 / 1581 geometries: tracks, sectors per track, directory track, interleaves, header offsets, the image size each comes from |
| `CbmDisk.cs`, `CbmDisk.Commands.cs` | the DOS file system over a D64 / D71 / D81 `MediaImage`: BAM, directory, wildcards, read / write / scratch / rename / copy / new / validate, the "$" listing |
| `CbmStatus.cs`, `CbmDirEntry.cs`, `CbmFileType.cs` | error channel messages, directory entries, file types |
| `IecBus.cs` | the three open-collector lines as a wired AND |
| `VirtualDrive.cs`, `VirtualDrive.Iec.cs` | the ROM-less drive: channels and commands; the bus protocol state machine |
| `Drive1541.cs`, `Drive1541.Disk.cs` | the true drive: CPU, RAM, ROM, VIAs, IEC wiring; the mechanism (stepper, rotation, GCR read / write, SYNC, byte ready) |

## Decisions and approximations

- **Disk rotation**: 300 rpm = 200 000 drive cycles a revolution. The track under the head passes at its own length (8 bits per
  GCR byte per revolution) with an integer accumulator, so a track's bit rate is exact over time and the bit-rate select bits
  (VIA 2 PB5-6) only matter where there is no track (writing a fresh track uses the selected rate). Reading a track at the
  wrong density therefore still reads it (real hardware would misread): a copy-protection check that relies on that would pass.
- **No flux** (no disk, an empty half track) reads as zero bits; real heads read noise there.
- **Half tracks** of a D64 hold nothing; G64 and NIB half tracks are used when present. No crosstalk between neighbouring tracks.
- **Byte ready** is a one-cycle low pulse on VIA 2 CA1 and, with SOE high, sets the CPU's V flag at once.
- **Writing**: only the track under the head can hold unsaved writes. It goes back to the image when the head leaves it, the
  motor stops, after one second without writing, or on `Flush()`. A D64 gets the sectors that decode cleanly (header + data
  checksums); anything else the drive wrote on that track (custom formats) is lost when the track is rebuilt from the D64. A
  G64 gets its track bytes in place (a track the G64 did not have stays in memory only); a NIB gets the track repeated through
  its 8 KB slot. Write protect (the bay's switch or a read-only image) makes the sensor read "protected" and the head write
  nothing.
- **Disk change**: the write-protect sensor reads "protected" for 0.2 s after an insert or eject, as the disk's edge passes it.
- **Save states**: the drive state holds the CPU, VIAs, RAM, head, rotation, shift registers and the current track (8 KB). The
  other tracks are a cache rebuilt from the image, whose overlay the `MediaBay` saves before the drive; the machine calls
  `AfterStateLoad(image, writeProtected)` after loading.
- **NIB**: one revolution is cut out of the 8 KB read by finding where the 64 bytes after the first sector header's sync repeat
  (within 8 % of the zone's nominal length); a track without sync keeps the nominal length. The cut is byte-exact, not bit-exact.
- **G64 speed maps** (per-byte zones): the first byte's zone is used for the whole track.
- **Bus timing**: the virtual drive as talker holds each bit 70 us before releasing CLK (the documented typical bit set-up) and
  60 us valid; the test's computer side does the same. A 70 us set-up matters: the true 1541 debounces its line reads, and
  with a 30 us set-up its listener missed the first bit (observed on the bus, not read from the ROM). The computer must also
  wait as long as it takes for a busy 1541 to become ready (spin-up and directory search take hundreds of ms), as the KERNAL
  does.
- **Listing links**: the virtual drive's "$" listing carries real line links from 0401h; the 1541 sends dummy ones (BASIC
  relinks the program after loading), so code that reads a listing must not rely on either.
- **Virtual drive**: answers the standard protocol only. Fast loaders (which upload drive code with M-W / M-E and use their own
  protocol) do not work; M-W / M-E are accepted and ignored, M-R answers zeros. G64 / NIB are decoded to sectors and served
  read only. REL files are not supported (they read as their raw chain). The version message is BeamRacer's own wording
  ("73,BEAMRACER VIRTUAL DOS,00,00").
- **CBM DOS allocation**: the first block on the free track nearest track 18 (17, 19, 16, 20, ...), the lowest free sector; the
  next ones 10 sectors on (then the next free after that) on the same track, then the next track outward, then the other half.
  The BAM covers tracks 1-35 (40-track BAM extensions are not written).

## Fix to `Via6522.cs`

The CA2 / CB2 **pulse** output modes (PCR 101 / 101x) went low on the port access but never came back high, and the CA2
**handshake** mode did not start on a read of ORA (the data sheet: CA2 goes low on a read or write of port A). Both are fixed:
the pulse lasts one cycle, the handshake starts on reads too. The 1541 does not use these modes; the VIC-20 may.
