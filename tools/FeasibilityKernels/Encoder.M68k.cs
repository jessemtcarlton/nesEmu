namespace Feasibility;

/// <summary>Writes synthetic programs for the 68000 (our M68kCore): D0-D5 data, D6 spare, D7 the loop counter, A0 the
/// load base, A1 the I/O registers, A2 the store base. Encodings: Motorola's M68000 programmer's reference manual.</summary>
public sealed class M68kEncoder : ProgramEncoder
{
    public M68kEncoder()
    {
        CodeBase = 0x00010000;
        DataBase = 0x00100000;
        IoBase = 0x00A00000;
    }

    public override bool BigEndian => true;

    static uint D(int i) => (uint)(i % 6);

    void Move(uint d, uint a) { if (d != a) I16(0x2000 | d << 9 | a); }

    void Long(uint v) { W16(v >> 16); W16(v & 0xFFFF); }

    protected override void Leaf()
    {
        I16(0xD080 | 0u << 9 | 1);
        I16(0xB180 | 3u << 9 | 2);
        I16(0x4E75);
    }

    protected override void Prologue(int iterations)
    {
        I16(0x41F9); Long(DataBase);
        I16(0x43F9); Long(IoBase);
        I16(0x45F9); Long(DataBase + 0x800);
        I16(0x2E3C); Long((uint)iterations);
        for (uint i = 0; i < 6; i++) I16(0x7000 | i << 9 | (i * 37 + 5) & 0x7F);
    }

    protected override Action<uint>? Op(in AOp op)
    {
        uint d = D(op.D), a = D(op.A), b = D(op.B);
        switch (op.K)
        {
            case AKind.Alu:
                Move(d, a);
                switch (op.Sub)
                {
                    case 1: I16(0x9080 | d << 9 | b); break;
                    case 2: I16(0xC080 | d << 9 | b); break;
                    case 3: I16(0x8080 | d << 9 | b); break;
                    case 4: I16(0xB180 | b << 9 | d); break;
                    default: I16(0xD080 | d << 9 | b); break;
                }
                break;
            case AKind.AluImm:
                Move(d, a);
                switch (op.Sub)
                {
                    case 0 or 1: I16(0x5080 | ((uint)op.Imm & 7) << 9 | d); break;
                    case 2: I16(0x0280 | d); Long((uint)op.Imm); break;
                    case 3: I16(0x0080 | d); Long((uint)op.Imm); break;
                    default: I16(0x0680 | d); Long((uint)op.Imm); break;
                }
                break;
            case AKind.Shift:
                Move(d, a);
                I16((op.Sub % 3) switch { 0 => 0xE188u, 1 => 0xE088u, _ => 0xE080u } | ((uint)op.Imm & 7) << 9 | d);
                break;
            case AKind.Mul:
                Move(d, a);
                I16(0xC0C0 | d << 9 | b);
                break;
            case AKind.Load:
                I16((op.Sub == 2 ? 0x3028u : 0x2028u) | d << 9);
                W16((uint)op.Imm);
                break;
            case AKind.Store:
                I16((op.Sub == 2 ? 0x3540u : 0x2540u) | d);
                W16((uint)op.Imm);
                break;
            case AKind.LoadIo: I16(0x3029 | d << 9); W16((uint)op.Imm); break;
            case AKind.StoreIo: I16(0x3340 | d); W16(0x40 + (uint)op.Imm); break;
            case AKind.Branch:
            {
                I16(0x0800 | a);
                W16(0);
                uint at = Pc;
                I16(0x6700);
                return target => Patch16(at, 0x6700 | ((target - (at + 2)) & 0xFF));
            }
            case AKind.Call:
                I16(0x6100);
                W16((LeafAddress - Pc) & 0xFFFF);
                break;
            default: Move(d, a); I16(0xD080 | d << 9 | b); break;
        }
        return null;
    }

    protected override void LoopEnd(uint loop)
    {
        I16(0x5387);
        I16(0x6600);
        W16((loop - Pc) & 0xFFFF);
    }

    protected override void HaltHere() => I16(0x60FE);
}
