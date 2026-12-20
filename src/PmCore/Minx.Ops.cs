namespace PmCore;

// The first operation code page (S1C88 manual Appendix A, map 1/3; the Pokémon Mini instruction set tables). The trap code FEh is
// undefined on the S1C88; the built-in BIOS uses it for its system calls (see Pm.Bios.cs), anywhere else it runs as a NOP.
public sealed partial class Minx
{
    static ReadOnlySpan<byte> MainCycles =>
    [
         8,  8,  8,  8, 12, 16,  8,  8,  8,  8,  8,  8, 12, 16,  8,  8,
         8,  8,  8,  8, 12, 16,  8,  8,  8,  8,  8,  8, 12, 16,  8,  8,
         8,  8,  8,  8, 12, 16,  8,  8,  8,  8,  8,  8, 12, 16,  8,  8,
         8,  8,  8,  8, 12, 16,  8,  8,  8,  8,  8,  8, 12, 16,  8,  8,
         4,  4,  4,  4, 12,  8,  8,  8,  4,  4,  4,  4, 12,  8,  8,  8,
         4,  4,  4,  4, 12,  8,  8,  8,  4,  4,  4,  4, 12,  8,  8,  8,
         8,  8,  8,  8, 16, 12, 12, 12,  8,  8,  8,  8, 16, 12, 12, 12,
         8,  8,  8,  8, 16, 12, 12, 12, 12, 12, 12, 12,  8, 16, 16, 16,
         8,  8,  8,  8,  8, 16, 12,  8,  8,  8,  8,  8,  8, 16, 12,  8,
         8,  8,  8,  8,  8, 12,  8,  8,  8,  8,  8,  8, 12, 12, 12, 12,
        16, 16, 16, 16, 12, 12, 16, 12, 12, 12, 12, 12,  8,  8, 12,  8,
         8,  8,  8,  8,  8, 12, 12, 12, 20, 20, 20, 20, 20, 20, 20, 20,
        12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12, 12,  8, 12,  0,  0,
        12, 12, 12, 12, 12, 12, 12, 12, 20, 20, 20, 16, 16, 16,  8,  8,
        20, 20, 20, 20,  8,  8,  8,  8, 24, 24, 24, 24, 12, 12, 12, 12,
        20,  8, 24, 12,  8, 16,  8, 12,  8,  8,  8, 20, 20,  8,  8,  8,
    ];

    /// <summary>The source of the 00h-3Fh ALU rows: A, B, #nn, [HL], [BR:ll], [hhll], [IX], [IY].</summary>
    byte AluSource(int s) => s switch
    {
        0 => A,
        1 => B,
        2 => Fetch8(),
        3 => Read8(AddrHL),
        4 => Read8(AddrBR(Fetch8())),
        5 => Read8(AddrAbs(Fetch16())),
        6 => Read8(AddrIX),
        _ => Read8(AddrIY),
    };

    /// <summary>The source of the 40h-7Fh LD rows: A, B, L, H, [BR:ll], [HL], [IX], [IY].</summary>
    byte LdSource(int s) => s switch
    {
        0 => A,
        1 => B,
        2 => L,
        3 => H,
        4 => Read8(AddrBR(Fetch8())),
        5 => Read8(AddrHL),
        6 => Read8(AddrIX),
        _ => Read8(AddrIY),
    };

    void SetR(int r, byte v)
    {
        switch (r)
        {
            case 0: A = v; break;
            case 1: B = v; break;
            case 2: L = v; break;
            default: H = v; break;
        }
    }

    ushort GetRp(int r) => r switch { 0 => BA, 1 => HL, 2 => IX, _ => IY };

    void SetRp(int r, ushort v)
    {
        switch (r)
        {
            case 0: BA = v; break;
            case 1: HL = v; break;
            case 2: IX = v; break;
            default: IY = v; break;
        }
    }

