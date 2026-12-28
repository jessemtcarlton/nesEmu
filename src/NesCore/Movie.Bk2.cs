using System.IO.Compression;
using System.Text;
using NesCore.Systems;

namespace NesCore;

// BizHawk .bk2 movies (NES, NesHawk): a zip with Header.txt ("Key Value" lines), Input Log.txt ("[Input]", a "LogKey:" line naming
// the buttons of every column group, one "|..|UDLRSsBA|UDLRSsBA|" row per frame, "[/Input]"), SyncSettings.json, Comments.txt.
// Mnemonics: console group Reset = 'r', Power = 'P'; pads U D L R S(tart) s(elect) B A, '.' = released. The importer goes by
// the LogKey (any column order / extra columns), so QuickNES and older BizHawk logs load as well.
public sealed partial class Movie
{
    public const string Bk2Extension = ".bk2";
    static readonly string[] Bk2PadButtons = { "Up", "Down", "Left", "Right", "Start", "Select", "B", "A" };
    static readonly byte[] Bk2PadBits = { Controller.Up, Controller.Down, Controller.Left, Controller.Right, Controller.Start, Controller.Select, Controller.B, Controller.A };
    const string Bk2PadMnemonics = "UDLRSsBA";

    /// <summary>Reads a .bk2 file; see <see cref="FromBk2(byte[], List{string}?, IConsoleCore?)"/>.</summary>
    public static Movie FromBk2(string path, List<string>? warnings = null, IConsoleCore? core = null) => FromBk2(File.ReadAllBytes(path), warnings, core);

    /// <summary>Reads a BizHawk movie. A NES movie needs no <paramref name="core"/>; one of another system (<see cref="Bk2Platform"/>)
    /// is read into the frames of <paramref name="core"/>'s layout, which must be that system (else <see cref="InvalidDataException"/>).
    /// <paramref name="warnings"/> gets what the movie has that BeamRacer does not carry.</summary>
    public static Movie FromBk2(byte[] zipData, List<string>? warnings = null, IConsoleCore? core = null)
    {
        using var zip = new ZipArchive(new MemoryStream(zipData), ZipArchiveMode.Read);
        string? Text(string name)
        {
            var e = zip.Entries.FirstOrDefault(x => string.Equals(x.FullName, name, StringComparison.OrdinalIgnoreCase));
            return e == null ? null : ZipLimits.ReadText(e);
        }
        var input = Text("Input Log.txt") ?? throw new InvalidDataException("Not a BizHawk movie (no \"Input Log.txt\" in the zip)");
        var header = Text("Header.txt") ?? "";
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in header.Split('\n'))
        {
            var line = raw.Trim();
            int sp = line.IndexOf(' ');
            if (sp > 0) fields.TryAdd(line[..sp].ToLowerInvariant(), line[(sp + 1)..].Trim());
        }
        string platform = fields.TryGetValue("platform", out var pf) ? pf : "NES";
        if (!platform.Equals("NES", StringComparison.OrdinalIgnoreCase)) return FromBk2Other(platform, fields, input, Text("Comments.txt"), warnings, core);
        if (core != null && core is not Nes) throw new InvalidDataException("This BizHawk movie is for the NES, not the " + core.SystemName());
        var m = new Movie();
        var ignored = new HashSet<string>();
        bool pal = false;
        foreach (var raw in header.Split('\n'))
        {
            var line = raw.Trim();
            int sp = line.IndexOf(' ');
            if (sp <= 0) continue;
            string key = line[..sp].ToLowerInvariant(), val = line[(sp + 1)..].Trim();
            switch (key)
            {
                case "rerecordcount": if (uint.TryParse(val, out var rr)) m.Rerecords = rr; break;
                case "author": m.Author = val; break;
                case "pal": pal = val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                case "startsfromsavestate": if (val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("BizHawk movies that start from a save state cannot be imported (the state format is BizHawk's)"); break;
                case "startsfromsaveram": if (val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase)) ignored.Add("starting SaveRAM (movie starts from a clean power on)"); break;
            }
        }
        var comments = Text("Comments.txt");
        if (!string.IsNullOrWhiteSpace(comments)) m.Description = comments.Trim();

