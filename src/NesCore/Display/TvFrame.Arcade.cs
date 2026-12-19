using System.Runtime.CompilerServices;
using static NesCore.Display.TvPainter;

namespace NesCore.Display;

// The arcade cabinet, seen in perspective by a player standing at it. The monitor is tilted back by the same angle the
// player looks down, so its face (and the bezel around the screen) is square to the view and the picture stays the flat
// rectangle the layout gives it, while the rest of the cabinet is drawn in true perspective around it: the side panels'
// inner faces and their front edges recede towards a vanishing point at eye level above the screen, the cabinet's
// verticals converge towards a second one far below (the player looks down), and the control panel is seen from above.
// Every surface is a flat polygon in cabinet space, projected to the view; its shader finds the point it shows by casting
// the pixel's ray onto the surface's plane, so textures and art lie on the surfaces in perspective.
public static partial class TvFrame
{
    /// <summary>
    /// The camera and the cabinet's coordinates. Cabinet space, in opening heights: x right, h up, b back (away from the
    /// player), with the origin at the centre of the screen opening on the monitor's face.
    /// </summary>
    sealed class Cab
    {
        /// <summary>Monitor tilt = how far the player looks down (radians), and the eye's distance from the screen.</summary>
        public const float Tilt = 12 * MathF.PI / 180, Dist = 3.2f;
        public readonly float U, F, Cx, Cy, Sa = MathF.Sin(Tilt), Ca = MathF.Cos(Tilt), Eh, Eb;

        public Cab(in Frame f)
        {
            U = f.U; F = Dist * U; Cx = f.Ocx; Cy = f.Ocy;
            Eh = Dist * Sa; Eb = -Dist * Ca; // the eye: above the screen's centre and in front of it
        }

        /// <summary>Distance of a point from the eye along the view direction.</summary>
        public float Depth(float h, float b) => Dist - h * Sa + b * Ca;

        public float Sx(float x, float h, float b) => Cx + F * x / Depth(h, b);
        public float Sy(float h, float b) => Cy + F * (-h * Ca - b * Sa) / Depth(h, b);

        /// <summary>Pixels per cabinet unit at a point (for antialiasing widths).</summary>
        public float Scale(float h, float b) => F / Depth(h, b);

        /// <summary>Where the ray through view pixel (sx, sy) meets the plane nx x + nh h + nb b = k (cabinet space).</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public (float X, float H, float B) Hit(float sx, float sy, float nx, float nh, float nb, float k)
        {
            float cx = (sx - Cx) / F, cy = (sy - Cy) / F;
            float dh = -Ca * cy - Sa, db = -Sa * cy + Ca;
            float den = nx * cx + nh * dh + nb * db;
            if (MathF.Abs(den) < 1e-7f) den = 1e-7f;
            float t = (k - nh * Eh - nb * Eb) / den;
            return (t * cx, Eh + t * dh, Eb + t * db);
        }

        /// <summary>The polygon's corners (cabinet space) in view pixels.</summary>
        public Poly Project(params (float X, float H, float B)[] pts)
        {
            var px = new float[pts.Length];
            var py = new float[pts.Length];
            for (int i = 0; i < pts.Length; i++) { px[i] = Sx(pts[i].X, pts[i].H, pts[i].B); py[i] = Sy(pts[i].H, pts[i].B); }
            return new Poly(px, py);
        }
    }

    /// <summary>A polygon in view pixels (simple, either winding) with its signed distance and box.</summary>
    sealed class Poly(float[] xs, float[] ys)
    {
        public readonly float[] Xs = xs, Ys = ys;
        public float X0 => Xs.Min();
        public float Y0 => Ys.Min();
        public float X1 => Xs.Max();
        public float Y1 => Ys.Max();

        /// <summary>Signed distance in pixels, negative inside (exact, also for concave polygons).</summary>
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        public float Dist(float x, float y)
        {
            float d = float.MaxValue, s = 1;
            for (int i = 0, j = Xs.Length - 1; i < Xs.Length; j = i, i++)
            {
                float ex = Xs[j] - Xs[i], ey = Ys[j] - Ys[i], wx = x - Xs[i], wy = y - Ys[i];
                float t = Math.Clamp((wx * ex + wy * ey) / MathF.Max(1e-9f, ex * ex + ey * ey), 0, 1);
                float bx = wx - ex * t, by = wy - ey * t;
                d = MathF.Min(d, bx * bx + by * by);
                bool c1 = y >= Ys[i], c2 = y < Ys[j], c3 = ex * wy > ey * wx;
                if ((c1 && c2 && c3) || (!c1 && !c2 && !c3)) s = -s;
            }
            return s * MathF.Sqrt(d);
        }
    }

    /// <summary>Fills a polygon with a shader that gets the pixel and its coverage.</summary>
    static void FillPoly(TvPainter p, Poly g, Func<float, float, float, Rgba> shade) =>
        p.Fill(g.X0 - 1, g.Y0 - 1, g.X1 + 1, g.Y1 + 1, (x, y) =>
        {
            float cov = Cov(g.Dist(x, y));
            return cov <= 0 ? Rgba.Clear : shade(x, y, cov);
        });

    /// <summary>Records a part, clipped to the view (the cabinet runs off the edges of most views); nothing if it is off view.</summary>
    static void PartIn(TvPainter p, string name, string parent, float x0, float y0, float x1, float y1)
    {
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(p.W, x1); y1 = Math.Min(p.H, y1);
        if (x1 - x0 >= 1 && y1 - y0 >= 1) p.Part(name, parent, x0, y0, x1, y1);
    }

    /// <summary>A distance (in cabinet units, from <paramref name="sdf"/> of a view pixel) turned into pixels by its gradient.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static float PixelDist(Func<float, float, float> sdf, float x, float y)
    {
        float d = sdf(x, y), gx = sdf(x + 1, y) - d, gy = sdf(x, y + 1) - d;
        return d / MathF.Max(1e-6f, MathF.Sqrt(gx * gx + gy * gy));
    }

    static readonly Rgba[] ArtColors = [Rgba.Hex(0xffc93a), Rgba.Hex(0xff7a1a), Rgba.Hex(0xe8304a)];
    static readonly Rgba Molding = Rgba.Hex(0xff8a1e);