    int Execute(byte op)
    {
        int cycles = MainCycles[op];
        if (op < 0x40)
        {
            A = Alu(op >> 3, A, AluSource(op & 7)); // ADD ADC SUB SBC AND OR CP XOR A, src
            return cycles;
        }
        if (op < 0x60) { SetR(op >> 3 & 3, LdSource(op & 7)); return cycles; } // LD r, src
        if (op < 0x80)
        {
            if (op == 0x7C) return 8; // undefined
            uint dest = op < 0x68 ? AddrIX : op < 0x70 ? AddrHL : op < 0x78 ? AddrIY : AddrBR(Fetch8());
            Write8(dest, LdSource(op & 7));
            return cycles;
        }
        switch (op)
        {
            case 0x80: A = Inc8(A); break;
            case 0x81: B = Inc8(B); break;
            case 0x82: L = Inc8(L); break;
            case 0x83: H = Inc8(H); break;
            case 0x84: BR = Inc8(BR); break;
            case 0x85: { uint a = AddrBR(Fetch8()); Write8(a, Inc8(Read8(a))); break; }
            case 0x86: { uint a = AddrHL; Write8(a, Inc8(Read8(a))); break; }
            case 0x87: SP = Inc16(SP); break;
            case 0x88: A = Dec8(A); break;
            case 0x89: B = Dec8(B); break;
            case 0x8A: L = Dec8(L); break;
            case 0x8B: H = Dec8(H); break;
            case 0x8C: BR = Dec8(BR); break;
            case 0x8D: { uint a = AddrBR(Fetch8()); Write8(a, Dec8(Read8(a))); break; }
            case 0x8E: { uint a = AddrHL; Write8(a, Dec8(Read8(a))); break; }
            case 0x8F: SP = Dec16(SP); break;
            case >= 0x90 and <= 0x93: SetRp(op & 3, Inc16(GetRp(op & 3))); break;
            case 0x94: Bit(A, B); break;
            case 0x95: Bit(Read8(AddrHL), Fetch8()); break;
            case 0x96: Bit(A, Fetch8()); break;
            case 0x97: Bit(B, Fetch8()); break;
            case >= 0x98 and <= 0x9B: SetRp(op & 3, Dec16(GetRp(op & 3))); break;
            case 0x9C: SC &= Fetch8(); IrqInhibit = true; break;
            case 0x9D: SC |= Fetch8(); IrqInhibit = true; break;
            case 0x9E: SC ^= Fetch8(); IrqInhibit = true; break;
            case 0x9F: SC = Fetch8(); IrqInhibit = true; break;
            case 0xA0: Push8(B); Push8(A); break;
            case 0xA1: Push8(H); Push8(L); break;
            case 0xA2: Push16(IX); break;
            case 0xA3: Push16(IY); break;
            case 0xA4: Push8(BR); break;
            case 0xA5: Push8(EP); break;
            case 0xA6: Push8(XP); Push8(YP); break;
            case 0xA7: Push8(SC); break;
            case 0xA8: A = Pop8(); B = Pop8(); break;
            case 0xA9: L = Pop8(); H = Pop8(); break;
            case 0xAA: IX = Pop16(); break;
            case 0xAB: IY = Pop16(); break;
            case 0xAC: BR = Pop8(); break;
            case 0xAD: EP = Pop8(); break;
            case 0xAE: YP = Pop8(); XP = Pop8(); break;
            case 0xAF: SC = Pop8(); IrqInhibit = true; break;
            case 0xB0: A = Fetch8(); break;
            case 0xB1: B = Fetch8(); break;
            case 0xB2: L = Fetch8(); break;
            case 0xB3: H = Fetch8(); break;
            case 0xB4: BR = Fetch8(); break;
            case 0xB5: Write8(AddrHL, Fetch8()); break;
            case 0xB6: Write8(AddrIX, Fetch8()); break;
            case 0xB7: Write8(AddrIY, Fetch8()); break;
            case >= 0xB8 and <= 0xBB: SetRp(op & 3, Read16(AddrAbs(Fetch16()))); break;
            case >= 0xBC and <= 0xBF: Write16(AddrAbs(Fetch16()), GetRp(op & 3)); break;
            case >= 0xC0 and <= 0xC3: SetRp(op & 3, Add16(GetRp(op & 3), Fetch16(), 0)); break;
            case >= 0xC4 and <= 0xC7: SetRp(op & 3, Fetch16()); break;
            case 0xC8: (BA, HL) = (HL, BA); break;
            case 0xC9: (BA, IX) = (IX, BA); break;
            case 0xCA: (BA, IY) = (IY, BA); break;
            case 0xCB: (BA, SP) = (SP, BA); break;
            case 0xCC: (A, B) = (B, A); break;
            case 0xCD: { uint a = AddrHL; byte m = Read8(a); Write8(a, A); A = m; break; }
            case 0xCE: return ExecuteCE(Fetch8());
            case 0xCF: return ExecuteCF(Fetch8());
            case >= 0xD0 and <= 0xD3: SetRp(op & 3, Sub16(GetRp(op & 3), Fetch16(), 0)); break;
            case >= 0xD4 and <= 0xD7: Sub16(GetRp(op & 3), Fetch16(), 0); break;
            case >= 0xD8 and <= 0xDA:
            {
                uint a = AddrBR(Fetch8());
                byte n = Fetch8();
                Write8(a, Alu(op == 0xD8 ? 4 : op == 0xD9 ? 5 : 7, Read8(a), n));
                break;
            }
            case 0xDB: { uint a = AddrBR(Fetch8()); Cmp8(Read8(a), Fetch8()); break; }
            case 0xDC: { uint a = AddrBR(Fetch8()); Bit(Read8(a), Fetch8()); break; }
            case 0xDD: { uint a = AddrBR(Fetch8()); Write8(a, Fetch8()); break; }
            case 0xDE: A = (byte)((B & 0x0F) << 4 | (A & 0x0F)); break; // PACK
            case 0xDF: B = (byte)(A >> 4); A &= 0x0F; break; // UPCK
            case >= 0xE0 and <= 0xE3: // CARS cc, rr
            {
                int d = (sbyte)Fetch8();
                if (ShortCondition(op & 3)) CallRel(d);
                else { NotTaken(); return 8; }
                break;
            }
            case >= 0xE4 and <= 0xE7: // JRS cc, rr
            {
                int d = (sbyte)Fetch8();
                if (ShortCondition(op & 3)) JumpRel(d); else NotTaken();
                break;
            }
            case >= 0xE8 and <= 0xEB: // CARL cc, qqrr
            {
                int d = (short)Fetch16();
                if (ShortCondition(op & 3)) CallRel(d);
                else { NotTaken(); return 12; }
                break;
            }
            case >= 0xEC and <= 0xEF: // JRL cc, qqrr
            {
                int d = (short)Fetch16();
                if (ShortCondition(op & 3)) JumpRel(d); else NotTaken();
                break;
            }
            case 0xF0: CallRel((sbyte)Fetch8()); break;
            case 0xF1: JumpRel((sbyte)Fetch8()); break;
            case 0xF2: CallRel((short)Fetch16()); break;
            case 0xF3: JumpRel((short)Fetch16()); break;
            case 0xF4: JumpTo(HL); break;
            case 0xF5: // DJR NZ, rr
            {
                int d = (sbyte)Fetch8();
                B = Dec8(B);
                if (B != 0) JumpRel(d); else NotTaken();
                break;
            }
            case 0xF6: A = (byte)(A << 4 | A >> 4); break;
            case 0xF7: { uint a = AddrHL; byte m = Read8(a); Write8(a, (byte)(m << 4 | m >> 4)); break; }
            case 0xF8: Return(); break;
            case 0xF9: SC = Pop8(); Return(); break; // RETE
            case 0xFA: Return(); PC += 2; break; // RETS
            case 0xFB: { ushort target = Read16(AddrAbs(Fetch16())); CallTo(target); break; }
            case 0xFC: // INT [kk]: a software exception through the vector at kk
            {
                byte kk = Fetch8();
                Push8(CB);
                Push16(PC);
                Push8(SC);
                JumpTo(Read16(kk));
                break;
            }
            case 0xFD: JumpTo(Read16(Fetch8())); break;
            case 0xFE: // undefined; the built-in BIOS's trap
                if (!_pm.BuiltInBios || CodeAddress((ushort)(PC - 1)) >= 0x1000) break;
                return 8 + _pm.Trap(Fetch8());
            default: break; // FFh NOP
        }
        return cycles;
    }
}
