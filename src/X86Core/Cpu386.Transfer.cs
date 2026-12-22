using NesCore;

namespace X86Core;

/// <summary>Where an interrupt comes from: what it checks and pushes.</summary>
enum IntKind
{
    /// <summary>INTR or NMI: no gate privilege check, EXT set in error codes.</summary>
    External,
    /// <summary>A processor exception: no gate privilege check, EXT set.</summary>
    Exception,
    /// <summary>INT n: the gate's DPL must allow the caller.</summary>
    Soft,
    /// <summary>INT 3, INTO, ICEBP: checked like INT n.</summary>
    Int3,
}

/// <summary>The instruction that switches tasks.</summary>
enum TaskVia
{
    Jmp,
    Call,
    Iret,
    Int,
}

// Far JMP / CALL / RET, IRET, interrupts and exceptions, call / interrupt / trap / task gates and task switches.
public sealed partial class Cpu386
{
    /// <summary>A stack that is not loaded yet (the target of a privilege change): pushes go to it through supervisor writes.</summary>
    struct NewStack
    {
        public uint Base, Lo, Hi, Esp;
        public bool Big;
        public uint Error;
    }

    static NewStack StackOf(ulong d, uint esp, uint sel)
    {
        var s = new NewStack { Base = DescBase(d), Big = (d & (1UL << 54)) != 0, Esp = esp, Error = sel & 0xFFFC };
        uint limit = DescLimit(d);
        if ((DescType(d) & 4) != 0)
        {
            s.Lo = limit + 1;
            s.Hi = s.Big ? 0xFFFFFFFF : 0xFFFF;
        }
        else
        {
            s.Lo = 0;
            s.Hi = limit;
        }
        if (!s.Big) s.Esp &= 0xFFFF;
        return s;
    }

    void NewPush(ref NewStack s, bool dword, uint v)
    {
        uint size = dword ? 4u : 2u;
        uint esp = s.Esp - size;
        if (!s.Big) esp &= 0xFFFF;
        if (esp < s.Lo || esp > s.Hi || s.Hi - esp < size - 1) throw Exc(12, s.Error);
        if (dword) SysWrite32(s.Base + esp, v); else SysWrite16(s.Base + esp, (ushort)v);
        s.Esp = esp;
    }

    /// <summary>A software interrupt instruction: the return address is the next instruction, and there is no single-step trap
    /// after it.</summary>
    void SoftInt(int vector, IntKind kind)
    {
        _noTrap = true;
        Interrupt(vector, kind, false, 0);
    }

