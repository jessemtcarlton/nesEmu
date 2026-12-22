namespace X86Core;

// Arithmetic and logic with their flags; shifts and rotates; multiply and divide; BCD adjust.
public sealed partial class Cpu386
{
    const uint ArithFlags = CF | PF | AF | ZF | SF | OF;

    static readonly byte[] Parity = MakeParity();

    static byte[] MakeParity()
    {
        var t = new byte[256];
        for (int i = 0; i < 256; i++) t[i] = (byte)((System.Numerics.BitOperations.PopCount((uint)i) & 1) == 0 ? PF : 0);
        return t;
    }

    static uint Mask(int sz) => sz == 32 ? 0xFFFFFFFF : (1u << sz) - 1;
    static uint SignBit(int sz) => 1u << (sz - 1);

    /// <summary>ZF, SF and PF of a result.</summary>
    static uint Szp(uint r, int sz) => (r == 0 ? ZF : 0) | ((r & SignBit(sz)) != 0 ? SF : 0) | Parity[r & 0xFF];

    bool Cf => (Eflags & CF) != 0;

    void SetArith(uint f) => Eflags = (Eflags & ~ArithFlags) | f;

    /// <summary>ADD OR ADC SBB AND SUB XOR CMP (the ModR/M reg-field order) of two operands of <paramref name="sz"/> bits.</summary>
    uint Alu(int op, uint a, uint b, int sz)
    {
        uint m = Mask(sz), s = SignBit(sz);
        uint r, f;
        switch (op)
        {
            case 0:
            {
                ulong t = (ulong)a + b;
                r = (uint)t & m;
                f = (t > m ? CF : 0) | (((a ^ r) & (b ^ r) & s) != 0 ? OF : 0) | ((a ^ b ^ r) & AF);
                break;
            }
            case 2:
            {
                ulong t = (ulong)a + b + (Cf ? 1u : 0);
                r = (uint)t & m;
                f = (t > m ? CF : 0) | (((a ^ r) & (b ^ r) & s) != 0 ? OF : 0) | ((a ^ b ^ r) & AF);
                break;
            }
            case 3:
            {
                ulong c = Cf ? 1u : 0;
                r = (uint)((ulong)a - b - c) & m;
                f = ((ulong)a < b + c ? CF : 0) | (((a ^ b) & (a ^ r) & s) != 0 ? OF : 0) | ((a ^ b ^ r) & AF);
                break;
            }
            case 5:
            case 7:
                r = (a - b) & m;
                f = (a < b ? CF : 0) | (((a ^ b) & (a ^ r) & s) != 0 ? OF : 0) | ((a ^ b ^ r) & AF);
                break;
            case 1: r = a | b; f = 0; break;
            case 4: r = a & b; f = 0; break;
            default: r = a ^ b; f = 0; break;
        }
        SetArith(f | Szp(r, sz));
        return r;
    }

    uint Inc(uint a, int sz)
    {
        uint r = (a + 1) & Mask(sz);
        Eflags = (Eflags & ~(ArithFlags & ~CF)) | Szp(r, sz) | ((a ^ r) & AF) | (r == SignBit(sz) ? OF : 0);
        return r;
    }

    uint Dec(uint a, int sz)
    {
        uint r = (a - 1) & Mask(sz);
        Eflags = (Eflags & ~(ArithFlags & ~CF)) | Szp(r, sz) | ((a ^ r) & AF) | (a == SignBit(sz) ? OF : 0);
        return r;
    }

    uint Neg(uint a, int sz)
    {
        uint r = (0 - a) & Mask(sz);
        SetArith((a != 0 ? CF : 0) | ((a & r & SignBit(sz)) != 0 ? OF : 0) | ((a ^ r) & AF) | Szp(r, sz));
        return r;
    }