    // ================================================================== arcade cabinet
    static void PaintArcade(TvPainter p, Frame f)
    {
        var c = new Cab(f);
        float u = f.U, sa = c.Sa, ca = c.Ca;
        // ---- the cabinet, in opening heights
        // inner half width (as wide as for a 4:3 monitor when the monitor is turned on its side), panel thickness
        float hw = MathF.Max(f.Ow, f.Bw - 0.2f * u) / 2 / u, wi = hw + 0.1f, th = 0.07f;
        float vTop = 0.6f, vBot = -0.59f;                       // the bezel around the screen, on the monitor's face
        float hB1 = vTop * ca, bB1 = vTop * sa, hB0 = vBot * ca, bB0 = vBot * sa;
        float bM = -0.36f, hM0 = hB1 + 0.09f, hM1 = hM0 + 0.22f, hHead = hM1 + 0.06f; // marquee face (b = bM), header above
        float hCf = -0.66f, bCf = -0.7f, lip = 0.1f, bKick = bCf + 0.2f;             // control panel front edge, lip, kick panel
        float floorH = -7f;
        // the side panels' front edge, top to bottom: beside the marquee, down past the bezel, out along the control panel,
        // down its front and back in to the kick panel
        (float H, float B)[] prof =
        [
            (hHead, bM - 0.05f), (hM0 - 0.03f, bM - 0.05f), (hB0 + 0.1f, -0.5f), (hCf + 0.09f, bCf - 0.03f),
            (hCf - lip - 0.02f, bCf - 0.03f), (hCf - lip - 0.1f, bKick - 0.02f), (floorH, bKick - 0.02f),
        ];

        // ---- the room behind: a dark arcade, lit by the cabinet's own marquee and screen
        float mgx = f.Ocx, mgy = c.Sy(hM0 + 0.12f, bM);
        p.FillAll((x, y) =>
        {
            float X = x / u, Y = y / u;
            float n = Fbm(X * 3, Y * 3, 3, 81);
            float dx = (x - mgx) / (u * 1.8f), dy = (y - mgy) / (u * 1.2f);
            float glow = MathF.Exp(-(dx * dx + dy * dy));
            float sx = (x - f.Ocx) / (u * 1.6f), sy = (y - f.Ocy) / (u * 1.4f);
            float screen = MathF.Exp(-(sx * sx + sy * sy));
            var col = new Rgba(0.03f, 0.028f, 0.038f, 1).Mul(0.85f + 0.3f * n);
            col = col.Over(new Rgba(0.6f, 0.2f, 0.5f, 0.12f * glow)).Over(new Rgba(0.3f, 0.4f, 0.8f, 0.06f * screen));
            return col;
        });

        // ---- the cabinets either side in the row, dim (seen in wide views): their marquees and screens glow in the dark
        float pitchX = 2 * (wi + th) + 0.3f;
        PaintNeighbour(p, c, -pitchX, wi, th, prof, hM0, hM1, bM, hCf, bCf, lip, Rgba.Hex(0x2fd6c8), "left neighbour");
        PaintNeighbour(p, c, pitchX, wi, th, prof, hM0, hM1, bM, hCf, bCf, lip, Rgba.Hex(0x6a5cff), "right neighbour");

        // ---- side panels: inner faces (black paint, the side art in the alcove), front edges with T-molding
        // the art band's lowest point (at the front edge) ends where the control panel's part begins
        float cpTopY = c.Sy(hB0, bB0); // the bezel's bottom edge: the controls stay below it
        float hArtTop = hB1, hArtBot = SolveH(c, cpTopY - 1, -0.5f);
        foreach (int side in new[] { -1, 1 })
        {
            float sx = side * wi;
            var face = new List<(float, float, float)>();
            foreach (var (h, b) in prof) face.Add((sx, h, b));
            face.Add((sx, floorH, 2f)); face.Add((sx, hHead, 2f));
            var poly = c.Project([.. face]);
            float art0 = prof[2].B; // the art runs from the front edge back to the monitor
            FillPoly(p, poly, (x, y, cov) =>
            {
                var (_, h, b) = c.Hit(x, y, 1, 0, 0, sx);
                // lit by the screen near the back, by the marquee above; darker towards the floor
                float screenLight = MathF.Exp(-(h * h) * 1.2f) * Smooth(-0.6f, 0.1f, b);
                var col = new Rgba(0.055f, 0.052f, 0.06f, 1).Mul(0.75f + 0.25f * Smooth(-3f, hHead, h));
                col = col.Add(Stipple(x, y, u * 0.6f, 21 + side) * 1.5f);
                col = col.Over(new Rgba(0.35f, 0.45f, 0.9f, 0.18f * screenLight));
                if (h <= hArtTop + 0.02f && h >= hArtBot - 0.02f)
                    col = col.Over(SideArt(c, x, y, sx, h, b, hArtTop, hArtBot, art0));
                col = col.Over(new Rgba(0.75f, 0.3f, 0.6f, 0.2f * Smooth(hM0 - 0.4f, hHead, h)));
                return col.WithA(cov);
            });
            // the art's part: the band between the bezel's top and the control panel, from the monitor to the front edge
            float ax0 = c.Sx(sx, hArtTop, bB1), ax1 = c.Sx(sx, hArtBot, art0);
            PartIn(p, side < 0 ? "left side art" : "right side art", "cabinet", MathF.Min(ax0, ax1), c.Sy(hArtTop, bB1),
                MathF.Max(ax0, ax1), c.Sy(hArtBot, art0));
        }

        // ---- the bezel: printed black card behind glass, square to the view, with the screen opening cut in it
        float bzx0 = c.Cx - wi * u, bzx1 = c.Cx + wi * u, bzy0 = c.Cy - vTop * u, bzy1 = c.Cy - vBot * u;
        PartIn(p, "bezel", "cabinet", bzx0, bzy0, bzx1, bzy1);
        Func<float, float, float> around = (x, y) => f.Open(x, y) - u * 0.045f;
        p.Fill(bzx0 - 1, bzy0 - 1, bzx1 + 1, bzy1 + 1, (x, y) =>
        {
            float cov = Cov(Box(x, y, bzx0, bzy0, bzx1 - bzx0, bzy1 - bzy0, 0));
            if (cov <= 0) return Rgba.Clear;
            float v = (y - bzy0) / (bzy1 - bzy0), xs = (x - c.Cx) / (wi * u);
            var col = Rgba.Lerp(Rgba.Hex(0x15141a), Rgba.Hex(0x0c0b0f), v).Add(Stipple(x, y, u * 0.5f, 9) * 0.6f);
            // printed pinstripes around the opening, and the player-side chevrons
            float d = around(x, y);
            float pin = Cov(MathF.Abs(d - u * 0.012f) - u * 0.0022f) + 0.6f * Cov(MathF.Abs(d - u * 0.026f) - u * 0.0014f);
            col = col.Over(ArtColors[1].WithA(0.85f * Math.Min(1, pin)));
            float ch = MathF.Abs(xs) - 0.93f;
            if (ch > -0.04f)
                for (int i = 0; i < 3; i++)
                {
                    float off = -0.035f + i * 0.03f;
                    float band = Cov((MathF.Abs(ch - off) - 0.008f) * wi * u);
                    col = col.Over(ArtColors[i].WithA(0.9f * band * Smooth(0.0f, 0.08f, v) * Smooth(1f, 0.92f, v)));
                }
            // the cabinet's shade around the recessed glass, and the glass sheet's sheen
            float edge = MathF.Min(MathF.Min(x - bzx0, bzx1 - x), MathF.Min(y - bzy0, bzy1 - y)) / u;
            col = col.Mul(0.55f + 0.45f * Smooth(0, 0.09f, edge));
            float sheen = 0.05f * Smooth(0.55f, 0f, MathF.Abs(xs * 0.35f + v - 0.35f));
            col = col.Add(sheen);
            return col.WithA(cov);
        });

        // ---- the speaker board under the marquee: the marquee box's underside, two round speaker grilles
        var spk = c.Project((-wi, hB1, bB1), (wi, hB1, bB1), (wi, hM0, bM), (-wi, hM0, bM));
        PartIn(p, "speaker board", "cabinet", spk.X0, spk.Y0, spk.X1, spk.Y1);
        float snh = (bM - bB1), snb = -(hM0 - hB1), slen = MathF.Sqrt(snh * snh + snb * snb);
        snh /= slen; snb /= slen;
        float sk = snh * hB1 + snb * bB1;
        FillPoly(p, spk, (x, y, cov) =>
        {
            var (X, h, b) = c.Hit(x, y, 0, snh, snb, sk);
            float t = (b - bB1) / (bM - bB1); // 0 at the bezel, 1 at the marquee
            var col = new Rgba(0.045f, 0.043f, 0.05f, 1).Add(Stipple(x, y, u * 0.5f, 33) * 0.8f);
            foreach (float gx in new[] { -0.55f * wi, 0.55f * wi })
            {
                float dx = X - gx, dt = (t - 0.5f) * MathF.Abs(bM - bB1) * 1.1f;
                float rr = MathF.Sqrt(dx * dx + dt * dt);
                float ring = 0.11f;
                if (rr < ring + 0.02f)
                {
                    float k = c.Scale(h, b);
                    float rim = Cov((MathF.Abs(rr - ring) - 0.006f) * k);
                    float holes = 0;
                    if (rr < ring - 0.008f)
                    {
                        float pitch = 0.022f, hx = X / pitch, hy = (t * MathF.Abs(bM - bB1)) / pitch;
                        float fx = hx - MathF.Round(hx), fy = hy - MathF.Round(hy);
                        holes = Cov((MathF.Sqrt(fx * fx + fy * fy) * pitch - 0.006f) * k);
                    }
                    col = col.Over(new Rgba(0, 0, 0, 0.9f * holes)).Over(Rgba.Hex(0x4a4650).WithA(rim));
                }
            }
            col = col.Over(new Rgba(0.85f, 0.35f, 0.7f, 0.25f * Smooth(0.2f, 1f, t)));
            return col.WithA(cov);
        });

        // ---- the marquee: backlit plastic in an aluminium retainer, under the header board
        float trim = 0.022f;
        var head = c.Project((-wi, hM1, bM - 0.01f), (wi, hM1, bM - 0.01f), (wi, hHead, bM - 0.03f), (-wi, hHead, bM - 0.03f));
        var mq = c.Project((-wi, hM0, bM), (wi, hM0, bM), (wi, hM1, bM), (-wi, hM1, bM));
        PartIn(p, "marquee", "cabinet", MathF.Min(mq.X0, head.X0), head.Y0, MathF.Max(mq.X1, head.X1), mq.Y1);
        FillPoly(p, head, (x, y, cov) =>
            new Rgba(0.05f, 0.048f, 0.055f, 1).Add(Stipple(x, y, u * 0.5f, 41)).Over(new Rgba(0.9f, 0.4f, 0.7f, 0.12f)).WithA(cov));
        // the art is laid out on a flat virtual marquee of the face's size at its centre's scale, then looked up in perspective
        float mScale = c.Scale((hM0 + hM1) / 2, bM), mw = 2 * wi * mScale, mh = (hM1 - hM0 - 2 * trim) * mScale;
        float mx0 = c.Cx - mw / 2, my0 = 0;
        FillPoly(p, mq, (x, y, cov) =>
        {
            var (X, h, _) = c.Hit(x, y, 0, 0, 1, bM);
            float k = c.Scale(h, bM);
            // the retainer strips along the top and bottom
            float inT = MathF.Min(h - hM0, hM1 - h);
            if (inT < trim)
            {
                float tt = Math.Clamp(inT / trim, 0, 1);
                float bb = 0.55f + 0.35f * MathF.Sin(tt * MathF.PI) + 0.06f * Brushed(x, y, u, 51) - 0.2f * (h > (hM0 + hM1) / 2 ? 0 : 1) * (1 - tt);
                var al = new Rgba(bb * 0.95f, bb * 0.96f, bb, 1);
                float edgeCov = Cov((trim - inT) * k - 0.5f);
                var art = MarqueeLit(mx0 + (X / (2 * wi) + 0.5f) * mw, my0 + (hM1 - trim - h) / (hM1 - hM0 - 2 * trim) * mh, mx0, my0, mw, mh, u, X / wi);
                return Rgba.Lerp(art, al, edgeCov).WithA(cov);
            }
            var lit = MarqueeLit(mx0 + (X / (2 * wi) + 0.5f) * mw, my0 + (hM1 - trim - h) / (hM1 - hM0 - 2 * trim) * mh, mx0, my0, mw, mh, u, X / wi);
            return lit.WithA(cov);
        });

        // ---- the control panel: the top with its printed overlay, the front lip, the kick panel and coin door below
        float cnh = bCf - bB0, cnb = -(hCf - hB0), cl = MathF.Sqrt(cnh * cnh + cnb * cnb);
        cnh /= cl; cnb /= cl;               // the panel's normal (up and a little towards the player)
        if (cnh < 0) { cnh = -cnh; cnb = -cnb; }
        float ck = cnh * hB0 + cnb * bB0;
        var top = c.Project((-wi, hB0, bB0), (wi, hB0, bB0), (wi, hCf, bCf), (-wi, hCf, bCf));
        var lipP = c.Project((-wi, hCf, bCf), (wi, hCf, bCf), (wi, hCf - lip, bCf - 0.005f), (-wi, hCf - lip, bCf - 0.005f));
        var kick = c.Project((-wi, hCf - lip, bKick), (wi, hCf - lip, bKick), (wi, floorH, bKick), (-wi, floorH, bKick));
        float panelDepth = bB0 - bCf;
        FillPoly(p, kick, (x, y, cov) =>
        {
            var (_, h, _) = c.Hit(x, y, 0, 0, 1, bKick);
            var col = new Rgba(0.04f, 0.038f, 0.045f, 1).Add(Stipple(x, y, u * 0.6f, 61)).Mul(0.6f + 0.4f * Smooth(-3f, hCf - lip, h));
            return col.Mul(0.8f + 0.2f * Smooth(hCf - lip - 0.03f, hCf - lip - 0.2f, h)).WithA(cov);
        });
        FillPoly(p, top, (x, y, cov) =>
        {
            var (X, h, b) = c.Hit(x, y, 0, cnh, cnb, ck);
            float s = (bB0 - b) / panelDepth; // 0 at the back, 1 at the front edge
            var col = new Rgba(0.06f, 0.058f, 0.07f, 1).Add(Stipple(x, y, u * 0.45f, 71) * 0.8f);
            // the overlay's art: the three stripes across the panel, sweeping down at the sides
            for (int i = 0; i < 3; i++)
            {
                float yy = 0.2f + i * 0.075f + 0.5f * Smooth(0.35f, 0.95f, MathF.Abs(X) / wi) * (MathF.Abs(X) / wi);
                float d = MathF.Abs(s - yy) * panelDepth - 0.018f;
                float k = PixelScaleOnPanel(c, h, b, cnh);
                col = col.Over(ArtColors[i].Mul(0.92f).WithA(Cov(d * k)));
            }
            // wear: scuffs and fine scratches where hands rest, the print rubbed thin at the front edge
            float wear = Fbm(X * 6, s * 4, 3, 77);
            col = col.Mul(1 - 0.18f * Smooth(0.75f, 1f, s) * wear);
            float scr = Noise(X * 40 + s * 9, s * 3, 79);
            col = col.Add(0.05f * Smooth(0.78f, 0.86f, scr) * Smooth(0.3f, 0.7f, s));
            // the marquee's and the screen's light on the glossy overlay
            col = col.Add(0.05f * Smooth(0.6f, 0f, s) - 0.02f);
            return col.WithA(cov);
        });
        FillPoly(p, lipP, (x, y, cov) =>
        {
            var (_, h, _) = c.Hit(x, y, 0, 0, 1, bCf);
            float t = (hCf - h) / lip;
            // the T-molding along the panel's front: a rounded, glossy band
            float m = MathF.Sin(Math.Clamp(t, 0, 1) * MathF.PI);
            var col = Molding.Mul(0.45f + 0.55f * m).Add(0.28f * MathF.Exp(-MathF.Pow((t - 0.3f) / 0.1f, 2)));
            col = col.Mul(1 - 0.15f * Smooth(0.85f, 0.95f, Noise(x / (u * 0.01f), t * 2, 91)));
            return col.WithA(cov);
        });
        float cpx0 = MathF.Min(top.X0, lipP.X0), cpx1 = MathF.Max(top.X1, lipP.X1), cpy1 = lipP.Y1;

        // coin door on the kick panel (visible in tall views)
        float dTop = hCf - lip - 0.2f, dBot = dTop - 0.9f, dHw = 0.36f;
        var door = c.Project((-dHw, dTop, bKick), (dHw, dTop, bKick), (dHw, dBot, bKick), (-dHw, dBot, bKick));
        if (door.Y0 < p.H - 2) PaintCoinDoor(p, c, door, dHw, dTop, dBot, bKick, u);

        // ---- the side panels' front edges: the T-molding, drawn last (nearest to the player)
        foreach (int side in new[] { -1, 1 })
            for (int i = 0; i + 1 < prof.Length; i++)
            {
                var (h0, b0) = prof[i];
                var (h1, b1) = prof[i + 1];
                float nh = -(b1 - b0), nb = h1 - h0, nl = MathF.Sqrt(nh * nh + nb * nb);
                nh /= nl; nb /= nl;
                if (nb > 0) { nh = -nh; nb = -nb; } // outward: towards the player
                if (nh * (c.Eh - h0) + nb * (c.Eb - b0) <= 0) continue; // facing away: hidden
                float xi = side * wi, xo = side * (wi + th);
                var strip = c.Project((xi, h0, b0), (xo, h0, b0), (xo, h1, b1), (xi, h1, b1));
                float k = nh * h0 + nb * b0;
                FillPoly(p, strip, (x, y, cov) =>
                {
                    var (X, h, b) = c.Hit(x, y, 0, nh, nb, k);
                    float t = Math.Clamp((MathF.Abs(X) - wi) / th, 0, 1);
                    float m = MathF.Sin(t * MathF.PI);
                    var col = Molding.Mul(0.4f + 0.6f * m).Add(0.3f * MathF.Exp(-MathF.Pow((t - 0.42f) / 0.12f, 2)));
                    // nicks and scuffs along the edge
                    float along = (h - h0) * 13 + b * 7;
                    col = col.Mul(1 - 0.22f * Smooth(0.86f, 0.93f, Noise(along * 30, t * 3, 93 + side)) - 0.06f * Noise(along * 3, 0, 94));
                    col = col.Mul(0.75f + 0.25f * Smooth(-2.5f, 0.5f, h));
                    return col.WithA(cov);
                });
            }

        // ---- the controls: per player a joystick and three buttons, the start buttons in the middle
        var controls = new List<(string Name, float X0, float Y0, float X1, float Y1)>();
        (float X, float H, float B) OnPanel(float x, float s) => (x, hB0 + (hCf - hB0) * s, bB0 + (bCf - bB0) * s);
        Rgba[] btnCols = [Rgba.Hex(0xe8304a), Rgba.Hex(0xffc93a), Rgba.Hex(0x2f7bff)];
        // per player: the stick on the left, the buttons in a slight arc to its right; laid out in fractions of the panel's width
        foreach (int pl in new[] { 0, 1 })
        {
            float baseX = (pl == 0 ? -0.8f : 0.26f) * wi;
            controls.Add(Joystick(p, c, $"P{pl + 1} joystick", OnPanel(baseX, 0.66f), cnh, cnb));
            for (int i = 0; i < 3; i++)
            {
                float bx = baseX + 0.24f * wi + i * MathF.Max(0.17f * wi, 0.125f), bs = 0.62f - 0.07f * MathF.Sin((i + 0.5f) / 3 * MathF.PI);
                controls.Add(Button(p, c, $"P{pl + 1} button {i + 1}", OnPanel(bx, bs), 0.045f, cnh, cnb, btnCols[i]));
            }
        }
        controls.Add(Button(p, c, "1P start", OnPanel(-0.065f * wi, 0.28f), 0.028f, cnh, cnb, Rgba.Hex(0xf2f0ea)));
        controls.Add(Button(p, c, "2P start", OnPanel(0.065f * wi, 0.28f), 0.028f, cnh, cnb, Rgba.Hex(0xf2f0ea)));
        float cpy0 = top.Y0;
        foreach (var q in controls) { cpx0 = MathF.Min(cpx0, q.X0); cpy0 = MathF.Min(cpy0, q.Y0); cpx1 = MathF.Max(cpx1, q.X1); }
        PartIn(p, "control panel", "cabinet", cpx0, cpy0, cpx1, cpy1);
        foreach (var q in controls) PartIn(p, q.Name, "control panel", q.X0, q.Y0, q.X1, q.Y1);

        // the whole cabinet: between the side panels' outer edges, from the header down
        float cx0 = float.MaxValue, cx1 = float.MinValue;
        foreach (var (h, b) in prof) { cx0 = MathF.Min(cx0, c.Sx(-(wi + th), h, b)); cx1 = MathF.Max(cx1, c.Sx(wi + th, h, b)); }
        PartIn(p, "cabinet", "view", cx0 - 1, Math.Min(head.Y0, c.Sy(prof[0].H, prof[0].B)) - 1, cx1 + 1, p.H);
    }

