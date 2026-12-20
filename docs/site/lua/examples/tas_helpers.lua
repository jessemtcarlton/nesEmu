-- tas_helpers.lua: frame and lag counters, and a save-state input search.
--
-- Part 1, counters: a callback after every frame draws the frame counter, the lag counter (a
-- lag frame is a frame in which the game did not read the controller, so input given in that
-- frame is lost), a lag marker and the number of state loads the search made ("rerecords").
--
-- Part 2, the search: "what is the earliest frame at which pressing BUTTON does anything?"
-- From a save state, every delay from 0 to MAX_DELAY is tried: wait <delay> frames, press the
-- button for one frame, wait until a fixed end frame, and compare the 2 KB of RAM with a run
-- in which nothing was pressed. Delays that change the RAM are the frames where the press is
-- accepted; the earliest one wins and is then played for real. Every trial starts from the
-- same state and runs the same number of frames, so the result is exact and repeatable.
--
-- Functions used: emu.registerafter, emu.framecount, emu.lagcount, emu.lagged, movie.active,
-- savestate.create / save / load, joypad.set, memory.readbyterange, gui.hud, gui.hudbox, print.

local BUTTON    = "start"   -- A B select start up down left right
local MAX_DELAY = 10        -- try pressing on each of the next 0..MAX_DELAY frames
local SETTLE    = 8         -- frames after the last possible press before RAM is compared
local START_AT  = 20        -- let the game boot for this many frames first

local loads = 0
local status = "booting"

-- ---- part 1: counters, drawn after every frame (also while the main body is busy searching)
emu.registerafter(function()
  gui.hud("bl", string.format("frame %d", emu.framecount()))
  gui.hud("bl", string.format("lag %d%s", emu.lagcount(), emu.lagged() and "  LAG" or ""), emu.lagged() and "red" or "white")
  gui.hud("bl", string.format("rerecords %d%s", loads, movie.active() and "  (movie)" or ""))
  gui.hudbox("tr", status)
end)

local function load(state)
  savestate.load(state)
  loads = loads + 1
end

local function ram() return memory.readbyterange(0x0000, 0x800) end

local function differs(a, b)
  for i = 1, #a do if a[i] ~= b[i] then return true end end
  return false
end

-- Plays one trial from `state`: press BUTTON after `delay` frames (nil = never press), always
-- MAX_DELAY + 1 + SETTLE frames in total, and returns the RAM at the end.
local function trial(state, delay)
  load(state)
  for f = 0, MAX_DELAY + SETTLE do
    if f == delay then joypad.set(1, { [BUTTON] = true }) end
    emu.frameadvance()
  end
  return ram()
end

for _ = 1, START_AT do emu.frameadvance() end

local base = savestate.create()
savestate.save(base)
local startFrame = emu.framecount()

status = "search: baseline"
local reference = trial(base, nil)

local accepted = {}
for d = 0, MAX_DELAY do
  status = string.format("search: press %s after %d", BUTTON, d)
  if differs(trial(base, d), reference) then accepted[#accepted + 1] = d end
end

if #accepted == 0 then
  print(string.format("search: pressing %s in the next %d frames changes nothing", BUTTON, MAX_DELAY + 1))
  load(base)
  status = "search: no effect"
else
  local best = accepted[1]
  print(string.format("search: %s is accepted after %d frame(s), i.e. on frame %d (accepted delays: %s; %d state loads)",
    BUTTON, best, startFrame + best + 1, table.concat(accepted, " "), loads))
  -- play the winner for real
  load(base)
  for _ = 1, best do emu.frameadvance() end
  joypad.set(1, { [BUTTON] = true })
  emu.frameadvance()
  status = string.format("pressed %s on frame %d", BUTTON, emu.framecount())
end

while true do emu.frameadvance() end
