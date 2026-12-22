namespace M68kCore;

// The instructions. Clock counts are the user's manual's tables: 4 per bus cycle (counted by the bus helpers) plus the
// internal clocks added here. A read-modify-write instruction prefetches the next opcode before it writes, as the chip does.
public sealed partial class M68k
{
    const int AluOr = 0, AluAnd = 1, AluSub = 2, AluAdd = 3, AluEor = 5, AluCmp = 6;

    void Execute(int op)
    {
        int reg = op & 7, mode = EaMode(op), rx = (op >> 9) & 7, sz = (op >> 6) & 3;
        switch (Ops[op])
        {
            case Op.Immediate:
                {
                    int kind = (op >> 9) & 7;
                    uint imm = sz < 2 ? FetchExt() & Mask(sz) : (uint)FetchExt() << 16 | (uint)FetchExt();
                    if (mode == MDn)
                    {
                        uint r = Alu(kind, imm, D[reg] & Mask(sz), sz);
                        if (kind != AluCmp) SetD(reg, r, sz);
                        if (sz == 2) Cycles += kind == AluCmp ? 2 : 4;
                        Prefetch();
                    }
                    else
                    {
                        uint r = Alu(kind, imm, ReadEa(mode, reg, sz), sz);
                        Prefetch();
                        if (kind != AluCmp) WriteAt(_ea, sz, r);
                    }
                    return;
                }
            case Op.OriCcr: CcrImmediate(AluOr); return;
            case Op.AndiCcr: CcrImmediate(AluAnd); return;
            case Op.EoriCcr: CcrImmediate(AluEor); return;
            case Op.OriSr: if (Privileged()) SrImmediate(AluOr); return;
            case Op.AndiSr: if (Privileged()) SrImmediate(AluAnd); return;
            case Op.EoriSr: if (Privileged()) SrImmediate(AluEor); return;
            case Op.BitDynamic: BitOp(sz, D[rx], mode, reg); return;
            case Op.BitStatic: BitOp(sz, FetchExt(), mode, reg); return;
            case Op.Movep: Movep(op, rx, reg); return;
            case Op.Move: Move(op, mode, reg); return;
            case Op.Movea:
                {
                    int size = (op >> 12) == 3 ? 1 : 2;
                    uint v = ReadEa(mode, reg, size);
                    A[rx] = size == 1 ? (uint)(short)v : v;
                    Prefetch();
                    return;
                }
            case Op.Negx:
            case Op.Clr:
            case Op.Neg:
            case Op.Not:
                {
                    uint v = mode == MDn ? D[reg] & Mask(sz) : ReadEa(mode, reg, sz);
                    uint r = Ops[op] switch
                    {
                        Op.Negx => SubX(v, 0, sz),
                        Op.Neg => Sub(v, 0, sz, true),
                        Op.Not => Logic(~v, sz),
                        _ => Logic(0, sz),
                    };
                    if (mode == MDn)
                    {
                        SetD(reg, r, sz);
                        if (sz == 2) Cycles += 2;
                        Prefetch();
                    }
                    else
                    {
                        Prefetch();
                        WriteAt(_ea, sz, r);
                    }
                    return;
                }
            case Op.MoveFromSr:
                if (mode == MDn)
                {
                    SetD(reg, SR, 1);
                    Cycles += 2;
                    Prefetch();
                }
                else
                {
                    ReadEa(mode, reg, 1);
                    Prefetch();
                    WriteW(_ea, SR);
                }
                return;
            case Op.MoveToCcr:
                {
                    uint v = ReadEa(mode, reg, 1);
                    SR = (ushort)((SR & 0xFF00u) | (v & 0x1F));
                    Cycles += 4;
                    Refetch();
                    return;
                }
            case Op.MoveToSr:
                if (Privileged())
                {
                    uint v = ReadEa(mode, reg, 1);
                    SetSR((ushort)v);
                    Cycles += 4;
                    Refetch();
                }
                return;
            case Op.Chk: Chk(rx, mode, reg); return;
            case Op.Lea:
                {
                    uint a = Address(mode, reg, 2);
                    if (mode is MIdx or MPcIdx) Cycles += 2;
                    A[rx] = a;
                    Prefetch();
                    return;
                }
            case Op.Nbcd:
                {
                    uint v = mode == MDn ? D[reg] & 0xFF : ReadEa(mode, reg, 0);
                    uint r = SubBcd(v, 0);
                    if (mode == MDn)
                    {
                        SetD(reg, r, 0);
                        Cycles += 2;
                        Prefetch();
                    }
                    else
                    {
                        Prefetch();
                        WriteB(_ea, r);
                    }
                    return;
                }
            case Op.Pea:
                {
                    uint a = Address(mode, reg, 2);
                    if (mode is MIdx or MPcIdx) Cycles += 2;
                    Prefetch();
                    A[7] -= 4;
                    WriteLDown(A[7], a);
                    return;
                }
            case Op.Swap:
                D[reg] = D[reg] >> 16 | D[reg] << 16;
                SetLogic(D[reg], 2);
                Prefetch();
                return;
            case Op.Ext:
                if (sz == 2)
                {
                    SetD(reg, (uint)(sbyte)D[reg], 1);
                    SetLogic(D[reg], 1);
                }
                else
                {
                    D[reg] = (uint)(short)D[reg];
                    SetLogic(D[reg], 2);
                }
                Prefetch();
                return;
            case Op.MovemToMem: MovemToMem(sz == 3 ? 2 : 1, mode, reg); return;
            case Op.MovemToReg: MovemToReg(sz == 3 ? 2 : 1, mode, reg); return;
            case Op.Tst:
                SetLogic(ReadEa(mode, reg, sz), sz);
                Prefetch();
                return;
            case Op.Tas:
                if (mode == MDn)
                {
                    SetLogic(D[reg], 0);
                    D[reg] |= 0x80;
                    Prefetch();
                }
                else
                {
                    uint v = ReadEa(mode, reg, 0);
                    SetLogic(v, 0);
                    Cycles += 2;
                    if (TasWriteBack) WriteB(_ea, v | 0x80);
                    else Cycles += 4;
                    Prefetch();
                }
                return;
            case Op.Trap:
                Group12(32 + (op & 15), PC + 2, 4);
                return;
            case Op.Link:
                {
                    uint disp = (uint)(short)FetchExt();
                    uint sp = A[7] - 4;
                    A[7] = sp;
                    WriteLDown(sp, A[reg]);
                    A[reg] = sp;
                    A[7] += disp;
                    Prefetch();
                    return;
                }
            case Op.Unlk:
                {
                    uint sp = A[reg];
                    A[7] = sp;
                    uint v = ReadL(sp);
                    A[7] = sp + 4;
                    A[reg] = v;
                    Prefetch();
                    return;
                }
            case Op.MoveToUsp:
                if (Privileged()) { USP = A[reg]; Prefetch(); }
                return;
            case Op.MoveFromUsp:
                if (Privileged()) { A[reg] = USP; Prefetch(); }
                return;
            case Op.Reset:
                if (Privileged())
                {
                    _bus.ResetDevices();
                    Cycles += 128;
                    Prefetch();
                }
                return;
            case Op.Nop: Prefetch(); return;
            case Op.Stop:
                if (Privileged())
                {
                    // SR from the immediate word, then no bus cycles until an interrupt, trace or reset: the queue is left
                    // stale (every way out of STOP refills it) and PC moves past the instruction
                    SetSR(IRC);
                    _fp = PC + 8;
                    Stopped = true;
                }
                return;
            case Op.Rte:
                if (Privileged())
                {
                    uint sp = A[7];
                    ushort sr = ReadW(sp);
                    uint pc = ReadL(sp + 2);
                    A[7] = sp + 6;
                    SetSR(sr);
                    Jump(pc);
                }
                return;
            case Op.Rts:
                {
                    uint sp = A[7];
                    uint pc = ReadL(sp);
                    A[7] = sp + 4;
                    Jump(pc);
                    return;
                }
            case Op.Rtr:
                {
                    uint sp = A[7];
                    ushort ccr = ReadW(sp);
                    uint pc = ReadL(sp + 2);
                    A[7] = sp + 6;
                    SR = (ushort)((SR & 0xFF00u) | (uint)(ccr & 0x1F));
                    Jump(pc);
                    return;
                }
            case Op.Trapv:
                Prefetch();
                if ((SR & FlagV) != 0)
                {
                    Group12(7, PC + 2, 0);
                }
                return;
            case Op.Jsr:
                {
                    uint target = JumpAddress(mode, reg);
                    JumpPush(target, PC + 2 + 2 * (uint)ExtWords(mode));
                    return;
                }
            case Op.Jmp: Jump(JumpAddress(mode, reg)); return;
            case Op.AddqSubq:
                {
                    uint q = (uint)rx;
                    if (q == 0) q = 8;
                    bool sub = (op & 0x0100) != 0;
                    if (mode == MAn)
                    {
                        A[reg] = sub ? A[reg] - q : A[reg] + q;
                        Cycles += sz == 2 ? 2 : 4;
                        Prefetch();
                    }
                    else if (mode == MDn)
                    {
                        uint d = D[reg] & Mask(sz);
                        SetD(reg, sub ? Sub(q, d, sz, true) : Add(q, d, sz), sz);
                        if (sz == 2) Cycles += 4;
                        Prefetch();
                    }
                    else
                    {
                        uint d = ReadEa(mode, reg, sz);
                        uint r = sub ? Sub(q, d, sz, true) : Add(q, d, sz);
                        Prefetch();
                        WriteAt(_ea, sz, r);
                    }
                    return;
                }
            case Op.Scc:
                {
                    bool c = Condition((op >> 8) & 15);
                    if (mode == MDn)
                    {
                        SetD(reg, c ? 0xFFu : 0, 0);
                        if (c) Cycles += 2;
                        Prefetch();
                    }
                    else
                    {
                        ReadEa(mode, reg, 0);
                        Prefetch();
                        WriteB(_ea, c ? 0xFFu : 0);
                    }
                    return;
                }
            case Op.Dbcc:
                {
                    uint target = PC + 2 + (uint)(short)IRC;
                    if (Condition((op >> 8) & 15))
                    {
                        Cycles += 4;
                        FetchExt();
                        Prefetch();
                        return;
                    }
                    ushort count = (ushort)(D[reg] - 1);
                    SetD(reg, count, 1);
                    Cycles += 2;
                    if (count != 0xFFFF) { Jump(target); return; }
                    ReadProgram(target);
                    Jump(PC + 4);
                    return;
                }
            case Op.Bra:
            case Op.Bcc:
            case Op.Bsr:
                {
                    uint disp = (uint)(sbyte)op;
                    bool word = disp == 0;
                    if (word) disp = (uint)(short)IRC;
                    uint target = PC + 2 + disp;
                    if (Ops[op] == Op.Bsr)
                    {
                        Cycles += 2;
                        A[7] -= 4;
                        WriteLDown(A[7], PC + (word ? 4u : 2u));
                        Jump(target);
                        return;
                    }
                    if (Ops[op] == Op.Bra || Condition((op >> 8) & 15))
                    {
                        Cycles += 2;
                        Jump(target);
                        return;
                    }
                    Cycles += 4;
                    if (word) FetchExt();
                    Prefetch();
                    return;
                }
            case Op.Moveq:
                D[rx] = (uint)(sbyte)op;
                SetLogic(D[rx], 2);
                Prefetch();
                return;
            case Op.AluToReg:
                {
                    int kind = AluKind(op);
                    uint s = ReadEa(mode, reg, sz);
                    uint r = Alu(kind, s, D[rx] & Mask(sz), sz);
                    if (kind != AluCmp) SetD(rx, r, sz);
                    if (sz == 2) Cycles += kind == AluCmp || mode is not (MDn or MAn or MImm) ? 2 : 4;
                    Prefetch();
                    return;
                }
            case Op.AluToMem:
                {
                    int size = (op >> 6) & 3;
                    uint d = ReadEa(mode, reg, size);
                    uint r = Alu(AluKind(op), D[rx] & Mask(size), d, size);
                    Prefetch();
                    WriteAt(_ea, size, r);
                    return;
                }
            case Op.Eor:
                {
                    int size = (op >> 6) & 3;
                    if (mode == MDn)
                    {
                        uint r = Logic((D[reg] ^ D[rx]) & Mask(size), size);
                        SetD(reg, r, size);
                        if (size == 2) Cycles += 4;
                        Prefetch();
                    }
                    else
                    {
                        uint d = ReadEa(mode, reg, size);
                        uint r = Logic(d ^ D[rx], size);
                        Prefetch();
                        WriteAt(_ea, size, r);
                    }
                    return;
                }
            case Op.AddaSuba:
            case Op.Cmpa:
                {
                    bool lng = (op & 0x0100) != 0;
                    uint s = ReadEa(mode, reg, lng ? 2 : 1);
                    if (!lng) s = (uint)(short)s;
                    if (Ops[op] == Op.Cmpa)
                    {
                        Sub(s, A[rx], 2, false);
                        Cycles += 2;
                    }
                    else
                    {
                        A[rx] = (op >> 12) == 0x9 ? A[rx] - s : A[rx] + s;
                        Cycles += !lng || mode is MDn or MAn or MImm ? 4 : 2;
                    }
                    Prefetch();
                    return;
                }
            case Op.AddxSubx:
            case Op.Bcd:
                Extended(op, rx, reg);
                return;
            case Op.Cmpm:
                {
                    int size = sz;
                    uint s = ReadAt(Address(MPost, reg, size), size);
                    uint d = ReadAt(Address(MPost, rx, size), size);
                    Sub(s, d, size, false);
                    Prefetch();
                    return;
                }
            case Op.Mulu:
                {
                    uint s = ReadEa(mode, reg, 1);
                    uint r = s * (D[rx] & 0xFFFF);
                    D[rx] = r;
                    SetLogic(r, 2);
                    Cycles += 34 + 2 * System.Numerics.BitOperations.PopCount(s);
                    Prefetch();
                    return;
                }
            case Op.Muls:
                {
                    uint s = ReadEa(mode, reg, 1);
                    uint r = (uint)((short)s * (short)D[rx]);
                    D[rx] = r;
                    SetLogic(r, 2);
                    uint pattern = (s << 1) ^ s;
                    Cycles += 34 + 2 * System.Numerics.BitOperations.PopCount(pattern & 0xFFFF);
                    Prefetch();
                    return;
                }
            case Op.Divu: Divu(rx, mode, reg); return;
            case Op.Divs: Divs(rx, mode, reg); return;
            case Op.Exg:
                {
                    int opm = (op >> 3) & 0x1F;
                    if (opm == 0x08) (D[rx], D[reg]) = (D[reg], D[rx]);
                    else if (opm == 0x09) (A[rx], A[reg]) = (A[reg], A[rx]);
                    else (D[rx], A[reg]) = (A[reg], D[rx]);
                    Cycles += 2;
                    Prefetch();
                    return;
                }
            case Op.ShiftReg:
                {
                    int count = (op & 0x20) != 0 ? (int)(D[rx] & 63) : rx == 0 ? 8 : rx;
                    D[reg] = (D[reg] & ~Mask(sz)) | Shift((op >> 3) & 3, (op & 0x100) != 0, D[reg] & Mask(sz), count, sz);
                    Cycles += (sz == 2 ? 4 : 2) + 2 * count;
                    Prefetch();
                    return;
                }
            case Op.ShiftMem:
                {
                    uint v = ReadEa(mode, reg, 1);
                    uint r = Shift((op >> 9) & 3, (op & 0x100) != 0, v, 1, 1);
                    Prefetch();
                    WriteW(_ea, r);
                    return;
                }
            case Op.LineA:
                if (LineAHook is { } hook)
                {
                    // a high-level routine of a built-in firmware (the Sega CD's BIOS calls) instead of the exception
                    switch (hook((ushort)op, PC))
                    {
                        case LineAResult.Done: Cycles += 4; Prefetch(); return;
                        case LineAResult.Repeat: Cycles += 16; return; // a wait loop: PC stays, the same opcode runs again
                        case LineAResult.Jumped: Cycles += 12; _fp = PC + 4; return; // the hook set PC and refilled the queue
                    }
                }
                _noTrace = true; Group12(10, PC, 4); return;
            case Op.LineF: _noTrace = true; Group12(11, PC, 4); return;
            default: _noTrace = true; Group12(4, PC, 4); return; // Op.Illegal
        }
    }

