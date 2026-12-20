using MoonSharp.Interpreter;

namespace NesCore.Scripting;

// Canvases: drawing surfaces outside the game picture. gui.createcanvas(w, h, [x], [y]) returns a BizHawk-style object
// (Clear, DrawText, DrawRectangle, DrawLine, DrawPixel, DrawEllipse, DrawPolygon, DrawArc, DrawPie, DrawAxis, Refresh, SetTitle,
// SetLocation, GetMouseX/Y...); gui.canvas(w, h, [title]) returns the same object, which also has our lower-case gui-style methods
// (clear, text, textbox, hud, box, drawrect, line, pixel, circle, graph, refresh, settitle, close...). Methods work with both
// c:Method() and c.Method(). The frontends show each canvas in its own window / panel (LuaCanvas.cs).
public sealed partial class LuaHost
{
    public const int MaxCanvases = 8;
    volatile LuaCanvas[] _canvases = Array.Empty<LuaCanvas>();
    int _canvasSeq;

    /// <summary>The running script's canvases (any thread; a new array whenever one is added or closed).</summary>
    public LuaCanvas[] Canvases => _canvases;

    void CloseCanvases()
    {
        var all = _canvases;
        if (all.Length == 0) return;
        foreach (var c in all) c.Closed = true;
        _canvases = Array.Empty<LuaCanvas>();
    }

    void FlushCanvases()
    {
        foreach (var c in _canvases) c.Flush();
    }

    void RegisterCanvas(Table g)
    {
        var gui = (Table)g["gui"];
        Fn(gui, "createcanvas", a => NewCanvas(a, "createcanvas"));
        gui["canvas"] = gui["createcanvas"];
        gui["createCanvas"] = gui["createcanvas"];
    }

    DynValue NewCanvas(CallbackArguments a, string fn)
    {
        int w = Int(a, 0, fn), h = Int(a, 1, fn);
        if (w < 1 || h < 1 || w > LuaCanvas.MaxSize || h > LuaCanvas.MaxSize)
            throw new ScriptRuntimeException($"{fn}: canvas size must be 1..{LuaCanvas.MaxSize} pixels (got {w}x{h})");
        if (_canvases.Length >= MaxCanvases) throw new ScriptRuntimeException($"{fn}: at most {MaxCanvases} canvases");
        string title = "Lua canvas";
        int x = int.MinValue, y = int.MinValue;
        if (a[2].Type == DataType.String) title = a[2].String;
        else if (!a[2].IsNil()) { x = Int(a, 2, fn); y = Int(a, 3, fn, 0); }
        if (a[4].Type == DataType.String) title = a[4].String;
        var c = new LuaCanvas(++_canvasSeq, w, h, title) { LocationX = x, LocationY = y };
        _canvases = _canvases.Append(c).ToArray();
        return DynValue.NewTable(CanvasTable(c));
    }

