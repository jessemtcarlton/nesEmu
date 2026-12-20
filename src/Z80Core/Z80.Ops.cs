namespace Z80Core;

// The unprefixed opcodes and their DD / FD (IX / IY) forms. Decoded by fields: x = op >> 6, y = op >> 3 & 7, z = op & 7,
// p = y >> 1, q = y & 1 (the opcode table of the Z80 user manual, arranged by its bit fields).
public sealed partial class Z80
{
    void Execute(byte op)
    {
        while (true)
        {
            // a prefix is an instruction of its own for the Q latch (it changes no flags)
            if (op == 0xDD) { _idx = 1; _prevQ = 0; op = Fetch(); continue; }
            if (op == 0xFD) { _idx = 2; _prevQ = 0; op = Fetch(); continue; }
            break;
        }
        if (op == 0xCB) { if (_idx == 0) ExecuteCb(); else ExecuteIndexCb(); return; }
        if (op == 0xED) { _idx = 0; ExecuteEd(Fetch()); return; }

        int x = op >> 6, y = (op >> 3) & 7, z = op & 7, p = y >> 1, q = y & 1;
        switch (x)
        {
            case 0: Block0(y, z, p, q); break;
            case 1:
                if (op == 0x76) Halted = true;
                else if (z == 6)
                {
                    ushort a = MemOperand(5);
                    SetReg8Plain(y, Rd(a));
                }
                else if (y == 6)
                {
                    ushort a = MemOperand(5);
                    Wr(a, GetReg8Plain(z));
                }
                else SetReg8(y, GetReg8(z));
                break;
            case 2:
                Alu(y, z == 6 ? Rd(MemOperand(5)) : GetReg8(z));
                break;
            default: Block3(y, z, p, q); break;
        }
    }

    // ---------------------------------------------------------------- registers by number

    /// <summary>The 16-bit register that HL means in this instruction (HL, IX or IY).</summary>
    ushort Hx
    {
        get => _idx == 0 ? HL : _idx == 1 ? IX : IY;
        set { if (_idx == 0) HL = value; else if (_idx == 1) IX = value; else IY = value; }
    }

    /// <summary>Register r (0-7 except 6) with H / L replaced by the index register halves under a prefix.</summary>
    byte GetReg8(int r)
    {
        switch (r)
        {
            case 0: return B;
            case 1: return C;
            case 2: return D;
            case 3: return E;
            case 4: return _idx == 0 ? H : (byte)(Hx >> 8);
            case 5: return _idx == 0 ? L : (byte)Hx;
            default: return A;
        }
    }

    void SetReg8(int r, byte v)
    {
        switch (r)
        {
            case 0: B = v; break;
            case 1: C = v; break;
            case 2: D = v; break;
            case 3: E = v; break;
            case 4: if (_idx == 0) H = v; else Hx = (ushort)((Hx & 0x00FF) | v << 8); break;
            case 5: if (_idx == 0) L = v; else Hx = (ushort)((Hx & 0xFF00) | v); break;
            default: A = v; break;
        }
    }

    /// <summary>Register r without the index substitution (LD r,(IX+d) and LD (IX+d),r use the real H and L).</summary>
    byte GetReg8Plain(int r) => r switch { 0 => B, 1 => C, 2 => D, 3 => E, 4 => H, 5 => L, _ => A };

    void SetReg8Plain(int r, byte v)
    {
        switch (r)
        {
            case 0: B = v; break;
            case 1: C = v; break;
            case 2: D = v; break;
            case 3: E = v; break;
            case 4: H = v; break;
            case 5: L = v; break;
            default: A = v; break;
        }
    }

    /// <summary>Register pair p of the BC, DE, HL, SP table (HL becomes IX / IY under a prefix).</summary>
    ushort GetRp(int p) => p switch { 0 => BC, 1 => DE, 2 => Hx, _ => SP };

    void SetRp(int p, ushort v)
    {
        switch (p)
        {
            case 0: BC = v; break;
            case 1: DE = v; break;
            case 2: Hx = v; break;
            default: SP = v; break;
        }
    }

    /// <summary>Register pair p of the BC, DE, HL, AF table (PUSH / POP).</summary>
    ushort GetRp2(int p) => p switch { 0 => BC, 1 => DE, 2 => Hx, _ => AF };

