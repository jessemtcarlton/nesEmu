namespace SnesCore;

/// <summary>The SPC700 instruction set.</summary>
public sealed partial class Spc700
{
    void Execute(byte op)
    {
        int lo = op & 0x1F, hi = op >> 5;
        // OR / AND / EOR / CMP / ADC / SBC with their eleven operand forms (rows 0x00-0xBF)
        if (op < 0xC0)
        {
            int group = op >> 5;
            switch (op & 0x1F)
            {
                case 0x04: case 0x05: case 0x06: case 0x07: case 0x14: case 0x15: case 0x16: case 0x17:
                    A = Alu(group, A, Read(AluSourceAddress(op & 0x1F)));
                    return;
                case 0x08: A = Alu(group, A, Fetch()); return;
                case 0x09: // dp,dp
                    {
                        byte s = Read(Dp(Fetch()));
                        int d = Dp(Fetch());
                        byte r = Alu(group, Read(d), s);
                        if (group == 3) Idle(); else Write(d, r);
                        return;
                    }
                case 0x18: // dp,#imm
                    {
                        byte s = Fetch();
                        int d = Dp(Fetch());
                        byte r = Alu(group, Read(d), s);
                        if (group == 3) Idle(); else Write(d, r);
                        return;
                    }
                case 0x19: // (X),(Y)
                    {
                        DummyFetch();
                        byte s = Read(Dp(Y));
                        int d = Dp(X);
                        byte r = Alu(group, Read(d), s);
                        if (group == 3) Idle(); else Write(d, r);
                        return;
                    }
            }
            // ASL / ROL / LSR / ROR / DEC / INC
            if (lo is 0x0B or 0x0C or 0x1B)
            {
                int a = lo == 0x0B ? Dp(Fetch()) : lo == 0x0C ? Fetch16() : DpX();
                Write(a, Shift(group, Read(a)));
                return;
            }
            if (lo == 0x1C) { DummyFetch(); A = Shift(group, A); return; }
        }
        if ((op & 0x0F) == 0x01) // TCALL n
        {
            DummyFetch(); Idle();
            Push((byte)(PC >> 8)); Push((byte)PC);
            Idle();
            int v = 0xFFDE - 2 * (op >> 4);
            byte l = Read(v);
            PC = (ushort)(l | Read(v + 1) << 8);
            return;
        }
        if ((op & 0x0F) == 0x02) // SET1 / CLR1 dp.bit
        {
            int a = Dp(Fetch());
            byte v = Read(a);
            int bit = 1 << hi;
            Write(a, (op & 0x10) == 0 ? (byte)(v | bit) : (byte)(v & ~bit));
            return;
        }
        if ((op & 0x0F) == 0x03) // BBS / BBC dp.bit,rel
        {
            byte v = Read(Dp(Fetch()));
            Idle();
            bool set = (v & (1 << hi)) != 0;
            Branch((op & 0x10) == 0 ? set : !set);
            return;
        }

        switch (op)
        {
            case 0x00: DummyFetch(); break; // NOP
            // ---- mem.bit
            case 0x0A: case 0x2A: case 0x4A: case 0x6A: case 0x8A: case 0xAA: case 0xCA: case 0xEA:
                {
                    var (a, b) = FetchBitAddress();
                    byte v = Read(a);
                    bool bit = (v >> b & 1) != 0, c = Flag(FlagC);
                    switch (op)
                    {
                        case 0x0A: Idle(); SetFlag(FlagC, c | bit); break;
                        case 0x2A: Idle(); SetFlag(FlagC, c | !bit); break;
                        case 0x4A: SetFlag(FlagC, c & bit); break;
                        case 0x6A: SetFlag(FlagC, c & !bit); break;
                        case 0x8A: Idle(); SetFlag(FlagC, c ^ bit); break;
                        case 0xAA: SetFlag(FlagC, bit); break;
                        case 0xCA: Idle(); Write(a, c ? (byte)(v | 1 << b) : (byte)(v & ~(1 << b))); break;
                        default: Write(a, (byte)(v ^ 1 << b)); break;
                    }
                    break;
                }
            // ---- stack
            case 0x0D: DummyFetch(); Push(Psw); Idle(); break;
            case 0x2D: DummyFetch(); Push(A); Idle(); break;
            case 0x4D: DummyFetch(); Push(X); Idle(); break;
            case 0x6D: DummyFetch(); Push(Y); Idle(); break;
            case 0x8E: DummyFetch(); Idle(); Psw = Pull(); break;
            case 0xAE: DummyFetch(); Idle(); A = Pull(); break;
            case 0xCE: DummyFetch(); Idle(); X = Pull(); break;
            case 0xEE: DummyFetch(); Idle(); Y = Pull(); break;
            // ---- TSET1 / TCLR1
            case 0x0E: case 0x4E:
                {
                    ushort a = Fetch16();
                    byte v = Read(a);
                    Read(a);
                    SetNZ(A - v);
                    Write(a, op == 0x0E ? (byte)(v | A) : (byte)(v & ~A));
                    break;
                }
            case 0x0F: // BRK
                {
                    DummyFetch();
                    Push((byte)(PC >> 8)); Push((byte)PC); Push(Psw);
                    Idle();
                    Psw = (byte)((Psw | FlagB) & ~FlagI);
                    byte l = Read(0xFFDE);
                    PC = (ushort)(l | Read(0xFFDF) << 8);
                    break;
                }
            // ---- branches
            case 0x10: Branch(!Flag(FlagN)); break;
            case 0x30: Branch(Flag(FlagN)); break;
            case 0x50: Branch(!Flag(FlagV)); break;
            case 0x70: Branch(Flag(FlagV)); break;
            case 0x90: Branch(!Flag(FlagC)); break;
            case 0xB0: Branch(Flag(FlagC)); break;
            case 0xD0: Branch(!Flag(FlagZ)); break;
            case 0xF0: Branch(Flag(FlagZ)); break;
            case 0x2F: Branch(true); break;
            case 0x2E: // CBNE dp,rel
                {
                    byte v = Read(Dp(Fetch()));
                    Idle();
                    Branch(A != v);
                    break;
                }
            case 0xDE: // CBNE dp+X,rel
                {
                    byte o = Fetch();
                    Idle();
                    byte v = Read(Dp(o + X));
                    Idle();
                    Branch(A != v);
                    break;
                }
            case 0x6E: // DBNZ dp,rel
                {
                    int a = Dp(Fetch());
                    byte v = (byte)(Read(a) - 1);
                    Write(a, v);
                    Branch(v != 0);
                    break;
                }
            case 0xFE: DummyFetch(); Idle(); Y--; Branch(Y != 0); break; // DBNZ Y,rel
            // ---- 16-bit
            case 0x1A: case 0x3A: // DECW / INCW
                {
                    byte o = Fetch();
                    int a = Dp(o);
                    byte l = Read(a);
                    int d = op == 0x1A ? -1 : 1;
                    int r = l + d;
                    Write(a, (byte)r);
                    int a2 = Dp(o + 1);
                    byte h = Read(a2);
                    r = ((h << 8) | l) + d;
                    Write(a2, (byte)(r >> 8));
                    SetNZ16(r);
                    break;
                }
            case 0x5A: // CMPW YA,dp
                {
                    byte o = Fetch();
                    byte l = Read(Dp(o));
                    int w = l | Read(Dp(o + 1)) << 8;
                    int r = YA - w;
                    SetFlag(FlagC, r >= 0);
                    SetNZ16(r);
                    break;
                }
            case 0x7A: case 0x9A: // ADDW / SUBW YA,dp
                {
                    byte o = Fetch();
                    byte l = Read(Dp(o));
                    Idle();
                    byte h = Read(Dp(o + 1));
                    if (op == 0x7A)
                    {
                        Psw &= unchecked((byte)~FlagC);
                        byte rl = Adc(A, l), rh = Adc(Y, h);
                        A = rl; Y = rh;
                    }
                    else
                    {
                        Psw |= FlagC;
                        byte rl = Sbc(A, l), rh = Sbc(Y, h);
                        A = rl; Y = rh;
                    }
                    SetFlag(FlagZ, YA == 0);
                    break;
                }
            case 0xBA: // MOVW YA,dp
                {
                    byte o = Fetch();
                    A = Read(Dp(o));
                    Idle();
                    Y = Read(Dp(o + 1));
                    SetNZ16(YA);
                    break;
                }
            case 0xDA: // MOVW dp,YA
                {
                    byte o = Fetch();
                    Read(Dp(o));
                    Write(Dp(o), A);
                    Write(Dp(o + 1), Y);
                    break;
                }
            // ---- compares with X / Y
            case 0x1E: Cmp(X, Read(Fetch16())); break;
            case 0x3E: Cmp(X, Read(Dp(Fetch()))); break;
            case 0x5E: Cmp(Y, Read(Fetch16())); break;
            case 0x7E: Cmp(Y, Read(Dp(Fetch()))); break;
            case 0xC8: Cmp(X, Fetch()); break;
            case 0xAD: Cmp(Y, Fetch()); break;
            // ---- jumps and calls
            case 0x1F: // JMP [abs+X]
                {
                    ushort a = Fetch16();
                    Idle();
                    int p = (ushort)(a + X);
                    byte l = Read(p);
                    PC = (ushort)(l | Read((ushort)(p + 1)) << 8);
                    break;
                }
            case 0x5F: PC = Fetch16(); break;
            case 0x3F: // CALL abs
                {
                    ushort a = Fetch16();
                    Idle();
                    Push((byte)(PC >> 8)); Push((byte)PC);
                    Idle(); Idle();
                    PC = a;
                    break;
                }
            case 0x4F: // PCALL up
                {
                    byte u = Fetch();
                    Idle();
                    Push((byte)(PC >> 8)); Push((byte)PC);
                    Idle();
                    PC = (ushort)(0xFF00 | u);
                    break;
                }
            case 0x6F: // RET
                {
                    DummyFetch(); Idle();
                    byte l = Pull();
                    PC = (ushort)(l | Pull() << 8);
                    break;
                }
            case 0x7F: // RETI
                {
                    DummyFetch(); Idle();
                    Psw = Pull();
                    byte l = Pull();
                    PC = (ushort)(l | Pull() << 8);
                    break;
                }
            // ---- flags
            case 0x20: DummyFetch(); Psw &= unchecked((byte)~FlagP); break;
            case 0x40: DummyFetch(); Psw |= FlagP; break;
            case 0x60: DummyFetch(); Psw &= unchecked((byte)~FlagC); break;
            case 0x80: DummyFetch(); Psw |= FlagC; break;
            case 0xA0: DummyFetch(); Idle(); Psw |= FlagI; break;
            case 0xC0: DummyFetch(); Idle(); Psw &= unchecked((byte)~FlagI); break;
            case 0xE0: DummyFetch(); Psw &= unchecked((byte)~(FlagV | FlagH)); break;
            case 0xED: DummyFetch(); Idle(); Psw ^= FlagC; break;
            // ---- register moves and increments
            case 0x1D: DummyFetch(); X--; SetNZ(X); break;
            case 0x3D: DummyFetch(); X++; SetNZ(X); break;
            case 0xDC: DummyFetch(); Y--; SetNZ(Y); break;
            case 0xFC: DummyFetch(); Y++; SetNZ(Y); break;
            case 0x5D: DummyFetch(); X = A; SetNZ(X); break;
            case 0x7D: DummyFetch(); A = X; SetNZ(A); break;
            case 0x9D: DummyFetch(); X = SP; SetNZ(X); break;
            case 0xBD: DummyFetch(); SP = X; break;
            case 0xDD: DummyFetch(); A = Y; SetNZ(A); break;
            case 0xFD: DummyFetch(); Y = A; SetNZ(Y); break;
            case 0x8D: Y = Fetch(); SetNZ(Y); break;
            case 0xCD: X = Fetch(); SetNZ(X); break;
            case 0xE8: A = Fetch(); SetNZ(A); break;
            // ---- multiply, divide, decimal
            case 0xCF: // MUL YA
                {
                    DummyFetch();
                    for (int i = 0; i < 7; i++) Idle();
                    int r = Y * A;
                    SetYA(r);
                    SetNZ(Y);
                    break;
                }
            case 0x9E: // DIV YA,X
                {
                    DummyFetch();
                    for (int i = 0; i < 10; i++) Idle();
                    Divide();
                    break;
                }
            case 0x9F: DummyFetch(); Idle(); Idle(); Idle(); A = (byte)(A >> 4 | A << 4); SetNZ(A); break; // XCN
            case 0xDF: // DAA
                {
                    DummyFetch(); Idle();
                    if (Flag(FlagC) || A > 0x99) { A += 0x60; Psw |= FlagC; }
                    if (Flag(FlagH) || (A & 0x0F) > 0x09) A += 0x06;
                    SetNZ(A);
                    break;
                }
            case 0xBE: // DAS
                {
                    DummyFetch(); Idle();
                    if (!Flag(FlagC) || A > 0x99) { A -= 0x60; Psw &= unchecked((byte)~FlagC); }
                    if (!Flag(FlagH) || (A & 0x0F) > 0x09) A -= 0x06;
                    SetNZ(A);
                    break;
                }
            // ---- MOV (X)+
            case 0xAF: DummyFetch(); Idle(); Write(Dp(X), A); X++; break;
            case 0xBF: DummyFetch(); A = Read(Dp(X)); Idle(); X++; SetNZ(A); break;
            // ---- stores of A
            case 0xC4: { int a = Dp(Fetch()); Read(a); Write(a, A); break; }
            case 0xC5: { ushort a = Fetch16(); Read(a); Write(a, A); break; }
            case 0xC6: { DummyFetch(); int a = Dp(X); Read(a); Write(a, A); break; }
            case 0xC7: { int a = AluSourceAddress(0x07); Read(a); Write(a, A); break; }
            case 0xD4: { int a = DpX(); Read(a); Write(a, A); break; }
            case 0xD5: { ushort b = Fetch16(); Idle(); int a = (ushort)(b + X); Read(a); Write(a, A); break; }
            case 0xD6: { ushort b = Fetch16(); Idle(); int a = (ushort)(b + Y); Read(a); Write(a, A); break; }
            case 0xD7: // MOV [dp]+Y,A: the pointer is read before the internal cycle here
                {
                    byte o = Fetch();
                    byte l = Read(Dp(o));
                    int p = l | Read(Dp(o + 1)) << 8;
                    Idle();
                    int a = (ushort)(p + Y);
                    Read(a); Write(a, A);
                    break;
                }
            // ---- stores of X / Y
            case 0xC9: { ushort a = Fetch16(); Read(a); Write(a, X); break; }
            case 0xCB: { int a = Dp(Fetch()); Read(a); Write(a, Y); break; }
            case 0xCC: { ushort a = Fetch16(); Read(a); Write(a, Y); break; }
            case 0xD8: { int a = Dp(Fetch()); Read(a); Write(a, X); break; }
            case 0xD9: { byte o = Fetch(); Idle(); int a = Dp(o + Y); Read(a); Write(a, X); break; }
            case 0xDB: { int a = DpX(); Read(a); Write(a, Y); break; }
            // ---- loads
            case 0xE4: case 0xE5: case 0xE6: case 0xE7: case 0xF4: case 0xF5: case 0xF6: case 0xF7:
                A = Read(AluSourceAddress(lo)); SetNZ(A); break;
            case 0xE9: X = Read(Fetch16()); SetNZ(X); break;
            case 0xF8: X = Read(Dp(Fetch())); SetNZ(X); break;
            case 0xF9: { byte o = Fetch(); Idle(); X = Read(Dp(o + Y)); SetNZ(X); break; }
            case 0xEB: Y = Read(Dp(Fetch())); SetNZ(Y); break;
            case 0xEC: Y = Read(Fetch16()); SetNZ(Y); break;
            case 0xFB: Y = Read(DpX()); SetNZ(Y); break;
            // ---- memory to memory
            case 0x8F: { byte v = Fetch(); int a = Dp(Fetch()); Read(a); Write(a, v); break; } // MOV dp,#imm
            case 0xFA: { byte v = Read(Dp(Fetch())); Write(Dp(Fetch()), v); break; } // MOV dp,dp
            // ---- halt
            case 0xEF: case 0xFF: DummyFetch(); Idle(); Halted = true; PC--; break;
            default: throw new InvalidOperationException($"SPC700 opcode {op:X2} not decoded");
        }
    }

    int DpX()
    {
        byte o = Fetch();
        Idle();
        return Dp(o + X);
    }

    /// <summary>DIV YA,X including the results for quotients above 0x1FF (fullsnes "SPC700 Division Overflow/Result").</summary>
    void Divide()
    {
        SetFlag(FlagH, (X & 0x0F) <= (Y & 0x0F));
        int t = YA, x = X << 9;
        for (int i = 0; i < 9; i++)
        {
            t <<= 1;
            if ((t & 0x20000) != 0) t ^= 0x20001;
            if (t >= x) t ^= 1;
            if ((t & 1) != 0) t = (t - x) & 0x1FFFF;
        }
        A = (byte)t;
        SetFlag(FlagV, (t & 0x100) != 0);
        Y = (byte)(t >> 9);
        SetNZ(A);
    }
}
