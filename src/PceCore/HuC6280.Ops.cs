namespace PceCore;

// The instruction set: one case per opcode with its addressing mode and cycle count (archaicpixels HuC6280 instruction
// reference; the flag rules pcetech.txt and that reference agree on, and the 65C02 decimal-mode results).
public sealed partial class HuC6280
{
    // ---------------------------------------------------------------- addressing (logical addresses)

    int Zp() => 0x2000 | Fetch();
    int ZpX() => 0x2000 | ((Fetch() + X) & 0xFF);
    int ZpY() => 0x2000 | ((Fetch() + Y) & 0xFF);
    int Abs() => Fetch16();
    int AbsX() => (Fetch16() + X) & 0xFFFF;
    int AbsY() => (Fetch16() + Y) & 0xFFFF;
    int IndX() => ZpPointer(Fetch() + X);
    int IndY() => (ZpPointer(Fetch()) + Y) & 0xFFFF;
    int Ind() => ZpPointer(Fetch());

    // ---------------------------------------------------------------- operations

    /// <summary>ADC / AND / EOR / ORA: with T set the zero-page byte at X takes A's place (3 more cycles) and A is left alone.</summary>
    int Alu(int kind, byte m, bool t, int cycles)
    {
        int x = 0x2000 | X;
        byte a = t ? Read(x) : A;
        byte r;
        int extra = 0;
        switch (kind)
        {
            case 0: r = (byte)(a | m); SetNz(r); break;
            case 1: r = (byte)(a & m); SetNz(r); break;
            case 2: r = (byte)(a ^ m); SetNz(r); break;
            default:
                r = AddCarry(a, m);
                if ((P & FlagD) != 0) extra = 1;
                break;
        }
        if (t) { Write(x, r); return cycles + 3 + extra; }
        A = r;
        return cycles + extra;
    }

    byte AddCarry(byte a, byte m)
    {
        int c = P & FlagC;
        if ((P & FlagD) == 0)
        {
            int sum = a + m + c;
            int v = (~(a ^ m) & (a ^ sum) & 0x80) != 0 ? FlagV : 0;
            P = (byte)((P & ~(FlagC | FlagV)) | (sum > 0xFF ? FlagC : 0) | v);
            SetNz(sum);
            return (byte)sum;
        }
        // decimal: the 65C02's result and N / Z; V is not changed (pcetech.txt)
        int al = (a & 0x0F) + (m & 0x0F) + c;
        if (al >= 0x0A) al = ((al + 0x06) & 0x0F) + 0x10;
        int r = (a & 0xF0) + (m & 0xF0) + al;
        if (r >= 0xA0) r += 0x60;
        P = (byte)((P & ~FlagC) | (r >= 0x100 ? FlagC : 0));
        SetNz(r);
        return (byte)r;
    }

    int Sbc(byte m, int cycles)
    {
        int c = P & FlagC;
        byte a = A;
        if ((P & FlagD) == 0)
        {
            int diff = a - m - (1 - c);
            int v = ((a ^ m) & (a ^ diff) & 0x80) != 0 ? FlagV : 0;
            P = (byte)((P & ~(FlagC | FlagV)) | (diff >= 0 ? FlagC : 0) | v);
            A = (byte)diff;
            SetNz(A);
            return cycles;
        }
        int al = (a & 0x0F) - (m & 0x0F) + c - 1;
        int r = a - m + c - 1;
        bool carry = r >= 0;
        if (r < 0) r -= 0x60;
        if (al < 0) r -= 0x06;
        A = (byte)r;
        P = (byte)((P & ~FlagC) | (carry ? FlagC : 0));
        SetNz(A);
        return cycles + 1;
    }

    void Compare(byte reg, byte m)
    {
        int d = reg - m;
        P = (byte)((P & ~FlagC) | (d >= 0 ? FlagC : 0));
        SetNz(d);
    }

    void Bit(byte m, byte a)
    {
        P = (byte)((P & ~(FlagN | FlagV | FlagZ)) | (m & (FlagN | FlagV)) | ((m & a) == 0 ? FlagZ : 0));
    }

