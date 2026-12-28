# Built-in FDS BIOS provenance

`src/NesCore/Fds/Bios/*.s` is BeamRacer's own replacement for the 8 KB Famicom Disk System BIOS ($E000-$FFFF), MIT licensed
like the rest of BeamRacer. It is assembled by `NesTest fdsbiostest build` (the small two-pass assembler in
`tools/NesTest/Asm6502.cs`) into `src/NesCore/Resources/fdsbios.bin`, which NesCore embeds; `NesTest fdsbiostest` checks that
the committed binary is exactly what the sources assemble to.

## How it was written

From public documentation, and from watching the original BIOS as a black box in BeamRacer's own emulator.

Not read, at any point: the original BIOS's code (it was never disassembled, dumped or printed, and no disassembly listing of
it was opened, on the web or elsewhere), any other emulator's source, and any other replacement BIOS's source. The original
`disksys.rom` is not in the repository and is not needed to build or test BeamRacer; the comparison tests use it only when
`NES_FDS_BIOS` points to the user's own copy.

The boot screen is BeamRacer's own (a plain "BEAMRACER DISK BIOS" title and status line in an original 5x7 font). The
Nintendo logo, the licence ("kyodaku") screen and its check, and any Nintendo trademark are not reproduced.

### Documents used

- NESdev wiki, **FDS BIOS** (https://www.nesdev.org/wiki/FDS_BIOS): the call list with entry addresses, parameters and
  results; error codes; zero-page mirrors ($F9-$FF) and their power-on values; the $0100-$0103 NMI/IRQ/reset controls and
  the game vectors at $DFF6-$DFFF; the VRAM structure, VRAM buffer, read buffer, LoadTileset flags and object structure
  appendices; the power-on state; the boot-file and licence-bypass notes.
- NESdev wiki, **Family Computer Disk System** (https://www.nesdev.org/wiki/Family_Computer_Disk_System): the RAM adaptor's
  registers ($4020-$4033), the drive control bits, the transfer and CRC sequence, the IRQ timer.
- NESdev wiki, **FDS disk format** (https://www.nesdev.org/wiki/FDS_disk_format): blocks 1-4, gaps, start marks, CRCs, the
  disk header fields.
- NESdev wiki, **Programming the FDS** (https://www.nesdev.org/wiki/Programming_the_FDS): how games use the calls, the
  VINTWait/vblank note.
- NESdev wiki talk pages **Talk:FDS BIOS** (https://www.nesdev.org/wiki/Talk:FDS_BIOS) and **Talk:Family Computer Disk
  System** (https://www.nesdev.org/wiki/Talk:Family_Computer_Disk_System): the disk-ID comparison and the write calls'
  side effects.
- NESdev wiki, **Game bugs** (https://www.nesdev.org/wiki/Game_bugs): checked for FDS BIOS entries.

One site (TCRF) carried text addressed to AI agents; it was ignored and nothing from it was used.

### Black-box observation

`NesTest fdsbiostest` runs the original BIOS and ours in BeamRacer and compares only what a game or the console can see:

- `survey`: every FDS disk in the library booted with the original BIOS for 3600 frames, recording which BIOS addresses game
  code jumps to or reads (the entry points in use, including the undocumented ones listed below), the disk errors returned and the frame
  the game starts at.
- `probe`: the BIOS's register traffic (PPU, controller and disk registers, with the frame and the cycle gap; the bytes a
  BIOS writes to VRAM are counted, not shown), the registers and zero page at a chosen call and its return, and the RAM,
  palette and pattern-table occupancy when the game starts.
  With `--gameio` it also logs the game's own register traffic and the BIOS addresses a game reads as data (the address
  only, never the byte); `--sumat` sums a range of the game's memory when it reaches an address; `--entrypoke` changes
  memory as the game starts, to find what a game depends on.
- `call`: one call with chosen registers, inline bytes and memory through both BIOSes, printing every RAM, PRG RAM, VRAM and
  OAM byte it changed and its register traffic.
- the unit run (default): a fixed set of such calls through both BIOSes, reporting what differs.

Where the documents were silent, the behaviour was set from these observations; the source comments mark those places
"(observed)".

### Undocumented entry points

The survey found games jumping to BIOS addresses the call list does not name. Each was given an entry at the same address,
with the behaviour set from `call` observations (registers, zero page and disk register traffic before and after):

| Address | Used by | Observed behaviour |
|---|---|---|
| $E3E7 | Tobidase Daisakusen's own loader | Takes the two pointers after its caller's JSR into $00-$03 and moves that return address past them; $04 = stack pointer - 1. |
| $E68F | Tobidase Daisakusen | Starts a block: A = the block code expected; returns the error code on a mismatch. |
| $E4F9 | Tobidase Daisakusen | Loads, or skips when $09 is set, the data of the file whose header was just matched. |
| $E778 | Xevious, Pac-Man, Galaxian, Tobidase Daisakusen and others | Ends a disk access: the drive mirror ($FA) AND $3F OR $02 to $4025; A = X = 0; I clear. |
| $E8DB | Big Challenge! Dogfight Spirit | PrepareVRAMString without its inline arguments: $00/$01 = data, $02/$03 = VRAM address (low, high), $04 = length; moves $02/$03 down a row. |
| $EE24 | several | The reset entry. |

## Documented bugs and quirks of the original BIOS

Only what a public source documents, or what was observed with the black-box tests above, is listed.

| Quirk | Source | Do games depend on it? | Built-in BIOS |
|---|---|---|---|
| Files whose load address is below $2000 are skipped ("dummy" loads) except in $0200-$07FF and $1200-$17FF (the wiki calls the $2000 bound "likely a bug", $6000 intended). Observed in detail: only the start address is tested, as address AND $07FF >= $0200, so $0A00-$0FFF and $1A00-$1FFF load too, and a file that starts in range keeps writing past its end (the original hangs when one runs into zero page). | FDS BIOS wiki; observed | Yes: the licence-screen bypass loads a small file to $2000 (PPUCTRL) to switch NMIs on during loading; others load to the mirrors. | Reproduced (the start-address rule; a file overrunning into zero page does not hang ours). |
| A load that runs past $FFFF is also treated as a dummy load. | FDS BIOS wiki | Unknown | Reproduced. |
| VINTWait returns with the I flag set. | FDS BIOS wiki | Games written for it re-enable IRQs themselves. | Reproduced. |
| VINTWait does not clear a pending vblank flag first, so it can miss a frame if $2002 was not read ("bit $2002" first). | Programming the FDS | Game timing | Reproduced (the hardware behaviour follows from the same sequence). |
| The disk ID comparison treats the game type byte as part of the 4-byte name (one error code, $05, for both). | Talk:FDS BIOS | Games pass $FF to skip fields; a strict split would change error codes only. | Reproduced. |
| WriteFile/AppendFile set the file count to the new file's position + 1, hiding any files after it. | Talk:Family Computer Disk System, FDS BIOS wiki | Save systems overwrite their last file on purpose. | Reproduced. |
| ReadOrDownVerifyPads can still accept a corrupted read: its loop is slow enough that a DPCM fetch can hit both reads (wiki: unverified). | FDS BIOS wiki | Games that use DPCM | Same two-read check. |
| ReadDownExpPads does not repeat its read, so it is not safe with DPCM playing. | FDS BIOS wiki | As above | Reproduced. |
| AppendFile: when the verify after writing fails, the file count is decremented, hiding the file just written. | FDS BIOS wiki | Save code that checks the error | Reproduced. |
| VRAMStructWrite sub-structure calls use the stack; the wiki warns the nesting depth must be limited. Observed: an end mark inside a sub-structure, or a return ($60) at the top level, makes the original return through the wrong stack bytes (a hang or a jump into data). | FDS BIOS wiki; observed | No: either case crashes the original | Reproduced (the same stack use; both cases are undefined in both BIOSes). |
| VRAMStructWrite returns X = a $2002 read (status bits, and the PPU's open bus: the low bits of the last byte written) and A = the end mark. | observed | Possibly (registers left over) | Reproduced. |
| UploadObject returns X = 0 after drawing (and X = the object's Y when the object is left alone). | observed | Yes: Cocona World keeps using X after the call (with X left as the OAM offset it stalls) | Reproduced. |
| The game starts only after the drive has run to the end of the side (it is idle when the game first reads $4032). | observed | Yes: Super Lode Runner I and II and Mahjong Kazoku load with their own code and misread the disk if the drive is still moving | Reproduced (the boot waits for the drive to stop). |
| A program checksum that reads one byte past $DFFF takes in the BIOS's first byte ($E000). | observed in the games' own code | Yes: Super Lode Runner I and II and Mahjong Kazoku refuse to start unless their sum holds | Ours has $00 at $E000, the value those games' checksums require (worked out from the games' memory at the check, not from the original BIOS). |
| The disk-byte skip mode of the IRQ ($0101 bits 7-6 = 00) returns to the waiting caller with A = 0, I clear, Z, V and C set, X and Y kept. | observed | Yes: Mahjong Kazoku writes that A to the drive, Super Lode Runner tests the flags | Reproduced. |
| Delayms ends with C and Z set; VRAMFill keeps X and Y (A = $C0 after a nametable). | observed | Possibly (registers left over) | Reproduced. |
| CounterLogic walks the counters downward through zero page: an end address below the start (or Y = 0 on the 0 -> 9 step) wraps round and decrements every non-zero byte down to the start. | observed | Unknown (needs a bad argument) | Reproduced. |
| LoadTileset in read mode with bit plane type 3 writes the first plane to VRAM (the "data XOR fill" plane) instead of skipping it, so reading a tile back overwrites it. | observed | Unknown | Reproduced. |
| PrepareVRAMString(s) on a full buffer: the bytes that fit are still copied and an end mark ($FF) is written where the string began. | observed (the wiki documents the per-byte check) | Harmless | Reproduced. |

Nothing is fixed: each quirk is relied on by games or could be, and the only crash cases (bad VRAM structures, a file that
runs into zero page) are undefined in both BIOSes. One difference remains on purpose: a file loaded to $07F0 or $17F0 that
runs on into zero page hangs the original and not ours.

## Errata

Where games showed a public document wrong or incomplete, the finding, its evidence and the proposed correction are in
`docs/site/errata.md` ("FDS BIOS: which loads below $2000 are kept", "FDS BIOS: details the documents leave open"). Nothing was sent to the documents' maintainers.
