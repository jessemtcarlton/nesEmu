namespace NesCore.Inspect.Cpu;

/// <summary>
/// Which instructions the trace log keeps (<see cref="CpuDebugSession.StartTrace(string?, CpuTraceFilter?)"/>): one processor or
/// all, an address range, and a condition over the registers and memory (<see cref="DebugCondition"/>). An instruction is logged
/// when every part that is set holds. Made on the UI thread, then only read.
/// </summary>
public sealed class CpuTraceFilter
{
    /// <summary>The processor (its index in <see cref="ICpuDebugger.DebugCpus"/>) whose instructions are kept; -1: every processor.</summary>
    public int Cpu { get; init; } = -1;

    /// <summary>The first and last address kept (inclusive); the whole space when <see cref="HasRange"/> is false.</summary>
    public long Start { get; init; }
    public long End { get; init; }
    public bool HasRange { get; init; }

    /// <summary>The condition's text, or null.</summary>
    public string? Condition { get; private init; }

    DebugCondition? _compiled;

    /// <summary>Makes a filter from what a user typed: the processor (-1: all), "first" or "first-last" in hex (empty: every
    /// address) and a condition (empty: always). Throws <see cref="FormatException"/> for a range or condition it cannot read.</summary>
    public static CpuTraceFilter Parse(int cpu, string? range, string? condition, Func<string, long?>? symbols = null)
    {
        long start = 0, end = 0;
        bool hasRange = !string.IsNullOrWhiteSpace(range);
        if (hasRange && !CpuDebugView.TryParseRange(range, out start, out end)) throw new FormatException("The trace range is not hex (first or first-last)");
        var compiled = string.IsNullOrWhiteSpace(condition) ? null : DebugCondition.Parse(condition, symbols);
        return new CpuTraceFilter { Cpu = cpu, Start = start, End = end, HasRange = hasRange, Condition = compiled == null ? null : condition!.Trim(), _compiled = compiled };
    }

    /// <summary>True when every part of the filter is empty (everything is logged).</summary>
    public bool KeepsAll => Cpu < 0 && !HasRange && _compiled == null;

    /// <summary>True when the instruction of processor <paramref name="index"/> at <paramref name="pc"/> is logged.</summary>
    public bool Keeps(int index, DebugCpu cpu, long pc)
    {
        if (Cpu >= 0 && index != Cpu) return false;
        if (HasRange && (pc < Start || pc > End)) return false;
        return _compiled == null || _compiled.Holds(cpu);
    }

    /// <summary>The filter in words, for the status line ("SPC700, 0200-02FF, if A == 0").</summary>
    public string Describe(IReadOnlyList<DebugCpu> cpus)
    {
        ArgumentNullException.ThrowIfNull(cpus);
        var parts = new List<string>();
        if (Cpu >= 0 && Cpu < cpus.Count) parts.Add(cpus[Cpu].Name);
        if (HasRange) parts.Add(Start == End ? $"${Start:X}" : $"${Start:X}-${End:X}");
        if (Condition != null) parts.Add("if " + Condition);
        return parts.Count == 0 ? "everything" : string.Join(", ", parts);
    }
}
