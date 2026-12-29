# Cheat codes

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

BeamRacer's cheat list takes the codes of each system's cheat devices (Game Genie, GameShark, Action Replay, CodeBreaker), raw
ROM codes and RAM codes, alone or joined into multi-code cheats. Code: `src/NesCore/Cheats.cs` (the list, the NES's decoder and
applying), `src/NesCore/Cheats/CheatCodes*.cs` (the other systems' decoders), `src/NesCore/Cheats/CheatPatches.cs` (ROM codes on
the other cores), `src/NesCore/CheatImport.cs` (lenient parsing, `.cht` and pasted lists), `src/NesCore/CheatDatabase.cs`
(built-in database), `src/NesEmu/CheatsForm.cs`, `src/NesEmu/CheatDbForm.cs`, `src/NesAndroid/CheatsActivity.cs`. Both desktop
apps share `src/BeamRacer.Host/CheatEditing.cs`; the cross-platform app's window is `src/BeamRacer.Avalonia/CheatsWindow.cs`
(same buttons; Space or a click on the tick turns a code on). Where each format comes from: `docs/cleanroom/CHEATS.md`.

## Which systems

Every system takes cheat codes (Tools > Cheats… on the desktop, Menu > Game > Cheats… on Android). The window reads the
running game's codes: the hint in the code box and the formats line change with the system. Only the music player has no
codes ("Cheat codes are not available for this game.").

| System | Device codes | Raw codes | ROM codes |
|---|---|---|---|
| NES, Famicom Disk System | Game Genie, Pro Action Replay (below) | `AAAA:VV`, `AAAA?CC:VV`, `AAAA=VV` | yes |
| Game Boy, Game Boy Color | GameShark `01VVAAAA` (and `8b` / `9b` bank codes), Game Genie `ABC-DEF(-GHI)` | yes | yes |
| Super NES | Pro Action Replay `AAAAAADD`, Game Genie `DDAA-AAAA` | yes | yes |
| Game Boy Advance | CodeBreaker `XXXXXXXX YYYY`, GameShark / Action Replay v1-v2 and Pro Action Replay v3 `XXXXXXXX YYYYYYYY` (raw or encrypted) | yes | yes |
| Mega Drive / Genesis, 32X | Action Replay `AAAAAA:VVVV`, Game Genie `ABCD-EFGH` | yes | yes |
| Sega CD / Mega-CD | Action Replay `AAAAAA:VVVV` (RAM only) | yes | no |
| Master System, Game Gear, SG-1000 | Action Replay `00AA-AADD`, Game Genie `DDA-AAA(-RRR)` | yes | yes |
| PC Engine, SuperGrafx | none | `AAAAAA=VV` (physical address, RAM at `1F0000`), `AAAAAA:VV` (HuCard ROM below `100000`) | yes |
| Every other system | none | `ADDR=VV` (RAM, the CPU's address space as RAM search shows it) | no |

A code for one system means nothing on another, so the list is the running game's only; a cheat file is read with the game's
system's decoder.

### Raw codes on every system

| Form | Meaning |
|---|---|
| `ADDR=VV` | Write the value to RAM at the start of every frame (`ADDR` in the CPU's address space, as RAM search shows it) |
| `ADDR:VV` | A ROM code where the address is the cartridge's, else the same as `ADDR=VV` |
| `ADDR?CC:VV` | A ROM code that applies only while the cartridge holds `CC` there (`ADDR?CCCC:VVVV` for 16 bits: a 16-bit read gets the new word only when both compare bytes match; an 8-bit read checks its own byte) |

The address is 1-8 hex digits; the value 2, 4 or 8 hex digits for an 8-, 16- or 32-bit write (big-endian on the Mega Drive
family, little-endian elsewhere). On the Super NES the cartridge's addresses are everything except work RAM (`7E0000-7FFFFF` and
its mirror at `0000-1FFF` of the system banks) and the registers; on the Game Boy Advance the game pak (`08000000-0DFFFFFF`, kept
at `08000000`); on the Mega Drive `000000-3FFFFF`; on the Game Boy `0000-7FFF`; on the Sega 8-bit systems `0000-BFFF`.

### Game Boy and Game Boy Color

- **GameShark** `ABCDEFGH`: `AB` the type, `CD` the value, `GHEF` the address (Pan Docs). `01` writes the address every frame;
  `8b` writes cartridge RAM bank `b` (`A000-BFFF`); `9b` writes the Color's work RAM bank `b` (`D000-DFFF`). Other types are
  refused ("GameShark code type 02 is not supported (01, 8b and 9b are)").
- **Game Genie** `ABC-DEF-GHI` or `ABC-DEF`: `AB` the new value, `FCDE` the address with `F` inverted, `GI` the old value (a
  compare: rotate right by two, XOR `BA`). `H` is not checked. The device patches the cartridge's ROM (`0000-7FFF`).

### Super NES

- **Pro Action Replay** `AAAAAADD`: a work RAM address (`7E0000-7FFFFF`, or its mirror in the system banks) is written every
  frame; any other cartridge address is a ROM patch. `7E000000` is the device's empty code (accepted, does nothing). The set-up
  codes (`FExxxxxx`, `FFxxxxxx`, `00600000`, `DEADC0DE`, `C0DEnn00`) and register addresses are refused.
- **Game Genie** `DDAA-AAAA`, written with its dash: the device's digits `DF4709156BC8A23E` stand for 0-F, `DD` is the value, and
  the address bits are shuffled (fullsnes "Code Formats"). The device patches ROM and cartridge RAM, never work RAM.

### Game Boy Advance

- **CodeBreaker** `XXXXXXXX YYYY` (12 digits): type `3` writes a byte, `8` a halfword; the enable codes `0` and `1` are accepted
  and need nothing.
- **GameShark / Action Replay v1-v2** and **Pro Action Replay v3**, `XXXXXXXX YYYYYYYY` (16 digits), raw or encrypted with the
  devices' default seeds (GBATEK's encryption, decoded with its inverse): 8-, 16- and 32-bit RAM writes, the v1-v2 ROM patch
  (`6aaaaaaa`), the v3 fills (`00`, `02`) and word write (`04`), the v3 I/O writes (`C6`, `C7`); hook and game ID codes are
  accepted with nothing to do.
