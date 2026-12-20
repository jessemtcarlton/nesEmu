-- hud.lua: a heads-up display over the game picture.
--
-- Shows the frame and lag counters, the CPU registers at the end of the frame, the PPU scroll,
-- a rolling graph of one RAM byte and the controller of player 1. Works with any NES game:
-- change GRAPH_ADDR to a byte of your game (a speed, a timer, a position).
--
-- Functions used: inputdisplay.set, gui.hudbox, gui.hud, gui.graph, emu.framecount, emu.lagcount,
-- emu.lagged, emu.getregisters, ppu.getregisters, memory.readbyte, inputdisplay.draw, inputdisplay.size.

local GRAPH_ADDR  = 0x0001     -- the byte to graph (set up for nestest; any RAM address works)
local GRAPH_LABEL = "$01"
local SHOW_PAD    = true

-- The app's own input display would draw a second controller; hide it while this script runs.
-- (The user's setting comes back when the script stops.)
inputdisplay.set{ enabled = false }

while true do
  local r = emu.getregisters()
  local p = ppu.getregisters()

  -- Anchored HUD text: consecutive calls to one anchor stack downwards.
  gui.hudbox("tl", string.format("frame %d", emu.framecount()))
  gui.hudbox("tl", string.format("lag   %d", emu.lagcount()), emu.lagged() and "red" or "white")

  gui.hud("tr", string.format("PC %04X", r.pc), "yellow")
  gui.hud("tr", string.format("A %02X X %02X Y %02X", r.a, r.x, r.y), "yellow")
  gui.hud("tr", string.format("scroll %d,%d", p.scrollx, p.scrolly), "cyan")

  -- A rolling graph: one sample per frame, the last 96 frames.
  gui.graph("hud", memory.readbyte(GRAPH_ADDR), 8, 192, 96, 40, 0, 255, "lime", GRAPH_LABEL)

  -- Player 1's controller in the bottom right corner (what the game received this frame).
  if SHOW_PAD then
    local w, h = inputdisplay.size(1)
    inputdisplay.draw(248 - w, 232 - h, 1)
  end

  emu.frameadvance()
end
