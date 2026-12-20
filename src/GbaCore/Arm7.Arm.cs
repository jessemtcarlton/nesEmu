namespace GbaCore;

/// <summary>The ARM instruction set (ARMv4: data processing, PSR transfer, multiply, single and halfword / signed transfers,
/// block transfers, swap, branches, BX, SWI; coprocessor instructions take the undefined-instruction trap as there is no
/// coprocessor on the GBA). Decoded by bits 27-20 and 7-4 through a 4096-entry table.</summary>
public sealed partial class Arm7
{
    enum ArmOp : byte
    {
        DataImm, DataRegImmShift, DataRegRegShift, Mrs, MsrReg, MsrImm, Mul, MulLong, Swap, Bx, Halfword, SingleImm, SingleReg,
        Block, Branch, Swi, Undefined,
    }

    static readonly ArmOp[] ArmTable = BuildArmTable();

    static ArmOp[] BuildArmTable()
    {
        var t = new ArmOp[4096];
        for (int i = 0; i < 4096; i++)
        {
            int b = i >> 4, c = i & 0xF;
            t[i] = (b >> 5) switch
            {
                0 => DecodeGroup0(b, c),
                1 => (b & 0x1B) == 0x12 ? ArmOp.MsrImm : ArmOp.DataImm,
                2 => ArmOp.SingleImm,
                3 => (c & 1) != 0 ? ArmOp.Undefined : ArmOp.SingleReg,
                4 => ArmOp.Block,
                5 => ArmOp.Branch,
                6 => ArmOp.Undefined,
                _ => (b & 0x10) != 0 ? ArmOp.Swi : ArmOp.Undefined,
            };
        }
        return t;
    }

    static ArmOp DecodeGroup0(int b, int c)
    {
        if (c == 0x9)
        {
            if ((b & 0x1C) == 0x00) return ArmOp.Mul;
            if ((b & 0x18) == 0x08) return ArmOp.MulLong;
            if ((b & 0x1B) == 0x10) return ArmOp.Swap;
            return ArmOp.Undefined;
        }
        if ((c & 0x9) == 0x9) return ArmOp.Halfword;
        if ((b & 0x19) == 0x10)
        {
            if (b == 0x12 && c == 0x1) return ArmOp.Bx;
            if ((b & 0x1B) == 0x10 && c == 0) return ArmOp.Mrs;
            if ((b & 0x1B) == 0x12 && c == 0) return ArmOp.MsrReg;
        }
        return (c & 1) == 0 ? ArmOp.DataRegImmShift : ArmOp.DataRegRegShift;
    }

