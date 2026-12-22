namespace Feasibility;

/// <summary>Writes synthetic programs for <see cref="MipsIsa"/> (kseg0 addresses; delay slots hold a NOP).</summary>
public sealed class MipsEncoder : ProgramEncoder
{
    readonly MipsVariant _v;

    public MipsEncoder(MipsVariant v)
    {
        _v = v;
        CodeBase = 0x80010000;
        DataBase = 0x80100000;
        IoBase = 0xBF800000;
    }

    public override bool BigEndian => _v == MipsVariant.Vr4300;

    const uint Base = 16, Io = 17, Cnt = 18, Tmp = 1, Ra = 31;
    static uint D(int i) => 8 + (uint)i;

    void R(uint rs, uint rt, uint rd, uint sa, uint fn) => I32(rs << 21 | rt << 16 | rd << 11 | sa << 6 | fn);
    void Imm(uint op, uint rs, uint rt, int imm) => I32(op << 26 | rs << 21 | rt << 16 | ((uint)imm & 0xFFFF));
    void Nop() => I32(0);

    void Li(uint rt, uint value)
    {
        Imm(15, 0, rt, (int)(value >> 16));
        Imm(13, rt, rt, (int)(value & 0xFFFF));
    }

    void Cop1(uint fmt, uint ft, uint fs, uint fd, uint fn) => I32(17u << 26 | fmt << 21 | ft << 16 | fs << 11 | fd << 6 | fn);
    void Cop2(uint ft, uint fs, uint fd, uint fn) => I32(18u << 26 | 1u << 25 | 0xFu << 21 | ft << 16 | fs << 11 | fd << 6 | fn);
    void Mmi(uint rs, uint rt, uint rd, uint sa, uint fn) => I32(28u << 26 | rs << 21 | rt << 16 | rd << 11 | sa << 6 | fn);

    bool X64 => _v != MipsVariant.R3000A;
    bool Fpu => _v != MipsVariant.R3000A;

    protected override void Leaf()
    {
        R(D(0), D(1), D(0), 0, 33);
        R(D(2), D(3), D(2), 0, 38);
        R(Ra, 0, 0, 0, 8);
        Nop();
    }

    protected override void Prologue(int iterations)
    {
        Li(Base, DataBase);
        Li(Io, IoBase);
        Li(Cnt, (uint)iterations);
        for (int i = 0; i < 8; i++) Imm(9, 0, D(i), i * 37 + 5);
    }

    protected override void LoopTop()
    {
        // FP / vector registers from the float area (+0x2000)
        if (_v == MipsVariant.Vr4300) for (uint f = 0; f < 8; f++) Imm(f < 4 ? 53u : 49u, Base, f, 0x2000 + (int)f * 8);
        else if (_v == MipsVariant.R5900)
        {
            for (uint f = 0; f < 8; f++) Imm(49, Base, f, 0x2000 + (int)f * 4);
            for (uint v = 1; v <= 8; v++) Imm(54, Base, v, 0x2000 + (int)v * 16);
        }
    }