    Table CanvasTable(LuaCanvas c)
    {
        var t = NewTable();
        var gui = (Table)_script!.Globals["gui"];
        t["width"] = D(c.Width); t["height"] = D(c.Height); t["id"] = D(c.Id);

        void M(string name, Func<CallbackArguments, DynValue> f, params string[] aliases)
        {
            var cb = DynValue.NewCallback((ctx, args) =>
            {
                if (c.Closed) throw new ScriptRuntimeException("the canvas was closed");
                return f(args.SkipMethodCall());
            });
            t[name] = cb;
            foreach (var al in aliases) t[al] = cb;
        }
        // drawing methods reuse the gui.* implementations with the canvas as the target (NES-pixel space = canvas pixels)
        void Via(string guiName, params string[] names)
        {
            var impl = gui.Get(guiName).Callback;
            foreach (var n in names)
                M(n, args => OnCanvas(c, () => impl.ClrCallback(null!, args)));
        }

        // ---- BizHawk names
        Via("drawText", "DrawText", "DrawString");
        Via("drawrect", "DrawRectangle");
        Via("drawBox", "DrawBox");
        Via("drawLine", "DrawLine");
        Via("pixel", "DrawPixel");
        Via("drawEllipse", "DrawEllipse");
        Via("drawPolygon", "DrawPolygon");
        Via("drawAxis", "DrawAxis");
        M("DrawArc", a => { Arc(c, a, "DrawArc", false); return DynValue.Nil; });
        M("DrawPie", a => { Arc(c, a, "DrawPie", true); return DynValue.Nil; });
        M("DrawImage", a => { WarnImage(); return DynValue.Nil; }, "DrawImageRegion", "DrawIcon");
        M("Clear", a => { c.Clear(a[0].IsNil() ? 0xFF000000 : CanvasColor(a, 0, "Clear")); return DynValue.Nil; });
        M("Refresh", a => { c.Flush(); return DynValue.Nil; });
        M("SetTitle", a => { c.SetTitle(Str(a, 0, "SetTitle")); return DynValue.Nil; });
        M("SetLocation", a => { c.LocationY = Int(a, 1, "SetLocation"); c.LocationX = Int(a, 0, "SetLocation"); return DynValue.Nil; });
        M("GetMouseX", a => D(c.MouseX));
        M("GetMouseY", a => D(c.MouseY));
        M("ClearImageCache", a => DynValue.Nil, "SetDefaultForegroundColor", "SetDefaultBackgroundColor", "SetDefaultTextBackground");

        // ---- our gui-style names (colours as in gui.*)
        Via("text", "text", "drawtext");
        Via("textbox", "textbox");
        Via("hud", "hud");
        Via("hudbox", "hudbox");
        Via("box", "box", "rect");
        Via("drawrect", "drawrect");
        Via("line", "line");
        Via("pixel", "pixel");
        Via("circle", "circle");
        Via("graph", "graph");
        Via("measure", "measure");
        Via("inputdisplay", "inputdisplay", "DrawInputDisplay"); // LuaHost.InputDisplay.cs
        M("clear", a => { c.Clear(a[0].IsNil() ? 0xFF000000 : CanvasColor(a, 0, "clear")); return DynValue.Nil; });
        M("refresh", a => { c.Flush(); return DynValue.Nil; });
        M("settitle", a => { c.SetTitle(Str(a, 0, "settitle")); return DynValue.Nil; }, "title");
        M("getmouse", a =>
        {
            var m = NewTable();
            int b = c.MouseButtons;
            m["x"] = D(c.MouseX); m["y"] = D(c.MouseY);
            m["left"] = B((b & 1) != 0); m["right"] = B((b & 2) != 0); m["middle"] = B((b & 4) != 0);
            m["inside"] = B(c.MouseX >= 0 && c.MouseY >= 0);
            return DynValue.NewTable(m);
        });
        M("close", a =>
        {
            c.Closed = true;
            _canvases = _canvases.Where(x => x != c).ToArray();
            return DynValue.Nil;
        }, "Close");
        // the size getters stay callable after close (they are plain values)
        t["getwidth"] = DynValue.NewCallback((ctx, args) => D(c.Width));
        t["getheight"] = DynValue.NewCallback((ctx, args) => D(c.Height));
        return t;
    }

    uint CanvasColor(CallbackArguments a, int i, string fn)
    {
        if (!TryParseColor(a[i], out uint col)) throw new ScriptRuntimeException($"bad argument #{i + 1} to '{fn}' (unknown color '{a[i].ToPrintString()}')");
        return col;
    }

    /// <summary>Runs a gui.* drawing function with the canvas as its target (NES space = canvas pixels, full opacity).</summary>
    DynValue OnCanvas(LuaCanvas c, Func<DynValue> f)
    {
        var (target, space, opacity) = (_target, _space, _opacity);
        _target = c.Pending; _space = OverlaySpace.Nes; _opacity = 1f;
        try { return f(); }
        finally
        {
            (_target, _space, _opacity) = (target, space, opacity);
            if (c.Pending.Count >= LuaCanvas.FlushAt) c.RenderPending();
        }
    }

    /// <summary>BizHawk DrawArc(x, y, w, h, startangle, sweepangle, [line]) / DrawPie(..., [line], [background]): degrees, clockwise from +x.
    /// Drawn as line segments (pies as outlines: the background colour is not filled).</summary>
    void Arc(LuaCanvas c, CallbackArguments a, string fn, bool pie)
    {
        float x = (float)Num(a, 0, fn), y = (float)Num(a, 1, fn), w = (float)Num(a, 2, fn), h = (float)Num(a, 3, fn);
        double start = Num(a, 4, fn), sweep = Num(a, 5, fn);
        uint col = a[6].IsNil() ? 0xFFFFFFFF : CanvasColor(a, 6, fn);
        float cx = x + w / 2, cy = y + h / 2, rx = w / 2, ry = h / 2;
        int n = Math.Clamp((int)(Math.Abs(sweep) / 6) + 1, 2, 120);
        OnCanvas(c, () =>
        {
            float px = 0, py = 0;
            for (int i = 0; i <= n; i++)
            {
                double ang = (start + sweep * i / n) * Math.PI / 180;
                float qx = cx + rx * (float)Math.Cos(ang), qy = cy + ry * (float)Math.Sin(ang);
                if (i > 0) Add(OverlayKind.Line, px, py, qx, qy, col, 0, 1);
                else if (pie) Add(OverlayKind.Line, cx, cy, qx, qy, col, 0, 1);
                px = qx; py = qy;
            }
            if (pie) Add(OverlayKind.Line, px, py, cx, cy, col, 0, 1);
            return DynValue.Nil;
        });
    }
}
