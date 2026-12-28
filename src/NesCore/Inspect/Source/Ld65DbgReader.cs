using System.Globalization;

namespace NesCore.Inspect.Source;

/// <summary>
/// The ca65 / ld65 debug file (<c>ld65 --dbgfile</c>, text): files, segments, spans, lines and symbols, as the cc65 documentation's
/// "debug info" chapter describes the records ("file", "seg", "span", "line", "sym", each a list of key=value pairs). A line's
/// spans give its bytes; a span's segment gives the run address and, for a segment written to the output file, the file offset,
/// from which the ROM offset follows (the NES's 16-byte iNES header taken off), so lines and labels in switched banks stay apart.
/// </summary>
public static class Ld65DbgReader
{
    sealed class Seg { public long Start, Size, OOffs = -1; public string Type = ""; }

    /// <summary>Reads <paramref name="text"/> into <paramref name="map"/>. <paramref name="headerSize"/> is the size of the header in
    /// front of the ROM in the output file (16 for an iNES file, 0 for a plain image). Source paths are made absolute against
    /// <paramref name="baseDir"/> when the file is there.</summary>
    public static void Read(string text, SourceMap map, int headerSize = 16, string? baseDir = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(map);
        var segs = new Dictionary<long, Seg>();
        var files = new Dictionary<long, string>();
        var spans = new Dictionary<long, (long Seg, long Start, long Size)>();
        var lines = new List<(long File, int Line, long[] Spans)>();
        var syms = new List<Dictionary<string, string>>();
        foreach (var raw in text.Split('\n'))
        {
            string l = raw.TrimEnd('\r');
            int sp = l.IndexOfAny([' ', '\t']);
            if (sp < 0) continue;
            string kind = l[..sp];
            if (kind is not ("seg" or "sym" or "span" or "line" or "file")) continue;
            var f = Fields(l[(sp + 1)..]);
            long id = Int(f, "id");
            switch (kind)
            {
                case "seg":
                    segs[id] = new Seg { Start = Int(f, "start", 0), Size = Int(f, "size", 0), OOffs = Int(f, "ooffs"), Type = f.GetValueOrDefault("type", "") };
                    break;
                case "file": files[id] = Resolve(f.GetValueOrDefault("name", ""), baseDir); break;
                case "span": spans[id] = (Int(f, "seg"), Int(f, "start", 0), Int(f, "size", 0)); break;
                case "line":
                {
                    var ids = new List<long>();
                    if (f.TryGetValue("span", out var sv))
                        foreach (var part in sv.Split('+'))
                            if (long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out long si)) ids.Add(si);
                    // type=1 lines are macro expansions and type=2 lines come from C (cc65's csym), both still real source places
                    lines.Add((Int(f, "file"), (int)Math.Clamp(Int(f, "line", 0), 0, int.MaxValue), [.. ids]));
                    break;
                }
                case "sym": syms.Add(f); break;
            }
        }

        long Rom(Seg s, long address) => s.OOffs >= headerSize && s.Type == "ro" ? s.OOffs - headerSize + (address - s.Start) : -1;

        foreach (var (file, line, spanIds) in lines)
        {
            if (!files.TryGetValue(file, out var name) || line <= 0) continue;
            foreach (var si in spanIds)
            {
                if (!spans.TryGetValue(si, out var span) || !segs.TryGetValue(span.Seg, out var seg)) continue;
                long address = seg.Start + span.Start;
                map.AddLine(name, line, address, span.Size, Rom(seg, address));
            }
        }
        foreach (var f in syms)
        {
            string name = f.GetValueOrDefault("name", "");
            if (name.Length == 0) continue;
            long val = Int(f, "val");
            if (val < 0) continue;
            string type = f.GetValueOrDefault("type", "lab");
            long size = Int(f, "size", 0);
            long rom = -1;
            if (Int(f, "seg") is long segId and >= 0 && segs.TryGetValue(segId, out var seg)) rom = Rom(seg, val);
            map.AddSymbol(name, val, size, rom, type == "lab" ? SourceSymbolKind.Label : SourceSymbolKind.Constant);
        }
    }

    static string Resolve(string name, string? baseDir)
    {
        if (name.Length == 0 || baseDir == null || Path.IsPathRooted(name)) return name;
        try
        {
            string full = Path.GetFullPath(Path.Combine(baseDir, name));
            return File.Exists(full) ? full : name;
        }
        catch (ArgumentException) { return name; } // a name with characters no path can have: keep it as written
    }

    /// <summary>The key=value list of one record (values may be quoted).</summary>
    internal static Dictionary<string, string> Fields(string rest)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        int i = 0;
        while (i < rest.Length)
        {
            int eq = rest.IndexOf('=', i);
            if (eq < 0) break;
            string key = rest[i..eq].Trim();
            int j = eq + 1;
            string val;
            if (j < rest.Length && rest[j] == '"')
            {
                int e = rest.IndexOf('"', j + 1);
                if (e < 0) e = rest.Length;
                val = rest[(j + 1)..e];
                j = Math.Min(rest.Length, e + 1);
                while (j < rest.Length && rest[j] != ',') j++;
            }
            else
            {
                int e = rest.IndexOf(',', j);
                if (e < 0) e = rest.Length;
                val = rest[j..e].Trim();
                j = e;
            }
            d[key] = val;
            i = j + 1;
        }
        return d;
    }

    static long Int(Dictionary<string, string> f, string key, long def = -1)
    {
        if (!f.TryGetValue(key, out var v)) return def;
        if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(v.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long h) ? h : def;
        return long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out long d) ? d : def;
    }
}
