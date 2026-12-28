namespace NesCore.Inspect.Source;

/// <summary>A place in a source file (1-based line).</summary>
public readonly record struct SourceLocation(string File, int Line);

/// <summary>What a symbol names.</summary>
public enum SourceSymbolKind
{
    /// <summary>A code or data label of unknown use.</summary>
    Label,
    /// <summary>A function (an ELF STT_FUNC, an SDCC function): the profiler and the stack trace group by it.</summary>
    Function,
    /// <summary>A variable.</summary>
    Data,
    /// <summary>A constant that is not an address of the program.</summary>
    Constant,
}

/// <summary>A named address. <see cref="RomOffset"/> is the ROM byte it names when it lies in banked ROM (-1: not banked, or not
/// known), so it matches only while that bank is mapped. <see cref="Size"/> is 0 when the file does not give it.</summary>
public sealed record SourceSymbol(string Name, long Address, long Size, long RomOffset, SourceSymbolKind Kind);

/// <summary>One line-table row: <see cref="Size"/> bytes from <see cref="Address"/> (0: up to the next row) come from
/// <see cref="Location"/>.</summary>
public readonly record struct SourceLineEntry(long Address, long Size, long RomOffset, SourceLocation Location);

/// <summary>
/// The symbols and source lines of a program, from whichever symbol files were loaded (<see cref="SourceMapLoader"/>): address to
/// line for the stack trace and the desktop debugger's source pane, line to addresses for breakpoints set in an editor, and
/// names to addresses for conditions and the profiler. Bank aware: an entry in banked ROM carries its ROM offset and matches only
/// where the caller's ROM offset (from <see cref="Cpu.IRomMapping"/>) is the same or unknown. Built once, then read only.
/// </summary>
public sealed class SourceMap
{
    readonly List<SourceLineEntry> _lines = [];
    readonly List<SourceSymbol> _symbols = [];
    SourceLineEntry[]? _byAddress, _byRom;
    SourceSymbol[]? _symByAddress;
    Dictionary<string, SourceSymbol>? _byName;
    Dictionary<string, List<SourceLineEntry>>? _byFile;

    /// <summary>The symbol files that were read, in order.</summary>
    public List<string> Files { get; } = [];

    /// <summary>Problems met while loading (a file that could not be read): shown to the user, never thrown.</summary>
    public List<string> Warnings { get; } = [];

    /// <summary>Line-table rows.</summary>
    public int LineCount => _lines.Count;

    /// <summary>Symbols.</summary>
    public IReadOnlyList<SourceSymbol> Symbols => _symbols;

    /// <summary>The source files the line table names (as given, with directories resolved where the file said them).</summary>
    public IEnumerable<string> SourceFiles => ByFile.Keys;

    /// <summary>Adds a line-table row.</summary>
    public void AddLine(string file, int line, long address, long size = 0, long romOffset = -1)
    {
        if (string.IsNullOrEmpty(file) || line <= 0 || address < 0) return;
        _lines.Add(new SourceLineEntry(address, Math.Max(0, size), romOffset, new SourceLocation(file, line)));
        Touch();
    }

    /// <summary>Adds a symbol.</summary>
    public void AddSymbol(string name, long address, long size = 0, long romOffset = -1, SourceSymbolKind kind = SourceSymbolKind.Label)
    {
        if (string.IsNullOrEmpty(name) || address < 0) return;
        _symbols.Add(new SourceSymbol(name, address, Math.Max(0, size), romOffset, kind));
        Touch();
    }

    /// <summary>Adds everything of <paramref name="other"/>.</summary>
    public void Merge(SourceMap other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _lines.AddRange(other._lines);
        _symbols.AddRange(other._symbols);
        Files.AddRange(other.Files);
        Warnings.AddRange(other.Warnings);
        Touch();
    }

    void Touch() { _byAddress = _byRom = null; _symByAddress = null; _byName = null; _byFile = null; }

