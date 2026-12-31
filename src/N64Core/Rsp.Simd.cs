using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace N64Core;

/// <summary>
/// The vector unit on the host's SIMD (SSE2 and SSSE3): the eight lanes of a register are one 128-bit vector, the element
/// field is a byte shuffle, and the 48-bit accumulators are three vectors of 16-bit parts added with their carries. The
/// multiplies, the multiply-accumulates and their clamps, the adds and subtracts, the compares, the clips (VCH, VCL, VCR),
/// VMRG, VABS, VSAR and the logic operations run here; the rest (and every operation on a host without SSSE3) run lane by
/// lane in <c>Rsp.Vector.cs</c>, which is the reference: n64test runs both on random registers and compares every bit.
/// </summary>
public sealed partial class Rsp
{
    /// <summary>The host has the instructions the SIMD path uses.</summary>
    public static readonly bool SimdSupported = Ssse3.IsSupported;

    /// <summary>Use the SIMD path (off: every vector operation lane by lane, for the comparison in the tests).</summary>
    [NonState] public bool UseSimd = SimdSupported;

    // the byte shuffle of each element field value: lane i takes lane ElementMap[e * 8 + i]
    static readonly Vector128<byte>[] ElementShuffle = BuildShuffles();
    // the lanes of an eight-bit flag field as masks (all ones where the bit is set)
    static readonly Vector128<short>[] FlagLanes = BuildFlagLanes();

    static Vector128<byte>[] BuildShuffles()
    {
        var t = new Vector128<byte>[16];
        var map = BuildElements(); // not ElementMap: the partial files' static fields have no order between them
        Span<byte> b = stackalloc byte[16];
        for (int e = 0; e < 16; e++)
        {
            for (int i = 0; i < 8; i++)
            {
                int src = map[e * 8 + i];
                b[i * 2] = (byte)(src * 2);
                b[i * 2 + 1] = (byte)(src * 2 + 1);
            }
            t[e] = Vector128.Create((ReadOnlySpan<byte>)b);
        }
        return t;
    }

    static Vector128<short>[] BuildFlagLanes()
    {
        var t = new Vector128<short>[256];
        Span<short> l = stackalloc short[8];
        for (int f = 0; f < 256; f++)
        {
            for (int i = 0; i < 8; i++) l[i] = (short)(((f >> i) & 1) != 0 ? -1 : 0);
            t[f] = Vector128.Create((ReadOnlySpan<short>)l);
        }
        return t;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    Vector128<short> VReg(int v) => Vector128.Create((ReadOnlySpan<ushort>)V.AsSpan(v * 8, 8)).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<short> Load(ushort[] a) => Vector128.Create((ReadOnlySpan<ushort>)a).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Store(Vector128<short> v, ushort[] a) => v.AsUInt16().CopyTo(a);

    /// <summary>The eight lanes' sign bits (or any mask's) as an eight-bit field.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Bits(Vector128<short> mask) => Sse2.MoveMask(Sse2.PackSignedSaturate(mask, mask).AsByte()) & 0xFF;

    /// <summary>The carry out of bit 15 of <paramref name="a"/> + <paramref name="b"/> (+ a carry in) = <paramref name="sum"/>, as 0 or 1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<short> Carry(Vector128<short> a, Vector128<short> b, Vector128<short> sum) =>
        Sse2.ShiftRightLogical((a & b) | ((a | b) & ~sum), 15);

    /// <summary>The 48-bit add of (h, m, l) into the accumulator parts, wrapping at 48 bits.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Add48(ref Vector128<short> ah, ref Vector128<short> am, ref Vector128<short> al,
        Vector128<short> h, Vector128<short> m, Vector128<short> l)
    {
        var sl = al + l;
        var cl = Carry(al, l, sl);
        var sm = am + m + cl;
        var cm = Carry(am, m, sm);
        ah = ah + h + cm;
        am = sm;
        al = sl;
    }

    /// <summary>The signed clamp of bits 47-16 (high:middle) to 16 bits.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<short> ClampSigned(Vector128<short> h, Vector128<short> m) =>
        Sse2.PackSignedSaturate(Sse2.UnpackLow(m, h).AsInt32(), Sse2.UnpackHigh(m, h).AsInt32());

    /// <summary>VMULU / VMACU's clamp: below zero 0, above 7FFFh FFFFh.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<short> ClampUnsigned(Vector128<short> h, Vector128<short> m)
    {
        var sat = ClampSigned(h, m);
        var max = Vector128.Create((short)0x7FFF);
        // the clamp gave 7FFFh for every value from 7FFFh up: only 7FFFh itself stays
        var big = Vector128.Equals(sat, max) & ~(Vector128.Equals(h, Vector128<short>.Zero) & Vector128.Equals(m, max));
        return (sat | big) & ~Sse2.ShiftRightArithmetic(h, 15);
    }

