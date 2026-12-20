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
        switch (op >> 12)
        {
            case 0x0:
                switch (op & 15)
                {
                    case 0x2:
                        switch (m)
                        {
                            case 0: r[n] = SR; break;
                            case 1: r[n] = GBR; break;
                            case 2: r[n] = VBR; break;
                            default: Illegal(); return;
                        }
                        _noInterrupt = true;
                        return;
                    case 0x3:
                        switch (m)
                        {
                            case 0: { uint t = PC + 2 + r[n]; PR = PC + 2; Cycles++; Delayed(t); return; } // BSRF
                            case 2: { uint t = PC + 2 + r[n]; Cycles++; Delayed(t); return; }              // BRAF
                            default: Illegal(); return;
                        }
                    case 0x4: Wr8(r[n] + r[0], (byte)r[m]); return;
                    case 0x5: Wr16(r[n] + r[0], (ushort)r[m]); return;
                    case 0x6: Wr32(r[n] + r[0], r[m]); return;
                    case 0x7: MACL = r[n] * r[m]; Cycles++; return; // MUL.L
                    case 0x8:
                        if (n != 0) { Illegal(); return; }
                        switch (m)
                        {
                            case 0: SR &= ~FlagT; return;              // CLRT
                            case 1: SR |= FlagT; return;               // SETT
                            case 2: MACH = MACL = 0; return;           // CLRMAC
                            default: Illegal(); return;
                        }
                    case 0x9:
                        switch (m)
                        {
                            case 0: if (n != 0) Illegal(); return;     // NOP
                            case 1: if (n != 0) { Illegal(); return; } SR &= ~(FlagM | FlagQ | FlagT); return; // DIV0U
                            case 2: r[n] = SR & FlagT; return;         // MOVT
                            default: Illegal(); return;
                        }
                    case 0xA:
                        switch (m)
                        {
                            case 0: r[n] = MACH; break;
                            case 1: r[n] = MACL; break;
                            case 2: r[n] = PR; break;
                            default: Illegal(); return;
                        }
                        _noInterrupt = true;
                        return;
                    case 0xB:
                        if (n != 0) { Illegal(); return; }
                        switch (m)
                        {
                            case 0: Cycles++; Delayed(PR); return;     // RTS
                            case 1: Cycles += 2; Sleeping = true; PC -= 2; return; // SLEEP: the PC stays on it (the manual's PC -= 2)
                            case 2:                                     // RTE
                                {
                                    uint pc = Rd32(r[15]); r[15] += 4;
                                    SR = Rd32(r[15]) & SrMask; r[15] += 4;
                                    Cycles += 3;
                                    Delayed(pc);
                                    return;
                                }
                            default: Illegal(); return;
                        }
                    case 0xC: r[n] = (uint)(sbyte)Rd8(r[m] + r[0]); return;
                    case 0xD: r[n] = (uint)(short)Rd16(r[m] + r[0]); return;
                    case 0xE: r[n] = Rd32(r[m] + r[0]); return;
                    case 0xF: MacL(n, m); return;
                    default: Illegal(); return;
                }
            case 0x1: Wr32(r[n] + (uint)(op & 15) * 4, r[m]); return;
            case 0x2:
                switch (op & 15)
                {
                    case 0x0: Wr8(r[n], (byte)r[m]); return;
                    case 0x1: Wr16(r[n], (ushort)r[m]); return;
                    case 0x2: Wr32(r[n], r[m]); return;
                    case 0x4: { uint v = r[m], a = r[n] - 1; Wr8(a, (byte)v); r[n] = a; return; }
                    case 0x5: { uint v = r[m], a = r[n] - 2; Wr16(a, (ushort)v); r[n] = a; return; }
                    case 0x6: { uint v = r[m], a = r[n] - 4; Wr32(a, v); r[n] = a; return; }
                    case 0x7: // DIV0S
                        {
                            uint q = r[n] >> 31, mm = r[m] >> 31;
                            SR = (SR & ~(FlagQ | FlagM | FlagT)) | q << 8 | mm << 9 | (q ^ mm);
                            return;
                        }
                    case 0x8: SetT((r[n] & r[m]) == 0); return;
                    case 0x9: r[n] &= r[m]; return;
                    case 0xA: r[n] ^= r[m]; return;
                    case 0xB: r[n] |= r[m]; return;
                    case 0xC: // CMP/STR
                        {
                            uint t = r[n] ^ r[m];
                            SetT((t & 0xFF000000) == 0 || (t & 0xFF0000) == 0 || (t & 0xFF00) == 0 || (t & 0xFF) == 0);
                            return;
                        }
                    case 0xD: r[n] = r[m] << 16 | r[n] >> 16; return; // XTRCT
                    case 0xE: MACL = (uint)(ushort)r[n] * (ushort)r[m]; return; // MULU.W
                    case 0xF: MACL = (uint)((short)r[n] * (short)r[m]); return; // MULS.W
                    default: Illegal(); return;
                }
            case 0x3:
                switch (op & 15)
                {
                    case 0x0: SetT(r[n] == r[m]); return;
                    case 0x2: SetT(r[n] >= r[m]); return;
                    case 0x3: SetT((int)r[n] >= (int)r[m]); return;
                    case 0x4: Div1(n, m); return;
                    case 0x5: { ulong p = (ulong)r[n] * r[m]; MACH = (uint)(p >> 32); MACL = (uint)p; Cycles++; return; } // DMULU.L
                    case 0x6: SetT(r[n] > r[m]); return;
                    case 0x7: SetT((int)r[n] > (int)r[m]); return;
                    case 0x8: r[n] -= r[m]; return;
                    case 0xA: // SUBC
                        {
                            uint a = r[n], t1 = a - r[m], res = t1 - (SR & FlagT);
                            r[n] = res;
                            SetT(a < t1 || t1 < res);
                            return;
                        }
                    case 0xB: // SUBV
                        {
                            uint a = r[n], b = r[m], res = a - b;
                            r[n] = res;
                            SetT(((a ^ b) & (a ^ res) & 0x80000000) != 0);
                            return;
                        }
                    case 0xC: r[n] += r[m]; return;
                    case 0xD: { long p = (long)(int)r[n] * (int)r[m]; MACH = (uint)(p >> 32); MACL = (uint)p; Cycles++; return; } // DMULS.L
                    case 0xE: // ADDC
                        {
                            uint a = r[n], t1 = a + r[m], res = t1 + (SR & FlagT);
                            r[n] = res;
                            SetT(a > t1 || t1 > res);
                            return;
                        }
                    case 0xF: // ADDV
                        {
                            uint a = r[n], b = r[m], res = a + b;
                            r[n] = res;
                            SetT((~(a ^ b) & (a ^ res) & 0x80000000) != 0);
                            return;
                        }
                    default: Illegal(); return;
                }
            case 0x4: Op4(op, n, m); return;
            case 0x5: r[n] = Rd32(r[m] + (uint)(op & 15) * 4); return;
            case 0x6:
                switch (op & 15)
                {
                    case 0x0: r[n] = (uint)(sbyte)Rd8(r[m]); return;
                    case 0x1: r[n] = (uint)(short)Rd16(r[m]); return;
                    case 0x2: r[n] = Rd32(r[m]); return;
                    case 0x3: r[n] = r[m]; return;
                    case 0x4: { uint v = (uint)(sbyte)Rd8(r[m]); if (n != m) r[m] += 1; r[n] = v; return; }
                    case 0x5: { uint v = (uint)(short)Rd16(r[m]); if (n != m) r[m] += 2; r[n] = v; return; }
                    case 0x6: { uint v = Rd32(r[m]); if (n != m) r[m] += 4; r[n] = v; return; }
                    case 0x7: r[n] = ~r[m]; return;
                    case 0x8: { uint v = r[m]; r[n] = (v & 0xFFFF0000) | (v & 0xFF) << 8 | (v >> 8 & 0xFF); return; } // SWAP.B
                    case 0x9: { uint v = r[m]; r[n] = v << 16 | v >> 16; return; } // SWAP.W
                    case 0xA: // NEGC
                        {
                            uint t = 0 - r[m], res = t - (SR & FlagT);
                            r[n] = res;
                            SetT(0 < t || t < res);
                            return;
                        }
                    case 0xB: r[n] = 0 - r[m]; return;
                    case 0xC: r[n] = r[m] & 0xFF; return;
                    case 0xD: r[n] = r[m] & 0xFFFF; return;
                    case 0xE: r[n] = (uint)(sbyte)r[m]; return;
                    case 0xF: r[n] = (uint)(short)r[m]; return;
                }
                return;
            case 0x7: r[n] += (uint)(sbyte)op; return;
            case 0x8:
                {
                    uint d = op & 0xFFu;
                    switch (n)
                    {
                        case 0x0: Wr8(r[m] + (d & 15), (byte)r[0]); return;
                        case 0x1: Wr16(r[m] + (d & 15) * 2, (ushort)r[0]); return;
                        case 0x4: r[0] = (uint)(sbyte)Rd8(r[m] + (d & 15)); return;
                        case 0x5: r[0] = (uint)(short)Rd16(r[m] + (d & 15) * 2); return;
                        case 0x8: SetT(r[0] == (uint)(sbyte)op); return;
                        case 0x9: if (T) { PC = PC + 2 + (uint)((sbyte)op * 2); Cycles += 2; } return; // BT
                        case 0xB: if (!T) { PC = PC + 2 + (uint)((sbyte)op * 2); Cycles += 2; } return; // BF
                        case 0xD: if (T) { Cycles++; Delayed(PC + 2 + (uint)((sbyte)op * 2)); } return; // BT/S
                        case 0xF: if (!T) { Cycles++; Delayed(PC + 2 + (uint)((sbyte)op * 2)); } return; // BF/S
                        default: Illegal(); return;
                    }
                }
            case 0x9: r[n] = (uint)(short)Rd16(PC + 2 + (uint)(op & 0xFF) * 2); return;
            case 0xA: { int d = (op & 0xFFF) << 20 >> 19; Cycles++; Delayed(PC + 2 + (uint)d); return; } // BRA
            case 0xB: { int d = (op & 0xFFF) << 20 >> 19; PR = PC + 2; Cycles++; Delayed(PC + 2 + (uint)d); return; } // BSR
            case 0xC: OpC(op, n); return;
            case 0xD: r[n] = Rd32(((PC + 2) & ~3u) + (uint)(op & 0xFF) * 4); return;
            case 0xE: r[n] = (uint)(sbyte)op; return;
            default: Illegal(); return;
        }
    }

    void Op4(ushort op, int n, int m)
    {
        var r = R;
        switch (op & 0xFF)
        {
            case 0x00: SetT((r[n] & 0x80000000) != 0); r[n] <<= 1; return;  // SHLL
            case 0x10: r[n]--; SetT(r[n] == 0); return;                      // DT
            case 0x20: SetT((r[n] & 0x80000000) != 0); r[n] <<= 1; return;  // SHAL
            case 0x01: SetT((r[n] & 1) != 0); r[n] >>= 1; return;           // SHLR
            case 0x11: SetT((int)r[n] >= 0); return;                         // CMP/PZ
            case 0x21: SetT((r[n] & 1) != 0); r[n] = (uint)((int)r[n] >> 1); return; // SHAR
            case 0x02: { uint a = r[n] - 4; Wr32(a, MACH); r[n] = a; _noInterrupt = true; return; }
            case 0x12: { uint a = r[n] - 4; Wr32(a, MACL); r[n] = a; _noInterrupt = true; return; }
            case 0x22: { uint a = r[n] - 4; Wr32(a, PR); r[n] = a; _noInterrupt = true; return; }
            case 0x03: { uint a = r[n] - 4; Wr32(a, SR); r[n] = a; Cycles++; _noInterrupt = true; return; }
            case 0x13: { uint a = r[n] - 4; Wr32(a, GBR); r[n] = a; Cycles++; _noInterrupt = true; return; }
            case 0x23: { uint a = r[n] - 4; Wr32(a, VBR); r[n] = a; Cycles++; _noInterrupt = true; return; }
            case 0x04: { uint t = r[n] >> 31; r[n] = r[n] << 1 | t; SetT(t != 0); return; }          // ROTL
            case 0x24: { uint t = r[n] >> 31; r[n] = r[n] << 1 | (SR & FlagT); SetT(t != 0); return; } // ROTCL
            case 0x05: { uint t = r[n] & 1; r[n] = r[n] >> 1 | t << 31; SetT(t != 0); return; }       // ROTR
            case 0x15: SetT((int)r[n] > 0); return;                                                     // CMP/PL
            case 0x25: { uint t = r[n] & 1; r[n] = r[n] >> 1 | (SR & FlagT) << 31; SetT(t != 0); return; } // ROTCR
            case 0x06: MACH = Rd32(r[n]); r[n] += 4; _noInterrupt = true; return;
            case 0x16: MACL = Rd32(r[n]); r[n] += 4; _noInterrupt = true; return;
            case 0x26: PR = Rd32(r[n]); r[n] += 4; _noInterrupt = true; return;
            case 0x07: SR = Rd32(r[n]) & SrMask; r[n] += 4; Cycles += 2; _noInterrupt = true; return;
            case 0x17: GBR = Rd32(r[n]); r[n] += 4; Cycles += 2; _noInterrupt = true; return;
            case 0x27: VBR = Rd32(r[n]); r[n] += 4; Cycles += 2; _noInterrupt = true; return;
            case 0x08: r[n] <<= 2; return;
            case 0x18: r[n] <<= 8; return;
            case 0x28: r[n] <<= 16; return;
            case 0x09: r[n] >>= 2; return;
            case 0x19: r[n] >>= 8; return;
            case 0x29: r[n] >>= 16; return;
            case 0x0A: MACH = r[n]; _noInterrupt = true; return;
            case 0x1A: MACL = r[n]; _noInterrupt = true; return;
            case 0x2A: PR = r[n]; _noInterrupt = true; return;
            case 0x0B: { uint t = r[n]; PR = PC + 2; Cycles++; Delayed(t); return; } // JSR
            case 0x1B: // TAS.B
                {
                    byte v = Rd8(r[n]);
                    SetT(v == 0);
                    Wr8(r[n], (byte)(v | 0x80));
                    Cycles += 3;
                    return;
                }
            case 0x2B: { Cycles++; Delayed(r[n]); return; } // JMP
            case 0x0E: SR = r[n] & SrMask; _noInterrupt = true; return;
            case 0x1E: GBR = r[n]; _noInterrupt = true; return;
            case 0x2E: VBR = r[n]; _noInterrupt = true; return;
        }
        if ((op & 15) == 0xF) { MacW(n, m); return; }
        Illegal();
    }

    void OpC(ushort op, int n)
    {
        var r = R;
        uint d = op & 0xFFu;
        switch (n)
        {
            case 0x0: Wr8(GBR + d, (byte)r[0]); return;
            case 0x1: Wr16(GBR + d * 2, (ushort)r[0]); return;
            case 0x2: Wr32(GBR + d * 4, r[0]); return;
            case 0x3: // TRAPA
                Cycles += 7;
                ExceptionEntry((int)d, PC);
                return;
            case 0x4: r[0] = (uint)(sbyte)Rd8(GBR + d); return;
            case 0x5: r[0] = (uint)(short)Rd16(GBR + d * 2); return;
            case 0x6: r[0] = Rd32(GBR + d * 4); return;
            case 0x7: r[0] = ((PC + 2) & ~3u) + d * 4; return; // MOVA
            case 0x8: SetT((r[0] & d) == 0); return;
            case 0x9: r[0] &= d; return;
            case 0xA: r[0] ^= d; return;
            case 0xB: r[0] |= d; return;
            case 0xC: SetT((Rd8(GBR + r[0]) & d) == 0); Cycles += 2; return;
            case 0xD: { uint a = GBR + r[0]; Wr8(a, (byte)(Rd8(a) & d)); Cycles += 2; return; }
            case 0xE: { uint a = GBR + r[0]; Wr8(a, (byte)(Rd8(a) ^ d)); Cycles += 2; return; }
            case 0xF: { uint a = GBR + r[0]; Wr8(a, (byte)(Rd8(a) | d)); Cycles += 2; return; }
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
