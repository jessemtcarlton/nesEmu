namespace Feasibility;

/// <summary>Writes synthetic programs for the V810 (our Virtual Boy core's CPU, standing in for the PC-FX): code in the
/// game pak ROM at 07000000h with the instruction cache on, data in WRAM at 05000000h, I/O reads from the hardware
/// registers at 02000010h-0200002Ch. Encodings: NEC V810 formats I-VII (Virtual Boy Sacred Tech Scroll).</summary>
public sealed class V810Encoder : ProgramEncoder
{
    public V810Encoder()
    {
        CodeBase = 0x07000000;
        DataBase = 0x05000000;
        IoBase = 0x02000000;
    }

    public override bool BigEndian => false;

    const uint Base = 20, SBase = 21, Io = 22, Cnt = 23, Tmp = 24, Link = 31;
    static uint D(int i) => 10 + (uint)i;

    void F1(uint op, uint reg2, uint reg1) => I16(op << 10 | reg2 << 5 | (reg1 & 31));
    void F5(uint op, uint reg2, uint reg1, uint imm) { I16(op << 10 | reg2 << 5 | reg1); W16(imm & 0xFFFF); }
    void Move(uint d, uint a) { if (d != a) F1(0, d, a); }

    protected override void Leaf()
    {
        F1(1, D(0), D(1));
        F1(14, D(2), D(3));
        F1(6, 0, Link);
    }

    protected override void Prologue(int iterations)
    {
        // instruction cache on (CHCW = system register 24, ICE = bit 1)
        F1(16, 1, 2);
        F1(0x1C, 1, 24);
        F5(0x2F, Base, 0, DataBase >> 16);
        F5(0x28, SBase, Base, 0x800);
        F5(0x2F, Io, 0, IoBase >> 16);
        uint v = (uint)iterations;
        F5(0x2F, Cnt, 0, (v + 0x8000) >> 16);
        F5(0x28, Cnt, Cnt, v & 0xFFFF);
        for (int i = 0; i < 8; i++) F5(0x28, D(i), 0, (uint)(i * 37 + 5));
    }

    protected override Action<uint>? Op(in AOp op)
    {
        uint d = D(op.D), a = D(op.A), b = D(op.B);
        switch (op.K)
        {
            case AKind.Alu:
                Move(d, a);
                F1(op.Sub switch { 1 => 2u, 2 => 13u, 3 => 12u, 4 => 14u, 6 => 3u, _ => 1u }, d, b);
                break;
            case AKind.AluImm:
                switch (op.Sub)
                {
                    case 0: Move(d, a); F1(17, d, (uint)(op.Imm & 15)); break;
                    case 1: F5(0x29, d, a, (uint)op.Imm); break;
                    case 2: F5(0x2D, d, a, (uint)op.Imm); break;
                    case 3: F5(0x2C, d, a, (uint)op.Imm); break;
                    default: F5(0x2E, d, a, (uint)op.Imm); break;
                }
                break;
            case AKind.Shift:
                Move(d, a);
                F1((op.Sub % 3) switch { 0 => 20u, 1 => 21u, _ => 23u }, d, (uint)op.Imm);
                break;
            case AKind.Mul:
                Move(d, a);
                F1(op.Sub < 4 ? 8u : 10u, d, b);
                break;
            case AKind.Load:
                if (op.Sub == 2) F5(op.D % 2 == 0 ? 0x31u : 0x30u, d, Base, (uint)op.Imm);
                else F5(0x33, d, Base, (uint)op.Imm);
                break;
            case AKind.Store:
                if (op.Sub == 2) F5(op.D % 2 == 0 ? 0x35u : 0x34u, d, SBase, (uint)op.Imm);
                else F5(0x37, d, SBase, (uint)op.Imm);
                break;
            case AKind.LoadIo or AKind.StoreIo: F5(0x33, d, Io, 0x10 + ((uint)op.Imm & 0x1C)); break;
            case AKind.Branch:
            {
                F5(0x2D, Tmp, a, 1);
                uint at = Pc;
                I16(0x8000 | 2u << 9);
                return target => Patch16(at, 0x8000 | 2u << 9 | ((target - at) & 0x1FF));
            }
            case AKind.Call:
            {
                uint disp = LeafAddress - Pc;
                I16(0x2Bu << 10 | ((disp >> 16) & 0x3FF));
                W16(disp & 0xFFFF);
                break;
            }
            default: Move(d, a); F1(1, d, b); break;
        }
        return null;
    }

    protected override void LoopEnd(uint loop)
    {
        F1(17, Cnt, 0x1F);
        I16(0x8000 | 2u << 9 | 6);
        uint disp = loop - Pc;
        I16(0x2Au << 10 | ((disp >> 16) & 0x3FF));
        W16(disp & 0xFFFF);
    }

    protected override void HaltHere() => I16(0x8000 | 5u << 9);

    /// <summary>A Virtual Boy ROM image (64 KB) holding the program at its start and, in its last 16 bytes (the reset
    /// vector, FFFFFFF0h), a jump to its entry.</summary>
    public static byte[] Rom(GuestProgram p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var rom = new byte[0x10000];
        p.Code.CopyTo(rom, 0);
        int at = rom.Length - 16;
        void H(uint v) { rom[at++] = (byte)v; rom[at++] = (byte)(v >> 8); }
        H(0x2Fu << 10 | 1u << 5);
        H(p.Entry >> 16);
        H(0x28u << 10 | 1u << 5 | 1);
        H(p.Entry & 0xFFFF);
        H(6u << 10 | 1);
        return rom;
    }
}
