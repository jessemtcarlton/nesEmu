using GbaCore;
using GbCore;
using MdCore;
using NesCore;
using NesCore.Scripting;
using NesCore.Systems;
using PceCore;
using SmsCore;
using SnesCore;

/// <summary>Lua on systems other than the NES (LuaHost.Systems.cs): memory domains and the default domain, reads and writes
/// (blocked in hardcore and netplay), joypad.set / read with the system's own button names, savestates, the frame count, the
/// picture size, the NES-only functions' error, bus hooks (the Game Boy's) or their "not on this system" error, and the script
/// stopping when another system's game is loaded but carrying on with another game of its own system. Test programs come from
/// testroms (fetched by scripts/fetch-*-testroms.sh); a missing one is skipped.</summary>
static partial class LuaTest
{
    sealed class CoreRig
    {
        public readonly IConsoleCore Core;
        public readonly Env Env = new();
        public readonly LuaHost Lua;
        public readonly List<string> Out = new();
        public CoreRig(IConsoleCore core)
        {
            Core = core;
            Env.CoreValue = core;
            Lua = new LuaHost(new Nes(), Env);
            Lua.ConsoleLine += Out.Add;
        }
        public void Run(int n)
        {
            for (int i = 0; i < n; i++)
            {
                var inp = Lua.BeforeFrame(default);
                Env.CoreValue!.ApplyInput(inp.ToFrame());
                Env.CoreValue.RunFrame();
                Lua.AfterFrame();
            }
        }
        public string Err => Lua.LastError ?? "";
        public bool Start(string name, string code) => Lua.Start(code, name);
    }

    /// <summary>Test cores: name, a maker, the expected domains, the BizHawk system id, a work-RAM domain and address to poke,
    /// and a button of port 1.</summary>
    static IEnumerable<(string Name, Func<IConsoleCore> Make, string[] Domains, string Id, string Ram, int Addr, string Button)> LuaTestCores()
    {
        string? T(params string[] p) => FindUp(Path.Combine(["testroms", .. p]));
        if ((T("snes", "peterlemon", "SPC700", "Twinkle", "Twinkle.sfc") ?? T("snes", "gilyon", "spctest", "spctest.sfc")) is { } snes)
        {
            var d = File.ReadAllBytes(snes);
            yield return ("Super NES", () => { var s = new Snes { SampleRate = 48000 }; s.Load(d); return s; },
                ["System Bus", "WRAM", "VRAM", "CGRAM", "OAM", "APURAM"], "SNES", "WRAM", 0x1F000, "Start");
        }
        else Console.WriteLine("SKIP  lua on the Super NES: testroms/snes not found");
        if (T("gba", "jsmolka", "nes", "nes.gba") is { } gba)
        {
            var d = File.ReadAllBytes(gba);
            yield return ("Game Boy Advance", () => { var g = new Gba { SampleRate = 48000, RtcStartTime = 1700000000 }; g.Load(d); return g; },
                ["System Bus", "EWRAM", "IWRAM"], "GBA", "EWRAM", 0x3F000, "Start");
        }
        else Console.WriteLine("SKIP  lua on the Game Boy Advance: testroms/gba not found");
        if (T("gb", "blargg", "dmg_sound", "dmg_sound", "dmg_sound.gb") is { } gb)
        {
            var d = File.ReadAllBytes(gb);
            yield return ("Game Boy", () => { var g = new GameBoy { RequestedModel = GbModel.Dmg, SampleRate = 48000 }; g.Load(d, null); return g; },
                ["System Bus", "WRAM", "HRAM"], "GB", "WRAM", 0x1F00, "Start");
        }
        else Console.WriteLine("SKIP  lua on the Game Boy: testroms/gb not found");
        if (T("md", "240p", "240pSuite-1.21.bin") is { } md)
        {
            var d = MdCartridge.Normalize(File.ReadAllBytes(md));
            yield return ("Mega Drive", () => { var m = new Md { SampleRate = 48000, RegionOverride = MdRegion.Usa }; m.Load(d, "240pSuite.bin"); return m; },
                ["System Bus", "RAM", "Z80RAM"], "GEN", "RAM", 0xF000, "Start");
        }
        else Console.WriteLine("SKIP  lua on the Mega Drive: testroms/md not found");
        if (T("sms", "vdptest", "VDPTEST.sms") is { } sms)
        {
            var d = File.ReadAllBytes(sms);
            yield return ("Master System", () => { var s = new Sms { SampleRate = 48000 }; s.Load(d, SmsModel.MasterSystem, "VDPTEST.sms"); return s; },
                ["System Bus", "RAM"], "SMS", "RAM", 0x1000, "1");
            yield return ("Game Gear", () => { var s = new Sms { SampleRate = 48000 }; s.Load(d, SmsModel.GameGear, "VDPTEST.sms"); return s; },
                ["System Bus", "RAM"], "GG", "RAM", 0x1000, "Start");
        }
        else Console.WriteLine("SKIP  lua on the Master System / Game Gear: testroms/sms not found");
        var card = PceTestCard.Build();
        yield return ("PC Engine", () => { var p = new Pce { SampleRate = 48000 }; p.Load(card, false, "test card (Japan).pce"); return p; },
            ["System Bus", "RAM"], "PCE", "RAM", 0x1000, "Run");
    }

