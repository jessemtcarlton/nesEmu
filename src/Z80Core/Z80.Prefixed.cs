namespace Z80Core;

// The CB (rotate, shift, bit), DD CB / FD CB (the same on (IX+d) / (IY+d)) and ED opcodes.
public sealed partial class Z80
{
    // ---------------------------------------------------------------- CB

    void ExecuteCb()
    {
        byte op = Fetch();
        int x = op >> 6, y = (op >> 3) & 7, z = op & 7;
        if (z == 6)
        {
            ushort a = HL;
            byte v = Rd(a);
            Cycles += 1;
            if (x == 1) { Bit(y, v, (byte)(WZ >> 8)); return; }
            Wr(a, CbOp(x, y, v));
            return;
        }
        byte r = GetReg8Plain(z);
        if (x == 1) { Bit(y, r, r); return; }
        SetReg8Plain(z, CbOp(x, y, r));
    }

    /// <summary>DD CB d op / FD CB d op: the displacement comes before the opcode (which is read as data, not fetched, so R
    /// counts only the two prefixes). Except for BIT, the result is also copied into register z when z is not 6 (undocumented).</summary>
    void ExecuteIndexCb()
    {
        sbyte d = (sbyte)Imm();
        byte op = Imm();
        Cycles += 2;
        ushort a = (ushort)(Hx + d);
        WZ = a;
        int x = op >> 6, y = (op >> 3) & 7, z = op & 7;
        byte v = Rd(a);
        Cycles += 1;
        if (x == 1) { Bit(y, v, (byte)(a >> 8)); return; }
        byte r = CbOp(x, y, v);
        Wr(a, r);
        if (z != 6) SetReg8Plain(z, r);
    }

    /// <summary>BIT n: Z and P/V set when the bit is clear, S only for bit 7 when set, H set, N clear, C kept; X and Y come from
    /// <paramref name="xy"/> (the register for BIT n,r, the high byte of WZ for (HL), of the address for (IX+d)).</summary>
    void Bit(int n, byte v, byte xy)
    {
        int set = v & (1 << n);
        F = (byte)((_f & FlagC) | FlagH | (xy & (FlagX | FlagY)) | (set == 0 ? FlagZ | FlagPV : 0) | (set & FlagS));
    }

    byte CbOp(int x, int y, byte v)
    {
        if (x == 2) return (byte)(v & ~(1 << y));
        if (x == 3) return (byte)(v | (1 << y));
        int c, r;
        switch (y)
        {
            case 0: c = v >> 7; r = v << 1 | c; break; // RLC
            case 1: c = v & 1; r = v >> 1 | c << 7; break; // RRC
            case 2: c = v >> 7; r = v << 1 | (_f & FlagC); break; // RL
            case 3: c = v & 1; r = v >> 1 | (_f & FlagC) << 7; break; // RR
            case 4: c = v >> 7; r = v << 1; break; // SLA
            case 5: c = v & 1; r = (v >> 1) | (v & 0x80); break; // SRA
            case 6: c = v >> 7; r = v << 1 | 1; break; // SLL (undocumented: shifts a 1 in)
            default: c = v & 1; r = v >> 1; break; // SRL
        }
        byte b = (byte)r;
        F = (byte)(Szpxy[b] | c);
        return b;
    }

    // ---------------------------------------------------------------- ED

    static readonly byte[] ImModes = [0, 0, 1, 2, 0, 0, 1, 2];

