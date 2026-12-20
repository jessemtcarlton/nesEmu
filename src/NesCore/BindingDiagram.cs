using NesCore.Scripting;
using NesCore.Systems;

namespace NesCore;

/// <summary>
/// The controller setup screens' diagram: a console's controller drawn large (the input display's drawing,
/// <see cref="InputDisplayDrawer.DrawPad"/>) with a label box per button beside it, joined to its button by a leader line.
/// Built from a list of button names in the console's own words ("Up", "A", "Select", "Turbo A", ...): names the drawing has a
/// place for land there, any other becomes a labelled pill under it, so a console added later only needs its button list (and a
/// drawing in <see cref="InputDisplayShape"/> to look like itself). Buttons left of the drawing's middle get their boxes on the left,
/// the others on the right, each column in the order of the buttons' heights, boxes as close to level with their button as the
/// column allows. Pure geometry plus the pad's rasterization, shared by the desktop and Android screens.
/// </summary>
public sealed class BindingDiagram
{
    /// <summary>Room (pixels at 1x) between a column of boxes and the drawing, for the leader lines.</summary>
    public const float Lead = 24;

    public ConsoleSystem System { get; }
    /// <summary>A one-port layout of the buttons drawn on the controller (those the drawing has a place for, in the order given).</summary>
    public InputLayout Layout { get; }
    public IReadOnlyList<string> Buttons { get; }
    /// <summary>Callouts, index = button index. A button the drawing has no place for has no line (<see cref="BindingCallout.AnchorX"/>
    /// is NaN) and sits under the shorter column.</summary>
    public IReadOnlyList<BindingCallout> Callouts { get; }
    public float Width { get; }
    public float Height { get; }
    /// <summary>The drawing's top-left in the diagram, its scale (pixels per design unit) and size in pixels.</summary>
    public float PadX { get; }
    public float PadY { get; }
    public float Scale { get; }
    public float PadW { get; }
    public float PadH { get; }

    readonly int[] _bitOf;

    BindingDiagram(ConsoleSystem system, InputLayout layout, IReadOnlyList<string> buttons, int[] bitOf, BindingCallout[] callouts,
        float width, float height, float padX, float padY, float scale, float padW, float padH)
    {
        System = system; Layout = layout; Buttons = buttons; _bitOf = bitOf; Callouts = callouts;
        Width = width; Height = height; PadX = padX; PadY = padY; Scale = scale; PadW = padW; PadH = padH;
    }

    /// <summary>Lays out the diagram <paramref name="width"/> pixels wide with boxes of <paramref name="boxW"/> x <paramref name="boxH"/>
    /// spaced <paramref name="gap"/> apart; the drawing fills the middle (at most <paramref name="maxPadHeight"/> pixels tall,
    /// <paramref name="lead"/> pixels of room each side for the lines, at most <paramref name="maxScale"/> pixels per design unit: the
    /// drawing's 5x7 letters get coarse beyond). The height is what the drawing and the taller column need, at least
    /// <paramref name="minHeight"/> (the drawing then sits in its middle).</summary>
    public static BindingDiagram Build(ConsoleSystem system, IReadOnlyList<string> buttons, float width, float maxPadHeight,
        float boxW, float boxH, float gap, float lead = Lead, float maxScale = 4, float minHeight = 0)
    {
        ArgumentNullException.ThrowIfNull(buttons);
        if (buttons.Count is < 1 or > 32) throw new ArgumentException("1 to 32 buttons", nameof(buttons));
        // buttons the drawing has a place for are drawn; the others (turbo, ...) get a box without a line. With no drawing for
        // the system every button is drawn, as a row of labelled pills.
        var shape = InputDisplayShape.For(system);
        var bitOf = new int[buttons.Count];
        var drawn = new List<string>();
        for (int i = 0; i < buttons.Count; i++)
        {
            bitOf[i] = shape == null || shape.Find(buttons[i]) != null ? drawn.Count : -1;
            if (bitOf[i] >= 0) drawn.Add(buttons[i]);
        }
        if (drawn.Count == 0) { drawn.AddRange(buttons); for (int i = 0; i < bitOf.Length; i++) bitOf[i] = i; }
        var layout = LayoutFor(drawn);
        var (uw, uh) = InputDisplayDrawer.PadSize(layout, system, 0);
        var rects = InputDisplayDrawer.PadButtonRects(layout, system, 0);
        float room = Math.Max(1, width - 2 * (boxW + lead));
        float s = Math.Min(Math.Min(room / uw, maxPadHeight / uh), maxScale);
        s = Math.Max(1, MathF.Floor(s * 4) / 4); // quarter steps: the 5x7 letters stay even
        float padW = uw * s, padH = uh * s;

        // sides by where the button is, each column top to bottom; boxes without a button go under the shorter column
        var left = new List<int>();
        var right = new List<int>();
        float cy(int i) => rects[bitOf[i]].Y + rects[bitOf[i]].H / 2;
        float cx(int i) => rects[bitOf[i]].X + rects[bitOf[i]].W / 2;
        for (int i = 0; i < buttons.Count; i++) if (bitOf[i] >= 0) (cx(i) < uw / 2 ? left : right).Add(i);
        left.Sort((a, b) => cy(a) != cy(b) ? cy(a).CompareTo(cy(b)) : cx(a).CompareTo(cx(b)));
        right.Sort((a, b) => cy(a) != cy(b) ? cy(a).CompareTo(cy(b)) : cx(b).CompareTo(cx(a)));
        for (int i = 0; i < buttons.Count; i++) if (bitOf[i] < 0) (left.Count < right.Count ? left : right).Add(i);
        float Column(int n) => n == 0 ? 0 : n * boxH + (n - 1) * gap;
        float height = MathF.Ceiling(Math.Max(Math.Max(padH + 2, minHeight), Math.Max(Column(left.Count), Column(right.Count))));
        float padX = MathF.Round(boxW + lead + (room - padW) / 2), padY = MathF.Round((height - padH) / 2);

        var callouts = new BindingCallout[buttons.Count];
        foreach (var (side, isRight) in new[] { (left, false), (right, true) })
        {
            var tops = new float[side.Count];
            for (int k = 0; k < side.Count; k++)
            {
                float want = bitOf[side[k]] >= 0 ? padY + cy(side[k]) * s - boxH / 2 : 0;
                tops[k] = Math.Max(want, k == 0 ? 0 : tops[k - 1] + boxH + gap);
            }
            for (int k = side.Count - 1; k >= 0; k--)
                tops[k] = Math.Min(tops[k], k == side.Count - 1 ? height - boxH : tops[k + 1] - gap - boxH);
            for (int k = 0; k < side.Count; k++)
            {
                int i = side[k];
                float x = isRight ? width - boxW : 0, y = MathF.Floor(tops[k]);
                if (bitOf[i] < 0)
                {
                    callouts[i] = new BindingCallout(i, buttons[i], isRight, x, y, boxW, boxH, float.NaN, float.NaN, 0, 0, 0, 0, false);
                    continue;
                }
                var r = rects[bitOf[i]];
                float bx = padX + r.X * s, by = padY + r.Y * s, bw = r.W * s, bh = r.H * s;
                var (ax, ay) = Edge(bx, by, bw, bh, r.Round, isRight ? x : x + boxW, y + boxH / 2);
                callouts[i] = new BindingCallout(i, buttons[i], isRight, x, y, boxW, boxH, ax, ay, bx, by, bw, bh, r.Round);
            }
        }
        return new BindingDiagram(system, layout, buttons, bitOf, callouts, width, height, padX, padY, s, padW, padH);
    }