    /// <summary>
    /// A neighbouring cabinet of the same shape at x = <paramref name="cx"/>, as the dark room shows it: a silhouette with its
    /// T-molding catching a little light, its marquee and screen glowing, fading into the dark below the control panel.
    /// </summary>
    static void PaintNeighbour(TvPainter p, Cab c, float cx, float wi, float th, (float H, float B)[] prof, float hM0, float hM1, float bM, float hCf, float bCf, float lip, Rgba glow, string name)
    {
        float wo = wi + th, hCut = hCf - lip - 0.15f;
        var outline = new List<(float, float, float)>();
        foreach (var (h, b) in prof) if (h >= hCut) outline.Add((cx - wo, h, b));
        outline.Add((cx - wo, hCut, prof[5].B));
        outline.Add((cx + wo, hCut, prof[5].B));
        for (int i = prof.Length - 1; i >= 0; i--) if (prof[i].H >= hCut) outline.Add((cx + wo, prof[i].H, prof[i].B));
        var sil = c.Project([.. outline]);
        if (sil.X1 < 0 || sil.X0 > p.W) return;
        float fadeY0 = c.Sy(hCf, bCf), fadeY1 = c.Sy(hCut, prof[5].B);
        var mq = c.Project((cx - wi, hM0, bM), (cx + wi, hM0, bM), (cx + wi, hM1, bM), (cx - wi, hM1, bM));
        float hw = wi - 0.1f, sx0 = c.Sx(cx - hw, 0, 0), sx1 = c.Sx(cx + hw, 0, 0), sy0 = c.Sy(0.5f * c.Ca, 0.5f * c.Sa), sy1 = c.Sy(-0.5f * c.Ca, -0.5f * c.Sa);
        float u = c.U;
        int seed = cx < 0 ? 301 : 401;
        FillPoly(p, sil, (x, y, cov) =>
        {
            var col = new Rgba(0.016f, 0.015f, 0.02f, 1).Add(Stipple(x, y, u * 0.6f, seed) * 0.5f);
            // the T-molding along the outline catches a little of the room's light
            float rim = 1 - Cov(sil.Dist(x, y) + u * 0.012f);
            col = col.Over(glow.Mul(0.35f).WithA(0.5f * rim));
            // the screen: a game glowing softly behind the glass (out of focus at this distance)
            float sd = Box(x, y, sx0, sy0, sx1 - sx0, sy1 - sy0, u * 0.05f);
            if (sd < u * 0.2f)
            {
                float gx = (x - sx0) / (sx1 - sx0), gy = (y - sy0) / (sy1 - sy0);
                float blob = Fbm(gx * 5, gy * 4, 2, seed + 1);
                var pic = Rgba.Lerp(new Rgba(0.08f, 0.12f, 0.2f, 1), Rgba.Lerp(glow, Rgba.Hex(0xffd070), Smooth(0.3f, 0.7f, Noise(gx * 3, gy * 2, seed + 2))), 0.5f * blob);
                col = col.Over(pic.Mul(0.4f).WithA(Cov(sd) * 0.9f)).Over(glow.WithA(0.05f * MathF.Exp(-MathF.Max(0, sd) / (u * 0.06f))));
            }
            float md = mq.Dist(x, y);
            if (md < 0.5f)
            {
                float v = (y - mq.Y0) / MathF.Max(1, mq.Y1 - mq.Y0), h = (x - mq.X0) / MathF.Max(1, mq.X1 - mq.X0);
                var art = Rgba.Lerp(glow, Rgba.Hex(0xff6a9a), v).Mul(0.45f + 0.2f * Fbm(h * 6, v * 2, 2, seed + 3));
                col = col.Over(art.WithA(Cov(md)));
            }
            return col.WithA(cov * (1 - Smooth(fadeY0, fadeY1, y)));
        });
        // marquee light spilling into the room around it
        p.Fill(mq.X0 - c.U * 0.4f, mq.Y0 - c.U * 0.4f, mq.X1 + c.U * 0.4f, mq.Y1 + c.U * 0.4f, (x, y) =>
        {
            float d = MathF.Max(0, mq.Dist(x, y));
            return d <= 0 ? Rgba.Clear : glow.WithA(0.1f * MathF.Exp(-d / (c.U * 0.12f)));
        });
        PartIn(p, name, "view", sil.X0, sil.Y0, sil.X1, fadeY1);
    }

