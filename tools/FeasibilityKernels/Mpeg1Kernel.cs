using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Feasibility;

/// <summary>
/// The work of decoding MPEG-1 video at the CD-i Digital Video / Video CD size (352 x 240, 4:2:0, 330 macroblocks): per
/// coded 8x8 block a variable-length decode of (run, level) pairs, inverse quantisation with the intra matrix and
/// oddification, a separable 8x8 inverse DCT (rows of zeros skipped, as decoders do), then motion compensation with
/// half-pel averaging (forward for P, both directions averaged for B) and the colour conversion to RGB. The coefficient code
/// is an Exp-Golomb stand-in for the standard's VLC tables (similar work per symbol: count leading zeros, read the bits); the
/// bits per frame follow the Video CD rate (1.15 Mbit/s at 29.97 Hz, I-frames larger than P and B). This measures the cost
/// of the work, it is not a conforming decoder.
/// </summary>
public sealed class Mpeg1Kernel
{
    const int W = 352, H = 240, Mbw = W / 16, Mbh = H / 16;
    readonly byte[] _y = new byte[W * H], _cb = new byte[W * H / 4], _cr = new byte[W * H / 4];
    readonly byte[] _fy = new byte[W * H], _fcb = new byte[W * H / 4], _fcr = new byte[W * H / 4];
    readonly byte[] _by = new byte[W * H], _bcb = new byte[W * H / 4], _bcr = new byte[W * H / 4];
    readonly uint[] _rgb = new uint[W * H];
    readonly float[] _cos = new float[64];
    readonly int[] _zigzag = new int[64];
    readonly int[] _quant = new int[64];
    readonly short[] _coef = new short[64];
    readonly float[] _tmp = new float[64];
    readonly short[] _block = new short[64];
    readonly short[] _pred = new short[256];

    // the bitstream: big-endian bits
    byte[] _bits = [];
    int _pos;

    public Mpeg1Kernel()
    {
        for (int k = 0; k < 8; k++)
            for (int n = 0; n < 8; n++)
                _cos[k * 8 + n] = (float)((k == 0 ? Math.Sqrt(0.125) : 0.5) * Math.Cos((2 * n + 1) * k * Math.PI / 16));
        // a zig-zag order: diagonals, alternating direction
        int i = 0;
        for (int s = 0; s < 15; s++)
        {
            for (int t = 0; t <= s; t++)
            {
                int r = s % 2 == 0 ? s - t : t, c = s - r;
                if (r < 8 && c < 8) _zigzag[i++] = r * 8 + c;
            }
        }
        for (int q = 0; q < 64; q++) _quant[q] = 8 + (q / 8 + q % 8) * 3;
        var rng = new Random(9);
        rng.NextBytes(_fy); rng.NextBytes(_fcb); rng.NextBytes(_fcr); rng.NextBytes(_by); rng.NextBytes(_bcb); rng.NextBytes(_bcr);
    }

    // ---------------------------------------------------------------- bitstream generation (not timed)

    sealed class BitWriter
    {
        readonly List<byte> _b = [];
        int _acc, _n;
        public void Put(int bits, int value)
        {
            for (int i = bits - 1; i >= 0; i--)
            {
                _acc = _acc << 1 | ((value >> i) & 1);
                if (++_n == 8) { _b.Add((byte)_acc); _acc = 0; _n = 0; }
            }
        }
        public void Ue(int v)
        {
            int x = v + 1, len = 32 - BitOperations.LeadingZeroCount((uint)x);
            Put(len - 1, 0);
            Put(len, x);
        }
        public long Bits => _b.Count * 8L + _n;
        public byte[] Bytes() { var r = new List<byte>(_b); if (_n > 0) r.Add((byte)(_acc << (8 - _n))); r.AddRange(new byte[16]); return [.. r]; }
    }

    /// <summary>A frame's coefficients: for each of the 330 x 6 blocks a coded flag and (run, level) pairs ending in an
    /// end-of-block, sized to about <paramref name="bits"/> bits; <paramref name="codedShare"/> of the blocks coded.</summary>
    public static byte[] MakeFrame(long bits, double codedShare, int seed, bool intra)
    {
        var rng = new Random(seed);
        var w = new BitWriter();
        int blocks = Mbw * Mbh * 6;
        // pairs per coded block that fill the budget (a pair costs about 9 bits here)
        double perBlock = Math.Max(1, bits / (blocks * codedShare) / 9.0);
        for (int b = 0; b < blocks; b++)
        {
            bool coded = rng.NextDouble() < codedShare;
            w.Put(1, coded ? 1 : 0);
            if (!coded) continue;
            if (intra) w.Put(8, rng.Next(256));
            int pairs = Math.Min(40, (int)(perBlock * (0.5 + rng.NextDouble())));
            int pos = 0;
            for (int p = 0; p < pairs && pos < 63; p++)
            {
                int run = Math.Min(62 - pos, rng.NextDouble() < 0.6 ? 0 : rng.Next(1, 6));
                int level = rng.NextDouble() < 0.7 ? 1 : rng.Next(2, 20);
                w.Ue(run);
                w.Ue(level - 1);
                w.Put(1, rng.Next(2));
                pos += run + 1;
            }
            w.Ue(63);
        }
        return w.Bytes();
    }

