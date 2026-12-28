-- smrpg-battle.lua: battle helper for Super Mario RPG: Legend of the Seven Stars (Super NES, USA).
--
-- During a battle it shows, in a panel at the top left under the party's HP boxes (over the back wall, away from the
-- command menu and the targets):
--   * each enemy's HP / max HP and its attack, defence, magic attack, magic defence, speed and evade;
--   * the party's HP / max HP and the party's FP;
-- (one line per character "Mario 20/20", "FP 10/10", then per enemy "E1 10/10" and " A1 D8 M0/1 S10 E0" = attack,
-- defence, magic attack / magic defence, speed, evade %), and a timed-hit cue at the top right:
--   * "PRESS A" while the timing window of a timed hit is open,
--   * then the game's own result: "Timed hit! x1.5", "PERFECT! x2" or "missed".
--
-- How each value was found and checked (black-box, in BeamRacer, with the USA cartridge; see docs/site/lua/examples.md):
--   in battle         $7E000F = $C2 during battles, $C0 on the field; found by comparing RAM in and out of battles,
--                     checked through a whole battle and back to the field.
--   enemies           8 slots of $80 bytes from $7E:FC00 (found by RAM search). +$00 bit 7 = slot empty / removed,
--                     bit 6 = defeated; +$11 HP, +$13 max HP (16-bit); +$15 speed, +$16 attack, +$17 defence,
--                     +$18 magic attack, +$19 magic defence, +$1B evade %.
--                     Checked: three Terrapins read 10/10 HP; Mario's punch did 12 = his attack 20 - their defence 8
--                     (the "12" shown on screen), 18 and 24 with timed hits; HP reached 0 and bit 6, then bit 7, were set.
--                     Speed, magic attack / defence and evade (unverified): they sit beside attack and defence and
--                     read plausible values for a Terrapin (speed 10, magic 0 / 1, evade 0), but no effect was tested.
--   party             3 slots of $80 bytes from $7E:FA80: +$01 character (FF = empty), +$11 HP, +$13 max HP.
--                     Checked: Mario 20/20, then 19 and 18 after Terrapin hits. Party FP $7E:FA0C / max $7E:FA0D read
--                     10/10 at the start, but no special was used to see it drop (unverified).
--                     Character 0 = Mario (checked); the other ids are not (unverified), so others show as "Ally n".
--   timed-hit window  $304C (SA-1 I-RAM, domain "IRAM" offset $4C) indexes a 256-byte joypad history at $40:3E00
--                     (BW-RAM) that the game checks when the hit lands. It counts up by 2 a frame and is put back to 0
--                     when a timed hit's window opens, and again when the hit lands. A press in the frame before the
--                     reset does not count, one in the frame of the reset does (Mario's punch, first battle: window
--                     open from the reset for 23 frames; x2 in frames 9-15 of it, x1.5 in the rest).
--   timed-hit result  $7E00B0, written when the hit lands: $FF = no timed hit, $00 = x1.5, $01 = x2 (checked against
--                     the damage: 12 / 18 / 24).
--
-- Not shown (could not be verified, so left out rather than guessed):
--   * timed blocks while an enemy attacks: the joypad-history index is not reset then, and the first enemies' 1-point hits
--     cannot show a reduction, so no cue is drawn for blocks;
--   * specials (Jump, Mallow's, Geno's, Bowser's, Peach's) and other characters' weapons: the cue uses the same index
--     reset, so it should appear for any timed action that uses the joypad history, but only Mario's weapon attack
--     was tested (unverified);
--   * enemy names and positions: no bytes for them were verified, so the stats go in a panel numbered by slot.
--
-- Load it from the Lua menu while the game runs (Tools > Lua Script Window on Windows, Tools > Run a Lua script in the
-- cross-platform app, Game > Lua script… on Android). It only reads memory. (The apps keep Lua off in RetroAchievements
-- hardcore mode.)

local PANEL_X, PANEL_TOP = 2, 38       -- the panel grows down from here (picture pixels), under the HP boxes
local CUE_X, CUE_Y = 184, 46           -- centre of the timed-hit cue
local SHOW_STATS = true                -- the second line per enemy (attack, defence, magic, speed, evade)
local RESULT_FRAMES = 90               -- how long the result stays

local NAMES = { [0] = "Mario" }        -- other character ids are not verified

