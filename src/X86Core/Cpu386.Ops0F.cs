namespace X86Core;

// The two-byte (0F) opcodes: system instructions, Jcc near, SETcc, bit instructions, double shifts, MOVZX / MOVSX.
public sealed partial class Cpu386
{
    void Op0F()
    {
        int op = Fetch8();
        if (_lock && op is not (0xAB or 0xB3 or 0xBB or 0xBA)) throw Ud();
        switch (op)
        {
            case 0x00: Group6(); break;
            case 0x01: Group7(); break;
            case 0x02: LarLsl(true); break;
            case 0x03: LarLsl(false); break;
            case 0x06:
                if (Protected && Cpl != 0) throw Gp(0);
                Cr0 &= ~CrTS;
                Cycles += 5;
                break;
            case 0x20:
            case 0x21:
            case 0x22:
            case 0x23:
            case 0x24:
            case 0x26:
                MovSpecial(op);
                break;
            case >= 0x80 and <= 0x8F:
            {
                uint d = FetchImm(OpSz);
                if (Cond(op & 15)) { NearJump(Eip + d); Cycles += 7; }
                else Cycles += 3;
                break;
            }
            case >= 0x90 and <= 0x9F:
                ModRM();
                SetRM(8, Cond(op & 15) ? 1u : 0);
                Clk(4, 5);
                break;
            case 0xA0: PushV(Sel[FS]); Cycles += 2; break;
            case 0xA1: PopSeg(FS); break;
            case 0xA3: BitOp(0, false); break;
            case 0xA4: ShiftDouble(true, false); break;
            case 0xA5: ShiftDouble(true, true); break;
            case 0xA8: PushV(Sel[GS]); Cycles += 2; break;
            case 0xA9: PopSeg(GS); break;
            case 0xAB: BitOp(1, false); break;
            case 0xAC: ShiftDouble(false, false); break;
            case 0xAD: ShiftDouble(false, true); break;
            case 0xAF:
            {
                int sz = OpSz;
                ModRM();
                uint src = GetRM(sz);
                SetReg(_reg, sz, Imul(Reg(_reg, sz), src, sz));
                Cycles += MulClocks(src, true, sz) + (_mod == 3 ? 0 : 3);
                break;
            }
            case 0xB2: LoadFarPointer(SS); break;
            case 0xB3: BitOp(2, false); break;
            case 0xB4: LoadFarPointer(FS); break;
            case 0xB5: LoadFarPointer(GS); break;
            case 0xB6: ModRM(); SetReg(_reg, OpSz, GetRM8()); Clk(3, 6); break;
            case 0xB7: ModRM(); SetReg(_reg, OpSz, GetRM16()); Clk(3, 6); break;
            case 0xBA:
                ModRM();
                if (_reg < 4) throw Ud();
                BitOp(_reg - 4, true);
                break;
            case 0xBB: BitOp(3, false); break;
            case 0xBC: BitScan(true); break;
            case 0xBD: BitScan(false); break;
            case 0xBE: ModRM(); SetReg(_reg, OpSz, (uint)(sbyte)GetRM8()); Clk(3, 6); break;
            case 0xBF: ModRM(); SetReg(_reg, OpSz, (uint)(short)GetRM16()); Clk(3, 6); break;
            default: throw Ud();
        }
    }

    /// <summary>BT, BTS, BTR, BTC (<paramref name="kind"/> 0-3) with a register or (already decoded ModR/M) immediate bit offset.
    /// A register offset into memory addresses the operand containing that bit (signed, in operand-size units).</summary>
    void BitOp(int kind, bool imm)
    {
        int sz = OpSz;
        if (!imm) ModRM();
        if (_lock && (kind == 0 || _mod == 3)) throw Ud();
        uint bitOff = imm ? Fetch8() : Reg(_reg, sz);
        uint ea = _ea;
        if (!imm && _mod != 3)
        {
            int units = sz == 16 ? (short)bitOff >> 4 : (int)bitOff >> 5;
            ea = Off(_ea, (uint)(units * (sz / 8)));
        }
        int bit = (int)(bitOff & (uint)(sz - 1));
        uint v = _mod == 3 ? Reg(_rm, sz) : ReadSz(_eaSeg, ea, sz);
        uint m = 1u << bit;
        Eflags = (Eflags & ~CF) | ((v & m) != 0 ? CF : 0);
        if (kind != 0)
        {
            uint r = kind == 1 ? v | m : kind == 2 ? v & ~m : v ^ m;
            if (_mod == 3) SetReg(_rm, sz, r); else WriteSz(_eaSeg, ea, sz, r);
        }
        if (kind == 0) Cycles += _mod == 3 ? 3 : imm ? 6 : 12;
        else Cycles += _mod == 3 ? 6 : imm ? 8 : 13;
    }