    protected override Action<uint>? Op(in AOp op)
    {
        uint d = D(op.D), a = D(op.A), b = D(op.B);
        switch (op.K)
        {
            case AKind.Alu:
                R(a, b, d, 0, op.Sub switch { 0 => 33u, 1 => 35u, 2 => 36u, 3 => 37u, 4 => 38u, 5 => 42u, 6 => 39u, _ => X64 ? 45u : 43u });
                break;
            case AKind.AluImm:
                switch (op.Sub & 3)
                {
                    case 0 or 1: Imm(op.Sub == 1 && X64 ? 25u : 9u, a, d, op.Imm); break;
                    case 2: Imm(op.Sub == 2 ? 12u : 13u, a, d, op.Imm); break;
                    default: Imm(op.Sub == 3 ? 14u : 10u, a, d, op.Imm); break;
                }
                break;
            case AKind.Shift:
                R(0, a, d, (uint)op.Imm, (op.Sub % 3) switch { 0 => 0u, 1 => 2u, _ => 3u });
                break;
            case AKind.Mul:
                R(a, b, 0, 0, op.Sub < 6 ? 24u : 25u);
                R(0, 0, d, 0, 18);
                break;
            case AKind.Div:
                R(a, b, 0, 0, 27);
                R(0, 0, d, 0, 18);
                break;
            case AKind.Load:
                if (op.Sub == 2) Imm(op.D % 2 == 0 ? 33u : 36u, Base, d, op.Imm);
                else Imm(op.Sub == 1 && X64 && op.D % 4 == 0 ? 55u : 35u, Base, d, op.Imm & ~7);
                break;
            case AKind.Store:
                if (op.Sub == 2) Imm(op.D % 2 == 0 ? 41u : 40u, Base, d, 0x800 + op.Imm);
                else Imm(op.Sub == 1 && X64 && op.D % 4 == 0 ? 63u : 43u, Base, d, 0x800 + (op.Imm & ~7));
                break;
            case AKind.LoadIo: Imm(35, Io, d, op.Imm); break;
            case AKind.StoreIo: Imm(43, Io, d, 0x40 + op.Imm); break;
            case AKind.Branch:
            {
                Imm(12, a, Tmp, 1);
                uint at = Pc;
                Imm(4, Tmp, 0, 0);
                Nop();
                return target => Patch32(at, Read32(at) | (((target - (at + 4)) >> 2) & 0xFFFF));
            }
            case AKind.Call:
                I32(3u << 26 | ((LeafAddress >> 2) & 0x03FFFFFF));
                Nop();
                break;
            case AKind.FLoad when Fpu:
                Imm(_v == MipsVariant.Vr4300 && op.Sub % 2 == 1 ? 53u : 49u, Base, (uint)op.D, 0x2000 + (op.Imm & ~7));
                break;
            case AKind.FStore when Fpu:
                Imm(_v == MipsVariant.Vr4300 && op.Sub % 2 == 1 ? 61u : 57u, Base, (uint)op.D, 0x3000 + (op.Imm & ~7));
                break;
            case AKind.FAdd when Fpu: Cop1(Fmt(op), (uint)op.B, (uint)op.A, (uint)op.D, op.Sub % 3 == 2 ? 1u : 0u); break;
            case AKind.FMul when Fpu: Cop1(Fmt(op), (uint)op.B, (uint)op.A, (uint)op.D, 2); break;
            case AKind.FDiv when Fpu: Cop1(Fmt(op), (uint)op.B, (uint)op.A, (uint)op.D, 3); break;
            case AKind.FMadd when Fpu:
                if (_v == MipsVariant.R5900)
                {
                    Cop1(16, (uint)op.B, (uint)op.A, 0, 0x1A);
                    Cop1(16, (uint)op.A, (uint)op.B, (uint)op.D, 0x1C);
                }
                else
                {
                    Cop1(Fmt(op), (uint)op.B, (uint)op.A, (uint)op.D, 2);
                    Cop1(Fmt(op), (uint)op.A, (uint)op.D, (uint)op.D, 0);
                }
                break;
            case AKind.VLoad when _v == MipsVariant.R5900: Imm(54, Base, (uint)op.D + 1, 0x2000 + op.Imm); break;
            case AKind.VStore when _v == MipsVariant.R5900: Imm(62, Base, (uint)op.D + 1, 0x3000 + op.Imm); break;
            case AKind.VAdd when _v == MipsVariant.R5900: Cop2((uint)op.B + 1, (uint)op.A + 1, (uint)op.D + 1, 0x28); break;
            case AKind.VMul when _v == MipsVariant.R5900: Cop2((uint)op.B + 1, (uint)op.A + 1, (uint)op.D + 1, 0x2A); break;
            case AKind.VMadd when _v == MipsVariant.R5900:
                Cop2((uint)op.B + 1, (uint)op.A + 1, 0, 0x3E);
                Cop2((uint)op.A + 1, (uint)op.B + 1, (uint)op.D + 1, 0x29);
                break;
            case AKind.QOp when _v == MipsVariant.R5900:
                switch (op.Sub % 5)
                {
                    case 0: Mmi(a, b, d, 0, 0x08); break;
                    case 1: Mmi(a, b, d, 1, 0x08); break;
                    case 2: Mmi(a, b, d, 0x12, 0x09); break;
                    case 3: Mmi(a, b, d, 0x13, 0x09); break;
                    default: Mmi(a, b, d, 0x12, 0x29); break;
                }
                break;
            case AKind.QLoad when _v == MipsVariant.R5900: Imm(30, Base, d, op.Imm); break;
            case AKind.QStore when _v == MipsVariant.R5900: Imm(31, Base, d, 0x800 + op.Imm); break;
            default: R(a, b, d, 0, 33); break;
        }
        return null;
    }

    uint Fmt(in AOp op) => _v == MipsVariant.R5900 || op.Sub % 2 == 0 ? 16u : 17u;

    protected override void LoopEnd(uint loop)
    {
        Imm(9, Cnt, Cnt, -1);
        Imm(5, Cnt, 0, (int)((loop - (Pc + 4)) >> 2));
        Nop();
    }

    protected override void HaltHere()
    {
        I32(2u << 26 | ((Pc >> 2) & 0x03FFFFFF));
        Nop();
    }
}