    void Interrupt(int vector, IntKind kind, bool hasError, uint error)
    {
        Halted = false;
        _addM = true;
        if (!Protected)
        {
            uint addr = (uint)vector * 4;
            if (addr + 3 > IdtLimit) throw Gp((uint)vector * 8 + 2);
            uint ip = SysRead16(IdtBase + addr), cs = SysRead16(IdtBase + addr + 2);
            Push16(Eflags);
            Push16(Sel[CS]);
            Push16(Eip);
            Eflags &= ~(IF | TF | RF);
            LoadSegReal(CS, (ushort)cs);
            Eip = ip;
            return;
        }
        uint ext = kind is IntKind.External or IntKind.Exception ? 1u : 0;
        uint gateErr = (uint)vector * 8 + 2 + ext;
        if ((uint)vector * 8 + 7 > IdtLimit) throw Gp(gateErr);
        ulong g = ReadDesc(IdtBase + (uint)vector * 8);
        int type = DescType(g);
        if (type is not (5 or 6 or 7 or 0xE or 0xF)) throw Gp(gateErr);
        if (kind is IntKind.Soft or IntKind.Int3 && DescDpl(g) < Cpl) throw Gp(gateErr);
        if (!DescPresent(g)) throw Exc(11, gateErr);
        if (type == 5)
        {
            ushort tss = (ushort)(g >> 16);
            TaskGate(tss, TaskVia.Int, ext, hasError, error);
            return;
        }
        bool gate32 = (type & 8) != 0;
        bool trapGate = (type & 1) != 0;
        ushort sel = (ushort)(g >> 16);
        uint off = (uint)(g & 0xFFFF) | (gate32 ? (uint)(g >> 32) & 0xFFFF0000 : 0);
        if ((sel & 0xFFFC) == 0) throw Gp(ext);
        uint caddr = DescAddr(sel);
        ulong cd = ReadDesc(caddr);
        int ctype = DescType(cd);
        int dpl = DescDpl(cd);
        if ((ctype & 0x18) != 0x18 || dpl > Cpl) throw Gp(((uint)sel & 0xFFFC) + ext);
        if (!DescPresent(cd)) throw Exc(11, ((uint)sel & 0xFFFC) + ext);
        bool conforming = (ctype & 4) != 0;
        uint oldFlags = Eflags;
        if (off > DescLimit(cd)) throw Gp(0);
        if (V86)
        {
            if (conforming || dpl != 0) throw Gp((uint)sel & 0xFFFC);
            var st = InnerStack(0);
            NewPush(ref st, gate32, Sel[GS]);
            NewPush(ref st, gate32, Sel[FS]);
            NewPush(ref st, gate32, Sel[DS]);
            NewPush(ref st, gate32, Sel[ES]);
            NewPush(ref st, gate32, Sel[SS]);
            NewPush(ref st, gate32, Regs[ESP]);
            NewPush(ref st, gate32, oldFlags);
            NewPush(ref st, gate32, Sel[CS]);
            NewPush(ref st, gate32, Eip);
            if (hasError) NewPush(ref st, gate32, error);
            Eflags &= ~(VM | TF | NT | RF);
            if (!trapGate) Eflags &= ~IF;
            CommitStack(ref st, 0);
            for (int s = 0; s < 6; s++) if (s is ES or DS or FS or GS) LoadNull(s, 0);
            SetAccessed(caddr, cd);
            LoadCs(sel, cd, 0);
            UpdateAllSegs();
            Eip = off;
            Cycles += 119;
            return;
        }
        if (!conforming && dpl < Cpl)
        {
            var st = InnerStack(dpl);
            NewPush(ref st, gate32, Sel[SS]);
            NewPush(ref st, gate32, Regs[ESP]);
            NewPush(ref st, gate32, oldFlags);
            NewPush(ref st, gate32, Sel[CS]);
            NewPush(ref st, gate32, Eip);
            if (hasError) NewPush(ref st, gate32, error);
            CommitStack(ref st, dpl);
            SetAccessed(caddr, cd);
            LoadCs(sel, cd, dpl);
            Cycles += 99;
        }
        else
        {
            if (gate32)
            {
                Push32(oldFlags); Push32(Sel[CS]); Push32(Eip);
                if (hasError) Push32(error);
            }
            else
            {
                Push16(oldFlags); Push16(Sel[CS]); Push16(Eip);
                if (hasError) Push16(error);
            }
            SetAccessed(caddr, cd);
            LoadCs(sel, cd, Cpl);
            Cycles += 59;
        }
        Eflags &= ~(TF | NT | RF | VM);
        if (!trapGate) Eflags &= ~IF;
        Eip = off;
    }

    /// <summary>The stack of privilege level <paramref name="level"/> from the current TSS, checked (#TS).</summary>
    NewStack InnerStack(int level)
    {
        uint esp, ss;
        uint trErr = (uint)TrSel & 0xFFFC;
        if ((TrType & 8) != 0)
        {
            uint at = 4 + 8 * (uint)level;
            if (at + 5 > TrLimit) throw Exc(10, trErr);
            esp = SysRead32(TrBase + at);
            ss = SysRead16(TrBase + at + 4);
        }
        else
        {
            uint at = 2 + 4 * (uint)level;
            if (at + 3 > TrLimit) throw Exc(10, trErr);
            esp = SysRead16(TrBase + at);
            ss = SysRead16(TrBase + at + 2);
        }
        uint err = ss & 0xFFFC;
        if (err == 0) throw Exc(10, 0);
        uint addr = DescAddr((ushort)ss, 10);
        ulong d = ReadDesc(addr);
        if ((ss & 3) != level || DescDpl(d) != level || (DescType(d) & 0x1A) != 0x12) throw Exc(10, err);
        if (!DescPresent(d)) throw Exc(12, err);
        var st = StackOf(d, esp, ss);
        _pendingSs = (ushort)ss;
        _pendingSsDesc = d;
        _pendingSsAddr = addr;
        return st;
    }

    [NonState] ushort _pendingSs;
    [NonState] ulong _pendingSsDesc;
    [NonState] uint _pendingSsAddr;

