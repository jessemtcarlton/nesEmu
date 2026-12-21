namespace PmCore;

// The CEh page (S1C88 manual Appendix A, map 2/3): indexed ALU and loads, shifts and rotates, CPL / NEG / SEP, HALT / SLP,
// immediate logic on B / L / H, register transfers with BR / SC / NB / EP / XP / YP, 8-bit loads with [hhll], MLT / DIV and
// the JRS / CARS with signed and customise conditions. Undefined codes run as 8-clock NOPs.
public sealed partial class Minx
{
    static ReadOnlySpan<byte> CeCycles =>
    [
        16, 16, 16, 16, 16, 20, 20, 20, 16, 16, 16, 16, 16, 20, 20, 20,
        16, 16, 16, 16, 16, 20, 20, 20, 16, 16, 16, 16, 16, 20, 20, 20,
        16, 16, 16, 16, 16, 20, 20, 20, 16, 16, 16, 16, 16, 20, 20, 20,
        16, 16, 16, 16, 16, 20, 20, 20, 16, 16, 16, 16, 16, 20, 20, 20,
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
        20, 20, 20, 20,  8,  8,  8,  8, 20, 20, 20, 20,  8,  8,  8,  8,
         8,  8,  8,  8,  8,  8,  8,  8, 20, 20, 20, 20,  8,  8,  8,  8,
        12, 12, 20, 16, 12, 12, 20, 16, 12, 12, 20, 16, 12, 12, 20, 16,
        12, 12, 20, 16, 12, 12, 20, 16, 12, 12, 20, 16, 12, 12, 20, 16,
        12, 12, 20, 16, 12, 12, 20, 16, 12,  8,  8,  8,  8,  8,  8,  8,
        12, 12, 12,  8, 12, 12, 12,  8, 12, 12, 12,  8, 12, 12, 12, 12,
         8,  8,  8, 12, 16, 12, 12, 12,  8,  8,  8,  8, 12,  8,  8,  8,
        20, 20, 20, 20, 20, 20, 20, 20, 48, 52,  8,  8,  8,  8,  8,  8,
        12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12,
        24, 24, 24, 24, 24, 24, 24, 24, 24, 24, 24, 24, 24, 24, 24, 24,
    ];

    /// <summary>The indexed operand of the column: [IX+dd], [IY+dd], [IX+L], [IY+L].</summary>
    uint Indexed(int k) => k switch
    {
        0 => AddrIXd(Fetch8()),
        1 => AddrIYd(Fetch8()),
        2 => AddrIXd(L),
        _ => AddrIYd(L),
    };

