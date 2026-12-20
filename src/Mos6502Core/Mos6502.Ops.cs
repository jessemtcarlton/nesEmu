namespace Mos6502Core;

// The instruction set. Most opcodes follow the 6502's regular layout (aaa bbb cc: operation, addressing mode, group) and are
// decoded in Grouped; the rest (stack, flags, branches, jumps, transfers and the odd undocumented ones) have their own cases.
public sealed partial class Mos6502
{
    void Execute(byte op)
    {
        if (_cmos && ExecuteCmos(op)) return;
        switch (op)
        {
            case 0x00: Fetch(); Interrupt(true); return;
            case 0x20: Jsr(); return;
            case 0x40: Rti(); return;
            case 0x60: Rts(); return;
            case 0x08: Read(PC); Push((byte)(P | FlagB | FlagU)); return;
            case 0x28: Read(PC); Read((ushort)(0x100 | S)); P = (byte)(Pull() & ~FlagB | FlagU); return;
            case 0x48: Read(PC); Push(A); return;
            case 0x68: Read(PC); Read((ushort)(0x100 | S)); A = Pull(); SetNz(A); return;
            case 0x4C: PC = FetchWord(); return;
            case 0x6C: JmpIndirect(); return;

            case 0x10: Branch(!Flag(FlagN)); return;
            case 0x30: Branch(Flag(FlagN)); return;
            case 0x50: Branch(!Flag(FlagV)); return;
            case 0x70: Branch(Flag(FlagV)); return;
            case 0x90: Branch(!Flag(FlagC)); return;
            case 0xB0: Branch(Flag(FlagC)); return;
            case 0xD0: Branch(!Flag(FlagZ)); return;
            case 0xF0: Branch(Flag(FlagZ)); return;

            case 0x18: Read(PC); P &= unchecked((byte)~FlagC); return;
            case 0x38: Read(PC); P |= FlagC; return;
            case 0x58: Read(PC); P &= unchecked((byte)~FlagI); return;
            case 0x78: Read(PC); P |= FlagI; return;
            case 0xB8: Read(PC); P &= unchecked((byte)~FlagV); return;
            case 0xD8: Read(PC); P &= unchecked((byte)~FlagD); return;
            case 0xF8: Read(PC); P |= FlagD; return;

            case 0x88: Read(PC); SetNz(--Y); return;
            case 0xC8: Read(PC); SetNz(++Y); return;
            case 0xCA: Read(PC); SetNz(--X); return;
            case 0xE8: Read(PC); SetNz(++X); return;
            case 0x8A: Read(PC); A = X; SetNz(A); return;
            case 0x98: Read(PC); A = Y; SetNz(A); return;
            case 0xA8: Read(PC); Y = A; SetNz(Y); return;
            case 0xAA: Read(PC); X = A; SetNz(X); return;
            case 0xBA: Read(PC); X = S; SetNz(X); return;
            case 0x9A: Read(PC); S = X; return;
            case 0xEA or 0x1A or 0x3A or 0x5A or 0x7A or 0xDA or 0xFA: Read(PC); return;

            case 0x0A: Read(PC); A = Asl(A); return;
            case 0x2A: Read(PC); A = Rol(A); return;
            case 0x4A: Read(PC); A = Lsr(A); return;
            case 0x6A: Read(PC); A = Ror(A); return;

            case 0x02 or 0x12 or 0x22 or 0x32 or 0x42 or 0x52 or 0x62 or 0x72 or 0x92 or 0xB2 or 0xD2 or 0xF2: Jam(); return;

            // undocumented immediates
            case 0x0B or 0x2B: A &= Fetch(); SetNz(A); SetFlag(FlagC, (A & 0x80) != 0); return;     // ANC
            case 0x4B: A &= Fetch(); A = Lsr(A); return;                                             // ALR
            case 0x6B: Arr(Fetch()); return;                                                         // ARR
            case 0x8B: A = (byte)((A | 0xEE) & X & Fetch()); SetNz(A); return;                       // ANE (unstable; the common EEh)
            case 0xAB: A = X = (byte)((A | 0xEE) & Fetch()); SetNz(A); return;                       // LXA (unstable; the common EEh)
            case 0xCB: { int t = (A & X) - Fetch(); SetFlag(FlagC, t >= 0); X = (byte)t; SetNz(X); return; } // SBX
            case 0xEB: Sbc(Fetch()); return;
            case 0x80 or 0x82 or 0x89 or 0xC2 or 0xE2: Fetch(); return;                              // NOP #

            // undocumented stores whose value is ANDed with the address's high byte + 1
            case 0x93: { byte p = Fetch(); byte lo = Read(p); byte hi = Read((byte)(p + 1)); StoreHigh((ushort)(lo | hi << 8), Y, (byte)(A & X)); return; }
            case 0x9F: StoreHigh(FetchWord(), Y, (byte)(A & X)); return;                              // SHA abs,Y
            case 0x9B: S = (byte)(A & X); StoreHigh(FetchWord(), Y, S); return;                        // TAS
            case 0x9C: StoreHigh(FetchWord(), X, Y); return;                                          // SHY
            case 0x9E: StoreHigh(FetchWord(), Y, X); return;                                          // SHX
            case 0xBB: { byte v = (byte)(Read(AbsIdxRead(Y)) & S); A = X = S = v; SetNz(v); return; } // LAS

            default: Grouped(op); return;
        }
    }

