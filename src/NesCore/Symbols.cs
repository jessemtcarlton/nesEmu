using System.Globalization;
using System.Text;

namespace NesCore;

public sealed class Symbol
{
    public string Name = "";
    public string Comment = "";
    /// <summary>CPU address (for ROM labels: the address the label was linked at).</summary>
    public int Address;
    /// <summary>Offset into the PRG ROM image (ROM labels, bank aware) or -1 for RAM / register labels.</summary>
    public int PrgOffset = -1;
    /// <summary>True for labels added by the user (saved to the .labels file).</summary>
    public bool IsUser;
    public bool IsRom => PrgOffset >= 0;
}

/// <summary>
/// Label / comment table. RAM labels are keyed by CPU address; PRG ROM labels are keyed by PRG ROM offset so that labels
/// in switchable banks only show while their bank is mapped (the mapper converts CPU address to PRG offset).
/// Loaders: ca65/ld65 .dbg, FCEUX .nl, Mesen .mlb and the user's .labels file (Mesen .mlb syntax).
/// </summary>
public sealed class Symbols
{
    readonly Nes _nes;
    readonly Dictionary<int, Symbol> _ram = new();
    readonly Dictionary<int, Symbol> _prg = new();
    Dictionary<string, Symbol>? _byName;
    readonly Dictionary<int, (string File, int Line)> _lines = new();

    /// <summary>Path of the user label file (set by <see cref="LoadForRom"/>).</summary>
    public string? UserFile { get; set; }
    /// <summary>Incremented on every change (UIs use it to invalidate caches).</summary>
    public int Version { get; private set; }

    public Symbols(Nes nes) { _nes = nes; }

    public int Count => _ram.Count + _prg.Count;
    public IEnumerable<Symbol> All => _ram.Values.Concat(_prg.Values);

    // ------------------------------------------------------------------ queries

    int Offset(ushort addr)
    {
        if (addr < 0x8000 || !_nes.IsLoaded) return -1;
        return _nes.Mapper.CpuToPrgOffset(addr);
    }

    public Symbol? Find(ushort addr)
    {
        if (_ram.Count == 0 && _prg.Count == 0) return null;
        if (addr >= 0x8000)
        {
            int off = Offset(addr);
            if (off >= 0) return _prg.TryGetValue(off, out var s) ? s : null;
        }
        return _ram.TryGetValue(addr, out var r) ? r : null;
    }

    public string? Label(ushort addr) => Find(addr)?.Name;

    public string? Comment(ushort addr) { var s = Find(addr); return s != null && s.Comment.Length > 0 ? s.Comment : null; }

    /// <summary>Label name -> CPU address (null if unknown). Case-sensitive first, then case-insensitive.</summary>
    public int? Resolve(string name) => FindByName(name)?.Address;

    /// <summary>Label by name (case-sensitive first, then case-insensitive), or null.</summary>
    public Symbol? FindByName(string name)
    {
        var map = _byName;
        if (map == null)
        {
            map = new Dictionary<string, Symbol>();
            foreach (var s in All) map.TryAdd(s.Name, s);
            _byName = map;
        }
        if (map.TryGetValue(name, out var sym)) return sym;
        foreach (var kv in map) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
        return null;
    }

    /// <summary>Source file / line (from a .dbg file) for the instruction at the given CPU address, if known.</summary>
    public (string File, int Line)? SourceLine(ushort addr)
    {
        int off = Offset(addr);
        if (off >= 0 && _lines.TryGetValue(off, out var l)) return l;
        return null;
    }

    public int SourceLineCount => _lines.Count;

    // ------------------------------------------------------------------ editing

    void Touch() { _byName = null; Version++; }

    public Symbol Add(ushort addr, string name, string comment = "", bool user = true)
    {
        int off = Offset(addr);
        return off >= 0 ? AddPrg(off, addr, name, comment, user) : AddRam(addr, name, comment, user);
    }

    public Symbol AddRam(int addr, string name, string comment = "", bool user = false)
    {
        var s = new Symbol { Name = name, Comment = comment, Address = addr & 0xFFFF, IsUser = user };
        _ram[s.Address] = s; Touch(); return s;
    }

