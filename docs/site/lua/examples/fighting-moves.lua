-- fighting-moves.lua: move lists for both players of a fighting game, in the bars beside the game picture, and a practice
-- tool that performs a move when you click it.
--
-- Load it while a supported game runs (Super NES or Mega Drive). It finds the game by the title in the cartridge header,
-- reads which character each player has from work RAM, looks the characters up in the tables below and draws player 1's
-- moves in the bar to the left of the picture and player 2's in the bar to the right (gui.margin), in three sections:
-- Specials, Finishers (Mortal Kombat and Killer Instinct) and Other (throws, command moves, combos). A list too long for
-- the bar is split into pages: they turn by themselves every PAGE_SECONDS, and a click on the page line at the top turns
-- them at once. It asks the app for bars of at least BAR pixels on both sides (gui.reserve). With a TV or handheld frame
-- on, or a window too narrow for text, only the two names are shown, over the picture.
--
-- Click to run (mouse on the desktop apps, a tap on Android): a click on a move performs it for that player. The script
-- feeds the input frame by frame with joypad.set, with the left and right directions swapped when the character faces
-- left (read from the two players' positions where the game's are known). Where the game's "move came out" signal is
-- known (game.act below), the script first takes an in-memory save state; if the move does not come out it loads the
-- state and tries again with slower or faster input (TRY_GAPS), and shows the result under the list. Finishers are
-- meant for the FINISH HIM window; the script cannot see that window in these games, so they stay clickable and say so.
-- It is a practice tool: it refuses during netplay, in RetroAchievements hardcore mode and while a movie records or plays
-- (emu.inputblocked, movie.mode), and the app's own Lua input rules still apply.
--
-- Games, and how the character bytes were found (black-box, in BeamRacer, with the cartridges named; see
-- docs/site/lua/examples.md): fights were started with different characters (picked by moving the cursor with
-- joypad.set), work RAM was dumped in each fight, and the byte whose value followed the character named in the game's own
-- health bar was kept. "seen" lists the characters whose number was read in a fight with that name on screen; the others
-- follow the same numbering in a sibling game or are not in the table.
--
--   Super NES  Street Fighter II (USA)                P1 $7E0CD1, P2 $7E0ED1   seen: all eight as P1 (this version)
--              Street Fighter II Turbo (USA) Rev 1    P1 $7E05D1, P2 $7E07D1   seen: all twelve as P1; P2 Zangief only
--              Super Street Fighter II (USA) Rev 1    P1 $7E05D1, P2 $7E0811   seen: 12 of 16 (not Ken, Dhalsim, Sagat,
--                                                                               Balrog; numbered as in Turbo)
--              Mortal Kombat (USA) Rev 1               P1 $7E0026, P2 $7E0028   seen: all but Liu Kang
--              Mortal Kombat II (USA) Rev 1            P1 $7E3332, P2 $7E3334   seen: 7 of 12
--              Mortal Kombat 3 (USA)                   P1 $7E39AC, P2 $7E39AE   seen: 12 of 15 (not Sub-Zero, Nightwolf,
--                                                                               Smoke)
--              Ultimate Mortal Kombat 3 (USA)          P1 $7E52C8, P2 $7E52CA   seen: 13 (the top two rows of the select
--                                                                               screen); the rest numbered as in Mega
--                                                                               Drive MK3 where it has them
--              Killer Instinct (USA) Rev 1             P1 $7E024E, P2 $7E0252   seen: all ten
--   Mega Drive Street Fighter II' Special Champion     P1 $FF81DB, P2 $FF845B   seen: 9 of 12 as P1
--              Edition (USA)
--              Mortal Kombat (World)                   P1 $FFABCD, P2 $FFABCF   seen: all seven
--              Mortal Kombat II (World)                P1 $FFAB87, P2 $FFAB89   seen: 10 of 12
--              Mortal Kombat 3 (USA)                   P1 $FF9F19, P2 $FF9F1B   seen: 10
--
-- Street Fighter II (Super NES): the player's state byte (P1 $7E0C03, P2 $7E0E03) is $0C while a special move runs ($00
-- standing, $02 crouching, $0A a normal attack, $0E hit), and the X position is the word at P1 $7E0C07, P2 $7E0E07; both
-- found by comparing RAM between a fireball and a jab from the same save state. Every special move marked "seen" below
-- was performed with the script's own input from a save state and its state byte read $0C (see examples.md for the
-- counts). In the other games no "came out" signal was found, so moves are sent once and not checked.
--
-- The move lists are ours, written in short form from the games' well-known moves. A move is marked seen (a green dot)
-- only where the script performed it in that game and the game's signal confirmed it; every other entry is unverified,
-- and the finishers' inputs in particular were not tried. Directions are for a character facing right: F forward,
-- B back, U up, D down, DF down-forward and so on; QCF = D, DF, F; QCB = D, DB, B; HCF = B, DB, D, DF, F; HCB the other
-- way; DP = F, D, DF; 360 = a full circle; "charge B" = hold back about a second. Street Fighter and Killer Instinct:
-- LP MP HP light / medium / heavy punch, LK MK HK kicks, P any punch (the script uses LP), 3P all three. Mortal Kombat:
-- HP / LP high / low punch, HK / LK kicks, BL block, RUN run. Distances: close, sweep (a leg sweep away), far (more
-- than a jump away), any.

local BAR = 220                 -- the least bar width (output pixels) to ask for on each side
local TEXT = 17                 -- largest text size, output pixels per em of the smooth font
local MIN_TEXT = 10             -- smallest; below it the list is paged instead
local PAGE_SECONDS = 8          -- a page turns by itself after this many seconds
local TRY_GAPS = { 3, 2, 4, 5, 6 } -- frames per input step on each try (the first is the normal speed)
local CHARGE = 100              -- frames a charge is held (60 was too short for Super NES SF II)
local WATCH = 45                -- frames to wait for the move to come out after the last input

-- ------------------------------------------------------------------ move lists
-- {kind, name, input, lv = first game level, to = last game level, d = distance}
-- kind: S special, T throw, O other (command move, combo, breaker, super), and the finishers F fatality, P stage / pit,
-- B babality, R friendship, A animality, U brutality, M mercy. level: 1 = the series' first game here, 2 = the second,
-- 3 = the third (Super SF II, MK3 / UMK3).

local function S(n, i, o) o = o or {} o.k, o.n, o.i = "S", n, i return o end
local function T(n, i, o) o = o or {} o.k, o.n, o.i = "T", n, i o.d = o.d or "close" return o end
local function O(n, i, o) o = o or {} o.k, o.n, o.i = "O", n, i return o end
local function F(k, n, i, d, o) o = o or {} o.k, o.n, o.i, o.d = k, n, i, d return o end

