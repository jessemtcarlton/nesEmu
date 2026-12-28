-- fighting-moves.lua: move lists for both players of a fighting game, in the bars beside the game picture.
--
-- Load it while a supported game runs (Super NES or Mega Drive). It finds the game by the title in the cartridge header,
-- reads which character each player has from work RAM, looks the characters up in the tables below and draws player 1's
-- special moves in the bar to the left of the picture and player 2's in the bar to the right (gui.margin). It asks the
-- app for bars of at least BAR pixels on both sides (gui.reserve), so the picture shrinks a little in a window that is not
-- wide enough. With a TV or handheld frame on, or a window too narrow for text, only the two names are shown, over the
-- picture. The script only reads memory.
--
-- Games, and how the character bytes were found (black-box, in BeamRacer, with the cartridges named; see
-- docs/site/lua/examples.md): for each game, fights were started with different characters (1-player and 2-player modes,
-- picked by moving the cursor with joypad.set), work RAM was dumped in each fight, and the byte whose value followed the
-- character named in the game's own health bar was kept. "seen" lists the characters whose number was read in a fight
-- with that name on screen; the others follow the same numbering in a sibling game (marked) or are not in the table.
--
--   Super NES  Street Fighter II (USA)                P1 $7E0CD1, P2 $7E0ED1   seen: Ryu, Honda, Blanka, Guile (P1),
--                                                                               Ryu, Blanka, Ken, Dhalsim (P2)
--              Street Fighter II Turbo (USA) Rev 1    P1 $7E05D1, P2 $7E07D1   seen: all twelve as P1; P2 Zangief only
--              Super Street Fighter II (USA) Rev 1    P1 $7E05D1, P2 $7E0811   seen: 12 of 16 (not Ken, Dhalsim, Sagat,
--                                                                               Balrog; numbered as in Turbo)
--              Mortal Kombat (USA) Rev 1               P1 $7E0026, P2 $7E0028   seen: all but Liu Kang
--              Mortal Kombat II (USA) Rev 1            P1 $7E3332, P2 $7E3334   seen: 7 of 12 (Liu Kang, Kung Lao, Cage,
--                                                                               Baraka, Shang Tsung, Sub-Zero, Jax)
--              Mortal Kombat 3 (USA)                   P1 $7E39AC, P2 $7E39AE   seen: 12 of 15 (not Sub-Zero, Nightwolf,
--                                                                               Smoke)
--              Ultimate Mortal Kombat 3 (USA)          P1 $7E52C8, P2 $7E52CA   seen: 13 of 23 (the top two rows of the
--                                                                               select screen); the rest numbered as in
--                                                                               Mega Drive MK3 where it has them
--              Killer Instinct (USA) Rev 1             P1 $7E024E, P2 $7E0252   seen: all ten
--   Mega Drive Street Fighter II' Special Champion     P1 $FF81DB, P2 $FF845B   seen: 9 of 12 as P1, 4 as P2 (not
--              Edition (USA)                                                    Zangief, Sagat, Vega; numbered as Turbo)
--              Mortal Kombat (World)                   P1 $FFABCD, P2 $FFABCF   seen: all seven
--              Mortal Kombat II (World)                P1 $FFAB87, P2 $FFAB89   seen: 10 of 12 (Liu Kang and Baraka as
--                                                                               on the Super NES)
--              Mortal Kombat 3 (USA)                   P1 $FF9F19, P2 $FF9F1B   seen: 10 (not Nightwolf, Sheeva, Shang
--                                                                               Tsung, Liu Kang, Smoke)
--
-- The move lists are ours, written from the games' well-known special moves; they were not each tried in the games
-- (unverified). Directions are for a character facing right (swap F and B when facing left): F forward, B back, U up,
-- D down, DF down-forward and so on; QCF = D, DF, F; QCB = D, DB, B; "charge B" = hold back about two seconds. Street
-- Fighter: P = any punch, K = any kick. Mortal Kombat: HP / LP high / low punch, HK / LK high / low kick, BL block.

local BAR = 200                 -- the least bar width (output pixels) to ask for on each side
local TEXT = 2                  -- largest text size, output pixels per font pixel (smaller by itself, down to 1, when
                                -- a line would not fit the bar)

-- ------------------------------------------------------------------ move lists (level: 1 = from the first game of a
-- series, 2 = from the second, 3 = from the third: a move is listed only in games of its level or later)

