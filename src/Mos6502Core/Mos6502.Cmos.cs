namespace Mos6502Core;

// The CMOS parts (65SC02, Rockwell and WDC 65C02): their new instructions and addressing mode, the opcodes they changed and the
// NOPs that replace the NMOS chip's undocumented opcodes. Everything else runs through the shared decoder.
public sealed partial class Mos6502
{
    // The address of the last data operand (0 for an immediate): the CMOS chips read it again for the decimal adjust.
    [NesCore.NonState] ushort _ea;

    /// <summary>Runs <paramref name="op"/> if the CMOS chips do it differently; false for the opcodes they share with the NMOS
    /// chip.</summary>
    bool ExecuteCmos(byte op)
    {
        int cc = op & 3;
        if (cc == 3)
        {
            bool odd = (op & 0x10) != 0;
            switch (op & 0x0F)
            {
                case 0x07:
                    if (_bitOps) BitModify(op);
                    else if (odd) Read(ZeroPageIndexed(X));        // 65SC02: NOP zp,X
                    else Read(Fetch());                            // 65SC02: NOP zp
                    return true;
                case 0x0F:
                    if (_bitOps) BitBranch(op);
                    else
                    {
                        FetchWord();                               // 65SC02: a 3-byte NOP
                        if (odd) Read((ushort)(PC - 1));
                    }
                    return true;
                default:
                    if (op == 0xCB) { if (_wdc) { Read(PC); Read(PC); Waiting = true; } else Read(PC); return true; }
                    if (op == 0xDB) { if (_wdc) { Read(PC); Read(PC); Stopped = true; } else Read(ZeroPageIndexed(X)); return true; }
                    return true;                                   // a one-cycle NOP
            }
        }
        switch (op)
        {
            case 0x04: { ushort a = Fetch(); TestAndSet(a, true); return true; }
            case 0x0C: { ushort a = FetchWord(); TestAndSet(a, true); return true; }
            case 0x14: { ushort a = Fetch(); TestAndSet(a, false); return true; }
            case 0x1C: { ushort a = FetchWord(); TestAndSet(a, false); return true; }

            case 0x12 or 0x32 or 0x52 or 0x72 or 0x92 or 0xB2 or 0xD2 or 0xF2:
                {
                    byte p = Fetch();
                    byte lo = Read(p);
                    ushort ea = (ushort)(lo | Read((byte)(p + 1)) << 8);
                    _ea = ea;
                    int aaa = op >> 5;
                    if (aaa == 4) Write(ea, A);
                    else ReadOp(1, aaa, Read(ea));
                    return true;
                }

            case 0x1A: Read(PC); SetNz(++A); return true;
            case 0x3A: Read(PC); SetNz(--A); return true;
            case 0x89: { byte v = Fetch(); SetFlag(FlagZ, (A & v) == 0); return true; }
            case 0x34: Bit(Read(ZeroPageIndexed(X))); return true;
            case 0x3C: Bit(Read(AbsIdxRead(X))); return true;

            case 0x5A: Read(PC); Push(Y); return true;
            case 0xDA: Read(PC); Push(X); return true;
            case 0x7A: Read(PC); Read((ushort)(0x100 | S)); Y = Pull(); SetNz(Y); return true;
            case 0xFA: Read(PC); Read((ushort)(0x100 | S)); X = Pull(); SetNz(X); return true;

            case 0x64: Write(Fetch(), 0); return true;
            case 0x74: Write(ZeroPageIndexed(X), 0); return true;
            case 0x9C: Write(FetchWord(), 0); return true;
            case 0x9E: Write(AbsIdxWrite(X), 0); return true;

            case 0x7C:
                {
                    ushort b = FetchWord();
                    Read((ushort)(PC - 2));
                    ushort p = (ushort)(b + X);
                    byte lo = Read(p);
                    PC = (ushort)(lo | Read((ushort)(p + 1)) << 8);
                    return true;
                }
            case 0x80: Branch(true); return true;

            // the shifts and rotates by abs,X spend the extra cycle only when the index crosses a page; INC / DEC always do
            case 0x1E or 0x3E or 0x5E or 0x7E:
                {
                    ushort ea = AbsIdxRead(X);
                    byte v = Read(ea);
                    Read(ea);
                    Write(ea, ModifyOp(op >> 5, v));
                    return true;
                }

            // NOPs in place of the NMOS chip's jams and undocumented opcodes
            case 0x02 or 0x22 or 0x42 or 0x62 or 0x82 or 0xC2 or 0xE2: Fetch(); return true;
            case 0x44: Read(Fetch()); return true;
            case 0x54 or 0xD4 or 0xF4: Read(ZeroPageIndexed(X)); return true;
            case 0x5C or 0xDC or 0xFC: FetchWord(); Read((ushort)(PC - 1)); return true;
            default: return false;
        }
    }

    /// <summary>TSB / TRB: Z from A AND memory, then the bits of A set in (or cleared from) memory.</summary>
    void TestAndSet(ushort a, bool set)
    {
        byte v = Read(a);
        Read(a);
        SetFlag(FlagZ, (A & v) == 0);
        Write(a, set ? (byte)(v | A) : (byte)(v & ~A));
    }

    /// <summary>RMB n / SMB n (zp).</summary>
    void BitModify(byte op)
    {
        byte a = Fetch();
        byte v = Read(a);
        Read(a);
        int bit = 1 << (op >> 4 & 7);
        Write(a, (op & 0x80) != 0 ? (byte)(v | bit) : (byte)(v & ~bit));
    }

    /// <summary>BBR n / BBS n zp,rel.</summary>
    void BitBranch(byte op)
    {
        byte a = Fetch();
        byte v = Read(a);
        Read(a);
        bool set = (v & 1 << (op >> 4 & 7)) != 0;
        Branch(set == ((op & 0x80) != 0), true);
    }

    /// <summary>The extra cycle of decimal ADC / SBC on the CMOS chips.</summary>
    void DecimalCycle() => Read(_ea);
}
