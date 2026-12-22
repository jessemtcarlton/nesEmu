-- canvas.lua: drawing on an off-screen canvas instead of over the game.
--
-- Opens a 256x200 canvas (desktop: its own window; Android: a panel next to or below the game)
-- with a live map of the 2 KB of internal RAM: one 4x4 cell per byte, 48 bytes per row, its
-- brightness the byte's value, cells that changed this frame in red. Below it, a graph of the
-- number of bytes that changed per frame. Point the mouse at a cell to read its address.
--
-- A canvas keeps its picture until it is cleared (retained drawing), so this script clears it
-- at the start of every frame. Canvases are not part of screenshots or video recordings.
--
-- Functions used: gui.canvas, c:clear, c:box, c:text, c:textbox, c:graph, c:getmouse, c:settitle,
-- memory.readbyterange.

local W, H   = 256, 200
local CELL   = 4               -- pixels per byte
local PER    = 48              -- bytes per row (48 x 4 = 192 pixels wide, 43 rows)
local RAM    = 0x800

local c = gui.canvas(W, H, "RAM map")
local prev = memory.readbyterange(0, RAM)   -- 1-based table: prev[1] is $0000

while true do
  local now = memory.readbyterange(0, RAM)
  local changed = 0
  c:clear("#101418")
  for i = 1, RAM do
    local v = now[i]
    local col = (i - 1) % PER
    local row = math.floor((i - 1) / PER)
    local x, y = col * CELL + 64, row * CELL
    if v ~= prev[i] then
      changed = changed + 1
      c:box(x, y, x + CELL - 2, y + CELL - 2, "red")          -- fill only = a solid box
    elseif v ~= 0 then
      c:box(x, y, x + CELL - 2, y + CELL - 2, { v, v, v })    -- grey level = value
    end
  end
  prev = now

  c:text(2, 2, "RAM", "white")
  c:text(2, 12, string.format("%d chg", changed), "yellow")
  c:graph("changes", changed, 2, 140, 60, 56, 0, 64, "yellow")

  -- Mouse over the canvas: x / y in canvas pixels, -1 outside.
  local m = c:getmouse()
  if m.inside and m.x >= 64 then
    local addr = math.floor(m.y / CELL) * PER + math.floor((m.x - 64) / CELL)
    if addr < RAM then
      c:textbox(2, 30, string.format("$%03X\n= $%02X", addr, now[addr + 1]))
    end
  end

  c:settitle(string.format("RAM map - frame %d", emu.framecount()))
  emu.frameadvance()
end