local SF = {
  Ryu = { {"Fireball", "QCF + P"}, {"Dragon Punch", "F, D, DF + P"}, {"Hurricane Kick", "QCB + K"} },
  Ken = { {"Fireball", "QCF + P"}, {"Dragon Punch", "F, D, DF + P"}, {"Hurricane Kick", "QCB + K"} },
  ["E.Honda"] = { {"Hundred Hand Slap", "tap P quickly"}, {"Sumo Headbutt", "charge B, F + P"},
                  {"Sumo Splash", "charge D, U + K", 2} },
  Blanka = { {"Electricity", "tap P quickly"}, {"Rolling Attack", "charge B, F + P"},
             {"Vertical Roll", "charge D, U + K", 2} },
  Guile = { {"Sonic Boom", "charge B, F + P"}, {"Flash Kick", "charge D, U + K"} },
  ["Chun-Li"] = { {"Lightning Legs", "tap K quickly"}, {"Spinning Bird Kick", "charge D, U + K"},
                  {"Fireball", "B, DB, D, DF, F + P", 2} },
  Zangief = { {"Spinning Piledriver", "full circle + P, close"}, {"Spinning Clothesline", "all three P"},
              {"Low Clothesline", "all three K", 2} },
  Dhalsim = { {"Yoga Fire", "QCF + P"}, {"Yoga Flame", "F, DF, D, DB, B + P"},
              {"Teleport", "F, D, DF + three P or three K", 2} },
  Balrog = { {"Dash Punch", "charge B, F + P"}, {"Dash Low", "charge B, F + K"},
             {"Turn Punch", "hold three P, let go"} },
  Vega = { {"Rolling Claw", "charge B, F + P"}, {"Wall Dive", "charge D, U + K"},
           {"Backflip", "three P"} },
  Sagat = { {"Tiger Shot", "QCF + P (high)"}, {"Low Tiger Shot", "QCF + K"},
            {"Tiger Uppercut", "F, D, DF + P"}, {"Tiger Knee", "D, DF, F, UF + K"} },
  ["M.Bison"] = { {"Psycho Crusher", "charge B, F + P"}, {"Scissor Kick", "charge B, F + K"},
                  {"Head Stomp", "charge D, U + K"} },
  Cammy = { {"Spiral Arrow", "QCF + K"}, {"Cannon Spike", "F, D, DF + K"} },
  ["Fei Long"] = { {"Rekka Punch", "QCF + P, up to 3 times"}, {"Flame Kick", "B, D, DB + K"} },
  ["Dee Jay"] = { {"Air Slasher", "charge B, F + P"}, {"Rolling Sobat", "charge B, F + K"},
                  {"Machine Gun Upper", "charge D, U + P"} },
  ["T.Hawk"] = { {"Mexican Typhoon", "full circle + P, close"}, {"Tomahawk Buster", "F, D, DF + P"},
                 {"Condor Dive", "in the air, three P"} },
}

