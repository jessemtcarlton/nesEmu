namespace Ps1Core;

/// <summary>
/// The Geometry Transformation Engine (coprocessor 2): 32 data and 32 control registers and the 22 commands, with the
/// FLAG register's overflow and saturation rules (MAC1-3 checked against 44 bits after every addition, MAC0 against 32,
/// IR1-3 / IR0 / the colour FIFO / SZ3 / OTZ / SX2 / SY2 saturated), the screen XY and Z FIFOs, IRGB / ORGB and the leading
/// zero counter, and the perspective division done the hardware's way (unsigned Newton-Raphson with its table).
/// <para>Source: psx-spx "Geometry Transformation Engine (GTE)". The registers are stored as they read back (16-bit fields
/// sign- or zero-extended on write).</para>
/// </summary>
public sealed partial class Gte
{
    /// <summary>The data registers (cop2r0-31).</summary>
    public readonly uint[] D = new uint[32];
    /// <summary>The control registers (cop2r32-63).</summary>
    public readonly uint[] C = new uint[32];

    // the command being run: its shift (sf*12) and IR lower limit (lm)
    int _sh;
    bool _lm;
    uint _flag;

    static readonly byte[] UnrTable = BuildUnr();

    static byte[] BuildUnr()
    {
        var t = new byte[0x101];
        for (int i = 0; i < t.Length; i++) t[i] = (byte)Math.Max(0, (0x40000 / (i + 0x100) + 1) / 2 - 0x101);
        return t;
    }

    /// <summary>Clears every register.</summary>
    public void Reset()
    {
        Array.Clear(D);
        Array.Clear(C);
    }

    // ------------------------------------------------------------------ register access

    /// <summary>MFC2 / SWC2: data register <paramref name="r"/>.</summary>
    public uint ReadData(int r)
    {
        switch (r)
        {
            case 15: return D[14];
            case 28:
            case 29:
                return (uint)(Sat5((int)D[9] >> 7) | Sat5((int)D[10] >> 7) << 5 | Sat5((int)D[11] >> 7) << 10);
            case 31:
                {
                    int v = (int)D[30];
                    return (uint)(v >= 0 ? global::System.Numerics.BitOperations.LeadingZeroCount((uint)v) : global::System.Numerics.BitOperations.LeadingZeroCount(~(uint)v));
                }
            default: return D[r];
        }
    }

    static int Sat5(int v) => v < 0 ? 0 : v > 0x1F ? 0x1F : v;

    /// <summary>MTC2 / LWC2: data register <paramref name="r"/>.</summary>
    public void WriteData(int r, uint v)
    {
        switch (r)
        {
            case 1: case 3: case 5: case 8: case 9: case 10: case 11:
                D[r] = (uint)(short)v; break;
            case 7: case 16: case 17: case 18: case 19:
                D[r] = v & 0xFFFF; break;
            case 15: // SXYP: pushes the XY FIFO
                D[12] = D[13]; D[13] = D[14]; D[14] = v; break;
            case 28: // IRGB
                D[9] = (v & 0x1F) << 7; D[10] = ((v >> 5) & 0x1F) << 7; D[11] = ((v >> 10) & 0x1F) << 7; break;
            case 29: case 31: break; // read only
            default: D[r] = v; break;
        }
    }

    /// <summary>CFC2: control register <paramref name="r"/>.</summary>
    public uint ReadControl(int r) => r == 31 ? C[31] : C[r];

    /// <summary>CTC2: control register <paramref name="r"/>.</summary>
    public void WriteControl(int r, uint v)
    {
        switch (r)
        {
            case 4: case 12: case 20: case 26: case 27: case 29: case 30:
                C[r] = (uint)(short)v; break; // H (26) also reads back sign-extended (psx-spx); the division takes it unsigned
            case 31:
                v &= 0x7FFFF000;
                if ((v & 0x7F87E000) != 0) v |= 0x80000000;
                C[31] = v; break;
            default: C[r] = v; break;
        }
    }

    // ------------------------------------------------------------------ field helpers

    short Vx(int n) => (short)D[n * 2];
    short Vy(int n) => (short)(D[n * 2] >> 16);
    short Vz(int n) => (short)D[n * 2 + 1];
    int Ir0 => (int)D[8];
    int Ir1 => (int)D[9];
    int Ir2 => (int)D[10];
    int Ir3 => (int)D[11];

