using static Feasibility.UopKind;

namespace Feasibility;

/// <summary>Which MIPS: the PS1's R3000A (MIPS I, 32-bit, load delay slot), the N64's VR4300 (MIPS III, 64-bit, double FPU)
/// or the PS2 EE's R5900 (MIPS III/IV subset, 128-bit MMI, single FPU, VU0 macro mode).</summary>
public enum MipsVariant { R3000A, Vr4300, R5900 }

/// <summary>
/// MIPS decoder for the instructions the generated programs use (and the common rest of the integer set). Encodings: the
/// MIPS I-IV ISA as published by MIPS (R3000 / R4000 user's manuals); the R5900 MMI, LQ/SQ and COP2 macro encodings as given
/// in Sony's EE Core instruction set manual, where this subset follows my reading of it (unverified bit for bit; the
/// programs are produced by the matching encoder, so the cost measured does not depend on it). Timing: one cycle per
/// instruction, the documented multiply / divide latencies through HI/LO, divide and FPU divide cycles; no cache model.
/// </summary>
public sealed class MipsIsa : Isa
{
    public readonly MipsVariant Variant;

    public MipsIsa(MipsVariant v) => Variant = v;

    public override string Name => Variant switch { MipsVariant.R3000A => "R3000A", MipsVariant.Vr4300 => "VR4300", _ => "R5900" };
    public override bool BigEndian => Variant == MipsVariant.Vr4300;
    public override bool LoadDelay => Variant == MipsVariant.R3000A;

    static int R(uint i) => i == 0 ? Reg.Zero : (int)i;

    int MulLatency => Variant switch { MipsVariant.R3000A => 9, MipsVariant.Vr4300 => 5, _ => 4 };
    int DivLatency => Variant switch { MipsVariant.R3000A => 36, MipsVariant.Vr4300 => 37, _ => 37 };

