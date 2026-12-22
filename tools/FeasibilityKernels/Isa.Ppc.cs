using static Feasibility.UopKind;

namespace Feasibility;

/// <summary>
/// PowerPC 750 / Gekko decoder (32-bit user-mode subset): integer arithmetic and logic, rlwinm, compares into CR, bc / b /
/// blr / bctr, the D-form and indexed loads and stores, single and double FP arithmetic and the Gekko paired-single
/// arithmetic and quantised loads / stores. Encodings: IBM's PowerPC Microprocessor Family programming environments manual
/// and the 750 user's manual; the paired-single and psq encodings as published for Gekko (IBM Gekko user's manual). Timing:
/// one cycle per instruction (the 750 issues two but sustains about one in typical code), mullw 4, divw 19, fdivs 17,
/// fdiv 31.
/// </summary>
public sealed class PpcIsa : Isa
{
    public override string Name => "Gekko";
    public override bool BigEndian => true;

    const UopFlags W = UopFlags.W32;

    static int A0(uint ra) => ra == 0 ? Reg.Zero : (int)ra;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public override void Decode(GuestBus bus, uint pc, Uop[] buf, int at, out DecodedInstr ins)
    {
        uint w = bus.Fetch32(pc);
        uint op = w >> 26, d = (w >> 21) & 31, a = (w >> 16) & 31, b = (w >> 11) & 31, c = (w >> 6) & 31;
        long simm = (short)w;
        long uimm = w & 0xFFFF;
        bool rc = (w & 1) != 0;
        var e = new Emitter(buf, at);
        int cycles = 1;
        bool branch = false;
        int recordReg = -1;
        switch (op)
        {
            case 4:
            {
                uint xo = (w >> 1) & 31;
                switch (xo)
                {
                    case 21: e.Add(Uop.Make(PAdd, (int)d, (int)a, (int)b)); break;
                    case 20: e.Add(Uop.Make(PSub, (int)d, (int)a, (int)b)); break;
                    case 25: e.Add(Uop.Make(PMul, (int)d, (int)a, (int)c)); break;
                    case 29: e.Add(Uop.Make(PMadd, (int)d, (int)a, (int)c, c: (int)b)); break;
                    default: Unknown++; break;
                }
                break;
            }
            case 7: e.Add(Uop.Make(MulLo, (int)d, (int)a, imm: simm, f: W | UopFlags.Imm)); cycles = 3; break;
            case 8:
                e.Add(Uop.Make(LoadImm, Reg.T0, imm: (uint)simm));
                e.Add(Uop.Make(Sub, (int)d, Reg.T0, (int)a, f: W));
                break;
            case 10: e.Add(Uop.Make(CmpCr, 0, (int)a, imm: uimm, f: UopFlags.Imm, size: (int)(d >> 2), cond: Cmp.Hi)); break;
            case 11: e.Add(Uop.Make(CmpCr, 0, (int)a, imm: (uint)simm, f: UopFlags.Imm, size: (int)(d >> 2))); break;
            case 14: e.Add(Uop.Make(Add, (int)d, A0(a), imm: simm, f: W | UopFlags.Imm)); break;
            case 15: e.Add(Uop.Make(Add, (int)d, A0(a), imm: simm << 16, f: W | UopFlags.Imm)); break;
            case 16:
            {
                uint bo = d, bi = a;
                long target = pc + (long)(short)(w & 0xFFFC);
                if ((w & 1) != 0) e.Add(Uop.Make(LoadImm, Reg.Link, imm: pc + 4));
                if ((bo & 0x14) == 0x14) e.Add(Uop.Make(Jump, imm: target));
                else
                {
                    if ((bo & 4) == 0)
                    {
                        e.Add(Uop.Make(Sub, Reg.Ctr, Reg.Ctr, imm: 1, f: W | UopFlags.Imm));
                        e.Add(Uop.Make(EvalCond, Reg.T0, Reg.Ctr, cond: Cmp.Nz));
                    }
                    else e.Add(Uop.Make(EvalCond, Reg.T0, imm: bi, cond: (bo & 8) != 0 ? Cmp.CrSet : Cmp.CrClr));
                    e.Add(Uop.Make(BranchIf, 0, Reg.T0, imm: target));
                }
                branch = true;
                break;
            }
            case 18:
            {
                long li = (w & 0x03FFFFFC) | ((w & 0x02000000) != 0 ? unchecked((long)0xFFFFFFFFFC000000) : 0);
                if ((w & 1) != 0) e.Add(Uop.Make(LoadImm, Reg.Link, imm: pc + 4));
                e.Add(Uop.Make(Jump, imm: (uint)(pc + li)));
                branch = true;
                break;
            }
            case 19:
            {
                uint xo = (w >> 1) & 0x3FF;
                if (xo is 16 or 528 && (d & 0x14) == 0x14)
                {
                    e.Add(Uop.Make(Mov, Reg.T0, xo == 16 ? Reg.Link : Reg.Ctr));
                    if ((w & 1) != 0) e.Add(Uop.Make(LoadImm, Reg.Link, imm: pc + 4));
                    e.Add(Uop.Make(JumpReg, 0, Reg.T0));
                    branch = true;
                }
                else Unknown++;
                break;
            }
            case 21:
            {
                uint mb = c, me = (w >> 1) & 31;
                uint mask = Mask(mb, me);
                e.Add(Uop.Make(Ror, Reg.T0, (int)d, imm: (32 - b) & 31, f: W | UopFlags.Imm));
                e.Add(Uop.Make(And, (int)a, Reg.T0, imm: mask, f: W | UopFlags.Imm));
                if (rc) recordReg = (int)a;
                break;
            }
            case 24: e.Add(Uop.Make(Or, (int)a, (int)d, imm: uimm, f: W | UopFlags.Imm)); break;
            case 25: e.Add(Uop.Make(Or, (int)a, (int)d, imm: uimm << 16, f: W | UopFlags.Imm)); break;
            case 26: e.Add(Uop.Make(Xor, (int)a, (int)d, imm: uimm, f: W | UopFlags.Imm)); break;
            case 27: e.Add(Uop.Make(Xor, (int)a, (int)d, imm: uimm << 16, f: W | UopFlags.Imm)); break;
            case 28: e.Add(Uop.Make(And, (int)a, (int)d, imm: uimm, f: W | UopFlags.Imm)); recordReg = (int)a; break;
            case 29: e.Add(Uop.Make(And, (int)a, (int)d, imm: uimm << 16, f: W | UopFlags.Imm)); recordReg = (int)a; break;
            case 31: Decode31(ref e, w, d, a, b, ref cycles, ref recordReg); break;
            case 32 or 33: e.Add(Uop.Make(Load, (int)d, A0(a), imm: simm, size: 4, f: op == 33 ? UopFlags.Update : 0)); break;
            case 34 or 35: e.Add(Uop.Make(Load, (int)d, A0(a), imm: simm, size: 1, f: op == 35 ? UopFlags.Update : 0)); break;
            case 40 or 41: e.Add(Uop.Make(Load, (int)d, A0(a), imm: simm, size: 2, f: op == 41 ? UopFlags.Update : 0)); break;
            case 42: e.Add(Uop.Make(Load, (int)d, A0(a), imm: simm, size: 2, f: UopFlags.Signed)); break;
            case 36 or 37: e.Add(Uop.Make(Store, (int)d, A0(a), imm: simm, size: 4, f: op == 37 ? UopFlags.Update : 0)); break;
            case 38 or 39: e.Add(Uop.Make(Store, (int)d, A0(a), imm: simm, size: 1, f: op == 39 ? UopFlags.Update : 0)); break;
            case 44 or 45: e.Add(Uop.Make(Store, (int)d, A0(a), imm: simm, size: 2, f: op == 45 ? UopFlags.Update : 0)); break;
            case 48: e.Add(Uop.Make(LoadF, (int)d, A0(a), imm: simm, size: 4)); break;
            case 50: e.Add(Uop.Make(LoadF, (int)d, A0(a), imm: simm, size: 8)); break;
            case 52: e.Add(Uop.Make(StoreF, (int)d, A0(a), imm: simm, size: 4)); break;
            case 54: e.Add(Uop.Make(StoreF, (int)d, A0(a), imm: simm, size: 8)); break;
            case 56 or 60:
            {
                long off = (w & 0x800) != 0 ? (long)(w & 0xFFF) - 0x1000 : w & 0xFFF;
                int one = (int)((w >> 15) & 1), gqr = (int)((w >> 12) & 7);
                e.Add(Uop.Make(op == 56 ? PsqLoad : PsqStore, (int)d, A0(a), imm: off, size: gqr, c: one));
                break;
            }
            case 59 or 63:
            {
                uint xo = (w >> 1) & 31;
                var single = op == 59 ? UopFlags.Single : UopFlags.None;
                if (op == 63 && ((w >> 1) & 0x3FF) == 72) { e.Add(Uop.Make(FMov, (int)d, (int)b)); break; }
                if (op == 63 && ((w >> 1) & 0x3FF) == 40) { e.Add(Uop.Make(FNeg, (int)d, (int)b)); break; }
                switch (xo)
                {
                    case 21: e.Add(Uop.Make(FAdd, (int)d, (int)a, (int)b, f: single)); break;
                    case 20: e.Add(Uop.Make(FSub, (int)d, (int)a, (int)b, f: single)); break;
                    case 25: e.Add(Uop.Make(FMul, (int)d, (int)a, (int)c, f: single)); break;
                    case 29: e.Add(Uop.Make(FMadd, (int)d, (int)a, (int)c, c: (int)b, f: single)); break;
                    case 18: e.Add(Uop.Make(FDiv, (int)d, (int)a, (int)b, f: single)); cycles = op == 59 ? 17 : 31; break;
                    default: Unknown++; break;
                }
                break;
            }
            default: Unknown++; break;
        }
        if (recordReg >= 0) e.Add(Uop.Make(CmpCr, 0, recordReg, imm: 0, f: UopFlags.Imm, size: 0));
        e.Finish(out ins, 4, cycles, branch);
    }

