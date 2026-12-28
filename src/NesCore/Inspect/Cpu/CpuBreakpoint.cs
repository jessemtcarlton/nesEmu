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
    /// <summary>Stops only from the <see cref="BreakAfter"/>th time the address is met with the condition holding (0 or 1: every
    /// time); the passes before it are counted in <see cref="Passes"/> and run on.</summary>
    public int BreakAfter;
    /// <summary>Times the address was met with the condition holding, stopped or not.</summary>
    public int Passes;
    /// <summary>Who added it ("ide" for the debug server, null for the debugger window), so each removes only its own.</summary>
    public string? Owner;

    /// <summary>Counts a pass with the condition holding; true when it stops (the hit count is reached).</summary>
    internal bool Pass()
    {
        Passes++;
        return BreakAfter <= 1 || Passes >= BreakAfter;
    }

    /// <summary>Sets the condition; throws <see cref="FormatException"/> for text it cannot read.</summary>
    public void SetCondition(string? text) => SetCondition(text, null);

    /// <summary>Sets the condition, with names that are not registers looked up in <paramref name="symbols"/>.</summary>
    public void SetCondition(string? text, Func<string, long?>? symbols)
    {
        Compiled = string.IsNullOrWhiteSpace(text) ? null : DebugCondition.Parse(text, symbols);
        Condition = Compiled == null ? null : text!.Trim();
    }

    public override string ToString()
    {
        string range = Start == End ? $"${Start:X}" : $"${Start:X}-${End:X}";
        return $"{Kind.ToString().ToLowerInvariant()} {range}{(Condition != null ? " if " + Condition : "")}{(BreakAfter > 1 ? $" after {BreakAfter}" : "")}{(Owner != null ? " [" + Owner + "]" : "")}{(Enabled ? "" : " (off)")}";
    }
}
