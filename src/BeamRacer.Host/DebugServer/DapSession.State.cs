using System.Globalization;
using System.Text.Json.Nodes;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;

namespace NesEmu.DebugServer;

// Threads (the processors), the guessed call stack, scopes and variables (registers, memory spaces, symbols), stepping by line or
// instruction, and evaluate (expressions and the "!" commands of the debug console).
public sealed partial class DapSession
{
    /// <summary>Variables references: <see cref="VarBase"/> + processor x 10 + scope (1 registers, 2 memory, 3 symbols).</summary>
    const int VarBase = 100000;

    enum StepKind { In, Over, Out }

    void Threads(JsonObject req)
    {
        var arr = new JsonArray();
        if (_target is { } t)
            for (int i = 0; i < t.Cpus.Count; i++) arr.Add(new JsonObject { ["id"] = i + 1, ["name"] = t.Cpus[i].Name });
        Respond(req, new JsonObject { ["threads"] = arr });
    }

    void StackTrace(JsonObject req, JsonObject args)
    {
        var t = TargetOrThrow();
        int cpu = CpuOf((int?)args["threadId"] ?? 1, t);
        int startFrame = Math.Max(0, (int?)args["startFrame"] ?? 0);
        int levels = (int?)args["levels"] is int l && l > 0 ? l : 64;
        var frames = new JsonArray();
        int total;
        lock (t.Lock)
        {
            var dc = t.Cpus[cpu];
            var walk = StackWalker.Walk(dc, 64);
            total = walk.Count;
            for (int i = startFrame; i < walk.Count && frames.Count < levels; i++)
            {
                var f = walk[i];
                // a caller's frame is named and placed by its call instruction (the line that made the call), as GDB does;
                // its instruction pointer stays the return address
                long at = f.CallSite >= 0 ? f.CallSite : f.Pc;
                long rom = t.RomOffsetOf(cpu, at);
                var fn = t.Symbols.FunctionAt(at, rom);
                string name = fn != null ? (at == fn.Address ? fn.Name : $"{fn.Name}+{at - fn.Address}") : "$" + at.ToString("X", CultureInfo.InvariantCulture);
                var o = new JsonObject
                {
                    ["id"] = (cpu + 1) * 1000 + i,
                    ["name"] = f.Heuristic ? name + " (guessed)" : name,
                    ["line"] = 0,
                    ["column"] = 0,
                    ["instructionPointerReference"] = MemRef(cpu, f.Pc),
                };
                if (t.Symbols.LineAt(at, rom) is { } loc)
                {
                    o["source"] = new JsonObject { ["path"] = loc.File, ["name"] = Path.GetFileName(loc.File) };
                    o["line"] = loc.Line;
                    o["column"] = 1;
                }
                if (f.Heuristic) o["presentationHint"] = "subtle";
                frames.Add(o);
            }
        }
        Respond(req, new JsonObject { ["stackFrames"] = frames, ["totalFrames"] = total });
    }

    int FrameCpu(JsonObject args, DebugTarget t)
    {
        if ((int?)args["frameId"] is int id && id >= 1000) return CpuOf(id / 1000, t);
        return Math.Clamp(_cpu, 0, Math.Max(0, t.Cpus.Count - 1));
    }

    void Scopes(JsonObject req, JsonObject args)
    {
        var t = TargetOrThrow();
        int cpu = FrameCpu(args, t);
        var scopes = new JsonArray
        {
            new JsonObject { ["name"] = "Registers", ["presentationHint"] = "registers", ["variablesReference"] = VarBase + cpu * 10 + 1, ["expensive"] = false },
            new JsonObject { ["name"] = "Memory", ["variablesReference"] = VarBase + cpu * 10 + 2, ["expensive"] = false },
        };
        if (t.Symbols.Symbols.Count > 0)
            scopes.Add(new JsonObject { ["name"] = "Symbols", ["presentationHint"] = "globals", ["variablesReference"] = VarBase + cpu * 10 + 3, ["expensive"] = true });
        Respond(req, new JsonObject { ["scopes"] = scopes });
    }