    /// <summary>ROL ROR RCL RCR SHL SHR SAL SAR (the reg-field order). The count is masked to 5 bits; a count of 0 changes
    /// nothing, flags included.</summary>
    uint Shift(int op, uint v, int count, int sz)
    {
        count &= 31;
        if (count == 0) return v;
        uint m = Mask(sz), s = SignBit(sz);
        uint r;
        uint f = Eflags;
        switch (op)
        {
            case 0:
            {
                int c = count & (sz - 1);
                r = c == 0 ? v : ((v << c) | (v >> (sz - c))) & m;
                f = (f & ~(CF | OF)) | (r & 1);
                if ((((r & s) != 0 ? 1u : 0) ^ (r & 1)) != 0) f |= OF;
                Eflags = f;
                return r;
            }
            case 1:
            {
                int c = count & (sz - 1);
                r = c == 0 ? v : ((v >> c) | (v << (sz - c))) & m;
                f &= ~(CF | OF);
                if ((r & s) != 0) f |= CF;
                if (((r ^ (r << 1)) & s) != 0) f |= OF;
                Eflags = f;
                return r;
            }
            case 2:
            {
                int c = sz == 32 ? count : count % (sz + 1);
                r = v;
                uint cf = f & CF;
                for (int i = 0; i < c; i++)
                {
                    uint outBit = (r & s) != 0 ? 1u : 0;
                    r = ((r << 1) | cf) & m;
                    cf = outBit;
                }
                f = (f & ~(CF | OF)) | cf;
                if ((((r & s) != 0 ? 1u : 0) ^ cf) != 0) f |= OF;
                Eflags = f;
                return r;
            }
            case 3:
            {
                int c = sz == 32 ? count : count % (sz + 1);
                r = v;
                uint cf = f & CF;
                for (int i = 0; i < c; i++)
                {
                    uint outBit = r & 1;
                    r = (r >> 1) | (cf != 0 ? s : 0);
                    cf = outBit;
                }
                f = (f & ~(CF | OF)) | cf;
                if (((r ^ (r << 1)) & s) != 0) f |= OF;
                Eflags = f;
                return r;
            }
            case 4:
            case 6:
            {
                ulong t = (ulong)v << count;
                r = (uint)t & m;
                uint cf = (uint)(t >> sz) & 1;
                if (sz == 8 && count > 8 && (count & 7) == 0) cf = v & 1;
                f = (f & ~ArithFlags) | cf | Szp(r, sz);
                if ((((r & s) != 0 ? 1u : 0) ^ cf) != 0) f |= OF;
                Eflags = f;
                return r;
            }
            case 5:
            {
                r = count >= sz ? 0 : v >> count;
                uint cf = count > sz ? 0 : (v >> (count - 1)) & 1;
                // a byte shifted by 16 or 24 leaves its top bit in CF, as if by 8 (SingleStepTests)
                if (sz == 8 && count > 8 && (count & 7) == 0) cf = (v >> 7) & 1;
                f = (f & ~ArithFlags) | cf | Szp(r, sz);
                // OF is the original sign for a 1-bit shift; on the 386 a longer shift clears OF and sets AF (SingleStepTests)
                if (count == 1) { if ((v & s) != 0) f |= OF; }
                else f |= AF;
                Eflags = f;
                return r;
            }
            default:
            {
                long sv = sz == 8 ? (sbyte)v : sz == 16 ? (short)v : (int)v;
                r = (uint)(sv >> count) & m;
                uint cf = (uint)(sv >> (count - 1)) & 1;
                Eflags = (f & ~ArithFlags) | cf | Szp(r, sz);
                return r;
            }
        }
    }