    /// <summary>The height h on the side panel's face whose view y at depth b is <paramref name="y"/>.</summary>
    static float SolveH(Cab c, float y, float b)
    {
        float t = (y - c.Cy) / c.F; // = (-h ca - b sa) / (D - h sa + b ca)
        return -(t * (Cab.Dist + b * c.Ca) + b * c.Sa) / (c.Ca - t * c.Sa);
    }

    /// <summary>Pixels per cabinet unit across the control panel's depth (it is foreshortened, seen from above).</summary>
    static float PixelScaleOnPanel(Cab c, float h, float b, float cosView) => c.Scale(h, b) * MathF.Max(0.15f, cosView * 0.5f + 0.15f);

    /// <summary>The side art on a panel's inner face: three stripes running down beside the screen, kicking forward at the bottom.</summary>
    static Rgba SideArt(Cab c, float x, float y, float sx, float h, float b, float hTop, float hBot, float bFront)
    {
        // the face is seen very obliquely: widths along b shrink a lot, so measure the stripe's distance in pixels by its gradient
        var acc = Rgba.Clear;
        float knee = hBot + (hTop - hBot) * 0.3f;
        for (int i = 0; i < 3; i++)
        {
            float bs = bFront + 0.07f + i * 0.075f;
            float w = 0.024f;
            Func<float, float, float> sdf = (px, py) =>
            {
                var (_, hh, bb) = c.Hit(px, py, 1, 0, 0, sx);
                // vertical, then sweeping forward towards the front edge below the knee
                float bLine = hh > knee ? bs : bs - (knee - hh) * 0.9f;
                float d = MathF.Abs(bb - bLine) * (hh > knee ? 1 : 0.74f) - w;
                return MathF.Max(MathF.Max(d, bFront - bb), MathF.Max(hh - hTop, hBot - hh));
            };
            float pd = PixelDist(sdf, x, y);
            float cov = Cov(pd);
            if (cov > 0) acc = acc.Over(ArtColors[i].Mul(0.85f + 0.15f * Smooth(hBot, hTop, h)).WithA(cov));
        }
        // the paint is chipped near the front edge
        float chip = Noise(h * 30, b * 30, 97);
        return acc.WithA(acc.A * (1 - 0.8f * Smooth(0.72f, 0.8f, chip) * Smooth(bFront + 0.12f, bFront, b)));
    }