    void SetRp2(int p, ushort v)
    {
        switch (p)
        {
            case 0: BC = v; break;
            case 1: DE = v; break;
            case 2: Hx = v; break;
            default: AF = v; break;
        }
    }

    /// <summary>The address of the (HL) operand, or (IX+d) / (IY+d) under a prefix: the displacement byte is read, then
    /// <paramref name="internalCycles"/> T-states pass while the CPU adds it (5, or 2 for LD (IX+d),n whose operand byte
    /// is read in between). WZ takes the indexed address.</summary>
    ushort MemOperand(int internalCycles)
    {
        if (_idx == 0) return HL;
        sbyte d = (sbyte)Imm();
        Cycles += internalCycles;
        ushort a = (ushort)(Hx + d);
        WZ = a;
        return a;
    }

    bool Condition(int cc) => cc switch
    {
        0 => (_f & FlagZ) == 0,
        1 => (_f & FlagZ) != 0,
        2 => (_f & FlagC) == 0,
        3 => (_f & FlagC) != 0,
        4 => (_f & FlagPV) == 0,
        5 => (_f & FlagPV) != 0,
        6 => (_f & FlagS) == 0,
        _ => (_f & FlagS) != 0,
    };

    // ---------------------------------------------------------------- x = 0

    void Block0(int y, int z, int p, int q)
    {
        switch (z)
        {
            case 0:
                switch (y)
                {
                    case 0: break; // NOP
                    case 1: // EX AF,AF'
                        (AF, AF2) = (AF2, AF);
                        break;
                    case 2: // DJNZ d
                        {
                            Cycles += 1;
                            sbyte d = (sbyte)Imm();
                            if (--B != 0) { Cycles += 5; PC = (ushort)(PC + d); WZ = PC; }
                            break;
                        }
                    case 3: // JR d
                        {
                            sbyte d = (sbyte)Imm();
                            Cycles += 5; PC = (ushort)(PC + d); WZ = PC;
                            break;
                        }
                    default: // JR cc,d
                        {
                            sbyte d = (sbyte)Imm();
                            if (Condition(y - 4)) { Cycles += 5; PC = (ushort)(PC + d); WZ = PC; }
                            break;
                        }
                }
                break;
            case 1:
                if (q == 0) SetRp(p, Imm16());
                else
                {
                    // ADD HL,rr
                    ushort hl = Hx, v = GetRp(p);
                    int r = hl + v;
                    Cycles += 7;
                    WZ = (ushort)(hl + 1);
                    F = (byte)((_f & (FlagS | FlagZ | FlagPV)) | ((r >> 8) & (FlagX | FlagY)) | (((hl ^ v ^ r) >> 8) & FlagH) | (r >> 16));
                    Hx = (ushort)r;
                }
                break;
            case 2:
                switch (y)
                {
                    case 0: Wr(BC, A); WZ = (ushort)((A << 8) | ((BC + 1) & 0xFF)); break;
                    case 1: A = Rd(BC); WZ = (ushort)(BC + 1); break;
                    case 2: Wr(DE, A); WZ = (ushort)((A << 8) | ((DE + 1) & 0xFF)); break;
                    case 3: A = Rd(DE); WZ = (ushort)(DE + 1); break;
                    case 4: { ushort a = Imm16(); ushort v = Hx; Wr(a, (byte)v); Wr((ushort)(a + 1), (byte)(v >> 8)); WZ = (ushort)(a + 1); break; }
                    case 5: { ushort a = Imm16(); byte lo = Rd(a); Hx = (ushort)(lo | Rd((ushort)(a + 1)) << 8); WZ = (ushort)(a + 1); break; }
                    case 6: { ushort a = Imm16(); Wr(a, A); WZ = (ushort)((A << 8) | ((a + 1) & 0xFF)); break; }
                    default: { ushort a = Imm16(); A = Rd(a); WZ = (ushort)(a + 1); break; }
                }
                break;
            case 3:
                Cycles += 2;
                SetRp(p, (ushort)(GetRp(p) + (q == 0 ? 1 : -1)));
                break;
            case 4: // INC r
                if (y == 6) { ushort a = MemOperand(5); byte v = Rd(a); Cycles += 1; Wr(a, Inc8(v)); }
                else SetReg8(y, Inc8(GetReg8(y)));
                break;
            case 5: // DEC r
                if (y == 6) { ushort a = MemOperand(5); byte v = Rd(a); Cycles += 1; Wr(a, Dec8(v)); }
                else SetReg8(y, Dec8(GetReg8(y)));
                break;
            case 6: // LD r,n
                if (y == 6) { ushort a = MemOperand(2); Wr(a, Imm()); }
                else SetReg8(y, Imm());
                break;
            default:
                switch (y)
                {
                    case 0: { int c = A >> 7; A = (byte)(A << 1 | c); F = (byte)((_f & (FlagS | FlagZ | FlagPV)) | (A & (FlagX | FlagY)) | c); break; } // RLCA
                    case 1: { int c = A & 1; A = (byte)(A >> 1 | c << 7); F = (byte)((_f & (FlagS | FlagZ | FlagPV)) | (A & (FlagX | FlagY)) | c); break; } // RRCA
                    case 2: { int c = A >> 7; A = (byte)(A << 1 | (_f & FlagC)); F = (byte)((_f & (FlagS | FlagZ | FlagPV)) | (A & (FlagX | FlagY)) | c); break; } // RLA
                    case 3: { int c = A & 1; A = (byte)(A >> 1 | (_f & FlagC) << 7); F = (byte)((_f & (FlagS | FlagZ | FlagPV)) | (A & (FlagX | FlagY)) | c); break; } // RRA
                    case 4: Daa(); break;
                    case 5: A = (byte)~A; F = (byte)((_f & (FlagS | FlagZ | FlagPV | FlagC)) | FlagH | FlagN | (A & (FlagX | FlagY))); break; // CPL
                    case 6: F = (byte)((_f & (FlagS | FlagZ | FlagPV)) | (((_prevQ ^ _f) | A) & (FlagX | FlagY)) | FlagC); break; // SCF
                    default: // CCF
                        F = (byte)((_f & (FlagS | FlagZ | FlagPV)) | (((_prevQ ^ _f) | A) & (FlagX | FlagY)) | ((_f & FlagC) << 4) | ((_f & FlagC) ^ FlagC));
                        break;
                }
                break;
        }
    }