    void ExecuteEd(byte op)
    {
        int x = op >> 6, y = (op >> 3) & 7, z = op & 7, p = y >> 1, q = y & 1;
        if (x == 2 && z <= 3 && y >= 4) { Block(y, z); return; }
        if (x != 1) return; // every other ED opcode is an 8 T-state no-op

        switch (z)
        {
            case 0: // IN r,(C); IN F,(C) (y = 6) sets the flags only
                {
                    byte v = PortIn(BC);
                    WZ = (ushort)(BC + 1);
                    F = (byte)((_f & FlagC) | Szpxy[v]);
                    if (y != 6) SetReg8Plain(y, v);
                    break;
                }
            case 1: // OUT (C),r; OUT (C),0 (y = 6) on the NMOS part
                PortOut(BC, y == 6 ? (byte)0 : GetReg8Plain(y));
                WZ = (ushort)(BC + 1);
                break;
            case 2:
                {
                    ushort hl = HL, v = GetRp(p);
                    int c = _f & FlagC, r;
                    Cycles += 7;
                    WZ = (ushort)(hl + 1);
                    if (q == 0)
                    {
                        r = hl - v - c;
                        F = (byte)(((r >> 8) & (FlagS | FlagX | FlagY)) | ((r & 0xFFFF) == 0 ? FlagZ : 0) | FlagN | (((hl ^ v ^ r) >> 8) & FlagH)
                            | ((r >> 16) & FlagC) | ((((hl ^ v) & (hl ^ r)) & 0x8000) >> 13));
                    }
                    else
                    {
                        r = hl + v + c;
                        F = (byte)(((r >> 8) & (FlagS | FlagX | FlagY)) | ((r & 0xFFFF) == 0 ? FlagZ : 0) | (((hl ^ v ^ r) >> 8) & FlagH)
                            | ((r >> 16) & FlagC) | (((~(hl ^ v) & (hl ^ r)) & 0x8000) >> 13));
                    }
                    HL = (ushort)r;
                    break;
                }
            case 3:
                {
                    ushort a = Imm16();
                    if (q == 0) { ushort v = GetRp(p); Wr(a, (byte)v); Wr((ushort)(a + 1), (byte)(v >> 8)); }
                    else { byte lo = Rd(a); SetRp(p, (ushort)(lo | Rd((ushort)(a + 1)) << 8)); }
                    WZ = (ushort)(a + 1);
                    break;
                }
            case 4: // NEG (and its mirrors)
                {
                    byte v = A;
                    A = 0;
                    Alu(2, v);
                    break;
                }
            case 5: // RETN; RETI (y = 1) also copies IFF2 to IFF1
                Iff1 = Iff2;
                PC = Pop(); WZ = PC;
                break;
            case 6:
                IM = ImModes[y];
                break;
            default:
                switch (y)
                {
                    case 0: Cycles += 1; I = A; break; // LD I,A
                    case 1: Cycles += 1; R = A; break; // LD R,A
                    case 2: Cycles += 1; A = I; F = (byte)((_f & FlagC) | Szxy[A] | (Iff2 ? FlagPV : 0)); LastLdAir = true; break; // LD A,I
                    case 3: Cycles += 1; A = R; F = (byte)((_f & FlagC) | Szxy[A] | (Iff2 ? FlagPV : 0)); LastLdAir = true; break; // LD A,R
                    case 4: // RRD
                        {
                            ushort a = HL;
                            byte v = Rd(a);
                            Cycles += 4;
                            Wr(a, (byte)((A << 4) | (v >> 4)));
                            A = (byte)((A & 0xF0) | (v & 0x0F));
                            F = (byte)((_f & FlagC) | Szpxy[A]);
                            WZ = (ushort)(a + 1);
                            break;
                        }
                    case 5: // RLD
                        {
                            ushort a = HL;
                            byte v = Rd(a);
                            Cycles += 4;
                            Wr(a, (byte)((v << 4) | (A & 0x0F)));
                            A = (byte)((A & 0xF0) | (v >> 4));
                            F = (byte)((_f & FlagC) | Szpxy[A]);
                            WZ = (ushort)(a + 1);
                            break;
                        }
                    default: break; // ED 77 / ED 7F: no-ops
                }
                break;
        }
    }

