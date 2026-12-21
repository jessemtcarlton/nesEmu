using System.Runtime.CompilerServices;
using static NesCore.Display.TvPainter;

namespace NesCore.Display;

// The four handheld frames: a grey portrait "brick", a smaller portrait pocket handheld in coloured (or clear) plastic, a
// wide landscape handheld with shoulder buttons, and a tiny key-ring sized handheld (a small landscape case, the screen on
// top, a little round d-pad and three small round buttons under and beside it). They evoke the form factors of the portable consoles of 1989-2001 (an LCD
// in a dark bezel, a D-pad on the left, two round buttons on the right, Start/Select below) but are our own designs: our own
// proportions, shapes, colours and details, and NO text at all - no maker's name, logo or wordmark, no model name, no
// coloured lettering, no "dot matrix" or "stereo sound" style captions, nothing that reads as another company's trade dress.
// Keep it that way when changing them (public repository, store listing).
//
// Everything is sized in U (the screen opening's height) and lit from the top left, as the TV frames are. The opening holds
// the LCD: the picture and a narrow unlit margin around it. PaintLcd lays the LCD's pixel grid (the handheld's counterpart
// of the CRT's phosphor mask), a recess shadow and the faint reflection of the lens over the picture, unless the glass is
// off (pure pixels: the picture is left untouched).
public static partial class TvFrame
{
    /// <summary>
    /// Proportions of a handheld. Tube: the LCD's unlit margin around the picture, as a fraction of the picture height. Side,
    /// Top, Bottom: the case around the opening, in opening heights. CloseSide / CloseBottom: what must stay in view when the
    /// case runs past the view's edge (<see cref="TvFrameLayout.CloseUp"/>). Pad: room around the case, as a fraction of the
    /// view's shorter side.
    /// </summary>
    readonly record struct HandGeom(float Tube, float Side, float Top, float Bottom, float CloseSide, float CloseBottom, float Pad);

    static HandGeom HandGeomOf(TvFrameStyle s) => s switch
    {
        TvFrameStyle.HandheldBrick => new(0.045f, 0.40f, 0.36f, 1.94f, 0.40f, 0.42f, 0.03f),
        TvFrameStyle.HandheldPocket => new(0.04f, 0.28f, 0.28f, 1.52f, 0.28f, 0.32f, 0.03f),
        // a small landscape case: the controls under the screen, so a close-up only trims its sides
        TvFrameStyle.HandheldTiny => new(0.04f, 0.42f, 0.26f, 0.66f, 0.2f, 0.66f, 0.03f),
        _ => new(0.04f, 0.95f, 0.30f, 0.42f, 0.24f, 0.42f, 0.03f),
    };

    /// <summary>A portrait handheld: its close-up shows the top of the case (screen first); the wide one's shows the middle.</summary>
    static bool PortraitHandheld(TvFrameStyle s) => s is TvFrameStyle.HandheldBrick or TvFrameStyle.HandheldPocket;

    /// <summary>The lightest shade of the monochrome Game Boy palettes (GbCore GbPpu.Greyscale / ClassicGreen), 0xRRGGBB.</summary>
    static uint DmgLight(GameBoyPalette p) => p == GameBoyPalette.ClassicGreen ? 0x9BBC0Fu : 0xFFFFFFu;

    /// <summary>The Pokémon Mini LCD's unlit shade (PmCore Pm.ColorOff), 0xRRGGBB.</summary>
    const uint PokemonMiniLight = 0xB7C4A6u;

    /// <summary>The LCD's lightest shade for a monochrome system's picture (its pixel grid shows it), 0 for a colour LCD.</summary>
    static uint MonoLight(DisplayOptions o) => o.System switch
    {
        Systems.ConsoleSystem.GameBoy => DmgLight(o.GameBoyPalette),
        Systems.ConsoleSystem.PokemonMini => PokemonMiniLight,
        _ => 0,
    };

    /// <summary>A handheld with a reflective monochrome LCD only (no backlit option): the brick and the tiny one.</summary>
    static bool NeverBacklit(TvFrameStyle s) => s is TvFrameStyle.HandheldBrick or TvFrameStyle.HandheldTiny;

    /// <summary>
    /// Layout of a handheld: the whole case when that keeps the picture at least 80 % as large as a close-up would, else the
    /// close-up (a portrait case in a landscape view shows its top down to just below the screen; a wide case in a portrait view
    /// its middle), the case running past the view's edge. Handhelds are never turned: none with a rotated picture.
    /// </summary>
    static TvFrameLayout HandheldLayout(TvFrameStyle s, DisplayOptions o, int viewW, int viewH)
    {
        if (o.QuarterTurns != 0) return default;
        var g = HandGeomOf(s);
        double a = DisplayGeometry.DisplayAspect(o), t = g.Tube;
        double ow1 = a + 2 * t, oh1 = 1 + 2 * t; // the opening per unit of picture height
        double pad = g.Pad * Math.Min(viewW, viewH), aw = viewW - 2 * pad - 1, ah = viewH - 2 * pad - 1;
        double pFull = Math.Min(aw / (ow1 + 2 * g.Side * oh1), ah / (oh1 * (1 + g.Top + g.Bottom)));
        double pClose = Math.Min(aw / (ow1 + 2 * g.CloseSide * oh1), ah / (oh1 * (1 + g.Top + g.CloseBottom)));
        var full = pFull >= 32 ? DisplayGeometry.FitRect(o, (int)Math.Floor(pFull * a), (int)Math.Floor(pFull)) : default;
        var close = pClose >= 32 ? DisplayGeometry.FitRect(o, (int)Math.Floor(pClose * a), (int)Math.Floor(pClose)) : default;
        // a close-up when the whole case would make the picture much smaller; in a portrait view (a phone held upright) the
        // whole case is worth more of the picture than in a landscape one, where a portrait case leaves wide empty sides
        bool closeUp = close.H > 0 && full.H < close.H * (viewH > viewW ? 0.7 : 0.8);
        var fit = closeUp ? close : full;
        if (fit.W <= 0 || fit.H <= 0) return default;
        int tube = Math.Max(1, (int)Math.Round(fit.H * t));
        int ow = fit.W + 2 * tube, oh = fit.H + 2 * tube;
        double bw = ow + 2 * g.Side * oh, bh = oh * (1 + g.Top + g.Bottom);
        if (bw <= viewW && bh <= viewH) closeUp = false; // the larger picture's case fits after all: no close-up
        double bx = (viewW - bw) / 2;
        // a portrait case too tall for the view keeps its top in view (the screen and as much of the controls as fit)
        double by = closeUp && bh + 2 * pad > viewH && PortraitHandheld(s) ? pad : (viewH - bh) / 2;
        int ox = (int)Math.Round(bx + g.Side * oh), oy = (int)Math.Round(by + g.Top * oh);
        return new TvFrameLayout(true, new IntRect(ox + tube, oy + tube, fit.W, fit.H), new IntRect(ox, oy, ow, oh),
            (float)bx, (float)by, (float)bw, (float)bh, oh)
        {
            Glass = o.TvGlass,
            CellsX = o.CroppedWidth, CellsY = o.CroppedHeight,
            LcdLight = MonoLight(o),
            Backlit = o.HandheldBacklight && !NeverBacklit(s),
            Shell = s == TvFrameStyle.HandheldBrick ? HandheldShell.Indigo : o.HandheldShell,
            CloseUp = closeUp,
        };
    }