    /// <summary>Loads the stack <see cref="InnerStack"/> checked (SS from the TSS) with the pushes made to it.</summary>
    void CommitStack(ref NewStack st, int level)
    {
        SetAccessed(_pendingSsAddr, _pendingSsDesc);
        LoadSegDesc(SS, (ushort)((_pendingSs & 0xFFFC) | level), _pendingSsDesc);
        if (st.Big) Regs[ESP] = st.Esp; else SetR16(ESP, st.Esp);
    }

    // ------------------------------------------------------------- far JMP / CALL

    void FarJump(ushort sel, uint off)
    {
        _addM = true;
        if (!_o32) off &= 0xFFFF;
        if (!Protected || V86)
        {
            if (off > SegLimit[CS] && !V86 || V86 && off > 0xFFFF) throw Gp(0);
            LoadSegReal(CS, sel);
            Eip = off;
            Cycles += 12;
            return;
        }
        uint err = (uint)sel & 0xFFFC;
        if (err == 0) throw Gp(0);
        uint addr = DescAddr(sel);
        ulong d = ReadDesc(addr);
        int type = DescType(d);
        if ((type & 0x18) == 0x18)
        {
            CheckDirectCode(sel, d);
            if (off > DescLimit(d)) throw Gp(0);
            SetAccessed(addr, d);
            LoadCs(sel, d, Cpl);
            Eip = off;
            Cycles += 27;
            return;
        }
        switch (type)
        {
            case 4:
            case 0xC:
            {
                if (DescDpl(d) < Cpl || DescDpl(d) < (sel & 3)) throw Gp(err);
                if (!DescPresent(d)) throw Exc(11, err);
                ushort tsel = (ushort)(d >> 16);
                uint toff = (uint)(d & 0xFFFF) | (type == 0xC ? (uint)(d >> 32) & 0xFFFF0000 : 0);
                if ((tsel & 0xFFFC) == 0) throw Gp(0);
                uint taddr = DescAddr(tsel);
                ulong td = ReadDesc(taddr);
                int ttype = DescType(td);
                uint terr = (uint)tsel & 0xFFFC;
                if ((ttype & 0x18) != 0x18) throw Gp(terr);
                bool conf = (ttype & 4) != 0;
                if (conf ? DescDpl(td) > Cpl : DescDpl(td) != Cpl) throw Gp(terr);
                if (!DescPresent(td)) throw Exc(11, terr);
                if (toff > DescLimit(td)) throw Gp(0);
                SetAccessed(taddr, td);
                LoadCs(tsel, td, Cpl);
                Eip = toff;
                Cycles += 45;
                return;
            }
            case 5:
                if (DescDpl(d) < Math.Max(Cpl, sel & 3)) throw Gp(err);
                if (!DescPresent(d)) throw Exc(11, err);
                TaskGate((ushort)(d >> 16), TaskVia.Jmp, 0, false, 0);
                return;
            case 1:
            case 9:
                if (DescDpl(d) < Math.Max(Cpl, sel & 3)) throw Gp(err);
                if (!DescPresent(d)) throw Exc(11, err);
                TaskSwitch(sel, addr, d, TaskVia.Jmp, false, 0);
                return;
            default:
                throw Gp(err);
        }
    }

    /// <summary>The checks of a far JMP / CALL straight to a code segment.</summary>
    void CheckDirectCode(ushort sel, ulong d)
    {
        uint err = (uint)sel & 0xFFFC;
        bool conforming = (DescType(d) & 4) != 0;
        if (conforming ? DescDpl(d) > Cpl : (sel & 3) > Cpl || DescDpl(d) != Cpl) throw Gp(err);
        if (!DescPresent(d)) throw Exc(11, err);
    }

