using System.Runtime.CompilerServices;

namespace N64Core;

/// <summary>
/// The FPU (coprocessor 1): 32 registers of 64 bits, used as 16 even / odd pairs while Status.FR is clear (a single in an odd
/// register is the upper half of the even one), FCR0 (implementation 0Ah) and FCR31 (rounding mode, flags, enables, cause,
/// condition, flush-to-zero). Results follow the rounding mode: double results are corrected from the exact error of the
/// operation (two-sum, fused multiply-add), single ones are rounded from the double result. A denormal operand, or a
/// denormal result with FS clear, is the unimplemented-operation exception, which cannot be masked; NaN operands are invalid
/// operations with the default NaN as result. Conversions to an integer out of range are unimplemented operations.
/// <para>Sources: NEC VR4300 user's manual, chapters 7 and 8 (FPU, exceptions). The NaN and conversion rules are marked
/// unverified in docs/cleanroom/N64.md.</para>
/// </summary>
public sealed partial class Vr4300
{
    /// <summary>The FPU registers (raw bits).</summary>
    public readonly ulong[] Fpr = new ulong[32];
    /// <summary>FCR31: bits 0-1 rounding mode, 2-6 flags (I U O Z V), 7-11 enables, 12-17 cause (I U O Z V E), 23 C, 24 FS.</summary>
    public uint Fcr31;

    const uint CauseI = 1u << 12, CauseU = 1u << 13, CauseO = 1u << 14, CauseZ = 1u << 15, CauseV = 1u << 16, CauseE = 1u << 17;
    const uint FcrC = 1u << 23, FcrFs = 1u << 24;
    const uint DefaultNanS = 0x7FBFFFFF;
    const ulong DefaultNanD = 0x7FF7FFFFFFFFFFFF;

    void ResetFpu()
    {
        Array.Clear(Fpr);
        Fcr31 = 0;
    }

    static void FprModeChanged() { } // the registers are the same bits read in another way: nothing moves

    bool Cop1Usable()
    {
        if ((Status & StatusCu1) != 0) return true;
        Exception(ExcCpu, 1);
        return false;
    }