    public Symbol AddPrg(int offset, int cpuAddr, string name, string comment = "", bool user = false)
    {
        var s = new Symbol { Name = name, Comment = comment, Address = cpuAddr & 0xFFFF, PrgOffset = offset, IsUser = user };
        _prg[offset] = s; Touch(); return s;
    }

    public void Remove(ushort addr)
    {
        int off = Offset(addr);
        if (off >= 0) _prg.Remove(off); else _ram.Remove(addr);
        Touch();
    }

    public void Clear() { _ram.Clear(); _prg.Clear(); _lines.Clear(); Touch(); }

    /// <summary>Sets/removes only the comment of the symbol at addr (creating an unnamed-comment symbol is not supported: needs a label).</summary>
    public void SetComment(ushort addr, string comment)
    {
        var s = Find(addr);
        if (s == null) return;
        s.Comment = comment; s.IsUser = true; Touch();
    }

    // ------------------------------------------------------------------ loading

    /// <summary>
    /// Loads every symbol file found next to the ROM: x.dbg, x.nes.ram.nl, x.nes.N.nl, x.mlb, then the user's x.labels.
    /// Returns the number of symbols loaded. Never throws for unreadable / malformed files.
    /// </summary>
    public int LoadForRom(string romPath)
    {
        int n = 0;
        if (string.IsNullOrEmpty(romPath)) return 0;
        string dir = Path.GetDirectoryName(Path.GetFullPath(romPath)) ?? ".";
        string file = Path.GetFileName(romPath);
        string stem = Path.GetFileNameWithoutExtension(romPath);
        string basePath = Path.Combine(dir, stem);
        UserFile = basePath + ".labels";
        try
        {
            foreach (var p in new[] { basePath + ".dbg", Path.Combine(dir, file + ".dbg"), basePath + ".mlb", Path.Combine(dir, file + ".mlb") })
                if (File.Exists(p)) n += LoadFile(p);
            string ramNl = Path.Combine(dir, file + ".ram.nl");
            if (File.Exists(ramNl)) n += LoadFile(ramNl);
            if (Directory.Exists(dir))
                foreach (var p in Directory.GetFiles(dir, file + ".*.nl").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    if (!p.EndsWith(".ram.nl", StringComparison.OrdinalIgnoreCase)) n += LoadFile(p);
            if (File.Exists(UserFile)) n += LoadFile(UserFile);
        }
        catch { }
        return n;
    }

    /// <summary>Loads one file, choosing the parser by extension (.dbg, .nl, .mlb, .labels). Returns the symbols added.</summary>
    public int LoadFile(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        string text = File.ReadAllText(path);
        return ext switch
        {
            ".dbg" => LoadDbg(text),
            ".nl" => LoadNl(text, NlBank(path)),
            ".labels" => LoadMlb(text, true),
            _ => LoadMlb(text, false),
        };
    }

    /// <summary>FCEUX file name: rom.nes.ram.nl (bank -1 = RAM) or rom.nes.N.nl (PRG bank N, decimal).</summary>
    static int NlBank(string path)
    {
        string f = Path.GetFileName(path);
        string[] parts = f.Split('.');
        if (parts.Length >= 3 && parts[^1].Equals("nl", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(parts[^2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int b)) return b;
        return -1;
    }

    static string Unescape(string s) => s.Replace("\\n", " / ").Replace("\\r", "").Trim();

    static bool ParseHexPrefix(string s, ref int i, out int v)
    {
        v = 0;
        if (i < s.Length && s[i] == '$') i++;
        int st = i;
        while (i < s.Length && Uri.IsHexDigit(s[i])) { v = v * 16 + Convert.ToInt32(s[i].ToString(), 16); i++; }
        return i > st;
    }

    /// <summary>
    /// FCEUX name list: "$ADDR#label#comment" per line (optionally "$ADDR/$LEN" for arrays). bank &lt; 0 = RAM / CPU
    /// address labels, bank &gt;= 0 = a 16KB PRG ROM bank (address low 14 bits select the offset inside the bank).
    /// </summary>
    public int LoadNl(string text, int bank)
    {
        int n = 0;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length < 2 || line[0] != '$') continue;
            int i = 0;
            if (!ParseHexPrefix(line, ref i, out int addr)) continue;
            if (i < line.Length && line[i] == '/') { i++; ParseHexPrefix(line, ref i, out _); }
            if (i >= line.Length || line[i] != '#') continue;
            string[] f = line.Substring(i + 1).Split('#');
            string name = f[0].Trim();
            if (name.Length == 0) continue;
            string comment = f.Length > 1 ? Unescape(string.Join("#", f.Skip(1))) : "";
            if (bank >= 0 && addr >= 0x8000)
            {
                int off = bank * 0x4000 + (addr & 0x3FFF);
                if (_nes.IsLoaded && off >= _nes.Cart!.Prg.Length) continue;
                AddPrg(off, addr, name, comment);
            }
            else AddRam(addr, name, comment);
            n++;
        }
        return n;
    }

    /// <summary>
    /// Mesen label file: "Type:Address[-End]:Name[:Comment]". R/S/W/G = CPU address (RAM, save RAM, work RAM, registers),
    /// P = PRG ROM offset. Unknown types are skipped.
    /// </summary>
    public int LoadMlb(string text, bool user)
    {
        int n = 0;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Length < 4 || line[0] == '#' || line[0] == ';' || line[1] != ':') continue;
            char type = char.ToUpperInvariant(line[0]);
            string[] f = line.Substring(2).Split(':', 3);
            if (f.Length < 2) continue;
            string a = f[0].Split('-')[0];
            if (!int.TryParse(a, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int addr)) continue;
            string name = f[1].Trim(), comment = "";
            if (f.Length > 2) comment = Unescape(f[2]);
            // name may itself have been followed by a comment when only 3 fields exist: "name:comment" handled above
            if (name.Length == 0) continue;
            if (type == 'P')
            {
                if (_nes.IsLoaded && addr >= _nes.Cart!.Prg.Length) continue;
                AddPrg(addr, GuessCpuAddr(addr), name, comment, user);
            }
            else if (type is 'R' or 'G') AddRam(addr, name, comment, user);
            else if (type is 'S' or 'W') AddRam(0x6000 + addr, name, comment, user);
            else continue;
            n++;
        }
        return n;
    }

    /// <summary>CPU address for a PRG offset: where it is mapped right now if possible, else $8000 + (offset &amp; $7FFF).</summary>
    int GuessCpuAddr(int offset)
    {
        if (_nes.IsLoaded)
        {
            var m = _nes.Mapper;
            for (int a = 0x8000; a < 0x10000; a += 0x2000)
            {
                int o = m.CpuToPrgOffset((ushort)a);
                if (o >= 0 && offset >= o && offset < o + 0x2000) return a + offset - o;
            }
        }
        return 0x8000 | (offset & 0x7FFF);
    }

    /// <summary>Writes the user's labels (Mesen .mlb syntax) to <paramref name="path"/> (default <see cref="UserFile"/>).</summary>
    public void SaveUser(string? path = null)
    {
        path ??= UserFile;
        if (path == null) return;
        var sb = new StringBuilder();
        foreach (var s in _prg.Values.Where(x => x.IsUser).OrderBy(x => x.PrgOffset))
            sb.Append("P:").Append(s.PrgOffset.ToString("X", CultureInfo.InvariantCulture)).Append(':').Append(s.Name).Append(':').AppendLine(s.Comment.Replace("\n", "\\n"));
        foreach (var s in _ram.Values.Where(x => x.IsUser).OrderBy(x => x.Address))
            sb.Append("R:").Append(s.Address.ToString("X4", CultureInfo.InvariantCulture)).Append(':').Append(s.Name).Append(':').AppendLine(s.Comment.Replace("\n", "\\n"));
        if (sb.Length == 0) { if (File.Exists(path)) File.Delete(path); return; }
        File.WriteAllText(path, sb.ToString());
    }

    // ------------------------------------------------------------------ ca65 / ld65 .dbg

    sealed class DbgSeg { public int Start, Size, OOffs = -1; public string Type = ""; }

    static Dictionary<string, string> DbgFields(string rest)
    {
        var d = new Dictionary<string, string>();
        int i = 0;
        while (i < rest.Length)
        {
            int eq = rest.IndexOf('=', i);
            if (eq < 0) break;
            string key = rest.Substring(i, eq - i).Trim();
            int j = eq + 1;
            string val;
            if (j < rest.Length && rest[j] == '"')
            {
                int e = rest.IndexOf('"', j + 1);
                if (e < 0) e = rest.Length;
                val = rest.Substring(j + 1, e - j - 1);
                j = e + 1;
                while (j < rest.Length && rest[j] != ',') j++;
            }
            else
            {
                int e = rest.IndexOf(',', j);
                if (e < 0) e = rest.Length;
                val = rest.Substring(j, e - j).Trim();
                j = e;
            }
            d[key] = val;
            i = j + 1;
        }
        return d;
    }

    static int DbgInt(Dictionary<string, string> f, string key, int def = -1)
    {
        if (!f.TryGetValue(key, out var v)) return def;
        if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(v.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int h) ? h : def;
        return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int d) ? d : def;
    }

    /// <summary>
    /// ca65/ld65 debug info (-g / --dbgfile). Imports label symbols (type=lab) with their ROM offset, constants in the
    /// $0200-$7FFF range (type=equ) and line info (line/span/seg/file) for source line lookup. An iNES header of
    /// 16 bytes is assumed when mapping the output file offset (ooffs) to the PRG image.
    /// </summary>
    public int LoadDbg(string text)
    {
        var segs = new Dictionary<int, DbgSeg>();
        var files = new Dictionary<int, string>();
        var spans = new Dictionary<int, (int seg, int start, int size)>();
        var lines = new List<(int file, int line, int[] spans)>();
        var syms = new List<Dictionary<string, string>>();
        foreach (var raw in text.Split('\n'))
        {
            string l = raw.TrimEnd('\r');
            int sp = l.IndexOfAny(new[] { ' ', '	' });
            if (sp < 0) continue;
            string kind = l.Substring(0, sp);
            if (kind is not ("seg" or "sym" or "span" or "line" or "file")) continue;
            var f = DbgFields(l.Substring(sp + 1));
            int id = DbgInt(f, "id");
            switch (kind)
            {
                case "seg":
                    segs[id] = new DbgSeg { Start = DbgInt(f, "start", 0), Size = DbgInt(f, "size", 0), OOffs = DbgInt(f, "ooffs"), Type = f.GetValueOrDefault("type", "") };
                    break;
                case "file": files[id] = f.GetValueOrDefault("name", ""); break;
                case "span": spans[id] = (DbgInt(f, "seg"), DbgInt(f, "start", 0), DbgInt(f, "size", 0)); break;
                case "line":
                {
                    var sl = new List<int>();
                    if (f.TryGetValue("span", out var sv))
                        foreach (var part in sv.Split('+')) if (int.TryParse(part, out int si)) sl.Add(si);
                    lines.Add((DbgInt(f, "file"), DbgInt(f, "line", 0), sl.ToArray()));
                    break;
                }
                case "sym": syms.Add(f); break;
            }
        }

        int n = 0;
        int PrgOff(DbgSeg s, int val) => s.OOffs >= 16 && s.Type == "ro" ? s.OOffs - 16 + (val - s.Start) : -1;
        foreach (var f in syms)
        {
            string name = f.GetValueOrDefault("name", "");
            if (name.Length == 0) continue;
            string type = f.GetValueOrDefault("type", "lab");
            int val = DbgInt(f, "val");
            if (val < 0 || val > 0xFFFF) continue;
            int segId = DbgInt(f, "seg");
            if (type == "lab")
            {
                if (segId >= 0 && segs.TryGetValue(segId, out var seg))
                {
                    int off = PrgOff(seg, val);
                    if (off >= 0) { AddPrg(off, val, name); n++; }
                    else if (val < 0x8000) { AddRam(val, name); n++; }
                }
                else if (val < 0x8000) { AddRam(val, name); n++; }
            }
            else if (type == "equ" && val >= 0x200 && val < 0x8000) { AddRam(val, name); n++; }
        }

        foreach (var (file, line, spanIds) in lines)
        {
            foreach (var si in spanIds)
            {
                if (!spans.TryGetValue(si, out var span) || !segs.TryGetValue(span.seg, out var seg)) continue;
                int off = PrgOff(seg, seg.Start + span.start);
                if (off < 0) continue;
                _lines.TryAdd(off, (files.GetValueOrDefault(file, "?"), line));
            }
        }
        Touch();
        return n;
    }
}
