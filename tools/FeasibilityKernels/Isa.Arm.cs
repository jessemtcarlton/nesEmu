using static Feasibility.UopKind;

namespace Feasibility;

/// <summary>
/// ARMv3 decoder (the ARM60 in the 3DO): conditional execution of every instruction, data processing with an immediate or an
/// immediate-shifted register operand and the N / Z / C / V flags, MUL / MLA, LDR / STR (immediate offset, pre / post
/// index, write-back), LDM / STM, B / BL; R15 reads as the instruction address + 8. Encodings and cycle counts: ARM's ARM60
/// data sheet / ARM Architecture Reference (S, N and I cycles counted as one clock each here; the 3DO's memory adds wait
/// states through the bus). Not modelled: the shifter carry-out of logical operations, register-specified shifts, ADC / SBC
/// carry in (they decode as ADD / SUB), mode changes.
/// </summary>
public sealed class ArmIsa : Isa
{
    public override string Name => "ARM60";
    public override bool BigEndian => false;

    const UopFlags W = UopFlags.W32;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveOptimization)]
    public override void Decode(GuestBus bus, uint pc, Uop[] buf, int at, out DecodedInstr ins)
    {
        uint w = bus.Fetch32(pc);
        uint cond = w >> 28;
        var e = new Emitter(buf, at);
        int cycles = 1;
        bool branch = false;
        if (cond == 15) { e.Finish(out ins, 4, 1); return; }
        bool conditional = cond != 14;
        if ((w & 0x0E000000) == 0x0A000000)
        {
            long off = (long)((int)(w << 8) >> 6);
            uint target = (uint)(pc + 8 + off);
            if ((w & (1u << 24)) != 0)
            {
                if (conditional) e.Add(Uop.Make(CondSkip, imm: cond, cond: Cmp.Arm, size: 1));
                e.Add(Uop.Make(LoadImm, 14, imm: pc + 4));
            }
            if (conditional)
            {
                e.Add(Uop.Make(EvalCond, Reg.T0, imm: cond, cond: Cmp.Arm));
                e.Add(Uop.Make(BranchIf, 0, Reg.T0, imm: target));
            }
            else e.Add(Uop.Make(Jump, imm: target));
            e.Finish(out ins, 4, 3, true);
            return;
        }
        if (conditional) e.Add(Uop.Make(CondSkip, imm: cond, cond: Cmp.Arm));
        int body = e.Count;
        if ((w & 0x0FC000F0) == 0x00000090) cycles = Mul(ref e, w);
        else if ((w & 0x0C000000) == 0) cycles = DataProcessing(ref e, w, pc, ref branch);
        else if ((w & 0x0E000000) == 0x04000000) cycles = LoadStore(ref e, w, pc, ref branch);
        else if ((w & 0x0E000000) == 0x08000000) cycles = Block(ref e, w, ref branch);
        else Unknown++;
        if (conditional) e.At(0).Size = (byte)(e.Count - body);
        e.Finish(out ins, 4, cycles, branch);
    }

    static int Mul(ref Emitter e, uint w)
    {
        int rd = (int)(w >> 16) & 15, rn = (int)(w >> 12) & 15, rs = (int)(w >> 8) & 15, rm = (int)w & 15;
        if ((w & (1u << 21)) != 0) e.Add(Uop.Make(MulAdd, rd, rm, rs, c: rn, f: W));
        else e.Add(Uop.Make(MulLo, rd, rm, rs, f: W));
        if ((w & (1u << 20)) != 0) e.Add(Uop.Make(FlagsNZ, 0, rd));
        return 5;
    }

    /// <summary>R15 as an operand: a temporary holding the instruction address + 8.</summary>
    static int Src(ref Emitter e, int r, uint pc, int temp)
    {
        if (r != 15) return r;
        e.Add(Uop.Make(LoadImm, temp, imm: pc + 8));
        return temp;
    }

    int DataProcessing(ref Emitter e, uint w, uint pc, ref bool branch)
    {
        uint opc = (w >> 21) & 15;
        bool s = (w & (1u << 20)) != 0;
        int rn = Src(ref e, (int)(w >> 16) & 15, pc, Reg.T2), rd = (int)(w >> 12) & 15;
        // operand 2: an immediate, or a register shifted by an immediate
        bool imm = (w & (1u << 25)) != 0;
        long immValue = 0;
        int rb = 0;
        if (imm)
        {
            int rot = (int)((w >> 8) & 15) * 2;
            immValue = System.Numerics.BitOperations.RotateRight(w & 0xFF, rot);
        }
        else
        {
            if ((w & 0x10) != 0) { Unknown++; return 1; }
            rb = Src(ref e, (int)w & 15, pc, Reg.T3);
            int amount = (int)(w >> 7) & 31, type = (int)(w >> 5) & 3;
            if (amount != 0 || type != 0)
            {
                var k = type switch { 0 => Shl, 1 => Shr, 2 => Sar, _ => Ror };
                // LSR / ASR #0 mean #32 (ASR #32 is ASR #31 for the value; LSR #32 gives 0); ROR #0 (RRX) is not modelled
                if (amount == 0 && type == 1) e.Add(Uop.Make(LoadImm, Reg.T1));
                else e.Add(Uop.Make(k, Reg.T1, rb, imm: amount == 0 ? 31 : amount, f: W | UopFlags.Imm));
                rb = Reg.T1;
            }
        }
        var f = imm ? W | UopFlags.Imm : W;
        int dest = rd == 15 ? Reg.T0 : rd;
        bool compare = opc is >= 8 and <= 11;
        int res = compare ? Reg.T4 : dest;
        switch (opc)
        {
            case 0 or 8: e.Add(Uop.Make(And, res, rn, rb, imm: immValue, f: f)); break;
            case 1 or 9: e.Add(Uop.Make(Xor, res, rn, rb, imm: immValue, f: f)); break;
            case 2 or 6 or 10: e.Add(Uop.Make(Sub, res, rn, rb, imm: immValue, f: f)); break;
            case 3 or 7:
                if (imm) { e.Add(Uop.Make(LoadImm, Reg.T1, imm: immValue)); rb = Reg.T1; }
                e.Add(Uop.Make(Sub, res, rb, rn, f: W));
                break;
            case 4 or 5 or 11: e.Add(Uop.Make(Add, res, rn, rb, imm: immValue, f: f)); break;
            case 12: e.Add(Uop.Make(Or, res, rn, rb, imm: immValue, f: f)); break;
            case 13: e.Add(imm ? Uop.Make(LoadImm, res, imm: immValue) : Uop.Make(Mov, res, rb)); break;
            case 14: e.Add(Uop.Make(AndNot, res, rn, rb, imm: immValue, f: f)); break;
            default: e.Add(imm ? Uop.Make(LoadImm, res, imm: ~immValue & 0xFFFFFFFF) : Uop.Make(Not, res, rb, f: W)); break;
        }
        if (s || compare)
        {
            e.Add(Uop.Make(FlagsNZ, 0, res));
            if (opc is 2 or 6 or 10) e.Add(Uop.Make(FlagsSub, 0, rn, rb, imm: immValue, f: f, c: res));
            else if (opc is 4 or 5 or 11) e.Add(Uop.Make(FlagsAdd, 0, rn, rb, imm: immValue, f: f, c: res));
        }
        if (rd == 15 && !compare)
        {
            e.Add(Uop.Make(JumpReg, 0, Reg.T0));
            branch = true;
            return 3;
        }
        return 1;
    }

    int LoadStore(ref Emitter e, uint w, uint pc, ref bool branch)
    {
        if ((w & (1u << 25)) != 0) { Unknown++; return 1; }
        bool pre = (w & (1u << 24)) != 0, up = (w & (1u << 23)) != 0, isByte = (w & (1u << 22)) != 0,
            wb = (w & (1u << 21)) != 0, load = (w & (1u << 20)) != 0;
        int rn = (int)(w >> 16) & 15, rd = (int)(w >> 12) & 15;
        long off = up ? w & 0xFFF : -(long)(w & 0xFFF);
        int size = isByte ? 1 : 4;
        int dst = load && rd == 15 ? Reg.T0 : rd;
        if (rn == 15)
        {
            long addr = pc + 8 + (pre ? off : 0);
            e.Add(load ? Uop.Make(Load, dst, Reg.Zero, imm: addr, size: size) : Uop.Make(Store, rd, Reg.Zero, imm: addr, size: size));
        }
        else if (pre)
        {
            var f = wb ? UopFlags.Update : UopFlags.None;
            e.Add(load ? Uop.Make(Load, dst, rn, imm: off, size: size, f: f) : Uop.Make(Store, rd, rn, imm: off, size: size, f: f));
        }
        else
        {
            e.Add(load ? Uop.Make(Load, dst, rn, size: size) : Uop.Make(Store, rd, rn, size: size));
            e.Add(Uop.Make(Add, rn, rn, imm: off, f: W | UopFlags.Imm));
        }
        if (load && rd == 15)
        {
            e.Add(Uop.Make(JumpReg, 0, Reg.T0));
            branch = true;
            return 5;
        }
        return load ? 3 : 2;
    }

    static int Block(ref Emitter e, uint w, ref bool branch)
    {
        bool pre = (w & (1u << 24)) != 0, up = (w & (1u << 23)) != 0, wb = (w & (1u << 21)) != 0, load = (w & (1u << 20)) != 0;
        int rn = (int)(w >> 16) & 15;
        uint list = w & 0xFFFF;
        int count = System.Numerics.BitOperations.PopCount(list);
        long start = (up, pre) switch { (true, false) => 0, (true, true) => 4, (false, false) => -4L * count + 4, _ => -4L * count };
        e.Add(Uop.Make(Mov, Reg.T4, rn));
        long off = start;
        bool pcLoaded = false;
        for (int r = 0; r < 16; r++)
        {
            if ((list & (1u << r)) == 0) continue;
            if (load) e.Add(Uop.Make(Load, r == 15 ? Reg.T0 : r, Reg.T4, imm: off, size: 4));
            else e.Add(Uop.Make(Store, r, Reg.T4, imm: off, size: 4));
            pcLoaded |= load && r == 15;
            off += 4;
        }
        if (wb) e.Add(Uop.Make(Add, rn, Reg.T4, imm: up ? 4L * count : -4L * count, f: W | UopFlags.Imm));
        if (pcLoaded)
        {
            e.Add(Uop.Make(JumpReg, 0, Reg.T0));
            branch = true;
        }
        return count + (load ? 2 : 1) + (pcLoaded ? 2 : 0);
    }
}
