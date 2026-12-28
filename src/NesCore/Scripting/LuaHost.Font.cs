using MoonSharp.Interpreter;

namespace NesCore.Scripting;

// Smooth text (SmoothFont): gui.font sets the face, size, bold, outline, shadow and alignment that gui.text, textbox, hud,
// hudbox and measure use until it is changed; gui.text(x, y, text, {options}) styles one call. Without either, the text
// functions draw the 5x7 pixel font exactly as before.
public sealed partial class LuaHost
{
    /// <summary>A smooth text style. <see cref="Size"/> 0 = the default for the space (10 picture pixels, 16 output pixels);
    /// <see cref="Outline"/> / <see cref="Shadow"/> null = the function's default.</summary>
    sealed record TextStyle(SmoothFace Face, float Size, uint? Outline, uint? Shadow, byte Align, bool Pixel);

    /// <summary>gui.font's style, or null: the 5x7 pixel font.</summary>
    TextStyle? _font;

    static readonly TextStyle DefaultSmooth = new(SmoothFace.Sans, 0, null, null, 0, false);

    void RegisterFont(Table gui)
    {
        _font = null;
        Fn(gui, "font", a =>
        {
            if (a[0].IsNil()) _font = null;
            else
            {
                var st = ParseStyle(a[0], DefaultSmooth, "font", out _, out _);
                _font = st.Pixel ? null : st;
            }
            return DynValue.Nil;
        });
    }

    /// <summary>A style from a face name ("sans", "mono", "bold", "pixel") or an options table over <paramref name="from"/>;
    /// colour and box come back separately (only a table names them).</summary>
    TextStyle ParseStyle(DynValue v, TextStyle from, string fn, out uint? color, out uint? back)
    {
        color = back = null;
        if (v.Type == DataType.String) return WithFace(from, v.String, fn, null);
        if (v.Type != DataType.Table) throw new ScriptRuntimeException($"{fn}: give a font name (\"sans\", \"mono\", \"pixel\") or a table of options");
        var t = v.Table;
        DynValue Opt(params string[] keys)
        {
            foreach (var k in keys) { var x = t.Get(k); if (!x.IsNil()) return x; }
            return DynValue.Nil;
        }
        uint? ColorOpt(string key, params string[] more)
        {
            var x = Opt([key, .. more]);
            if (x.IsNil()) return null;
            if (x.Type == DataType.Boolean && x.Boolean) return ApplyOpacity(key == "shadow" ? 0xC0000000 : 0xFF000000); // true: black
            if (!TryParseColor(x, out uint c)) throw new ScriptRuntimeException($"{fn}: unknown {key} colour '{x.ToPrintString()}'");
            return ApplyOpacity(c);
        }
        var st = from;
        var face = Opt("font", "face");
        var bold = Opt("bold");
        if (!face.IsNil() || !bold.IsNil())
            st = WithFace(st, face.IsNil() ? null : face.Type == DataType.String ? face.String : throw new ScriptRuntimeException(fn + ": font must be a name"), fn,
                bold.IsNil() ? null : bold.CastToBool());
        var size = Opt("size");
        if (!size.IsNil())
        {
            double n = size.CastToNumber() ?? throw new ScriptRuntimeException(fn + ": size must be a number");
            st = st with { Size = (float)Math.Clamp(n, 1, 512) };
        }
        if (ColorOpt("outline") is { } o) st = st with { Outline = o };
        if (ColorOpt("shadow") is { } sh) st = st with { Shadow = sh };
        var align = Opt("align");
        if (!align.IsNil())
            st = st with
            {
                Align = (align.Type == DataType.String ? align.String.ToLowerInvariant() : "") switch
                {
                    "left" => 0, "center" or "centre" or "middle" => 1, "right" => 2,
                    _ => throw new ScriptRuntimeException(fn + ": align is \"left\", \"center\" or \"right\""),
                },
            };
        color = ColorOpt("color", "colour", "fg");
        back = ColorOpt("back", "background", "box", "bg");
        return st;
    }

    static TextStyle WithFace(TextStyle st, string? name, string fn, bool? bold)
    {
        bool isBold = bold ?? st.Face is SmoothFace.SansBold or SmoothFace.MonoBold;
        bool mono = st.Face is SmoothFace.Mono or SmoothFace.MonoBold;
        bool pixel = st.Pixel;
        if (name != null)
        {
            pixel = false;
            switch (name.Trim().ToLowerInvariant())
            {
                case "sans" or "default" or "smooth" or "normal" or "chakra petch": mono = false; break;
                case "bold": mono = false; isBold = bold ?? true; break;
                case "mono" or "monospace" or "fixed" or "jetbrains mono": mono = true; break;
                case "pixel" or "5x7": pixel = true; break;
                default: throw new ScriptRuntimeException($"{fn}: unknown font '{name}' (sans, bold, mono, pixel)");
            }
        }
        var face = mono ? (isBold ? SmoothFace.MonoBold : SmoothFace.Mono) : (isBold ? SmoothFace.SansBold : SmoothFace.Sans);
        return st with { Face = face, Pixel = pixel };
    }

    float SmoothSize(TextStyle st, OverlaySpace space) => st.Size > 0 ? st.Size : space == OverlaySpace.Nes || space == OverlaySpace.Hud ? 10 : 16;