    void FarCall(ushort sel, uint off)
    {
        _addM = true;
        if (!_o32) off &= 0xFFFF;
        if (!Protected || V86)
        {
            if (off > SegLimit[CS] && !V86 || V86 && off > 0xFFFF) throw Gp(0);
            PushV(Sel[CS]);
            PushV(Eip);
            LoadSegReal(CS, sel);
            Eip = off;
            Cycles += 17;
            return;
        }
        uint err = (uint)sel & 0xFFFC;
        if (err == 0) throw Gp(0);
        uint addr = DescAddr(sel);
        ulong d = ReadDesc(addr);
        int type = DescType(d);
        if ((type & 0x18) == 0x18)
        {
            CheckDirectCode(sel, d);
            if (off > DescLimit(d)) throw Gp(0);
            PushV(Sel[CS]);
            PushV(Eip);
            SetAccessed(addr, d);
            LoadCs(sel, d, Cpl);
            Eip = off;
            Cycles += 34;
            return;
        }
        switch (type)
        {
            case 4:
            case 0xC:
                CallGate(sel, d);
                return;
            case 5:
                if (DescDpl(d) < Math.Max(Cpl, sel & 3)) throw Gp(err);
                if (!DescPresent(d)) throw Exc(11, err);
                TaskGate((ushort)(d >> 16), TaskVia.Call, 0, false, 0);
                return;
            case 1:
            case 9:
                if (DescDpl(d) < Math.Max(Cpl, sel & 3)) throw Gp(err);
                if (!DescPresent(d)) throw Exc(11, err);
                TaskSwitch(sel, addr, d, TaskVia.Call, false, 0);
                return;
            default:
                throw Gp(err);
        }
    }

    void CallGate(ushort sel, ulong g)
    {
        uint err = (uint)sel & 0xFFFC;
        if (DescDpl(g) < Cpl || DescDpl(g) < (sel & 3)) throw Gp(err);
        if (!DescPresent(g)) throw Exc(11, err);
        bool gate32 = DescType(g) == 0xC;
        ushort tsel = (ushort)(g >> 16);
        uint toff = (uint)(g & 0xFFFF) | (gate32 ? (uint)(g >> 32) & 0xFFFF0000 : 0);
        int paramCount = (int)(g >> 32) & 31;
        uint terr = (uint)tsel & 0xFFFC;
        if (terr == 0) throw Gp(0);
        uint taddr = DescAddr(tsel);
        ulong td = ReadDesc(taddr);
        int ttype = DescType(td);
        int dpl = DescDpl(td);
        if ((ttype & 0x18) != 0x18 || dpl > Cpl) throw Gp(terr);
        if (!DescPresent(td)) throw Exc(11, terr);
        if (toff > DescLimit(td)) throw Gp(0);
        bool conforming = (ttype & 4) != 0;
        if (!conforming && dpl < Cpl)
        {
            var st = InnerStack(dpl);
            uint oldSs = Sel[SS], oldEsp = Regs[ESP];
            NewPush(ref st, gate32, oldSs);
            NewPush(ref st, gate32, oldEsp);
            uint step = gate32 ? 4u : 2u;
            for (int i = paramCount - 1; i >= 0; i--)
                NewPush(ref st, gate32, PeekSz((uint)i * step, gate32));
            NewPush(ref st, gate32, Sel[CS]);
            NewPush(ref st, gate32, Eip);
            CommitStack(ref st, dpl);
            SetAccessed(taddr, td);
            LoadCs(tsel, td, dpl);
            Eip = toff;
            Cycles += 86 + 4 * paramCount;
            return;
        }
        if (gate32) { Push32(Sel[CS]); Push32(Eip); }
        else { Push16(Sel[CS]); Push16(Eip); }
        SetAccessed(taddr, td);
        LoadCs(tsel, td, Cpl);
        Eip = toff;
        Cycles += 52;
    }

    // ------------------------------------------------------------- far RET, IRET

    void FarReturn(uint popBytes)
    {
        _addM = true;
        uint size = _o32 ? 4u : 2u;
        if (!Protected || V86)
        {
            uint ip = PeekSz(0, _o32), cs = PeekSz(size, _o32) & 0xFFFF;
            if (ip > (V86 ? 0xFFFF : SegLimit[CS])) throw Gp(0);
            SetSp(Sp + 2 * size + popBytes);
            LoadSegReal(CS, (ushort)cs);
            Eip = ip;
            Cycles += 18;
            return;
        }
        uint off = PeekSz(0, _o32);
        ushort sel = (ushort)PeekSz(size, _o32);
        ulong d = CheckReturnCs(sel);
        int rpl = sel & 3;
        if (off > DescLimit(d)) throw Gp(0);
        if (rpl == Cpl)
        {
            SetSp(Sp + 2 * size + popBytes);
            LoadCs(sel, d, Cpl);
            Eip = off;
            Cycles += 32;
            return;
        }
        uint newEsp = PeekSz(2 * size + popBytes, _o32);
        ushort ss = (ushort)PeekSz(3 * size + popBytes, _o32);
        ulong sd = CheckReturnSs(ss, rpl, out uint ssAddr);
        LoadCs(sel, d, rpl);
        SetAccessed(ssAddr, sd);
        LoadSegDesc(SS, ss, sd);
        SetSp(newEsp + popBytes);
        Eip = off;
        ValidateDataSegs();
        Cycles += 68;
    }

