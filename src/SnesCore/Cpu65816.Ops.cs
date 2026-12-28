namespace SnesCore;

/// <summary>Addressing modes and the instruction set.</summary>
public sealed partial class Cpu65816
{
    // ---------------------------------------------------------------- addressing modes (set _ea / _eaWrap, spend the cycles)

    void DpEa(int off)
    {
        if (E && (D & 0xFF) == 0) { _ea = (uint)((D & 0xFF00) | (off & 0xFF)); _eaWrap = 2; }
        else { _ea = (uint)((D + off) & 0xFFFF); _eaWrap = 1; }
    }

    void AddrDp()
    {
        byte o = Fetch8();
        if ((D & 0xFF) != 0) Idle();
        DpEa(o);
    }

    void AddrDpIndexed(ushort index)
    {
        byte o = Fetch8();
        if ((D & 0xFF) != 0) Idle();
        Idle();
        if (E && (D & 0xFF) == 0) { _ea = (uint)((D & 0xFF00) | ((o + index) & 0xFF)); _eaWrap = 2; }
        else { _ea = (uint)((D + o + index) & 0xFFFF); _eaWrap = 1; }
    }

    ushort ReadPointer16()
    {
        byte lo = Read(_ea);
        return (ushort)(lo | Read(Next(_ea)) << 8);
    }

    uint ReadPointer24()
    {
        byte lo = Read(_ea);
        uint a2 = Next(_ea);
        byte mid = Read(a2);
        byte bank = Read(Next(a2));
        return (uint)(lo | mid << 8 | bank << 16);
    }

    void AddrDpIndirect()
    {
        AddrDp();
        ushort p = ReadPointer16();
        _ea = (uint)DBR << 16 | p; _eaWrap = 0;
    }

    void AddrDpIndirectX()
    {
        byte o = Fetch8();
        if ((D & 0xFF) != 0) Idle();
        Idle();
        uint lo;
        if (E && (D & 0xFF) == 0) lo = (uint)((D & 0xFF00) | ((o + X) & 0xFF));
        else lo = (uint)((D + o + X) & 0xFFFF);
        // emulation mode: the pointer's high byte comes from the same page even when DL is not zero (gilyon cputest)
        _ea = lo; _eaWrap = E ? (byte)2 : (byte)1;
        ushort p = ReadPointer16();
        _ea = (uint)DBR << 16 | p; _eaWrap = 0;
    }

    void AddrDpIndirectY(bool write)
    {
        AddrDp();
        ushort p = ReadPointer16();
        uint b = (uint)DBR << 16 | p;
        _ea = (b + Y) & 0xFFFFFF; _eaWrap = 0;
        if (write || !X8 || ((b ^ _ea) & 0xFFFF00) != 0) Idle();
    }

    void AddrDpIndirectLong(ushort index)
    {
        AddrDp();
        _eaWrap = 1; // the 65C816's own modes never wrap inside the page, even in emulation mode
        uint p = ReadPointer24();
        _ea = (p + index) & 0xFFFFFF; _eaWrap = 0;
    }

    void AddrAbs()
    {
        _ea = (uint)DBR << 16 | Fetch16(); _eaWrap = 0;
    }

    void AddrAbsIndexed(ushort index, bool write)
    {
        uint b = (uint)DBR << 16 | Fetch16();
        _ea = (b + index) & 0xFFFFFF; _eaWrap = 0;
        if (write || !X8 || ((b ^ _ea) & 0xFFFF00) != 0) Idle();
    }

    void AddrLong(ushort index)
    {
        _ea = (Fetch24() + index) & 0xFFFFFF; _eaWrap = 0;
    }

    void AddrStackRel()
    {
        byte o = Fetch8();
        Idle();
        _ea = (uint)((S + o) & 0xFFFF); _eaWrap = 1;
    }

    void AddrStackRelIndirectY()
    {
        AddrStackRel();
        ushort p = ReadPointer16();
        Idle();
        _ea = (((uint)DBR << 16 | p) + Y) & 0xFFFFFF; _eaWrap = 0;
    }

