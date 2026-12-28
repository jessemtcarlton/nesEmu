# Cheat codes

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

BeamRacer's cheat list takes Game Genie codes, raw ROM codes, RAM codes and Pro Action Replay RAM writes, alone or joined into
multi-code cheats. Code: `src/NesCore/Cheats.cs` (decoding and applying), `src/NesCore/CheatImport.cs` (lenient parsing,
`.cht` and pasted lists), `src/NesCore/CheatDatabase.cs` (built-in database), `src/NesEmu/CheatsForm.cs`,
`src/NesEmu/CheatDbForm.cs`, `src/NesAndroid/CheatsActivity.cs`. Both desktop apps share `src/BeamRacer.Host/CheatEditing.cs`;
the cross-platform app's window is `src/BeamRacer.Avalonia/CheatsWindow.cs` (same buttons; Space or a click on the tick turns a code on).

## Which systems

**Cheat codes are NES only** (including Famicom Disk System games). The Cheats menu entry is hidden while any other system's
game runs (desktop Tools > Cheats…, Android Menu > Game > Cheats…), and RAM search's "Add to cheat list" answers "Cheat codes
are for NES games only." The code has no decoder for Game Boy GameShark / Game Genie, Super NES, Game Boy Advance, Sega or any
other system's codes.

On the other systems, use [RAM search](ram-search.md) freezes: a freeze does what a RAM code does (re-writes a value every
frame), and the address list is saved per game.

## The code formats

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
`ROM $91D9: if $A5 then $AD` and `RAM $075A = $08 (every frame)`.

### How ROM codes work

ROM codes (Game Genie and raw `AAAA:VV`) never change the ROM. They replace what the CPU **reads** at an address in
`$8000-$FFFF`. A compare value makes the code apply only while the cartridge returns that byte at that address, which matters
for bank-switched games: the same CPU address shows different ROM banks over time, and the compare picks the right one.

### How RAM codes work

RAM codes (`AAAA=VV`) poke a byte into RAM at the start of every frame. The address must be in `$0000-$1FFF` (CPU RAM and its
mirrors) or `$6000-$7FFF` (PRG-RAM). The game can change the byte during the frame; it is put back at the next frame start.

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

Typed codes and imported lists are read leniently (`CheatImport.TryParseCode`):

- upper or lower case; a `$` anywhere is ignored; surrounding `,` `;` `(` `)` `[` `]` are ignored;
- Game Genie with dashes or spaces between letter groups, e.g. `SXI-OPO`;
- `AAAA:VV` with an address below `$8000` is taken as the RAM code `AAAA=VV` (as FCEUX and RetroArch write them);
- several codes joined with `+` (spaces around `+` allowed) make one multi-code cheat.

Errors are shown under the list, for example "Game Genie codes are 6 or 8 letters (or use AAAA:VV, AAAA?CC:VV, AAAA=VV)",
"ROM codes must be in $8000-$FFFF (use AAAA=VV for RAM)", "RAM codes must be in $0000-$1FFF or $6000-$7FFF".

## Entering a code (desktop)

1. Load the game. Open Tools > Cheats…. The window title is "Cheats - <game name>".
2. In **Code** type the code (the box hints `SXIOPO / 8123:AD / 0075=09`). Optionally type a description in the second box.
3. Press **Add** (or Enter). The code appears with its tick box checked (enabled), the **Decoded** text and the description.
4. Untick a cheat to switch it off without removing it. **Remove** (or Delete) removes the selected cheat. **Close** closes
   the window.

The list is saved per game as `<rom name>.cht` in the saves folder (`%AppData%\BeamRacer\saves` on a normal install) and
loaded with the game. The file is plain text, one cheat per line: `+ CODE description` (enabled) or `- CODE description`
(disabled); lines starting with `#` are comments. Cheats added by a Lua script are applied and listed but never written to it.

## Entering a code (Android)

Menu > Game > Cheats…. The screen explains the formats: "Game Genie (6/8 letters), AAAA:VV, AAAA?CC:VV (ROM), AAAA=VV (RAM
freeze). Long-press a code to delete." Type the code and description, tap **Add**; **Done** closes. The buttons **Import .cht**,
**Paste list** and **Cheat database** work like the desktop ones below.

## The cheat database

BeamRacer carries the NES cheat files of libretro-database (CC BY-SA 4.0) inside the app.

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
  (multi-codes with `+` included) and keeps its enable flag. RetroArch's own RAM cheats (`cheatN_address`, `cheatN_value`,
  `cheatN_memory_search_size` 3 = 8 bit, 4 = 16 bit, 5 = 32 bit, `cheatN_big_endian`, `cheatN_repeat_count`,
  `cheatN_repeat_add_to_address`, `cheatN_repeat_add_to_value`) are turned into RAM codes; only "set value" cheats
  (`cheat_type` 1) are supported, bit-sized ones are skipped.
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
  each cheat's on/off state back when the session ends.
- RetroAchievements hardcore mode applies no cheat of any kind and refuses to open the Cheats window. See
  [RetroAchievements](achievements.md).
- With no ROM cheat enabled, ROM reads cost nothing extra.