    /// <summary>The checks of the CS a far RET or IRET returns to; its descriptor.</summary>
    ulong CheckReturnCs(ushort sel)
    {
        uint err = (uint)sel & 0xFFFC;
        if (err == 0) throw Gp(0);
        uint addr = DescAddr(sel);
        ulong d = ReadDesc(addr);
        int type = DescType(d);
        int rpl = sel & 3;
        if ((type & 0x18) != 0x18 || rpl < Cpl) throw Gp(err);
        bool conforming = (type & 4) != 0;
        if (conforming ? DescDpl(d) > rpl : DescDpl(d) != rpl) throw Gp(err);
        if (!DescPresent(d)) throw Exc(11, err);
        SetAccessed(addr, d);
        return d;
    }

    ulong CheckReturnSs(ushort ss, int rpl, out uint addr)
    {
        uint err = (uint)ss & 0xFFFC;
        if (err == 0) throw Gp(0);
        addr = DescAddr(ss);
        ulong d = ReadDesc(addr);
        if ((ss & 3) != rpl || DescDpl(d) != rpl || (DescType(d) & 0x1A) != 0x12) throw Gp(err);
        if (!DescPresent(d)) throw Exc(12, err);
        return d;
    }

    void Iret()
    {
        _addM = true;
        _inNmi = false;
        uint size = _o32 ? 4u : 2u;
        if (!Protected || V86)
        {
            if (V86 && Iopl < 3) throw Gp(0);
            uint ip = PeekSz(0, _o32), cs = PeekSz(size, _o32) & 0xFFFF, fl = PeekSz(2 * size, _o32);
            if (ip > (V86 ? 0xFFFF : SegLimit[CS])) throw Gp(0);
            SetSp(Sp + 3 * size);
            LoadSegReal(CS, (ushort)cs);
            Eip = ip;
            uint keep = VM | RF | (_o32 ? 0 : 0xFFFF0000);
            if (V86) keep |= IoplMask;
            Eflags = ((fl & ~keep) | (Eflags & keep)) & FlagsMask | 2;
            Cycles += 22;
            return;
        }
        if ((Eflags & NT) != 0)
        {
            ushort back = SysRead16(TrBase);
            uint err = (uint)back & 0xFFFC;
            if ((back & 4) != 0) throw Exc(10, err);
            uint baddr = DescAddr(back, 10);
            ulong bd = ReadDesc(baddr);
            if (DescType(bd) is not (3 or 0xB)) throw Exc(10, err);
            if (!DescPresent(bd)) throw Exc(11, err);
            TaskSwitch(back, baddr, bd, TaskVia.Iret, false, 0);
            return;
        }
        uint off = PeekSz(0, _o32);
        ushort sel = (ushort)PeekSz(size, _o32);
        uint flags = PeekSz(2 * size, _o32);
        if (_o32 && (flags & VM) != 0 && Cpl == 0)
        {
            IretToV86(off, sel, flags);
            return;
        }
        ulong d = CheckReturnCs(sel);
        int rpl = sel & 3;
        if (off > DescLimit(d)) throw Gp(0);
        int oldCpl = Cpl;
        if (rpl == Cpl)
        {
            SetSp(Sp + 3 * size);
            LoadCs(sel, d, Cpl);
            Cycles += 38;
        }
        else
        {
            uint newEsp = PeekSz(3 * size, _o32);
            ushort ss = (ushort)PeekSz(4 * size, _o32);
            ulong sd = CheckReturnSs(ss, rpl, out uint ssAddr);
            LoadCs(sel, d, rpl);
            SetAccessed(ssAddr, sd);
            LoadSegDesc(SS, ss, sd);
            SetSp(newEsp);
            ValidateDataSegs();
            Cycles += 82;
        }
        Eip = off;
        uint keepBits = VM | (_o32 ? 0 : 0xFFFF0000);
        if (oldCpl > 0) keepBits |= IoplMask;
        if (oldCpl > Iopl) keepBits |= IF;
        Eflags = ((flags & ~keepBits) | (Eflags & keepBits)) & FlagsMask | 2;
    }

