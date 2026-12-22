using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Feasibility;

/// <summary>Uop semantics that the interpreter calls and the recompiled IL calls too (so both agree by construction for the
/// complex ones); the simple integer, memory and branch uops the recompiler emits inline.</summary>
public static class Ops
{
    // ---------------------------------------------------------------- conditions

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ArmCond(ulong n, ulong z, ulong c, ulong v, int cc) => cc switch
    {
        0 => z != 0, 1 => z == 0, 2 => c != 0, 3 => c == 0, 4 => n != 0, 5 => n == 0, 6 => v != 0, 7 => v == 0,
        8 => c != 0 && z == 0, 9 => c == 0 || z != 0, 10 => n == v, 11 => n != v, 12 => z == 0 && n == v,
        13 => z != 0 || n != v, 14 => true, _ => false,
    };

    /// <summary>Jaguar RISC condition codes: bit 0 Z clear, bit 1 Z set, bits 2 / 3 the flag (C, or N with bit 4) clear / set.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool JagCond(ulong z, ulong n, ulong c, int cc)
    {
        ulong f = (cc & 16) != 0 ? n : c;
        return ((cc & 1) == 0 || z == 0) && ((cc & 2) == 0 || z != 0) && ((cc & 4) == 0 || f == 0) && ((cc & 8) == 0 || f != 0);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool SetT(Cmp c, ulong a, ulong b) => c switch
    {
        Cmp.Eq => (uint)a == (uint)b,
        Cmp.Gt => (int)a > (int)b,
        Cmp.Ge => (int)a >= (int)b,
        Cmp.Hi => (uint)a > (uint)b,
        Cmp.Hs => (uint)a >= (uint)b,
        Cmp.Tst => ((uint)a & (uint)b) == 0,
        _ => false,
    };

    /// <summary>PowerPC compare into CR field <paramref name="field"/> (LT, GT, EQ; SO stays clear).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong CrUpdate(ulong cr, int field, ulong a, ulong b, bool unsigned)
    {
        uint bits = unsigned
            ? ((uint)a < (uint)b ? 8u : (uint)a > (uint)b ? 4u : 2u)
            : ((int)a < (int)b ? 8u : (int)a > (int)b ? 4u : 2u);
        int sh = 28 - 4 * field;
        return ((uint)cr & ~(0xFu << sh)) | bits << sh;
    }

    // ---------------------------------------------------------------- multiply / divide

    /// <summary>MIPS DIV / DIVU: quotient to LO, remainder to HI, both sign-extended; a zero divisor gives what the R3000 gives
    /// (LO = -1 or 1, HI = the dividend).</summary>
    public static void DivMips(ulong a, ulong b, bool signed, out ulong lo, out ulong hi)
    {
        if (signed)
        {
            int x = (int)a, y = (int)b;
            if (y == 0) { lo = (ulong)(long)(x >= 0 ? -1 : 1); hi = (ulong)(long)x; }
            else if (x == int.MinValue && y == -1) { lo = (ulong)(long)x; hi = 0; }
            else { lo = (ulong)(long)(x / y); hi = (ulong)(long)(x % y); }
        }
        else
        {
            uint x = (uint)a, y = (uint)b;
            if (y == 0) { lo = 0xFFFFFFFFFFFFFFFF; hi = (ulong)(long)(int)x; }
            else { lo = (ulong)(long)(int)(x / y); hi = (ulong)(long)(int)(x % y); }
        }
    }

    /// <summary>PowerPC divw / divwu and the Jaguar DIV: a zero divisor or overflow gives 0 here.</summary>
    public static ulong Div32(ulong a, ulong b, bool signed)
    {
        if (signed)
        {
            int x = (int)a, y = (int)b;
            return y == 0 || (x == int.MinValue && y == -1) ? 0 : (uint)(x / y);
        }
        return (uint)b == 0 ? 0 : (uint)a / (uint)b;
    }

    // ---------------------------------------------------------------- FP / vector memory

    public static void LoadF(CpuState s, GuestBus bus, uint ea, int d, int size) =>
        s.F[d] = size == 8 ? BitConverter.Int64BitsToDouble((long)bus.Read64(ea)) : BitConverter.Int32BitsToSingle((int)bus.Read32(ea));

    public static void StoreF(CpuState s, GuestBus bus, uint ea, int d, int size)
    {
        if (size == 8) bus.Write64(ea, (ulong)BitConverter.DoubleToInt64Bits(s.F[d]));
        else bus.Write32(ea, (uint)BitConverter.SingleToInt32Bits((float)s.F[d]));
    }

    public static void LoadS(CpuState s, GuestBus bus, uint ea, int d) => s.S[d] = BitConverter.Int32BitsToSingle((int)bus.Read32(ea));

    public static void StoreS(CpuState s, GuestBus bus, uint ea, int d) => bus.Write32(ea, (uint)BitConverter.SingleToInt32Bits(s.S[d]));

    public static void LoadV(CpuState s, GuestBus bus, uint ea, int d) => s.V[d] = Vector128.Create(
        BitConverter.Int32BitsToSingle((int)bus.Read32(ea)), BitConverter.Int32BitsToSingle((int)bus.Read32(ea + 4)),
        BitConverter.Int32BitsToSingle((int)bus.Read32(ea + 8)), BitConverter.Int32BitsToSingle((int)bus.Read32(ea + 12)));

    public static void StoreV(CpuState s, GuestBus bus, uint ea, int d)
    {
        var u = s.V[d].AsUInt32();
        bus.Write32(ea, u.GetElement(0));
        bus.Write32(ea + 4, u.GetElement(1));
        bus.Write32(ea + 8, u.GetElement(2));
        bus.Write32(ea + 12, u.GetElement(3));
    }

    /// <summary>R5900 LQ (the low 4 address bits are ignored).</summary>
    public static void LoadQ(CpuState s, GuestBus bus, uint ea, int d)
    {
        ea &= ~15u;
        ulong lo = bus.Read64(ea), hi = bus.Read64(ea + 8);
        if (d < 32) { s.R[d] = lo; s.RHi[d] = hi; }
    }

    public static void StoreQ(CpuState s, GuestBus bus, uint ea, int d)
    {
        ea &= ~15u;
        bus.Write64(ea, s.R[d]);
        bus.Write64(ea + 8, d < 32 ? s.RHi[d] : 0);
    }

    // Gekko quantised loads and stores: GQR load type bits 18-16 / scale 29-24, store type 2-0 / scale 13-8; types 0 (float),
    // 4 (u8), 5 (u16), 6 (s8), 7 (s16)
    static readonly float[] Dequant = BuildScale(-1), Quant = BuildScale(1);

    static float[] BuildScale(int sign)
    {
        var t = new float[64];
        for (int i = 0; i < 64; i++) t[i] = MathF.Pow(2, sign * (i < 32 ? i : i - 64));
        return t;
    }

    public static void PsqLoad(CpuState s, GuestBus bus, uint ea, int d, int gqr, bool one)
    {
        uint g = s.Gqr[gqr];
        int type = (int)(g >> 16) & 7, scale = (int)(g >> 24) & 63;
        double x, y;
        switch (type)
        {
            case 4: x = bus.Read8(ea) * Dequant[scale]; y = one ? 1 : bus.Read8(ea + 1) * Dequant[scale]; break;
            case 5: x = bus.Read16(ea) * Dequant[scale]; y = one ? 1 : bus.Read16(ea + 2) * Dequant[scale]; break;
            case 6: x = (sbyte)bus.Read8(ea) * Dequant[scale]; y = one ? 1 : (sbyte)bus.Read8(ea + 1) * Dequant[scale]; break;
            case 7: x = (short)bus.Read16(ea) * Dequant[scale]; y = one ? 1 : (short)bus.Read16(ea + 2) * Dequant[scale]; break;
            default:
                x = BitConverter.Int32BitsToSingle((int)bus.Read32(ea));
                y = one ? 1 : BitConverter.Int32BitsToSingle((int)bus.Read32(ea + 4));
                break;
        }
        s.P[d] = Vector128.Create(x, y);
    }

    public static void PsqStore(CpuState s, GuestBus bus, uint ea, int d, int gqr, bool one)
    {
        uint g = s.Gqr[gqr];
        int type = (int)g & 7, scale = (int)(g >> 8) & 63;
        var p = s.P[d];
        if (type == 7)
        {
            bus.Write16(ea, (ushort)(short)Math.Clamp(p.GetElement(0) * Quant[scale], short.MinValue, short.MaxValue));
            if (!one) bus.Write16(ea + 2, (ushort)(short)Math.Clamp(p.GetElement(1) * Quant[scale], short.MinValue, short.MaxValue));
        }
        else
        {
            bus.Write32(ea, (uint)BitConverter.SingleToInt32Bits((float)p.GetElement(0)));
            if (!one) bus.Write32(ea + 4, (uint)BitConverter.SingleToInt32Bits((float)p.GetElement(1)));
        }
    }

    // ---------------------------------------------------------------- vector arithmetic

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Fipr(float[] f, int d, int a, int b) =>
        f[d] = Vector128.Dot(Vector128.Create(f.AsSpan(a, 4)), Vector128.Create(f.AsSpan(b, 4)));

    /// <summary>FTRV: FVn = XMTRX x FVn, XMTRX being XF0-15 (S[16..31]) by columns.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Ftrv(float[] f, int d)
    {
        var r = Vector128.Create(f.AsSpan(16, 4)) * f[d] + Vector128.Create(f.AsSpan(20, 4)) * f[d + 1]
            + Vector128.Create(f.AsSpan(24, 4)) * f[d + 2] + Vector128.Create(f.AsSpan(28, 4)) * f[d + 3];
        r.CopyTo(f.AsSpan(d, 4));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Vec(Vector128<float>[] v, UopKind k, int d, int a, int b, int c)
    {
        switch (k)
        {
            case UopKind.VAdd: v[d] = v[a] + v[b]; break;
            case UopKind.VSub: v[d] = v[a] - v[b]; break;
            case UopKind.VMul: v[d] = v[a] * v[b]; break;
            case UopKind.VMadd: v[d] = v[c] + v[a] * v[b]; break;
            case UopKind.VMulAcc: v[c] = v[a] * v[b]; break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Quad(CpuState s, UopKind k, int d, int a, int b)
    {
        ulong[] r = s.R, h = s.RHi;
        ulong al = r[a], ah = a < 32 ? h[a] : 0, bl = r[b], bh = b < 32 ? h[b] : 0, lo, hi;
        switch (k)
        {
            case UopKind.QAnd: lo = al & bl; hi = ah & bh; break;
            case UopKind.QOr: lo = al | bl; hi = ah | bh; break;
            case UopKind.QXor: lo = al ^ bl; hi = ah ^ bh; break;
            default:
                var x = Vector128.Create(al, ah).AsUInt32();
                var y = Vector128.Create(bl, bh).AsUInt32();
                var z = (k == UopKind.QAddW ? x + y : x - y).AsUInt64();
                lo = z.GetElement(0);
                hi = z.GetElement(1);
                break;
        }
        if (d < 32) { r[d] = lo; h[d] = hi; }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<double> RoundSingle(Vector128<double> x) => Vector128.WidenLower(Vector128.Narrow(x, x));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Paired(Vector128<double>[] p, UopKind k, int d, int a, int b, int c)
    {
        p[d] = k switch
        {
            UopKind.PAdd => RoundSingle(p[a] + p[b]),
            UopKind.PSub => RoundSingle(p[a] - p[b]),
            UopKind.PMul => RoundSingle(p[a] * p[b]),
            _ => RoundSingle(p[a] * p[b] + p[c]),
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Ror32(uint x, int n) => BitOperations.RotateRight(x, n & 31);
}
