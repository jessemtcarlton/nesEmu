-- sprite_boxes.lua : generic OAM / hitbox visualiser for any game.
-- Draws a box around every visible hardware sprite (colour = sprite palette 0-3), numbered by OAM slot.
-- Handles 8x8 and 8x16 sprites, shows flip / behind-background flags, and a count of sprites per scanline
-- (the NES can only draw 8 per line - rows with more than 8 are marked red, which is where flicker comes from).

local LABELS      = true     -- OAM index next to each sprite
local SHOW_FLAGS  = false    -- "h"/"v" flip and "b" (behind background) letters
local SCANLINES   = true     -- overload marker on the left edge

local COLORS = { "#40FF40", "#40C0FF", "#FF60FF", "#FFC040" }

while true do
  local sprites = oam.sprites()
  local perline = {}
  for _, s in ipairs(sprites) do
    if s.visible then
      local col = COLORS[s.palette + 1]
      gui.box(s.x, s.y, s.x + s.w - 1, s.y + s.h - 1, nil, col)
      if LABELS then
        gui.text(s.x, s.y - 4, tostring(s.index), col, "black", 0.5)
      end
      if SHOW_FLAGS then
        local f = (s.flipx and "h" or "") .. (s.flipy and "v" or "") .. (s.behind and "b" or "")
        if f ~= "" then gui.text(s.x, s.y + s.h + 1, f, "white") end
      end
      for y = s.y, s.y + s.h - 1 do perline[y] = (perline[y] or 0) + 1 end
    end
  end
  if SCANLINES then
    for y, n in pairs(perline) do
      if n > 8 then gui.line(0, y, 3, y, "#FF2020") end
    end
  end
  local visible = 0
  for _, s in ipairs(sprites) do if s.visible then visible = visible + 1 end end
  gui.hud("br", string.format("sprites on screen: %d / 64", visible), "white", "black", 1)
  emu.frameadvance()
end