    enum Access { Read, Write, Modify }

    /// <summary>The regular opcodes: aaa (operation) bbb (addressing mode) cc (group).</summary>
    void Grouped(byte op)
    {
        int cc = op & 3, bbb = op >> 2 & 7, aaa = op >> 5;
        Access access = aaa == 4 ? Access.Write : cc <= 1 || aaa == 5 ? Access.Read : Access.Modify;
        // X / Y loads and stores (and SAX / LAX) index by Y where the others index by X
        byte index = cc >= 2 && aaa is 4 or 5 ? Y : X;

        if ((cc & 1) != 0 ? bbb == 2 : bbb == 0)
        {
            _ea = 0;
            ReadOp(cc, aaa, Fetch());
            return;
        }
        ushort ea = bbb switch
        {
            0 => IndexedIndirect(),
            1 => Fetch(),
            3 => FetchWord(),
            4 => access == Access.Read ? IndirectIndexedRead() : IndirectIndexedWrite(),
            5 => ZeroPageIndexed(index),
            6 => access == Access.Read ? AbsIdxRead(Y) : AbsIdxWrite(Y),
            _ => access == Access.Read ? AbsIdxRead(index) : AbsIdxWrite(index),
        };
        _ea = ea;
        switch (access)
        {
            case Access.Read:
                {
                    byte v = Read(ea);
                    // BIT, CPY and CPX have no indexed forms: those opcodes are NOPs that read
                    if (cc != 0 || aaa == 5 || bbb is 1 or 3) ReadOp(cc, aaa, v);
                    return;
                }
            case Access.Write:
                Write(ea, cc switch { 0 => Y, 1 => A, 2 => X, _ => (byte)(A & X) });
                return;
            default:
                {
                    byte v = Read(ea);
                    if (_cmos) Read(ea); else Write(ea, v);
                    v = ModifyOp(aaa, v);
                    Write(ea, v);
                    if (cc == 3) CombinedOp(aaa, v);
                    return;
                }
        }
    }

    void ReadOp(int cc, int aaa, byte v)
    {
        switch (cc)
        {
            case 0:
                switch (aaa)
                {
                    case 1: Bit(v); break;
                    case 5: Y = v; SetNz(v); break;
                    case 6: Compare(Y, v); break;
                    case 7: Compare(X, v); break;
                    default: break;                     // NOP with an operand
                }
                break;
            case 1:
                switch (aaa)
                {
                    case 0: A |= v; SetNz(A); break;
                    case 1: A &= v; SetNz(A); break;
                    case 2: A ^= v; SetNz(A); break;
                    case 3: Adc(v); break;
                    case 5: A = v; SetNz(A); break;
                    case 6: Compare(A, v); break;
                    default: Sbc(v); break;
                }
                break;
            case 2: X = v; SetNz(v); break;              // LDX
            default: A = X = v; SetNz(v); break;         // LAX
        }
    }

    byte ModifyOp(int aaa, byte v) => aaa switch
    {
        0 => Asl(v),
        1 => Rol(v),
        2 => Lsr(v),
        3 => Ror(v),
        6 => Dec(v),
        _ => Inc(v),
    };

    /// <summary>The second half of SLO / RLA / SRE / RRA / DCP / ISC.</summary>
    void CombinedOp(int aaa, byte v)
    {
        switch (aaa)
        {
            case 0: A |= v; SetNz(A); break;
            case 1: A &= v; SetNz(A); break;
            case 2: A ^= v; SetNz(A); break;
            case 3: Adc(v); break;
            case 6: Compare(A, v); break;
            default: Sbc(v); break;
        }
    }

    // ---------------------------------------------------------------- addressing modes

    ushort ZeroPageIndexed(byte index)
    {
        byte b = Fetch();
        Read(b);
        return (byte)(b + index);
    }

    /// <summary>abs,X / abs,Y for a read: the extra cycle only when the index crosses a page.</summary>
    ushort AbsIdxRead(byte index)
    {
        ushort b = FetchWord();
        ushort ea = (ushort)(b + index);
        if (((b ^ ea) & 0xFF00) != 0) Read(_cmos ? (ushort)(PC - 1) : (ushort)(b & 0xFF00 | ea & 0xFF));
        return ea;
    }

