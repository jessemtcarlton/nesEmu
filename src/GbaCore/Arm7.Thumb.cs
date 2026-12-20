namespace GbaCore;

/// <summary>The THUMB instruction set (the 19 formats of the ARM7TDMI data sheet, GBATEK "THUMB Instruction Summary"), decoded
/// by the top 8 bits. BLX and the other ARMv5 forms are undefined on the ARM7TDMI.</summary>
public sealed partial class Arm7
{
    void ExecuteThumb(ushort op)
    {
        switch (op >> 13)
        {
            case 0:
                if ((op & 0x1800) != 0x1800) ThumbShiftImm(op);
                else ThumbAddSub(op);
                return;
            case 1: ThumbImm8(op); return;
            case 2:
                if ((op & 0x1000) != 0) ThumbLoadStoreReg(op);
                else if ((op & 0x0800) != 0) ThumbLdrPc(op);
                else if ((op & 0x0400) != 0) ThumbHiReg(op);
                else ThumbAlu(op);
                return;
            case 3: ThumbLoadStoreImm(op); return;
            case 4:
                if ((op & 0x1000) == 0) ThumbHalfImm(op);
                else ThumbSpRelative(op);
                return;
            case 5:
                if ((op & 0x1000) == 0) ThumbAddress(op);
                else if ((op & 0x0F00) == 0x0000) ThumbAddSp(op);
                else if ((op & 0x0600) == 0x0400) ThumbPushPop(op);
                else Undefined();
                return;
            case 6:
                if ((op & 0x1000) == 0) ThumbMultiple(op);
                else ThumbCondBranch(op);
                return;
            default:
                if ((op & 0x1800) == 0x0000)
                {
                    int off = (op & 0x7FF) << 21 >> 20;
                    Jump((uint)(R[15] + off));
                }
                else if ((op & 0x1800) == 0x1000)
                {
                    int off = (op & 0x7FF) << 21 >> 9;
                    R[14] = (uint)(R[15] + off);
                }
                else if ((op & 0x1800) == 0x1800)
                {
                    uint target = R[14] + (uint)((op & 0x7FF) << 1);
                    R[14] = (R[15] - 2) | 1;
                    Jump(target);
                }
                else Undefined();
                return;
        }
    }

    void ThumbShiftImm(ushort op)
    {
        int rd = op & 7, rs = op >> 3 & 7, n = op >> 6 & 0x1F, type = op >> 11 & 3;
        uint v = ShiftImm(R[rs], type, n, out bool carry);
        R[rd] = v;
        Logical(v, carry);
    }

    void ThumbAddSub(ushort op)
    {
        int rd = op & 7, rs = op >> 3 & 7, rn = op >> 6 & 7;
        uint b = (op & 0x400) != 0 ? (uint)rn : R[rn];
        R[rd] = (op & 0x200) != 0 ? Sub(R[rs], b, true) : Add(R[rs], b, true);
    }

    void ThumbImm8(ushort op)
    {
        int rd = op >> 8 & 7;
        uint imm = (uint)(op & 0xFF);
        switch (op >> 11 & 3)
        {
            case 0: R[rd] = imm; N = false; Z = imm == 0; break;
            case 1: Sub(R[rd], imm, true); break;
            case 2: R[rd] = Add(R[rd], imm, true); break;
            default: R[rd] = Sub(R[rd], imm, true); break;
        }
    }

