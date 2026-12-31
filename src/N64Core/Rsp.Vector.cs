using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace N64Core;

/// <summary>
/// The RSP's vector unit (COP2): 32 registers of eight 16-bit lanes, a 48-bit accumulator per lane, the flags VCO (carry /
/// sign, and not-equal), VCC (compare, and clip greater-or-equal) and VCE (clip equal to -1), the divide unit's DivIn / DivOut,
/// the element field (whole, quarter, half and single-lane broadcasts), and the vector loads and stores between DMEM and the
/// registers. The reciprocal and inverse-square-root tables are computed at start-up from their public definition.
/// <para>Lane 0 is the most significant halfword of a register in memory (bytes 0-1).</para>
/// <para>Sources: n64brew "RSP CPU Core" and the RSP vector instruction notes it links; the multiply-accumulate, clip and
/// divide rules here are those of the public descriptions, checked by n64test's hand-worked cases (docs/cleanroom/N64.md).</para>
/// </summary>
public sealed partial class Rsp
{
    /// <summary>The vector registers: register v lane i at [v * 8 + i].</summary>
    public readonly ushort[] V = new ushort[32 * 8];
    /// <summary>The accumulator per lane (48 bits) in its three 16-bit parts: bits 47-32, 31-16 and 15-0 (the form the
    /// vector unit's SIMD path works on, <c>Rsp.Simd.cs</c>).</summary>
    public readonly ushort[] AccHi = new ushort[8], AccMid = new ushort[8], AccLo = new ushort[8];
    public ushort Vco, Vcc;
    public byte Vce;
    public short DivIn, DivOut;
    public bool DivInLoaded;

    static readonly ushort[] RcpRom = BuildRcp();
    static readonly ushort[] RsqRom = BuildRsq();

    // the lanes read for each element field value
    static readonly byte[] ElementMap = BuildElements();

    /// <summary>The reciprocal ROM: entry i is the 16 bits after the leading one of 1 / (1 + i / 512). Entry 0 is FFFFh (the
    /// formula's 10000h does not fit): the table in the n64-resources "rsp.md" document starts FFFF FF00 FE01. Building it
    /// with entry 0 as 0000h halved the reciprocal of every power of two (and its next 1/512).</summary>
    static ushort[] BuildRcp()
    {
        var t = new ushort[512];
        for (int i = 0; i < 512; i++) t[i] = i == 0 ? (ushort)0xFFFF : (ushort)((((1L << 34) / (i + 512)) + 1) >> 8);
        return t;
    }

    /// <summary>The inverse square root ROM in the document's order: entries 0-255 for an even position of the input's leading
    /// one (the mantissa 1.m), 256-511 for an odd one (2 x 1.m); each the 16 bits after the leading one of 2 / sqrt. Checked
    /// entry by entry against the table in "rsp.md" (FFFF FF00 FE02 ... and 6A09 6955 at 256).</summary>
    static ushort[] BuildRsq()
    {
        var t = new ushort[512];
        for (int i = 0; i < 512; i++)
        {
            int m = i & 255;
            long a = i < 256 ? 256 + m : 512 + 2 * m;
            long b = 1 << 17;
            // the largest b with a * (b + 1)^2 below 2^44
            while (a * (b + 1) * (b + 1) < (1L << 44)) b++;
            t[i] = (ushort)(b >> 1);
        }
        return t;
    }

    static byte[] BuildElements()
    {
        var m = new byte[16 * 8];
        for (int e = 0; e < 16; e++)
            for (int i = 0; i < 8; i++)
                m[e * 8 + i] = (byte)(e switch
                {
                    0 or 1 => i,
                    2 or 3 => (i & ~1) | (e - 2),
                    >= 4 and <= 7 => (i & ~3) | (e - 4),
                    _ => e - 8,
                });
        return m;
    }

