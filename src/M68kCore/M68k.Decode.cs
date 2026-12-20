namespace M68kCore;

// The opcode map: every 16-bit opcode to the handler that runs it, built once from the programmer's reference manual's
// instruction formats and the addressing modes each instruction allows (anything else is an illegal instruction).
public sealed partial class M68k
{
    enum Op : byte
    {
        Illegal, LineA, LineF,
        OriCcr, OriSr, AndiCcr, AndiSr, EoriCcr, EoriSr,
        Immediate, BitDynamic, BitStatic, Movep,
        Move, Movea,
        Negx, MoveFromSr, Chk, Lea, Clr, Neg, MoveToCcr, Not, MoveToSr, Nbcd, Pea, Swap, MovemToMem, MovemToReg, Ext, Tst, Tas,
        Trap, Link, Unlk, MoveToUsp, MoveFromUsp, Reset, Nop, Stop, Rte, Rts, Trapv, Rtr, Jsr, Jmp,
        AddqSubq, Scc, Dbcc,
        Bra, Bsr, Bcc,
        Moveq,
        AluToReg, AluToMem, Divu, Divs, Bcd, AddaSuba, AddxSubx, Cmpa, Cmpm, Eor, Mulu, Muls, Exg,
        ShiftReg, ShiftMem,
    }

    // Addressing-mode classes as bit masks over the mode numbers 0-11 (EaMode); the memory class is never needed alone.
    const int EaAll = 0xFFF, EaData = 0xFFD, EaControl = 0x7E4, EaAlterable = 0x1FF, EaDataAlt = 0x1FD,
        EaMemAlt = 0x1FC, EaControlAlt = 0x1E4;

    static readonly Op[] Ops = BuildOps();

    static Op[] BuildOps()
    {
        var t = new Op[0x10000];
        for (int op = 0; op < t.Length; op++) t[op] = Decode(op);
        return t;
    }

    static bool Allowed(int op, int modes)
    {
        int m = EaMode(op);
        return m < 12 && ((modes >> m) & 1) != 0;
    }