    void ExecuteArm(uint op)
    {
        switch (ArmTable[(op >> 16 & 0xFF0) | (op >> 4 & 0xF)])
        {
            case ArmOp.DataImm:
            {
                uint imm = op & 0xFF;
                int rot = (int)(op >> 7 & 0x1E);
                bool carry = C;
                if (rot != 0)
                {
                    imm = imm >> rot | imm << (32 - rot);
                    carry = (imm & 0x80000000) != 0;
                }
                DataProcessing(op, imm, carry, R[(op >> 16) & 0xF]);
                break;
            }
            case ArmOp.DataRegImmShift:
            {
                uint rm = R[op & 0xF];
                uint v = ShiftImm(rm, (int)(op >> 5 & 3), (int)(op >> 7 & 0x1F), out bool carry);
                DataProcessing(op, v, carry, R[(op >> 16) & 0xF]);
                break;
            }
            case ArmOp.DataRegRegShift:
            {
                Idle();
                int rmi = (int)(op & 0xF), rni = (int)(op >> 16 & 0xF);
                // with a register-specified shift the PC reads one word further (the shift takes an extra cycle)
                uint rm = rmi == 15 ? R[15] + 4 : R[rmi];
                uint rn = rni == 15 ? R[15] + 4 : R[rni];
                uint v = ShiftReg(rm, (int)(op >> 5 & 3), (int)(R[(op >> 8) & 0xF] & 0xFF), out bool carry);
                DataProcessing(op, v, carry, rn);
                break;
            }
            case ArmOp.Mrs:
                R[(op >> 12) & 0xF] = (op & (1u << 22)) != 0 ? Spsr : Cpsr;
                break;
            case ArmOp.MsrReg: Msr(op, R[op & 0xF]); break;
            case ArmOp.MsrImm:
            {
                uint imm = op & 0xFF;
                int rot = (int)(op >> 7 & 0x1E);
                if (rot != 0) imm = imm >> rot | imm << (32 - rot);
                Msr(op, imm);
                break;
            }
            case ArmOp.Mul: Multiply(op); break;
            case ArmOp.MulLong: MultiplyLong(op); break;
            case ArmOp.Swap: Swap(op); break;
            case ArmOp.Bx:
            {
                uint target = R[op & 0xF];
                T = (target & 1) != 0;
                Jump(target & ~1u);
                break;
            }
            case ArmOp.Halfword: HalfwordTransfer(op); break;
            case ArmOp.SingleImm: SingleTransfer(op, op & 0xFFF); break;
            case ArmOp.SingleReg:
            {
                uint off = ShiftImm(R[op & 0xF], (int)(op >> 5 & 3), (int)(op >> 7 & 0x1F), out _);
                SingleTransfer(op, off);
                break;
            }
            case ArmOp.Block: BlockTransfer(op); break;
            case ArmOp.Branch:
            {
                int off = (int)(op << 8) >> 6;
                if ((op & (1u << 24)) != 0) R[14] = R[15] - 4;
                Jump((uint)(R[15] + off));
                break;
            }
            case ArmOp.Swi:
                SoftwareInterrupt();
                break;
            default:
                if (TestBus == null && _sys.HleTrap(op, false)) break;
                Undefined();
                break;
        }
    }

    // ---------------------------------------------------------------- shifter

    uint ShiftImm(uint v, int type, int n, out bool carry)
    {
        switch (type)
        {
            case 0:
                if (n == 0) { carry = C; return v; }
                carry = (v >> (32 - n) & 1) != 0;
                return v << n;
            case 1:
                if (n == 0) { carry = (v & 0x80000000) != 0; return 0; }
                carry = (v >> (n - 1) & 1) != 0;
                return v >> n;
            case 2:
                if (n == 0) { carry = (v & 0x80000000) != 0; return (uint)((int)v >> 31); }
                carry = (v >> (n - 1) & 1) != 0;
                return (uint)((int)v >> n);
            default:
                if (n == 0) { carry = (v & 1) != 0; return (C ? 0x80000000 : 0) | v >> 1; } // RRX
                carry = (v >> (n - 1) & 1) != 0;
                return v >> n | v << (32 - n);
        }
    }

    uint ShiftReg(uint v, int type, int n, out bool carry)
    {
        if (n == 0) { carry = C; return v; }
        switch (type)
        {
            case 0:
                if (n < 32) { carry = (v >> (32 - n) & 1) != 0; return v << n; }
                carry = n == 32 && (v & 1) != 0;
                return 0;
            case 1:
                if (n < 32) { carry = (v >> (n - 1) & 1) != 0; return v >> n; }
                carry = n == 32 && (v & 0x80000000) != 0;
                return 0;
            case 2:
                if (n < 32) { carry = (v >> (n - 1) & 1) != 0; return (uint)((int)v >> n); }
                carry = (v & 0x80000000) != 0;
                return (uint)((int)v >> 31);
            default:
                n &= 31;
                if (n == 0) { carry = (v & 0x80000000) != 0; return v; }
                carry = (v >> (n - 1) & 1) != 0;
                return v >> n | v << (32 - n);
        }
    }

    // ---------------------------------------------------------------- data processing

