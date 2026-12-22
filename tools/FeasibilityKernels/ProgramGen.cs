namespace Feasibility;

/// <summary>Kinds of abstract operation a synthetic program is made of; each encoder turns one into one or more real
/// instructions of its ISA.</summary>
public enum AKind : byte
{
    Alu, AluImm, Shift, Mul, Div, Load, Store, LoadIo, StoreIo, Branch, Call, CondAlu,
    FLoad, FStore, FAdd, FMul, FMadd, FDiv,
    VLoad, VStore, VAdd, VMul, VMadd, VDot, VXform,
    QOp, QLoad, QStore,
    PLoad, PStore, PAdd, PMul, PMadd,
}

/// <summary>One abstract operation: registers are 0-7 in the encoder's data (or FP / vector) register pool.</summary>
public struct AOp
{
    public AKind K;
    public int Sub, D, A, B, Imm;
    /// <summary>A branch skips this many following operations when its register's bit 0 is clear.</summary>
    public int Skip;
}

/// <summary>An instruction mix: relative weights of the abstract operations.</summary>
public sealed class Mix
{
    public required string Name { get; init; }
    public required (AKind Kind, double Weight)[] Weights { get; init; }
    /// <summary>Where the proportions come from.</summary>
    public required string Basis { get; init; }
}

/// <summary>Builds the body of a synthetic program from a mix (deterministic for a seed).</summary>
public static class ProgramGen
{
    public static List<AOp> Generate(Mix mix, int ops, int seed, int maxShift = 15, int loadSizes = 3)
    {
        var rng = new Random(seed);
        double total = 0;
        foreach (var (_, w) in mix.Weights) total += w;
        var list = new List<AOp>(ops);
        int noBranchUntil = 0, lastLoad = -1;
        for (int i = 0; i < ops; i++)
        {
            AKind k;
            do
            {
                double x = rng.NextDouble() * total;
                k = mix.Weights[^1].Kind;
                foreach (var (kind, w) in mix.Weights)
                {
                    if (x < w) { k = kind; break; }
                    x -= w;
                }
            }
            while ((k is AKind.Branch or AKind.Call) && (i < noBranchUntil || i >= ops - 4));
            var op = new AOp { K = k, Sub = rng.Next(8), D = rng.Next(8), A = rng.Next(8), B = rng.Next(8) };
            // the operation after a load does not read the loaded register (the R3000 load delay slot rule, which compilers
            // follow; other CPUs would stall a cycle)
            while (op.A == lastLoad) op.A = rng.Next(8);
            while (op.B == lastLoad) op.B = rng.Next(8);
            switch (k)
            {
                case AKind.AluImm: op.Imm = rng.Next(1, 120); break;
                case AKind.Shift: op.Imm = rng.Next(1, maxShift + 1); break;
                case AKind.Load or AKind.Store: op.Sub = rng.Next(loadSizes); op.Imm = rng.Next(0, 15) * 4; break;
                case AKind.LoadIo or AKind.StoreIo: op.Imm = rng.Next(0, 16) * 4; break;
                case AKind.FLoad or AKind.FStore: op.Imm = rng.Next(0, 30) * 4; break;
                case AKind.VLoad or AKind.VStore or AKind.QLoad or AKind.QStore: op.Imm = rng.Next(0, 6) * 16; op.D &= 3; break;
                case AKind.PLoad or AKind.PStore: op.Imm = rng.Next(0, 14) * 8; break;
                case AKind.VAdd or AKind.VMul or AKind.VMadd or AKind.VDot or AKind.VXform: op.D &= 3; op.A &= 3; op.B &= 3; break;
                case AKind.Branch:
                    op.Skip = rng.Next(1, 4);
                    noBranchUntil = i + op.Skip + 1;
                    break;
                case AKind.Call: noBranchUntil = i + 1; break;
            }
            lastLoad = k == AKind.Load ? op.D : -1;
            list.Add(op);
        }
        return list;
    }
}

/// <summary>A program ready to load: code at <see cref="CodeBase"/>, its entry, and the address it halts at (a branch to
/// itself).</summary>
public sealed class GuestProgram
{
    public required byte[] Code { get; init; }
    public required uint CodeBase { get; init; }
    public required uint Entry { get; init; }
    public required uint Halt { get; init; }
    /// <summary>Guest instructions in the program text (static count).</summary>
    public int StaticInstructions { get; init; }
}

