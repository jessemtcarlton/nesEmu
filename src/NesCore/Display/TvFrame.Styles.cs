using System.Runtime.CompilerServices;
using static NesCore.Display.TvPainter;

namespace NesCore.Display;

// The four TV frames. Everything is sized in U (the screen opening's height) so a frame looks the same at any resolution;
// light comes from the top left. Paint order per style: backdrop, body, details; PaintGlass then cuts the screen opening
// and lays the glass (tube border, inner shadow, reflection) over where the picture will be.
public static partial class TvFrame
{
    /// <summary>A layout in floats, plus the shapes of the screen opening and of the picture inside it.</summary>
    readonly struct Frame
    {
        public readonly float U, Ox, Oy, Ow, Oh, Bx, By, Bw, Bh, Px, Py, Pw, Ph;
        /// <summary>The opening's corner radius and the tube border between picture and opening (pixels).</summary>
        public readonly float R, Tb;
        readonly float _wx, _wy;
        /// <summary>The glass layer is drawn (<see cref="TvFrameLayout.Glass"/>).</summary>
        public readonly bool Glass;

        public Frame(in TvFrameLayout l, float radius)
        {
            U = l.Unit;
            Ox = l.Opening.X; Oy = l.Opening.Y; Ow = l.Opening.W; Oh = l.Opening.H;
            Bx = l.BodyX; By = l.BodyY; Bw = l.BodyW; Bh = l.BodyH;
            Px = l.Picture.X; Py = l.Picture.Y; Pw = l.Picture.W; Ph = l.Picture.H;
            R = radius * U; Tb = (Ow - Pw + Oh - Ph) / 4;
            _wx = (float)DisplayGeometry.WarpX * l.Warp; _wy = (float)DisplayGeometry.WarpY * l.Warp;
            Glass = l.Glass;
        }

        public float Ocx => Ox + Ow / 2;
        public float Ocy => Oy + Oh / 2;
        public float Bcx => Bx + Bw / 2;

        /// <summary>
        /// The picture's rectangle grown by <paramref name="grow"/> with corner radius <paramref name="r"/>, bent by the CRT
        /// filter's barrel warp (the shader's Warp: the same function, so the edge is exactly where the curved picture ends).
        /// </summary>
        public float Tube(float x, float y, float grow, float r)
        {
            float hw = Pw / 2, hh = Ph / 2, nx = (x - Px - hw) / hw, ny = (y - Py - hh) / hh;
            float wx = nx * (1 + ny * ny * _wx), wy = ny * (1 + nx * nx * _wy);
            return RoundBox(wx * hw, wy * hh, 0, 0, hw + grow, hh + grow, r);
        }

        /// <summary>The screen opening: the picture's curve grown by the tube border, corners rounded to the set's radius.</summary>
        public float Open(float x, float y) => Tube(x, y, Tb, R);

        /// <summary>The lit picture: the curved picture with its corners rounded concentric with the opening's.</summary>
        public float Screen(float x, float y) => Tube(x, y, 0, Math.Max(R - Tb, U * 0.01f));

        /// <summary>The opening grown by e (a bezel ring around the glass).</summary>
        public float Around(float x, float y, float e, float r) => Box(x, y, Ox - e, Oy - e, Ow + 2 * e, Oh + 2 * e, r);
    }

    const float LightX = -0.42f, LightY = -0.91f;

    /// <summary>
    /// Lighting of a raised edge: +1 where the edge faces the light, -1 where it faces away, fading to 0 at
    /// <paramref name="width"/> inside the shape. Negative widths give a sunken edge (a recess).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float Bevel(Func<float, float, float> sdf, float x, float y, float d, float width)
    {
        float aw = MathF.Abs(width);
        if (d > 0.5f || -d > aw) return 0;
        float gx = sdf(x + 1, y) - sdf(x - 1, y), gy = sdf(x, y + 1) - sdf(x, y - 1);
        float len = MathF.Sqrt(gx * gx + gy * gy);
        if (len < 1e-5f) return 0;
        float facing = -(gx * LightX + gy * LightY) / len;
        float k = 1 - Math.Clamp(-d / aw, 0, 1);
        return facing * k * k * MathF.Sign(width);
    }

    /// <summary>A soft shadow of a shape, offset down by dy.</summary>
    static void Shadow(TvPainter p, float x0, float y0, float x1, float y1, Func<float, float, float> sdf, float dy, float blur, float alpha) =>
        p.Fill(x0 - blur, y0 - blur + dy, x1 + blur, y1 + blur + dy, (x, y) =>
        {
            float d = sdf(x, y - dy);
            return new Rgba(0, 0, 0, alpha * (1 - Smooth(-blur * 0.4f, blur, d)));
        });

    /// <summary>The dim room behind a TV: a dark wall, lighter behind the set, a drop shadow and a contact shadow below it.</summary>
    static void PaintRoom(TvPainter p, Frame f, Func<float, float, float> body, Rgba top, Rgba bottom)
    {
        float cx = f.Bcx, cy = f.By + f.Bh * 0.45f, rx = f.Bw * 0.9f, ry = f.Bh * 0.9f;
        p.FillAll((x, y) =>
        {
            float v = y / p.H;
            var c = Rgba.Lerp(top, bottom, v);
            float dx = (x - cx) / rx, dy = (y - cy) / ry;
            float glow = MathF.Exp(-(dx * dx + dy * dy) * 1.2f);
            float vig = 1 - 0.35f * Smooth(0.5f, 1.4f, MathF.Sqrt(((x / p.W) - 0.5f) * ((x / p.W) - 0.5f) * 4 + (v - 0.5f) * (v - 0.5f) * 4));
            return c.Mul((0.8f + 0.55f * glow) * vig).Add((Rand((int)x, (int)y, 7) - 0.5f) * 0.006f);
        });
        Shadow(p, f.Bx, f.By, f.Bx + f.Bw, f.By + f.Bh, body, f.U * 0.05f, f.U * 0.12f, 0.6f);
        float fy = f.By + f.Bh;
        p.Fill(f.Bx - f.U * 0.2f, fy - f.U * 0.08f, f.Bx + f.Bw + f.U * 0.2f, fy + f.U * 0.1f, (x, y) =>
        {
            float dx = (x - f.Bcx) / (f.Bw * 0.55f), dy = (y - fy) / (f.U * 0.03f);
            return new Rgba(0, 0, 0, 0.55f * MathF.Exp(-(dx * dx * dx * dx + dy * dy)));
        });
    }

