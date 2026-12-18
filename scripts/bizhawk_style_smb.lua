-- bizhawk_style_smb.lua : a BizHawk-style script (mainmemory / event / gui.draw* / console / joypad "P1 ..." names)
-- running unchanged on BeamRacer's compatibility layer. Super Mario Bros.: lives, coins, Mario's position and speed,
-- the enemy slots as boxes, and a frame-end counter registered through event.onframeend.
--
-- RAM (Data Crystal): $075A lives, $075E coins, $006D/$0086 Mario page/x, $00CE y, $0057 x speed,
-- $000F-$0013 enemy active flags, $006E+/$0087+/$00CF+ enemy page/x/y, $071C screen left edge (low byte), $071A page.

console.clear()
console.log("bizhawk_style_smb: system", emu.getsystemid(), "RAM size", mainmemory.getcurrentmemorydomainsize())

local frames_seen = 0
event.onframeend(function() frames_seen = frames_seen + 1 end, "frame counter")

local function s8(v) if v >= 128 then return v - 256 end return v end

while true do
  local lives = mainmemory.read_u8(0x075A) + 1
  local coins = mainmemory.read_u8(0x075E)
  local x = mainmemory.read_u8(0x006D) * 256 + mainmemory.read_u8(0x0086)
  local y = mainmemory.read_u8(0x00CE)
  local speed = s8(mainmemory.read_u8(0x0057))
  local left = mainmemory.read_u8(0x071A) * 256 + mainmemory.read_u8(0x071C)

  gui.drawBox(2, 8, 96, 44, 0xFFFFFFFF, 0xB0000000)
  gui.drawText(5, 10, string.format("Lives %d  Coins %d", lives, coins), "white")
  gui.drawText(5, 19, string.format("X %5d  Y %3d", x, y), "yellow")
  gui.pixelText(5, 28, string.format("speed %+d", speed), "cyan")
  gui.drawText(5, 36, "frames " .. frames_seen, 0xFF80FF80)

  for slot = 0, 4 do
    if mainmemory.read_u8(0x000F + slot) ~= 0 then
      local ex = mainmemory.read_u8(0x006E + slot) * 256 + mainmemory.read_u8(0x0087 + slot) - left
      local ey = mainmemory.read_u8(0x00CF + slot)
      if ex >= 0 and ex < 256 then
        gui.drawRectangle(ex, ey, 16, 16, "red")
        gui.drawText(ex, ey - 9, tostring(slot), "red")
      end
    end
  end

  local pad = joypad.get()
  if pad["P1 A"] then gui.drawText(200, 10, "A", "lime") end
  if pad["P1 B"] then gui.drawText(210, 10, "B", "lime") end

  emu.frameadvance()
end
