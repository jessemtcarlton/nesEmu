namespace NesCore.Inspect.Cpu;

/// <summary>What a breakpoint waits for.</summary>
public enum CpuBreakKind
{
    /// <summary>An instruction at an address in the range is about to run.</summary>
    Exec,
    /// <summary>The processor reads an address in the range (the stop comes after the instruction).</summary>
    Read,
    /// <summary>The processor writes an address in the range (the stop comes after the instruction).</summary>
    Write,
}

/// <summary>A breakpoint of one processor: an address range, its kind, and an optional condition over the registers and memory
/// (<see cref="DebugCondition"/>).</summary>
public sealed class CpuBreakpoint
{
    public CpuBreakKind Kind;
    /// <summary>First and last address (inclusive) in the processor's address space.</summary>
    public long Start, End;
    public bool Enabled = true;
    /// <summary>The condition's text ("A == $10 &amp;&amp; [7E0100] != 0"), or null for none.</summary>
    public string? Condition { get; private set; }
    internal DebugCondition? Compiled;
    /// <summary>Times the breakpoint stopped the processor.</summary>
    public int Hits;

    /// <summary>Sets the condition; throws <see cref="FormatException"/> for text it cannot read.</summary>
    public void SetCondition(string? text)
    {
        Compiled = string.IsNullOrWhiteSpace(text) ? null : DebugCondition.Parse(text);
        Condition = Compiled == null ? null : text!.Trim();
    }

    public override string ToString()
    {
        string range = Start == End ? $"${Start:X}" : $"${Start:X}-${End:X}";
        return $"{Kind.ToString().ToLowerInvariant()} {range}{(Condition != null ? " if " + Condition : "")}{(Enabled ? "" : " (off)")}";
    }
}
