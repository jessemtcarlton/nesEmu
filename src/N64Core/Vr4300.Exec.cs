using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace N64Core;

/// <summary>The instruction decoder and interpreter.</summary>
public sealed partial class Vr4300
{
    // decoded operations: SPECIAL functions are 1 + funct, REGIMM 65 + rt, the primary opcodes 97 + op; 255 is reserved
    const int Sp = 1, Ri = 65, Pr = 97, OpReserved = 255;
    const int OpSll = Sp + 0, OpSrl = Sp + 2, OpSra = Sp + 3, OpSllv = Sp + 4, OpSrlv = Sp + 6, OpSrav = Sp + 7, OpJr = Sp + 8, OpJalr = Sp + 9,
        OpSyscall = Sp + 12, OpBreak = Sp + 13, OpSync = Sp + 15, OpMfhi = Sp + 16, OpMthi = Sp + 17, OpMflo = Sp + 18, OpMtlo = Sp + 19,
        OpDsllv = Sp + 20, OpDsrlv = Sp + 22, OpDsrav = Sp + 23, OpMult = Sp + 24, OpMultu = Sp + 25, OpDiv = Sp + 26, OpDivu = Sp + 27,
        OpDmult = Sp + 28, OpDmultu = Sp + 29, OpDdiv = Sp + 30, OpDdivu = Sp + 31, OpAdd = Sp + 32, OpAddu = Sp + 33, OpSub = Sp + 34,
        OpSubu = Sp + 35, OpAnd = Sp + 36, OpOr = Sp + 37, OpXor = Sp + 38, OpNor = Sp + 39, OpSlt = Sp + 42, OpSltu = Sp + 43,
        OpDadd = Sp + 44, OpDaddu = Sp + 45, OpDsub = Sp + 46, OpDsubu = Sp + 47, OpTge = Sp + 48, OpTgeu = Sp + 49, OpTlt = Sp + 50,
        OpTltu = Sp + 51, OpTeq = Sp + 52, OpTne = Sp + 54, OpDsll = Sp + 56, OpDsrl = Sp + 58, OpDsra = Sp + 59, OpDsll32 = Sp + 60,
        OpDsrl32 = Sp + 62, OpDsra32 = Sp + 63;
    const int OpBltz = Ri + 0, OpBgez = Ri + 1, OpBltzl = Ri + 2, OpBgezl = Ri + 3, OpTgei = Ri + 8, OpTgeiu = Ri + 9, OpTlti = Ri + 10,
        OpTltiu = Ri + 11, OpTeqi = Ri + 12, OpTnei = Ri + 14, OpBltzal = Ri + 16, OpBgezal = Ri + 17, OpBltzall = Ri + 18, OpBgezall = Ri + 19;
    const int OpJ = Pr + 2, OpJal = Pr + 3, OpBeq = Pr + 4, OpBne = Pr + 5, OpBlez = Pr + 6, OpBgtz = Pr + 7, OpAddi = Pr + 8, OpAddiu = Pr + 9,
        OpSlti = Pr + 10, OpSltiu = Pr + 11, OpAndi = Pr + 12, OpOri = Pr + 13, OpXori = Pr + 14, OpLui = Pr + 15, OpCop0 = Pr + 16,
        OpCop1 = Pr + 17, OpCop2 = Pr + 18, OpBeql = Pr + 20, OpBnel = Pr + 21, OpBlezl = Pr + 22, OpBgtzl = Pr + 23, OpDaddi = Pr + 24,
        OpDaddiu = Pr + 25, OpLdl = Pr + 26, OpLdr = Pr + 27, OpLb = Pr + 32, OpLh = Pr + 33, OpLwl = Pr + 34, OpLw = Pr + 35, OpLbu = Pr + 36,
        OpLhu = Pr + 37, OpLwr = Pr + 38, OpLwu = Pr + 39, OpSb = Pr + 40, OpSh = Pr + 41, OpSwl = Pr + 42, OpSw = Pr + 43, OpSdl = Pr + 44,
        OpSdr = Pr + 45, OpSwr = Pr + 46, OpCache = Pr + 47, OpLl = Pr + 48, OpLwc1 = Pr + 49, OpLld = Pr + 52, OpLdc1 = Pr + 53,
        OpLd = Pr + 55, OpSc = Pr + 56, OpSwc1 = Pr + 57, OpScd = Pr + 60, OpSdc1 = Pr + 61, OpSd = Pr + 63;