    /// <summary>The view for a picture of picW x picH in a handheld (window sizing): the wide case whole, a portrait case's
    /// close-up (its top down to just below the screen; a taller window shows the whole case).</summary>
    static (int W, int H) HandheldViewSize(TvFrameStyle s, int picW, int picH)
    {
        var g = HandGeomOf(s);
        int tube = Math.Max(1, (int)Math.Round(picH * g.Tube));
        double ow = picW + 2 * tube, oh = picH + 2 * tube;
        double bw = ow + 2 * g.Side * oh, bh = oh * (1 + g.Top + (PortraitHandheld(s) ? g.CloseBottom : g.Bottom));
        double vw, vh;
        if (bw >= bh) { vh = bh / (1 - 2 * g.Pad); vw = bw + 2 * g.Pad * vh; }
        else { vw = bw / (1 - 2 * g.Pad); vh = bh + 2 * g.Pad * vw; }
        return ((int)Math.Ceiling(vw) + 5, (int)Math.Ceiling(vh) + 5);
    }

    /// <summary>
    /// The width / height a view should have to show this frame best, for a host that can choose its game area's shape (the
    /// Android portrait layout gives a portrait handheld the height of the whole case): the case for a portrait handheld, else
    /// the picture's own aspect.
    /// </summary>
    public static double PreferredViewAspect(DisplayOptions o)
    {
        ArgumentNullException.ThrowIfNull(o);
        var s = o.ActiveTvFrame;
        double a = DisplayGeometry.DisplayAspect(o);
        if (!PortraitHandheld(s)) return a;
        var g = HandGeomOf(s);
        double ow = a + 2 * g.Tube, oh = 1 + 2 * g.Tube;
        return (ow + 2 * g.Side * oh) / (oh * (1 + g.Top + g.Bottom));
    }

    /// <summary>A handheld layout in floats.</summary>
    readonly struct Hand
    {
        public readonly float U, Ox, Oy, Ow, Oh, Bx, By, Bw, Bh, Px, Py, Pw, Ph;
        public readonly int CellsX, CellsY;
        public readonly uint LcdLight;
        public readonly bool Glass, Backlit;
        public readonly HandheldShell Shell;

        public Hand(in TvFrameLayout l)
        {
            U = l.Unit;
            Ox = l.Opening.X; Oy = l.Opening.Y; Ow = l.Opening.W; Oh = l.Opening.H;
            Bx = l.BodyX; By = l.BodyY; Bw = l.BodyW; Bh = l.BodyH;
            Px = l.Picture.X; Py = l.Picture.Y; Pw = l.Picture.W; Ph = l.Picture.H;
            CellsX = Math.Max(1, l.CellsX); CellsY = Math.Max(1, l.CellsY);
            LcdLight = l.LcdLight; Glass = l.Glass; Backlit = l.Backlit; Shell = l.Shell;
        }

        public float Bcx => Bx + Bw / 2;
        public float Ocx => Ox + Ow / 2;
        public float Ocy => Oy + Oh / 2;
        public float Right => Bx + Bw;
        public float Bottom => By + Bh;
    }

    static void PaintHandheld(TvFrameStyle s, in TvFrameLayout l, TvPainter p)
    {
        var h = new Hand(l);
        switch (s)
        {
            case TvFrameStyle.HandheldBrick: PaintBrick(p, h); break;
            case TvFrameStyle.HandheldPocket: PaintPocket(p, h); break;
            case TvFrameStyle.HandheldTiny: PaintTiny(p, h); break;
            default: PaintWide(p, h); break;
        }
    }

    // ------------------------------------------------------------------ shapes and parts shared by the handhelds

    /// <summary>A box with one corner radius for its top corners and another for its bottom ones (signed distance).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float Box2(float x, float y, float x0, float y0, float w, float h, float rTop, float rBottom) =>
        RoundBox(x, y, x0 + w / 2, y0 + h / 2, w / 2, h / 2, y < y0 + h / 2 ? rTop : rBottom);

    /// <summary>The surface the handheld lies on: a dark, faintly cool backdrop with a soft shadow of the case.</summary>
    static void PaintDesk(TvPainter p, Hand h, Func<float, float, float> body)
    {
        float cx = h.Bcx, cy = h.By + h.Bh * 0.4f, rx = Math.Max(h.Bw, h.Bh) * 0.8f;
        p.FillAll((x, y) =>
        {
            float v = y / p.H;
            var c = Rgba.Lerp(Rgba.Hex(0x1b1d24), Rgba.Hex(0x0a0b0e), v);
            float dx = (x - cx) / rx, dy = (y - cy) / rx;
            float glow = MathF.Exp(-(dx * dx + dy * dy) * 1.4f);
            return c.Mul(0.82f + 0.45f * glow).Add((Rand((int)x, (int)y, 9) - 0.5f) * 0.006f);
        });
        float u = h.U;
        p.Fill(h.Bx - u * 0.2f, h.By - u * 0.2f, h.Right + u * 0.3f, h.Bottom + u * 0.3f, (x, y) =>
        {
            float d = body(x - u * 0.03f, y - u * 0.06f);
            return new Rgba(0, 0, 0, 0.6f * (1 - Smooth(-u * 0.05f, u * 0.14f, d)));
        });
    }