    /// <summary>abs,X / abs,Y for a write or read-modify-write: the extra cycle always.</summary>
    ushort AbsIdxWrite(byte index)
    {
        ushort b = FetchWord();
        ushort ea = (ushort)(b + index);
        // the CMOS chips read the last operand byte again instead of the half-built address
        Read(_cmos ? (ushort)(PC - 1) : (ushort)(b & 0xFF00 | ea & 0xFF));
        return ea;
    }

    ushort IndexedIndirect()
    {
        byte p = Fetch();
        Read(p);
        p += X;
        byte lo = Read(p);
        return (ushort)(lo | Read((byte)(p + 1)) << 8);
    }

    ushort IndirectIndexedRead()
    {
        byte p = Fetch();
        byte lo = Read(p);
        ushort b = (ushort)(lo | Read((byte)(p + 1)) << 8);
        ushort ea = (ushort)(b + Y);
        if (((b ^ ea) & 0xFF00) != 0) Read(_cmos ? (ushort)(PC - 1) : (ushort)(b & 0xFF00 | ea & 0xFF));
        return ea;
    }

    ushort IndirectIndexedWrite()
    {
        byte p = Fetch();
        byte lo = Read(p);
        ushort b = (ushort)(lo | Read((byte)(p + 1)) << 8);
        ushort ea = (ushort)(b + Y);
        Read(_cmos ? (ushort)(PC - 1) : (ushort)(b & 0xFF00 | ea & 0xFF));
        return ea;
    }

    /// <summary>SHA / SHX / SHY / TAS: the value is ANDed with the base address's high byte + 1, and when the index crosses a
    /// page the written address's high byte is that value too.</summary>
    void StoreHigh(ushort b, byte index, byte reg)
    {
        ushort ea = (ushort)(b + index);
        Read((ushort)(b & 0xFF00 | ea & 0xFF));
        byte v = (byte)(reg & ((b >> 8) + 1));
        if (((b ^ ea) & 0xFF00) != 0) ea = (ushort)(v << 8 | ea & 0xFF);
        Write(ea, v);
    }

    // ---------------------------------------------------------------- control flow

    /// <summary>A relative branch; <paramref name="rereadPc"/>: the page-crossing cycle reads PC again rather than the
    /// half-built target (the Rockwell / WDC bit branches).</summary>
    void Branch(bool taken, bool rereadPc = false)
    {
        sbyte off = (sbyte)Fetch();
        if (!taken) return;
        bool irq1 = _irqPrev && _irqCur, nmi1 = _nmiPrev && _nmiCur;
        Read(PC);
        ushort target = (ushort)(PC + off);
        if (((target ^ PC) & 0xFF00) != 0)
        {
            Read(rereadPc ? PC : (ushort)(PC & 0xFF00 | target & 0xFF));
            PC = target;
            return;
        }
        PC = target;
        // a taken branch that stays on its page does not sample the interrupts again in its last cycle
        _irqPrev = irq1;
        _nmiPrev = nmi1;
    }

    void Jsr()
    {
        byte lo = Fetch();
        Read((ushort)(0x100 | S));
        Push((byte)(PC >> 8));
        Push((byte)PC);
        PC = (ushort)(lo | Read(PC) << 8);
    }

    void Rts()
    {
        Read(PC);
        Read((ushort)(0x100 | S));
        byte lo = Pull();
        PC = (ushort)(lo | Pull() << 8);
        Read(PC++);
    }

    void Rti()
    {
        Read(PC);
        Read((ushort)(0x100 | S));
        P = (byte)(Pull() & ~FlagB | FlagU);
        byte lo = Pull();
        PC = (ushort)(lo | Pull() << 8);
    }

    void JmpIndirect()
    {
        ushort p = FetchWord();
        byte lo = Read(p);
        if (_cmos)
        {
            // the page wrap is fixed with one more cycle: the wrapped address is read first, then the right one
            Read((ushort)(p & 0xFF00 | (p + 1) & 0xFF));
            PC = (ushort)(lo | Read((ushort)(p + 1)) << 8);
        }
        else
        {
            // the NMOS chip does not carry into the pointer's high byte
            PC = (ushort)(lo | Read((ushort)(p & 0xFF00 | (p + 1) & 0xFF)) << 8);
        }
    }

    /// <summary>KIL / JAM: the CPU stops with its bus in a fixed pattern of reads until it is reset.</summary>
    void Jam()
    {
        Read(PC);
        Read(0xFFFF);
        Read(0xFFFE);
        Read(0xFFFE);
        for (int i = 0; i < 6; i++) Read(0xFFFF);
        Jammed = true;
    }

    // ---------------------------------------------------------------- arithmetic

