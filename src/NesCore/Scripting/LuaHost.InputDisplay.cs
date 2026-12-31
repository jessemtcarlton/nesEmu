using System.Globalization;
using MoonSharp.Interpreter;
using NesCore.Systems;

namespace NesCore.Scripting;

// The input display for scripts: inputdisplay.get / set / reset (the on-screen display's look while the script runs; the user's
// settings come back when it stops), inputdisplay.draw / text / size (a controller or a device anywhere on the screen or on a
// canvas, with the live input or a table of the script's own, e.g. a TAS plan) and input.layout() (the running system's ports,
// buttons and devices, so a script can be written once for every system). Drawing goes through InputDisplayDrawer, the same code
// the apps' display uses.
public sealed partial class LuaHost
{
    InputDisplay? _ownDisplay;

    /// <summary>The front end's input display, or one of the script's own when the host has none (tests).</summary>
    InputDisplay ScriptInputDisplay => _env.InputDisplay ?? (_ownDisplay ??= new InputDisplay());

    /// <summary>The console whose input layout scripts see (the NES unless the host says otherwise).</summary>
    IConsoleCore InputCore => _env.Core ?? _nes;

    static readonly string[] SetKeys = ["enabled", "mode", "corner", "size", "scale", "opacity", "x", "y", "players"];
    static readonly string[] DrawKeys = ["mode", "scale", "opacity", "label", "backdrop"];

    void RegisterInputDisplay(Table g)
    {
        var t = NewTable();
        g["inputdisplay"] = t;
        Fn(t, "get", a => DynValue.NewTable(DisplayTable()));
        Fn(t, "set", a =>
        {
            var tb = a[0].Type == DataType.Table ? a[0].Table : throw BadArg(0, "inputdisplay.set", "table", a[0]);
            var (o, on) = ParseSet(tb, ScriptInputDisplay.Current);
            ScriptInputDisplay.SetScript(o, on);
            return DynValue.Nil;
        });
        Fn(t, "reset", a => { ScriptInputDisplay.ClearScript(); return DynValue.Nil; });
        Fn(t, "draw", a => DrawInputDisplay(a, "inputdisplay.draw"));
        Fn(t, "text", a =>
        {
            const string fn = "inputdisplay.text";
            var core = InputCore;
            var (port, device) = Which(a, 0, fn, core.Input);
            var f = InputFor(a, 1, fn, core, port, device);
            string? label = port < 0 || (a[2].Type == DataType.Boolean && !a[2].Boolean) ? null
                : a[2].IsNil() || a[2].Type == DataType.Boolean ? InputDisplayDrawer.PlayerLabel(port) : Str(a, 2, fn);
            return DynValue.NewString(port >= 0 ? InputDisplayDrawer.PadText(core.Input, core.System, port, core.Input.GetButtons(f, port), label)
                                                 : InputDisplayDrawer.DeviceText(core.Input, device!, f));
        });
        Fn(t, "size", a =>
        {
            const string fn = "inputdisplay.size";
            var core = InputCore;
            var (port, device) = Which(a, 0, fn, core.Input);
            var opts = DrawOpts(a, 1, fn, port, core.Input.Ports.Count);
            var f = ScriptInputDisplay.Capture(core).Frame;
            var (w, h) = PartSize(core, port, device, opts, f);
            return DynValue.NewTuple(D(w), D(h));
        });
        ((Table)g["gui"])["inputdisplay"] = t["draw"];

        var input = g.Get("input").Type == DataType.Table ? g.Get("input").Table : NewTable();
        g["input"] = input;
        Fn(input, "layout", a => DynValue.NewTable(LayoutTable(InputCore)));
        RegisterKeyboard(input); // LuaHost.Keyboard.cs
        RegisterDevices(input); // LuaHost.Devices.cs
    }

    // ------------------------------------------------------------------ get / set

    static string CornerName(InputDisplayCorner c) => c switch
    {
        InputDisplayCorner.TopLeft => "topleft", InputDisplayCorner.TopRight => "topright", InputDisplayCorner.BottomRight => "bottomright", _ => "bottomleft",
    };

