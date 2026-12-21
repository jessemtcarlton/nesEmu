namespace PmCore;

// The CFh page (S1C88 manual Appendix A, map 3/3): 16-bit arithmetic between register pairs, SP arithmetic, [SP+dd] loads,
// PUSH / POP of single registers and of all (ALL / ALE), 16-bit loads through [HL] / [IX] / [IY] and between pairs.
// Undefined codes run as 8-clock NOPs.
public sealed partial class Minx
{
    static ReadOnlySpan<byte> CfCycles =>
    [
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
         8,  8,  8,  8,  8,  8,  8,  8, 16, 16, 16, 16,  8,  8,  8,  8,
        16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16, 16,
         8,  8,  8,  8,  8,  8,  8,  8, 16, 16, 16, 16,  8,  8,  8,  8,
        16, 16, 16, 16, 16, 16,  8,  8, 16, 16, 16, 16, 16, 16,  8,  8,
         8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8, 16, 16,  8,  8,
        16, 16, 16, 16,  8,  8,  8,  8, 16,  8, 16,  8, 16,  8, 16,  8,
        24, 24, 24, 24, 24, 24, 24, 24, 24,  8,  8,  8, 24,  8,  8,  8,
         8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,
         8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,
         8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,
        12, 12, 12, 12, 12, 12, 12, 12, 48, 60,  8,  8, 32, 40,  8,  8,
        20, 20, 20, 20, 20, 20, 20, 20,  8,  8,  8,  8,  8,  8,  8,  8,
        20, 20, 20, 20, 20, 20, 20, 20, 20, 20, 20, 20, 20, 20, 20, 20,
         8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,
         8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,  8,
    ];

    /// <summary>ADD ADC SUB SBC (and CP for 6) of a 16-bit pair: kind 0-3 like the 8-bit ALU, 6 = CP.</summary>
    ushort Alu16(int kind, ushort a, ushort b) => kind switch
    {
        0 => Add16(a, b, 0),
        1 => Add16(a, b, CarryIn),
        2 => Sub16(a, b, 0),
        3 => Sub16(a, b, CarryIn),
        _ => CompareKeep(a, b),
    };

    ushort CompareKeep(ushort a, ushort b)
    {
        Sub16(a, b, 0);
        return a;
    }

    void PushAll(bool expanded)
    {
        Push8(B); Push8(A); Push8(H); Push8(L);
        Push16(IX); Push16(IY);
        Push8(BR);
        if (!expanded) return;
        Push8(EP); Push8(XP); Push8(YP);
    }

    void PopAll(bool expanded)
    {
        if (expanded) { YP = Pop8(); XP = Pop8(); EP = Pop8(); }
        BR = Pop8();
        IY = Pop16(); IX = Pop16();
        L = Pop8(); H = Pop8(); A = Pop8(); B = Pop8();
    }

    int ExecuteCF(byte op)
    {
        int cycles = CfCycles[op];
        switch (op)
        {
            case < 0x10: BA = Alu16(op >> 2, BA, GetRp(op & 3)); break; // ADD ADC SUB SBC BA, rp
            case >= 0x18 and < 0x1C: Sub16(BA, GetRp(op & 3), 0); break; // CP BA, rp
            case >= 0x20 and < 0x30: HL = Alu16((op >> 2) & 3, HL, GetRp(op & 3)); break; // ADD ADC SUB SBC HL, rp
            case >= 0x38 and < 0x3C: Sub16(HL, GetRp(op & 3), 0); break; // CP HL, rp
            case 0x40: IX = Add16(IX, BA, 0); break;
            case 0x41: IX = Add16(IX, HL, 0); break;
            case 0x42: IY = Add16(IY, BA, 0); break;
            case 0x43: IY = Add16(IY, HL, 0); break;
            case 0x44: SP = Add16(SP, BA, 0); break;
            case 0x45: SP = Add16(SP, HL, 0); break;
            case 0x48: IX = Sub16(IX, BA, 0); break;
            case 0x49: IX = Sub16(IX, HL, 0); break;
            case 0x4A: IY = Sub16(IY, BA, 0); break;
            case 0x4B: IY = Sub16(IY, HL, 0); break;
            case 0x4C: SP = Sub16(SP, BA, 0); break;
            case 0x4D: SP = Sub16(SP, HL, 0); break;
            case 0x5C: Sub16(SP, BA, 0); break;
            case 0x5D: Sub16(SP, HL, 0); break;
            case 0x60: BA = Add16(BA, Fetch16(), CarryIn); break;
            case 0x61: HL = Add16(HL, Fetch16(), CarryIn); break;
            case 0x62: BA = Sub16(BA, Fetch16(), CarryIn); break;
            case 0x63: HL = Sub16(HL, Fetch16(), CarryIn); break;
            case 0x68: SP = Add16(SP, Fetch16(), 0); break;
            case 0x6A: SP = Sub16(SP, Fetch16(), 0); break;
            case 0x6C: Sub16(SP, Fetch16(), 0); break;
            case 0x6E: SP = Fetch16(); break;
            case >= 0x70 and < 0x74: SetRp(op & 3, Read16(AddrSP((ushort)(SP + (sbyte)Fetch8())))); break;
            case >= 0x74 and < 0x78: Write16(AddrSP((ushort)(SP + (sbyte)Fetch8())), GetRp(op & 3)); break;
            case 0x78: SP = Read16(AddrAbs(Fetch16())); break;
            case 0x7C: Write16(AddrAbs(Fetch16()), SP); break;
            case 0xB0: Push8(A); break;
            case 0xB1: Push8(B); break;
            case 0xB2: Push8(L); break;
            case 0xB3: Push8(H); break;
            case 0xB4: A = Pop8(); break;
            case 0xB5: B = Pop8(); break;
            case 0xB6: L = Pop8(); break;
            case 0xB7: H = Pop8(); break;
            case 0xB8: PushAll(false); break;
            case 0xB9: PushAll(true); break;
            case 0xBC: PopAll(false); break;
            case 0xBD: PopAll(true); break;
            case >= 0xC0 and < 0xC4: SetRp(op & 3, Read16(AddrHL)); break;
            case >= 0xC4 and < 0xC8: Write16(AddrHL, GetRp(op & 3)); break;
            case >= 0xD0 and < 0xD4: SetRp(op & 3, Read16(AddrIX)); break;
            case >= 0xD4 and < 0xD8: Write16(AddrIX, GetRp(op & 3)); break;
            case >= 0xD8 and < 0xDC: SetRp(op & 3, Read16(AddrIY)); break;
            case >= 0xDC and < 0xE0: Write16(AddrIY, GetRp(op & 3)); break;
            case >= 0xE0 and < 0xF0: SetRp((op >> 2) & 3, GetRp(op & 3)); break;
            case >= 0xF0 and < 0xF4: SP = GetRp(op & 3); break;
            case 0xF4: HL = SP; break;
            case 0xF5: HL = PC; break;
            case 0xF8: BA = SP; break;
            case 0xF9: BA = PC; break;
            case 0xFA: IX = SP; break;
            case 0xFE: IY = SP; break;
            default: return 8; // undefined
        }
        return cycles;
    }
}