    byte Asl(byte v) { P = (byte)((P & ~FlagC) | (v >> 7)); v <<= 1; SetNz(v); return v; }
    byte Lsr(byte v) { P = (byte)((P & ~FlagC) | (v & 1)); v >>= 1; SetNz(v); return v; }
    byte Rol(byte v) { int c = P & FlagC; P = (byte)((P & ~FlagC) | (v >> 7)); v = (byte)(v << 1 | c); SetNz(v); return v; }
    byte Ror(byte v) { int c = P & FlagC; P = (byte)((P & ~FlagC) | (v & 1)); v = (byte)(v >> 1 | c << 7); SetNz(v); return v; }
    byte Inc(byte v) { v++; SetNz(v); return v; }
    byte Dec(byte v) { v--; SetNz(v); return v; }

    /// <summary>Read-modify-write: one read, one write (no dummy accesses on the HuC6280).</summary>
    int Rmw(int a, int kind, int cycles)
    {
        byte v = Read(a);
        v = kind switch { 0 => Asl(v), 1 => Lsr(v), 2 => Rol(v), 3 => Ror(v), 4 => Inc(v), _ => Dec(v) };
        Write(a, v);
        return cycles;
    }

    int Branch(bool take)
    {
        sbyte d = (sbyte)Fetch();
        if (!take) return 2;
        PC = (ushort)(PC + d);
        return 4;
    }

    int BitBranch(int bit, bool set)
    {
        byte m = ReadZp(Fetch());
        sbyte d = (sbyte)Fetch();
        if (((m >> bit) & 1) != (set ? 1 : 0)) return 6;
        PC = (ushort)(PC + d);
        return 8;
    }

    int Tsb(int a, int cycles)
    {
        byte m = Read(a);
        byte r = (byte)(m | A);
        P = (byte)((P & ~(FlagN | FlagV | FlagZ)) | (m & (FlagN | FlagV)) | (r == 0 ? FlagZ : 0));
        Write(a, r);
        return cycles;
    }

    int Trb(int a, int cycles)
    {
        byte m = Read(a);
        byte r = (byte)(m & ~A);
        P = (byte)((P & ~(FlagN | FlagV | FlagZ)) | (m & (FlagN | FlagV)) | (r == 0 ? FlagZ : 0));
        Write(a, r);
        return cycles;
    }

    int Tst(byte imm, int a, int cycles)
    {
        byte m = Read(a);
        P = (byte)((P & ~(FlagN | FlagV | FlagZ)) | (m & (FlagN | FlagV)) | ((m & imm) == 0 ? FlagZ : 0));
        return cycles;
    }

    int Tam()
    {
        byte sel = Fetch();
        for (int i = 0; i < 8; i++) if ((sel & (1 << i)) != 0) Mpr[i] = A;
        if (sel != 0) _mprLatch = A;
        return 5;
    }

    int Tma()
    {
        byte sel = Fetch();
        if (sel != 0)
        {
            // several bits: the selected registers' values combine (how exactly is not documented; OR is a guess)
            int v = 0;
            for (int i = 0; i < 8; i++) if ((sel & (1 << i)) != 0) v |= Mpr[i];
            _mprLatch = (byte)v;
        }
        A = _mprLatch;
        return 4;
    }

    int BlockStart(byte op)
    {
        _blockSrc = (ushort)Fetch16();
        _blockDst = (ushort)Fetch16();
        _blockLen = (ushort)Fetch16();
        _blockAlt = false;
        Push(Y); Push(A); Push(X);
        _blockOp = op;
        return 17;
    }

    /// <summary>One byte of TII / TDD / TIN / TIA / TAI (6 cycles); the last one pulls X, A, Y back.</summary>
    int BlockStep()
    {
        int alt = _blockAlt ? 1 : 0;
        switch (_blockOp)
        {
            case 0x73: Write(_blockDst++, Read(_blockSrc++)); break;          // TII
            case 0xC3: Write(_blockDst--, Read(_blockSrc--)); break;          // TDD
            case 0xD3: Write(_blockDst, Read(_blockSrc++)); break;            // TIN
            case 0xE3: Write(_blockDst + alt, Read(_blockSrc++)); break;      // TIA: destination alternates +0 / +1
            default: Write(_blockDst++, Read(_blockSrc + alt)); break;         // TAI: source alternates
        }
        _blockAlt = !_blockAlt;
        if (--_blockLen == 0)
        {
            X = Pull(); A = Pull(); Y = Pull();
            _blockOp = 0;
        }
        return 6;
    }