    Table DisplayTable()
    {
        var d = ScriptInputDisplay;
        var o = d.Current;
        var t = NewTable();
        t["enabled"] = B(d.IsOn(d.UserEnabled));
        t["mode"] = DynValue.NewString(o.Mode == InputDisplayMode.Text ? "text" : "diagram");
        t["corner"] = DynValue.NewString(CornerName(o.Corner));
        t["size"] = DynValue.NewString(o.Size.ToString().ToLowerInvariant());
        t["scale"] = D(o.ScaleFor());
        t["opacity"] = D(o.Opacity / 100.0);
        if (!float.IsNaN(o.X)) { t["x"] = D(o.X); t["y"] = D(o.Y); }
        var p = NewTable();
        for (int i = 0, n = 1; i < 31; i++) if (o.ShowsPlayer(i)) p[n++] = D(i + 1);
        t["players"] = DynValue.NewTable(p);
        t["script"] = B(d.ScriptOverride);
        return t;
    }

    static ScriptRuntimeException Bad(string fn, string msg) => new($"{fn}: {msg}");

    static InputDisplayCorner ParseCorner(string s, string fn) => s.ToLowerInvariant().Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal) switch
    {
        "tl" or "topleft" => InputDisplayCorner.TopLeft,
        "tr" or "topright" => InputDisplayCorner.TopRight,
        "bl" or "bottomleft" => InputDisplayCorner.BottomLeft,
        "br" or "bottomright" => InputDisplayCorner.BottomRight,
        _ => throw Bad(fn, $"unknown corner '{s}' (tl, tr, bl, br)"),
    };

    static InputDisplayMode ParseMode(DynValue v, string fn) => v.Type == DataType.String ? v.String.ToLowerInvariant() switch
    {
        "text" => InputDisplayMode.Text,
        "diagram" or "pad" or "controller" => InputDisplayMode.Diagram,
        _ => throw Bad(fn, $"unknown mode '{v.String}' (\"text\" or \"diagram\")"),
    } : throw Bad(fn, "mode must be \"text\" or \"diagram\"");

    static float ParseNumber(DynValue v, string fn, string what, float min, float max)
    {
        var n = v.CastToNumber();
        if (n == null || double.IsNaN(n.Value) || n.Value < min || n.Value > max)
            throw Bad(fn, $"{what} must be a number from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}");
        return (float)n.Value;
    }

    static (InputDisplayOptions Options, bool? Enabled) ParseSet(Table tb, InputDisplayOptions o)
    {
        const string fn = "inputdisplay.set";
        bool? on = null;
        float x = float.NaN, y = float.NaN;
        foreach (var pair in tb.Pairs)
        {
            string k = pair.Key.Type == DataType.String ? pair.Key.String.ToLowerInvariant() : throw Bad(fn, "fields are named (enabled, mode, corner, ...)");
            var v = pair.Value;
            switch (k)
            {
                case "enabled": on = v.Type == DataType.Boolean ? v.Boolean : throw Bad(fn, "enabled must be true or false"); break;
                case "mode": o = o with { Mode = ParseMode(v, fn) }; break;
                case "corner": o = o with { Corner = ParseCorner(v.Type == DataType.String ? v.String : throw Bad(fn, "corner must be a string"), fn), X = float.NaN, Y = float.NaN }; break;
                case "size":
                    o = o with
                    {
                        Scale = 0,
                        Size = v.Type == DataType.String ? v.String.ToLowerInvariant() switch
                        {
                            "s" or "small" => InputDisplaySize.Small, "m" or "medium" => InputDisplaySize.Medium, "l" or "large" => InputDisplaySize.Large,
                            _ => throw Bad(fn, $"unknown size '{v.String}' (small, medium, large)"),
                        } : throw Bad(fn, "size must be \"small\", \"medium\" or \"large\""),
                    };
                    break;
                case "scale": o = o with { Scale = ParseNumber(v, fn, "scale", 0.25f, 8) }; break;
                case "opacity": o = o with { Opacity = Math.Max(10, (int)MathF.Round(ParseNumber(v, fn, "opacity", 0, 1) * 100)) }; break;
                case "x": x = ParseNumber(v, fn, "x", -4096, 4096); break;
                case "y": y = ParseNumber(v, fn, "y", -4096, 4096); break;
                case "players": o = o with { Players = ParsePlayers(v, fn) }; break;
                default: throw Bad(fn, $"unknown field '{pair.Key.ToPrintString()}' ({string.Join(", ", SetKeys)})");
            }
        }
        if (float.IsNaN(x) != float.IsNaN(y)) throw Bad(fn, "give both x and y (or a corner)");
        if (!float.IsNaN(x)) o = o with { X = x, Y = y };
        return (o, on);
    }

    static int ParsePlayers(DynValue v, string fn)
    {
        if (v.Type == DataType.String && v.String.Equals("all", StringComparison.OrdinalIgnoreCase)) return 0xFF;
        int mask = 0;
        void One(DynValue p)
        {
            var n = p.CastToNumber();
            if (n == null || n.Value != Math.Floor(n.Value) || n.Value < 1 || n.Value > 8) throw Bad(fn, "players are numbers from 1 to 8");
            mask |= 1 << ((int)n.Value - 1);
        }
        if (v.Type == DataType.Table) foreach (var p in v.Table.Values) One(p);
        else One(v);
        if (mask == 0) throw Bad(fn, "players is empty");
        return mask;
    }

    // ------------------------------------------------------------------ draw

    readonly record struct DrawOptions(InputDisplayMode Mode, float Scale, float Alpha, string? Label, bool Backdrop);

    /// <summary>Player number (1-based) or device name at argument <paramref name="i"/>: (port, null) or (-1, device).</summary>
    static (int Port, string? Device) Which(CallbackArguments a, int i, string fn, InputLayout layout)
    {
        var v = a[i];
        if (v.Type == DataType.String)
        {
            foreach (var d in layout.Devices) if (string.Equals(d, v.String, StringComparison.OrdinalIgnoreCase)) return (-1, d);
            if (int.TryParse(v.String, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pn) && pn >= 1 && pn <= layout.Ports.Count) return (pn - 1, null);
            throw Bad(fn, $"no device '{v.String}'" + (layout.Devices.Count > 0 ? $" (devices: {string.Join(", ", layout.Devices)})" : " on this system"));
        }
        var n = v.CastToNumber() ?? throw BadArg(i, fn, "player number or device name", v);
        int port = (int)Math.Floor(n) - 1;
        if (port < 0 || port >= layout.Ports.Count) throw Bad(fn, $"player {n.ToString(CultureInfo.InvariantCulture)} does not exist (1 to {layout.Ports.Count})");
        return (port, null);
    }

    /// <summary>The input to show: live (argument nil), a table of button / control names, or (for a player) a raw button mask.</summary>
    InputFrame InputFor(CallbackArguments a, int i, string fn, IConsoleCore core, int port, string? device)
    {
        var v = a[i];
        if (v.IsNil()) return ScriptInputDisplay.Capture(core).Frame;
        var layout = core.Input;
        var f = new InputFrame();
        if (v.Type == DataType.Number && port >= 0) { layout.SetButtons(ref f, port, (uint)(long)v.Number); return f; }
        if (v.Type != DataType.Table) throw BadArg(i, fn, "table of buttons", v);
        foreach (var pair in v.Table.Pairs)
        {
            if (pair.Key.Type != DataType.String) throw Bad(fn, "input keys are button names");
            string name = pair.Key.String;
            int value = pair.Value.Type switch
            {
                DataType.Boolean => pair.Value.Boolean ? 1 : 0,
                DataType.Number => (int)Math.Clamp(Math.Round(pair.Value.Number), int.MinValue, int.MaxValue),
                DataType.Nil => 0,
                _ => throw Bad(fn, $"{name} must be true / false or a number"),
            };
            if (port >= 0)
            {
                var buttons = layout.Ports[port].Buttons;
                int bit = -1;
                for (int k = 0; k < buttons.Count; k++) if (string.Equals(buttons[k], name, StringComparison.OrdinalIgnoreCase)) bit = k;
                if (bit < 0) throw Bad(fn, $"no button '{name}' on {layout.Ports[port].Name} ({string.Join(", ", buttons)})");
                uint m = layout.GetButtons(f, port);
                layout.SetButtons(ref f, port, value != 0 ? m | 1u << bit : m & ~(1u << bit));
            }
            else
            {
                InputControl? c = null;
                foreach (var x in layout.Controls) if (x.Device == device && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)) c = x;
                if (c == null) throw Bad(fn, $"no control '{name}' on the {device} ({string.Join(", ", layout.Controls.Where(x => x.Device == device).Select(x => x.Name))})");
                c.Write(ref f, value);
            }
        }
        // a device's position given without its "aimed" bit means it is aimed
        if (port < 0)
            foreach (var c in layout.Controls)
                if (c.Device == device && c.Kind == InputControlKind.Valid && !v.Table.Pairs.Any(p => p.Key.Type == DataType.String && string.Equals(p.Key.String, c.Name, StringComparison.OrdinalIgnoreCase)))
                    c.Write(ref f, 1);
        return f;
    }

    DrawOptions DrawOpts(CallbackArguments a, int i, string fn, int port, int portCount)
    {
        var o = ScriptInputDisplay.Current;
        var d = new DrawOptions(o.Mode, o.ScaleFor(), 1f, null, true);
        bool labelSet = false;
        var v = a[i];
        if (!v.IsNil())
        {
            if (v.Type != DataType.Table) throw BadArg(i, fn, "table of options", v);
            foreach (var pair in v.Table.Pairs)
            {
                string k = pair.Key.Type == DataType.String ? pair.Key.String.ToLowerInvariant() : throw Bad(fn, "options are named (mode, scale, ...)");
                var x = pair.Value;
                switch (k)
                {
                    case "mode": d = d with { Mode = ParseMode(x, fn) }; break;
                    case "scale": d = d with { Scale = ParseNumber(x, fn, "scale", 0.25f, 8) }; break;
                    case "opacity": d = d with { Alpha = ParseNumber(x, fn, "opacity", 0, 1) }; break;
                    case "backdrop": d = d with { Backdrop = x.Type == DataType.Boolean ? x.Boolean : throw Bad(fn, "backdrop must be true or false") }; break;
                    case "label":
                        labelSet = true;
                        d = d with { Label = x.Type switch
                        {
                            DataType.Boolean => x.Boolean && port >= 0 ? InputDisplayDrawer.PlayerLabel(port) : null,
                            DataType.String or DataType.Number => x.ToPrintString(),
                            _ => throw Bad(fn, "label must be true / false or a string"),
                        } };
                        break;
                    default: throw Bad(fn, $"unknown option '{pair.Key.ToPrintString()}' ({string.Join(", ", DrawKeys)})");
                }
            }
        }
        if (!labelSet && port >= 0 && (d.Mode == InputDisplayMode.Text || portCount > 1)) d = d with { Label = InputDisplayDrawer.PlayerLabel(port) };
        return d;
    }

    static (float W, float H) PartSize(IConsoleCore core, int port, string? device, DrawOptions d, in InputFrame f)
    {
        var layout = core.Input;
        var (w, h) = d.Mode == InputDisplayMode.Text
            ? InputDisplayDrawer.TextSize(port >= 0 ? InputDisplayDrawer.PadTextLength(layout, core.System, port, d.Label) : InputDisplayDrawer.DeviceTextLength(layout, device!, f))
            : port >= 0 ? InputDisplayDrawer.PadSize(layout, core.System, port) : InputDisplayDrawer.DeviceSize(layout, device!);
        float pad = d.Backdrop ? 2 * InputDisplay.Padding : 0;
        return ((w + pad) * d.Scale, (h + pad) * d.Scale);
    }

    /// <summary>inputdisplay.draw(x, y, player | device, [input], [options]) / gui.inputdisplay / canvas:inputdisplay: returns the
    /// width and height drawn.</summary>
    DynValue DrawInputDisplay(CallbackArguments a, string fn)
    {
        float x = (float)Num(a, 0, fn), y = (float)Num(a, 1, fn);
        var core = InputCore;
        var layout = core.Input;
        var (port, device) = Which(a, 2, fn, layout);
        var f = InputFor(a, 3, fn, core, port, device);
        var d = DrawOpts(a, 4, fn, port, layout.Ports.Count);
        var (w, h) = PartSize(core, port, device, d, f);
        float alpha = d.Alpha * _opacity, s = d.Scale, pad = d.Backdrop ? InputDisplay.Padding * s : 0;
        var sp = _space;
        if (d.Backdrop) InputDisplayDrawer.DrawBackdrop(_target, sp, x, y, w, h, alpha);
        if (port >= 0)
        {
            uint buttons = layout.GetButtons(f, port);
            if (d.Mode == InputDisplayMode.Text) InputDisplayDrawer.DrawPadText(_target, sp, layout, core.System, port, buttons, x + pad, y + pad, s, alpha, d.Label);
            else InputDisplayDrawer.DrawPad(_target, sp, layout, core.System, port, buttons, x + pad, y + pad, s, alpha, d.Label);
        }
        else if (d.Mode == InputDisplayMode.Text) InputDisplayDrawer.DrawDeviceText(_target, sp, layout, device!, f, x + pad, y + pad, s, alpha);
        else InputDisplayDrawer.DrawDevice(_target, sp, layout, device!, f, x + pad, y + pad, s, alpha);
        return DynValue.NewTuple(D(w), D(h));
    }

    // ------------------------------------------------------------------ input.layout

    /// <summary>Short id of a system for scripts.</summary>
    public static string SystemId(ConsoleSystem s) => s switch
    {
        ConsoleSystem.Nes => "nes", ConsoleSystem.GameBoy => "gb", ConsoleSystem.GameBoyColor => "gbc", ConsoleSystem.SuperNes => "snes",
        ConsoleSystem.GameBoyAdvance => "gba", ConsoleSystem.VirtualBoy => "vb", ConsoleSystem.PokemonMini => "pokemini",
        ConsoleSystem.GameAndWatch => "gw", ConsoleSystem.Sg1000 => "sg1000", ConsoleSystem.MasterSystem => "sms",
        ConsoleSystem.GameGear => "gg", ConsoleSystem.MegaDrive => "md", ConsoleSystem.Sega32X => "32x", ConsoleSystem.SegaCd => "segacd",
        ConsoleSystem.PcEngine => "pce", ConsoleSystem.SuperGrafx => "sgx", ConsoleSystem.PcEngineCd => "pcecd", _ => Platforms.IdOf(s), // a plugin platform's id
    };

    Table LayoutTable(IConsoleCore core)
    {
        var layout = core.Input;
        var t = NewTable();
        t["system"] = DynValue.NewString(SystemId(core.System));
        t["name"] = DynValue.NewString(ConsoleSystems.Name(core.System));
        var ports = NewTable();
        for (int i = 0; i < layout.Ports.Count; i++)
        {
            var p = layout.Ports[i];
            var pt = NewTable();
            pt["player"] = D(i + 1);
            pt["name"] = DynValue.NewString(p.Name);
            pt["connected"] = B(layout.PortConnected(core, i));
            var bt = NewTable();
            for (int k = 0; k < p.Buttons.Count; k++) bt[k + 1] = DynValue.NewString(p.Buttons[k]);
            pt["buttons"] = DynValue.NewTable(bt);
            ports[i + 1] = DynValue.NewTable(pt);
        }
        t["ports"] = DynValue.NewTable(ports);
        var devices = NewTable();
        for (int i = 0; i < layout.Devices.Count; i++)
        {
            string name = layout.Devices[i];
            var dt = NewTable();
            dt["name"] = DynValue.NewString(name);
            dt["connected"] = B(layout.DeviceConnected(core, name));
            var ct = NewTable();
            int n = 1;
            foreach (var c in layout.Controls)
            {
                if (c.Device != name) continue;
                var cc = NewTable();
                cc["name"] = DynValue.NewString(c.Name);
                cc["kind"] = DynValue.NewString(c.Kind switch { InputControlKind.Axis => "axis", InputControlKind.Valid => "valid", _ => "button" });
                if (c.Kind == InputControlKind.Axis) { cc["min"] = D(c.Min); cc["max"] = D(c.Max); }
                ct[n++] = DynValue.NewTable(cc);
            }
            dt["controls"] = DynValue.NewTable(ct);
            devices[i + 1] = DynValue.NewTable(dt);
        }
        t["devices"] = DynValue.NewTable(devices);
        if (KeyboardTable(layout.Keyboard) is { } kt) t["keyboard"] = DynValue.NewTable(kt);
        return t;
    }
}
