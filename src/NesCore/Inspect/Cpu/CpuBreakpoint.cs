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
    /// <summary>A logpoint's message ("A={A:X2} at {PC}"), or null: a logpoint writes the message to the session's log
    /// (<see cref="CpuDebugSession.Log"/>) each time it would stop, and runs on.</summary>
    public string? LogMessage { get; private set; }
    LogPart[]? _log;

    readonly record struct LogPart(string Text, DebugCondition? Expr, string? Format);

    /// <summary>Sets the logpoint message (null or empty: a breakpoint that stops). <c>{expr}</c> puts in an expression's value
    /// in hex, <c>{expr:D}</c> in decimal, <c>{expr:X4}</c> in that many hex digits. Throws <see cref="FormatException"/> for an
    /// expression it cannot read or a brace left open.</summary>
    public void SetLogMessage(string? text, Func<string, long?>? symbols = null)
    {
        if (string.IsNullOrWhiteSpace(text)) { LogMessage = null; _log = null; return; }
        var parts = new List<LogPart>();
        int i = 0;
        var lit = new System.Text.StringBuilder();
        while (i < text.Length)
        {
            char c = text[i];
            if (c != '{') { lit.Append(c); i++; continue; }
            int close = text.IndexOf('}', i + 1);
            if (close < 0) throw new FormatException("A { in the log message has no }");
            string inner = text[(i + 1)..close];
            string? format = null;
            int colon = inner.LastIndexOf(':');
            if (colon > 0 && colon < inner.Length - 1 && (char.ToUpperInvariant(inner[colon + 1]) is 'X' or 'D')) { format = inner[(colon + 1)..]; inner = inner[..colon]; }
            if (lit.Length > 0) { parts.Add(new LogPart(lit.ToString(), null, null)); lit.Clear(); }
            parts.Add(new LogPart("", DebugCondition.Parse(inner, symbols), format));
            i = close + 1;
        }
        if (lit.Length > 0) parts.Add(new LogPart(lit.ToString(), null, null));
        _log = [.. parts];
        LogMessage = text.Trim();
    }

    /// <summary>The logpoint's message for <paramref name="cpu"/> now.</summary>
    internal string FormatLog(DebugCpu cpu)
    {
        var parts = _log;
        if (parts == null) return "";
        var sb = new System.Text.StringBuilder();
        foreach (var p in parts)
        {
            if (p.Expr == null) { sb.Append(p.Text); continue; }
            long v;
            try { v = p.Expr.Value(cpu); }
            catch (FormatException) { sb.Append('?'); continue; } // a register this processor lacks
            sb.Append(p.Format is { } f
                ? (char.ToUpperInvariant(f[0]) == 'D' ? v.ToString(System.Globalization.CultureInfo.InvariantCulture) : v.ToString(f, System.Globalization.CultureInfo.InvariantCulture))
                : v.ToString("X", System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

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
        return $"{Kind.ToString().ToLowerInvariant()} {range}{(Condition != null ? " if " + Condition : "")}{(BreakAfter > 1 ? $" after {BreakAfter}" : "")}{(LogMessage != null ? " log \"" + LogMessage + "\"" : "")}{(Owner != null ? " [" + Owner + "]" : "")}{(Enabled ? "" : " (off)")}";
    }
}
