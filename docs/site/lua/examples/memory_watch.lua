-- memory_watch.lua: a RAM watch list with change highlighting and write counters.
--
-- Each WATCH entry is read every frame and shown in the top-right corner. A value that changed
-- flashes yellow. Every watched address also gets a write hook, which counts how many times the
-- game wrote to it (including writes of the same value, which a plain watch cannot see) and
-- remembers the program counter at the last write (just past the writing instruction): where to
-- look in the debugger.
--
-- Functions used: memory.readbyte, memory.readbytesigned, memory.readword, memory.registerwrite,
-- emu.getregisters, gui.hud, emu.registerexit, print.

local WATCH = {
  -- { address, label, type }   type: "u8" | "s8" | "u16" | "hex8" | "hex16"
  { 0x0000, "zp $00",   "hex8" },
  { 0x0001, "zp $01",   "hex8" },
  { 0x0005, "zp $05",   "hex8" },   -- (set up for nestest: these zero-page bytes change when a test runs)
  { 0x0300, "ram $300", "u8" },
  { 0x0010, "word $10", "hex16" },
}
local FLASH = 20                     -- frames a change stays highlighted

local function read(addr, t)
  if t == "s8" then return memory.readbytesigned(addr) end
  if t == "u16" or t == "hex16" then return memory.readword(addr) end
  return memory.readbyte(addr)
end

local function show(v, t)
  if t == "hex8" then return string.format("$%02X", v) end
  if t == "hex16" then return string.format("$%04X", v) end
  return tostring(v)
end

local last, flash, writes, lastpc = {}, {}, {}, {}

-- Write hooks: fn(address, size, value) runs right after the CPU wrote the byte.
for i, w in ipairs(WATCH) do
  local addr = w[1]
  local len = (w[3] == "u16" or w[3] == "hex16") and 2 or 1
  writes[i] = 0
  memory.registerwrite(addr, len, function(a, size, value)
    writes[i] = writes[i] + 1
    lastpc[i] = emu.getregisters().pc   -- the CPU's PC during the write: usually just past the writing instruction
  end)
end

emu.registerexit(function()
  for i, w in ipairs(WATCH) do
    print(string.format("%-9s $%04X  %d writes", w[2], w[1], writes[i]))
  end
end)

while true do
  for i, w in ipairs(WATCH) do
    local v = read(w[1], w[3])
    if last[i] ~= nil and v ~= last[i] then flash[i] = FLASH end
    last[i] = v
    local color = (flash[i] or 0) > 0 and "yellow" or "white"
    if flash[i] and flash[i] > 0 then flash[i] = flash[i] - 1 end
    local pc = lastpc[i] and string.format(" @%04X", lastpc[i]) or ""
    gui.hud("tr", string.format("%-9s %6s  w%-4d%s", w[2], show(v, w[3]), writes[i], pc), color)
  end
  emu.frameadvance()
end
