using System.Runtime.CompilerServices;
using NesCore;

namespace GbaCore;

// The decode cache for ARM code (docs/site/feasibility.md): the plain interpreter's 4096-entry table (opcode bits 27-20 and 7-4,
// Arm7.Arm.cs) with the data-processing instructions split by their opcode (ArmOps), so ExecuteArmDecoded reaches the operation
// in one dispatch where the plain one dispatches on the format and then on the opcode; and an always-condition skips the
// condition test. Keyed by the opcode word, not by its address, the table is never stale: self-modifying code, code copied to
// IWRAM or EWRAM, a DMA over code and bank switches change the word the pipeline fetched, and with it the entry used. The fetches
// and every other bus access are the same calls in the same order, so the timing, the prefetch buffer and the open bus are
// unchanged. Nothing of it is in save states. THUMB keeps the plain interpreter: a 1024-entry table of its 60 operations
// measured no faster than the format tests of Arm7.Thumb.cs (the fetch and its timing are most of a THUMB instruction's cost).
public sealed partial class Arm7
{
    /// <summary>ARM instructions run through the decoded table (true, the default); false runs the plain interpreter. A hidden
    /// test switch: both give the same results, the equivalence check (NesTest dcachetest) runs them side by side.</summary>
    [NonState] public bool DecodeCache = true;

    /// <summary>ARM operations: the data-processing instructions by opcode (bits 24-21), then the other formats.</summary>
    enum ArmDecodedOp : byte
    {
        And, Eor, Sub, Rsb, Add, Adc, Sbc, Rsc, Tst, Teq, Cmp, Cmn, Orr, Mov, Bic, Mvn,
        Mrs, MsrReg, MsrImm, Mul, MulLong, Swap, Bx, Halfword, SingleImm, SingleReg, Block, Branch, Swi, Undefined,
    }

    static readonly ArmDecodedOp[] ArmOps = BuildArmOps();

    static ArmDecodedOp[] BuildArmOps()
    {
        var t = new ArmDecodedOp[4096];
        for (int i = 0; i < t.Length; i++)
        {
            t[i] = ArmTable[i] switch
            {
                ArmOp.DataImm or ArmOp.DataRegImmShift or ArmOp.DataRegRegShift => (ArmDecodedOp)(i >> 5 & 0xF),
                ArmOp.Mrs => ArmDecodedOp.Mrs,
                ArmOp.MsrReg => ArmDecodedOp.MsrReg,
                ArmOp.MsrImm => ArmDecodedOp.MsrImm,
                ArmOp.Mul => ArmDecodedOp.Mul,
                ArmOp.MulLong => ArmDecodedOp.MulLong,
                ArmOp.Swap => ArmDecodedOp.Swap,
                ArmOp.Bx => ArmDecodedOp.Bx,
                ArmOp.Halfword => ArmDecodedOp.Halfword,
                ArmOp.SingleImm => ArmDecodedOp.SingleImm,
                ArmOp.SingleReg => ArmDecodedOp.SingleReg,
                ArmOp.Block => ArmDecodedOp.Block,
                ArmOp.Branch => ArmDecodedOp.Branch,
                ArmOp.Swi => ArmDecodedOp.Swi,
                _ => ArmDecodedOp.Undefined,
            };
        }
        return t;
    }

    /// <summary>The second operand of a data-processing instruction (an immediate, a register shifted by an immediate, or by a
    /// register: then one internal cycle and the PC read 12 ahead), its shifter carry, and the first operand, as
    /// <see cref="ExecuteArm"/> computes them.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    uint Operand2(uint op, out bool carry, out uint a)
    {
        if ((op & 0x02000000) != 0)
        {
            uint imm = op & 0xFF;
            int rot = (int)(op >> 7 & 0x1E);
            carry = C;
            if (rot != 0)
            {
                imm = imm >> rot | imm << (32 - rot);
                carry = (imm & 0x80000000) != 0;
            }
            a = R[(op >> 16) & 0xF];
            return imm;
        }
        if ((op & 0x10) == 0)
        {
            uint v = ShiftImm(R[op & 0xF], (int)(op >> 5 & 3), (int)(op >> 7 & 0x1F), out carry);
            a = R[(op >> 16) & 0xF];
            return v;
        }
        Idle();
        int rmi = (int)(op & 0xF), rni = (int)(op >> 16 & 0xF);
        uint rm = rmi == 15 ? R[15] + 4 : R[rmi];
        a = rni == 15 ? R[15] + 4 : R[rni];
        return ShiftReg(rm, (int)(op >> 5 & 3), (int)(R[(op >> 8) & 0xF] & 0xFF), out carry);
    }

