namespace Feasibility;

/// <summary>Writes synthetic GPU / DSP programs for <see cref="JaguarIsa"/>: loads through (R14+n), stores through (R15+n),
/// I/O through a register, delay slots holding a NOP, the loop jumping through R30.</summary>
public sealed class JaguarEncoder : ProgramEncoder
{
    public JaguarEncoder()
    {
        CodeBase = 0x00030000;
        DataBase = 0x00100000;
        IoBase = 0x00F10000;
    }

    public override bool BigEndian => true;

    const uint Base = 14, SBase = 15, Io = 12, Cnt = 10, LoopReg = 30;

    void Ins(uint op, uint r1, uint r2) => I16(op << 10 | (r1 & 31) << 5 | r2);
    void Nop() => Ins(57, 0, 0);

    void Movei(uint r, uint v)
    {
        Ins(38, 0, r);
        W16(v & 0xFFFF);
        W16(v >> 16);
    }

    void Move(uint d, uint a) { if (d != a) Ins(34, a, d); }

    protected override uint NopFill => 57u << 10;

    // the GPU has no call instruction: games inline or jump through a register, so the leaf is not used
    protected override void Leaf() => Nop();

    protected override void Prologue(int iterations)
    {
        Movei(Base, DataBase);
        Movei(SBase, DataBase + 0x800);
        Movei(Io, IoBase);
        Movei(Cnt, (uint)iterations);
        Movei(LoopReg, Pc + 6 * 8 + 6);
        for (uint i = 0; i < 8; i++) Movei(i, i * 37 + 5);
    }

    protected override Action<uint>? Op(in AOp op)
    {
        uint d = (uint)op.D, a = (uint)op.A, b = (uint)op.B;
        switch (op.K)
        {
            case AKind.Alu:
                Move(d, a);
                Ins(op.Sub switch { 0 or 5 => 0u, 1 or 6 => 4u, 2 => 9u, 3 => 10u, 4 => 11u, _ => 0u }, b, d);
                break;
            case AKind.AluImm:
                if (op.Sub == 1) { Ins(35, (uint)op.Imm & 31, d); break; }
                Move(d, a);
                Ins(op.Sub % 2 == 0 ? 2u : 6u, (uint)op.Imm & 31, d);
                break;
            case AKind.Shift:
                Move(d, a);
                Ins((op.Sub % 3) switch { 0 => 24u, 1 => 25u, _ => 27u }, (uint)op.Imm, d);
                break;
            case AKind.Mul:
                Move(d, a);
                Ins(op.Sub < 4 ? 16u : 17u, b, d);
                break;
            case AKind.Div:
                Move(d, a);
                Ins(21, b, d);
                break;
            case AKind.Load:
                if (op.Sub == 2) Ins(op.D % 2 == 0 ? 40u : 39u, Base, d);
                else Ins(43, (uint)op.Imm / 4 + 1, d);
                break;
            case AKind.Store: Ins(50, (uint)op.Imm / 4 + 1, d); break;
            case AKind.LoadIo: Ins(41, Io, d); break;
            case AKind.StoreIo: Ins(47, Io, d); break;
            case AKind.Branch:
            {
                Ins(13, 0, a);
                uint at = Pc;
                Ins(53, 0, 2);
                Nop();
                return target => Patch16(at, Read16(at) | ((((target - (at + 2)) >> 1) & 31) << 5));
            }
            default: Move(d, a); Ins(0, b, d); break;
        }
        return null;
    }

    protected override void LoopEnd(uint loop)
    {
        Ins(6, 1, Cnt);
        Ins(52, LoopReg, 1);
        Nop();
    }

    protected override void HaltHere()
    {
        Ins(53, 31, 0);
        Nop();
    }
}
