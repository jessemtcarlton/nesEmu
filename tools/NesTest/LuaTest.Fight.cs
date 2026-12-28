using NesCore;
using NesCore.Scripting;
using NesCore.Systems;
using SnesCore;

/// <summary>The fighting-moves example's click to run on the Street Fighter II cartridge (BEAMRACER_SF2 or the default library
/// path; skipped without it): a V.S. battle is started headless, a click on a move in player 1's bar (gui.margin's m:mouse,
/// the pointer in the view's pixels) performs it and the game's state byte shows the special; a move that does not come
/// out is retried from the in-memory save state (the state is loaded again on each try); a click while input is blocked
/// (RetroAchievements hardcore) is refused.</summary>
static partial class LuaTest
{
    const string Sf2Rom = @"X:\Emulators\Roms\Nintendo - Super Nintendo Entertainment System\Street Fighter II (USA).zip";

    static void FightTests()
    {
        string rom = Environment.GetEnvironmentVariable("BEAMRACER_SF2") ?? Sf2Rom;
        string script = FindUp(Path.Combine("docs", "site", "lua", "examples", "fighting-moves.lua")) ?? "";
        if (!File.Exists(rom) || !File.Exists(script)) { Console.WriteLine("SKIP  fighting-moves.lua on the cartridge: ROM or script not found"); return; }
        var core = EnhanceTest.Open(rom, out string why);
        if (core is not Snes) { Console.WriteLine("SKIP  fighting-moves.lua: not loaded: " + why); return; }
        // a view with 244-pixel bars on both sides of a 2x picture
        var view = new OverlayView(1000, 448, 244, 0, 512, 448, 0, 0, 256, 224);
        ScriptMargins.Report(view);
        // the driver starts a V.S. battle (Ryu against Ken, both players idle) as the research drivers did
        const string Driver = @"
            local function step(b1, b2) joypad.set(1, b1 or {}) joypad.set(2, b2 or {}) emu.frameadvance() end
            for i = 1, 620 do local b = {} if i % 90 < 3 then b.Start = true end step(b) end
            for i = 1, 30 do step() end
            step({ Down = true }) step() for i = 1, 10 do step() end
            step({ Start = true }) step() for i = 1, 90 do step() end
            step({ Y = true }, { Y = true }) step() for i = 1, 60 do step() end
            for k = 1, 6 do step({ Start = true }, { Start = true }) step() for i = 1, 30 do step() end end
            for i = 1, 700 do step() end
            print('fight')
            while true do step() end";
        var env = new Env { CoreValue = core };
        var driver = new LuaHost(new Nes(), new Env { CoreValue = core });
        var lua = new LuaHost(new Nes(), env);
        var dlog = new List<string>();
        var log = new List<string>();
        driver.ConsoleLine += dlog.Add;
        lua.ConsoleLine += log.Add;
        var drain = new float[65536];
        var wr = core.FindMemory("wram")!;
        bool special = false;
        void Step()
        {
            var inp = lua.BeforeFrame(driver.BeforeFrame(default));
            core.ApplyInput(inp.ToFrame());
            core.RunFrame();
            while (core.ReadSamples(drain) > 0) { }
            driver.AfterFrame();
            lua.AfterFrame();
            if (wr.Peek(0x0C03) == 0x0C) special = true;
        }
        driver.Start(Driver, "driver.lua");
        int guard = 0;
        while (!dlog.Contains("fight") && guard++ < 3000) Step();
        if (!lua.Start(File.ReadAllText(script), "fighting-moves.lua")) { Check(false, "fight: script starts: " + lua.LastError); return; }
        for (int i = 0; i < 5; i++) Step();
        Check(log.Any(l => l.Contains("Street Fighter II (SNES)", StringComparison.Ordinal)), "fight: the script knows the cartridge (" + string.Join(" / ", log) + ")");

        // the bars list the moves in sections; find a move's row and click it
        OverlayCmd? Row(string text) => lua.Overlay.Cmds.Where(c => c.Kind == OverlayKind.Text && c.Text == text && c.Space == OverlaySpace.MarginLeft).Cast<OverlayCmd?>().FirstOrDefault();
        bool Click(string text)
        {
            if (Row(text) is not { } c) return false;
            int x = (int)c.X1 + 4, y = (int)c.Y1 + 4; // the left bar starts at the view's x 0
            env.MouseVal = new LuaMouse(-1, -1, true, false, false, x, y);
            Step();
            env.MouseVal = new LuaMouse(-1, -1, false, false, false, x, y);
            return true;
        }
        Check(Row("Specials") != null && Row("Other") != null, "fight: player 1's bar has the Specials and Other sections");
        Check(Row("P1: Ryu") != null && Row("Fireball") != null, "fight: Ryu's moves in the left bar (Fireball)");

        // a click performs the move: Ryu's state byte goes to $0C (a special) and the script reports it
        special = false;
        Check(Click("Fireball"), "fight: clicked Fireball");
        for (int i = 0; i < 80 && !log.Any(l => l.Contains("Fireball: done", StringComparison.Ordinal)); i++) Step();
        Check(special && log.Any(l => l.EndsWith("Fireball: done", StringComparison.Ordinal)), $"fight: the click performed the Fireball (state $0C seen: {special})");
        for (int i = 0; i < 90; i++) Step();

        // a move that does not come out (a throw from across the screen) is retried from the save state, then reported
        int loads = env.Loads;
        Check(Click("Shoulder Throw"), "fight: clicked Shoulder Throw");
        for (int i = 0; i < 600 && !log.Any(l => l.Contains("Shoulder Throw: missed after", StringComparison.Ordinal)); i++) Step();
        Check(log.Any(l => l.Contains("Shoulder Throw: missed, rewound, try 2", StringComparison.Ordinal)), "fight: a missed move is rewound and tried again");
        Check(env.Loads - loads == 4 && log.Any(l => l.Contains("Shoulder Throw: missed after 5 tries", StringComparison.Ordinal)),
            $"fight: four rewinds (the state loaded {env.Loads - loads} times), then the miss is reported");

        // refused while input is blocked (RetroAchievements hardcore)
        env.WriteBlock = "hardcore mode";
        for (int i = 0; i < 5; i++) Step();
        Check(Click("Dragon Punch"), "fight: clicked Dragon Punch");
        Step();
        Check(log.Any(l => l.Contains("not now: hardcore mode", StringComparison.Ordinal)), "fight: a click is refused in hardcore mode");
        env.WriteBlock = null;
        lua.Stop(); driver.Stop();
        ScriptMargins.ResetView();
    }
}
