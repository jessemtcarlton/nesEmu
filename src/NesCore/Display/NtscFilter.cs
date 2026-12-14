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
    public float Sharpness = 0.6f;
    public bool UseParallel = true;

    sealed class Scratch
    {
        public readonly float[] S = new float[Samples + 2 * Pad + 1], C = new float[Samples + 2 * Pad + 1], Q = new float[Samples + 2 * Pad + 1];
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
        if (UseParallel)
            Parallel.For(0, ch, () => new Scratch(), (row, _, sc) => { Line(idx, colorPhase, top + row, left, cw, ow, sh, dst, row * ow, swapRb, sc); return sc; }, _ => { });
        else
        {
            var sc = new Scratch();
            for (int row = 0; row < ch; row++) Line(idx, colorPhase, top + row, left, cw, ow, sh, dst, row * ow, swapRb, sc);
        }
    }

    static void Line(ushort[] idx, int colorPhase, int y, int left, int cw, int ow, float sharp, uint[] dst, int dOff, bool swapRb, Scratch sc)
    {
        float[] ps = sc.S, pc = sc.C, pq = sc.Q;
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
                cs += v; cc += v * Cos12[p + s]; cq += v * Sin12[p + s];
                k++;
                ps[k] = cs; pc[k] = cc; pq[k] = cq;
            }
            if (++ph == 3) ph = 0;
        }
        for (int e = 1; e <= Pad; e++) { ps[k + e] = cs; pc[k + e] = cc; pq[k + e] = cq; }

        float m00 = _m00, m01 = _m01, m10 = _m10, m11 = _m11;
        var gam = Gamma;
        for (int j = 0; j < ow; j++)
        {
            int n = left * 4 + (int)((long)(2 * j + 1) * cw * 4 / (2L * ow)) + Pad; // prefix-array index of the window centre
            float s12 = ps[n + 6] - ps[n - 6], s4 = ps[n + 2] - ps[n - 2];
            float y12 = s12 * (1f / 12f), y4 = s4 * 0.25f;
            float i0 = (pc[n + 6] - pc[n - 6]) * (1f / 6f), q0 = (pq[n + 6] - pq[n - 6]) * (1f / 6f);
            // Sharper luma: the 4-sample mean minus the carrier estimated from the (blurrier) chroma. Exact on flat areas;
            // on edges the estimate is wrong, and the leftover is the dot-crawl fringe.
            int cp = (P0 + n - Pad) % 12;
            float Y = y12 + sharp * (y4 - (i0 * BoxCos4[cp] + q0 * BoxSin4[cp]) - y12);
            float I = m00 * i0 + m01 * q0, Q = m10 * i0 + m11 * q0;
            float r = Y + 0.956f * I + 0.621f * Q;
            float g = Y - 0.272f * I - 0.647f * Q;
            float bl = Y - 1.106f * I + 1.703f * Q;
            uint R = gam[Math.Clamp((int)(r * 255f + 128.5f), 0, 1023)];
            uint G = gam[Math.Clamp((int)(g * 255f + 128.5f), 0, 1023)];
            uint B = gam[Math.Clamp((int)(bl * 255f + 128.5f), 0, 1023)];
            dst[dOff + j] = swapRb ? 0xFF000000u | (B << 16) | (G << 8) | R : 0xFF000000u | (R << 16) | (G << 8) | B;
        }
    }
}