    // ---------------------------------------------------------------- x = 3

    void Block3(int y, int z, int p, int q)
    {
        switch (z)
        {
            case 0: // RET cc
                Cycles += 1;
                if (Condition(y)) { PC = Pop(); WZ = PC; }
                break;
            case 1:
                if (q == 0) { SetRp2(p, Pop()); break; }
                switch (p)
                {
                    case 0: PC = Pop(); WZ = PC; break; // RET
                    case 1: (BC, BC2) = (BC2, BC); (DE, DE2) = (DE2, DE); (HL, HL2) = (HL2, HL); break; // EXX
                    case 2: PC = Hx; break; // JP (HL)
                    default: Cycles += 2; SP = Hx; break; // LD SP,HL
                }
                break;
            case 2: // JP cc,nn
                {
                    ushort a = Imm16(); WZ = a;
                    if (Condition(y)) PC = a;
                    break;
                }
            case 3:
                switch (y)
                {
                    case 0: { ushort a = Imm16(); WZ = a; PC = a; break; } // JP nn
                    case 2: { byte n = Imm(); PortOut((ushort)(A << 8 | n), A); WZ = (ushort)((A << 8) | ((n + 1) & 0xFF)); break; } // OUT (n),A
                    case 3: { byte n = Imm(); ushort port = (ushort)(A << 8 | n); A = PortIn(port); WZ = (ushort)(port + 1); break; } // IN A,(n)
                    case 4: // EX (SP),HL
                        {
                            byte lo = Rd(SP), hi = Rd((ushort)(SP + 1));
                            Cycles += 1;
                            ushort v = Hx;
                            Wr((ushort)(SP + 1), (byte)(v >> 8));
                            Wr(SP, (byte)v);
                            Cycles += 2;
                            Hx = (ushort)(lo | hi << 8); WZ = Hx;
                            break;
                        }
                    case 5: (DE, HL) = (HL, DE); break; // EX DE,HL (never IX / IY)
                    case 6: Iff1 = Iff2 = false; break; // DI
                    default: Iff1 = Iff2 = true; EiDelay = true; break; // EI
                }
                break;
            case 4: // CALL cc,nn
                {
                    ushort a = Imm16(); WZ = a;
                    if (Condition(y)) { Cycles += 1; Push(PC); PC = a; }
                    break;
                }
            case 5:
                if (q == 0) { Cycles += 1; Push(GetRp2(p)); break; }
                if (p == 0) { ushort a = Imm16(); WZ = a; Cycles += 1; Push(PC); PC = a; } // CALL nn
                // p = 1, 2, 3 are the DD, ED and FD prefixes, handled in Execute
                break;
            case 6: Alu(y, Imm()); break;
            default: // RST
                Cycles += 1;
                Push(PC);
                PC = (ushort)(y * 8); WZ = PC;
                break;
        }
    }

