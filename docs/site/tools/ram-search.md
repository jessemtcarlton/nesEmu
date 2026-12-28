# RAM search: find a lives or health value

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

RAM search is a Cheat-Engine-style memory scanner. You take a snapshot of the game's memory, change something in the game,
and keep only the addresses whose value changed the way you expect. After a few rounds one address is left: that is where the
game keeps the number. You can then watch it, edit it, freeze it, and (on the NES) turn it into a cheat code.

Code: `src/NesCore/RamSearch.cs` (search, value formats, address list), `src/NesEmu/Viewers/RamSearchForm.cs` (desktop window),
`src/NesAndroid/Debug/RamSearchPanel.cs` (Android). The two desktop windows share `src/BeamRacer.Host/RamSearchModel.cs`
(the scans, the address list's edits and every text); the cross-platform app's is `src/BeamRacer.Avalonia/RamSearchWindow.cs`,
where the selected row is edited in the boxes below the address list.

## Where it is

| | How to open |
|---|---|
| Desktop | Tools > RAM Search… (Ctrl+F). Window title: "RAM Search". |
| Android | Menu > Game > RAM search… (opens the Debug screen on its "RAM search" tab) |

It is not available in RetroAchievements hardcore mode (the status bar says "RAM search is disabled in RetroAchievements
hardcore mode"; see [RetroAchievements](achievements.md)).

## What memory is searched

| System | Search space |
|---|---|
| NES | CPU RAM `$0000-$07FF`. Tick **Include PRG-RAM ($6000)** before the first scan to add the cartridge's PRG-RAM (up to 8 KB at `$6000-$7FFF`), if the cartridge has any. |
| Every other system | Every memory region the core marks as searchable: work RAM and cartridge / save RAM, each shown at its own base address. Game Boy: work RAM `$C000`, high RAM `$FF80`, cartridge RAM `$A000`. The PRG-RAM box is disabled. |

A multi-byte value never straddles two regions. The search works on snapshots taken between frames, so it never disturbs
the game.

## The window, piece by piece (desktop)

Top half, the search:

| Control | Meaning |
|---|---|
| **Scan type** | How to compare (lists below). The list changes after the first scan. |
| **Value** ... **and** ... | The number to compare with. The second box is only for **Between…**. Decimal; prefix `$` or `0x` for hex, or tick **Hex**. Press Enter in a box to run the scan. |
| **First scan** | Starts a search. After the first scan the button reads **New scan** and starts over. |
| **Next scan** | Filters the remaining candidates against fresh memory. |
| **Undo** | Takes back the last scan (one level). Undoing the first scan resets the search. |
| **Reset** | Throws the search away. |
| **Value type** | `1 byte`, `2 bytes (little endian)`, `2 bytes (big endian)`, `3 bytes (little endian)`, `3 bytes (big endian)`, `4 bytes (little endian)`, `4 bytes (big endian)` |
| **Signed** / **BCD** / **Hex** | Signed: two's complement. BCD: two decimal digits per byte (Signed is turned off). Hex: show and type values in hex. Value type, Signed, BCD and the PRG-RAM box are locked once a search runs. |

The result list has the columns **Address**, **Value**, **Previous**, **First scan**. Values refresh live; a value that just
changed is drawn in amber for about half a second. The line next to the options reads "N results after scan K".

Bottom half, the **Address list** (see [The address list](#the-address-list)).

### First-scan types

| Caption | Keeps addresses whose value is… |
|---|---|
| Exact value | equal to Value |
| Unknown initial value | anything (keeps every address; use it when you do not know the number) |
| Greater than… | greater than Value |
| Less than… | less than Value |
| Between… | between the two values (inclusive, either order) |
| Not equal to… | different from Value |

### Next-scan types

Compared with the previous scan unless the caption says otherwise.

| Caption | Keeps addresses whose value now… |
|---|---|
| Exact value | equals Value |
| Not equal to… | differs from Value |
| Greater than… / Less than… | is greater / less than Value |
| Between… | is between the two values |
| Increased / Decreased | went up / down since the previous scan |
| Increased by… / Decreased by… | went up / down by exactly Value |
| Changed / Unchanged | changed / stayed the same since the previous scan |
| Equal to first scan / Different from first scan | equals / differs from what it was at the first scan |

Android shows the same lists (without the trailing dots) with the buttons **First scan**, **Next scan** (later **New scan**),
**Undo**, **Reset** and the boxes **Signed**, **BCD**, **Hex**, **PRG-RAM**. Tap a result to add it to the address list.

## Worked example: lives in Super Mario Bros.

This example uses a well-known commercial game you must own; nothing from it is shipped. The address is confirmed by the
repository's own scripts: `scripts/bizhawk_style_smb.lua` reads lives from `$075A` and displays the byte **plus one**, so the
game stores "lives minus one". That off-by-one is a good lesson in itself.

1. Start the game and begin playing. Note the number of lives the game shows (say 3).
2. Open Tools > RAM Search… (Ctrl+F). Leave **Value type** at `1 byte`, Signed and BCD off.
3. **Scan type** `Exact value`, **Value** `3`, press **First scan**. Expect many results: the NES has only 2 KB of RAM, but
   lots of bytes hold small numbers.
4. Lose a life, wait until play resumes, and choose **Exact value** `2`, **Next scan**. Here is the lesson: `$075A` is **not**
   in the list, because the game stores 2 when 3 lives are shown and 1 when 2 are shown.
5. Press **Reset** (Undo only goes back one scan) and search without assuming the number:
   - **First scan** with `Unknown initial value`.
   - Lose a life: **Next scan** with `Decreased`.
   - Play a little without dying: **Next scan** with `Unchanged`, a couple of times.
   - Lose another life: **Next scan** with `Decreased by…` `1`.
6. A handful of results remain, `$075A` among them. Its **Value** is one less than the lives on screen.
7. Double-click `$075A` (or select it and press Enter, or **Add selected results**) to put it in the address list.

The same pattern finds health bars, timers, ammunition and money. When a number on screen does not match anything, try
`Unknown initial value` with Increased / Decreased: the game may store an offset, a BCD value (tick **BCD**), several digits in
separate bytes, or a 2-byte value.

## The address list

The lower half of the desktop window ("Address list"). Columns:

| Column | Meaning |
|---|---|
| **Freeze** | Tick to freeze the value (see below). Frozen rows are highlighted. |
| **Description** | Your note; editable. Also used as the cheat description on export. |
| **Address** | Read-only. |
| **Type** | The value layout, e.g. `1B unsigned`, `1B signed`, `1B BCD`, `2B unsigned LE`, `2B signed BE`, `4B BCD LE`. Pick another to re-read the same address differently. |
| **Value (editable)** | The live value. Type a new value and press Enter to write it into memory now (no hardware side effects). |

Buttons: **Add selected results** (up to 200 at a time), a hex box `addr $` with **Add address** (type e.g. `075A`, Enter),
**Add to cheat list**, **Remove** (or the Delete key). Right-click a row for:

- **Show as hex** - toggles hex display for the selected rows.
- **Break on write (debugger watchpoint)** - adds a write watchpoint covering the value's bytes. NES only, and the debugger must
  be open ("Open the debugger first (Debug > Debugger) to use watchpoints."). See [Debugger](debugger.md).
- **Show in memory viewer** - opens Debug > Memory Viewer (NES).

On Android the list is headed "Address list (tap to edit, checkbox = freeze)"; tapping a row opens a dialog with the new value,
a description, **Show as hex**, **Add to cheat list**, and the buttons **Set**, **Delete**, **Cancel**. **Add address** adds one
by hex address.

The list is saved per game as `<rom name>.ramwatch.json` in the saves folder (desktop: `saves` under the settings folder,
normally `%AppData%\BeamRacer\saves`; Android: next to the battery save in the app's files) and comes back the next time you
load the game.

## Freezing a value

Ticking **Freeze** stores the current value (or the value you type afterwards) and writes it back **at the start of every
frame**. The game can still change it during a frame; it is forced back at the next frame start. This is the same mechanism
as a RAM cheat code.

Freezes:

- are not part of save states;
- are suspended during netplay (they would desync the players);
- are not applied in RetroAchievements hardcore mode;
- on the NES only apply to `$0000-$1FFF` and `$6000-$7FFF`.

Example: freeze `$075A` at `8` to keep nine lives.

## Turning an address into a cheat

Select rows in the address list and press **Add to cheat list**. For each byte of the value a RAM code `AAAA=VV` is added to
the game's cheat list (Tools > Cheats), enabled, with the row's description (or "RAM search") and `[1/2]`, `[2/2]` for
multi-byte values. The value used is the frozen value when the row is frozen, else the current one. An existing RAM code for
the same address is replaced. The status line reports "Added N RAM cheat code(s) to Tools > Cheats."

For `$075A` frozen at `8` this adds `075A=08`. See [Cheat codes](cheat-codes.md) for what that code means and how to share it.

On the other systems the same button adds raw RAM codes `ADDR=VV` with the row's address in the CPU's address space (a Game Boy
row at `$C0A0` becomes `C0A0=05`, a Super NES row at `$7E0019` becomes `7E0019=05`). Rows outside that space are skipped;
when nothing is added the status line says "Nothing exported (only RAM addresses can become cheats)." (Android: "Only RAM
addresses can become cheats").

## Notes and limits

- The address list on systems other than the NES and the Game Boy reads and writes through the CPU address space with a 16-bit
  address, while their work RAM sits at 24- or 32-bit addresses (Super NES `$7E0000`, Mega Drive `$FF0000`, Game Boy Advance
  `$02000000`). The search itself works there, but the live value, poke and freeze of an address-list row on those systems are
  *(unverified)*.
- Loading another game resets the search and loads that game's own address list.
- Scripts can do all of this too: see the [Lua manual](../lua/index.md).
