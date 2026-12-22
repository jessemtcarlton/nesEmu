namespace X86Core;

// String instructions and the REP prefixes. A repeated instruction runs at most 256 iterations per Step and stops early for a
// pending interrupt, leaving EIP on the instruction so that it continues (as the 386 does between iterations).
public sealed partial class Cpu386
{
    const int RepSlice = 256;

    uint Si => _a32 ? Regs[ESI] : Regs[ESI] & 0xFFFF;
    uint Di => _a32 ? Regs[EDI] : Regs[EDI] & 0xFFFF;
    uint Count => _a32 ? Regs[ECX] : Regs[ECX] & 0xFFFF;

    void SetCount(uint c)
    {
        if (_a32) Regs[ECX] = c; else SetR16(ECX, c);
    }

    void Advance(int r, int sz)
    {
        uint d = (Eflags & DF) != 0 ? (uint)-(sz / 8) : (uint)(sz / 8);
        if (_a32) Regs[r] += d; else SetR16(r, Regs[r] + d);
    }

    bool InterruptWaiting => NmiPending || Intr && (Eflags & IF) != 0;

    /// <summary>After one iteration of a repeated instruction: counts down; true when it should continue in this Step, false
    /// when it is done or yields (EIP back on the instruction).</summary>
    bool RepNext(ref int n)
    {
        uint c = Count - 1;
        SetCount(c);
        // a fault in a later iteration keeps the flags of the iterations done (the registers already keep their progress)
        _startFlags = Eflags;
        if ((_a32 ? c : c & 0xFFFF) == 0) return false;
        if (++n >= RepSlice || InterruptWaiting)
        {
            Eip = _startEip;
            return false;
        }
        return true;
    }

    void Movs(int sz)
    {
        if (_rep == 0)
        {
            WriteSz(ES, Di, sz, ReadSz(DataSeg, Si, sz));
            Advance(ESI, sz); Advance(EDI, sz);
            Cycles += 7;
            return;
        }
        Cycles += 7;
        int n = 0;
        while (Count != 0)
        {
            WriteSz(ES, Di, sz, ReadSz(DataSeg, Si, sz));
            Advance(ESI, sz); Advance(EDI, sz);
            Cycles += 4;
            if (!RepNext(ref n)) break;
        }
    }

    void Stos(int sz)
    {
        if (_rep == 0)
        {
            WriteSz(ES, Di, sz, Regs[EAX]);
            Advance(EDI, sz);
            Cycles += 4;
            return;
        }
        Cycles += 5;
        int n = 0;
        while (Count != 0)
        {
            WriteSz(ES, Di, sz, Regs[EAX]);
            Advance(EDI, sz);
            Cycles += 5;
            if (!RepNext(ref n)) break;
        }
    }

    void Lods(int sz)
    {
        if (_rep == 0)
        {
            SetReg(EAX, sz, ReadSz(DataSeg, Si, sz));
            Advance(ESI, sz);
            Cycles += 5;
            return;
        }
        Cycles += 5;
        int n = 0;
        while (Count != 0)
        {
            SetReg(EAX, sz, ReadSz(DataSeg, Si, sz));
            Advance(ESI, sz);
            Cycles += 6;
            if (!RepNext(ref n)) break;
        }
    }

    void Cmps(int sz)
    {
        if (_rep == 0)
        {
            uint a = ReadSz(DataSeg, Si, sz), b = ReadSz(ES, Di, sz);
            Alu(7, a, b, sz);
            Advance(ESI, sz); Advance(EDI, sz);
            Cycles += 10;
            return;
        }
        Cycles += 5;
        int n = 0;
        while (Count != 0)
        {
            uint a = ReadSz(DataSeg, Si, sz), b = ReadSz(ES, Di, sz);
            Alu(7, a, b, sz);
            Advance(ESI, sz); Advance(EDI, sz);
            Cycles += 9;
            bool zf = (Eflags & ZF) != 0;
            if (_rep == 3 != zf)
            {
                SetCount(Count - 1);
                break;
            }
            if (!RepNext(ref n)) break;
        }
    }

    void Scas(int sz)
    {
        if (_rep == 0)
        {
            Alu(7, Reg(EAX, sz), ReadSz(ES, Di, sz), sz);
            Advance(EDI, sz);
            Cycles += 7;
            return;
        }
        Cycles += 5;
        int n = 0;
        while (Count != 0)
        {
            Alu(7, Reg(EAX, sz), ReadSz(ES, Di, sz), sz);
            Advance(EDI, sz);
            Cycles += 8;
            bool zf = (Eflags & ZF) != 0;
            if (_rep == 3 != zf)
            {
                SetCount(Count - 1);
                break;
            }
            if (!RepNext(ref n)) break;
        }
    }

    int IoStringClocks(int real, int prot, int outer) => !Protected ? real : V86 || Cpl > Iopl ? outer : prot;

    void Ins(int sz)
    {
        ushort port = (ushort)Regs[EDX];
        if (_rep == 0)
        {
            CheckWrite(ES, Di, (uint)(sz / 8));
            WriteSz(ES, Di, sz, In(port, sz));
            Advance(EDI, sz);
            Cycles += IoStringClocks(15, 9, 29);
            return;
        }
        Cycles += IoStringClocks(13, 7, 27);
        int n = 0;
        while (Count != 0)
        {
            CheckWrite(ES, Di, (uint)(sz / 8));
            WriteSz(ES, Di, sz, In(port, sz));
            Advance(EDI, sz);
            Cycles += 6;
            if (!RepNext(ref n)) break;
        }
    }

    void Outs(int sz)
    {
        ushort port = (ushort)Regs[EDX];
        if (_rep == 0)
        {
            Out(port, sz, ReadSz(DataSeg, Si, sz));
            Advance(ESI, sz);
            Cycles += IoStringClocks(14, 8, 28);
            return;
        }
        Cycles += IoStringClocks(12, 6, 26);
        int n = 0;
        while (Count != 0)
        {
            Out(port, sz, ReadSz(DataSeg, Si, sz));
            Advance(ESI, sz);
            Cycles += 5;
            if (!RepNext(ref n)) break;
        }
    }
}
