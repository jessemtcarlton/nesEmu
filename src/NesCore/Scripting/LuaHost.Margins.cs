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
        // the pointer in the view's output pixels (bars included): gui.mouse() -> {x, y, picturex, picturey, left, right, middle, inside}
        Fn(gui, "mouse", a =>
        {
            var m = _env.Mouse;
            var t = MouseTable(m.ViewX, m.ViewY, m);
            t["picturex"] = D(m.X); t["picturey"] = D(m.Y);
            return DynValue.NewTable(t);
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
        // the pointer in the bar's own output pixels: {x, y, inside, left, right, middle}; x = y = -1 when it is not over the bar
        t["mouse"] = DynValue.NewCallback((c, a) =>
        {
            var m = _env.Mouse;
            var bar = ScriptMargins.Bar(ScriptMargins.LastView, side);
            bool inside = m.ViewX >= 0 && m.ViewY >= 0 && m.ViewX >= bar.X && m.ViewX < bar.Right && m.ViewY >= bar.Y && m.ViewY < bar.Bottom;
            return DynValue.NewTable(MouseTable(inside ? m.ViewX - bar.X : -1, inside ? m.ViewY - bar.Y : -1, m));
        });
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

    Table MouseTable(int x, int y, LuaMouse m)
    {
        var t = NewTable();
        t["x"] = D(x); t["y"] = D(y); t["inside"] = B(x >= 0 && y >= 0);
        t["left"] = B(m.Left); t["right"] = B(m.Right); t["middle"] = B(m.Middle);
        return t;
    }
}