- RetroArch's files write the two halves with a `+` (`8200A554+009F`); BeamRacer joins them back into one code.

### Mega Drive / Genesis and 32X

- **Action Replay** `AAAAAA:VVVV`: a work RAM address (`E00000-FFFFFF`) is written every frame, a cartridge address
  (`000000-3FFFFF`) is a ROM patch of the 16-bit word.
- **Game Genie** `ABCD-EFGH`: 8 symbols from `ABCDEFGHJKLMNPRSTVWXYZ0123456789` (no I, O, Q or U), 5 bits each; the code replaces
  the 16-bit word at a cartridge address. The Sega CD has no cartridge, so it refuses Game Genie codes.

### Master System, Game Gear and SG-1000

- **Action Replay** `00AA-AADD`: the first two digits have no effect, `AAAA` is the RAM address (`C000-FFFF`) written every frame,
  `DD` the value (SMS Power "Pro Action Replay").
- **Game Genie** `DDA-AAA-RRR` or `DDA-AAA`: the Game Boy's format (SMS Power "Game Genie"); the address must be below `C000`.

### Codes BeamRacer does not take

- Conditions, button codes, slides, "add" and "OR / AND" codes of any device; the Super NES set-up codes; Game Boy GameShark
  types other than `01`, `8b`, `9b`.
- Game Boy Advance: encrypted CodeBreaker codes (after a `9` code), `DEADFACE` seed changes (they need tables inside the
  device that are not published), Pro Action Replay v3 two-line codes (its ROM patches and button codes), and codes encrypted
  with other seeds.
