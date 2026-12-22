-- bot.lua: a deterministic bot that drives nestest's menu and reads the results off the screen.
--
-- nestest (a 6502 CPU test ROM) opens on a menu: Start runs the selected entry ("Run all
-- tests" is selected at power-on), Select switches between the official-opcode page and the
-- unofficial-opcode page. Each menu line starts with a two-character status: "--" before the
-- test ran, "OK" when it passed, otherwise an error code. nestest writes its text as ASCII into
-- the first nametable, so the bot can read the status with ppu.readbyte, the same way you would
-- read it on the screen.
--
-- The bot is a list of steps (hold buttons for n frames, wait n frames, check a menu line), run
-- one frame at a time. Nothing depends on the clock or on random numbers, so it does exactly the
-- same thing on every run; the same pattern drives any game's menus.
--
-- Functions used: joypad.set, emu.frameadvance, ppu.readbyte, gui.hudbox, emu.framecount, print.

local NAMETABLE = 0x2000
local STATUS_COL = 4         -- the status is in columns 4-5 of each menu line
local RUN_ALL_ROW = 4        -- the "Run all tests" line is tile row 4

local PLAN = {
  { wait = 30,                                 note = "title screen" },
  { check = RUN_ALL_ROW, name = "official opcodes (before)" },
  { hold = { start = true },  frames = 2,       note = "run all official tests" },
  { wait = 60,                                 note = "testing" },
  { check = RUN_ALL_ROW, name = "official opcodes" },
  { hold = { select = true }, frames = 2,       note = "unofficial page" },
  { wait = 10 },
  { hold = { start = true },  frames = 2,       note = "run all unofficial tests" },
  { wait = 60,                                 note = "testing" },
  { check = RUN_ALL_ROW, name = "unofficial opcodes" },
}

local status = "starting"
local results = {}

-- Draws the bot's state, then emulates one frame.
local function frame()
  gui.hudbox("tl", "bot: " .. status)
  for _, r in ipairs(results) do gui.hudbox("tl", r.text, r.color) end
  emu.frameadvance()
end

local function hold(buttons, frames)
  for _ = 1, frames do
    joypad.set(1, buttons)   -- held during the next frame only, so set it every frame
    frame()
  end
end

local function wait(frames)
  for _ = 1, frames do frame() end
end

-- The two status characters of a menu line, read from the nametable (PPU address space).
local function menuStatus(row)
  local a = NAMETABLE + row * 32 + STATUS_COL
  return string.char(ppu.readbyte(a), ppu.readbyte(a + 1))
end

for i, step in ipairs(PLAN) do
  status = string.format("step %d/%d %s", i, #PLAN, step.note or "")
  if step.wait then
    wait(step.wait)
  elseif step.hold then
    hold(step.hold, step.frames or 1)
    wait(2)                  -- release, so the next press is a new press
  elseif step.check then
    local s = menuStatus(step.check)
    local text, color
    if s == "OK" then text, color = step.name .. ": passed", "lime"
    elseif s == "--" then text, color = step.name .. ": not run", "gray"
    else text, color = step.name .. ": failed, code " .. s, "red" end
    results[#results + 1] = { text = text, color = color }
    print("bot: " .. text)
  end
end

status = "done"
print("bot: done at frame " .. emu.framecount())
while true do frame() end
