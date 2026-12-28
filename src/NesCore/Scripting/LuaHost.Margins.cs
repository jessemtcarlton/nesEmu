using MoonSharp.Interpreter;

namespace NesCore.Scripting;

// gui.margin(side): a surface for one of the bars beside the picture (output pixels from the bar's top-left; ScriptMargins), with
// the gui.* drawing functions as methods and its size of the last frame shown. gui.reserve(side, px): shrinks the picture so
// a bar of at least px output pixels is there (nothing with a TV or handheld frame, whose artwork fixes the picture).
public sealed partial class LuaHost
{
    /// <summary>gui.* drawing functions a margin surface offers as methods (m:text(...), m.text(...)).</summary>
    static readonly string[] MarginDrawing = ["text", "textbox", "box", "rect", "drawrect", "line", "pixel", "circle", "graph", "measure", "inputdisplay"];

    void RegisterMargins(Table gui)
    {
        Fn(gui, "margin", a =>
        {
            string name = Str(a, 0, "margin");
            var side = ScriptMargins.Parse(name) ?? throw new ScriptRuntimeException($"gui.margin: use \"left\", \"right\", \"top\" or \"bottom\" (not '{name}')");
            return DynValue.NewTable(MarginTable(gui, side, name.Trim().ToLowerInvariant()));
        });
        Fn(gui, "reserve", a =>
        {
            if (a[0].IsNil()) { ScriptMargins.ClearReserve(); return DynValue.Nil; }
            string name = Str(a, 0, "reserve");
            var side = ScriptMargins.Parse(name) ?? throw new ScriptRuntimeException($"gui.reserve: use \"left\", \"right\", \"top\" or \"bottom\" (not '{name}')");
            ScriptMargins.SetReserve(side, a[1].IsNil() ? 0 : Int(a, 1, "reserve"));
            return DynValue.Nil;
        });
        // the whole view as the front end last drew it: view size and the picture's rectangle, output pixels
        Fn(gui, "view", a =>
        {
            var v = ScriptMargins.LastView;
            var t = NewTable();
            t["width"] = D(v.ViewW); t["height"] = D(v.ViewH);
            t["x"] = D(v.DestX); t["y"] = D(v.DestY); t["picturewidth"] = D(v.DestW); t["pictureheight"] = D(v.DestH);
            return DynValue.NewTable(t);
        });
    }

    Table MarginTable(Table gui, OverlaySpace side, string name)
    {
        var t = NewTable();
        t["side"] = DynValue.NewString(name);
        (int W, int H) Size() { var bar = ScriptMargins.Bar(ScriptMargins.LastView, side); return (bar.W, bar.H); }
        t["size"] = DynValue.NewCallback((c, a) => { var (w, h) = Size(); return DynValue.NewTuple(D(w), D(h)); });
        t["width"] = DynValue.NewCallback((c, a) => D(Size().W));
        t["height"] = DynValue.NewCallback((c, a) => D(Size().H));
        foreach (var fn in MarginDrawing)
        {
            string guiName = fn;
            t[fn] = DynValue.NewCallback((c, a) =>
            {
                var impl = gui.Get(guiName);
                if (impl.Type != DataType.ClrFunction) throw new ScriptRuntimeException($"gui.{guiName} is not available");
                var args = a.SkipMethodCall();
                var space = _space;
                _space = side;
                try { return impl.Callback.ClrCallback(c, args); }
                finally { _space = space; }
            });
        }
        return t;
    }
}
