using NesCore;
using NesCore.Display;
using NesCore.Scripting;

// luatest: Mesen API compatibility, canvases and the editor helpers (LuaSyntax).
static partial class LuaTest
{
    /// <summary>The script from the user's request, unchanged (Mesen 2 style: emu.read + memType, drawString, endFrame callback).</summary>
    public const string UserMesenScript = """
        function drawOverlay()
          local hp = emu.read(0x0112, emu.memType.nesMemory)
          local maxHearts = emu.read(0x0111, emu.memType.nesMemory)
          local invuln = emu.read(0x077B, emu.memType.nesMemory)

          emu.drawString(8, 8, string.format("HP: %d | Max: %d | Invuln: %d", hp, maxHearts, invuln), 0xFFFFFF, 0x80000000)

          for i = 0, 5 do
            local enemyHp = emu.read(0x0330 + i, emu.memType.nesMemory)
            if enemyHp > 0 then
              emu.drawString(8, 20 + (i * 10), string.format("Enemy %d HP: %d", i + 1, enemyHp), 0xFF5555, 0x80000000)
            end
          end
        end

        emu.addEventCallback(drawOverlay, emu.eventType.endFrame)
        """;

    static Rig SyntheticRig()
    {
        var path = Path.Combine(Path.GetTempPath(), "nes-luatest-synthetic.nes");
        File.WriteAllBytes(path, CheatTest.SyntheticRom());
        return new Rig(path);
    }