    /// <summary>LDI / CPI / INI / OUTI and their D (decrement) and R (repeat) forms. A repeating instruction moves PC back to
    /// itself and spends 5 more T-states; during them X and Y are taken from PC's high byte (and INxR / OTxR also adjust H and
    /// P/V), which is what an interrupt between two iterations sees.</summary>
    void Block(int y, int z)
    {
        bool dec = (y & 1) != 0, repeat = y >= 6;
        int step = dec ? -1 : 1;
        switch (z)
        {
            case 0: // LDI / LDD / LDIR / LDDR
                {
                    byte v = Rd(HL);
                    Wr(DE, v);
                    Cycles += 2;
                    HL = (ushort)(HL + step); DE = (ushort)(DE + step); BC--;
                    int n = v + A;
                    F = (byte)((_f & (FlagS | FlagZ | FlagC)) | (BC != 0 ? FlagPV : 0) | (n & FlagX) | ((n & 0x02) << 4));
                    if (repeat && BC != 0) Repeat();
                    break;
                }
            case 1: // CPI / CPD / CPIR / CPDR
                {
                    byte v = Rd(HL);
                    Cycles += 5;
                    int r = A - v;
                    int h = (A ^ v ^ r) & FlagH;
                    HL = (ushort)(HL + step); BC--;
                    WZ = (ushort)(WZ + step);
                    int n = r - (h != 0 ? 1 : 0);
                    F = (byte)((_f & FlagC) | FlagN | (Szxy[r & 0xFF] & (FlagS | FlagZ)) | h | (BC != 0 ? FlagPV : 0) | (n & FlagX) | ((n & 0x02) << 4));
                    if (repeat && BC != 0 && (r & 0xFF) != 0) Repeat();
                    break;
                }
            case 2: // INI / IND / INIR / INDR
                {
                    Cycles += 1;
                    byte v = PortIn(BC);
                    WZ = (ushort)(BC + step);
                    Wr(HL, v);
                    B--;
                    HL = (ushort)(HL + step);
                    IoBlockFlags(v, v + ((C + step) & 0xFF), repeat);
                    break;
                }
            default: // OUTI / OUTD / OTIR / OTDR
                {
                    Cycles += 1;
                    byte v = Rd(HL);
                    B--;
                    WZ = (ushort)(BC + step);
                    PortOut(BC, v);
                    HL = (ushort)(HL + step);
                    IoBlockFlags(v, v + L, repeat);
                    break;
                }
        }
    }

    void Repeat()
    {
        Cycles += 5;
        PC -= 2;
        WZ = (ushort)(PC + 1);
        F = (byte)((_f & ~(FlagX | FlagY)) | ((PC >> 8) & (FlagX | FlagY)));
    }

    /// <summary>Flags of the I/O block instructions: S, Z, X, Y from B; N from bit 7 of the byte moved; H and C when
    /// <paramref name="k"/> (the byte plus C+-1 or L) carries out of 8 bits; P/V the parity of (k and 7) xor B. When the
    /// instruction repeats, H and P/V are further changed by the B adjustment the CPU makes during the repeat cycles.</summary>
    void IoBlockFlags(byte v, int k, bool repeat)
    {
        int f = Szxy[B] | ((v >> 6) & FlagN) | (k > 0xFF ? FlagH | FlagC : 0) | (EvenParity((k & 7) ^ B) ? FlagPV : 0);
        if (repeat && B != 0)
        {
            Cycles += 5;
            PC -= 2;
            WZ = (ushort)(PC + 1);
            f = (f & ~(FlagX | FlagY)) | ((PC >> 8) & (FlagX | FlagY));
            if ((f & FlagC) != 0)
            {
                int b2 = (v & 0x80) != 0 ? B - 1 : B + 1;
                f &= ~FlagH;
                if ((v & 0x80) != 0 ? (B & 0x0F) == 0x00 : (B & 0x0F) == 0x0F) f |= FlagH;
                if (!EvenParity(b2 & 7)) f ^= FlagPV;
            }
            else if (!EvenParity(B & 7)) f ^= FlagPV;
        }
        F = (byte)f;
    }
}
