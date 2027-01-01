# Cheat codes of the other systems: sources and checks

The decoders in `src/NesCore/Cheats/CheatCodes*.cs` (every system but the NES, whose decoder is `src/NesCore/Cheats.cs`) were
written from public descriptions of the devices' code formats only; no emulator's or cheat tool's source was read. Where a
description is secondhand or leaves something open, the layout was settled black-box: the codes of the public libretro-database
cheat files (CC BY-SA 4.0) were decoded under each candidate layout and compared, by script, with the games they are for (the
user's own ROM set, read-only). No ROM byte was printed or copied; the scripts print percentages only.

## Sources

| System | Document | Used for |
|---|---|---|
| Game Boy, Color | Pan Docs, "Gamegenie/Shark Cheats" | GameShark `ABCDEFGH` (type, value, address `GHEF`); Game Genie `ABC-DEF-GHI` |
| Game Boy, Color | EnHacklopedia (Kodewerx), "Hacking Gameboy" | GameShark types `01`, `8b` (cartridge RAM bank), `9b` (Color work RAM bank) |
| Game Gear, Master System | SMS Power, "Game Genie" (with its C expressions for the address, the cloak and the reference) | Game Genie `DDA-AAA-RRR` |
| Master System, Game Gear | SMS Power, "Pro Action Replay" | `00AA AADD`: first two digits no effect, RAM written once per frame from the video interrupt |
| Super NES | nocash fullsnes, "SNES Cart Cheat Devices - Code Formats" | Pro Action Replay `AAAAAADD` and its set-up codes; Game Genie digits `DF4709156BC8A23E` and the address bit order `ijklqrst opabcduv wxefghmn` |
| Game Boy Advance | nocash GBATEK, "GBA Cheat Codes" (Codebreaker, Gameshark RAW, Gameshark Encryption, Pro Action Replay V3 RAW / Encryption) | the code types, the encryption loop (run backwards to decode) and the two seed sets |
| Nintendo 64 | EnHacklopedia (Kodewerx), "Nintendo 64 GameShark" code types (secondhand) | `80` / `A0` `XXXXXX 00YY` (a byte), `81` / `A1` `XXXXXX YYYY` (a halfword), `DE` / `EE` (device set-up); the conditional (`D0`-`D3`), button (`88`, `89`), repeat (`50`) and boot (`F0`, `F1`, `2A`) types refused |
| Mega Drive | community write-ups of the Game Genie format (secondhand: 5-bit symbols `ABCDEFGHJKLMNPRSTVWXYZ0123456789`, the 40 bits read `ijklm nopIJ KLMNO PABCD EFGHd efgha bcQRS TUVWX`) | the alphabet and the bit list; which letters are the address and which the data was checked black-box (below) |

## Black-box checks

Scripts (kept out of the repository; percentages only):

- **Game Boy, Game Gear and Master System Game Genie compare.** For every 9-digit code whose game is in the set, the byte the
  decoded compare names was looked for at the decoded address in every ROM bank. "Rotate `GI` right by two, then XOR `BAh`" (Pan
  Docs and SMS Power) found it for 95.1 % (Game Boy), 97.2 % (Game Gear) and 97.9 % (Master System) of the codes; the other
  rotation found it for 13-25 %. The decoder rotates right.
- **Super NES Game Genie address order.** 98.7 % of the decoded addresses fall in the game's ROM or cartridge RAM areas with
  fullsnes's bit order.
- **Mega Drive Game Genie layout.** The write-ups give the bit list but not unambiguously which byte of the 40 bits is the
  middle address byte and how the data bytes are ordered. For each candidate (which byte is the address's middle byte, the
  rotation of the fourth byte, the order of the data bytes) the script counted the codes whose new word differs from the ROM's
  word at that address in exactly one byte, as a patch of one opcode field or one immediate usually does. The layout in
  `CheatCodes.Sega.cs` (address `b2 b1 b4`, data `ror3(b3) b0`, the bit list above) scored 46.9 %; the next best candidates
  scored about 42 % and the first guess (data `b0 b1`) about 5 %. As a yardstick, the database's Action Replay ROM codes
  (`AAAAAA:VVVV`, nothing to decode) score 40 % on the same measure. The data word replaces the 16-bit word at the address,
  high byte first (the 68000 reads big-endian words).

Confidence: high for the Game Boy / Sega 8-bit compare and the Super NES order (the descriptions are first-hand and agree with
the games); medium-high for the Mega Drive layout (secondhand description, settled by the statistics above).

## What the code does with them

- RAM codes are written through each core's CPU address space (its `Bus` memory space, as RAM search sees it) before every
  frame, as the devices write from the video interrupt. Codes in a bank the CPU cannot see at the moment (Game Boy GameShark
  `8b` / `9b`) are written straight into that bank's memory (BeamRacer's choice; the device switches the bank, writes, and
  switches back).
- ROM codes are applied in each core's cartridge read path (and DMA from the cartridge): the value the CPU would read is
  replaced, with the compare checked against the cartridge's own byte (`CheatPatches`). The NES keeps its own table.
- Not supported (refused with a reason): conditions, button codes, slides, add / OR / AND codes; Super NES PAR set-up codes;
  GBA encrypted CodeBreaker codes, `DEADFACE` seed changes (GBATEK: the new seeds come from tables inside the device, not
  published), Pro Action Replay v3 two-line codes.

## Open questions

- The Nintendo 64 GameShark types are from one secondhand description and were not checked against a device or the
  libretro-database cheat files (unverified). `A0` / `A1` (the uncached segment) are written to the same RDRAM as `80` / `81`.

- What the Super NES Pro Action Replay does with a work RAM mirror address (`0000-1FFF` of a system bank); BeamRacer writes
  the RAM it shows (unverified).
- The Game Genie `H` digit (SMS Power: the "cloak", XOR of `G` and `H`, always 8 in known codes) is not checked.