    static void SystemTests()
    {
        foreach (var (name, make, domains, id, ram, addr, button) in LuaTestCores())
        {
            var core = make();
            var r = new CoreRig(core);
            var space = core.Memory.First(m => string.Equals(m.Name, ram, StringComparison.OrdinalIgnoreCase));
            var bus = core.FindMemory(MemoryKind.Bus);
            r.Run(10);
            string want = string.Join(",", domains.Select(d => "'" + d + "'"));
            r.Start(name, $@"
                local list = memory.getmemorydomainlist()
                local have = {{}}
                for _, n in pairs(list) do have[n] = true end
                for _, n in ipairs({{{want}}}) do assert(have[n], 'domain ' .. n .. ' missing: ' .. table.concat(list, ', ')) end
                assert(memory.getcurrentmemorydomain() == 'System Bus', 'default domain ' .. memory.getcurrentmemorydomain())
                assert(emu.getsystemid() == '{id}', 'system id ' .. emu.getsystemid())
                assert(gui.screenwidth() == {core.FrameWidth} and gui.screenheight() == {core.FrameHeight}, 'picture ' .. gui.screenwidth() .. 'x' .. gui.screenheight())
                memory.writebyte({addr}, 0x5A, '{ram}')
                assert(memory.readbyte({addr}, '{ram}') == 0x5A, 'write / read back')
                memory.usememorydomain('{ram}')
                assert(memory.readbyte({addr}) == 0x5A and mainmemory.read_u8 ~= nil, 'usememorydomain')
                memory.usememorydomain('System Bus')
                print('bus0=' .. memory.readbyte(0))
                local regs = emu.getregisters()
                assert(regs.pc ~= nil and memory.getregister('pc') == regs.pc, 'emu.getregisters / memory.getregister pc')
                assert(type(ppu.getregisters().frameCount) == 'number', 'ppu.getregisters frameCount')
                assert(type(emu.lagcount()) == 'number', 'emu.lagcount')
                assert(rom.size() == {RomSize(core)} and (rom.size() == 0 or rom.readbyte(0) == {RomByte0(core)}), 'rom.size / rom.readbyte: ' .. rom.size())
                local ok, e = pcall(joypad.set, 1, {{ NoSuchButton = true }})
                assert(not ok and tostring(e):find('no button'), 'unknown button: ' .. tostring(e))
                local fc = emu.framecount()
                local s = savestate.create()
                savestate.save(s)
                memory.writebyte({addr}, 0xA5, '{ram}')
                savestate.load(s)
                assert(memory.readbyte({addr}, '{ram}') == 0x5A, 'savestate restores memory')
                joypad.set(1, {{ ['{button}'] = true }})
                emu.frameadvance()
                assert(joypad.read(1)['{button}'] == true, 'joypad.set / read with the system names')
                emu.frameadvance()
                assert(emu.framecount() == fc + 2, 'framecount ' .. fc .. ' -> ' .. emu.framecount())
                print('core-ok')
                while true do emu.frameadvance() end");
            bool poked = space.Peek(addr) == 0x5A; // the script ran up to its first frameadvance
            string bus0 = "bus0=" + (bus?.Peek(0) ?? -1);
            r.Run(4);
            Check(r.Out.Contains("core-ok") && r.Lua.LastError == null && poked, $"lua on the {name}: domains, read / write, savestate, joypad names, framecount, NES-only errors {r.Err}");
            Check(r.Out.Contains(bus0), $"lua on the {name}: the default domain is the CPU bus ({string.Join(" ", r.Out.Where(l => l.StartsWith("bus0", StringComparison.Ordinal)))})");

            // writes are blocked in hardcore and netplay
            r.Env.WriteBlock = "off in hardcore mode";
            r.Lua.Stop();
            r.Start(name, $"local ok, e = pcall(memory.writebyte, {addr}, 1, '{ram}') assert(not ok and tostring(e):find('hardcore'), tostring(e)) print('block-ok')");
            Check(r.Out.Contains("block-ok"), $"lua on the {name}: writes blocked in hardcore {r.Err}");
            r.Env.WriteBlock = null;

            // bus hooks on every processor (each by its cpuType), then off again
            r.Lua.Stop(); r.Out.Clear();
            HookTests(name, make);
            MesenSystemTests(r, name, core, ram, addr, button);

            // another game of the same system: the script carries on; another system: it stops
            r.Lua.Stop(); r.Out.Clear();
            r.Start(name, "while true do emu.frameadvance() end");
            r.Run(2);
            var again = make();
            r.Lua.GameLoading(again.System);
            r.Env.CoreValue = again;
            r.Run(2);
            Check(r.Lua.Running, $"lua on the {name}: the script carries on when another {name} game is loaded");
            r.Lua.GameLoading(ConsoleSystem.Nes);
            Check(!r.Lua.Running && r.Out.Any(l => l.Contains("written for " + ConsoleSystems.Name(again.System), StringComparison.Ordinal)), $"lua on the {name}: the script stops when a NES game is loaded [{string.Join(" | ", r.Out)}]");
        }
    }
}

static partial class LuaTest
{
    static int RomSize(IConsoleCore core) => (core as IScriptCore)?.ScriptRom.Length ?? 0;
    static int RomByte0(IConsoleCore core) => (core as IScriptCore)?.ScriptRom is { Length: > 0 } r ? r.Span[0] : 0;

