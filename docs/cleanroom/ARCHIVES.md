# 7z reader: provenance

The 7z reader in `src/NesCore/Media/SevenZip` (`SevenZipArchive*.cs`, `SevenZipEntry.cs`, `LzmaStream.cs`) and the disc
unpacking in `src/NesCore/Media/Cd/CdImage.SevenZip.cs` were written for BeamRacer without reading the source code of 7-Zip,
p7zip, the LZMA SDK's C / C++ / C# / Java decoders, libarchive, py7zr, SharpCompress or any other archiver or emulator. No
library was added: the user asked that code from another project be avoided, or be an optional install.

A note on prior knowledge: this reader was written by an AI coding agent (Claude). Its training data may include the public
format documents below and possibly code that reads 7z; nothing was looked up in such code during this work. The reader is
checked against archives that the 7-Zip command line made (black box), file by file against the CRCs 7-Zip stored.

## Public documents used

- **7z container**: Igor Pavlov, `7zFormat.txt` (shipped with 7-Zip and the LZMA SDK, public domain): the 32-byte signature
  header (signature, version, start header CRC, next header offset / size / CRC), the variable-length NUMBER, the property IDs,
  PackInfo, CodersInfo (folders: coders with their method ID, in / out stream counts and properties; bind pairs; packed
  streams; unpack sizes; CRCs), SubStreamsInfo, FilesInfo (empty stream, empty file, names in UTF-16LE), the encoded header.
- **LZMA**: Igor Pavlov, `lzma-specification.txt` (LZMA SDK, public domain): range decoder, literal / match / rep model, length
  and distance coders, the properties byte (lc, lp, pb) and the dictionary size. The same document the CHD reader's
  `LzmaDecoder` follows (docs/cleanroom/CHD.md); `LzmaStream` is a new streaming form of it, with a sliding window.
- **LZMA2**: the chunk format as the xz file format description (`xz-file-format.txt`, public domain) and 7zFormat.txt name it:
  the control byte (00h end; 01h / 02h a stored chunk with / without a dictionary reset; 80h-FFh an LZMA chunk, bits 5-6 the
  reset level: nothing, state, state and new properties, everything), the unpacked size (21 bits, less one) and packed size
  (16 bits, less one), big-endian, the properties byte, and the dictionary-size byte of the coder's properties.
- **Deflate**: RFC 1951, decoded by .NET's own `System.IO.Compression.DeflateStream`.
- **Delta**: 7zFormat.txt's method list (ID 03, one property byte: distance less one); each byte is added to the byte that many
  places before it.
- **Method IDs** (7zFormat.txt, "Methods.txt"): 00 Copy, 03 Delta, 030101 LZMA, 21 LZMA2, 040108 Deflate; refused by name:
  06F10701 AES-256 (encrypted), 030401 PPMd, 040202 BZip2, 040109 Deflate64, 03030103 / 04 BCJ x86, 0303011B BCJ2, and the
  other branch filters.

## Established black box

`scripts/make-archive-fixtures.py` writes generated files (text, noise, a file whose repeats lie past a 64 KiB dictionary, an
empty file and folder, a tiny iNES image, a synthetic two-track CD with its cue sheet) and has `7z.exe` pack them with each
coder. What the archives showed:

- 7-Zip's solid blocks of a disc set put the `.bin` files before the `.cue` (the block is ordered by extension), so a sheet
  usually comes out after the tracks it names. `CdImage.SevenZip.cs` therefore reads the sheet first only when at most 16 MiB
  of the block lie before it; otherwise it unpacks the sheet and the files beside it in one pass and drops those the sheet
  does not name.
- An LZMA2 block of incompressible data is written as stored chunks (control 01h / 02h), mixed with LZMA chunks: the chunk
  headers of `files-lzma2-solid.7z` (read by a script, not by BeamRacer) are a stored chunk with a dictionary reset, three
  stored chunks without one, an LZMA chunk with a state reset and new properties (C0h-DFh), then one with no reset (80h-9Fh),
  then 00h.
- Folders and empty files have no stream (the empty-stream bits), and an empty file is marked in the empty-file bits.

## Limits (untrusted input)

Header at most 64 MiB (read as it is unpacked, never allocated at a claimed size); at most 2^20 files; sizes at most 2^40; the
LZMA dictionary at most 256 MiB, and the window starts at 64 KiB and grows only as data fills it; every distance checked
against the bytes in the window; every file's CRC checked; a disc unpacks to at most 2 GiB, after the temporary folder's drive
is checked for room. `NesTest archivetest` fuzzes the reader (header bytes changed with the CRCs made right, packed bytes
changed, archives cut short): the only outcomes are read or refused with `InvalidDataException`.