    /// <summary>The low clamp (VMADL, VMADN): the low part when high:middle fits 16 signed bits, else 0 or FFFFh by its sign.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<short> ClampLow(Vector128<short> h, Vector128<short> m, Vector128<short> l)
    {
        var fits = Vector128.Equals(h, Sse2.ShiftRightArithmetic(m, 15));
        return Vector128.ConditionalSelect(fits, l, ~Sse2.ShiftRightArithmetic(h, 15));
    }

    /// <summary>The high half of signed x unsigned products.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<short> MulHighSignedUnsigned(Vector128<short> s, Vector128<short> u) =>
        Sse2.MultiplyHigh(s.AsUInt16(), u.AsUInt16()).AsInt16() - (Sse2.ShiftRightArithmetic(s, 15) & u);

    /// <summary>Lanes widened to 32 bits (low four, high four) for the sums that must not wrap.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static (Vector128<int> Lo, Vector128<int> Hi) Widen(Vector128<short> v)
    {
        var sign = Sse2.ShiftRightArithmetic(v, 15);
        return (Sse2.UnpackLow(v, sign).AsInt32(), Sse2.UnpackHigh(v, sign).AsInt32());
    }

    /// <summary>Runs one COP2 vector operation on the path <see cref="UseSimd"/> picks (the tests).</summary>
    public void RunVectorOp(uint instr) => VectorOp(instr);

