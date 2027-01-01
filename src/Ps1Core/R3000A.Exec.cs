using System.Runtime.CompilerServices;

namespace Ps1Core;

/// <summary>The instruction decoder and interpreter.</summary>
public sealed partial class R3000A
{
    // decoded operations (0 = not decoded yet)
    const int OpSll = 1, OpSrl = 2, OpSra = 3, OpSllv = 4, OpSrlv = 5, OpSrav = 6, OpJr = 7, OpJalr = 8, OpSyscall = 9, OpBreak = 10,
        OpMfhi = 11, OpMthi = 12, OpMflo = 13, OpMtlo = 14, OpMult = 15, OpMultu = 16, OpDiv = 17, OpDivu = 18, OpAdd = 19, OpAddu = 20,
        OpSub = 21, OpSubu = 22, OpAnd = 23, OpOr = 24, OpXor = 25, OpNor = 26, OpSlt = 27, OpSltu = 28, OpBcond = 29, OpJ = 30, OpJal = 31,
        OpBeq = 32, OpBne = 33, OpBlez = 34, OpBgtz = 35, OpAddi = 36, OpAddiu = 37, OpSlti = 38, OpSltiu = 39, OpAndi = 40, OpOri = 41,
        OpXori = 42, OpLui = 43, OpCop0 = 44, OpCop2 = 45, OpCopOther = 46, OpLb = 47, OpLh = 48, OpLwl = 49, OpLw = 50, OpLbu = 51,
        OpLhu = 52, OpLwr = 53, OpSb = 54, OpSh = 55, OpSwl = 56, OpSw = 57, OpSwr = 58, OpLwc2 = 59, OpSwc2 = 60, OpLwcOther = 61,
        OpSwcOther = 62, OpReserved = 63, OpHle = 64;

    static readonly byte[] SpecialOps = BuildSpecial();
    static readonly byte[] PrimaryOps = BuildPrimary();

    static byte[] BuildSpecial()
    {
        var t = new byte[64];
        Array.Fill(t, (byte)OpReserved);
        t[0x00] = OpSll; t[0x02] = OpSrl; t[0x03] = OpSra; t[0x04] = OpSllv; t[0x06] = OpSrlv; t[0x07] = OpSrav;
        t[0x01] = OpHle; // reserved; BeamRacer's built-in BIOS answers it (Psx.Hle)
        t[0x08] = OpJr; t[0x09] = OpJalr; t[0x0C] = OpSyscall; t[0x0D] = OpBreak;
        t[0x10] = OpMfhi; t[0x11] = OpMthi; t[0x12] = OpMflo; t[0x13] = OpMtlo;
        t[0x18] = OpMult; t[0x19] = OpMultu; t[0x1A] = OpDiv; t[0x1B] = OpDivu;
        t[0x20] = OpAdd; t[0x21] = OpAddu; t[0x22] = OpSub; t[0x23] = OpSubu; t[0x24] = OpAnd; t[0x25] = OpOr; t[0x26] = OpXor; t[0x27] = OpNor;
        t[0x2A] = OpSlt; t[0x2B] = OpSltu;
        return t;
    }

    static byte[] BuildPrimary()
    {
        var t = new byte[64];
        Array.Fill(t, (byte)OpReserved);
        t[0x01] = OpBcond; t[0x02] = OpJ; t[0x03] = OpJal; t[0x04] = OpBeq; t[0x05] = OpBne; t[0x06] = OpBlez; t[0x07] = OpBgtz;
        t[0x08] = OpAddi; t[0x09] = OpAddiu; t[0x0A] = OpSlti; t[0x0B] = OpSltiu; t[0x0C] = OpAndi; t[0x0D] = OpOri; t[0x0E] = OpXori; t[0x0F] = OpLui;
        t[0x10] = OpCop0; t[0x11] = OpCopOther; t[0x12] = OpCop2; t[0x13] = OpCopOther;
        t[0x20] = OpLb; t[0x21] = OpLh; t[0x22] = OpLwl; t[0x23] = OpLw; t[0x24] = OpLbu; t[0x25] = OpLhu; t[0x26] = OpLwr;
        t[0x28] = OpSb; t[0x29] = OpSh; t[0x2A] = OpSwl; t[0x2B] = OpSw; t[0x2E] = OpSwr;
        t[0x30] = OpLwcOther; t[0x31] = OpLwcOther; t[0x32] = OpLwc2; t[0x33] = OpLwcOther;
        t[0x38] = OpSwcOther; t[0x39] = OpSwcOther; t[0x3A] = OpSwc2; t[0x3B] = OpSwcOther;
        return t;
    }