    /// <summary>SHLD / SHRD: <paramref name="dst"/> shifted by <paramref name="count"/> with bits from <paramref name="src"/>.</summary>
    uint DoubleShift(bool left, uint dst, uint src, int count, int sz)
    {
        count &= 31;
        if (count == 0) return dst;
        uint m = Mask(sz), s = SignBit(sz);
        uint r, cf;
        if (sz == 16)
        {
            // a 16-bit count above 16 shifts through the 48-bit pattern dst:src:src (seen on hardware, SingleStepTests)
            if (left)
            {
                ulong t = (ulong)dst << 32 | (ulong)src << 16 | src;
                r = (uint)(t >> (32 - count)) & m;
                cf = (uint)(t >> (48 - count)) & 1;
            }
            else
            {
                ulong t = (ulong)dst | (ulong)src << 16 | (ulong)src << 32;
                r = (uint)(t >> count) & m;
                cf = (uint)(t >> (count - 1)) & 1;
            }
        }
        else if (left)
        {
            ulong t = (ulong)dst << 32 | src;
            r = (uint)(t >> (32 - count));
            cf = (uint)(t >> (64 - count)) & 1;
        }
        else
        {
            ulong t = (ulong)src << 32 | dst;
            r = (uint)(t >> count);
            cf = (uint)(t >> (count - 1)) & 1;
        }
        uint f = (Eflags & ~ArithFlags) | cf | Szp(r, sz);
        if (((r ^ dst) & s) != 0) f |= OF;
        Eflags = f;
        return r;
    }

    /// <summary>Clocks of the 386's early-out multiply: 9 to 14 / 22 / 38 depending on the highest set bit of the multiplier.</summary>
    static int MulClocks(uint multiplier, bool signed, int sz)
    {
        if (signed && (multiplier & SignBit(sz)) != 0) multiplier = (0 - multiplier) & Mask(sz);
        if (multiplier == 0) return 9;
        int bits = 32 - System.Numerics.BitOperations.LeadingZeroCount(multiplier);
        return 6 + Math.Max(bits, 3);
    }

    /// <summary>MUL / IMUL with one operand (F6 / F7 /4, /5).</summary>
    void Mul1(uint src, int sz, bool signed)
    {
        Cycles += MulClocks(src, signed, sz) + (_mod == 3 ? 0 : 3);
        bool over;
        uint lo;
        if (sz == 8)
        {
            uint al = Regs[EAX] & 0xFF;
            uint r = signed ? (uint)((sbyte)al * (sbyte)src) & 0xFFFF : al * src;
            SetR16(EAX, r);
            over = signed ? (short)r != (sbyte)r : r > 0xFF;
            lo = r & 0xFF;
        }
        else if (sz == 16)
        {
            uint ax = Regs[EAX] & 0xFFFF;
            uint r = signed ? (uint)((short)ax * (short)src) : ax * src;
            SetR16(EAX, r);
            SetR16(EDX, r >> 16);
            over = signed ? (int)r != (short)r : r > 0xFFFF;
            lo = r & 0xFFFF;
        }
        else
        {
            ulong r = signed ? (ulong)((long)(int)Regs[EAX] * (int)src) : (ulong)Regs[EAX] * src;
            Regs[EAX] = (uint)r;
            Regs[EDX] = (uint)(r >> 32);
            over = signed ? (long)r != (int)r : r > 0xFFFFFFFF;
            lo = (uint)r;
        }
        SetArith((over ? CF | OF : 0) | Szp(lo, sz));
    }

    /// <summary>IMUL with two or three operands: the low half, CF / OF when it does not hold the whole product.</summary>
    uint Imul(uint a, uint b, int sz)
    {
        long p = sz == 16 ? (long)(short)a * (short)b : (long)(int)a * (int)b;
        uint r = (uint)p & Mask(sz);
        bool over = sz == 16 ? p != (short)r : p != (int)r;
        SetArith((over ? CF | OF : 0) | Szp(r, sz));
        return r;
    }

