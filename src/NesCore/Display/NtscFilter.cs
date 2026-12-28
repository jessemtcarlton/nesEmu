namespace NesCore.Display;

/// <summary>
/// NTSC composite signal simulation. For every scanline the PPU's 2C02 output waveform is synthesised from the
/// 9-bit color index (emphasis, level, hue) at the master-clock rate (4 samples per NES pixel, 12 per color-carrier
/// cycle), then decoded the way a TV does: a one-carrier-cycle box filter gives luma (plus a little sharpening that lets
/// the carrier leak, which is what produces the dot crawl), and synchronous demodulation against the carrier with the same
/// box filter gives I/Q. Box sums come from prefix sums so decoding costs O(1) per output pixel.
/// Output is ~7/3 wide (597 px for 256), i.e. 1.714 master clocks per output pixel.
/// The carrier phase advances 8 clocks per scanline (341 dots * 4 mod 12) and 8 or 4 per frame (odd-frame dot skip),
/// which makes the artifacts crawl; <see cref="Ppu.ColorPhase"/> supplies the frame term.
/// </summary>
public sealed class NtscFilter
{
    const int Samples = Ppu.Width * 4, Pad = 12;

    // Waveform voltages (nesdev wiki "NTSC video"): low/high level per luma row.
    static readonly float[] Low = { 0.350f, 0.518f, 0.962f, 1.550f };
    static readonly float[] High = { 1.090f, 1.500f, 1.960f, 1.960f };
    const float Black = 0.350f, White = 1.960f;

    /// <summary>[(colorIndex*3 + pixelPhase)*4 + sample] normalized signal (0 = black, 1 = white).</summary>
    static readonly float[] Sig = new float[512 * 12];
    static readonly float[] Cos12 = new float[12], Sin12 = new float[12];
    /// <summary>Mean of the carrier cos/sin over the 4 samples [p-2, p+2).</summary>
    static readonly float[] BoxCos4 = new float[12], BoxSin4 = new float[12];

    // Calibrated against the 64-entry RGB palette (see NesTest ntsccal).
    static float _m00 = 1, _m01 = 0, _m10 = 0, _m11 = 1;
    static readonly byte[] Gamma = new byte[1024];

    static NtscFilter()
    {
        for (int p = 0; p < 12; p++) { Cos12[p] = (float)Math.Cos(2 * Math.PI * p / 12); Sin12[p] = (float)Math.Sin(2 * Math.PI * p / 12); }
        for (int p = 0; p < 12; p++)
            for (int d = -2; d < 2; d++) { BoxCos4[p] += Cos12[(p + d + 12) % 12] * 0.25f; BoxSin4[p] += Sin12[(p + d + 12) % 12] * 0.25f; }
        for (int ci = 0; ci < 512; ci++)
        {
            int color = ci & 15, level = (ci >> 4) & 3, emph = ci >> 6;
            for (int ph = 0; ph < 3; ph++)
                for (int s = 0; s < 4; s++)
                {
                    int p = ph * 4 + s;
                    float v;
                    if (color >= 14) v = Black;
                    else
                    {
                        bool hi = color == 0 || (color < 13 && (color + p) % 12 < 6);
                        v = hi ? High[level] : Low[level];
                    }
                    bool att = ((emph & 1) != 0 && (12 + p) % 12 < 6)       // red   -> phase of hue $C... see InColor
                            || ((emph & 2) != 0 && (4 + p) % 12 < 6)
                            || ((emph & 4) != 0 && (8 + p) % 12 < 6);
                    if (att && color < 14) v *= 0.746f;
                    Sig[(ci * 3 + ph) * 4 + s] = (v - Black) / (White - Black);
                }
        }
        SetCalibration(119f, 0.755f, false, 1.19f);
    }

    // Filled in by calibration.
    public static float RotationDeg = 0f, Saturation = 1f;
    public static bool Mirror;
    public static float GammaValue = 1f;

    public static void SetCalibration(float rotDeg, float sat, bool mirror, float gamma)
    {
        RotationDeg = rotDeg; Saturation = sat; Mirror = mirror; GammaValue = gamma;
        double a = rotDeg * Math.PI / 180, c = Math.Cos(a) * sat, s = Math.Sin(a) * sat;
        double q = mirror ? -1 : 1;
        // (I,Q) = sat * R(a) * (I', q*Q')
        _m00 = (float)c; _m01 = (float)(-s * q); _m10 = (float)s; _m11 = (float)(c * q);
        for (int i = 0; i < Gamma.Length; i++)
        {
            double v = (i - 128) / 255.0 * 1.0; // covers -0.125 .. 3.88 (clamped): index = value*255+128
            double x = Math.Clamp(v, 0, 1);
            Gamma[i] = (byte)Math.Round(Math.Pow(x, gamma) * 255);
        }
    }