    /// <summary>The marquee's art lit from behind: the synthwave sun and grid, brighter where the tubes are, with a gloss on the plastic.</summary>
    static Rgba MarqueeLit(float x, float y, float mx0, float my0, float mw, float mh, float u, float across)
    {
        var c = MarqueeArt(x, y, mx0, my0, mw, mh, u);
        float v = (y - my0) / mh;
        // two fluorescent tubes behind the plastic: a soft brighter band at a third and two thirds of the height
        float tubes = MathF.Exp(-MathF.Pow((v - 0.3f) / 0.22f, 2)) + MathF.Exp(-MathF.Pow((v - 0.72f) / 0.22f, 2));
        c = c.Mul(0.82f + 0.22f * tubes - 0.18f * across * across);
        // gloss: a soft diagonal reflection of the room on the plastic
        float g = MathF.Exp(-MathF.Pow((across * 0.6f + v - 0.35f) / 0.12f, 2));
        return c.Add(0.06f * g);
    }

    /// <summary>The marquee picture (flat): a night sky with stars, the slit sun on the horizon, a perspective grid below.</summary>
    static Rgba MarqueeArt(float x, float y, float mx0, float my0, float mw, float mh, float u)
    {
        float horizon = my0 + mh * 0.6f, sunR = mh * 0.44f, scx = mx0 + mw / 2;
        Rgba c;
        if (y < horizon)
        {
            float t = Math.Clamp((y - my0) / (horizon - my0), 0, 1);
            c = t < 0.6f ? Rgba.Lerp(Rgba.Hex(0x1c0b44), Rgba.Hex(0x8a1f78), t / 0.6f) : Rgba.Lerp(Rgba.Hex(0x8a1f78), Rgba.Hex(0xff8a3a), (t - 0.6f) / 0.4f);
            int cx = (int)MathF.Floor(x / (u * 0.02f)), cy = (int)MathF.Floor(y / (u * 0.02f));
            if (Rand(cx, cy, 91) > 0.93f && t < 0.55f)
            {
                float sx = (cx + 0.5f) * u * 0.02f, sy2 = (cy + 0.5f) * u * 0.02f;
                c = c.Over(new Rgba(1, 0.95f, 1, Cov(Circle(x, y, sx, sy2, u * 0.0022f)) * (0.5f + 0.5f * Rand(cx, cy, 92))));
            }
            float sc = Cov(Circle(x, y, scx, horizon, sunR));
            if (sc > 0)
            {
                float st = (y - (horizon - sunR)) / sunR;
                var sun = Rgba.Lerp(Rgba.Hex(0xfff06a), Rgba.Hex(0xff3d7a), st);
                float slit = 1;
                if (st > 0.45f)
                {
                    float period = sunR * 0.16f, ph = (horizon - y) / period;
                    slit = Smooth(0, 0.08f, (ph - MathF.Floor(ph)) - (0.18f + 0.5f * (st - 0.45f)));
                }
                c = c.Over(sun.WithA(sc * slit));
            }
            float glowD = MathF.Max(0, Circle(x, y, scx, horizon, sunR));
            c = c.Add(0.18f * MathF.Exp(-glowD / (sunR * 0.5f)) * (1 - t * 0.3f));
        }
        else
        {
            float gh = my0 + mh - horizon, t = Math.Max(0.02f, (y - horizon) / gh);
            c = Rgba.Lerp(Rgba.Hex(0x220838), Rgba.Hex(0x0e0420), Math.Min(1, t));
            float z = 0.35f / t, dzdy = 0.35f / (t * t * gh);
            float hpx = MathF.Abs(z - MathF.Round(z)) / dzdy;
            float hl = (1 - Smooth(0.35f, 1.3f, hpx)) * Smooth(2.5f, 6f, 1 / dzdy);
            float spacing = mw * 0.07f, xw = (x - scx) / (t * spacing);
            float vpx = MathF.Abs(xw - MathF.Round(xw)) * t * spacing;
            float vline = (1 - Smooth(0.35f, 1.3f, vpx)) * Smooth(2.5f, 8f, t * spacing);
            c = c.Over(new Rgba(1f, 0.32f, 0.85f, Math.Max(hl, vline) * Smooth(0.0f, 0.35f, t) * 0.85f));
            c = c.Add(0.12f * MathF.Exp(-t * 8));
        }
        return c;
    }

