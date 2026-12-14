-- input_display.lua : draws a controller with the currently pressed buttons lit up (player 1, optionally player 2).
-- Great for speedrun / TAS style videos. Reads what the game actually received this frame (joypad.read).

local PLAYERS = { 1 }          -- { 1, 2 } to show both pads
local X, Y = 6, 207            -- top-left of the first pad in NES pixels (pad is 76x26)
local SPACING = 82             -- horizontal gap between pads

local BODY, OUTLINE, OFF, ON = "#202028E8", "#9090A0", "#101014", "#FFD030"

local function pad(x, y, p)
  local b = joypad.read(p)
  gui.box(x, y, x + 75, y + 25, BODY, OUTLINE)
  -- d-pad (plus shape)
  local cx, cy = x + 15, y + 13
  gui.box(cx - 3, cy - 9, cx + 3, cy + 9, OFF, OFF)
  gui.box(cx - 9, cy - 3, cx + 9, cy + 3, OFF, OFF)
  if b.up    then gui.box(cx - 3, cy - 9, cx + 3, cy - 3, ON, ON) end
  if b.down  then gui.box(cx - 3, cy + 3, cx + 3, cy + 9, ON, ON) end
  if b.left  then gui.box(cx - 9, cy - 3, cx - 3, cy + 3, ON, ON) end
  if b.right then gui.box(cx + 3, cy - 3, cx + 9, cy + 3, ON, ON) end
  -- select / start pills
  gui.box(x + 31, y + 15, x + 37, y + 17, b.select and ON or OFF, b.select and ON or OFF)
  gui.box(x + 41, y + 15, x + 47, y + 17, b.start and ON or OFF, b.start and ON or OFF)
  -- B / A buttons with their letter
  gui.circle(x + 54, y + 14, 5, b.B and ON or OFF, OUTLINE)
  gui.circle(x + 67, y + 14, 5, b.A and ON or OFF, OUTLINE)
  gui.text(x + 52, y + 11, "B", b.B and "black" or "#707080", "clear")
  gui.text(x + 65, y + 11, "A", b.A and "black" or "#707080", "clear")
end

while true do
  for i, p in ipairs(PLAYERS) do pad(X + (i - 1) * SPACING, Y, p) end
  emu.frameadvance()
end
