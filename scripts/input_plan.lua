-- input_plan.lua : the built-in input display from a script (any system: the buttons come from input.layout()).
--  * the live controllers in the top-right corner, as diagrams, a little larger
--  * under player 1, the input a "plan" holds for the coming frames (a TAS-style list), drawn the same way
--  * a canvas window listing the system's buttons and devices, with the live text line of each player
-- The user's own input display settings come back when the script stops.

local layout = input.layout()

-- a plan: one table of held buttons per frame, repeated. Names are the system's own (see input.layout()).
local plan = {
  { Right = true }, { Right = true }, { Right = true, A = true }, { Right = true, A = true }, { Right = true }, {},
}

inputdisplay.set{ enabled = true, mode = "diagram", corner = "tr", scale = 1.25 }

-- the canvas: the layout once, then the live text lines every frame
local lines = 1 + 2 * #layout.ports + #layout.devices
local c = gui.canvas(360, 8 + lines * 10, "Input: " .. layout.name)

local step = 1
while true do
  -- planned input for this frame, under the live display, as a diagram with its own label
  local _, h = inputdisplay.draw(8, 150, 1, plan[step], { label = "plan" })
  inputdisplay.draw(8, 150 + h + 4, 1, plan[step], { mode = "text", label = "plan " .. step })
  step = step % #plan + 1

  c:clear("#0A0A14")
  c:text(4, 4, layout.name .. " (" .. layout.system .. ")", "white", "clear")
  local y = 16
  for _, p in ipairs(layout.ports) do
    c:text(4, y, p.name .. (p.connected and "" or " (not plugged in)") .. ": " .. table.concat(p.buttons, " "), "#A7A3D0", "clear")
    y = y + 10
  end
  for _, d in ipairs(layout.devices) do
    local names = {}
    for i, ctl in ipairs(d.controls) do names[i] = ctl.name .. (ctl.kind == "axis" and ("[" .. ctl.min .. "-" .. ctl.max .. "]") or "") end
    c:text(4, y, d.name .. (d.connected and "" or " (not plugged in)") .. ": " .. table.concat(names, " "), "#A7A3D0", "clear")
    y = y + 10
  end
  for i, p in ipairs(layout.ports) do
    if p.connected then c:inputdisplay(4, y, i, nil, { mode = "text", backdrop = false }) y = y + 10 end
  end
  c:refresh()
  emu.frameadvance()
end