    static readonly byte[] SpecialOps = BuildTable(64, Sp, [0, 2, 3, 4, 6, 7, 8, 9, 12, 13, 15, 16, 17, 18, 19, 20, 22, 23, 24, 25, 26, 27, 28, 29,
        30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 54, 56, 58, 59, 60, 62, 63]);
    static readonly byte[] RegimmOps = BuildTable(32, Ri, [0, 1, 2, 3, 8, 9, 10, 11, 12, 14, 16, 17, 18, 19]);
    static readonly byte[] PrimaryOps = BuildTable(64, Pr, [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 20, 21, 22, 23, 24, 25, 26,
        27, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 52, 53, 55, 56, 57, 60, 61, 63]);

    static byte[] BuildTable(int n, int bias, int[] valid)
    {
        var t = new byte[n];
        Array.Fill(t, (byte)OpReserved);
        foreach (int v in valid) t[v] = (byte)(bias + v);
        return t;
    }

    /// <summary>The operation number of an instruction word.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Decode(uint instr)
    {
        uint op = instr >> 26;
        return op switch
        {
            0 => SpecialOps[instr & 0x3F],
            1 => RegimmOps[(instr >> 16) & 0x1F],
            _ => PrimaryOps[op],
        };
    }

    /// <summary>Runs one instruction (or takes the interrupt pending before it).</summary>
    public void Step()
    {
        uint pc = Pc;
        CurrentPc = pc;
        _delaySlot = _branch;
        _branch = false;
        _m.Cycles++;
        if (_irq)
        {
            Exception(ExcInt);
            return;
        }
        if ((pc & 3) != 0)
        {
            AddressError(pc, false);
            return;
        }
        if (Debug != null)
        {
            Debug.Exec(pc); // the processor debugger: may stop here until it resumes
            if (_m.StopCpu) { _branch = _delaySlot; _m.Cycles--; return; }
        }
        int k = Fetch(pc, out uint instr);
        if (k < 0) return;
        Pc = NextPc;
        NextPc += 4;
        Execute(k, instr);
        R[0] = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Branch(bool taken, uint instr)
    {
        _branch = true;
        if (taken)
        {
            NextPc = Pc + ((uint)(short)instr << 2);
            if ((short)instr == -1) IdleLoop();
        }
    }

    /// <summary>The time skipped in loops that only wait (the speed report).</summary>
    [NonState] public long IdleCycles;
    /// <summary>Skip the waiting loops (off: every instruction run, for the comparison in the tests).</summary>
    [NonState] public bool SkipIdle = true;
    /// <summary>The time <see cref="Run"/> runs to (0 outside it: a single step never skips).</summary>
    [NonState] long _until;

    /// <summary>A taken branch to itself whose delay slot is a NOP: nothing changes but the clock until an event (an
    /// interrupt) comes, so the loop's remaining steps up to the next event are done at once. Each round is the branch and
    /// its delay slot, one cycle each; the state is left as after that many steps (after the branch or after the slot by
    /// the count's parity), so the result is the same as running them.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    void IdleLoop()
    {
        long n = _until - _m.Cycles;
        if (n <= 0 || _irq || !SkipIdle || Debug != null) return;
        // the delay slot (Pc now) must be a NOP in RDRAM, on the page being fetched from
        if ((Pc & 0xFFFFF000) != _fetchPage) return;
        uint p = _fetchBase | (Pc & 0xFFF);
        if (p >= _m.RdramSize || BinaryPrimitives.ReadUInt32BigEndian(_ram.AsSpan((int)p)) != 0) return;
        _m.Cycles += n;
        IdleCycles += n;
        if ((n & 1) != 0)
        {
            // after the delay slot: back at the branch
            CurrentPc = Pc;
            Pc = NextPc;
            NextPc = Pc + 4;
            _branch = false;
            _delaySlot = true;
        }
    }

    /// <summary>A branch-likely: when not taken its delay slot is skipped.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void BranchLikely(bool taken, uint instr)
    {
        if (taken)
        {
            _branch = true;
            NextPc = Pc + ((uint)(short)instr << 2);
        }
        else
        {
            Pc = NextPc;
            NextPc += 4;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ulong Sx32(ulong v) => (ulong)(long)(int)(uint)v;

    void Trap(bool cond)
    {
        if (cond) Exception(ExcTr);
    }

    void Execute(int k, uint instr)
    {
        var r = R;
        int rs = (int)(instr >> 21) & 31, rt = (int)(instr >> 16) & 31, rd = (int)(instr >> 11) & 31, sa = (int)(instr >> 6) & 31;
        ulong imm = (ulong)(long)(short)instr;
        switch (k)
        {
            // ---------------------------------------------------------- shifts
            case OpSll: r[rd] = Sx32((uint)r[rt] << sa); break;
            case OpSrl: r[rd] = Sx32((uint)r[rt] >> sa); break;
            case OpSra: r[rd] = Sx32((ulong)((long)r[rt] >> sa)); break; // the VR4300 shifts the 64-bit value, then sign-extends bit 31
            case OpSllv: r[rd] = Sx32((uint)r[rt] << (int)(r[rs] & 31)); break;
            case OpSrlv: r[rd] = Sx32((uint)r[rt] >> (int)(r[rs] & 31)); break;
            case OpSrav: r[rd] = Sx32((ulong)((long)r[rt] >> (int)(r[rs] & 31))); break;
            case OpDsll: r[rd] = r[rt] << sa; break;
            case OpDsrl: r[rd] = r[rt] >> sa; break;
            case OpDsra: r[rd] = (ulong)((long)r[rt] >> sa); break;
            case OpDsll32: r[rd] = r[rt] << (sa + 32); break;
            case OpDsrl32: r[rd] = r[rt] >> (sa + 32); break;
            case OpDsra32: r[rd] = (ulong)((long)r[rt] >> (sa + 32)); break;
            case OpDsllv: r[rd] = r[rt] << (int)(r[rs] & 63); break;
            case OpDsrlv: r[rd] = r[rt] >> (int)(r[rs] & 63); break;
            case OpDsrav: r[rd] = (ulong)((long)r[rt] >> (int)(r[rs] & 63)); break;

            // ---------------------------------------------------------- jumps
            case OpJr: _branch = true; NextPc = (uint)r[rs]; break;
            case OpJalr:
                {
                    uint target = (uint)r[rs];
                    r[rd] = SignExtend(Pc + 4);
                    _branch = true;
                    NextPc = target;
                    break;
                }
            case OpJ: _branch = true; NextPc = (Pc & 0xF0000000) | ((instr & 0x03FFFFFF) << 2); break;
            case OpJal: r[31] = SignExtend(Pc + 4); _branch = true; NextPc = (Pc & 0xF0000000) | ((instr & 0x03FFFFFF) << 2); break;

            case OpSyscall: Exception(ExcSys); break;
            case OpBreak: Exception(ExcBp); break;
            case OpSync: break;

            // ---------------------------------------------------------- HI / LO
            case OpMfhi: r[rd] = Hi; break;
            case OpMthi: Hi = r[rs]; break;
            case OpMflo: r[rd] = Lo; break;
            case OpMtlo: Lo = r[rs]; break;
            case OpMult:
                {
                    long p = (long)(int)(uint)r[rs] * (int)(uint)r[rt];
                    Lo = Sx32((ulong)p);
                    Hi = Sx32((ulong)p >> 32);
                    _m.Cycles += 4;
                    break;
                }
            case OpMultu:
                {
                    ulong p = (ulong)(uint)r[rs] * (uint)r[rt];
                    Lo = Sx32(p);
                    Hi = Sx32(p >> 32);
                    _m.Cycles += 4;
                    break;
                }
            case OpDiv:
                {
                    int a = (int)(uint)r[rs], b = (int)(uint)r[rt];
                    if (b == 0) { Lo = a < 0 ? 1UL : ulong.MaxValue; Hi = Sx32((uint)a); }
                    else if (a == int.MinValue && b == -1) { Lo = Sx32(unchecked((uint)int.MinValue)); Hi = 0; }
                    else { Lo = Sx32((uint)(a / b)); Hi = Sx32((uint)(a % b)); }
                    _m.Cycles += 36;
                    break;
                }
            case OpDivu:
                {
                    uint a = (uint)r[rs], b = (uint)r[rt];
                    if (b == 0) { Lo = ulong.MaxValue; Hi = Sx32(a); }
                    else { Lo = Sx32(a / b); Hi = Sx32(a % b); }
                    _m.Cycles += 36;
                    break;
                }
            case OpDmult:
                {
                    Int128 p = (Int128)(long)r[rs] * (long)r[rt];
                    Lo = (ulong)p;
                    Hi = (ulong)(p >> 64);
                    _m.Cycles += 7;
                    break;
                }
            case OpDmultu:
                {
                    UInt128 p = (UInt128)r[rs] * r[rt];
                    Lo = (ulong)p;
                    Hi = (ulong)(p >> 64);
                    _m.Cycles += 7;
                    break;
                }
            case OpDdiv:
                {
                    long a = (long)r[rs], b = (long)r[rt];
                    if (b == 0) { Lo = a < 0 ? 1UL : ulong.MaxValue; Hi = (ulong)a; }
                    else if (a == long.MinValue && b == -1) { Lo = (ulong)a; Hi = 0; }
                    else { Lo = (ulong)(a / b); Hi = (ulong)(a % b); }
                    _m.Cycles += 68;
                    break;
                }
            case OpDdivu:
                {
                    ulong a = r[rs], b = r[rt];
                    if (b == 0) { Lo = ulong.MaxValue; Hi = a; }
                    else { Lo = a / b; Hi = a % b; }
                    _m.Cycles += 68;
                    break;
                }

            // ---------------------------------------------------------- arithmetic
            case OpAdd:
                {
                    int a = (int)(uint)r[rs], b = (int)(uint)r[rt], s = unchecked(a + b);
                    if (((a ^ s) & (b ^ s)) < 0) { Exception(ExcOv); break; }
                    r[rd] = Sx32((uint)s);
                    break;
                }
            case OpAddu: r[rd] = Sx32((uint)r[rs] + (uint)r[rt]); break;
            case OpSub:
                {
                    int a = (int)(uint)r[rs], b = (int)(uint)r[rt], s = unchecked(a - b);
                    if (((a ^ b) & (a ^ s)) < 0) { Exception(ExcOv); break; }
                    r[rd] = Sx32((uint)s);
                    break;
                }
            case OpSubu: r[rd] = Sx32((uint)r[rs] - (uint)r[rt]); break;
            case OpDadd:
                {
                    long a = (long)r[rs], b = (long)r[rt], s = unchecked(a + b);
                    if (((a ^ s) & (b ^ s)) < 0) { Exception(ExcOv); break; }
                    r[rd] = (ulong)s;
                    break;
                }
            case OpDaddu: r[rd] = r[rs] + r[rt]; break;
            case OpDsub:
                {
                    long a = (long)r[rs], b = (long)r[rt], s = unchecked(a - b);
                    if (((a ^ b) & (a ^ s)) < 0) { Exception(ExcOv); break; }
                    r[rd] = (ulong)s;
                    break;
                }
            case OpDsubu: r[rd] = r[rs] - r[rt]; break;
            case OpAnd: r[rd] = r[rs] & r[rt]; break;
            case OpOr: r[rd] = r[rs] | r[rt]; break;
            case OpXor: r[rd] = r[rs] ^ r[rt]; break;
            case OpNor: r[rd] = ~(r[rs] | r[rt]); break;
            case OpSlt: r[rd] = (long)r[rs] < (long)r[rt] ? 1UL : 0; break;
            case OpSltu: r[rd] = r[rs] < r[rt] ? 1UL : 0; break;

            case OpTge: Trap((long)r[rs] >= (long)r[rt]); break;
            case OpTgeu: Trap(r[rs] >= r[rt]); break;
            case OpTlt: Trap((long)r[rs] < (long)r[rt]); break;
            case OpTltu: Trap(r[rs] < r[rt]); break;
            case OpTeq: Trap(r[rs] == r[rt]); break;
            case OpTne: Trap(r[rs] != r[rt]); break;
            case OpTgei: Trap((long)r[rs] >= (long)imm); break;
            case OpTgeiu: Trap(r[rs] >= imm); break;
            case OpTlti: Trap((long)r[rs] < (long)imm); break;
            case OpTltiu: Trap(r[rs] < imm); break;
            case OpTeqi: Trap(r[rs] == imm); break;
            case OpTnei: Trap(r[rs] != imm); break;

            // ---------------------------------------------------------- branches
            case OpBltz: Branch((long)r[rs] < 0, instr); break;
            case OpBgez: Branch((long)r[rs] >= 0, instr); break;
            case OpBltzl: BranchLikely((long)r[rs] < 0, instr); break;
            case OpBgezl: BranchLikely((long)r[rs] >= 0, instr); break;
            case OpBltzal: { bool t = (long)r[rs] < 0; r[31] = SignExtend(Pc + 4); Branch(t, instr); break; }
            case OpBgezal: { bool t = (long)r[rs] >= 0; r[31] = SignExtend(Pc + 4); Branch(t, instr); break; }
            case OpBltzall: { bool t = (long)r[rs] < 0; r[31] = SignExtend(Pc + 4); BranchLikely(t, instr); break; }
            case OpBgezall: { bool t = (long)r[rs] >= 0; r[31] = SignExtend(Pc + 4); BranchLikely(t, instr); break; }
            case OpBeq: Branch(r[rs] == r[rt], instr); break;
            case OpBne: Branch(r[rs] != r[rt], instr); break;
            case OpBlez: Branch((long)r[rs] <= 0, instr); break;
            case OpBgtz: Branch((long)r[rs] > 0, instr); break;
            case OpBeql: BranchLikely(r[rs] == r[rt], instr); break;
            case OpBnel: BranchLikely(r[rs] != r[rt], instr); break;
            case OpBlezl: BranchLikely((long)r[rs] <= 0, instr); break;
            case OpBgtzl: BranchLikely((long)r[rs] > 0, instr); break;

            // ---------------------------------------------------------- immediates
            case OpAddi:
                {
                    int a = (int)(uint)r[rs], b = (int)(uint)imm, s = unchecked(a + b);
                    if (((a ^ s) & (b ^ s)) < 0) { Exception(ExcOv); break; }
                    r[rt] = Sx32((uint)s);
                    break;
                }
            case OpAddiu: r[rt] = Sx32((uint)r[rs] + (uint)imm); break;
            case OpDaddi:
                {
                    long a = (long)r[rs], b = (long)imm, s = unchecked(a + b);
                    if (((a ^ s) & (b ^ s)) < 0) { Exception(ExcOv); break; }
                    r[rt] = (ulong)s;
                    break;
                }
            case OpDaddiu: r[rt] = r[rs] + imm; break;
            case OpSlti: r[rt] = (long)r[rs] < (long)imm ? 1UL : 0; break;
            case OpSltiu: r[rt] = r[rs] < imm ? 1UL : 0; break;
            case OpAndi: r[rt] = r[rs] & (instr & 0xFFFF); break;
            case OpOri: r[rt] = r[rs] | (instr & 0xFFFF); break;
            case OpXori: r[rt] = r[rs] ^ (instr & 0xFFFF); break;
            case OpLui: r[rt] = Sx32(instr << 16); break;

            // ---------------------------------------------------------- coprocessors
            case OpCop0: Cop0(instr); break;
            case OpCop1: if (Cop1Usable()) Cop1(instr); break;
            case OpCop2:
                // no COP2 on the N64: usable (CU2 set) it does nothing, else the coprocessor is unusable
                if ((Status & (1u << 30)) == 0) Exception(ExcCpu, 2);
                break;

            // ---------------------------------------------------------- loads
            case OpLb: { if (Load8((uint)(r[rs] + imm), out uint v)) r[rt] = (ulong)(long)(sbyte)v; break; }
            case OpLbu: { if (Load8((uint)(r[rs] + imm), out uint v)) r[rt] = v; break; }
            case OpLh: { if (Load16((uint)(r[rs] + imm), out uint v)) r[rt] = (ulong)(long)(short)v; break; }
            case OpLhu: { if (Load16((uint)(r[rs] + imm), out uint v)) r[rt] = v; break; }
            case OpLw: { if (Load32((uint)(r[rs] + imm), out uint v)) r[rt] = Sx32(v); break; }
            case OpLwu: { if (Load32((uint)(r[rs] + imm), out uint v)) r[rt] = v; break; }
            case OpLd: { if (Load64((uint)(r[rs] + imm), out ulong v)) r[rt] = v; break; }
            case OpLl:
                {
                    uint va = (uint)(r[rs] + imm);
                    if (!Load32(va, out uint v)) break;
                    r[rt] = Sx32(v);
                    LlBit = true;
                    LlAddr = (Translate(va, false, out uint p) ? p : 0) >> 4;
                    break;
                }
            case OpLld:
                {
                    uint va = (uint)(r[rs] + imm);
                    if (!Load64(va, out ulong v)) break;
                    r[rt] = v;
                    LlBit = true;
                    LlAddr = (Translate(va, false, out uint p) ? p : 0) >> 4;
                    break;
                }
            case OpLwl:
                {
                    uint va = (uint)(r[rs] + imm);
                    if (!Load32Unaligned(va, out uint w)) break;
                    int sh = (int)(va & 3) * 8;
                    uint keep = sh == 0 ? 0 : (uint)r[rt] & ((1u << sh) - 1);
                    r[rt] = Sx32((w << sh) | keep);
                    break;
                }
            case OpLwr:
                {
                    uint va = (uint)(r[rs] + imm);
                    if (!Load32Unaligned(va, out uint w)) break;
                    int sh = (int)(3 - (va & 3)) * 8;
                    uint mask = sh == 0 ? 0xFFFFFFFF : 0xFFFFFFFFu >> sh;
                    uint v = ((uint)r[rt] & ~mask) | (w >> sh);
                    // a full word (address ending in 3) is sign-extended; otherwise the upper 32 bits are kept (VR4300 manual, LWR)
                    r[rt] = (va & 3) == 3 ? Sx32(v) : (r[rt] & 0xFFFFFFFF00000000UL) | v;
                    break;
                }
            case OpLdl:
                {
                    uint va = (uint)(r[rs] + imm);
                    if (!Load64Unaligned(va, out ulong w)) break;
                    int sh = (int)(va & 7) * 8;
                    ulong keep = sh == 0 ? 0 : r[rt] & ((1UL << sh) - 1);
                    r[rt] = (w << sh) | keep;
                    break;
                }
            case OpLdr:
                {
                    uint va = (uint)(r[rs] + imm);
                    if (!Load64Unaligned(va, out ulong w)) break;
                    int sh = (int)(7 - (va & 7)) * 8;
                    ulong mask = sh == 0 ? ulong.MaxValue : ulong.MaxValue >> sh;
                    r[rt] = (r[rt] & ~mask) | (w >> sh);
                    break;
                }

            // ---------------------------------------------------------- stores
            case OpSb: Store8((uint)(r[rs] + imm), (uint)r[rt]); break;
            case OpSh: Store16((uint)(r[rs] + imm), (uint)r[rt]); break;
            case OpSw: Store32((uint)(r[rs] + imm), (uint)r[rt]); break;
            case OpSd: Store64((uint)(r[rs] + imm), r[rt]); break;
            case OpSc:
                {
                    uint va = (uint)(r[rs] + imm);
                    if (LlBit) { if (!Store32(va, (uint)r[rt])) break; }
                    else if ((va & 3) != 0) { AddressError(va, true); break; }
                    r[rt] = LlBit ? 1UL : 0;
                    break;
                }
            case OpScd:
                {
                    uint va = (uint)(r[rs] + imm);
                    if (LlBit) { if (!Store64(va, r[rt])) break; }
                    else if ((va & 7) != 0) { AddressError(va, true); break; }
                    r[rt] = LlBit ? 1UL : 0;
                    break;
                }
            case OpSwl:
                {
                    uint va = (uint)(r[rs] + imm);
                    int sh = (int)(va & 3) * 8;
                    StoreMasked(va & ~3u, (uint)r[rt] >> sh, 0xFFFFFFFFu >> sh, 4);
                    break;
                }
            case OpSwr:
                {
                    uint va = (uint)(r[rs] + imm);
                    int sh = (int)(3 - (va & 3)) * 8;
                    StoreMasked(va & ~3u, (uint)r[rt] << sh, 0xFFFFFFFFu << sh, 4);
                    break;
                }
            case OpSdl:
                {
                    uint va = (uint)(r[rs] + imm);
                    int sh = (int)(va & 7) * 8;
                    StoreMasked64(va & ~7u, r[rt] >> sh, ulong.MaxValue >> sh);
                    break;
                }
            case OpSdr:
                {
                    uint va = (uint)(r[rs] + imm);
                    int sh = (int)(7 - (va & 7)) * 8;
                    StoreMasked64(va & ~7u, r[rt] << sh, ulong.MaxValue << sh);
                    break;
                }

            case OpCache: _m.Cycles += 1; break; // the caches are not modelled: memory stays coherent

            case OpLwc1: if (Cop1Usable()) Lwc1(instr); break;
            case OpLdc1: if (Cop1Usable()) Ldc1(instr); break;
            case OpSwc1: if (Cop1Usable()) Swc1(instr); break;
            case OpSdc1: if (Cop1Usable()) Sdc1(instr); break;

            default: Exception(ExcRi); break;
        }
    }

    bool Load32Unaligned(uint va, out uint w) => Load32(va & ~3u, out w);
    bool Load64Unaligned(uint va, out ulong w) => Load64(va & ~7u, out w);

    void StoreMasked64(uint va, ulong v, ulong mask)
    {
        if ((uint)(mask >> 32) != 0 && !StoreMasked(va, (uint)(v >> 32), (uint)(mask >> 32), 4)) return;
        if ((uint)mask != 0) StoreMasked(va + 4, (uint)v, (uint)mask, 4);
    }

    void Cop0(uint instr)
    {
        if ((Status & (1u << 28)) == 0 && (Status & 0x18) != 0 && (Status & 6) == 0) { Exception(ExcCpu, 0); return; }
        int rt = (int)(instr >> 16) & 31, rd = (int)(instr >> 11) & 31;
        switch ((instr >> 21) & 31)
        {
            case 0: R[rt] = Sx32(ReadCop0(rd)); break;          // MFC0
            case 1: R[rt] = ReadCop0(rd); break;                // DMFC0
            case 4: WriteCop0(rd, Sx32(R[rt])); break;          // MTC0
            case 5: WriteCop0(rd, R[rt]); break;                // DMTC0
            case 16:
                switch (instr & 0x3F)
                {
                    case 0x01: TlbRead(); break;                // TLBR
                    case 0x02: TlbWrite((int)Index); break;     // TLBWI
                    case 0x06: TlbWrite((int)Random); break;    // TLBWR
                    case 0x08: TlbProbe(); break;               // TLBP
                    case 0x18:                                  // ERET (no delay slot)
                        if ((Status & StatusErl) != 0) { Pc = (uint)ErrorEpc; Status &= ~StatusErl; }
                        else { Pc = (uint)Epc; Status &= ~StatusExl; }
                        NextPc = Pc + 4;
                        LlBit = false;
                        UpdateIrq();
                        break;
                    default: Exception(ExcRi); break;
                }
                break;
            default: Exception(ExcRi); break;
        }
    }
}
