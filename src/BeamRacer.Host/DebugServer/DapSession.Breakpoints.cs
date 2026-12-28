using System.Globalization;
using System.Text.Json.Nodes;
using NesCore.Inspect.Cpu;

namespace NesEmu.DebugServer;

// Breakpoints: by source line (the symbol files' line table, bank aware), by function or address, by instruction, and on data.
// The IDE's requests are kept, so another game (or the first one, when the IDE set breakpoints before any game ran) gets them again.
public sealed partial class DapSession
{
    /// <summary>One breakpoint the IDE asked for, and what it became.</summary>
    sealed class Spec
    {
        public int Id;
        public string? File;
        public int Line, ActualLine;
        public string? Name;
        public string? Condition;
        public int HitCount;
        public CpuBreakKind Kind = CpuBreakKind.Exec;
        public bool Both;
        public string? Message;
        public readonly List<TargetBreakpoint> Live = [];
    }

    readonly Dictionary<string, List<Spec>> _sourceSpecs = new(StringComparer.OrdinalIgnoreCase);
    List<Spec> _functionSpecs = [], _instructionSpecs = [], _dataSpecs = [];
    readonly HashSet<int> _functionIds = [], _instructionIds = [];
    int _nextId;

    /// <summary>"5", "==5", "&gt;=5" (stop from the fifth hit) and "&gt;5" (from the sixth); empty: every hit.</summary>
    static int ParseHits(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        string t = text.Trim();
        int add = 0;
        if (t.StartsWith(">=", StringComparison.Ordinal) || t.StartsWith("==", StringComparison.Ordinal)) t = t[2..];
        else if (t.StartsWith('>')) { t = t[1..]; add = 1; }
        else if (t.StartsWith('=')) t = t[1..];
        if (!int.TryParse(t.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 0)
            throw new FormatException($"hit count '{text}' is not a number (5, >=5 or >5)");
        return n + add;
    }

    void SetBreakpoints(JsonObject req, JsonObject args)
    {
        string path = (string?)args["source"]?["path"] ?? throw new FormatException("the source has no path");
        if (_sourceSpecs.TryGetValue(path, out var old)) foreach (var s in old) Drop(s);
        var specs = new List<Spec>();
        if (args["breakpoints"] is JsonArray list)
            foreach (var n in list)
            {
                if (n is not JsonObject b) continue;
                var s = new Spec
                {
                    Id = ++_nextId, File = path, Line = (int?)b["line"] ?? 0,
                    Condition = (string?)b["condition"], HitCount = ParseHits((string?)b["hitCondition"]),
                };
                specs.Add(s);
                Apply(s);
            }
        _sourceSpecs[path] = specs;
        Respond(req, new JsonObject { ["breakpoints"] = new JsonArray([.. specs.Select(Describe)]) });
    }

    void SetFunctionBreakpoints(JsonObject req, JsonObject args)
    {
        foreach (var s in _functionSpecs) Drop(s);
        _functionIds.Clear();
        _functionSpecs = Specs(args, b => new Spec { Name = (string?)b["name"] });
        foreach (var s in _functionSpecs) { _functionIds.Add(s.Id); Apply(s); }
        Respond(req, new JsonObject { ["breakpoints"] = new JsonArray([.. _functionSpecs.Select(Describe)]) });
    }

    void SetInstructionBreakpoints(JsonObject req, JsonObject args)
    {
        foreach (var s in _instructionSpecs) Drop(s);
        _instructionIds.Clear();
        _instructionSpecs = Specs(args, b =>
        {
            var (cpu, region, a) = ParseRef((string?)b["instructionReference"]);
            if (region >= 0) throw new FormatException("an instruction breakpoint needs a processor address");
            a += (long?)b["offset"] ?? 0;
            return new Spec { Name = $"c{cpu}:{Hex(a)}" };
        });
        foreach (var s in _instructionSpecs) { _instructionIds.Add(s.Id); Apply(s); }
        Respond(req, new JsonObject { ["breakpoints"] = new JsonArray([.. _instructionSpecs.Select(Describe)]) });
    }

    List<Spec> Specs(JsonObject args, Func<JsonObject, Spec> make)
    {
        var list = new List<Spec>();
        if (args["breakpoints"] is not JsonArray arr) return list;
        foreach (var n in arr)
        {
            if (n is not JsonObject b) continue;
            Spec s;
            try { s = make(b); }
            catch (FormatException ex) { s = new Spec { Message = ex.Message }; }
            s.Id = ++_nextId;
            s.Condition = (string?)b["condition"];
            s.HitCount = ParseHits((string?)b["hitCondition"]);
            list.Add(s);
        }
        return list;
    }

    void DataBreakpointInfo(JsonObject req, JsonObject args)
    {
        string name = (string?)args["name"] ?? "";
        var t = _target;
        int cpu = _cpu;
        if ((int?)args["variablesReference"] is int vr && vr >= VarBase) cpu = (vr - VarBase) / 10;
        string error;
        if (t == null) error = "No game is running";
        else if (!TryDataAddress(t, name, ref cpu, out long start, out long end, out string what)) error = $"'{name}' is not an address, a range or a symbol";
        else
        {
            Respond(req, new JsonObject
            {
                ["dataId"] = $"c{cpu}:{Hex(start)}-{Hex(end)}",
                ["description"] = what,
                ["accessTypes"] = new JsonArray("read", "write", "readWrite"),
                ["canPersist"] = true,
            });
            return;
        }
        Respond(req, new JsonObject { ["dataId"] = null, ["description"] = error });
    }

    /// <summary>A data breakpoint's place: "$0300", "$0300-$0301", "0x2000000", a symbol, or one of those after "cN:".</summary>
    bool TryDataAddress(DebugTarget t, string name, ref int cpu, out long start, out long end, out string what)
    {
        start = end = 0;
        what = name;
        string text = name.Trim();
        if (text.StartsWith('[') && text.EndsWith(']')) text = text[1..^1].Trim();
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon > 1 && text[0] == 'c' && int.TryParse(text.AsSpan(1, colon - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int c))
        {
            cpu = c;
            text = text[(colon + 1)..];
        }
        if (cpu < 0 || cpu >= t.Cpus.Count) return false;
        int dash = text.IndexOf('-', 1);
        if (dash > 0 && TryNumber(text[..dash], out start) && TryNumber(text[(dash + 1)..], out end)) { (start, end) = (Math.Min(start, end), Math.Max(start, end)); }
        else if (TryNumber(text, out start)) end = start;
        else if (t.Symbols.FindSymbol(text) is { } sym) { start = sym.Address; end = sym.Address + Math.Max(1, sym.Size) - 1; what = $"{sym.Name} (${start:X})"; }
        else return false;
        if (what == name) what = start == end ? $"${start:X}" : $"${start:X}-${end:X}";
        return true;
    }

    void SetDataBreakpoints(JsonObject req, JsonObject args)
    {
        foreach (var s in _dataSpecs) Drop(s);
        _dataSpecs = Specs(args, b =>
        {
            string id = (string?)b["dataId"] ?? throw new FormatException("a data breakpoint has no dataId");
            string access = (string?)b["accessType"] ?? "write";
            return new Spec
            {
                Name = id,
                Kind = access == "read" ? CpuBreakKind.Read : CpuBreakKind.Write,
                Both = access == "readWrite",
            };
        });
        foreach (var s in _dataSpecs) Apply(s);
        Respond(req, new JsonObject { ["breakpoints"] = new JsonArray([.. _dataSpecs.Select(Describe)]) });
    }

    // ---------------------------------------------------------------- applying

    IEnumerable<Spec> AllSpecs() => _sourceSpecs.Values.SelectMany(l => l).Concat(_functionSpecs).Concat(_instructionSpecs).Concat(_dataSpecs);

    void ReapplyBreakpoints()
    {
        foreach (var s in AllSpecs())
        {
            s.Live.Clear(); // the old target took its breakpoints with it
            Apply(s);
            Event("breakpoint", new JsonObject { ["reason"] = "changed", ["breakpoint"] = Describe(s) });
        }
    }

    void Drop(Spec s)
    {
        if (_target is { } t)
            lock (t.Lock) foreach (var b in s.Live) t.Remove(b);
        s.Live.Clear();
    }

    void Apply(Spec s)
    {
        var t = _target;
        if (t == null) { s.Message ??= "No game is running yet"; return; }
        if (s.Message != null && s.Live.Count == 0 && s.File == null && s.Name == null) return; // a request that could not be read
        s.Message = null;
        lock (t.Lock)
        {
            try
            {
                if (s.File != null) ApplyLine(t, s);
                else if (s.Kind != CpuBreakKind.Exec || s.Both) ApplyData(t, s);
                else ApplyName(t, s);
            }
            catch (FormatException ex)
            {
                foreach (var b in s.Live) t.Remove(b);
                s.Live.Clear();
                s.Message = "Condition: " + ex.Message;
            }
        }
    }

    void ApplyLine(DebugTarget t, Spec s)
    {
        var rows = t.Symbols.AddressesFor(s.File!, s.Line, out int actual);
        s.ActualLine = actual;
        if (rows.Count == 0)
        {
            s.Message = t.Symbols.LineCount == 0 ? "No source lines are loaded for this game (symbol files next to it, or \"symbols\" in launch.json)"
                : t.Symbols.MatchFile(s.File!) == null ? "This file is not in the game's line table" : "No code at or below this line";
            return;
        }
        int cpu = Math.Clamp(_cpu, 0, t.Cpus.Count - 1);
        foreach (var r in rows) s.Live.Add(t.Add(cpu, CpuBreakKind.Exec, r.Address, r.Address, false, s.Condition, s.HitCount, r.RomOffset, s.Id));
    }

    void ApplyName(DebugTarget t, Spec s)
    {
        string text = (s.Name ?? "").Trim();
        int cpu = Math.Clamp(_cpu, 0, t.Cpus.Count - 1);
        // "Z80:$38" or "c1:0x38": another processor
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0)
        {
            string head = text[..colon];
            int named = -1;
            for (int i = 0; i < t.Cpus.Count; i++) if (string.Equals(t.Cpus[i].Name, head, StringComparison.OrdinalIgnoreCase)) named = i;
            if (named < 0 && head.StartsWith('c') && int.TryParse(head.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int c) && c < t.Cpus.Count) named = c;
            if (named >= 0) { cpu = named; text = text[(colon + 1)..].Trim(); }
        }
        long address, rom = -1;
        if (TryNumber(text, out long a)) address = a;
        else if (t.Symbols.FindSymbol(text) is { } sym) { address = sym.Address; rom = sym.RomOffset; }
        else { s.Message = $"'{text}' is not an address or a symbol of this game"; return; }
        s.Live.Add(t.Add(cpu, CpuBreakKind.Exec, address, address, false, s.Condition, s.HitCount, rom, s.Id));
    }

    void ApplyData(DebugTarget t, Spec s)
    {
        // "c0:0x300-0x301" from dataBreakpointInfo
        string id = s.Name ?? "";
        int cpu = 0;
        if (!TryDataAddress(t, id, ref cpu, out long start, out long end, out _)) { s.Message = $"'{id}' is not a data breakpoint BeamRacer gave"; return; }
        s.Live.Add(t.Add(cpu, s.Kind, start, end, s.Both, s.Condition, s.HitCount, -1, s.Id));
    }

    JsonObject Describe(Spec s)
    {
        var o = new JsonObject { ["id"] = s.Id, ["verified"] = s.Live.Count > 0 };
        if (s.Message != null) o["message"] = s.Message;
        if (s.File != null)
        {
            o["line"] = s.ActualLine > 0 ? s.ActualLine : s.Line;
            o["source"] = new JsonObject { ["path"] = s.File, ["name"] = Path.GetFileName(s.File) };
        }
        if (s.Live.Count > 0) o["instructionReference"] = MemRef(s.Live[0].Cpu, s.Live[0].Start);
        return o;
    }
}
