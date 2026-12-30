namespace Sh2Core;

// The instruction set: every SH-2 instruction with its operation as the programming manual describes it (the DIV1, MAC and
// ADDC / SUBC / NEGC carry rules follow the manual's description of each), its execution states from the manual's
// instruction tables (no pipeline contention), delayed branches with their slot, and the general / slot illegal instruction
// exceptions. During execution PC already holds the address of the next instruction, so "PC + 4" of the manual (the address
// of the instruction plus 4) is PC + 2 here.
public sealed partial class Sh2
{
    bool T => (SR & FlagT) != 0;
    void SetT(bool v) { if (v) SR |= FlagT; else SR &= ~FlagT; }

    void Execute(ushort op)
    {
        var r = R;
        int n = (op >> 8) & 15, m = (op >> 4) & 15;
        Cycles++;
        switch (OpTable[op])
        {
            // ------------------------------------------------ 0xxx
            case KStcSr: r[n] = SR; _noInterrupt = true; return;
            case KStcGbr: r[n] = GBR; _noInterrupt = true; return;
            case KStcVbr: r[n] = VBR; _noInterrupt = true; return;
            case KBsrf: { uint t = PC + 2 + r[n]; PR = PC + 2; Cycles++; Delayed(t); return; }
            case KBraf: { uint t = PC + 2 + r[n]; Cycles++; Delayed(t); return; }
            case KMovBS0: Wr8(r[n] + r[0], (byte)r[m]); return;
            case KMovWS0: Wr16(r[n] + r[0], (ushort)r[m]); return;
            case KMovLS0: Wr32(r[n] + r[0], r[m]); return;
            case KMulL: MACL = r[n] * r[m]; Cycles++; return;
            case KClrt: SR &= ~FlagT; return;
            case KSett: SR |= FlagT; return;
            case KClrmac: MACH = MACL = 0; return;
            case KNop: return;
            case KDiv0u: SR &= ~(FlagM | FlagQ | FlagT); return;
            case KMovt: r[n] = SR & FlagT; return;
            case KStsMach: r[n] = MACH; _noInterrupt = true; return;
            case KStsMacl: r[n] = MACL; _noInterrupt = true; return;
            case KStsPr: r[n] = PR; _noInterrupt = true; return;
            case KRts: Cycles++; Delayed(PR); return;
            case KSleep: Cycles += 2; Sleeping = true; PC -= 2; return; // the PC stays on it (the manual's PC -= 2)
            case KRte:
                {
                    uint pc = Rd32(r[15]); r[15] += 4;
                    SR = Rd32(r[15]) & SrMask; r[15] += 4;
                    Cycles += 3;
                    Delayed(pc);
                    return;
                }
            case KMovBL0: r[n] = (uint)(sbyte)Rd8(r[m] + r[0]); return;
            case KMovWL0: r[n] = (uint)(short)Rd16(r[m] + r[0]); return;
            case KMovLL0: r[n] = Rd32(r[m] + r[0]); return;
            case KMacL: MacL(n, m); return;
            // ------------------------------------------------ 1xxx
            case KMovLS4: Wr32(r[n] + (uint)(op & 15) * 4, r[m]); return;
            // ------------------------------------------------ 2xxx
            case KMovBS: Wr8(r[n], (byte)r[m]); return;
            case KMovWS: Wr16(r[n], (ushort)r[m]); return;
            case KMovLS: Wr32(r[n], r[m]); return;
            case KMovBM: { uint v = r[m], a = r[n] - 1; Wr8(a, (byte)v); r[n] = a; return; }
            case KMovWM: { uint v = r[m], a = r[n] - 2; Wr16(a, (ushort)v); r[n] = a; return; }
            case KMovLM: { uint v = r[m], a = r[n] - 4; Wr32(a, v); r[n] = a; return; }
            case KDiv0s:
                {
                    uint q = r[n] >> 31, mm = r[m] >> 31;
                    SR = (SR & ~(FlagQ | FlagM | FlagT)) | q << 8 | mm << 9 | (q ^ mm);
                    return;
                }
            case KTst: SetT((r[n] & r[m]) == 0); return;
            case KAnd: r[n] &= r[m]; return;
            case KXor: r[n] ^= r[m]; return;
            case KOr: r[n] |= r[m]; return;
            case KCmpStr:
                {
                    uint t = r[n] ^ r[m];
                    SetT((t & 0xFF000000) == 0 || (t & 0xFF0000) == 0 || (t & 0xFF00) == 0 || (t & 0xFF) == 0);
                    return;
                }
            case KXtrct: r[n] = r[m] << 16 | r[n] >> 16; return;
            case KMuluW: MACL = (uint)(ushort)r[n] * (ushort)r[m]; return;
            case KMulsW: MACL = (uint)((short)r[n] * (short)r[m]); return;
            // ------------------------------------------------ 3xxx
            case KCmpEq: SetT(r[n] == r[m]); return;
            case KCmpHs: SetT(r[n] >= r[m]); return;
            case KCmpGe: SetT((int)r[n] >= (int)r[m]); return;
            case KDiv1: Div1(n, m); return;
            case KDmulu: { ulong p = (ulong)r[n] * r[m]; MACH = (uint)(p >> 32); MACL = (uint)p; Cycles++; return; }
            case KCmpHi: SetT(r[n] > r[m]); return;
            case KCmpGt: SetT((int)r[n] > (int)r[m]); return;
            case KSub: r[n] -= r[m]; return;
            case KSubc:
                {
                    uint a = r[n], t1 = a - r[m], res = t1 - (SR & FlagT);
                    r[n] = res;
                    SetT(a < t1 || t1 < res);
                    return;
                }
            case KSubv:
                {
                    uint a = r[n], b = r[m], res = a - b;
                    r[n] = res;
                    SetT(((a ^ b) & (a ^ res) & 0x80000000) != 0);
                    return;
                }
            case KAdd: r[n] += r[m]; return;
            case KDmuls: { long p = (long)(int)r[n] * (int)r[m]; MACH = (uint)(p >> 32); MACL = (uint)p; Cycles++; return; }
            case KAddc:
                {
                    uint a = r[n], t1 = a + r[m], res = t1 + (SR & FlagT);
                    r[n] = res;
                    SetT(a > t1 || t1 > res);
                    return;
                }
            case KAddv:
                {
                    uint a = r[n], b = r[m], res = a + b;
                    r[n] = res;
                    SetT((~(a ^ b) & (a ^ res) & 0x80000000) != 0);
                    return;
                }
            // ------------------------------------------------ 4xxx
            case KShll: SetT((r[n] & 0x80000000) != 0); r[n] <<= 1; return;
            case KDt: r[n]--; SetT(r[n] == 0); return;
            case KShal: SetT((r[n] & 0x80000000) != 0); r[n] <<= 1; return;
            case KShlr: SetT((r[n] & 1) != 0); r[n] >>= 1; return;
            case KCmpPz: SetT((int)r[n] >= 0); return;
            case KShar: SetT((r[n] & 1) != 0); r[n] = (uint)((int)r[n] >> 1); return;
            case KStsMachM: { uint a = r[n] - 4; Wr32(a, MACH); r[n] = a; _noInterrupt = true; return; }
            case KStsMaclM: { uint a = r[n] - 4; Wr32(a, MACL); r[n] = a; _noInterrupt = true; return; }
            case KStsPrM: { uint a = r[n] - 4; Wr32(a, PR); r[n] = a; _noInterrupt = true; return; }
            case KStcSrM: { uint a = r[n] - 4; Wr32(a, SR); r[n] = a; Cycles++; _noInterrupt = true; return; }
            case KStcGbrM: { uint a = r[n] - 4; Wr32(a, GBR); r[n] = a; Cycles++; _noInterrupt = true; return; }
            case KStcVbrM: { uint a = r[n] - 4; Wr32(a, VBR); r[n] = a; Cycles++; _noInterrupt = true; return; }
            case KRotl: { uint t = r[n] >> 31; r[n] = r[n] << 1 | t; SetT(t != 0); return; }
            case KRotcl: { uint t = r[n] >> 31; r[n] = r[n] << 1 | (SR & FlagT); SetT(t != 0); return; }
            case KRotr: { uint t = r[n] & 1; r[n] = r[n] >> 1 | t << 31; SetT(t != 0); return; }
            case KCmpPl: SetT((int)r[n] > 0); return;
            case KRotcr: { uint t = r[n] & 1; r[n] = r[n] >> 1 | (SR & FlagT) << 31; SetT(t != 0); return; }
            case KLdsMachP: MACH = Rd32(r[n]); r[n] += 4; _noInterrupt = true; return;
            case KLdsMaclP: MACL = Rd32(r[n]); r[n] += 4; _noInterrupt = true; return;
            case KLdsPrP: PR = Rd32(r[n]); r[n] += 4; _noInterrupt = true; return;
            case KLdcSrP: SR = Rd32(r[n]) & SrMask; r[n] += 4; Cycles += 2; _noInterrupt = true; return;
            case KLdcGbrP: GBR = Rd32(r[n]); r[n] += 4; Cycles += 2; _noInterrupt = true; return;
            case KLdcVbrP: VBR = Rd32(r[n]); r[n] += 4; Cycles += 2; _noInterrupt = true; return;
            case KShll2: r[n] <<= 2; return;
            case KShll8: r[n] <<= 8; return;
            case KShll16: r[n] <<= 16; return;
            case KShlr2: r[n] >>= 2; return;
            case KShlr8: r[n] >>= 8; return;
            case KShlr16: r[n] >>= 16; return;
            case KLdsMach: MACH = r[n]; _noInterrupt = true; return;
            case KLdsMacl: MACL = r[n]; _noInterrupt = true; return;
            case KLdsPr: PR = r[n]; _noInterrupt = true; return;
            case KJsr: { uint t = r[n]; PR = PC + 2; Cycles++; Delayed(t); return; }
            case KTas:
                {
                    byte v = Rd8(r[n]);
                    SetT(v == 0);
                    Wr8(r[n], (byte)(v | 0x80));
                    Cycles += 3;
                    return;
                }
            case KJmp: { Cycles++; Delayed(r[n]); return; }
            case KLdcSr: SR = r[n] & SrMask; _noInterrupt = true; return;
            case KLdcGbr: GBR = r[n]; _noInterrupt = true; return;
            case KLdcVbr: VBR = r[n]; _noInterrupt = true; return;
            case KMacW: MacW(n, m); return;
            // ------------------------------------------------ 5xxx
            case KMovLL4: r[n] = Rd32(r[m] + (uint)(op & 15) * 4); return;
            // ------------------------------------------------ 6xxx
            case KMovBL: r[n] = (uint)(sbyte)Rd8(r[m]); return;
            case KMovWL: r[n] = (uint)(short)Rd16(r[m]); return;
            case KMovLL: r[n] = Rd32(r[m]); return;
            case KMov: r[n] = r[m]; return;
            case KMovBP: { uint v = (uint)(sbyte)Rd8(r[m]); if (n != m) r[m] += 1; r[n] = v; return; }
            case KMovWP: { uint v = (uint)(short)Rd16(r[m]); if (n != m) r[m] += 2; r[n] = v; return; }
            case KMovLP: { uint v = Rd32(r[m]); if (n != m) r[m] += 4; r[n] = v; return; }
            case KNot: r[n] = ~r[m]; return;
            case KSwapB: { uint v = r[m]; r[n] = (v & 0xFFFF0000) | (v & 0xFF) << 8 | (v >> 8 & 0xFF); return; }
            case KSwapW: { uint v = r[m]; r[n] = v << 16 | v >> 16; return; }
            case KNegc:
                {
                    uint t = 0 - r[m], res = t - (SR & FlagT);
                    r[n] = res;
                    SetT(0 < t || t < res);
                    return;
                }
            case KNeg: r[n] = 0 - r[m]; return;
            case KExtuB: r[n] = r[m] & 0xFF; return;
            case KExtuW: r[n] = r[m] & 0xFFFF; return;
            case KExtsB: r[n] = (uint)(sbyte)r[m]; return;
            case KExtsW: r[n] = (uint)(short)r[m]; return;
            // ------------------------------------------------ 7xxx
            case KAddI: r[n] += (uint)(sbyte)op; return;
            // ------------------------------------------------ 8xxx
            case KMovBS4: Wr8(r[m] + (op & 15u), (byte)r[0]); return;
            case KMovWS4: Wr16(r[m] + (op & 15u) * 2, (ushort)r[0]); return;
            case KMovBL4: r[0] = (uint)(sbyte)Rd8(r[m] + (op & 15u)); return;
            case KMovWL4: r[0] = (uint)(short)Rd16(r[m] + (op & 15u) * 2); return;
            case KCmpIm: SetT(r[0] == (uint)(sbyte)op); return;
            case KBt: if (T) { PC = PC + 2 + (uint)((sbyte)op * 2); Cycles += 2; } return;
            case KBf: if (!T) { PC = PC + 2 + (uint)((sbyte)op * 2); Cycles += 2; } return;
            case KBts: if (T) { Cycles++; Delayed(PC + 2 + (uint)((sbyte)op * 2)); } return;
            case KBfs: if (!T) { Cycles++; Delayed(PC + 2 + (uint)((sbyte)op * 2)); } return;
            // ------------------------------------------------ 9xxx-Bxxx
            case KMovWPc: r[n] = (uint)(short)Rd16(PC + 2 + (uint)(op & 0xFF) * 2); return;
            case KBra: { int d = (op & 0xFFF) << 20 >> 19; Cycles++; Delayed(PC + 2 + (uint)d); return; }
            case KBsr: { int d = (op & 0xFFF) << 20 >> 19; PR = PC + 2; Cycles++; Delayed(PC + 2 + (uint)d); return; }
            // ------------------------------------------------ Cxxx
            case KMovBSG: Wr8(GBR + (op & 0xFFu), (byte)r[0]); return;
            case KMovWSG: Wr16(GBR + (op & 0xFFu) * 2, (ushort)r[0]); return;
            case KMovLSG: Wr32(GBR + (op & 0xFFu) * 4, r[0]); return;
            case KTrapa: Cycles += 7; ExceptionEntry(op & 0xFF, PC); return;
            case KMovBLG: r[0] = (uint)(sbyte)Rd8(GBR + (op & 0xFFu)); return;
            case KMovWLG: r[0] = (uint)(short)Rd16(GBR + (op & 0xFFu) * 2); return;
            case KMovLLG: r[0] = Rd32(GBR + (op & 0xFFu) * 4); return;
            case KMova: r[0] = ((PC + 2) & ~3u) + (op & 0xFFu) * 4; return;
            case KTstI: SetT((r[0] & (op & 0xFFu)) == 0); return;
            case KAndI: r[0] &= op & 0xFFu; return;
            case KXorI: r[0] ^= op & 0xFFu; return;
            case KOrI: r[0] |= op & 0xFFu; return;
            case KTstB: SetT((Rd8(GBR + r[0]) & (op & 0xFFu)) == 0); Cycles += 2; return;
            case KAndB: { uint a = GBR + r[0]; Wr8(a, (byte)(Rd8(a) & op)); Cycles += 2; return; }
            case KXorB: { uint a = GBR + r[0]; Wr8(a, (byte)(Rd8(a) ^ (op & 0xFF))); Cycles += 2; return; }
            case KOrB: { uint a = GBR + r[0]; Wr8(a, (byte)(Rd8(a) | (op & 0xFF))); Cycles += 2; return; }
            // ------------------------------------------------ Dxxx-Exxx
            case KMovLPc: r[n] = Rd32(((PC + 2) & ~3u) + (op & 0xFFu) * 4); return;
            case KMovI: r[n] = (uint)(sbyte)op; return;
            default: Illegal(); return;
        }
    }