    const UopFlags W = UopFlags.W32 | UopFlags.SExt;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public override void Decode(GuestBus bus, uint pc, Uop[] buf, int at, out DecodedInstr ins)
    {
        uint w = bus.Fetch32(pc);
        uint op = w >> 26, rs = (w >> 21) & 31, rt = (w >> 16) & 31, rd = (w >> 11) & 31, sa = (w >> 6) & 31, fn = w & 63;
        long simm = (short)w;
        long uimm = w & 0xFFFF;
        var e = new Emitter(buf, at);
        int cycles = 1;
        bool branch = false;
        UopFlags ld = UopFlags.None;
        if (LoadDelay) ld = UopFlags.Delayed;
        bool x64 = Variant != MipsVariant.R3000A;
        switch (op)
        {
            case 0:
                switch (fn)
                {
                    case 0: if (rd != 0) e.Add(Uop.Make(Shl, (int)rd, R(rt), imm: sa, f: W | UopFlags.Imm)); break;
                    case 2: if (rd != 0) e.Add(Uop.Make(Shr, (int)rd, R(rt), imm: sa, f: W | UopFlags.Imm)); break;
                    case 3: if (rd != 0) e.Add(Uop.Make(Sar, (int)rd, R(rt), imm: sa, f: W | UopFlags.Imm)); break;
                    case 4: if (rd != 0) e.Add(Uop.Make(Shl, (int)rd, R(rt), R(rs), f: W)); break;
                    case 6: if (rd != 0) e.Add(Uop.Make(Shr, (int)rd, R(rt), R(rs), f: W)); break;
                    case 7: if (rd != 0) e.Add(Uop.Make(Sar, (int)rd, R(rt), R(rs), f: W)); break;
                    case 8:
                        e.Add(Uop.Make(Mov, Reg.T0, R(rs)));
                        e.Add(Uop.Make(JumpReg, 0, Reg.T0));
                        branch = true;
                        break;
                    case 9:
                        e.Add(Uop.Make(Mov, Reg.T0, R(rs)));
                        if (rd != 0) e.Add(Uop.Make(LoadImm, (int)rd, imm: (int)(pc + 8)));
                        e.Add(Uop.Make(JumpReg, 0, Reg.T0));
                        branch = true;
                        break;
                    case 16: if (rd != 0) { e.Add(Uop.Make(WaitHiLo)); e.Add(Uop.Make(Mov, (int)rd, Reg.Hi)); } break;
                    case 17: e.Add(Uop.Make(Mov, Reg.Hi, R(rs))); break;
                    case 18: if (rd != 0) { e.Add(Uop.Make(WaitHiLo)); e.Add(Uop.Make(Mov, (int)rd, Reg.Lo)); } break;
                    case 19: e.Add(Uop.Make(Mov, Reg.Lo, R(rs))); break;
                    case 24: e.Add(Uop.Make(MulHiLo, 0, R(rs), R(rt), imm: MulLatency, f: UopFlags.Signed)); break;
                    case 25: e.Add(Uop.Make(MulHiLo, 0, R(rs), R(rt), imm: MulLatency)); break;
                    case 26: e.Add(Uop.Make(DivHiLo, 0, R(rs), R(rt), imm: DivLatency, f: UopFlags.Signed)); break;
                    case 27: e.Add(Uop.Make(DivHiLo, 0, R(rs), R(rt), imm: DivLatency)); break;
                    case 32 or 33: if (rd != 0) e.Add(Uop.Make(Add, (int)rd, R(rs), R(rt), f: W)); break;
                    case 34 or 35: if (rd != 0) e.Add(Uop.Make(Sub, (int)rd, R(rs), R(rt), f: W)); break;
                    case 36: if (rd != 0) e.Add(Uop.Make(And, (int)rd, R(rs), R(rt))); break;
                    case 37: if (rd != 0) e.Add(Uop.Make(Or, (int)rd, R(rs), R(rt))); break;
                    case 38: if (rd != 0) e.Add(Uop.Make(Xor, (int)rd, R(rs), R(rt))); break;
                    case 39: if (rd != 0) e.Add(Uop.Make(Nor, (int)rd, R(rs), R(rt))); break;
                    case 42: if (rd != 0) e.Add(Uop.Make(SltS, (int)rd, R(rs), R(rt))); break;
                    case 43: if (rd != 0) e.Add(Uop.Make(SltU, (int)rd, R(rs), R(rt))); break;
                    case 45 when x64: if (rd != 0) e.Add(Uop.Make(Add, (int)rd, R(rs), R(rt))); break;
                    case 47 when x64: if (rd != 0) e.Add(Uop.Make(Sub, (int)rd, R(rs), R(rt))); break;
                    case 56 when x64: if (rd != 0) e.Add(Uop.Make(Shl, (int)rd, R(rt), imm: sa, f: UopFlags.Imm)); break;
                    case 58 when x64: if (rd != 0) e.Add(Uop.Make(Shr, (int)rd, R(rt), imm: sa, f: UopFlags.Imm)); break;
                    case 59 when x64: if (rd != 0) e.Add(Uop.Make(Sar, (int)rd, R(rt), imm: sa, f: UopFlags.Imm)); break;
                    case 60 when x64: if (rd != 0) e.Add(Uop.Make(Shl, (int)rd, R(rt), imm: sa + 32, f: UopFlags.Imm)); break;
                    case 62 when x64: if (rd != 0) e.Add(Uop.Make(Shr, (int)rd, R(rt), imm: sa + 32, f: UopFlags.Imm)); break;
                    case 63 when x64: if (rd != 0) e.Add(Uop.Make(Sar, (int)rd, R(rt), imm: sa + 32, f: UopFlags.Imm)); break;
                    default: Unknown++; break;
                }
                break;
            case 1:
                e.Add(Uop.Make(EvalCond, Reg.T0, R(rs), cond: (rt & 1) == 0 ? Cmp.Ltz : Cmp.Gez));
                e.Add(Uop.Make(BranchIf, 0, Reg.T0, imm: pc + 4 + (simm << 2)));
                branch = true;
                break;
            case 2 or 3:
                if (op == 3) e.Add(Uop.Make(LoadImm, 31, imm: (int)(pc + 8)));
                e.Add(Uop.Make(Jump, imm: ((pc + 4) & 0xF0000000) | ((w & 0x03FFFFFF) << 2)));
                branch = true;
                break;
            case 4 or 5 or 6 or 7:
                e.Add(Uop.Make(EvalCond, Reg.T0, R(rs), R(rt), cond: op switch { 4 => Cmp.Eq, 5 => Cmp.Ne, 6 => Cmp.Lez, _ => Cmp.Gtz }));
                e.Add(Uop.Make(BranchIf, 0, Reg.T0, imm: pc + 4 + (simm << 2)));
                branch = true;
                break;
            case 8 or 9: if (rt != 0) e.Add(Uop.Make(Add, (int)rt, R(rs), imm: simm, f: W | UopFlags.Imm)); break;
            case 10: if (rt != 0) e.Add(Uop.Make(SltS, (int)rt, R(rs), imm: simm, f: UopFlags.Imm)); break;
            case 11: if (rt != 0) e.Add(Uop.Make(SltU, (int)rt, R(rs), imm: simm, f: UopFlags.Imm)); break;
            case 12: if (rt != 0) e.Add(Uop.Make(And, (int)rt, R(rs), imm: uimm, f: UopFlags.Imm)); break;
            case 13: if (rt != 0) e.Add(Uop.Make(Or, (int)rt, R(rs), imm: uimm, f: UopFlags.Imm)); break;
            case 14: if (rt != 0) e.Add(Uop.Make(Xor, (int)rt, R(rs), imm: uimm, f: UopFlags.Imm)); break;
            case 15: if (rt != 0) e.Add(Uop.Make(LoadImm, (int)rt, imm: (int)(uimm << 16))); break;
            case 25 when x64: if (rt != 0) e.Add(Uop.Make(Add, (int)rt, R(rs), imm: simm, f: UopFlags.Imm)); break;
            case 17: DecodeCop1(ref e, w, rs, rt, ref cycles); break;
            case 18 when Variant == MipsVariant.R5900 && (w & (1u << 25)) != 0:
            {
                int ft = (int)rt, fs = (int)rd, fd = (int)sa;
                switch (fn)
                {
                    case 0x28: e.Add(Uop.Make(VAdd, fd, fs, ft)); break;
                    case 0x2C: e.Add(Uop.Make(VSub, fd, fs, ft)); break;
                    case 0x2A: e.Add(Uop.Make(VMul, fd, fs, ft)); break;
                    case 0x29: e.Add(Uop.Make(VMadd, fd, fs, ft, c: Reg.Acc)); break;
                    case >= 0x3C: e.Add(Uop.Make(VMulAcc, 0, fs, ft, c: Reg.Acc)); break;
                    default: Unknown++; break;
                }
                break;
            }
            case 28 when Variant == MipsVariant.R5900:
            {
                var k = (fn, sa) switch
                {
                    (0x08, 0x00) => QAddW, (0x08, 0x01) => QSubW, (0x09, 0x12) => QAnd, (0x09, 0x13) => QXor, (0x29, 0x12) => QOr,
                    _ => Nop,
                };
                if (k == Nop) Unknown++;
                else e.Add(Uop.Make(k, rd == 0 ? Reg.Zero : (int)rd, R(rs), R(rt)));
                break;
            }
            case 30 when Variant == MipsVariant.R5900: e.Add(Uop.Make(LoadQ, rt == 0 ? Reg.Zero : (int)rt, R(rs), imm: simm, size: 16)); break;
            case 31 when Variant == MipsVariant.R5900: e.Add(Uop.Make(StoreQ, R(rt), R(rs), imm: simm, size: 16)); break;
            case 32: if (rt != 0) e.Add(Uop.Make(Load, (int)rt, R(rs), imm: simm, size: 1, f: UopFlags.Signed | ld)); break;
            case 33: if (rt != 0) e.Add(Uop.Make(Load, (int)rt, R(rs), imm: simm, size: 2, f: UopFlags.Signed | ld)); break;
            case 35: if (rt != 0) e.Add(Uop.Make(Load, (int)rt, R(rs), imm: simm, size: 4, f: UopFlags.Signed | ld)); break;
            case 36: if (rt != 0) e.Add(Uop.Make(Load, (int)rt, R(rs), imm: simm, size: 1, f: ld)); break;
            case 37: if (rt != 0) e.Add(Uop.Make(Load, (int)rt, R(rs), imm: simm, size: 2, f: ld)); break;
            case 39 when x64: if (rt != 0) e.Add(Uop.Make(Load, (int)rt, R(rs), imm: simm, size: 4)); break;
            case 55 when x64: if (rt != 0) e.Add(Uop.Make(Load, (int)rt, R(rs), imm: simm, size: 8)); break;
            case 40: e.Add(Uop.Make(Store, R(rt), R(rs), imm: simm, size: 1)); break;
            case 41: e.Add(Uop.Make(Store, R(rt), R(rs), imm: simm, size: 2)); break;
            case 43: e.Add(Uop.Make(Store, R(rt), R(rs), imm: simm, size: 4)); break;
            case 63 when x64: e.Add(Uop.Make(Store, R(rt), R(rs), imm: simm, size: 8)); break;
            case 49:
                e.Add(Variant == MipsVariant.R5900 ? Uop.Make(LoadS, (int)rt, R(rs), imm: simm) : Uop.Make(LoadF, (int)rt, R(rs), imm: simm, size: 4));
                break;
            case 57:
                e.Add(Variant == MipsVariant.R5900 ? Uop.Make(StoreS, (int)rt, R(rs), imm: simm) : Uop.Make(StoreF, (int)rt, R(rs), imm: simm, size: 4));
                break;
            case 53 when Variant == MipsVariant.Vr4300: e.Add(Uop.Make(LoadF, (int)rt, R(rs), imm: simm, size: 8)); break;
            case 61 when Variant == MipsVariant.Vr4300: e.Add(Uop.Make(StoreF, (int)rt, R(rs), imm: simm, size: 8)); break;
            case 54 when Variant == MipsVariant.R5900: e.Add(Uop.Make(LoadV, (int)rt, R(rs), imm: simm)); break;
            case 62 when Variant == MipsVariant.R5900: e.Add(Uop.Make(StoreV, (int)rt, R(rs), imm: simm)); break;
            default: Unknown++; break;
        }
        e.Finish(out ins, 4, cycles, branch, branch);
    }

