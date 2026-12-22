namespace Feasibility;

/// <summary>Writes synthetic programs for <see cref="ArmIsa"/>: conditional instructions after compares, shifted operands,
/// STMFD / LDMFD around calls, as compiled ARM code has them.</summary>
public sealed class ArmEncoder : ProgramEncoder
{
    public ArmEncoder()
    {
        CodeBase = 0x00010000;
        DataBase = 0x00100000;
        IoBase = 0x03400000;
    }

    public override bool BigEndian => false;

    const uint Al = 14u << 28;
    const uint Base = 8, Io = 9, Cnt = 10, SBase = 11, Sp = 13, Lr = 14;
    static uint D(int i) => (uint)i;

    /// <summary>Data processing: opcode, S, Rn, Rd, operand 2 (already encoded).</summary>
    void Dp(uint cond, uint opc, bool s, uint rn, uint rd, uint op2) =>
        I32(cond | opc << 21 | (s ? 1u << 20 : 0) | rn << 16 | rd << 12 | op2);

    static uint ImmOp(uint v) => 1u << 25 | (v & 0xFF);
    static uint RegOp(uint rm, uint type = 0, uint amount = 0) => amount << 7 | type << 5 | rm;

    void Mov32(uint rd, uint v)
    {
        Dp(Al, 13, false, 0, rd, ImmOp(v & 0xFF));
        for (int sh = 8; sh < 32; sh += 8)
        {
            uint b = (v >> sh) & 0xFF;
            // an 8-bit value rotated right by 32 - sh puts it at bit sh
            if (b != 0) Dp(Al, 12, false, rd, rd, 1u << 25 | (uint)((32 - sh) / 2) << 8 | b);
        }
    }

    protected override void Leaf()
    {
        I32(Al | 0x092D0000 | 1u << 4 | 1u << (int)Lr);
        Dp(Al, 4, false, D(0), D(0), RegOp(D(1)));
        Dp(Al, 1, false, D(2), D(2), RegOp(D(3)));
        I32(Al | 0x08BD0000 | 1u << 4 | 1u << 15);
    }

    protected override void Prologue(int iterations)
    {
        Mov32(Base, DataBase);
        Mov32(SBase, DataBase + 0x800);
        Mov32(Io, IoBase);
        Mov32(Cnt, (uint)iterations);
        Mov32(Sp, 0x0007F000);
        for (int i = 0; i < 8; i++) Dp(Al, 13, false, 0, D(i), ImmOp((uint)(i * 37 + 5)));
    }

    protected override Action<uint>? Op(in AOp op)
    {
        uint d = D(op.D), a = D(op.A), b = D(op.B);
        switch (op.K)
        {
            case AKind.Alu:
                switch (op.Sub)
                {
                    case 0: Dp(Al, 4, false, a, d, RegOp(b)); break;
                    case 1: Dp(Al, 2, false, a, d, RegOp(b)); break;
                    case 2: Dp(Al, 0, false, a, d, RegOp(b)); break;
                    case 3: Dp(Al, 12, false, a, d, RegOp(b)); break;
                    case 4: Dp(Al, 1, false, a, d, RegOp(b)); break;
                    case 5: Dp(Al, 4, false, a, d, RegOp(b, 0, 2)); break;
                    case 6: Dp(Al, 2, true, a, d, RegOp(b)); break;
                    default: Dp(Al, 10, true, a, 0, RegOp(b)); break;
                }
                break;
            case AKind.AluImm:
                Dp(Al, (op.Sub & 3) switch { 0 => 4u, 1 => 2u, 2 => 0u, _ => 12u }, false, a, d, ImmOp((uint)op.Imm));
                break;
            case AKind.Shift: Dp(Al, 13, false, 0, d, RegOp(a, (uint)op.Sub % 3, (uint)op.Imm)); break;
            case AKind.Mul:
                if (op.Sub < 5) I32(Al | d << 16 | b << 8 | 0x90 | a);
                else I32(Al | 1u << 21 | d << 16 | d << 12 | b << 8 | 0x90 | a);
                break;
            case AKind.CondAlu:
                Dp(Al, 10, true, a, 0, RegOp(b));
                Dp((uint)(op.Sub switch { 0 => 0, 1 => 1, 2 => 10, 3 => 11, 4 => 12, 5 => 13, 6 => 2, _ => 3 }) << 28, 4, false, d, d, ImmOp(1));
                break;
            case AKind.Load:
                I32(Al | 0x05900000 | (op.Sub == 2 ? 1u << 22 : 0) | Base << 16 | d << 12 | (uint)op.Imm);
                break;
            case AKind.Store:
                I32(Al | 0x05800000 | (op.Sub == 2 ? 1u << 22 : 0) | SBase << 16 | d << 12 | (uint)op.Imm);
                break;
            case AKind.LoadIo: I32(Al | 0x05900000 | Io << 16 | d << 12 | (uint)op.Imm); break;
            case AKind.StoreIo: I32(Al | 0x05800000 | Io << 16 | d << 12 | (0x40 + (uint)op.Imm)); break;
            case AKind.Branch:
            {
                Dp(Al, 8, true, a, 0, ImmOp(1));
                uint at = Pc;
                I32(0x0A000000);
                return target => Patch32(at, Read32(at) | (((target - (at + 8)) >> 2) & 0xFFFFFF));
            }
            case AKind.Call: I32(Al | 0x0B000000 | (((LeafAddress - (Pc + 8)) >> 2) & 0xFFFFFF)); break;
            default: Dp(Al, 4, false, a, d, RegOp(b)); break;
        }
        return null;
    }

    protected override void LoopEnd(uint loop)
    {
        Dp(Al, 2, true, Cnt, Cnt, ImmOp(1));
        I32(0x1A000000 | (((loop - (Pc + 8)) >> 2) & 0xFFFFFF));
    }

    protected override void HaltHere() => I32(Al | 0x0A000000 | 0xFFFFFE);
}