    byte Asl(byte v) { SetFlag(FlagC, (v & 0x80) != 0); v <<= 1; SetNz(v); return v; }
    byte Lsr(byte v) { SetFlag(FlagC, (v & 1) != 0); v >>= 1; SetNz(v); return v; }
    byte Rol(byte v) { int r = v << 1 | (P & FlagC); SetFlag(FlagC, r > 0xFF); SetNz((byte)r); return (byte)r; }
    byte Ror(byte v) { int r = v >> 1 | (P & FlagC) << 7; SetFlag(FlagC, (v & 1) != 0); SetNz((byte)r); return (byte)r; }
    byte Inc(byte v) { v++; SetNz(v); return v; }
    byte Dec(byte v) { v--; SetNz(v); return v; }

    void Compare(byte reg, byte v)
    {
        int t = reg - v;
        SetFlag(FlagC, t >= 0);
        SetNz((byte)t);
    }

    void Bit(byte v)
    {
        P = (byte)(P & ~(FlagN | FlagV | FlagZ) | (v & (FlagN | FlagV)) | ((A & v) == 0 ? FlagZ : 0));
    }

    void Adc(byte v)
    {
        int c = P & FlagC;
        if (!Flag(FlagD))
        {
            int r = A + v + c;
            SetFlag(FlagV, (~(A ^ v) & (A ^ r) & 0x80) != 0);
            SetFlag(FlagC, r > 0xFF);
            A = (byte)r;
            SetNz(A);
            return;
        }
        // decimal: the low digit is adjusted, then the high one; the NMOS chip takes N and V before the high adjust and Z from
        // the binary sum, the CMOS chips take N and Z from the result (and spend a cycle on it)
        int al = (A & 0x0F) + (v & 0x0F) + c;
        if (al >= 0x0A) al = ((al + 0x06) & 0x0F) + 0x10;
        int a = (A & 0xF0) + (v & 0xF0) + al;
        bool vflag = (~(A ^ v) & (A ^ a) & 0x80) != 0;
        bool n = (a & 0x80) != 0;
        bool z = ((A + v + c) & 0xFF) == 0;
        if (a >= 0xA0) a += 0x60;
        SetFlag(FlagC, a >= 0x100);
        SetFlag(FlagV, vflag);
        A = (byte)a;
        if (_cmos)
        {
            DecimalCycle();
            SetNz(A);
        }
        else
        {
            SetFlag(FlagN, n);
            SetFlag(FlagZ, z);
        }
    }

    void Sbc(byte v)
    {
        int b = 1 - (P & FlagC);
        int r = A - v - b;
        if (!Flag(FlagD))
        {
            SetFlag(FlagV, ((A ^ v) & (A ^ r) & 0x80) != 0);
            SetFlag(FlagC, r >= 0);
            A = (byte)r;
            SetNz(A);
            return;
        }
        bool vflag = ((A ^ v) & (A ^ r) & 0x80) != 0;
        bool carry = r >= 0;
        int al = (A & 0x0F) - (v & 0x0F) - b;
        int a;
        if (_cmos)
        {
            a = r;
            if (a < 0) a -= 0x60;
            if (al < 0) a -= 0x06;
            A = (byte)a;
            DecimalCycle();
            SetFlag(FlagV, vflag);
            SetFlag(FlagC, carry);
            SetNz(A);
            return;
        }
        // NMOS: every flag from the binary difference
        if (al < 0) al = ((al - 0x06) & 0x0F) - 0x10;
        a = (A & 0xF0) - (v & 0xF0) + al;
        if (a < 0) a -= 0x60;
        SetNz((byte)r);
        SetFlag(FlagV, vflag);
        SetFlag(FlagC, carry);
        A = (byte)a;
    }

    /// <summary>ARR: AND, then ROR with its own flags (C from bit 6, V from bits 6 xor 5); in decimal mode the NMOS chip
    /// adjusts each digit of the result.</summary>
    void Arr(byte imm)
    {
        int t = A & imm;
        int r = t >> 1 | (P & FlagC) << 7;
        if (!Flag(FlagD))
        {
            A = (byte)r;
            SetNz(A);
            SetFlag(FlagC, (r & 0x40) != 0);
            SetFlag(FlagV, ((r >> 6 ^ r >> 5) & 1) != 0);
            return;
        }
        SetFlag(FlagN, (P & FlagC) != 0);
        SetFlag(FlagZ, r == 0);
        SetFlag(FlagV, ((t ^ r) & 0x40) != 0);
        int al = t & 0x0F, ah = t >> 4;
        if (al + (al & 1) > 5) r = r & 0xF0 | (r + 6) & 0x0F;
        bool c = ah + (ah & 1) > 5;
        if (c) r = (r + 0x60) & 0xFF;
        SetFlag(FlagC, c);
        A = (byte)r;
    }
}
