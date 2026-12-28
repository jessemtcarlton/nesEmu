using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;

namespace NesCore.Inspect.Strict;

/// <summary>
/// Counts the clocks each instruction address takes, per processor (an <see cref="ICpuObserver"/>): at each instruction the
/// processor's cycle count since the previous one is given to the previous instruction, so interrupts entered, DMA stalls and wait
/// states land on the instruction they followed. With a <see cref="SourceMap"/>, <see cref="Report"/> groups the addresses by
/// function (the nearest symbol at or below), else by address. Banked code is told apart by its ROM offset where the core gives it
/// (<see cref="IRomMapping"/>). Runs on the emulation thread; nothing here is console state.
/// </summary>
public sealed class CycleProfiler : ICpuObserver
{
    readonly IRomMapping? _mapping;
    readonly long[] _lastPc, _lastRom, _lastCycles;
    readonly Dictionary<(int Cpu, long Pc, long Rom), (long Cycles, long Count)> _counts = [];

    /// <param name="cpus">How many processors the console has.</param>
    /// <param name="mapping">The core's ROM banking (null: flat addresses).</param>
    public CycleProfiler(int cpus, IRomMapping? mapping)
    {
        _mapping = mapping;
        _lastPc = new long[Math.Max(1, cpus)];
        _lastRom = new long[_lastPc.Length];
        _lastCycles = new long[_lastPc.Length];
        Array.Fill(_lastPc, -1);
    }

    public bool WantsAccess => false;

    /// <summary>Instructions counted, all processors.</summary>
    public long Instructions { get; private set; }

    public void Exec(int index, DebugCpu cpu, long pc)
    {
        if ((uint)index >= (uint)_lastPc.Length) return;
        long now = cpu.Cycles;
        if (_lastPc[index] >= 0)
        {
            var key = (index, _lastPc[index], _lastRom[index]);
            _counts.TryGetValue(key, out var v);
            _counts[key] = (v.Cycles + Math.Max(0, now - _lastCycles[index]), v.Count + 1);
            Instructions++;
        }
        _lastPc[index] = pc;
        _lastRom[index] = _mapping?.RomOffsetOf(index, pc) ?? -1;
        _lastCycles[index] = now;
    }

    public void Access(int index, DebugCpu cpu, long address, int value, bool write, int size) { }

    /// <summary>Starts the counts again.</summary>
    public void Reset()
    {
        _counts.Clear();
        Array.Fill(_lastPc, -1);
        Instructions = 0;
    }

    /// <summary>One line of the report: a function (or an address with no symbol), its clocks, its instructions, its share.</summary>
    public readonly record struct Entry(string Name, long Address, long Cycles, long Instructions, double Percent);

    /// <summary>The clocks of processor <paramref name="cpu"/> grouped by function (or by address when <paramref name="map"/> is null
    /// or has no symbol there), most first.</summary>
    public List<Entry> Report(int cpu, SourceMap? map)
    {
        var groups = new Dictionary<string, (long Address, long Cycles, long Count)>(StringComparer.Ordinal);
        long total = 0;
        foreach (var (key, v) in _counts)
        {
            if (key.Cpu != cpu) continue;
            total += v.Cycles;
            var fn = map?.FunctionAt(key.Pc, key.Rom);
            string name = fn != null ? fn.Name : $"${key.Pc:X}";
            long at = fn?.Address ?? key.Pc;
            groups.TryGetValue(name, out var g);
            groups[name] = (g.Cycles == 0 && g.Count == 0 ? at : g.Address, g.Cycles + v.Cycles, g.Count + v.Count);
        }
        var list = groups.Select(kv => new Entry(kv.Key, kv.Value.Address, kv.Value.Cycles, kv.Value.Count, total == 0 ? 0 : 100.0 * kv.Value.Cycles / total)).ToList();
        list.Sort((a, b) => b.Cycles.CompareTo(a.Cycles));
        return list;
    }

    /// <summary>The clocks counted in an address range of processor <paramref name="cpu"/> (inclusive).</summary>
    public long CyclesIn(int cpu, long first, long last)
    {
        long sum = 0;
        foreach (var (key, v) in _counts)
            if (key.Cpu == cpu && key.Pc >= first && key.Pc <= last) sum += v.Cycles;
        return sum;
    }

    /// <summary>The report as text, at most <paramref name="lines"/> lines.</summary>
    public string ReportText(int cpu, SourceMap? map, int lines = 40)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("  clocks        %   instructions  function");
        foreach (var e in Report(cpu, map).Take(lines))
            sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"{e.Cycles,8} {e.Percent,7:0.00}% {e.Instructions,12}  {e.Name}").AppendLine();
        return sb.ToString();
    }
}