    void IretToV86(uint off, ushort cs, uint flags)
    {
        uint esp = PeekSz(12, true);
        uint ss = PeekSz(16, true), es = PeekSz(20, true), ds = PeekSz(24, true), fs = PeekSz(28, true), gs = PeekSz(32, true);
        Eflags = (flags & FlagsMask) | 2;
        Cpl = 3;
        LoadSegReal(CS, cs);
        LoadSegReal(SS, (ushort)ss);
        LoadSegReal(ES, (ushort)es);
        LoadSegReal(DS, (ushort)ds);
        LoadSegReal(FS, (ushort)fs);
        LoadSegReal(GS, (ushort)gs);
        UpdateAllSegs();
        Regs[ESP] = esp;
        Eip = off & 0xFFFF;
        Cycles += 60;
    }

    // ------------------------------------------------------------- tasks

    void TaskGate(ushort tss, TaskVia via, uint ext, bool hasError, uint error)
    {
        uint err = (uint)tss & 0xFFFC;
        if ((tss & 4) != 0) throw Gp(err + ext);
        uint addr = DescAddr(tss);
        ulong d = ReadDesc(addr);
        if (DescType(d) is not (1 or 9)) throw Gp(err + ext);
        if (!DescPresent(d)) throw Exc(11, err + ext);
        TaskSwitch(tss, addr, d, via, hasError, error);
    }