    /// <summary>A ball-top joystick standing on the panel: dust washer, shaft, ball. Returns its part box.</summary>
    static (string, float, float, float, float) Joystick(TvPainter p, Cab c, string name, (float X, float H, float B) at, float nh, float nb)
    {
        const float Washer = 0.07f, Shaft = 0.012f, Height = 0.13f, Ball = 0.048f;
        // the panel's normal is (0, nh, nb): the stick stands along it
        float tx = at.X, th = at.H + nh * Height, tb = at.B + nb * Height;
        float bx = c.Sx(at.X, at.H, at.B), by = c.Sy(at.H, at.B), sx = c.Sx(tx, th, tb), sy = c.Sy(th, tb);
        float kB = c.Scale(at.H, at.B), kT = c.Scale(th, tb), br = Ball * kT;
        // washer: a circle on the panel, as an ellipse in the view
        float ex = Washer * kB, ey = ex * MathF.Abs(DownFacing(c, at.H, at.B, nh, nb));
        float x0 = MathF.Min(bx - ex, sx - br) - 1, x1 = MathF.Max(bx + ex, sx + br) + 1, y0 = sy - br - 1, y1 = by + ey + 1;
        // soft shadow under the ball on the panel
        p.Fill(bx - ex * 1.6f, by - ey * 1.6f, bx + ex * 1.6f, by + ey * 2.2f, (x, y) =>
        {
            float dx = (x - bx) / (ex * 1.3f), dy = (y - by - ey * 0.4f) / (ey * 1.4f);
            return new Rgba(0, 0, 0, 0.45f * MathF.Exp(-(dx * dx + dy * dy) * 2));
        });
        p.Fill(bx - ex - 1, by - ey - 1, bx + ex + 1, by + ey + 1, (x, y) =>
        {
            float dx = (x - bx) / ex, dy = (y - by) / ey, r = MathF.Sqrt(dx * dx + dy * dy);
            float cov = Cov((r - 1) * MathF.Min(ex, ey));
            if (cov <= 0) return Rgba.Clear;
            var col = Rgba.Hex(0x111114).Add(0.08f * (1 - r) - 0.05f * dy + 0.12f * Cov((MathF.Abs(r - 0.82f) - 0.05f) * ex) * (0.5f - 0.5f * dy));
            return col.WithA(cov);
        });
        // shaft: a chrome rod, a little narrower at the far end
        float sw0 = Shaft * kB, sw1 = Shaft * kT;
        p.Fill(MathF.Min(bx, sx) - sw0 - 1, sy - 1, MathF.Max(bx, sx) + sw0 + 1, by + 1, (x, y) =>
        {
            float t = Math.Clamp((y - sy) / MathF.Max(1, by - sy), 0, 1), cxl = sx + (bx - sx) * t, w = sw1 + (sw0 - sw1) * t;
            float across = (x - cxl) / w;
            float cov = Cov((MathF.Abs(x - cxl) - w)) * Cov(sy - y) * Cov(y - by);
            if (cov <= 0) return Rgba.Clear;
            float b = 0.35f + 0.55f * MathF.Exp(-MathF.Pow((across + 0.35f) / 0.3f, 2)) - 0.2f * across;
            return new Rgba(b * 0.95f, b * 0.96f, b, cov);
        });
        // ball top: a glossy red sphere, lit from the top left, with the room's light in its highlight
        p.Fill(sx - br - 1, sy - br - 1, sx + br + 1, sy + br + 1, (x, y) =>
        {
            float dx = (x - sx) / br, dy = (y - sy) / br, r2 = dx * dx + dy * dy;
            float cov = Cov((MathF.Sqrt(r2) - 1) * br);
            if (cov <= 0) return Rgba.Clear;
            float nz = MathF.Sqrt(MathF.Max(0, 1 - r2));
            float diff = Math.Clamp(-dx * 0.42f - dy * 0.6f + nz * 0.68f, 0, 1);
            float spec = MathF.Pow(Math.Clamp(-dx * 0.3f - dy * 0.5f + nz * 0.81f, 0, 1), 40);
            var col = Rgba.Hex(0xd8202e).Mul(0.25f + 0.85f * diff).Add(0.75f * spec + 0.06f * Smooth(0.75f, 1f, MathF.Sqrt(r2)) * Math.Max(0, dy));
            return col.WithA(cov);
        });
        return (name, x0, y0, x1, y1);
    }