    /// <summary>A matrix element: matrix 0 rotation, 1 light, 2 light colour; row and column 0-2.</summary>
    short M(int m, int row, int col)
    {
        int i = row * 3 + col;
        uint w = C[m * 8 + (i >> 1)];
        return (short)((i & 1) == 0 ? w : w >> 16);
    }

    int Cr(int i) => (int)C[i];

    // ------------------------------------------------------------------ overflow and saturation

    /// <summary>Checks a MAC1-3 intermediate against 44 bits (FLAG 30-25) and wraps it to 44 bits.</summary>
    long A(int i, long v)
    {
        if (v > 0x7FFFFFFFFFFL) _flag |= 1u << (31 - i);
        else if (v < -0x80000000000L) _flag |= 1u << (28 - i);
        return (v << 20) >> 20;
    }

    /// <summary>Checks a MAC0 value against 32 bits (FLAG 16 / 15).</summary>
    long F(long v)
    {
        if (v > 0x7FFFFFFFL) _flag |= 1u << 16;
        else if (v < -0x80000000L) _flag |= 1u << 15;
        return v;
    }

    /// <summary>IR1-3 from a MAC value, saturated to -8000h / 0 (lm) .. 7FFFh (FLAG 24-22).</summary>
    int Lim(int i, long v, bool lm)
    {
        long lo = lm ? 0 : -0x8000;
        if (v < lo) { _flag |= 1u << (25 - i); return (int)lo; }
        if (v > 0x7FFF) { _flag |= 1u << (25 - i); return 0x7FFF; }
        return (int)v;
    }

    void SetMac(int i, long v) => D[24 + i] = (uint)(int)v;

    void SetIr(int i, long v, bool lm) => D[8 + i] = (uint)Lim(i, v, lm);

    /// <summary>MACn = value SAR sf, IRn = MACn saturated (the usual end of a step).</summary>
    void MacIr(long v1, long v2, long v3)
    {
        v1 = A(1, v1) >> _sh; v2 = A(2, v2) >> _sh; v3 = A(3, v3) >> _sh;
        SetMac(1, v1); SetMac(2, v2); SetMac(3, v3);
        SetIr(1, v1, _lm); SetIr(2, v2, _lm); SetIr(3, v3, _lm);
    }

    static int ColorSat(int v, ref uint flag, int bit)
    {
        if (v < 0) { flag |= 1u << bit; return 0; }
        if (v > 0xFF) { flag |= 1u << bit; return 0xFF; }
        return v;
    }

    /// <summary>Pushes MAC1-3 / 16 and the code byte of RGBC onto the colour FIFO.</summary>
    void PushColor()
    {
        int r = ColorSat((int)D[25] >> 4, ref _flag, 21);
        int g = ColorSat((int)D[26] >> 4, ref _flag, 20);
        int b = ColorSat((int)D[27] >> 4, ref _flag, 19);
        D[20] = D[21];
        D[21] = D[22];
        D[22] = (uint)(r | g << 8 | b << 16) | (D[6] & 0xFF000000);
    }