    /// <summary>Switches to the task of TSS <paramref name="sel"/>: saves the registers into the current TSS, loads the new one
    /// (CR3, LDT, segments checked in the new task), maintains the busy bits, back link and NT, sets CR0.TS.</summary>
    void TaskSwitch(ushort sel, uint descAddr, ulong d, TaskVia via, bool hasError, uint error)
    {
        uint err = (uint)sel & 0xFFFC;
        bool new32 = (DescType(d) & 8) != 0;
        uint newBase = DescBase(d), newLimit = DescLimit(d);
        if (newLimit < (new32 ? 0x67u : 0x2Bu)) throw Exc(10, err);
        // save the outgoing task
        uint oldFlags = Eflags;
        if (via == TaskVia.Iret) oldFlags &= ~NT;
        if ((TrType & 8) != 0)
        {
            SysWrite32(TrBase + 0x20, Eip);
            SysWrite32(TrBase + 0x24, oldFlags);
            for (int r = 0; r < 8; r++) SysWrite32(TrBase + 0x28 + 4 * (uint)r, Regs[r]);
            for (int s = 0; s < 6; s++) SysWrite16(TrBase + 0x48 + 4 * (uint)s, Sel[s]);
        }
        else
        {
            SysWrite16(TrBase + 0x0E, (ushort)Eip);
            SysWrite16(TrBase + 0x10, (ushort)oldFlags);
            for (int r = 0; r < 8; r++) SysWrite16(TrBase + 0x12 + 2 * (uint)r, (ushort)Regs[r]);
            for (int s = 0; s < 4; s++) SysWrite16(TrBase + 0x22 + 2 * (uint)s, Sel[s]);
        }
        if (via is TaskVia.Jmp or TaskVia.Iret)
        {
            uint oldAddr = GdtBase + ((uint)TrSel & 0xFFF8);
            SysWrite8(oldAddr + 5, (byte)(SysRead8(oldAddr + 5) & ~2));
        }
        if (via is TaskVia.Call or TaskVia.Int) SysWrite16(newBase, TrSel);
        if (via != TaskVia.Iret) SysWrite8(descAddr + 5, (byte)(SysRead8(descAddr + 5) | 2));
        // read the incoming task
        uint eip, flags, ldt;
        var regs = _taskRegs;
        var sels = _taskSels;
        uint cr3 = Cr3;
        if (new32)
        {
            cr3 = SysRead32(newBase + 0x1C);
            eip = SysRead32(newBase + 0x20);
            flags = SysRead32(newBase + 0x24);
            for (int r = 0; r < 8; r++) regs[r] = SysRead32(newBase + 0x28 + 4 * (uint)r);
            for (int s = 0; s < 6; s++) sels[s] = SysRead16(newBase + 0x48 + 4 * (uint)s);
            ldt = SysRead16(newBase + 0x60);
        }
        else
        {
            eip = SysRead16(newBase + 0x0E);
            flags = SysRead16(newBase + 0x10) | (Eflags & 0xFFFF0000 & ~VM);
            for (int r = 0; r < 8; r++) regs[r] = SysRead16(newBase + 0x12 + 2 * (uint)r) | (Regs[r] & 0xFFFF0000);
            for (int s = 0; s < 4; s++) sels[s] = SysRead16(newBase + 0x22 + 2 * (uint)s);
            sels[FS] = sels[GS] = 0;
            ldt = SysRead16(newBase + 0x2A);
        }
        if (via is TaskVia.Call or TaskVia.Int) flags |= NT;
        // commit: from here on faults belong to the new task
        TrSel = sel;
        TrBase = newBase;
        TrLimit = newLimit;
        TrType = (uint)DescType(d) | 2;
        Cr0 |= CrTS;
        if (new32 && _paging) { Cr3 = cr3; FlushTlb(); }
        else if (new32) Cr3 = cr3;
        Array.Copy(regs, Regs, 8);
        Eflags = (flags & FlagsMask) | 2;
        Eip = eip;
        _startEip = Eip; _startEsp = Regs[ESP]; _startFlags = Eflags;
        // LDT, then the segments, checked as the new task loads them
        LdtSel = (ushort)ldt;
        if ((ldt & 0xFFFC) != 0)
        {
            if ((ldt & 4) != 0) throw Exc(10, ldt & 0xFFFC);
            uint la = DescAddr((ushort)ldt, 10);
            ulong ld = ReadDesc(la);
            if (DescType(ld) != 2) throw Exc(10, ldt & 0xFFFC);
            if (!DescPresent(ld)) throw Exc(10, ldt & 0xFFFC);
            LdtBase = DescBase(ld);
            LdtLimit = DescLimit(ld);
        }
        else
        {
            LdtBase = 0; LdtLimit = 0;
        }
        if (V86)
        {
            Cpl = 3;
            for (int s = 0; s < 6; s++) LoadSegReal(s, sels[s]);
            UpdateAllSegs();
        }
        else
        {
            int cpl = sels[CS] & 3;
            uint cerr = (uint)sels[CS] & 0xFFFC;
            if (cerr == 0) throw Exc(10, 0);
            uint ca = DescAddr(sels[CS], 10);
            ulong cd = ReadDesc(ca);
            if ((DescType(cd) & 0x18) != 0x18) throw Exc(10, cerr);
            if ((DescType(cd) & 4) == 0 ? DescDpl(cd) != cpl : DescDpl(cd) > cpl) throw Exc(10, cerr);
            if (!DescPresent(cd)) throw Exc(11, cerr);
            LoadCs(sels[CS], cd, cpl);
            UpdateAllSegs();
            ushort ss = sels[SS];
            uint serr = (uint)ss & 0xFFFC;
            if (serr == 0) throw Exc(10, 0);
            uint sa = DescAddr(ss, 10);
            ulong sd = ReadDesc(sa);
            if ((ss & 3) != cpl || DescDpl(sd) != cpl || (DescType(sd) & 0x1A) != 0x12) throw Exc(10, serr);
            if (!DescPresent(sd)) throw Exc(12, serr);
            SetAccessed(sa, sd);
            LoadSegDesc(SS, ss, sd);
            foreach (int s in DataSegs)
            {
                ushort ds = sels[s];
                if ((ds & 0xFFFC) == 0) { LoadNull(s, ds); continue; }
                uint da = DescAddr(ds, 10);
                ulong dd = ReadDesc(da);
                int t = DescType(dd);
                if ((t & 0x10) == 0 || (t & 0x0A) == 0x08) throw Exc(10, (uint)ds & 0xFFFC);
                if ((t & 0x0C) != 0x0C && Math.Max(cpl, ds & 3) > DescDpl(dd)) throw Exc(10, (uint)ds & 0xFFFC);
                if (!DescPresent(dd)) throw Exc(11, (uint)ds & 0xFFFC);
                SetAccessed(da, dd);
                LoadSegDesc(s, ds, dd);
            }
        }
        if (hasError)
        {
            if (new32) Push32(error); else Push16(error);
        }
        if (Eip > SegLimit[CS]) throw Gp(0);
        _addM = true;
        Cycles += 300;
    }

    [NonState] readonly uint[] _taskRegs = new uint[8];
    [NonState] readonly ushort[] _taskSels = new ushort[6];
}