    /// <summary>A round knob: knurled rim, domed cap, pointer, optional tick marks around it.</summary>
    static void Knob(TvPainter p, string name, string parent, float cx, float cy, float r, Rgba rim, Rgba cap, Rgba pointer, float angle, int ridges, int ticks, Rgba tickColor)
    {
        float ext = ticks > 0 ? r * 1.3f : r;
        p.Part(name, parent, cx - ext, cy - ext, cx + ext, cy + ext);
        if (ticks > 0)
        {
            float r0 = r * 1.14f, r1 = r * 1.3f;
            p.Fill(cx - r1 - 2, cy - r1 - 2, cx + r1 + 2, cy + r1 + 2, (x, y) =>
            {
                float dx = x - cx, dy = y - cy, rad = MathF.Sqrt(dx * dx + dy * dy);
                if (rad < r0 - 2 || rad > r1 + 2) return Rgba.Clear;
                // ticks spread over 270 degrees, starting bottom left
                float a = MathF.Atan2(dy, dx) - MathF.PI * 0.75f;
                if (a < 0) a += MathF.PI * 2;
                float step = MathF.PI * 1.5f / (ticks - 1);
                float i = MathF.Round(a / step);
                if (i > ticks - 1) i = a > MathF.PI * 1.75f ? 0 : ticks - 1;
                float da = MathF.Abs(a - i * step);
                if (da > MathF.PI) da = MathF.PI * 2 - da;
                bool major = (int)i % 3 == 0;
                float rEnd = major ? r1 : r0 + (r1 - r0) * 0.55f;
                float d = MathF.Max(da * rad - r * (major ? 0.035f : 0.022f), MathF.Abs(rad - (r0 + rEnd) / 2) - (rEnd - r0) / 2);
                return tickColor.WithA(tickColor.A * Cov(d));
            });
        }
        Shadow(p, cx - r, cy - r, cx + r, cy + r, (x, y) => Circle(x, y, cx + r * 0.08f, cy, r), r * 0.14f, r * 0.35f, 0.55f);
        float pa = angle, pcx = MathF.Cos(pa), pcy = MathF.Sin(pa);
        p.Fill(cx - r - 1, cy - r - 1, cx + r + 1, cy + r + 1, (x, y) =>
        {
            float dx = x - cx, dy = y - cy, rad = MathF.Sqrt(dx * dx + dy * dy);
            float cov = Cov(rad - r);
            if (cov <= 0) return Rgba.Clear;
            float rr = rad / r, a = MathF.Atan2(dy, dx);
            float nx = rad > 0 ? dx / rad : 0, ny = rad > 0 ? dy / rad : 0;
            float side = -(nx * LightX + ny * LightY);
            Rgba c;
            if (rr > 0.74f)
            {
                float knurl = ridges > 0 ? 0.82f + 0.18f * Smooth(-0.4f, 0.4f, MathF.Sin(a * ridges)) : 1;
                float edge = Smooth(0.74f, 1f, rr);
                c = rim.Mul(knurl * (1 + 0.45f * side * edge)).Add(0.06f * side);
            }
            else
            {
                // domed cap: a highlight toward the light, metallic sheen around
                float hx = dx / r + 0.3f, hy = dy / r + 0.35f;
                float spec = MathF.Exp(-(hx * hx + hy * hy) * 6f);
                float sheen = 0.06f * MathF.Cos(2 * (a + 0.7f));
                c = cap.Mul(1.08f - 0.3f * rr).Add(0.22f * spec + sheen);
                float groove = 1 - Smooth(0.66f, 0.74f, rr);
                c = c.Mul(0.55f + 0.45f * groove);
                // pointer line from the centre outwards
                float d = Segment(x, y, cx + pcx * r * 0.12f, cy + pcy * r * 0.12f, cx + pcx * r * 0.6f, cy + pcy * r * 0.6f, r * 0.045f);
                c = c.Over(pointer.WithA(pointer.A * Cov(d)));
            }
            return c.WithA(cov);
        });
    }

    /// <summary>
    /// Brushed metal, brushed along x: streaks at three scales (the finest about a pixel across), and now and then a long faint
    /// scratch. Returns a brightness factor around 1; the broad highlight across the brushing is <see cref="AnisoBand"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float Brushed(float x, float y, float u, int seed)
    {
        float n1 = Noise(x / (u * 0.3f), y / 0.9f, seed);
        float n2 = Noise(x / (u * 0.9f), y / (u * 0.004f), seed + 5);
        float n3 = Noise(x / (u * 2.5f), y / (u * 0.02f), seed + 9);
        float b = 1 + 0.07f * (n1 - 0.5f) + 0.06f * (n2 - 0.5f) + 0.05f * (n3 - 0.5f);
        // scratches: at most one per cell, nearly along the brushing, a little brighter where they catch the light
        float cw = u * 0.3f, ch = u * 0.025f;
        int cx = (int)MathF.Floor(x / cw), cy = (int)MathF.Floor(y / ch);
        float best = float.MaxValue, lit = 0;
        for (int dx = -1; dx <= 0; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                int ix = cx + dx, iy = cy + dy;
                if (Rand(ix, iy, seed + 21) < 0.8f) continue;
                float sx = (ix + Rand(ix, iy, seed + 22)) * cw, sy = (iy + Rand(ix, iy, seed + 23)) * ch;
                float len = cw * (0.4f + 0.6f * Rand(ix, iy, seed + 24)), ang = (Rand(ix, iy, seed + 25) - 0.5f) * 0.08f;
                float d = Segment(x, y, sx, sy, sx + len * MathF.Cos(ang), sy + len * MathF.Sin(ang), 0.35f);
                if (d < best) { best = d; lit = 0.5f + Rand(ix, iy, seed + 26); }
            }
        return b + 0.06f * lit * (1 - Smooth(0, 1f, best));
    }

    /// <summary>The highlight brushed metal shows across its brushing: a soft vertical band of light at <paramref name="cx"/>.</summary>
    static float AnisoBand(float x, float cx, float width)
    {
        float t = (x - cx) / width;
        return MathF.Exp(-t * t);
    }

    /// <summary>
    /// Walnut veneer, plain-sawn. The cut runs along a log at a distance from its pith that drifts slowly along the grain, so
    /// the growth rings show as nested arches ("cathedrals") where a ring's radius meets the cut. The veneer is laid in leaves
    /// across the grain, book-matched in pairs (the second of each pair is the first one mirrored, as cut from the same log),
    /// with a fine seam between leaves. Late wood is darker and ends sharply where the next spring's light wood begins; pores
    /// show as short dark streaks along the grain; the colour drifts between leaves and along them.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static Rgba Wood(float x, float y, float u, int seed)
    {
        const float Leaf = 0.5f, Ring = 0.022f;
        float X = x / u, Y = y / u;
        float lf = Y / Leaf;
        int leaf = (int)MathF.Floor(lf), pair = leaf >> 1;
        float ly = (lf - leaf) * Leaf;
        float z = (leaf & 1) == 0 ? Leaf - ly : ly;              // distance from the pair's centre seam (the mirror line)
        float zc = z - Leaf * (0.25f + 0.5f * Rand(pair, 0, seed)); // the arches' centre line, somewhere in the leaf
        float d = 0.12f + 0.25f * Rand(pair, 1, seed) + 0.06f * X + 0.3f * (Fbm(X * 0.22f, pair * 3.7f, 2, seed + 1) - 0.5f);
        float r = MathF.Sqrt(d * d + zc * zc * 1.6f);
        float g = r / Ring + 0.9f * (Fbm(X * 0.6f, r * 7f, 2, seed + 2) - 0.5f);
        float ring = g - MathF.Floor(g);
        float late = Smooth(0.55f, 0.9f, ring) * (1 - Smooth(0.96f, 1f, ring)); // late wood, then a sharp change to light early wood
        var early = new Rgba(0.46f, 0.28f, 0.15f, 1);
        var lateC = new Rgba(0.21f, 0.11f, 0.055f, 1);
        var c = Rgba.Lerp(early, lateC, 0.15f + 0.75f * late);
        // colour drift: some leaves and stretches warmer and paler, others deeper
        float drift = Noise(X * 0.35f, Y * 0.5f + pair * 1.3f, seed + 3);
        c = Rgba.Lerp(c, new Rgba(c.R * 1.12f, c.G * 1.02f, c.B * 0.86f, 1), drift).Mul(0.88f + 0.22f * Rand(leaf, 2, seed));
        // pores: short dark streaks along the grain, about a pixel wide
        float pore = Noise(x / (u * 0.025f), y / 1.3f, seed + 4);
        c = c.Mul(1 - 0.22f * Smooth(0.74f, 0.88f, pore));
        // fine fibre and the seam between leaves
        c = c.Mul(0.95f + 0.1f * Noise(X * 1.5f, y / 1.1f, seed + 5));
        float seam = MathF.Min(ly, Leaf - ly) * u;
        return c.Mul(1 - 0.3f * (1 - Smooth(0, 1.2f, seam)));
    }