    /// <summary>Where a line from (<paramref name="tx"/>, <paramref name="ty"/>) to the button's centre meets its outline, pulled in a
    /// little: the line ends on the button without covering its letter.</summary>
    static (float X, float Y) Edge(float x, float y, float w, float h, bool round, float tx, float ty)
    {
        float cx = x + w / 2, cy = y + h / 2, dx = tx - cx, dy = ty - cy, len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1e-3f) return (cx, cy);
        dx /= len; dy /= len;
        float t = round ? w / 2 : Math.Min(Math.Abs(dx) > 1e-6f ? w / 2 / Math.Abs(dx) : float.MaxValue, Math.Abs(dy) > 1e-6f ? h / 2 / Math.Abs(dy) : float.MaxValue);
        t *= 0.7f; // inside the outline, so the end shows which button it is
        return (cx + dx * t, cy + dy * t);
    }

    static readonly Dictionary<string, InputLayout> _layouts = new();

    /// <summary>One layout per button list (the drawer caches its models per layout, so a new one each time would pile up).</summary>
    static InputLayout LayoutFor(IReadOnlyList<string> buttons)
    {
        string key = string.Join('\n', buttons);
        lock (_layouts)
        {
            if (!_layouts.TryGetValue(key, out var l))
                _layouts[key] = l = new InputLayout([new InputPort("Controller", [.. buttons], 0, (buttons.Count + 7) / 8)], InputFrame.PadBytes - 1, 0, 0);
            return l;
        }
    }

    /// <summary>The button whose label box or drawn button is at (x, y), or -1.</summary>
    public int HitTest(float x, float y)
    {
        foreach (var c in Callouts) if (c.BoxContains(x, y)) return c.Button;
        foreach (var c in Callouts) if (c.ButtonContains(x, y)) return c.Button;
        return -1;
    }

    /// <summary>Pixel size of the buffer <see cref="RenderPad"/> fills.</summary>
    public int PadPixelW => (int)MathF.Ceiling(PadW) + 2;
    /// <summary>See <see cref="PadPixelW"/>.</summary>
    public int PadPixelH => (int)MathF.Ceiling(PadH) + 2;

    readonly OverlayBuilder _builder = new();

    /// <summary>Draws the controller with <paramref name="held"/> lit (bit n = button n) into <paramref name="buf"/>
    /// (<see cref="PadPixelW"/> x <see cref="PadPixelH"/>, premultiplied ARGB, cleared first); blit it at
    /// (<see cref="PadX"/>, <see cref="PadY"/>).</summary>
    public void RenderPad(uint held, uint[] buf)
    {
        ArgumentNullException.ThrowIfNull(buf);
        int w = PadPixelW, h = PadPixelH;
        if (buf.Length < w * h) throw new ArgumentException("buffer too small", nameof(buf));
        lock (_builder)
        {
            _builder.Clear();
            uint bits = 0;
            for (int i = 0; i < _bitOf.Length; i++) if (_bitOf[i] >= 0 && (held & 1u << i) != 0) bits |= 1u << _bitOf[i];
            InputDisplayDrawer.DrawPad(_builder, OverlaySpace.Nes, Layout, System, 0, bits, 0, 0, Scale, 1, null);
            var view = new OverlayView(w, h, 0, 0, w, h, 0, 0, w, h);
            OverlayRenderer.Render(_builder.Snapshot(0), view, buf);
        }
    }
}