    /// <summary>Read, write and exec hooks on each of the core's processors: the main one's fire in two frames (writes, reads and
    /// thousands of instructions), every processor's take a cpu argument, the reported address is inside the range asked for,
    /// a read hook that returns a value is called with the size, and removing the hooks takes the core's hook away (zero cost).</summary>
    static void HookTests(string name, Func<IConsoleCore> make)
    {
        var core = make(); // from power on: some test programs stop writing once they are set up
        var r = new CoreRig(core);
        var cpus = ((IScriptCore)core).ScriptCpus;
        string others0 = string.Join(", ", cpus.Skip(1).Select(c => "'" + c.Type + "'"));
        r.Start(name, @"
            local n, rd, x, bad = 0, 0, 0, 0
            local max = 0x100000000
            memory.registerwrite(0, max, function(a) n = n + 1 if a < 0 or a >= max then bad = bad + 1 end end)
            memory.registerread(0, max, function() rd = rd + 1 end)
            memory.registerexec(0, max, function() x = x + 1 end)
            local other = {}
            for _, t in ipairs({" + others0 + @"}) do
              assert(emu.cpuType[t] ~= nil, 'emu.cpuType.' .. t)
              other[t] = 0
              memory.registerexec(0, max, function() other[t] = other[t] + 1 end, t)
            end
            local f = 0
            repeat emu.frameadvance() f = f + 1 until f >= 2 and n > 0 and rd > 0 or f >= 40
            print('hooks', n, rd, x, bad)
            for t, c in pairs(other) do print('cpu', t, c) end
            memory.registerwrite(0, max, nil) memory.registerread(0, max, nil) memory.registerexec(0, max, nil)
            for t in pairs(other) do memory.registerexec(0, max, nil, t) end
            local ok, e = pcall(memory.registerexec, 0, function() end, 'nosuchcpu')
            assert(not ok and tostring(e):find('nosuchcpu'), 'unknown cpu: ' .. tostring(e))
            print('hooks-off')");
        bool hooked = cpus.All(c => c.Hooked); // the script waits in its first frameadvance with every hook on
        r.Run(42);
        Check(hooked, $"lua on the {name}: every processor gets a hook while the script hooks it ({string.Join(", ", cpus.Where(c => !c.Hooked).Select(c => c.Type))})");
        var line = r.Out.FirstOrDefault(l => l.StartsWith("hooks\t", StringComparison.Ordinal))?.Split('\t');
        Check(line != null && int.Parse(line[1]) > 0 && int.Parse(line[2]) > 0 && int.Parse(line[3]) > 100 && line[4] == "0" && r.Lua.LastError == null,
            $"lua on the {name}: write, read and exec hooks fire on the {cpus[0].Name} ({string.Join(" ", line ?? [])}) {r.Err}");
        var others = r.Out.Where(l => l.StartsWith("cpu\t", StringComparison.Ordinal)).ToList();
        Check(others.Count == cpus.Count - 1 && others.All(l => !l.StartsWith("cpu\tspc\t", StringComparison.Ordinal) || !l.EndsWith("\t0", StringComparison.Ordinal)),
            $"lua on the {name}: an exec hook on each other processor, the SPC700's fires ({string.Join(" | ", others)})");
        Check(r.Out.Contains("hooks-off"), $"lua on the {name}: hooks removed, unknown cpu named in the error {r.Err}");
        Check(cpus.All(c => !c.Hooked), $"lua on the {name}: no processor keeps a hook once the script removes them (zero cost)");
        r.Lua.Stop();
    }

    /// <summary>The Mesen API on another system: the system's memory type for its work RAM (Mesen 2's name) reads and writes the
    /// same bytes as the domain, emu.getState has the main processor's registers, emu.memType names the system's types in its
    /// error, a memory callback on the work RAM memory type fires, Lua 5.3 operators work, and io.open is refused here.</summary>
    static void MesenSystemTests(CoreRig r, string name, IConsoleCore core, string ram, int addr, string button)
    {
        string type = core.System switch
        {
            ConsoleSystem.SuperNes => "snesWorkRam", ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor => "gbWorkRam",
            ConsoleSystem.GameBoyAdvance => "gbaExtWorkRam", ConsoleSystem.MegaDrive => "mdWorkRam",
            ConsoleSystem.PcEngine => "pceWorkRam", _ => "smsWorkRam",
        };
        r.Out.Clear();
        r.Start(name, $@"
            memory.writebyte({addr}, 0x77, '{ram}')
            assert(emu.read({addr}, emu.memType.{type}) == 0x77, 'emu.read {type}')
            emu.write({addr} + 1, 0x12, emu.memType.{type})
            assert(memory.readbyte({addr} + 1, '{ram}') == 0x12, 'emu.write {type}')
            assert(emu.readWord({addr}, emu.memType.{type}) == 0x1277, 'emu.readWord')
            assert(emu.getMemorySize(emu.memType.{type}) > {addr}, 'getMemorySize')
            local st = emu.getState()
            assert(st.cpu.pc == emu.getregisters().pc and st['cpu.pc'] == st.cpu.pc, 'getState cpu.pc')
            assert(type(st.ppu.frameCount) == 'number', 'getState ppu')
            local ok, e = pcall(function() return emu.memType.noSuchType end)
            assert(not ok and tostring(e):find('{type}'), 'memType error lists the names: ' .. tostring(e))
            assert((0xF0 >> 4) == 0xF and (7 // 2) == 3 and (5 & 3) == 1 and (5 | 2) == 7 and (5 ~ 1) == 4 and (~0 & 0xFF) == 0xFF and (1 << 8) == 256, 'lua 5.3 operators')
            local chunk = load('local a = 6 & 3\nlocal b = a // 1 << 2\nerror(""boom "" .. b)')
            ok, e = pcall(chunk)
            assert(not ok and tostring(e):find('boom 8') and (tostring(e):find(':3:') or tostring(e):find('%(3,')), 'load translates, line numbers kept: ' .. tostring(e))
            ok, e = pcall(io.open, 'x.txt', 'w')
            assert(not ok and tostring(e):find('file access is off'), 'io.open: ' .. tostring(e))
            local shot = emu.takeScreenshot()
            assert(shot:sub(2, 4) == 'PNG', 'takeScreenshot')
            local polled, ended = 0, 0
            emu.addEventCallback(function() polled = polled + 1 emu.setInput({{ ['{button.ToLowerInvariant()}'] = true }}, 0) end, emu.eventType.inputPolled)
            emu.addEventCallback(function() ended = ended + 1 end, emu.eventType.endFrame)
            emu.frameadvance()
            assert(polled == 1, 'inputPolled ' .. polled)
            assert(joypad.read(1)['{button}'] == true, 'emu.setInput in inputPolled')
            emu.frameadvance()
            assert(ended >= 1, 'endFrame ' .. ended)
            local l0, lag = emu.lagcount(), 0
            for i = 1, 3 do emu.frameadvance() if emu.lagged() then lag = lag + 1 end end
            assert(emu.lagcount() - l0 == lag, 'emu.lagcount counts the lag frames: ' .. (emu.lagcount() - l0) .. ' of ' .. lag)
            print('lag', lag)
            print('mesen-ok')");
        r.Run(7);
        Check(r.Out.Contains("mesen-ok") && r.Lua.LastError == null, $"lua on the {name}: Mesen API with {type}, getState, memType error, 5.3 operators, io refused, screenshot, events, setInput {r.Err}");
        r.Lua.Stop();
    }
}

static partial class LuaTest
{
    /// <summary>A Super FX cartridge (a GSU plotting test from testroms): the gsu processor is in emu.cpuType, its exec hook and a
    /// Mesen write callback on gsuWorkRam fire (the chip draws into its game RAM), the 65816 and the GSU hooks stay apart, and
    /// emu.getState has the GSU's registers.</summary>
    static void SuperFxTests()
    {
        string? rom = FindUp(Path.Combine("testroms", "snes", "peterlemon", "CHIP", "GSU", "2BPP", "PlotPixel", "256x128", "GSU2BPP256x128PlotPixel.sfc"));
        if (rom == null) { Console.WriteLine("SKIP  lua on the Super FX: testroms/snes/peterlemon/CHIP/GSU not found"); return; }
        var s = new Snes { SampleRate = 48000 };
        s.Load(File.ReadAllBytes(rom));
        var r = new CoreRig(s); // from power on: the test program has the chip draw once, early
        r.Start("Super FX", @"
            local gx, gw, main, bad = 0, 0, 0, 0
            memory.registerexec(0, 0xFFFFFF, function(a) gx = gx + 1 end, 'gsu')
            local ref = emu.addMemoryCallback(function(a, v) gw = gw + 1 if a < 0 or a > 0xFFFF then bad = bad + 1 end end, emu.callbackType.write, 0, 0xFFFF, nil, emu.memType.gsuWorkRam)
            memory.registerexec(0, 0xFFFFFF, function() main = main + 1 end)
            local f = 0
            repeat emu.frameadvance() f = f + 1 until gx > 100 and gw > 0 or f >= 40
            local st = emu.getState()
            assert(st.gsu ~= nil and st.gsu.r15 ~= nil and st['gsu.r15'] == st.gsu.r15, 'getState gsu')
            assert(emu.getMemorySize(emu.memType.gsuWorkRam) > 0, 'gsuWorkRam size')
            print('fx', gx, gw, main, bad)
            emu.removeMemoryCallback(ref, emu.callbackType.write, 0, 0xFFFF, nil, emu.memType.gsuWorkRam)
            memory.registerexec(0, 0xFFFFFF, nil, 'gsu') memory.registerexec(0, 0xFFFFFF, nil)
            print('fx-off')");
        r.Run(42);
        var line = r.Out.FirstOrDefault(l => l.StartsWith("fx\t", StringComparison.Ordinal))?.Split('\t');
        Check(line != null && int.Parse(line[1]) > 1000 && int.Parse(line[2]) > 0 && int.Parse(line[3]) > 0 && line[4] == "0" && r.Lua.LastError == null,
            $"lua on the Super FX: gsu exec hook, gsuWorkRam write callback, getState gsu ({string.Join(" ", line ?? [])}) {r.Err}");
        Check(r.Out.Contains("fx-off") && s.ScriptCpus.All(c => !c.Hooked), $"lua on the Super FX: hooks removed {r.Err}");
        r.Lua.Stop();
    }
}

static partial class LuaTest
{
    /// <summary>A script without hooks costs the core nothing: frames of a Super NES game with no script, with a script that
    /// only waits for frames, and after a script removed its hooks (every processor's hook field empty again) take about the
    /// same time. Printed, and checked loosely (other jobs share the machine).</summary>
    static void CoreHookCostTests()
    {
        var cores = LuaTestCores().ToList();
        if (cores.Count == 0) return;
        var (name, make, _, _, _, _, _) = cores[0];
        double Time(Action<CoreRig> setup)
        {
            var r = new CoreRig(make());
            setup(r);
            r.Run(10);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            r.Run(300);
            double ms = sw.Elapsed.TotalMilliseconds;
            r.Lua.Stop();
            return ms;
        }
        double bare = Time(_ => { }), bare2 = Time(_ => { });
        double idle = Time(r => r.Start(name, "while true do emu.frameadvance() end"));
        double removed = Time(r => r.Start(name, "memory.registerexec(0, 0x1000000, function() end) memory.registerwrite(0, 0x1000000, function() end) " +
            "memory.registerexec(0, 0x1000000, nil) memory.registerwrite(0, 0x1000000, nil) while true do emu.frameadvance() end"));
        double hooked = Time(r => r.Start(name, "memory.registerexec(0x7FFFF0, function() end) while true do emu.frameadvance() end"));
        double best = Math.Min(bare, bare2);
        Console.WriteLine($"  {name}, 300 frames: no script {bare:0}/{bare2:0} ms, script without hooks {idle:0} ms, hooks removed {removed:0} ms, one exec hook on an unused page {hooked:0} ms");
        Check(idle < best * 1.5 + 50 && removed < best * 1.5 + 50, $"lua on the {name}: a script without hooks costs the core nothing ({best:0} -> {idle:0} / {removed:0} ms)");
    }
}
