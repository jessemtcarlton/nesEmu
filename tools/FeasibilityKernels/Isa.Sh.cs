using static Feasibility.UopKind;

namespace Feasibility;

/// <summary>
/// SuperH decoder: the SH-2 integer subset the programs use (Hitachi SH-1/SH-2 programming manual encodings) and, for the
/// SH-4, its single-precision FPU including FMAC, FIPR and FTRV (Hitachi SH-4 programming manual; PR = SZ = 0). Timing: one
/// cycle per instruction; BT / BF taken 3 (BT/S, BF/S 2), BRA / BSR / JMP / JSR / RTS 2, MUL.L 2, FDIV 10 on the SH-4; the
/// SH-4's dual issue is not modelled (the requirement below counts it as an instruction rate instead).
/// </summary>
public sealed class ShIsa : Isa
{
    public readonly bool Sh4;

    public ShIsa(bool sh4) => Sh4 = sh4;

    public override string Name => Sh4 ? "SH-4" : "SH-2";
    public override bool BigEndian => true;

    const UopFlags W = UopFlags.W32;
    const UopFlags WI = UopFlags.W32 | UopFlags.Imm;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public override void Decode(GuestBus bus, uint pc, Uop[] buf, int at, out DecodedInstr ins)
    {
        uint w = bus.Fetch16(pc);
        int n = (int)(w >> 8) & 15, m = (int)(w >> 4) & 15;
        uint lo4 = w & 15, lo8 = w & 0xFF;
        var e = new Emitter(buf, at);
        int cycles = 1;
        bool branch = false, delay = false;
        switch (w >> 12)
        {
            case 0x0:
                if (lo4 == 7) { e.Add(Uop.Make(MulLo, Reg.Macl, n, m, f: W)); cycles = 2; }
                else if (w == 0x0009) { }
                else if (w == 0x000B)
                {
                    e.Add(Uop.Make(Mov, Reg.T0, Reg.Link));
                    e.Add(Uop.Make(JumpReg, 0, Reg.T0));
                    branch = delay = true;
                    cycles = 2;
                }
                else if (lo8 == 0x1A) e.Add(Uop.Make(Mov, n, Reg.Macl));
                else Unknown++;
                break;
            case 0x1: e.Add(Uop.Make(Store, m, n, imm: (w & 15) * 4, size: 4)); break;
            case 0x2:
                switch (lo4)
                {
                    case 0: e.Add(Uop.Make(Store, m, n, imm: 0, size: 1)); break;
                    case 1: e.Add(Uop.Make(Store, m, n, imm: 0, size: 2)); break;
                    case 2: e.Add(Uop.Make(Store, m, n, imm: 0, size: 4)); break;
                    case 6: e.Add(Uop.Make(Store, m, n, imm: -4, size: 4, f: UopFlags.Update)); break;
                    case 8: e.Add(Uop.Make(SetT, 0, n, m, cond: Cmp.Tst)); break;
                    case 9: e.Add(Uop.Make(And, n, n, m)); break;
                    case 0xA: e.Add(Uop.Make(Xor, n, n, m)); break;
                    case 0xB: e.Add(Uop.Make(Or, n, n, m)); break;
                    default: Unknown++; break;
                }
                break;
            case 0x3:
                switch (lo4)
                {
                    case 0: e.Add(Uop.Make(SetT, 0, n, m, cond: Cmp.Eq)); break;
                    case 2: e.Add(Uop.Make(SetT, 0, n, m, cond: Cmp.Hs)); break;
                    case 3: e.Add(Uop.Make(SetT, 0, n, m, cond: Cmp.Ge)); break;
                    case 6: e.Add(Uop.Make(SetT, 0, n, m, cond: Cmp.Hi)); break;
                    case 7: e.Add(Uop.Make(SetT, 0, n, m, cond: Cmp.Gt)); break;
                    case 8: e.Add(Uop.Make(Sub, n, n, m, f: W)); break;
                    case 0xC: e.Add(Uop.Make(Add, n, n, m, f: W)); break;
                    default: Unknown++; break;
                }
                break;
            case 0x4:
                switch (lo8)
                {
                    case 0x00: e.Add(Uop.Make(Shr, Reg.T, n, imm: 31, f: WI)); e.Add(Uop.Make(Shl, n, n, imm: 1, f: WI)); break;
                    case 0x01: e.Add(Uop.Make(And, Reg.T, n, imm: 1, f: WI)); e.Add(Uop.Make(Shr, n, n, imm: 1, f: WI)); break;
                    case 0x21: e.Add(Uop.Make(And, Reg.T, n, imm: 1, f: WI)); e.Add(Uop.Make(Sar, n, n, imm: 1, f: WI)); break;
                    case 0x08: e.Add(Uop.Make(Shl, n, n, imm: 2, f: WI)); break;
                    case 0x09: e.Add(Uop.Make(Shr, n, n, imm: 2, f: WI)); break;
                    case 0x18: e.Add(Uop.Make(Shl, n, n, imm: 8, f: WI)); break;
                    case 0x19: e.Add(Uop.Make(Shr, n, n, imm: 8, f: WI)); break;
                    case 0x28: e.Add(Uop.Make(Shl, n, n, imm: 16, f: WI)); break;
                    case 0x29: e.Add(Uop.Make(Shr, n, n, imm: 16, f: WI)); break;
                    case 0x10:
                        e.Add(Uop.Make(Sub, n, n, imm: 1, f: WI));
                        e.Add(Uop.Make(SetT, 0, n, imm: 0, f: UopFlags.Imm, cond: Cmp.Eq));
                        break;
                    case 0x2B or 0x0B:
                        e.Add(Uop.Make(Mov, Reg.T0, n));
                        if (lo8 == 0x0B) e.Add(Uop.Make(LoadImm, Reg.Link, imm: pc + 4));
                        e.Add(Uop.Make(JumpReg, 0, Reg.T0));
                        branch = delay = true;
                        cycles = 2;
                        break;
                    default: Unknown++; break;
                }
                break;
            case 0x5: e.Add(Uop.Make(Load, n, m, imm: (w & 15) * 4, size: 4, f: UopFlags.Signed)); break;
            case 0x6:
                switch (lo4)
                {
                    case 0: e.Add(Uop.Make(Load, n, m, size: 1, f: UopFlags.Signed)); break;
                    case 1: e.Add(Uop.Make(Load, n, m, size: 2, f: UopFlags.Signed)); break;
                    case 2: e.Add(Uop.Make(Load, n, m, size: 4, f: UopFlags.Signed)); break;
                    case 3: e.Add(Uop.Make(Mov, n, m)); break;
                    case 6: e.Add(Uop.Make(Load, n, m, size: 4, f: UopFlags.Signed | UopFlags.PostInc)); break;
                    case 7: e.Add(Uop.Make(Not, n, m, f: W)); break;
                    case 0xB: e.Add(Uop.Make(Neg, n, m, f: W)); break;
                    case 0xC: e.Add(Uop.Make(And, n, m, imm: 0xFF, f: WI)); break;
                    case 0xD: e.Add(Uop.Make(And, n, m, imm: 0xFFFF, f: WI)); break;
                    case 0xE: e.Add(Uop.Make(Shl, Reg.T1, m, imm: 24, f: WI)); e.Add(Uop.Make(Sar, n, Reg.T1, imm: 24, f: WI)); break;
                    case 0xF: e.Add(Uop.Make(Shl, Reg.T1, m, imm: 16, f: WI)); e.Add(Uop.Make(Sar, n, Reg.T1, imm: 16, f: WI)); break;
                    default: Unknown++; break;
                }
                break;
            case 0x7: e.Add(Uop.Make(Add, n, n, imm: (sbyte)lo8, f: WI)); break;
            case 0x8:
            {
                uint target = pc + 4 + (uint)((sbyte)lo8 * 2);
                switch (n)
                {
                    case 0x9 or 0xB or 0xD or 0xF:
                        e.Add(Uop.Make(EvalCond, Reg.T0, cond: n is 0x9 or 0xD ? Cmp.TSet : Cmp.TClr));
                        e.Add(Uop.Make(BranchIf, 0, Reg.T0, imm: target, size: n is 0x9 or 0xB ? 2 : 1));
                        branch = true;
                        delay = n is 0xD or 0xF;
                        break;
                    default: Unknown++; break;
                }
                break;
            }
            case 0x9: e.Add(Uop.Make(Load, n, Reg.Zero, imm: pc + 4 + lo8 * 2, size: 2, f: UopFlags.Signed)); break;
            case 0xA or 0xB:
            {
                int disp = (int)(w & 0xFFF);
                if (disp >= 0x800) disp -= 0x1000;
                if (w >> 12 == 0xB) e.Add(Uop.Make(LoadImm, Reg.Link, imm: pc + 4));
                e.Add(Uop.Make(Jump, imm: (uint)(pc + 4 + disp * 2)));
                branch = delay = true;
                cycles = 2;
                break;
            }
            case 0xC:
                switch (n)
                {
                    case 8: e.Add(Uop.Make(SetT, 0, 0, imm: lo8, f: UopFlags.Imm, cond: Cmp.Tst)); break;
                    case 9: e.Add(Uop.Make(And, 0, 0, imm: lo8, f: WI)); break;
                    case 0xA: e.Add(Uop.Make(Xor, 0, 0, imm: lo8, f: WI)); break;
                    case 0xB: e.Add(Uop.Make(Or, 0, 0, imm: lo8, f: WI)); break;
                    default: Unknown++; break;
                }
                break;
            case 0xD: e.Add(Uop.Make(Load, n, Reg.Zero, imm: (pc & ~3u) + 4 + lo8 * 4, size: 4, f: UopFlags.Signed)); break;
            case 0xE: e.Add(Uop.Make(LoadImm, n, imm: (uint)(sbyte)lo8)); break;
            case 0xF when Sh4:
                switch (lo4)
                {
                    case 0: e.Add(Uop.Make(SAdd, n, n, m)); break;
                    case 1: e.Add(Uop.Make(SSub, n, n, m)); break;
                    case 2: e.Add(Uop.Make(SMul, n, n, m)); break;
                    case 3: e.Add(Uop.Make(SDiv, n, n, m)); cycles = 10; break;
                    case 6: e.Add(Uop.Make(LoadS, n, m, 0, f: UopFlags.Indexed)); break;
                    case 7: e.Add(Uop.Make(StoreS, m, n, 0, f: UopFlags.Indexed)); break;
                    case 8: e.Add(Uop.Make(LoadS, n, m)); break;
                    case 9: e.Add(Uop.Make(LoadS, n, m, size: 4, f: UopFlags.PostInc)); break;
                    case 0xA: e.Add(Uop.Make(StoreS, m, n)); break;
                    case 0xB: e.Add(Uop.Make(StoreS, m, n, imm: -4, f: UopFlags.Update)); break;
                    case 0xC: e.Add(Uop.Make(SMov, n, m)); break;
                    case 0xE: e.Add(Uop.Make(SMadd, n, 0, m, c: n)); break;
                    case 0xD when lo8 == 0xED: e.Add(Uop.Make(SFipr, (n & 0xC) + 3, (n & 3) * 4, n & 0xC)); break;
                    case 0xD when (w & 0x3FF) == 0x1FD: e.Add(Uop.Make(SFtrv, n & 0xC)); break;
                    default: Unknown++; break;
                }
                break;
            default: Unknown++; break;
        }
        e.Finish(out ins, 2, cycles, branch, delay);
    }
}