    /// <summary>The operation number of an instruction word.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Decode(uint instr)
    {
        uint op = instr >> 26;
        return op == 0 ? SpecialOps[instr & 0x3F] : PrimaryOps[op];
    }

    /// <summary>True when the word is a GTE command (COP2 with bit 25 set).</summary>
    static bool IsGteCommand(uint instr) => (instr & 0xFE000000) == 0x4A000000;

    /// <summary>Runs one instruction (or takes the interrupt pending before it).</summary>
    public void Step()
    {
        uint pc = Pc;
        CurrentPc = pc;
        _delaySlot = _branch;
        _branch = false;
        if ((pc & 3) != 0)
        {
            BadVaddr = pc;
            Exception(ExcAdEL);
            return;
        }
        Debug?.Exec(pc); // the processor debugger: may stop here until it resumes
        if (BeforeInstruction != null && !BeforeInstruction(pc)) { _m.StopCpu = true; _branch = _delaySlot; return; }
        if (_m.WatchPc && _m.Watch(pc)) { pc = Pc; CurrentPc = pc; } // a program was started in place of the shell
        int k = Fetch(pc, out uint instr);
        if ((Sr & 1) != 0 && (Sr & Cause & 0xFF00) != 0)
        {
            // an interrupt before this instruction: a GTE command here is still executed (psx-spx, interrupts vs GTE
            // commands); the kernel's handler skips it when it returns
            if (IsGteCommand(instr) && (Sr & 0x40000000) != 0) _m.Cycles += Gte.Command(instr);
            ApplyLoad();
            Exception(ExcInt);
            return;
        }
        Pc = NextPc;
        NextPc += 4;
        Execute(k, instr);
        ApplyLoad();
    }

