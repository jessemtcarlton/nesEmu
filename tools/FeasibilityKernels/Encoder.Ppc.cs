namespace Feasibility;

/// <summary>Writes synthetic programs for <see cref="PpcIsa"/> (Gekko: GQR0 = float, GQR1 = signed 16-bit, scale 8).</summary>
public sealed class PpcEncoder : ProgramEncoder
{
    public PpcEncoder()
    {
        CodeBase = 0x80010000;
        DataBase = 0x80100000;
        IoBase = 0xCC000000;
    }

    public override bool BigEndian => true;

    const uint Base = 28, Io = 29, Tmp = 11, CntSrc = 30, FBase = 27, FsBase = 26;
    static uint D(int i) => 3 + (uint)i;

    void Df(uint op, uint d, uint a, int imm) => I32(op << 26 | d << 21 | a << 16 | ((uint)imm & 0xFFFF));
    void X(uint s, uint a, uint b, uint xo, bool rc = false) => I32(31u << 26 | s << 21 | a << 16 | b << 11 | xo << 1 | (rc ? 1u : 0));
    void A(uint op, uint d, uint a, uint b, uint c, uint xo) => I32(op << 26 | d << 21 | a << 16 | b << 11 | c << 6 | xo << 1);
    void Rlwinm(uint a, uint s, uint sh, uint mb, uint me) => I32(21u << 26 | s << 21 | a << 16 | sh << 11 | mb << 6 | me << 1);

    void Li32(uint r, uint v)
    {
        Df(15, r, 0, (int)(v >> 16));
        Df(24, r, r, (int)(v & 0xFFFF));
    }

    protected override void Leaf()
    {
        X(D(0), D(0), D(1), 266);
        X(D(2), D(2), D(3), 316);
        I32(0x4E800020);
    }

    protected override void Prologue(int iterations)
    {
        Li32(Base, DataBase);
        Li32(Io, IoBase);
        Li32(FBase, DataBase + 0x2000);
        Li32(FsBase, DataBase + 0x3000);
        Li32(CntSrc, (uint)iterations);
        X(CntSrc, 9, 0, 467);
        for (int i = 0; i < 8; i++) Df(14, D(i), 0, i * 37 + 5);
    }

    protected override void LoopTop()
    {
        for (uint f = 0; f < 8; f++) Df(f < 4 ? 50u : 48u, f, Base, 0x2000 + (int)f * 8);
        for (uint p = 8; p < 16; p++) I32(56u << 26 | p << 21 | FBase << 16 | ((p - 8) * 8));
    }

    protected override Action<uint>? Op(in AOp op)
    {
        uint d = D(op.D), a = D(op.A), b = D(op.B);
        switch (op.K)
        {
            case AKind.Alu:
                switch (op.Sub)
                {
                    case 0 or 5: X(d, a, b, 266); break;
                    case 1: X(d, a, b, 40); break;
                    case 2: X(a, d, b, 28); break;
                    case 3: X(a, d, b, 444); break;
                    case 4: X(a, d, b, 316); break;
                    case 6: X(a, d, b, 60); break;
                    default: X(d, a, b, 266, rc: true); break;
                }
                break;
            case AKind.AluImm:
                switch (op.Sub & 3)
                {
                    case 0 or 1: Df(14, d, a, op.Imm); break;
                    case 2: Df(24, a, d, op.Imm); break;
                    default: Df(26, a, d, op.Imm); break;
                }
                break;
            case AKind.Shift:
                if (op.Sub % 2 == 0) Rlwinm(d, a, (uint)op.Imm, 0, 31 - (uint)op.Imm);
                else X(a, d, (uint)op.Imm, 824);
                break;
            case AKind.Mul: X(d, a, b, 235); break;
            case AKind.Div: X(d, a, b, 491); break;
            case AKind.Load: Df(op.Sub == 2 ? (op.D % 2 == 0 ? 40u : 34u) : 32u, d, Base, op.Imm); break;
            case AKind.Store: Df(op.Sub == 2 ? (op.D % 2 == 0 ? 44u : 38u) : 36u, d, Base, 0x800 + op.Imm); break;
            case AKind.LoadIo: Df(32, d, Io, op.Imm); break;
            case AKind.StoreIo: Df(36, d, Io, 0x40 + op.Imm); break;
            case AKind.Branch:
            {
                Df(28, a, Tmp, 1);
                uint at = Pc;
                I32(16u << 26 | 12u << 21 | 2u << 16);
                return target => Patch32(at, Read32(at) | ((target - at) & 0xFFFC));
            }
            case AKind.Call: I32(18u << 26 | ((LeafAddress - Pc) & 0x03FFFFFC) | 1); break;
            case AKind.FLoad: Df(op.Sub % 2 == 0 ? 48u : 50u, (uint)op.D, Base, 0x2000 + (op.Imm & ~7)); break;
            case AKind.FStore: Df(op.Sub % 2 == 0 ? 52u : 54u, (uint)op.D, Base, 0x3000 + (op.Imm & ~7)); break;
            case AKind.FAdd: A(op.Sub % 2 == 0 ? 59u : 63u, (uint)op.D, (uint)op.A, (uint)op.B, 0, op.Sub % 3 == 2 ? 20u : 21u); break;
            case AKind.FMul: A(op.Sub % 2 == 0 ? 59u : 63u, (uint)op.D, (uint)op.A, 0, (uint)op.B, 25); break;
            case AKind.FMadd: A(op.Sub % 2 == 0 ? 59u : 63u, (uint)op.D, (uint)op.A, (uint)op.D, (uint)op.B, 29); break;
            case AKind.FDiv: A(59, (uint)op.D, (uint)op.A, (uint)op.B, 0, 18); break;
            case AKind.PLoad:
            {
                uint gqr = (uint)op.Sub & 1;
                I32(56u << 26 | (8 + (uint)op.D) << 21 | (gqr == 0 ? FBase : Base) << 16 | gqr << 12 | (uint)op.Imm);
                break;
            }
            case AKind.PStore: I32(60u << 26 | (8 + (uint)op.D) << 21 | FsBase << 16 | (uint)op.Imm); break;
            case AKind.PAdd: A(4, 8 + (uint)op.D, 8 + (uint)op.A, 8 + (uint)op.B, 0, op.Sub % 2 == 0 ? 21u : 20u); break;
            case AKind.PMul: A(4, 8 + (uint)op.D, 8 + (uint)op.A, 0, 8 + (uint)op.B, 25); break;
            case AKind.PMadd: A(4, 8 + (uint)op.D, 8 + (uint)op.A, 8 + (uint)op.D, 8 + (uint)op.B, 29); break;
            default: X(d, a, b, 266); break;
        }
        return null;
    }

    protected override void LoopEnd(uint loop) => I32(16u << 26 | 16u << 21 | ((loop - Pc) & 0xFFFC));

    protected override void HaltHere() => I32(18u << 26);
}