- Any device's codes on a system without that device (for example a Super NES Game Genie code typed for a Mega Drive game).

## The NES's code formats

| Format | Example | Meaning |
|---|---|---|
| Game Genie, 6 letters | `SXIOPO` | ROM read override: address, value |
| Game Genie, 8 letters | `SXSOPPSX` | ROM read override with compare: address, compare, value |
| Raw ROM | `91D9:AD` | Reads of `$91D9` return `$AD` |
| Raw ROM with compare | `91D9?A5:AD` | Reads of `$91D9` return `$AD` only when the cartridge would return `$A5` |
| RAM | `075A=08` | Write `$08` to `$075A` at the start of every frame |
| Pro Action Replay (RAM write) | `00075A08` | Same as `075A=08` |
| Multi-code | `SXIOPO+075A=08` | All parts applied together, as one cheat |

The **Decoded** column of the Cheats window shows what a code does, in the forms `ROM $91D9 = $AD`,
`ROM $91D9: if $A5 then $AD` and `RAM $075A = $08 (every frame)`. On the other systems the addresses have as many digits as the
system needs (`RAM $7E0DBF = $09 (every frame)`, `ROM $012345 = $4E71`), codes in a bank show the bank's memory
(`save +$2100`), and device set-up codes show "device set-up code (nothing to apply)".

### How ROM codes work

ROM codes (Game Genie and raw `AAAA:VV`) never change the ROM. They replace what the CPU **reads** at an address (on the NES
in `$8000-$FFFF`; on the other systems the cartridge's addresses above, as each core's cartridge read and DMA see them). A
compare value makes the code apply only while the cartridge returns that byte at that address, which matters
for bank-switched games: the same CPU address shows different ROM banks over time, and the compare picks the right one.

### How RAM codes work

RAM codes (`AAAA=VV`) poke a byte into RAM at the start of every frame, as the devices do from the video interrupt. On the NES
the address must be in `$0000-$1FFF` (CPU RAM and its mirrors) or `$6000-$7FFF` (PRG-RAM); on the other systems it is written
through the CPU's address space as RAM search sees it (`ADDR=VVVV` writes two bytes, `ADDR=VVVVVVVV` four). The game can change the byte during the frame; it is put back at the next frame start.

### Game Genie encoding

The 16 Game Genie letters stand for the values 0-15, in this order:

```
A P Z L G I T Y E O X U K S V N
0 1 2 3 4 5 6 7 8 9 A B C D E F
```

Call the letter values n0..n5 (or n0..n7). The decoder (`CheatSet.TryParse`) builds the code from bit fields:

| Field | Bits, most significant first |
|---|---|
| Address | `$8000` + n3 bits 0-2, n5 bits 0-2, n4 bit 3, n2 bits 0-2, n1 bit 3, n4 bits 0-2, n3 bit 3 |
| Value | n1 bits 0-2, n0 bit 3, n0 bits 0-2, then bit 3 of n5 (6-letter) or n7 (8-letter) |
| Compare (8-letter only) | n7 bits 0-2, n6 bit 3, n6 bits 0-2, n5 bit 3 |

On the real device the third letter's bit 3 flags an 8-letter code; BeamRacer, like most emulators, goes by the code's length
instead.

Worked decode of `SXIOPO` (S=13, X=10, I=5, O=9, P=1, O=9):

- Address: `$8000` + (9 and 7 = 1) shifted to `$1000` + (9 and 7 = 1) to `$0100` + (5 and 7 = 5) to `$0050` + (10 and 8) to
  `$0080` + (1 and 7 = 1) + (9 and 8 = 8) = `$91D9`.
- Value: (10 and 7 = 2) to `$20` + (13 and 8) to `$80` + (13 and 7 = 5) + (9 and 8 = 8) = `$AD`.
- Result: `ROM $91D9 = $AD`.