    /// <summary>The addressing mode of the ORA/AND/EOR/ADC/STA/LDA/CMP/SBC group from the opcode's low five bits. False for
    /// immediate (no address).</summary>
    bool AluAddress(int low, bool write)
    {
        switch (low)
        {
            case 0x01: AddrDpIndirectX(); return true;
            case 0x03: AddrStackRel(); return true;
            case 0x05: AddrDp(); return true;
            case 0x07: AddrDpIndirectLong(0); return true;
            case 0x09: return false;
            case 0x0D: AddrAbs(); return true;
            case 0x0F: AddrLong(0); return true;
            case 0x11: AddrDpIndirectY(write); return true;
            case 0x12: AddrDpIndirect(); return true;
            case 0x13: AddrStackRelIndirectY(); return true;
            case 0x15: AddrDpIndexed(X); return true;
            case 0x17: AddrDpIndirectLong(Y); return true;
            case 0x19: AddrAbsIndexed(Y, write); return true;
            case 0x1D: AddrAbsIndexed(X, write); return true;
            default: AddrLong(X); return true; // 0x1F
        }
    }

    ushort ImmM() => M8 ? Fetch8() : Fetch16();
    ushort ImmX() => X8 ? Fetch8() : Fetch16();

    // ---------------------------------------------------------------- arithmetic

    void Adc(ushort v)
    {
        int c = P & FlagC;
        if (M8)
        {
            int a = A & 0xFF, b = v & 0xFF, r;
            if ((P & FlagD) == 0) r = a + b + c;
            else
            {
                r = (a & 0x0F) + (b & 0x0F) + c;
                if (r > 0x09) r += 0x06;
                c = r > 0x0F ? 0x10 : 0;
                r = (a & 0xF0) + (b & 0xF0) + c + (r & 0x0F);
            }
            SetV((~(a ^ b) & (a ^ r) & 0x80) != 0);
            if ((P & FlagD) != 0 && r > 0x9F) r += 0x60;
            SetC(r > 0xFF);
            A = (ushort)((A & 0xFF00) | (r & 0xFF));
            SetNZ8(r);
        }
        else
        {
            int a = A, b = v, r;
            if ((P & FlagD) == 0) r = a + b + c;
            else
            {
                r = (a & 0x000F) + (b & 0x000F) + c;
                if (r > 0x0009) r += 0x0006;
                c = r > 0x000F ? 0x0010 : 0;
                r = (a & 0x00F0) + (b & 0x00F0) + c + (r & 0x000F);
                if (r > 0x009F) r += 0x0060;
                c = r > 0x00FF ? 0x0100 : 0;
                r = (a & 0x0F00) + (b & 0x0F00) + c + (r & 0x00FF);
                if (r > 0x09FF) r += 0x0600;
                c = r > 0x0FFF ? 0x1000 : 0;
                r = (a & 0xF000) + (b & 0xF000) + c + (r & 0x0FFF);
            }
            SetV((~(a ^ b) & (a ^ r) & 0x8000) != 0);
            if ((P & FlagD) != 0 && r > 0x9FFF) r += 0x6000;
            SetC(r > 0xFFFF);
            A = (ushort)r;
            SetNZ16(r);
        }
    }

    void Sbc(ushort v)
    {
        int c = P & FlagC;
        if (M8)
        {
            int a = A & 0xFF, b = ~v & 0xFF, r;
            if ((P & FlagD) == 0) r = a + b + c;
            else
            {
                r = (a & 0x0F) + (b & 0x0F) + c;
                if (r <= 0x0F) r -= 0x06;
                c = r > 0x0F ? 0x10 : 0;
                r = (a & 0xF0) + (b & 0xF0) + c + (r & 0x0F);
            }
            SetV((~(a ^ b) & (a ^ r) & 0x80) != 0);
            if ((P & FlagD) != 0 && r <= 0xFF) r -= 0x60;
            SetC(r > 0xFF);
            A = (ushort)((A & 0xFF00) | (r & 0xFF));
            SetNZ8(r);
        }
        else
        {
            int a = A, b = ~v & 0xFFFF, r;
            if ((P & FlagD) == 0) r = a + b + c;
            else
            {
                r = (a & 0x000F) + (b & 0x000F) + c;
                if (r <= 0x000F) r -= 0x0006;
                c = r > 0x000F ? 0x0010 : 0;
                r = (a & 0x00F0) + (b & 0x00F0) + c + (r & 0x000F);
                if (r <= 0x00FF) r -= 0x0060;
                c = r > 0x00FF ? 0x0100 : 0;
                r = (a & 0x0F00) + (b & 0x0F00) + c + (r & 0x00FF);
                if (r <= 0x0FFF) r -= 0x0600;
                c = r > 0x0FFF ? 0x1000 : 0;
                r = (a & 0xF000) + (b & 0xF000) + c + (r & 0x0FFF);
            }
            SetV((~(a ^ b) & (a ^ r) & 0x8000) != 0);
            if ((P & FlagD) != 0 && r <= 0xFFFF) r -= 0x6000;
            SetC(r > 0xFFFF);
            A = (ushort)r;
            SetNZ16(r);
        }
    }