    void DataProcessing(uint op, uint b, bool shiftCarry, uint a)
    {
        int opc = (int)(op >> 21 & 0xF);
        bool s = (op & (1u << 20)) != 0;
        int rd = (int)(op >> 12 & 0xF);
        uint res;
        switch (opc)
        {
            case 0x0: res = a & b; if (s) Logical(res, shiftCarry); break;
            case 0x1: res = a ^ b; if (s) Logical(res, shiftCarry); break;
            case 0x2: res = Sub(a, b, s); break;
            case 0x3: res = Sub(b, a, s); break;
            case 0x4: res = Add(a, b, s); break;
            case 0x5: res = Adc(a, b, s); break;
            case 0x6: res = Sbc(a, b, s); break;
            case 0x7: res = Sbc(b, a, s); break;
            case 0x8: if (s) Logical(a & b, shiftCarry); TestOpPc(rd, s); return;
            case 0x9: if (s) Logical(a ^ b, shiftCarry); TestOpPc(rd, s); return;
            case 0xA: if (s) Sub(a, b, true); TestOpPc(rd, s); return;
            case 0xB: if (s) Add(a, b, true); TestOpPc(rd, s); return;
            case 0xC: res = a | b; if (s) Logical(res, shiftCarry); break;
            case 0xD: res = b; if (s) Logical(res, shiftCarry); break;
            case 0xE: res = a & ~b; if (s) Logical(res, shiftCarry); break;
            default: res = ~b; if (s) Logical(res, shiftCarry); break;
        }
        R[rd] = res;
        if (rd == 15)
        {
            if (s && HasSpsr) Cpsr = Spsr;
            Jump(res);
        }
    }

    /// <summary>TST / TEQ / CMP / CMN with Rd = 15 and S: the CPSR is restored from the SPSR (the ARMv3 "P" forms).</summary>
    void TestOpPc(int rd, bool s)
    {
        if (rd == 15 && s && HasSpsr) Cpsr = Spsr;
    }

    void Logical(uint res, bool carry)
    {
        N = (int)res < 0; Z = res == 0; C = carry;
    }

    uint Add(uint a, uint b, bool s)
    {
        uint r = a + b;
        if (s) { N = (int)r < 0; Z = r == 0; C = r < a; V = ((a ^ r) & (b ^ r) & 0x80000000) != 0; }
        return r;
    }

    uint Adc(uint a, uint b, bool s)
    {
        ulong w = (ulong)a + b + (C ? 1u : 0u);
        uint r = (uint)w;
        if (s) { N = (int)r < 0; Z = r == 0; C = w > 0xFFFFFFFF; V = ((a ^ r) & (b ^ r) & 0x80000000) != 0; }
        return r;
    }

    uint Sub(uint a, uint b, bool s)
    {
        uint r = a - b;
        if (s) { N = (int)r < 0; Z = r == 0; C = a >= b; V = ((a ^ b) & (a ^ r) & 0x80000000) != 0; }
        return r;
    }

    uint Sbc(uint a, uint b, bool s)
    {
        uint borrow = C ? 0u : 1u;
        uint r = a - b - borrow;
        if (s) { N = (int)r < 0; Z = r == 0; C = (ulong)a >= (ulong)b + borrow; V = ((a ^ b) & (a ^ r) & 0x80000000) != 0; }
        return r;
    }

    void Msr(uint op, uint v)
    {
        uint mask = 0;
        if ((op & (1u << 19)) != 0) mask |= 0xFF000000;
        if ((op & (1u << 18)) != 0) mask |= 0x00FF0000;
        if ((op & (1u << 17)) != 0) mask |= 0x0000FF00;
        if ((op & (1u << 16)) != 0) mask |= 0x000000FF;
        if ((op & (1u << 22)) != 0)
        {
            if (HasSpsr) Spsr = (Spsr & ~mask) | (v & mask);
            return;
        }
        // user mode may only change the flags
        if (Mode == ModeUser) mask &= 0xFF000000;
        uint nv = (Cpsr & ~mask) | (v & mask);
        // (the ARM7TDMI also lets MSR change the T bit; BX is the documented way)
        Cpsr = nv;
    }

    // ---------------------------------------------------------------- multiply