The 8-letter `SXSOPPSX` decodes to the same address and value with compare `$A5`: `ROM $91D9: if $A5 then $AD`. You can check
both by typing them into the Cheats window and reading the Decoded column.

### Pro Action Replay

A Pro Action Replay RAM write is 8 hex digits, `00AAAAVV` (also accepted as `AAAA00VV`). It becomes the RAM code `AAAA=VV`, so
the address must be in RAM or PRG-RAM. Codes that are not RAM writes are refused ("8-digit code is not a PAR RAM write
(00AAAAVV)").

The encrypted 8-digit **Pro Action Rocky** format is decoded only for Lua scripts that add cheats in the Mesen style (cheat
type 1); the Cheats window does not take it. See the [Lua manual](../lua/index.md).

### Spelling the Cheats window accepts

Typed codes and imported lists are read leniently (`CheatImport.TryParseCode`; on the other systems `CheatCodes.TryParse` with
the same rules, dashes and spaces inside device codes allowed):

- upper or lower case; a `$` anywhere is ignored; surrounding `,` `;` `(` `)` `[` `]` are ignored;
- Game Genie with dashes or spaces between letter groups, e.g. `SXI-OPO`;
- `AAAA:VV` with an address below `$8000` is taken as the RAM code `AAAA=VV` (as FCEUX and RetroArch write them);
- several codes joined with `+` (spaces around `+` allowed) make one multi-code cheat.

Errors are shown under the list, for example "Game Genie codes are 6 or 8 letters (or use AAAA:VV, AAAA?CC:VV, AAAA=VV)",
"ROM codes must be in $8000-$FFFF (use AAAA=VV for RAM)", "RAM codes must be in $0000-$1FFF or $6000-$7FFF".

## Entering a code (desktop)

1. Load the game. Open Tools > Cheats…. The window title is "Cheats - <game name>".
2. In **Code** type the code. The box hints examples of the running system's codes (NES `SXIOPO / 8123:AD / 0075=09`, Game Boy
   `01FF23C0 / 3E5-C0F-4C1 / C0A0=05`, Super NES `7E0DBF09 / DD32-6DAD / 7E0019=05`, Game Boy Advance
   `32000010 0063 / 03000C10=FF`, Mega Drive `FFFE10:0063 / RFAA-A6VR`, Sega CD `FFFE10:0063 / FF0010=05`, Master System `00C0-1A09 / 3A6-4AB-2A2 / C010=05`,
   PC Engine `1F0010=05 / 000100:05`, the others `0010=05`); its tooltip lists the formats. Optionally type a description in the second box.
3. Press **Add** (or Enter). The code appears with its tick box checked (enabled), the **Decoded** text and the description.
4. Untick a cheat to switch it off without removing it. **Remove** (or Delete) removes the selected cheat. **Close** closes
   the window.

The list is saved per game as `<rom name>.cht` in the saves folder (`%AppData%\BeamRacer\saves` on a normal install) and
loaded with the game. The file is plain text, one cheat per line: `+ CODE description` (enabled) or `- CODE description`
(disabled); lines starting with `#` are comments. Cheats added by a Lua script are applied and listed but never written to it.

## Entering a code (Android)

Menu > Game > Cheats… (every system). The screen explains the running system's formats, on the NES "Game Genie (6/8 letters),
AAAA:VV, AAAA?CC:VV (ROM), AAAA=VV (RAM freeze). Long-press a code to delete.", on the Game Boy "GameShark 01VVAAAA, Game Genie
ABC-DEF(-GHI), ADDR=VV (RAM), ADDR:VV. Long-press a code to delete." Type the code and description, tap **Add**; **Done** closes. The buttons **Import .cht**,
**Paste list** and **Cheat database** work like the desktop ones below.

## The cheat database