    void Compare(ushort reg, ushort v, bool eight)
    {
        if (eight)
        {
            int r = (reg & 0xFF) - (v & 0xFF);
            SetC(r >= 0); SetNZ8(r);
        }
        else
        {
            int r = reg - v;
            SetC(r >= 0); SetNZ16(r);
        }
    }

    void AluOp(int op, ushort v)
    {
        switch (op)
        {
            case 0: LoadA(M8 ? (ushort)((A | v) & 0xFF) : (ushort)(A | v)); break;
            case 1: LoadA(M8 ? (ushort)(A & v & 0xFF) : (ushort)(A & v)); break;
            case 2: LoadA(M8 ? (ushort)((A ^ v) & 0xFF) : (ushort)(A ^ v)); break;
            case 3: Adc(v); break;
            case 5: LoadA(v); break;
            case 6: Compare(A, v, M8); break;
            default: Sbc(v); break;
        }
    }

    // ---------------------------------------------------------------- read-modify-write

    delegate ushort RmwOp(Cpu65816 c, ushort v);

    static readonly RmwOp OpAsl = static (c, v) => c.Shift(v, left: true, rotate: false);
    static readonly RmwOp OpRol = static (c, v) => c.Shift(v, left: true, rotate: true);
    static readonly RmwOp OpLsr = static (c, v) => c.Shift(v, left: false, rotate: false);
    static readonly RmwOp OpRor = static (c, v) => c.Shift(v, left: false, rotate: true);
    static readonly RmwOp OpInc = static (c, v) => c.IncDec(v, 1);
    static readonly RmwOp OpDec = static (c, v) => c.IncDec(v, -1);
    static readonly RmwOp OpTsb = static (c, v) => c.TestBits(v, set: true);
    static readonly RmwOp OpTrb = static (c, v) => c.TestBits(v, set: false);

    ushort Shift(ushort v, bool left, bool rotate)
    {
        int carryIn = rotate ? P & FlagC : 0;
        if (M8)
        {
            int r;
            if (left) { SetC((v & 0x80) != 0); r = (v << 1 | carryIn) & 0xFF; }
            else { SetC((v & 1) != 0); r = (v & 0xFF) >> 1 | carryIn << 7; }
            SetNZ8(r);
            return (ushort)r;
        }
        else
        {
            int r;
            if (left) { SetC((v & 0x8000) != 0); r = (v << 1 | carryIn) & 0xFFFF; }
            else { SetC((v & 1) != 0); r = v >> 1 | carryIn << 15; }
            SetNZ16(r);
            return (ushort)r;
        }
    }

    ushort IncDec(ushort v, int d)
    {
        int r = v + d;
        if (M8) { SetNZ8(r); return (ushort)(r & 0xFF); }
        SetNZ16(r);
        return (ushort)r;
    }

    ushort TestBits(ushort v, bool set)
    {
        ushort a = M8 ? (ushort)(A & 0xFF) : A;
        SetZ((v & a) == 0);
        return set ? (ushort)(v | a) : (ushort)(v & ~a);
    }

    /// <summary>Read, internal cycle (a dummy write of the old value in emulation mode), write high byte then low byte.</summary>
    void Rmw(RmwOp op)
    {
        if (M8)
        {
            byte v = Read(_ea);
            Idle(); // emulation mode: a write cycle without VDA (no memory access), native: internal
            Write(_ea, (byte)op(this, v));
        }
        else
        {
            byte lo = Read(_ea);
            uint hiAddr = Next(_ea);
            byte hi = Read(hiAddr);
            Idle();
            ushort r = op(this, (ushort)(lo | hi << 8));
            Write(hiAddr, (byte)(r >> 8));
            Write(_ea, (byte)r);
        }
    }