    void Variables(JsonObject req, JsonObject args)
    {
        var t = TargetOrThrow();
        int vr = (int?)args["variablesReference"] ?? 0;
        if (vr < VarBase) { Respond(req, new JsonObject { ["variables"] = new JsonArray() }); return; }
        int cpu = (vr - VarBase) / 10, scope = (vr - VarBase) % 10;
        if (cpu >= t.Cpus.Count) throw new ArgumentException("no such variables");
        var list = new JsonArray();
        lock (t.Lock)
        {
            var dc = t.Cpus[cpu];
            switch (scope)
            {
                case 1:
                    for (int i = 0; i < dc.RegisterNames.Count; i++)
                    {
                        long v = dc.GetRegister(i);
                        list.Add(new JsonObject
                        {
                            ["name"] = dc.RegisterNames[i],
                            ["value"] = "$" + v.ToString("X" + dc.RegisterDigits(i), CultureInfo.InvariantCulture),
                            ["type"] = "register",
                            ["evaluateName"] = dc.RegisterNames[i],
                            ["variablesReference"] = 0,
                        });
                    }
                    if (dc.FlagsText.Length > 0) list.Add(new JsonObject { ["name"] = "flags", ["value"] = dc.FlagsText, ["variablesReference"] = 0, ["presentationHint"] = new JsonObject { ["attributes"] = new JsonArray("readOnly") } });
                    list.Add(new JsonObject { ["name"] = "cycles", ["value"] = dc.Cycles.ToString(CultureInfo.InvariantCulture), ["variablesReference"] = 0, ["presentationHint"] = new JsonObject { ["attributes"] = new JsonArray("readOnly") } });
                    break;
                case 2:
                    list.Add(new JsonObject
                    {
                        ["name"] = dc.Name + " address space",
                        ["value"] = $"{dc.AddressBits}-bit, as the processor sees it",
                        ["memoryReference"] = MemRef(cpu, 0),
                        ["variablesReference"] = 0,
                    });
                    var regions = t.Regions;
                    for (int i = 0; i < regions.Count; i++)
                        list.Add(new JsonObject
                        {
                            ["name"] = regions[i].Name,
                            ["value"] = $"{regions[i].Size} bytes, shown from ${regions[i].BaseAddress:X} ({regions[i].Kind})",
                            ["memoryReference"] = $"r{i}:0x0",
                            ["variablesReference"] = 0,
                        });
                    break;
                case 3:
                    foreach (var s in t.Symbols.Symbols.Where(s => s.Kind is SourceSymbolKind.Data or SourceSymbolKind.Label && t.Symbols.LineAt(s.Address, s.RomOffset) == null)
                                 .OrderBy(s => s.Address).Take(1000))
                    {
                        byte b = dc.Peek(s.Address);
                        list.Add(new JsonObject
                        {
                            ["name"] = s.Name,
                            ["value"] = $"${b:X2} ({b}) at ${s.Address:X}",
                            ["evaluateName"] = s.Name,
                            ["memoryReference"] = MemRef(cpu, s.Address),
                            ["variablesReference"] = 0,
                        });
                    }
                    break;
                default: break;
            }
        }
        Respond(req, new JsonObject { ["variables"] = list });
    }

    void SetVariable(JsonObject req, JsonObject args)
    {
        var t = TargetOrThrow();
        int vr = (int?)args["variablesReference"] ?? 0;
        int cpu = (vr - VarBase) / 10, scope = (vr - VarBase) % 10;
        string name = (string?)args["name"] ?? "";
        string text = (string?)args["value"] ?? "";
        if (vr < VarBase || scope != 1 || cpu >= t.Cpus.Count) throw new InvalidOperationException("Only registers can be set here (memory: the memory view)");
        if (!t.Broken) throw new InvalidOperationException("Stop the console first");
        lock (t.Lock)
        {
            var dc = t.Cpus[cpu];
            int index = -1;
            for (int i = 0; i < dc.RegisterNames.Count; i++) if (string.Equals(dc.RegisterNames[i], name, StringComparison.OrdinalIgnoreCase)) index = i;
            if (index < 0) throw new ArgumentException($"{dc.Name} has no register {name}");
            long value = DebugCondition.Parse(text, t.Symbols.Resolve).Value(dc);
            if (!dc.SetRegister(index, value)) throw new InvalidOperationException($"{dc.Name}'s {name} cannot be set while it runs this way (a pipeline or prefetch already used it)");
            long now = dc.GetRegister(index);
            Respond(req, new JsonObject { ["value"] = "$" + now.ToString("X" + dc.RegisterDigits(index), CultureInfo.InvariantCulture) });
        }
        Event("invalidated", new JsonObject { ["areas"] = new JsonArray("variables") });
    }

    void Step(JsonObject req, JsonObject args, StepKind kind)
    {
        var t = TargetOrThrow();
        int cpu = CpuOf((int?)args["threadId"] ?? 1, t);
        string granularity = (string?)args["granularity"] ?? "statement";
        if (!t.Broken) { Respond(req); return; }
        lock (t.Lock)
        {
            var dc = t.Cpus[cpu];
            var map = t.Symbols;
            long pc = dc.Pc;
            var start = granularity == "instruction" ? null : map.LineAt(pc, t.RomOffsetOf(cpu, pc));
            if (kind == StepKind.Out) t.StepOut(cpu);
            else if (start == null) { if (kind == StepKind.Over) t.StepOver(cpu); else t.StepInto(cpu); }
            else t.StepUntil(cpu, LineStep(t, cpu, start.Value, kind == StepKind.Over));
        }
        Respond(req);
    }

