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
-- left (read from the two players' positions where the game's are known). Throws and close moves first walk the
-- character in until the players are close (game.near). Where the game's "move came out" signal is known (game.act,
-- game.thrown, or a learned animation word, below), the script first takes an in-memory save state; if the move does
-- not come out it loads the state and tries again with slower or faster input (TRIES), and shows the result under the
-- list. Finishers: where the FINISH HIM / HER window is known (game.finish) they are grey and refused until it opens,
-- and the Finishers header says NOW while it is open; elsewhere they stay clickable and are only sent.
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
--              Super Street Fighter II (USA) Rev 1    P1 $7E05D1, P2 $7E0811   seen: all sixteen as P1
--              Mortal Kombat (USA) Rev 1               P1 $7E0026, P2 $7E0028   seen: all seven
--              Mortal Kombat II (USA) Rev 1            P1 $7E3332, P2 $7E3334   seen: all twelve as P1
--              Mortal Kombat 3 (USA)                   P1 $7E39AC, P2 $7E39AE   seen: all fourteen on the select screen
--                                                                               (Smoke, the locked centre cell, not)
--              Ultimate Mortal Kombat 3 (USA)          P1 $7E52C8, P2 $7E52CA   seen: the 21 selectable (rows 3 and 4 are
--                                                                               reached from row 2's second column; the
--                                                                               locked Ermac and Smoke cells and the
--                                                                               bosses not)
--              Killer Instinct (USA) Rev 1             P1 $7E024E, P2 $7E0252   seen: all ten
--   Mega Drive Street Fighter II' Special Champion     P1 $FF81DB, P2 $FF845B   seen: 9 of 12 as P1
--              Edition (USA)
--              Mortal Kombat (World)                   P1 $FFABCD, P2 $FFABCF   seen: all seven as P1
--              Mortal Kombat II (World)                P1 $FFAB87, P2 $FFAB89   seen: 10 of 12
--              Mortal Kombat 3 (USA)                   P1 $FF9F19, P2 $FF9F1B   seen: 10
--
-- Came-out signals (all found black-box by comparing RAM between moves from the same save state; see examples.md):
--   Street Fighter games: the player's state byte (game.act) is $0C while a special move runs ($00 standing, $02
--   crouching, $04 in the air, $0A a normal attack, $0E hit); a throw makes the thrown player's byte at game.thrown read
--   FF; the X position words are game.x. Zangief's Spinning Clothesline in Street Fighter II shows as +$23 = $33 (sig).
--   Mortal Kombat games: each player's animation frame pointer (game.anim, the same values for both players with the same
--   character) takes values for a special that no plain input gives. Verification mode learned, per move, the first such
--   value (LEARNED below, written by the research drivers), and the script checks for it. Where one word does not show
--   every move (Mortal Kombat 3: projectiles in one, teleports in another), game.anim lists several pairs and the value
--   is stored with its word's number. The controls were done with every timing of TRIES on the Mega Drive (a button
--   pressed after a direction is a move of its own there). Finishers were learned in the FINISH HIM window against
--   close-up controls (uppercut, throw, sweep and the character's specials, with long tails so the win poses count as
--   plain), and every one kept was also checked on the screenshots (the stage darkens).
--   The FINISH HIM window (game.finish): Mortal Kombat (Super NES) $7E0453 reads 05 while it is open (03 in the fight,
--   04 / 08 after); Mortal Kombat II (Super NES) $7E020A reads 14; Mortal Kombat 3 (Super NES) $7E39EA reads 03 (found by
--   comparing RAM before and after the FINISH HIM / HER text; Mortal Kombat 3's checked on screenshots with three
--   characters, Mortal Kombat II's by the two finishers that came out in it). Not found for Ultimate Mortal Kombat 3 or the Mega Drive games.
--   Mega Drive Mortal Kombat: the words were learned and are read little-endian (as two bytes the wrong way round; the
--   values only have to match); no X word was found there, so player 1 is taken to face right.

-- The move lists are ours, written in short form from the games' well-known moves. A move is marked seen (a green dot)
-- only where the script performed it in that game and the game's signal confirmed it; every other entry is unverified. Directions are for a character facing right: F forward,
-- B back, U up, D down, DF down-forward and so on; QCF = D, DF, F; QCB = D, DB, B; HCF = B, DB, D, DF, F; HCB the other
-- way; DP = F, D, DF; 360 = a full circle; "charge B" = hold back about a second. Street Fighter and Killer Instinct:
-- LP MP HP light / medium / heavy punch, LK MK HK kicks, P any punch (the script uses LP), 3P all three. Mortal Kombat:
-- HP / LP high / low punch, HK / LK kicks, BL block, RUN run. Distances: close, sweep (a leg sweep away), far (more
-- than a jump away), any.

local BAR = 220                 -- the least bar width (output pixels) to ask for on each side
local TEXT = 17                 -- largest text size, output pixels per em of the smooth font
local MIN_TEXT = 10             -- smallest; below it the list is paged instead
local PAGE_SECONDS = 8          -- a page turns by itself after this many seconds
-- each try: frames per input step, how many neutral frames separate the steps in the games that read taps (Mortal
-- Kombat: "F, F" needs the stick back in the middle; Mortal Kombat II wanted the stick back as long as it was held), and
-- whether the buttons of the last step come after its direction instead of with it (Mortal Kombat II's kicks: "F, F +
-- HK" came out as F, F, then HK)
local TRIES = { { 3, 1 }, { 3, 3 }, { 3, 1, true }, { 3, 3, true }, { 2, 0 }, { 5, 5 } }
local CHARGE = 100              -- frames a charge is held (60 was too short for Super NES SF II)
local WATCH = 45                -- frames to wait for the move to come out after the last input
local FINISH_WATCH = 150        -- the same for a finisher (Mortal Kombat starts its finisher scene about a second later)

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
  ["E.Honda"] = { S("Hundred Hand Slap", "tap LP", { to = 2 }), S("Hundred Hand Slap", "tap HP", { lv = 3 }), S("Sumo Headbutt", "charge B, F + P"),
                  S("Sumo Splash", "charge D, U + K", { lv = 2 }), T("Bear Hug", "F + MP"), T("Belly Throw", "F + HP"),
                  T("Knee Kicks", "F + HK") },
  Blanka = { S("Electricity", "tap LP"), S("Rolling Attack", "charge B, F + P"),
             S("Vertical Roll", "charge D, U + K", { lv = 3 }), S("Backstep Roll", "charge B, F + K", { lv = 3 }),
             T("Bite", "F + HP"), T("Head Bite", "F + MP") },
  Guile = { S("Sonic Boom", "charge B, F + P"), S("Flash Kick", "charge D, U + K"),
            T("Judo Throw", "F + MP"), T("Suplex", "F + HP"), T("Air Throw", "jump, F + HP", { d = "air" }),
            O("Spinning Back Knuckle", "F + HP", { d = "far" }) },
  ["Chun-Li"] = { S("Lightning Legs", "tap LK"), S("Spinning Bird Kick", "charge D, U + K"),
                  S("Fireball", "HCF + P", { lv = 2, to = 2 }),
                  S("Fireball", "charge B, F + P", { lv = 3 }), S("Up Kicks", "charge DB, UF + K", { lv = 3 }),
                  T("Flip Throw", "F + HP"), T("Air Throw", "jump, F + HP", { d = "air" }), O("Head Stomp", "jump, D + MK") },
  Zangief = { S("Spinning Piledriver", "360 + P", { d = "close" }), S("Spinning Clothesline", "3P", { sig = { sf2 = { 0x23, 0x33 } } }),
              S("Low Clothesline", "3K", { lv = 2 }), S("Banishing Flat", "DP + 3P", { lv = 3 }),
              S("Atomic Suplex", "360 + K", { lv = 3, d = "close" }), T("Body Slam", "F + HP"), T("Head Butt", "F + MP"),
              T("Air Piledriver", "jump, F + HP", { d = "air" }) },
  Dhalsim = { S("Yoga Fire", "QCF + P"), S("Yoga Flame", "HCF + P"), S("Teleport", "DP + 3P", { lv = 2 }),
              T("Yoga Noogie", "F + HP"), T("Yoga Throw", "F + MP"), O("Drill Kick", "jump, D + HK") },
  Balrog = { S("Dash Straight", "charge B, F + P"), S("Dash Upper", "charge B, F + K"),
             S("Turn Punch", "hold 3P 2s, let go"), S("Buffalo Headbutt", "charge D, U + P", { lv = 3 }),
             T("Head Butts", "F + HP") },
  Vega = { S("Rolling Claw", "charge B, F + P"), S("Wall Dive", "charge D, U + K"), S("Backflip", "3P"),
           S("Sky High Claw", "charge D, U + P", { lv = 3 }), S("Scarlet Terror", "charge DB, F + K", { lv = 3 }),
           T("Suplex", "F + HP"), T("Air Throw", "jump, F + HP", { d = "air" }) },
  Sagat = { S("Tiger Shot", "QCF + P"), S("Low Tiger Shot", "QCF + K"), S("Tiger Uppercut", "DP + P"),
            S("Tiger Knee", "D, DF, F, UF + K"), T("Tiger Carry", "F + HP"), T("Tiger Grab", "F + MP") },
  ["M.Bison"] = { S("Psycho Crusher", "charge B, F + P"), S("Scissor Kick", "charge B, F + K"),
                  S("Head Stomp", "charge D, U + K"), S("Skull Diver", "charge D, U + K, P"),
                  T("Throw", "F + HP") },
  Cammy = { S("Spiral Arrow", "QCF + K"), S("Cannon Spike", "DP + K"), S("Spinning Knuckle", "HCF + P"),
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
  ["Johnny Cage"] = { S("Green Bolt", "B, F + LP", { to = 1 }), S("Green Bolt", "B, D, F + LP", { lv = 2 }), S("Shadow Kick", "B, F + LK"), S("Split Punch", "BL + LP"),
    S("Shadow Uppercut", "B, D, B + HP", { lv = 2 }), T("Throw", "F + LP"),
    F("F", "Uppercut Decapitation", "F, F, F + HP", "close", { to = 1 }),
    F("F", "Torso Rip", "D, D, F, F + LP", "close", { lv = 2 }), F("F", "Triple Uppercut", "F, F, D, U", "close", { lv = 2 }),
    F("B", "Babality", "B, B, B + HK", "any", { lv = 2 }), F("R", "Friendship", "D, D, D, D + HK", "any", { lv = 2 }),
    F("P", "Pit", "D, D, D + HK", "close", { lv = 2 }) },
  Kano = { S("Knife Throw", "hold BL, B, F, let go", { to = 2 }), S("Knife Throw", "D, B + HP", { lv = 3 }), S("Cannonball", "hold LK 3s, let go"),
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
  ["Sub-Zero"] = { S("Ice Freeze", "QCF + LP"), S("Slide", "B + LP + LK + BL"), S("Ground Freeze", "D, B + LK", { lv = 2, to = 2 }),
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
  Jax = { S("Gotcha Grab", "F, F + LP"), S("Ground Smash", "hold LK 3s, let go"), S("Energy Wave", "QCB + HK", { to = 2 }),
    S("Missile", "B, F + HP", { lv = 3 }),
    S("Back Breaker", "jump, BL", { d = "close" }), T("Throw", "F + LP"),
    F("F", "Arm Rip", "hold BL, U, D, F, U, let go", "close"), F("F", "Head Smash", "hold LP, F, F, F, let go", "close"),
    F("B", "Babality", "D, D, D + LK", "any"), F("R", "Friendship", "D, D, U, U + LK", "any"), F("P", "Pit", "D, F, D + LP", "close") },
  Mileena = { S("Sai Throw", "hold HP 2s, let go"), S("Teleport Kick", "F, F + LK"), S("Roll", "B, B, D + HK"),
    T("Throw", "F + LP"), F("F", "Gulp", "F, B, F + LP", "close"), F("F", "Sai Stab", "hold HP 2s, let go", "close"),
    F("B", "Babality", "D, D, D + HK", "any"), F("R", "Friendship", "D, D, D, U + HK", "any"), F("P", "Pit", "F, D, F + LK", "close") },
  Baraka = { S("Blade Spark", "D, B + HP"), S("Blade Fury", "B, B, B + LP"), O("Double Kick", "close, HK, HK"),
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
                      [8] = "Sub-Zero", [9] = "Cyrax", [10] = "Sektor", [11] = "Nightwolf", [12] = "Sheeva", [13] = "Kung Lao",
                      [14] = "Kabal" }
local MK3_ROSTER = { [0] = "Kano", "Sonya", "Jax", "Nightwolf", "Sub-Zero", "Stryker", "Sindel", "Sektor", "Cyrax",
                     "Kung Lao", "Kabal" }
local UMK3_ROSTER = { [0] = "Kano", "Sonya", "Jax", "Nightwolf", "Sub-Zero", "Stryker", "Sindel", "Sektor", "Cyrax",
                      "Kung Lao", "Kabal", [12] = "Shang Tsung", [13] = "Liu Kang", [15] = "Kitana", [16] = "Jade",
                      [17] = "Mileena", [18] = "Scorpion", [19] = "Reptile", [21] = "Sub-Zero (classic)", [23] = "Noob",
                      [24] = "Rain" }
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
    moves = SF, level = 1, buttons = SNES6, act = { 0x0C03, 0x0E03, 0x0C, 0x00 }, x = { 0x0C07, 0x0E07 }, thrown = { 0x5D, 0xFF }, key = "sf2" },
  { title = "Street Fighter2 Turbo", name = "Street Fighter II Turbo", dom = "WRAM", p1 = 0x05D1, p2 = 0x07D1, roster = SF_ROSTER,
    max = 11, moves = SF, level = 2, buttons = SNES6, act = { 0x0503, 0x0703, 0x0C, 0x00 }, x = { 0x0507, 0x0707 }, thrown = { 0x99, 0xFF },
    key = "sf2t" },
  { title = "Super Street Fighter2", name = "Super Street Fighter II", dom = "WRAM", p1 = 0x05D1, p2 = 0x0811, roster = SF_ROSTER,
    max = 15, moves = SF, level = 3, buttons = SNES6, act = { 0x0503, 0x0743, 0x0C, 0x00 }, x = { 0x0507, 0x0747 }, thrown = { 0x99, 0xFF },
    key = "ssf2" },
  { title = "MORTAL KOMBAT", sys = "SNES", name = "Mortal Kombat", dom = "WRAM", p1 = 0x0026, p2 = 0x0028, roster = MK1_ROSTER,
    max = 6, moves = MK, level = 1, buttons = SNESMK, taps = true, x = { 0x030D, 0x030F }, anim = { 0x1997, 0x1AF9 },
    finish = { 0x0453, 0x05 }, key = "mk1" },
  { title = "MORTAL KOMBAT II", sys = "SNES", name = "Mortal Kombat II", dom = "WRAM", p1 = 0x3332, p2 = 0x3334, roster = MK2_ROSTER,
    max = 11, moves = MK, level = 2, buttons = SNESMK, taps = true, x = { 0x274E, 0x2750 }, anim = { 0x0422, 0x0322 },
    finish = { 0x020A, 0x14 }, key = "mk2" },
  { title = "MORTAL KOMBAT 3 R2.1", name = "Mortal Kombat 3", dom = "WRAM", p1 = 0x39AC, p2 = 0x39AE, roster = MK3S_ROSTER, max = 14,
    moves = MK, level = 3, buttons = SNESMK, taps = true, x = { 0x2B1C, 0x2B1E }, anim = { { 0x0678, 0x0A78 }, { 0x06FA, 0x0AFA }, { 0x0632, 0x0A32 } },
    finish = { 0x39EA, 0x03 }, key = "mk3" },
  { title = "ULTIMATE KOMBAT 3", name = "Ultimate Mortal Kombat 3", dom = "WRAM", p1 = 0x52C8, p2 = 0x52CA, roster = UMK3_ROSTER,
    max = 24, moves = MK, level = 3, buttons = SNESMK, taps = true, x = { 0x2BBC, 0x2BBE }, anim = { 0x0978, 0x0678 }, key = "umk3" },
  { title = "KILLER INSTINCT", name = "Killer Instinct", dom = "WRAM", p1 = 0x024E, p2 = 0x0252, roster = KI_ROSTER, max = 9,
    moves = KI, level = 1, buttons = SNES6 },
  { find = "SPECIAL CHAMPION EDITION", sys = "GEN", name = "Street Fighter II' Special Champion Edition", dom = "RAM",
    p1 = 0x81DB, p2 = 0x845B, roster = SF_ROSTER, max = 11, moves = SF, level = 2, buttons = MD6,
    act = { 0x8003, 0x8283, 0x0C, 0x00 }, x = { 0x8006, 0x8286 }, be = true, thrown = { 0x72, 0xFF }, newer = "Hyper mode",
    key = "sce" },
  { title = "MORTAL KOMBAT", sys = "GEN", name = "Mortal Kombat", dom = "RAM", p1 = 0xABCD, p2 = 0xABCF, roster = MK1_ROSTER,
    max = 6, moves = MK, level = 1, buttons = MDMK, taps = true, key = "gmk1", -- words read little-endian, as learned
    anim = { { 0xD052, 0xD172 }, { 0xD010, 0xD130 }, { 0xD016, 0xD136 }, { 0x886C, 0x886E }, { 0x8870, 0x8872 }, { 0x8874, 0x8876 } } },
  { title = "MORTAL KOMBAT II", sys = "GEN", name = "Mortal Kombat II", dom = "RAM", p1 = 0xAB87, p2 = 0xAB89, roster = MK2_ROSTER,
    max = 11, moves = MK, level = 2, buttons = MDMK, taps = true },
  { title = "MORTAL KOMBAT 3", sys = "GEN", name = "Mortal Kombat 3", dom = "RAM", p1 = 0x9F19, p2 = 0x9F1B, roster = MK3_ROSTER,
    max = 24, moves = MK, level = 3, buttons = MDMK, taps = true },
}

-- moves performed by this script in a game and confirmed by its signal. Street Fighter: every special (S) and throw (T)
-- of every character was tried; all came out except the ones listed (key -> moves not seen). Air throws need the
-- opponent in the air and were not tried against the idle opponent. Mortal Kombat: the moves in LEARNED below.
local AIR = { "Guile/Air Throw", "Chun-Li/Air Throw", "Zangief/Air Piledriver", "Vega/Air Throw" }
local NOT_SEEN = {
  sf2 = { "Blanka/Head Bite" },
  sf2t = { "Blanka/Head Bite" },
  ssf2 = { "Blanka/Head Bite", "Fei Long/Chicken Wing", "Vega/Scarlet Terror" },
  sce = { "Blanka/Head Bite" },
}

-- animation words learned per move (game key -> "Character/Move" -> word at game.anim): see the verification mode
-- "Character/Move=HEX;" (the game's first animation word) or "Character/Move=n:HEX;" (its n-th word, game.anim being a
-- list of {P1, P2} pairs)
local function learned(text)
  local t = {}
  for k, v in text:gmatch("%s*([^=;]+)=([%x:]+);") do
    local i, h = v:match("^(%d):(%x+)$")
    t[k] = { tonumber(i or 1), tonumber(h or v, 16) }
  end
  return t
end
local LEARNED = {}
-- @learned gmk1
LEARNED.gmk1 = learned([[Johnny Cage/Green Bolt=84A3;Johnny Cage/Shadow Kick=548D;Kano/Knife Throw=84A3;Liu Kang/Fireball=84A3;
  Liu Kang/Flying Kick=7690;Raiden/Lightning=8CA3;Raiden/Teleport=D8AA;Raiden/Torpedo=00AC;Scorpion/Spear=2E9A;
  Scorpion/Teleport Punch=1C92;Sonya/Square Wave=E694;Sub-Zero/Ice Freeze=84A3;]])
-- @end
-- @learned umk3
LEARNED.umk3 = learned([[Cyrax/Net=000A;Cyrax/Teleport=020A;Cyrax/Throw=0504;Jade/Boomerang=0020;Jade/Shadow Kick=0107;Jade/Throw=0504;
  Jax/Gotcha Grab=0112;Jax/Ground Smash=0113;Jax/Missile=0003;Jax/Throw=0504;Kabal/Fireball=000E;
  Kabal/Ground Saw=001C;Kabal/Spin=0213;Kabal/Throw=0504;Kano/Cannonball=020B;Kano/Choke=0108;
  Kano/Knife Throw=0001;Kano/Throw=0504;Kitana/Fan Lift=011B;Kitana/Fan Throw=001E;Kitana/Square Wave=0207;
  Kitana/Throw=0504;Kung Lao/Dive Kick=0200;Kung Lao/Hat Throw=000C;Kung Lao/Spin=0119;Kung Lao/Teleport=0206;
  Kung Lao/Throw=0504;Liu Kang/Bicycle Kick=020D;Liu Kang/Fireball=0013;Liu Kang/Flying Kick=020E;
  Liu Kang/Low Fireball=0014;Liu Kang/Throw=0504;Mileena/Roll=0219;Mileena/Sai Throw=0024;
  Mileena/Teleport Kick=0218;Mileena/Throw=0504;Nightwolf/Arrow=0005;Nightwolf/Hatchet Uppercut=0115;
  Nightwolf/Reflect=0402;Nightwolf/Shoulder Charge=0214;Nightwolf/Throw=0504;Noob/Shadow Ball=001A;
  Noob/Teleport Throw=0028;Noob/Throw=0504;Rain/Lightning=0113;Rain/Orb=001A;Rain/Throw=0504;
  Reptile/Acid Spit=0023;Reptile/Force Ball=0021;Reptile/Slide=0210;Reptile/Throw=0504;Scorpion/Spear=001D;
  Scorpion/Teleport Punch=0215;Scorpion/Throw=0504;Sektor/Homing Missile=0008;Sektor/Missile=0009;
  Sektor/Teleport Uppercut=0208;Sektor/Throw=0504;Shang Tsung/Fireball=0010;Shang Tsung/Three Fireballs=0012;
  Shang Tsung/Throw=0504;Shang Tsung/Two Fireballs=0011;Sindel/Fireball=001B;Sindel/Levitate=0203;
  Sindel/Scream=010F;Sindel/Throw=0504;Sonya/Bicycle Kick=0204;Sonya/Energy Rings=0002;Sonya/Leg Grab=0110;
  Sonya/Square Wave=0207;Sonya/Throw=0504;Stryker/Baton Toss=0211;Stryker/Baton Trip=0212;
  Stryker/High Grenade=0018;Stryker/Low Grenade=0019;Stryker/Throw=0504;Sub-Zero (classic)/Ice Freeze=001A;
  Sub-Zero (classic)/Ice Puddle=0026;Sub-Zero (classic)/Slide=0210;Sub-Zero (classic)/Throw=0504;
  Sub-Zero/Ice Clone=0202;Sub-Zero/Ice Freeze=001A;Sub-Zero/Slide=0210;Sub-Zero/Throw=0504;]])
-- @end
-- @learned mk3
LEARNED.mk3 = learned([[Cyrax/Net=0607;Cyrax/Teleport=2:8CBC;Jax/Ground Smash=2:0400;Jax/Missile=2:0400;
  Jax/Throw=3:0001;Kabal/Fireball=2:0400;Kabal/Ground Saw=0503;Kabal/Spin=0617;Kabal/Throw=3:0020;
  Kano/Cannonball=0503;Kano/Knife Throw=2:0400;Kano/Throw=2:0381;Kung Lao/Dive Kick=0507;
  Kung Lao/Hat Throw=0503;Kung Lao/Teleport=2:8CBC;Kung Lao/Throw=3:0020;Liu Kang/Bicycle Kick=020D;
  Liu Kang/Fireball=2:CCDB;Liu Kang/Flying Kick=3:0007;Liu Kang/Low Fireball=2:CCB6;Liu Kang/Throw=2:F0D8;
  Nightwolf/Arrow=2:DA8B;Nightwolf/Hatchet Uppercut=2:D2C3;Nightwolf/Reflect=0402;
  Nightwolf/Shoulder Charge=0214;Nightwolf/Throw=2:F355;Sektor/Missile=2:0400;Sektor/Teleport Uppercut=2:8CBC;
  Sektor/Throw=3:0020;Shang Tsung/Fireball=2:0400;Shang Tsung/Three Fireballs=2:0400;Shang Tsung/Throw=3:0020;
  Shang Tsung/Two Fireballs=2:0400;Sheeva/Fireball=2:0400;Sheeva/Ground Stomp=2:0400;
  Sheeva/Teleport Stomp=2:8CBC;Sindel/Fireball=2:0400;Sindel/Scream=0615;Sindel/Throw=3:0020;
  Sonya/Bicycle Kick=2:8CBC;Sonya/Energy Rings=2:0400;Sonya/Square Wave=2:8CBC;Sonya/Throw=2:0381;
  Stryker/Baton Toss=0503;Stryker/Baton Trip=0503;Stryker/High Grenade=2:0400;Stryker/Low Grenade=2:0400;
  Stryker/Throw=3:0020;Sub-Zero/Ice Freeze=0610;Sub-Zero/Slide=0503;]])
-- @end
-- @learned mk2
LEARNED.mk2 = learned([[Baraka/Blade Fury=C24F;Baraka/Blade Lift=FCFE;Baraka/Blade Spark=BAF3;Baraka/Throw=FB2D;Jax/Energy Wave=936E;
  Jax/Gotcha Grab=B661;Jax/Ground Smash=B8D1;Jax/Throw=FB2D;Johnny Cage/Green Bolt=BB29;
  Johnny Cage/Shadow Kick=B543;Johnny Cage/Shadow Uppercut=B539;Johnny Cage/Split Punch=C345;
  Johnny Cage/Throw=FB2D;Kitana/Fan Lift=BB11;Kitana/Fan Throw=BB24;Kitana/Square Wave=B552;Kitana/Throw=FB2D;
  Kung Lao/Dive Kick=9B80;Kung Lao/Hat Throw=8D80;Kung Lao/Teleport=B54D;Kung Lao/Throw=FA5D;
  Liu Kang/Bicycle Kick=B53E;Liu Kang/Fireball=BB38;Liu Kang/Flying Kick=B548;Liu Kang/Low Fireball=BB81;
  Liu Kang/Throw=FB2D;Mileena/Roll=B525;Mileena/Sai Throw=BB16;Mileena/Teleport Kick=B520;Mileena/Throw=FB2D;
  Raiden/Lightning=BB1F;Raiden/Teleport=B557;Raiden/Throw=ACD7;Raiden/Torpedo=EB31;Reptile/Acid Spit=BAE4;
  Reptile/Force Ball=BB07;Reptile/Invisibility=C5EF;Reptile/Slide=B534;Reptile/Throw=FB2D;Reptile/Tongue=F3AF;
  Scorpion/Spear=BB02;Scorpion/Throw=FB2D;Shang Tsung/Fireball=BB0C;Shang Tsung/Three Fireballs=BAE9;
  Shang Tsung/Throw=FB2D;Shang Tsung/Two Fireballs=BAEE;Sub-Zero/Ground Freeze=BAF8;Sub-Zero/Ice Freeze=BAFD;
  Sub-Zero/Slide=B534;Sub-Zero/Throw=FB2D;]])
-- @end
-- @learned mk1
LEARNED.mk1 = learned([[Johnny Cage/Green Bolt=BB7E;Johnny Cage/Split Punch=A7F2;Johnny Cage/Throw=C780;Kano/Heart Rip=8020;
  Kano/Knife Throw=C08C;Kano/Throw=CB4C;Liu Kang/Fireball=B8FA;
  Liu Kang/Flying Kick=8DC2;Liu Kang/Throw=C488;Raiden/Lightning=BB78;
  Raiden/Teleport=C0E6;Raiden/Throw=C9EE;Raiden/Torpedo=82D4;Scorpion/Spear=845A;Scorpion/Teleport Punch=A650;
  Scorpion/Throw=8828;Scorpion/Toasty=D422;Sonya/Energy Rings=B65C;Sonya/Kiss of Death=831E;
  Sonya/Square Wave=8DFA;Sonya/Throw=B930;Sub-Zero/Ice Freeze=908E;Sub-Zero/Spine Rip=B662;Sub-Zero/Throw=9202;]])
-- @end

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
local notSeen = nil
if NOT_SEEN[game.key or ""] then
  notSeen = {}
  for _, s in ipairs(NOT_SEEN[game.key]) do notSeen[s] = true end
  for _, s in ipairs(AIR) do notSeen[s] = true end
end
local function wasSeen(name, m)
  local key = name .. "/" .. m.n
  if notSeen then return (m.k == "S" or m.k == "T") and not notSeen[key] end
  local t = LEARNED[game.key or ""]
  return t ~= nil and t[key] ~= nil
end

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
                  ["360"] = { "F", "D", "B", "U" } }

local function buttonsOf(tok)
  local map = game.buttons
  if tok == "P" then return { map.LP } elseif tok == "K" then return { map.LK } end
  if tok == "3P" then return { map.LP, map.MP, map.HP } elseif tok == "3K" then return { map.LK, map.MK, map.HK } end
  if map[tok] then return { map[tok] } end
  return nil
end

-- a list of frames, each {held directions/buttons as logical names}; nil and the reason when a part cannot be fed
local function compile(input, gap, neutral, after)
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
      -- motions roll from one direction to the next; the buttons come with the last direction (or after it)
      local sep = after and #dirs > 0 and #btns > 0
      for i, d in ipairs(dirs) do
        push((i == #dirs and not sep) and (function() local s = {} for _, x in ipairs(DIRS[d]) do s[#s + 1] = x end
          for _, b in ipairs(btns) do s[#s + 1] = b end return s end)() or DIRS[d], n)
      end
      if sep then push(btns, n) end
      if #dirs == 0 then push(btns, n) end
      if game.taps and neutral > 0 then push({}, neutral) end
    end
  end
  push({}, 1)
  return frames
end

-- ------------------------------------------------------------------ performing a move (click to run)

local run          -- the move being performed: {player, move, frames, i, try, state, watch, gap}
local status = { "", "gray", 0 } -- the last result line: text, colour, frame shown
local frame = 0

local function wordAt(addr)
  return game.be and memory.read_u16_be(addr, game.dom) or memory.read_u16_le(addr, game.dom)
end

local function xOf(player) return wordAt(game.x[player]) end

local function facingRight(player)
  if not game.x then return player == 1 end
  local a, b = xOf(1), xOf(2)
  if player == 1 then return a <= b else return b < a end
end

local function stateOf(player, off) return memory.read_u8(game.act[player] + (off or 0), game.dom) end

local function oneOf(v, want)
  if type(want) == "table" then for _, w in ipairs(want) do if v == w then return true end end return false end
  return v == want
end

-- can the script see this move come out? specials by the player's state byte (or the move's own sig byte), throws by the
-- opponent's state byte, finishers by the game's finisher signal
local function sigOf(m) return m.sig and m.sig[game.key or ""] end

-- the animation word a move was seen to take in this game (LEARNED below), for the player's character
-- game.anim: one {P1, P2} pair of word addresses, or a list of them
local function animOf(i)
  if type(game.anim[1]) == "number" then return game.anim end
  return game.anim[i]
end

local function learnedOf(player, m)
  local t = game.anim and LEARNED[game.key or ""]
  if not t then return nil end
  local _, name = character(player == 1 and game.p1 or game.p2)
  return name and t[name .. "/" .. m.n]
end

local FINISHERS = { F = true, P = true, B = true, R = true, A = true, U = true, M = true }

-- the FINISH HIM / HER window: game.finish = {address, value} (the byte reads value while the window is open)
local function finishOpen()
  return game.finish ~= nil and memory.read_u8(game.finish[1], game.dom) == game.finish[2]
end

local function checkable(player, m)
  if learnedOf(player, m) then return true end
  if FINISHERS[m.k] then return game.fatal ~= nil end
  if not game.act then return false end
  if sigOf(m) then return true end
  if m.k == "S" then return true end
  if m.k == "T" then return game.thrown ~= nil end
  return false
end

local function cameOut(player, m)
  local w = learnedOf(player, m)
  if w then return wordAt(animOf(w[1])[player]) == w[2] end
  if FINISHERS[m.k] then return memory.read_u8(game.fatal[1][player], game.dom) == game.fatal[2] end
  local sg = sigOf(m)
  if sg then return stateOf(player, sg[1]) == sg[2] end
  if m.k == "T" then return stateOf(3 - player, game.thrown[1]) == game.thrown[2] end
  return oneOf(stateOf(player), game.act[3])
end

local function freeNow(player)
  if not game.act or not game.act[4] then return true end
  return oneOf(stateOf(player), game.act[4])
end

local function distance()
  if not game.x then return nil end
  return math.abs(xOf(1) - xOf(2))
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
  if not try and FINISHERS[m.k] and game.finish and not finishOpen() then
    say(m.n .. ": wait for FINISH HIM / HER", "yellow") return
  end
  try = try or 1
  local frames, err = compile(m.i, TRIES[try][1], TRIES[try][2], TRIES[try][3])
  if not frames then say(m.n .. ": " .. err, "red") return end
  run = { player = player, move = m, frames = frames, i = 0, try = try, watch = 0, wait = 0 }
end

-- one frame of the running move: walk in, feed the next input frame or watch for the move
local function stepRun()
  if not run then return end
  local r = run
  -- wait (up to two seconds) until the character is free: not attacking, hit or in the air
  if r.i == 0 and not freeNow(r.player) and r.wait < 120 then r.wait = r.wait + 1 return end
  if r.i == 0 and r.try == 1 and not r.saved and checkable(r.player, r.move) then savestate.save(stateId) r.saved = true end
  -- close moves and throws: walk forward until near (up to three seconds)
  local d = distance()
  if r.i == 0 and d and (r.move.d == "close" or (r.move.k == "T" and r.move.d ~= "air")) and d > (game.near or 32) and (r.walk or 0) < 180 then
    r.walk = (r.walk or 0) + 1
    local ok, e = pcall(joypad.set, r.player, { [facingRight(r.player) and "Right" or "Left"] = true })
    if not ok then run = nil say("stopped: " .. tostring(e), "red") end
    return
  end
  if r.i == 0 then r.right = facingRight(r.player) end
  r.i = r.i + 1
  if r.i <= #r.frames then
    local set = {}
    for k in pairs(r.frames[r.i]) do
      if k == "Fwd" then k = r.right and "Right" or "Left" elseif k == "Back" then k = r.right and "Left" or "Right" end
      set[k] = true
    end
    if FM_VERIFY and FM_VERIFY.trace then
      local k = {} for x in pairs(set) do k[#k + 1] = x end table.sort(k)
      print(string.format("trace %d %02X %s", r.i, stateOf(r.player), table.concat(k, "+")))
    end
    local ok, e = pcall(joypad.set, r.player, set)
    if not ok then run = nil say("stopped: " .. tostring(e), "red") return end
    if checkable(r.player, r.move) and r.i > 1 and cameOut(r.player, r.move) then r.came = true end
    return
  end
  if not checkable(r.player, r.move) then
    run = nil
    say(r.move.n .. (game.act and ": sent (not checked for this kind of move)" or ": sent (this game's move signal is not known)"), "white")
    return
  end
  if cameOut(r.player, r.move) then r.came = true end
  r.watch = r.watch + 1
  if FM_VERIFY and FM_VERIFY.watch and r.watch % 10 == 0 then
    local v = {} for _, a in ipairs(FM_VERIFY.watch) do v[#v + 1] = string.format("%02X", memory.read_u8(a, game.dom)) end
    print(string.format("VERIFY watch %s %d %d %s", r.move.n, r.try, r.watch, table.concat(v, "/")))
  end
  if r.came then run = nil say(r.move.n .. ": done" .. (r.try > 1 and (" on try " .. r.try) or ""), "#40FF60") return end
  if r.watch < (FINISHERS[r.move.k] and FINISH_WATCH or WATCH) then return end
  if r.try < #TRIES then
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
        local fin = FINISHERS[m.k] and game.finish
        if first then
          local head = sec[1]
          if sec[1] == "Finishers" and game.finish then head = finishOpen() and "Finishers: NOW" or "Finishers (at FINISH HIM)" end
          lines[#lines + 1] = { head, (sec[1] == "Finishers" and game.finish and finishOpen()) and "#40FF60" or "orange", 1, nil, "head" }
          first = false
        end
        local label = (KIND[m.k] and m.k ~= "T") and (KIND[m.k] .. ": " .. m.n) or m.n
        lines[#lines + 1] = { label, (fin and not finishOpen()) and "gray" or "white", 1, m, "name" }
        local note = m.i .. (m.d and m.d ~= "any" and ("  (" .. m.d .. ")") or "")
        -- game.newer: the moves new at this game's level only work in that mode (Champion Edition's Hyper mode)
        if game.newer and (m.lv or 1) == game.level and m.lv then note = note .. "  (" .. game.newer .. ")" end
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
  for _, l in ipairs(lines) do if l[5] == "name" and l[4] and wasSeen(name, l[4]) then l.seen = true end end
  return lines
end

-- ------------------------------------------------------------------ verification mode (driver scripts set FM_VERIFY)
-- FM_VERIFY = {player = 1, kinds = "S", extra = {{name, input}}}: perform each move of that player's character of those kinds from the same save
-- state, with the retries, and print "VERIFY <character>|<move>|ok|<try>" or "...|miss"; then quit.

if FM_VERIFY then
  for k, v in pairs(FM_VERIFY.set or {}) do game[k] = v end
  local p = FM_VERIFY.player or 1
  local base = savestate.create()
  savestate.save(base)
  local _, name = character(p == 1 and game.p1 or game.p2)
  local list = {}
  for _, m in ipairs(movesOf(name or "")) do if (FM_VERIFY.kinds or "S"):find(m.k, 1, true) then list[#list + 1] = m end end
  for _, m in ipairs(FM_VERIFY.extra or {}) do list[#list + 1] = { k = m.k or "S", n = m[1], i = m[2], d = m.d } end -- controls: must miss
  print("VERIFY " .. game.name .. ": " .. (name or "?") .. ", " .. #list .. " moves")
  -- learn: the animation words (FM_VERIFY.anim = {P1 address, P2 address}, or a list of such pairs) of every control
  -- input are "normal"; a move is seen when one of its words takes values no control gave, for FM_VERIFY.min frames or
  -- more (the word with the most such frames is kept)
  local learn = FM_VERIFY.anim
  if learn and type(learn[1]) == "number" then learn = { learn } end
  local normal = {}
  if learn then for i = 1, #learn do normal[i] = {} end end
  local function perform(m, after, try)
    savestate.load(base)
    status = { "", "gray", 0 }
    local words = {}
    start(p, m, try)
    local guard, tail = 0, 0
    while (run or tail < after) and guard < 3000 do
      if not run then tail = tail + 1 end
      stepRun() emu.frameadvance() frame = frame + 1 guard = guard + 1
      if FM_VERIFY.shots and FM_VERIFY.shots[guard] and m.k ~= "C" then print(string.format("@png %s_%d_%d", (m.n:gsub("%W", "")), try or 1, guard)) end
      if learn then
        local w = {}
        for i, a in ipairs(learn) do w[i] = game.be and memory.read_u16_be(a[p], game.dom) or memory.read_u16_le(a[p], game.dom) end
        words[#words + 1] = w
      end
    end
    return words
  end
  if learn then
    game.anim = nil
    local controls = FM_VERIFY.controls or { "N", "LP", "HP", "LK", "HK", "BL", "D", "U", "F", "B", "UF", "UB", "D + LP",
      "D + HP", "D + LK", "D + HK", "F + LP", "F + HP", "F + LK", "F + HK", "B + LP", "B + HP", "B + LK", "B + HK", "D + BL",
      "jump", "UB + HK", "U + HK", "UF + LP" }
    -- FM_VERIFY.close: the controls are done close up (in the FINISH window); FM_VERIFY.specials: the character's specials
    -- and throws are controls too, so that a finisher is told from them
    local cs = {}
    for _, c in ipairs(controls) do cs[#cs + 1] = { k = "C", n = c, i = c, d = FM_VERIFY.close and "close" or nil } end
    if FM_VERIFY.specials then
      for _, m in ipairs(movesOf(name or "")) do if m.k == "S" or m.k == "T" then cs[#cs + 1] = { k = "C", n = m.n, i = m.i, d = FM_VERIFY.close and "close" or m.d } end end
    end
    for _, c in ipairs(cs) do
      -- FM_VERIFY.alltries: each control with every timing of TRIES (a button pressed after a direction is a move of its own)
      local ok = pcall(function()
        for t = 1, FM_VERIFY.alltries and #TRIES or 1 do
          for _, w in ipairs(perform(c, FM_VERIFY.tail or 70, t)) do for i, v in ipairs(w) do normal[i][v] = true end end
        end
      end)
      if not ok then print("VERIFY control " .. c.n .. " failed") end
    end
  end
  local okCount = 0
  for _, m in ipairs(list) do
    local ok
    if learn then
      for t = 1, #TRIES do
        local words = perform(m, FINISHERS[m.k] and 150 or 60, t)
        -- per word: the frames with a new value, and the first new value (not 0000, a cleared word, too common to tell a
        -- move by)
        local best, bestNovel, bestFirst = nil, 0, nil
        for i = 1, #learn do
          local novel, first = 0, nil
          for _, w in ipairs(words) do
            if not normal[i][w[i]] then novel = novel + 1 if not first and w[i] ~= 0 then first = w[i] end end
          end
          if first and novel > bestNovel then best, bestNovel, bestFirst = i, novel, first end
        end
        ok = best ~= nil and bestNovel >= (FM_VERIFY.min or 4)
        local value = best and ((best > 1 and (best .. ":") or "") .. string.format("%04X", bestFirst)) or "0000"
        status = { string.format("%s: %d new frames, first %s, try %d", m.n, bestNovel, value, t), "gray", 0 }
        if ok then print(string.format("LEARN %s|%s|%s|%d|%d", name or "?", m.n, value, bestNovel, t)) break end
      end
    else
      perform(m, FM_VERIFY.shots and 200 or 0)
      ok = status[1]:find(": done", 1, true) ~= nil
    end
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