    /// <summary>A privileged instruction in user mode takes the privilege violation exception and returns false.</summary>
    bool Privileged()
    {
        if ((SR & FlagS) != 0) return true;
        _noTrace = true;
        Group12(8, PC, 4);
        return false;
    }

    /// <summary>After a write to SR or CCR the queue is fetched again from the next instruction (the word in IRC is re-read).</summary>
    void Refetch()
    {
        IRC = ReadProgram(_fp - 2);
        Prefetch();
    }

    void CcrImmediate(int kind)
    {
        uint imm = FetchExt();
        uint ccr = SR & 0x1Fu;
        ccr = kind == AluOr ? ccr | imm : kind == AluAnd ? ccr & imm : ccr ^ imm;
        SR = (ushort)((SR & 0xFF00u) | (ccr & 0x1F));
        Cycles += 8;
        Refetch();
    }

    void SrImmediate(int kind)
    {
        uint imm = FetchExt();
        uint sr = kind == AluOr ? SR | imm : kind == AluAnd ? SR & imm : SR ^ imm;
        SetSR((ushort)sr);
        Cycles += 8;
        Refetch();
    }

    /// <summary>The ALU kind of the OR / SUB / CMP / AND / ADD lines (opcode bits 15-12).</summary>
    static int AluKind(int op) => (op >> 12) switch { 0x8 => AluOr, 0x9 => AluSub, 0xB => AluCmp, 0xC => AluAnd, _ => AluAdd };

