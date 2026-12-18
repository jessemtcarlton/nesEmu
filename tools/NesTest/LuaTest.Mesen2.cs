using NesCore;
using NesCore.Scripting;

// luatest: the Mesen functions that need the debugger, the host or extra hooks (execution control, input, labels, address
// conversion, access counters, CDL, cheats, data folder, setPpuState, spriteZeroHit, PPU callbacks, read value replacement,
// side-effect reads, draw surfaces). All headless: the test Env stands in for the frontend.
static partial class LuaTest
{
    static void MesenExtraTests(Func<Rig> New)
    {
        // ---- emu.stop(exitCode): ends the script, asks the frontend to stop (pause) the emulation; pcall cannot swallow it
        {
            var r = New();
            r.Run(5);
            r.Start("emu.frameadvance() emu.stop(3) print('not reached')");
            r.Run(3);
            Check(!r.Lua.Running && r.Lua.ExitCode == 3 && r.Env.StopCode == 3 && r.Env.PausedFlag && r.Lua.LastError == null && !r.Out.Contains("not reached"),
                $"emu.stop(3): script ends cleanly, exit code {r.Lua.ExitCode}, emulation paused");
            r = New();
            r.Start("emu.addEventCallback(function() pcall(emu.stop) print('after pcall') end, emu.eventType.endFrame)");
            r.Run(2);
            Check(!r.Lua.Running && r.Lua.ExitCode == 0 && r.Lua.LastError == null && r.Out.Contains("after pcall"), "emu.stop inside pcall in a callback still ends the script");
            Check(r.Nes.Hooks == null && r.Nes.DebugBreakHook == null, "emu.stop removed the script's hooks");
        }

        // ---- breakExecution + codeBreak + resume (through the debugger, attached on demand and released at the end)
        {
            var r = New();
            r.Run(10);
            r.Start(@"
                breaks = 0
                emu.addEventCallback(function() breaks = breaks + 1 end, emu.eventType.codeBreak)
                emu.frameadvance()
                emu.breakExecution()
                emu.frameadvance()
                print('resumed', breaks)
                while true do emu.frameadvance() end");
            r.RunDbg(5);
            var d = r.Nes.Debugger;
            Check(d != null && d.Broken && r.Env.ScriptBreaks == 1, $"breakExecution: debugger attached and stopped, frontend told once ({r.Env.ScriptBreaks})");
            int f0 = r.Frame;
            d?.Continue();
            r.RunDbg(3);
            Check(r.Frame > f0 && r.Out.Any(l => l.Replace('\t', ' ') == "resumed 1"), "breakExecution: codeBreak fired once; emulation goes on after the user resumes: " + r.All);
            r.Lua.Stop();
            Check(r.Nes.Debugger == null && r.Nes.DebugBreakHook == null, "debugger the script attached is detached when it stops");

            // codeBreak callback resumes immediately: the frame never stops
            r = New();
            r.Run(10);
            r.Start(@"
                n = 0
                emu.addEventCallback(function() n = n + 1; emu.resume() end, emu.eventType.codeBreak)
                emu.breakExecution()
                for i = 1, 3 do emu.frameadvance() end
                print('n', n)");
            int done = r.RunDbg(5);
            Check(done == 5 && r.Nes.Debugger is { Broken: false } && r.Out.Any(l => l.Replace('\t', ' ') == "n 1") && r.Env.ScriptBreaks == 0,
                $"emu.resume from codeBreak: the stop is undone in place ({done} frames, {r.All})");
        }

        // ---- emu.step / emu.execute: counted runs that stop through the debugger
        {
            string Probe(string stepCall) => @"
                emu.frameadvance()
                local st = emu.getState()
                c0, f0, i0 = st.cpu.cycleCount, st.ppu.frameCount, 0
                emu.addEventCallback(function()
                  local s = emu.getState()
                  print('brk', s.cpu.cycleCount - c0, s.ppu.frameCount - f0, s.ppu.scanline)
                end, emu.eventType.codeBreak)
                " + stepCall + @"
                emu.frameadvance()";
            (long cyc, long frames, int line)? Hit(string call)
            {
                var r = New();
                r.Run(20);
                r.Start(Probe(call));
                r.RunDbg(6);
                var l = r.Out.FirstOrDefault(x => x.StartsWith("brk"))?.Split('\t', ' ');
                if (l == null || r.Lua.LastError != null) { Console.WriteLine("  " + call + ": " + (r.Lua.LastError ?? r.All)); return null; }
                return (long.Parse(l[1]), long.Parse(l[2]), int.Parse(l[3]));
            }
            var h = Hit("emu.step(1000, emu.stepType.cpuCycleStep)");
            Check(h is { cyc: >= 1000 and < 1008 }, $"emu.step(1000, cpuCycleStep) stops at the first instruction boundary after 1000 cycles ({h?.cyc})");
            h = Hit("emu.step(2, emu.stepType.ppuFrame)");
            Check(h is { frames: 2 }, $"emu.step(2, ppuFrame) stops two frames later ({h?.frames})");
            h = Hit("emu.step(100, emu.stepType.specificScanline)");
            Check(h is { line: 100 }, $"emu.step(100, specificScanline) stops on scanline 100 ({h?.line})");
            h = Hit("emu.step(10, emu.stepType.ppuScanline)");
            Check(h is { cyc: >= 1110 and <= 1150 }, $"emu.step(10, ppuScanline) runs about 10 x 113.7 cycles ({h?.cyc})");
            h = Hit("emu.step(341 * 20, emu.stepType.ppuStep)");
            Check(h is { cyc: >= 2273 and < 2282 }, $"emu.step(6820, ppuStep) = 6820 dots = 2273.3 CPU cycles ({h?.cyc})");
            h = Hit("emu.step(1, emu.stepType.runToNmi)");
            Check(h is { line: 241 }, $"emu.step(1, runToNmi) stops in the NMI handler at vblank (scanline {h?.line})");
            h = Hit("emu.execute(2000, emu.executeCountType.cpuCycles)");
            Check(h is { cyc: >= 2000 and < 2008 }, $"Mesen 0.9 emu.execute(2000, cpuCycles) ({h?.cyc})");
            h = Hit("emu.step(10, emu.stepType.step)");
            Check(h is { cyc: >= 20 and <= 700 }, $"emu.step(10, step) = 10 instructions ({h?.cyc} cycles, OAM DMA may fall inside)");
            // count by instructions exactly: a debugger with the same request, compared to single steps
            var a = New(); a.Run(20);
            var b = New(); b.Run(20);
            var da = new Debugger(a.Nes); a.Nes.AttachDebugger(da); da.StepCount(StepUnit.Instructions, 25); a.Nes.RunFrame();
            var db = new Debugger(b.Nes); b.Nes.AttachDebugger(db);
            for (int i = 0; i < 25; i++) { db.StepInto(); b.Nes.RunFrame(); }
            Check(da.Broken && db.Broken && a.Nes.CycleCount == b.Nes.CycleCount && a.Nes.Cpu.PC == b.Nes.Cpu.PC, $"StepCount(25 instructions) == 25 x StepInto (PC {a.Nes.Cpu.PC:X4} / {b.Nes.Cpu.PC:X4})");
        }

        // ---- emu.rewind(seconds) through the frontend's rewind buffer
        {
            var r = New();
            r.Env.Rw = new RewindBuffer();
            r.RunDbg(10);
            r.Start(@"
                for i = 1, 150 do emu.frameadvance() end
                local f = emu.framecount()
                emu.rewind(2)
                print('rew', f - emu.framecount())
                local ok, err = pcall(emu.rewind, 0); assert(not ok, 'seconds >= 1')
                print('rew-ok')");
            r.RunDbg(152);
            var l = r.Out.FirstOrDefault(x => x.StartsWith("rew\t") || x.StartsWith("rew "))?.Split('\t', ' ');
            Check(l != null && int.Parse(l[1]) is >= 115 and <= 125 && r.Out.Contains("rew-ok"), "emu.rewind(2) goes back ~120 frames: " + (l?[1] ?? r.Lua.LastError ?? r.All));
            r = New();
            r.Start("local ok, err = pcall(emu.rewind, 1) print('norew', ok, err)");
            Check(r.Out.Any(x => x.StartsWith("norew") && x.Contains("false") && x.Contains("rewind is off")), "emu.rewind reports the frontend's reason when unavailable");
        }

        // ---- input: isKeyPressed (Mesen key names), getMouseState
        {
            var r = New();
            r.Env.KeysDown.Add('A'); r.Env.KeysDown.Add(0x25); r.Env.KeysDown.Add(MesenKeys.MouseLeft);
            r.Env.MouseVal = new LuaMouse(100, 50, true, false, true);
            r.Start(@"
                assert(emu.isKeyPressed('A') and emu.isKeyPressed('a'), 'A')
                assert(emu.isKeyPressed('Left Arrow') and emu.isKeyPressed('Left'), 'Left Arrow / Mesen 0.9 Left')
                assert(not emu.isKeyPressed('B') and not emu.isKeyPressed('F1') and not emu.isKeyPressed('Numpad 5'), 'up keys')
                assert(emu.isKeyPressed('Mouse Left'), 'mouse button by key name')
                local ok, err = pcall(emu.isKeyPressed, 'NoSuchKey'); assert(not ok and tostring(err):find('invalid key name'), tostring(err))
                local m = emu.getMouseState()
                assert(m.x == 100 and m.y == 50 and m.left and m.middle and not m.right, 'mouse')
                assert(math.abs(m.relativeX - 100 / 256) < 1e-9 and math.abs(m.relativeY - 50 / 240) < 1e-9, 'relative')
                local g = input.get(); assert(g.xmouse == 100 and g.ymouse == 50 and g.leftclick, 'FCEUX input.get mouse')
                print('input-ok')");
            Check(r.Out.Contains("input-ok") && r.Lua.LastError == null, "emu.isKeyPressed / getMouseState / input.get " + (r.Lua.LastError ?? ""));
        }

        // ---- labels and address conversion
        {
            var r = New();
            r.Run(10);
            var dbg = new Debugger(r.Nes); r.Nes.AttachDebugger(dbg);
            dbg.Symbols.AddRam(0x0075, "PlayerX");
            dbg.Symbols.Add(0x8000, "Start");
            dbg.Symbols.AddRam(0x2002, "PPUSTATUS");
            int prg8000 = r.Nes.Mapper.CpuToPrgOffset(0x8000);
            r.Start($@"
                local a = emu.getLabelAddress('PlayerX')
                assert(a.address == 0x75 and a.memType == emu.memType.nesInternalRam, 'ram label ' .. tostring(a.address))
                assert(emu.read(emu.getLabelAddress('PlayerX'), emu.memType.cpuDebug) == memory.readbyte(0x75), 'Mesen 0.9: label usable as an address')
                assert(emu.getLabelAddress('PlayerX') + 1 == 0x76, 'arithmetic')
                local s = emu.getLabelAddress('Start')
                assert(s.address == {prg8000} and s.memType == emu.memType.nesPrgRom, 'prg label')
                local p = emu.getLabelAddress('PPUSTATUS'); assert(p.address == 0x2002 and p.memType == emu.memType.nesMemory, 'register label')
                assert(emu.getLabelAddress('Nope') == nil, 'unknown label = nil')
                local c = emu.convertAddress(0x0812, emu.memType.nesMemory)
                assert(c.address == 0x12 and c.memType == emu.memType.nesInternalRam, 'cpu -> internal RAM')
                local pr = emu.convertAddress(0x8000)
                assert(pr.address == emu.getPrgRomOffset(0x8000) and pr.memType == emu.memType.nesPrgRom, 'cpu -> prg')
                assert(emu.convertAddress(0x2002, emu.memType.nesMemory) == nil, 'register has no absolute address')
                local back = emu.convertAddress(pr.address, emu.memType.nesPrgRom)
                assert(back.memType == emu.memType.nesMemory and emu.getPrgRomOffset(back.address) == pr.address, 'prg -> cpu')
                local ir = emu.convertAddress(0x12, emu.memType.nesInternalRam); assert(ir.address == 0x12 and ir.memType == emu.memType.nesMemory)
                local gi = emu.getAddressInfo(0x0105); assert(gi.address == 0x105 and gi.memType == emu.memType.nesInternalRam, 'getAddressInfo')
                assert(emu.getPrgRomOffset(0x0300) == -1, 'RAM has no PRG offset')
                assert(emu.getChrRomOffset(0x0010) == 0x10, 'chr offset (NROM)')
                local ok = pcall(emu.convertAddress, 0x900, emu.memType.nesInternalRam); assert(not ok, 'out of range')
                print('addr-ok')");
            Check(r.Out.Contains("addr-ok") && r.Lua.LastError == null, "getLabelAddress / convertAddress / getAddressInfo / getPrgRomOffset " + (r.Lua.LastError ?? ""));
            var s = SyntheticRig();
            s.Start("local w = emu.convertAddress(0x6010) print('w', w.address, w.memType == emu.memType.nesWorkRam or w.memType == emu.memType.nesSaveRam) local b = emu.convertAddress(0x10, emu.memType.nesWorkRam) print('b', b.address)");
            Check(s.Out.Any(l => l.Replace('\t', ' ') == "w 16 true") && s.Out.Any(l => l.Replace('\t', ' ') == "b 24592"), "convertAddress: PRG RAM <-> $6000 window " + s.All);
        }

        // ---- access counters: zero cost until used, then read / write / exec per byte
        {
            var r = New();
            r.Run(10);
            r.Start("while true do emu.frameadvance() end");
            Check(r.Nes.Hooks == null, "a script that does not use counters installs no bus hooks");
            int nmi = r.Nes.Peek(0xFFFA) | (r.Nes.Peek(0xFFFB) << 8);
            r = New();
            r.Run(10);
            r.Start($@"
                for i = 1, 20 do emu.frameadvance() end
                local ex = emu.getAccessCounters(emu.memType.nesMemory, emu.counterType.execCount)
                local exPrg = emu.getAccessCounters(emu.memType.nesPrgRom, emu.counterType.execCount)
                local rd = emu.getAccessCounters(emu.memType.nesInternalRam, emu.counterType.readCount)
                local wr = emu.getAccessCounters(emu.memType.nesMemory, emu.counterType.writeCount)
                local st = emu.getAccessCounters(emu.memType.nesMemory, emu.counterType.lastExecClock)
                local reads = 0; for i = 0, 0x7FF do reads = reads + rd[i] end
                print('cnt', ex[{nmi}], exPrg[emu.getPrgRomOffset({nmi})], reads, wr[0x2000] + wr[0x2001], st[{nmi}] > 0 and st[{nmi}] <= emu.getState().masterClock)
                emu.resetAccessCounters()
                local z = emu.getAccessCounters(emu.memType.nesMemory, emu.counterType.execCount)
                print('zero', z[{nmi}])");
            r.Run(21);
            var l = r.Out.FirstOrDefault(x => x.StartsWith("cnt"))?.Split('\t', ' ');
            Check(l != null && int.Parse(l[1]) is >= 19 and <= 21 && l[2] == l[1] && int.Parse(l[3]) > 1000 && int.Parse(l[4]) >= 20 && l[5] == "true",
                "getAccessCounters: NMI handler executed once per frame, RAM reads, PPU register writes, clocks: " + string.Join(" ", l ?? new[] { r.Lua.LastError ?? "?" }));
            Check(r.Out.Any(x => x.Replace('\t', ' ') == "zero 0"), "resetAccessCounters");
            r.Lua.Stop();
            Check(r.Nes.Hooks == null, "counting stops with the script");
        }

        // ---- CDL
        {
            var r = New();
            r.Run(10);
            int reset = r.Nes.Peek(0xFFFC) | (r.Nes.Peek(0xFFFD) << 8), nmi = r.Nes.Peek(0xFFFA) | (r.Nes.Peek(0xFFFB) << 8);
            r.Start($@"
                for i = 1, 5 do emu.frameadvance() end
                local cdl = emu.getCdlData(emu.memType.nesPrgRom)
                local code, data = 0, 0
                for i = 0, emu.getMemorySize(emu.memType.nesPrgRom) - 1 do
                  if bit.band(cdl[i], 1) ~= 0 then code = code + 1 end
                  if bit.band(cdl[i], 2) ~= 0 then data = data + 1 end
                end
                print('cdl', code, data, bit.band(cdl[emu.getPrgRomOffset({nmi})], 1), #emu.getCdlData(emu.memType.nesChrRom) + 1)
                local ok = pcall(emu.getCdlData, emu.memType.nesInternalRam); assert(not ok)");
            r.RunDbg(6);
            var l = r.Out.FirstOrDefault(x => x.StartsWith("cdl"))?.Split('\t', ' ');
            Check(l != null && int.Parse(l[1]) > 100 && int.Parse(l[2]) > 10 && l[3] == "1" && l[4] == "8192" && r.Lua.LastError == null,
                "getCdlData: code / data logged from the script's start (prg, chr) " + string.Join(" ", l ?? new[] { r.Lua.LastError ?? "?" }));
            r.Lua.Stop();
            Check(r.Nes.Debugger == null, "CDL debugger released with the script");
        }

        // ---- cheats (and hardcore blocking)
        {
            var s = SyntheticRig();
            byte orig = s.Nes.Peek(0x8123);
            s.Start($@"
                emu.addCheat(emu.cheatType.nesCustom, '8123:{orig ^ 0xFF:X2}')
                assert(emu.read(0x8123, emu.memType.nesMemory) == {orig ^ 0xFF}, 'custom code applies to CPU reads')
                assert(emu.read(0x8123, emu.memType.nesDebug) == {orig}, 'debug read bypasses cheats')
                emu.addCheat(emu.cheatType.nesCustom, '8124:42:00')
                emu.addCheat('SXIOPO')
                emu.addCheat(emu.cheatType.nesProActionRocky, '394A6D2F')
                emu.addCheat(emu.cheatType.nesCustom, '0300:07')
                local ok, err = pcall(emu.addCheat, emu.cheatType.nesGameGenie, 'XYZ'); assert(not ok and tostring(err):find('invalid cheat code'), tostring(err))
                local ok2 = pcall(emu.addCheat, 4, 'abcd'); assert(not ok2, 'GB cheat type rejected')
                print('cheats', #emu.getLogWindowLog() >= 0)");
            var items = s.Nes.Cheats.Items.ToList();
            Check(s.Lua.LastError == null && items.Count == 5 && items.Any(c => c.Kind == CheatKind.Ram && c.Address == 0x300 && c.Value == 7)
                  && items.Any(c => c.Address == 0x91D9 && c.Value == 0xAD) && items.Count(c => c.Kind == CheatKind.Rom && c.Compare >= 0) == 2,
                "emu.addCheat: custom (ROM / RAM / compare), Game Genie, Pro Action Rocky " + (s.Lua.LastError ?? string.Join(", ", items.Select(c => c.Code))));
            Check(s.Nes.Cheats.ToText().Length == 0, "script cheats are never written to the cheat file");
            s.Lua.Stop();
            Check(s.Nes.Cheats.Items.Count == 0 && s.Nes.Peek(0x8123) == orig, "script cheats removed when the script stops");
            s = SyntheticRig();
            s.Nes.Cheats.Add("8000:EA", "user's own");
            s.Start("emu.addCheat('8001:EA') emu.clearCheats() print('cc')");
            Check(s.Nes.Cheats.Items.Count == 1 && s.Nes.Cheats.Items[0].Description == "user's own" && s.Out.Contains("cc"), "emu.clearCheats removes the script's cheats only");
            s = SyntheticRig();
            s.Env.WriteBlock = "disabled in RetroAchievements hardcore mode";
            s.Start("emu.addCheat('SXIOPO')");
            Check(s.Lua.LastError != null && s.Lua.LastError.Contains("hardcore") && s.Nes.Cheats.Items.Count == 0, "emu.addCheat blocked in hardcore mode");
            Check(CheatSet.TryDecodeProActionRocky("394A6D2F", out var raw) && raw.Contains('?') && CheatSet.TryParse(raw, out var pc, out _) && pc!.Address >= 0x8000,
                "Pro Action Rocky decodes to a ROM code with compare: " + raw);
        }

        // ---- script data folder
        {
            var r = New();
            string root = Path.Combine(Path.GetTempPath(), "nes-luatest-data");
            r.Env.Data = root;
            r.Lua.Start("print('dir', emu.getScriptDataFolder())", "My Script.lua");
            string want = Path.Combine(root, "LuaScriptData", "My Script");
            Check(r.Out.Any(l => l == "dir\t" + want || l == "dir " + want) && Directory.Exists(want), "emu.getScriptDataFolder creates LuaScriptData/<script name>: " + r.All);
            var n = New();
            n.Start("print('nodir[' .. emu.getScriptDataFolder() .. ']')");
            Check(n.Out.Contains("nodir[]"), "getScriptDataFolder is empty without a data folder");
        }

        // ---- setPpuState / setState ppu part
        {
            var r = New();
            r.Run(10);
            r.Start("emu.setPpuState({ control = 0x90, mask = 0x1E, xScroll = 5, tmpVideoRamAddr = 0x2400, writeToggle = true, spriteRamAddr = 8 }) emu.setState({ ['ppu.videoRamAddr'] = 0x2345 }) local s = emu.getState() print('ppu', s.ppu.control, s.ppu.mask, s.ppu.xScroll, s.ppu.tmpVideoRamAddr, s.ppu.videoRamAddr, s.ppu.writeToggle, s.ppu.spriteRamAddr)");
            var p = r.Nes.Ppu;
            Check(p.Ctrl == 0x90 && p.Mask == 0x1E && p.FineX == 5 && p.T == 0x2400 && p.V == 0x2345 && p.W && p.OamAddr == 8 && r.Lua.LastError == null,
                "emu.setPpuState / setState(ppu.*) " + (r.Lua.LastError ?? r.All));
        }

        // ---- spriteZeroHit (SMB splits its status bar with sprite 0 every frame)
        {
            var r = New();
            r.Run(60);
            r.Start("n = 0 local id = emu.addEventCallback(function() n = n + 1 end, emu.eventType.spriteZeroHit) for i = 1, 30 do emu.frameadvance() end print('s0', n) emu.removeEventCallback(id, emu.eventType.spriteZeroHit) print('hook', 1)");
            r.Run(31);
            var l = r.Out.FirstOrDefault(x => x.StartsWith("s0"))?.Split('\t', ' ');
            Check(l != null && int.Parse(l[1]) is >= 25 and <= 31 && r.Nes.Ppu.Sprite0Hook == null, "spriteZeroHit fires once per frame; removed hook = no cost: " + (l?[1] ?? r.Lua.LastError ?? r.All));
        }

        // ---- PPU memory callbacks ($2007 accesses): Mesen 0.9 ppuWrite and Mesen 2 write + nesPpuMemory
        {
            var r = New();
            r.Run(3);
            r.Start(@"
                w, bad, w2, pal = 0, 0, 0, 0
                emu.addMemoryCallback(function(a, v) w = w + 1; if a < 0x2000 or a > 0x3FFF then bad = bad + 1 end end, emu.memCallbackType.ppuWrite, 0x0000, 0x3FFF)
                emu.addMemoryCallback(function(a, v) w2 = w2 + 1 end, emu.callbackType.write, 0x2000, 0x2FFF, emu.cpuType.nes, emu.memType.nesPpuMemory)
                emu.addMemoryCallback(function(a, v) pal = pal + 1; if a > 0x1F then bad = bad + 1 end end, emu.callbackType.write, 0x00, 0x1F, emu.cpuType.nes, emu.memType.nesPaletteRam)
                for i = 1, 40 do emu.frameadvance() end
                print('ppucb', w, w2, pal, bad)");
            r.Run(41);
            var l = r.Out.FirstOrDefault(x => x.StartsWith("ppucb"))?.Split('\t', ' ');
            Check(l != null && int.Parse(l[1]) > 500 && int.Parse(l[2]) > 0 && int.Parse(l[2]) < int.Parse(l[1]) && int.Parse(l[3]) >= 32 && l[4] == "0",
                "PPU write callbacks see $2007 writes (all / nametables / palette, relative addresses): " + string.Join(" ", l ?? new[] { r.Lua.LastError ?? "?" }));
            r.Lua.Stop();
            Check(r.Nes.Ppu.VramHook == null, "PPU hook removed on stop");
        }

        // ---- read callbacks replace the value the CPU receives; emu.read on cpu has side effects, cpuDebug does not
        {
            var s = SyntheticRig();
            s.Nes.Ram[0x300] = 0x11;
            s.Start("emu.addMemoryCallback(function(a, v) return v + 1 end, emu.callbackType.read, 0x0300)");
            byte got = s.Nes.CpuRead(0x0300);
            Check(got == 0x12 && s.Nes.Ram[0x300] == 0x11, $"read callback's return value is what the CPU reads ({got:X2}); memory unchanged");
            Check(s.Nes.CpuRead(0x0301) == s.Nes.Ram[0x301], "other addresses unaffected");
            s.Lua.Stop();
            Check(s.Nes.CpuRead(0x0300) == 0x11, "no replacement once the script stopped");

            var r = New();
            r.Run(10);
            r.Start(@"
                emu.setPpuState({ status = 0x80 })
                local a = emu.read(0x2002, emu.memType.cpuDebug)
                local b = emu.read(0x2002, emu.memType.nesDebug)
                local c = emu.read(0x2002, emu.memType.cpu)
                local d = emu.read(0x2002, emu.memType.cpuDebug)
                print('se', bit.band(a, 0x80), bit.band(b, 0x80), bit.band(c, 0x80), bit.band(d, 0x80))
                emu.write(0x2006, 0x21, emu.memType.nesMemory) emu.write(0x2006, 0x08, emu.memType.nesMemory)
                print('v', emu.getState().ppu.tmpVideoRamAddr)");
            Check(r.Out.Any(l => l.Replace('\t', ' ') == "se 128 128 128 0"), "emu.read cpu = real read (clears vblank), cpuDebug / nesDebug = peek: " + r.All);
            Check(r.Out.Any(l => l.Replace('\t', ' ') == "v 8456"), "emu.write nesMemory reaches PPU registers ($2006 x2 -> t = $2108)");
        }

        // ---- draw surfaces and Mesen text metrics
        {
            var r = New();
            r.Run(5);
            r.Start(@"
                emu.drawString(10, 10, 'console')
                emu.selectDrawSurface(emu.drawSurface.scriptHud, 2)
                local sz = emu.getDrawSurfaceSize(); assert(sz.width == 512 and sz.height == 480, 'hud size')
                assert(emu.getDrawSurfaceSize(emu.drawSurface.consoleScreen).width == 256, 'console size')
                emu.drawRectangle(20, 20, 40, 10, 0xFF0000, true)
                emu.drawPixel(3, 3, 0x00FF00)
                emu.drawString(100, 50, 'hud')
                emu.drawRectangle(0, 0, 10, 10, 0x0000FF)
                local ok = pcall(emu.selectDrawSurface, emu.drawSurface.scriptHud, 5); assert(not ok, 'scale 1..4')
                local ok2 = pcall(emu.selectDrawSurface, emu.drawSurface.consoleScreen, 2); assert(not ok2, 'console scale is 1')
                emu.selectDrawSurface(emu.drawSurface.consoleScreen)
                emu.drawString(0, 200, 'back')");
            var c = r.Lua.Overlay.Cmds;
            Check(r.Lua.LastError == null && c.Length == 9, $"draw surfaces: {c.Length} commands " + (r.Lua.LastError ?? ""));
            if (c.Length == 9)
            {
                Check(c[0].Font == 1 && c[0].Size == 1 && c[0].X1 == 10, "console drawString: NES pixels, Mesen metrics");
                Check(c[1].Kind == OverlayKind.Rect && c[1].X1 == 10 && c[1].Y1 == 10 && c[1].X2 == 29 && c[1].Y2 == 14, $"HUD rect at half scale ({c[1].X1},{c[1].Y1})-({c[1].X2},{c[1].Y2})");
                Check(c[2].Kind == OverlayKind.Rect && c[2].X1 == 1.5f && c[2].X2 == 1f && c[2].Color == 0xFF00FF00, "HUD pixel = half a NES pixel");
                Check(c[3].Font == 1 && c[3].Size == 0.5f && c[3].X1 == 50 && c[3].Y1 == 25, "HUD text at half size");
                Check(c.Skip(4).Take(4).All(x => x.Kind == OverlayKind.Rect && x.Color == 0xFF0000FF), "HUD outline as 4 thin edges");
                Check(c[8].Size == 1 && c[8].Y1 == 200, "back on the console surface");
            }
            // Mesen text rendering: background box from y-1 to y+7, 9-pixel lines, proportional advance
            var t = new OverlayFrame(new[] { new OverlayCmd { Kind = OverlayKind.Text, Space = OverlaySpace.Nes, X1 = 10, Y1 = 10, Text = "il\nW", Color = 0xFFFFFFFF, Back = 0xFF0000FF, Size = 1, Font = 1 } }, 0);
            var v = new OverlayView(256, 240, 0, 0, 256, 240, 0, 0, 256, 240);
            var buf = new uint[256 * 240];
            OverlayRenderer.Render(t, v, buf);
            uint P(int x, int y) => buf[y * 256 + x];
            Check(P(10, 9) == 0xFF0000FF && P(13, 17) == 0xFF0000FF && P(14, 9) == 0 && P(10, 18) == 0xFF0000FF && P(15, 26) == 0xFF0000FF && P(16, 20) == 0,
                "Mesen text background: 'il' is 2+2 px wide, 9 rows from y-1; 'W' line 9 px lower and 6 px wide");
            Check(MesenText.Measure("Hello, World!", 0) == (54, 9) && MesenText.Measure("a\nbb", 0) == (10, 18) && MesenText.Lines("aaaa bbbb", 30).Count == 2,
                $"MesenText metrics ({MesenText.Measure("Hello, World!", 0)})");
        }
    }
}