    void PushZ(long v)
    {
        if (v < 0) { _flag |= 1u << 18; v = 0; }
        else if (v > 0xFFFF) { _flag |= 1u << 18; v = 0xFFFF; }
        D[16] = D[17]; D[17] = D[18]; D[18] = D[19]; D[19] = (uint)v;
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Runs a GTE command (the COP2 instruction word) and returns its cycle count.</summary>
    public int Command(uint instr)
    {
        _sh = (instr & 0x80000) != 0 ? 12 : 0;
        _lm = (instr & 0x400) != 0;
        _flag = 0;
        int cycles;
        switch (instr & 0x3F)
        {
            case 0x01: Rtp(0, true); cycles = 15; break;
            case 0x30: Rtp(0, false); Rtp(1, false); Rtp(2, true); cycles = 23; break;
            case 0x06: Nclip(); cycles = 8; break;
            case 0x0C: Op(); cycles = 6; break;
            case 0x10: Dpcs(false); cycles = 8; break;
            case 0x11: Intpl(); cycles = 8; break;
            case 0x12: Mvmva(instr); cycles = 8; break;
            case 0x13: Ncd(0); cycles = 19; break;
            case 0x14: Cdp(); cycles = 13; break;
            case 0x16: Ncd(0); Ncd(1); Ncd(2); cycles = 44; break;
            case 0x1B: Ncc(0); cycles = 17; break;
            case 0x1C: Cc(); cycles = 11; break;
            case 0x1E: Nc(0); cycles = 14; break;
            case 0x20: Nc(0); Nc(1); Nc(2); cycles = 30; break;
            case 0x28: Sqr(); cycles = 5; break;
            case 0x29: Dcpl(); cycles = 8; break;
            case 0x2A: Dpcs(true); Dpcs(true); Dpcs(true); cycles = 17; break;
            case 0x2D: Avsz(3); cycles = 5; break;
            case 0x2E: Avsz(4); cycles = 6; break;
            case 0x3D: Gp(false); cycles = 5; break;
            case 0x3E: Gp(true); cycles = 5; break;
            case 0x3F: Ncc(0); Ncc(1); Ncc(2); cycles = 39; break;
            default: cycles = 2; break; // unused numbers: no result (unverified what the hardware changes)
        }
        if ((_flag & 0x7F87E000) != 0) _flag |= 0x80000000;
        C[31] = _flag;
        return cycles;
    }

    /// <summary>The perspective division H / SZ3 by the hardware's Newton-Raphson method (psx-spx, GTE Division Inaccuracy).</summary>
    uint Divide(uint h, uint sz3)
    {
        if (h < sz3 * 2)
        {
            int z = global::System.Numerics.BitOperations.LeadingZeroCount(sz3) - 16;
            ulong n = (ulong)h << z;
            uint d = sz3 << z;
            uint u = (uint)UnrTable[(d - 0x7FC0) >> 7] + 0x101;
            d = (0x2000080 - d * u) >> 8;
            d = (0x0000080 + d * u) >> 8;
            ulong q = (n * d + 0x8000) >> 16;
            return q > 0x1FFFF ? 0x1FFFF : (uint)q;
        }
        _flag |= 1u << 17;
        return 0x1FFFF;
    }

    /// <summary>RTPS for vector <paramref name="v"/>; <paramref name="last"/>: also the depth cue (IR0).</summary>
    void Rtp(int v, bool last)
    {
        long x = Vx(v), y = Vy(v), z = Vz(v);
        long m1 = A(1, A(1, A(1, (long)Cr(5) * 0x1000 + M(0, 0, 0) * x) + M(0, 0, 1) * y) + M(0, 0, 2) * z);
        long m2 = A(2, A(2, A(2, (long)Cr(6) * 0x1000 + M(0, 1, 0) * x) + M(0, 1, 1) * y) + M(0, 1, 2) * z);
        long m3 = A(3, A(3, A(3, (long)Cr(7) * 0x1000 + M(0, 2, 0) * x) + M(0, 2, 1) * y) + M(0, 2, 2) * z);
        long s1 = m1 >> _sh, s2 = m2 >> _sh, s3 = m3 >> _sh;
        SetMac(1, s1); SetMac(2, s2); SetMac(3, s3);
        SetIr(1, s1, _lm); SetIr(2, s2, _lm);
        // IR3's flag is checked as if lm were 0, against MAC3 SAR 12; the value follows lm (psx-spx)
        long f3 = m3 >> 12;
        if (f3 < -0x8000 || f3 > 0x7FFF) _flag |= 1u << 22;
        D[11] = (uint)(s3 < (_lm ? 0 : -0x8000) ? (_lm ? 0 : -0x8000) : s3 > 0x7FFF ? 0x7FFF : (int)s3);
        PushZ(m3 >> 12);
        uint n = Divide(C[26] & 0xFFFF, D[19]);
        long sx = F((long)n * Ir1 + Cr(24)) >> 16;
        long sy = F((long)n * Ir2 + Cr(25)) >> 16;
        D[24] = (uint)(int)((long)n * Ir2 + Cr(25));
        int ox = (int)(sx < -0x400 ? -0x400 : sx > 0x3FF ? 0x3FF : sx);
        int oy = (int)(sy < -0x400 ? -0x400 : sy > 0x3FF ? 0x3FF : sy);
        if (sx != ox) _flag |= 1u << 14;
        if (sy != oy) _flag |= 1u << 13;
        D[12] = D[13]; D[13] = D[14];
        D[14] = (uint)(ushort)ox | (uint)oy << 16;
        if (Pg != null) Pg.PushSxy(PreciseVertex(m1, m2, m3, sx, sy, ox, oy));
        if (last)
        {
            long mac0 = F((long)n * (short)C[27] + Cr(28));
            D[24] = (uint)(int)mac0;
            long ir0 = mac0 >> 12;
            if (ir0 < 0) { _flag |= 1u << 12; ir0 = 0; }
            else if (ir0 > 0x1000) { _flag |= 1u << 12; ir0 = 0x1000; }
            D[8] = (uint)ir0;
        }
    }

    void Nclip()
    {
        long x0 = (short)D[12], y0 = (short)(D[12] >> 16), x1 = (short)D[13], y1 = (short)(D[13] >> 16), x2 = (short)D[14], y2 = (short)(D[14] >> 16);
        D[24] = (uint)(int)F(x0 * y1 + x1 * y2 + x2 * y0 - x0 * y2 - x1 * y0 - x2 * y1);
    }

    void Avsz(int count)
    {
        long sum = count == 3 ? (long)D[17] + D[18] + D[19] : (long)D[16] + D[17] + D[18] + D[19];
        long mac0 = F((long)(short)C[count == 3 ? 29 : 30] * sum);
        D[24] = (uint)(int)mac0;
        long otz = mac0 >> 12;
        if (otz < 0) { _flag |= 1u << 18; otz = 0; }
        else if (otz > 0xFFFF) { _flag |= 1u << 18; otz = 0xFFFF; }
        D[7] = (uint)otz;
    }

    void Op()
    {
        long d1 = M(0, 0, 0), d2 = M(0, 1, 1), d3 = M(0, 2, 2);
        long i1 = Ir1, i2 = Ir2, i3 = Ir3;
        MacIr(i3 * d2 - i2 * d3, i1 * d3 - i3 * d1, i2 * d1 - i1 * d2);
    }

    void Sqr()
    {
        long i1 = Ir1, i2 = Ir2, i3 = Ir3;
        MacIr(i1 * i1, i2 * i2, i3 * i3);
    }

    /// <summary>MVMVA: matrix (rotation, light, colour or the garbage one) times a vector (V0-2 or IR) plus TR / BK / FC
    /// (bugged) / none.</summary>
    void Mvmva(uint instr)
    {
        int mx = (int)(instr >> 17) & 3, vx = (int)(instr >> 15) & 3, cv = (int)(instr >> 13) & 3;
        long v1, v2, v3;
        if (vx == 3) { v1 = Ir1; v2 = Ir2; v3 = Ir3; }
        else { v1 = Vx(vx); v2 = Vy(vx); v3 = Vz(vx); }
        Span<long> m = stackalloc long[9];
        if (mx == 3)
        {
            long r = (byte)D[6];
            m[0] = -(r << 4); m[1] = r << 4; m[2] = Ir0;
            m[3] = m[4] = m[5] = M(0, 0, 2);
            m[6] = m[7] = m[8] = M(0, 1, 1);
        }
        else for (int i = 0; i < 9; i++) m[i] = M(mx, i / 3, i % 3);
        Span<long> t = stackalloc long[3];
        if (cv < 3) { int b = cv == 0 ? 5 : cv == 1 ? 13 : 21; t[0] = Cr(b); t[1] = Cr(b + 1); t[2] = Cr(b + 2); }
        Span<long> res = stackalloc long[3];
        for (int i = 0; i < 3; i++)
        {
            int n = i + 1;
            if (cv == 2)
            {
                // the far colour vector is not added: only the last two products count; the flags see the first part too
                long first = A(n, t[i] * 0x1000 + m[i * 3] * v1);
                _ = Lim(n, first >> _sh, false);
                res[i] = A(n, A(n, m[i * 3 + 1] * v2) + m[i * 3 + 2] * v3);
            }
            else res[i] = A(n, A(n, A(n, t[i] * 0x1000 + m[i * 3] * v1) + m[i * 3 + 1] * v2) + m[i * 3 + 2] * v3);
        }
        MacIr(res[0], res[1], res[2]);
    }

    /// <summary>[IR] = (BK*1000h + LCM*IR) SAR sf, after [IR] = (LLM*V) SAR sf when <paramref name="v"/> &gt;= 0.</summary>
    void LightStage(int v)
    {
        if (v >= 0)
        {
            long x = Vx(v), y = Vy(v), z = Vz(v);
            MacIr(A(1, A(1, M(1, 0, 0) * x) + M(1, 0, 1) * y) + M(1, 0, 2) * z,
                  A(2, A(2, M(1, 1, 0) * x) + M(1, 1, 1) * y) + M(1, 1, 2) * z,
                  A(3, A(3, M(1, 2, 0) * x) + M(1, 2, 1) * y) + M(1, 2, 2) * z);
        }
        long i1 = Ir1, i2 = Ir2, i3 = Ir3;
        MacIr(A(1, A(1, A(1, (long)Cr(13) * 0x1000 + M(2, 0, 0) * i1) + M(2, 0, 1) * i2) + M(2, 0, 2) * i3),
              A(2, A(2, A(2, (long)Cr(14) * 0x1000 + M(2, 1, 0) * i1) + M(2, 1, 1) * i2) + M(2, 1, 2) * i3),
              A(3, A(3, A(3, (long)Cr(15) * 0x1000 + M(2, 2, 0) * i1) + M(2, 2, 1) * i2) + M(2, 2, 2) * i3));
    }

    /// <summary>MAC = [R*IR1, G*IR2, B*IR3] SHL 4 (unshifted, unsaturated: the caller finishes).</summary>
    void ColorTimesIr(out long m1, out long m2, out long m3)
    {
        uint c = D[6];
        m1 = A(1, (long)(c & 0xFF) * Ir1 << 4);
        m2 = A(2, (long)((c >> 8) & 0xFF) * Ir2 << 4);
        m3 = A(3, (long)((c >> 16) & 0xFF) * Ir3 << 4);
    }

    /// <summary>MAC = MAC + (FC - MAC) * IR0, from unshifted MAC values; then MAC SAR sf, IR = MAC.</summary>
    void Interpolate(long m1, long m2, long m3)
    {
        // [IR] = ((FC SHL 12) - MAC) SAR sf, saturated as if lm = 0
        long d1 = Lim(1, A(1, ((long)Cr(21) << 12) - m1) >> _sh, false);
        long d2 = Lim(2, A(2, ((long)Cr(22) << 12) - m2) >> _sh, false);
        long d3 = Lim(3, A(3, ((long)Cr(23) << 12) - m3) >> _sh, false);
        long ir0 = Ir0;
        MacIr(A(1, d1 * ir0 + m1), A(2, d2 * ir0 + m2), A(3, d3 * ir0 + m3));
    }

    void Nc(int v)
    {
        LightStage(v);
        PushColor();
    }

    void Ncc(int v)
    {
        LightStage(v);
        ColorTimesIr(out long m1, out long m2, out long m3);
        MacIr(m1, m2, m3);
        PushColor();
    }

    void Ncd(int v)
    {
        LightStage(v);
        ColorTimesIr(out long m1, out long m2, out long m3);
        Interpolate(m1, m2, m3);
        PushColor();
    }

    void Cc()
    {
        LightStage(-1);
        ColorTimesIr(out long m1, out long m2, out long m3);
        MacIr(m1, m2, m3);
        PushColor();
    }

    void Cdp()
    {
        LightStage(-1);
        ColorTimesIr(out long m1, out long m2, out long m3);
        Interpolate(m1, m2, m3);
        PushColor();
    }

    void Dcpl()
    {
        ColorTimesIr(out long m1, out long m2, out long m3);
        Interpolate(m1, m2, m3);
        PushColor();
    }

    /// <summary>DPCS (RGBC) or one step of DPCT (the bottom of the colour FIFO).</summary>
    void Dpcs(bool fromFifo)
    {
        uint c = fromFifo ? D[20] : D[6];
        Interpolate((long)(c & 0xFF) << 16, (long)((c >> 8) & 0xFF) << 16, (long)((c >> 16) & 0xFF) << 16);
        PushColor();
    }

    void Intpl()
    {
        Interpolate((long)Ir1 << 12, (long)Ir2 << 12, (long)Ir3 << 12);
        PushColor();
    }

    void Gp(bool withBase)
    {
        long b1 = 0, b2 = 0, b3 = 0;
        if (withBase) { b1 = (long)(int)D[25] << _sh; b2 = (long)(int)D[26] << _sh; b3 = (long)(int)D[27] << _sh; }
        long ir0 = Ir0;
        MacIr(A(1, Ir1 * ir0 + b1), A(2, Ir2 * ir0 + b2), A(3, Ir3 * ir0 + b3));
        PushColor();
    }
}