    /// <summary>Source <paramref name="s"/> op destination <paramref name="d"/>, setting the flags.</summary>
    uint Alu(int kind, uint s, uint d, int size) => kind switch
    {
        AluOr => Logic(d | s, size),
        AluAnd => Logic(d & s, size),
        AluEor => Logic(d ^ s, size),
        AluSub => Sub(s, d, size, true),
        AluAdd => Add(s, d, size),
        _ => Sub(s, d, size, false),
    };

    uint Logic(uint v, int size)
    {
        v &= Mask(size);
        SetLogic(v, size);
        return v;
    }

    uint Add(uint s, uint d, int size)
    {
        uint m = Mask(size), msb = Msb(size);
        s &= m; d &= m;
        ulong wide = (ulong)s + d;
        uint r = (uint)wide & m;
        int f = SR & 0xFFE0;
        if (wide > m) f |= FlagC | FlagX;
        if (((s ^ r) & (d ^ r) & msb) != 0) f |= FlagV;
        if (r == 0) f |= FlagZ;
        if ((r & msb) != 0) f |= FlagN;
        SR = (ushort)f;
        return r;
    }

    /// <summary><paramref name="d"/> - <paramref name="s"/>; X is set like C unless this is a compare.</summary>
    uint Sub(uint s, uint d, int size, bool setX)
    {
        uint m = Mask(size), msb = Msb(size);
        s &= m; d &= m;
        uint r = (d - s) & m;
        int f = setX ? SR & 0xFFE0 : SR & (0xFFE0 | FlagX);
        if (s > d) f |= setX ? FlagC | FlagX : FlagC;
        if (((s ^ d) & (r ^ d) & msb) != 0) f |= FlagV;
        if (r == 0) f |= FlagZ;
        if ((r & msb) != 0) f |= FlagN;
        SR = (ushort)f;
        return r;
    }