    /// <summary>A data-processing result to Rd; to R15 it jumps (and with S restores the CPSR from the SPSR).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void DataResult(uint op, uint res)
    {
        int rd = (int)(op >> 12 & 0xF);
        R[rd] = res;
        if (rd == 15)
        {
            if ((op & (1u << 20)) != 0 && HasSpsr) Cpsr = Spsr;
            Jump(res);
        }
    }

    /// <summary>Runs an ARM opcode whose condition passed through <see cref="ArmOps"/>: the same operations as
    /// <see cref="ExecuteArm"/>, in the same order.</summary>
    void ExecuteArmDecoded(uint op)
    {
        bool s = (op & (1u << 20)) != 0;
        uint a, b;
        bool c;
        switch (ArmOps[(op >> 16 & 0xFF0) | (op >> 4 & 0xF)])
        {
            case ArmDecodedOp.And: b = Operand2(op, out c, out a); { uint r = a & b; if (s) Logical(r, c); DataResult(op, r); } return;
            case ArmDecodedOp.Eor: b = Operand2(op, out c, out a); { uint r = a ^ b; if (s) Logical(r, c); DataResult(op, r); } return;
            case ArmDecodedOp.Sub: b = Operand2(op, out _, out a); DataResult(op, Sub(a, b, s)); return;
            case ArmDecodedOp.Rsb: b = Operand2(op, out _, out a); DataResult(op, Sub(b, a, s)); return;
            case ArmDecodedOp.Add: b = Operand2(op, out _, out a); DataResult(op, Add(a, b, s)); return;
            case ArmDecodedOp.Adc: b = Operand2(op, out _, out a); DataResult(op, Adc(a, b, s)); return;
            case ArmDecodedOp.Sbc: b = Operand2(op, out _, out a); DataResult(op, Sbc(a, b, s)); return;
            case ArmDecodedOp.Rsc: b = Operand2(op, out _, out a); DataResult(op, Sbc(b, a, s)); return;
            case ArmDecodedOp.Tst: b = Operand2(op, out c, out a); if (s) Logical(a & b, c); TestOpPc((int)(op >> 12 & 0xF), s); return;
            case ArmDecodedOp.Teq: b = Operand2(op, out c, out a); if (s) Logical(a ^ b, c); TestOpPc((int)(op >> 12 & 0xF), s); return;
            case ArmDecodedOp.Cmp: b = Operand2(op, out _, out a); if (s) Sub(a, b, true); TestOpPc((int)(op >> 12 & 0xF), s); return;
            case ArmDecodedOp.Cmn: b = Operand2(op, out _, out a); if (s) Add(a, b, true); TestOpPc((int)(op >> 12 & 0xF), s); return;
            case ArmDecodedOp.Orr: b = Operand2(op, out c, out a); { uint r = a | b; if (s) Logical(r, c); DataResult(op, r); } return;
            case ArmDecodedOp.Mov: b = Operand2(op, out c, out _); if (s) Logical(b, c); DataResult(op, b); return;
            case ArmDecodedOp.Bic: b = Operand2(op, out c, out a); { uint r = a & ~b; if (s) Logical(r, c); DataResult(op, r); } return;
            case ArmDecodedOp.Mvn: b = Operand2(op, out c, out _); if (s) Logical(~b, c); DataResult(op, ~b); return;
            case ArmDecodedOp.SingleImm: SingleTransfer(op, op & 0xFFF); return;
            case ArmDecodedOp.Branch:
            {
                int off = (int)(op << 8) >> 6;
                if ((op & (1u << 24)) != 0) R[14] = R[15] - 4;
                Jump((uint)(R[15] + off));
                return;
            }
            default: ExecuteArm(op); return; // the other formats: the plain interpreter's handlers, one dispatch more
        }
    }
}