    void RmwA(RmwOp op)
    {
        Idle();
        if (M8) A = (ushort)((A & 0xFF00) | op(this, (ushort)(A & 0xFF)));
        else A = op(this, A);
    }

    // ---------------------------------------------------------------- branches and stack helpers

    void Branch(bool take)
    {
        sbyte off = (sbyte)Fetch8();
        if (!take) return;
        Idle();
        ushort to = (ushort)(PC + off);
        if (E && ((to ^ PC) & 0xFF00) != 0) Idle();
        PC = to;
    }

    void PushReg(ushort v, bool eight)
    {
        Idle();
        if (!eight) Push((byte)(v >> 8));
        Push((byte)v);
    }

    ushort PullReg(bool eight)
    {
        Idle(); Idle();
        byte lo = Pull();
        return eight ? lo : (ushort)(lo | Pull() << 8);
    }

    void Bit(ushort v, bool immediate)
    {
        if (M8)
        {
            SetZ((v & A & 0xFF) == 0);
            if (!immediate) P = (byte)((P & 0x3F) | (v & 0xC0));
        }
        else
        {
            SetZ((v & A) == 0);
            if (!immediate) P = (byte)((P & 0x3F) | ((v >> 8) & 0xC0));
        }
    }

    void BlockMove(int step)
    {
        byte dst = Fetch8(), src = Fetch8();
        DBR = dst;
        byte v = Read((uint)src << 16 | X);
        Write((uint)dst << 16 | Y, v);
        Idle(); Idle();
        if (X8) { X = (byte)(X + step); Y = (byte)(Y + step); }
        else { X = (ushort)(X + step); Y = (ushort)(Y + step); }
        if (A-- != 0) PC -= 3;
    }

    // ---------------------------------------------------------------- the instruction set