    /// <summary>ADDX: Z is only cleared (by a nonzero result), never set.</summary>
    uint AddX(uint s, uint d, int size)
    {
        uint m = Mask(size), msb = Msb(size);
        s &= m; d &= m;
        ulong wide = (ulong)s + d + (uint)((SR >> 4) & 1);
        uint r = (uint)wide & m;
        int f = SR & (0xFFE0 | FlagZ);
        if (wide > m) f |= FlagC | FlagX;
        if (((s ^ r) & (d ^ r) & msb) != 0) f |= FlagV;
        if (r != 0) f &= ~FlagZ;
        if ((r & msb) != 0) f |= FlagN;
        SR = (ushort)f;
        return r;
    }

    /// <summary>SUBX / NEGX: <paramref name="d"/> - <paramref name="s"/> - X; Z only cleared.</summary>
    uint SubX(uint s, uint d, int size)
    {
        uint m = Mask(size), msb = Msb(size);
        s &= m; d &= m;
        uint x = (uint)((SR >> 4) & 1);
        uint r = (d - s - x) & m;
        int f = SR & (0xFFE0 | FlagZ);
        if ((ulong)s + x > d) f |= FlagC | FlagX;
        if (((s ^ d) & (r ^ d) & msb) != 0) f |= FlagV;
        if (r != 0) f &= ~FlagZ;
        if ((r & msb) != 0) f |= FlagN;
        SR = (ushort)f;
        return r;
    }