    void Multiply(uint op)
    {
        int rd = (int)(op >> 16 & 0xF), rn = (int)(op >> 12 & 0xF), rs = (int)(op >> 8 & 0xF), rm = (int)(op & 0xF);
        uint res = MulReg(rm) * MulReg(rs);
        int cycles = MulCycles(MulReg(rs), true);
        if ((op & (1u << 21)) != 0) { res += MulReg(rn); cycles++; }
        Idle(cycles);
        R[rd] = res;
        if ((op & (1u << 20)) != 0) { N = (int)res < 0; Z = res == 0; }
        if (rd == 15) Jump(res);
    }

    /// <summary>A multiply operand: the PC reads 12 bytes ahead (the multiplier reads its operands a cycle late).</summary>
    uint MulReg(int r) => r == 15 ? R[15] + 4 : R[r];

    void MultiplyLong(uint op)
    {
        int rdHi = (int)(op >> 16 & 0xF), rdLo = (int)(op >> 12 & 0xF), rs = (int)(op >> 8 & 0xF), rm = (int)(op & 0xF);
        bool signed = (op & (1u << 22)) != 0, acc = (op & (1u << 21)) != 0;
        uint m = MulReg(rm), sv = MulReg(rs);
        ulong res = signed ? (ulong)((long)(int)m * (int)sv) : (ulong)m * sv;
        int cycles = MulCycles(sv, signed) + 1;
        if (acc) { res += (ulong)MulReg(rdHi) << 32 | MulReg(rdLo); cycles++; }
        Idle(cycles);
        R[rdLo] = (uint)res;
        R[rdHi] = (uint)(res >> 32);
        if ((op & (1u << 20)) != 0) { N = (long)res < 0; Z = res == 0; }
        if (rdLo == 15 || rdHi == 15) Jump(R[15]);
    }

    // ---------------------------------------------------------------- memory

    void SingleTransfer(uint op, uint offset)
    {
        bool pre = (op & (1u << 24)) != 0, up = (op & (1u << 23)) != 0, isByte = (op & (1u << 22)) != 0;
        bool wb = (op & (1u << 21)) != 0, load = (op & (1u << 20)) != 0;
        int rn = (int)(op >> 16 & 0xF), rd = (int)(op >> 12 & 0xF);
        uint baseAddr = R[rn];
        uint moved = up ? baseAddr + offset : baseAddr - offset;
        uint addr = pre ? moved : baseAddr;
        if (load)
        {
            uint v = isByte ? Read8(addr, false) : LoadWordRotated(addr, false);
            if (!pre || wb) R[rn] = moved;
            // a base written back to R15 takes effect after the PC has stepped on, without the internal cycle
            bool pcBase = rd != 15 && rn == 15 && (!pre || wb);
            if (!pcBase) Idle();
            R[rd] = v;
            if (rd == 15) Jump(v);
            else if (pcBase) Jump(moved + 4);
        }
        else
        {
            uint v = rd == 15 ? R[15] + 4 : R[rd];
            if (isByte) Write8(addr, v, false); else Write32(addr, v, false);
            if (!pre || wb) R[rn] = moved;
            _nextSeq = false;
            // a base written back to R15 takes effect after the PC has stepped on (one instruction later)
            if (rn == 15 && (!pre || wb)) Jump(moved + 4);
        }
    }