    /// <summary>
    /// Moulded plastic, lit from the top left: the base colour with a broad gradient, the case's rounded edge (bevel), the fine
    /// stipple of the mould (times <paramref name="texture"/>: clear plastic is smoother) and a glossy sheen. Returns the colour
    /// at a pixel inside the shape (coverage applied by the caller).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static Rgba Plastic(Rgba c, Hand h, Func<float, float, float> sdf, float x, float y, float d, float edge, float gloss, int seed, float texture = 1)
    {
        float u = h.U;
        float v = (y - h.By) / h.Bh, s = (x - h.Bx) / h.Bw * 2 - 1;
        c = c.Mul(1.06f - 0.16f * v - 0.06f * s * s);
        float sheen = gloss * Smooth(0.75f, 0f, (x - h.Bx) / h.Bw * 0.55f + v * 0.9f);
        return c.Add(0.3f * Bevel(sdf, x, y, d, edge) + 0.55f * texture * Stipple(x, y, u, seed) + sheen);
    }

    /// <summary>
    /// Light wear on a case: a few fine scratches (thin, a little lighter where they catch the light) and faint patches of
    /// grime. Returns a brightness offset.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float Wear(float x, float y, float u, int seed)
    {
        float cw = u * 0.22f;
        int cx = (int)MathF.Floor(x / cw), cy = (int)MathF.Floor(y / cw);
        float best = float.MaxValue;
        for (int dx = -1; dx <= 0; dx++)
            for (int dy = -1; dy <= 0; dy++)
            {
                int ix = cx + dx, iy = cy + dy;
                if (Rand(ix, iy, seed) < 0.82f) continue;
                float sx = (ix + Rand(ix, iy, seed + 1)) * cw, sy = (iy + Rand(ix, iy, seed + 2)) * cw;
                float len = cw * (0.3f + 0.8f * Rand(ix, iy, seed + 3)), ang = Rand(ix, iy, seed + 4) * MathF.PI;
                best = MathF.Min(best, Segment(x, y, sx, sy, sx + len * MathF.Cos(ang), sy + len * MathF.Sin(ang), 0.3f));
            }
        float scratch = 0.035f * (1 - Smooth(0, 1f, best));
        float grime = -0.018f * Smooth(0.55f, 0.8f, Fbm(x / (u * 0.25f), y / (u * 0.25f), 2, seed + 5));
        return scratch + grime;
    }