    /// <summary>ABCD: decimal <paramref name="d"/> + <paramref name="s"/> + X.</summary>
    uint AddBcd(uint s, uint d)
    {
        uint x = (uint)((SR >> 4) & 1);
        uint bin = s + d + x;
        uint r = bin;
        if ((s & 15) + (d & 15) + x > 9) r += 6;
        // the decimal carry is decided on the binary sum, before the low digit's correction (SingleStepTests data)
        bool carry = bin > 0x99;
        if (carry) r += 0x60;
        carry |= r > 0xFF;
        int f = SR & (0xFFE0 | FlagZ);
        if (carry) f |= FlagC | FlagX;
        if ((~bin & r & 0x80) != 0) f |= FlagV;
        if ((r & 0xFF) != 0) f &= ~FlagZ;
        if ((r & 0x80) != 0) f |= FlagN;
        SR = (ushort)f;
        return r & 0xFF;
    }

    /// <summary>SBCD / NBCD: decimal <paramref name="d"/> - <paramref name="s"/> - X.</summary>
    uint SubBcd(uint s, uint d)
    {
        uint x = (uint)((SR >> 4) & 1);
        uint bin = d - s - x;
        uint r = bin;
        if ((int)(d & 15) - (int)(s & 15) - (int)x < 0) r -= 6;
        // the borrow comes from the result after the low digit's correction; the high correction from the binary result
        bool borrow = (int)r < 0;
        if ((int)bin < 0) r -= 0x60;
        int f = SR & (0xFFE0 | FlagZ);
        if (borrow) f |= FlagC | FlagX;
        if ((bin & ~r & 0x80) != 0) f |= FlagV;
        if ((r & 0xFF) != 0) f &= ~FlagZ;
        if ((r & 0x80) != 0) f |= FlagN;
        SR = (ushort)f;
        return r & 0xFF;
    }

