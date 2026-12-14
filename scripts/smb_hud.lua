-- smb_hud.lua : Super Mario Bros. (NES) game-logic visualiser.
--
-- Shows Mario's position / speed / state, the level timer, every active enemy slot with the game's own collision
-- box (read from the bounding-box table the game uses for hit tests), a label per enemy, speed graphs, and flashes
-- boxes red when Mario's box overlaps an enemy's box.
--
-- RAM map (Data Crystal / SMB disassembly):
--   $006D page   $0086 x       $00CE y        $0057 x speed (signed, 1/16 px per frame)   $009F y speed (signed)
--   $0400 x subpixel force     $001D float state   $0756 power-up   $07F8-$07FA timer digits   $0770 OperMode
--   $000F-$0013 enemy active   $0016-$001A enemy id   $0058.. enemy x speed
--   $04AC.. bounding boxes (4 bytes: left, top, right, bottom in screen pixels; object 0 = Mario, 1-5 = enemy slots 0-4)

local SHOW_BOXES   = true
local SHOW_LABELS  = true
local SHOW_GRAPHS  = true
local SHOW_INFO    = true

local ENEMY = {
  [0x00] = "Koopa", [0x01] = "Koopa", [0x02] = "Buzzy", [0x03] = "Koopa", [0x04] = "Koopa", [0x05] = "HammerBro",
  [0x06] = "Goomba", [0x07] = "Bloober", [0x08] = "BulletBill", [0x09] = "Koopa", [0x0A] = "CheepCheep",
  [0x0B] = "CheepCheep", [0x0C] = "Podoboo", [0x0D] = "Piranha", [0x0E] = "Paratroopa", [0x0F] = "Paratroopa",
  [0x10] = "Paratroopa", [0x11] = "Lakitu", [0x12] = "Spiny", [0x14] = "CheepCheep", [0x15] = "Flame",
  [0x2D] = "Bowser", [0x2E] = "Powerup", [0x2F] = "Vine", [0x32] = "Spring", [0x33] = "BulletBill",
}
local FLOAT = { [0] = "ground", [1] = "jumping", [2] = "falling", [3] = "flagpole" }
local POWER = { [0] = "small", [1] = "big", [2] = "fire" }

local function signed(v) if v >= 128 then return v - 256 end return v end

local function boxes_overlap(a, b)
  return a.l <= b.r and b.l <= a.r and a.t <= b.b and b.t <= a.b
end

local function bbox(obj)
  local a = 0x04AC + obj * 4
  return { l = memory.readbyte(a), t = memory.readbyte(a + 1), r = memory.readbyte(a + 2), b = memory.readbyte(a + 3) }
end

while true do
  if memory.readbyte(0x0770) ~= 1 then
    gui.textbox(4, 34, "Super Mario Bros. HUD\n(waiting for gameplay)", "white", "#000000A0")
  else
    local px    = memory.readbyte(0x006D) * 256 + memory.readbyte(0x0086)
    local sub   = memory.readbyte(0x0400)
    local py    = memory.readbyte(0x00CE)
    local xspd  = signed(memory.readbyte(0x0057))
    local yspd  = signed(memory.readbyte(0x009F))
    local float = memory.readbyte(0x001D)
    local power = memory.readbyte(0x0756)
    local timer = memory.readbyte(0x07F8) * 100 + memory.readbyte(0x07F9) * 10 + memory.readbyte(0x07FA)

    if SHOW_INFO then
      gui.textbox(4, 34, string.format(
        "X %5d.%02d  Y %3d\nXspd %+3d (%+.2f px/f)\nYspd %+3d  %s, %s\nTimer %3d",
        px, math.floor(sub * 100 / 256), py, xspd, xspd / 16, yspd,
        POWER[power] or power, FLOAT[float] or float, timer), "white", "#000000B0")
    end

    if SHOW_BOXES then
      local me = bbox(0)
      local hit = false
      for slot = 0, 4 do
        if memory.readbyte(0x000F + slot) ~= 0 then
          local e = bbox(slot + 1)
          if e.l < e.r and e.t < e.b and e.l < 256 then
            local touching = boxes_overlap(me, e)
            hit = hit or touching
            local col = touching and "#FF3030" or "#FFB020"
            gui.box(e.l, e.t, e.r, e.b, touching and "#FF303050" or "#FFB02028", col)
            if SHOW_LABELS then
              local id = memory.readbyte(0x0016 + slot)
              local es = signed(memory.readbyte(0x0058 + slot))
              local label = string.format("%d:%s", slot, ENEMY[id] or string.format("%02X", id))
              gui.text(math.max(0, math.min(e.l, 256 - #label * 6)), math.max(8, e.t - 9), label, col)
              if es ~= 0 then gui.text(math.max(0, e.l), e.b + 2, string.format("%+.2f", es / 16), "#C0C0C0") end
            end
          end
        end
      end
      if me.l < me.r then
        gui.box(me.l, me.t, me.r, me.b, hit and "#40FF4040" or "#40FFFF20", hit and "#FF4040" or "#40FFFF")
        gui.pixel(math.floor((me.l + me.r) / 2), me.b, "white")
      end
    end

    if SHOW_GRAPHS then
      gui.graph("xspd", xspd, 4, 212, 72, 26, -48, 48, "#40FFFF", "X spd")
      gui.graph("yspd", yspd, 80, 212, 72, 26, -80, 80, "#FF80FF", "Y spd")
    end
  end
  emu.frameadvance()
end