    void Decode31(ref Emitter e, uint w, uint d, uint a, uint b, ref int cycles, ref int recordReg)
    {
        uint xo = (w >> 1) & 0x3FF;
        bool rc = (w & 1) != 0;
        switch (xo)
        {
            case 0: e.Add(Uop.Make(CmpCr, 0, (int)a, (int)b, size: (int)(d >> 2))); break;
            case 32: e.Add(Uop.Make(CmpCr, 0, (int)a, (int)b, size: (int)(d >> 2), cond: Cmp.Hi)); break;
            case 266: e.Add(Uop.Make(Add, (int)d, (int)a, (int)b, f: W)); if (rc) recordReg = (int)d; break;
            case 40: e.Add(Uop.Make(Sub, (int)d, (int)b, (int)a, f: W)); if (rc) recordReg = (int)d; break;
            case 104: e.Add(Uop.Make(Neg, (int)d, (int)a, f: W)); if (rc) recordReg = (int)d; break;
            case 28: e.Add(Uop.Make(And, (int)a, (int)d, (int)b)); if (rc) recordReg = (int)a; break;
            case 60: e.Add(Uop.Make(AndNot, (int)a, (int)d, (int)b)); if (rc) recordReg = (int)a; break;
            case 444: e.Add(Uop.Make(Or, (int)a, (int)d, (int)b)); if (rc) recordReg = (int)a; break;
            case 316: e.Add(Uop.Make(Xor, (int)a, (int)d, (int)b)); if (rc) recordReg = (int)a; break;
            case 124: e.Add(Uop.Make(Nor, (int)a, (int)d, (int)b, f: W)); if (rc) recordReg = (int)a; break;
            case 824: e.Add(Uop.Make(Sar, (int)a, (int)d, imm: b, f: W | UopFlags.Imm)); if (rc) recordReg = (int)a; break;
            case 235: e.Add(Uop.Make(MulLo, (int)d, (int)a, (int)b, f: W)); cycles = 4; if (rc) recordReg = (int)d; break;
            case 491: e.Add(Uop.Make(Div, (int)d, (int)a, (int)b, f: W | UopFlags.Signed)); cycles = 19; break;
            case 459: e.Add(Uop.Make(Div, (int)d, (int)a, (int)b, f: W)); cycles = 19; break;
            case 23: e.Add(Uop.Make(Load, (int)d, A0(a), (int)b, size: 4, f: UopFlags.Indexed)); break;
            case 151: e.Add(Uop.Make(Store, (int)d, A0(a), (int)b, size: 4, f: UopFlags.Indexed)); break;
            case 339 or 467:
            {
                uint spr = a | (b << 5);
                int r = spr switch { 8 => Reg.Link, 9 => Reg.Ctr, _ => -1 };
                if (r < 0) { Unknown++; break; }
                e.Add(xo == 339 ? Uop.Make(Mov, (int)d, r) : Uop.Make(Mov, r, (int)d));
                break;
            }
            default: Unknown++; break;
        }
    }

    /// <summary>The rlwinm mask from MB to ME (IBM bit numbering, 0 = most significant), wrapping when MB > ME.</summary>
    public static uint Mask(uint mb, uint me)
    {
        uint m1 = 0xFFFFFFFFu >> (int)mb, m2 = me == 31 ? 0xFFFFFFFFu : ~(0xFFFFFFFFu >> (int)(me + 1));
        return mb <= me ? m1 & m2 : m1 | m2;
    }
}
