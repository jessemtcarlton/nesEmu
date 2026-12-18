-- fceux_style_smb.lua : a classic FCEUX-style script (FCEU.*, memory.readbyte, gui.drawbox / gui.text, AND / SHIFT
-- globals, gui.register, savestate callbacks) running on BeamRacer. Super Mario Bros.: timer, world, Mario's
-- power-up state and a lag-frame counter, drawn from a gui.register function the way many FCEUX scripts do.
--
-- RAM (Data Crystal): $07F8-$07FA timer digits, $075F world, $075C level, $0756 power-up, $0770 OperMode, $001D float state.

local POWER = { [0] = "small", [1] = "big", [2] = "fire" }

local function hud()
  if memory.readbyte(0x0770) ~= 1 then
    gui.text(8, 8, "Start a game")
    return
  end
  local timer = memory.readbyte(0x07F8) * 100 + memory.readbyte(0x07F9) * 10 + memory.readbyte(0x07FA)
  local world = memory.readbyte(0x075F) + 1
  local level = memory.readbyte(0x075C) + 1
  local power = POWER[AND(memory.readbyte(0x0756), 3)] or "?"
  local airborne = SHIFT(memory.readbyte(0x001D), 0) ~= 0
  gui.drawbox(4, 200, 132, 230, "#000000A0", "white")
  gui.text(8, 203, string.format("World %d-%d  time %03d", world, level, timer))
  gui.text(8, 213, string.format("%s%s  lag %d", power, airborne and " (air)" or "", FCEU.lagcount()))
  if OR(BIT(0), 0) == 1 then gui.drawline(4, 231, 132, 231, "yellow") end
end

gui.register(hud)
savestate.registersave(function(slot) emu.print("saved slot " .. slot) end)

while true do
  FCEU.frameadvance()
end
