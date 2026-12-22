namespace Feasibility;

/// <summary>Writes synthetic programs for <see cref="ShIsa"/> (SH-2, or SH-4 with FPU and vector operations). Addresses in
/// registers come from a literal pool after the prologue; R14 holds the loop address (BRA reaches only 4 KB).</summary>
public sealed class ShEncoder : ProgramEncoder
{
    readonly bool _sh4;

    public ShEncoder(bool sh4)
    {
        _sh4 = sh4;
        CodeBase = 0x00010000;
        DataBase = 0x00100000;
        IoBase = 0x05800000;
    }

    public override bool BigEndian => true;

    const int Base = 9, Io = 10, Cnt = 11, SBase = 12, FBase = 13, Loop = 14;
    static int D(int i) => 1 + i;

    void Op2(int n, int m, uint lo, uint hi) => I16(hi << 12 | (uint)n << 8 | (uint)m << 4 | lo);
    void Nop() => I16(0x0009);
    void Mov(int n, int m) { if (n != m) Op2(n, m, 3, 6); }

    protected override uint NopFill => 0x0009;

    protected override void Leaf()
    {
        Op2(D(0), D(1), 0xC, 3);
        Op2(D(2), D(3), 0xA, 2);
        I16(0x000B);
        Nop();
    }

    readonly List<(uint At, uint Value)> _literals = [];

    void LoadLiteral(int n, uint value)
    {
        _literals.Add((Pc, value));
        I16(0xD000 | (uint)n << 8);
    }

    protected override void Prologue(int iterations)
    {
        _literals.Clear();
        LoadLiteral(Base, DataBase);
        LoadLiteral(Io, IoBase);
        LoadLiteral(Cnt, (uint)iterations);
        LoadLiteral(SBase, DataBase + 0x800);
        LoadLiteral(FBase, DataBase + 0x2000);
        int loopLiteral = _literals.Count;
        LoadLiteral(Loop, 0);
        for (int i = 0; i < 8; i++) I16(0xE000 | (uint)D(i) << 8 | (uint)(i * 13 + 5));
        // branch over the pool
        uint bra = Pc;
        I16(0xA000);
        Nop();
        Align(4, 0x0009);
        var at = new uint[_literals.Count];
        for (int i = 0; i < _literals.Count; i++) { at[i] = Pc; W32(_literals[i].Value); }
        Patch16(bra, 0xA000 | (((Pc - (bra + 4)) >> 1) & 0xFFF));
        for (int i = 0; i < _literals.Count; i++)
        {
            uint ins = _literals[i].At;
            Patch16(ins, Read16(ins) | ((at[i] - ((ins & ~3u) + 4)) >> 2));
        }
        // the loop starts here: patch its address into the pool
        Patch32(at[loopLiteral], Pc);
    }

    protected override void LoopTop()
    {
        if (!_sh4) return;
        Mov(0, FBase);
        for (uint f = 0; f < 16; f++) I16(0xF009 | f << 8);
    }

    protected override Action<uint>? Op(in AOp op)
    {
        int d = D(op.D), a = D(op.A), b = D(op.B);
        switch (op.K)
        {
            case AKind.Alu:
                if (op.Sub is 5 or 6)
                {
                    Op2(a, b, op.Sub == 5 ? 7u : 8u, op.Sub == 5 ? 3u : 2u);
                    break;
                }
                Mov(d, a);
                switch (op.Sub)
                {
                    case 0 or 7: Op2(d, b, 0xC, 3); break;
                    case 1: Op2(d, b, 8, 3); break;
                    case 2: Op2(d, b, 9, 2); break;
                    case 3: Op2(d, b, 0xB, 2); break;
                    default: Op2(d, b, 0xA, 2); break;
                }
                break;
            case AKind.AluImm:
                if (op.Sub == 1) { I16(0xE000 | (uint)d << 8 | (uint)op.Imm); break; }
                Mov(d, a);
                I16(0x7000 | (uint)d << 8 | (uint)op.Imm);
                break;
            case AKind.Shift:
                Mov(d, a);
                I16(0x4000 | (uint)d << 8 | (op.Sub % 6) switch { 0 => 0x08u, 1 => 0x09u, 2 => 0x00u, 3 => 0x01u, 4 => 0x21u, _ => 0x18u });
                break;
            case AKind.Mul:
                Op2(a, b, 7, 0);
                I16(0x001A | (uint)d << 8);
                break;
            case AKind.Load:
                if (op.Sub == 2) Op2(d, Base, op.D % 2 == 0 ? 1u : 0u, 6);
                else Op2(d, Base, (uint)op.Imm / 4, 5);
                break;
            case AKind.Store:
                if (op.Sub == 2) Op2(SBase, d, op.D % 2 == 0 ? 1u : 0u, 2);
                else Op2(SBase, d, (uint)op.Imm / 4, 1);
                break;
            case AKind.LoadIo: Op2(d, Io, (uint)op.Imm / 4, 5); break;
            case AKind.StoreIo: Op2(Io, d, (uint)op.Imm / 4, 1); break;
            case AKind.Branch:
            {
                Mov(0, a);
                I16(0xC801);
                uint at = Pc;
                I16(0x8900);
                return target => Patch16(at, 0x8900 | (((target - (at + 4)) >> 1) & 0xFF));
            }
            case AKind.Call:
                I16(0xB000 | (((LeafAddress - (Pc + 4)) >> 1) & 0xFFF));
                Nop();
                break;
            case AKind.FLoad when _sh4:
                I16(0xE000 | (uint)(op.Imm & 0x7C));
                I16(0xF006 | (uint)op.D << 8 | (uint)FBase << 4);
                break;
            case AKind.FStore when _sh4:
                I16(0xE000 | (uint)(op.Imm & 0x7C));
                I16(0xF007 | (uint)SBase << 8 | (uint)op.D << 4);
                break;
            case AKind.FAdd when _sh4: FOp(op, op.Sub % 3 == 2 ? 1u : 0u); break;
            case AKind.FMul when _sh4: FOp(op, 2); break;
            case AKind.FDiv when _sh4: FOp(op, 3); break;
            case AKind.FMadd when _sh4: I16(0xF00E | (uint)op.D << 8 | (uint)op.A << 4); break;
            case AKind.VDot when _sh4: I16(0xF0ED | (uint)(2 + (op.D & 1)) << 10 | (uint)(2 + (op.A & 1)) << 8); break;
            case AKind.VXform when _sh4: I16(0xF1FD | (uint)(2 + (op.D & 1)) << 10); break;
            default: Mov(d, a); Op2(d, b, 0xC, 3); break;
        }
        return null;
    }

    void FOp(in AOp op, uint lo)
    {
        if (op.D != op.A) I16(0xF00C | (uint)op.D << 8 | (uint)op.A << 4);
        I16(0xF000 | lo | (uint)op.D << 8 | (uint)op.B << 4);
    }

    protected override void LoopEnd(uint loop)
    {
        I16(0x4010 | (uint)Cnt << 8);
        uint bt = Pc;
        I16(0x8900);
        I16(0x402B | (uint)Loop << 8);
        Nop();
        Patch16(bt, 0x8900 | (((Pc - (bt + 4)) >> 1) & 0xFF));
    }

    protected override void HaltHere()
    {
        I16(0xAFFE);
        Nop();
    }
}
