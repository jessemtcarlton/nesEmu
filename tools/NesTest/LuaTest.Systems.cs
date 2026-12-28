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
                local ok, e = pcall(ppu.readbyte, 0)
                assert(not ok and tostring(e):find('only on the NES'), 'ppu.readbyte: ' .. tostring(e))
                ok, e = pcall(emu.getregisters)
                assert(not ok and tostring(e):find('only on the NES'), 'emu.getregisters: ' .. tostring(e))
                ok, e = pcall(joypad.set, 1, {{ NoSuchButton = true }})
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

            // bus hooks: the Game Boy offers them; the others say so
            r.Lua.Stop(); r.Out.Clear();
            if (core is IScriptHookCore)
            {
                r.Start(name, "local n, x = 0, 0 memory.registerwrite(0x0000, 0x10000, function() n = n + 1 end) " +
                    "memory.registerexec(0x0000, 0x10000, function() x = x + 1 end) emu.frameadvance() emu.frameadvance() print('hooks', n, x) " +
                    "memory.registerwrite(0x0000, 0x10000, nil) memory.registerexec(0x0000, 0x10000, nil) print('hooks-off')");
                r.Run(3);
                var line = r.Out.FirstOrDefault(l => l.StartsWith("hooks\t", StringComparison.Ordinal))?.Split('\t');
                Check(line != null && int.Parse(line[1]) > 0 && int.Parse(line[2]) > 1000 && r.Lua.LastError == null, $"lua on the {name}: write and exec hooks fire ({string.Join(" ", line ?? [])}) {r.Err}");
            }
            else
            {
                r.Start(name, "local ok, e = pcall(memory.registerwrite, 0x100, function() end) assert(not ok and tostring(e):find('not on'), tostring(e)) print('nohook-ok')");
                Check(r.Out.Contains("nohook-ok"), $"lua on the {name}: registerwrite says hooks are not on this system {r.Err}");
            }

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