    /// <summary>How much a circle on the panel is squashed vertically in the view (the panel seen from above at a slant).</summary>
    static float DownFacing(Cab c, float h, float b, float nh, float nb)
    {
        // cosine between the panel's normal and the direction to the eye
        float vh = c.Eh - h, vb = c.Eb - b, vl = MathF.Sqrt(vh * vh + vb * vb);
        return (nh * vh + nb * vb) / vl;
    }

    /// <summary>A round push button set in the panel: a black bezel ring and a convex coloured cap. Returns its part box.</summary>
    static (string, float, float, float, float) Button(TvPainter p, Cab c, string name, (float X, float H, float B) at, float r, float nh, float nb, Rgba color)
    {
        float cx = c.Sx(at.X, at.H, at.B), cy = c.Sy(at.H, at.B), sc = c.Scale(at.H, at.B);
        float ex = r * 1.25f * sc, ey = ex * MathF.Abs(DownFacing(c, at.H, at.B, nh, nb));
        float lift = 0.011f; // the cap stands above the ring
        float capY = cy - lift * sc * 0.98f;
        float x0 = cx - ex - 1, x1 = cx + ex + 1, y0 = capY - ey - 1, y1 = cy + ey + 1;
        p.Fill(x0 - 2, y0 - 2, x1 + 2, y1 + ey * 0.8f, (x, y) =>
        {
            // shadow, ring (in the panel's plane), the cap's side and its top
            float dx = (x - cx) / ex, dy = (y - cy) / ey, r0 = MathF.Sqrt(dx * dx + dy * dy);
            var col = new Rgba(0, 0, 0, 0.35f * MathF.Exp(-(dx * dx + (dy - 0.5f) * (dy - 0.5f)) * 1.6f) * Smooth(1.4f, 0.9f, r0));
            float ringCov = Cov((r0 - 1) * MathF.Min(ex, ey));
            if (ringCov > 0)
                col = col.Over(Rgba.Hex(0x0d0d10).Add(0.1f * Cov((MathF.Abs(r0 - 0.9f) - 0.04f) * ex) * (0.6f - 0.4f * dy)).WithA(ringCov));
            float cex = ex * 0.78f, cey = ey * 0.78f;
            // the cap's side: a short cylinder from the ring up to the top
            float t = Math.Clamp((cy - y) / MathF.Max(0.5f, cy - capY), 0, 1);
            float sy = cy + (capY - cy) * t;
            float sdx = (x - cx) / cex, sdy = (y - sy) / cey;
            float sideCov = y <= cy + cey && y >= capY ? Cov((MathF.Abs(sdx) - 1) * cex) * Cov(y - cy - cey * MathF.Sqrt(MathF.Max(0, 1 - sdx * sdx))) : 0;
            if (sideCov > 0) col = col.Over(color.Mul(0.55f - 0.2f * sdx).WithA(sideCov));
            float tdx = (x - cx) / cex, tdy = (y - capY) / cey, tr2 = tdx * tdx + tdy * tdy;
            float topCov = Cov((MathF.Sqrt(tr2) - 1) * MathF.Min(cex, cey));
            if (topCov > 0)
            {
                // convex: a dome lit from the top left, a small sharp highlight and a soft one
                float nz = MathF.Sqrt(MathF.Max(0, 1 - tr2));
                float diff = 0.62f + 0.38f * Math.Clamp(-tdx * 0.45f - tdy * 0.5f + nz * 0.74f, 0, 1);
                float spec = MathF.Pow(Math.Clamp(-tdx * 0.35f - tdy * 0.55f + nz * 0.76f, 0, 1), 30);
                col = col.Over(color.Mul(diff * (1 - 0.12f * Smooth(0.7f, 1f, MathF.Sqrt(tr2)))).Add(0.55f * spec).WithA(topCov));
            }
            return col;
        });
        return (name, x0, y0, x1, y1);
    }