    /// <summary>
    /// Moulded plastic's fine stipple (the texture of a TV's injection-moulded case): small bumps lit from the top left.
    /// Returns a brightness offset of a few percent.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float Stipple(float x, float y, float u, int seed)
    {
        float s = Math.Max(1.6f, u * 0.005f);
        float c = Fbm(x / s, y / s, 2, seed), gx = Fbm((x + 1) / s, y / s, 2, seed) - c, gy = Fbm(x / s, (y + 1) / s, 2, seed) - c;
        return -(gx * LightX + gy * LightY) * s * 0.12f;
    }

    /// <summary>
    /// Speaker cloth: a 2/2 twill (each thread passes over two and under two, the pattern stepping one thread per row, which
    /// gives the diagonal ribs), threads round across their width, each warp and weft thread a slightly different shade, with
    /// slubs along them. Returns a brightness factor for the cloth's colour.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float Twill(float x, float y, float u, int seed)
    {
        float pitch = Math.Max(2.4f, u * 0.0065f);
        float fx = x / pitch, fy = y / pitch;
        int i = (int)MathF.Floor(fx), j = (int)MathF.Floor(fy);
        float tx = fx - i, ty = fy - j;
        bool warpUp = ((i + j) & 3) < 2;
        float across = warpUp ? tx : ty;
        float round = MathF.Sin(across * MathF.PI);
        float tone = warpUp ? 0.95f + 0.16f * Rand(i, 0, seed) : 0.78f + 0.16f * Rand(0, j, seed + 1);
        float slub = warpUp ? Noise(fy * 0.12f, i * 0.7f, seed + 2) : Noise(fx * 0.12f, j * 0.7f, seed + 3);
        return tone * (0.5f + 0.5f * round) * (0.88f + 0.24f * slub);
    }

    /// <summary>A small round indicator lamp with a soft glow.</summary>
    static void Lamp(TvPainter p, float cx, float cy, float r, Rgba color)
    {
        float g = r * 4.5f;
        p.Fill(cx - g, cy - g, cx + g, cy + g, (x, y) =>
        {
            float dx = x - cx, dy = y - cy, rad = MathF.Sqrt(dx * dx + dy * dy);
            float glow = MathF.Exp(-(rad / r) * (rad / r) * 0.35f) * 0.45f;
            var c = color.WithA(glow);
            float cov = Cov(rad - r);
            if (cov > 0)
            {
                float hx = dx / r + 0.35f, hy = dy / r + 0.4f;
                var lit = color.Add(0.25f + 0.5f * MathF.Exp(-(hx * hx + hy * hy) * 4));
                c = c.Over(lit.WithA(cov));
            }
            return c;
        });
    }

    /// <summary>Horizontal speaker slots in a box (sunken, darker inside).</summary>
    static void Slots(TvPainter p, float x0, float y0, float w, float h, int count, float slotH)
    {
        float pitch = (h - slotH) / Math.Max(1, count - 1);
        p.Fill(x0 - 2, y0 - 2, x0 + w + 2, y0 + h + 2, (x, y) =>
        {
            float i = MathF.Round((y - y0 - slotH / 2) / pitch);
            i = Math.Clamp(i, 0, count - 1);
            float sy = y0 + i * pitch;
            float d = Box(x, y, x0, sy, w, slotH, slotH / 2);
            float cov = Cov(d);
            // lower lip catches the light just below each slot
            float lip = Cov(Box(x, y, x0, sy + slotH * 0.55f, w, slotH * 0.75f, slotH / 2)) * (1 - cov);
            if (cov <= 0 && lip <= 0) return Rgba.Clear;
            if (cov <= 0) return new Rgba(1, 1, 1, 0.18f * lip);
            float depth = Smooth(sy, sy + slotH * 0.7f, y);
            return new Rgba(0.02f, 0.02f, 0.025f, 1).Add(0.05f * depth).WithA(cov * 0.95f);
        });
    }