    /// <summary>A sunken well around a control: darker inside, its lower inner wall lit, its upper one shaded.</summary>
    static void Well(TvPainter p, Func<float, float, float> shape, float x0, float y0, float x1, float y1, float u, float shade)
    {
        p.Fill(x0 - 2, y0 - 2, x1 + 2, y1 + 2, (x, y) =>
        {
            float d = shape(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            // the wall facing the light is lit, the one facing away shaded; a little deeper towards the rim
            float b = Bevel(shape, x, y, d, -u * 0.025f);
            float k = shade * (0.7f + 0.3f * Smooth(-u * 0.04f, 0, d)) + 0.3f * MathF.Max(0, -b);
            var c = new Rgba(0, 0, 0, Math.Min(1, k)).Over(new Rgba(1, 1, 1, 0.16f * MathF.Max(0, b)));
            return c.WithA(c.A * cov);
        });
    }

    /// <summary>A cross-shaped direction pad in a round well: its face slightly domed, a dimple in the middle, raised edges.</summary>
    static void DPad(TvPainter p, string parent, float cx, float cy, float arm, Rgba color, float u)
    {
        float hw = arm * 0.34f, wr = arm * 1.32f, r = arm * 0.08f;
        p.Part("d-pad", parent, cx - wr, cy - wr, cx + wr, cy + wr);
        Well(p, (x, y) => Circle(x, y, cx, cy, wr), cx - wr, cy - wr, cx + wr, cy + wr, u, 0.28f);
        Func<float, float, float> cross = (x, y) => MathF.Min(RoundBox(x, y, cx, cy, arm, hw, r), RoundBox(x, y, cx, cy, hw, arm, r));
        Shadow(p, cx - arm, cy - arm, cx + arm, cy + arm, (x, y) => cross(x - arm * 0.04f, y), arm * 0.07f, arm * 0.14f, 0.6f);
        p.Fill(cx - arm - 2, cy - arm - 2, cx + arm + 2, cy + arm + 2, (x, y) =>
        {
            float d = cross(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float dx = (x - cx) / arm, dy = (y - cy) / arm, rad = MathF.Sqrt(dx * dx + dy * dy);
            // each arm tilts down towards its tip (pressing an arm rocks the pad): lit on the arms facing the light
            float tilt = rad > 0.01f ? -(dx * LightX + dy * LightY) / rad * Smooth(0.3f, 1f, rad) : 0;
            float dimple = 1 - Smooth(0.16f, 0.26f, rad);
            var c = color.Add(0.05f * tilt - 0.05f * dimple + 0.04f * (1 - Smooth(0f, 0.6f, rad)));
            c = c.Add(0.22f * Bevel(cross, x, y, d, arm * 0.1f) + Stipple(x, y, u * 0.6f, 51) * 0.6f);
            // a faint ridge pointing along each arm near its tip
            float ridge = MathF.Abs(dx) > MathF.Abs(dy) ? MathF.Abs(dy) : MathF.Abs(dx);
            c = c.Add(-0.03f * (1 - Smooth(0.0f, 0.05f, ridge)) * Smooth(0.55f, 0.7f, rad) * (1 - Smooth(0.85f, 0.95f, rad)));
            return c.WithA(cov);
        });
    }

    /// <summary>A round face button in a sunken ring: domed, with a soft specular highlight towards the light.</summary>
    static void RoundButton(TvPainter p, string name, string parent, float cx, float cy, float r, Rgba color, float u, float ring = 1.25f)
    {
        float wr = r * ring;
        p.Part(name, parent, cx - wr, cy - wr, cx + wr, cy + wr);
        Well(p, (x, y) => Circle(x, y, cx, cy, wr), cx - wr, cy - wr, cx + wr, cy + wr, u, 0.3f);
        Shadow(p, cx - r, cy - r, cx + r, cy + r, (x, y) => Circle(x, y, cx + r * 0.05f, cy, r), r * 0.1f, r * 0.25f, 0.6f);
        p.Fill(cx - r - 1, cy - r - 1, cx + r + 1, cy + r + 1, (x, y) =>
        {
            float dx = x - cx, dy = y - cy, rad = MathF.Sqrt(dx * dx + dy * dy);
            float cov = Cov(rad - r);
            if (cov <= 0) return Rgba.Clear;
            float rr = rad / r, nx = rad > 0 ? dx / rad : 0, ny = rad > 0 ? dy / rad : 0;
            float side = -(nx * LightX + ny * LightY) * Smooth(0.55f, 1f, rr);
            float hx = dx / r + 0.32f, hy = dy / r + 0.4f;
            float spec = MathF.Exp(-(hx * hx + hy * hy) * 7f);
            var c = color.Mul(1.06f - 0.2f * rr * rr).Add(0.12f * side + 0.2f * spec + Stipple(x, y, u * 0.5f, 53) * 0.5f);
            return c.WithA(cov);
        });
    }

    /// <summary>A rubber pill button (Start / Select) in its slot, at an angle.</summary>
    static void Pill(TvPainter p, string name, string parent, float cx, float cy, float len, float thick, float angle, Rgba color, float u)
    {
        float ca = MathF.Cos(angle), sa = MathF.Sin(angle);
        float ax = cx - ca * (len / 2 - thick / 2), ay = cy - sa * (len / 2 - thick / 2), bx = cx + ca * (len / 2 - thick / 2), by = cy + sa * (len / 2 - thick / 2);
        float sr = thick * 0.75f, ext = len / 2 + thick * 0.3f;
        float ex = MathF.Abs(ca) * (len / 2 - thick / 2) + sr, ey = MathF.Abs(sa) * (len / 2 - thick / 2) + sr;
        p.Part(name, parent, cx - ex, cy - ey, cx + ex, cy + ey);
        Well(p, (x, y) => Segment(x, y, ax, ay, bx, by, sr), cx - ext - sr, cy - ext - sr, cx + ext + sr, cy + ext + sr, u, 0.32f);
        Func<float, float, float> pill = (x, y) => Segment(x, y, ax, ay, bx, by, thick / 2);
        p.Fill(cx - ext - 2, cy - ext - 2, cx + ext + 2, cy + ext + 2, (x, y) =>
        {
            float d = pill(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            // rubber: matte, rounded across its width
            float across = Math.Clamp(-d / (thick / 2), 0, 1);
            var c = color.Mul(0.82f + 0.25f * MathF.Sqrt(across)).Add(0.18f * Bevel(pill, x, y, d, thick * 0.4f) + Stipple(x, y, u * 0.4f, 57));
            return c.WithA(cov);
        });
    }

    /// <summary>Parallel speaker slots at an angle, centred on (cx, cy).</summary>
    static void AngledSlots(TvPainter p, string parent, float cx, float cy, int count, float len, float width, float pitch, float angle)
    {
        float ca = MathF.Cos(angle), sa = MathF.Sin(angle); // along the slot
        float nx = -sa, ny = ca;                            // across the slots
        float ex = MathF.Abs(ca) * len / 2 + MathF.Abs(nx) * pitch * (count - 1) / 2 + width;
        float ey = MathF.Abs(sa) * len / 2 + MathF.Abs(ny) * pitch * (count - 1) / 2 + width;
        p.Part("speaker", parent, cx - ex, cy - ey, cx + ex, cy + ey);
        p.Fill(cx - ex - 2, cy - ey - 2, cx + ex + 2, cy + ey + 2, (x, y) =>
        {
            float across = (x - cx) * nx + (y - cy) * ny;
            float i = Math.Clamp(MathF.Round(across / pitch + (count - 1) / 2f), 0, count - 1);
            float off = (i - (count - 1) / 2f) * pitch;
            float sx = cx + nx * off, sy = cy + ny * off;
            float ax = sx - ca * (len / 2 - width / 2), ay = sy - sa * (len / 2 - width / 2), bx = sx + ca * (len / 2 - width / 2), by = sy + sa * (len / 2 - width / 2);
            float d = Segment(x, y, ax, ay, bx, by, width / 2);
            float cov = Cov(d);
            float lip = Cov(Segment(x, y, ax, ay + width * 0.45f, bx, by + width * 0.45f, width * 0.55f)) * (1 - cov);
            if (cov <= 0 && lip <= 0) return Rgba.Clear;
            if (cov <= 0) return new Rgba(1, 1, 1, 0.2f * lip);
            float depth = Smooth(-width / 2, width / 2, (y - sy));
            return new Rgba(0.03f, 0.03f, 0.035f, 1).Add(0.06f * depth).WithA(cov * 0.95f);
        });
    }

    /// <summary>Speaker holes: a round patch of small holes on a hexagonal grid.</summary>
    static void HoleCluster(TvPainter p, string parent, float cx, float cy, float radius, float pitch)
    {
        float hr = pitch * 0.3f;
        p.Part("speaker", parent, cx - radius, cy - radius, cx + radius, cy + radius);
        float rowH = pitch * 0.866f;
        p.Fill(cx - radius - 2, cy - radius - 2, cx + radius + 2, cy + radius + 2, (x, y) =>
        {
            float j = MathF.Round((y - cy) / rowH);
            float shift = ((int)j & 1) == 0 ? 0 : pitch / 2;
            float i = MathF.Round((x - cx - shift) / pitch);
            float hx = cx + shift + i * pitch, hy = cy + j * rowH;
            float ddx = hx - cx, ddy = hy - cy;
            if (ddx * ddx + ddy * ddy > (radius - hr) * (radius - hr)) return Rgba.Clear;
            float cov = Cov(Circle(x, y, hx, hy, hr));
            float rim = Cov(Circle(x, y, hx, hy + hr * 0.35f, hr * 1.1f)) * (1 - cov);
            if (cov <= 0 && rim <= 0) return Rgba.Clear;
            if (cov <= 0) return new Rgba(1, 1, 1, 0.16f * rim);
            float wall = Smooth(0, hr, Circle(x, y, hx, hy - hr * 0.55f, hr));
            return new Rgba(0.02f, 0.02f, 0.025f, 1).Add(0.06f * wall).WithA(cov);
        });
    }

    /// <summary>The power LED: a small lit lamp in a dark ring.</summary>
    static void Led(TvPainter p, string parent, float cx, float cy, float r, Rgba color)
    {
        p.Part("power lamp", parent, cx - r * 1.4f, cy - r * 1.4f, cx + r * 1.4f, cy + r * 1.4f);
        p.Fill(cx - r * 1.4f - 1, cy - r * 1.4f - 1, cx + r * 1.4f + 1, cy + r * 1.4f + 1, (x, y) =>
            new Rgba(0, 0, 0, 0.55f * Cov(Circle(x, y, cx, cy, r * 1.4f))));
        Lamp(p, cx, cy, r, color);
    }

    /// <summary>
    /// The screen bezel: a glossy dark panel around the LCD (one radius for its top corners, another for the bottom ones), set
    /// a little into the case. The lens over it reflects a broad soft band of light from the top left.
    /// </summary>
    static void Bezel(TvPainter p, Hand h, float x0, float y0, float x1, float y1, float rTop, float rBottom, Rgba color)
    {
        float u = h.U;
        p.Part("bezel", "body", x0, y0, x1, y1);
        Func<float, float, float> shape = (x, y) => Box2(x, y, x0, y0, x1 - x0, y1 - y0, rTop, rBottom);
        // the seam where the bezel meets the case: a fine dark line, lit along its lower side
        p.Fill(x0 - u * 0.02f, y0 - u * 0.02f, x1 + u * 0.02f, y1 + u * 0.02f, (x, y) =>
        {
            float d = shape(x, y);
            if (d < -1 || d > u * 0.012f) return Rgba.Clear;
            return new Rgba(0, 0, 0, 0.5f * (1 - Smooth(0, u * 0.01f, MathF.Abs(d - u * 0.002f))));
        });
        p.Fill(x0 - 1, y0 - 1, x1 + 1, y1 + 1, (x, y) =>
        {
            float d = shape(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float v = (y - y0) / (y1 - y0), w = (x - x0) / (x1 - x0);
            var c = color.Mul(1.05f - 0.18f * v).Add(0.16f * Bevel(shape, x, y, d, u * 0.012f));
            // the lens: a broad diagonal reflection and a crisp highlight along its top edge
            float band = 0.05f * Smooth(0.55f, 0.15f, MathF.Abs(w * 0.8f + v - 0.35f));
            float edge = 0.08f * (1 - Smooth(0, u * 0.01f, MathF.Abs(d + u * 0.008f))) * Smooth(0.6f, 0.1f, v);
            return c.Add(band + edge + Stipple(x, y, u * 0.35f, 61) * 0.25f).WithA(cov);
        });
    }

    // ------------------------------------------------------------------ the LCD

    /// <summary>
    /// Coverage of the pixel column (or row) starting at <paramref name="x"/> (relative to the picture's edge) by the LCD's gaps:
    /// one gap <paramref name="gap"/> wide at the end of every console pixel, <paramref name="cell"/> apart (at the end rather
    /// than centred on the boundary: at an integer scale the gap then falls in one screen pixel, a crisp line, not two soft
    /// ones). Exact at any scale, integer or not.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float GapCover(float x, float cell, float gap)
    {
        int k = (int)MathF.Round((x + 0.5f) / cell);
        float sum = 0;
        for (int j = k - 1; j <= k + 1; j++)
        {
            float g0 = j * cell - gap, g1 = j * cell;
            sum += MathF.Max(0, MathF.Min(g1, x + 1) - MathF.Max(g0, x));
        }
        return MathF.Min(1, sum);
    }

    /// <summary>
    /// Cuts the screen opening and lays the LCD into it: the unlit margin around the picture (opaque), a thin shadow where the
    /// case's lip overhangs it, and over the picture, with the glass on: the pixel grid (light gaps on a monochrome LCD, in its
    /// own lightest shade, so the palette's tint is not doubled; dark gaps on a colour one), the slightly darker look of an
    /// unlit reflective colour LCD, and a faint reflection. Glass off: the picture's pixels are untouched.
    /// </summary>
    static void PaintLcd(TvPainter p, Hand h, Rgba margin)
    {
        float u = h.U;
        Func<float, float, float> open = (x, y) => Box(x, y, h.Ox, h.Oy, h.Ow, h.Oh, u * 0.006f);
        // the lip of the bezel: dark just outside the opening
        p.Fill(h.Ox - u * 0.03f, h.Oy - u * 0.03f, h.Ox + h.Ow + u * 0.03f, h.Oy + h.Oh + u * 0.03f, (x, y) =>
        {
            float d = open(x, y);
            if (d < 0 || d > u * 0.02f) return Rgba.Clear;
            return new Rgba(0, 0, 0, 0.55f * (1 - Smooth(0, u * 0.014f, d)));
        });
        p.Erase(h.Ox - 2, h.Oy - 2, h.Ox + h.Ow + 2, h.Oy + h.Oh + 2, open);
        float cw = h.Pw / h.CellsX, ch = h.Ph / h.CellsY;
        bool mono = h.LcdLight != 0;
        var light = mono ? Rgba.Hex((int)h.LcdLight) : Rgba.Clear;
        // the gaps between a colour LCD's pixels are dark; a monochrome LCD's show its reflector (the lightest shade)
        float gapFrac = mono ? 0.14f : h.Backlit ? 0.10f : 0.13f;
        float gapAlpha = mono ? 0.42f : h.Backlit ? 0.24f : 0.38f;
        float dim = mono || h.Backlit ? 0 : 0.1f;
        float fadeX = Smooth(1.6f, 3.2f, cw), fadeY = Smooth(1.6f, 3.2f, ch); // no grid where a console pixel is under ~2 screen pixels
        float gx = gapFrac * cw, gy = gapFrac * ch;
        bool glass = h.Glass;
        float px0 = h.Px, py0 = h.Py, px1 = h.Px + h.Pw, py1 = h.Py + h.Ph;
        p.Fill(h.Ox - 1, h.Oy - 1, h.Ox + h.Ow + 1, h.Oy + h.Oh + 1, (x, y) =>
        {
            float inside = Cov(open(x, y));
            if (inside <= 0) return Rgba.Clear;
            bool pic = x >= px0 && x < px1 && y >= py0 && y < py1; // pixel centres: the picture rectangle is whole pixels
            // recess: the LCD lies under the lens, the bezel's lip shades its top and left edges
            float sx = x - h.Ox, sy = y - h.Oy;
            float shade = 0.4f * (1 - Smooth(0, u * 0.035f, sy)) + 0.25f * (1 - Smooth(0, u * 0.025f, sx));
            if (!pic)
            {
                float v = sy / h.Oh;
                var c = margin.Mul(1.02f - 0.08f * v).Add((Rand((int)x, (int)y, 71) - 0.5f) * 0.01f);
                return c.Mul(1 - shade).WithA(inside);
            }
            if (!glass) return Rgba.Clear;
            float gcx = GapCover(x - 0.5f - px0, cw, gx) * fadeX, gcy = GapCover(y - 0.5f - py0, ch, gy) * fadeY;
            float grid = 1 - (1 - gcx) * (1 - gcy);
            var o = new Rgba(0, 0, 0, Math.Min(0.9f, dim + shade));
            o = o.Over(mono ? light.WithA(gapAlpha * grid) : new Rgba(0, 0, 0, gapAlpha * grid));
            // the lens over the LCD: a faint broad reflection from the top left
            float nx = (x - h.Ox) / h.Ow, ny = (y - h.Oy) / h.Oh;
            o = o.Over(new Rgba(1, 1, 1, 0.045f * Smooth(0.55f, 0.05f, nx * 0.5f + ny)));
            return o.WithA(o.A * inside);
        });
    }

    /// <summary>The LCD's unlit margin: a monochrome LCD's lightest shade a little darker, a colour LCD's dark grey-green.</summary>
    static Rgba LcdMargin(Hand h)
    {
        if (h.LcdLight != 0) return Rgba.Hex((int)h.LcdLight).Mul(0.8f);
        return h.Backlit ? Rgba.Hex(0x16181a) : Rgba.Hex(0x2a2d29);
    }

    // ------------------------------------------------------------------ plastics

    /// <summary>A shell's colour and how clear it is (0 opaque .. 1 clear: the insides show through).</summary>
    static (Rgba Color, float Clear) ShellOf(HandheldShell s) => s switch
    {
        HandheldShell.Red => (Rgba.Hex(0xb02630), 0.12f),
        HandheldShell.SeaBlue => (Rgba.Hex(0x13808b), 0.14f),
        HandheldShell.Yellow => (Rgba.Hex(0xe3bb28), 0.08f),
        HandheldShell.Lime => (Rgba.Hex(0x84bf3a), 0.12f),
        HandheldShell.ClearPurple => (Rgba.Hex(0x6a55ae), 0.6f),
        HandheldShell.ClearSmoke => (Rgba.Hex(0x9aa0a8), 0.65f),
        _ => (Rgba.Hex(0x3b3582), 0.07f),
    };

    /// <summary>
    /// Coloured plastic over the case's insides: where the shell is clear, the circuit board, screws and battery bay
    /// (<paramref name="insides"/>: 0 nothing, 1 a solid part) show as darker shapes; light passing through the thin edge
    /// makes it a little brighter and more saturated.
    /// </summary>
    static Rgba Shell(Hand h, Func<float, float, float> sdf, float x, float y, float d, float insides, int seed)
    {
        var (col, clear) = ShellOf(h.Shell);
        float u = h.U;
        var c = col.Mul(1 - clear * 0.85f * insides);
        float rim = 1 - Smooth(0, u * 0.06f, -d);
        c = c.Add(clear * 0.1f * rim).Mul(1 + clear * 0.15f * rim);
        // clear plastic: a faint swirl in the moulding
        if (clear > 0.3f) c = c.Mul(0.96f + 0.08f * Fbm(x / (u * 0.4f), y / (u * 0.4f), 2, seed + 7));
        c = Plastic(c, h, sdf, x, y, d, u * 0.035f, 0.06f + clear * 0.06f, seed, 1 - 0.7f * clear);
        return c.Add(Wear(x, y, u, seed + 11) * 0.7f);
    }

    /// <summary>
    /// What a clear case shows of its insides (0..1): the circuit board's edge and traces, its screws, the battery bay; shapes
    /// given in U relative to the case's top-left corner, so they move with it.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float Insides(Hand h, float x, float y, bool wide)
    {
        float u = h.U, X = (x - h.Bx) / u, Y = (y - h.By) / u, W = h.Bw / u, H = h.Bh / u;
        float k = 0;
        // the board: a large plate inset from the case, its edge and a few traces
        float board = Box(X, Y, 0.12f, 0.1f, W - 0.24f, H - 0.2f, 0.12f);
        k = MathF.Max(k, 0.45f * (1 - Smooth(-0.01f, 0.01f, board)));
        k = MathF.Max(k, 0.75f * (1 - Smooth(0, 0.012f, MathF.Abs(board))));
        // a few chips on the board, solid, with a lighter outline where their edges catch the light
        k = MathF.Max(k, Chip(X, Y, W * 0.5f - 0.22f, H * 0.5f, 0.44f, 0.26f));
        k = MathF.Max(k, Chip(X, Y, W * 0.18f, H * 0.58f, 0.2f, 0.2f));
        k = MathF.Max(k, Chip(X, Y, W * 0.7f, H * 0.56f, 0.16f, 0.28f));
        // screws near the corners
        float sm = wide ? 0.32f : 0.2f;
        k = MathF.Max(k, Screw(X, Y, sm, 0.22f));
        k = MathF.Max(k, Screw(X, Y, W - sm, 0.22f));
        k = MathF.Max(k, Screw(X, Y, sm, H - 0.28f));
        k = MathF.Max(k, Screw(X, Y, W - sm, H - 0.28f));
        // the battery bay (behind the lower half)
        float bay = wide ? Box(X, Y, W / 2 - 0.55f, H * 0.58f, 1.1f, H * 0.32f, 0.04f) : Box(X, Y, 0.3f, H - 0.75f, W - 0.6f, 0.5f, 0.04f);
        k = MathF.Max(k, 0.65f * (1 - Smooth(0, 0.015f, MathF.Abs(bay))));
        return k;
    }

    /// <summary>A chip seen through a clear case (0..1): a dark package (x0, y0, w, h in U).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float Chip(float x, float y, float x0, float y0, float w, float h)
    {
        float d = Box(x, y, x0, y0, w, h, 0.01f);
        return 0.7f * (1 - Smooth(-0.004f, 0.004f, d)) - 0.25f * (1 - Smooth(0, 0.006f, MathF.Abs(d + 0.008f)));
    }

    /// <summary>A screw seen through a clear case (0..1): its head, with the slot across it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float Screw(float x, float y, float sx, float sy)
    {
        float dc = MathF.Sqrt((x - sx) * (x - sx) + (y - sy) * (y - sy));
        return 0.8f * (1 - Smooth(0.035f, 0.045f, dc)) * (0.7f + 0.3f * Smooth(0.01f, 0.02f, MathF.Abs(x - sx)));
    }

    // ================================================================== the grey brick
    static void PaintBrick(TvPainter p, Hand h)
    {
        float u = h.U;
        Func<float, float, float> body = (x, y) => Box2(x, y, h.Bx, h.By, h.Bw, h.Bh, u * 0.06f, u * 0.2f);
        PaintDesk(p, h, body);
        p.Part("body", "view", h.Bx, h.By, h.Right, h.Bottom);
        var grey = Rgba.Hex(0xc4c2bb);
        p.Fill(h.Bx - 1, h.By - 1, h.Right + 1, h.Bottom + 1, (x, y) =>
        {
            float d = body(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            // age: the plastic a touch warmer near the edges and in patches
            float age = 0.6f * (1 - Smooth(0, u * 0.15f, -d)) + 0.4f * Fbm(x / (u * 1.6f), y / (u * 1.6f), 2, 81);
            var c = Rgba.Lerp(grey, Rgba.Hex(0xc6bfae), 0.3f * age);
            c = Plastic(c, h, body, x, y, d, u * 0.04f, 0.04f, 83).Add(Wear(x, y, u, 85));
            // the moulding seam across the top, where the case's top strip ends
            float sy = h.By + u * 0.1f;
            float seam = (1 - Smooth(0, u * 0.004f, MathF.Abs(y - sy))) * Smooth(h.Bx + u * 0.04f, h.Bx + u * 0.1f, x) * Smooth(h.Right - u * 0.04f, h.Right - u * 0.1f, x);
            float seamLit = (1 - Smooth(0, u * 0.004f, MathF.Abs(y - sy - u * 0.006f))) * Smooth(h.Bx + u * 0.04f, h.Bx + u * 0.1f, x) * Smooth(h.Right - u * 0.04f, h.Right - u * 0.1f, x);
            return c.Add(-0.18f * seam + 0.08f * seamLit).WithA(cov);
        });
        // the power switch slot on the top strip, its nub pushed to the "on" end
        float swx = h.Bx + u * 0.14f, swy = h.By + u * 0.03f, sww = u * 0.3f, swh = u * 0.045f;
        p.Part("power switch", "body", swx, swy, swx + sww, swy + swh);
        Well(p, (x, y) => Box(x, y, swx, swy, sww, swh, swh / 2), swx, swy, swx + sww, swy + swh, u, 0.5f);
        float nx0 = swx + sww - swh * 2.2f;
        Func<float, float, float> nub = (x, y) => Box(x, y, nx0, swy + swh * 0.15f, swh * 1.9f, swh * 0.7f, swh * 0.25f);
        p.Fill(nx0 - 2, swy - 2, swx + sww + 2, swy + swh + 2, (x, y) =>
        {
            float d = nub(x, y);
            float cov = Cov(d);
            return cov <= 0 ? Rgba.Clear : Rgba.Hex(0x9f9d97).Add(0.25f * Bevel(nub, x, y, d, swh * 0.25f)).WithA(cov);
        });

        float bl = h.Ox - u * 0.2f, br = h.Ox + h.Ow + u * 0.2f, bt = h.Oy - u * 0.14f, bb = h.Oy + h.Oh + u * 0.24f;
        Bezel(p, h, bl, bt, br, bb, u * 0.04f, u * 0.12f, Rgba.Hex(0x4a4d58));
        Led(p, "bezel", h.Ox - u * 0.1f, h.Oy + u * 0.3f, u * 0.02f, new Rgba(0.95f, 0.12f, 0.1f, 1));

        float cb = bb; // the controls are placed from the bezel's bottom edge
        DPad(p, "body", h.Bx + u * 0.43f, cb + u * 0.56f, u * 0.21f, Rgba.Hex(0x1e1f23), u);
        var face = Rgba.Hex(0x3e4558);
        RoundButton(p, "A button", "body", h.Right - u * 0.29f, cb + u * 0.42f, u * 0.105f, face, u);
        RoundButton(p, "B button", "body", h.Right - u * 0.58f, cb + u * 0.6f, u * 0.105f, face, u);
        var rubber = Rgba.Hex(0x7b7d84);
        Pill(p, "select button", "body", h.Bcx - u * 0.17f, cb + u * 1.04f, u * 0.22f, u * 0.06f, 0, rubber, u);
        Pill(p, "start button", "body", h.Bcx + u * 0.17f, cb + u * 1.04f, u * 0.22f, u * 0.06f, 0, rubber, u);
        // the speaker: a row of upright slots across the bottom, under Start and Select
        AngledSlots(p, "body", h.Bcx, cb + u * 1.4f, 7, u * 0.17f, u * 0.034f, u * 0.075f, MathF.PI / 2);
        PaintLcd(p, h, LcdMargin(h));
    }

    // ================================================================== the pocket colour handheld
    static void PaintPocket(TvPainter p, Hand h)
    {
        float u = h.U;
        Func<float, float, float> body = (x, y) => Box2(x, y, h.Bx, h.By, h.Bw, h.Bh, u * 0.1f, u * 0.34f);
        PaintDesk(p, h, body);
        p.Part("body", "view", h.Bx, h.By, h.Right, h.Bottom);
        p.Fill(h.Bx - 1, h.By - 1, h.Right + 1, h.Bottom + 1, (x, y) =>
        {
            float d = body(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            return Shell(h, body, x, y, d, Insides(h, x, y, false), 91).WithA(cov);
        });
        float bl = h.Ox - u * 0.13f, br = h.Ox + h.Ow + u * 0.13f, bt = h.Oy - u * 0.11f, bb = h.Oy + h.Oh + u * 0.17f;
        Bezel(p, h, bl, bt, br, bb, u * 0.05f, u * 0.13f, Rgba.Hex(0x1a1b20));
        Led(p, "bezel", h.Ox - u * 0.065f, h.Oy + u * 0.22f, u * 0.016f, new Rgba(0.95f, 0.15f, 0.12f, 1));

        float cb = bb;
        var dark = Rgba.Hex(0x232428);
        DPad(p, "body", h.Bx + u * 0.38f, cb + u * 0.44f, u * 0.19f, dark, u);
        RoundButton(p, "A button", "body", h.Right - u * 0.25f, cb + u * 0.32f, u * 0.088f, dark.Add(0.03f), u);
        RoundButton(p, "B button", "body", h.Right - u * 0.5f, cb + u * 0.45f, u * 0.088f, dark.Add(0.03f), u);
        var rubber = Rgba.Hex(0x55575e);
        Pill(p, "select button", "body", h.Bcx - u * 0.14f, cb + u * 0.88f, u * 0.17f, u * 0.05f, 0, rubber, u);
        Pill(p, "start button", "body", h.Bcx + u * 0.14f, cb + u * 0.88f, u * 0.17f, u * 0.05f, 0, rubber, u);
        HoleCluster(p, "body", h.Bcx, cb + u * 1.12f, u * 0.13f, u * 0.048f); // the speaker, centred under Start and Select
        PaintLcd(p, h, LcdMargin(h));
    }

    // ================================================================== the wide handheld
    static void PaintWide(TvPainter p, Hand h)
    {
        float u = h.U, r = h.Bh * 0.42f;
        Func<float, float, float> body = (x, y) => Box(x, y, h.Bx, h.By, h.Bw, h.Bh, r);
        // the shoulder buttons along the top edge, behind the case
        float sw = u * 0.78f, st = h.By - u * 0.035f, sh = u * 0.3f;
        float lx = h.Bx + u * 0.2f, rx = h.Right - u * 0.2f - sw;
        Func<float, float, float> shoulders = (x, y) => MathF.Min(Box(x, y, lx, st, sw, sh, u * 0.16f), Box(x, y, rx, st, sw, sh, u * 0.16f));
        PaintDesk(p, h, (x, y) => MathF.Min(body(x, y), shoulders(x, y)));
        // (recorded down to the case's top edge: below it they are behind the case)
        p.Part("left shoulder", "view", lx, st, lx + sw, h.By);
        p.Part("right shoulder", "view", rx, st, rx + sw, h.By);
        p.Fill(lx - 2, st - 2, rx + sw + 2, st + sh + 2, (x, y) =>
        {
            float d = shoulders(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            return Rgba.Hex(0x7c7d86).Mul(1.12f - 0.5f * ((y - st) / sh)).Add(0.22f * Bevel(shoulders, x, y, d, u * 0.02f) + 0.5f * Stipple(x, y, u, 95)).WithA(cov);
        });
        p.Part("body", "view", h.Bx, h.By, h.Right, h.Bottom);
        p.Fill(h.Bx - 1, h.By - 1, h.Right + 1, h.Bottom + 1, (x, y) =>
        {
            float d = body(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            // the grips swell a little: lighter on their upper slopes, darker towards the bottom
            float gx = MathF.Min(x - h.Bx, h.Right - x) / (h.Bh * 0.9f);
            var c = Shell(h, body, x, y, d, Insides(h, x, y, true), 97);
            c = c.Add(0.05f * (1 - Smooth(0.2f, 1f, gx)) * (0.5f - (y - h.By) / h.Bh));
            return c.WithA(cov);
        });
        float bl = h.Ox - u * 0.2f, br = h.Ox + h.Ow + u * 0.2f, bt = h.Oy - u * 0.14f, bb = h.Oy + h.Oh + u * 0.17f;
        Bezel(p, h, bl, bt, br, bb, u * 0.08f, u * 0.08f, Rgba.Hex(0x25262c));
        Led(p, "bezel", h.Ox - u * 0.1f, h.Oy + u * 0.14f, u * 0.016f, new Rgba(0.2f, 0.95f, 0.35f, 1));

        float cy = h.Ocy;
        DPad(p, "body", h.Bx + u * 0.49f, cy - u * 0.05f, u * 0.18f, Rgba.Hex(0x2a2b31), u);
        var small = Rgba.Hex(0x3a3b42);
        RoundButton(p, "select button", "body", h.Bx + u * 0.45f, cy + u * 0.47f, u * 0.035f, small, u, 1.4f);
        RoundButton(p, "start button", "body", h.Bx + u * 0.61f, cy + u * 0.47f, u * 0.035f, small, u, 1.4f);
        var face = Rgba.Hex(0xb7b5c6);
        RoundButton(p, "A button", "body", h.Right - u * 0.4f, cy - u * 0.14f, u * 0.088f, face, u);
        RoundButton(p, "B button", "body", h.Right - u * 0.62f, cy + u * 0.05f, u * 0.088f, face, u);
        AngledSlots(p, "body", h.Right - u * 0.5f, cy + u * 0.52f, 4, u * 0.16f, u * 0.03f, u * 0.062f, -1.0f); // the speaker
        PaintLcd(p, h, LcdMargin(h));
    }

    // ================================================================== the tiny handheld
    // A key-ring sized case, wider than tall, in the shell's plastic: the screen in a dark bezel at the top, a small round d-pad
    // under its left end, two round buttons under its right end and a third, smaller one beside the bezel, a little power key
    // on the top edge, a round speaker grille between the d-pad and the buttons. No markings.
    static void PaintTiny(TvPainter p, Hand h)
    {
        float u = h.U;
        Func<float, float, float> body = (x, y) => Box2(x, y, h.Bx, h.By, h.Bw, h.Bh, u * 0.3f, u * 0.34f);
        PaintDesk(p, h, body);
        p.Part("body", "view", h.Bx, h.By, h.Right, h.Bottom);
        p.Fill(h.Bx - 1, h.By - 1, h.Right + 1, h.Bottom + 1, (x, y) =>
        {
            float d = body(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            return Shell(h, body, x, y, d, Insides(h, x, y, true), 101).WithA(cov);
        });
        float bl = h.Ox - u * 0.12f, br = h.Ox + h.Ow + u * 0.12f, bt = h.Oy - u * 0.1f, bb = h.Oy + h.Oh + u * 0.12f;
        Bezel(p, h, bl, bt, br, bb, u * 0.06f, u * 0.1f, Rgba.Hex(0x1d1f22));

        var dark = Rgba.Hex(0x26272c);
        Pill(p, "power button", "body", h.Bx + u * 0.4f, h.By + u * 0.09f, u * 0.16f, u * 0.04f, 0, Rgba.Hex(0x4a4c53), u);
        DPad(p, "body", h.Bx + u * 0.5f, bb + u * 0.27f, u * 0.14f, dark, u);
        RoundButton(p, "A button", "body", h.Right - u * 0.38f, bb + u * 0.22f, u * 0.08f, dark.Add(0.03f), u);
        RoundButton(p, "B button", "body", h.Right - u * 0.62f, bb + u * 0.34f, u * 0.08f, dark.Add(0.03f), u);
        RoundButton(p, "C button", "body", h.Right - u * 0.2f, h.Oy + h.Oh * 0.85f, u * 0.055f, dark.Add(0.03f), u);
        HoleCluster(p, "body", h.Bcx, bb + u * 0.3f, u * 0.1f, u * 0.04f); // the speaker
        PaintLcd(p, h, LcdMargin(h));
    }
}
