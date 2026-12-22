using NesCore;

namespace X86Core;

// The coprocessor (ESC, D8-DF) instructions, run on the 80387 state in Fpu.
public sealed partial class Cpu386
{
    const double Indefinite = double.NaN;

    [NonState] readonly uint[] _env = new uint[7];

    double St(int i) => Fpu.R[(Fpu.Top + i) & 7];

    void SetSt(int i, double v)
    {
        int p = (Fpu.Top + i) & 7;
        Fpu.R[p] = v;
        Fpu.Empty[p] = false;
    }

    bool StEmpty(int i) => Fpu.Empty[(Fpu.Top + i) & 7];

    void FPush(double v)
    {
        int p = (Fpu.Top - 1) & 7;
        if (!Fpu.Empty[p])
        {
            Fpu.Raise(Fpu387.IE | Fpu387.SFlag);
            Fpu.Status |= Fpu387.C1;
            v = Indefinite;
        }
        Fpu.Top = p;
        Fpu.R[p] = v;
        Fpu.Empty[p] = false;
    }

    void FPop()
    {
        Fpu.Empty[Fpu.Top] = true;
        Fpu.Top = (Fpu.Top + 1) & 7;
    }

    /// <summary>ST(i) as an operand: an empty register is a stack underflow (IE, SF) and reads as the indefinite NaN.</summary>
    double Operand(int i)
    {
        if (StEmpty(i))
        {
            Fpu.Raise(Fpu387.IE | Fpu387.SFlag);
            Fpu.Status &= unchecked((ushort)~Fpu387.C1);
            return Indefinite;
        }
        return St(i);
    }

    /// <summary>FADD FMUL - - FSUB FSUBR FDIV FDIVR (reg-field order) of <paramref name="a"/> and <paramref name="b"/>.</summary>
    double Arith(int op, double a, double b)
    {
        double r;
        switch (op)
        {
            case 0: r = a + b; Cycles += 23; break;
            case 1: r = a * b; Cycles += 29; break;
            case 4: r = a - b; Cycles += 24; break;
            case 5: r = b - a; Cycles += 24; break;
            case 6:
                if (b == 0 && !double.IsNaN(a)) Fpu.Raise(a == 0 ? Fpu387.IE : Fpu387.ZE);
                r = a / b; Cycles += 88; break;
            default:
                if (a == 0 && !double.IsNaN(b)) Fpu.Raise(b == 0 ? Fpu387.IE : Fpu387.ZE);
                r = b / a; Cycles += 88; break;
        }
        if (double.IsNaN(r) && !double.IsNaN(a) && !double.IsNaN(b)) Fpu.Raise(Fpu387.IE);
        return r;
    }

    void Compare(double a, double b, bool unordered)
    {
        ushort s = (ushort)(Fpu.Status & ~(Fpu387.C0 | Fpu387.C2 | Fpu387.C3 | Fpu387.C1));
        if (double.IsNaN(a) || double.IsNaN(b))
        {
            s |= Fpu387.C0 | Fpu387.C2 | Fpu387.C3;
            if (!unordered) s |= Fpu387.IE;
        }
        else if (a < b) s |= Fpu387.C0;
        else if (a == b) s |= Fpu387.C3;
        Fpu.Status = s;
        Cycles += 24;
    }

    // ------------------------------------------------------------- memory operands

    double ReadReal32() => BitConverter.Int32BitsToSingle((int)Read32(_eaSeg, _ea));
    double ReadReal64() => BitConverter.Int64BitsToDouble((long)(Read32(_eaSeg, _ea) | (ulong)Read32(_eaSeg, Off(_ea, 4)) << 32));

    double ReadReal80(uint ea)
    {
        ulong m = Read32(_eaSeg, ea) | (ulong)Read32(_eaSeg, Off(ea, 4)) << 32;
        ushort se = Read16(_eaSeg, Off(ea, 8));
        return Fpu387.FromExtended(m, se);
    }

    void WriteReal80(uint ea, double v)
    {
        Fpu387.ToExtended(v, out ulong m, out ushort se);
        CheckWrite(_eaSeg, ea, 10);
        Write32(_eaSeg, ea, (uint)m);
        Write32(_eaSeg, Off(ea, 4), (uint)(m >> 32));
        Write16(_eaSeg, Off(ea, 8), se);
    }