    /// <summary>Runs <paramref name="instr"/> on the SIMD path; false for an operation it leaves to the scalar one.</summary>
    bool VectorOpSimd(uint instr)
    {
        int e = (int)(instr >> 21) & 15, vt = (int)(instr >> 16) & 31, vs = (int)(instr >> 11) & 31, vd = (int)(instr >> 6) & 31;
        int fn = (int)(instr & 0x3F);
        if (fn is 0x02 or 0x03 or 0x0A or 0x0B || fn >= 0x2E) return false; // the rounding and MPEG ops, divides, VMOV, VNOP
        if (fn is > 0x15 and < 0x1D or 0x12 or 0x1E or 0x1F) return false; // the unused opcodes
        var s = VReg(vs);
        var t = Ssse3.Shuffle(VReg(vt).AsByte(), ElementShuffle[e]).AsInt16();
        Vector128<short> r;
        switch (fn)
        {
            case 0x00: case 0x01: case 0x08: case 0x09: // VMULF VMULU VMACF VMACU: s x t x 2 (+ 8000h when not accumulating)
                {
                    var hi = Sse2.MultiplyHigh(s, t);
                    var lo = Sse2.MultiplyLow(s, t);
                    var ph = Sse2.ShiftRightArithmetic(hi, 15);
                    var pm = Sse2.ShiftLeftLogical(hi, 1) | Sse2.ShiftRightLogical(lo, 15);
                    var pl = Sse2.ShiftLeftLogical(lo, 1);
                    Vector128<short> ah, am, al;
                    if (fn < 8) { ah = am = Vector128<short>.Zero; al = Vector128.Create(unchecked((short)0x8000)); }
                    else { ah = Load(AccHi); am = Load(AccMid); al = Load(AccLo); }
                    Add48(ref ah, ref am, ref al, ph, pm, pl);
                    Store(ah, AccHi); Store(am, AccMid); Store(al, AccLo);
                    r = (fn & 1) == 0 ? ClampSigned(ah, am) : ClampUnsigned(ah, am);
                    break;
                }
            case 0x04: // VMUDL: the high half of unsigned x unsigned
                {
                    var p = Sse2.MultiplyHigh(s.AsUInt16(), t.AsUInt16()).AsInt16();
                    Store(Vector128<short>.Zero, AccHi); Store(Vector128<short>.Zero, AccMid); Store(p, AccLo);
                    r = p;
                    break;
                }
            case 0x0C: // VMADL
                {
                    var p = Sse2.MultiplyHigh(s.AsUInt16(), t.AsUInt16()).AsInt16();
                    var ah = Load(AccHi); var am = Load(AccMid); var al = Load(AccLo);
                    Add48(ref ah, ref am, ref al, Vector128<short>.Zero, Vector128<short>.Zero, p);
                    Store(ah, AccHi); Store(am, AccMid); Store(al, AccLo);
                    r = ClampLow(ah, am, al);
                    break;
                }
            case 0x05: case 0x0D: case 0x06: case 0x0E: // VMUDM VMADM (signed x unsigned), VMUDN VMADN (unsigned x signed)
                {
                    bool mid = (fn & 3) == 1;
                    var hi = mid ? MulHighSignedUnsigned(s, t) : MulHighSignedUnsigned(t, s);
                    var lo = Sse2.MultiplyLow(s, t);
                    var ph = Sse2.ShiftRightArithmetic(hi, 15);
                    Vector128<short> ah, am, al;
                    if (fn < 8) { ah = ph; am = hi; al = lo; }
                    else
                    {
                        ah = Load(AccHi); am = Load(AccMid); al = Load(AccLo);
                        Add48(ref ah, ref am, ref al, ph, hi, lo);
                    }
                    Store(ah, AccHi); Store(am, AccMid); Store(al, AccLo);
                    r = mid ? ClampSigned(ah, am) : ClampLow(ah, am, al);
                    break;
                }
            case 0x07: case 0x0F: // VMUDH VMADH: the signed product into bits 47-16
                {
                    var hi = Sse2.MultiplyHigh(s, t);
                    var lo = Sse2.MultiplyLow(s, t);
                    Vector128<short> ah, am, al;
                    if (fn == 7) { ah = hi; am = lo; al = Vector128<short>.Zero; }
                    else
                    {
                        ah = Load(AccHi); am = Load(AccMid); al = Load(AccLo);
                        var sm = am + lo;
                        ah = ah + hi + Carry(am, lo, sm);
                        am = sm;
                    }
                    Store(ah, AccHi); Store(am, AccMid); Store(al, AccLo);
                    r = ClampSigned(ah, am);
                    break;
                }
            case 0x10: case 0x11: // VADD VSUB: with VCO's carry, clamped; the accumulator takes the wrapped sum
                {
                    var c = FlagLanes[Vco & 0xFF] & Vector128.Create((short)1);
                    var (s0, s1) = Widen(s);
                    var (t0, t1) = Widen(t);
                    var (c0, c1) = Widen(c);
                    Vector128<int> r0, r1;
                    if (fn == 0x10) { r0 = s0 + t0 + c0; r1 = s1 + t1 + c1; }
                    else { r0 = s0 - t0 - c0; r1 = s1 - t1 - c1; }
                    Store(fn == 0x10 ? s + t + c : s - t - c, AccLo);
                    r = Sse2.PackSignedSaturate(r0, r1);
                    Vco = 0;
                    break;
                }
            case 0x13: // VABS
                {
                    var neg = Sse2.ShiftRightArithmetic(s, 15);
                    var zero = Vector128.Equals(s, Vector128<short>.Zero);
                    var keep = t & ~zero;
                    Store(Vector128.ConditionalSelect(neg, Vector128<short>.Zero - t, keep), AccLo);
                    r = Vector128.ConditionalSelect(neg, Sse2.SubtractSaturate(Vector128<short>.Zero, t), keep);
                    break;
                }
            case 0x14: // VADDC: unsigned, the carries to VCO
                {
                    r = s + t;
                    Store(r, AccLo);
                    Vco = (ushort)Bits(-Carry(s, t, r));
                    break;
                }
            case 0x15: // VSUBC: the borrows to VCO's low half, the lanes not equal to its high half
                {
                    r = s - t;
                    Store(r, AccLo);
                    var bias = Vector128.Create(unchecked((short)0x8000));
                    var borrow = Vector128.LessThan(s ^ bias, t ^ bias);
                    var ne = ~Vector128.Equals(r, Vector128<short>.Zero);
                    Vco = (ushort)(Bits(borrow) | Bits(ne) << 8);
                    break;
                }
            case 0x1D: // VSAR
                r = e switch { 8 => Load(AccHi), 9 => Load(AccMid), 10 => Load(AccLo), _ => Vector128<short>.Zero };
                break;
            case 0x20: case 0x21: case 0x22: case 0x23: // VLT VEQ VNE VGE
                {
                    var eq = Vector128.Equals(s, t);
                    var co = FlagLanes[Vco & 0xFF];
                    var ne = FlagLanes[Vco >> 8];
                    var c = fn switch
                    {
                        0x20 => Vector128.LessThan(s, t) | (eq & co & ne),
                        0x21 => eq & ~ne,
                        0x22 => ~eq | ne,
                        _ => Vector128.GreaterThan(s, t) | (eq & ~(co & ne)),
                    };
                    r = Vector128.ConditionalSelect(c, s, t);
                    Store(r, AccLo);
                    Vcc = (ushort)Bits(c);
                    Vco = 0;
                    break;
                }
            case 0x24: r = Vcl(s, t); break;
            case 0x25: r = Vch(s, t); break;
            case 0x26: r = Vcr(s, t); break;
            case 0x27: // VMRG
                r = Vector128.ConditionalSelect(FlagLanes[Vcc & 0xFF], s, t);
                Store(r, AccLo);
                break;
            default: // 0x28-0x2D: VAND VNAND VOR VNOR VXOR VNXOR
                r = fn switch
                {
                    0x28 => s & t,
                    0x29 => ~(s & t),
                    0x2A => s | t,
                    0x2B => ~(s | t),
                    0x2C => s ^ t,
                    _ => ~(s ^ t),
                };
                Store(r, AccLo);
                break;
        }
        r.AsUInt16().CopyTo(V.AsSpan(vd * 8, 8));
        return true;
    }