    /// <summary>A delayed branch: the instruction after the branch (the slot, at PC) runs, then execution continues at
    /// <paramref name="target"/>. A branch, RTE or TRAPA in the slot is a slot illegal instruction. The slot runs with the
    /// branch already taken: a PC-relative load or MOVA in it addresses from the destination (its "PC" is the destination plus
    /// 4 less the instruction's 2), as the 32X's games expect of their literal pools.</summary>
    void Delayed(uint target)
    {
        uint slot = PC;
        ushort op = Fetch(slot);
        if (IsSlotIllegal(op))
        {
            // the address of the branch is stacked
            Cycles += 7;
            ExceptionEntry(6, slot - 2);
            return;
        }
        PC = target;
        Instructions++;
        Execute(op);
        PC = target;
    }

    static bool IsSlotIllegal(ushort op)
    {
        switch (op >> 12)
        {
            case 0x0:
                return (op & 0xFF) is 0x03 or 0x23 || op is 0x000B or 0x002B;
            case 0x4:
                return (op & 0xFF) is 0x0B or 0x2B;
            case 0x8:
                return ((op >> 8) & 15) is 0x9 or 0xB or 0xD or 0xF;
            case 0xA:
            case 0xB:
                return true;
            case 0xC:
                return ((op >> 8) & 15) == 3;
            case 0xF:
                return true;
            default:
                return false;
        }
    }