    void WriteReal64(double v)
    {
        ulong b = (ulong)BitConverter.DoubleToInt64Bits(v);
        CheckWrite(_eaSeg, _ea, 8);
        Write32(_eaSeg, _ea, (uint)b);
        Write32(_eaSeg, Off(_ea, 4), (uint)(b >> 32));
    }

    double RoundInt(double v) => Fpu.Rounding switch
    {
        0 => Math.Round(v, MidpointRounding.ToEven),
        1 => Math.Floor(v),
        2 => Math.Ceiling(v),
        _ => Math.Truncate(v),
    };

    /// <summary>A value rounded to an integer of <paramref name="bits"/> bits; out of range or NaN is the integer indefinite
    /// (the most negative value) with IE.</summary>
    long ToInt(double v, int bits)
    {
        double r = RoundInt(v);
        double lim = Math.ScaleB(1.0, bits - 1);
        if (double.IsNaN(r) || r >= lim || r < -lim)
        {
            Fpu.Raise(Fpu387.IE);
            return bits == 64 ? long.MinValue : -(1L << (bits - 1));
        }
        if (r != v) Fpu.Raise(Fpu387.PE);
        return (long)r;
    }

    // ------------------------------------------------------------- dispatch

    void Esc(int op)
    {
        ModRM();
        if ((Cr0 & (CrEM | CrTS)) != 0) throw Exc(7);
        if (!HasFpu) { Cycles += 2; return; }
        if (_mod != 3) EscMem(op, _reg);
        else EscReg(op, _reg, _rm);
    }

    void EscMem(int op, int sub)
    {
        switch (op)
        {
            case 0xD8: FArithMem(sub, ReadReal32()); break;
            case 0xDA: FArithMem(sub, (int)Read32(_eaSeg, _ea)); break;
            case 0xDC: FArithMem(sub, ReadReal64()); break;
            case 0xDE: FArithMem(sub, (short)Read16(_eaSeg, _ea)); break;
            case 0xD9:
                switch (sub)
                {
                    case 0: FPush(ReadReal32()); Cycles += 20; break;
                    case 2: Write32(_eaSeg, _ea, (uint)BitConverter.SingleToInt32Bits((float)Operand(0))); Cycles += 44; break;
                    case 3: Write32(_eaSeg, _ea, (uint)BitConverter.SingleToInt32Bits((float)Operand(0))); FPop(); Cycles += 44; break;
                    case 4: LoadEnv(_ea); Cycles += 71; break;
                    case 5: Fpu.Control = (ushort)(Read16(_eaSeg, _ea) | 0x40); Cycles += 19; break;
                    case 6: StoreEnv(_ea); Fpu.Control |= 0x3F; Cycles += 103; break;
                    case 7: Write16(_eaSeg, _ea, Fpu.Control); Cycles += 15; break;
                    default: throw Ud();
                }
                break;
            case 0xDB:
                switch (sub)
                {
                    case 0: FPush((int)Read32(_eaSeg, _ea)); Cycles += 45; break;
                    case 2: Write32(_eaSeg, _ea, (uint)ToInt(Operand(0), 32)); Cycles += 79; break;
                    case 3: Write32(_eaSeg, _ea, (uint)ToInt(Operand(0), 32)); FPop(); Cycles += 79; break;
                    case 5: FPush(ReadReal80(_ea)); Cycles += 44; break;
                    case 7: WriteReal80(_ea, Operand(0)); FPop(); Cycles += 53; break;
                    default: throw Ud();
                }
                break;
            case 0xDD:
                switch (sub)
                {
                    case 0: FPush(ReadReal64()); Cycles += 25; break;
                    case 2: WriteReal64(Operand(0)); Cycles += 45; break;
                    case 3: WriteReal64(Operand(0)); FPop(); Cycles += 45; break;
                    case 4: Frstor(); Cycles += 308; break;
                    case 6: Fsave(); Cycles += 375; break;
                    case 7: Write16(_eaSeg, _ea, Fpu.StatusWord); Cycles += 15; break;
                    default: throw Ud();
                }
                break;
            default:
                switch (sub)
                {
                    case 0: FPush((short)Read16(_eaSeg, _ea)); Cycles += 61; break;
                    case 2: Write16(_eaSeg, _ea, (uint)ToInt(Operand(0), 16)); Cycles += 82; break;
                    case 3: Write16(_eaSeg, _ea, (uint)ToInt(Operand(0), 16)); FPop(); Cycles += 82; break;
                    case 4: FPush(ReadBcd()); Cycles += 266; break;
                    case 5: FPush((long)(Read32(_eaSeg, _ea) | (ulong)Read32(_eaSeg, Off(_ea, 4)) << 32)); Cycles += 56; break;
                    case 6: WriteBcd(Operand(0)); FPop(); Cycles += 512; break;
                    case 7:
                    {
                        ulong v = (ulong)ToInt(Operand(0), 64);
                        CheckWrite(_eaSeg, _ea, 8);
                        Write32(_eaSeg, _ea, (uint)v);
                        Write32(_eaSeg, Off(_ea, 4), (uint)(v >> 32));
                        FPop();
                        Cycles += 80;
                        break;
                    }
                    default: throw Ud();
                }
                break;
        }
    }