    // ---------------------------------------------------------------- decoding (timed)

    int Bit() { int b = _bits[_pos >> 3] >> (7 - (_pos & 7)) & 1; _pos++; return b; }

    int Read(int n)
    {
        int v = 0;
        for (int i = 0; i < n; i++) v = v << 1 | Bit();
        return v;
    }

    int Ue()
    {
        // count leading zeros with a 32-bit window (what a VLC table lookup does in one step)
        int byteAt = _pos >> 3;
        uint window = (uint)(_bits[byteAt] << 24 | _bits[byteAt + 1] << 16 | _bits[byteAt + 2] << 8 | _bits[byteAt + 3]) << (_pos & 7);
        int zeros = BitOperations.LeadingZeroCount(window | 1);
        _pos += zeros;
        return Read(zeros + 1) - 1;
    }

    /// <summary>Decodes one frame: 'I', 'P' or 'B'.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Decode(byte[] stream, char type, int seed)
    {
        _bits = stream;
        _pos = 0;
        var rng = new Random(seed);
        for (int my = 0; my < Mbh; my++)
        {
            for (int mx = 0; mx < Mbw; mx++)
            {
                int mvx = rng.Next(-16, 17), mvy = rng.Next(-16, 17), bvx = rng.Next(-16, 17), bvy = rng.Next(-16, 17);
                for (int b = 0; b < 6; b++)
                {
                    bool chroma = b >= 4;
                    int bx = chroma ? mx * 8 : mx * 16 + (b & 1) * 8, by = chroma ? my * 8 : my * 16 + (b >> 1) * 8;
                    int stride = chroma ? W / 2 : W, height = chroma ? H / 2 : H;
                    byte[] dst = b < 4 ? _y : b == 4 ? _cb : _cr;
                    bool coded = Bit() != 0;
                    if (coded) DecodeBlock(type == 'I');
                    if (type == 'I')
                    {
                        for (int i = 0; i < 64; i++) dst[(by + i / 8) * stride + bx + i % 8] = Clamp(_block[i] + 128);
                        continue;
                    }
                    byte[] fwd = b < 4 ? _fy : b == 4 ? _fcb : _fcr, bwd = b < 4 ? _by : b == 4 ? _bcb : _bcr;
                    int vx = chroma ? mvx / 2 : mvx, vy = chroma ? mvy / 2 : mvy;
                    Predict(fwd, stride, height, bx, by, vx, vy, false);
                    if (type == 'B') Predict(bwd, stride, height, bx, by, chroma ? bvx / 2 : bvx, chroma ? bvy / 2 : bvy, true);
                    for (int i = 0; i < 64; i++)
                        dst[(by + i / 8) * stride + bx + i % 8] = Clamp(_pred[i] + (coded ? _block[i] : 0));
                }
            }
        }
        ColourConvert();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void DecodeBlock(bool intra)
    {
        Array.Clear(_coef);
        int pos = intra ? 0 : -1;
        if (intra) { _coef[0] = (short)(Read(8) * 8); pos = 0; }
        while (true)
        {
            int run = Ue();
            if (run == 63) break;
            int level = Ue() + 1;
            if (Bit() != 0) level = -level;
            pos += run + 1;
            if (pos > 63) break;
            int i = _zigzag[pos];
            // intra inverse quantisation with quantiser scale 8, then oddification (mismatch control)
            int v = level * 8 * _quant[i] >> 3;
            if ((v & 1) == 0) v -= Math.Sign(v);
            _coef[i] = (short)Math.Clamp(v, -2048, 2047);
        }
        Idct();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void Idct()
    {
        // rows: skip rows that are all zero (most rows of a typical block)
        for (int r = 0; r < 8; r++)
        {
            int o = r * 8;
            bool zero = true;
            for (int c = 0; c < 8; c++) if (_coef[o + c] != 0) { zero = false; break; }
            if (zero) { for (int n = 0; n < 8; n++) _tmp[o + n] = 0; continue; }
            for (int n = 0; n < 8; n++)
            {
                float s = 0;
                for (int k = 0; k < 8; k++) s += _coef[o + k] * _cos[k * 8 + n];
                _tmp[o + n] = s;
            }
        }
        for (int c = 0; c < 8; c++)
        {
            for (int n = 0; n < 8; n++)
            {
                float s = 0;
                for (int k = 0; k < 8; k++) s += _tmp[k * 8 + c] * _cos[k * 8 + n];
                _block[n * 8 + c] = (short)Math.Clamp((int)MathF.Round(s), -256, 255);
            }
        }
    }

    /// <summary>Half-pel prediction of an 8x8 block (motion vector in half pels); <paramref name="average"/> averages it with
    /// the prediction already there (B pictures).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void Predict(byte[] r, int stride, int height, int bx, int by, int mvx, int mvy, bool average)
    {
        int x0 = bx + (mvx >> 1), y0 = by + (mvy >> 1);
        bool hx = (mvx & 1) != 0, hy = (mvy & 1) != 0;
        x0 = Math.Clamp(x0, 0, stride - 9);
        y0 = Math.Clamp(y0, 0, height - 9);
        for (int y = 0; y < 8; y++)
        {
            int row = (y0 + y) * stride + x0;
            for (int x = 0; x < 8; x++)
            {
                int p = row + x, v;
                if (hx && hy) v = (r[p] + r[p + 1] + r[p + stride] + r[p + stride + 1] + 2) >> 2;
                else if (hx) v = (r[p] + r[p + 1] + 1) >> 1;
                else if (hy) v = (r[p] + r[p + stride] + 1) >> 1;
                else v = r[p];
                int i = y * 8 + x;
                _pred[i] = average ? (short)((_pred[i] + v + 1) >> 1) : (short)v;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void ColourConvert()
    {
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                int yy = (_y[y * W + x] - 16) * 298, cb = _cb[(y >> 1) * (W / 2) + (x >> 1)] - 128, cr = _cr[(y >> 1) * (W / 2) + (x >> 1)] - 128;
                int r = (yy + 409 * cr + 128) >> 8, g = (yy - 100 * cb - 208 * cr + 128) >> 8, b = (yy + 516 * cb + 128) >> 8;
                _rgb[y * W + x] = (uint)(Clamp(r) << 16 | Clamp(g) << 8 | Clamp(b));
            }
        }
    }

    static byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);

    // ---------------------------------------------------------------- the suite

    public sealed class Result
    {
        public required string Name { get; init; }
        public double Ms, MsMin, MsMax;
        public string Line() => string.Create(CultureInfo.InvariantCulture, $"{Name,-58} {Ms,8:F2} ms/frame ({MsMin:F2}-{MsMax:F2})");
    }

    /// <summary>I, P and B frames and the average over a 12-frame group (IBBPBBPBBPBB).</summary>
    public static List<Result> Run(int reps, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(log);
        var k = new Mpeg1Kernel();
        // bits per frame at 1.15 Mbit/s and 29.97 Hz average 38.4 kbit: here I 100 kbit, P 45, B 25 (an assumed split whose
        // group average, (100 + 3 x 45 + 8 x 25) / 12 = 36 kbit, matches the rate)
        var frames = new (char Type, byte[] Data, double Weight)[]
        {
            ('I', MakeFrame(100_000, 1.0, 1, true), 1), ('P', MakeFrame(45_000, 0.55, 2, false), 3), ('B', MakeFrame(25_000, 0.3, 3, false), 8),
        };
        var results = new List<Result>();
        double group = 0;
        foreach (var (type, data, weight) in frames)
        {
            k.Decode(data, type, 1);
            var list = new List<double>();
            for (int r = 0; r < reps; r++)
            {
                var sw = Stopwatch.StartNew();
                k.Decode(data, type, 1);
                list.Add(sw.Elapsed.TotalMilliseconds);
            }
            list.Sort();
            var res = new Result { Name = $"MPEG-1 352x240 {type}-frame", Ms = list[reps / 2], MsMin = list[0], MsMax = list[^1] };
            results.Add(res);
            log(res.Line());
            group += res.Ms * weight;
        }
        var avg = new Result { Name = "MPEG-1 352x240 average over IBBPBBPBBPBB", Ms = group / 12, MsMin = group / 12, MsMax = group / 12 };
        results.Add(avg);
        log(avg.Line());
        return results;
    }
}
