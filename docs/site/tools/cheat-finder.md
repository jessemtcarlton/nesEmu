# Cheat finder: from "I want infinite lives" to a saved cheat

[Tool tutorials](index.md) - [Documentation index](../index.md) - [User manual](../manual/index.md) - [Lua manual](../lua/index.md)

BeamRacer has no separate "cheat finder" window: the workflow is [RAM search](ram-search.md) (find the address), its address
list (watch and test it), a freeze (prove it works), and **Add to cheat list** (save it as a code in
[Cheats](cheat-codes.md)). This page walks the whole path once, then lists techniques for harder values.

| Step | Tool | NES | Other systems |
|---|---|---|---|
| 1. Narrow down candidates | Tools > RAM Search... (Ctrl+F) | yes | yes |
| 2. Watch the candidates live | Address list | yes | yes |
| 3. Test by poking and freezing | Value (editable), Freeze | yes | yes |
| 4. Save permanently | Freeze (saved with the address list) | yes | yes |
| 5. Save as a shareable code | Add to cheat list | yes | no ("Cheat codes are for NES games only.") |
| 6. Find the code that changes the value | Break on write (debugger watchpoint) | yes | no |

## Worked example: infinite lives in Super Mario Bros. (NES)

You need your own copy of the game. The lives address, `$075A`, is the one `scripts/bizhawk_style_smb.lua` reads; the game
stores lives minus one.

### 1. Search

1. Start a game. Open Tools > RAM Search... (Ctrl+F).
2. **Value type:** `1 byte`. **Scan type:** `Unknown initial value`. **First Scan**. Every address is a candidate.
3. Lose a life. When play resumes, **Scan type:** `Decreased`, **Next Scan**.
4. Without dying, play a few seconds and run **Next Scan** with `Unchanged`. Repeat two or three times: this throws out timers
   and positions.
5. Lose another life and run **Next Scan** with `Decreased by...`, Value `1`.
6. If more than a few results remain, repeat steps 4 and 5. Watch the **Value** column: the right byte moves exactly when the
   lives counter does.

If at any step the count drops to 0 ("No matches. Undo, or Reset and start a new scan."), press **Undo** once: you probably ran
a scan at the wrong moment (for example during the death animation, before the game updated the counter).

### 2. Watch

Double-click each remaining result to add it to the **Address list**. Give the likely one a **Description** such as `Lives`.
Play on and watch the **Value (editable)** column of each row.

### 3. Test

Click the **Value (editable)** cell of the candidate, type `8`, press Enter. If the game now shows nine lives after the next
death (or on the next status screen) you have it. If nothing changes, the game may keep a second copy; try the next candidate.

Then tick **Freeze**. The value is written back at the start of every frame, so losing a life no longer costs anything. The
row turns highlighted.

### 4. Keep it

The address list, freeze included, is saved as `<rom name>.ramwatch.json` in the saves folder and comes back with the game. For
a personal cheat on any system this is enough.

### 5. Save it as a cheat code (NES)

Select the row and press **Add to cheat list**. The status line says "Added 1 RAM cheat code(s) to Tools > Cheats.". Open
Tools > Cheats...: the list now holds `075A=08`, decoded as `RAM $075A = $08 (every frame)`, with your description. You can
untick the freeze now: the cheat does the same job, can be switched on and off in the Cheats window, and the code can be
shared. The equivalent Pro Action Replay spelling is `00075A08`.

### 6. Optional: find the code that changes it (NES)

Right-click the row and choose **Break on write (debugger watchpoint)** (open Debug > Debugger... first). Lose a life: the
debugger stops on the instruction that wrote the new lives value. From there you could make a ROM code (Game Genie) that
skips the decrement; see [Debugger](debugger.md) and the Game Genie encoding in [Cheat codes](cheat-codes.md). This step is for
experts and is not needed for a working cheat.

## Techniques for harder values

| Situation | What to try |
|---|---|
| The number on screen matches nothing | `Unknown initial value`, then `Increased` / `Decreased` / `Unchanged`. The game may store an offset (lives minus one), a fraction, or a different scale. |
| Score or money shown as decimal digits | Tick **BCD** (two digits per byte) and pick a byte size that covers the digits, or search each digit as its own byte. |
| Values above 255 | Use `2 bytes (little endian)` (most 8-bit and 16-bit consoles); `big endian` for 68000-based systems *(unverified per system)*. |
| Health bar without numbers | `Unknown initial value`; take damage: `Decreased`; heal or wait: `Increased` / `Unchanged`. |
| Value that can go negative (speed, position delta) | Tick **Signed**. |
| Value kept in battery-backed RAM (NES) | Tick **Include PRG-RAM ($6000)** before the first scan. |
| Too many results after many scans | `Equal to first scan` / `Different from first scan` compare with the starting snapshot, handy after the value went down and back up. |
| A freeze does not stick | The game may copy the value from somewhere else every frame, or keep it in two places. Freeze both, or find the source with Break on write. |

## Scripting it

Every step here is also available from Lua (memory reads and writes, cheats added by scripts, RAM watch overlays). See the
[Lua manual](../lua/index.md) and the samples `scripts/ram_watch.lua` and `scripts/canvas_ram_watch.lua`.

In RetroAchievements hardcore mode RAM search, the Cheats window, Lua memory writes and freezes are all off; see
[RetroAchievements](achievements.md).
