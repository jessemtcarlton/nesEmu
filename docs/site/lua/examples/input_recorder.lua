-- input_recorder.lua: records the input of player 1 into a table, then replays it.
--
-- 1. A save state is made in memory when the script starts.
-- 2. For RECORD_FRAMES frames the script records what the game received from controller 1
--    (play normally while "REC" is shown).
-- 3. The save state is loaded and the recording is played back with joypad.set; every frame is
--    compared with the recording and a mismatch is reported (it would mean the game is not
--    deterministic, or something else changed the input).
-- 4. The recording is printed to the console as a Lua table you can paste into another script.
--
-- Functions used: savestate.create / save / load, joypad.readbyte, joypad.set, emu.frameadvance,
-- gui.hudbox, print.

local RECORD_FRAMES = 120

local BUTTONS = { "A", "B", "select", "start", "up", "down", "left", "right" } -- bit 0 .. bit 7

-- A button byte -> the table joypad.set takes. Every button is named, so the user's own
-- input cannot add to the replayed frame (joypad.set leaves buttons that are not named alone).
local function pad(byte)
  local t = {}
  for i, name in ipairs(BUTTONS) do t[name] = bit.band(byte, bit.lshift(1, i - 1)) ~= 0 end
  return t
end

local function describe(byte)
  local s = ""
  for i, name in ipairs(BUTTONS) do
    if bit.band(byte, bit.lshift(1, i - 1)) ~= 0 then s = s .. name .. " " end
  end
  return s == "" and "-" or s
end

local start = savestate.create()
savestate.save(start)

-- ---- record
local recording = {}
for i = 1, RECORD_FRAMES do
  gui.hudbox("tl", string.format("REC %d / %d", i, RECORD_FRAMES), "red")
  emu.frameadvance()
  recording[i] = joypad.readbyte(1)        -- what the game received in the frame that just ran
end

-- ---- replay
savestate.load(start)
local mismatches = 0
for i = 1, #recording do
  joypad.set(1, pad(recording[i]))          -- applies to the next emulated frame
  gui.hudbox("tl", string.format("PLAY %d / %d  %s", i, #recording, describe(recording[i])), "lime")
  emu.frameadvance()
  if joypad.readbyte(1) ~= recording[i] then mismatches = mismatches + 1 end
end
print(string.format("replayed %d frames, %d mismatches", #recording, mismatches))

-- ---- dump the recording as Lua source
local parts = {}
for i, b in ipairs(recording) do parts[i] = string.format("0x%02X", b) end
print("local recording = { " .. table.concat(parts, ", ") .. " }")

-- The main body ends here; the script stays loaded (its overlay is cleared every frame).
