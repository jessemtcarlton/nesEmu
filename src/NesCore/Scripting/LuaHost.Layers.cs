using MoonSharp.Interpreter;
using NesCore.Systems;

namespace NesCore.Scripting;

// layers.*: the running console's layer switches (NesCore.Systems.ILayerControl), the same ones as View > Layers. A change is
// refused, not raised, while netplay, a movie or hardcore mode runs (the call returns false and the reason), and on a system
// without switches.
//   layers.list()            -> { {name=, shown=, top=, cantop=}, ... } in the console's order
//   layers.options()         -> { {name=, on=}, ... }
//   layers.set(name, shown)  -> true, or false and the reason
//   layers.priority(option, on) / layers.priority("top", layer or nil) -> true, or false and the reason
//   layers.top(layer or nil) -> as layers.priority("top", ...)
//   layers.reset()           -> every layer shown, every option off
//   layers.locked()          -> the reason the switches are off now, or nil
public sealed partial class LuaHost
{
    LayerSettings? _ownLayers;

    LayerSettings LayerChoices => _env.Layers ?? (_ownLayers ??= new LayerSettings());

    void RegisterLayers(Table g)
    {
        var t = NewTable();
        g["layers"] = t;
        Fn(t, "list", _ =>
        {
            var r = NewTable();
            if (LayerSettings.Of(Core) is not { } c) return DynValue.NewTable(r);
            var v = c.LayerView;
            for (int i = 0; i < c.LayerSwitches.Count; i++)
            {
                var e = NewTable();
                e["name"] = c.LayerSwitches[i];
                e["shown"] = B(!v.Hides(i));
                e["top"] = B(v.OnTop == i);
                e["cantop"] = B((c.OnTopLayers >> i & 1) != 0);
                r[i + 1] = e;
            }
            return DynValue.NewTable(r);
        });
        Fn(t, "options", _ =>
        {
            var r = NewTable();
            if (LayerSettings.Of(Core) is not { } c) return DynValue.NewTable(r);
            var v = c.LayerView;
            for (int i = 0; i < c.PriorityOptions.Count; i++)
            {
                var e = NewTable();
                e["name"] = c.PriorityOptions[i];
                e["on"] = B(v.Has(i));
                r[i + 1] = e;
            }
            return DynValue.NewTable(r);
        });
        Fn(t, "set", a => LayerResult(LayerChoices.SetLayer(Core, Str(a, 0, "set"), a[1].IsNil() || a[1].CastToBool())));
        Fn(t, "priority", a =>
        {
            string name = Str(a, 0, "priority");
            if (string.Equals(name, "top", StringComparison.OrdinalIgnoreCase))
                return LayerResult(LayerChoices.SetOnTop(Core, a[1].IsNil() ? null : Str(a, 1, "priority")));
            return LayerResult(LayerChoices.SetOption(Core, name, a[1].IsNil() || a[1].CastToBool()));
        });
        Fn(t, "top", a => LayerResult(LayerChoices.SetOnTop(Core, a[0].IsNil() ? null : Str(a, 0, "top"))));
        Fn(t, "reset", _ => LayerResult(LayerChoices.Reset(Core)));
        Fn(t, "locked", _ => LayerChoices.Locked is { } why ? DynValue.NewString(why) : DynValue.Nil);
    }

    static DynValue LayerResult(string? why) => why == null ? DynValue.True : DynValue.NewTuple(DynValue.False, DynValue.NewString(why));
}
