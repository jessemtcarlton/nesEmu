# CHD reader: provenance

The CHD reader in `src/NesCore/Media/Cd` (`ChdFile*.cs`, `CdImage.Chd.cs`, `LzmaDecoder.cs`, `FlacDecoder.cs`,
`CdSectorEcc.cs`) and the test writer `tools/NesTest/ChdWriter.cs` were written for BeamRacer without reading the source code
of MAME, chdman, libchdr or any emulator or library that reads CHD files. CHD has no published specification: its layout is
described only by the source code of the programs that write it. So the container and the CD codecs' wrappers were learned
**black box**: MAME's own `chdman.exe` (MAME 0.289, the official Windows binary from the project's GitHub release, SHA-256
checked against the release's `SHA256SUMS`; only `chdman.exe` was extracted, run from a temporary folder outside the repository
and deleted afterwards) was given inputs designed for each question, and the bytes it wrote were compared with the inputs. The
three general-purpose codecs have public specifications, used as written. No chdman binary, disc or BIOS is in the repository.

A note on prior knowledge: this reader was written by an AI coding agent (Claude). Its training data may include public
descriptions of CHD, and possibly code that handles it; nothing was looked up in such code during this work. Every structural
fact below was established, or confirmed, by an experiment on chdman's output, and the reader is checked against chdman's
files (every hunk's CRC, both SHA-1s, extractcd's sectors), which is the evidence the format is right, whatever suggested a
hypothesis first.

## Public documents used

- **LZMA**: Igor Pavlov, `lzma-specification.txt` (the LZMA SDK, public domain): the range decoder, the probability model, the
  literal, match, rep and short-rep packets, the state machine, the distance slots, the length coder. Our decoder is a fresh
  implementation of that description that writes straight into the output buffer (a CHD hunk is the whole dictionary).
- **FLAC**: RFC 9639 (Free Lossless Audio Codec, 2024): frame header with its UTF-8-coded number, block size and sample rate
  codes and CRC-8, subframes (constant, verbatim, fixed orders 0-4, LPC orders 1-32), wasted bits, the Rice-coded residual
  with its partitions and escape, the stereo decorrelation modes, the CRC-16 at the frame's end.
- **Deflate**: RFC 1951, through .NET's `System.IO.Compression.DeflateStream` (raw deflate, no zlib header).
- **ECMA-130** (2nd edition, June 1996), "Data interchange on read-only 120 mm optical data disks (CD-ROM)": the sector layout
  (sync, header, mode 1 user data, EDC, the eight zero bytes, P and Q parity), the EDC's polynomial
  (x^16+x^15+x^2+1)(x^16+x^2+x+1) over bytes 0-2063, and annex A's Reed-Solomon product code over GF(2^8) with
  x^8+x^4+x^3+x^2+1: the 1170 words from byte 12, P over 43 columns of 24 words (+2 parity), Q over 26 diagonals of 43 words
  (+2 parity), word index (44m + 43n) mod 1118. Checked on real sectors: our EDC and parity reproduce the stored bytes of every
  sector tried in a user's cue/bin image (read in place, not copied).
- **chdman's own help** (`chdman help createcd`, `createraw`; `chdman info -v`): the command options, the codec names and their
  descriptions ("CD LZMA", "CD Deflate", "CD FLAC"), the hunk statistics.

## Experiments and what they showed

Inputs were made by small scripts: patterned data (each hunk distinct, compressible), random data (incompressible), zero hunks,
repeated hunks, a synthetic disc with a mode 1 data track (some sectors with correct EDC/ECC, some with a deliberately wrong
ECC byte, some all-zero user data), an audio track with an INDEX 00 pregap in the file, an audio track with a cue `PREGAP`
(not in the file), a mode 2 track, a cooked MODE1/2048 track with a `POSTGAP`. Each was turned into CHDs with `createraw` /
`createcd`, forcing one codec at a time (`-c none`, `-c zlib`, `-c cdzl`, `-c cdlz`, `-c cdfl`), and read back with
`chdman info -v`, `verify` and `extractcd`.

### Header (124 bytes)

From `-c none` and `-c zlib` files of known sizes: tag `MComprHD` at 0; big-endian header length 124 at 8 and version 5 at 12;
the four codec tags at 16-31 (the `-c` list, zero for unused, all zero for `none`); 64-bit logical size at 32 (24 576 for six
4096-byte hunks; for a CD, frames x 2448); 64-bit map offset at 40; 64-bit metadata offset at 48 (0 with no metadata); 32-bit
hunk size at 56 (the `-hs` value; 19 584 = 8 frames by default for CDs); 32-bit unit size at 60 (`-us`; 2448 for CDs). Then
three 20-byte SHA-1s: at 64 the value `info` prints as "Data SHA1", at 84 "SHA1", at 104 the parent's (zero without
`-op`). An uncompressed CHD has both SHA-1s zero.