    /// <summary>The test a source-line step runs at each instruction: go on while the line is the starting one or has no source;
    /// a step over also runs every call it meets on that line whole (until the instruction after it). At most 20 million
    /// instructions, so a loop with no source line ends the step too.</summary>
    static Func<bool> LineStep(DebugTarget t, int cpu, SourceLocation start, bool over)
    {
        var dc = t.Cpus[cpu];
        var map = t.Symbols;
        long count = 0, returnTo = -1, callSp = 0;
        if (over)
        {
            var first = dc.Disassemble(dc.Pc);
            if ((first.Flow & DisasmFlow.Call) != 0) { returnTo = dc.Pc + first.Length; callSp = dc.StackPointer; }
        }
        return () =>
        {
            if (++count > 20_000_000) return false;
            long p = dc.Pc;
            if (returnTo >= 0)
            {
                if (p != returnTo || dc.StackPointer < callSp) return true;
                returnTo = -1;
            }
            var line = map.LineAt(p, t.RomOffsetOf(cpu, p));
            if (line == null || line.Value == start) // still on the line, or in code without source
            {
                if (over && line != null)
                {
                    var d = dc.Disassemble(p);
                    if ((d.Flow & DisasmFlow.Call) != 0) { returnTo = p + d.Length; callSp = dc.StackPointer; }
                }
                return true;
            }
            return false;
        };
    }

    void LoadedSources(JsonObject req)
    {
        var arr = new JsonArray();
        if (_target is { } t)
            foreach (var f in t.Symbols.SourceFiles.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                arr.Add(new JsonObject { ["path"] = f, ["name"] = Path.GetFileName(f) });
        Respond(req, new JsonObject { ["sources"] = arr });
    }

    void Evaluate(JsonObject req, JsonObject args)
    {
        string expr = ((string?)args["expression"] ?? "").Trim();
        if (expr.StartsWith('!')) { Respond(req, new JsonObject { ["result"] = Command(expr[1..].Trim()), ["variablesReference"] = 0 }); return; }
        var t = TargetOrThrow();
        int cpu = FrameCpu(args, t);
        lock (t.Lock)
        {
            var dc = t.Cpus[cpu];
            var body = new JsonObject { ["variablesReference"] = 0 };
            if (t.Symbols.FindSymbol(expr) is { } sym && dc.RegisterNames.All(n => !string.Equals(n, expr, StringComparison.OrdinalIgnoreCase)))
            {
                byte b = dc.Peek(sym.Address);
                body["result"] = $"${sym.Address:X} [{b:X2}]";
                body["memoryReference"] = MemRef(cpu, sym.Address);
                body["type"] = sym.Kind.ToString().ToLowerInvariant();
            }
            else
            {
                long v = DebugCondition.Parse(expr, t.Symbols.Resolve).Value(dc);
                body["result"] = $"${v:X} ({v.ToString(CultureInfo.InvariantCulture)})";
                if (TryNumber(expr, out long a) || expr.StartsWith('[')) body["memoryReference"] = MemRef(cpu, TryNumber(expr, out a) ? a : v);
            }
            Respond(req, body);
        }
    }

    /// <summary>The debug console's commands: "!help", "!strict on|off", "!profile start|stop|report|reset", "!symbols path",
    /// "!cpu n", "!regions".</summary>
    string Command(string text)
    {
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : "help";
        string rest = parts.Length > 1 ? parts[1] : "";
        switch (verb)
        {
            case "strict":
                if (rest is "on" or "off")
                    return _host.SetStrict(rest == "on", out string? e) ? $"Strict hardware mode {rest}" : "Strict mode: " + e;
                var log = _host.StrictLog;
                return log == null ? "Strict hardware mode is off (!strict on)" : $"Strict hardware mode is on: {log.Count} warnings";
            case "profile":
                return _host.Profile(rest.Length == 0 ? "report" : rest);
            case "symbols":
                if (rest.Length == 0) return "Give a symbol file: !symbols path\\to\\game.dbg";
                _symbolFiles.Add(rest.Trim('"'));
                Reacquire();
                return $"Read {rest}";
            case "cpu":
                if (_target is { } t && int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n < t.Cpus.Count)
                {
                    _cpu = n;
                    ReapplyBreakpoints();
                    return $"Source breakpoints and expressions now use {t.Cpus[n].Name}";
                }
                return "!cpu n: 0 is the main processor (the threads list gives the others' numbers)";
            case "regions":
                return _target is { } rt ? string.Join("\n", rt.Regions.Select((r, i) => $"r{i}: {r.Name} {r.Size} bytes from ${r.BaseAddress:X} ({r.Kind})")) : "No game is running";
            default:
                return "Commands: !strict on|off (strict hardware warnings), !profile start|stop|report|reset (cycle profiler), "
                       + "!symbols <file> (read a symbol file), !cpu <n> (processor for source breakpoints), !regions (memory spaces). "
                       + "Anything else is an expression: registers, $hex, [address] for a byte, symbols, C operators.";
        }
    }
}