    /// <summary>The coin door on the kick panel: a steel door, two coin mechanisms with lit price buttons and their slots.</summary>
    static void PaintCoinDoor(TvPainter p, Cab c, Poly door, float hw, float hTop, float hBot, float b, float u)
    {
        PartIn(p, "coin door", "cabinet", door.X0, door.Y0, door.X1, door.Y1);
        FillPoly(p, door, (x, y, cov) =>
        {
            var (X, h, _) = c.Hit(x, y, 0, 0, 1, b);
            float k = c.Scale(h, b);
            float edge = MathF.Min(MathF.Min(X + hw, hw - X), MathF.Min(hTop - h, h - hBot));
            float bb = 0.42f * Brushed(x, y, u * 0.6f, 101) * (0.9f + 0.1f * Smooth(hBot, hTop, h));
            var col = new Rgba(bb * 0.95f, bb * 0.97f, bb, 1);
            col = col.Mul(0.6f + 0.4f * Smooth(0.005f, 0.03f, edge)); // the door's rolled edge
            // two coin mechanisms side by side
            foreach (float mx in new[] { -hw * 0.5f, hw * 0.5f })
            {
                float mdx = MathF.Abs(X - mx), my = hTop - 0.08f;
                float plate = MathF.Max(mdx - 0.11f, MathF.Abs(h - (my - 0.14f)) - 0.14f);
                if (plate < 0.01f)
                {
                    var pc = Rgba.Hex(0x1c1c20).Add(0.06f * Smooth(-0.02f, 0f, plate));
                    col = Rgba.Lerp(col, pc, Cov(plate * k));
                    // the lit price button with its slot under it
                    float btn = MathF.Max(mdx - 0.05f, MathF.Abs(h - (my - 0.06f)) - 0.035f);
                    float glow = MathF.Exp(-MathF.Max(0, btn) * 40);
                    col = col.Over(new Rgba(1f, 0.15f, 0.1f, 0.35f * glow));
                    col = col.Over(new Rgba(1f, 0.3f + 0.3f * Smooth(0.03f, -0.03f, h - (my - 0.06f)), 0.2f, Cov(btn * k)));
                    float slot = MathF.Max(MathF.Abs(X - mx) - 0.008f, MathF.Abs(h - (my - 0.19f)) - 0.045f);
                    col = col.Over(new Rgba(0, 0, 0, Cov(slot * k)));
                }
            }
            return col.WithA(cov);
        });
    }
}
