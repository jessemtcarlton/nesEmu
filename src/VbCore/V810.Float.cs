namespace VbCore;

// Floating point (IEEE 754 single, round to nearest as TKCW fixes it). Reserved operands (NaN, infinity, non-zero denormals)
// raise FRO; invalid operations, zero division and overflow raise their exceptions (FIV / FZD / FOV, TKCW enables these
// three); underflow gives zero with FUD and precision loss sets FPR, both without exceptions. Flags are set before the exception;
// on an exception the destination register keeps its value.
public sealed partial class V810
{
    const float MinNormal = 1.17549435E-38f;

    static bool Reserved(uint bits)
    {
        uint e = (bits >> 23) & 0xFF;
        return e == 0xFF || (e == 0 && (bits & 0x7FFFFF) != 0);
    }

    void SetFloatFlags(uint bits) =>
        Psw = (Psw & ~(FlagZ | FlagS | FlagOV | FlagCY)) | ((bits & 0x7FFFFFFF) == 0 ? FlagZ : 0) | (bits >> 31 << 1) | (bits >> 31 << 3);

    void FloatException(uint flag, uint code, uint pc)
    {
        Psw |= flag;
        PC = pc;
        Raise(code, 0xFFFFFF60, pc, -1);
    }

    /// <summary>One floating-point instruction (sub-opcode of Format VII); returns its cycles.</summary>
    int Float(int sub, int r1, int r2, uint pc)
    {
        uint a = R[r2], b = R[r1];
        switch (sub)
        {
            case 0x02:
            {
                // CVT.WS
                int v = (int)b;
                float f = v;
                if ((double)f != v) Psw |= FlagFPR;
                uint bits = BitConverter.SingleToUInt32Bits(f);
                R[r2] = bits;
                SetFloatFlags(bits);
                return 16;
            }
            case 0x03:
            case 0x0B:
            {
                // CVT.SW (round to nearest) and TRNC.SW (toward zero)
                if (Reserved(b)) { FloatException(FlagFRO, 0xFF60, pc); return 9; }
                double f = BitConverter.UInt32BitsToSingle(b);
                double w = sub == 0x03 ? Math.Round(f, MidpointRounding.ToEven) : Math.Truncate(f);
                if (w > int.MaxValue || w < int.MinValue) { FloatException(FlagFIV, 0xFF70, pc); return 9; }
                if (w != f) Psw |= FlagFPR;
                uint r = (uint)(int)w;
                R[r2] = r;
                Psw = (Psw & ~(FlagZ | FlagS | FlagOV)) | (r == 0 ? FlagZ : 0) | (r >> 31 << 1);
                return 14;
            }
        }
        if (Reserved(a) || Reserved(b)) { FloatException(FlagFRO, 0xFF60, pc); return 7; }
        float fa = BitConverter.UInt32BitsToSingle(a), fb = BitConverter.UInt32BitsToSingle(b);
        float res;
        bool inexact;
        int cycles;
        switch (sub)
        {
            case 0x00:
            {
                // CMPF.S: flags of reg2 - reg1 without the subtraction's rounding or overflow
                bool lt = fa < fb;
                Psw = (Psw & ~(FlagZ | FlagS | FlagOV | FlagCY)) | (fa == fb ? FlagZ : 0) | (lt ? FlagS | FlagCY : 0);
                return 7;
            }
            case 0x04:
                res = fa + fb;
                inexact = (double)res - fa != fb || (double)res - fb != fa;
                cycles = 9;
                break;
            case 0x05:
                res = fa - fb;
                inexact = (double)fa - res != fb || (double)res + fb != fa;
                cycles = 12;
                break;
            case 0x06:
                res = fa * fb;
                inexact = (double)fa * fb != res;
                cycles = 8;
                break;
            default:
                if (fb == 0)
                {
                    if (fa == 0) FloatException(FlagFIV, 0xFF70, pc);
                    else FloatException(FlagFZD, 0xFF68, pc);
                    return 44;
                }
                res = fa / fb;
                inexact = (double)res * fb != fa;
                cycles = 44;
                break;
        }
        if (float.IsInfinity(res)) { FloatException(FlagFOV, 0xFF64, pc); return cycles; }
        if ((res != 0 && Math.Abs(res) < MinNormal) || (res == 0 && inexact))
        {
            Psw |= FlagFUD;
            res = 0;
        }
        else if (inexact) Psw |= FlagFPR;
        uint rb = BitConverter.SingleToUInt32Bits(res);
        R[r2] = rb;
        SetFloatFlags(rb);
        return cycles;
    }
}