local SF = {
  Ryu = { S("Fireball", "QCF + P"), S("Dragon Punch", "DP + P"), S("Hurricane Kick", "QCB + K"),
          S("Air Hurricane Kick", "jump, QCB + K", { lv = 2 }), S("Red Fireball", "HCF + P", { lv = 3 }),
          T("Shoulder Throw", "F + HP"), T("Somersault Throw", "F + HK") },
  Ken = { S("Fireball", "QCF + P"), S("Dragon Punch", "DP + P"), S("Hurricane Kick", "QCB + K"),
          S("Air Hurricane Kick", "jump, QCB + K", { lv = 2 }), S("Flaming Dragon Punch", "DP + HP", { lv = 3 }),
          T("Shoulder Throw", "F + HP"), T("Knee Bash", "F + MP"), T("Somersault Throw", "F + HK") },
  ["E.Honda"] = { S("Hundred Hand Slap", "tap LP"), S("Sumo Headbutt", "charge B, F + P"),
                  S("Sumo Splash", "charge D, U + K", { lv = 2 }), T("Bear Hug", "F + MP"), T("Belly Throw", "F + HP"),
                  T("Knee Kicks", "F + HK") },
  Blanka = { S("Electricity", "tap LP"), S("Rolling Attack", "charge B, F + P"),
             S("Vertical Roll", "charge D, U + K", { lv = 3 }), S("Backstep Roll", "charge B, F + K", { lv = 3 }),
             T("Bite", "F + HP"), T("Head Bite", "F + MP") },
  Guile = { S("Sonic Boom", "charge B, F + P"), S("Flash Kick", "charge D, U + K"),
            T("Judo Throw", "F + MP"), T("Suplex", "F + HP"), T("Air Throw", "jump, F + HP"),
            O("Spinning Back Knuckle", "F + HP", { d = "far" }) },
  ["Chun-Li"] = { S("Lightning Legs", "tap LK"), S("Spinning Bird Kick", "charge D, U + K"),
                  S("Fireball", "charge B, F + P", { lv = 2 }), S("Up Kicks", "charge DB, UF + K", { lv = 3 }),
                  T("Flip Throw", "F + HP"), T("Air Throw", "jump, F + HP"), O("Head Stomp", "jump, D + MK") },
  Zangief = { S("Spinning Piledriver", "360 + P", { d = "close" }), S("Spinning Clothesline", "tap 3P"),
              S("Low Clothesline", "3K", { lv = 2 }), S("Banishing Flat", "DP + P", { lv = 3 }),
              S("Atomic Suplex", "360 + K", { lv = 3, d = "close" }), T("Body Slam", "F + HP"), T("Head Butt", "F + MP"),
              T("Air Piledriver", "jump, F + HP") },
  Dhalsim = { S("Yoga Fire", "QCF + P"), S("Yoga Flame", "HCF + P"), S("Teleport", "DP + 3P", { lv = 2 }),
              T("Yoga Noogie", "F + HP"), T("Yoga Throw", "F + MP"), O("Drill Kick", "jump, D + HK") },
  Balrog = { S("Dash Straight", "charge B, F + P"), S("Dash Upper", "charge B, F + K"),
             S("Turn Punch", "hold 3P 2s, let go"), S("Buffalo Headbutt", "charge D, U + P", { lv = 3 }),
             T("Head Butts", "F + HP") },
  Vega = { S("Rolling Claw", "charge B, F + P"), S("Wall Dive", "charge D, U + K"), S("Backflip", "3P"),
           S("Sky High Claw", "charge D, U + P", { lv = 3 }), S("Scarlet Terror", "charge DB, F + K", { lv = 3 }),
           T("Suplex", "F + HP"), T("Air Throw", "jump, F + HP") },
  Sagat = { S("Tiger Shot", "QCF + P"), S("Low Tiger Shot", "QCF + K"), S("Tiger Uppercut", "DP + P"),
            S("Tiger Knee", "D, DF, F, UF + K"), T("Tiger Carry", "F + HP"), T("Tiger Grab", "F + MP") },
  ["M.Bison"] = { S("Psycho Crusher", "charge B, F + P"), S("Scissor Kick", "charge B, F + K"),
                  S("Head Stomp", "charge D, U + K"), S("Skull Diver", "charge D, U + K, P"),
                  T("Throw", "F + HP") },
  Cammy = { S("Spiral Arrow", "QCF + K"), S("Cannon Spike", "DP + K"), S("Spinning Knuckle", "HCB + P"),
            T("Frankensteiner", "F + HK"), T("Back Throw", "F + HP") },
  ["Fei Long"] = { S("Rekka Punch", "QCF + P, QCF + P, QCF + P"), S("Flame Kick", "B, D, DB + K"),
                   S("Chicken Wing", "B, D, DF + K"), T("Shoulder Throw", "F + HP"), T("Clinch", "F + MP") },
  ["Dee Jay"] = { S("Air Slasher", "charge B, F + P"), S("Double Rolling Sobat", "charge B, F + K"),
                  S("Machine Gun Upper", "charge D, U + P"), T("Throw", "F + HP") },
  ["T.Hawk"] = { S("Mexican Typhoon", "360 + P", { d = "close" }), S("Tomahawk Buster", "DP + P"),
                 S("Condor Dive", "jump, 3P"), T("Body Slam", "F + HP") },
}

