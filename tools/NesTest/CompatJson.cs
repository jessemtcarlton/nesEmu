using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using MdCore;

/// <summary>
/// The documentation site's compatibility data (docs/site/data/compat/&lt;set&gt;.json): one file per game set, the status of every
/// title from the last sweep. Written by the sweep runners (`compat --json &lt;dir&gt;`, `snessweep --json &lt;file&gt;`,
/// `gbatest --part library --json &lt;file&gt;`) and by `docsite import` from older sweep outputs; read by `docsite`.
/// Site statuses: ok, flagged (the automatic check saw something worth a look: a blank or frozen picture at the end, clipped
/// audio; often a game waiting on a black screen), fails (did not load, crashed, hung, never showed a picture), unsupported
/// (needs a mapper, chip or cartridge type that is not emulated; the app says so), utility (a computer's BASIC extension, freezer
/// or other utility that took over and came up at its READY.: not a game, counted apart from ok).
/// </summary>
static class CompatJson
{
    internal sealed record Entry(string Title, string Check, string Reason, JsonObject? Layers = null);

    internal static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Site status of a runner's own result word.</summary>
    public static string Map(string check) => check.ToLowerInvariant() switch
    {
        "ok" or "boots" => "ok",
        "utility" => "utility",
        "unsupported" => "unsupported",
        "firmware" => "firmware",
        "blank-end" or "frozen" or "audio-nan" or "audio-clip" or "boots (blank at the end)" or "static" or "basic-ready" or "loading" or "no-start" or "memo-pad"
            or "cutout" or "hidden-layer" or "layer-missing" => "flagged",
        _ => "fails",
    };

    /// <summary>Set id and display name for a compat runner's system name.</summary>
    public static (string Id, string Name) SetOf(string system) => system switch
    {
        "NES" => ("nes", "NES / Famicom"),
        "FDS" => ("fds", "Famicom Disk System"),
        "GB" => ("gb", "Game Boy"),
        "GBC" => ("gbc", "Game Boy Color"),
        "SG" => ("sg1000", "SG-1000"),
        "SMS" => ("sms", "Master System / Mark III"),
        "GG" => ("gg", "Game Gear"),
        "MD" => ("md", "Mega Drive / Genesis"),
        "32X" => ("32x", "32X"),
        "SNES" => ("snes", "Super NES / Super Famicom"),
        "GBA" => ("gba", "Game Boy Advance"),
        "2600" => ("a2600", "Atari 2600"),
        "5200" => ("a5200", "Atari 5200"),
        "7800" => ("a7800", "Atari 7800"),
        "Lynx" => ("lynx", "Atari Lynx"),
        "Jaguar" => ("jaguar", "Atari Jaguar"),
        "A8" => ("atari8bit", "Atari 400/800/XL/XE"),
        "PCE" => ("pce", "PC Engine / TurboGrafx-16"),
        "SGX" => ("sgx", "SuperGrafx"),
        "VB" => ("vb", "Virtual Boy"),
        "PCECD" => ("pcecd", "PC Engine CD-ROM² / TurboGrafx-CD (built-in System Card)"),
        "SCD" => ("segacd", "Sega CD / Mega-CD (built-in BIOS)"),
        "C64" => ("c64", "Commodore 64 (cartridges)"),
        "VIC20" => ("vic20", "Commodore VIC-20"),
        _ => (system.ToLowerInvariant(), system),
    };