    /// <summary>VCH: the high halves of a double-precision clip (or a single-precision one), setting VCO, VCC and VCE.</summary>
    Vector128<short> Vch(Vector128<short> s, Vector128<short> t)
    {
        // with the signs different s + t cannot overflow 16 bits, with them equal s - t cannot
        var sign = Sse2.ShiftRightArithmetic(s ^ t, 15);
        var sum = s + t;
        var diff = s - t;
        var zero = Vector128<short>.Zero;
        var tNeg = Sse2.ShiftRightArithmetic(t, 15);
        var minus1 = Vector128.Equals(sum, Vector128.Create((short)-1));
        var ge = Vector128.ConditionalSelect(sign, tNeg, ~Sse2.ShiftRightArithmetic(diff, 15));
        var le = Vector128.ConditionalSelect(sign, ~Vector128.GreaterThan(sum, zero), tNeg);
        var vce = sign & minus1;
        var ne = Vector128.ConditionalSelect(sign, ~Vector128.Equals(sum, zero) & ~minus1, ~Vector128.Equals(diff, zero));
        var r = Vector128.ConditionalSelect(sign, Vector128.ConditionalSelect(le, zero - t, s), Vector128.ConditionalSelect(ge, t, s));
        Vco = (ushort)(Bits(sign) | Bits(ne) << 8);
        Vcc = (ushort)(Bits(le) | Bits(ge) << 8);
        Vce = (byte)Bits(vce);
        Store(r, AccLo);
        return r;
    }

    /// <summary>VCL: the low halves of a double-precision clip, after VCH set the flags for the high halves.</summary>
    Vector128<short> Vcl(Vector128<short> s, Vector128<short> t)
    {
        var sign = FlagLanes[Vco & 0xFF];
        var ne = FlagLanes[Vco >> 8];
        var vce = FlagLanes[Vce];
        var leOld = FlagLanes[Vcc & 0xFF];
        var geOld = FlagLanes[Vcc >> 8];
        var sum = s + t;
        var carry = Sse2.ShiftRightArithmetic((s & t) | ((s | t) & ~sum), 15);
        var zero = Vector128.Equals(sum, Vector128<short>.Zero);
        var leNew = Vector128.ConditionalSelect(vce, ~carry | zero, zero & ~carry);
        var bias = Vector128.Create(unchecked((short)0x8000));
        var geNew = ~Vector128.LessThan(s ^ bias, t ^ bias);
        var le = Vector128.ConditionalSelect(sign & ~ne, leNew, leOld);
        var ge = Vector128.ConditionalSelect(~sign & ~ne, geNew, geOld);
        var r = Vector128.ConditionalSelect(sign, Vector128.ConditionalSelect(le, Vector128<short>.Zero - t, s), Vector128.ConditionalSelect(ge, t, s));
        Vcc = (ushort)(Bits(le) | Bits(ge) << 8);
        Vco = 0;
        Vce = 0;
        Store(r, AccLo);
        return r;
    }

    /// <summary>VCR: a single-precision clip in ones' complement.</summary>
    Vector128<short> Vcr(Vector128<short> s, Vector128<short> t)
    {
        var sign = Sse2.ShiftRightArithmetic(s ^ t, 15);
        var tNeg = Sse2.ShiftRightArithmetic(t, 15);
        var le = Vector128.ConditionalSelect(sign, Sse2.ShiftRightArithmetic(s + t, 15), tNeg);
        var ge = Vector128.ConditionalSelect(sign, tNeg, ~Sse2.ShiftRightArithmetic(s - t, 15));
        var r = Vector128.ConditionalSelect(sign, Vector128.ConditionalSelect(le, ~t, s), Vector128.ConditionalSelect(ge, t, s));
        Vcc = (ushort)(Bits(le) | Bits(ge) << 8);
        Vco = 0;
        Vce = 0;
        Store(r, AccLo);
        return r;
    }
}