    // ================================================================== 90s black TV
    static void PaintBlack(TvPainter p, Frame f)
    {
        // a 90s set: squarer than the older ones, tight corners on the case and around the flat-square tube
        float u = f.U, rb = u * 0.03f;
        Func<float, float, float> body = (x, y) => Box(x, y, f.Bx, f.By, f.Bw, f.Bh, rb);
        PaintRoom(p, f, body, Rgba.Hex(0x1a1b21), Rgba.Hex(0x08080b));
        p.Part("body", "view", f.Bx, f.By, f.Bx + f.Bw, f.By + f.Bh);
        p.Fill(f.Bx - 1, f.By - 1, f.Bx + f.Bw + 1, f.By + f.Bh + 1, (x, y) =>
        {
            float d = body(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float uu = (x - f.Bx) / f.Bw, v = (y - f.By) / f.Bh, s = 2 * uu - 1;
            var c = Rgba.Lerp(Rgba.Hex(0x2b2c32), Rgba.Hex(0x0b0b0e), Smooth(0, 0.9f, v)).Mul(1 - 0.32f * s * s);
            float gloss = 0.13f * MathF.Exp(-((y - f.By - u * 0.028f) / (u * 0.018f)) * ((y - f.By - u * 0.028f) / (u * 0.018f)));
            float sheen = 0.045f * Smooth(0.55f, 0f, uu * 0.6f + v);
            c = c.Add(gloss + sheen + 0.28f * Bevel(body, x, y, d, u * 0.02f) + Stipple(x, y, u, 3));
            return c.WithA(cov);
        });
        // recessed surround of the tube
        float e = u * 0.032f;
        p.Part("screen", "body", f.Ox - e, f.Oy - e, f.Ox + f.Ow + e, f.Oy + f.Oh + e);
        Func<float, float, float> recess = (x, y) => f.Around(x, y, e, f.R + e);
        p.Fill(f.Ox - e - 2, f.Oy - e - 2, f.Ox + f.Ow + e + 2, f.Oy + f.Oh + e + 2, (x, y) =>
        {
            float d = recess(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float v = (y - f.Oy) / f.Oh;
            var c = Rgba.Lerp(Rgba.Hex(0x0b0b0d), Rgba.Hex(0x17171b), v).Add(0.22f * Bevel(recess, x, y, d, -u * 0.016f));
            return c.WithA(cov);
        });

        // bottom bar: a groove, two perforated speaker grilles, a button strip, the power lamp and button
        float gy = f.Oy + f.Oh + e + u * 0.035f;
        p.Fill(f.Bx + u * 0.03f, gy - 2, f.Bx + f.Bw - u * 0.03f, gy + 3, (x, y) =>
        {
            float a = 1 - Smooth(0, u * 0.004f, MathF.Abs(y - gy));
            float hl = 1 - Smooth(0, u * 0.003f, MathF.Abs(y - gy - u * 0.005f));
            float fade = Smooth(f.Bx + u * 0.03f, f.Bx + u * 0.12f, x) * Smooth(f.Bx + f.Bw - u * 0.03f, f.Bx + f.Bw - u * 0.12f, x);
            return new Rgba(0, 0, 0, 0.8f * a * fade).Over(new Rgba(1, 1, 1, 0.07f * hl * fade));
        });
        float barTop = gy + u * 0.01f, barBot = f.By + f.Bh - u * 0.03f, cy = (barTop + barBot) / 2;
        // the controls are one cluster centred under the screen: button strip, power lamp, power button
        float sw = u * 0.3f, sh = u * 0.04f, lampR = u * 0.0085f, pr = u * 0.02f, cgap = u * 0.035f;
        float clusterW = sw + cgap + 2 * lampR + cgap * 0.8f + 2 * pr;
        float cl = f.Bcx - clusterW / 2;
        float cx = cl + sw / 2, lx = cl + sw + cgap + lampR, pbx = lx + lampR + cgap * 0.8f + pr;
        // the grilles fill what is left on either side, up to their natural width
        float gw = Math.Min(u * 0.27f, (f.Bw - clusterW) / 2 - u * 0.08f - u * 0.06f), gh = Math.Min(u * 0.075f, (barBot - barTop) * 0.7f);
        foreach (float gx in gw < u * 0.08f ? [] : new[] { f.Bx + u * 0.08f, f.Bx + f.Bw - u * 0.08f - gw })
        {
            float fx = gx, fy = cy - gh / 2 - u * 0.012f, fw = gw, fh = gh + u * 0.024f;
            p.Part(gx < f.Bcx ? "left grille" : "right grille", "body", fx - u * 0.012f, fy, fx + fw + u * 0.012f, fy + fh);
            Func<float, float, float> field = (x, y) => Box(x, y, fx - u * 0.012f, fy, fw + u * 0.024f, fh, u * 0.01f);
            p.Fill(fx - u * 0.02f, fy - 2, fx + fw + u * 0.02f, fy + fh + 2, (x, y) =>
            {
                float d = field(x, y);
                float cov = Cov(d);
                return cov <= 0 ? Rgba.Clear : new Rgba(1, 1, 1, 0.025f * cov).Over(new Rgba(1, 1, 1, 0.1f * Math.Max(0, Bevel(field, x, y, d, -u * 0.006f)) * cov));
            });
            FineGrille(p, gx, cy - gh / 2, gw, gh, u);
        }
        Func<float, float, float> strip = (x, y) => Box(x, y, cx - sw / 2, cy - sh / 2, sw, sh, sh / 2);
        p.Part("button strip", "body", cx - sw / 2, cy - sh / 2, cx + sw / 2, cy + sh / 2);
        p.Fill(cx - sw / 2 - 2, cy - sh / 2 - 2, cx + sw / 2 + 2, cy + sh / 2 + 2, (x, y) =>
        {
            float d = strip(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            var c = Rgba.Hex(0x060607).Add(0.2f * Bevel(strip, x, y, d, -u * 0.008f));
            for (int i = 0; i < 4; i++)
            {
                float bx = cx - sw / 2 + sw * (0.14f + i * 0.24f) - u * 0.022f, bw = u * 0.044f, bh = u * 0.016f;
                float bd = Box(x, y, bx, cy - bh / 2, bw, bh, bh / 2);
                float bc = Cov(bd);
                if (bc > 0)
                {
                    float lv = (y - (cy - bh / 2)) / bh;
                    c = c.Over(Rgba.Hex(0x2a2b30).Add(0.12f * (1 - lv) - 0.04f).WithA(bc));
                }
            }
            return c.WithA(cov);
        });
        Lamp(p, lx, cy, lampR, new Rgba(0.25f, 0.95f, 0.35f, 1));
        p.Part("power lamp", "body", lx - lampR, cy - lampR, lx + lampR, cy + lampR);
        Knob(p, "power button", "body", pbx, cy, pr, Rgba.Hex(0x1d1e22), Rgba.Hex(0x26272c), Rgba.Clear, 0, 0, 0, Rgba.Clear);
    }

    /// <summary>
    /// A speaker grille punched as a fine, regular grid of small round holes. The pitch is a whole number of pixels and every
    /// hole is centred on a pixel centre, so all holes come out identical (no beating between the grid and the pixels): dark
    /// inside, deeper towards the top where the lip shades it, the lower lip catching the light.
    /// </summary>
    static void FineGrille(TvPainter p, float x0, float y0, float w, float h, float u)
    {
        float pitch = MathF.Max(3, MathF.Round(u * 0.0085f)), r = pitch * 0.34f;
        int cols = Math.Max(1, (int)((w - 2 * r) / pitch) + 1), rows = Math.Max(1, (int)((h - 2 * r) / pitch) + 1);
        float sx = MathF.Floor(x0 + (w - (cols - 1) * pitch) / 2) + 0.5f, sy = MathF.Floor(y0 + (h - (rows - 1) * pitch) / 2) + 0.5f;
        p.Fill(x0 - 2, y0 - 2, x0 + w + 2, y0 + h + 2, (x, y) =>
        {
            float i = Math.Clamp(MathF.Round((x - sx) / pitch), 0, cols - 1), j = Math.Clamp(MathF.Round((y - sy) / pitch), 0, rows - 1);
            float hx = sx + i * pitch, hy = sy + j * pitch;
            float cov = Cov(Circle(x, y, hx, hy, r));
            // a thin lit rim along the hole's lower edge outside, the lower inner wall catching a little light inside
            float rim = Cov(Circle(x, y, hx, hy + r * 0.35f, r * 1.08f)) * (1 - cov);
            if (cov <= 0 && rim <= 0) return Rgba.Clear;
            var lit = new Rgba(1, 1, 1, 0.14f * rim);
            if (cov <= 0) return lit;
            float wall = Smooth(0, r, Circle(x, y, hx, hy - r * 0.55f, r));
            return lit.Over(new Rgba(0, 0, 0, 1).Add(0.07f * wall).WithA(cov));
        });
    }

    // ================================================================== 80s silver portable
    static void PaintSilver(TvPainter p, Frame f)
    {
        float u = f.U;
        float top = f.By + u * 0.1f, bh = f.By + f.Bh - top, rb = u * 0.06f;
        Func<float, float, float> body = (x, y) => Box(x, y, f.Bx, top, f.Bw, bh, rb);
        // the carry handle: a bar on two posts above the body
        float hx0 = f.Bx + f.Bw * 0.22f, hx1 = f.Bx + f.Bw * 0.78f, hy = f.By + u * 0.03f, ht = u * 0.032f, pw0 = u * 0.05f;
        Func<float, float, float> bar = (x, y) => Box(x, y, hx0, hy, hx1 - hx0, ht, ht / 2);
        Func<float, float, float> posts = (x, y) => MathF.Min(Box(x, y, hx0 - pw0 * 0.2f, hy + ht * 0.3f, pw0, top - hy, u * 0.012f),
            Box(x, y, hx1 - pw0 * 0.8f, hy + ht * 0.3f, pw0, top - hy, u * 0.012f));
        PaintRoom(p, f, (x, y) => MathF.Min(body(x, y), MathF.Min(bar(x, y), posts(x, y))), Rgba.Hex(0x1b1c22), Rgba.Hex(0x09090c));
        p.Part("handle", "view", hx0 - pw0 * 0.2f, hy, hx1 + pw0 * 0.2f, top);
        p.Part("body", "view", f.Bx, top, f.Bx + f.Bw, top + bh);
        p.Fill(hx0 - pw0, hy - 2, hx1 + pw0, top + u * 0.03f, (x, y) =>
        {
            float d = posts(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            return Rgba.Hex(0x1c1d21).Add(0.22f * Bevel(posts, x, y, d, u * 0.01f)).WithA(cov);
        });
        p.Fill(hx0 - 2, hy - 2, hx1 + 2, hy + ht + 2, (x, y) =>
        {
            float cov = Cov(bar(x, y));
            if (cov <= 0) return Rgba.Clear;
            // a chrome tube: bright reflection above the middle, dark below
            float t = (y - hy) / ht;
            float b = 0.4f + 0.62f * MathF.Exp(-((t - 0.3f) / 0.17f) * ((t - 0.3f) / 0.17f)) - 0.2f * t + 0.12f * MathF.Exp(-((t - 0.85f) / 0.08f) * ((t - 0.85f) / 0.08f));
            return new Rgba(b * 0.96f, b * 0.98f, b * 1.02f, cov);
        });
        // feet
        foreach (float fx in new[] { f.Bx + u * 0.12f, f.Bx + f.Bw - u * 0.24f })
            p.Fill(fx - 2, f.By + f.Bh - u * 0.02f, fx + u * 0.12f + 2, f.By + f.Bh + u * 0.03f, (x, y) =>
                Rgba.Hex(0x111114).WithA(Cov(Box(x, y, fx, f.By + f.Bh - u * 0.02f, u * 0.12f, u * 0.045f, u * 0.012f))));
        p.Fill(f.Bx - 1, top - 1, f.Bx + f.Bw + 1, top + bh + 1, (x, y) =>
        {
            float d = body(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float v = (y - top) / bh;
            float b = 0.72f * Brushed(x, y, u, 11) * (1.1f - 0.22f * v) + 0.09f * AnisoBand(x, f.Bx + f.Bw * 0.3f, u * 0.3f);
            b += 0.07f * MathF.Exp(-((v - 0.28f) / 0.09f) * ((v - 0.28f) / 0.09f));
            var c = new Rgba(b * 0.97f, b * 0.99f, b * 1.03f, 1).Add(0.3f * Bevel(body, x, y, d, u * 0.022f));
            // the seam between front panel and case
            float seam = MathF.Abs(d + u * 0.03f);
            c = c.Mul(1 - 0.35f * (1 - Smooth(0, u * 0.0035f, seam)));
            return c.WithA(cov);
        });
        // black screen panel around the tube
        float e = u * 0.055f;
        p.Part("screen panel", "body", f.Ox - e, f.Oy - e, f.Ox + f.Ow + e, f.Oy + f.Oh + e);
        Func<float, float, float> panel = (x, y) => f.Around(x, y, e, u * 0.07f);
        p.Fill(f.Ox - e - 2, f.Oy - e - 2, f.Ox + f.Ow + e + 2, f.Oy + f.Oh + e + 2, (x, y) =>
        {
            float d = panel(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float v = (y - f.Oy + e) / (f.Oh + 2 * e);
            var c = Rgba.Lerp(Rgba.Hex(0x26272c), Rgba.Hex(0x121316), v).Add(0.18f * Bevel(panel, x, y, d, -u * 0.012f) + Stipple(x, y, u, 5));
            return c.WithA(cov);
        });

        // control column on the right
        float cx0 = f.Ox + f.Ow + e + u * 0.05f, cx1 = f.Bx + f.Bw - u * 0.06f, cw = cx1 - cx0, ccx = (cx0 + cx1) / 2;
        // tuning scale window with an amber needle
        float sy0 = f.Oy + u * 0.01f, sh = u * 0.08f;
        Func<float, float, float> scale = (x, y) => Box(x, y, cx0, sy0, cw, sh, u * 0.012f);
        p.Part("tuning scale", "body", cx0, sy0, cx1, sy0 + sh);
        p.Fill(cx0 - 2, sy0 - 2, cx1 + 2, sy0 + sh + 2, (x, y) =>
        {
            float d = scale(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            var c = Rgba.Hex(0x101114).Add(0.2f * Bevel(scale, x, y, d, -u * 0.008f));
            float t = (x - cx0 - u * 0.02f) / (cw - u * 0.04f);
            if (t >= 0 && t <= 1)
            {
                float k = t * 20, near = MathF.Abs(k - MathF.Round(k)) * (cw - u * 0.04f) / 20;
                bool major = (int)MathF.Round(k) % 5 == 0;
                float tick = Cov(near - u * 0.0018f) * (y > sy0 + sh * (major ? 0.25f : 0.45f) && y < sy0 + sh * 0.75f ? 1 : 0);
                c = c.Over(new Rgba(0.85f, 0.82f, 0.7f, 0.75f * tick));
            }
            float needle = Cov(MathF.Abs(x - (cx0 + cw * 0.62f)) - u * 0.0028f) * (y > sy0 + sh * 0.12f && y < sy0 + sh * 0.88f ? 1 : 0);
            c = c.Over(new Rgba(1f, 0.45f, 0.1f, needle));
            // glass on the window
            c = c.Add(0.06f * Smooth(0.6f, 0f, (y - sy0) / sh));
            return c.WithA(cov);
        });
        float k1 = Math.Min(u * 0.095f, cw * 0.36f), k2 = k1 * 0.72f;
        Knob(p, "tuning knob", "body", ccx, sy0 + sh + u * 0.05f + k1 * 1.3f, k1, Rgba.Hex(0x1b1c20), Rgba.Hex(0xc9ccd2), Rgba.Hex(0x1a1a1e), -1.1f, 36, 13, Rgba.Hex(0x2a2b30, 0.85f));
        float k2y = sy0 + sh + u * 0.1f + k1 * 2.6f + k2 * 1.3f;
        Knob(p, "volume knob", "body", ccx, k2y, k2, Rgba.Hex(0x1b1c20), Rgba.Hex(0xc9ccd2), Rgba.Hex(0x1a1a1e), -2.4f, 28, 10, Rgba.Hex(0x2a2b30, 0.85f));
        // the power lamp below the volume knob's tick ring, at the column's right edge
        float lr = u * 0.008f, ly = k2y + k2 * 1.3f + u * 0.02f + lr, lx = cx1 - lr;
        Lamp(p, lx, ly, lr, new Rgba(1f, 0.2f, 0.15f, 1));
        p.Part("power lamp", "body", lx - lr, ly - lr, lx + lr, ly + lr);
        float spTop = ly + lr + u * 0.03f, spBot = f.Oy + f.Oh + e - u * 0.005f;
        if (spBot - spTop > u * 0.08f)
        {
            Slots(p, cx0, spTop, cw, spBot - spTop, Math.Max(2, (int)((spBot - spTop) / (u * 0.036f))), u * 0.016f);
            p.Part("speaker", "body", cx0, spTop, cx1, spBot);
        }
    }

    // ================================================================== 70s wood console
    static void PaintWood(TvPainter p, Frame f)
    {
        float u = f.U, legH = u * 0.075f;
        float cabBot = f.By + f.Bh - legH;
        Func<float, float, float> cab = (x, y) => Box(x, y, f.Bx, f.By + u * 0.02f, f.Bw, cabBot - f.By - u * 0.02f, u * 0.02f);
        float lidO = u * 0.018f, lidH = u * 0.05f;
        Func<float, float, float> lid = (x, y) => Box(x, y, f.Bx - lidO, f.By, f.Bw + 2 * lidO, lidH, u * 0.016f);
        float[] legX = [f.Bx + f.Bw * 0.06f, f.Bx + f.Bw * 0.94f];
        Func<float, float, float> legs = (x, y) =>
        {
            float best = float.MaxValue;
            foreach (float lx in legX)
            {
                // tapered: wider at the top
                float t = Math.Clamp((y - cabBot) / legH, 0, 1);
                float hw = u * (0.03f - 0.012f * t);
                best = MathF.Min(best, MathF.Max(MathF.Abs(x - lx) - hw, MathF.Max(cabBot - u * 0.01f - y, y - (cabBot + legH))));
            }
            return best;
        };
        PaintRoom(p, f, (x, y) => MathF.Min(MathF.Min(cab(x, y), lid(x, y)), legs(x, y)), Rgba.Hex(0x1d1a18), Rgba.Hex(0x0a0908));
        p.Part("cabinet", "view", f.Bx - lidO, f.By, f.Bx + f.Bw + lidO, f.By + f.Bh);
        p.Fill(f.Bx, cabBot - u * 0.02f, f.Bx + f.Bw, f.By + f.Bh + 2, (x, y) =>
        {
            float d = legs(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            var c = Wood(x * 0.5f, y, u, 41).Mul(0.6f);
            float t = (y - cabBot) / legH;
            if (t > 0.78f) c = new Rgba(0.75f, 0.6f, 0.3f, 1).Mul(0.8f + 0.4f * (1 - MathF.Abs(x % (u * 0.06f) / (u * 0.06f) - 0.5f))); // brass ferrule
            return c.WithA(cov);
        });
        p.Fill(f.Bx - 1, f.By, f.Bx + f.Bw + 1, cabBot + 1, (x, y) =>
        {
            float d = cab(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float v = (y - f.By) / (cabBot - f.By);
            var c = Wood(x, y, u, 1).Mul(1.05f - 0.25f * v).Add(0.2f * Bevel(cab, x, y, d, u * 0.015f));
            return c.WithA(cov);
        });
        p.Fill(f.Bx - lidO - 1, f.By - 1, f.Bx + f.Bw + lidO + 1, f.By + lidH + 1, (x, y) =>
        {
            float d = lid(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float v = (y - f.By) / lidH;
            var c = Wood(x, y + u * 3, u, 21).Mul(1.12f - 0.3f * v).Add(0.25f * Bevel(lid, x, y, d, u * 0.012f) + 0.05f * MathF.Exp(-v * v * 30));
            return c.WithA(cov);
        });
        // lid shadow on the cabinet
        p.Fill(f.Bx, f.By + lidH, f.Bx + f.Bw, f.By + lidH + u * 0.04f, (x, y) =>
            new Rgba(0, 0, 0, 0.45f * (1 - Smooth(0, u * 0.035f, y - f.By - lidH))));
        // chrome accent strip near the base
        float sy = cabBot - u * 0.065f;
        p.Part("chrome strip", "cabinet", f.Bx + u * 0.04f, sy, f.Bx + f.Bw - u * 0.04f, sy + u * 0.014f);
        Chrome(p, (x, y) => Box(x, y, f.Bx + u * 0.04f, sy, f.Bw - u * 0.08f, u * 0.014f, u * 0.007f), f.Bx, sy, f.Bx + f.Bw, sy + u * 0.014f, u);

        // the tube: black mask, then a chrome ring
        float mask = u * 0.045f, ring = u * 0.022f;
        p.Part("screen", "cabinet", f.Ox - mask - ring, f.Oy - mask - ring, f.Ox + f.Ow + mask + ring, f.Oy + f.Oh + mask + ring);
        Func<float, float, float> outer = (x, y) => f.Around(x, y, mask + ring, u * 0.1f);
        Shadow(p, f.Ox - mask - ring, f.Oy - mask - ring, f.Ox + f.Ow + mask + ring, f.Oy + f.Oh + mask + ring, outer, u * 0.01f, u * 0.025f, 0.6f);
        Chrome(p, outer, f.Ox - mask - ring, f.Oy - mask - ring, f.Ox + f.Ow + mask + ring, f.Oy + f.Oh + mask + ring, u);
        Func<float, float, float> inner = (x, y) => f.Around(x, y, mask, u * 0.085f);
        p.Fill(f.Ox - mask - 2, f.Oy - mask - 2, f.Ox + f.Ow + mask + 2, f.Oy + f.Oh + mask + 2, (x, y) =>
        {
            float d = inner(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            return Rgba.Hex(0x0d0b0a).Add(0.12f * Bevel(inner, x, y, d, -u * 0.02f)).WithA(cov);
        });

        // right side: a brushed brass control plate above the speaker. On the plate, as on the sets of the time, the two
        // tuning knobs are stacked: the VHF channel selector above (detented, its channel positions marked around it), the UHF
        // fine tuning below it, and the push buttons (power, picture, sound) in a row under them.
        float px0 = f.Ox + f.Ow + mask + ring + u * 0.07f, px1 = f.Bx + f.Bw - u * 0.065f, pw = px1 - px0;
        float py0 = f.Oy - mask - ring, colH = f.Oh + 2 * (mask + ring);
        float inset = u * 0.04f, gap = u * 0.035f, bh = u * 0.032f;
        // knob sizes: the VHF ring (1.3 r) fits the plate's width; the whole column leaves at least a quarter for the speaker
        float kr = Math.Min(u * 0.1f, (pw - 2 * inset) / 2.6f);
        float k2 = kr * 0.68f;
        float need = 2 * inset + 2.6f * kr + gap + 2.6f * k2 + gap + bh;
        float avail = colH * 0.74f;
        if (need > avail) { float k = (avail - 2 * inset - 2 * gap - bh) / (2.6f * kr + 2.6f * k2); kr *= k; k2 *= k; need = avail; }
        float ph = need;
        Func<float, float, float> plate = (x, y) => Box(x, y, px0, py0, pw, ph, u * 0.018f);
        p.Part("control plate", "cabinet", px0, py0, px1, py0 + ph);
        Shadow(p, px0, py0, px1, py0 + ph, plate, u * 0.008f, u * 0.02f, 0.6f);
        float bandX = px0 + pw * 0.35f;
        p.Fill(px0 - 2, py0 - 2, px1 + 2, py0 + ph + 2, (x, y) =>
        {
            float d = plate(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float v = (y - py0) / ph;
            float b = Brushed(x, y, u, 31) * (1.1f - 0.25f * v) + 0.12f * AnisoBand(x, bandX, pw * 0.22f);
            var c = new Rgba(0.78f * b, 0.66f * b, 0.42f * b, 1).Add(0.25f * Bevel(plate, x, y, d, u * 0.012f));
            return c.WithA(cov);
        });
        float kcx = (px0 + px1) / 2;
        float vhfY = py0 + inset + 1.3f * kr, uhfY = vhfY + 1.3f * kr + gap + 1.3f * k2;
        Knob(p, "VHF knob", "control plate", kcx, vhfY, kr, Rgba.Hex(0x2a1d14), Rgba.Hex(0xd8d2c4), Rgba.Hex(0x3a2a1c), -0.6f, 40, 12, Rgba.Hex(0x3a2a16, 0.9f));
        Knob(p, "UHF knob", "control plate", kcx, uhfY, k2, Rgba.Hex(0x2a1d14), Rgba.Hex(0xd8d2c4), Rgba.Hex(0x3a2a1c), 0.9f, 30, 7, Rgba.Hex(0x3a2a16, 0.75f));
        // three ivory push buttons, evenly spaced across the plate
        float by = uhfY + 1.3f * k2 + gap, bw = (pw - 2 * inset) * 0.26f, bstep = (pw - 2 * inset - bw) / 2;
        for (int i = 0; i < 3; i++)
        {
            float bx = px0 + inset + i * bstep;
            Func<float, float, float> btn = (x, y) => Box(x, y, bx, by, bw, bh, u * 0.006f);
            p.Part($"button {i + 1}", "control plate", bx, by, bx + bw, by + bh);
            Shadow(p, bx, by, bx + bw, by + bh, btn, u * 0.006f, u * 0.01f, 0.5f);
            p.Fill(bx - 2, by - 2, bx + bw + 2, by + bh + 2, (x, y) =>
            {
                float d = btn(x, y);
                float cov = Cov(d);
                return cov <= 0 ? Rgba.Clear : Rgba.Hex(0xe6dcc6).Mul(1.02f - 0.15f * ((y - by) / bh)).Add(0.2f * Bevel(btn, x, y, d, u * 0.006f)).WithA(cov);
            });
        }
        float gy0 = py0 + ph + u * 0.04f, gy1 = py0 + colH;
        if (gy1 - gy0 < u * 0.12f) return; // no room for a speaker
        Func<float, float, float> grille = (x, y) => Box(x, y, px0, gy0, pw, gy1 - gy0, u * 0.012f);
        p.Part("speaker", "cabinet", px0, gy0, px1, gy1);
        p.Fill(px0 - 2, gy0 - 2, px1 + 2, gy1 + 2, (x, y) =>
        {
            float d = grille(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            var c = new Rgba(0.36f, 0.28f, 0.18f, 1).Mul(Twill(x, y, u, 61)).Add(0.25f * Bevel(grille, x, y, d, -u * 0.03f));
            return c.WithA(cov);
        });
        int slats = 5;
        for (int i = 0; i < slats; i++)
        {
            float sw = pw * 0.07f, sx = px0 + pw * (i + 0.5f) / slats - sw / 2;
            Func<float, float, float> slat = (x, y) => Box(x, y, sx, gy0, sw, gy1 - gy0, sw * 0.3f);
            p.Part($"slat {i + 1}", "speaker", sx, gy0, sx + sw, gy1);
            Shadow(p, sx, gy0, sx + sw, gy1, (x, y) => slat(x - u * 0.008f, y), u * 0.004f, u * 0.015f, 0.65f);
            p.Fill(sx - 2, gy0 - 2, sx + sw + 2, gy1 + 2, (x, y) =>
            {
                float d = slat(x, y);
                float cov = Cov(d);
                if (cov <= 0) return Rgba.Clear;
                var c = Wood(y * 0.6f + sx, x * 2.2f, u, 71 + i).Mul(0.95f).Add(0.25f * Bevel(slat, x, y, d, sw * 0.45f));
                return c.WithA(cov);
            });
        }
    }

    /// <summary>A polished chrome shape: sharp bands of sky and ground reflected, plus edge highlights.</summary>
    static void Chrome(TvPainter p, Func<float, float, float> shape, float x0, float y0, float x1, float y1, float u)
    {
        p.Fill(x0 - 2, y0 - 2, x1 + 2, y1 + 2, (x, y) =>
        {
            float d = shape(x, y);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float v = (y - y0) / Math.Max(1, y1 - y0);
            float b = 0.9f - 0.55f * Smooth(0.25f, 0.55f, v) + 0.3f * Smooth(0.75f, 1f, v);
            float bev = Bevel(shape, x, y, d, u * 0.012f);
            b += 0.35f * bev + 0.05f * MathF.Sin(x / (u * 0.21f));
            return new Rgba(b * 0.96f, b * 0.98f, b * 1.02f, cov);
        });
    }

    // ================================================================== arcade cabinet
    static void PaintArcade(TvPainter p, Frame f)
    {
        float u = f.U;
        p.FillAll((x, y) =>
        {
            float X = x / u, Y = y / u;
            float n = Fbm(X * 9, Y * 9, 3, 81);
            float dx = (x - f.Ocx) / (p.W * 0.7f), dy = (y - f.Ocy) / (p.H * 0.8f);
            float vig = 1 - 0.45f * Math.Min(1, dx * dx + dy * dy);
            return new Rgba(0.045f, 0.044f, 0.05f, 1).Mul(vig * (0.85f + 0.3f * n));
        });
        // side art: three stripes each side, running down and kicking outward at the bottom
        float bezelE = u * 0.06f;
        float zone = f.Ox - bezelE - u * 0.025f;
        float sw = Math.Min(u * 0.03f, zone / 5.2f);
        Rgba[] cols = [Rgba.Hex(0xffc93a), Rgba.Hex(0xff7a1a), Rgba.Hex(0xe8304a)];
        float below = f.Oy + f.Oh + bezelE, above = f.Oy - u * 0.24f;
        if (sw >= u * 0.02f)
        {
            float kneeY = f.Oy + f.Oh * 0.82f;
            foreach (int side in new[] { -1, 1 })
                for (int i = 0; i < 3; i++)
                {
                    float off = bezelE + u * 0.025f + sw * (0.5f + i * 1.55f);
                    float xs = side < 0 ? f.Ox - off : f.Ox + f.Ow + off;
                    Stripe(p, xs, -sw, xs, kneeY, xs + side * (p.H - kneeY), p.H + sw, sw, cols[i]);
                }
        }
        else if (p.H - below > u * 0.25f)
        {
            // a tall (portrait) view: the stripes run across above the marquee and below the screen, kicking up / down at the ends
            sw = u * 0.03f;
            foreach (int side in new[] { -1, 1 })
                for (int i = 0; i < 3; i++)
                {
                    float off = u * 0.08f + sw * (0.5f + i * 1.55f);
                    float ys = side < 0 ? above - off : below + off;
                    float kx = p.W * 0.18f;
                    Stripe(p, -sw, ys + side * kx, kx, ys, p.W - kx, ys, sw, cols[i]);
                    Stripe(p, p.W - kx, ys, p.W + sw, ys + side * kx, p.W + sw, ys + side * kx, sw, cols[i]);
                }
        }
        // monitor bezel
        Func<float, float, float> bezel = (x, y) => f.Around(x, y, bezelE, u * 0.1f);
        p.Part("bezel", "view", f.Ox - bezelE, f.Oy - bezelE, f.Ox + f.Ow + bezelE, f.Oy + f.Oh + bezelE);
        Shadow(p, f.Ox - bezelE, f.Oy - bezelE, f.Ox + f.Ow + bezelE, f.Oy + f.Oh + bezelE, bezel, u * 0.01f, u * 0.04f, 0.7f);
        p.Fill(f.Ox - bezelE - 2, f.Oy - bezelE - 2, f.Ox + f.Ow + bezelE + 2, f.Oy + f.Oh + bezelE + 2, (x, y) =>
        {
            float d = bezel(x, y);
            float cov = Cov(d);
            float pin = Cov(MathF.Abs(d + u * 0.006f) - u * 0.0022f);
            if (cov <= 0) return Rgba.Clear;
            float v = (y - f.Oy) / f.Oh;
            var c = Rgba.Lerp(Rgba.Hex(0x18181c), Rgba.Hex(0x0e0e11), v).Add(0.15f * Bevel(bezel, x, y, d, -u * 0.035f) + Stipple(x, y, u, 9));
            c = c.Over(Rgba.Hex(0xff7a1a, 0.85f * pin));
            return c.WithA(cov);
        });
        // backlit marquee above the screen
        float mx0 = f.Ox - u * 0.02f, mx1 = f.Ox + f.Ow + u * 0.02f, my0 = f.Oy - u * 0.215f, my1 = f.Oy - u * 0.075f;
        float mw = mx1 - mx0, mh = my1 - my0, trim = u * 0.01f;
        Func<float, float, float> mframe = (x, y) => Box(x, y, mx0 - trim, my0 - trim, mw + 2 * trim, mh + 2 * trim, u * 0.014f);
        p.Part("marquee", "view", mx0 - trim, my0 - trim, mx1 + trim, my1 + trim);
        // light spill onto the cabinet
        p.Fill(mx0 - u * 0.15f, my0 - u * 0.15f, mx1 + u * 0.15f, my1 + u * 0.15f, (x, y) =>
        {
            float d = Box(x, y, mx0, my0, mw, mh, u * 0.01f);
            return new Rgba(0.85f, 0.35f, 0.6f, 0.22f * (1 - Smooth(0, u * 0.13f, d)));
        });
        Chrome(p, mframe, mx0 - trim, my0 - trim, mx1 + trim, my1 + trim, u);
        float horizon = my0 + mh * 0.6f, sunR = mh * 0.44f, scx = (mx0 + mx1) / 2;
        p.Fill(mx0, my0, mx1, my1, (x, y) =>
        {
            float d = Box(x, y, mx0, my0, mw, mh, u * 0.006f);
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            Rgba c;
            if (y < horizon)
            {
                float t = (y - my0) / (horizon - my0);
                c = t < 0.6f ? Rgba.Lerp(Rgba.Hex(0x1c0b44), Rgba.Hex(0x8a1f78), t / 0.6f) : Rgba.Lerp(Rgba.Hex(0x8a1f78), Rgba.Hex(0xff8a3a), (t - 0.6f) / 0.4f);
                // stars
                int cx = (int)(x / (u * 0.02f)), cy = (int)(y / (u * 0.02f));
                if (Rand(cx, cy, 91) > 0.93f && t < 0.55f)
                {
                    float sx = (cx + 0.5f) * u * 0.02f, sy2 = (cy + 0.5f) * u * 0.02f;
                    float sd = Circle(x, y, sx, sy2, u * 0.0022f);
                    c = c.Over(new Rgba(1, 0.95f, 1, Cov(sd) * (0.5f + 0.5f * Rand(cx, cy, 92))));
                }
                // the sun, cut by horizontal slits in its lower half
                float dd = Circle(x, y, scx, horizon, sunR);
                float sc = Cov(dd);
                if (sc > 0)
                {
                    float st = (y - (horizon - sunR)) / sunR;
                    var sun = Rgba.Lerp(Rgba.Hex(0xfff06a), Rgba.Hex(0xff3d7a), st);
                    float slit = 1;
                    if (st > 0.45f)
                    {
                        float period = sunR * 0.16f, ph = (horizon - y) / period;
                        float gap = 0.18f + 0.5f * (st - 0.45f);
                        slit = Smooth(0, 0.08f, (ph - MathF.Floor(ph)) - gap);
                    }
                    c = c.Over(sun.WithA(sc * slit));
                }
                float glowD = MathF.Max(0, Circle(x, y, scx, horizon, sunR));
                c = c.Add(0.18f * MathF.Exp(-glowD / (sunR * 0.5f)) * (1 - t * 0.3f));
            }
            else
            {
                // ground: a perspective grid glowing magenta. Depth z = 1/t; lines are drawn about one pixel wide on screen.
                float gh = my1 - horizon, t = Math.Max(0.02f, (y - horizon) / gh);
                c = Rgba.Lerp(Rgba.Hex(0x220838), Rgba.Hex(0x0e0420), t);
                float z = 0.35f / t, dzdy = 0.35f / (t * t * gh);
                float hpx = MathF.Abs(z - MathF.Round(z)) / dzdy;
                // lines closer together than a few pixels (towards the horizon) fade out instead of turning into a grey mush
                float hl = (1 - Smooth(0.35f, 1.3f, hpx)) * Smooth(2.5f, 6f, 1 / dzdy);
                float spacing = mw * 0.07f, xw = (x - scx) / (t * spacing);
                float vpx = MathF.Abs(xw - MathF.Round(xw)) * t * spacing;
                float vline = (1 - Smooth(0.35f, 1.3f, vpx)) * Smooth(2.5f, 8f, t * spacing);
                float g = Math.Max(hl, vline) * Smooth(0.0f, 0.35f, t);
                c = c.Over(new Rgba(1f, 0.32f, 0.85f, g * 0.85f));
                c = c.Add(0.12f * MathF.Exp(-t * 8));
            }
            // a backlit panel: slightly brighter in the middle, a sheen on the plastic
            float vx = (x - scx) / (mw / 2);
            c = c.Mul(1.08f - 0.18f * vx * vx).Add(0.05f * Smooth(0.5f, 0f, (y - my0) / mh));
            return c.WithA(cov);
        });
    }

    /// <summary>One side-art stripe: a band along the polyline a-b-c, brighter along its middle.</summary>
    static void Stripe(TvPainter p, float ax, float ay, float bx, float by, float cx, float cy, float sw, Rgba col)
    {
        float hw = sw / 2;
        p.Fill(MathF.Min(ax, MathF.Min(bx, cx)) - sw, MathF.Min(ay, MathF.Min(by, cy)) - sw, MathF.Max(ax, MathF.Max(bx, cx)) + sw, MathF.Max(ay, MathF.Max(by, cy)) + sw, (x, y) =>
        {
            float d = MathF.Min(Segment(x, y, ax, ay, bx, by, hw), Segment(x, y, bx, by, cx, cy, hw));
            float cov = Cov(d);
            if (cov <= 0) return Rgba.Clear;
            float shade = 0.8f + 0.3f * Math.Clamp(-d / hw, 0, 1);
            return col.Mul(shade).WithA(cov);
        });
    }

    // ================================================================== the glass
    static void PaintGlass(TvPainter p, Frame f)
    {
        float u = f.U;
        float x0 = f.Ox - u * 0.03f, y0 = f.Oy - u * 0.03f, x1 = f.Ox + f.Ow + u * 0.03f, y1 = f.Oy + f.Oh + u * 0.03f;
        // the rim where bezel meets glass: a dark lip, lit along its lower edge
        p.Fill(x0, y0, x1, y1, (x, y) =>
        {
            float d = f.Open(x, y);
            if (d < 0 || d > u * 0.025f) return Rgba.Clear;
            float dark = 0.7f * (1 - Smooth(0, u * 0.016f, d));
            float lower = Smooth(0.2f, 1f, (y - f.Ocy) / (f.Oh / 2));
            float lit = 0.22f * lower * (1 - Smooth(u * 0.002f, u * 0.012f, MathF.Abs(d - u * 0.006f)));
            return new Rgba(0, 0, 0, dark).Over(new Rgba(1, 1, 1, lit));
        });
        p.Erase(x0, y0, x1, y1, f.Open);
        bool glass = f.Glass;
        p.Fill(f.Ox - 1, f.Oy - 1, f.Ox + f.Ow + 1, f.Oy + f.Oh + 1, (x, y) =>
        {
            float d = f.Open(x, y);
            float inside = Cov(d);
            if (inside <= 0) return Rgba.Clear;
            // the unlit face of the tube around the picture: it also hides the picture's edge, antialiased, so the picture
            // ends on the same curve and rounded corners as the opening (no corner pokes out, no gap along the rim)
            float dp = f.Screen(x, y);
            var c = new Rgba(0.05f, 0.055f, 0.055f, Smooth(-1.25f, 0.5f, dp));
            if (glass)
            {
                // inner shadow along the edge, deeper under the top of the bezel
                float s = 1 - Smooth(0, u * 0.06f, -d);
                float topShade = 1 - Smooth(0, u * 0.1f, y - f.Oy);
                c = c.Over(new Rgba(0, 0, 0, Math.Min(0.85f, 0.6f * s * s + 0.22f * topShade)));
                // reflections on the glass: a broad sheen from the top left and a thin glint along the upper rim
                float nx = (x - f.Ox) / f.Ow, ny = (y - f.Oy) / f.Oh;
                float sheen = 0.07f * Smooth(0.62f, 0.05f, nx * 0.5f + ny);
                float glint = 0.16f * (1 - Smooth(0, u * 0.012f, MathF.Abs(-d - u * 0.022f))) * Smooth(0.75f, 0.15f, nx * 0.7f + ny * 1.4f);
                float streak = 0.035f * Smooth(0.03f, 0f, MathF.Abs(nx * 0.8f + ny - 0.38f) - 0.03f) * Smooth(0.9f, 0.3f, ny);
                c = c.Over(new Rgba(1, 1, 1, sheen + glint + streak));
            }
            return c.WithA(c.A * inside);
        });
    }
}
