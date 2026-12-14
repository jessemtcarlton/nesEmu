-- ram_watch.lua : generic RAM watch list. Edit WATCH below (it is set up for Super Mario Bros.).
--
-- Each entry: { address, "label", type [, options] }
--   type  "u8" (default) | "s8" | "u16" (little endian) | "s16" | "hex8" | "hex16" | "bin8" | "bool" | "bcd8" (two decimal digits)
--   options (optional table): scale = n (divide the value, e.g. 16 for 1/16 px speeds), decimals = n, graph = true (+ min/max)
-- Changed values flash yellow for a few frames, which makes "what does this address do?" obvious on video.

local WATCH = {
  { 0x0086, "Mario X (screen)", "u8" },
  { 0x006D, "Mario X page",     "u8" },
  { 0x00CE, "Mario Y",          "u8" },
  { 0x0057, "X speed",          "s8", { scale = 16, decimals = 2 } },
  { 0x009F, "Y speed",          "s8", { graph = true, min = -128, max = 127 } },
  { 0x0756, "Power-up",         "u8" },
  { 0x075A, "Lives",            "u8" },
  { 0x075E, "Coins",            "u8" },
  { 0x07FA, "Timer (ones)",     "u8" },
}

local ANCHOR  = "tr"      -- hud anchor: tl tr bl br top bottom center
local SIZE    = 1
local YOFF    = 30        -- hud offset in NES pixels (keeps the list below the game's own score bar)
local FLASH   = 20        -- frames a changed value stays highlighted

local function read(addr, t)
  if t == "s8" then return memory.readbytesigned(addr)
  elseif t == "u16" or t == "hex16" then return memory.readword(addr)
  elseif t == "s16" then return memory.readwordsigned(addr)
  else return memory.readbyte(addr) end
end

local function format(v, t, o)
  if t == "hex8" then return string.format("$%02X", v)
  elseif t == "hex16" then return string.format("$%04X", v)
  elseif t == "bin8" then
    local s = ""
    for i = 7, 0, -1 do s = s .. (bit.band(bit.rshift(v, i), 1) == 1 and "1" or "0") end
    return "%" .. s
  elseif t == "bool" then return v ~= 0 and "true" or "false"
  elseif t == "bcd8" then return string.format("%d%d", math.floor(v / 16), v % 16)
  end
  if o and o.scale then return string.format("%." .. (o.decimals or 2) .. "f", v / o.scale) end
  return tostring(v)
end

local last, changed = {}, {}
local width = 0
for _, w in ipairs(WATCH) do width = math.max(width, #w[2]) end

while true do
  local graphs = 0
  for i, w in ipairs(WATCH) do
    local addr, label, t, o = w[1], w[2], w[3] or "u8", w[4]
    local v = read(addr, t)
    if last[i] ~= nil and v ~= last[i] then changed[i] = FLASH end
    last[i] = v
    local col = (changed[i] or 0) > 0 and "yellow" or "white"
    if changed[i] and changed[i] > 0 then changed[i] = changed[i] - 1 end
    gui.hud(ANCHOR, string.format("%-" .. width .. "s %7s  [$%04X]", label, format(v, t, o), addr), col, "black", SIZE, 0, YOFF)
    if o and o.graph then
      gui.graph("w" .. i, v, 4, 40 + graphs * 24, 80, 20, o.min or 0, o.max or 255, "#40FF80", label)
      graphs = graphs + 1
    end
  end
  emu.frameadvance()
end