    void ResetVector()
    {
        Array.Clear(V);
        Array.Clear(AccHi);
        Array.Clear(AccMid);
        Array.Clear(AccLo);
        Vco = Vcc = 0;
        Vce = 0;
        DivIn = DivOut = 0;
        DivInLoaded = false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static long Sx48(long v) => (v << 16) >> 16;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ushort ClampSigned(long acc)
    {
        long v = acc >> 16;
        return v < -32768 ? (ushort)0x8000 : v > 32767 ? (ushort)0x7FFF : (ushort)v;
    }

    /// <summary>The unsigned clamp of the accumulator's high and middle parts: below zero 0, above 7FFFh FFFFh.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ushort ClampUnsigned(long acc)
    {
        long v = acc >> 16;
        return v < 0 ? (ushort)0 : v > 32767 ? (ushort)0xFFFF : (ushort)v;
    }

    /// <summary>The low clamp (VMADL, VMADN, VMUDN): the low part when the accumulator fits 32 signed bits, else 0 or FFFFh
    /// by its sign.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ushort ClampLow(long acc)
    {
        long v = acc >> 16;
        if (v < -32768) return 0;
        if (v > 32767) return 0xFFFF;
        return (ushort)acc;
    }

    /// <summary>Lane <paramref name="i"/>'s accumulator, sign-extended from 48 bits.</summary>
    public long Acc(int i) => Sx48((long)AccHi[i] << 32 | (long)AccMid[i] << 16 | AccLo[i]);

    /// <summary>Sets lane <paramref name="i"/>'s accumulator to the low 48 bits of <paramref name="v"/>.</summary>
    public void SetAcc(int i, long v)
    {
        AccHi[i] = (ushort)(v >> 32);
        AccMid[i] = (ushort)(v >> 16);
        AccLo[i] = (ushort)v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static long WithLo(long acc, ushort v) => (acc & ~0xFFFFL) | v;

    // ------------------------------------------------------------------ COP2

    void Cop2(uint instr)
    {
        int rt = (int)(instr >> 16) & 31, rd = (int)(instr >> 11) & 31;
        if ((instr & 0x02000000) != 0) { VectorOp(instr); return; }
        int e = (int)(instr >> 7) & 15;
        switch ((instr >> 21) & 31)
        {
            case 0: // MFC2
                R[rt] = (uint)(short)(GetByte(rd, e) << 8 | GetByte(rd, (e + 1) & 15));
                break;
            case 2: // CFC2
                R[rt] = (rd & 3) switch { 0 => (uint)(short)Vco, 1 => (uint)(short)Vcc, _ => Vce };
                break;
            case 4: // MTC2
                SetByte(rd, e, (byte)(R[rt] >> 8));
                if (e < 15) SetByte(rd, e + 1, (byte)R[rt]);
                break;
            case 6: // CTC2
                switch (rd & 3)
                {
                    case 0: Vco = (ushort)R[rt]; break;
                    case 1: Vcc = (ushort)R[rt]; break;
                    default: Vce = (byte)R[rt]; break;
                }
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    byte GetByte(int v, int b) => (b & 1) == 0 ? (byte)(V[v * 8 + (b >> 1)] >> 8) : (byte)V[v * 8 + (b >> 1)];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void SetByte(int v, int b, byte x)
    {
        ref ushort lane = ref V[v * 8 + (b >> 1)];
        lane = (b & 1) == 0 ? (ushort)((lane & 0x00FF) | x << 8) : (ushort)((lane & 0xFF00) | x);
    }

    /// <summary>Runs a vector operation: the SIMD path where the host has it, else the scalar one.</summary>
    void VectorOp(uint instr)
    {
        if (UseSimd && VectorOpSimd(instr)) return;
        VectorOpScalar(instr);
    }

    /// <summary>A vector operation lane by lane: the reference the SIMD path is checked against (n64test).</summary>
    internal void VectorOpScalar(uint instr)
    {
        Span<long> acc = stackalloc long[8];
        for (int i = 0; i < 8; i++) acc[i] = Acc(i);
        VectorOpScalar(instr, acc);
        for (int i = 0; i < 8; i++) SetAcc(i, acc[i]);
    }

    void VectorOpScalar(uint instr, Span<long> acc)
    {
        int e = (int)(instr >> 21) & 15, vt = (int)(instr >> 16) & 31, vs = (int)(instr >> 11) & 31, vd = (int)(instr >> 6) & 31;
        int fn = (int)(instr & 0x3F);
        Span<ushort> t = stackalloc ushort[8];
        int map = e * 8;
        for (int i = 0; i < 8; i++) t[i] = V[vt * 8 + ElementMap[map + i]];
        int s0 = vs * 8, d0 = vd * 8;
        Span<ushort> res = stackalloc ushort[8];
        switch (fn)
        {
            case 0x00: // VMULF
            case 0x01: // VMULU
                for (int i = 0; i < 8; i++)
                {
                    long product = (long)(short)V[s0 + i] * (short)t[i] * 2 + 0x8000;
                    acc[i] = Sx48(product);
                    res[i] = fn == 0 ? ClampSigned(acc[i]) : ClampUnsigned(acc[i]);
                }
                break;
            case 0x08: // VMACF
            case 0x09: // VMACU
                for (int i = 0; i < 8; i++)
                {
                    acc[i] = Sx48(acc[i] + (long)(short)V[s0 + i] * (short)t[i] * 2);
                    res[i] = fn == 8 ? ClampSigned(acc[i]) : ClampUnsigned(acc[i]);
                }
                break;
            case 0x03: // VMULQ (unverified)
                for (int i = 0; i < 8; i++)
                {
                    long p = (long)(short)V[s0 + i] * (short)t[i];
                    if (p < 0) p += 31;
                    acc[i] = Sx48(p << 16);
                    res[i] = (ushort)(ClampSigned(acc[i] >> 1) & ~0xF);
                }
                break;
            case 0x0B: // VMACQ (unverified)
                for (int i = 0; i < 8; i++)
                {
                    long a = acc[i];
                    if ((a & (1L << 21)) == 0) a += (a & (1L << 47)) != 0 ? 1L << 21 : -(1L << 21);
                    acc[i] = Sx48(a);
                    res[i] = (ushort)(ClampSigned(acc[i] >> 1) & ~0xF);
                }
                break;
            case 0x02: // VRNDP (unverified)
            case 0x0A: // VRNDN (unverified)
                for (int i = 0; i < 8; i++)
                {
                    long add = (vs & 1) != 0 ? (long)(short)t[i] << 16 : (short)t[i];
                    long a = acc[i];
                    if (fn == 2 ? a >= 0 : a < 0) a = Sx48(a + add);
                    acc[i] = a;
                    res[i] = ClampSigned(a);
                }
                break;
            case 0x04: // VMUDL
                for (int i = 0; i < 8; i++)
                {
                    acc[i] = ((long)V[s0 + i] * t[i]) >> 16;
                    res[i] = ClampLow(acc[i]);
                }
                break;
            case 0x0C: // VMADL
                for (int i = 0; i < 8; i++)
                {
                    acc[i] = Sx48(acc[i] + (((long)V[s0 + i] * t[i]) >> 16));
                    res[i] = ClampLow(acc[i]);
                }
                break;
            case 0x05: // VMUDM
                for (int i = 0; i < 8; i++)
                {
                    acc[i] = (long)(short)V[s0 + i] * t[i];
                    res[i] = ClampSigned(acc[i]);
                }
                break;
            case 0x0D: // VMADM
                for (int i = 0; i < 8; i++)
                {
                    acc[i] = Sx48(acc[i] + (long)(short)V[s0 + i] * t[i]);
                    res[i] = ClampSigned(acc[i]);
                }
                break;
            case 0x06: // VMUDN
                for (int i = 0; i < 8; i++)
                {
                    acc[i] = (long)V[s0 + i] * (short)t[i];
                    res[i] = ClampLow(acc[i]);
                }
                break;
            case 0x0E: // VMADN
                for (int i = 0; i < 8; i++)
                {
                    acc[i] = Sx48(acc[i] + (long)V[s0 + i] * (short)t[i]);
                    res[i] = ClampLow(acc[i]);
                }
                break;
            case 0x07: // VMUDH
                for (int i = 0; i < 8; i++)
                {
                    acc[i] = Sx48(((long)(short)V[s0 + i] * (short)t[i]) << 16);
                    res[i] = ClampSigned(acc[i]);
                }
                break;
            case 0x0F: // VMADH
                for (int i = 0; i < 8; i++)
                {
                    acc[i] = Sx48(acc[i] + (((long)(short)V[s0 + i] * (short)t[i]) << 16));
                    res[i] = ClampSigned(acc[i]);
                }
                break;
            case 0x10: // VADD
                for (int i = 0; i < 8; i++)
                {
                    int r = (short)V[s0 + i] + (short)t[i] + ((Vco >> i) & 1);
                    acc[i] = WithLo(acc[i], (ushort)r);
                    res[i] = (ushort)Math.Clamp(r, -32768, 32767);
                }
                Vco = 0;
                break;
            case 0x11: // VSUB
                for (int i = 0; i < 8; i++)
                {
                    int r = (short)V[s0 + i] - (short)t[i] - ((Vco >> i) & 1);
                    acc[i] = WithLo(acc[i], (ushort)r);
                    res[i] = (ushort)Math.Clamp(r, -32768, 32767);
                }
                Vco = 0;
                break;
            case 0x13: // VABS
                for (int i = 0; i < 8; i++)
                {
                    short s = (short)V[s0 + i], tv = (short)t[i];
                    if (s < 0)
                    {
                        acc[i] = WithLo(acc[i], (ushort)(-tv)); // the accumulator takes the negation as it wraps; the register is clamped
                        res[i] = tv == short.MinValue ? (ushort)0x7FFF : (ushort)(-tv);
                    }
                    else
                    {
                        ushort v = s == 0 ? (ushort)0 : t[i];
                        acc[i] = WithLo(acc[i], v);
                        res[i] = v;
                    }
                }
                break;
            case 0x14: // VADDC
                {
                    ushort co = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        int r = V[s0 + i] + t[i];
                        acc[i] = WithLo(acc[i], (ushort)r);
                        res[i] = (ushort)r;
                        if ((r & 0x10000) != 0) co |= (ushort)(1 << i);
                    }
                    Vco = co;
                    break;
                }
            case 0x15: // VSUBC
                {
                    ushort co = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        int r = V[s0 + i] - t[i];
                        acc[i] = WithLo(acc[i], (ushort)r);
                        res[i] = (ushort)r;
                        if (r < 0) co |= (ushort)(1 << i);
                        if (r != 0) co |= (ushort)(0x100 << i);
                    }
                    Vco = co;
                    break;
                }
            case 0x1D: // VSAR: e 8, 9, 10 read the high, middle and low parts
                for (int i = 0; i < 8; i++)
                    res[i] = e switch
                    {
                        8 => (ushort)(acc[i] >> 32),
                        9 => (ushort)(acc[i] >> 16),
                        10 => (ushort)acc[i],
                        _ => 0,
                    };
                break;
            case 0x20: // VLT
            case 0x21: // VEQ
            case 0x22: // VNE
            case 0x23: // VGE
                {
                    ushort cc = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        short s = (short)V[s0 + i], tv = (short)t[i];
                        bool eq = s == tv, co = ((Vco >> i) & 1) != 0, ne = ((Vco >> (i + 8)) & 1) != 0;
                        bool c = fn switch
                        {
                            0x20 => s < tv || (eq && co && ne),
                            0x21 => eq && !ne,
                            0x22 => !eq || ne,
                            _ => s > tv || (eq && !(co && ne)),
                        };
                        if (c) cc |= (ushort)(1 << i);
                        res[i] = c ? V[s0 + i] : t[i];
                        acc[i] = WithLo(acc[i], res[i]);
                    }
                    Vcc = cc;
                    Vco = 0;
                    break;
                }
            case 0x24: VclOp(s0, t, res, acc); break;
            case 0x25: VchOp(s0, t, res, acc); break;
            case 0x26: VcrOp(s0, t, res, acc); break;
            case 0x27: // VMRG
                for (int i = 0; i < 8; i++)
                {
                    res[i] = ((Vcc >> i) & 1) != 0 ? V[s0 + i] : t[i];
                    acc[i] = WithLo(acc[i], res[i]);
                }
                break;
            case 0x28: case 0x29: case 0x2A: case 0x2B: case 0x2C: case 0x2D:
                for (int i = 0; i < 8; i++)
                {
                    ushort a = V[s0 + i], b = t[i];
                    res[i] = fn switch
                    {
                        0x28 => (ushort)(a & b),
                        0x29 => (ushort)~(a & b),
                        0x2A => (ushort)(a | b),
                        0x2B => (ushort)~(a | b),
                        0x2C => (ushort)(a ^ b),
                        _ => (ushort)~(a ^ b),
                    };
                    acc[i] = WithLo(acc[i], res[i]);
                }
                break;
            case 0x30: case 0x31: case 0x34: case 0x35: // VRCP, VRCPL, VRSQ, VRSQL
                {
                    int de = vs & 7;
                    ushort input = V[vt * 8 + (e & 7)];
                    bool sq = fn >= 0x34;
                    int x = fn is 0x31 or 0x35 && DivInLoaded ? (DivIn << 16) | input : (short)input;
                    uint result = Divide(x, sq, fn is 0x31 or 0x35 && DivInLoaded);
                    DivInLoaded = false;
                    DivOut = (short)(result >> 16);
                    for (int i = 0; i < 8; i++) acc[i] = WithLo(acc[i], t[i]);
                    V[d0 + de] = (ushort)result;
                    return;
                }
            case 0x32: case 0x36: // VRCPH, VRSQH
                {
                    int de = vs & 7;
                    DivIn = (short)V[vt * 8 + (e & 7)];
                    DivInLoaded = true;
                    for (int i = 0; i < 8; i++) acc[i] = WithLo(acc[i], t[i]);
                    V[d0 + de] = (ushort)DivOut;
                    return;
                }
            case 0x33: // VMOV
                {
                    int de = vs & 7;
                    for (int i = 0; i < 8; i++) acc[i] = WithLo(acc[i], t[i]);
                    V[d0 + de] = t[de];
                    return;
                }
            case 0x37: case 0x3F: return; // VNOP, VNULL
            default:
                // the unused opcodes write zero and set the accumulator's low part to the sum (unverified)
                for (int i = 0; i < 8; i++) { acc[i] = WithLo(acc[i], (ushort)(V[s0 + i] + t[i])); res[i] = 0; }
                break;
        }
        res.CopyTo(V.AsSpan(d0, 8));
    }

    /// <summary>The reciprocal (or inverse square root) of a 32-bit value through the 512-entry tables: the leading one's
    /// position picks the scale, the next nine bits (eight and the scale's parity for the root) the entry.</summary>
    static uint Divide(int input, bool sqrt, bool doublePrecision)
    {
        if (input == 0) return 0x7FFFFFFF;
        if (input == -32768 && !doublePrecision) return 0xFFFF0000;
        uint mask = (uint)(input >> 31);
        uint data = (uint)input ^ mask;
        if (input > -32768) data -= mask; // two's complement for small negatives, ones' complement beyond
        if (data == 0) return doublePrecision ? 0x7FFFFFFF : 0xFFFF0000; // -32768 in double precision, or minus one wrapped
        int shift = BitOperations.LeadingZeroCount(data);
        uint result;
        if (!sqrt)
        {
            uint idx = (data << shift >> 22) & 0x1FF;
            result = ((0x10000u | RcpRom[idx]) << 14) >> (31 - shift);
        }
        else
        {
            // the half of the table by the parity of the leading one's position (31 - shift)
            uint idx = ((data << shift >> 23) & 0xFF) | ((uint)(~shift & 1) << 8);
            result = ((0x10000u | RsqRom[idx]) << 14) >> ((31 - shift) >> 1);
        }
        return result ^ mask;
    }

    void VchOp(int s0, ReadOnlySpan<ushort> t, Span<ushort> res, Span<long> acc)
    {
        ushort co = 0, cc = 0;
        byte ce = 0;
        for (int i = 0; i < 8; i++)
        {
            int s = (short)V[s0 + i], tv = (short)t[i];
            bool sign = (s ^ tv) < 0;
            bool ge, le, vce, ne;
            int r;
            if (sign)
            {
                int sum = s + tv;
                ge = tv < 0;
                le = sum <= 0;
                vce = sum == -1;
                ne = sum != 0 && !vce;
                r = le ? -tv : s;
            }
            else
            {
                int diff = s - tv;
                le = tv < 0;
                ge = diff >= 0;
                vce = false;
                ne = diff != 0;
                r = ge ? tv : s;
            }
            if (sign) co |= (ushort)(1 << i);
            if (ne) co |= (ushort)(0x100 << i);
            if (le) cc |= (ushort)(1 << i);
            if (ge) cc |= (ushort)(0x100 << i);
            if (vce) ce |= (byte)(1 << i);
            res[i] = (ushort)r;
            acc[i] = WithLo(acc[i], res[i]);
        }
        Vco = co; Vcc = cc; Vce = ce;
    }

    /// <summary>VCL: the low halves of a double-precision clip, after VCH set the flags for the high halves.</summary>
    void VclOp(int s0, ReadOnlySpan<ushort> t, Span<ushort> res, Span<long> acc)
    {
        ushort cc = Vcc;
        for (int i = 0; i < 8; i++)
        {
            int s = V[s0 + i], tv = t[i];
            bool sign = ((Vco >> i) & 1) != 0, ne = ((Vco >> (i + 8)) & 1) != 0, vce = ((Vce >> i) & 1) != 0;
            bool le = ((cc >> i) & 1) != 0, ge = ((cc >> (i + 8)) & 1) != 0;
            ushort r;
            if (sign)
            {
                if (!ne)
                {
                    int sum = s + tv;
                    bool carry = sum > 0xFFFF;
                    bool zero = (sum & 0xFFFF) == 0;
                    // the high halves summed to 0 (s + t <= 0 only if the low sum is 0) or to -1 (the low sum must not exceed 10000h)
                    le = vce ? !carry || zero : zero && !carry;
                }
                r = le ? (ushort)(-tv) : (ushort)s;
            }
            else
            {
                if (!ne) ge = s - tv >= 0;
                r = ge ? (ushort)tv : (ushort)s;
            }
            cc = (ushort)((cc & ~(0x101 << i)) | (le ? 1 << i : 0) | (ge ? 0x100 << i : 0));
            res[i] = r;
            acc[i] = WithLo(acc[i], r);
        }
        Vcc = cc;
        Vco = 0;
        Vce = 0;
    }

    void VcrOp(int s0, ReadOnlySpan<ushort> t, Span<ushort> res, Span<long> acc)
    {
        ushort cc = 0;
        for (int i = 0; i < 8; i++)
        {
            int s = (short)V[s0 + i], tv = (short)t[i];
            bool sign = (s ^ tv) < 0;
            bool le, ge;
            int r;
            if (sign)
            {
                le = s + tv + 1 <= 0;
                ge = tv < 0;
                r = le ? ~tv : s;
            }
            else
            {
                le = tv < 0;
                ge = s - tv >= 0;
                r = ge ? tv : s;
            }
            if (le) cc |= (ushort)(1 << i);
            if (ge) cc |= (ushort)(0x100 << i);
            res[i] = (ushort)r;
            acc[i] = WithLo(acc[i], res[i]);
        }
        Vcc = cc;
        Vco = 0;
        Vce = 0;
    }

    // ------------------------------------------------------------------ vector loads and stores

    static int SignedOffset7(uint instr) => (int)(instr << 25) >> 25;

    void VectorLoad(uint instr)
    {
        int vt = (int)(instr >> 16) & 31, op = (int)(instr >> 11) & 31, e = (int)(instr >> 7) & 15;
        int off = SignedOffset7(instr);
        uint b = R[(instr >> 21) & 31];
        switch (op)
        {
            case 0: case 1: case 2: case 3: // LBV LSV LLV LDV
                {
                    int size = 1 << op;
                    uint a = b + (uint)(off * size);
                    for (int i = 0; i < size && e + i < 16; i++) SetByte(vt, e + i, D(a + (uint)i));
                    break;
                }
            case 4: // LQV: to the end of the 16-byte line
                {
                    uint a = b + (uint)(off * 16);
                    if ((a & 15) == 0 && e == 0)
                    {
                        // a whole aligned line into the whole register: eight big-endian halfwords
                        var src = Mem.AsSpan((int)(a & 0xFF0), 16);
                        var dst = V.AsSpan(vt * 8, 8);
                        for (int i = 0; i < 8; i++) dst[i] = BinaryPrimitives.ReadUInt16BigEndian(src[(i * 2)..]);
                        break;
                    }
                    int n = 16 - (int)(a & 15);
                    for (int i = 0; i < n && e + i < 16; i++) SetByte(vt, e + i, D(a + (uint)i));
                    break;
                }
            case 5: // LRV: the start of the line up to the address, into the end of the register
                {
                    uint a = b + (uint)(off * 16);
                    int n = (int)(a & 15);
                    uint start = a & ~15u;
                    for (int i = 0; i < n; i++)
                    {
                        int at = e + 16 - n + i;
                        if (at < 16) SetByte(vt, at, D(start + (uint)i));
                    }
                    break;
                }
            case 6: case 7: // LPV, LUV: a byte per lane, into bits 15-8 (signed) or 14-7 (unsigned)
                {
                    uint a = b + (uint)(off * 8);
                    uint aligned = a & ~7u;
                    int sh = op == 6 ? 8 : 7;
                    for (int i = 0; i < 8; i++)
                        V[vt * 8 + i] = (ushort)(D(aligned + (uint)(((int)(a & 7) - e + i) & 15)) << sh);
                    break;
                }
            case 8: // LHV: every other byte, into bits 14-7
                {
                    uint a = b + (uint)(off * 16);
                    uint aligned = a & ~7u;
                    for (int i = 0; i < 8; i++)
                        V[vt * 8 + i] = (ushort)(D(aligned + (uint)(((int)(a & 7) - e + i * 2) & 15)) << 7);
                    break;
                }
            case 9: // LFV: every fourth byte into four lanes (unverified)
                {
                    uint a = b + (uint)(off * 16);
                    uint aligned = a & ~7u;
                    int start = e >> 1;
                    for (int i = 0; i < 4; i++)
                    {
                        int lane = start + i;
                        if (lane < 8) V[vt * 8 + lane] = (ushort)(D(aligned + (uint)(((int)(a & 7) - e + i * 4) & 15)) << 7);
                    }
                    break;
                }
            case 11: // LTV: a transposed load across eight registers
                {
                    uint a = b + (uint)(off * 16);
                    uint aligned = a & ~7u;
                    int vbase = vt & 0x18;
                    for (int i = 0; i < 8; i++)
                    {
                        int reg = vbase | ((i + (e >> 1)) & 7);
                        int o = (i * 2 + e + (int)(a & 8)) & 15;
                        V[reg * 8 + i] = (ushort)(D(aligned + (uint)o) << 8 | D(aligned + (uint)((o + 1) & 15)));
                    }
                    break;
                }
        }
    }

    void VectorStore(uint instr)
    {
        int vt = (int)(instr >> 16) & 31, op = (int)(instr >> 11) & 31, e = (int)(instr >> 7) & 15;
        int off = SignedOffset7(instr);
        uint b = R[(instr >> 21) & 31];
        switch (op)
        {
            case 0: case 1: case 2: case 3: // SBV SSV SLV SDV
                {
                    int size = 1 << op;
                    uint a = b + (uint)(off * size);
                    for (int i = 0; i < size; i++) Mem[(a + (uint)i) & 0xFFF] = GetByte(vt, (e + i) & 15);
                    break;
                }
            case 4: // SQV
                {
                    uint a = b + (uint)(off * 16);
                    if ((a & 15) == 0 && e == 0)
                    {
                        var dst = Mem.AsSpan((int)(a & 0xFF0), 16);
                        var src = V.AsSpan(vt * 8, 8);
                        for (int i = 0; i < 8; i++) BinaryPrimitives.WriteUInt16BigEndian(dst[(i * 2)..], src[i]);
                        break;
                    }
                    int n = 16 - (int)(a & 15);
                    for (int i = 0; i < n; i++) Mem[(a + (uint)i) & 0xFFF] = GetByte(vt, (e + i) & 15);
                    break;
                }
            case 5: // SRV
                {
                    uint a = b + (uint)(off * 16);
                    int n = (int)(a & 15);
                    uint start = a & ~15u;
                    for (int i = 0; i < n; i++) Mem[(start + (uint)i) & 0xFFF] = GetByte(vt, (e + 16 - n + i) & 15);
                    break;
                }
            case 6: case 7: // SPV, SUV
                {
                    uint a = b + (uint)(off * 8);
                    for (int i = 0; i < 8; i++)
                    {
                        int idx = (e + i) & 15;
                        ushort lane = V[vt * 8 + (idx & 7)];
                        bool packed = (idx < 8) == (op == 6);
                        Mem[(a + (uint)i) & 0xFFF] = (byte)(packed ? lane >> 8 : lane >> 7);
                    }
                    break;
                }
            case 8: // SHV
                {
                    uint a = b + (uint)(off * 16);
                    uint aligned = a & ~7u;
                    for (int i = 0; i < 8; i++)
                    {
                        int bi = (e + i * 2) & 15;
                        int v = GetByte(vt, bi) << 8 | GetByte(vt, (bi + 1) & 15);
                        Mem[(aligned + (uint)(((int)(a & 7) + i * 2) & 15)) & 0xFFF] = (byte)(v >> 7);
                    }
                    break;
                }
            case 9: // SFV (unverified)
                {
                    uint a = b + (uint)(off * 16);
                    uint aligned = a & ~7u;
                    int start = e >> 1;
                    for (int i = 0; i < 4; i++)
                    {
                        ushort lane = V[vt * 8 + ((start + i) & 7)];
                        Mem[(aligned + (uint)(((int)(a & 7) + i * 4) & 15)) & 0xFFF] = (byte)(lane >> 7);
                    }
                    break;
                }
            case 10: // SWV
                {
                    uint a = b + (uint)(off * 16);
                    uint aligned = a & ~7u;
                    for (int i = 0; i < 16; i++) Mem[(aligned + (uint)(((int)(a & 7) + i) & 15)) & 0xFFF] = GetByte(vt, (e + i) & 15);
                    break;
                }
            case 11: // STV
                {
                    uint a = b + (uint)(off * 16);
                    uint aligned = a & ~7u;
                    int vbase = vt & 0x18;
                    for (int i = 0; i < 8; i++)
                    {
                        int reg = vbase | ((i + (e >> 1)) & 7);
                        int o = (i * 2 + (int)(a & 7)) & 15;
                        ushort lane = V[reg * 8 + i];
                        Mem[(aligned + (uint)o) & 0xFFF] = (byte)(lane >> 8);
                        Mem[(aligned + (uint)((o + 1) & 15)) & 0xFFF] = (byte)lane;
                    }
                    break;
                }
        }
    }
}
