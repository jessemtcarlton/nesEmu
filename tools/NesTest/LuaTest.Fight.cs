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
    const string Mk1Rom = @"X:\Emulators\Roms\Nintendo - Super Nintendo Entertainment System\Mortal Kombat (USA) (Rev 1).zip";
    const string Mk3Rom = @"X:\Emulators\Roms\Nintendo - Super Nintendo Entertainment System\Mortal Kombat 3 (USA).zip";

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
        bool special = false, thrown = false, holdHit = false;
        void Step()
        {
            var inp = lua.BeforeFrame(driver.BeforeFrame(default));
            core.ApplyInput(inp.ToFrame());
            core.RunFrame();
            while (core.ReadSamples(drain) > 0) { }
            if (holdHit) wr.Poke(0x0C03, 0x0E);
            driver.AfterFrame();
            lua.AfterFrame();
            if (wr.Peek(0x0C03) == 0x0C) special = true;
            if (wr.Peek(0x0E60) == 0xFF) thrown = true;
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

        // a throw from across the screen: Ryu walks in first (the X words close up) and Ken's thrown byte ($7E0E60, the state byte + $5D) reads FF
        int gap0 = Math.Abs(wr.Peek(0x0C07) + wr.Peek(0x0C08) * 256 - (wr.Peek(0x0E07) + wr.Peek(0x0E08) * 256));
        thrown = false;
        Check(Click("Shoulder Throw"), "fight: clicked Shoulder Throw");
        for (int i = 0; i < 400 && !log.Any(l => l.Contains("Shoulder Throw: ", StringComparison.Ordinal)); i++) Step();
        Check(thrown && log.Any(l => l.Contains("Shoulder Throw: done", StringComparison.Ordinal)),
            $"fight: the throw walks in from {gap0} pixels and Ken is thrown (thrown byte seen: {thrown}; {log.LastOrDefault()})");
        for (int i = 0; i < 240; i++) Step();

        // a move that does not come out (the test holds Ryu's state byte at $0E, hit, after every frame) is retried from the
        // save state with the other timings, then reported
        int loads = env.Loads;
        holdHit = true;
        Check(Click("Fireball"), "fight: clicked Fireball again");
        for (int i = 0; i < 1200 && !log.Any(l => l.Contains("Fireball: missed after", StringComparison.Ordinal)); i++) Step();
        holdHit = false;
        Check(log.Any(l => l.Contains("Fireball: missed, rewound, try 2", StringComparison.Ordinal)), "fight: a missed move is rewound and tried again");
        Check(env.Loads - loads == 5 && log.Any(l => l.Contains("Fireball: missed after 6 tries", StringComparison.Ordinal)),
            $"fight: five rewinds (the state loaded {env.Loads - loads} times), then the miss is reported");
        for (int i = 0; i < 60; i++) Step();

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

    /// <summary>The fighting-moves example on the Mortal Kombat cartridge (BEAMRACER_MK1 or the default library path; skipped
    /// without it): a fight (Kano against Sub-Zero) is started headless; a click on Knife Throw performs it and the move is
    /// confirmed by its learned animation word (the word at $7E1997 takes the value LEARNED gives); the finishers are greyed
    /// and refused until the FINISH HIM window byte ($7E0453 = 05) opens, then the header says NOW and a click is taken.</summary>
    static void FightMk1Tests()
    {
        string rom = Environment.GetEnvironmentVariable("BEAMRACER_MK1") ?? Mk1Rom;
        string script = FindUp(Path.Combine("docs", "site", "lua", "examples", "fighting-moves.lua")) ?? "";
        if (!File.Exists(rom) || !File.Exists(script)) { Console.WriteLine("SKIP  fighting-moves.lua on Mortal Kombat: ROM or script not found"); return; }
        var core = EnhanceTest.Open(rom, out string why);
        if (core is not Snes) { Console.WriteLine("SKIP  fighting-moves.lua on Mortal Kombat: not loaded: " + why); return; }
        var view = new OverlayView(1000, 448, 244, 0, 512, 448, 0, 0, 256, 224);
        ScriptMargins.Report(view);
        // the research driver: through the attract screens to the select screen, both players join, both pick the
        // characters under their cursors (Kano and Sub-Zero), then the fight starts (input is read about 200 frames later)
        const string Driver = @"
            local function step(b1, b2, n) for i = 1, (n or 1) do joypad.set(1, b1 or {}) joypad.set(2, b2 or {}) emu.frameadvance() end end
            local function tap(b1, b2, hold, after) step(b1, b2, hold) step(nil, nil, after) end
            local S = { Start = true }
            for k = 1, 8 do step(nil, nil, 150) tap(S, nil, 3, 5) end
            step(nil, nil, 100) tap(S, nil, 6, 60) step(nil, nil, 150)
            for k = 1, 3 do tap(nil, S, 4, 30) end
            step(nil, nil, 60)
            tap({ B = true }, nil, 6, 60) tap(nil, { B = true }, 6, 60)
            step(nil, nil, 1100)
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
        int? holdWindow = null;
        void Step()
        {
            var inp = lua.BeforeFrame(driver.BeforeFrame(default));
            core.ApplyInput(inp.ToFrame());
            core.RunFrame();
            while (core.ReadSamples(drain) > 0) { }
            if (holdWindow is { } v) wr.Poke(0x0453, (byte)v);
            driver.AfterFrame();
            lua.AfterFrame();
        }
        driver.Start(Driver, "driver.lua");
        int guard = 0;
        while (!dlog.Contains("fight") && guard++ < 4000) Step();
        Check(wr.Peek(0x0026) == 1 && wr.Peek(0x0028) == 5, $"mk1: the driver starts Kano against Sub-Zero (characters {wr.Peek(0x0026)}, {wr.Peek(0x0028)})");
        if (!lua.Start(File.ReadAllText(script), "fighting-moves.lua")) { Check(false, "mk1: script starts: " + lua.LastError); return; }
        for (int i = 0; i < 5; i++) Step();
        OverlayCmd? Row(string text) => lua.Overlay.Cmds.Where(c => c.Kind == OverlayKind.Text && c.Text == text && c.Space == OverlaySpace.MarginLeft).Cast<OverlayCmd?>().FirstOrDefault();
        bool Click(string text)
        {
            if (Row(text) is not { } c) return false;
            int x = (int)c.X1 + 4, y = (int)c.Y1 + 4;
            env.MouseVal = new LuaMouse(-1, -1, true, false, false, x, y);
            Step();
            env.MouseVal = new LuaMouse(-1, -1, false, false, false, x, y);
            return true;
        }
        Check(Row("P1: Kano") != null && Row("Knife Throw") != null, "mk1: Kano's moves in the left bar");

        // Knife Throw: confirmed by its learned animation word
        Check(Click("Knife Throw"), "mk1: clicked Knife Throw");
        for (int i = 0; i < 400 && !log.Any(l => l.Contains("Knife Throw: ", StringComparison.Ordinal)); i++) Step();
        Check(log.Any(l => l.Contains("Knife Throw: done", StringComparison.Ordinal)), "mk1: Knife Throw done, seen by its animation word (" + log.LastOrDefault() + ")");
        for (int i = 0; i < 120; i++) Step();

        // finishers: grey and refused outside the FINISH HIM window, taken inside it
        string? head = lua.Overlay.Cmds.Where(c => c.Kind == OverlayKind.Text && c.Space == OverlaySpace.MarginLeft && c.Text != null && c.Text.StartsWith("Finishers", StringComparison.Ordinal)).Select(c => c.Text).FirstOrDefault();
        var heart = Row("Fatality: Heart Rip");
        Check(head == "Finishers (at FINISH HIM)" && heart is { } h && h.Color == 0xFF808080,
            $"mk1: outside the window the finishers are grey under 'Finishers (at FINISH HIM)' ({head}, colour {heart?.Color:X8})");
        Check(Click("Fatality: Heart Rip"), "mk1: clicked Heart Rip");
        Step();
        Check(log.Any(l => l.Contains("Heart Rip: wait for FINISH HIM", StringComparison.Ordinal)), "mk1: a finisher is refused outside the window");
        byte was = wr.Peek(0x0453);
        holdWindow = 5;
        for (int i = 0; i < 3; i++) Step();
        head = lua.Overlay.Cmds.Where(c => c.Kind == OverlayKind.Text && c.Space == OverlaySpace.MarginLeft && c.Text != null && c.Text.StartsWith("Finishers", StringComparison.Ordinal)).Select(c => c.Text).FirstOrDefault();
        Check(head == "Finishers: NOW" && Row("Fatality: Heart Rip")?.Color == 0xFFFFFFFF, "mk1: in the window the header says NOW and the finishers are white (" + head + ")");
        int n = log.Count;
        Check(Click("Fatality: Heart Rip"), "mk1: clicked Heart Rip in the window");
        for (int i = 0; i < 5; i++) Step();
        Check(!log.Skip(n).Any(l => l.Contains("wait for FINISH HIM", StringComparison.Ordinal)), "mk1: the click is taken in the window");
        holdWindow = null;
        wr.Poke(0x0453, was);
        lua.Stop(); driver.Stop();
        ScriptMargins.ResetView();
    }

    // Mortal Kombat 3: a move learned on the second of the game's animation words ("2:0400"), and its FINISH window byte
    static void FightMk3Tests()
    {
        string rom = Environment.GetEnvironmentVariable("BEAMRACER_MK3") ?? Mk3Rom;
        string script = FindUp(Path.Combine("docs", "site", "lua", "examples", "fighting-moves.lua")) ?? "";
        if (!File.Exists(rom) || !File.Exists(script)) { Console.WriteLine("SKIP  fighting-moves.lua on Mortal Kombat 3: ROM or script not found"); return; }
        var core = EnhanceTest.Open(rom, out string why);
        if (core is not Snes) { Console.WriteLine("SKIP  fighting-moves.lua on Mortal Kombat 3: not loaded: " + why); return; }
        var view = new OverlayView(1000, 448, 244, 0, 512, 448, 0, 0, 256, 224);
        ScriptMargins.Report(view);
        // the research driver: Start through the attract screens to the select screen, player 2 joins, both pick the
        // characters under their cursors (player 1's is Shang Tsung), then the fight starts
        const string Driver = @"
            local function step(b1, b2, n) for i = 1, (n or 1) do joypad.set(1, b1 or {}) joypad.set(2, b2 or {}) emu.frameadvance() end end
            local function tap(b1, b2, hold, after) step(b1, b2, hold) step(nil, nil, after) end
            step(nil, nil, 600)
            for k = 1, 6 do tap({ Start = true }, nil, 3, 150) end
            tap(nil, { Start = true }, 3, 150) step(nil, nil, 130)
            tap({ B = true }, nil, 3, 60) tap(nil, { B = true }, 3, 60)
            step(nil, nil, 700)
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
        int? holdWindow = null;
        void Step()
        {
            var inp = lua.BeforeFrame(driver.BeforeFrame(default));
            core.ApplyInput(inp.ToFrame());
            core.RunFrame();
            while (core.ReadSamples(drain) > 0) { }
            if (holdWindow is { } v) wr.Poke(0x39EA, (byte)v);
            driver.AfterFrame();
            lua.AfterFrame();
        }
        driver.Start(Driver, "driver.lua");
        int guard = 0;
        while (!dlog.Contains("fight") && guard++ < 4000) Step();
        Check(wr.Peek(0x39AC) == 0, $"mk3: the driver starts Shang Tsung as player 1 (character {wr.Peek(0x39AC)})");
        if (!lua.Start(File.ReadAllText(script), "fighting-moves.lua")) { Check(false, "mk3: script starts: " + lua.LastError); return; }
        for (int i = 0; i < 5; i++) Step();
        OverlayCmd? Row(string text) => lua.Overlay.Cmds.Where(c => c.Kind == OverlayKind.Text && c.Text == text && c.Space == OverlaySpace.MarginLeft).Cast<OverlayCmd?>().FirstOrDefault();
        bool Click(string text)
        {
            if (Row(text) is not { } c) return false;
            int x = (int)c.X1 + 4, y = (int)c.Y1 + 4;
            env.MouseVal = new LuaMouse(-1, -1, true, false, false, x, y);
            Step();
            env.MouseVal = new LuaMouse(-1, -1, false, false, false, x, y);
            return true;
        }
        Check(Row("P1: Shang Tsung") != null && Row("Fireball") != null, "mk3: Shang Tsung's moves in the left bar");
        Check(Click("Fireball"), "mk3: clicked Fireball");
        for (int i = 0; i < 1500 && !log.Any(l => l.Contains("Fireball: done", StringComparison.Ordinal) || l.Contains("Fireball: missed after", StringComparison.Ordinal)); i++) Step();
        Check(log.Any(l => l.Contains("Fireball: done", StringComparison.Ordinal)), "mk3: Fireball done, seen on the second animation word (" + log.LastOrDefault() + ")");
        for (int i = 0; i < 120; i++) Step();
        string? head = lua.Overlay.Cmds.Where(c => c.Kind == OverlayKind.Text && c.Space == OverlaySpace.MarginLeft && c.Text != null && c.Text.StartsWith("Finishers", StringComparison.Ordinal)).Select(c => c.Text).FirstOrDefault();
        Check(head == "Finishers (at FINISH HIM)", "mk3: outside the window the header waits (" + head + ")");
        byte was = wr.Peek(0x39EA);
        holdWindow = 3;
        for (int i = 0; i < 3; i++) Step();
        head = lua.Overlay.Cmds.Where(c => c.Kind == OverlayKind.Text && c.Space == OverlaySpace.MarginLeft && c.Text != null && c.Text.StartsWith("Finishers", StringComparison.Ordinal)).Select(c => c.Text).FirstOrDefault();
        Check(head == "Finishers: NOW", "mk3: $39EA = 03 opens the window (" + head + ")");
        holdWindow = null;
        wr.Poke(0x39EA, was);
        lua.Stop(); driver.Stop();
        ScriptMargins.ResetView();
    }
}