    int ExecuteCE(byte op)
    {
        int cycles = CeCycles[op];
        if (op < 0x40)
        {
            int alu = op >> 3;
            switch (op & 7)
            {
                case < 4: A = Alu(alu, A, Read8(Indexed(op & 3))); break; // op A, [IX+dd] / [IY+dd] / [IX+L] / [IY+L]
                case 4: { uint a = AddrHL; Write8(a, Alu(alu, Read8(a), A)); break; } // op [HL], A
                case 5: { uint a = AddrHL; Write8(a, Alu(alu, Read8(a), Fetch8())); break; } // op [HL], #nn
                case 6: { uint a = AddrHL; Write8(a, Alu(alu, Read8(a), Read8(AddrIX))); break; } // op [HL], [IX]
                default: { uint a = AddrHL; Write8(a, Alu(alu, Read8(a), Read8(AddrIY))); break; } // op [HL], [IY]
            }
            return cycles;
        }
        if (op < 0x60)
        {
            int r = op >> 3 & 3; // A B L H
            uint a = Indexed(op & 3);
            if ((op & 4) == 0) SetR(r, Read8(a));
            else Write8(a, r switch { 0 => A, 1 => B, 2 => L, _ => H });
            return cycles;
        }
        if (op < 0x80)
        {
            if ((op & 4) != 0 || op is >= 0x70 and < 0x78) return 8; // undefined
            uint src = Indexed(op & 3);
            uint dest = op < 0x68 ? AddrHL : op < 0x70 ? AddrIX : AddrIY;
            Write8(dest, Read8(src));
            return cycles;
        }
        if (op < 0xA0)
        {
            int row = (op - 0x80) >> 2;
            switch (op & 3)
            {
                case 0: A = Shift(row, A); break;
                case 1: B = Shift(row, B); break;
                case 2: { uint a = AddrBR(Fetch8()); Write8(a, Shift(row, Read8(a))); break; }
                default: { uint a = AddrHL; Write8(a, Shift(row, Read8(a))); break; }
            }
            return cycles;
        }
        switch (op)
        {
            case 0xA0: A = Cpl(A); break;
            case 0xA1: B = Cpl(B); break;
            case 0xA2: { uint a = AddrBR(Fetch8()); Write8(a, Cpl(Read8(a))); break; }
            case 0xA3: { uint a = AddrHL; Write8(a, Cpl(Read8(a))); break; }
            case 0xA4: A = Neg(A); break;
            case 0xA5: B = Neg(B); break;
            case 0xA6: { uint a = AddrBR(Fetch8()); Write8(a, Neg(Read8(a))); break; }
            case 0xA7: { uint a = AddrHL; Write8(a, Neg(Read8(a))); break; }
            case 0xA8: B = (byte)((A & 0x80) != 0 ? 0xFF : 0); break; // SEP
            case 0xAE: Halted = true; break;
            case 0xAF: Halted = true; break; // SLP: modelled as HALT (the oscillator keeps running)
            case 0xB0: B = Alu(4, B, Fetch8()); break;
            case 0xB1: L = Alu(4, L, Fetch8()); break;
            case 0xB2: H = Alu(4, H, Fetch8()); break;
            case 0xB4: B = Alu(5, B, Fetch8()); break;
            case 0xB5: L = Alu(5, L, Fetch8()); break;
            case 0xB6: H = Alu(5, H, Fetch8()); break;
            case 0xB8: B = Alu(7, B, Fetch8()); break;
            case 0xB9: L = Alu(7, L, Fetch8()); break;
            case 0xBA: H = Alu(7, H, Fetch8()); break;
            case 0xBC: Cmp8(B, Fetch8()); break;
            case 0xBD: Cmp8(L, Fetch8()); break;
            case 0xBE: Cmp8(H, Fetch8()); break;
            case 0xBF: Cmp8(BR, Fetch8()); break;
            case 0xC0: A = BR; break;
            case 0xC1: A = SC; break;
            case 0xC2: BR = A; break;
            case 0xC3: SC = A; IrqInhibit = true; break;
            case 0xC4: NB = Fetch8(); IrqInhibit = true; break;
            case 0xC5: EP = Fetch8(); break;
            case 0xC6: XP = Fetch8(); break;
            case 0xC7: YP = Fetch8(); break;
            case 0xC8: A = NB; break;
            case 0xC9: A = EP; break;
            case 0xCA: A = XP; break;
            case 0xCB: A = YP; break;
            case 0xCC: NB = A; IrqInhibit = true; break;
            case 0xCD: EP = A; break;
            case 0xCE: XP = A; break;
            case 0xCF: YP = A; break;
            case >= 0xD0 and <= 0xD3: SetR(op & 3, Read8(AddrAbs(Fetch16()))); break;
            case >= 0xD4 and <= 0xD7:
            {
                uint a = AddrAbs(Fetch16());
                Write8(a, (op & 3) switch { 0 => A, 1 => B, 2 => L, _ => H });
                break;
            }
            case 0xD8: Mlt(); break;
            case 0xD9: if (!Div()) { ZeroDivide(); cycles += 20; } break;
            case >= 0xE0 and <= 0xEF: // JRS cond, rr
            {
                int d = (sbyte)Fetch8();
                if (Condition(op & 15)) JumpRel(d); else NotTaken();
                break;
            }
            case >= 0xF0: // CARS cond, rr
            {
                int d = (sbyte)Fetch8();
                if (Condition(op & 15)) CallRel(d);
                else { NotTaken(); return 12; }
                break;
            }
            default: return 8; // undefined
        }
        return cycles;
    }
}
