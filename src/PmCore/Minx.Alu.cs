namespace PmCore;

// The arithmetic and logic unit (S1C88 manual 2.2.3-2.2.6 and the instruction pages): 8-bit ADD / ADC / SUB / SBC / NEG obey
// the decimal (D) and unpack (U) modes, CP and the 16-bit operations do not; logic operations set N and Z only; INC / DEC set Z
// only; shifts and rotates set N, Z and C (SLA also V, SRA clears V).
public sealed partial class Minx
{
    void SetNz(int r)
    {
        SC = (byte)((SC & ~(FlagN | FlagZ)) | ((r & 0x80) != 0 ? FlagN : 0) | ((r & 0xFF) == 0 ? FlagZ : 0));
    }

    void SetFlags(bool n, bool v, bool c, bool z) =>
        SC = (byte)((SC & 0xF0) | (n ? FlagN : 0) | (v ? FlagV : 0) | (c ? FlagC : 0) | (z ? FlagZ : 0));

    /// <summary>8-bit addition with carry in, in the current decimal / unpack mode.</summary>
    byte Add8(int a, int b, int carry)
    {
        bool unpack = (SC & FlagU) != 0;
        if (unpack) { a &= 0x0F; b &= 0x0F; }
        if ((SC & FlagD) != 0)
        {
            int lo = (a & 0x0F) + (b & 0x0F) + carry;
            int hi = (a >> 4) + (b >> 4);
            if (lo > 9) { lo -= 10; hi++; }
            bool cy;
            int r;
            if (unpack) { cy = hi > 0; r = lo; }
            else
            {
                cy = hi > 9;
                if (cy) hi -= 10;
                r = (hi << 4 | lo) & 0xFF;
            }
            SetFlags(false, false, cy, r == 0);
            return (byte)r;
        }
        int s = a + b + carry;
        if (unpack)
        {
            int r4 = s & 0x0F;
            SetFlags((r4 & 8) != 0, ((a ^ s) & (b ^ s) & 8) != 0, s > 0x0F, r4 == 0);
            return (byte)r4;
        }
        SetFlags((s & 0x80) != 0, ((a ^ s) & (b ^ s) & 0x80) != 0, s > 0xFF, (s & 0xFF) == 0);
        return (byte)s;
    }

    /// <summary>8-bit subtraction with borrow in, in the current decimal / unpack mode.</summary>
    byte Sub8(int a, int b, int borrow)
    {
        bool unpack = (SC & FlagU) != 0;
        if (unpack) { a &= 0x0F; b &= 0x0F; }
        if ((SC & FlagD) != 0)
        {
            int lo = (a & 0x0F) - (b & 0x0F) - borrow;
            int hi = (a >> 4) - (b >> 4);
            if (lo < 0) { lo += 10; hi--; }
            bool cy;
            int r;
            if (unpack) { cy = hi < 0; r = lo; }
            else
            {
                cy = hi < 0;
                if (cy) hi += 10;
                r = (hi << 4 | lo) & 0xFF;
            }
            SetFlags(false, false, cy, r == 0);
            return (byte)r;
        }
        int d = a - b - borrow;
        if (unpack)
        {
            int r4 = d & 0x0F;
            SetFlags((r4 & 8) != 0, ((a ^ b) & (a ^ d) & 8) != 0, d < 0, r4 == 0);
            return (byte)r4;
        }
        SetFlags((d & 0x80) != 0, ((a ^ b) & (a ^ d) & 0x80) != 0, d < 0, (d & 0xFF) == 0);
        return (byte)d;
    }

    /// <summary>CP: a binary subtraction for the flags only (not affected by D / U).</summary>
    void Cmp8(int a, int b)
    {
        int d = a - b;
        SetFlags((d & 0x80) != 0, ((a ^ b) & (a ^ d) & 0x80) != 0, d < 0, (d & 0xFF) == 0);
    }

    /// <summary>The eight ALU operations of the 00h-3Fh rows (ADD ADC SUB SBC AND OR CP XOR) on A-like operands.</summary>
    byte Alu(int op, byte a, byte b)
    {
        switch (op)
        {
            case 0: return Add8(a, b, 0);
            case 1: return Add8(a, b, (SC & FlagC) != 0 ? 1 : 0);
            case 2: return Sub8(a, b, 0);
            case 3: return Sub8(a, b, (SC & FlagC) != 0 ? 1 : 0);
            case 4: { int r = a & b; SetNz(r); return (byte)r; }
            case 5: { int r = a | b; SetNz(r); return (byte)r; }
            case 6: Cmp8(a, b); return a;
            default: { int r = a ^ b; SetNz(r); return (byte)r; }
        }
    }