    void DecodeCop1(ref Emitter e, uint w, uint fmt, uint ft, ref int cycles)
    {
        int fs = (int)((w >> 11) & 31), fd = (int)((w >> 6) & 31), t = (int)ft;
        uint fn = w & 63;
        if (Variant == MipsVariant.R5900)
        {
            if (fmt != 16) { Unknown++; return; }
            switch (fn)
            {
                case 0: e.Add(Uop.Make(SAdd, fd, fs, t)); break;
                case 1: e.Add(Uop.Make(SSub, fd, fs, t)); break;
                case 2: e.Add(Uop.Make(SMul, fd, fs, t)); break;
                case 3: e.Add(Uop.Make(SDiv, fd, fs, t)); cycles = 8; break;
                case 6: e.Add(Uop.Make(SMov, fd, fs)); break;
                case 0x1A: e.Add(Uop.Make(SMul, Reg.Acc, fs, t)); break;
                case 0x1C: e.Add(Uop.Make(SMadd, fd, fs, t, c: Reg.Acc)); break;
                default: Unknown++; break;
            }
            return;
        }
        if (Variant == MipsVariant.R3000A || (fmt != 16 && fmt != 17)) { Unknown++; return; }
        var single = fmt == 16 ? UopFlags.Single : UopFlags.None;
        switch (fn)
        {
            case 0: e.Add(Uop.Make(FAdd, fd, fs, t, f: single)); break;
            case 1: e.Add(Uop.Make(FSub, fd, fs, t, f: single)); break;
            case 2: e.Add(Uop.Make(FMul, fd, fs, t, f: single)); cycles = fmt == 16 ? 3 : 6; break;
            case 3: e.Add(Uop.Make(FDiv, fd, fs, t, f: single)); cycles = fmt == 16 ? 29 : 58; break;
            case 6: e.Add(Uop.Make(FMov, fd, fs)); break;
            case 7: e.Add(Uop.Make(FNeg, fd, fs)); break;
            default: Unknown++; break;
        }
    }
}