    /// <summary>ADDX, SUBX, ABCD, SBCD: Dy to Dx, or -(Ay) to -(Ax).</summary>
    void Extended(int op, int rx, int ry)
    {
        bool bcd = Ops[op] == Op.Bcd;
        int size = bcd ? 0 : (op >> 6) & 3;
        bool sub = (op >> 12) is 0x8 or 0x9;
        if ((op & 8) == 0)
        {
            uint s = D[ry] & Mask(size), d = D[rx] & Mask(size);
            uint r = bcd ? (sub ? SubBcd(s, d) : AddBcd(s, d)) : sub ? SubX(s, d, size) : AddX(s, d, size);
            SetD(rx, r, size);
            if (bcd) Cycles += 2;
            else if (size == 2) Cycles += 4;
            Prefetch();
            return;
        }
        uint sv, dv, da;
        if (size == 2)
        {
            // long operands are read a word at a time, low word first, An going down by 2 before each
            Cycles += 2;
            sv = ReadDown(ry);
            dv = ReadDown(rx);
            da = A[rx];
        }
        else
        {
            sv = ReadAt(Address(MPre, ry, size), size);
            da = Address(MPre, rx, size, false);
            dv = ReadAt(da, size);
        }
        uint res = bcd ? (sub ? SubBcd(sv, dv) : AddBcd(sv, dv)) : sub ? SubX(sv, dv, size) : AddX(sv, dv, size);
        Prefetch();
        if (size == 2) WriteLDown(da, res);
        else WriteAt(da, size, res);
    }

    /// <summary>A long operand at -(An) read low word first, An going down by 2 before each word.</summary>
    uint ReadDown(int r)
    {
        A[r] -= 2;
        uint lo = ReadW(A[r]);
        A[r] -= 2;
        return (uint)ReadW(A[r]) << 16 | lo;
    }

    void Move(int op, int mode, int reg)
    {
        int size = (op >> 12) switch { 1 => 0, 3 => 1, _ => 2 };
        uint v = ReadEa(mode, reg, size);
        int dmode = (op >> 6) & 7, dreg = (op >> 9) & 7;
        int dm = dmode < 7 ? dmode : 7 + dreg;
        if (dm == MDn)
        {
            SetD(dreg, v, size);
            SetLogic(v, size);
            Prefetch();
            return;
        }
        SetLogic(v, size);
        if (dm == MAbsL && mode is not (MDn or MAn or MImm))
        {
            // after a memory source the write comes before the second address word is refilled into the queue
            uint hi = FetchExt();
            WriteAt(hi << 16 | IRC, size, v);
            FetchExt();
        }
        else if (dm == MPost)
        {
            // An advances after the write, so a write at an odd address faults with An unchanged
            uint a = A[dreg];
            WriteAt(a, size, v);
            A[dreg] = a + (size == 0 && dreg == 7 ? 2u : 1u << size);
        }
        else if (dm == MPre)
        {
            // the next opcode is fetched before the write; a long goes out low word first, An going down by 2 before each
            Prefetch();
            if (size == 2)
            {
                A[dreg] -= 2;
                WriteW(A[dreg], v);
                A[dreg] -= 2;
                WriteW(A[dreg], v >> 16);
            }
            else WriteAt(Address(MPre, dreg, size, false), size, v);
            return;
        }
        else WriteAt(Address(dm, dreg, size, false), size, v);
        Prefetch();
    }