    public static void Write(string path, string set, string name, string tool, string source, string? sample, IEnumerable<Entry> games, string? date = null)
    {
        var list = games.OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase).ToList();
        var arr = new JsonArray();
        foreach (var g in list)
        {
            var o = new JsonObject { ["title"] = g.Title, ["status"] = Map(g.Check), ["check"] = g.Check };
            if (g.Reason.Length > 0) o["reason"] = g.Reason;
            if (g.Layers != null) o["layers"] = g.Layers;
            arr.Add(o);
        }
        var doc = new JsonObject
        {
            ["set"] = set,
            ["name"] = name,
            ["date"] = date ?? DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["tool"] = tool,
            ["source"] = source,
            ["games"] = arr,
        };
        if (sample != null) doc["sample"] = sample;
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir != null) Directory.CreateDirectory(dir);
        File.WriteAllText(path, doc.ToJsonString(Options) + "\n");
        Console.WriteLine($"compat data: {path} ({list.Count} titles)");
    }

    /// <summary>`compat --json &lt;dir&gt;`: one file per system found in the run. A file that holds more than twice the titles the run
    /// found is not replaced unless <paramref name="replace"/> is set: a partial run must not erase a whole set. Returns false when
    /// a file was refused.</summary>
    public static bool WriteSystems(string dir, IEnumerable<CompatTest.Result> results, string tool, bool replace = false)
    {
        bool allWritten = true;
        foreach (var sys in results.GroupBy(r => r.System))
        {
            var (id, name) = SetOf(sys.Key);
            string setTool = tool;
            if (sys.Key == "SCD")
            {
                // a Sega CD sweep with the user's BIOS files is its own set: segacd-bios beside the built-in BIOS's segacd
                if (McdBiosFile.Mode == McdBiosMode.Original)
                {
                    id = "segacd-bios";
                    name = "Sega CD / Mega-CD (the user's BIOS files: bios_CD_U/E/J.bin)";
                    setTool = tool + ", --mcdbios (the user's BIOS files)";
                }
                else setTool = tool + ", built-in BIOS";
            }
            string file = Path.Combine(dir, id + ".json");
            var games = sys.Select(r => new Entry(Path.GetFileNameWithoutExtension(r.Rom), r.Status, r.Detail, r.Layers?.ToJson())).ToList();
            int held = TitlesHeld(file);
            if (!replace && held > 0 && games.Count * 2 < held)
            {
                Console.WriteLine($"compat data: {file} not written: this run found {games.Count} titles and the file holds {held}; pass --replace to replace it");
                allWritten = false;
                continue;
            }
            // the Commodore sweeps name the firmware they judged: the built-in, or the original ROMs when NES_CBM_ROMS is set
            string source = sys.Key is "C64" or "VIC20"
                ? "NesTest compat --json, " + (Environment.GetEnvironmentVariable("NES_CBM_ROMS") is { Length: > 0 } ? "the original ROMs" : "built-in firmware")
                : sys.Key == "FDS" ? "NesTest compat --json, FDS BIOS setting " + NesCore.FdsBios.Choice + ": " + (NesCore.FdsBios.IsBuiltIn(NesCore.FdsBios.Find(sys.First().Rom)) ? "the built-in BIOS" : "the user's disksys.rom")
                : "NesTest compat --json";
            Write(file, id, name, setTool, source, null, games);
        }
        return allWritten;
    }

    /// <summary>The number of titles a compat file holds (0 when there is no such file or it does not read).</summary>
    static int TitlesHeld(string file)
    {
        try { return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject obj && obj["games"] is JsonArray games ? games.Count : 0; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>
    /// docsite import &lt;file&gt; --set &lt;id&gt; --name &lt;text&gt; [--format csv|snessweep|tsv] [--system SYS] [--date yyyy-mm-dd]
    /// [--source text] [--tool text] [--sample text] [--out dir]: turns an older sweep output into compat data.
    /// csv = `compat --csv`; snessweep = the console output of `snessweep`; tsv = lines of "check TAB title [TAB reason]".
    /// </summary>
    public static int Import(string[] a, string root)
    {
        if (a.Length < 3) { Console.WriteLine("usage: docsite import <file> --set <id> --name <text> [--format csv|snessweep|tsv] [--system SYS] [--date d] [--source t] [--tool t] [--sample t] [--out dir]"); return 2; }
        string file = a[2], format = "csv", source = Path.GetFileName(a[2]), tool = "NesTest compat";
        string? set = null, name = null, system = null, date = null, sample = null, outDir = null;
        for (int i = 3; i < a.Length - 1; i++)
        {
            switch (a[i])
            {
                case "--set": set = a[++i]; break;
                case "--name": name = a[++i]; break;
                case "--format": format = a[++i]; break;
                case "--system": system = a[++i]; break;
                case "--date": date = a[++i]; break;
                case "--source": source = a[++i]; break;
                case "--tool": tool = a[++i]; break;
                case "--sample": sample = a[++i]; break;
                case "--out": outDir = a[++i]; break;
                default: break;
            }
        }
        if (set == null) { Console.WriteLine("docsite import: --set is required"); return 2; }
        var lines = File.ReadAllLines(file);
        var games = format switch
        {
            "csv" => FromCsv(lines, system),
            "snessweep" => FromSnesSweep(lines),
            "tsv" => FromTsv(lines),
            _ => throw new ArgumentException("unknown --format " + format),
        };
        date ??= File.GetLastWriteTime(file).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string path = Path.Combine(outDir ?? Path.Combine(root, "docs", "site", "data", "compat"), set + ".json");
        Write(path, set, name ?? SetOf(system ?? set.ToUpperInvariant()).Name, tool, source, sample, games, date);
        return 0;
    }

    static List<Entry> FromCsv(string[] lines, string? system)
    {
        var list = new List<Entry>();
        if (lines.Length == 0) return list;
        var head = SplitCsv(lines[0]);
        int iRom = head.IndexOf("rom"), iSys = head.IndexOf("system"), iStatus = head.IndexOf("status"), iDetail = head.IndexOf("detail");
        if (iRom < 0 || iStatus < 0) throw new InvalidDataException("not a compat CSV (needs rom and status columns)");
        foreach (var line in lines.Skip(1))
        {
            if (line.Length == 0) continue;
            var f = SplitCsv(line);
            if (f.Count <= Math.Max(iRom, iStatus)) continue;
            if (system != null && iSys >= 0 && f[iSys] != system) continue;
            list.Add(new Entry(Path.GetFileNameWithoutExtension(f[iRom]), f[iStatus], iDetail >= 0 && iDetail < f.Count ? f[iDetail] : ""));
        }
        return list;
    }

    /// <summary>`snessweep` prints "category: N" and then the titles of that category indented, each followed by two spaces and a detail.</summary>
    static List<Entry> FromSnesSweep(string[] lines)
    {
        var list = new List<Entry>();
        string? cat = null;
        foreach (var raw in lines)
        {
            if (raw.Length == 0) continue;
            if (!raw.StartsWith(' '))
            {
                int colon = raw.LastIndexOf(':');
                cat = colon > 0 && int.TryParse(raw.AsSpan(colon + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? raw[..colon] : null;
                continue;
            }
            if (cat == null) continue;
            string t = raw.Trim();
            int gap = t.IndexOf("  ", StringComparison.Ordinal);
            list.Add(gap < 0 ? new Entry(t, cat, "") : new Entry(t[..gap], cat, t[(gap + 2)..].Trim()));
        }
        return list;
    }

    static List<Entry> FromTsv(string[] lines)
    {
        var list = new List<Entry>();
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            if (f.Length >= 2 && f[1].Length > 0) list.Add(new Entry(f[1].Trim(), f[0].Trim(), f.Length > 2 ? f[2].Trim() : ""));
        }
        return list;
    }

    static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }
}
