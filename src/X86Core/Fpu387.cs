namespace X86Core;

/// <summary>
/// The 80387's registers: the eight-register stack, control, status and tag words. Values are held as IEEE doubles (53-bit
/// significands; the 387's 64-bit extended precision is rounded to double inside, and converted exactly to and from the 80-bit
/// memory format). The instructions are run by <see cref="Cpu386"/> (they need its addressing); exceptions are always handled
/// in the masked way (flags set, the default result delivered), which is what the FM Towns software relies on (Intel 80387
/// Programmer's Reference Manual).
/// </summary>
public sealed class Fpu387
{
    /// <summary>Physical registers R0-R7 (ST(i) is R[(TOP + i) and 7]).</summary>
    public readonly double[] R = new double[8];
    /// <summary>Per physical register: empty.</summary>
    public readonly bool[] Empty = new bool[8];
    /// <summary>Control word (precision, rounding, exception masks).</summary>
    public ushort Control;
    /// <summary>Status word without TOP (bits 11-13 are kept in <see cref="Top"/>).</summary>
    public ushort Status;
    /// <summary>Top-of-stack pointer.</summary>
    public int Top;

    /// <summary>Status word bits.</summary>
    public const ushort IE = 1, DE = 2, ZE = 4, OE = 8, UE = 0x10, PE = 0x20, SFlag = 0x40, ES = 0x80,
        C0 = 0x100, C1 = 0x200, C2 = 0x400, C3 = 0x4000, Busy = 0x8000;

    /// <summary>FNINIT: control 037Fh (all exceptions masked, extended precision, round to nearest), status and tags cleared.</summary>
    public void Init()
    {
        Control = 0x37F;
        Status = 0;
        Top = 0;
        for (int i = 0; i < 8; i++) { Empty[i] = true; R[i] = 0; }
    }

    /// <summary>The status word as FSTSW stores it.</summary>
    public ushort StatusWord => (ushort)((Status & ~0x3800 & ~Busy) | (Top << 11) | ((Status & ES) != 0 ? Busy : 0));

    /// <summary>Sets the status word (FLDENV / FRSTOR).</summary>
    public void SetStatusWord(ushort v)
    {
        Top = (v >> 11) & 7;
        Status = (ushort)(v & ~0x3800 & ~Busy);
    }

    /// <summary>The tag word: per register 00 valid, 01 zero, 10 special (NaN, infinity, denormal), 11 empty.</summary>
    public ushort TagWord
    {
        get
        {
            int t = 0;
            for (int i = 0; i < 8; i++)
            {
                int tag;
                if (Empty[i]) tag = 3;
                else if (R[i] == 0) tag = 1;
                else if (!double.IsFinite(R[i]) || double.IsSubnormal(R[i])) tag = 2;
                else tag = 0;
                t |= tag << (2 * i);
            }
            return (ushort)t;
        }
    }

    /// <summary>Sets the empty bits from a tag word (the other tag values follow from the contents).</summary>
    public void SetTagWord(ushort v)
    {
        for (int i = 0; i < 8; i++) Empty[i] = ((v >> (2 * i)) & 3) == 3;
    }

    /// <summary>The rounding control (0 nearest, 1 down, 2 up, 3 toward zero).</summary>
    public int Rounding => (Control >> 10) & 3;

    /// <summary>Records exception flags; an exception that is not masked also sets ES (the error summary).</summary>
    public void Raise(ushort flags)
    {
        Status |= flags;
        if ((flags & ~Control & 0x3F) != 0) Status |= ES;
    }

    /// <summary>The 80-bit form of <paramref name="v"/>: significand with its explicit integer bit, and sign + 15-bit exponent.</summary>
    public static void ToExtended(double v, out ulong mantissa, out ushort signExp)
    {
        ulong bits = (ulong)BitConverter.DoubleToInt64Bits(v);
        ushort sign = (ushort)((bits >> 48) & 0x8000);
        int exp = (int)(bits >> 52) & 0x7FF;
        ulong frac = bits & 0xFFFFFFFFFFFFF;
        if (exp == 0)
        {
            if (frac == 0) { mantissa = 0; signExp = sign; return; }
            // a double denormal is a normal extended number
            int shift = System.Numerics.BitOperations.LeadingZeroCount(frac) - 11;
            frac <<= shift;
            exp = 1 - shift;
            mantissa = (frac | 1UL << 52) << 11;
            signExp = (ushort)(sign | (exp - 1023 + 16383));
            return;
        }
        if (exp == 0x7FF)
        {
            mantissa = 1UL << 63 | frac << 11;
            signExp = (ushort)(sign | 0x7FFF);
            return;
        }
        mantissa = (1UL << 63) | (frac << 11);
        signExp = (ushort)(sign | (exp - 1023 + 16383));
    }

    /// <summary>The double nearest an 80-bit value (round to nearest even; out of range becomes infinity or zero).</summary>
    public static double FromExtended(ulong mantissa, ushort signExp)
    {
        bool neg = (signExp & 0x8000) != 0;
        int exp = signExp & 0x7FFF;
        if (exp == 0x7FFF)
        {
            if ((mantissa & 0x7FFFFFFFFFFFFFFF) == 0) return neg ? double.NegativeInfinity : double.PositiveInfinity;
            return double.NaN;
        }
        if (mantissa == 0) return neg ? -0.0 : 0.0;
        // value = mantissa * 2^(exp - 16383 - 63)
        int e = exp - 16383 - 63;
        if (exp == 0) e = 1 - 16383 - 63;
        double r = ScaleExact(mantissa, e);
        return neg ? -r : r;
    }

    /// <summary><paramref name="m"/> x 2^<paramref name="e"/>, rounded once to double.</summary>
    static double ScaleExact(ulong m, int e)
    {
        int lz = System.Numerics.BitOperations.LeadingZeroCount(m);
        m <<= lz;
        e -= lz;
        // m has its top bit set: keep 53 bits, round on the rest
        ulong keep = m >> 11;
        ulong rest = m & 0x7FF;
        if (rest > 0x400 || rest == 0x400 && (keep & 1) != 0)
        {
            keep++;
            if (keep == 1UL << 53) { keep >>= 1; e++; }
        }
        return Math.ScaleB(keep, e + 11);
    }
}