    // ---------------------------------------------------------------- the opcode table

    int Execute(byte op, bool t)
    {
        switch (op)
        {
            // ORA
            case 0x09: return Alu(0, Fetch(), t, 2);
            case 0x05: return Alu(0, Read(Zp()), t, 4);
            case 0x15: return Alu(0, Read(ZpX()), t, 4);
            case 0x0D: return Alu(0, Read(Abs()), t, 5);
            case 0x1D: return Alu(0, Read(AbsX()), t, 5);
            case 0x19: return Alu(0, Read(AbsY()), t, 5);
            case 0x12: return Alu(0, Read(Ind()), t, 7);
            case 0x01: return Alu(0, Read(IndX()), t, 7);
            case 0x11: return Alu(0, Read(IndY()), t, 7);
            // AND
            case 0x29: return Alu(1, Fetch(), t, 2);
            case 0x25: return Alu(1, Read(Zp()), t, 4);
            case 0x35: return Alu(1, Read(ZpX()), t, 4);
            case 0x2D: return Alu(1, Read(Abs()), t, 5);
            case 0x3D: return Alu(1, Read(AbsX()), t, 5);
            case 0x39: return Alu(1, Read(AbsY()), t, 5);
            case 0x32: return Alu(1, Read(Ind()), t, 7);
            case 0x21: return Alu(1, Read(IndX()), t, 7);
            case 0x31: return Alu(1, Read(IndY()), t, 7);
            // EOR
            case 0x49: return Alu(2, Fetch(), t, 2);
            case 0x45: return Alu(2, Read(Zp()), t, 4);
            case 0x55: return Alu(2, Read(ZpX()), t, 4);
            case 0x4D: return Alu(2, Read(Abs()), t, 5);
            case 0x5D: return Alu(2, Read(AbsX()), t, 5);
            case 0x59: return Alu(2, Read(AbsY()), t, 5);
            case 0x52: return Alu(2, Read(Ind()), t, 7);
            case 0x41: return Alu(2, Read(IndX()), t, 7);
            case 0x51: return Alu(2, Read(IndY()), t, 7);
            // ADC
            case 0x69: return Alu(3, Fetch(), t, 2);
            case 0x65: return Alu(3, Read(Zp()), t, 4);
            case 0x75: return Alu(3, Read(ZpX()), t, 4);
            case 0x6D: return Alu(3, Read(Abs()), t, 5);
            case 0x7D: return Alu(3, Read(AbsX()), t, 5);
            case 0x79: return Alu(3, Read(AbsY()), t, 5);
            case 0x72: return Alu(3, Read(Ind()), t, 7);
            case 0x61: return Alu(3, Read(IndX()), t, 7);
            case 0x71: return Alu(3, Read(IndY()), t, 7);
            // SBC
            case 0xE9: return Sbc(Fetch(), 2);
            case 0xE5: return Sbc(Read(Zp()), 4);
            case 0xF5: return Sbc(Read(ZpX()), 4);
            case 0xED: return Sbc(Read(Abs()), 5);
            case 0xFD: return Sbc(Read(AbsX()), 5);
            case 0xF9: return Sbc(Read(AbsY()), 5);
            case 0xF2: return Sbc(Read(Ind()), 7);
            case 0xE1: return Sbc(Read(IndX()), 7);
            case 0xF1: return Sbc(Read(IndY()), 7);
            // CMP / CPX / CPY
            case 0xC9: Compare(A, Fetch()); return 2;
            case 0xC5: Compare(A, Read(Zp())); return 4;
            case 0xD5: Compare(A, Read(ZpX())); return 4;
            case 0xCD: Compare(A, Read(Abs())); return 5;
            case 0xDD: Compare(A, Read(AbsX())); return 5;
            case 0xD9: Compare(A, Read(AbsY())); return 5;
            case 0xD2: Compare(A, Read(Ind())); return 7;
            case 0xC1: Compare(A, Read(IndX())); return 7;
            case 0xD1: Compare(A, Read(IndY())); return 7;
            case 0xE0: Compare(X, Fetch()); return 2;
            case 0xE4: Compare(X, Read(Zp())); return 4;
            case 0xEC: Compare(X, Read(Abs())); return 5;
            case 0xC0: Compare(Y, Fetch()); return 2;
            case 0xC4: Compare(Y, Read(Zp())); return 4;
            case 0xCC: Compare(Y, Read(Abs())); return 5;
            // BIT
            case 0x89: Bit(Fetch(), A); return 2;
            case 0x24: Bit(Read(Zp()), A); return 4;
            case 0x34: Bit(Read(ZpX()), A); return 4;
            case 0x2C: Bit(Read(Abs()), A); return 5;
            case 0x3C: Bit(Read(AbsX()), A); return 5;
            // LDA
            case 0xA9: A = Fetch(); SetNz(A); return 2;
            case 0xA5: A = Read(Zp()); SetNz(A); return 4;
            case 0xB5: A = Read(ZpX()); SetNz(A); return 4;
            case 0xAD: A = Read(Abs()); SetNz(A); return 5;
            case 0xBD: A = Read(AbsX()); SetNz(A); return 5;
            case 0xB9: A = Read(AbsY()); SetNz(A); return 5;
            case 0xB2: A = Read(Ind()); SetNz(A); return 7;
            case 0xA1: A = Read(IndX()); SetNz(A); return 7;
            case 0xB1: A = Read(IndY()); SetNz(A); return 7;
            // LDX / LDY
            case 0xA2: X = Fetch(); SetNz(X); return 2;
            case 0xA6: X = Read(Zp()); SetNz(X); return 4;
            case 0xB6: X = Read(ZpY()); SetNz(X); return 4;
            case 0xAE: X = Read(Abs()); SetNz(X); return 5;
            case 0xBE: X = Read(AbsY()); SetNz(X); return 5;
            case 0xA0: Y = Fetch(); SetNz(Y); return 2;
            case 0xA4: Y = Read(Zp()); SetNz(Y); return 4;
            case 0xB4: Y = Read(ZpX()); SetNz(Y); return 4;
            case 0xAC: Y = Read(Abs()); SetNz(Y); return 5;
            case 0xBC: Y = Read(AbsX()); SetNz(Y); return 5;
            // STA / STX / STY / STZ
            case 0x85: Write(Zp(), A); return 4;
            case 0x95: Write(ZpX(), A); return 4;
            case 0x8D: Write(Abs(), A); return 5;
            case 0x9D: Write(AbsX(), A); return 5;
            case 0x99: Write(AbsY(), A); return 5;
            case 0x92: Write(Ind(), A); return 7;
            case 0x81: Write(IndX(), A); return 7;
            case 0x91: Write(IndY(), A); return 7;
            case 0x86: Write(Zp(), X); return 4;
            case 0x96: Write(ZpY(), X); return 4;
            case 0x8E: Write(Abs(), X); return 5;
            case 0x84: Write(Zp(), Y); return 4;
            case 0x94: Write(ZpX(), Y); return 4;
            case 0x8C: Write(Abs(), Y); return 5;
            case 0x64: Write(Zp(), 0); return 4;
            case 0x74: Write(ZpX(), 0); return 4;
            case 0x9C: Write(Abs(), 0); return 5;
            case 0x9E: Write(AbsX(), 0); return 5;
            // shifts and rotates
            case 0x0A: A = Asl(A); return 2;
            case 0x06: return Rmw(Zp(), 0, 6);
            case 0x16: return Rmw(ZpX(), 0, 6);
            case 0x0E: return Rmw(Abs(), 0, 7);
            case 0x1E: return Rmw(AbsX(), 0, 7);
            case 0x4A: A = Lsr(A); return 2;
            case 0x46: return Rmw(Zp(), 1, 6);
            case 0x56: return Rmw(ZpX(), 1, 6);
            case 0x4E: return Rmw(Abs(), 1, 7);
            case 0x5E: return Rmw(AbsX(), 1, 7);
            case 0x2A: A = Rol(A); return 2;
            case 0x26: return Rmw(Zp(), 2, 6);
            case 0x36: return Rmw(ZpX(), 2, 6);
            case 0x2E: return Rmw(Abs(), 2, 7);
            case 0x3E: return Rmw(AbsX(), 2, 7);
            case 0x6A: A = Ror(A); return 2;
            case 0x66: return Rmw(Zp(), 3, 6);
            case 0x76: return Rmw(ZpX(), 3, 6);
            case 0x6E: return Rmw(Abs(), 3, 7);
            case 0x7E: return Rmw(AbsX(), 3, 7);
            // INC / DEC
            case 0x1A: A = Inc(A); return 2;
            case 0xE6: return Rmw(Zp(), 4, 6);
            case 0xF6: return Rmw(ZpX(), 4, 6);
            case 0xEE: return Rmw(Abs(), 4, 7);
            case 0xFE: return Rmw(AbsX(), 4, 7);
            case 0x3A: A = Dec(A); return 2;
            case 0xC6: return Rmw(Zp(), 5, 6);
            case 0xD6: return Rmw(ZpX(), 5, 6);
            case 0xCE: return Rmw(Abs(), 5, 7);
            case 0xDE: return Rmw(AbsX(), 5, 7);
            case 0xE8: X++; SetNz(X); return 2;
            case 0xC8: Y++; SetNz(Y); return 2;
            case 0xCA: X--; SetNz(X); return 2;
            case 0x88: Y--; SetNz(Y); return 2;
            // TSB / TRB / TST
            case 0x04: return Tsb(Zp(), 6);
            case 0x0C: return Tsb(Abs(), 7);
            case 0x14: return Trb(Zp(), 6);
            case 0x1C: return Trb(Abs(), 7);
            case 0x83: { byte i = Fetch(); return Tst(i, Zp(), 7); }
            case 0x93: { byte i = Fetch(); return Tst(i, Abs(), 8); }
            case 0xA3: { byte i = Fetch(); return Tst(i, ZpX(), 7); }
            case 0xB3: { byte i = Fetch(); return Tst(i, AbsX(), 8); }
            // RMB / SMB
            case 0x07: case 0x17: case 0x27: case 0x37: case 0x47: case 0x57: case 0x67: case 0x77:
                { int a = Zp(); Write(a, (byte)(Read(a) & ~(1 << (op >> 4)))); return 7; }
            case 0x87: case 0x97: case 0xA7: case 0xB7: case 0xC7: case 0xD7: case 0xE7: case 0xF7:
                { int a = Zp(); Write(a, (byte)(Read(a) | (1 << ((op >> 4) - 8)))); return 7; }
            // BBR / BBS
            case 0x0F: case 0x1F: case 0x2F: case 0x3F: case 0x4F: case 0x5F: case 0x6F: case 0x7F:
                return BitBranch(op >> 4, false);
            case 0x8F: case 0x9F: case 0xAF: case 0xBF: case 0xCF: case 0xDF: case 0xEF: case 0xFF:
                return BitBranch((op >> 4) - 8, true);
            // branches
            case 0x10: return Branch((P & FlagN) == 0);
            case 0x30: return Branch((P & FlagN) != 0);
            case 0x50: return Branch((P & FlagV) == 0);
            case 0x70: return Branch((P & FlagV) != 0);
            case 0x90: return Branch((P & FlagC) == 0);
            case 0xB0: return Branch((P & FlagC) != 0);
            case 0xD0: return Branch((P & FlagZ) == 0);
            case 0xF0: return Branch((P & FlagZ) != 0);
            case 0x80: return Branch(true);
            case 0x44: // BSR
                {
                    sbyte d = (sbyte)Fetch();
                    ushort ret = (ushort)(PC - 1);
                    Push((byte)(ret >> 8)); Push((byte)ret);
                    PC = (ushort)(PC + d);
                    return 8;
                }
            // jumps and returns
            case 0x4C: PC = (ushort)Fetch16(); return 4;
            case 0x6C: { int a = Fetch16(); PC = (ushort)(Read(a) | Read((a + 1) & 0xFFFF) << 8); return 7; }
            case 0x7C: { int a = (Fetch16() + X) & 0xFFFF; PC = (ushort)(Read(a) | Read((a + 1) & 0xFFFF) << 8); return 7; }
            case 0x20:
                {
                    int a = Fetch16();
                    ushort ret = (ushort)(PC - 1);
                    Push((byte)(ret >> 8)); Push((byte)ret);
                    PC = (ushort)a;
                    return 7;
                }
            case 0x60: { int lo = Pull(); PC = (ushort)((lo | Pull() << 8) + 1); return 7; }
            case 0x40:
                {
                    P = (byte)(Pull() | FlagB); // T as pulled: the instruction returned to runs with it (pcetech.txt)
                    int lo = Pull();
                    PC = (ushort)(lo | Pull() << 8);
                    return 7;
                }
            case 0x00: // BRK: skips the byte after it, pushes B set, IRQ2's vector
                {
                    ushort ret = (ushort)(PC + 1);
                    Push((byte)(ret >> 8)); Push((byte)ret);
                    Push((byte)(P | FlagB));
                    P = (byte)((P | FlagI) & ~(FlagD | FlagT));
                    PC = (ushort)(Read(0xFFF6) | Read(0xFFF7) << 8);
                    return 8;
                }
            // stack
            case 0x48: Push(A); return 3;
            case 0xDA: Push(X); return 3;
            case 0x5A: Push(Y); return 3;
            case 0x08: Push((byte)(P | FlagB)); return 3;
            case 0x68: A = Pull(); SetNz(A); return 4;
            case 0xFA: X = Pull(); SetNz(X); return 4;
            case 0x7A: Y = Pull(); SetNz(Y); return 4;
            case 0x28: { byte was = P; P = (byte)(Pull() | FlagB); _irqDelay = (was & ~P & FlagI) != 0; return 4; }
            // transfers, swaps, clears
            case 0xAA: X = A; SetNz(X); return 2;
            case 0xA8: Y = A; SetNz(Y); return 2;
            case 0x8A: A = X; SetNz(A); return 2;
            case 0x98: A = Y; SetNz(A); return 2;
            case 0xBA: X = S; SetNz(X); return 2;
            case 0x9A: S = X; return 2;
            case 0x22: (A, X) = (X, A); return 3;
            case 0x42: (A, Y) = (Y, A); return 3;
            case 0x02: (X, Y) = (Y, X); return 3;
            case 0x62: A = 0; return 2;
            case 0x82: X = 0; return 2;
            case 0xC2: Y = 0; return 2;
            // flags
            case 0x18: P &= unchecked((byte)~FlagC); return 2;
            case 0x38: P |= FlagC; return 2;
            case 0x58: _irqDelay = (P & FlagI) != 0; P &= unchecked((byte)~FlagI); return 2;
            case 0x78: P |= FlagI; return 2;
            case 0xD8: P &= unchecked((byte)~FlagD); return 2;
            case 0xF8: P |= FlagD; return 2;
            case 0xB8: P &= unchecked((byte)~FlagV); return 2;
            case 0xF4: P |= FlagT; return 2;
            // HuC6280 specials
            case 0x54: HighSpeed = false; return 3;
            case 0xD4: HighSpeed = true; return 3;
            case 0x53: return Tam();
            case 0x43: return Tma();
            case 0x03: _bus.StoreVdc(0, Fetch()); return 5;
            case 0x13: _bus.StoreVdc(2, Fetch()); return 5;
            case 0x23: _bus.StoreVdc(3, Fetch()); return 5;
            case 0x73: case 0xC3: case 0xD3: case 0xE3: case 0xF3: return BlockStart(op);
            case 0xEA: return 2;
            default: return 2; // undefined opcodes: 2-cycle NOPs that change nothing but T (pcetech.txt)
        }
    }
}