local MK = {
  ["Johnny Cage"] = { {"Green Bolt", "B, F + LP"}, {"Shadow Kick", "B, F + LK"}, {"Split Punch", "BL + LP"},
                      {"Shadow Uppercut", "B, D, B + HP", 2} },
  Kano = { {"Knife Throw", "hold BL, B, F"} },
  Raiden = { {"Lightning", "D, F + LP"}, {"Teleport", "D, U"}, {"Torpedo", "B, B, F"} },
  ["Liu Kang"] = { {"Fireball", "F, F + HP"}, {"Flying Kick", "F, F + HK"},
                   {"Low Fireball", "F, F + LP", 2}, {"Bicycle Kick", "hold LK 4 s, let go", 2} },
  Scorpion = { {"Spear", "B, B + LP"}, {"Teleport Punch", "D, B + HP"} },
  ["Sub-Zero"] = { {"Ice Freeze", "D, DF, F + LP"}, {"Slide", "B + LP + LK + BL"},
                   {"Ice Puddle", "D, B + LK", 2} },
  Sonya = { {"Energy Rings", "B, B + LP"}, {"Leg Grab", "D + LP + BL"}, {"Square Wave", "F, B + HP"} },
  ["Kung Lao"] = { {"Hat Throw", "B, F + LP"}, {"Teleport", "D, U"}, {"Spin", "U, U + LK, tap LK"} },
  Reptile = { {"Acid Spit", "F, F + HP"}, {"Force Ball", "B, B + HP + LP"}, {"Slide", "B + LP + LK + BL"} },
  ["Shang Tsung"] = { {"Fireball", "B, B + HP"}, {"Two Fireballs", "B, B, F + HP"},
                      {"Three Fireballs", "B, B, F, F + HP"} },
  Kitana = { {"Fan Throw", "F, F + HP + LP"}, {"Fan Lift", "B, B, B + HP"} },
  Jax = { {"Gotcha Grab", "F, F + LP"}, {"Ground Smash", "hold LK 3 s, let go"}, {"Back Breaker", "BL in the air, close"} },
  Mileena = { {"Sai Throw", "hold HP 2 s, let go"}, {"Teleport Kick", "F, F + LK"}, {"Roll", "B, B, D + HK"} },
  Baraka = { {"Blade Spark", "D, B + HP"}, {"Blade Fury", "B, B, B + LP"} },
  Sindel = { {"Fireball", "F, F + LP"}, {"Scream", "F, F, F + HP"}, {"Levitate", "B, B, F + HK"} },
  Stryker = { {"High Grenade", "D, B + HP"}, {"Low Grenade", "D, B + LP"}, {"Baton Trip", "F, B + LP"} },
  Nightwolf = { {"Arrow", "D, B + LP"}, {"Hatchet Uppercut", "D, F + HP"}, {"Shoulder Charge", "F, F + LK"} },
  Sektor = { {"Missile", "F, F + LP"}, {"Homing Missile", "F, D, B + HP"}, {"Teleport Uppercut", "F, F + LK"} },
  Cyrax = { {"Net", "B, B + LK"}, {"Near Bomb", "hold LK, B, B + HK"}, {"Far Bomb", "hold LK, F, F + HK"} },
  Kabal = { {"Fireball", "B, B + HP"}, {"Spin", "B, F + LK"} },
  Sheeva = { {"Fireball", "D, F + HP"}, {"Ground Stomp", "B, D, B + HK"}, {"Teleport Stomp", "D, U"} },
  Jade = { {"Boomerang", "B, F + LP"}, {"Shadow Kick", "D, F + LK"} },
  Noob = { {"Shadow Ball", "D, F + LP"}, {"Teleport Throw", "D, U"} },
  Rain = { {"Orb", "D, F + HP"}, {"Lightning", "B, B + HP"}, {"Roundhouse", "B + HK"} },
}
MK["Sub-Zero (classic)"] = { {"Ice Freeze", "D, F + LP"}, {"Slide", "B + LP + LK + BL"}, {"Ice Puddle", "D, B + LK"} }

local KI = {
  Jago = { {"Endokuken", "QCF + P"}, {"Tiger Fury", "F, D, DF + P"}, {"Wind Kick", "QCF + K"} },
  Combo = { {"Roll", "QCB + K"}, {"Wind Kick", "charge B, F + K"}, {"Tiger Uppercut", "charge B, F + P"} },
  Spinal = { {"Power Devour", "QCB + P"}, {"Searing Skull", "QCF + P"}, {"Teleport", "B, D, DB + P"} },
  ["Chief Thunder"] = { {"Triplax", "QCF + P"}, {"Sammamish", "F, D, DF + P"}, {"Phoenix", "QCB + K in the air"} },
  Glacius = { {"Liquidize", "QCB + K"}, {"Arctic Blast", "QCB + P"}, {"Cold Shoulder", "QCF + P"} },
  Fulgore = { {"Laser Storm", "QCF + P"}, {"Eye Laser", "F, D, DF + K"}, {"Plasma Port", "F, D, DF + P"} },
  Cinder = { {"Fireflash", "QCF + P"}, {"Inferno", "F, D, DF + P"}, {"Heat Sink", "QCB + P"} },
  Sabrewulf = { {"Rolling Slash", "charge B, F + P"}, {"Bat Spin", "charge B, F + K"} },
  Orchid = { {"Ichi Ni San", "QCF + P"}, {"Flik Flak", "QCB + K"}, {"Air Buster", "F, D, DF + K"} },
  Riptor = { {"Flame Breath", "QCF + P"}, {"Tail Flip", "QCB + K"}, {"Running Slash", "charge B, F + K"} },
}

-- ------------------------------------------------------------------ rosters: the game's character numbers

local SF_ROSTER = { [0] = "Ryu", "E.Honda", "Blanka", "Guile", "Ken", "Chun-Li", "Zangief", "Dhalsim",
                    "M.Bison", "Sagat", "Balrog", "Vega", "Cammy", "T.Hawk", "Fei Long", "Dee Jay" }
local MK1_ROSTER = { [0] = "Johnny Cage", "Kano", "Raiden", "Liu Kang", "Scorpion", "Sub-Zero", "Sonya" }
local MK2_ROSTER = { [0] = "Kung Lao", "Liu Kang", "Johnny Cage", "Baraka", "Kitana", "Mileena", "Shang Tsung", "Raiden",
                     "Sub-Zero", "Reptile", "Scorpion", "Jax" }
