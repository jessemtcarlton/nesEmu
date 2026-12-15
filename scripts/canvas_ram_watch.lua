-- canvas_ram_watch.lua : a RAM watch and graph drawn in a separate canvas window (not over the game).
--
-- gui.createcanvas(width, height) (BizHawk) / gui.canvas(width, height, title) returns a canvas: a drawing surface the
-- emulator shows in its own resizable window (desktop) or a panel next to the game (Android). Drawing is retained until
-- Clear(); the window updates at the end of each frame (or on Refresh()). Canvas coordinates are canvas pixels.
-- Methods: BizHawk names (Clear, DrawText, DrawRectangle, DrawLine, DrawPixel, DrawEllipse, DrawPolygon, DrawArc, Refresh,
-- SetTitle...) or the gui.* style names (clear, text, textbox, box, line, pixel, circle, graph, hud...).
--
-- Set up for Super Mario Bros.; edit WATCH for your game. Each entry: { address, label, [signed], [graph colour] }.

local WATCH = {
  { 0x0086, "Mario X (screen)" },
  { 0x006D, "Mario X page" },
  { 0x00CE, "Mario Y" },
  { 0x0057, "X speed", true, "#FFD040" },
  { 0x009F, "Y speed", true, "#40C0FF" },
  { 0x0756, "Power-up" },
  { 0x075A, "Lives" },
  { 0x07F8, "Timer (100s)" },
}

local W, H = 240, 200
local canvas = gui.canvas(W, H, "RAM watch")
local HISTORY = W - 16            -- one sample per frame
local hist = {}
local last, flash = {}, {}

local function read(w)
  if w[3] then return memory.readbytesigned(w[1]) end
  return memory.readbyte(w[1])
end

local function frame()
  canvas:Clear(0xFF101418)
  canvas:DrawText(4, 3, string.format("frame %d   lag %d", emu.framecount(), emu.lagcount()), "#A0A0A0")

  -- the list
  for i, w in ipairs(WATCH) do
    local v = read(w)
    if last[i] ~= nil and last[i] ~= v then flash[i] = 20 end
    last[i] = v
    local hot = (flash[i] or 0) > 0
    if hot then flash[i] = flash[i] - 1 end
    local y = 14 + (i - 1) * 10
    if i % 2 == 0 then canvas:DrawRectangle(0, y - 1, W, 10, 0, 0xFF181E24) end
    canvas:DrawText(4, y, string.format("$%04X %-16s", w[1], w[2]), "white")
    canvas:DrawText(W - 40, y, string.format("%4d", v), hot and "yellow" or "#80FF80")
    if w[4] then
      hist[i] = hist[i] or {}
      table.insert(hist[i], v)
      if #hist[i] > HISTORY then table.remove(hist[i], 1) end
    end
  end

  -- the graph of the entries with a colour: signed values, -64..64 around the middle line
  local gy = 14 + #WATCH * 10 + 6
  local gh = H - gy - 4
  canvas:DrawRectangle(7, gy, HISTORY + 2, gh, 0xFF606060, 0xFF000000)
  local mid = gy + gh / 2
  canvas:DrawLine(8, mid, 8 + HISTORY, mid, 0xFF303030)
  local n = 0
  for i, w in ipairs(WATCH) do
    local h = hist[i]
    if h then
      n = n + 1
      for k = 2, #h do
        local y1 = mid - math.max(-64, math.min(64, h[k - 1])) * (gh / 2 - 2) / 64
        local y2 = mid - math.max(-64, math.min(64, h[k])) * (gh / 2 - 2) / 64
        canvas:DrawLine(7 + k, y1, 8 + k, y2, w[4])
      end
      canvas:DrawText(10, gy + 2 + (n - 1) * 8, w[2], w[4])
    end
  end
end

while true do
  frame()
  emu.frameadvance()
end
