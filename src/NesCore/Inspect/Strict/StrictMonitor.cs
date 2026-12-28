using NesCore.Inspect.Cpu;

namespace NesCore.Inspect.Strict;

/// <summary>
/// Strict-hardware mode: watches every instruction and access of a console's processors (an <see cref="ICpuObserver"/> on the
/// debugger's hooks) and warns about what real hardware punishes but an emulator may forgive: reads of RAM never written, undefined
/// opcodes, and the system's own rules (<see cref="StrictRules"/>: video memory written while the picture is drawn, open-bus reads,
/// DMA races, sprites over the line limit, writes to ROM, mapper misuse, misaligned accesses). Each warning is reported once per kind,
/// instruction and address (<see cref="StrictLog"/>). Costs nothing while it is not attached; attached, every access goes through it.
/// Runs on the emulation thread; nothing here is console state.
/// </summary>
public sealed class StrictMonitor : ICpuObserver
{
    readonly StrictRules _rules;
    readonly IReadOnlyList<DebugCpu> _cpus;
    readonly long[] _pc;
    readonly ulong[]?[] _written;
    readonly ulong[] _checked = new ulong[(1 << 24) / 64];

    /// <param name="rules">The system's rules.</param>
    /// <param name="cpus">The console's processors (names and disassemblers), in the core's order.</param>
    /// <param name="log">Where the warnings go (null: a new log).</param>
    public StrictMonitor(StrictRules rules, IReadOnlyList<DebugCpu> cpus, StrictLog? log = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(cpus);
        _rules = rules;
        _cpus = cpus;
        Log = log ?? new StrictLog();
        _pc = new long[cpus.Count];
        _written = new ulong[cpus.Count][];
        for (int i = 0; i < cpus.Count; i++)
        {
            int size = rules.RamSize(i);
            _written[i] = size > 0 ? new ulong[(size + 63) / 64] : null;
        }
    }

    /// <summary>The warnings.</summary>
    public StrictLog Log { get; }

    /// <summary>Frames ended since the monitor started (<see cref="EndFrame"/>).</summary>
    public long Frame { get; private set; }

    /// <summary>Reads before writes are checked (off after a state load, where what was written before is not known).</summary>
    public bool CheckUninitialised { get; set; } = true;

    public bool WantsAccess => true;

    /// <summary>Forgets which RAM has been written and which opcodes were checked (the console was powered on again).</summary>
    public void PowerOn()
    {
        foreach (var w in _written) if (w != null) Array.Clear(w);
        Array.Clear(_checked);
        CheckUninitialised = true;
    }

    public void Exec(int index, DebugCpu cpu, long pc)
    {
        if ((uint)index >= (uint)_pc.Length) return;
        _pc[index] = pc;
        _rules.Exec(this, index, pc);
        // each address's opcode is decoded once (the disassembler allocates its text): code that changes later is not checked again
        long key = (pc * 4 + index) & ((1 << 24) - 1);
        ref ulong word = ref _checked[key >> 6];
        ulong bit = 1UL << (int)(key & 63);
        if ((word & bit) != 0) return;
        word |= bit;
        var line = cpu.Disassemble(pc);
        if (_rules.IsIllegalAt(index, pc, line.Text) && IsNew(StrictKind.IllegalOpcode, index, pc))
            Report(StrictKind.IllegalOpcode, index, pc, $"undefined or unofficial opcode: {line.Text}");
    }

    public void Access(int index, DebugCpu cpu, long address, int value, bool write, int size)
    {
        if ((uint)index >= (uint)_pc.Length) return;
        var w = _written[index];
        if (w != null)
        {
            long ram = _rules.RamIndex(index, address);
            if (ram >= 0 && ram < (long)w.Length * 64)
            {
                // an access of several bytes covers them all
                int n = Math.Max(1, size);
                for (int k = 0; k < n; k++)
                {
                    long r = ram + k;
                    if (r >= (long)w.Length * 64) break;
                    ref ulong word = ref w[r >> 6];
                    ulong bit = 1UL << (int)(r & 63);
                    if (write) word |= bit;
                    else if ((word & bit) == 0 && CheckUninitialised && !_rules.DummyRead(index, address + k))
                    {
                        word |= bit; // once per byte
                        if (IsNew(StrictKind.UninitialisedRead, index, address + k))
                            Report(StrictKind.UninitialisedRead, index, address + k, $"read of RAM ${address + k:X} before anything wrote it (power-on contents differ between consoles)");
                    }
                }
            }
        }
        _rules.Access(this, index, address, value, write, size);
    }

    /// <summary>Strict mode ends for this monitor: the rules let go of their core (call before dropping it).</summary>
    public void Detach() => _rules.Detach();

    /// <summary>Call after every frame (on the emulation thread, under the host's lock).</summary>
    public void EndFrame()
    {
        Frame++;
        _rules.Frame(this);
    }

    /// <summary>True when this warning (at the current instruction of <paramref name="cpu"/>) has not been reported yet.</summary>
    public bool IsNew(StrictKind kind, int cpu, long address) => Log.IsNew(kind, cpu, PcOf(cpu), address);

    /// <summary>True when this warning at <paramref name="pc"/> (-1: not tied to an instruction) has not been reported yet.</summary>
    public bool IsNew(StrictKind kind, int cpu, long pc, long address) => Log.IsNew(kind, cpu, pc, address);

    /// <summary>Reports a warning at the current instruction of <paramref name="cpu"/> (<paramref name="info"/>: information, see
    /// <see cref="StrictWarning.Info"/>).</summary>
    public void Report(StrictKind kind, int cpu, long address, string text, bool info = false)
    {
        Log.Add(kind, cpu, NameOf(cpu), PcOf(cpu), address, Frame, text, info);
    }

    /// <summary>Reports a warning tied to <paramref name="pc"/> (-1: to no instruction, as a per-frame check).</summary>
    public void Report(StrictKind kind, int cpu, long pc, long address, string text, bool info = false)
    {
        Log.Add(kind, cpu, NameOf(cpu), pc, address, Frame, text, info);
    }

    /// <summary>Marks <paramref name="count"/> bytes of watched RAM from index <paramref name="ram"/> (<see cref="StrictRules.RamIndex"/>)
    /// of processor <paramref name="cpu"/> as written by something the monitor does not see as an access (a DMA, a RAM port), wrapping
    /// at the end of the RAM.</summary>
    public void MarkWritten(int cpu, long ram, long count)
    {
        if ((uint)cpu >= (uint)_written.Length || _written[cpu] is not { } w || ram < 0) return;
        long size = (long)w.Length * 64;
        count = Math.Min(count, size);
        for (long k = 0; k < count; k++)
        {
            long r = (ram + k) % size;
            w[r >> 6] |= 1UL << (int)(r & 63);
        }
    }

    long PcOf(int cpu) => (uint)cpu < (uint)_pc.Length ? _pc[cpu] : -1;
    string NameOf(int cpu) => (uint)cpu < (uint)_cpus.Count ? _cpus[cpu].Name : "?";

    /// <summary>The PC of the instruction processor <paramref name="cpu"/> is running (for rules).</summary>
    public long CurrentPc(int cpu) => PcOf(cpu);
}