    // ------------------------------------------------------------------ register access (FR modes)

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    uint GetS(int n)
    {
        if ((Status & StatusFr) != 0) return (uint)Fpr[n];
        ulong v = Fpr[n & ~1];
        return (n & 1) != 0 ? (uint)(v >> 32) : (uint)v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void SetS(int n, uint v)
    {
        if ((Status & StatusFr) != 0) { Fpr[n] = (Fpr[n] & 0xFFFFFFFF00000000UL) | v; return; }
        ref ulong w = ref Fpr[n & ~1];
        w = (n & 1) != 0 ? (w & 0xFFFFFFFF) | ((ulong)v << 32) : (w & 0xFFFFFFFF00000000UL) | v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    ulong GetD(int n) => Fpr[(Status & StatusFr) != 0 ? n : n & ~1];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void SetD(int n, ulong v) => Fpr[(Status & StatusFr) != 0 ? n : n & ~1] = v;

    // ------------------------------------------------------------------ loads and stores

    void Lwc1(uint instr)
    {
        int ft = (int)(instr >> 16) & 31;
        if (Load32((uint)(R[(instr >> 21) & 31] + (ulong)(long)(short)instr), out uint v)) SetS(ft, v);
    }

    void Ldc1(uint instr)
    {
        int ft = (int)(instr >> 16) & 31;
        if (Load64((uint)(R[(instr >> 21) & 31] + (ulong)(long)(short)instr), out ulong v)) SetD(ft, v);
    }

    void Swc1(uint instr) => Store32((uint)(R[(instr >> 21) & 31] + (ulong)(long)(short)instr), GetS((int)(instr >> 16) & 31));

    void Sdc1(uint instr) => Store64((uint)(R[(instr >> 21) & 31] + (ulong)(long)(short)instr), GetD((int)(instr >> 16) & 31));

    // ------------------------------------------------------------------ the instructions

    void Cop1(uint instr)
    {
        int fmt = (int)(instr >> 21) & 31, ft = (int)(instr >> 16) & 31, fs = (int)(instr >> 11) & 31, fd = (int)(instr >> 6) & 31;
        switch (fmt)
        {
            case 0: R[ft] = Sx32(GetS(fs)); return;             // MFC1
            case 1: R[ft] = GetD(fs); return;                   // DMFC1
            case 2: R[ft] = Sx32(fs == 31 ? Fcr31 : fs == 0 ? 0x00000A00u : 0u); return; // CFC1
            case 4: SetS(fs, (uint)R[ft]); return;              // MTC1
            case 5: SetD(fs, R[ft]); return;                    // DMTC1
            case 6:                                             // CTC1
                if (fs != 31) return;
                Fcr31 = (uint)R[ft] & 0x0183FFFF;
                if ((Fcr31 & CauseE) != 0 || (((Fcr31 >> 12) & (Fcr31 >> 7) & 0x1F) != 0)) Exception(ExcFpe);
                return;
            case 8:                                             // BC1F, BC1T, BC1FL, BC1TL
                {
                    bool c = (Fcr31 & FcrC) != 0;
                    bool taken = (ft & 1) != 0 ? c : !c;
                    if ((ft & 2) != 0) BranchLikely(taken, instr);
                    else Branch(taken, instr);
                    return;
                }
            case 16: SingleOp(instr & 0x3F, ft, fs, fd); return;
            case 17: DoubleOp(instr & 0x3F, ft, fs, fd); return;
            case 20: IntOp(instr & 0x3F, fs, fd, false); return;
            case 21: IntOp(instr & 0x3F, fs, fd, true); return;
            default: Exception(ExcRi); return;
        }
    }

    int RoundMode => (int)(Fcr31 & 3);

    /// <summary>Starts an operation: the cause bits are cleared.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void BeginOp() => Fcr31 &= ~0x3F000u;

    /// <summary>Ends an operation with <paramref name="cause"/>: an enabled (or unimplemented) cause takes the exception and the
    /// result is not written (false); otherwise the flags are accumulated.</summary>
    bool EndOp(uint cause)
    {
        Fcr31 |= cause;
        uint enabled = (cause >> 12) & (Fcr31 >> 7) & 0x1F;
        if ((cause & CauseE) != 0 || enabled != 0) { Exception(ExcFpe); return false; }
        Fcr31 |= (cause >> 10) & 0x7C;
        return true;
    }

    static bool IsDenormS(uint b) => (b & 0x7F800000) == 0 && (b & 0x007FFFFF) != 0;
    static bool IsNanS(uint b) => (b & 0x7F800000) == 0x7F800000 && (b & 0x007FFFFF) != 0;
    static bool IsDenormD(ulong b) => (b & 0x7FF0000000000000) == 0 && (b & 0x000FFFFFFFFFFFFF) != 0;
    static bool IsNanD(ulong b) => (b & 0x7FF0000000000000) == 0x7FF0000000000000 && (b & 0x000FFFFFFFFFFFFF) != 0;

    /// <summary>Rounds a double to single precision in rounding mode <paramref name="mode"/>.</summary>
    static float ToSingle(double x, int mode)
    {
        float f = (float)x;
        if (mode == 0 || double.IsNaN(x) || (double)f == x) return f;
        switch (mode)
        {
            case 1: if (Math.Abs((double)f) > Math.Abs(x)) f = x > 0 ? MathF.BitDecrement(f) : MathF.BitIncrement(f); break;
            case 2: if ((double)f < x) f = MathF.BitIncrement(f); break;
            case 3: if ((double)f > x) f = MathF.BitDecrement(f); break;
        }
        return f;
    }

    /// <summary>Moves a round-to-nearest double result <paramref name="s"/> whose exact error is <paramref name="err"/> (the
    /// exact result is s + err) to the rounding mode.</summary>
    static double Directed(double s, double err, int mode)
    {
        if (mode == 0 || err == 0 || double.IsNaN(err)) return s;
        return mode switch
        {
            1 => (s > 0 && err < 0) ? Math.BitDecrement(s) : (s < 0 && err > 0) ? Math.BitIncrement(s) : s,
            2 => err > 0 ? Math.BitIncrement(s) : s,
            _ => err < 0 ? Math.BitDecrement(s) : s,
        };
    }

    /// <summary>The cause bits of a single result (overflow, underflow / unimplemented, inexact) and the flushed result.</summary>
    uint ResultCauseS(ref float f, bool inexact, bool finiteIn)
    {
        uint cause = inexact ? CauseI : 0;
        uint b = BitConverter.SingleToUInt32Bits(f);
        if (float.IsInfinity(f) && finiteIn) cause |= CauseO | CauseI;
        else if (IsDenormS(b) || (inexact && (b & 0x7FFFFFFF) == 0))
        {
            if ((Fcr31 & FcrFs) == 0 || (Fcr31 & ((1u << 8) | (1u << 7))) != 0) return cause | CauseE;
            f = BitConverter.UInt32BitsToSingle(b & 0x80000000);
            cause |= CauseU | CauseI;
        }
        return cause;
    }

    uint ResultCauseD(ref double d, bool inexact, bool finiteIn)
    {
        uint cause = inexact ? CauseI : 0;
        ulong b = BitConverter.DoubleToUInt64Bits(d);
        if (double.IsInfinity(d) && finiteIn) cause |= CauseO | CauseI;
        else if (IsDenormD(b) || (inexact && (b & 0x7FFFFFFFFFFFFFFF) == 0))
        {
            if ((Fcr31 & FcrFs) == 0 || (Fcr31 & ((1u << 8) | (1u << 7))) != 0) return cause | CauseE;
            d = BitConverter.UInt64BitsToDouble(b & 0x8000000000000000);
            cause |= CauseU | CauseI;
        }
        return cause;
    }

    void SingleOp(uint fn, int ft, int fs, int fd)
    {
        BeginOp();
        uint ab = GetS(fs), bb = GetS(ft);
        float a = BitConverter.UInt32BitsToSingle(ab), b = BitConverter.UInt32BitsToSingle(bb);
        int mode = RoundMode;
        if (fn >= 48) { FpuCompare(fn, IsNanS(ab) || IsNanS(bb), a < b, a == b); return; }
        bool two = fn <= 3;
        switch (fn)
        {
            case 0: case 1: case 2: case 3: case 4:
                {
                    if (IsDenormS(ab) || (two && IsDenormS(bb))) { EndOp(CauseE); return; }
                    if (IsNanS(ab) || (two && IsNanS(bb))) { if (EndOp(CauseV)) SetS(fd, DefaultNanS); return; }
                    double x = a, y = b, exact;
                    switch (fn)
                    {
                        case 0: exact = x + y; break;
                        case 1: exact = x - y; break;
                        case 2: exact = x * y; break;
                        case 3:
                            if (b == 0)
                            {
                                if (a == 0) { if (EndOp(CauseV)) SetS(fd, DefaultNanS); return; }
                                if (EndOp(CauseZ)) SetS(fd, BitConverter.SingleToUInt32Bits(((ab ^ bb) & 0x80000000) != 0 ? float.NegativeInfinity : float.PositiveInfinity));
                                return;
                            }
                            exact = x / y;
                            break;
                        default:
                            if (a < 0) { if (EndOp(CauseV)) SetS(fd, DefaultNanS); return; }
                            exact = Math.Sqrt(x);
                            break;
                    }
                    if (double.IsNaN(exact)) { if (EndOp(CauseV)) SetS(fd, DefaultNanS); return; } // inf - inf, 0 x inf
                    float f = ToSingle(exact, mode);
                    // a quotient or root in double is itself rounded: its exact error decides inexact
                    bool inexact = (double)f != exact || (fn == 3 && Math.FusedMultiplyAdd(exact, y, -x) != 0) || (fn == 4 && Math.FusedMultiplyAdd(exact, exact, -x) != 0);
                    uint cause = ResultCauseS(ref f, inexact, !float.IsInfinity(a) && (!two || !float.IsInfinity(b)));
                    if (EndOp(cause)) SetS(fd, BitConverter.SingleToUInt32Bits(f));
                    return;
                }
            case 5: if (IsNanS(ab)) { if (EndOp(CauseV)) SetS(fd, DefaultNanS); return; } SetS(fd, ab & 0x7FFFFFFF); EndOp(0); return; // ABS
            case 6: SetS(fd, ab); return;                                                                                   // MOV
            case 7: if (IsNanS(ab)) { if (EndOp(CauseV)) SetS(fd, DefaultNanS); return; } SetS(fd, ab ^ 0x80000000); EndOp(0); return; // NEG
            case 8: case 9: case 10: case 11: ToInt(a, IsNanS(ab) || IsDenormS(ab), (int)fn - 8, fd, true); return;
            case 12: case 13: case 14: case 15: ToInt(a, IsNanS(ab) || IsDenormS(ab), (int)fn - 12, fd, false); return;
            case 32: EndOp(CauseE); return; // CVT.S.S
            case 33:                        // CVT.D.S
                if (IsDenormS(ab)) { EndOp(CauseE); return; }
                if (IsNanS(ab)) { if (EndOp(CauseV)) SetD(fd, DefaultNanD); return; }
                if (EndOp(0)) SetD(fd, BitConverter.DoubleToUInt64Bits(a));
                return;
            case 36: ToInt(a, IsNanS(ab) || IsDenormS(ab), mode, fd, false, viaMode: true); return; // CVT.W.S
            case 37: ToInt(a, IsNanS(ab) || IsDenormS(ab), mode, fd, true, viaMode: true); return;  // CVT.L.S
            default: Exception(ExcRi); return;
        }
    }

    void DoubleOp(uint fn, int ft, int fs, int fd)
    {
        BeginOp();
        ulong ab = GetD(fs), bb = GetD(ft);
        double a = BitConverter.UInt64BitsToDouble(ab), b = BitConverter.UInt64BitsToDouble(bb);
        int mode = RoundMode;
        if (fn >= 48) { FpuCompare(fn, IsNanD(ab) || IsNanD(bb), a < b, a == b); return; }
        bool two = fn <= 3;
        switch (fn)
        {
            case 0: case 1: case 2: case 3: case 4:
                {
                    if (IsDenormD(ab) || (two && IsDenormD(bb))) { EndOp(CauseE); return; }
                    if (IsNanD(ab) || (two && IsNanD(bb))) { if (EndOp(CauseV)) SetD(fd, DefaultNanD); return; }
                    double s, err;
                    switch (fn)
                    {
                        case 0: s = a + b; err = TwoSumError(a, b, s); break;
                        case 1: s = a - b; err = TwoSumError(a, -b, s); break;
                        case 2: s = a * b; err = Math.FusedMultiplyAdd(a, b, -s); break;
                        case 3:
                            if (b == 0)
                            {
                                if (a == 0) { if (EndOp(CauseV)) SetD(fd, DefaultNanD); return; }
                                if (EndOp(CauseZ)) SetD(fd, BitConverter.DoubleToUInt64Bits(((ab ^ bb) >> 63) != 0 ? double.NegativeInfinity : double.PositiveInfinity));
                                return;
                            }
                            s = a / b;
                            // the exact quotient is s + r / b: the error has the sign of r / b
                            err = Math.FusedMultiplyAdd(-s, b, a) / b;
                            break;
                        default:
                            if (a < 0) { if (EndOp(CauseV)) SetD(fd, DefaultNanD); return; }
                            s = Math.Sqrt(a);
                            err = Math.FusedMultiplyAdd(-s, s, a);
                            break;
                    }
                    if (double.IsNaN(s)) { if (EndOp(CauseV)) SetD(fd, DefaultNanD); return; }
                    bool finite = !double.IsInfinity(a) && (!two || !double.IsInfinity(b));
                    if (double.IsInfinity(s) || !finite) err = 0;
                    double d = Directed(s, err, mode);
                    uint cause = ResultCauseD(ref d, err != 0 || (double.IsInfinity(s) && finite), finite);
                    if (EndOp(cause)) SetD(fd, BitConverter.DoubleToUInt64Bits(d));
                    return;
                }
            case 5: if (IsNanD(ab)) { if (EndOp(CauseV)) SetD(fd, DefaultNanD); return; } SetD(fd, ab & 0x7FFFFFFFFFFFFFFF); EndOp(0); return;
            case 6: SetD(fd, ab); return;
            case 7: if (IsNanD(ab)) { if (EndOp(CauseV)) SetD(fd, DefaultNanD); return; } SetD(fd, ab ^ 0x8000000000000000); EndOp(0); return;
            case 8: case 9: case 10: case 11: ToInt(a, IsNanD(ab) || IsDenormD(ab), (int)fn - 8, fd, true); return;
            case 12: case 13: case 14: case 15: ToInt(a, IsNanD(ab) || IsDenormD(ab), (int)fn - 12, fd, false); return;
            case 32:                        // CVT.S.D
                {
                    if (IsDenormD(ab)) { EndOp(CauseE); return; }
                    if (IsNanD(ab)) { if (EndOp(CauseV)) SetS(fd, DefaultNanS); return; }
                    float f = ToSingle(a, mode);
                    uint cause = ResultCauseS(ref f, (double)f != a, !double.IsInfinity(a));
                    if (EndOp(cause)) SetS(fd, BitConverter.SingleToUInt32Bits(f));
                    return;
                }
            case 33: EndOp(CauseE); return; // CVT.D.D
            case 36: ToInt(a, IsNanD(ab) || IsDenormD(ab), mode, fd, false, viaMode: true); return;
            case 37: ToInt(a, IsNanD(ab) || IsDenormD(ab), mode, fd, true, viaMode: true); return;
            default: Exception(ExcRi); return;
        }
    }

    static double TwoSumError(double a, double b, double s)
    {
        if (double.IsInfinity(s)) return 0;
        double bv = s - a, av = s - bv;
        return (a - av) + (b - bv);
    }

    /// <summary>C.cond: bit 0 unordered, 1 equal, 2 less; bit 3 makes an unordered compare an invalid operation.</summary>
    void FpuCompare(uint fn, bool unordered, bool less, bool equal)
    {
        uint cond = fn & 15;
        bool c = unordered ? (cond & 1) != 0 : ((cond & 4) != 0 && less) || ((cond & 2) != 0 && equal);
        if (unordered && (cond & 8) != 0 && !EndOp(CauseV)) return;
        if (c) Fcr31 |= FcrC;
        else Fcr31 &= ~FcrC;
    }

    /// <summary>ROUND / TRUNC / CEIL / FLOOR / CVT to a word or a long. <paramref name="rm"/> 0 nearest (even), 1 toward zero,
    /// 2 up, 3 down. A NaN, an infinity or a value out of range is an unimplemented operation (the VR4300 converts only
    /// values that fit; for a long the limit is 2^53).</summary>
    void ToInt(double x, bool special, int rm, int fd, bool isLong, bool viaMode = false)
    {
        _ = viaMode;
        if (special || double.IsInfinity(x)) { EndOp(CauseE); return; }
        double r = rm switch
        {
            0 => Math.Round(x, MidpointRounding.ToEven),
            1 => Math.Truncate(x),
            2 => Math.Ceiling(x),
            _ => Math.Floor(x),
        };
        bool inexact = r != x;
        if (isLong)
        {
            if (r >= 9007199254740992.0 || r <= -9007199254740992.0) { EndOp(CauseE); return; }
            if (EndOp(inexact ? CauseI : 0)) SetD(fd, (ulong)(long)r);
        }
        else
        {
            if (r >= 2147483648.0 || r < -2147483648.0) { EndOp(CauseE); return; }
            if (EndOp(inexact ? CauseI : 0)) SetS(fd, (uint)(int)r);
        }
    }

    /// <summary>CVT.S / CVT.D of a word or a long.</summary>
    void IntOp(uint fn, int fs, int fd, bool isLong)
    {
        BeginOp();
        long v = isLong ? (long)GetD(fs) : (int)GetS(fs);
        int mode = RoundMode;
        if (isLong && (v >= 1L << 55 || v < -(1L << 55))) { EndOp(CauseE); return; } // out of the converter's range (unverified)
        switch (fn)
        {
            case 32:
                {
                    float f = ToSingle(v, mode);
                    if (EndOp((long)f != v ? CauseI : 0)) SetS(fd, BitConverter.SingleToUInt32Bits(f));
                    return;
                }
            case 33:
                {
                    double d = v;
                    double err = (double)(v - (long)d);
                    d = Directed(d, err, mode);
                    if (EndOp(err != 0 ? CauseI : 0)) SetD(fd, BitConverter.DoubleToUInt64Bits(d));
                    return;
                }
            default: EndOp(CauseE); return;
        }
    }
}