### Metadata

At the metadata offset: tag (4), flags (1; 01h on CD track entries), length (3, big-endian), the next entry's offset (8, 0 at
the end), the data. The CD track entries are text with a terminating zero, one per track, as `info` prints them:
`TRACK:n TYPE:t SUBTYPE:s FRAMES:f PREGAP:p PGTYPE:g PGSUB:s POSTGAP:q` (tag `CHT2`).

### Overall SHA-1

Hypotheses tried against the header of a `cdzl` file: SHA-1 of the data's SHA-1 followed by, for each entry with flag bit 0,
its tag and the SHA-1 of its data; the 24-byte records in file order did not match, **sorted in ascending byte order** they
did. Confirmed on every CHD on the test drive (`chdverify`).

### The map

- `-c none`: four bytes a hunk, big-endian, the hunk's file offset divided by the hunk size; 0 for a hunk of zeros (the zero
  hunk of a pattern A R A Z A R input), and repeated hunks stored again.
- Compressed: a 16-byte header at the map offset, then a bit stream, most significant bit first. Fields found by locating the
  hunks in the file (the random hunk is stored raw, so its offset gives the first hunk's compressed length): 32-bit length of
  the bit stream; 48-bit offset of the first hunk; a CRC-16; the bit widths of the compressed-length field (13 for 4096-byte
  hunks, 11 when all are short), of the self-reference field (0 when only hunk 0 is referred to, 2 with references up to
  hunk 2) and of the parent field (6 with parent offsets up to 56); a zero byte.
- The bit stream starts with a code table for 16 symbols: 4-bit code lengths, where 1 is an escape followed by either 1 (a
  length of 1) or a length and a count less 3 (a run). Read this way, one all-deflate file used only symbol 0 and another all-raw
  file symbols 4 and 7, and every table ended exactly at 16 symbols. Codes: the longest codes are the lowest numbers, each
  shorter length starting at half of where the longer one ended (the alternative, shortest-first as in deflate, did not decode
  the A R A Z A R map; this one decoded it to the hunk kinds `info` reported).
- Then a symbol per hunk: 0-3 the codec in that header slot, 4 stored raw, 5 a copy of another hunk (number in the self field),
  6 a parent's hunk (offset in units in the parent field), 7 and 8 runs of the previous kind (count = next symbol + 3, or 16 x
  symbol + symbol + 19: one deflate file of 40 hunks used symbols 8, 1 and 5, 3 + 16 + 21 = 40), 9 a copy of the hunk copied
  last, 10 of the one after it, 11-13 the parent forms (at this hunk's position, the last parent offset, the one after it).
  The kind before the first hunk counts as 0 (runs of 3, 4, 5 and 8 deflate hunks needed no explicit 0).
- Then each hunk's fields in order: codec hunks a length and a CRC-16, raw hunks a CRC-16, copies their self field when the
  kind is 5, parents their parent field when 6. The hunks' offsets are not stored: they follow each other from the first
  offset.
- The hunk CRC is CRC-16 with polynomial 1021h, initial FFFFh, not inverted, over the decoded hunk (computed for hunks of
  known contents: the init-0 variant did not match, init FFFFh did).
- The map's CRC (the header's) is the same CRC-16 over 12 bytes a hunk: the kind (0-3, 4, 5 for every copy form, 6 for every
  parent form), the length (24 bits), the offset (48 bits: the file offset, the copied hunk's number, or the parent unit) and
  the hunk CRC (0 for copies). Four hypotheses tried; this one matched all four test files.

**A chdman bug, recorded so it is not taken for ours**: when the map's bit stream ends exactly on a byte boundary, chdman 0.289
writes the last byte as zero (a one-hunk `-c zlib` file: its map's last byte should hold the hunk CRC's low byte). chdman itself
then refuses the file ("Decompression error"), and so does BeamRacer (the map CRC does not match). Also, `createcd` with a
hunk size of 64 KB or more (`-hs 78336`) wrote a file chdman could not open; the 3-byte length field the reader uses for such
hunks is therefore **(unverified)**; no CD CHD seen uses such hunks.

### The CD codecs

Each CD hunk is `hunk size / 2448` frames of 2448 bytes: the 2352-byte sector, then 96 bytes of subcode (zeros when the track's
SUBTYPE is NONE). Found with `-c none` against the synthetic disc: data sectors stored as they are, **audio samples swapped to
big-endian**, each track's frames padded with zero frames to a multiple of four (track lengths 20, 18, 7 and 6 took 20, 20, 8 and
8 frames; on a commercial disc the sum of FRAMES plus that padding gave the header's unit count exactly).

- `cdzl` / `cdlz`: one byte of bitmap per eight frames (bit 0 = the hunk's first frame), then the compressed length of the
  sector part (2 bytes for 19 584-byte hunks), then the frames' 2352-byte sectors deflated / LZMA-coded as one block, then the
  96-byte subcodes deflated as one block. The bitmap on the synthetic disc was FFh, E3h, 0Fh, 00h...: exactly the mode 1
  sectors whose ECC was right (the three with a broken ECC byte had their bit clear). In those sectors the stored bytes differed
  from the input only in the sync (0-11) and the P / Q parity (2076-2351), both zero: the header, user data and EDC are kept.
  The reader writes the sync back and recomputes the parity (ECMA-130); the hunk CRC proves the result is the original.
- LZMA parameters: no properties are stored. Decoding with lc 3, lp 0, pb 2 (LZMA's defaults) gave the full sector block and
  the hunk CRCs then matched; the dictionary is the hunk.
- `cdfl`: no header: the hunk starts with a FLAC frame sync (FFF8h). The frames' block size is in the header (2352 samples on
  the synthetic disc, two frames for 4704 stereo samples); the 16-bit samples, written as big-endian bytes, give the sector
  part (also for data sectors, which chdman compresses this way when it is smaller); after the last FLAC frame's CRC-16
  comes the deflated subcode. No ECC bitmap.
- Track layout from the CHT2 entries, checked with `extractcd` against the cue sheet chdman was given: an INDEX 00 pregap in
  the file becomes `PREGAP:n PGTYPE:V<type>` and its sectors are stored at the track's start (FRAMES counts them); a cue
  `PREGAP` becomes `PREGAP:n` with a PGTYPE without V and is not stored; a `POSTGAP` is not stored either. A cooked track
  (TYPE MODE1, 2048 bytes) keeps its data at the start of each frame.

### What is not read

Parent CHDs (refused with a message: a stand-alone copy is one `chdman copy` away), CHD versions before 5, the `zstd`, `cdzs`,
`huff`, `flac` (raw) and A/V codecs (none of the discs available uses them), GD-ROM track tables (`CHGT`), subcode R-W (stored,
but the CD layer makes subchannel Q itself, as it does for cue sheets).

## Validation

`NesTest chdverify <dir>` decodes every hunk of every CHD and checks each hunk's CRC-16, the data SHA-1 and the overall SHA-1;
`--cue` compares every sector, subchannel Q, the table of contents and the disc identity with a cue sheet of the same disc.
`NesTest mediatest` builds CHDs with the test writer (all codecs, copies, runs, the uncompressed form) and compares them with
the cue sheet they came from. During development the writer's files passed `chdman verify`, and chdman-made CHDs of the
synthetic disc passed `--cue` against the original cue sheet.

Results on 2026-12-22, on the user's files (read in place; none copied):

- `chdverify` on all 18 CHDs (14 Sega CD discs, 3 of them hacks, and 4 FM Towns discs; cdlz, cdzl and cdfl hunks, 7 to 52
  tracks): 18 / 18 good, every hunk's CRC-16 and both SHA-1s, 35 MB/s overall on a loaded machine (24 to 84 MB/s a disc;
  LZMA-heavy discs are the slowest). A single-speed drive reads 0.18 MB/s, so the reader needs well under 1% of a core
  during play; the compat sweep measured 1.2 to 2.1 ms a frame for the whole Sega CD with the disc read from CHD.
- `chdverify --cue` against `chdman extractcd` output: The Terminator and Final Fight CD match sector for sector (raw
  sectors, subchannel Q, the table of contents and the disc identity). Sonic CD++ first showed a different last track; the
  cause was BeamRacer's cue reader, which took every sector of a `.bin` to be the size of the track at hand, while chdman's
  cue puts a MODE1/2048 track and 2352-byte audio tracks in one file. The cue reader now counts each track's sectors at its
  own size (`CdImage.Layout`; `mediatest` "mixed sector sizes").
- The test writer's file of the Sega CD test disc (`segacdtest --keep`) passes `chdman verify`, and `chdman extractcd` of it
  gives the test disc's `.bin` byte for byte.
- `segacdtest` boots that CHD to the same machine state as the cue sheet, with the same disc identity, RetroAchievements
  hash and netplay match.
- The two chdman faults met on the way (the map's lost last byte, CD hunks of 64 KB or more) are described above.
