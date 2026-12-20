-- hitboxes.lua: sprite boxes and object boxes from OAM, with a mouse inspector.
--
-- Every visible hardware sprite gets a thin box in its palette's colour. Sprites that touch
-- each other are merged into one "object" box (most games build a character from several
-- 8x8 or 8x16 sprites), which is usually close to the game's own hitbox. Point the mouse at
-- a sprite to see its OAM entry.
--
-- Functions used: oam.sprites, ppu.spritesize, gui.box, gui.text, gui.textbox, gui.hud,
-- emu.getMouseState.

local SHOW_SPRITES = true
local SHOW_OBJECTS = true
local GAP          = 1          -- sprites closer than this (in pixels) belong to one object
local COLORS       = { "#40FF40", "#40C0FF", "#FF60FF", "#FFC040" }

-- Groups overlapping / adjacent rectangles (a simple union-find over the visible sprites).
local function group(boxes)
  local parent = {}
  for i = 1, #boxes do parent[i] = i end
  local function find(i)
    while parent[i] ~= i do parent[i] = parent[parent[i]]; i = parent[i] end
    return i
  end
  for i = 1, #boxes do
    for j = i + 1, #boxes do
      local a, b = boxes[i], boxes[j]
      if a.x1 <= b.x2 + GAP and b.x1 <= a.x2 + GAP and a.y1 <= b.y2 + GAP and b.y1 <= a.y2 + GAP then
        parent[find(i)] = find(j)
      end
    end
  end
  local objects, index = {}, {}
  for i = 1, #boxes do
    local root = find(i)
    local o = objects[index[root] or 0]
    if not o then
      o = { x1 = boxes[i].x1, y1 = boxes[i].y1, x2 = boxes[i].x2, y2 = boxes[i].y2, n = 0 }
      objects[#objects + 1] = o
      index[root] = #objects
    end
    o.x1 = math.min(o.x1, boxes[i].x1); o.y1 = math.min(o.y1, boxes[i].y1)
    o.x2 = math.max(o.x2, boxes[i].x2); o.y2 = math.max(o.y2, boxes[i].y2)
    o.n = o.n + 1
  end
  return objects
end

while true do
  local boxes = {}
  for _, s in ipairs(oam.sprites()) do
    if s.visible then
      local b = { x1 = s.x, y1 = s.y, x2 = s.x + s.w - 1, y2 = s.y + s.h - 1, s = s }
      boxes[#boxes + 1] = b
      if SHOW_SPRITES then gui.box(b.x1, b.y1, b.x2, b.y2, nil, COLORS[s.palette + 1]) end
    end
  end

  if SHOW_OBJECTS then
    for i, o in ipairs(group(boxes)) do
      if o.n > 1 then
        gui.box(o.x1 - 1, o.y1 - 1, o.x2 + 1, o.y2 + 1, nil, "red")
        gui.text(o.x1, o.y1 - 7, tostring(i), "red", "black", 0.5)
      end
    end
  end

  -- Mouse inspector (x / y are -1 while the pointer is outside the picture).
  local m = emu.getMouseState()
  if m.x >= 0 then
    for _, b in ipairs(boxes) do
      if m.x >= b.x1 and m.x <= b.x2 and m.y >= b.y1 and m.y <= b.y2 then
        local s = b.s
        gui.box(b.x1, b.y1, b.x2, b.y2, "#FFFFFF60", "white")
        gui.textbox(4, 200, string.format("OAM %d  tile $%02X  attr $%02X\nx %d  y %d  pal %d%s%s%s",
          s.index, s.tile, s.attr, s.x, s.y, s.palette,
          s.flipx and "  flipX" or "", s.flipy and "  flipY" or "", s.behind and "  behind" or ""))
        break
      end
    end
  end

  gui.hud("br", string.format("%d sprites (8x%d)", #boxes, ppu.spritesize()))
  emu.frameadvance()
end
