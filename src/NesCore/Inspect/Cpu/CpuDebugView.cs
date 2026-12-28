using System.Globalization;
using System.Text;
using NesCore.Inspect.Source;

namespace NesCore.Inspect.Cpu;

/// <summary>One line of a debugger's disassembly: its address, the text the line shows, the label there (empty: none), whether the
/// processor is on it and whether an enabled execute breakpoint covers it.</summary>
public readonly record struct DisasmRow(long Address, int Length, string Instruction, string Label, bool IsPc, bool Breakpoint);

/// <summary>
/// What the processor debugger's windows show, the same on the desktop (<c>CpuDebuggerForm</c>) and on Android (the Debug screen's
/// Debugger tab): the registers as text, the disassembly from an address with labels and breakpoint marks, the status line, and the
/// hex address and range a user types. Reads the console only through <see cref="DebugCpu"/>: call under the host's emulation lock.
/// </summary>
public static class CpuDebugView
{
    /// <summary>Reads a hex number ("1F", "$1F", "0x1F"); false for anything else.</summary>
    public static bool TryHex(string? text, out long value)
    {
        value = 0;
        if (text == null) return false;
        var s = text.Trim().TrimStart('$');
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return s.Length > 0 && long.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value) && value >= 0;
    }

    /// <summary>Reads "first" or "first-last" in hex into an ordered inclusive range; false when either is not hex.</summary>
    public static bool TryParseRange(string? text, out long start, out long end)
    {
        start = end = 0;
        if (text == null) return false;
        text = text.Trim();
        int dash = text.IndexOf('-', StringComparison.Ordinal);
        if (!TryHex(dash < 0 ? text : text[..dash], out long a) || !TryHex(dash < 0 ? text : text[(dash + 1)..], out long b)) return false;
        start = Math.Min(a, b);
        end = Math.Max(a, b);
        return true;
    }

    /// <summary>The registers, <paramref name="perRow"/> to a line (each in a cell as wide as the widest), then the flags and the
    /// processor's cycle count. Lines end with <paramref name="newLine"/>.</summary>
    public static string Registers(DebugCpu cpu, int perRow, string newLine = "\n")
    {
        ArgumentNullException.ThrowIfNull(cpu);
        perRow = Math.Max(1, perRow);
        var sb = new StringBuilder();
        var names = cpu.RegisterNames;
        int cell = CellWidth(cpu);
        for (int i = 0; i < names.Count; i++)
        {
            string text = names[i].PadRight(Math.Max(5, names[i].Length + 1)) + cpu.GetRegister(i).ToString("X" + cpu.RegisterDigits(i), CultureInfo.InvariantCulture);
            bool last = i % perRow == perRow - 1 || i == names.Count - 1;
            sb.Append(last ? text : text.PadRight(cell));
            if (last) sb.Append(newLine);
        }
        if (cpu.FlagsText.Length > 0) sb.Append("flags ").Append(cpu.FlagsText).Append(newLine);
        sb.Append("cycles ").Append(cpu.Cycles.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    /// <summary>Characters one register's cell takes in <see cref="Registers"/> (the name, the value, a gap).</summary>
    public static int CellWidth(DebugCpu cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        int cell = 0;
        var names = cpu.RegisterNames;
        for (int i = 0; i < names.Count; i++) cell = Math.Max(cell, Math.Max(5, names[i].Length + 1) + cpu.RegisterDigits(i) + 3);
        return cell;
    }

    /// <summary><paramref name="count"/> instructions of <paramref name="hook"/>'s processor from <paramref name="at"/>, each with its
    /// label from <paramref name="symbols"/> (when given) and whether an enabled execute breakpoint covers it.</summary>
    public static List<DisasmRow> Disassembly(CpuDebugHook hook, long at, int count, SourceMap? symbols)
    {
        ArgumentNullException.ThrowIfNull(hook);
        var cpu = hook.Cpu;
        long pc = cpu.Pc;
        long mask = AddressMask(cpu);
        var exec = new List<CpuBreakpoint>();
        foreach (var b in hook.Breakpoints) if (b.Kind == CpuBreakKind.Exec && b.Enabled) exec.Add(b);
        var rows = new List<DisasmRow>(Math.Max(0, count));
        at &= mask;
        for (int i = 0; i < count; i++)
        {
            var line = cpu.Disassemble(at);
            bool bp = false;
            foreach (var b in exec) if (at >= b.Start && at <= b.End) { bp = true; break; }
            string label = symbols is { Symbols.Count: > 0 } && symbols.SymbolAt(at) is { } sym ? sym.Name : "";
            int len = Math.Max(1, line.Length);
            rows.Add(new DisasmRow(at, len, line.Text, label, at == pc, bp));
            at = (at + len) & mask;
        }
        return rows;
    }

    /// <summary>A row as the desktop window lists it: "● ▶ 00FF0010  move.w d0,d1   ; label".</summary>
    public static string RowText(DebugCpu cpu, DisasmRow row)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        return (row.Breakpoint ? "● " : "  ") + (row.IsPc ? "▶ " : "  ") + Address(cpu, row.Address) + "  " + row.Instruction
               + (row.Label.Length > 0 ? "   ; " + row.Label : "");
    }

    /// <summary>An address in the processor's width of hex digits.</summary>
    public static string Address(DebugCpu cpu, long address)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        return address.ToString("X" + ((cpu.AddressBits + 3) / 4), CultureInfo.InvariantCulture);
    }

    /// <summary>The processor's address mask.</summary>
    public static long AddressMask(DebugCpu cpu)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        return cpu.AddressBits >= 63 ? -1 : (1L << cpu.AddressBits) - 1;
    }

    /// <summary>The status line: why and where the console stopped, or that it runs (and traces).</summary>
    public static string Status(CpuDebugSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.Broken
            ? $"Stopped: {session.Reason} ({session.StoppedOn?.Cpu.Name} at ${session.StoppedPc.ToString("X", CultureInfo.InvariantCulture)})"
            : session.Tracing ? "Running (tracing)" : "Running";
    }

    /// <summary>Toggles an execute breakpoint on exactly <paramref name="address"/>; true when one is now set (under the lock).</summary>
    public static bool ToggleExec(CpuDebugHook hook, long address)
    {
        ArgumentNullException.ThrowIfNull(hook);
        foreach (var b in hook.Breakpoints)
            if (b.Kind == CpuBreakKind.Exec && b.Start == address && b.End == address) { hook.Remove(b); return false; }
        hook.Add(CpuBreakKind.Exec, address, address);
        return true;
    }

    /// <summary>Adds a breakpoint from what a user typed: the kind, "first" or "first-last" in hex and a condition (empty: always).
    /// Returns null when added, else what is wrong (under the lock).</summary>
    public static string? AddTyped(CpuDebugHook hook, CpuBreakKind kind, string? range, string? condition)
    {
        ArgumentNullException.ThrowIfNull(hook);
        if (!TryParseRange(range, out long a, out long b)) return "The address is not hex (first or first-last)";
        try { hook.Add(kind, a, b, condition); }
        catch (FormatException ex) { return "Condition: " + ex.Message; }
        return null;
    }

    /// <summary>The address <paramref name="lines"/> instructions before <paramref name="address"/>, found by decoding forward from
    /// further back until the instructions line up with it (variable-length sets); <paramref name="address"/> itself when nothing
    /// lines up.</summary>
    public static long StartBefore(DebugCpu cpu, long address, int lines)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        long mask = AddressMask(cpu);
        int unit = Math.Max(1, cpu.Disassembler.MaxLength);
        var starts = new List<long>();
        for (int back = lines * unit; back >= lines; back--)
        {
            long cur = (address - back) & mask;
            starts.Clear();
            for (int guard = 0; guard < lines * unit + 8 && ((address - cur) & mask) != 0 && ((address - cur) & mask) <= back; guard++)
            {
                starts.Add(cur);
                cur = (cur + Math.Max(1, cpu.Disassemble(cur).Length)) & mask;
            }
            if (cur == address && starts.Count >= lines) return starts[^lines];
        }
        return address;
    }
}