        // column map from the LogKey: per group, per character: (pad, bit) or a console flag
        List<List<string>>? groups = null;
        int maxPad = 1;
        bool any = false;
        foreach (var raw in input.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("LogKey:", StringComparison.Ordinal))
            {
                groups = new List<List<string>>();
                foreach (var g in line[7..].Split('#'))
                {
                    var names = g.Split('|').Where(x => x.Length > 0).ToList();
                    if (names.Count > 0) groups.Add(names);
                }
                foreach (var name in groups.SelectMany(x => x))
                    if (name.Length > 3 && name[0] == 'P' && char.IsDigit(name[1]) && name[2] == ' ') maxPad = Math.Max(maxPad, name[1] - '0');
                continue;
            }
            if (line.Length == 0 || line[0] != '|') continue;
            groups ??= DefaultBk2Groups(2);
            var cols = line.Split('|');
            var p = new PortInput();
            for (int gi = 0; gi < groups.Count && gi + 1 < cols.Length; gi++)
            {
                var g = groups[gi]; var c = cols[gi + 1];
                for (int k = 0; k < g.Count && k < c.Length; k++)
                {
                    if (c[k] == '.' || c[k] == ' ') continue;
                    var name = g[k];
                    if (name == "Reset") p.Flags |= PortInput.FlagReset;
                    else if (name == "Power") p.Flags |= PortInput.FlagPower;
                    else if (name.Length > 3 && name[0] == 'P' && char.IsDigit(name[1]) && name[2] == ' ' && name[1] is >= '1' and <= '4'
                             && Array.IndexOf(Bk2PadButtons, name[3..]) is int bi and >= 0)
                        p[name[1] - '1'] |= Bk2PadBits[bi];
                    else ignored.Add("input \"" + name + "\"");
                }
            }
            m.Frames.Add(p);
            any = true;
        }
        if (!any) throw new InvalidDataException("No input frames found in the BizHawk movie");
        m.Region = pal ? Region.Pal : Region.Ntsc;
        m.InputConfig = new InputConfig { FourScore = maxPad > 2 };
        if (warnings != null) foreach (var w in ignored) warnings.Add("Ignored: " + w);
        return m;
    }

    static List<List<string>> DefaultBk2Groups(int pads)
    {
        var g = new List<List<string>> { new() { "Reset", "Power" } };
        for (int p = 1; p <= pads; p++) g.Add(Bk2PadButtons.Select(b => "P" + p + " " + b).ToList());
        return g;
    }

    /// <summary>Parses one Input Log row in the default NesHawk layout ("|rP|UDLRSsBA|UDLRSsBA|..."); false for other lines.</summary>
    public static bool TryParseBk2Row(string line, out PortInput p)
    {
        p = default;
        line = line.Trim();
        if (line.Length < 2 || line[0] != '|') return false;
        var cols = line.Split('|');
        if (cols.Length < 3) return false;
        var c = cols[1];
        for (int k = 0; k < c.Length && k < 2; k++)
            if (c[k] != '.' && c[k] != ' ') p.Flags |= k == 0 ? PortInput.FlagReset : PortInput.FlagPower;
        for (int i = 0; i < 4 && i + 2 < cols.Length; i++)
        {
            var s = cols[i + 2];
            for (int k = 0; k < 8 && k < s.Length; k++) if (s[k] != '.' && s[k] != ' ') p[i] |= Bk2PadBits[k];
        }
        return true;
    }

    /// <summary>One Input Log row ("|rP|UDLRSsBA|UDLRSsBA|" layout, '.' = released).</summary>
    public static string Bk2Row(in PortInput f, int pads)
    {
        var sb = new StringBuilder(8 + pads * 9);
        sb.Append('|').Append(f.Has(PortInput.FlagReset) ? 'r' : '.').Append(f.Has(PortInput.FlagPower) ? 'P' : '.').Append('|');
        for (int i = 0; i < pads; i++)
        {
            for (int k = 0; k < 8; k++) sb.Append((f[i] & Bk2PadBits[k]) != 0 ? Bk2PadMnemonics[k] : '.');
            sb.Append('|');
        }
        return sb.ToString();
    }

    /// <summary>Exports a NesHawk .bk2 (pads 1-2, or 1-4 with Four Score). <paramref name="sha1"/>: of the ROM without its header (BizHawk's game hash), optional.</summary>
    public byte[] ToBk2(string gameName = "", string? sha1 = null)
    {
        int pads = InputConfig.FourScore ? 4 : 2;
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Put(string name, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(text);
            }
            var h = new StringBuilder();
            h.Append("MovieVersion BizHawk v2.0.0\n");
            h.Append("Author ").Append(Author.Replace('\n', ' ')).Append('\n');
            h.Append("emuVersion Version 2.9.1\nOriginalEmuVersion Version 2.9.1\n");
            h.Append("Platform NES\n");
            h.Append("GameName ").Append(gameName.Replace('\n', ' ')).Append('\n');
            if (!string.IsNullOrEmpty(sha1)) h.Append("SHA1 ").Append(sha1.ToUpperInvariant()).Append('\n');
            h.Append("Core NesHawk\n");
            if (Region == Region.Pal) h.Append("PAL 1\n");
            h.Append("rerecordCount ").Append(Rerecords).Append('\n');
            Put("Header.txt", h.ToString());
            string left = InputConfig.FourScore ? "FourScore" : "ControllerNES", right = InputConfig.FourScore ? "FourScore2" : "ControllerNES";
            Put("SyncSettings.json",
                "{\"o\":{\"$type\":\"BizHawk.Emulation.Cores.Nintendo.NES.NES+NESSyncSettings, BizHawk.Emulation.Cores\"," +
                "\"Controls\":{\"Famicom\":false,\"NesLeftPort\":\"" + left + "\",\"NesRightPort\":\"" + right + "\",\"FamicomExpPort\":\"UnpluggedFam\"}," +
                "\"RegionOverride\":0,\"BoardProperties\":{}}}"); // 0 = from the game database
            Put("Comments.txt", Description);
            Put("Subtitles.txt", "");
            var sb = new StringBuilder(Frames.Count * (8 + pads * 9) + 256);
            sb.Append("[Input]\nLogKey:");
            foreach (var g in DefaultBk2Groups(pads)) { sb.Append('#'); foreach (var n in g) sb.Append(n).Append('|'); }
            sb.Append('\n');
            foreach (var f in Frames) sb.Append(Bk2Row(f, pads)).Append('\n');
            sb.Append("[/Input]\n");
            Put("Input Log.txt", sb.ToString());
        }
        return ms.ToArray();
    }
}