    /// <summary>gui.text / textbox with smooth text: (x, y, text, {options}) or, while gui.font is set, the old positional
    /// arguments (colour, outline or box, size as a multiple of the font's size). False: draw the pixel font instead.</summary>
    bool SmoothText(CallbackArguments a, string fn, bool box)
    {
        bool table = a[3].Type == DataType.Table;
        if (!table && _font == null) return false;
        float x = (float)Num(a, 0, fn), y = (float)Num(a, 1, fn);
        string s = Str(a, 2, fn);
        var st = _font ?? DefaultSmooth;
        uint fg, outline, back = 0;
        float scale = 1;
        if (table)
        {
            st = ParseStyle(a[3], st, fn, out var c, out var b);
            if (st.Pixel) return PixelFromTable(x, y, s, c, b, st, box);
            fg = c ?? ApplyOpacity(0xFFFFFFFF);
            back = b ?? (box ? ApplyOpacity(0xB0000000) : 0);
            outline = st.Outline ?? (box ? 0 : ApplyOpacity(0xFF000000));
        }
        else
        {
            fg = Col(a, 3, fn, 0xFFFFFFFF);
            if (box) { back = Col(a, 4, fn, 0xB0000000); outline = st.Outline ?? 0; }
            else outline = a[4].IsNil() ? st.Outline ?? ApplyOpacity(0xFF000000) : Col(a, 4, fn, 0);
            scale = (float)Math.Clamp(Num(a, 5, fn, 1), 0.05, 64);
        }
        AddSmooth(x, y, s, fg, outline, back, st.Shadow ?? 0, st, SmoothSize(st, _space) * scale, HudAnchor.None);
        return true;
    }

    /// <summary>gui.text(x, y, text, {font = "pixel", ...}): the 5x7 font with the table's colours (size = multiplier).</summary>
    bool PixelFromTable(float x, float y, string s, uint? color, uint? back, TextStyle st, bool box)
    {
        float size = st.Size > 0 ? st.Size : _space != OverlaySpace.Nes ? 2 : 1;
        uint fg = color ?? ApplyOpacity(0xFFFFFFFF);
        if (box || back is > 0) Add(OverlayKind.Text, x, y, 0, 0, fg, st.Outline ?? 0, size, s, back ?? ApplyOpacity(0xB0000000));
        else Add(OverlayKind.Text, x, y, 0, 0, fg, st.Outline ?? ApplyOpacity(0xFF000000), size, s);
        return true;
    }

    /// <summary>gui.hud / hudbox with smooth text (anchor, text, [colour], [outline or box], [size multiple], [dx], [dy]).</summary>
    bool SmoothHud(CallbackArguments a, string fn, bool box)
    {
        bool table = a[2].Type == DataType.Table;
        if (!table && _font == null) return false;
        var an = ParseAnchor(Str(a, 0, fn));
        string s = Str(a, 1, fn);
        var st = _font ?? DefaultSmooth;
        uint fg, outline, back = 0;
        float scale = 1, dx, dy;
        if (table)
        {
            st = ParseStyle(a[2], st, fn, out var c, out var b);
            if (st.Pixel) st = st with { Pixel = false };
            fg = c ?? ApplyOpacity(0xFFFFFFFF);
            back = b ?? (box ? ApplyOpacity(0xB0000000) : 0);
            outline = st.Outline ?? (box ? 0 : ApplyOpacity(0xFF000000));
            dx = (float)Num(a, 3, fn, 0); dy = (float)Num(a, 4, fn, 0);
        }
        else
        {
            fg = Col(a, 2, fn, 0xFFFFFFFF);
            if (box) { back = Col(a, 3, fn, 0xB0000000); outline = st.Outline ?? 0; }
            else outline = a[3].IsNil() ? st.Outline ?? ApplyOpacity(0xFF000000) : Col(a, 3, fn, 0);
            scale = (float)Math.Clamp(Num(a, 4, fn, 1), 0.05, 64);
            dx = (float)Num(a, 5, fn, 0); dy = (float)Num(a, 6, fn, 0);
        }
        AddSmooth(dx, dy, s, fg, outline, back, st.Shadow ?? 0, st with { Align = 0 }, SmoothSize(st, OverlaySpace.Hud) * scale, an);
        return true;
    }

    /// <summary>gui.measure(text, [size multiple | {options}]) with smooth text: width and height in the current space's units.</summary>
    DynValue? SmoothMeasure(CallbackArguments a)
    {
        bool table = a[1].Type == DataType.Table;
        if (!table && _font == null) return null;
        string s = Str(a, 0, "measure");
        var st = _font ?? DefaultSmooth;
        float scale = 1;
        if (table)
        {
            st = ParseStyle(a[1], st, "measure", out _, out _);
            if (st.Pixel)
            {
                OverlayRenderer.Measure(s, out int cols, out int lines);
                float k = st.Size > 0 ? st.Size : 1;
                return DynValue.NewTuple(D((cols * Font5x7.Advance - 1) * k), D((lines * Font5x7.LineHeight - 1) * k));
            }
        }
        else scale = (float)Math.Clamp(Num(a, 1, "measure", 1), 0.05, 64);
        var (w, h) = SmoothFont.Measure(st.Face, s, SmoothSize(st, _space) * scale);
        return DynValue.NewTuple(D(w), D(h));
    }

    void AddSmooth(float x, float y, string s, uint fg, uint outline, uint back, uint shadow, TextStyle st, float size, HudAnchor anchor)
    {
        _target.Add(new OverlayCmd
        {
            Kind = OverlayKind.Text, Space = anchor != HudAnchor.None ? OverlaySpace.Hud : _space, Anchor = anchor,
            X1 = x, Y1 = y, Color = fg, Outline = outline, Back = back, Shadow = shadow, Size = size, Text = s,
            Font = 2, Face = st.Face, Align = st.Align,
        });
    }
}