    void FArithMem(int sub, double m)
    {
        double a = Operand(0);
        if (sub is 2 or 3)
        {
            Compare(a, m, false);
            if (sub == 3) FPop();
            return;
        }
        SetSt(0, Arith(sub, a, m));
    }

    void EscReg(int op, int sub, int i)
    {
        switch (op)
        {
            case 0xD8:
                if (sub is 2 or 3) { Compare(Operand(0), Operand(i), false); if (sub == 3) FPop(); }
                else SetSt(0, Arith(sub, Operand(0), Operand(i)));
                break;
            case 0xDC:
                // DC /4../7 with a register: ST(i) = ST(i) op ST(0), with SUB/SUBR and DIV/DIVR swapped
                if (sub is 2 or 3) { Compare(Operand(0), Operand(i), false); if (sub == 3) FPop(); }
                else SetSt(i, Arith(sub ^ (sub >= 4 ? 1 : 0), Operand(i), Operand(0)));
                break;
            case 0xDE:
                if (sub == 3 && i == 1) { Compare(Operand(0), Operand(1), false); FPop(); FPop(); }
                else if (sub is 2 or 3) { Compare(Operand(0), Operand(i), false); FPop(); }
                else { SetSt(i, Arith(sub ^ (sub >= 4 ? 1 : 0), Operand(i), Operand(0))); FPop(); }
                break;
            case 0xD9: EscD9(sub, i); break;
            case 0xDA:
                if (sub == 5 && i == 1) { Compare(Operand(0), Operand(1), true); FPop(); FPop(); }
                else throw Ud();
                break;
            case 0xDB:
                if (sub != 4) throw Ud();
                switch (i)
                {
                    case 0: case 1: case 4: Cycles += 2; break;
                    case 2: Fpu.Status &= unchecked((ushort)~0x80FF); Cycles += 11; break;
                    case 3: Fpu.Init(); Cycles += 33; break;
                    default: throw Ud();
                }
                break;
            case 0xDD:
                switch (sub)
                {
                    case 0: Fpu.Empty[(Fpu.Top + i) & 7] = true; Cycles += 18; break;
                    case 1: Fxch(i); break;
                    case 2: SetSt(i, Operand(0)); Cycles += 11; break;
                    case 3: SetSt(i, Operand(0)); FPop(); Cycles += 12; break;
                    case 4: Compare(Operand(0), Operand(i), true); break;
                    case 5: Compare(Operand(0), Operand(i), true); FPop(); break;
                    default: throw Ud();
                }
                break;
            default:
                if (sub == 4 && i == 0) { SetR16(EAX, Fpu.StatusWord); Cycles += 13; }
                else if (sub == 0) { Fpu.Empty[(Fpu.Top + i) & 7] = true; FPop(); Cycles += 18; }
                else if (sub == 1) Fxch(i);
                else if (sub is 2 or 3) { SetSt(i, Operand(0)); FPop(); Cycles += 12; }
                else throw Ud();
                break;
        }
    }

    void Fxch(int i)
    {
        double t = Operand(0);
        SetSt(0, Operand(i));
        SetSt(i, t);
        Cycles += 18;
    }