    void BitOp(int kind, uint bit, int mode, int reg)
    {
        if (mode == MDn)
        {
            bit &= 31;
            uint m = 1u << (int)bit;
            uint v = D[reg];
            SR = (ushort)((v & m) == 0 ? SR | FlagZ : SR & ~FlagZ);
            switch (kind)
            {
                case 1: D[reg] = v ^ m; break;
                case 2: D[reg] = v & ~m; break;
                case 3: D[reg] = v | m; break;
            }
            Prefetch();
            Cycles += kind == 0 ? 2 : (kind == 2 ? 4 : 2) + (bit >= 16 ? 2 : 0);
            return;
        }
        bit &= 7;
        uint b = 1u << (int)bit;
        uint x = ReadEa(mode, reg, 0);
        SR = (ushort)((x & b) == 0 ? SR | FlagZ : SR & ~FlagZ);
        Prefetch();
        if (kind == 0)
        {
            if (mode == MImm) Cycles += 2;
            return;
        }
        WriteB(_ea, kind == 1 ? x ^ b : kind == 2 ? x & ~b : x | b);
    }

    void Movep(int op, int dr, int ar)
    {
        uint a = A[ar] + (uint)(short)FetchExt();
        switch ((op >> 6) & 3)
        {
            case 0:
                {
                    uint hi = ReadB(a), lo = ReadB(a + 2);
                    SetD(dr, hi << 8 | lo, 1);
                    break;
                }
            case 1:
                {
                    uint b0 = ReadB(a), b1 = ReadB(a + 2), b2 = ReadB(a + 4), b3 = ReadB(a + 6);
                    D[dr] = b0 << 24 | b1 << 16 | b2 << 8 | b3;
                    break;
                }
            case 2:
                WriteB(a, D[dr] >> 8);
                WriteB(a + 2, D[dr]);
                break;
            default:
                WriteB(a, D[dr] >> 24);
                WriteB(a + 2, D[dr] >> 16);
                WriteB(a + 4, D[dr] >> 8);
                WriteB(a + 6, D[dr]);
                break;
        }
        Prefetch();
    }

    void MovemToMem(int size, int mode, int reg)
    {
        ushort mask = FetchExt();
        if (mode == MPre)
        {
            uint a = A[reg];
            for (int i = 0; i < 16; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                int r = 15 - i;
                uint v = r < 8 ? D[r] : A[r - 8];
                a -= (uint)(1 << size);
                if (size == 2) WriteLDown(a, v);
                else WriteW(a, v);
            }
            A[reg] = a;
        }
        else
        {
            uint a = Address(mode, reg, size);
            for (int r = 0; r < 16; r++)
            {
                if ((mask & (1 << r)) == 0) continue;
                uint v = r < 8 ? D[r] : A[r - 8];
                if (size == 2) WriteL(a, v);
                else WriteW(a, v);
                a += (uint)(1 << size);
            }
        }
        Prefetch();
    }

    void MovemToReg(int size, int mode, int reg)
    {
        ushort mask = FetchExt();
        uint a = mode == MPost ? A[reg] : Address(mode, reg, size);
        // at an odd address the first read faults after An has been advanced by one word (SingleStepTests data)
        if (mode == MPost && (a & 1) != 0) A[reg] = a + 2;
        for (int r = 0; r < 16; r++)
        {
            if ((mask & (1 << r)) == 0) continue;
            uint v = size == 2 ? ReadL(a) : (uint)(short)ReadW(a);
            if (r < 8) D[r] = v;
            else A[r - 8] = v;
            a += (uint)(1 << size);
        }
        ReadW(a);
        if (mode == MPost) A[reg] = a;
        Prefetch();
    }

    void Chk(int dr, int mode, int reg)
    {
        short bound = (short)ReadEa(mode, reg, 1);
        short v = (short)D[dr];
        uint next = _fp - 2;
        Prefetch();
        // Z, V and C come out clear; N tells which bound failed and is kept when none did (SingleStepTests data)
        SR = (ushort)(SR & ~(FlagZ | FlagV | FlagC));
        if (v > bound || v < 0)
        {
            Cycles += v > bound ? 4 : 6;
            SR = (ushort)(v < 0 ? SR | FlagN : SR & ~FlagN);
            Group12(6, next, 0);
            return;
        }
        Cycles += 6;
    }

