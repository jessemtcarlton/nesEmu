namespace NesCore.Display;

/// <summary>
/// The signal stage for every console without a signal of its own (all but the NES's palette-index composite, see
/// <see cref="NtscFilter"/>): the RGB picture encoded the way a console's video encoder does it, then decoded the way a TV does.
/// Each pixel's R'G'B' becomes Y'IQ (NTSC) or Y'UV (PAL, its V axis turned over on every other line); the chroma modulates the
/// colour subcarrier, sampled 4 times a cycle, at the phase the console's own timing gives each line and frame
/// (<see cref="SignalTiming"/>). Decoding:
/// <list type="bullet">
/// <item>S-Video: luma and chroma on their own wires. Luma is lightly softened; chroma is demodulated and low-passed (I over 2
/// carrier cycles, Q over 3; U and V over 2): colour bleeds, but luma detail never turns into colour.</item>
/// <item>Composite: one wire. Luma is the signal notched at the carrier (a one-cycle mean), sharpened back with the signal less
/// the chroma the decoder recovered, so the carrier left over at edges is the dot crawl; chroma is demodulated from the whole
/// signal, so fine luma detail near the carrier turns into rainbow fringes (crosstalk).</item>
/// <item>RF: composite with the aerial's noise, a softer luma (the sharpening at 40 %) and both chroma axes over 3 cycles.</item>
/// </list>
/// A flat colour comes back exactly in every mode. The output has one column per carrier sample (4 per cycle: about 683 for a
/// console line) and one row per console line; a picture with two rows per line (a 448 / 480-line interlaced frame) has each pair
/// of rows blended. Merged fields average the two carrier phases of consecutive frames, as a CRT viewer sees them. Every
/// renderer runs it on the CPU (<see cref="FrameFilter.RenderSignal"/>) and draws its picture through the screen stage.
/// </summary>
public sealed class RgbSignal
{
    const int Pad = 8;
    /// <summary>Most output columns of a line.</summary>
    public const int MaxWidth = 2048;
    /// <summary>Noise of the RF signal, as a fraction of black-to-white.</summary>
    public const float RfNoise = 0.05f;
    /// <summary>How much of the sharpness setting the RF signal keeps.</summary>
    public const float RfSharpness = 0.4f;
    /// <summary>The I / Q axes sit 33 degrees from U / V (NTSC).</summary>
    const double IqTurn = 33.0 / 360;

    public bool UseParallel = true;

    /// <summary>Output columns for a picture <paramref name="width"/> pixels wide at <paramref name="cyclesPerPixel"/> subcarrier
    /// cycles per pixel: 4 samples per cycle, rounded, between 1 and <see cref="MaxWidth"/>.</summary>
    public static int OutputWidth(int width, double cyclesPerPixel) =>
        (int)Math.Clamp(Math.Round(width * cyclesPerPixel * 4), 1, MaxWidth);

    /// <summary>What one decode is: the cable, the console's timing and the TV's knobs.</summary>
    public readonly record struct Settings(SignalMode Mode, SignalTiming Timing, long Frame, bool MergeFields, float HueDegrees, float Saturation, float Sharpness)
    {
        /// <summary>The signal of <paramref name="o"/> for <paramref name="timing"/>'s console at frame <paramref name="frame"/>.</summary>
        public static Settings From(DisplayOptions o, SignalTiming timing, long frame)
        {
            ArgumentNullException.ThrowIfNull(o);
            return new(o.Signal, timing, frame, o.NtscMergeFields, o.SignalHue, o.SignalSaturation / 100f, o.SignalSharpness / 100f);
        }
    }

    sealed class Scratch
    {
        public float[] Y = [], A = [], B = [];                          // per pixel: Y' and the two chroma axes (I/Q or V/U)
        public float[] S = [], PS = [], PA = [], PB = [];               // per sample: signal, prefix sums of it and its products
        public float[] R = [], G = [], Bl = [];
        public int[] Xs = [];                                           // per sample: the pixel it holds
        public void Ensure(int w, int n)
        {
            if (Y.Length < w) { Y = new float[w]; A = new float[w]; B = new float[w]; }
            int len = n + 2 * Pad + 1;
            if (S.Length < len) { S = new float[len]; PS = new float[len]; PA = new float[len]; PB = new float[len]; Xs = new int[len]; }
            if (R.Length < n) { R = new float[n]; G = new float[n]; Bl = new float[n]; }
        }
    }