    void ThumbAlu(ushort op)
    {
        int rd = op & 7, rs = op >> 3 & 7;
        uint a = R[rd], b = R[rs];
        bool carry;
        switch (op >> 6 & 0xF)
        {
            case 0x0: R[rd] = a & b; Logical(R[rd], C); break;
            case 0x1: R[rd] = a ^ b; Logical(R[rd], C); break;
            case 0x2: Idle(); R[rd] = ShiftReg(a, 0, (int)(b & 0xFF), out carry); Logical(R[rd], carry); break;
            case 0x3: Idle(); R[rd] = ShiftReg(a, 1, (int)(b & 0xFF), out carry); Logical(R[rd], carry); break;
            case 0x4: Idle(); R[rd] = ShiftReg(a, 2, (int)(b & 0xFF), out carry); Logical(R[rd], carry); break;
            case 0x5: R[rd] = Adc(a, b, true); break;
            case 0x6: R[rd] = Sbc(a, b, true); break;
            case 0x7: Idle(); R[rd] = ShiftReg(a, 3, (int)(b & 0xFF), out carry); Logical(R[rd], carry); break;
            case 0x8: Logical(a & b, C); break;
            case 0x9: R[rd] = Sub(0, b, true); break;
            case 0xA: Sub(a, b, true); break;
            case 0xB: Add(a, b, true); break;
            case 0xC: R[rd] = a | b; Logical(R[rd], C); break;
            case 0xD:
            {
                Idle(MulCycles(a, true));
                uint res = a * b;
                R[rd] = res;
                N = (int)res < 0; Z = res == 0;
                break;
            }
            case 0xE: R[rd] = a & ~b; Logical(R[rd], C); break;
            default: R[rd] = ~b; Logical(R[rd], C); break;
        }
    }

    void ThumbHiReg(ushort op)
    {
        int rd = (op & 7) | (op >> 4 & 8), rs = op >> 3 & 0xF;
        uint b = R[rs];
        switch (op >> 8 & 3)
        {
            case 0:
                R[rd] += b;
                if (rd == 15) Jump(R[15]);
                break;
            case 1: Sub(R[rd], b, true); break;
            case 2:
                R[rd] = b;
                if (rd == 15) Jump(b);
                break;
            default:
                T = (b & 1) != 0;
                Jump(b & ~1u);
                break;
        }
    }

    void ThumbLdrPc(ushort op)
    {
        uint addr = (R[15] & ~2u) + (uint)((op & 0xFF) << 2);
        R[op >> 8 & 7] = Read32(addr, false);
        Idle();
    }

    void ThumbLoadStoreReg(ushort op)
    {
        int rd = op & 7;
        uint addr = R[op >> 3 & 7] + R[op >> 6 & 7];
        switch (op >> 9 & 7)
        {
            case 0: Write32(addr, R[rd], false); _nextSeq = false; break;
            case 1: Write16(addr, R[rd], false); _nextSeq = false; break;
            case 2: Write8(addr, R[rd], false); _nextSeq = false; break;
            case 3: R[rd] = (uint)(sbyte)Read8(addr, false); Idle(); break;
            case 4: R[rd] = LoadWordRotated(addr, false); Idle(); break;
            case 5:
            {
                uint v = Read16(addr, false);
                if ((addr & 1) != 0) v = v >> 8 | v << 24;
                R[rd] = v;
                Idle();
                break;
            }
            case 6: R[rd] = Read8(addr, false); Idle(); break;
            default:
            {
                uint h = Read16(addr, false);
                R[rd] = (addr & 1) != 0 ? (uint)(sbyte)(h >> 8) : (uint)(short)h;
                Idle();
                break;
            }
        }
    }

    void ThumbLoadStoreImm(ushort op)
    {
        int rd = op & 7;
        uint off = (uint)(op >> 6 & 0x1F);
        bool isByte = (op & 0x1000) != 0;
        uint addr = R[op >> 3 & 7] + (isByte ? off : off << 2);
        if ((op & 0x800) != 0)
        {
            R[rd] = isByte ? Read8(addr, false) : LoadWordRotated(addr, false);
            Idle();
        }
        else
        {
            if (isByte) Write8(addr, R[rd], false); else Write32(addr, R[rd], false);
            _nextSeq = false;
        }
    }

    void ThumbHalfImm(ushort op)
    {
        int rd = op & 7;
        uint addr = R[op >> 3 & 7] + (uint)((op >> 6 & 0x1F) << 1);
        if ((op & 0x800) != 0)
        {
            uint v = Read16(addr, false);
            if ((addr & 1) != 0) v = v >> 8 | v << 24;
            R[rd] = v;
            Idle();
        }
        else
        {
            Write16(addr, R[rd], false);
            _nextSeq = false;
        }
    }