    void BitScan(bool forward)
    {
        int sz = OpSz;
        ModRM();
        uint v = GetRM(sz);
        if (v == 0)
        {
            Eflags |= ZF;
            Cycles += _mod == 3 ? 10 : 13;
            return;
        }
        int i = forward ? System.Numerics.BitOperations.TrailingZeroCount(v) : 31 - System.Numerics.BitOperations.LeadingZeroCount(v);
        SetReg(_reg, sz, (uint)i);
        Eflags &= ~ZF;
        Cycles += (_mod == 3 ? 10 : 13) + 3 * (forward ? i + 1 : sz - i);
    }

    void ShiftDouble(bool left, bool byCl)
    {
        int sz = OpSz;
        ModRM();
        uint dst = GetRM(sz);
        int count = byCl ? (int)(Regs[ECX] & 0xFF) : Fetch8();
        SetRM(sz, DoubleShift(left, dst, Reg(_reg, sz), count, sz));
        Clk(3, 7);
    }

    // ------------------------------------------------------------- system

    void NeedProtected()
    {
        if (!Protected || V86) throw Ud();
    }

    void NeedCpl0()
    {
        if (Protected && Cpl != 0) throw Gp(0);
    }

    void Group6()
    {
        ModRM();
        switch (_reg)
        {
            case 0:
                NeedProtected();
                StoreSel(LdtSel);
                break;
            case 1:
                NeedProtected();
                StoreSel(TrSel);
                break;
            case 2:
            {
                NeedProtected();
                NeedCpl0();
                ushort sel = (ushort)GetRM16();
                Lldt(sel);
                Cycles += _mod == 3 ? 20 : 24;
                break;
            }
            case 3:
            {
                NeedProtected();
                NeedCpl0();
                ushort sel = (ushort)GetRM16();
                Ltr(sel);
                Cycles += _mod == 3 ? 23 : 27;
                break;
            }
            case 4:
            case 5:
            {
                NeedProtected();
                ushort sel = (ushort)GetRM16();
                Eflags = (Eflags & ~ZF) | (Verify(sel, _reg == 5) ? ZF : 0);
                Cycles += _reg == 4 ? (_mod == 3 ? 10 : 11) : (_mod == 3 ? 15 : 16);
                break;
            }
            default: throw Ud();
        }
    }

    void StoreSel(ushort sel)
    {
        if (_mod == 3) SetReg(_rm, OpSz, sel);
        else Write16(_eaSeg, _ea, sel);
        Cycles += 2;
    }

    void Lldt(ushort sel)
    {
        uint err = (uint)sel & 0xFFFC;
        if (err == 0)
        {
            LdtSel = sel; LdtBase = 0; LdtLimit = 0;
            return;
        }
        if ((sel & 4) != 0) throw Gp(err);
        uint addr = DescAddr(sel);
        ulong d = ReadDesc(addr);
        if (DescType(d) != 2) throw Gp(err);
        if (!DescPresent(d)) throw Exc(11, err);
        LdtSel = sel;
        LdtBase = DescBase(d);
        LdtLimit = DescLimit(d);
    }

    void Ltr(ushort sel)
    {
        uint err = (uint)sel & 0xFFFC;
        if (err == 0 || (sel & 4) != 0) throw Gp(err);
        uint addr = DescAddr(sel);
        ulong d = ReadDesc(addr);
        int type = DescType(d);
        if (type is not (1 or 9)) throw Gp(err);
        if (!DescPresent(d)) throw Exc(11, err);
        SysWrite8(addr + 5, (byte)((d >> 40) | 2));
        TrSel = sel;
        TrBase = DescBase(d);
        TrLimit = DescLimit(d);
        TrType = (uint)type | 2;
    }

    /// <summary>VERR / VERW: the segment is readable / writable at the current CPL and the selector's RPL.</summary>
    bool Verify(ushort sel, bool write)
    {
        if ((sel & 0xFFFC) == 0) return false;
        if (!DescInTable(sel, out uint addr)) return false;
        ulong d = ReadDesc(addr);
        int type = DescType(d);
        if ((type & 0x10) == 0) return false;
        bool code = (type & 8) != 0;
        bool conforming = code && (type & 4) != 0;
        if (!conforming && Math.Max(Cpl, sel & 3) > DescDpl(d)) return false;
        if (write) return !code && (type & 2) != 0;
        return !code || (type & 2) != 0;
    }

    bool DescInTable(ushort sel, out uint addr)
    {
        uint index = (uint)sel & 0xFFF8;
        if ((sel & 4) != 0)
        {
            addr = LdtBase + index;
            return (LdtSel & 0xFFFC) != 0 && index + 7 <= LdtLimit;
        }
        addr = GdtBase + index;
        return index + 7 <= GdtLimit;
    }