    void EscD9(int sub, int i)
    {
        switch (sub)
        {
            case 0: FPush(Operand(i)); Cycles += 14; return;
            case 1: Fxch(i); return;
            case 2:
                if (i != 0) throw Ud();
                Cycles += 12;
                return;
            case 3: SetSt(i, Operand(0)); FPop(); Cycles += 12; return;
        }
        double x;
        switch ((sub << 3) | i)
        {
            case 0x20: SetSt(0, -Operand(0)); Cycles += 24; break;
            case 0x21: SetSt(0, Math.Abs(Operand(0))); Cycles += 22; break;
            case 0x24: Compare(Operand(0), 0.0, false); break;
            case 0x25: Fxam(); Cycles += 30; break;
            case 0x28: FPush(1.0); Cycles += 24; break;
            case 0x29: FPush(Math.Log2(10)); Cycles += 40; break;
            case 0x2A: FPush(Math.Log2(Math.E)); Cycles += 40; break;
            case 0x2B: FPush(Math.PI); Cycles += 40; break;
            case 0x2C: FPush(Math.Log10(2)); Cycles += 41; break;
            case 0x2D: FPush(Math.Log(2)); Cycles += 41; break;
            case 0x2E: FPush(0.0); Cycles += 20; break;
            case 0x30: SetSt(0, Math.Pow(2, Operand(0)) - 1); Cycles += 211; break;
            case 0x31: x = Operand(0); SetSt(1, Operand(1) * Math.Log2(x)); FPop(); Cycles += 120; break;
            case 0x32: SetSt(0, Math.Tan(Operand(0))); FPush(1.0); Fpu.Status &= unchecked((ushort)~Fpu387.C2); Cycles += 191; break;
            case 0x33: x = Operand(0); SetSt(1, Math.Atan2(Operand(1), x)); FPop(); Cycles += 314; break;
            case 0x34:
            {
                x = Operand(0);
                int e = x == 0 || !double.IsFinite(x) ? 0 : Math.ILogB(x);
                SetSt(0, x == 0 ? double.NegativeInfinity : e);
                FPush(x == 0 ? x : Math.ScaleB(x, -e));
                Cycles += 70;
                break;
            }
            case 0x35: Fprem(true); break;
            case 0x36: Fpu.Top = (Fpu.Top - 1) & 7; Cycles += 22; break;
            case 0x37: Fpu.Top = (Fpu.Top + 1) & 7; Cycles += 21; break;
            case 0x38: Fprem(false); break;
            case 0x39: x = Operand(0); SetSt(1, Operand(1) * Math.Log2(x + 1)); FPop(); Cycles += 257; break;
            case 0x3A:
                x = Operand(0);
                if (x < 0) Fpu.Raise(Fpu387.IE);
                SetSt(0, Math.Sqrt(x));
                Cycles += 122;
                break;
            case 0x3B:
                x = Operand(0);
                SetSt(0, Math.Sin(x));
                FPush(Math.Cos(x));
                Fpu.Status &= unchecked((ushort)~Fpu387.C2);
                Cycles += 194;
                break;
            case 0x3C: SetSt(0, RoundInt(Operand(0))); Cycles += 66; break;
            case 0x3D:
            {
                double s = Math.Truncate(Operand(1));
                x = Operand(0);
                SetSt(0, double.IsFinite(s) ? Math.ScaleB(x, (int)Math.Clamp(s, -100000, 100000)) : x * Math.Pow(2, s));
                Cycles += 67;
                break;
            }
            case 0x3E: SetSt(0, Math.Sin(Operand(0))); Fpu.Status &= unchecked((ushort)~Fpu387.C2); Cycles += 122; break;
            case 0x3F: SetSt(0, Math.Cos(Operand(0))); Fpu.Status &= unchecked((ushort)~Fpu387.C2); Cycles += 123; break;
            default: throw Ud();
        }
    }

    void Fxam()
    {
        double v = St(0);
        ushort s = (ushort)(Fpu.Status & ~(Fpu387.C0 | Fpu387.C1 | Fpu387.C2 | Fpu387.C3));
        if (double.IsNegative(v)) s |= Fpu387.C1;
        if (StEmpty(0)) s |= Fpu387.C3 | Fpu387.C0;
        else if (double.IsNaN(v)) s |= Fpu387.C0;
        else if (double.IsInfinity(v)) s |= Fpu387.C2 | Fpu387.C0;
        else if (v == 0) s |= Fpu387.C3;
        else s |= Fpu387.C2;
        Fpu.Status = s;
    }