    /// <summary>Decodes a flat (constant) color index; used for calibration and tests. Returns luma 0..1 and raw I', Q'.</summary>
    public static (float y, float i, float q) FlatDecode(int ci)
    {
        float y = 0, i = 0, q = 0;
        for (int p = 0; p < 12; p++)
        {
            float v = Sig[(ci * 3 + p / 4) * 4 + p % 4];
            y += v; i += v * Cos12[p]; q += v * Sin12[p];
        }
        return (y / 12, i / 6, q / 6);
    }

    public static int OutputWidth(int croppedWidth) => (croppedWidth * 7 + 1) / 3;

    /// <summary>0 = box-only (blurry, no dot crawl) .. 1 = strong carrier leakage.</summary>
    /// <summary>
    /// How much of the half-cycle luma detail is let through (0 = luma fully notched at the carrier: soft, no carrier leak;
    /// 1 = maximum detail and carrier leak). A TV's luma notch sits around 0.5: fine detail survives, edges get mild fringes.
    /// </summary>
    public float Sharpness = 0.5f;
    /// <summary>
    /// Average the two carrier phases a frame alternates between (the odd-frame dot skip shifts the carrier by 4 master
    /// clocks, ColorPhase 0 / 8). On a CRT at 60 Hz the eye integrates the two, so the jagged dot crawl largely cancels and
    /// what remains is the soft color fringing people remember. Off = one field as a camera with a fast shutter would see it.
    /// </summary>
    public bool MergeFields = true;
    public bool UseParallel = true;
    /// <summary>The TV's tint knob, degrees (0 = the calibrated decode).</summary>
    public float HueDegrees;
    /// <summary>The TV's colour knob (1 = the calibrated decode).</summary>
    public float SaturationScale = 1;
    /// <summary>Noise added to the signal, as a fraction of black-to-white (the RF signal: <see cref="RgbSignal.RfNoise"/>; 0 = the clean cable).</summary>
    public float Noise;
    /// <summary>The frame being decoded (the noise's seed).</summary>
    public long Frame;

    /// <summary>The decode matrix from raw (I', Q') to (I, Q): the calibration, then the tint and colour knobs.</summary>
    readonly record struct Matrix(float M00, float M01, float M10, float M11);

    sealed class Scratch
    {
        public readonly float[] S = new float[Samples + 2 * Pad + 1], C = new float[Samples + 2 * Pad + 1], Q = new float[Samples + 2 * Pad + 1];
        // second-stage prefix sums of the one-cycle chroma box (box * box = triangle, ~2 carrier cycles wide)
        public readonly float[] C2 = new float[Samples + 2 * Pad + 1], Q2 = new float[Samples + 2 * Pad + 1];
        public float[] R = Array.Empty<float>(), G = Array.Empty<float>(), B = Array.Empty<float>();
    }

    /// <summary>
    /// Renders the cropped frame. idx is Ppu.IndexBuffer, colorPhase is Ppu.ColorPhase of that frame,
    /// dst receives OutputWidth(cw) x ch pixels as 0xFFRRGGBB (or 0xFFBBGGRR when swapRb).
    /// </summary>
    public void Render(ushort[] idx, int colorPhase, DisplayOptions o, uint[] dst, bool swapRb = false)
    {
        int cw = o.CroppedWidth, ch = o.CroppedHeight, ow = OutputWidth(cw);
        if (dst.Length < ow * ch) throw new ArgumentException("dst too small");
        int top = o.CropTop, left = o.CropLeft;
        float sh = Sharpness;
        bool merge = MergeFields;
        var mx = new Matrix(_m00, _m01, _m10, _m11);
        if (HueDegrees != 0 || SaturationScale != 1)
        {
            // the knobs turn and scale the decoded (I, Q): applied after the calibration (left out at their rest positions, so
            // the default picture is exactly the calibrated one)
            float a = HueDegrees * (MathF.PI / 180f), c = MathF.Cos(a) * SaturationScale, sn = MathF.Sin(a) * SaturationScale;
            mx = new Matrix(c * _m00 - sn * _m10, c * _m01 - sn * _m11, sn * _m00 + c * _m10, sn * _m01 + c * _m11);
        }
        float noise = Noise;
        long frame = Frame;
        if (UseParallel)
            Parallel.For(0, ch, () => new Scratch(), (row, _, sc) => { Line(idx, colorPhase, merge, top + row, left, cw, ow, sh, mx, noise, frame, dst, row * ow, swapRb, sc); return sc; }, _ => { });
        else
        {
            var sc = new Scratch();
            for (int row = 0; row < ch; row++) Line(idx, colorPhase, merge, top + row, left, cw, ow, sh, mx, noise, frame, dst, row * ow, swapRb, sc);
        }
    }