    // ---------------------------------------------------------------- arithmetic

    void Alu(int op, byte v)
    {
        int a = A, r;
        switch (op)
        {
            case 0: // ADD
                r = a + v;
                F = (byte)(Szxy[r & 0xFF] | ((a ^ v ^ r) & FlagH) | (r >> 8) | (((~(a ^ v) & (a ^ r)) & 0x80) >> 5));
                A = (byte)r;
                break;
            case 1: // ADC
                r = a + v + (_f & FlagC);
                F = (byte)(Szxy[r & 0xFF] | ((a ^ v ^ r) & FlagH) | (r >> 8) | (((~(a ^ v) & (a ^ r)) & 0x80) >> 5));
                A = (byte)r;
                break;
            case 2: // SUB
                r = a - v;
                F = (byte)(Szxy[r & 0xFF] | FlagN | ((a ^ v ^ r) & FlagH) | ((r >> 8) & FlagC) | ((((a ^ v) & (a ^ r)) & 0x80) >> 5));
                A = (byte)r;
                break;
            case 3: // SBC
                r = a - v - (_f & FlagC);
                F = (byte)(Szxy[r & 0xFF] | FlagN | ((a ^ v ^ r) & FlagH) | ((r >> 8) & FlagC) | ((((a ^ v) & (a ^ r)) & 0x80) >> 5));
                A = (byte)r;
                break;
            case 4: A &= v; F = (byte)(Szpxy[A] | FlagH); break;
            case 5: A ^= v; F = Szpxy[A]; break;
            case 6: A |= v; F = Szpxy[A]; break;
            default: // CP: X and Y come from the operand, not the result
                r = a - v;
                F = (byte)((Szxy[r & 0xFF] & (FlagS | FlagZ)) | (v & (FlagX | FlagY)) | FlagN | ((a ^ v ^ r) & FlagH) | ((r >> 8) & FlagC)
                    | ((((a ^ v) & (a ^ r)) & 0x80) >> 5));
                break;
        }
    }

    byte Inc8(byte v)
    {
        byte r = (byte)(v + 1);
        F = (byte)((_f & FlagC) | Szxy[r] | ((r & 0x0F) == 0 ? FlagH : 0) | (v == 0x7F ? FlagPV : 0));
        return r;
    }

    byte Dec8(byte v)
    {
        byte r = (byte)(v - 1);
        F = (byte)((_f & FlagC) | Szxy[r] | FlagN | ((v & 0x0F) == 0 ? FlagH : 0) | (v == 0x80 ? FlagPV : 0));
        return r;
    }

    void Daa()
    {
        int a = A, diff = 0, c = _f & FlagC;
        if ((_f & FlagH) != 0 || (a & 0x0F) > 9) diff = 0x06;
        if (c != 0 || a > 0x99) { diff |= 0x60; c = FlagC; }
        bool sub = (_f & FlagN) != 0;
        int h = sub ? ((_f & FlagH) != 0 && (a & 0x0F) < 6 ? FlagH : 0) : ((a & 0x0F) > 9 ? FlagH : 0);
        A = (byte)(sub ? a - diff : a + diff);
        F = (byte)(Szpxy[A] | h | (_f & FlagN) | c);
    }
}
