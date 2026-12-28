-- smrpg-battle.lua: battle helper for Super Mario RPG: Legend of the Seven Stars (Super NES, USA).
--
-- During a battle it shows, in the app's smooth font (gui.font):
--   * above each enemy, a box with its HP / max HP and its attack, defence, magic attack / magic defence and speed;
--   * the party's HP and FP in a small panel at the top left, under the game's own HP boxes;
--   * a timing cue at the top for every timed action it can see coming: weapon attacks, specials and blocks. The cue names
--     the button, and while the window is open its colour says what a press would give now: red = too early or too late,
--     yellow = a timed hit (x1.5 for weapons, x1.25 for specials), green = the perfect frames (x2 / x1.5). A bar under it
--     shows the whole window with the yellow and green parts and where "now" is. When the action lands, the game's own
--     result replaces it: "PERFECT x2" (green), "GOOD x1.5" (yellow) or "MISS x1" (red).
--
-- How each value was found and checked (black-box, in BeamRacer, with the USA cartridge and headless driver scripts that
-- play the first battle; see docs/site/lua/examples.md):
--   in battle         $7E000F = $C2 during battles, $C0 on the field.
--   enemies           8 slots of $80 bytes from $7E:FC00. +$00 bit 7 = slot empty / removed, bit 6 = defeated; +$11 HP,
--                     +$13 max HP (16-bit); +$15 speed, +$16 attack, +$17 defence, +$18 magic attack, +$19 magic defence.
--                     Checked: three Terrapins 10/10 HP; Mario's punch did 12 = his attack 20 - their defence 8.
--                     Speed and the magic values (unverified): plausible for a Terrapin, no effect tested.
--   enemy on screen   +$3B X, +$3C Y of the enemy's feet in picture pixels (found by searching RAM for the three Terrapins'
--                     positions; checked against their sprites: the feet are 3 pixels above the sprites' bottom edge, X 9
--                     pixels right of their left edge). The box goes above the highest sprite (OAM) standing on that
--                     point, so tall enemies get their box above their head (only Terrapins were seen: unverified for
--                     others).
--   party             3 slots of $80 bytes from $7E:FA80: +$01 character (FF = empty, 0 = Mario; the other ids are
--                     unverified, so allies show as "Ally n"), +$11 HP, +$13 max HP, +$1C weapon (FF = none).
--                     Party FP $7E:FA0C / max $7E:FA0D (checked: Jump took it from 10 to 7).
--   weapon window     $304C (SA-1 I-RAM, domain "IRAM" offset $4C) indexes a joypad history at $40:3E00. It counts up by
--                     2 a frame and is put back to 0 when a weapon attack starts its timing, and again when the hit lands.
--                     The window and its perfect part are frames after that first reset, measured by pressing A in
--                     every frame (Mario, first battle; frame 0 = the frame of the reset):
--                       no weapon  0-22, perfect 8-14         Hammer ($05)         8-38, perfect 14-20
--                       Froggie Stick ($06) 8-36, perfect 18-24 Nok Nok Shell ($07) 20-36, perfect 25-31 (reset 2 frames
--                       Punch Glove ($08) 4-22, perfect 8-14    earlier)  Super Hammer ($0E) 8-50, perfect 40-46
--                       Ultra Hammer ($1C) as Hammer
--                     (weapons equipped by writing the field equipment byte $7F:F80C before the battle). Other weapons, and
--                     allies' weapons, get the cue without the coloured parts (unverified).
--   weapon names      the cartridge's item name table: 15 bytes an item from $FA:46EF (System Bus), an icon byte and 14
--                     ASCII characters padded with spaces; item n at $FA46EF + 15 n (found by searching the cartridge for
--                     "Hammer" and "Punch Glove": $05 Hammer, $07 NokNok Shell, $08 Punch Glove, and the rest of the
--                     weapons from $00 Weapon to $23 Hammer read in order). The cue names the weapon.
--   specials          a special starts when party FP drops. Jump (3 FP, Mario alone in the party) was measured: A or Y
--                     both work, timed from frame 48 to 93 after the FP drop, perfect 88-91 (two targets; the landing
--                     moves by a frame or two with the target, so the green part can be a frame off). Other specials
--                     get a "press Y" cue without colours; hold, mash and rotate specials (Fire Orb, Geno Beam,
--                     Terrorize ...) are not told apart (unverified).
--   result            $7E00B0, written when the action lands: $FF = no timed hit, $00 = timed (x1.5 weapon / x1.25 Jump),
--                     $01 = perfect (x2 / x1.5) (checked against the damage of every weapon above and of Jump).
--   enemy turn        $30DE (I-RAM $DE) bit 7 is set while an enemy acts (checked through the Terrapins' turns), so a
--                     "BLOCK" cue is shown then. A block press in every frame of a Terrapin's attack changed nothing in
--                     RAM and no damage (they do 1 point; with their attack byte +$16 written to 120 still 1), and no
--                     byte of work RAM $0000-$1FFF or $F000-$FFFF changed only with a press, so the block's window and
--                     effect are not verified (I-RAM and the rest of work RAM not searched).
--
-- Load it from the Lua menu while the game runs (Tools > Lua Script Window on Windows, Tools > Run a Lua script in the
-- cross-platform app, Game > Lua script... on Android). It only reads memory. (The apps keep Lua off in RetroAchievements
-- hardcore mode.)

local CUE_Y = 34                       -- top of the timing cue (picture pixels), under the game's HP boxes
local PANEL_X, PANEL_Y = 4, 34         -- the party panel
local RESULT_FRAMES = 90               -- how long the result stays
local TEXT = 8                         -- smooth text size (picture pixels per em)

local RED, YELLOW, GREEN = "#FF4040", "#FFE040", "#40FF60"

-- weapon id -> window after the reset {first, last, perfect first, perfect last} (frames; see the header)
local WEAPONS = {
  [0xFF] = { 0, 22, 8, 14 }, [0x05] = { 8, 38, 14, 20 }, [0x06] = { 8, 36, 18, 24 }, [0x07] = { 20, 36, 25, 31 },
  [0x08] = { 4, 22, 8, 14 }, [0x0E] = { 8, 50, 40, 46 }, [0x1C] = { 8, 38, 14, 20 },
}
local JUMP = { 48, 93, 88, 91 }        -- after the FP drop

local NAMES = { [0] = "Mario" }

-- an item's name from the cartridge's table (see the header), or nil
local function itemName(id)
  if not id or id > 0xFF then return nil end
  local t = {}
  for i = 1, 14 do
    local c = memory.read_u8(0xFA46EF + id * 15 + i, "System Bus")
    if c < 32 or c > 126 then return nil end
    t[#t + 1] = string.char(c)
  end
  local n = table.concat(t):gsub("%s+$", "")
  return n ~= "" and n or nil
end

local function w8(o) return memory.read_u8(o, "WRAM") end
local function w16(o) return memory.read_u16_le(o, "WRAM") end
local function i8(o) return memory.read_u8(o, "IRAM") end

local function isGame()
  if emu.getsystemid() ~= "SNES" then return false end
  local t = {}
  for i = 0, 14 do t[#t + 1] = string.char(memory.read_u8(0xFFC0 + i)) end
  return table.concat(t) == "SUPER MARIO RPG"
end

if not isGame() then
  print("smrpg-battle.lua: this script is for Super Mario RPG (Super NES); nothing to do here.")
  return
end

-- gui.font({ font = "sans", size = TEXT, outline = "black" })

local function inBattle() return w8(0x000F) == 0xC2 end

local function party()
  local list = {}
  for i = 0, 2 do
    local o = 0xFA80 + i * 0x80
    local id = w8(o + 1)
    if id ~= 0xFF then list[#list + 1] = { slot = i, id = id, o = o } end
  end
  return list
end

-- ------------------------------------------------------------------ timing
-- One cue at a time: {kind, from (frame), profile or nil, button text}. The colour is for a press in the next frame, the
-- first one a press made now can reach.
local frame = 0
local cue, result, resultUntil = nil, nil, 0
local prevIdx, prevFp, prevB0 = i8(0x4C), w8(0xFA0C), w8(0x00B0)

local function zone(p, k)
  if not p then return YELLOW end
  if k < p[1] or k > p[2] then return RED end
  if k >= p[3] and k <= p[4] then return GREEN end
  return YELLOW
end

-- the result byte is read two frames after the action lands (it is written about then)
local pending = nil

local function finish(b0)
  local special = pending and pending.kind == "special"
  pending = nil
  if b0 == 0x01 then result = { special and "PERFECT x1.5" or "PERFECT x2", GREEN }
  elseif b0 == 0x00 then result = { special and "GOOD x1.25" or "GOOD x1.5", YELLOW }
  elseif b0 == 0xFF then result = { "MISS x1", RED }
  else result = nil end
  resultUntil = frame + RESULT_FRAMES
end

local function updateTiming()
  local idx, fp, b0, de = i8(0x4C), w8(0xFA0C), w8(0x00B0), i8(0xDE)
  -- the index counts 0, 2, 4 ... FE, 0; any other drop is the game starting its history again
  local reset = idx < prevIdx and prevIdx ~= 0xFE and prevIdx ~= 0xFF
  local members = party()
  if pending and frame >= pending.at then finish(b0) end
  if cue and cue.kind ~= "block" then
    if b0 ~= prevB0 or (cue.kind == "weapon" and reset and frame > cue.from) or frame - cue.from > 150 then
      pending = { kind = cue.kind, at = frame + 2 }
      cue = nil
    end
  elseif bit32.band(de, 0x80) == 0 and reset then
    local wpn = #members == 1 and w8(members[1].o + 0x1C) or nil
    cue = { kind = "weapon", from = frame, profile = wpn and WEAPONS[wpn], button = "A",
            weapon = wpn and wpn >= 0x05 and wpn <= 0x23 and itemName(wpn) or nil }
    result = nil
  elseif bit32.band(de, 0x80) == 0 and fp < prevFp then
    local jump = #members == 1 and members[1].id == 0 and prevFp - fp == 3
    cue = { kind = "special", from = frame, profile = jump and JUMP or nil, button = jump and "A / Y" or "Y" }
    result = nil
  elseif bit32.band(de, 0x80) ~= 0 then
    if not cue then cue = { kind = "block", from = frame, button = "any button" } end
  end
  if cue and cue.kind == "block" and bit32.band(de, 0x80) == 0 then cue = nil end
  prevIdx, prevFp, prevB0 = idx, fp, b0
end

local function drawTiming()
  local cx = 128
  if cue then
    local k = frame + 1 - cue.from
    local p = cue.profile
    local label
    if cue.kind == "block" then label = "BLOCK: " .. cue.button .. " as the hit lands"
    elseif cue.kind == "special" and not p then label = "SPECIAL: press Y on cue"
    else label = "PRESS " .. cue.button .. (cue.weapon and (" (" .. cue.weapon .. ")") or "") end
    local colour = cue.kind == "block" and YELLOW or zone(p, k)
    gui.text(cx, CUE_Y, label, { color = colour, size = TEXT + 3, bold = true, align = "center", outline = "black" })
    if p then
      -- the window as a bar: red before and after, yellow timed, green perfect, a white tick for "now"
      local span = p[2] + 8
      local bw = 120
      local x0, y0 = cx - bw / 2, CUE_Y + 15
      local function px(f) return x0 + math.max(0, math.min(span, f)) * bw / span end
      gui.box(x0 - 1, y0 - 1, x0 + bw + 1, y0 + 4, "#000000C0", "black")
      gui.box(px(0), y0, px(p[1]) - 1, y0 + 3, RED, "clear")
      gui.box(px(p[1]), y0, px(p[2] + 1) - 1, y0 + 3, YELLOW, "clear")
      gui.box(px(p[3]), y0, px(p[4] + 1) - 1, y0 + 3, GREEN, "clear")
      gui.box(px(p[2] + 1), y0, px(span) - 1, y0 + 3, RED, "clear")
      local nx = px(k)
      gui.box(nx - 1, y0 - 3, nx, y0 + 6, "white", "clear")
    end
  elseif result and frame < resultUntil then
    gui.text(cx, CUE_Y + 2, result[1], { color = result[2], size = TEXT + 3, bold = true, align = "center", outline = "black" })
  end
end

-- ------------------------------------------------------------------ enemy boxes
-- OAM: sprites as {x, y, size} (16 x 16 when the size bit is set, 8 x 8 otherwise: the battle sprites are 16 x 16)
local function sprites()
  local o = memory.read_bytes_as_array(0, 544, "OAM")
  local list = {}
  for i = 0, 127 do
    local x, y = o[i * 4 + 1], o[i * 4 + 2]
    local hb = o[513 + math.floor(i / 4)]
    local sh = (i % 4) * 2
    if bit32.band(bit32.rshift(hb, sh), 1) == 1 then x = x - 256 end
    local size = bit32.band(bit32.rshift(hb, sh + 1), 1) == 1 and 16 or 8
    if y < 224 then list[#list + 1] = { x = x, y = y, s = size } end
  end
  return list
end

-- the top of the sprites that stand on each point (enemies' and party members' feet): each sprite goes to the nearest
-- point it is above and beside
local function tops(points)
  local top = {}
  for _, s in ipairs(sprites()) do
    local cx, bottom = s.x + s.s / 2, s.y + s.s
    local best, bestD
    for k, p in ipairs(points) do
      if bottom <= p.y + 8 and s.y >= p.y - 112 and math.abs(cx - (p.x + 7)) <= 40 then
        local d = math.abs(cx - (p.x + 7)) + math.max(0, p.y - bottom) * 0.5
        if not bestD or d < bestD then best, bestD = k, d end
      end
    end
    if best then
      local t = top[best]
      if not t then top[best] = { y = s.y, x1 = s.x, x2 = s.x + s.s }
      else t.y = math.min(t.y, s.y); t.x1 = math.min(t.x1, s.x); t.x2 = math.max(t.x2, s.x + s.s) end
    end
  end
  return top
end

local function drawEnemies()
  local points, enemies = {}, {}
  for i = 0, 7 do
    local o = 0xFC00 + i * 0x80
    local st = w8(o)
    if bit32.band(st, 0x80) == 0 then
      local p = { x = w8(o + 0x3B), y = w8(o + 0x3C), o = o, st = st }
      points[#points + 1] = p
      enemies[#enemies + 1] = p
    end
  end
  for _, m in ipairs(party()) do points[#points + 1] = { x = w8(m.o + 0x3B), y = w8(m.o + 0x3C) } end
  local top = tops(points)
  local boxes = {}
  for k, e in ipairs(enemies) do
    local o = e.o
    local hp, max = w16(o + 0x11), w16(o + 0x13)
    local dead = bit32.band(e.st, 0x40) ~= 0 or hp == 0
    local l1 = string.format("HP %d/%d", hp, max)
    local l2 = string.format("A%d D%d M%d/%d S%d", w8(o + 0x16), w8(o + 0x17), w8(o + 0x18), w8(o + 0x19), w8(o + 0x15))
    local w1, h1 = gui.measure(l1, { size = TEXT, bold = true })
    local w2, h2 = gui.measure(l2, { size = TEXT - 1.5 })
    local w, h = math.max(w1, w2) + 6, h1 + h2 + 3
    local t = top[k]
    local cx = t and (t.x1 + t.x2) / 2 or e.x + 7
    local above = t and t.y or e.y - 32
    local b = { x = cx - w / 2, y = above - h - 2, w = w, h = h, l1 = l1, l2 = l2, h1 = h1, dead = dead, hp = hp, max = max }
    if b.y < 2 then b.y = e.y + 4 end -- no room above: under the feet
    b.x = math.max(2, math.min(254 - w, b.x))
    boxes[#boxes + 1] = b
  end
  -- no two boxes on top of each other: a box that overlaps one placed before moves above it (or below when there is no room)
  table.sort(boxes, function(a, b) return a.y > b.y end)
  for i, b in ipairs(boxes) do
    for j = 1, i - 1 do
      local c = boxes[j]
      if b.x < c.x + c.w and c.x < b.x + b.w and b.y < c.y + c.h and c.y < b.y + b.h then
        local up = c.y - b.h - 2
        b.y = up >= 2 and up or c.y + c.h + 2
      end
    end
  end
  for _, b in ipairs(boxes) do
    local colour = b.dead and "gray" or (b.hp * 4 <= b.max) and RED or "white"
    gui.box(b.x, b.y, b.x + b.w, b.y + b.h, "#000000B0", b.dead and "#606060" or "#FFFFFF60")
    gui.text(b.x + 3, b.y + 1, b.l1, { color = colour, size = TEXT, bold = true })
    gui.text(b.x + 3, b.y + 2 + b.h1, b.l2, { color = b.dead and "gray" or "lightgray", size = TEXT - 1.5 })
  end
end

-- ------------------------------------------------------------------ the party panel
local function drawParty()
  local y = PANEL_Y
  for _, m in ipairs(party()) do
    local name = NAMES[m.id] or ("Ally " .. (m.slot + 1))
    gui.text(PANEL_X, y, string.format("%s %d/%d", name, w16(m.o + 0x11), w16(m.o + 0x13)), { color = "white", size = TEXT - 1 })
    y = y + TEXT + 1
  end
  gui.text(PANEL_X, y, string.format("FP %d/%d", w8(0xFA0C), w8(0xFA0D)), { color = "skyblue", size = TEXT - 1 })
end

while true do
  frame = frame + 1
  if inBattle() then
    updateTiming()
    drawEnemies()
    drawParty()
    drawTiming()
  else
    cue, result, pending = nil, nil, nil
    prevIdx, prevFp, prevB0 = i8(0x4C), w8(0xFA0C), w8(0x00B0)
  end
  emu.frameadvance()
end