-- Super NES MK3 numbers its fighters differently from the Mega Drive game and from UMK3
local MK3S_ROSTER = { [0] = "Shang Tsung", "Sindel", "Jax", "Kano", "Liu Kang", "Sonya", "Stryker",
                      [9] = "Cyrax", [10] = "Sektor", [12] = "Sheeva", [13] = "Kung Lao", [14] = "Kabal" }
local MK3_ROSTER = { [0] = "Kano", "Sonya", "Jax", "Nightwolf", "Sub-Zero", "Stryker", "Sindel", "Sektor", "Cyrax",
                     "Kung Lao", "Kabal" }
local UMK3_ROSTER = { [0] = "Kano", "Sonya", "Jax", "Nightwolf", "Sub-Zero", "Stryker", "Sindel", "Sektor", "Cyrax",
                      "Kung Lao", "Kabal", [16] = "Jade", [17] = "Mileena", [19] = "Reptile",
                      [21] = "Sub-Zero (classic)", [23] = "Noob", [24] = "Rain" }
local KI_ROSTER = { [0] = "Jago", "Combo", "Spinal", "Chief Thunder", "Glacius", "Fulgore", "Cinder", "Sabrewulf",
                    "Orchid", "Riptor" }

-- title: the cartridge header's name (Super NES $00FFC0, 21 bytes; Mega Drive $000150, overseas name), trimmed;
-- find: a part of it instead (the Mega Drive SF II' header has a byte outside ASCII in the name)
local GAMES = {
  { title = "Street Fighter 2", name = "Street Fighter II", dom = "WRAM", p1 = 0x0CD1, p2 = 0x0ED1, roster = SF_ROSTER, max = 7, moves = SF, level = 1 },
  { title = "Street Fighter2 Turbo", name = "Street Fighter II Turbo", dom = "WRAM", p1 = 0x05D1, p2 = 0x07D1, roster = SF_ROSTER, max = 11, moves = SF, level = 2 },
  { title = "Super Street Fighter2", name = "Super Street Fighter II", dom = "WRAM", p1 = 0x05D1, p2 = 0x0811, roster = SF_ROSTER, max = 15, moves = SF, level = 3 },
  { title = "MORTAL KOMBAT", sys = "SNES", name = "Mortal Kombat", dom = "WRAM", p1 = 0x0026, p2 = 0x0028, roster = MK1_ROSTER, max = 6, moves = MK, level = 1 },
  { title = "MORTAL KOMBAT II", sys = "SNES", name = "Mortal Kombat II", dom = "WRAM", p1 = 0x3332, p2 = 0x3334, roster = MK2_ROSTER, max = 11, moves = MK, level = 2 },
  { title = "MORTAL KOMBAT 3 R2.1", name = "Mortal Kombat 3", dom = "WRAM", p1 = 0x39AC, p2 = 0x39AE, roster = MK3S_ROSTER, max = 14, moves = MK, level = 3 },
  { title = "ULTIMATE KOMBAT 3", name = "Ultimate Mortal Kombat 3", dom = "WRAM", p1 = 0x52C8, p2 = 0x52CA, roster = UMK3_ROSTER, max = 24, moves = MK, level = 3 },
  { title = "KILLER INSTINCT", name = "Killer Instinct", dom = "WRAM", p1 = 0x024E, p2 = 0x0252, roster = KI_ROSTER, max = 9, moves = KI, level = 1 },
  { find = "SPECIAL CHAMPION EDITION", sys = "GEN", name = "Street Fighter II' Special Champion Edition", dom = "RAM", p1 = 0x81DB, p2 = 0x845B, roster = SF_ROSTER, max = 11, moves = SF, level = 2 },
  { title = "MORTAL KOMBAT", sys = "GEN", name = "Mortal Kombat", dom = "RAM", p1 = 0xABCD, p2 = 0xABCF, roster = MK1_ROSTER, max = 6, moves = MK, level = 1 },
  { title = "MORTAL KOMBAT II", sys = "GEN", name = "Mortal Kombat II", dom = "RAM", p1 = 0xAB87, p2 = 0xAB89, roster = MK2_ROSTER, max = 11, moves = MK, level = 2 },
  { title = "MORTAL KOMBAT 3", sys = "GEN", name = "Mortal Kombat 3", dom = "RAM", p1 = 0x9F19, p2 = 0x9F1B, roster = MK3_ROSTER, max = 24, moves = MK, level = 3 },
}

-- ------------------------------------------------------------------ which game is this?

local function headerTitle()
  local sys = emu.getsystemid()
  local at, len
  if sys == "SNES" then at, len = 0xFFC0, 21
  elseif sys == "GEN" then at, len = 0x150, 48
  else return sys, nil end
  local t = {}
  for i = 0, len - 1 do
    local b = memory.read_u8(at + i, "System Bus")
    t[#t + 1] = (b >= 32 and b < 127) and string.char(b) or "?"
  end
  return sys, (table.concat(t):gsub("%s+$", ""))
end

local sys, title = headerTitle()
local game
for _, g in ipairs(GAMES) do
  local hit = title and (g.title == title or (g.find and title:find(g.find, 1, true)))
  if hit and (g.sys == nil or g.sys == sys) then game = g break end
end
if not game then
  print("fighting-moves.lua: not a supported game (" .. sys .. (title and (" \"" .. title .. "\"") or "") .. "); nothing to do here.")
  print("Supported: Street Fighter II, II Turbo and Super SF II, Mortal Kombat 1-3, UMK3 and Killer Instinct on the Super NES;")
  print("SF II' Special Champion Edition and Mortal Kombat 1-3 on the Mega Drive.")
  return
end
print("fighting-moves.lua: " .. game.name .. " (" .. sys .. ")")

-- ------------------------------------------------------------------ drawing

local function character(addr)
  local id = memory.read_u8(addr, game.dom)
  if id > game.max then return id, nil end
  return id, game.roster[id]
end

local function movesOf(name)
  local list = {}
  for _, m in ipairs(game.moves[name] or {}) do
    if (m[3] or 1) <= game.level then list[#list + 1] = m end
  end
  return list
end

-- lines of a panel: {text, colour}
local function panelLines(player, id, name)
  local lines = { { player .. ": " .. (name or ("character " .. id)), "yellow" } }
  if not name then
    lines[#lines + 1] = { "(not in the table)", "gray" }
    return lines
  end
  local list = movesOf(name)
  if #list == 0 then lines[#lines + 1] = { "(no moves listed)", "gray" } end
  for _, m in ipairs(list) do
    lines[#lines + 1] = { m[1], "white" }
    lines[#lines + 1] = { "  " .. m[2], "cyan" }
  end
  return lines
end

local LEGENDS = {
  [SF] = { "F fwd, B back", "U up, D down", "QCF: D, DF, F", "QCB: D, DB, B", "P punch, K kick", "charge: hold 2 s" },
  [MK] = { "F fwd, B back", "U up, D down", "HP / LP: punches", "HK / LK: kicks", "BL: block" },
  [KI] = { "F fwd, B back", "U up, D down", "QCF: D, DF, F", "QCB: D, DB, B", "P punch, K kick", "charge: hold 2 s" },
}
local LEGEND = LEGENDS[game.moves]

local function drawPanel(m, lines)
  local w, h = m:size()
  local longest = 0
  for _, l in ipairs(lines) do longest = math.max(longest, #l[1]) end
  for _, l in ipairs(LEGEND) do longest = math.max(longest, #l) end
  -- the largest size up to TEXT (in quarter steps, at least 1) at which the longest line fits
  local size = math.max(1, math.min(TEXT, math.floor((w - 16) / (longest * 6) * 4) / 4))
  local lh = 9 * size
  m:box(0, 0, w - 1, h - 1, "#000000C0", "clear")
  local y = 8
  for i, l in ipairs(lines) do
    m:text(8, y, l[1], l[2], "clear", size)
    y = y + lh + ((i == 1) and math.floor(lh / 2) or 0)
  end
  y = h - 8 - #LEGEND * lh
  for _, l in ipairs(LEGEND) do m:text(8, y, l, "gray", "clear", size); y = y + lh end
end

gui.reserve("left", BAR)
gui.reserve("right", BAR)
local left, right = gui.margin("left"), gui.margin("right")

while true do
  local id1, n1 = character(game.p1)
  local id2, n2 = character(game.p2)
  if left:width() >= 80 and right:width() >= 80 then
    drawPanel(left, panelLines("P1", id1, n1))
    drawPanel(right, panelLines("P2", id2, n2))
  else
    -- no room beside the picture (a TV or handheld frame, or a narrow window): the names only
    gui.hud("tl", "P1: " .. (n1 or ("#" .. id1)), "yellow")
    gui.hud("tr", "P2: " .. (n2 or ("#" .. id2)), "yellow")
  end
  emu.frameadvance()
end