-- Mortal Kombat: specials, then finishers (lv as above; to = the last level that has it)
local MK = {
  ["Johnny Cage"] = { S("Green Bolt", "B, F + LP"), S("Shadow Kick", "B, F + LK"), S("Split Punch", "BL + LP"),
    S("Shadow Uppercut", "B, D, B + HP", { lv = 2 }), T("Throw", "F + LP"),
    F("F", "Uppercut Decapitation", "F, F, F + HP", "close", { to = 1 }),
    F("F", "Torso Rip", "D, D, F, F + LP", "close", { lv = 2 }), F("F", "Triple Uppercut", "F, F, D, U", "close", { lv = 2 }),
    F("B", "Babality", "B, B, B + HK", "any", { lv = 2 }), F("R", "Friendship", "D, D, D, D + HK", "any", { lv = 2 }),
    F("P", "Pit", "D, D, D + HK", "close", { lv = 2 }) },
  Kano = { S("Knife Throw", "hold BL, B, F, let go"), S("Cannonball", "hold LK 3s, let go"),
    S("Air Throw", "jump, BL", { lv = 3 }), S("Choke", "F, F, D, B + LP", { lv = 3 }), T("Throw", "F + LP"),
    F("F", "Heart Rip", "B, D, F + LP", "close", { to = 1 }),
    F("F", "Skeleton Rip", "hold LP, F, D, D, F, let go", "close", { lv = 3 }),
    F("F", "Laser Eye", "LP, BL, BL, HK", "sweep", { lv = 3 }), F("A", "Animality", "hold HP, BL, BL, BL, let go", "close", { lv = 3 }),
    F("R", "Friendship", "LK, RUN, RUN, HK", "any", { lv = 3 }), F("B", "Babality", "F, F, D, D + LK", "any", { lv = 3 }) },
  Raiden = { S("Lightning", "D, F + LP"), S("Teleport", "D, U"), S("Torpedo", "B, B, F"),
    S("Electric Grab", "hold HP 4s, let go", { lv = 2 }), T("Throw", "F + LP"),
    F("F", "Electrocution", "F, B, B, B + HP", "close", { to = 1 }),
    F("F", "Explosion", "hold LK 10s, let go", "close", { lv = 2 }), F("F", "Uppercut", "hold BL, U, U, U, let go + HP", "close", { lv = 2 }),
    F("B", "Babality", "D, D, U + HK", "any", { lv = 2 }), F("R", "Friendship", "D, B, F + HK", "any", { lv = 2 }),
    F("P", "Pit", "hold BL, U, U, U, let go + HP", "close", { lv = 2 }) },
  ["Liu Kang"] = { S("Fireball", "F, F + HP"), S("Flying Kick", "F, F + HK"),
    S("Low Fireball", "F, F + LP", { lv = 2 }), S("Bicycle Kick", "hold LK 4s, let go", { lv = 2 }), T("Throw", "F + LP"),
    F("F", "Cartwheel Uppercut", "360", "close", { to = 1 }),
    F("F", "Dragon", "D, F, B, B + HK", "any", { lv = 2 }), F("F", "Cabinet", "360 + B", "any", { lv = 2 }),
    F("F", "Dragon Bite", "F, F, D, D + LK", "sweep", { lv = 3 }), F("A", "Animality", "D, D, U", "sweep", { lv = 3 }),
    F("B", "Babality", "D, D, F, B + LK", "any", { lv = 2 }), F("R", "Friendship", "F, B, B, B + LK", "any", { lv = 2 }),
    F("P", "Pit", "B, F, F + LK", "close", { lv = 2 }) },
  Scorpion = { S("Spear", "B, B + LP"), S("Teleport Punch", "D, B + HP"), S("Air Throw", "jump, BL", { lv = 2 }),
    S("Leg Takedown", "F, F + LK", { lv = 2 }), T("Throw", "F + LP"),
    F("F", "Toasty", "hold BL, U, U, let go", "sweep", { to = 2 }), F("F", "Slice", "hold HP, D, F, F, F, let go", "close", { lv = 2 }),
    F("B", "Babality", "D, B, B + HK", "any", { lv = 2 }), F("R", "Friendship", "B, B, D + HK", "any", { lv = 2 }),
    F("P", "Pit", "D, F, F + BL", "close", { lv = 2 }), F("A", "Animality", "F, U, U + HK", "close", { lv = 3 }) },
  ["Sub-Zero"] = { S("Ice Freeze", "QCF + LP"), S("Slide", "B + LP + LK + BL"), S("Ground Freeze", "D, B + LK", { lv = 2 }),
    S("Ice Clone", "D, B + LP", { lv = 3 }), T("Throw", "F + LP"),
    F("F", "Spine Rip", "F, D, F + HP", "close", { to = 1 }), F("F", "Deep Freeze", "F, F, D, HK", "close", { lv = 2 }),
    F("F", "Ice Shatter", "F, D, F, F + HP", "close", { lv = 2 }), F("B", "Babality", "D, B, B + HK", "any", { lv = 2 }),
    F("R", "Friendship", "B, B, D + HK", "any", { lv = 2 }), F("P", "Pit", "D, F, F + BL", "close", { lv = 2 }),
    F("A", "Animality", "F, U, U", "close", { lv = 3 }) },
  ["Sub-Zero (classic)"] = { S("Ice Freeze", "D, F + LP"), S("Slide", "B + LP + LK + BL"), S("Ice Puddle", "D, B + LK"),
    T("Throw", "F + LP"), F("F", "Spine Rip", "B, B, D, B + RUN", "close"), F("F", "Freeze Shatter", "D, D, D, F + HP", "close") },
  Sonya = { S("Energy Rings", "D, F + LP"), S("Leg Grab", "D + LP + BL"), S("Square Wave", "F, B + HP"),
    S("Bicycle Kick", "B, B, D + HK", { lv = 3 }), T("Throw", "F + LP"),
    F("F", "Kiss of Death", "F, F, B, B + BL", "any", { to = 1 }), F("F", "Crush Kiss", "B, F, D, D + RUN", "any", { lv = 3 }),
    F("F", "Fire Kiss", "hold BL + RUN, U, U, B, D, let go", "any", { lv = 3 }), F("A", "Animality", "hold LP, B, F, D, F, let go", "close", { lv = 3 }),
    F("R", "Friendship", "B, F, B, D + RUN", "any", { lv = 3 }), F("B", "Babality", "D, D, F + LK", "any", { lv = 3 }) },
  ["Kung Lao"] = { S("Hat Throw", "B, F + LP"), S("Teleport", "D, U"), S("Spin", "F, D, F + RUN"),
    S("Dive Kick", "jump, D + HK"), T("Throw", "F + LP"),
    F("F", "Hat Slice", "hold LP, F, F, F, let go", "far", { to = 2 }), F("F", "Hat Spin", "RUN, BL, RUN, BL, D", "close", { lv = 3 }),
    F("B", "Babality", "B, B, F, F + HK", "any", { lv = 2 }), F("R", "Friendship", "B, B, B, D + HK", "any", { lv = 2 }),
    F("P", "Pit", "F, F, F + HP", "close", { lv = 2 }), F("A", "Animality", "RUN, RUN, RUN, RUN, BL", "close", { lv = 3 }) },
  Reptile = { S("Acid Spit", "F, F + HP"), S("Force Ball", "B, B + HP + LP"), S("Slide", "B + LP + LK + BL"),
    S("Invisibility", "U, U, D + HP", { to = 2 }), T("Throw", "F + LP"),
    F("F", "Tongue", "B, B, D + LP", "far", { to = 2 }), F("F", "Invisible Slice", "F, F, D + BL", "close", { to = 2 }),
    F("B", "Babality", "D, B, B + LK", "any", { lv = 2 }), F("R", "Friendship", "B, B, D + LK", "any", { lv = 2 }),
    F("P", "Pit", "D, F, F + BL", "close", { lv = 2 }), F("A", "Animality", "D, D, D, U + HK", "close", { lv = 3 }) },
  ["Shang Tsung"] = { S("Fireball", "B, B + HP"), S("Two Fireballs", "B, B, F + HP"), S("Three Fireballs", "B, B, F, F + HP"),
    T("Throw", "F + LP"), F("F", "Soul Steal", "hold HP, F, B, F, let go", "close", { to = 2 }),
    F("F", "Kintaro", "hold LP 30s, let go", "close", { lv = 2 }), F("B", "Babality", "B, F, D + HK", "any", { lv = 2 }),
    F("R", "Friendship", "LK, RUN, RUN, D", "any", { lv = 2 }), F("P", "Pit", "hold BL, D, D, U, D, let go", "close", { lv = 2 }) },
  Kitana = { S("Fan Throw", "F, F + HP + LP"), S("Fan Lift", "B, B, B + HP"), S("Square Wave", "F, D, B + HP"),
    T("Throw", "F + LP"), F("F", "Fan Decapitation", "BL, BL, BL + HK", "close"), F("F", "Kiss of Death", "hold LK, F, F, D, F, let go", "close"),
    F("B", "Babality", "D, D, D + LK", "any"), F("R", "Friendship", "D, D, D, U + LK", "any"), F("P", "Pit", "F, D, F + HK", "close") },
  Jax = { S("Gotcha Grab", "F, F + LP"), S("Ground Smash", "hold LK 3s, let go"), S("Energy Wave", "QCB + HK"),
    S("Back Breaker", "jump, BL", { d = "close" }), T("Throw", "F + LP"),
    F("F", "Arm Rip", "hold BL, U, D, F, U, let go", "close"), F("F", "Head Smash", "hold LP, F, F, F, let go", "close"),
    F("B", "Babality", "D, D, D + LK", "any"), F("R", "Friendship", "D, D, U, U + LK", "any"), F("P", "Pit", "D, F, D + LP", "close") },
  Mileena = { S("Sai Throw", "hold HP 2s, let go"), S("Teleport Kick", "F, F + LK"), S("Roll", "B, B, D + HK"),
    T("Throw", "F + LP"), F("F", "Gulp", "F, B, F + LP", "close"), F("F", "Sai Stab", "hold HP 2s, let go", "close"),
    F("B", "Babality", "D, D, D + HK", "any"), F("R", "Friendship", "D, D, D, U + HK", "any"), F("P", "Pit", "F, D, F + LK", "close") },
  Baraka = { S("Blade Spark", "D, B + HP"), S("Blade Fury", "B, B, B + LP"), S("Double Kick", "close, HK, HK"),
    T("Throw", "F + LP"), F("F", "Decapitation", "B, B, B, B + HP", "close"), F("F", "Blade Lift", "B, F, D, F + LP", "close"),
    F("B", "Babality", "F, F, F + HK", "any"), F("R", "Friendship", "U, F, F + HK", "any"), F("P", "Pit", "F, F, D + LK", "close") },
  Sindel = { S("Fireball", "F, F + LP"), S("Scream", "F, F, F + HP"), S("Levitate", "B, B, F + HK"),
    T("Throw", "F + LP"), F("F", "Hair Spin", "RUN, RUN, BL, RUN, BL", "close"), F("F", "Scream", "RUN, BL, BL, RUN + BL", "close"),
    F("A", "Animality", "F, F, U + HP", "close"), F("R", "Friendship", "RUN, RUN, RUN, RUN, RUN, U", "any"),
    F("B", "Babality", "RUN, RUN, RUN, U", "any") },
  Stryker = { S("High Grenade", "D, B + HP"), S("Low Grenade", "D, B + LP"), S("Baton Trip", "F, B + LP"),
    S("Baton Toss", "F, F + HK"), T("Throw", "F + LP"),
    F("F", "Time Bomb", "D, F, D, F + BL", "close"), F("F", "Shoot", "F, F, F + LK", "far"),
    F("A", "Animality", "RUN, RUN, RUN, BL", "close"), F("R", "Friendship", "LP, RUN, RUN, LP", "any"),
    F("B", "Babality", "D, F, F, B + HP", "any") },
  Nightwolf = { S("Arrow", "D, B + LP"), S("Hatchet Uppercut", "D, F + HP"), S("Shoulder Charge", "F, F + LK"),
    S("Reflect", "B, B, B + HK"), T("Throw", "F + LP"),
    F("F", "Lightning", "U, U, B, F + BL", "close"), F("F", "Hatchet", "B, B, D + HP", "far"),
    F("A", "Animality", "F, F, D, D", "close"), F("R", "Friendship", "RUN, RUN, RUN, D", "any"),
    F("B", "Babality", "F, B, F, B + LP", "any") },
  Sektor = { S("Missile", "F, F + LP"), S("Homing Missile", "F, D, B + HP"), S("Teleport Uppercut", "F, F + LK"),
    T("Throw", "F + LP"), F("F", "Compactor", "LP, RUN, RUN, BL", "sweep"), F("F", "Flame", "F, F, F, B + BL", "far"),
    F("A", "Animality", "F, F, D, U", "close"), F("R", "Friendship", "RUN, RUN, RUN, RUN, D", "any"),
    F("B", "Babality", "B, D, D, D + HK", "any") },
  Cyrax = { S("Net", "B, B + LK"), S("Near Bomb", "hold LK, B, B + HK, let go"), S("Far Bomb", "hold LK, F, F + HK, let go"),
    S("Teleport", "F, D + BL"), T("Throw", "F + LP"),
    F("F", "Self Destruct", "D, D, U, D + HP", "close"), F("F", "Helicopter", "D, D, F, U + RUN", "far"),
    F("A", "Animality", "U, U, D, D", "close"), F("R", "Friendship", "RUN, RUN, RUN, U", "any"),
    F("B", "Babality", "F, F, B + HP", "any") },
  Kabal = { S("Fireball", "B, B + HP"), S("Spin", "B, F + LK"), S("Ground Saw", "B, B, B + RUN"),
    T("Throw", "F + LP"), F("F", "Inflate", "D, D, B, F + BL", "close"), F("F", "Scare", "RUN, BL, BL, BL + HK", "close"),
    F("A", "Animality", "hold HP, F, F, D, F, let go", "close"), F("R", "Friendship", "RUN, LK, RUN, RUN, U", "any"),
    F("B", "Babality", "RUN, RUN, LK", "any") },
  Sheeva = { S("Fireball", "D, F + HP"), S("Ground Stomp", "B, D, B + HK"), S("Teleport Stomp", "D, U"),
    T("Throw", "F + LP"), F("F", "Skin Rip", "F, D, D, F + LP", "close"), F("F", "Ground Pound", "hold HK, F, F, let go", "close"),
    F("A", "Animality", "RUN, BL, BL, BL, BL", "close"), F("R", "Friendship", "F, F, D, F + HP", "any"),
    F("B", "Babality", "D, D, D, B + HK", "any") },
  Jade = { S("Boomerang", "B, F + LP"), S("Shadow Kick", "D, F + LK"), S("Flash", "B, F + HK"),
    T("Throw", "F + LP"), F("F", "Staff Impale", "RUN, RUN, RUN, BL, RUN", "close"), F("F", "Head Kick", "U, U, D, F + HP", "close"),
    F("R", "Friendship", "B, D, B, B + HK", "any"), F("B", "Babality", "D, D, F, D + HK", "any") },
  Noob = { S("Shadow Ball", "D, F + LP"), S("Teleport Throw", "D, U"), T("Throw", "F + LP"),
    F("F", "Fatality", "D, D, F + HK", "close") },
  Rain = { S("Orb", "D, F + HP"), S("Lightning", "B, B + HP"), S("Roundhouse", "B + HK"), T("Throw", "F + LP"),
    F("F", "Lightning Strike", "D, D, B, F + HK", "close") },
  Smoke = { S("Harpoon", "B, B + LP"), S("Teleport Uppercut", "F, F + LK"), S("Invisibility", "U, U + RUN"),
    T("Throw", "F + LP"), F("F", "Bomb", "U, U, F, D", "far"), F("A", "Animality", "D, F, F + BL", "close"),
    F("R", "Friendship", "RUN, RUN, RUN + HK", "any"), F("B", "Babality", "D, D, B, B + HK", "any") },
  ["Shao Kahn"] = { S("Fireball", "B, B, F + HP"), S("Hammer", "B, F + HP"), S("Shoulder Charge", "F, F + LK"), T("Throw", "F + LP") },
  Kintaro = { S("Fireball", "D, F + HP"), S("Stomp", "B, D, B + HK"), S("Teleport Stomp", "D, U"), T("Throw", "F + LP") },
  Goro = { S("Fireball", "B, B + HP"), S("Stomp", "D, U"), T("Throw", "F + LP") },
}
-- the generic finishers every character has in MK3 / UMK3: Mercy in the third round (hold RUN, D, D, D, let go, far)
local MK_ALL = { F("M", "Mercy", "hold RUN, D, D, D, let go", "far", { lv = 3 }) }