    static void MesenTests(Func<Rig> New)
    {
        // ---- the user's script, as-is, on the test ROM: no errors, overlay matches RAM, Mesen colours converted
        {
            var r = New();
            r.Run(30);
            bool ok = r.Start(UserMesenScript);
            r.Run(120);
            var c = r.Lua.Overlay.Cmds;
            int hp = r.Nes.Peek(0x0112), max = r.Nes.Peek(0x0111), inv = r.Nes.Peek(0x077B);
            var enemies = Enumerable.Range(0, 6).Where(i => r.Nes.Peek((ushort)(0x0330 + i)) > 0).ToArray();
            Check(ok && r.Lua.Running && r.Lua.LastError == null, "Mesen: user's script runs 120 frames without errors " + (r.Lua.LastError ?? ""));
            Check(c.Length == 1 + enemies.Length, $"Mesen: one drawString per line ({c.Length} commands, {enemies.Length} enemy lines)");
            if (c.Length > 0)
            {
                Check(c[0].Kind == OverlayKind.Text && c[0].Text == $"HP: {hp} | Max: {max} | Invuln: {inv}" && c[0].X1 == 8 && c[0].Y1 == 8,
                    $"Mesen: drawString text/position from emu.read ('{c[0].Text}')");
                Check(c[0].Color == 0xFFFFFFFF && c[0].Back == 0x7F000000 && c[0].Space == OverlaySpace.Nes,
                    $"Mesen colours: 0xFFFFFF = opaque white, 0x80000000 = half-transparent black background ({c[0].Color:X8} / {c[0].Back:X8})");
            }
            // same script where the enemy table is known: idle test ROM, RAM poked before each frame
            var s = SyntheticRig();
            s.Start(UserMesenScript);
            s.Input = f => { s.Nes.Ram[0x112] = 3; s.Nes.Ram[0x111] = 5; s.Nes.Ram[0x330] = 7; s.Nes.Ram[0x333] = 12; return default; };
            s.Run(5);
            c = s.Lua.Overlay.Cmds;
            Check(c.Length == 3 && c[0].Text == "HP: 3 | Max: 5 | Invuln: 0" && c[1].Text == "Enemy 1 HP: 7" && c[1].Y1 == 20 && c[2].Text == "Enemy 4 HP: 12" && c[2].Y1 == 50,
                "Mesen: enemy lines drawn where emu.read finds HP: " + string.Join(" / ", c.Select(x => x.Text)));
            Check(c.Length == 3 && c[1].Color == 0xFFFF5555 && c[1].Back == 0x7F000000, "Mesen: 0xFF5555 is opaque red-ish");
            // drawn in endFrame = visible with the frame that was just emulated (same as gui.text in registerafter)
            long f0 = s.Nes.Ppu.FrameCount;
            s.Run(1);
            Check(s.Lua.Overlay.Frame == s.Nes.Ppu.FrameCount && s.Lua.Overlay.Frame == f0 + 1, "Mesen: endFrame drawing published for the same frame");
        }

        // ---- memory types
        {
            var r = New();
            r.Run(30);
            r.Start(@"
                memory.writebyte(0x0300, 0xAB)
                assert(emu.read(0x0300, emu.memType.cpu) == 0xAB, 'cpu')
                assert(emu.read(0x0B00, emu.memType.nesMemory) == 0xAB, 'nesMemory mirror')
                assert(emu.read(0x0300, emu.memType.nesInternalRam) == 0xAB, 'internal RAM')
                assert(emu.read(0x0300, emu.memType.cpuDebug, true) == -85, 'signed')
                assert(emu.read(0x0300) == 0xAB, 'default memType = cpu')
                emu.write(0x0301, 0x34, emu.memType.internalRam)
                emu.write(0x0302, 0x12, emu.memType.nesInternalRam)
                assert(emu.readWord(0x0301, emu.memType.nesMemory) == 0x1234, 'readWord')
                emu.writeWord(0x0304, 0xFFFE, emu.memType.cpu)
                assert(emu.readWord(0x0304, emu.memType.cpu, true) == -2, 'readWord signed')
                assert(emu.read(0, emu.memType.palette) == ppu.readpalette(0), 'palette')
                assert(emu.read(0x1F, emu.memType.nesPaletteRam) == ppu.readpalette(0x1F), 'nesPaletteRam')
                assert(emu.read(5, emu.memType.oam) == oam.readbyte(5) and emu.read(9, emu.memType.nesSpriteRam) == oam.readbyte(9), 'oam')
                assert(emu.read(0, emu.memType.prgRom) == rom.readbyte(16) and emu.read(1, emu.memType.nesPrgRom) == rom.readbyte(17), 'prgRom')
                assert(emu.read(0x10, emu.memType.chrRom) == ppu.readbyte(0x10), 'chrRom')
                assert(emu.read(0x2005, emu.memType.ppu) == ppu.readbyte(0x2005) and emu.read(0x3F01, emu.memType.nesPpuMemory) == ppu.readpalette(1), 'ppu')
                assert(emu.getMemorySize(emu.memType.nesInternalRam) == 0x800 and emu.getMemorySize(emu.memType.cpu) == 0x10000, 'sizes')
                assert(emu.getMemorySize(emu.memType.chrRam) == 0 and emu.getMemorySize(emu.memType.nesChrRom) == 0x2000, 'chr sizes')
                assert(emu.getMemorySize(emu.memType.secondaryOam) == 32 and emu.getMemorySize(emu.memType.nesNametableRam) >= 0x800)
                emu.write(0x2001, 0x55, emu.memType.ppu)
                assert(emu.read(0x2001, emu.memType.ppu) == 0x55, 'ppu nametable write')
                local ok, err = pcall(function() return emu.memType.snesMemory end)
                assert(not ok and tostring(err):find('not supported in BeamRacer'), 'unknown memType: ' .. tostring(err))
                print('memtype-ok')
            ");
            Check(r.Out.Contains("memtype-ok") && r.Lua.LastError == null, "Mesen: emu.read/write/readWord/writeWord across memory types (old and new names) " + (r.Lua.LastError ?? ""));
            Check(r.Nes.Ram[0x301] == 0x34 && r.Nes.Ram[0x302] == 0x12, "Mesen: emu.write reached internal RAM");
            var s = SyntheticRig();
            s.Start("emu.write(0x10, 0x5A, emu.memType.nesWorkRam) emu.write(0x11, 0xA5, emu.memType.saveRam) print('wram', emu.read(0x6010, emu.memType.cpu), emu.read(0x11, emu.memType.workRam))");
            Check(s.Nes.Mapper.SaveRam[0x10] == 0x5A && s.Nes.Mapper.SaveRam[0x11] == 0xA5 && s.Out.Any(l => l.Replace('\t', ' ') == "wram 90 165"), "Mesen: workRam / saveRam = PRG RAM at $6000 " + s.All);
        }

        // ---- event callbacks
        {
            var r = New();
            r.Run(30);
            r.Start(@"
                local n = { start = 0, ['end'] = 0, nmi = 0, input = 0, reset = 0, loaded = 0, saved = 0 }
                counts = n
                emu.addEventCallback(function() n.start = n.start + 1 end, emu.eventType.startFrame)
                local endRef = emu.addEventCallback(function() n['end'] = n['end'] + 1 end, emu.eventType.endFrame)
                emu.addEventCallback(function() n.nmi = n.nmi + 1 end, emu.eventType.nmi)
                emu.addEventCallback(function() n.input = n.input + 1 end, emu.eventType.inputPolled)
                emu.addEventCallback(function() n.reset = n.reset + 1 end, emu.eventType.reset)
                emu.addEventCallback(function() n.loaded = n.loaded + 1 end, emu.eventType.stateLoaded)
                emu.addEventCallback(function() n.saved = n.saved + 1 end, emu.eventType.stateSaved)
                emu.addEventCallback(function() print('script-ended') end, emu.eventType.scriptEnded)
                for i = 1, 10 do emu.frameadvance() end
                print('ev', n.start, n['end'], n.nmi, n.input)
                assert(emu.removeEventCallback(endRef, emu.eventType.endFrame), 'remove')
                local e0 = n['end']
                emu.frameadvance(); emu.frameadvance()
                assert(n['end'] == e0, 'removed endFrame callback is quiet')
                local st = emu.saveSavestate()
                emu.frameadvance()
                emu.loadSavestate(st)
                emu.reset()
                assert(n.reset == 1 and n.loaded == 1, 'reset / stateLoaded fired: ' .. n.reset .. ' ' .. n.loaded)
                local cb = emu.addEventCallback(function() end, emu.eventType.codeBreak)
                assert(type(cb) == 'number' and emu.removeEventCallback(cb, emu.eventType.codeBreak), 'codeBreak callbacks can be added / removed')
                print('events-ok')
                while true do emu.frameadvance() end
            ");
            r.Run(16);
            var ev = r.Out.FirstOrDefault(l => l.StartsWith("ev"))?.Split('\t', ' ');
            Check(ev != null && ev[1] == "10" && ev[2] == "10" && int.Parse(ev[3]) >= 9 && ev[4] == "10", "Mesen: startFrame/endFrame/nmi/inputPolled fire per frame: " + string.Join(" ", ev ?? new[] { "?" }));
            Check(r.Out.Contains("events-ok") && r.Lua.LastError == null, "Mesen: removeEventCallback, reset, stateLoaded, codeBreak registration " + (r.Lua.LastError ?? ""));
            r.Lua.NotifyStateSaved(2);
            r.Lua.NotifyReset();
            r.Lua.Stop();
            Check(r.Out.Contains("script-ended"), "Mesen: scriptEnded runs when the script stops");
            Check(r.Nes.Hooks == null, "Mesen: nmi event hook removed on stop");
        }

        // ---- memory callbacks
        {
            var r = New();
            r.Run(5);
            int nmi = r.Nes.Peek(0xFFFA) | (r.Nes.Peek(0xFFFB) << 8);
            r.Start($@"
                local wr, rd, ex, bad = 0, 0, 0, 0
                local wref = emu.addMemoryCallback(function(addr, value) wr = wr + 1; if addr ~= 9 then bad = bad + 1 end end, emu.callbackType.write, 0x0009)
                emu.addMemoryCallback(function(addr, value) rd = rd + 1 end, emu.memCallbackType.cpuRead, 0x2002, 0x2002)
                emu.addMemoryCallback(function(addr, value) ex = ex + 1; if addr ~= {nmi} or value ~= memory.readbyte({nmi}) then bad = bad + 1 end end, emu.callbackType.exec, {nmi}, {nmi}, emu.cpuType.nes, emu.memType.nesMemory)
                emu.addMemoryCallback(function(addr, value) return 0x42 end, emu.callbackType.write, 0x0700 - 0x0700 + 0x0710, 0x0710)
                emu.addMemoryCallback(function(addr, value) wrel = addr end, emu.callbackType.write, 0x0000, 0x07FF, emu.cpuType.nes, emu.memType.nesInternalRam)
                for i = 1, 30 do emu.frameadvance() end
                print('mcb', wr, rd, ex, bad)
                assert(emu.removeMemoryCallback(wref, emu.callbackType.write, 0x0009))
                local w0 = wr
                emu.frameadvance()
                assert(wr == w0, 'removed write callback is quiet')
                local pref = emu.addMemoryCallback(function() end, emu.memCallbackType.ppuWrite, 0x2000)
                assert(type(pref) == 'number' and emu.removeMemoryCallback(pref), 'ppu callbacks can be added / removed')
                print('mcb-ok')
            ");
            r.Run(32);
            var l = r.Out.FirstOrDefault(x => x.StartsWith("mcb\t") || x.StartsWith("mcb "))?.Split('\t', ' ');
            Check(l != null && int.Parse(l[1]) >= 25 && int.Parse(l[2]) >= 25 && int.Parse(l[3]) is >= 25 and <= 31 && l[4] == "0",
                "Mesen: addMemoryCallback write/read/exec fire with (address, value): " + string.Join(" ", l ?? new[] { "?" }));
            Check(r.Out.Contains("mcb-ok") && r.Lua.LastError == null, "Mesen: removeMemoryCallback, PPU callback registration " + (r.Lua.LastError ?? ""));
            // value replacement: CPU write of $0710 through the bus
            var s = SyntheticRig();
            s.Start("emu.addMemoryCallback(function(addr, value) return value + 1 end, emu.callbackType.write, 0x0710)");
            // the idle ROM never writes: drive a write through the debugger-free CPU path by poking code into RAM? use the bus hook directly
            ((IBusHooks)s.Lua).OnAccess(0x0710, 0x41, true);
            Check(s.Nes.Ram[0x710] == 0x42 && s.Lua.LastError == null, $"Mesen: a write callback's return value replaces the written RAM value ({s.Nes.Ram[0x710]:X2})");
        }

        // ---- drawing details, timed draws, state, input, misc
        {
            var r = New();
            r.Run(30);
            r.Start(@"
                emu.drawRectangle(10, 20, 30, 40, 0x00FF00, true)
                emu.drawRectangle(1, 2, 3, 4, 0x400000FF)
                emu.drawLine(0, 0, 10, 10)
                emu.drawPixel(5, 5, 0xFF0000)
                emu.drawString(100, 100, 'three frames', 0xFFFFFF, 0xFF000000, 0, 3)
                emu.drawString(100, 110, 'later', 0xFFFFFF, 0xFF000000, 0, 1, 2)
                local sz = emu.getScreenSize(); assert(sz.width == 256 and sz.height == 240)
                local m = emu.measureString('abc'); assert(m.width == 15 and m.height == 9, 'Mesen metrics: ' .. m.width .. 'x' .. m.height)
                local m2 = emu.measureString('aaaa bbbb', 30); assert(m2.height == 18 and m2.width == 26, 'measureString wraps (Mesen keeps the space on the first line): ' .. m2.width .. 'x' .. m2.height)
                local st = emu.getState()
                assert(st.cpu.pc == st['cpu.pc'] and st.cpu.pc == debugger.getregister('pc') and st.ppu.frameCount == emu.framecount() and st['ppu.scanline'] ~= nil)
                emu.setState({ ['cpu.a'] = 0x5A })
                assert(emu.getState().cpu.a == 0x5A, 'setState flat key')
                local png = emu.takeScreenshot(); assert(png:sub(2, 4) == 'PNG' and #png > 100, 'takeScreenshot is a PNG string')
                local buf = emu.getScreenBuffer(); assert(#buf == 256 * 240 and buf[1] == emu.getPixel(0, 0), 'getScreenBuffer / getPixel')
                local ri = emu.getRomInfo(); assert(ri.name ~= nil and ri.format == 'iNes', 'getRomInfo')
                assert(emu.isKeyPressed('A') == false, 'no key down')
                assert(type(emu.getInput(0).a) == 'boolean')
                emu.log('logged', 1)
                emu.displayMessage('Info', 'hello')
                emu.frameadvance()
                emu.frameadvance()
                emu.frameadvance()
                emu.clearScreen()
                emu.frameadvance()
            ");
            var c0 = r.Lua.Overlay.Cmds;
            Check(c0.Length >= 5 && c0[0].Kind == OverlayKind.Rect && c0[0].Color == 0xFF00FF00 && c0[0].Outline == 0 && c0[0].X2 == 39 && c0[0].Y2 == 59,
                "Mesen: drawRectangle(x, y, w, h, color, fill) filled");
            Check(c0.Length >= 5 && c0[1].Color == 0 && c0[1].Outline == 0xBF0000FF && c0[2].Color == 0xFFFFFFFF && c0[3].Color == 0xFFFF0000,
                "Mesen: outline rectangle with alpha 0x40 -> 0xBF, default white line, pixel colour");
            Check(c0.Length >= 5 && c0.Any(x => x.Text == "three frames") && !c0.Any(x => x.Text == "later"), "Mesen: delayed drawString not shown yet");
            Check(r.Out.Contains("logged 1") && r.Out.Contains("[Info] hello") && r.Lua.LastError == null, "Mesen: state/input/screenshot/romInfo/log helpers " + (r.Lua.LastError ?? ""));
            r.Run(1);
            var c1 = r.Lua.Overlay.Cmds;
            r.Run(1);
            var c2 = r.Lua.Overlay.Cmds;
            r.Run(1);
            var c3 = r.Lua.Overlay.Cmds;
            r.Run(1);
            var c4 = r.Lua.Overlay.Cmds;
            Check(c1.Any(x => x.Text == "three frames") && !c1.Any(x => x.Text == "later") && c2.Any(x => x.Text == "three frames") && c2.Any(x => x.Text == "later")
                  && !c3.Any(x => x.Text == "three frames") && !c3.Any(x => x.Text == "later") && c4.Length == 0,
                $"Mesen: frameCount / delay ({c1.Length}, {c2.Length}, {c3.Length}, {c4.Length} commands)");

            // setInput in inputPolled starts SMB like joypad.set
            var g = New();
            g.Start(@"
                local f = 0
                emu.addEventCallback(function()
                  if f >= 100 and f < 106 then emu.setInput({ start = true }, 0) end
                  f = f + 1
                end, emu.eventType.inputPolled)
                emu.addEventCallback(function() if f == 102 then print('in', emu.getInput(0).start and 'down' or 'up') end end, emu.eventType.endFrame)");
            g.Run(200);
            Check(g.Nes.Ram[0x770] == 1 && g.Out.Any(l => l.Replace('\t', ' ') == "in down"), "Mesen: emu.setInput in inputPolled reaches the game, getInput reflects it");
            var o = New();
            o.Start("emu.setInput(0, { a = true })");
            Check(o.Lua.LastError == null, "Mesen 0.9 setInput(port, input) order accepted");
        }

        // ---- getScreenBuffer / setScreenBuffer round trip draws an image over the picture
        {
            var r = New();
            r.Run(60);
            r.Start("emu.addEventCallback(function() local b = emu.getScreenBuffer(); for i = 1, 256 * 8 do b[i] = 0x00FF00 end; emu.setScreenBuffer(b) end, emu.eventType.endFrame)");
            r.Run(2);
            var img = r.Lua.Overlay.Cmds.FirstOrDefault(x => x.Kind == OverlayKind.Image);
            Check(img.Pixels != null && img.Pixels[0] == 0xFF00FF00 && img.Pixels[256 * 8] == (0xFF000000 | r.Nes.Ppu.FrameBuffer[256 * 8]), "Mesen: setScreenBuffer image (converted colours)");
            var buf = new uint[1024 * 960];
            OverlayRenderer.Render(r.Lua.Overlay, OverlayView.From(new DisplayOptions(), 1024, 960), buf);
            var v = OverlayView.From(new DisplayOptions(), 1024, 960);
            int y = v.DestY + (int)((2 - v.CropTop) * v.ScaleY) + 1, x = v.DestX + 40;
            Check(buf[y * 1024 + x] == 0xFF00FF00, $"setScreenBuffer rendered at the picture's scale ({buf[y * 1024 + x]:X8})");
        }
    }

    static void CanvasTests(Func<Rig> New)
    {
        {
            var r = New();
            r.Run(10);
            r.Start(@"
                local c = gui.createcanvas(64, 48)
                assert(c.width == 64 and c.height == 48)
                c:Clear(0xFF0000FF)
                c:DrawRectangle(10, 10, 5, 5, 'red', 'red')
                c.DrawLine(0, 40, 63, 40, 'yellow')
                c:DrawText(2, 2, 'Hi', 'white')
                c:DrawPixel(60, 2, 0xFF00FF00)
                c:DrawEllipse(30, 20, 10, 10, 'white')
                c:DrawArc(40, 10, 10, 10, 0, 180, 'white')
                c:DrawPolygon({{0, 0}, {5, 0}, {0, 5}}, 50, 30, 'cyan')
                c:SetTitle('Watch')
                c:Refresh()
                local n = gui.canvas(64, 32, 'native')
                n:clear('#202020')
                n:box(0, 0, 63, 15, nil, 'white')
                n:text(2, 4, 'ok', 'lime', 'clear')
                local frames = 0
                while true do
                  frames = frames + 1
                  n:graph('g', frames % 10, 0, 16, 64, 16, 0, 10)
                  emu.frameadvance()
                end");
            var cs = r.Lua.Canvases;
            Check(cs.Length == 2 && cs[0].Width == 64 && cs[0].Height == 48 && cs[0].Title == "Watch" && cs[1].Title == "native", "canvas: created with size and title (" + cs.Length + ") " + (r.Lua.LastError ?? ""));
            if (cs.Length == 2)
            {
                var p = cs[0].Snapshot();
                Check(p[47 * 64 + 1] == 0xFF0000FF, $"canvas: Clear fills ({p[47 * 64 + 1]:X8})");
                Check(p[12 * 64 + 12] == 0xFFFF0000, $"canvas: DrawRectangle fill ({p[12 * 64 + 12]:X8})");
                Check(p[2 * 64 + 60] == 0xFF00FF00 && p[40 * 64 + 20] == 0xFFFFFF00, "canvas: DrawPixel / DrawLine (dot-call) at canvas pixels");
                Check(p.Take(64 * 10).Count(x => x == 0xFFFFFFFF) > 5, "canvas: DrawText draws glyphs");
                int v0 = cs[1].Version;
                r.Run(3);
                Check(cs[1].Version > v0, "canvas: published again each frame something was drawn");
                var q = cs[1].Snapshot();
                Check(q[0] == 0xFFFFFFFF && q.Take(64 * 16).Any(x => x == 0xFF00FF00) && q.Skip(64 * 16).Any(x => x != 0xFF202020), "canvas: native box / text / graph");
                int v1 = cs[0].Version;
                r.Run(2);
                Check(cs[0].Version == v1, "canvas: nothing drawn = no new picture (retained)");
            }
            r.Lua.Stop();
            Check(r.Lua.Canvases.Length == 0 && cs.All(c => c.Closed), "canvas: closed when the script stops");
        }
        {
            var r = New();
            r.Start("local c = gui.canvas(16, 16) c:close() local ok = pcall(c.clear, c) assert(not ok) print('closed-ok') local ok2, e = pcall(gui.createcanvas, 0, 10) assert(not ok2) print('size-ok')");
            Check(r.Out.Contains("closed-ok") && r.Out.Contains("size-ok") && r.Lua.Canvases.Length == 0, "canvas: close() removes it; bad size is an error " + (r.Lua.LastError ?? ""));
            r = New();
            r.Start("for i = 1, 9 do gui.canvas(8, 8) end");
            Check(r.Lua.LastError != null && r.Lua.LastError.Contains("at most"), "canvas: limited to " + LuaHost.MaxCanvases);
            r = New();
            r.Start("local c = gui.canvas(300, 200) while true do for i = 1, 5000 do c:pixel(i % 300, i % 200, 'white') end emu.frameadvance() end");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            r.Run(10);
            Check(r.Lua.LastError == null && r.Lua.Canvases[0].Snapshot().Count(x => x == 0xFFFFFFFF) > 100, $"canvas: 50000 retained draws without unbounded growth ({sw.Elapsed.TotalMilliseconds:0} ms for 10 frames)");
        }
    }

    static void EditorTests(Func<Rig> New)
    {
        Check(LuaSyntax.TryParseError("my script.lua:(12,5-9): attempt to index a nil value", out var ch, out int ln, out int col) && ch == "my script.lua" && ln == 12 && col == 5,
            $"editor: error location parsed ({ch}:{ln}:{col})");
        Check(LuaSyntax.TryParseError("Lua error: test:(3,1): boom", out ch, out ln, out _) && ch == "test" && ln == 3, "editor: console line with prefix");
        Check(!LuaSyntax.TryParseError("bad argument #1 to 'text'", out _, out _, out _), "editor: message without position");
        var r = New();
        r.Start("local a = 1\nlocal b = 2\nemu.frameadvance()\n\nprint(nil .. 'x')");
        r.Run(2);
        Check(LuaSyntax.TryParseError(r.Lua.LastError, out ch, out ln, out _) && ch == "test" && ln == 5, "editor: real runtime error points at its line: " + r.Lua.LastError);
        r = New();
        r.Start("local x = 1\nif x then\n  y = = 2\nend");
        Check(LuaSyntax.TryParseError(r.Lua.LastError, out ch, out ln, out _) && ln == 3, "editor: syntax error line: " + r.Lua.LastError);

        string code = "local x = 'a\\'b' -- note\n--[==[ long\ncomment ]==] y = 0x1F + 3.5e2 [[str\n]] emu.read(1) t.end_ = nil";
        var toks = new List<LuaToken>();
        LuaSyntax.Tokenize(code, 0, code.Length, toks);
        string Kinds() => string.Join(",", toks.Select(t => t.Kind + ":" + code.Substring(t.Start, t.Length).Replace("\n", "\\n")));
        Check(toks.Select(t => t.Kind).SequenceEqual(new[] { LuaTokenKind.Keyword, LuaTokenKind.String, LuaTokenKind.Comment, LuaTokenKind.Comment,
            LuaTokenKind.Number, LuaTokenKind.Number, LuaTokenKind.String, LuaTokenKind.Api, LuaTokenKind.Number, LuaTokenKind.Keyword }), "editor: lexer tokens " + Kinds());
        // a window in the middle of a long comment is still a comment
        int mid = code.IndexOf("comment", StringComparison.Ordinal);
        toks.Clear();
        LuaSyntax.Tokenize(code, mid, mid + 4, toks);
        Check(toks.Count == 1 && toks[0].Kind == LuaTokenKind.Comment && toks[0].Start == mid && toks[0].Length == 4, "editor: visible-range lexing knows the state above");
        var big = string.Concat(Enumerable.Repeat("local t = { 'abc', 123, --[[c]] x = 0x10 } -- comment\n", 20000));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        toks.Clear();
        LuaSyntax.Tokenize(big, big.Length - 4000, big.Length, toks);
        Check(sw.ElapsedMilliseconds < 200 && toks.Count > 100, $"editor: lexing the end of a {big.Length / 1024} KB file: {sw.Elapsed.TotalMilliseconds:0.0} ms");
    }
}
