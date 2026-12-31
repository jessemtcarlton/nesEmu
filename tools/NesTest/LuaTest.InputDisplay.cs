using GbaCore;
using GbCore;
using NesCore;
using NesCore.Scripting;
using SnesCore;

/// <summary>The input display for scripts: inputdisplay.get / set / reset (and the user's look coming back when the script stops),
/// inputdisplay.draw on the screen and on a canvas with live input and with a table of the script's own, inputdisplay.text / size,
/// input.layout() for every system, and clean errors for bad arguments.</summary>
static partial class LuaTest
{
    const uint Cyan = NesCore.Branding.Theme.Cyan;

    static int CountColor(uint[] px, uint rgb) => px.Count(c => (c & 0xFFFFFF) == (rgb & 0xFFFFFF));

    static void InputDisplayTests(Func<Rig> New)
    {
        // ---- get / set / reset, and the user's look back when the script stops
        {
            var r = New();
            var user = InputDisplayOptions.Default with { Mode = InputDisplayMode.Text, Corner = InputDisplayCorner.TopRight };
            r.Env.Id = new InputDisplay { Options = user };
            r.Start(@"
                local g = inputdisplay.get()
                assert(g.mode == 'text' and g.corner == 'topright' and g.enabled == false and g.size == 'medium' and g.opacity == 1, 'defaults')
                assert(#g.players == 8 and g.players[1] == 1 and g.script == false, 'players')
                inputdisplay.set{ enabled = true, mode = 'diagram', corner = 'bl', size = 'large', opacity = 0.5, players = {2} }
                g = inputdisplay.get()
                assert(g.enabled and g.mode == 'diagram' and g.corner == 'bottomleft' and g.size == 'large' and g.scale == 1.5, 'set')
                assert(g.opacity == 0.5 and #g.players == 1 and g.players[1] == 2 and g.script, 'set 2')
                inputdisplay.set{ x = 20, y = 30, scale = 2 }
                g = inputdisplay.get()
                assert(g.x == 20 and g.y == 30 and g.scale == 2, 'position')
                print('id-set-ok')
                while true do emu.frameadvance() end");
            r.Run(2);
            var d = r.Env.Id;
            Check(r.Out.Contains("id-set-ok") && r.Lua.LastError == null, "inputdisplay: get / set " + (r.Lua.LastError ?? ""));
            Check(d.IsOn(false) && d.Current.Mode == InputDisplayMode.Diagram && d.Current.Size == InputDisplaySize.Large && d.Current.Opacity == 50
                && d.Current.Players == 2 && d.Current.X == 20 && d.Current.Scale == 2 && d.Options == user, "inputdisplay: the app's display follows the script, the user's look is kept");
            r.Lua.Stop();
            Check(!d.ScriptOverride && d.Current == user && !d.IsOn(false), "inputdisplay: the user's look comes back when the script stops");
            r = New();
            r.Env.Id = d;
            r.Start("inputdisplay.set{ mode = 'diagram' } inputdisplay.reset() assert(inputdisplay.get().mode == 'text') print('reset-ok')");
            Check(r.Out.Contains("reset-ok") && !d.ScriptOverride, "inputdisplay: reset " + (r.Lua.LastError ?? ""));
        }

        // ---- draw on the screen: live input and a table of the script's own; text and size
        {
            var r = New();
            r.Input = _ => new PortInput { Pad1 = Controller.A | Controller.Up };
            r.Start(@"
                local w, h = inputdisplay.draw(10, 20, 1)
                local sw, sh = inputdisplay.size(1)
                assert(w == sw and h == sh and w > 60 and h > 20, 'size ' .. w .. 'x' .. h)
                while true do
                  inputdisplay.draw(10, 20, 1)
                  inputdisplay.draw(10, 120, 2, { B = true, start = true }, { mode = 'text', scale = 2, label = 'plan' })
                  print('live:' .. inputdisplay.text(1))
                  print('plan:' .. inputdisplay.text(2, { B = true, Start = true }))
                  print('raw:' .. inputdisplay.text(2, 0x81, false))
                  emu.frameadvance()
                end");
            r.Run(3);
            Check(r.Lua.LastError == null && r.Out.Contains("live:P1 .^.. . A ... ..") && r.Out.Contains("plan:P2 .... B . ... St") && r.Out.Contains("raw:...> . A ... .."),
                "inputdisplay: text of live, planned and raw input " + (r.Lua.LastError ?? string.Join("|", r.Out.Where(l => l.Contains(':')).Take(3))));
            var ov = r.Lua.Overlay;
            Check(!ov.IsEmpty && ov.Cmds.Any(c => c.Kind == OverlayKind.Text && c.Text == "plan"), "inputdisplay: draw adds overlay commands (label shown)");
            var buf = new uint[512 * 480];
            OverlayRenderer.Render(ov, new OverlayView(512, 480, 0, 0, 512, 480, 0, 0, 256, 240), buf);
            int lit = CountColor(buf, Cyan);
            Check(lit > 50, $"inputdisplay: held buttons lit in the accent ({lit} pixels)");
            Check(buf.Skip(40 * 2 * 512).Take(512 * 2 * 50).Any(c => c >> 24 != 0), "inputdisplay: the diagram is where it was asked for");
        }

        // ---- draw on a canvas (canvas:inputdisplay and gui.inputdisplay through a canvas)
        {
            var r = New();
            r.Start(@"
                local c = gui.canvas(120, 60, 'pad')
                c:clear('black')
                local w, h = c:inputdisplay(2, 2, 1, { A = true, left = true })
                assert(w > 0 and h > 0)
                c:DrawInputDisplay(2, 40, 1, { B = true }, { mode = 'text' })
                c:refresh()
                print('canvas-ok')");
            var cs = r.Lua.Canvases;
            Check(r.Out.Contains("canvas-ok") && cs.Length == 1 && CountColor(cs[0].Snapshot(), Cyan) > 20, "inputdisplay: drawn on a canvas " + (r.Lua.LastError ?? ""));
        }

        // ---- input.layout() for every system (devices: the NES light gun, paddle, mat, mic, mahjong controller and the Famicom expansion
        // devices; the Game Boy tilt; the Super NES's multitap pads, mouse and guns), and drawing another system's controller
        foreach (var (core, id, buttons, ports) in new (NesCore.Systems.IConsoleCore Core, string Id, string Buttons, int Ports)[]
                 {
                     (new Nes(), "nes", "A,B,Select,Start,Up,Down,Left,Right", 4), (new GameBoy(), "gb", "A,B,Select,Start,Up,Down,Left,Right", 1),
                     (new Snes(), "snes", "B,Y,Select,Start,Up,Down,Left,Right,A,X,L,R", 5), (new Gba(), "gba", "A,B,Select,Start,Right,Left,Up,Down,R,L", 1),
                 })
        {
            var r = New();
            r.Env.CoreValue = core;
            r.Start(@"
                local l = input.layout()
                local names = {}
                for i, b in ipairs(l.ports[1].buttons) do names[i] = b end
                print('layout:' .. l.system .. ':' .. table.concat(names, ',') .. ':' .. #l.ports .. ':' .. #l.devices)
                local w = inputdisplay.draw(0, 0, 1, { A = true })
                print('drawn:' .. w)
                print('text:' .. inputdisplay.text(1, { A = true }))");
            Check(r.Lua.LastError == null && r.Out.Contains($"layout:{id}:{buttons}:{ports}:{(id == "nes" ? 11 : id == "gb" ? 1 : id == "snes" ? 4 : 0)}") && r.Out.Any(o => o.StartsWith("drawn:", StringComparison.Ordinal)),
                $"input.layout(): {id} " + (r.Lua.LastError ?? string.Join("|", r.Out)));
            if (id == "snes") Check(r.Out.Contains("text:P1 .... . . . A . . ... .."), "inputdisplay.text: Super NES order " + string.Join("|", r.Out));
        }
        {
            var r = New();
            r.Start(@"
                local l = input.layout()
                local z = l.devices[1]
                assert(z.name == 'Zapper' and z.connected == false and #z.controls == 4 and z.controls[1].kind == 'axis' and z.controls[1].max == 255)
                assert(l.ports[1].connected and not l.ports[3].connected, 'ports')
                print('z:' .. inputdisplay.text('zapper', { X = 10, Y = 20, Trigger = true }))
                local w, h = inputdisplay.draw(100, 100, 'Zapper', { X = 10, Y = 20 })
                assert(w > 30 and h > 30)
                print('devices-ok')");
            Check(r.Out.Contains("devices-ok") && r.Out.Contains("z:Zapper 10,20 Trigger"), "input.layout(): NES devices; a device drawn from a table " + (r.Lua.LastError ?? string.Join("|", r.Out)));
        }

        // ---- bad arguments are clean errors (the script sees them with pcall)
        {
            var r = New();
            r.Start(@"
                local function err(f, ...) local ok, e = pcall(f, ...) assert(not ok, 'no error') return tostring(e) end
                local checks = {
                  { err(inputdisplay.set, 5), 'table expected' },
                  { err(inputdisplay.set, { mode = 'sideways' }), 'unknown mode' },
                  { err(inputdisplay.set, { colour = 1 }), 'unknown field' },
                  { err(inputdisplay.set, { corner = 'middle' }), 'unknown corner' },
                  { err(inputdisplay.set, { opacity = 3 }), 'opacity must be' },
                  { err(inputdisplay.set, { players = { 9 } }), 'players are numbers' },
                  { err(inputdisplay.set, { x = 5 }), 'both x and y' },
                  { err(inputdisplay.draw, 0, 0, 7), 'does not exist' },
                  { err(inputdisplay.draw, 0, 0, 1, { Q = true }), 'no button' },
                  { err(inputdisplay.draw, 0, 0, 1, 'A'), 'table of buttons expected' },
                  { err(inputdisplay.draw, 0, 0, 'tilt'), 'no device' },
                  { err(inputdisplay.draw, 0, 0, 1, nil, { size = 2 }), 'unknown option' },
                  { err(inputdisplay.draw, 'x', 0, 1), 'number expected' },
                  { err(inputdisplay.draw, 0, 0, 'Zapper', { Z = 1 }), 'no control' },
                }
                for i, c in ipairs(checks) do assert(c[1]:find(c[2], 1, true), i .. ': ' .. c[1]) end
                print('errors-ok')");
            Check(r.Out.Contains("errors-ok") && r.Lua.LastError == null, "inputdisplay: bad arguments give clear errors " + (r.Lua.LastError ?? ""));
            r = New();
            r.Start("inputdisplay.set{ mode = 'nope' }");
            Check(r.Lua.LastError != null && r.Lua.LastError.Contains("inputdisplay.set: unknown mode 'nope'"), "inputdisplay: an uncaught error stops the script with the message: " + r.Lua.LastError);
        }
    }
}