    /// <summary>An undefined code: the general illegal instruction exception (vector 4), the instruction's own address stacked.</summary>
    void Illegal()
    {
        Cycles += 7;
        ExceptionEntry(4, PC - 2);
    }

    /// <summary>DIV1: one step of non-restoring division (the manual's description: the old Q, the new Q from the shifted-out
    /// bit, add or subtract by Q == M, the carry deciding the next Q; T = Q == M).</summary>
    void Div1(int n, int m)
    {
        var r = R;
        bool oldQ = (SR & FlagQ) != 0, mm = (SR & FlagM) != 0;
        bool q = (r[n] & 0x80000000) != 0;
        uint v = r[n] << 1 | (SR & FlagT);
        // DIV1 Rn,Rn divides by the shifted value (the manual reads Rm after the shift)
        uint divisor = n == m ? v : r[m];
        uint before = v;
        bool carry;
        if (oldQ == mm)
        {
            v -= divisor;
            carry = v > before; // borrow
        }
        else
        {
            v += divisor;
            carry = v < before;
        }
        r[n] = v;
        // Q = (shifted-out bit) xor (borrow / carry) xor M (as the manual's case table works out)
        q = q ^ carry ^ mm;
        if (q) SR |= FlagQ; else SR &= ~FlagQ;
        SetT(q == mm);
    }