    static Op Decode(int op)
    {
        int sz = (op >> 6) & 3, mode = (op >> 3) & 7, opmode = (op >> 6) & 7;
        switch (op >> 12)
        {
            case 0x0:
                switch (op)
                {
                    case 0x003C: return Op.OriCcr;
                    case 0x007C: return Op.OriSr;
                    case 0x023C: return Op.AndiCcr;
                    case 0x027C: return Op.AndiSr;
                    case 0x0A3C: return Op.EoriCcr;
                    case 0x0A7C: return Op.EoriSr;
                }
                if ((op & 0x0100) != 0)
                {
                    if (mode == 1) return Op.Movep;
                    return Allowed(op, sz == 0 ? EaData : EaDataAlt) ? Op.BitDynamic : Op.Illegal;
                }
                int kind = (op >> 9) & 7;
                if (kind == 4) return Allowed(op, sz == 0 ? EaData & ~(1 << MImm) : EaDataAlt) ? Op.BitStatic : Op.Illegal;
                if (kind == 7 || sz == 3) return Op.Illegal;
                return Allowed(op, EaDataAlt) ? Op.Immediate : Op.Illegal;
            case 0x1:
            case 0x2:
            case 0x3:
                {
                    int dmode = (op >> 6) & 7, dreg = (op >> 9) & 7;
                    int dm = dmode < 7 ? dmode : 7 + dreg;
                    bool isByte = (op >> 12) == 1;
                    if (!Allowed(op, EaAll) || (isByte && mode == 1)) return Op.Illegal;
                    if (dm == MAn) return isByte ? Op.Illegal : Op.Movea;
                    return dm < 12 && ((EaDataAlt >> dm) & 1) != 0 ? Op.Move : Op.Illegal;
                }
            case 0x4:
                if (opmode == 7) return Allowed(op, EaControl) ? Op.Lea : Op.Illegal;
                if (opmode == 6) return Allowed(op, EaData) ? Op.Chk : Op.Illegal;
                if ((op & 0x0100) != 0) return Op.Illegal;
                switch ((op >> 8) & 0xF)
                {
                    case 0x0: return Allowed(op, EaDataAlt) ? (sz == 3 ? Op.MoveFromSr : Op.Negx) : Op.Illegal;
                    case 0x2: return sz != 3 && Allowed(op, EaDataAlt) ? Op.Clr : Op.Illegal;
                    case 0x4: return sz == 3 ? (Allowed(op, EaData) ? Op.MoveToCcr : Op.Illegal) : Allowed(op, EaDataAlt) ? Op.Neg : Op.Illegal;
                    case 0x6: return sz == 3 ? (Allowed(op, EaData) ? Op.MoveToSr : Op.Illegal) : Allowed(op, EaDataAlt) ? Op.Not : Op.Illegal;
                    case 0x8:
                        if (sz == 0) return Allowed(op, EaDataAlt) ? Op.Nbcd : Op.Illegal;
                        if (sz == 1) return mode == 0 ? Op.Swap : Allowed(op, EaControl) ? Op.Pea : Op.Illegal;
                        if (mode == 0) return Op.Ext;
                        return Allowed(op, EaControlAlt | (1 << MPre)) ? Op.MovemToMem : Op.Illegal;
                    case 0xA:
                        if (op == 0x4AFC) return Op.Illegal;
                        if (sz == 3) return Allowed(op, EaDataAlt) ? Op.Tas : Op.Illegal;
                        return Allowed(op, EaDataAlt) ? Op.Tst : Op.Illegal;
                    case 0xC:
                        return sz >= 2 && Allowed(op, EaControl | (1 << MPost)) ? Op.MovemToReg : Op.Illegal;
                    default: // 0xE
                        if (sz == 2) return Allowed(op, EaControl) ? Op.Jsr : Op.Illegal;
                        if (sz == 3) return Allowed(op, EaControl) ? Op.Jmp : Op.Illegal;
                        if (sz == 0) return Op.Illegal;
                        switch (mode)
                        {
                            case 0:
                            case 1: return Op.Trap;
                            case 2: return Op.Link;
                            case 3: return Op.Unlk;
                            case 4: return Op.MoveToUsp;
                            case 5: return Op.MoveFromUsp;
                            case 6:
                                return (op & 7) switch
                                {
                                    0 => Op.Reset,
                                    1 => Op.Nop,
                                    2 => Op.Stop,
                                    3 => Op.Rte,
                                    5 => Op.Rts,
                                    6 => Op.Trapv,
                                    7 => Op.Rtr,
                                    _ => Op.Illegal,
                                };
                            default: return Op.Illegal;
                        }
                }
            case 0x5:
                if (sz == 3) return mode == 1 ? Op.Dbcc : Allowed(op, EaDataAlt) ? Op.Scc : Op.Illegal;
                return Allowed(op, EaAlterable) && !(sz == 0 && mode == 1) ? Op.AddqSubq : Op.Illegal;
            case 0x6:
                return ((op >> 8) & 0xF) switch { 0 => Op.Bra, 1 => Op.Bsr, _ => Op.Bcc };
            case 0x7:
                return (op & 0x0100) == 0 ? Op.Moveq : Op.Illegal;
            case 0x8:
                if (opmode == 3) return Allowed(op, EaData) ? Op.Divu : Op.Illegal;
                if (opmode == 7) return Allowed(op, EaData) ? Op.Divs : Op.Illegal;
                if (opmode < 3) return Allowed(op, EaData) ? Op.AluToReg : Op.Illegal;
                if (mode < 2) return opmode == 4 ? Op.Bcd : Op.Illegal;
                return Allowed(op, EaMemAlt) ? Op.AluToMem : Op.Illegal;
            case 0x9:
            case 0xD:
                if (opmode == 3 || opmode == 7) return Allowed(op, EaAll) ? Op.AddaSuba : Op.Illegal;
                if (opmode < 3) return Allowed(op, EaAll) && !(sz == 0 && mode == 1) ? Op.AluToReg : Op.Illegal;
                if (mode < 2) return Op.AddxSubx;
                return Allowed(op, EaMemAlt) ? Op.AluToMem : Op.Illegal;
            case 0xB:
                if (opmode == 3 || opmode == 7) return Allowed(op, EaAll) ? Op.Cmpa : Op.Illegal;
                if (opmode < 3) return Allowed(op, EaAll) && !(sz == 0 && mode == 1) ? Op.AluToReg : Op.Illegal;
                if (mode == 1) return Op.Cmpm;
                return Allowed(op, EaDataAlt) ? Op.Eor : Op.Illegal;
            case 0xC:
                if (opmode == 3) return Allowed(op, EaData) ? Op.Mulu : Op.Illegal;
                if (opmode == 7) return Allowed(op, EaData) ? Op.Muls : Op.Illegal;
                if (opmode < 3) return Allowed(op, EaData) ? Op.AluToReg : Op.Illegal;
                if (opmode == 4 && mode < 2) return Op.Bcd;
                if (opmode == 5 && mode < 2) return Op.Exg;
                if (opmode == 6 && mode == 1) return Op.Exg;
                if (opmode == 6 && mode == 0) return Op.Illegal;
                return Allowed(op, EaMemAlt) ? Op.AluToMem : Op.Illegal;
            case 0xE:
                if (sz == 3) return (op & 0x0800) == 0 && Allowed(op, EaMemAlt) ? Op.ShiftMem : Op.Illegal;
                return Op.ShiftReg;
            case 0xA: return Op.LineA;
            default: return Op.LineF;
        }
    }
}
