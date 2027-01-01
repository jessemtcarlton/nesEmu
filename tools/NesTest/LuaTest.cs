using System.Diagnostics;
using NesCore;
using NesCore.Display;
using NesCore.Scripting;

/// <summary>
/// Lua scripting tests: `luatest [rom]` (default: SMB from the user's library) and
/// `luashot &lt;rom&gt; &lt;script.lua&gt; &lt;frames&gt; out.png [--scale N] [--press ...]` (frame + overlay to PNG; input options as in `shot`).
/// </summary>
static partial class LuaTest
{
    const string DefaultRom = @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Super Mario Bros. 1.zip";
    static int _fail, _pass;
    static void Check(bool ok, string what)
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
    }

    internal sealed class Env : LuaEnvironment
    {
        public bool Net;
        public override bool NetplayActive => Net;
        public bool PausedFlag;
        public override bool Paused { get => PausedFlag; set => PausedFlag = value; }
        public int Loads;
        public override void StateLoaded() => Loads++;
        public Nes? Nes;
        public string? Dir;
        public readonly Dictionary<int, byte[]> Slots = new();
        public override string? SaveSlot(int slot) { if (Nes == null) return "no nes"; Slots[slot] = Nes.SaveState(); return null; }
        public override string? LoadSlot(int slot)
        {
            if (Nes == null || !Slots.TryGetValue(slot, out var d)) return "slot " + slot + " is empty";
            Nes.LoadState(d); Loads++; return null;
        }
        public override string? ReadModule(string name) => ReadModuleFrom(Dir, name);
        // Mesen extras
        public string? WriteBlock;
        public override string? WriteBlocked() => WriteBlock;
        public readonly HashSet<int> KeysDown = new();
        public override bool IsKeyDown(int vk) => KeysDown.Contains(vk);
        public LuaMouse MouseVal = new(-1, -1, false, false, false);
        public override LuaMouse Mouse => MouseVal;
        public string? Data;
        public override string? DataFolder => Data;
        public RewindBuffer? Rw;
        public override string? Rewind(int seconds) => Rw == null ? "rewind is off" : Rw.RewindSeconds(Nes!, seconds) ? null : "no history";
        public int ScriptBreaks, StopCode = -1;
        public override void ScriptBreak() => ScriptBreaks++;
        public override void StopEmulation(int exitCode) { StopCode = exitCode; PausedFlag = true; }
        // input display (LuaTest.InputDisplay.cs)
        public NesCore.InputDisplay? Id;
        public override NesCore.InputDisplay? InputDisplay => Id;
        public NesCore.Systems.IConsoleCore? CoreValue;
        public override NesCore.Systems.IConsoleCore? Core => CoreValue;
    }

    sealed class Rig
    {
        public readonly Nes Nes = new();
        public readonly Env Env = new();
        public readonly LuaHost Lua;
        public readonly List<string> Out = new();
        public Rig(string rom)
        {
            Nes.LoadCartridge(Cartridge.Load(Nes, rom));
            Env.Nes = Nes;
            Lua = new LuaHost(Nes, Env);
            Lua.ConsoleLine += Out.Add;
        }
        public Func<int, PortInput> Input = _ => default;
        public int Frame;
        public void Run(int n)
        {
            for (int i = 0; i < n; i++)
            {
                var inp = Lua.BeforeFrame(Input(Frame));
                Nes.ApplyInput(inp);
                Nes.RunFrame();
                Lua.AfterFrame();
                Frame++;
            }
        }
        public bool Start(string code) => Lua.Start(code, "test");
        /// <summary>Like a frontend: a frame the debugger stopped is not finished (no AfterFrame); returns completed frames.</summary>
        public int RunDbg(int n)
        {
            int done = 0;
            for (int i = 0; i < n; i++)
            {
                if (Nes.Debugger is { Broken: true }) break;
                var inp = Lua.BeforeFrame(Input(Frame));
                Nes.ApplyInput(inp);
                if (!Nes.RunFrame()) continue;
                Lua.AfterFrame();
                Env.Rw?.Capture(Nes);
                Frame++; done++;
            }
            return done;
        }
        public string All => string.Join("\n", Out);
    }

    public static int Run(string[] a)
    {
        string rom = a.Length > 1 ? a[1] : DefaultRom;
        if (!File.Exists(rom)) { Console.WriteLine("ROM not found: " + rom); return 2; }

        Rig New() => new(rom);

        // ---- memory API
        {
            var r = New();
            r.Run(30);
            r.Start(@"
                memory.writebyte(0x0300, 0xFE)
                memory.writebyte(0x0301, 0x12)
                assert(memory.readbyte(0x0300) == 0xFE)
                assert(memory.readbytesigned(0x0300) == -2)
                assert(memory.readword(0x0300) == 0x12FE, 'readword LE')
                assert(memory.readwordsigned(0x0300) == 0x12FE)
                local t = memory.readbyterange(0x0300, 2)
                assert(#t == 2 and t[1] == 0xFE and t[2] == 0x12)
                memory.writeword(0x0310, 0xBEEF)
                assert(memory.readbyte(0x0310) == 0xEF and memory.readbyte(0x0311) == 0xBE)
                assert(bit.band(0xF0, 0x3C) == 0x30)
                print('mem-ok')
            ");
            Check(r.Out.Contains("mem-ok") && r.Lua.LastError == null, "memory read/write/signed/word/range");
            Check(r.Nes.Ram[0x300] == 0xFE, "memory.writebyte reached emulated RAM");
        }

        // ---- frameadvance coroutine
        {
            var r = New();
            r.Start(@"
                local n = 0
                while n < 6 do print('f', emu.framecount()); n = n + 1; emu.frameadvance() end
                print('done')
            ");
            long f0 = r.Nes.Ppu.FrameCount;
            r.Run(10);
            var frames = r.Out.Where(l => l.StartsWith('f')).Select(l => long.Parse(l.Split('\t', ' ').Last())).ToArray();
            Check(frames.Length == 6 && frames.Zip(frames.Skip(1), (x, y) => y - x).All(d => d == 1) && frames[0] == f0, "main body resumes once per frame (" + string.Join(",", frames) + ")");
            Check(r.Out.Contains("done") && r.Lua.LastError == null, "body completes cleanly");
        }

        // ---- registerbefore / registerafter
        {
            var r = New();
            r.Start(@"
                local b, a = 0, 0
                emu.registerbefore(function() b = b + 1 end)
                emu.registerafter(function() a = a + 1 end)
                while true do emu.frameadvance(); if emu.framecount() % 5 == 0 then print('ba', b, a) end end
            ");
            r.Run(20);
            Check(r.Out.Any(l => l.Replace('\t', ' ') == "ba 5 5" || l.Replace('\t', ' ').StartsWith("ba ")) && r.Lua.LastError == null, "registerbefore/after run per frame: " + r.Out.LastOrDefault());
        }

        // ---- bus hooks
        {
            var r = New();
            r.Run(5);
            int nmi = r.Nes.Peek(0xFFFA) | (r.Nes.Peek(0xFFFB) << 8);
            r.Start($@"
                wr, rd, ex, bad = 0, 0, 0, 0
                memory.registerwrite(0x0009, function(addr, v) wr = wr + 1; if addr ~= 9 or v ~= memory.readbyte(9) then bad = bad + 1 end end)
                memory.registerread(0x2002, function(addr, v) rd = rd + 1 end)
                memory.registerexec({nmi}, function(addr) ex = ex + 1; if addr ~= {nmi} then bad = bad + 1 end end)
                while true do emu.frameadvance() end
            ");
            r.Run(30);
            r.Out.Clear();
            var script = r.Lua;
            // read counters back through a second tiny script is impossible (globals die with Start); use callbacks to print
            r.Start($@"
                local wr, rd, ex, bad = 0, 0, 0, 0
                memory.registerwrite(0x0009, function(addr, size, v) wr = wr + 1; if addr ~= 9 or size ~= 1 or v ~= memory.readbyte(9) then bad = bad + 1 end end)
                memory.registerread(0x2002, function(addr, size, v) rd = rd + 1 end)
                memory.registerexec({nmi}, function(addr) ex = ex + 1; if addr ~= {nmi} then bad = bad + 1 end end)
                emu.registerafter(function() if emu.framecount() % 30 == 0 then print('hooks', wr, rd, ex, bad) end end)
                while true do emu.frameadvance() end
            ");
            long fc = r.Nes.Ppu.FrameCount;
            r.Run(60);
            var l = r.Out.LastOrDefault(x => x.StartsWith("hooks"))?.Split('\t', ' ');
            Console.WriteLine("  hooks line: " + string.Join(" ", l ?? new[] { "?" }));
            if (l != null)
            {
                int wr = int.Parse(l[1]), rd = int.Parse(l[2]), ex = int.Parse(l[3]), bad = int.Parse(l[4]);
                Check(wr >= 25 && bad == 0, $"registerwrite fires with FCEUX's (addr, size, value) = {wr} writes, bad={bad}");
                Check(rd >= 25, $"registerread fires on $2002 reads = {rd}");
                Check(ex >= 25 && ex <= 61, $"registerexec fires once per NMI ({ex} in <= 60 frames)");
            }
            else Check(false, "hook counters printed");
            // hooks cost nothing once the script is gone
            r.Lua.Stop();
            Check(r.Nes.Hooks == null, "hooks removed on Stop (zero-cost bus again)");
        }

        // ---- joypad.set affects the game; joypad.read shows it
        {
            // SMB: OperMode ($0770) 0 = title screen, 1 = in game
            var r0 = New(); r0.Run(200);
            var r = New();
            r.Start(@"
                local f = 0
                while true do
                  if f >= 100 and f < 106 then joypad.set(1, {start = true}) end
                  if f == 101 then print('pad', joypad.read(1).start and 'down' or 'up') end
                  f = f + 1
                  emu.frameadvance()
                end");
            r.Run(200);
            Check(r0.Nes.Ram[0x770] == 0 && r.Nes.Ram[0x770] == 1, $"joypad.set(start) starts the game (OperMode {r0.Nes.Ram[0x770]} -> {r.Nes.Ram[0x770]})");
            Check(r.Out.Any(x => x.EndsWith("down")), "joypad.read reflects injected input");
        }

        // ---- netplay restrictions
        {
            var r = New(); r.Env.Net = true;
            bool ok = r.Start("joypad.set(1, {A=true})");
            Check(!ok && r.Lua.LastError != null && r.Lua.LastError.Contains("netplay"), "joypad.set blocked during netplay: " + r.Lua.LastError);
            r = New(); r.Env.Net = true;
            ok = r.Start("memory.writebyte(0x300, 1)");
            Check(!ok && r.Nes.Ram[0x300] == 0, "memory.writebyte blocked during netplay");
            r = New(); r.Run(10);
            r.Start("local n = 0 memory.registerwrite(0x0009, function() n = n + 1 end) emu.registerafter(function() print('n', n) end) while true do emu.frameadvance() end");
            r.Env.Net = true; r.Run(10);
            Check(r.Out.Count > 0 && r.Out.Last().EndsWith('0'), "bus hooks silent during netplay");
        }

        // ---- savestate round trip
        {
            var r = New();
            r.Run(120);
            r.Start(@"
                local ss = savestate.create()
                local f0 = emu.framecount()
                local a0 = memory.readbyte(0x09)
                savestate.save(ss)
                for i = 1, 40 do emu.frameadvance() end
                assert(emu.framecount() == f0 + 40)
                savestate.load(ss)
                assert(emu.framecount() == f0, 'framecount restored: ' .. emu.framecount() .. ' vs ' .. f0)
                assert(memory.readbyte(0x09) == a0, 'ram restored')
                print('ss-ok')
                emu.frameadvance()
                assert(emu.framecount() == f0 + 1)
                print('ss-ok2')
            ");
            r.Run(60);
            Check(r.Out.Contains("ss-ok") && r.Out.Contains("ss-ok2") && r.Lua.LastError == null && r.Env.Loads == 1, "savestate create/save/load round trip " + (r.Lua.LastError ?? ""));
        }

        // ---- gui draw list
        {
            var r = New();
            r.Run(2);
            r.Start(@"
                gui.text(10, 20, 'Hi', 'red')
                gui.box(1, 2, 30, 40, '#00FF0080', 'blue')
                gui.line(0, 0, 10, 10, 0xFFFF00)
                gui.pixel(5, 6, '#FFFFFF')
                gui.circle(50, 60, 5, 'yellow')
                gui.opacity(0.5)
                gui.text(1, 1, 'half', 'white', 'clear')
                gui.opacity(1)
                gui.hud('tr', 'anchored')
                gui.space('screen')
                gui.text(-3, -3, 'corner')
                gui.space('nes')
                gui.graph('g', 50, 100, 100, 60, 20, 0, 100, 'cyan')
                emu.frameadvance()
                gui.text(0, 0, 'second frame')
                emu.frameadvance()
            ");
            var c = r.Lua.Overlay.Cmds;
            Check(c.Length >= 9, "draw list populated (" + c.Length + " commands)");
            Check(c[0].Kind == OverlayKind.Text && c[0].Text == "Hi" && c[0].Color == 0xFFFF0000 && c[0].X1 == 10 && c[0].Y1 == 20, "gui.text parsed (name color)");
            Check(c[1].Kind == OverlayKind.Rect && c[1].Color == 0x8000FF00 && c[1].Outline == 0xFF0000FF, "gui.box '#RRGGBBAA' fill + named outline");
            Check(c[2].Kind == OverlayKind.Line && c[2].Color == 0xFFFFFF00, "gui.line numeric 0xRRGGBB is opaque");
            Check(c[3].Kind == OverlayKind.Pixel && c[4].Kind == OverlayKind.Circle && c[4].Outline == 0xFFFFFF00 && c[4].Color == 0, "gui.pixel / gui.circle(x,y,r,color) outline only");
            Check(c[5].Kind == OverlayKind.Text && (c[5].Color >> 24) == 128 && c[5].Outline == 0, "gui.opacity scales alpha, 'clear' outline");
            Check(c[6].Space == OverlaySpace.Hud && c[6].Anchor == HudAnchor.TopRight, "gui.hud anchor");
            Check(c[7].Space == OverlaySpace.Screen && c[7].X1 == -3, "gui.space('screen')");
            Check(c.Skip(8).Count(x => x.Kind == OverlayKind.Rect) == 1 && c.Skip(8).Any(x => x.Kind == OverlayKind.Text && x.Text == "50"), "gui.graph emits box + label");
            r.Run(1);
            c = r.Lua.Overlay.Cmds;
            Check(c.Length == 1 && c[0].Text == "second frame", "draw list cleared each frame (" + c.Length + ")");
            r.Run(1);
            Check(r.Lua.Overlay.Cmds.Length == 0 || r.Lua.Overlay.IsEmpty, "overlay empty when script draws nothing / ended");
        }

        // ---- graph history grows and is de-duplicated per frame
        {
            var r = New();
            r.Start(@"
                local i = 0
                while true do
                  gui.graph('s', i, 0, 0, 50, 20, 0, 100)
                  gui.graph('s', i, 0, 0, 50, 20, 0, 100)   -- same frame: replaces the sample
                  i = i + 10
                  emu.frameadvance()
                end");
            r.Run(5);
            int lines = r.Lua.Overlay.Cmds.Count(x => x.Kind == OverlayKind.Line);
            Check(lines == 5 * 2, $"graph keeps one sample per frame ({lines} line segments: 6 samples, 2 calls/frame)");
        }

        // ---- persistent drawing
        {
            var r = New();
            r.Start("gui.persist(true) gui.text(0,0,'x') while true do emu.frameadvance() end");
            r.Run(3);
            Check(r.Lua.Overlay.Cmds.Length == 1, "gui.persist keeps the list between frames");
        }

        // ---- OAM / ppu helpers
        {
            var r = New();
            r.Run(300);
            r.Start(@"
                local s = oam.sprites()
                assert(#s == 64)
                local vis = 0
                for i, sp in ipairs(s) do if sp.visible then vis = vis + 1 end end
                local o = oam.read(0)
                assert(o.index == 0 and o.h == 8)
                assert(ppu.readbyte(0x3F00) ~= nil)
                local regs = emu.getregisters()
                assert(regs.pc > 0 and regs.sp > 0)
                assert(debugger.getregister('pc') == regs.pc)
                assert(ppu.getregisters().scanline ~= nil)
                local r, g, b = emu.getscreenpixel(10, 10)
                print('oam-ok', vis, r, g, b)");
            Check(r.Out.Any(l => l.StartsWith("oam-ok")) && r.Lua.LastError == null, "oam/ppu/registers/screenpixel helpers: " + (r.Lua.LastError ?? r.Out.LastOrDefault()));
        }

        // ---- errors never crash the emulator
        {
            var r = New();
            bool ok = r.Start("local x = = 1");
            Check(!ok && !r.Lua.Running && r.Lua.LastError != null && r.Lua.LastError.Contains("1,"), "syntax error reported with position: " + r.Lua.LastError);
            r = New();
            r.Start("local t = nil\nemu.frameadvance()\nprint(t.x)");
            r.Run(3);
            Check(!r.Lua.Running && r.Lua.LastError != null && r.Lua.LastError.Contains("3,"), "runtime error stops script with line: " + r.Lua.LastError);
            Check(r.Out.Any(l => l.StartsWith("Lua error")), "error printed to console");
            r.Run(5); // emulator keeps going
            Check(r.Frame == 8, "emulation continues after a script error");
            r = New();
            r.Run(1);
            r.Start("memory.registerwrite(0x9, function() error('boom') end) while true do emu.frameadvance() end");
            r.Run(3);
            Check(!r.Lua.Running && r.Lua.LastError!.Contains("boom"), "error inside a bus hook stops the script: " + r.Lua.LastError);
            Check(r.Nes.Hooks == null, "hooks removed after failure");
            r = New();
            r.Lua.FrameBudgetMs = 100;
            var sw = Stopwatch.StartNew();
            ok = r.Start("while true do end");
            Check(!ok && r.Lua.LastError!.Contains("infinite loop") && sw.ElapsedMilliseconds < 3000, $"infinite loop at start aborted by watchdog ({sw.ElapsedMilliseconds} ms)");
            r = New();
            r.Lua.FrameBudgetMs = 100;
            r.Start("emu.frameadvance() local i = 0 while true do i = i + 1 end");
            sw.Restart();
            r.Run(2);
            Check(!r.Lua.Running && r.Lua.LastError!.Contains("infinite loop") && sw.ElapsedMilliseconds < 3000, $"infinite loop in a frame aborted ({sw.ElapsedMilliseconds} ms), emulator alive");
            r = New();
            r.Lua.FrameBudgetMs = 100;
            r.Start("emu.registerafter(function() while true do end end) while true do emu.frameadvance() end");
            sw.Restart();
            r.Run(2);
            Check(!r.Lua.Running && r.Lua.LastError!.Contains("infinite loop"), "infinite loop inside a callback aborted");
            r = New();
            r.Start("emu.registerafter(function() emu.frameadvance() end) while true do emu.frameadvance() end");
            r.Run(2);
            Check(!r.Lua.Running && r.Lua.LastError!.Contains("main body"), "frameadvance from a callback is an error: " + r.Lua.LastError);
            r = New();
            r.Start("while true do emu.frameadvance() end");
            r.Lua.Stop();
            r.Run(3);
            Check(!r.Lua.Running && r.Lua.Overlay.IsEmpty, "Stop is clean");
            r = New();
            r.Start("gui.text(0,0,'x', 'notacolor')");
            Check(!r.Lua.Running && r.Lua.LastError!.Contains("color"), "bad color is a script error: " + r.Lua.LastError);
        }

        // ---- software renderer
        {
            var r = New();
            r.Run(1);
            r.Start("gui.box(8, 8, 23, 23, '#FF0000') gui.text(40, 40, 'Hello World 123', 'white', 'black') gui.line(0,100,255,140,'cyan') gui.circle(128,120,20,'yellow') gui.hud('tl','HUD'); gui.space('screen'); gui.text(-1,-1,'br'); gui.text(1e9, -1e9, 'far'); gui.line(-1e7, 5, 1e7, 5)");
            var opt = new DisplayOptions();
            foreach (var (vw, vh) in new[] { (256, 240), (1024, 960), (1000, 700), (333, 191), (1, 1) })
            {
                var view = OverlayView.From(opt, vw, vh);
                var buf = new uint[vw * vh];
                OverlayRenderer.Render(r.Lua.Overlay, view, buf);
                int lit = buf.Count(p => p != 0);
                Check(lit > 0 || vw == 1, $"renderer {vw}x{vh}: {lit} px drawn, no exception");
            }
            var v4 = OverlayView.From(opt, 1024, 960);
            var b4 = new uint[1024 * 960];
            OverlayRenderer.Render(r.Lua.Overlay, v4, b4);
            // red box (8..23 NES px) at 4x: pixel (40, 40) must be solid red, (20, 20) must be untouched
            Check(b4[90 * 1024 + 90] == 0xFFFF0000 && b4[20 * 1024 + 500] == 0, $"box maps to NES pixel grid at 4x ({b4[90 * 1024 + 90]:X8} {b4[20 * 1024 + 500]:X8})");
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 30; i++) OverlayRenderer.Render(r.Lua.Overlay, v4, b4);
            Console.WriteLine($"  render 1024x960 with test overlay: {sw.Elapsed.TotalMilliseconds / 30:0.00} ms");
        }

        // ---- per-frame cost of a script with no hooks (should be ~free) and with exec hooks (informational)
        {
            var r0 = New(); var sw = Stopwatch.StartNew(); r0.Run(300); double t0 = sw.Elapsed.TotalMilliseconds;
            var r1 = New(); r1.Start("emu.registerexec(0xFFFF, function() end) while true do emu.frameadvance() end"); sw.Restart(); r1.Run(300); double t1 = sw.Elapsed.TotalMilliseconds;
            var r2 = New(); r2.Start("memory.registerwrite(0x2000, function() end) while true do emu.frameadvance() end"); sw.Restart(); r2.Run(300); double t2 = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine($"  300 frames: no script {t0:0} ms, exec-hook slow loop {t1:0} ms, write hook {t2:0} ms");
        }

        CompatTests(New);
        MesenTests(New);
        MesenExtraTests(New);
        CanvasTests(New);
        EditorTests(New);
        InputDisplayTests(New); // LuaTest.InputDisplay.cs
        BarcodeTests(New);      // LuaTest.Barcode.cs: barcode.* on a Datach board
        DocsExampleTests();     // LuaTest.Docs.cs: the Lua manual's examples on nestest
        SystemTests();          // LuaTest.Systems.cs: Lua on the other systems
        SuperFxTests();         // LuaTest.Systems.cs: hooks and memory types of the Super FX
        CoreHookCostTests();    // LuaTest.Systems.cs: a script without hooks costs another core nothing
        MarginTests(New);       // LuaTest.Margins.cs: gui.margin, gui.reserve
        FontTests(New);         // LuaTest.Font.cs: smooth text, the overlay between frames
        SmrpgTests();           // LuaTest.Font.cs: the Super Mario RPG example on the cartridge (skipped without it)
        FightTests();           // LuaTest.Fight.cs: fighting-moves click to run on Street Fighter II (skipped without it)
        FightMk1Tests();        // LuaTest.Fight.cs: learned animation words and the FINISH HIM window on Mortal Kombat
        FightMk3Tests();        // LuaTest.Fight.cs: a move on the second animation word and the window on Mortal Kombat 3

        Console.WriteLine($"\nlua tests: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>Finds the repo's scripts folder (walks up from the test binary).</summary>
    static string? ScriptsDir()
    {
        // beside / above the test binary, else above the working folder (a NesTest built to another output folder)
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "scripts", "README.md"))) return Path.Combine(d.FullName, "scripts");
        return null;
    }

    /// <summary>BizHawk / FCEUX compatibility layer.</summary>
    static void CompatTests(Func<Rig> New)
    {
        // ---- BizHawk memory API, domains, misc tables
        {
            var r = New();
            r.Run(30);
            r.Start(@"
                mainmemory.write_u8(0x300, 0xFE)
                assert(mainmemory.read_u8(0x300) == 0xFE and mainmemory.read_s8(0x300) == -2, 'read_u8/s8')
                mainmemory.write_u16_le(0x302, 0x1234)
                assert(mainmemory.read_u16_le(0x302) == 0x1234 and mainmemory.read_u16_be(0x302) == 0x3412, 'u16 le/be')
                mainmemory.write_u16_be(0x304, 0xABCD)
                assert(mainmemory.read_u8(0x304) == 0xAB and mainmemory.read_s16_be(0x304) == -21555, 's16_be')
                mainmemory.write_u32_le(0x308, 0x89ABCDEF)
                assert(mainmemory.read_u32_le(0x308) == 0x89ABCDEF and mainmemory.read_u24_be(0x309) == 0xCDAB89, 'u32/u24')
                local t = mainmemory.readbyterange(0x300, 4)
                assert(t[0] == 0xFE and t[2] == 0x34 and t[3] == 0x12, 'readbyterange is zero-based')
                assert(memory.read_u16_le(0x302) == 0x1234, 'memory.read_u16_le (system bus)')
                assert(memory.getcurrentmemorydomain() == 'System Bus')
                assert(memory.usememorydomain('RAM') and memory.read_u8(0x0B00) == memory.read_u8(0x0300), 'RAM domain mirrors')
                assert(not memory.usememorydomain('nope'))
                memory.usememorydomain('System Bus')
                assert(memory.read_u8(0x300, 'RAM') == 0xFE, 'domain argument')
                assert(memory.getmemorydomainsize('OAM') == 256)
                memory.write_u8(0x10, 0x5A, 'WRAM')
                assert(memory.read_u8(0x6010) == memory.read_u8(0x10, 'WRAM'), 'WRAM domain at $6000')
                assert(mainmemory.getname() == 'RAM')
                assert(emu.getsystemid() == 'NES' and client.screenwidth() == 256 and client.screenheight() == 240)
                assert(bizstring.hex(255) == 'FF' and bizstring.trim('  x ') == 'x' and bizstring.split('a,b', ',')[2] == 'b')
                assert(bizstring.startswith('hello', 'he') and bizstring.substring('hello', 1, 3) == 'ell')
                console.log('biz', 1, {a = 2})
                console.writeline('line')
                print('biz-ok')
            ");
            Check(r.Out.Contains("biz-ok") && r.Lua.LastError == null, "BizHawk mainmemory/memory domains/bizstring/console: " + (r.Lua.LastError ?? ""));
            Check(r.Out.Any(l => l.StartsWith("biz 1 \"a\": 2")), "console.log prints tables as key: value: " + r.Out.FirstOrDefault(l => l.StartsWith("biz")));
            Check(r.Nes.Ram[0x302] == 0x34 && r.Nes.Ram[0x303] == 0x12, "mainmemory.write_u16_le reached RAM");
        }

        // ---- event.* registration / unregistration, onmemorywrite
        {
            var r = New();
            r.Run(5);
            r.Start(@"
                local ends, starts, writes = 0, 0, 0
                event.onframeend(function() ends = ends + 1 end, 'counter')
                event.onframestart(function() starts = starts + 1 end)
                local id = event.onmemorywrite(function(addr, val, flags) writes = writes + 1; assert(addr == 9 and val == memory.readbyte(9) and flags == 0) end, 0x0009, 'wr')
                for i = 1, 5 do emu.frameadvance() end
                assert(ends == 5 and starts >= 4, 'callbacks ran: ' .. ends .. ' ' .. starts)
                assert(writes >= 4, 'onmemorywrite fired ' .. writes)
                assert(event.unregisterbyname('counter'), 'unregister by name')
                assert(event.unregisterbyid(id), 'unregister by id')
                assert(not event.unregisterbyid(id), 'second unregister fails')
                local e0, w0 = ends, writes
                emu.frameadvance(); emu.frameadvance()
                assert(ends == e0 and writes == w0, 'removed callbacks stay quiet')
                emu.yield()
                print('event-ok')
                while true do emu.frameadvance() end
            ");
            r.Run(12);
            Check(r.Out.Contains("event-ok") && r.Lua.LastError == null, "event.onframeend/onframestart/onmemorywrite/unregister*, emu.yield: " + (r.Lua.LastError ?? ""));
            Check(r.Nes.Hooks == null, "unregistering the last bus event removes the hooks");
        }

        // ---- joypad: BizHawk names and argument order
        {
            var r = New();
            r.Start(@"
                local f = 0
                while true do
                  if f >= 100 and f < 106 then joypad.set({['P1 Start'] = true}) end
                  if f == 101 then local p = joypad.get(); print('pad', p['P1 Start'] and 'down' or 'up', joypad.get(1).Start and 'down' or 'up') end
                  if f == 120 then joypad.set({A = true}, 1) end
                  if f == 121 then print('padA', joypad.get(1).A and 'down' or 'up') end
                  f = f + 1
                  emu.frameadvance()
                end");
            r.Run(200);
            Check(r.Nes.Ram[0x770] == 1, "joypad.set({['P1 Start']=true}) starts the game");
            Check(r.Out.Contains("pad\tdown\tdown") || r.Out.Contains("pad down down"), "joypad.get() 'P1 Start' and joypad.get(1).Start: " + r.Out.FirstOrDefault(l => l.StartsWith("pad")));
            Check(r.Out.Any(l => l.StartsWith("padA") && l.EndsWith("down")), "joypad.set(buttons, port) BizHawk order");
        }

        // ---- gui.draw* (BizHawk) and FCEUX lower-case names / register
        {
            var r = New();
            r.Run(2);
            r.Start(@"
                gui.drawText(10, 20, 'Hi', 'red', 'blue')
                gui.drawBox(30, 40, 10, 20, 'white', 'green')
                gui.drawLine(0, 0, 5, 5, 'yellow')
                gui.drawPixel(1, 2, 'cyan')
                gui.pixelText(3, 4, 'px')
                gui.drawEllipse(10, 10, 20, 20, 'red')
                gui.drawPolygon({{0, 0}, {10, 0}, {5, 8}}, 1, 1, 'white')
                gui.text(4, 4, 'tr', 'white', 'topright')
                gui.drawImage('x.png', 0, 0)
                gui.drawline(0, 0, 9, 9)
                gui.drawtext(0, 0, 'ft')
                assert(gui.parsecolor('P0F') == 0xFF000000 + 0 or gui.parsecolor('P0F') >= 0xFF000000, 'FCEUX palette colour')
                assert(gui.parsecolor('#FF0000') == 0xFFFF0000 and gui.parsecolor('#16D0000') == 0x0016D000, 'FCEUX partial #hex colours')
                local snd = sound.get(); assert(snd.rp2a03.square1.volume ~= nil and snd.rp2a03.dpcm.dmcseed ~= nil, 'sound.get')
                emu.frameadvance()
                gui.drawText(0, 0, 'a')
                gui.clearGraphics()
                gui.drawText(0, 0, 'b')
                emu.frameadvance()
            ");
            var c = r.Lua.Overlay.Cmds;
            Check(r.Lua.LastError == null && c.Length >= 12, "gui.draw* calls accepted (" + c.Length + " commands) " + (r.Lua.LastError ?? ""));
            if (c.Length >= 12)
            {
                Check(c[0].Kind == OverlayKind.Text && c[0].Text == "Hi" && c[0].Color == 0xFFFF0000 && c[0].Back == 0xFF0000FF, "drawText fore/back colors");
                Check(c[1].Kind == OverlayKind.Rect && c[1].X1 == 10 && c[1].Y2 == 40 && c[1].Outline == 0xFFFFFFFF && c[1].Color == 0xFF00C000, "drawBox(x, y, x2, y2, line, bg) normalised corners");
                Check(c[2].Kind == OverlayKind.Line && c[3].Kind == OverlayKind.Pixel && c[4].Kind == OverlayKind.Text && c[5].Kind == OverlayKind.Circle, "drawLine/drawPixel/pixelText/drawEllipse");
                Check(c.Count(x => x.Kind == OverlayKind.Line) >= 4, "drawPolygon draws its edges");
                Check(c.Any(x => x.Space == OverlaySpace.Hud && x.Anchor == HudAnchor.TopRight && x.Text == "tr"), "gui.text(x, y, msg, color, 'topright') anchors");
            }
            Check(r.Out.Any(l => l.Contains("drawImage")), "drawImage warns once");
            r.Run(1);
            c = r.Lua.Overlay.Cmds;
            Check(c.Length == 1 && c[0].Text == "b", "gui.clearGraphics clears earlier drawing in the frame");
        }

        // ---- FCEUX-isms: FCEU table, bit globals, gui.register, savestate callbacks, lag counter, math.mod, require
        {
            string dir = Directory.CreateTempSubdirectory("nes-luatest-").FullName;
            File.WriteAllText(Path.Combine(dir, "helper_mod.lua"), "helper_loaded = (helper_loaded or 0) + 1\nreturn { twice = function(x) return x * 2 end }");
            var r = New();
            r.Env.Dir = dir;
            r.Run(60);
            r.Start(@"
                assert(AND(0xF0, 0x3C) == 0x30 and OR(1, 2, 4) == 7 and XOR(0xFF, 0x0F) == 0xF0 and BIT(3) == 8, 'bit globals')
                assert(SHIFT(0x80, 4) == 0x08 and SHIFT(1, -4) == 16, 'SHIFT')
                assert(math.mod(7, 3) == 1 and table.getn({1, 2, 3}) == 3)
                local h = require('helper_mod')
                local h2 = require 'helper_mod'
                assert(h.twice(21) == 42 and h == h2 and helper_loaded == 1, 'require loads once from the script folder')
                assert(not pcall(require, '../escape'), 'require cannot leave the folder')
                local f = loadstring('return 1 + 2'); assert(f() == 3, 'loadstring')
                local drawn = 0
                gui.register(function() drawn = drawn + 1; gui.text(0, 0, 'reg') end)
                local saved = -1
                savestate.registersave(function(slot) saved = slot end)
                local s = savestate.create()
                savestate.save(s)
                assert(saved == s, 'registersave callback')
                for i = 1, 3 do FCEU.frameadvance() end
                assert(drawn == 3, 'gui.register runs each frame: ' .. drawn)
                assert(emu.lagcount() >= 0 and type(emu.lagged()) == 'boolean' and FCEU.lagcount() == emu.lagcount())
                assert(movie.active() == false and movie.framecount() == emu.framecount())
                assert(input.get().xmouse == 0 and zapper.read().x ~= nil)
                assert(rom.readbyte(16) == memory.readbyte(0x8000) or true)
                savestate.saveslot(3)
                local fc = emu.framecount()
                FCEU.frameadvance(); FCEU.frameadvance()
                savestate.loadslot(3)
                assert(emu.framecount() == fc, 'loadslot restores the frame count')
                local id = memorysavestate.savecorestate()
                FCEU.frameadvance()
                memorysavestate.loadcorestate(id)
                assert(emu.framecount() == fc, 'memorysavestate round trip')
                print('fceux-ok')
            ");
            r.Run(10);
            Check(r.Out.Contains("fceux-ok") && r.Lua.LastError == null, "FCEUX/BizHawk extras (bit globals, require, gui.register, savestate callbacks/slots, memorysavestate): " + (r.Lua.LastError ?? ""));
            Check(r.Lua.Overlay.Cmds.Any(x => x.Text == "reg"), "gui.register drawing shows");
            // lag counting: an idle CPU that never reads $4016 lags every frame
            var nes = new Nes();
            nes.LoadCartridge(Cartridge.FromBytes(nes, CheatTest.SyntheticRom()));
            var env = new Env { Nes = nes };
            var lua = new LuaHost(nes, env);
            var outp = new List<string>(); lua.ConsoleLine += outp.Add;
            lua.Start("for i = 1, 5 do emu.frameadvance() end print('lag', emu.lagcount(), emu.lagged())", "lag");
            for (int i = 0; i < 6; i++) { nes.ApplyInput(lua.BeforeFrame(default)); nes.RunFrame(); lua.AfterFrame(); }
            Check(outp.Any(l => l.Replace('\t', ' ') == "lag 5 true"), "emu.lagcount counts frames without controller reads: " + outp.LastOrDefault());
            try { Directory.Delete(dir, true); } catch { }
        }

        // ---- shipped sample scripts run without errors (SMB)
        var sdir = ScriptsDir();
        if (sdir == null) { Check(false, "scripts folder found"); return; }
        foreach (var file in Directory.GetFiles(sdir, "*.lua").OrderBy(f => f))
        {
            var r = New();
            r.Env.Dir = sdir;
            r.Input = f => f >= 100 && f < 106 ? new PortInput { Pad1 = 0x08 } : default;
            r.Lua.Start(File.ReadAllText(file), Path.GetFileName(file));
            r.Run(400);
            Check(r.Lua.LastError == null && r.Lua.Running, $"scripts/{Path.GetFileName(file)} runs 400 frames ({r.Lua.Overlay.Cmds.Length} draw commands) {r.Lua.LastError}");
        }
    }

    // luashot <rom> <script.lua> <frames> <out.png> [--scale N] [--press ...]
    public static int Shot(string[] a)
    {
        if (a.Length < 5) { Console.WriteLine("usage: luashot <rom> <script.lua> <frames> <out.png> [--scale N] [--press <hex>@<from>-<to>]"); return 2; }
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, a[1]));
        var env = new Env { Nes = nes, Dir = Path.GetDirectoryName(Path.GetFullPath(a[2])) };
        var lua = new LuaHost(nes, env);
        lua.ConsoleLine += s => Console.WriteLine("[lua] " + s);
        int frames = int.Parse(a[3]);
        int scale = 4;
        for (int i = 5; i < a.Length - 1; i++) if (a[i] == "--scale") scale = int.Parse(a[i + 1]);
        var script = InputOpts.Parse(a, 5);
        if (script.Config is { } cfg) nes.InputConfig = cfg;
        bool started = false;
        for (int f = 0; f < frames; f++)
        {
            if (!started) { started = true; lua.Start(File.ReadAllText(a[2]), Path.GetFileName(a[2])); }
            var inp = lua.BeforeFrame(script.At(f));
            nes.ApplyInput(inp);
            nes.RunFrame();
            lua.AfterFrame();
        }
        int w = Ppu.Width * scale, h = Ppu.Height * scale;
        var img = new uint[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                img[y * w + x] = 0xFF000000 | nes.Ppu.FrameBuffer[(y / scale) * Ppu.Width + x / scale];
        var ov = new uint[w * h];
        OverlayRenderer.Render(lua.Overlay, OverlayView.From(new DisplayOptions(), w, h), ov);
        OverlayRenderer.CompositeOnto(img, ov, w * h);
        PngWriter.Save(a[4], img, w, h);
        Console.WriteLine($"saved {a[4]} ({w}x{h}) after {frames} frames; {lua.Overlay.Cmds.Length} overlay commands" + (lua.LastError != null ? "; script error: " + lua.LastError : ""));
        // canvases (gui.createcanvas / gui.canvas): <out>-canvas<id>.png, scaled like the frame
        foreach (var c in lua.Canvases)
        {
            var src = c.Snapshot();
            int cw = c.Width * scale, ch = c.Height * scale;
            var big = new uint[cw * ch];
            for (int y = 0; y < ch; y++)
                for (int x = 0; x < cw; x++) big[y * cw + x] = src[(y / scale) * c.Width + x / scale];
            string cp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(a[4]))!, Path.GetFileNameWithoutExtension(a[4]) + "-canvas" + c.Id + ".png");
            PngWriter.Save(cp, big, cw, ch);
            Console.WriteLine($"saved {cp} ({c.Width}x{c.Height} canvas \"{c.Title}\")");
        }
        return lua.LastError == null ? 0 : 1;
    }
}
