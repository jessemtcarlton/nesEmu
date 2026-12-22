namespace Feasibility;

/// <summary>Compiled block code: returns the next PC.</summary>
public delegate uint BlockFn(CpuState s, GuestBus bus);

/// <summary>
/// A basic block: the uops of the instructions from <see cref="Pc"/> up to and including the first branch (and its delay
/// slot, whose uops come before the branch's control uop), with the R3000's delayed loads turned into a load to a temporary
/// and a move after the next instruction.
/// </summary>
public sealed class Block
{
    public uint Pc, NextPc;
    public Uop[] Uops = [];
    /// <summary>Cycles of the instructions up to and including the one each uop belongs to.</summary>
    public int[] Off = [];
    public int Instructions, Cycles;
    public BlockFn? Fn;

    /// <summary>Decodes a block of at most <paramref name="maxInstructions"/> instructions.</summary>
    public static Block Build(Isa isa, GuestBus bus, uint pc, int maxInstructions)
    {
        var uops = new List<Uop>(32);
        var off = new List<int>(32);
        var tmp = new Uop[64];
        var commit = new List<(int Reg, int Tmp)>();
        var pending = new List<(int Reg, int Tmp)>();
        int nextTemp = Reg.T4;
        uint p = pc;
        int n = 0, cyc = 0;
        Uop? control = null;
        bool delayNext = false;
        while (true)
        {
            isa.Decode(bus, p, tmp, 0, out var ins);
            n++;
            cyc += ins.Cycles;
            p += (uint)ins.Length;
            int count = ins.Count;
            bool isBranch = ins.EndsBlock;
            if (isBranch && ins.DelaySlot && !delayNext)
            {
                var last = tmp[count - 1];
                // the instruction's cycles move to its first remaining uop (or a stand-in), not counted twice
                last.Cyc = 0;
                control = last;
                count--;
                if (count == 0) { var nop = Uop.Make(UopKind.Nop); nop.Cyc = (byte)ins.Cycles; tmp[0] = nop; count = 1; }
                else tmp[0].Cyc = (byte)ins.Cycles;
            }
            for (int i = 0; i < count; i++)
            {
                var u = tmp[i];
                if ((u.F & UopFlags.Delayed) != 0)
                {
                    pending.Add((u.D, nextTemp));
                    u.D = (byte)nextTemp;
                    u.F &= ~UopFlags.Delayed;
                    nextTemp = nextTemp == Reg.T4 ? Reg.T5 : Reg.T4;
                }
                uops.Add(u);
                off.Add(cyc);
            }
            foreach (var (reg, t) in commit) { uops.Add(Uop.Make(UopKind.Mov, reg, t)); off.Add(cyc); }
            commit.Clear();
            commit.AddRange(pending);
            pending.Clear();
            if (delayNext || (isBranch && !ins.DelaySlot) || (!isBranch && n >= maxInstructions)) break;
            if (isBranch) delayNext = true;
        }
        // a load in the last instruction lands at the block's end (one instruction early); generated programs never read a
        // loaded register in the next instruction, so this is not visible to them
        foreach (var (reg, t) in commit) { uops.Add(Uop.Make(UopKind.Mov, reg, t)); off.Add(cyc); }
        if (control is { } c) { uops.Add(c); off.Add(cyc); }
        return new Block { Pc = pc, NextPc = p, Uops = [.. uops], Off = [.. off], Instructions = n, Cycles = cyc };
    }
}

/// <summary>A direct-mapped cache of blocks by PC, dropped whole when a store hits code.</summary>
public sealed class BlockCache
{
    const int Size = 1 << 14;
    readonly Block?[] _blocks = new Block?[Size];
    public long Compiled;

    public Block? Find(uint pc)
    {
        var b = _blocks[(pc >> 1) & (Size - 1)];
        return b != null && b.Pc == pc ? b : null;
    }

    public void Put(Block b)
    {
        _blocks[(b.Pc >> 1) & (Size - 1)] = b;
        Compiled++;
    }

    public void Clear() => Array.Clear(_blocks);
}

/// <summary>Runs decoded blocks through the uop executor: the decode cache without code generation (what is left where code
/// cannot be generated at run time).</summary>
public sealed class CachedInterpreter
{
    readonly Isa _isa;
    readonly CpuState _s;
    readonly GuestBus _bus;
    readonly BlockCache _cache = new();
    /// <summary>Longest block (1 = one instruction per block: per-instruction synchronisation).</summary>
    public int MaxBlock = 64;

    public CachedInterpreter(Isa isa, CpuState s, GuestBus bus)
    {
        _isa = isa;
        _s = s;
        _bus = bus;
    }

    public void Run(long until, uint halt = 0xFFFFFFFF)
    {
        var s = _s;
        while (s.Cycles + _bus.Waits < until && s.Pc != halt)
        {
            uint pc = s.Pc;
            var b = _cache.Find(pc);
            if (b == null) _cache.Put(b = Block.Build(_isa, _bus, pc, MaxBlock));
            var ctl = new Control { PendReg = -1 };
            Executor.Run(s, _bus, b.Uops, 0, b.Uops.Length, ref ctl);
            s.Pc = ctl.Taken ? ctl.Target : b.NextPc;
            if (_bus.CodeWritten) { _cache.Clear(); _bus.CodeWritten = false; }
        }
    }
}