/// <summary>Writes code bytes in the guest's byte order and patches forward branches.</summary>
public abstract class ProgramEncoder
{
    /// <summary>Where code, data (integer loads from +0, stores to +0x800, floats at +0x2000) and the I/O registers are.</summary>
    public uint CodeBase = 0x00010000, DataBase = 0x00100000, IoBase = 0x1F800000;

    readonly List<byte> _code = [];
    protected int Instructions;

    public abstract bool BigEndian { get; }

    protected uint Pc => CodeBase + (uint)_code.Count;

    protected void W16(uint v)
    {
        if (BigEndian) { _code.Add((byte)(v >> 8)); _code.Add((byte)v); }
        else { _code.Add((byte)v); _code.Add((byte)(v >> 8)); }
    }

    protected void W32(uint v)
    {
        if (BigEndian) { W16(v >> 16); W16(v & 0xFFFF); }
        else { W16(v & 0xFFFF); W16(v >> 16); }
    }

    /// <summary>One 32-bit instruction.</summary>
    protected void I32(uint v) { W32(v); Instructions++; }

    /// <summary>One 16-bit instruction.</summary>
    protected void I16(uint v) { W16(v); Instructions++; }

    protected void Patch32(uint at, uint v)
    {
        int i = (int)(at - CodeBase);
        for (int b = 0; b < 4; b++)
            _code[i + b] = BigEndian ? (byte)(v >> (24 - 8 * b)) : (byte)(v >> (8 * b));
    }

    protected void Patch16(uint at, uint v)
    {
        int i = (int)(at - CodeBase);
        _code[i] = BigEndian ? (byte)(v >> 8) : (byte)v;
        _code[i + 1] = BigEndian ? (byte)v : (byte)(v >> 8);
    }

    protected uint Read32(uint at)
    {
        int i = (int)(at - CodeBase);
        return BigEndian
            ? (uint)(_code[i] << 24 | _code[i + 1] << 16 | _code[i + 2] << 8 | _code[i + 3])
            : (uint)(_code[i] | _code[i + 1] << 8 | _code[i + 2] << 16 | _code[i + 3] << 24);
    }

    protected uint Read16(uint at)
    {
        int i = (int)(at - CodeBase);
        return BigEndian ? (uint)(_code[i] << 8 | _code[i + 1]) : (uint)(_code[i] | _code[i + 1] << 8);
    }

    protected void Align(int n, uint fill16)
    {
        while ((_code.Count & (n - 1)) != 0) W16(fill16);
    }

    /// <summary>The leaf routine that Call operations call (before the entry).</summary>
    protected abstract void Leaf();
    protected abstract void Prologue(int iterations);
    /// <summary>At the top of each iteration (reloading FP / vector registers keeps their values bounded).</summary>
    protected virtual void LoopTop() { }
    /// <summary>Encodes one operation; a branch returns the patcher for its target.</summary>
    protected abstract Action<uint>? Op(in AOp op);
    protected abstract void LoopEnd(uint loop);
    protected abstract void HaltHere();

    protected uint LeafAddress;

    public GuestProgram Build(List<AOp> body, int iterations)
    {
        ArgumentNullException.ThrowIfNull(body);
        _code.Clear();
        Instructions = 0;
        LeafAddress = Pc;
        Leaf();
        Align(8, NopFill);
        uint entry = Pc;
        Prologue(iterations);
        uint loop = Pc;
        LoopTop();
        var fixups = new List<(int At, Action<uint> Patch)>();
        for (int i = 0; i <= body.Count; i++)
        {
            for (int f = fixups.Count - 1; f >= 0; f--)
            {
                if (fixups[f].At != i) continue;
                fixups[f].Patch(Pc);
                fixups.RemoveAt(f);
            }
            if (i == body.Count) break;
            var patch = Op(body[i]);
            if (patch != null) fixups.Add((i + 1 + body[i].Skip, patch));
        }
        LoopEnd(loop);
        uint halt = Pc;
        HaltHere();
        return new GuestProgram { Code = [.. _code], CodeBase = CodeBase, Entry = entry, Halt = halt, StaticInstructions = Instructions };
    }

    /// <summary>The 16-bit filler for alignment.</summary>
    protected virtual uint NopFill => 0;
}