local function w8(o) return memory.read_u8(o, "WRAM") end
local function w16(o) return memory.read_u16_le(o, "WRAM") end

-- Is this the game? (the cartridge title in the header at $00FFC0)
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

local function inBattle() return w8(0x000F) == 0xC2 end

-- ------------------------------------------------------------------ timed hits
local prevIdx = memory.read_u8(0x4C, "IRAM")
local open, openAt, resultAtOpen = false, 0, 0
local result, resultUntil = nil, 0
local frame = 0

local function updateTiming()
  local idx = memory.read_u8(0x4C, "IRAM")
  local b0 = w8(0x00B0)
  -- the index counts 0, 2, 4 ... FE, 0; any other drop is the game starting its history again
  local reset = idx < prevIdx and prevIdx ~= 0xFE and prevIdx ~= 0xFF
  prevIdx = idx
  if open then
    if b0 ~= resultAtOpen or (reset and frame > openAt) or frame - openAt > 120 then
      open = false
      if b0 == 0x01 then result = "PERFECT! x2"
      elseif b0 == 0x00 then result = "Timed hit! x1.5"
      elseif b0 == 0xFF then result = "missed"
      else result = nil end
      resultUntil = frame + RESULT_FRAMES
    end
  elseif reset then
    open, openAt, resultAtOpen = true, frame, b0
    result = nil
  end
end

local function drawTiming()
  local cx = CUE_X
  if open then
    -- flash 4 frames on, 2 off, large and in the middle, under the party's HP boxes
    if (frame - openAt) % 6 < 4 then
      local w, h = gui.measure("PRESS A", 2)
      gui.text(cx - w / 2, CUE_Y, "PRESS A", "yellow", "#000000C0", 2)
    end
  elseif result and frame < resultUntil then
    local colour = result:find("PERFECT") and "lime" or result:find("Timed") and "cyan" or "white"
    local w = gui.measure(result, 1)
    gui.text(cx - w / 2, CUE_Y + 4, result, colour, "#000000C0", 1)
  end
end

-- ------------------------------------------------------------------ the panel
local function panelLines()
  local lines = {}
  -- party
  for i = 0, 2 do
    local o = 0xFA80 + i * 0x80
    local id = w8(o + 1)
    if id ~= 0xFF then
      local name = NAMES[id] or ("Ally " .. (i + 1))
      lines[#lines + 1] = { string.format("%s %d/%d", name, w16(o + 0x11), w16(o + 0x13)), "white" }
    end
  end
  lines[#lines + 1] = { string.format("FP %d/%d", w8(0xFA0C), w8(0xFA0D)), "skyblue" }
  -- enemies
  local n = 0
  for i = 0, 7 do
    local o = 0xFC00 + i * 0x80
    local st = w8(o)
    if bit32.band(st, 0x80) == 0 then
      n = n + 1
      local hp, max = w16(o + 0x11), w16(o + 0x13)
      local colour = (bit32.band(st, 0x40) ~= 0 or hp == 0) and "gray" or (hp * 4 <= max) and "red" or "orange"
      lines[#lines + 1] = { string.format("E%d %d/%d", i + 1, hp, max), colour }
      if SHOW_STATS then
        lines[#lines + 1] = { string.format(" A%d D%d M%d/%d S%d E%d", w8(o + 0x16), w8(o + 0x17), w8(o + 0x18), w8(o + 0x19), w8(o + 0x15), w8(o + 0x1B)), "lightgray" }
      end
    end
  end
  return lines
end

local function drawPanel()
  local lines = panelLines()
  local lh = 8
  local width = 0
  for _, l in ipairs(lines) do width = math.max(width, (gui.measure(l[1], 1))) end
  local top = PANEL_TOP
  gui.box(PANEL_X - 2, top - 2, PANEL_X + width + 1, top + #lines * lh, "#000000A0", "#000000A0")
  for k, l in ipairs(lines) do
    gui.text(PANEL_X, top + (k - 1) * lh, l[1], l[2], "clear")
  end
end

while true do
  frame = frame + 1
  if inBattle() then
    updateTiming()
    drawPanel()
    drawTiming()
  else
    open, result = false, nil
    prevIdx = memory.read_u8(0x4C, "IRAM")
  end
  emu.frameadvance()
end