    static void Line(ushort[] idx, int colorPhase, bool merge, int y, int left, int cw, int ow, float sharp, Matrix mx, float noise, long frame, uint[] dst, int dOff, bool swapRb, Scratch sc)
    {
        if (sc.R.Length < ow) { sc.R = new float[ow]; sc.G = new float[ow]; sc.B = new float[ow]; }
        Array.Clear(sc.R, 0, ow); Array.Clear(sc.G, 0, ow); Array.Clear(sc.B, 0, ow);
        Decode(idx, colorPhase, y, left, cw, ow, sharp, mx, noise, frame, sc, merge ? 0.5f : 1f);
        if (merge) Decode(idx, colorPhase ^ 8, y, left, cw, ow, sharp, mx, noise, frame + 1, sc, 0.5f);
        var gam = Gamma;
        float[] rr = sc.R, gg = sc.G, bb = sc.B;
        for (int j = 0; j < ow; j++)
        {
            uint R = gam[Math.Clamp((int)(rr[j] * 255f + 128.5f), 0, 1023)];
            uint G = gam[Math.Clamp((int)(gg[j] * 255f + 128.5f), 0, 1023)];
            uint B = gam[Math.Clamp((int)(bb[j] * 255f + 128.5f), 0, 1023)];
            dst[dOff + j] = swapRb ? 0xFF000000u | (B << 16) | (G << 8) | R : 0xFF000000u | (R << 16) | (G << 8) | B;
        }
    }

    /// <summary>Synthesises one scanline at the given frame carrier phase and adds weight * decoded RGB into sc.R/G/B.</summary>
    static void Decode(ushort[] idx, int colorPhase, int y, int left, int cw, int ow, float sharp, Matrix mx, float noise, long frame, Scratch sc, float weight)
    {
        float[] ps = sc.S, pc = sc.C, pq = sc.Q, pc2 = sc.C2, pq2 = sc.Q2;
        int P0 = (y * 8 + colorPhase) % 12, ph0 = P0 / 4;
        float cs = 0, cc = 0, cq = 0;
        int k = Pad; // prefix index of the first real sample; ps[0..Pad] stay 0
        Array.Clear(ps, 0, Pad + 1); Array.Clear(pc, 0, Pad + 1); Array.Clear(pq, 0, Pad + 1);
        int row = y * Ppu.Width;
        int ph = ph0;
        for (int x = 0; x < Ppu.Width; x++)
        {
            int b = (idx[row + x] * 3 + ph) * 4;
            int p = ph * 4;
            for (int s = 0; s < 4; s++)
            {
                float v = Sig[b + s];
                if (noise > 0) v += noise * RgbSignal.Noise(x * 4 + s, y, frame);
                cs += v; cc += v * Cos12[p + s]; cq += v * Sin12[p + s];
                k++;
                ps[k] = cs; pc[k] = cc; pq[k] = cq;
            }
            if (++ph == 3) ph = 0;
        }
        int end = k + Pad;
        for (int e = 1; e <= Pad; e++) { ps[k + e] = cs; pc[k + e] = cc; pq[k + e] = cq; }
        // Second stage: prefix sums of the one-cycle box output, so a second box gives a triangle (2 cycles, ~0.6 MHz
        // chroma bandwidth, close to a TV's Q channel; the one-cycle box alone is ~2x wider and turns every luma edge
        // into a sharp rainbow).
        float a2 = 0, b2 = 0;
        pc2[0] = pq2[0] = 0;
        for (int n = 1; n <= end; n++)
        {
            int lo = Math.Max(n - 6, 0), hi = Math.Min(n + 6, end);
            a2 += pc[hi] - pc[lo]; b2 += pq[hi] - pq[lo];
            pc2[n] = a2; pq2[n] = b2;
        }

        float m00 = mx.M00, m01 = mx.M01, m10 = mx.M10, m11 = mx.M11;
        float[] rr = sc.R, gg = sc.G, bb = sc.B;
        for (int j = 0; j < ow; j++)
        {
            int n = left * 4 + (int)((long)(2 * j + 1) * cw * 4 / (2L * ow)) + Pad; // prefix-array index of the window centre
            float s12 = ps[n + 6] - ps[n - 6], s4 = ps[n + 2] - ps[n - 2];
            float y12 = s12 * (1f / 12f), y4 = s4 * 0.25f;
            float i0 = (pc2[n + 6] - pc2[n - 6]) * (1f / 72f), q0 = (pq2[n + 6] - pq2[n - 6]) * (1f / 72f);
            // Sharper luma: the 4-sample mean minus the carrier estimated from the (blurrier) chroma. Exact on flat areas;
            // on edges the estimate is off, and the leftover is the dot-crawl fringe.
            int cp = (P0 + n - Pad) % 12;
            float Y = y12 + sharp * (y4 - (i0 * BoxCos4[cp] + q0 * BoxSin4[cp]) - y12);
            float I = m00 * i0 + m01 * q0, Q = m10 * i0 + m11 * q0;
            rr[j] += weight * (Y + 0.956f * I + 0.621f * Q);
            gg[j] += weight * (Y - 0.272f * I - 0.647f * Q);
            bb[j] += weight * (Y - 1.106f * I + 1.703f * Q);
        }
    }
}