    /// <summary>
    /// Encodes and decodes the <paramref name="w"/> x <paramref name="h"/> block at (<paramref name="x0"/>, <paramref name="y0"/>)
    /// of <paramref name="src"/> (0xAARRGGBB, rows of <paramref name="stride"/>) into <paramref name="dst"/>:
    /// <see cref="OutputWidth"/> columns by <paramref name="lines"/> rows (h, or h / 2 for two rows per line, up to four), 0xFFRRGGBB
    /// (0xFFBBGGRR with <paramref name="swapRb"/>). <paramref name="cyclesPerPixel"/>: subcarrier cycles per source pixel
    /// (<see cref="SignalTiming.ActiveCycles"/> over the picture's full width). <paramref name="firstLine"/>: the console line
    /// the block starts at (its carrier phase). Returns the output width.
    /// </summary>
    public int Render(uint[] src, int stride, int x0, int y0, int w, int h, int lines, double cyclesPerPixel, in Settings s,
        uint[] dst, bool swapRb = false, int firstLine = 0)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst);
        if (w <= 0 || h <= 0 || lines <= 0 || x0 < 0 || y0 < 0 || x0 + w > stride || (long)(y0 + h - 1) * stride + x0 + w > src.Length)
            throw new ArgumentException($"block {w}x{h} at {x0},{y0} is outside the source");
        int rpl = Math.Clamp(h / lines, 1, 4);
        lines = Math.Min(lines, h / rpl);
        int n = OutputWidth(w, cyclesPerPixel);
        if (dst.Length < n * lines) throw new ArgumentException("dst too small");
        if (s.Mode == SignalMode.Rgb) throw new ArgumentException("the RGB signal has nothing to decode");
        double spp = cyclesPerPixel * 4; // samples per pixel
        var set = s;
        void Line(int l, Scratch sc)
        {
            sc.Ensure(w, n);
            for (int i = 0; i < n + 2 * Pad + 1; i++)
            {
                int m = i - Pad;
                sc.Xs[i] = Math.Clamp((int)Math.Floor((m + 0.5) / spp), 0, w - 1);
            }
            Array.Clear(sc.R, 0, n); Array.Clear(sc.G, 0, n); Array.Clear(sc.Bl, 0, n);
            int line = firstLine + l;
            float weight = 1f / rpl;
            for (int j = 0; j < rpl; j++)
            {
                int row = (y0 + l * rpl + j) * stride + x0;
                ToYab(src, row, w, set.Timing.Pal, line, sc);
                double p0 = set.Timing.PhaseAt(set.Frame, line), p1 = set.Timing.PhaseAt(set.Frame + 1, line);
                if (set.MergeFields && Math.Abs(p0 - p1) > 1e-9)
                {
                    DecodeLine(set, n, line, set.Frame, p0, sc, weight * 0.5f);
                    DecodeLine(set, n, line, set.Frame + 1, p1, sc, weight * 0.5f);
                }
                else DecodeLine(set, n, line, set.Frame, p0, sc, weight);
            }
            int d = l * n;
            for (int x = 0; x < n; x++)
            {
                uint r = Q(sc.R[x]), g = Q(sc.G[x]), b = Q(sc.Bl[x]);
                dst[d + x] = swapRb ? 0xFF000000u | (b << 16) | (g << 8) | r : 0xFF000000u | (r << 16) | (g << 8) | b;
            }
        }
        if (UseParallel && lines > 8) Parallel.For(0, lines, () => new Scratch(), (l, _, sc) => { Line(l, sc); return sc; }, _ => { });
        else { var sc = new Scratch(); for (int l = 0; l < lines; l++) Line(l, sc); }
        return n;
    }

    static uint Q(float v) => (uint)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);

    /// <summary>One row's pixels as Y' and the chroma axes: NTSC (I, Q), PAL (V turned over on odd lines, U).</summary>
    static void ToYab(uint[] src, int row, int w, bool pal, int line, Scratch sc)
    {
        float vs = (line & 1) != 0 ? -1f : 1f;
        for (int x = 0; x < w; x++)
        {
            uint c = src[row + x];
            float r = ((c >> 16) & 0xFF) / 255f, g = ((c >> 8) & 0xFF) / 255f, b = (c & 0xFF) / 255f;
            float y = 0.299f * r + 0.587f * g + 0.114f * b;
            sc.Y[x] = y;
            if (pal) { sc.A[x] = vs * 0.877f * (r - y); sc.B[x] = 0.492f * (b - y); }
            else { sc.A[x] = 0.596f * r - 0.274f * g - 0.322f * b; sc.B[x] = 0.211f * r - 0.523f * g + 0.312f * b; }
        }
    }

    /// <summary>The carrier's cos / sin at sample <paramref name="m"/> of a line whose phase starts at (c0, s0): a quarter cycle a sample.</summary>
    static (float C, float S) Carrier(int m, float c0, float s0) => (m & 3) switch
    {
        0 => (c0, s0),
        1 => (-s0, c0),
        2 => (-c0, -s0),
        _ => (s0, -c0),
    };

    /// <summary>A white-noise value in -1..1 for sample <paramref name="m"/> of a line and frame (the same hash as the shader's).</summary>
    public static float Noise(int m, int line, long frame)
    {
        uint h = (uint)m * 0x9E3779B1u ^ (uint)line * 0x85EBCA77u ^ (uint)frame * 0xC2B2AE3Du;
        h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
        return (h & 0xFFFF) / 32767.5f - 1f;
    }

    /// <summary>Encodes the line at carrier phase <paramref name="phase"/> (cycles) and adds weight * its decoded R'G'B'.</summary>
    static void DecodeLine(in Settings s, int n, int line, long frame, double phase, Scratch sc, float weight)
    {
        bool pal = s.Timing.Pal, svideo = s.Mode == SignalMode.SVideo, rf = s.Mode == SignalMode.Rf;
        double a0 = 2 * Math.PI * (phase + (pal ? 0 : IqTurn));
        float c0 = (float)Math.Cos(a0), s0 = (float)Math.Sin(a0);
        int len = n + 2 * Pad;
        float[] sig = sc.S, ps = sc.PS, pa = sc.PA, pb = sc.PB;
        float cs = 0, ca = 0, cb = 0;
        ps[0] = pa[0] = pb[0] = 0;
        for (int i = 0; i < len; i++)
        {
            int m = i - Pad, x = sc.Xs[i];
            var (cc, ss) = Carrier(m, c0, s0);
            float chroma = sc.A[x] * cc + sc.B[x] * ss;
            float y = sc.Y[x];
            float v = svideo ? chroma : y + chroma;
            if (rf) v += RfNoise * Noise(m, line, frame);
            sig[i] = svideo ? y : v;
            cs += sig[i]; ca += 2 * v * cc; cb += 2 * v * ss;
            ps[i + 1] = cs; pa[i + 1] = ca; pb[i + 1] = cb;
        }
        // chroma low-pass: whole carrier cycles, so a flat luma demodulates to nothing (I 2 cycles, Q 3; PAL U and V 2; RF 3)
        int ha = rf ? 6 : 4, hb = rf || !pal ? 6 : 4;
        float ka = 1f / (2 * ha), kb = 1f / (2 * hb);
        float hue = s.HueDegrees * (MathF.PI / 180f), hc = MathF.Cos(hue) * s.Saturation, hs = MathF.Sin(hue) * s.Saturation;
        float sharp = Math.Clamp(s.Sharpness, 0, 1) * (rf ? RfSharpness : 1f);
        float vs = (line & 1) != 0 ? -1f : 1f;
        float[] rr = sc.R, gg = sc.G, bb = sc.Bl;
        for (int x = 0; x < n; x++)
        {
            int i = x + Pad; // sample x's index; prefix sum P[k] is the sum of samples below index k
            float A = (pa[i + ha] - pa[i - ha]) * ka, B = (pb[i + hb] - pb[i - hb]) * kb;
            float Y;
            if (svideo)
            {
                float soft = 0.25f * sig[i - 1] + 0.5f * sig[i] + 0.25f * sig[i + 1];
                Y = soft + sharp * (sig[i] - soft);
            }
            else
            {
                var (cc, ss) = Carrier(x, c0, s0);
                float wide = (ps[i + 2] - ps[i - 2]) * 0.25f;            // one carrier cycle: the notch
                float fine = sig[i] - (A * cc + B * ss);                  // the signal less the chroma recovered
                Y = wide + sharp * (fine - wide);
            }
            if (pal) A *= vs;                                             // V the right way up again
            float a = hc * A - hs * B, b = hs * A + hc * B;               // the tint and colour knobs
            float R, G, Bc;
            if (pal)
            {
                float V = a, U = b;
                R = Y + 1.140f * V; G = Y - 0.395f * U - 0.581f * V; Bc = Y + 2.032f * U;
            }
            else
            {
                R = Y + 0.956f * a + 0.621f * b; G = Y - 0.272f * a - 0.647f * b; Bc = Y - 1.106f * a + 1.703f * b;
            }
            rr[x] += weight * R; gg[x] += weight * G; bb[x] += weight * Bc;
        }
    }
}
