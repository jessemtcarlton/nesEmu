using static Feasibility.UopKind;

namespace Feasibility;

/// <summary>
/// The Jaguar's GPU / DSP RISC (Tom and Jerry): 16-bit instructions, 6-bit opcode, two 5-bit register (or immediate)
/// fields, MOVEI with a 32-bit immediate in the next two words, Z / N / C flags, JR / JUMP with a delay slot. Opcode
/// numbers as listed in Atari's Jaguar technical reference (my reading; the shift-quick count field and the condition-code
/// bits follow that reading and are unverified bit for bit, the matching encoder writes the programs). Register bank 0
/// only (MOVETA / MOVEFA not modelled). Timing: one cycle per instruction, two more for a taken jump, MOVEI 3, DIV 16,
/// loads one more (the bus adds external memory wait states).
/// </summary>
public sealed class JaguarIsa : Isa
{
    public override string Name => "Jaguar RISC";
    public override bool BigEndian => true;

    const UopFlags W = UopFlags.W32;
    const UopFlags WI = UopFlags.W32 | UopFlags.Imm;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public override void Decode(GuestBus bus, uint pc, Uop[] buf, int at, out DecodedInstr ins)
    {
        uint w = bus.Fetch16(pc);
        uint op = w >> 10;
        int r1 = (int)(w >> 5) & 31, r2 = (int)w & 31;
        long q = r1 == 0 ? 32 : r1;
        long s5 = r1 >= 16 ? r1 - 32 : r1;
        var e = new Emitter(buf, at);
        int cycles = 1, length = 2;
        bool branch = false;
        switch (op)
        {
            case 0 or 1:
                e.Add(Uop.Make(FlagsAdd, 0, r2, r1, c: r2));
                e.Add(Uop.Make(Add, r2, r2, r1, f: W));
                e.Add(Uop.Make(FlagsNZ, 0, r2));
                break;
            case 2:
                e.Add(Uop.Make(FlagsAdd, 0, r2, imm: q, f: UopFlags.Imm, c: r2));
                e.Add(Uop.Make(Add, r2, r2, imm: q, f: WI));
                e.Add(Uop.Make(FlagsNZ, 0, r2));
                break;
            case 3: e.Add(Uop.Make(Add, r2, r2, imm: q, f: WI)); break;
            case 4 or 5:
                e.Add(Uop.Make(FlagsSub, 0, r2, r1, c: r2, size: 1));
                e.Add(Uop.Make(Sub, r2, r2, r1, f: W));
                e.Add(Uop.Make(FlagsNZ, 0, r2));
                break;
            case 6:
                e.Add(Uop.Make(FlagsSub, 0, r2, imm: q, f: UopFlags.Imm, c: r2, size: 1));
                e.Add(Uop.Make(Sub, r2, r2, imm: q, f: WI));
                e.Add(Uop.Make(FlagsNZ, 0, r2));
                break;
            case 7: e.Add(Uop.Make(Sub, r2, r2, imm: q, f: WI)); break;
            case 8: e.Add(Uop.Make(Neg, r2, r2, f: W)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 9: e.Add(Uop.Make(And, r2, r2, r1)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 10: e.Add(Uop.Make(Or, r2, r2, r1)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 11: e.Add(Uop.Make(Xor, r2, r2, r1)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 12: e.Add(Uop.Make(Not, r2, r2, f: W)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 13: e.Add(Uop.Make(And, Reg.T0, r2, imm: 1L << r1, f: WI)); e.Add(Uop.Make(FlagsNZ, 0, Reg.T0)); break;
            case 14: e.Add(Uop.Make(Or, r2, r2, imm: 1L << r1, f: WI)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 15: e.Add(Uop.Make(And, r2, r2, imm: ~(1L << r1) & 0xFFFFFFFF, f: WI)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 16:
                e.Add(Uop.Make(And, Reg.T0, r1, imm: 0xFFFF, f: WI));
                e.Add(Uop.Make(And, Reg.T1, r2, imm: 0xFFFF, f: WI));
                e.Add(Uop.Make(MulLo, r2, Reg.T0, Reg.T1, f: W));
                e.Add(Uop.Make(FlagsNZ, 0, r2));
                break;
            case 17:
                e.Add(Uop.Make(Shl, Reg.T0, r1, imm: 16, f: WI));
                e.Add(Uop.Make(Sar, Reg.T0, Reg.T0, imm: 16, f: WI));
                e.Add(Uop.Make(Shl, Reg.T1, r2, imm: 16, f: WI));
                e.Add(Uop.Make(Sar, Reg.T1, Reg.T1, imm: 16, f: WI));
                e.Add(Uop.Make(MulLo, r2, Reg.T0, Reg.T1, f: W));
                e.Add(Uop.Make(FlagsNZ, 0, r2));
                break;
            case 21: e.Add(Uop.Make(Div, r2, r2, r1, f: W)); cycles = 16; break;
            case 24: e.Add(Uop.Make(Shl, r2, r2, imm: r1, f: WI)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 25: e.Add(Uop.Make(Shr, r2, r2, imm: r1, f: WI)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 27: e.Add(Uop.Make(Sar, r2, r2, imm: r1, f: WI)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 29: e.Add(Uop.Make(Ror, r2, r2, imm: r1, f: WI)); e.Add(Uop.Make(FlagsNZ, 0, r2)); break;
            case 30:
                e.Add(Uop.Make(FlagsSub, 0, r2, r1, c: Reg.T0, size: 1));
                e.Add(Uop.Make(Sub, Reg.T0, r2, r1, f: W));
                e.Add(Uop.Make(FlagsNZ, 0, Reg.T0));
                break;
            case 31:
                e.Add(Uop.Make(FlagsSub, 0, r2, imm: s5 & 0xFFFFFFFF, f: UopFlags.Imm, c: Reg.T0, size: 1));
                e.Add(Uop.Make(Sub, Reg.T0, r2, imm: s5, f: WI));
                e.Add(Uop.Make(FlagsNZ, 0, Reg.T0));
                break;
            case 34: e.Add(Uop.Make(Mov, r2, r1)); break;
            case 35: e.Add(Uop.Make(LoadImm, r2, imm: r1)); break;
            case 38:
                e.Add(Uop.Make(LoadImm, r2, imm: bus.Fetch16(pc + 2) | (long)bus.Fetch16(pc + 4) << 16));
                length = 6;
                cycles = 3;
                break;
            case 39: e.Add(Uop.Make(Load, r2, r1, size: 1)); cycles = 2; break;
            case 40: e.Add(Uop.Make(Load, r2, r1, size: 2)); cycles = 2; break;
            case 41: e.Add(Uop.Make(Load, r2, r1, size: 4)); cycles = 2; break;
            case 43 or 44: e.Add(Uop.Make(Load, r2, op == 43 ? 14 : 15, imm: q * 4, size: 4)); cycles = 2; break;
            case 45: e.Add(Uop.Make(Store, r2, r1, size: 1)); break;
            case 46: e.Add(Uop.Make(Store, r2, r1, size: 2)); break;
            case 47: e.Add(Uop.Make(Store, r2, r1, size: 4)); break;
            case 49 or 50: e.Add(Uop.Make(Store, r2, op == 49 ? 14 : 15, imm: q * 4, size: 4)); break;
            case 51: e.Add(Uop.Make(LoadImm, r2, imm: pc)); break;
            case 52:
                e.Add(Uop.Make(EvalCond, Reg.T0, imm: r2, cond: Cmp.Jag));
                e.Add(Uop.Make(Mov, Reg.T1, r1));
                e.Add(Uop.Make(JumpReg, 0, Reg.T1, Reg.T0, f: UopFlags.Conditional));
                branch = true;
                break;
            case 53:
                e.Add(Uop.Make(EvalCond, Reg.T0, imm: r2, cond: Cmp.Jag));
                e.Add(Uop.Make(BranchIf, 0, Reg.T0, imm: (uint)(pc + 2 + s5 * 2), size: 2));
                branch = true;
                break;
            case 57: break;
            case 58 or 59: e.Add(Uop.Make(Load, r2, op == 58 ? 14 : 15, r1, size: 4, f: UopFlags.Indexed)); cycles = 2; break;
            case 60 or 61: e.Add(Uop.Make(Store, r2, op == 60 ? 14 : 15, r1, size: 4, f: UopFlags.Indexed)); break;
            default: Unknown++; break;
        }
        e.Finish(out ins, length, cycles, branch, branch);
    }
}