    void Execute(byte op)
    {
        // the ORA/AND/EOR/ADC/STA/LDA/CMP/SBC group
        int low = op & 0x1F;
        if (((low & 1) == 1 && (low & 0x0F) != 0x0B) || low == 0x12)
        {
            if (op == 0x89) { Bit(ImmM(), true); return; } // BIT #imm sits where STA #imm would be
            int group = op >> 5;
            if (group == 4)
            {
                AluAddress(low, write: true);
                WriteEa(A, M8);
                return;
            }
            ushort v = AluAddress(low, write: false) ? ReadEaM() : ImmM();
            AluOp(group, v);
            return;
        }

        switch (op)
        {
            // ---- read-modify-write
            case 0x06: AddrDp(); Rmw(OpAsl); break;
            case 0x0E: AddrAbs(); Rmw(OpAsl); break;
            case 0x16: AddrDpIndexed(X); Rmw(OpAsl); break;
            case 0x1E: AddrAbsIndexed(X, true); Rmw(OpAsl); break;
            case 0x0A: RmwA(OpAsl); break;
            case 0x26: AddrDp(); Rmw(OpRol); break;
            case 0x2E: AddrAbs(); Rmw(OpRol); break;
            case 0x36: AddrDpIndexed(X); Rmw(OpRol); break;
            case 0x3E: AddrAbsIndexed(X, true); Rmw(OpRol); break;
            case 0x2A: RmwA(OpRol); break;
            case 0x46: AddrDp(); Rmw(OpLsr); break;
            case 0x4E: AddrAbs(); Rmw(OpLsr); break;
            case 0x56: AddrDpIndexed(X); Rmw(OpLsr); break;
            case 0x5E: AddrAbsIndexed(X, true); Rmw(OpLsr); break;
            case 0x4A: RmwA(OpLsr); break;
            case 0x66: AddrDp(); Rmw(OpRor); break;
            case 0x6E: AddrAbs(); Rmw(OpRor); break;
            case 0x76: AddrDpIndexed(X); Rmw(OpRor); break;
            case 0x7E: AddrAbsIndexed(X, true); Rmw(OpRor); break;
            case 0x6A: RmwA(OpRor); break;
            case 0xE6: AddrDp(); Rmw(OpInc); break;
            case 0xEE: AddrAbs(); Rmw(OpInc); break;
            case 0xF6: AddrDpIndexed(X); Rmw(OpInc); break;
            case 0xFE: AddrAbsIndexed(X, true); Rmw(OpInc); break;
            case 0x1A: RmwA(OpInc); break;
            case 0xC6: AddrDp(); Rmw(OpDec); break;
            case 0xCE: AddrAbs(); Rmw(OpDec); break;
            case 0xD6: AddrDpIndexed(X); Rmw(OpDec); break;
            case 0xDE: AddrAbsIndexed(X, true); Rmw(OpDec); break;
            case 0x3A: RmwA(OpDec); break;
            case 0x04: AddrDp(); Rmw(OpTsb); break;
            case 0x0C: AddrAbs(); Rmw(OpTsb); break;
            case 0x14: AddrDp(); Rmw(OpTrb); break;
            case 0x1C: AddrAbs(); Rmw(OpTrb); break;

            // ---- BIT
            case 0x24: AddrDp(); Bit(ReadEaM(), false); break;
            case 0x2C: AddrAbs(); Bit(ReadEaM(), false); break;
            case 0x34: AddrDpIndexed(X); Bit(ReadEaM(), false); break;
            case 0x3C: AddrAbsIndexed(X, false); Bit(ReadEaM(), false); break;

            // ---- index loads, stores, compares
            case 0xA2: X = LoadIndex(ImmX()); break;
            case 0xA6: AddrDp(); X = LoadIndex(ReadEaX()); break;
            case 0xAE: AddrAbs(); X = LoadIndex(ReadEaX()); break;
            case 0xB6: AddrDpIndexed(Y); X = LoadIndex(ReadEaX()); break;
            case 0xBE: AddrAbsIndexed(Y, false); X = LoadIndex(ReadEaX()); break;
            case 0xA0: Y = LoadIndex(ImmX()); break;
            case 0xA4: AddrDp(); Y = LoadIndex(ReadEaX()); break;
            case 0xAC: AddrAbs(); Y = LoadIndex(ReadEaX()); break;
            case 0xB4: AddrDpIndexed(X); Y = LoadIndex(ReadEaX()); break;
            case 0xBC: AddrAbsIndexed(X, false); Y = LoadIndex(ReadEaX()); break;
            case 0x86: AddrDp(); WriteEa(X, X8); break;
            case 0x8E: AddrAbs(); WriteEa(X, X8); break;
            case 0x96: AddrDpIndexed(Y); WriteEa(X, X8); break;
            case 0x84: AddrDp(); WriteEa(Y, X8); break;
            case 0x8C: AddrAbs(); WriteEa(Y, X8); break;
            case 0x94: AddrDpIndexed(X); WriteEa(Y, X8); break;
            case 0x64: AddrDp(); WriteEa(0, M8); break;
            case 0x74: AddrDpIndexed(X); WriteEa(0, M8); break;
            case 0x9C: AddrAbs(); WriteEa(0, M8); break;
            case 0x9E: AddrAbsIndexed(X, true); WriteEa(0, M8); break;
            case 0xE0: Compare(X, ImmX(), X8); break;
            case 0xE4: AddrDp(); Compare(X, ReadEaX(), X8); break;
            case 0xEC: AddrAbs(); Compare(X, ReadEaX(), X8); break;
            case 0xC0: Compare(Y, ImmX(), X8); break;
            case 0xC4: AddrDp(); Compare(Y, ReadEaX(), X8); break;
            case 0xCC: AddrAbs(); Compare(Y, ReadEaX(), X8); break;

            // ---- register increments and transfers
            case 0xE8: Idle(); X = LoadIndex((ushort)(X + 1)); break;
            case 0xC8: Idle(); Y = LoadIndex((ushort)(Y + 1)); break;
            case 0xCA: Idle(); X = LoadIndex((ushort)(X - 1)); break;
            case 0x88: Idle(); Y = LoadIndex((ushort)(Y - 1)); break;
            case 0xAA: Idle(); X = LoadIndex(A); break;
            case 0xA8: Idle(); Y = LoadIndex(A); break;
            case 0x8A: Idle(); LoadA(X); break;
            case 0x98: Idle(); LoadA(Y); break;
            case 0x9B: Idle(); Y = LoadIndex(X); break; // TXY
            case 0xBB: Idle(); X = LoadIndex(Y); break; // TYX
            case 0xBA: Idle(); X = LoadIndex(S); break;
            case 0x9A: Idle(); S = E ? (ushort)(0x100 | (X & 0xFF)) : X; break;
            case 0x1B: Idle(); S = E ? (ushort)(0x100 | (A & 0xFF)) : A; break; // TCS
            case 0x3B: Idle(); A = S; SetNZ16(A); break; // TSC
            case 0x5B: Idle(); D = A; SetNZ16(D); break; // TCD
            case 0x7B: Idle(); A = D; SetNZ16(A); break; // TDC
            case 0xEB: Idle(); Idle(); A = (ushort)(A >> 8 | A << 8); SetNZ8(A); break; // XBA

            // ---- flags
            case 0x18: Idle(); P &= unchecked((byte)~FlagC); break;
            case 0x38: Idle(); P |= FlagC; break;
            case 0x58: Idle(); P &= unchecked((byte)~FlagI); IrqAfterCli = true; break;
            case 0x78: Idle(); P |= FlagI; break;
            case 0xB8: Idle(); P &= unchecked((byte)~FlagV); break;
            case 0xD8: Idle(); P &= unchecked((byte)~FlagD); break;
            case 0xF8: Idle(); P |= FlagD; break;
            case 0xC2: { byte m = Fetch8(); Idle(); SetP((byte)(P & ~m)); break; } // REP
            case 0xE2: { byte m = Fetch8(); Idle(); SetP((byte)(P | m)); break; } // SEP
            case 0xFB: // XCE
                {
                    Idle();
                    bool c = (P & FlagC) != 0;
                    SetC(E);
                    E = c;
                    if (E) { SetP((byte)(P | FlagM | FlagX)); S = (ushort)(0x100 | (S & 0xFF)); }
                    break;
                }

            // ---- stack
            case 0x48: PushReg(A, M8); break; // PHA
            case 0xDA: PushReg(X, X8); break; // PHX
            case 0x5A: PushReg(Y, X8); break; // PHY
            case 0x08: Idle(); Push(P); break; // PHP (emulation: bits 4-5 are 1 already)
            case 0x8B: Idle(); Push(DBR); break; // PHB
            case 0x4B: Idle(); Push(PBR); break; // PHK
            case 0x0B: Idle(); PushLong((byte)(D >> 8)); PushLong((byte)D); FixStack(); break; // PHD
            case 0x68: LoadA(PullReg(M8)); break; // PLA
            case 0xFA: X = LoadIndex(PullReg(X8)); break; // PLX
            case 0x7A: Y = LoadIndex(PullReg(X8)); break; // PLY
            case 0x28: Idle(); Idle(); SetP(Pull()); break; // PLP
            case 0xAB: Idle(); Idle(); DBR = PullLong(); FixStack(); SetNZ8(DBR); break; // PLB
            case 0x2B: // PLD
                {
                    Idle(); Idle();
                    byte lo = PullLong();
                    D = (ushort)(lo | PullLong() << 8);
                    FixStack();
                    SetNZ16(D);
                    break;
                }
            case 0xF4: // PEA
                {
                    ushort v = Fetch16();
                    PushLong((byte)(v >> 8)); PushLong((byte)v); FixStack();
                    break;
                }
            case 0xD4: // PEI
                {
                    AddrDp();
                    _eaWrap = 1;
                    ushort v = ReadPointer16();
                    PushLong((byte)(v >> 8)); PushLong((byte)v); FixStack();
                    break;
                }
            case 0x62: // PER
                {
                    ushort off = Fetch16();
                    Idle();
                    ushort v = (ushort)(PC + off);
                    PushLong((byte)(v >> 8)); PushLong((byte)v); FixStack();
                    break;
                }

            // ---- branches and jumps
            case 0x10: Branch((P & FlagN) == 0); break;
            case 0x30: Branch((P & FlagN) != 0); break;
            case 0x50: Branch((P & FlagV) == 0); break;
            case 0x70: Branch((P & FlagV) != 0); break;
            case 0x90: Branch((P & FlagC) == 0); break;
            case 0xB0: Branch((P & FlagC) != 0); break;
            case 0xD0: Branch((P & FlagZ) == 0); break;
            case 0xF0: Branch((P & FlagZ) != 0); break;
            case 0x80: Branch(true); break;
            case 0x82: { ushort off = Fetch16(); Idle(); PC = (ushort)(PC + off); break; } // BRL
            case 0x4C: PC = Fetch16(); break; // JMP abs
            case 0x5C: { ushort a = Fetch16(); PBR = Fetch8(); PC = a; break; } // JML long
            case 0x6C: // JMP (abs)
                {
                    ushort a = Fetch16();
                    byte lo = Read(a);
                    PC = (ushort)(lo | Read((ushort)(a + 1)) << 8);
                    break;
                }
            case 0x7C: // JMP (abs,X)
                {
                    ushort a = Fetch16();
                    Idle();
                    uint p = (uint)PBR << 16;
                    byte lo = Read(p | (ushort)(a + X));
                    PC = (ushort)(lo | Read(p | (ushort)(a + X + 1)) << 8);
                    break;
                }
            case 0xDC: // JML [abs]
                {
                    ushort a = Fetch16();
                    byte lo = Read(a), mid = Read((ushort)(a + 1));
                    PBR = Read((ushort)(a + 2));
                    PC = (ushort)(lo | mid << 8);
                    break;
                }
            case 0x20: // JSR abs
                {
                    ushort a = Fetch16();
                    Idle();
                    ushort ret = (ushort)(PC - 1);
                    Push((byte)(ret >> 8)); Push((byte)ret);
                    PC = a;
                    break;
                }
            case 0x22: // JSL long
                {
                    ushort a = Fetch16();
                    PushLong(PBR);
                    Idle();
                    byte bank = Fetch8();
                    ushort ret = (ushort)(PC - 1);
                    PushLong((byte)(ret >> 8)); PushLong((byte)ret);
                    FixStack();
                    PBR = bank; PC = a;
                    break;
                }
            case 0xFC: // JSR (abs,X)
                {
                    byte lo = Fetch8();
                    PushLong((byte)(PC >> 8)); PushLong((byte)PC);
                    byte hi = Fetch8();
                    Idle();
                    ushort a = (ushort)((lo | hi << 8) + X);
                    uint p = (uint)PBR << 16;
                    byte plo = Read(p | a);
                    PC = (ushort)(plo | Read(p | (ushort)(a + 1)) << 8);
                    FixStack();
                    break;
                }
            case 0x60: // RTS
                {
                    Idle(); Idle();
                    byte lo = Pull();
                    PC = (ushort)((lo | Pull() << 8) + 1);
                    Idle();
                    break;
                }
            case 0x6B: // RTL
                {
                    Idle(); Idle();
                    byte lo = PullLong(), hi = PullLong();
                    PBR = PullLong();
                    FixStack();
                    PC = (ushort)((lo | hi << 8) + 1);
                    break;
                }
            case 0x40: // RTI
                {
                    Idle(); Idle();
                    SetP(Pull());
                    byte lo = Pull();
                    PC = (ushort)(lo | Pull() << 8);
                    if (!E) PBR = Pull();
                    break;
                }
            case 0x00: Fetch8(); Interrupt(E ? 0xFFFEu : 0xFFE6u, true, brk: true); break; // BRK
            case 0x02: Fetch8(); Interrupt(E ? 0xFFF4u : 0xFFE4u, true, brk: true); break; // COP

            // ---- block moves, misc
            case 0x54: BlockMove(1); break; // MVN
            case 0x44: BlockMove(-1); break; // MVP
            case 0xEA: Idle(); break; // NOP
            case 0x42: // WDM: the signature byte is skipped without a bus access; a built-in BIOS uses it as its trap
                {
                    Idle();
                    uint at = (uint)PBR << 16 | PC;
                    PC++;
                    WdmHook?.Invoke(at);
                    break;
                }
            case 0xCB: Idle(); Idle(); Idle(); Waiting = true; break; // WAI
            case 0xDB: Idle(); Idle(); Idle(); Stopped = true; break; // STP
            default: throw new InvalidOperationException($"65816 opcode {op:X2} not decoded");
        }
    }
}