    /// <summary>The load of the previous instruction reaches its register; the load of this one starts.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void ApplyLoad()
    {
        R[_loadReg] = _loadVal;
        _loadReg = _newLoadReg;
        _loadVal = _newLoadVal;
        _newLoadReg = 0;
        R[0] = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void BranchTo(uint target)
    {
        NextPc = target;
        _branchTaken = true;
    }

    void Execute(int k, uint instr)
    {
        var r = R;
        int rs = (int)(instr >> 21) & 31, rt = (int)(instr >> 16) & 31, rd = (int)(instr >> 11) & 31;
        uint imm = (uint)(short)instr;
        switch (k)
        {
            case OpSll: Set(rd, r[rt] << (int)((instr >> 6) & 31)); break;
            case OpSrl: Set(rd, r[rt] >> (int)((instr >> 6) & 31)); break;
            case OpSra: Set(rd, (uint)((int)r[rt] >> (int)((instr >> 6) & 31))); break;
            case OpSllv: Set(rd, r[rt] << (int)(r[rs] & 31)); break;
            case OpSrlv: Set(rd, r[rt] >> (int)(r[rs] & 31)); break;
            case OpSrav: Set(rd, (uint)((int)r[rt] >> (int)(r[rs] & 31))); break;
            case OpJr:
                _branch = true; _branchTaken = false;
                BranchTo(r[rs]);
                break;
            case OpJalr:
                {
                    uint target = r[rs];
                    _branch = true; _branchTaken = false;
                    Set(rd, NextPc);
                    BranchTo(target);
                    break;
                }
            case OpSyscall: Exception(ExcSys); break;
            case OpHle: if (!_m.Hle((instr >> 6) & 0xFFFFF)) Exception(ExcRi); break;
            case OpBreak: Exception(ExcBp); break;
            case OpMfhi: WaitMulDiv(); Set(rd, Hi); break;
            case OpMthi: Hi = r[rs]; break;
            case OpMflo: WaitMulDiv(); Set(rd, Lo); break;
            case OpMtlo: Lo = r[rs]; break;
            case OpMult:
                {
                    long p = (long)(int)r[rs] * (int)r[rt];
                    Lo = (uint)p; Hi = (uint)(p >> 32);
                    uint a = r[rs];
                    _mulDivReady = _m.Cycles + (a < 0x800 || a >= 0xFFFFF800 ? 6 : a < 0x100000 || a >= 0xFFF00000 ? 9 : 13);
                    break;
                }
            case OpMultu:
                {
                    ulong p = (ulong)r[rs] * r[rt];
                    Lo = (uint)p; Hi = (uint)(p >> 32);
                    uint a = r[rs];
                    _mulDivReady = _m.Cycles + (a < 0x800 ? 6 : a < 0x100000 ? 9 : 13);
                    break;
                }
            case OpDiv:
                {
                    int n = (int)r[rs], d = (int)r[rt];
                    if (d == 0) { Hi = (uint)n; Lo = n >= 0 ? 0xFFFFFFFF : 1u; }
                    else if (n == int.MinValue && d == -1) { Hi = 0; Lo = 0x80000000; }
                    else { Lo = (uint)(n / d); Hi = (uint)(n % d); }
                    _mulDivReady = _m.Cycles + 36;
                    break;
                }
            case OpDivu:
                {
                    uint n = r[rs], d = r[rt];
                    if (d == 0) { Hi = n; Lo = 0xFFFFFFFF; }
                    else { Lo = n / d; Hi = n % d; }
                    _mulDivReady = _m.Cycles + 36;
                    break;
                }
            case OpAdd:
                {
                    uint a = r[rs], b = r[rt], s = a + b;
                    if ((~(a ^ b) & (a ^ s) & 0x80000000) != 0) { Exception(ExcOv); break; }
                    Set(rd, s);
                    break;
                }
            case OpAddu:
                Set(rd, r[rs] + r[rt]);
                if (Pg != null && (rs == 0 || rt == 0)) PgMove(rd, rs == 0 ? rt : rs);
                break;
            case OpSub:
                {
                    uint a = r[rs], b = r[rt], s = a - b;
                    if (((a ^ b) & (a ^ s) & 0x80000000) != 0) { Exception(ExcOv); break; }
                    Set(rd, s);
                    break;
                }
            case OpSubu: Set(rd, r[rs] - r[rt]); break;
            case OpAnd: Set(rd, r[rs] & r[rt]); break;
            case OpOr:
                Set(rd, r[rs] | r[rt]);
                if (Pg != null && (rs == 0 || rt == 0)) PgMove(rd, rs == 0 ? rt : rs);
                break;
            case OpXor: Set(rd, r[rs] ^ r[rt]); break;
            case OpNor: Set(rd, ~(r[rs] | r[rt])); break;
            case OpSlt: Set(rd, (int)r[rs] < (int)r[rt] ? 1u : 0); break;
            case OpSltu: Set(rd, r[rs] < r[rt] ? 1u : 0); break;
            case OpBcond:
                {
                    // bit 16 of the instruction: BGEZ; rt = 10000b / 10001b: and link (other rt values: no link)
                    bool ge = (instr & 0x10000) != 0;
                    bool take = ge ? (int)r[rs] >= 0 : (int)r[rs] < 0;
                    _branch = true; _branchTaken = false;
                    if ((rt & 0x1E) == 0x10) Set(31, NextPc); // links whether or not the branch is taken, after reading rs
                    if (take) BranchTo(Pc + (imm << 2));
                    break;
                }
            case OpJ:
                _branch = true; _branchTaken = false;
                BranchTo((Pc & 0xF0000000) | ((instr & 0x3FFFFFF) << 2));
                break;
            case OpJal:
                _branch = true; _branchTaken = false;
                Set(31, NextPc);
                BranchTo((Pc & 0xF0000000) | ((instr & 0x3FFFFFF) << 2));
                break;
            case OpBeq:
                _branch = true; _branchTaken = false;
                if (r[rs] == r[rt]) BranchTo(Pc + (imm << 2));
                break;
            case OpBne:
                _branch = true; _branchTaken = false;
                if (r[rs] != r[rt]) BranchTo(Pc + (imm << 2));
                break;
            case OpBlez:
                _branch = true; _branchTaken = false;
                if ((int)r[rs] <= 0) BranchTo(Pc + (imm << 2));
                break;
            case OpBgtz:
                _branch = true; _branchTaken = false;
                if ((int)r[rs] > 0) BranchTo(Pc + (imm << 2));
                break;
            case OpAddi:
                {
                    uint a = r[rs], s = a + imm;
                    if ((~(a ^ imm) & (a ^ s) & 0x80000000) != 0) { Exception(ExcOv); break; }
                    Set(rt, s);
                    break;
                }
            case OpAddiu:
                Set(rt, r[rs] + imm);
                if (Pg != null && imm == 0) PgMove(rt, rs);
                break;
            case OpSlti: Set(rt, (int)r[rs] < (int)imm ? 1u : 0); break;
            case OpSltiu: Set(rt, r[rs] < imm ? 1u : 0); break;
            case OpAndi: Set(rt, r[rs] & (instr & 0xFFFF)); break;
            case OpOri:
                Set(rt, r[rs] | (instr & 0xFFFF));
                if (Pg != null && (instr & 0xFFFF) == 0) PgMove(rt, rs);
                break;
            case OpXori: Set(rt, r[rs] ^ (instr & 0xFFFF)); break;
            case OpLui: Set(rt, instr << 16); break;
            case OpCop0: Cop0(instr, rs, rt, rd); break;
            case OpCop2: Cop2(instr, rs, rt, rd); break;
            case OpCopOther:
                // COP1 / COP3 do not exist: unusable when disabled in SR, reserved otherwise (psx-spx)
                {
                    int n = (int)(instr >> 26) & 3;
                    if ((Sr & (0x10000000u << n)) == 0) Exception(ExcCpU, n);
                    else Exception(ExcRi);
                    break;
                }
            case OpLb:
                {
                    uint a = r[rs] + imm;
                    Delay(rt, (uint)(sbyte)Load8(a));
                    break;
                }
            case OpLh:
                {
                    uint a = r[rs] + imm;
                    if ((a & 1) != 0) { BadVaddr = a; Exception(ExcAdEL); break; }
                    Delay(rt, (uint)(short)Load16(a));
                    break;
                }
            case OpLwl:
                {
                    uint a = r[rs] + imm;
                    uint w = Load32(a & ~3u);
                    uint cur = MergeBase(rt);
                    uint v = (a & 3) switch
                    {
                        0 => (cur & 0x00FFFFFF) | (w << 24),
                        1 => (cur & 0x0000FFFF) | (w << 16),
                        2 => (cur & 0x000000FF) | (w << 8),
                        _ => w,
                    };
                    Delay(rt, v);
                    break;
                }
            case OpLw:
                {
                    uint a = r[rs] + imm;
                    if ((a & 3) != 0) { BadVaddr = a; Exception(ExcAdEL); break; }
                    Delay(rt, Load32(a));
                    if (Pg != null) PgLoad(rt, a);
                    break;
                }
            case OpLbu: Delay(rt, Load8(r[rs] + imm)); break;
            case OpLhu:
                {
                    uint a = r[rs] + imm;
                    if ((a & 1) != 0) { BadVaddr = a; Exception(ExcAdEL); break; }
                    Delay(rt, Load16(a));
                    break;
                }
            case OpLwr:
                {
                    uint a = r[rs] + imm;
                    uint w = Load32(a & ~3u);
                    uint cur = MergeBase(rt);
                    uint v = (a & 3) switch
                    {
                        0 => w,
                        1 => (cur & 0xFF000000) | (w >> 8),
                        2 => (cur & 0xFFFF0000) | (w >> 16),
                        _ => (cur & 0xFFFFFF00) | (w >> 24),
                    };
                    Delay(rt, v);
                    break;
                }
            case OpSb: Store8(r[rs] + imm, r[rt]); break;
            case OpSh:
                {
                    uint a = r[rs] + imm;
                    if ((a & 1) != 0) { BadVaddr = a; Exception(ExcAdES); break; }
                    Store16(a, r[rt]);
                    break;
                }
            case OpSwl:
                {
                    uint a = r[rs] + imm;
                    uint al = a & ~3u;
                    uint w = PeekForMerge(al);
                    uint v = r[rt];
                    uint nw = (a & 3) switch
                    {
                        0 => (w & 0xFFFFFF00) | (v >> 24),
                        1 => (w & 0xFFFF0000) | (v >> 16),
                        2 => (w & 0xFF000000) | (v >> 8),
                        _ => v,
                    };
                    Store32(al, nw);
                    break;
                }
            case OpSw:
                {
                    uint a = r[rs] + imm;
                    if ((a & 3) != 0) { BadVaddr = a; Exception(ExcAdES); break; }
                    if (Pg != null) PgStoreBegin(rt, a);
                    Store32(a, r[rt]);
                    if (Pg != null) Pg.Incoming = 0;
                    break;
                }
            case OpSwr:
                {
                    uint a = r[rs] + imm;
                    uint al = a & ~3u;
                    uint w = PeekForMerge(al);
                    uint v = r[rt];
                    uint nw = (a & 3) switch
                    {
                        0 => v,
                        1 => (w & 0x000000FF) | (v << 8),
                        2 => (w & 0x0000FFFF) | (v << 16),
                        _ => (w & 0x00FFFFFF) | (v << 24),
                    };
                    Store32(al, nw);
                    break;
                }
            case OpLwc2:
                {
                    if ((Sr & 0x40000000) == 0) { Exception(ExcCpU, 2); break; }
                    uint a = r[rs] + imm;
                    if ((a & 3) != 0) { BadVaddr = a; Exception(ExcAdEL); break; }
                    Gte.WriteData(rt, Load32(a));
                    Pg?.SetGteTag(rt, Pg.MemTag(a));
                    break;
                }
            case OpSwc2:
                {
                    if ((Sr & 0x40000000) == 0) { Exception(ExcCpU, 2); break; }
                    uint a = r[rs] + imm;
                    if ((a & 3) != 0) { BadVaddr = a; Exception(ExcAdES); break; }
                    Store32(a, Gte.ReadData(rt));
                    Pg?.SetMemTag(a, Pg.GteTag(rt));
                    break;
                }
            case OpLwcOther:
            case OpSwcOther:
                {
                    int n = (int)(instr >> 26) & 3;
                    if ((Sr & (0x10000000u << n)) == 0 && n != 0) Exception(ExcCpU, n);
                    else Exception(ExcRi);
                    break;
                }
            default: Exception(ExcRi); break;
        }
    }

    /// <summary>The word an SWL / SWR merges into (the hardware writes only the bytes it stores; reading the word first is the
    /// same for memory, and no I/O register is written this way in practice).</summary>
    uint PeekForMerge(uint a)
    {
        uint p = Physical(a);
        if (p < 0x00800000) return System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(_ram.AsSpan((int)(p & 0x1FFFFC)));
        if ((p & 0xFFFFFC00) == 0x1F800000 && a < 0xA0000000) return System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(_scratch.AsSpan((int)(p & 0x3FC)));
        return _m.Peek32(p);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void WaitMulDiv()
    {
        if (_m.Cycles < _mulDivReady) _m.Cycles = _mulDivReady;
    }

    void Cop0(uint instr, int rs, int rt, int rd)
    {
        if ((Sr & 2) != 0 && (Sr & 0x10000000) == 0) { Exception(ExcCpU, 0); return; } // user mode without CU0
        switch (rs)
        {
            case 0: // MFC0 (with a load delay)
                {
                    uint v = ReadCop0(rd, out bool ok);
                    if (!ok) { Exception(ExcRi); return; }
                    Delay(rt, v);
                    break;
                }
            case 4: WriteCop0(rd, R[rt]); break;
            case 16 when (instr & 0x3F) == 0x10: // RFE
                Sr = (Sr & ~0xFu) | ((Sr >> 2) & 0xF);
                break;
            default: Exception(ExcRi); break;
        }
    }

    void Cop2(uint instr, int rs, int rt, int rd)
    {
        if ((Sr & 0x40000000) == 0) { Exception(ExcCpU, 2); return; }
        if ((instr & 0x02000000) != 0) { _m.Cycles += Gte.Command(instr); return; }
        switch (rs)
        {
            case 0: // MFC2
                Delay(rt, Gte.ReadData(rd));
                if (Pg != null && rt != 0) Pg.RegTag[rt] = Pg.GteTag(rd);
                break;
            case 2: Delay(rt, Gte.ReadControl(rd)); break;   // CFC2
            case 4: // MTC2
                Gte.WriteData(rd, R[rt]);
                Pg?.SetGteTag(rd, Pg.RegTag[rt]);
                break;
            case 6: Gte.WriteControl(rd, R[rt]); break;      // CTC2
            default: Exception(ExcRi); break;
        }
    }
}
