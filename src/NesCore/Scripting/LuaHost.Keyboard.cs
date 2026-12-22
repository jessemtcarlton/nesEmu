using MoonSharp.Interpreter;
using NesCore.Systems;

namespace NesCore.Scripting;

// Keyboards for scripts (computers: VIC-20, C64, ...): input.layout().keyboard describes the keys; input.keys() /
// input.keydown(name) read the keys of the frame last applied; input.presskey(name[, frames]) holds a key from the next frame;
// input.type(text) types text like a paste (input.typing() = characters left, input.canceltyping()). Keys a script presses are
// added to the user's in BeforeFrame, so movies record them.
public sealed partial class LuaHost
{
    readonly KeyboardTyper _scriptTyper = new();
    readonly Dictionary<int, int> _keyHolds = new(); // key bit -> frames left

    void RegisterKeyboard(Table input)
    {
        Fn(input, "keys", a =>
        {
            var t = NewTable();
            if (InputCore.Input.Keyboard is { } kb)
            {
                var f = ScriptInputDisplay.Capture(InputCore).Frame;
                int n = 1;
                foreach (var k in kb.Held(f)) t[n++] = DynValue.NewString(k.Name);
            }
            return DynValue.NewTable(t);
        });
        Fn(input, "keydown", a =>
        {
            const string fn = "input.keydown";
            var k = Key(a, 0, fn);
            return B(InputCore.Input.Keyboard!.IsDown(ScriptInputDisplay.Capture(InputCore).Frame, k.Bit));
        });
        Fn(input, "presskey", a =>
        {
            const string fn = "input.presskey";
            var k = Key(a, 0, fn);
            int frames = Math.Clamp(Int(a, 1, fn, 1), 0, 1 << 20);
            if (frames == 0) _keyHolds.Remove(k.Bit); else _keyHolds[k.Bit] = frames;
            return DynValue.Nil;
        });
        Fn(input, "type", a =>
        {
            const string fn = "input.type";
            if (InputCore.Input.Keyboard == null) throw Bad(fn, "this system has no keyboard");
            return D(_scriptTyper.Type(Str(a, 0, fn)));
        });
        Fn(input, "typing", a => D(_scriptTyper.Pending));
        Fn(input, "canceltyping", a => { _scriptTyper.Cancel(); _keyHolds.Clear(); return DynValue.Nil; });
    }

    KeyboardKey Key(CallbackArguments a, int i, string fn)
    {
        var kb = InputCore.Input.Keyboard ?? throw Bad(fn, "this system has no keyboard");
        string name = Str(a, i, fn);
        return kb.Find(name) ?? throw Bad(fn, $"no key '{name}' (keys: {string.Join(", ", kb.Keys.Select(k => k.Name))})");
    }

    /// <summary>BeforeFrame: adds the keys the script holds and types.</summary>
    PortInput ApplyScriptKeys(PortInput input)
    {
        if ((_keyHolds.Count == 0 && !_scriptTyper.Busy) || InputCore.Input.Keyboard is not { } kb) return input;
        var f = input.ToFrame();
        foreach (var bit in _keyHolds.Keys.ToArray())
        {
            kb.Set(ref f, bit, true);
            if (--_keyHolds[bit] <= 0) _keyHolds.Remove(bit);
        }
        _scriptTyper.Step(kb, ref f);
        return PortInput.FromFrame(f);
    }

    void ResetKeyboard() { _scriptTyper.Cancel(); _keyHolds.Clear(); }

    Table? KeyboardTable(InputKeyboard? kb)
    {
        if (kb == null) return null;
        var t = NewTable();
        t["name"] = DynValue.NewString(kb.Name);
        t["width"] = D(kb.Width); t["height"] = D(kb.Height);
        var keys = NewTable();
        int n = 1;
        foreach (var k in kb.Keys)
        {
            var kt = NewTable();
            kt["name"] = DynValue.NewString(k.Name);
            kt["label"] = DynValue.NewString(k.Label);
            if (k.Shifted != null) kt["shifted"] = DynValue.NewString(k.Shifted);
            kt["x"] = D(k.X); kt["y"] = D(k.Y); kt["w"] = D(k.W); kt["h"] = D(k.H);
            if (k.Role != KeyRole.None) kt["role"] = DynValue.NewString(k.Role.ToString().ToLowerInvariant());
            if (k.Locking) kt["locking"] = B(true);
            keys[n++] = DynValue.NewTable(kt);
        }
        t["keys"] = DynValue.NewTable(keys);
        return t;
    }
}