    void Divu(int dr, int mode, int reg)
    {
        uint s = ReadEa(mode, reg, 1);
        uint d = D[dr];
        if (s == 0)
        {
            SR = (ushort)(SR & ~(FlagC | FlagV | FlagZ | FlagN));
            Group12(5, _fp - 2, 8);
            return;
        }
        if (d >> 16 >= s)
        {
            SR = (ushort)((SR & ~FlagC) | FlagV);
            Cycles += 6;
            Prefetch();
            return;
        }
        uint q = d / s, rem = d % s;
        D[dr] = rem << 16 | q;
        SetLogic(q, 1);
        Cycles += DivuClocks(d, s) - 4;
        Prefetch();
    }

    void Divs(int dr, int mode, int reg)
    {
        int s = (short)ReadEa(mode, reg, 1);
        int d = (int)D[dr];
        if (s == 0)
        {
            SR = (ushort)(SR & ~(FlagC | FlagV | FlagZ | FlagN));
            Group12(5, _fp - 2, 8);
            return;
        }
        long ad = Math.Abs((long)d), asr = Math.Abs((long)s);
        int clocks = 12 + (d < 0 ? 2 : 0);
        // the quick overflow test compares the unsigned quotient with 8000h, so even -8000h overflows (SingleStepTests data)
        if ((ad >> 15) >= asr)
        {
            SR = (ushort)((SR & ~FlagC) | FlagV);
            Cycles += clocks;
            Prefetch();
            return;
        }
        long q = (long)d / s, rem = (long)d % s;
        D[dr] = (uint)(ushort)rem << 16 | (uint)(ushort)q;
        SetLogic((uint)q, 1);
        Cycles += DivsClocks(d, s) - 4;
        Prefetch();
    }

    /// <summary>DIVU's clocks without overflow: one 2- or 3-clock step per quotient bit by the result of each trial
    /// subtraction (the divide timing write-up); 76 to 136 clocks.</summary>
    static int DivuClocks(uint dividend, uint divisor)
    {
        int half = 38;
        uint hdiv = divisor << 16;
        for (int i = 0; i < 15; i++)
        {
            uint before = dividend;
            dividend <<= 1;
            if ((int)before < 0) dividend -= hdiv;
            else
            {
                half += 2;
                if (dividend >= hdiv) { dividend -= hdiv; half--; }
            }
        }
        return half * 2;
    }

    /// <summary>DIVS's clocks without overflow: by the signs and the bits of the unsigned quotient; 120 to 156 clocks.</summary>
    static int DivsClocks(int dividend, int divisor)
    {
        int half = 6;
        if (dividend < 0) half++;
        half += 55;
        if (divisor >= 0) half += dividend >= 0 ? -1 : 1;
        uint aq = (uint)(Math.Abs((long)dividend) / Math.Abs((long)divisor));
        for (int i = 0; i < 15; i++)
        {
            if ((short)aq >= 0) half++;
            aq <<= 1;
        }
        return half * 2;
    }

    /// <summary>Shifts and rotates by <paramref name="count"/> (0-63): 0 = AS, 1 = LS, 2 = ROX, 3 = RO.</summary>
    uint Shift(int type, bool left, uint v, int count, int size)
    {
        uint m = Mask(size), msb = Msb(size);
        v &= m;
        int f = SR & (0xFFE0 | FlagX);
        bool x = (SR & FlagX) != 0;
        bool c = false, overflow = false;
        if (count == 0)
        {
            if (type == 2) c = x;
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                if (left)
                {
                    bool outBit = (v & msb) != 0;
                    uint inBit = type switch { 2 => x ? 1u : 0, 3 => outBit ? 1u : 0, _ => 0 };
                    uint nv = ((v << 1) | inBit) & m;
                    if (type == 0 && ((nv ^ v) & msb) != 0) overflow = true;
                    v = nv;
                    c = outBit;
                    if (type == 2) x = outBit;
                }
                else
                {
                    bool outBit = (v & 1) != 0;
                    uint inBit = type switch { 0 => v & msb, 2 => x ? msb : 0, 3 => outBit ? msb : 0, _ => 0 };
                    v = (v >> 1) | inBit;
                    c = outBit;
                    if (type == 2) x = outBit;
                }
            }
            if (type < 2) x = c;
            // an arithmetic right shift past the operand's width leaves C and X clear (SingleStepTests data)
            if (type == 0 && !left && count > (8 << size)) c = x = false;
        }
        f = (f & ~FlagX) | (x ? FlagX : 0);
        if (c) f |= FlagC;
        if (overflow) f |= FlagV;
        if (v == 0) f |= FlagZ;
        if ((v & msb) != 0) f |= FlagN;
        SR = (ushort)f;
        return v;
    }
}