    ushort Add16(int a, int b, int carry)
    {
        int s = a + b + carry;
        SetFlags((s & 0x8000) != 0, ((a ^ s) & (b ^ s) & 0x8000) != 0, s > 0xFFFF, (s & 0xFFFF) == 0);
        return (ushort)s;
    }

    ushort Sub16(int a, int b, int borrow)
    {
        int d = a - b - borrow;
        SetFlags((d & 0x8000) != 0, ((a ^ b) & (a ^ d) & 0x8000) != 0, d < 0, (d & 0xFFFF) == 0);
        return (ushort)d;
    }

    int CarryIn => (SC & FlagC) != 0 ? 1 : 0;

    byte Inc8(byte v)
    {
        byte r = (byte)(v + 1);
        SC = (byte)((SC & ~FlagZ) | (r == 0 ? FlagZ : 0));
        return r;
    }

    byte Dec8(byte v)
    {
        byte r = (byte)(v - 1);
        SC = (byte)((SC & ~FlagZ) | (r == 0 ? FlagZ : 0));
        return r;
    }

    ushort Inc16(ushort v)
    {
        ushort r = (ushort)(v + 1);
        SC = (byte)((SC & ~FlagZ) | (r == 0 ? FlagZ : 0));
        return r;
    }

    ushort Dec16(ushort v)
    {
        ushort r = (ushort)(v - 1);
        SC = (byte)((SC & ~FlagZ) | (r == 0 ? FlagZ : 0));
        return r;
    }

    /// <summary>BIT: AND for the N and Z flags only.</summary>
    void Bit(int a, int b) => SetNz(a & b);

    byte Neg(byte v) => Sub8(0, v, 0);

    byte Cpl(byte v)
    {
        int r = ~v & 0xFF;
        SetNz(r);
        return (byte)r;
    }

    /// <summary>The shift / rotate group of the CE page (80h-9Fh): row = SLA SLL SRA SRL RL RLC RR RRC.</summary>
    byte Shift(int row, byte v)
    {
        int r;
        bool c;
        switch (row)
        {
            case 0: // SLA: arithmetic left, V when the sign changes
                r = v << 1 & 0xFF;
                c = (v & 0x80) != 0;
                SC = (byte)((SC & ~FlagV) | (((v ^ r) & 0x80) != 0 ? FlagV : 0));
                break;
            case 1: r = v << 1 & 0xFF; c = (v & 0x80) != 0; break; // SLL
            case 2: // SRA: sign kept, V cleared
                r = (v >> 1) | (v & 0x80);
                c = (v & 1) != 0;
                SC = (byte)(SC & ~FlagV);
                break;
            case 3: r = v >> 1; c = (v & 1) != 0; break; // SRL
            case 4: r = (v << 1 | ((SC & FlagC) != 0 ? 1 : 0)) & 0xFF; c = (v & 0x80) != 0; break; // RL: through carry
            case 5: r = (v << 1 | v >> 7) & 0xFF; c = (v & 0x80) != 0; break; // RLC: circular
            case 6: r = v >> 1 | ((SC & FlagC) != 0 ? 0x80 : 0); c = (v & 1) != 0; break; // RR: through carry
            default: r = v >> 1 | (v & 1) << 7; c = (v & 1) != 0; break; // RRC: circular
        }
        SC = (byte)((SC & ~(FlagN | FlagZ | FlagC)) | ((r & 0x80) != 0 ? FlagN : 0) | (r == 0 ? FlagZ : 0) | (c ? FlagC : 0));
        return (byte)r;
    }

    /// <summary>MLT: HL = L x A unsigned; N from bit 15, Z, V and C cleared.</summary>
    void Mlt()
    {
        int p = L * A;
        HL = (ushort)p;
        SetFlags((p & 0x8000) != 0, false, false, p == 0);
    }

    /// <summary>DIV: HL / A, quotient in L and remainder in H; a quotient over 8 bits sets V (and N) and leaves HL; a zero divisor
    /// raises the zero-division exception (S1C88 manual 2.2.6).</summary>
    bool Div()
    {
        if (A == 0)
        {
            SetFlags(true, true, false, false);
            return false;
        }
        int hl = HL;
        int q = hl / A, r = hl % A;
        if (q > 0xFF)
        {
            SetFlags(true, true, false, false);
            return true;
        }
        L = (byte)q;
        H = (byte)r;
        SetFlags((q & 0x80) != 0, false, false, q == 0);
        return true;
    }
}