local KI = {
  Jago = { S("Endokuken", "QCF + P"), S("Tiger Fury", "DP + P"), S("Wind Kick", "QCF + K"), S("Laser Sword", "QCB + P"),
    O("Combo Breaker", "DP + P (while hit in a combo)"), F("F", "No Mercy", "B, F, B + MK", "sweep") },
  Combo = { S("Roll", "QCB + K"), S("Wind Kick", "charge B, F + K"), S("Tiger Uppercut", "charge B, F + P"),
    O("Combo Breaker", "QCB + K (while hit in a combo)"), F("F", "No Mercy", "F, F, B, B + LK", "close") },
  Spinal = { S("Power Devour", "QCB + P"), S("Searing Skull", "QCF + P"), S("Teleport", "B, D, DB + P"),
    O("Combo Breaker", "QCF + K (while hit in a combo)"), F("F", "No Mercy", "B, B, B + LK", "sweep") },
  ["Chief Thunder"] = { S("Triplax", "QCF + P"), S("Sammamish", "DP + P"), S("Phoenix", "jump, QCB + K"),
    O("Combo Breaker", "DP + P (while hit in a combo)"), F("F", "No Mercy", "F, B, F + HP", "close") },
  Glacius = { S("Liquidize", "QCB + K"), S("Arctic Blast", "QCB + P"), S("Cold Shoulder", "QCF + P"),
    O("Combo Breaker", "QCB + K (while hit in a combo)"), F("F", "No Mercy", "F, F, B + LP", "close") },
  Fulgore = { S("Laser Storm", "QCF + P"), S("Eye Laser", "DP + K"), S("Plasma Port", "DP + P"),
    O("Combo Breaker", "DP + P (while hit in a combo)"), F("F", "No Mercy", "B, B, B + LP", "close") },
  Cinder = { S("Fireflash", "QCF + P"), S("Inferno", "DP + P"), S("Heat Sink", "QCB + P"),
    O("Combo Breaker", "DP + P (while hit in a combo)"), F("F", "No Mercy", "F, F, F + LP", "sweep") },
  Sabrewulf = { S("Rolling Slash", "charge B, F + P"), S("Bat Spin", "charge B, F + K"), S("Howl", "B + 3P"),
    O("Combo Breaker", "charge B, F + K (while hit in a combo)"), F("F", "No Mercy", "B, B, F + MK", "close") },
  Orchid = { S("Ichi Ni San", "QCF + P"), S("Flik Flak", "QCB + K"), S("Air Buster", "DP + K"),
    O("Combo Breaker", "QCB + K (while hit in a combo)"), F("F", "No Mercy", "F, F, B + MP", "close") },
  Riptor = { S("Flame Breath", "QCF + P"), S("Tail Flip", "QCB + K"), S("Running Slash", "charge B, F + K"),
    O("Combo Breaker", "QCB + K (while hit in a combo)"), F("F", "No Mercy", "F, F, B + LP", "sweep") },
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

-- buttons: the game's default controls (the Super NES SF II mapping was checked with the moves below; the others are the
-- manuals' defaults as commonly listed, unverified)
local SNES6 = { LP = "Y", MP = "X", HP = "L", LK = "B", MK = "A", HK = "R" }
local SNESMK = { HP = "Y", LP = "B", HK = "X", LK = "A", BL = "L", RUN = "R" }
local MD6 = { LP = "X", MP = "Y", HP = "Z", LK = "A", MK = "B", HK = "C" }
local MDMK = { HP = "X", LP = "A", HK = "Z", LK = "C", BL = "B", RUN = "Y" }

-- title: the cartridge header's name (Super NES $00FFC0, 21 bytes; Mega Drive $000150, overseas name), trimmed;
-- find: a part of it instead. act: {P1 address, P2 address, value, free}: the player's state byte reads value while a
-- special move runs and free while the player stands, ready for input. x: {P1, P2}: the players' X position words (facing). seen: moves performed and confirmed with act.
local GAMES = {
  { title = "Street Fighter 2", name = "Street Fighter II", dom = "WRAM", p1 = 0x0CD1, p2 = 0x0ED1, roster = SF_ROSTER, max = 7,
    moves = SF, level = 1, buttons = SNES6, act = { 0x0C03, 0x0E03, 0x0C, 0x00 }, x = { 0x0C07, 0x0E07 }, key = "sf2" },
  { title = "Street Fighter2 Turbo", name = "Street Fighter II Turbo", dom = "WRAM", p1 = 0x05D1, p2 = 0x07D1, roster = SF_ROSTER,
    max = 11, moves = SF, level = 2, buttons = SNES6 },
  { title = "Super Street Fighter2", name = "Super Street Fighter II", dom = "WRAM", p1 = 0x05D1, p2 = 0x0811, roster = SF_ROSTER,
    max = 15, moves = SF, level = 3, buttons = SNES6 },
  { title = "MORTAL KOMBAT", sys = "SNES", name = "Mortal Kombat", dom = "WRAM", p1 = 0x0026, p2 = 0x0028, roster = MK1_ROSTER,
    max = 6, moves = MK, level = 1, buttons = SNESMK, taps = true },
  { title = "MORTAL KOMBAT II", sys = "SNES", name = "Mortal Kombat II", dom = "WRAM", p1 = 0x3332, p2 = 0x3334, roster = MK2_ROSTER,
    max = 11, moves = MK, level = 2, buttons = SNESMK, taps = true },
  { title = "MORTAL KOMBAT 3 R2.1", name = "Mortal Kombat 3", dom = "WRAM", p1 = 0x39AC, p2 = 0x39AE, roster = MK3S_ROSTER, max = 14,
    moves = MK, level = 3, buttons = SNESMK, taps = true },
  { title = "ULTIMATE KOMBAT 3", name = "Ultimate Mortal Kombat 3", dom = "WRAM", p1 = 0x52C8, p2 = 0x52CA, roster = UMK3_ROSTER,
    max = 24, moves = MK, level = 3, buttons = SNESMK, taps = true },
  { title = "KILLER INSTINCT", name = "Killer Instinct", dom = "WRAM", p1 = 0x024E, p2 = 0x0252, roster = KI_ROSTER, max = 9,
    moves = KI, level = 1, buttons = SNES6 },
  { find = "SPECIAL CHAMPION EDITION", sys = "GEN", name = "Street Fighter II' Special Champion Edition", dom = "RAM",
    p1 = 0x81DB, p2 = 0x845B, roster = SF_ROSTER, max = 11, moves = SF, level = 2, buttons = MD6 },
  { title = "MORTAL KOMBAT", sys = "GEN", name = "Mortal Kombat", dom = "RAM", p1 = 0xABCD, p2 = 0xABCF, roster = MK1_ROSTER,
    max = 6, moves = MK, level = 1, buttons = MDMK, taps = true },
  { title = "MORTAL KOMBAT II", sys = "GEN", name = "Mortal Kombat II", dom = "RAM", p1 = 0xAB87, p2 = 0xAB89, roster = MK2_ROSTER,
    max = 11, moves = MK, level = 2, buttons = MDMK, taps = true },
  { title = "MORTAL KOMBAT 3", sys = "GEN", name = "Mortal Kombat 3", dom = "RAM", p1 = 0x9F19, p2 = 0x9F1B, roster = MK3_ROSTER,
    max = 24, moves = MK, level = 3, buttons = MDMK, taps = true },
}

-- moves performed by this script in a game and confirmed by the game's act signal (game key -> "Character/Move")
local SEEN = {
  sf2 = { "Ryu/Fireball", "Ryu/Dragon Punch", "Ryu/Hurricane Kick", "Ken/Fireball", "Ken/Dragon Punch", "Ken/Hurricane Kick",
          "E.Honda/Hundred Hand Slap", "E.Honda/Sumo Headbutt", "Blanka/Electricity", "Blanka/Rolling Attack",
          "Guile/Sonic Boom", "Guile/Flash Kick", "Chun-Li/Lightning Legs", "Chun-Li/Spinning Bird Kick",
          "Dhalsim/Yoga Fire", "Dhalsim/Yoga Flame" },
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
local seen = {}
for _, s in ipairs(SEEN[game.key or ""] or {}) do seen[s] = true end

-- ------------------------------------------------------------------ the lists

local SECTIONS = { { "Specials", { S = true } }, { "Finishers", { F = true, P = true, B = true, R = true, A = true, U = true, M = true } },
                   { "Other", { T = true, O = true } } }
local KIND = { F = "Fatality", P = "Stage", B = "Babality", R = "Friendship", A = "Animality", U = "Brutality", M = "Mercy", T = "Throw" }

local function character(addr)
  local id = memory.read_u8(addr, game.dom)
  if id > game.max then return id, nil end
  return id, game.roster[id]
end

local function inGame(m) return (m.lv or 1) <= game.level and (m.to or 9) >= game.level end

local function movesOf(name)
  local all = {}
  for _, m in ipairs(game.moves[name] or {}) do if inGame(m) then all[#all + 1] = m end end
  if game.moves == MK and game.moves[name] then for _, m in ipairs(MK_ALL) do if inGame(m) then all[#all + 1] = m end end end
  return all
end

-- ------------------------------------------------------------------ input: notation -> frames

-- "Fwd" and "Back" become Right or Left by the way the character faces when the move starts
local DIRS = { U = { "Up" }, D = { "Down" }, F = { "Fwd" }, B = { "Back" }, UF = { "Up", "Fwd" }, UB = { "Up", "Back" },
               DF = { "Down", "Fwd" }, DB = { "Down", "Back" }, N = {} }
local MOTIONS = { QCF = { "D", "DF", "F" }, QCB = { "D", "DB", "B" }, HCF = { "B", "DB", "D", "DF", "F" },
                  HCB = { "F", "DF", "D", "DB", "B" }, DP = { "F", "D", "DF" }, RDP = { "B", "D", "DB" },
                  ["360"] = { "F", "DF", "D", "DB", "B", "UB", "U" } }

local function buttonsOf(tok)
  local map = game.buttons
  if tok == "P" then return { map.LP } elseif tok == "K" then return { map.LK } end
  if tok == "3P" then return { map.LP, map.MP, map.HP } elseif tok == "3K" then return { map.LK, map.MK, map.HK } end
  if map[tok] then return { map[tok] } end
  return nil
end

-- a list of frames, each {held directions/buttons as logical names}; nil and the reason when a part cannot be fed
local function compile(input, gap)
  local frames, held = {}, {}
  local function push(set, n)
    for _ = 1, n do
      local f = {}
      for k in pairs(held) do f[k] = true end
      for _, k in ipairs(set) do f[k] = true end
      frames[#frames + 1] = f
    end
  end
  local text = input:gsub("%s*%(.-%)", "")
  for step in (text .. ","):gmatch("%s*(.-)%s*,") do
    local dirs, btns = {}, {}
    local n = gap
    local hold, secs = step:match("^hold (.-) (%d+)s$")
    if not hold then hold = step:match("^hold (.+)$") end
    if hold then
      for b in hold:gmatch("[^%s+]+") do
        local bs = buttonsOf(b)
        if not bs then return nil, "cannot feed '" .. b .. "'" end
        for _, x in ipairs(bs) do held[x] = true end
      end
      push({}, secs and tonumber(secs) * 60 or gap)
    elseif step == "let go" or step:match("^let go %+") then
      held = {}
      local after = step:match("^let go %+ (.+)$")
      if after then local bs = buttonsOf(after) if not bs then return nil, "cannot feed '" .. after .. "'" end push(bs, gap) end
    elseif step == "jump" then
      push({ "Up", "Fwd" }, 2) push({}, 12)
    elseif step:match("^tap ") then
      local bs = buttonsOf(step:sub(5))
      if not bs then return nil, "cannot feed '" .. step .. "'" end
      for _ = 1, 10 do push(bs, 3) push({}, 3) end
    elseif step:match("^charge ") then
      local d = step:sub(8)
      local dd = DIRS[d == "B" and "DB" or d == "D" and "DB" or d]
      if not dd then return nil, "cannot feed '" .. step .. "'" end
      push(dd, CHARGE)
    elseif step == "close" then
      -- a distance note inside an input: nothing to feed
    else
      for tok in step:gmatch("[^+]+") do
        tok = tok:match("^%s*(.-)%s*$")
        if MOTIONS[tok] then for _, d in ipairs(MOTIONS[tok]) do dirs[#dirs + 1] = d end
        elseif DIRS[tok] then dirs[#dirs + 1] = tok
        else
          local bs = buttonsOf(tok)
          if not bs then return nil, "cannot feed '" .. tok .. "'" end
          for _, b in ipairs(bs) do btns[#btns + 1] = b end
        end
      end
      -- motions roll from one direction to the next; the buttons come with the last direction
      for i, d in ipairs(dirs) do
        if game.taps and i > 1 then push({}, 1) end
        push(i == #dirs and (function() local s = {} for _, x in ipairs(DIRS[d]) do s[#s + 1] = x end
          for _, b in ipairs(btns) do s[#s + 1] = b end return s end)() or DIRS[d], n)
      end
      if #dirs == 0 then push(btns, n) end
      if game.taps then push({}, 1) end
    end
  end
  push({}, 1)
  return frames
end

-- ------------------------------------------------------------------ performing a move (click to run)

local run          -- the move being performed: {player, move, frames, i, try, state, watch, gap}
local status = { "", "gray", 0 } -- the last result line: text, colour, frame shown
local frame = 0

local function facingRight(player)
  if not game.x then return player == 1 end
  local a = memory.read_u16_le(game.x[1], game.dom)
  local b = memory.read_u16_le(game.x[2], game.dom)
  if player == 1 then return a <= b else return b < a end
end

local function actNow(player)
  if not game.act then return nil end
  return memory.read_u8(game.act[player], game.dom) == game.act[3]
end

local function freeNow(player)
  if not game.act or not game.act[4] then return true end
  return memory.read_u8(game.act[player], game.dom) == game.act[4]
end

local function say(text, colour) status = { text, colour, frame } print("fighting-moves.lua: " .. text) end

-- why a click may not drive the game now, or nil
local function refused()
  local why = emu.inputblocked and emu.inputblocked()
  if why then return why end
  local ok, mode = pcall(function() return movie and movie.mode and movie.mode() end)
  if ok and (mode == "record" or mode == "play") then return "a movie is " .. (mode == "record" and "recording" or "playing") end
  return nil
end

local stateId = savestate.create()
local function start(player, m, try)
  if not try then
    local why = refused()
    if why then say("not now: " .. why, "red") return end
  end
  try = try or 1
  local frames, err = compile(m.i, TRY_GAPS[try])
  if not frames then say(m.n .. ": " .. err, "red") return end
  run = { player = player, move = m, frames = frames, i = 0, try = try, watch = 0, wait = 0 }
end

-- one frame of the running move: feed the next input frame or watch for the move
local function stepRun()
  if not run then return end
  local r = run
  -- wait (up to two seconds) until the character is free: not attacking, hit or in the air
  if r.i == 0 and not freeNow(r.player) and r.wait < 120 then r.wait = r.wait + 1 return end
  if r.i == 0 then
    r.right = facingRight(r.player)
    if r.try == 1 and game.act then savestate.save(stateId) end
  end
  r.i = r.i + 1
  if r.i <= #r.frames then
    local set = {}
    for k in pairs(r.frames[r.i]) do
      if k == "Fwd" then k = r.right and "Right" or "Left" elseif k == "Back" then k = r.right and "Left" or "Right" end
      set[k] = true
    end
    if FM_VERIFY and FM_VERIFY.trace then
      local k = {} for x in pairs(set) do k[#k + 1] = x end table.sort(k)
      print(string.format("trace %d %02X %s", r.i, memory.read_u8(game.act[r.player], game.dom), table.concat(k, "+")))
    end
    local ok, e = pcall(joypad.set, r.player, set)
    if not ok then run = nil say("stopped: " .. tostring(e), "red") return end
    if actNow(r.player) and r.i > 1 then r.came = true end
    return
  end
  if actNow(r.player) then r.came = true end
  if game.act == nil then run = nil say(r.move.n .. ": sent (this game's move signal is not known)", "white") return end
  r.watch = r.watch + 1
  if r.came then run = nil say(r.move.n .. ": done" .. (r.try > 1 and (" on try " .. r.try) or ""), "#40FF60") return end
  if r.watch < WATCH then return end
  if r.try < #TRY_GAPS then
    local ok, e = pcall(savestate.load, stateId)
    if not ok then run = nil say(r.move.n .. ": missed; cannot rewind (" .. tostring(e) .. ")", "red") return end
    local p, m, t = r.player, r.move, r.try + 1
    run = nil
    start(p, m, t)
    say(m.n .. ": missed, rewound, try " .. t, "yellow")
  else
    run = nil say(r.move.n .. ": missed after " .. r.try .. " tries", "red")
  end
end

-- ------------------------------------------------------------------ drawing

local LEGENDS = {
  [SF] = { "F fwd B back U up D down", "QCF D,DF,F  DP F,D,DF", "charge: hold B or D" },
  [MK] = { "F fwd B back U up D down", "HP LP punch HK LK kick", "BL block  RUN run" },
  [KI] = { "F fwd B back U up D down", "QCF D,DF,F  DP F,D,DF", "charge: hold B or D" },
}
local LEGEND = LEGENDS[game.moves]
local pages = { 1, 1 }
local rows = { {}, {} }       -- clickable rows of each bar as last drawn: {y1, y2, move} or {y1, y2, "page"}
local pressed = { false, false }

-- the panel's lines: {text, colour, size factor, move, kind}
local function panelLines(player, id, name)
  local lines = {}
  if not name then return { { "(character " .. id .. " is not in the table)", "gray" } } end
  local all = movesOf(name)
  if #all == 0 then return { { "(no moves listed)", "gray" } } end
  for _, sec in ipairs(SECTIONS) do
    local first = true
    for _, m in ipairs(all) do
      if sec[2][m.k] then
        if first then lines[#lines + 1] = { sec[1], "orange", 1, nil, "head" } first = false end
        local label = (KIND[m.k] and m.k ~= "T") and (KIND[m.k] .. ": " .. m.n) or m.n
        lines[#lines + 1] = { label, "white", 1, m, "name" }
        local note = m.i .. (m.d and m.d ~= "any" and ("  (" .. m.d .. ")") or "")
        lines[#lines + 1] = { note, "cyan", 0.85, m, "input" }
      end
    end
  end
  return lines
end

local function drawPanel(side, m, player, header, lines)
  local w, h = m:size()
  local widest = 0
  for _, l in ipairs(lines) do widest = math.max(widest, (m:measure(l[1], { size = 10 * l[3], bold = l[5] == "name" }))) end
  widest = math.max(widest, (m:measure(header, { size = 10, bold = true })))
  local size = math.min(TEXT, math.floor((w - 20) / math.max(1, widest) * 10))
  -- smaller (down to MIN_TEXT) before splitting into pages: the lines, header and footer at 1.25 em each
  size = math.max(MIN_TEXT, math.min(size, math.floor((h - 20) / ((#lines + #LEGEND + 4) * 1.25))))
  local lh = math.floor(size * 1.25)
  m:box(0, 0, w - 1, h - 1, "#000000C0", "clear")
  -- pages: what fits between the header (name, page line) and the footer (status, legend)
  local top, bottom = 8 + lh * 2 + 4, h - 8 - (#LEGEND + 2) * lh
  local per = math.max(2, math.floor((bottom - top) / lh))
  local list = {}
  local p, used = 1, 0
  for i, l in ipairs(lines) do
    -- keep a move's name with its input line, and a section heading with its first move
    local need = (l[5] == "head") and 3 or (l[5] == "name") and 2 or 1
    if used + need > per and used > 0 then p, used = p + 1, 0 end
    list[#list + 1] = { l, p }
    used = used + 1
  end
  local count = p
  if count > 1 and frame % (PAGE_SECONDS * 60) == 0 then pages[side] = pages[side] % count + 1 end
  if pages[side] > count then pages[side] = 1 end
  local y = 8
  m:text(8, y, header, { color = "yellow", size = size, bold = true, shadow = true })
  y = y + lh
  local r = {}
  if count > 1 then
    m:text(8, y, "page " .. pages[side] .. " of " .. count .. "  (click: next)", { color = "gray", size = size * 0.85 })
    r[#r + 1] = { y, y + lh, "page" }
  end
  y = top
  for _, e in ipairs(list) do
    if e[2] == pages[side] then
      local l = e[1]
      local mv = l[4]
      local col = l[2]
      local busy = run and run.move == mv and run.player == player
      if busy then col = "yellow" end
      m:text(l[5] == "head" and 8 or 16, y, l[1], { color = col, size = size * l[3], bold = l[5] ~= "input", shadow = true })
      if l[5] == "name" and l.seen then m:box(6, y + lh * 0.3, 11, y + lh * 0.3 + 5, "#40FF60", "#40FF60") end
      if mv then r[#r + 1] = { y, y + lh, mv } end
      y = y + lh
    end
  end
  rows[side] = r
  y = h - 8 - (#LEGEND + 1) * lh
  if status[1] ~= "" and frame - status[3] < 600 then
    m:text(8, y, status[1], { color = status[2], size = size * 0.85, bold = true, shadow = true })
  else
    m:text(8, y, "click a move to perform it", { color = "gray", size = size * 0.85 })
  end
  y = y + lh
  for _, l in ipairs(LEGEND) do m:text(8, y, l, { color = "gray", size = size * 0.8, font = "mono" }); y = y + lh end
end

-- a click (the left button going down) over a bar: the move under it, or the page line
local function clicks(side, m, player)
  if not m.mouse then return end
  local ms = m:mouse()
  local down = ms.inside and ms.left
  if down and not pressed[side] then
    for _, r in ipairs(rows[side]) do
      if ms.y >= r[1] and ms.y < r[2] then
        if r[3] == "page" then pages[side] = pages[side] + 1
        elseif not run then start(player, r[3]) end
        break
      end
    end
  end
  pressed[side] = down
end

local function mark(lines, name)
  for _, l in ipairs(lines) do if l[5] == "name" and l[4] and seen[name .. "/" .. l[4].n] then l.seen = true end end
  return lines
end

-- ------------------------------------------------------------------ verification mode (driver scripts set FM_VERIFY)
-- FM_VERIFY = {player = 1, kinds = "S", extra = {{name, input}}}: perform each move of that player's character of those kinds from the same save
-- state, with the retries, and print "VERIFY <character>|<move>|ok|<try>" or "...|miss"; then quit.

if FM_VERIFY then
  local p = FM_VERIFY.player or 1
  local base = savestate.create()
  savestate.save(base)
  local _, name = character(p == 1 and game.p1 or game.p2)
  local list = {}
  for _, m in ipairs(movesOf(name or "")) do if (FM_VERIFY.kinds or "S"):find(m.k, 1, true) then list[#list + 1] = m end end
  for _, m in ipairs(FM_VERIFY.extra or {}) do list[#list + 1] = { k = "S", n = m[1], i = m[2] } end -- controls: must miss
  print("VERIFY " .. game.name .. ": " .. (name or "?") .. ", " .. #list .. " moves")
  local okCount = 0
  for _, m in ipairs(list) do
    savestate.load(base)
    status = { "", "gray", 0 }
    start(p, m)
    local guard = 0
    while run and guard < 3000 do stepRun() emu.frameadvance() frame = frame + 1 guard = guard + 1 end
    local ok = status[1]:find(": done", 1, true) ~= nil
    if ok then okCount = okCount + 1 end
    print("VERIFY " .. (name or "?") .. "|" .. m.n .. "|" .. (ok and "ok" or "miss") .. "|" .. status[1] ..
      ((m.d and m.d ~= "any") and (" (needs " .. m.d .. ")") or ""))
  end
  print("VERIFY total " .. okCount .. "/" .. #list)
  print("@quit")
  return
end

-- ------------------------------------------------------------------ main loop

gui.reserve("left", BAR)
gui.reserve("right", BAR)
local left, right = gui.margin("left"), gui.margin("right")

while true do
  frame = frame + 1
  stepRun()
  local id1, n1 = character(game.p1)
  local id2, n2 = character(game.p2)
  if left:width() >= 80 and right:width() >= 80 then
    clicks(1, left, 1)
    clicks(2, right, 2)
    drawPanel(1, left, 1, "P1: " .. (n1 or ("#" .. id1)), mark(panelLines(1, id1, n1), n1 or ""))
    drawPanel(2, right, 2, "P2: " .. (n2 or ("#" .. id2)), mark(panelLines(2, id2, n2), n2 or ""))
  else
    -- no room beside the picture (a TV or handheld frame, or a narrow window): the names only
    gui.hud("tl", "P1: " .. (n1 or ("#" .. id1)), { color = "yellow", bold = true, outline = "black" })
    gui.hud("tr", "P2: " .. (n2 or ("#" .. id2)), { color = "yellow", bold = true, outline = "black" })
  end
  emu.frameadvance()
end