    void ThumbSpRelative(ushort op)
    {
        int rd = op >> 8 & 7;
        uint addr = R[13] + (uint)((op & 0xFF) << 2);
        if ((op & 0x800) != 0) { R[rd] = LoadWordRotated(addr, false); Idle(); }
        else { Write32(addr, R[rd], false); _nextSeq = false; }
    }

    void ThumbAddress(ushort op)
    {
        uint imm = (uint)((op & 0xFF) << 2);
        R[op >> 8 & 7] = (op & 0x800) != 0 ? R[13] + imm : (R[15] & ~2u) + imm;
    }

    void ThumbAddSp(ushort op)
    {
        uint imm = (uint)((op & 0x7F) << 2);
        R[13] = (op & 0x80) != 0 ? R[13] - imm : R[13] + imm;
    }

    void ThumbPushPop(ushort op)
    {
        uint list = (uint)(op & 0xFF);
        bool extra = (op & 0x100) != 0;
        bool seq = false;
        if ((op & 0x800) != 0)
        {
            // POP {list, PC}
            uint addr = R[13];
            if (list == 0 && !extra)
            {
                // empty list: R15 is loaded and SP moves by 64 (as LDM)
                uint v = Read32(addr, false);
                R[13] = addr + 0x40;
                Jump(v);
                R[15] |= v & 1; // R15 keeps bit 0 of the loaded value
                return;
            }
            for (int r = 0; r < 8; r++)
            {
                if ((list & (1u << r)) == 0) continue;
                R[r] = Read32(addr, seq);
                seq = true;
                addr += 4;
            }
            uint pc = 0;
            if (extra) { pc = Read32(addr, seq); addr += 4; }
            R[13] = addr;
            Idle();
            if (extra) Jump(pc);
        }
        else
        {
            // PUSH {list, LR}
            int count = System.Numerics.BitOperations.PopCount(list) + (extra ? 1 : 0);
            if (count == 0)
            {
                uint a = R[13] - 0x40;
                Write32(a, R[15] + 2, false);
                R[13] = a;
                _nextSeq = false;
                return;
            }
            uint addr = R[13] - (uint)(count * 4);
            R[13] = addr;
            for (int r = 0; r < 8; r++)
            {
                if ((list & (1u << r)) == 0) continue;
                Write32(addr, R[r], seq);
                seq = true;
                addr += 4;
            }
            if (extra) Write32(addr, R[14], seq);
            _nextSeq = false;
        }
    }

    void ThumbMultiple(ushort op)
    {
        int rb = op >> 8 & 7;
        uint list = (uint)(op & 0xFF);
        uint addr = R[rb];
        bool seq = false;
        if (list == 0)
        {
            // empty list: R15 is transferred and the base moves by 64
            if ((op & 0x800) != 0)
            {
                uint v = Read32(addr, false);
                R[rb] = addr + 0x40;
                Jump(v);
                R[15] |= v & 1; // R15 keeps bit 0 of the loaded value
            }
            else
            {
                Write32(addr, R[15] + 2, false);
                R[rb] = addr + 0x40;
                _nextSeq = false;
            }
            return;
        }
        uint final = addr + (uint)(System.Numerics.BitOperations.PopCount(list) * 4);
        if ((op & 0x800) != 0)
        {
            R[rb] = final;
            for (int r = 0; r < 8; r++)
            {
                if ((list & (1u << r)) == 0) continue;
                R[r] = Read32(addr, seq);
                seq = true;
                addr += 4;
            }
            Idle();
        }
        else
        {
            bool first = true;
            for (int r = 0; r < 8; r++)
            {
                if ((list & (1u << r)) == 0) continue;
                Write32(addr, R[r], seq);
                if (first) R[rb] = final;
                first = false;
                seq = true;
                addr += 4;
            }
            _nextSeq = false;
        }
    }

    void ThumbCondBranch(ushort op)
    {
        uint cond = (uint)(op >> 8 & 0xF);
        if (cond == 0xF) { SoftwareInterrupt(); return; }
        // condition 1110 ("always") branches like the others
        if (cond != 0xE && !CondPassed(cond)) return;
        int off = (sbyte)(op & 0xFF) << 1;
        Jump((uint)(R[15] + off));
    }
}