    void LarLsl(bool lar)
    {
        NeedProtected();
        int sz = OpSz;
        ModRM();
        ushort sel = (ushort)GetRM16();
        Cycles += lar ? (_mod == 3 ? 15 : 16) : (_mod == 3 ? 20 : 21);
        bool ok = false;
        ulong d = 0;
        if ((sel & 0xFFFC) != 0 && DescInTable(sel, out uint addr))
        {
            d = ReadDesc(addr);
            int type = DescType(d);
            bool conformingCode = (type & 0x1C) == 0x1C;
            bool typeOk = (type & 0x10) != 0 || (lar ? type is 1 or 2 or 3 or 4 or 5 or 9 or 0xB or 0xC : type is 1 or 2 or 3 or 9 or 0xB);
            ok = typeOk && (conformingCode || Math.Max(Cpl, sel & 3) <= DescDpl(d));
        }
        if (!ok)
        {
            Eflags &= ~ZF;
            return;
        }
        uint v = lar ? (uint)(d >> 32) & 0x00F0FF00 : DescLimit(d);
        SetReg(_reg, sz, sz == 16 ? v & 0xFFFF : v);
        Eflags |= ZF;
    }

    void Group7()
    {
        ModRM();
        switch (_reg)
        {
            case 0:
            case 1:
            {
                NeedMem();
                uint limit = _reg == 0 ? GdtLimit : IdtLimit;
                uint b = _reg == 0 ? GdtBase : IdtBase;
                // a 16-bit operand stores the base's top byte as 0 (386: undefined there, the 386 writes 0)
                if (!_o32) b &= 0x00FFFFFF;
                CheckWrite(_eaSeg, _ea, 6);
                Write16(_eaSeg, _ea, limit);
                Write32(_eaSeg, Off(_ea, 2), b);
                Cycles += 9;
                break;
            }
            case 2:
            case 3:
            {
                NeedMem();
                NeedCpl0();
                uint limit = Read16(_eaSeg, _ea);
                uint b = Read32(_eaSeg, Off(_ea, 2));
                if (!_o32) b &= 0x00FFFFFF;
                if (_reg == 2) { GdtLimit = limit; GdtBase = b; }
                else { IdtLimit = limit; IdtBase = b; }
                Cycles += 11;
                break;
            }
            case 4:
                if (_mod == 3) SetReg(_rm, OpSz, Cr0);
                else Write16(_eaSeg, _ea, Cr0);
                Clk(2, 3);
                break;
            case 6:
            {
                NeedCpl0();
                uint v = GetRM16();
                // LMSW sets PE but never clears it; it writes MP, EM, TS
                uint newCr0 = (Cr0 & ~0xEu) | (v & 0xF) | (Cr0 & CrPE);
                SetCr0(newCr0);
                Clk(10, 13);
                break;
            }
            default: throw Ud();
        }
    }

    void MovSpecial(int op)
    {
        int m = Fetch8();
        int reg = (m >> 3) & 7, rm = m & 7;
        if (Protected && (V86 || Cpl != 0)) throw Gp(0);
        switch (op)
        {
            case 0x20:
                Regs[rm] = reg switch { 0 => Cr0, 2 => Cr2, 3 => Cr3, _ => throw Ud() };
                Cycles += 6;
                break;
            case 0x22:
            {
                uint v = Regs[rm];
                switch (reg)
                {
                    case 0: SetCr0(v); Cycles += 10; break;
                    case 2: Cr2 = v; Cycles += 4; break;
                    case 3: Cr3 = v & 0xFFFFF000; FlushTlb(); Cycles += 5; break;
                    default: throw Ud();
                }
                break;
            }
            case 0x21:
                Regs[rm] = reg is 4 or 5 ? Dr[reg + 2] : Dr[reg];
                Cycles += reg < 4 ? 22 : 14;
                break;
            case 0x23:
                Dr[reg is 4 or 5 ? reg + 2 : reg] = Regs[rm];
                Cycles += reg < 4 ? 22 : 16;
                break;
            case 0x24:
                if (reg < 6) throw Ud();
                Regs[rm] = Tr[reg];
                Cycles += 12;
                break;
            default:
                if (reg < 6) throw Ud();
                Tr[reg] = Regs[rm];
                Cycles += 12;
                break;
        }
    }

    /// <summary>Writes CR0: PG without PE is #GP(0); mode changes recompute the segment checks and paging.</summary>
    void SetCr0(uint v)
    {
        v |= CrET;
        v &= CrPE | CrMP | CrEM | CrTS | CrET | CrPG;
        if ((v & CrPG) != 0 && (v & CrPE) == 0) throw Gp(0);
        bool modeChange = ((Cr0 ^ v) & CrPE) != 0;
        Cr0 = v;
        if (modeChange)
        {
            if (!Protected) Cpl = 0;
            UpdateAllSegs();
        }
        FlushTlb();
    }
}