    /// <summary>MAC.L @Rm+,@Rn+: signed 32 x 32 added to MACH:MACL; with S set the sum saturates to 48 bits.</summary>
    void MacL(int n, int m)
    {
        var r = R;
        int a = (int)Rd32(r[n]); r[n] += 4;
        int b = (int)Rd32(r[m]); r[m] += 4;
        long sum = (long)((ulong)MACH << 32 | MACL) + (long)a * b;
        if ((SR & FlagS) != 0)
        {
            const long Max = 0x00007FFFFFFFFFFF, Min = unchecked((long)0xFFFF800000000000);
            // the product alone is within 63 bits; saturate the sum, from the accumulator's 48-bit value
            long acc = (long)((ulong)MACH << 32 | MACL) << 16 >> 16;
            sum = acc + (long)a * b;
            if (sum > Max) sum = Max;
            else if (sum < Min) sum = Min;
        }
        MACH = (uint)((ulong)sum >> 32);
        MACL = (uint)sum;
        Cycles++;
    }

    /// <summary>MAC.W @Rm+,@Rn+: signed 16 x 16 added to MACH:MACL; with S set it is added to MACL alone, saturating at 32 bits
    /// and setting MACH's bit 0 on overflow.</summary>
    void MacW(int n, int m)
    {
        var r = R;
        short a = (short)Rd16(r[n]); r[n] += 2;
        short b = (short)Rd16(r[m]); r[m] += 2;
        long p = (long)a * b;
        if ((SR & FlagS) != 0)
        {
            long s = (int)MACL + p;
            if (s > int.MaxValue) { s = int.MaxValue; MACH |= 1; }
            else if (s < int.MinValue) { s = int.MinValue; MACH |= 1; }
            MACL = (uint)s;
        }
        else
        {
            long sum = (long)((ulong)MACH << 32 | MACL) + p;
            MACH = (uint)((ulong)sum >> 32);
            MACL = (uint)sum;
        }
        Cycles++;
    }
}