    SourceLineEntry[] ByAddress => _byAddress ??= [.. _lines.OrderBy(l => l.Address).ThenBy(l => l.RomOffset)];
    SourceLineEntry[] ByRom => _byRom ??= [.. _lines.Where(l => l.RomOffset >= 0).OrderBy(l => l.RomOffset)];

    Dictionary<string, List<SourceLineEntry>> ByFile
    {
        get
        {
            if (_byFile != null) return _byFile;
            var d = new Dictionary<string, List<SourceLineEntry>>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in _lines)
            {
                if (!d.TryGetValue(l.Location.File, out var list)) d[l.Location.File] = list = [];
                list.Add(l);
            }
            return _byFile = d;
        }
    }

    // ---------------------------------------------------------------- address to line

    /// <summary>The source line of the code at <paramref name="address"/> (with <paramref name="romOffset"/> the ROM byte mapped there
    /// now, -1: not banked or not known), or null.</summary>
    public SourceLocation? LineAt(long address, long romOffset = -1)
    {
        var e = EntryAt(address, romOffset);
        return e?.Location;
    }

    /// <summary>The line-table row covering <paramref name="address"/>, or null.</summary>
    public SourceLineEntry? EntryAt(long address, long romOffset = -1)
    {
        if (_lines.Count == 0) return null;
        if (romOffset >= 0 && ByRom.Length > 0 && Find(ByRom, romOffset, e => e.RomOffset) is { } r) return r;
        // rows without a ROM offset (flat address spaces), or banked rows when the caller does not know the bank
        var arr = ByAddress;
        int i = Upper(arr, address, e => e.Address) - 1;
        for (; i >= 0; i--)
        {
            var e = arr[i];
            if (e.RomOffset >= 0 && romOffset >= 0) { if (address - e.Address > 0x10000) break; continue; } // another bank's row
            return Covers(arr, i, address, x => x.Address) ? e : null;
        }
        return null;
    }

    static SourceLineEntry? Find(SourceLineEntry[] arr, long key, Func<SourceLineEntry, long> k)
    {
        int i = Upper(arr, key, k) - 1;
        if (i < 0) return null;
        return Covers(arr, i, key, k) ? arr[i] : null;
    }

    /// <summary>True when row <paramref name="i"/> reaches <paramref name="key"/>: within its size, or (no size) before the next row
    /// and at most 64 bytes on (a row with no size past the last instruction of a file says nothing about the bytes after it).</summary>
    static bool Covers(SourceLineEntry[] arr, int i, long key, Func<SourceLineEntry, long> k)
    {
        var e = arr[i];
        long start = k(e);
        if (e.Size > 0) return key < start + e.Size;
        long next = i + 1 < arr.Length ? k(arr[i + 1]) : long.MaxValue;
        return key < next && key - start < 64;
    }

    static int Upper(SourceLineEntry[] arr, long key, Func<SourceLineEntry, long> k)
    {
        int lo = 0, hi = arr.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (k(arr[mid]) <= key) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    // ---------------------------------------------------------------- line to addresses

    /// <summary>The source file of the map that is <paramref name="path"/>: the same full path, else the same path ending (a map
    /// written with relative names), else the only file of that name. Null when the map has no such file.</summary>
    public string? MatchFile(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var files = ByFile.Keys.ToList();
        string norm = Normalize(path);
        foreach (var f in files) if (Normalize(f) == norm) return f;
        foreach (var f in files)
        {
            string nf = Normalize(f);
            if (norm.EndsWith("/" + nf, StringComparison.OrdinalIgnoreCase) || nf.EndsWith("/" + norm, StringComparison.OrdinalIgnoreCase)) return f;
        }
        string name = Path.GetFileName(norm);
        var same = files.Where(f => string.Equals(Path.GetFileName(Normalize(f)), name, StringComparison.OrdinalIgnoreCase)).ToList();
        return same.Count == 1 ? same[0] : null;
    }

    static string Normalize(string p) => p.Replace('\\', '/').TrimStart('.', '/').ToLowerInvariant();

    /// <summary>The code addresses of <paramref name="line"/> in <paramref name="file"/> (one per bank or copy: the first row of
    /// each run), moving down to the next line that has code when this one has none (as editors expect). <paramref name="actualLine"/>
    /// is the line used, 0 when none was found within 50 lines.</summary>
    public IReadOnlyList<SourceLineEntry> AddressesFor(string file, int line, out int actualLine)
    {
        actualLine = 0;
        var f = MatchFile(file);
        if (f == null || !ByFile.TryGetValue(f, out var rows)) return [];
        int best = int.MaxValue;
        foreach (var r in rows)
            if (r.Location.Line >= line && r.Location.Line < best) best = r.Location.Line;
        if (best == int.MaxValue || best - line > 50) return [];
        actualLine = best;
        var hits = rows.Where(r => r.Location.Line == best).OrderBy(r => r.RomOffset).ThenBy(r => r.Address).ToList();
        // the first row of each contiguous run: a line whose code the line table splits into several rows gets one breakpoint
        var result = new List<SourceLineEntry>();
        foreach (var h in hits)
        {
            bool joined = result.Any(r => r.RomOffset == h.RomOffset && h.Address >= r.Address && h.Address <= r.Address + Math.Max(r.Size, 1) + 16);
            if (!joined) result.Add(h);
        }
        return result;
    }

    // ---------------------------------------------------------------- symbols

    SourceSymbol[] SymByAddress => _symByAddress ??= [.. _symbols.Where(s => s.Kind != SourceSymbolKind.Constant).OrderBy(s => s.Address)];

    /// <summary>The symbol by name (exact case first, then any case), or null.</summary>
    public SourceSymbol? FindSymbol(string name)
    {
        var map = _byName;
        if (map == null)
        {
            map = new Dictionary<string, SourceSymbol>(StringComparer.Ordinal);
            foreach (var s in _symbols) map.TryAdd(s.Name, s);
            _byName = map;
        }
        if (map.TryGetValue(name, out var sym)) return sym;
        foreach (var kv in map) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
        return null;
    }

    /// <summary>The address of symbol <paramref name="name"/>, or null (for conditions and expressions).</summary>
    public long? Resolve(string name) => FindSymbol(name)?.Address;

    /// <summary>The symbol at exactly <paramref name="address"/>, or null.</summary>
    public SourceSymbol? SymbolAt(long address, long romOffset = -1)
    {
        var arr = SymByAddress;
        int lo = 0, hi = arr.Length;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (arr[mid].Address < address) lo = mid + 1; else hi = mid; }
        for (int i = lo; i < arr.Length && arr[i].Address == address; i++)
            if (BankMatches(arr[i].RomOffset, romOffset)) return arr[i];
        return null;
    }

    /// <summary>The function or label that <paramref name="address"/> lies in: the nearest symbol at or below it (within its size
    /// when the file gave one), or null. The profiler and the stack trace name code by it.</summary>
    public SourceSymbol? FunctionAt(long address, long romOffset = -1)
    {
        var arr = SymByAddress;
        int lo = 0, hi = arr.Length;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (arr[mid].Address <= address) lo = mid + 1; else hi = mid; }
        for (int i = lo - 1; i >= 0 && address - arr[i].Address < 0x10000; i--)
        {
            var s = arr[i];
            // the same bank: the symbol's ROM offset, carried to the address, is the address's
            if (s.Kind == SourceSymbolKind.Data || !BankMatches(s.RomOffset < 0 ? -1 : s.RomOffset + (address - s.Address), romOffset)) continue;
            if (s.Size > 0 && address >= s.Address + s.Size) continue;
            return s;
        }
        return null;
    }

    static bool BankMatches(long entry, long current) => entry < 0 || current < 0 || entry == current;
}
