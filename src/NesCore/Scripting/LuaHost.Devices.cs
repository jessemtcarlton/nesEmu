using MoonSharp.Interpreter;
using NesCore.Systems;

namespace NesCore.Scripting;

// Scripts drive the devices besides the pads: input.set(device, values) sets the controls of a device of input.layout() (a light
// gun's X, Y and Trigger, a mouse's dX / dY and buttons, a paddle's Position, a dial's Turn, a neGcon's I, II and L, a mat's
// numbered buttons, ...) for the next frame, and input.plug(port, choice) picks what a port holds for the next frame. Both are
// written into the frame after the apps' own input (as joypad.set is), so movies record them; they are refused during netplay
// and in hardcore mode.
public sealed partial class LuaHost
{
    /// <summary>A control or a plug a script sets for the next frame.</summary>
    readonly record struct FrameEdit(InputControl? Control, InputPlug? Plug, int Value);

    readonly List<FrameEdit> _frameEdits = [];

    void RegisterDevices(Table input)
    {
        Fn(input, "set", a =>
        {
            const string fn = "input.set";
            RequireWritable(fn);
            var layout = InputCore.Input;
            string device = Str(a, 0, fn);
            var tb = a[1].Type == DataType.Table ? a[1].Table : throw BadArg(1, fn, "table", a[1]);
            var controls = layout.Controls.Where(c => string.Equals(c.Device, device, StringComparison.OrdinalIgnoreCase)).ToList();
            if (controls.Count == 0) throw new ScriptRuntimeException($"{fn}: no device '{device}' (input.layout() lists them: {string.Join(", ", layout.Devices)})");
            foreach (var pair in tb.Pairs)
            {
                if (pair.Key.Type != DataType.String || pair.Value.IsNil()) continue;
                var c = controls.FirstOrDefault(x => string.Equals(x.Name, pair.Key.String.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new ScriptRuntimeException($"{fn}: {controls[0].Device} has no '{pair.Key.String}' ({string.Join(", ", controls.Select(x => x.Name))})");
                if (c.Kind == InputControlKind.Axis)
                {
                    var n = pair.Value.CastToNumber() ?? throw new ScriptRuntimeException($"{fn}: {c.Name} takes a number");
                    _frameEdits.Add(new(c, null, Math.Clamp((int)Math.Round(n), c.Min, c.Max)));
                }
                else _frameEdits.Add(new(c, null, pair.Value.CastToBool() ? 1 : 0));
            }
            return DynValue.Nil;
        });
        Fn(input, "plug", a =>
        {
            const string fn = "input.plug";
            RequireWritable(fn);
            var plugs = InputCore.Input.Plugs;
            if (plugs.Count == 0) throw new ScriptRuntimeException($"{fn}: {ConsoleSystems.Name(InputCore.System)} has no port choices");
            int port = a[0].Type == DataType.Number ? Int(a, 0, fn) - 1 : FindIndex(plugs.Select(p => p.Port), Str(a, 0, fn));
            if ((uint)port >= (uint)plugs.Count)
                throw new ScriptRuntimeException($"{fn}: no port '{a[0]}' ({string.Join(", ", plugs.Select(p => p.Port))})");
            var plug = plugs[port];
            int choice = a[1].Type == DataType.Number ? Int(a, 1, fn) - 1 : plug.IndexOf(Str(a, 1, fn));
            if ((uint)choice >= (uint)plug.Choices.Count)
                throw new ScriptRuntimeException($"{fn}: {plug.Port} takes {string.Join(", ", plug.Choices)}");
            _frameEdits.Add(new(null, plug, choice));
            return DynValue.Nil;
        });
        Fn(input, "plugs", a =>
        {
            // what each port holds in the last frame: { ["Port 1"] = "Paddles", ... }
            var core = InputCore;
            var t = NewTable();
            var f = ScriptInputDisplay.Capture(core).Frame;
            foreach (var p in core.Input.Plugs) t[p.Port] = DynValue.NewString(p.Choices[p.Read(f)]);
            return DynValue.NewTable(t);
        });
    }

    static int FindIndex(IEnumerable<string> names, string name)
    {
        int i = 0;
        foreach (var n in names) { if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return i; i++; }
        return -1;
    }

    /// <summary>input.set / input.plug edits into the frame (once: they hold for the next frame only).</summary>
    PortInput ApplyFrameEdits(PortInput input)
    {
        if (_frameEdits.Count == 0) return input;
        var f = input.ToFrame();
        foreach (var e in _frameEdits)
        {
            e.Control?.Write(ref f, e.Value);
            e.Plug?.Write(ref f, e.Value);
        }
        _frameEdits.Clear();
        return PortInput.FromFrame(f);
    }
}