    /// <summary>FPREM (truncating) / FPREM1 (IEEE, round to nearest): the remainder of ST(0) / ST(1) in one step (C2 clear:
    /// complete), the low three quotient bits in C0, C3, C1.</summary>
    void Fprem(bool ieee)
    {
        double a = Operand(0), b = Operand(1);
        double q = ieee ? Math.Round(a / b, MidpointRounding.ToEven) : Math.Truncate(a / b);
        double r = ieee ? Math.IEEERemainder(a, b) : a % b;
        if (b == 0 || double.IsInfinity(a)) { Fpu.Raise(Fpu387.IE); r = double.NaN; }
        SetSt(0, r);
        long qi = double.IsFinite(q) ? (long)Math.Abs(q % 8) : 0;
        ushort s = (ushort)(Fpu.Status & ~(Fpu387.C0 | Fpu387.C1 | Fpu387.C2 | Fpu387.C3));
        if ((qi & 1) != 0) s |= Fpu387.C1;
        if ((qi & 2) != 0) s |= Fpu387.C3;
        if ((qi & 4) != 0) s |= Fpu387.C0;
        Fpu.Status = s;
        Cycles += 74;
    }

    double ReadBcd()
    {
        long v = 0;
        for (int k = 8; k >= 0; k--)
        {
            int b = Read8(_eaSeg, Off(_ea, (uint)k));
            v = v * 100 + (b >> 4) * 10 + (b & 15);
        }
        bool neg = (Read8(_eaSeg, Off(_ea, 9)) & 0x80) != 0;
        return neg ? -(double)v : v;
    }

    void WriteBcd(double x)
    {
        double r = RoundInt(x);
        CheckWrite(_eaSeg, _ea, 10);
        if (double.IsNaN(r) || Math.Abs(r) >= 1e18)
        {
            Fpu.Raise(Fpu387.IE);
            for (uint k = 0; k < 7; k++) Write8(_eaSeg, Off(_ea, k), 0);
            Write8(_eaSeg, Off(_ea, 7), 0xC0);
            Write8(_eaSeg, Off(_ea, 8), 0xFF);
            Write8(_eaSeg, Off(_ea, 9), 0xFF);
            return;
        }
        ulong v = (ulong)Math.Abs(r);
        for (uint k = 0; k < 9; k++)
        {
            uint lo = (uint)(v % 10); v /= 10;
            uint hi = (uint)(v % 10); v /= 10;
            Write8(_eaSeg, Off(_ea, k), hi << 4 | lo);
        }
        Write8(_eaSeg, Off(_ea, 9), double.IsNegative(r) ? 0x80u : 0);
    }

    // ------------------------------------------------------------- environment

    /// <summary>Size of the environment: 28 bytes with a 32-bit operand size, 14 with a 16-bit one.</summary>
    uint EnvSize => _o32 ? 28u : 14u;

    void StoreEnv(uint ea)
    {
        uint step = _o32 ? 4u : 2u;
        CheckWrite(_eaSeg, ea, EnvSize);
        var w = _env;
        w[0] = Fpu.Control; w[1] = Fpu.StatusWord; w[2] = Fpu.TagWord;
        w[3] = w[4] = w[5] = w[6] = 0;
        for (int k = 0; k < 7; k++)
        {
            uint at = Off(ea, (uint)k * step);
            if (_o32) Write32(_eaSeg, at, w[k] | (k < 3 ? 0xFFFF0000 : 0)); else Write16(_eaSeg, at, w[k]);
        }
    }

    void LoadEnv(uint ea)
    {
        uint step = _o32 ? 4u : 2u;
        Fpu.Control = (ushort)(Read16(_eaSeg, ea) | 0x40);
        Fpu.SetStatusWord(Read16(_eaSeg, Off(ea, step)));
        Fpu.SetTagWord(Read16(_eaSeg, Off(ea, 2 * step)));
    }

    void Fsave()
    {
        CheckWrite(_eaSeg, _ea, EnvSize + 80);
        StoreEnv(_ea);
        for (int i = 0; i < 8; i++) WriteReal80(Off(_ea, EnvSize + 10 * (uint)i), St(i));
        Fpu.Init();
    }

    void Frstor()
    {
        LoadEnv(_ea);
        for (int i = 0; i < 8; i++)
        {
            int p = (Fpu.Top + i) & 7;
            bool empty = Fpu.Empty[p];
            Fpu.R[p] = ReadReal80(Off(_ea, EnvSize + 10 * (uint)i));
            Fpu.Empty[p] = empty;
        }
    }
}