BeamRacer carries the cheat files of libretro-database (CC BY-SA 4.0) inside the app, one bundle per system: NES, Game Boy,
Game Boy Color, Game Boy Advance, Super NES, Virtual Boy, Mega Drive / Genesis, 32X, Master System, Game Gear, SG-1000, PC
Engine and SuperGrafx (the sources and commits are in `src/NesCore/Resources/CheatDb/LICENSE.txt`). The window shows the
running system's bundle; a Game Boy game is looked up in the Game Boy files, a Color game in the Color files. The other systems
have no bundle ("The cheat database has no <system> games."): libretro-database's MSX and Atari files hold only RetroArch's
address cheats, whose addresses follow another emulator's memory map. Entries whose codes the system's decoder does not take
(the device types above) are skipped and counted.

1. In the Cheats window press **Browse cheat database…**. The "Cheat database" window opens.
2. The left list shows the games whose names match the loaded file name (No-Intro, GoodNES and plain names are normalised and
   compared). The status line names the best match: "<game> (best match for this ROM): N cheats, M checked". If nothing
   matches it says "No matching game found - search for it above."
3. To pick another game, type in **Search all games…**.
4. Tick the cheats you want (**Tick all** / **Untick all** help), then **Add ticked**. **Cancel** adds nothing.
5. The chosen cheats are added to the game's list **disabled** ("Nothing is enabled until you tick it in the Cheats window").
   Codes already in the list are skipped; the line under the list reports "Cheat database: N cheat(s) imported, M already in the
   list, K skipped."

## Importing a `.cht` file or a pasted list

**Import .cht…** reads a file (filter "Cheat files (*.cht;*.txt)"). The format is detected:

- **RetroArch `.cht`** (`cheats = N`, `cheatN_desc`, `cheatN_code`, `cheatN_enable`): each entry's code is parsed as above
  (multi-codes with `+` included) with the running system's decoder and keeps its enable flag. RetroArch's own RAM cheats (`cheatN_address`, `cheatN_value`,
  `cheatN_memory_search_size` 3 = 8 bit, 4 = 16 bit, 5 = 32 bit, `cheatN_big_endian`, `cheatN_repeat_count`,
  `cheatN_repeat_add_to_address`, `cheatN_repeat_add_to_value`) are turned into RAM codes; only "set value" cheats
  (`cheat_type` 1) are supported, bit-sized ones are skipped. On the other systems these address cheats are skipped ("RetroArch
  RAM cheats (address and value) are read for NES games only"): their addresses are in RetroArch's memory maps, not the CPU's.
- **Anything else** is read as a code list (below).

**Paste list…** opens "Paste cheat list": paste text copied from a cheat site, with a live count of what will be imported.
Rules: one cheat per line, the code anywhere on the line and the rest as its description; several codes on a line make one
multi-code cheat; a line with only text is the description of the code-only lines that follow it (grouped into one cheat) until
the next text line or blank line. Lines that look like codes but do not parse are counted as skipped. Press **Import**.

Note that BeamRacer's own saved `<rom>.cht` (the `+ CODE description` lines) is not the RetroArch format. To move a game's
cheats to another machine, copy that file into the other machine's saves folder under the same ROM name; it is read when the
game loads. (Whether **Import .cht…** reads BeamRacer's own format is unverified.)

## Cheats and the rest of the app

- Cheats are not part of save states.
- Netplay switches every cheat off for the session (they would desync the players), RAM-search freezes included, and puts
  each cheat's on/off state back when the session ends. On the other systems the codes are suspended for the session: ROM
  codes are taken out of the core and RAM codes are not written; the list itself is unchanged.
- RetroAchievements hardcore mode applies no cheat of any kind and refuses to open the Cheats window. See
  [RetroAchievements](achievements.md).
- With no ROM cheat enabled, ROM reads cost nothing extra (one null check on the other cores).
- Save states of every system keep working as before: the cores' ROM-code tables are not part of their state, and loading a
  state keeps the codes as they are.
