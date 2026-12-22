namespace X86Core;

// Prefixes, ModR/M and SIB decoding, register and operand access.
public sealed partial class Cpu386
{
    // ------------------------------------------------------------- registers

    uint R8(int r) => r < 4 ? Regs[r] & 0xFF : (Regs[r - 4] >> 8) & 0xFF;

    void SetR8(int r, uint v)
    {
        if (r < 4) Regs[r] = (Regs[r] & 0xFFFFFF00) | (v & 0xFF);
        else Regs[r - 4] = (Regs[r - 4] & 0xFFFF00FF) | ((v & 0xFF) << 8);
    }

    void SetR16(int r, uint v) => Regs[r] = (Regs[r] & 0xFFFF0000) | (v & 0xFFFF);

    uint Reg(int r, int sz) => sz == 8 ? R8(r) : sz == 16 ? Regs[r] & 0xFFFF : Regs[r];

    void SetReg(int r, int sz, uint v)
    {
        if (sz == 8) SetR8(r, v);
        else if (sz == 16) SetR16(r, v);
        else Regs[r] = v;
    }

    /// <summary>The operand size of the instruction: 16 or 32.</summary>
    int OpSz => _o32 ? 32 : 16;

    // ------------------------------------------------------------- ModR/M

    /// <summary>Reads the ModR/M byte (and SIB and displacement) and, for a memory operand, the offset and segment.</summary>
    void ModRM()
    {
        int m = Fetch8();
        _mod = m >> 6;
        _reg = (m >> 3) & 7;
        _rm = m & 7;
        if (_mod == 3) return;
        int seg = DS;
        uint ea;
        if (!_a32)
        {
            switch (_rm)
            {
                case 0: ea = Regs[EBX] + Regs[ESI]; break;
                case 1: ea = Regs[EBX] + Regs[EDI]; break;
                case 2: ea = Regs[EBP] + Regs[ESI]; seg = SS; break;
                case 3: ea = Regs[EBP] + Regs[EDI]; seg = SS; break;
                case 4: ea = Regs[ESI]; break;
                case 5: ea = Regs[EDI]; break;
                case 6:
                    if (_mod == 0) { ea = Fetch16(); break; }
                    ea = Regs[EBP]; seg = SS; break;
                default: ea = Regs[EBX]; break;
            }
            if (_mod == 1) ea += (uint)(sbyte)Fetch8();
            else if (_mod == 2) ea += Fetch16();
            ea &= 0xFFFF;
        }
        else
        {
            if (_rm == 4)
            {
                int sib = Fetch8();
                int scale = sib >> 6, index = (sib >> 3) & 7, bas = sib & 7;
                if (bas == 5 && _mod == 0) ea = Fetch32();
                else
                {
                    ea = Regs[bas];
                    if (bas is ESP or EBP) seg = SS;
                }
                // index 4 is "no index"; with a scale the 386 scales the base instead (the rows Intel's table leaves blank)
                if (index != 4) ea += Regs[index] << scale;
                else if (scale != 0 && !(bas == 5 && _mod == 0)) ea += Regs[bas] * (uint)((1 << scale) - 1);
            }
            else if (_rm == 5 && _mod == 0)
            {
                ea = Fetch32();
            }
            else
            {
                ea = Regs[_rm];
                if (_rm == EBP) seg = SS;
            }
            if (_mod == 1) ea += (uint)(sbyte)Fetch8();
            else if (_mod == 2) ea += Fetch32();
        }
        _ea = ea;
        _eaSeg = _segOvr >= 0 ? _segOvr : seg;
    }

    /// <summary>The default segment for string sources and moffs operands: DS unless overridden.</summary>
    int DataSeg => _segOvr >= 0 ? _segOvr : DS;

    uint GetRM(int sz)
    {
        if (_mod == 3) return Reg(_rm, sz);
        return ReadSz(_eaSeg, _ea, sz);
    }

    void SetRM(int sz, uint v)
    {
        if (_mod == 3) SetReg(_rm, sz, v);
        else WriteSz(_eaSeg, _ea, sz, v);
    }

    uint GetRM8() => _mod == 3 ? R8(_rm) : Read8(_eaSeg, _ea);
    uint GetRM16() => _mod == 3 ? Regs[_rm] & 0xFFFF : Read16(_eaSeg, _ea);

    /// <summary>A memory operand is required (LEA, LDS, far jumps, descriptor-table loads): a register form is #UD.</summary>
    void NeedMem()
    {
        if (_mod == 3) throw Ud();
    }

    /// <summary>LOCK is only allowed on the read-modify-write instructions with a memory destination.</summary>
    void LockOk()
    {
        if (_lock && _mod == 3) throw Ud();
    }

    /// <summary>Clocks for a register / memory form.</summary>
    void Clk(int reg, int mem) => Cycles += _mod == 3 ? reg : mem;
}