    /// <summary>DIV / IDIV (F6 / F7 /6, /7): #DE on a zero divisor or a quotient that does not fit.</summary>
    void Div(uint src, int sz, bool signed)
    {
        int mem = _mod == 3 ? 0 : 3;
        if (sz == 8)
        {
            Cycles += (signed ? 19 : 14) + mem;
            if ((src & 0xFF) == 0) throw Exc(0);
            uint ax = Regs[EAX] & 0xFFFF;
            if (signed)
            {
                int n = (short)ax, d = (sbyte)src;
                int q = n / d, rem = n % d;
                if (q > 127 || q < -128) throw Exc(0);
                SetR16(EAX, (uint)(q & 0xFF) | (uint)(rem & 0xFF) << 8);
            }
            else
            {
                uint q = ax / src, rem = ax % src;
                if (q > 0xFF) throw Exc(0);
                SetR16(EAX, q | rem << 8);
            }
        }
        else if (sz == 16)
        {
            Cycles += (signed ? 27 : 22) + mem;
            if ((src & 0xFFFF) == 0) throw Exc(0);
            uint n = (Regs[EDX] & 0xFFFF) << 16 | (Regs[EAX] & 0xFFFF);
            if (signed)
            {
                int d = (short)src;
                long q = (long)(int)n / d, rem = (long)(int)n % d;
                if (q > 32767 || q < -32768) throw Exc(0);
                SetR16(EAX, (uint)q);
                SetR16(EDX, (uint)rem);
            }
            else
            {
                uint q = n / src, rem = n % src;
                if (q > 0xFFFF) throw Exc(0);
                SetR16(EAX, q);
                SetR16(EDX, rem);
            }
        }
        else
        {
            Cycles += (signed ? 43 : 38) + mem;
            if (src == 0) throw Exc(0);
            ulong n = (ulong)Regs[EDX] << 32 | Regs[EAX];
            if (signed)
            {
                long ln = (long)n, d = (int)src;
                if (ln == long.MinValue && d == -1) throw Exc(0);
                long q = ln / d, rem = ln % d;
                if (q > int.MaxValue || q < int.MinValue) throw Exc(0);
                Regs[EAX] = (uint)q;
                Regs[EDX] = (uint)rem;
            }
            else
            {
                ulong q = n / src, rem = n % src;
                if (q > 0xFFFFFFFF) throw Exc(0);
                Regs[EAX] = (uint)q;
                Regs[EDX] = (uint)rem;
            }
        }
    }

    // ------------------------------------------------------------- BCD

    void Daa()
    {
        uint al = Regs[EAX] & 0xFF, oldAl = al;
        bool oldCf = Cf, af = (Eflags & AF) != 0, cf = false;
        if ((al & 0xF) > 9 || af)
        {
            al += 6;
            cf = oldCf || al > 0xFF;
            af = true;
        }
        if (oldAl > 0x99 || oldCf)
        {
            al += 0x60;
            cf = true;
        }
        al &= 0xFF;
        SetR8(EAX, al);
        SetArith((cf ? CF : 0) | (af ? AF : 0) | Szp(al, 8) | (((oldAl ^ al) & al & 0x80) != 0 ? OF : 0));
    }

    void Das()
    {
        uint al = Regs[EAX] & 0xFF, oldAl = al;
        bool oldCf = Cf, af = (Eflags & AF) != 0, cf = false;
        if ((al & 0xF) > 9 || af)
        {
            cf = oldCf || al < 6;
            al -= 6;
            af = true;
        }
        if (oldAl > 0x99 || oldCf)
        {
            al -= 0x60;
            cf = true;
        }
        al &= 0xFF;
        SetR8(EAX, al);
        SetArith((cf ? CF : 0) | (af ? AF : 0) | Szp(al, 8) | (((oldAl ^ al) & oldAl & 0x80) != 0 ? OF : 0));
    }

    void Aaa(bool sub)
    {
        uint ax = Regs[EAX] & 0xFFFF;
        bool adj = (ax & 0xF) > 9 || (Eflags & AF) != 0;
        if (adj)
        {
            // the 386 adjusts AX as a word (a borrow from AL reaches AH), then AH by one
            ax = sub ? (ax - 6 - 0x100) & 0xFFFF : (ax + 0x106) & 0xFFFF;
        }
        ax &= 0xFF0F;
        SetR16(EAX, ax);
        uint f = Eflags & ~ArithFlags;
        if (adj) f |= CF | AF;
        f |= Szp(ax & 0xFF, 8);
        Eflags = f;
    }
}