    void HalfwordTransfer(uint op)
    {
        bool pre = (op & (1u << 24)) != 0, up = (op & (1u << 23)) != 0, imm = (op & (1u << 22)) != 0;
        bool wb = (op & (1u << 21)) != 0, load = (op & (1u << 20)) != 0;
        int rn = (int)(op >> 16 & 0xF), rd = (int)(op >> 12 & 0xF);
        int sh = (int)(op >> 5 & 3);
        uint offset = imm ? (op >> 4 & 0xF0) | (op & 0xF) : R[op & 0xF];
        uint baseAddr = R[rn];
        uint moved = up ? baseAddr + offset : baseAddr - offset;
        uint addr = pre ? moved : baseAddr;
        if (load)
        {
            uint v;
            switch (sh)
            {
                case 1:
                    v = Read16(addr, false);
                    if ((addr & 1) != 0) v = v >> 8 | v << 24; // misaligned LDRH rotates
                    break;
                case 2: v = (uint)(sbyte)Read8(addr, false); break;
                default:
                    // misaligned LDRSH: a halfword access whose upper byte (the addressed one) is sign-extended
                    v = Read16(addr, false);
                    v = (addr & 1) != 0 ? (uint)(sbyte)(v >> 8) : (uint)(short)v;
                    break;
            }
            if (!pre || wb) R[rn] = moved;
            // a base written back to R15 takes effect after the PC has stepped on, without the internal cycle
            bool pcBase = rd != 15 && rn == 15 && (!pre || wb);
            Idle();
            R[rd] = v;
            if (rd == 15) Jump(v);
            else if (pcBase) Jump(moved + 4);
        }
        else
        {
            uint v = rd == 15 ? R[15] + 4 : R[rd];
            if (sh == 1) Write16(addr, v, false);
            if (!pre || wb) R[rn] = moved;
            _nextSeq = false;
            // a base written back to R15 takes effect after the PC has stepped on (one instruction later)
            if (rn == 15 && (!pre || wb)) Jump(moved + 4);
        }
    }

    void Swap(uint op)
    {
        int rn = (int)(op >> 16 & 0xF), rd = (int)(op >> 12 & 0xF), rm = (int)(op & 0xF);
        uint addr = rn == 15 ? R[15] + 4 : R[rn];
        bool isByte = (op & (1u << 22)) != 0;
        uint src = rm == 15 ? R[15] + 4 : R[rm];
        uint v;
        if (isByte) { v = Read8(addr, false); Write8(addr, src, false); }
        else { v = LoadWordRotated(addr, false); Write32(addr, src, false); }
        Idle();
        R[rd] = v;
        if (rd == 15) Jump(v);
    }

    void BlockTransfer(uint op)
    {
        bool pre = (op & (1u << 24)) != 0, up = (op & (1u << 23)) != 0, psr = (op & (1u << 22)) != 0;
        bool wb = (op & (1u << 21)) != 0, load = (op & (1u << 20)) != 0;
        int rn = (int)(op >> 16 & 0xF);
        uint list = op & 0xFFFF;
        uint baseAddr = R[rn];
        int count = System.Numerics.BitOperations.PopCount(list);
        uint bytes = (uint)count * 4;
        bool empty = list == 0;
        if (empty) { list = 0x8000; bytes = 0x40; } // ARMv4: an empty list moves R15 and steps the base by 64
        // the lowest register goes to the lowest address
        uint start = up ? (pre ? baseAddr + 4 : baseAddr) : (pre ? baseAddr - bytes : baseAddr - bytes + 4);
        uint final = up ? baseAddr + bytes : baseAddr - bytes;
        bool userBank = psr && !(load && (list & 0x8000) != 0);
        int savedMode = Mode;
        if (userBank) SwitchMode(ModeUser);
        uint addr = start;
        bool seq = false;
        if (load)
        {
            if (wb) R[rn] = final;
            for (int r = 0; r < 16; r++)
            {
                if ((list & (1u << r)) == 0) continue;
                R[r] = Read32(addr, seq);
                seq = true;
                addr += 4;
            }
            Idle();
            if (userBank) SwitchMode(savedMode);
            if ((list & 0x8000) != 0)
            {
                if (psr && HasSpsr) Cpsr = Spsr;
                Jump(R[15]);
            }
            else if (wb && rn == 15) Jump(final);
        }
        else
        {
            bool first = true;
            for (int r = 0; r < 16; r++)
            {
                if ((list & (1u << r)) == 0) continue;
                // R15 is stored 12 ahead, unless it is the base and was already written back
                uint v = r == 15 ? (rn == 15 && wb && !first ? R[15] : R[15] + 4) : R[r];
                Write32(addr, v, seq);
                if (first && wb) R[rn] = final; // the base is written back after the first store
                first = false;
                seq = true;
                addr += 4;
            }
            if (userBank) SwitchMode(savedMode);
            _nextSeq = false;
            if (wb && rn == 15) Jump(final);
        }
    }
}
