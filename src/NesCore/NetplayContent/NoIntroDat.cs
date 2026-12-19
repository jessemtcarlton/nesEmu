using System.Globalization;
using System.Xml;
using NesCore.Systems;

namespace NesCore.NetplayContent;

/// <summary>
/// Game names from No-Intro DAT files (Logiqx XML) in a folder the user chose: the netplay host names its game with them and a
/// joiner without the game is told its exact name. Only the DATs for the systems BeamRacer runs are read (the NES's headerless
/// one, Famicom Disk System, Game Boy, Game Boy Color), once each, on first use. The files are read, never written.
/// </summary>
public sealed class NoIntroDat
{
    /// <summary>DAT files larger than this are skipped (the NES DAT is ~1 MB).</summary>
    const long MaxDatBytes = 64 << 20;
    const int MaxFiles = 400, MaxEntries = 400_000;

    readonly string _folder;
    readonly object _lk = new();
    readonly Dictionary<ConsoleSystem, Dictionary<uint, List<(long Size, string Sha, string Name)>>> _bySystem = new();

    NoIntroDat(string folder) { _folder = folder; }

    /// <summary>The DATs of <paramref name="folder"/> (nothing is read yet), or null when the folder is not set or does not exist.</summary>
    public static NoIntroDat? Open(string? folder) => string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder) ? null : new NoIntroDat(folder);

    /// <summary>The No-Intro name of the game with this content (headerless for the NES), or null.</summary>
    public string? Find(ConsoleSystem system, uint crc32, long size, ReadOnlySpan<byte> sha256)
    {
        var map = Load(system == ConsoleSystem.GameBoyColor || system == ConsoleSystem.GameBoy ? ConsoleSystem.GameBoy : system);
        if (!map.TryGetValue(crc32, out var list)) return null;
        string sha = Convert.ToHexStringLower(sha256);
        foreach (var e in list) if (e.Size == size && (e.Sha.Length == 0 || e.Sha == sha)) return e.Name;
        return null;
    }

    Dictionary<uint, List<(long Size, string Sha, string Name)>> Load(ConsoleSystem system)
    {
        lock (_lk)
        {
            if (_bySystem.TryGetValue(system, out var have)) return have;
            var map = new Dictionary<uint, List<(long Size, string Sha, string Name)>>();
            _bySystem[system] = map;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(_folder, "*.dat", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 2, IgnoreInaccessible = true }).Take(MaxFiles).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return map; }
            int count = 0;
            foreach (var f in files.OrderBy(f => f, StringComparer.Ordinal))
            {
                try
                {
                    if (new FileInfo(f).Length > MaxDatBytes) continue;
                    count += Parse(f, system, map, MaxEntries - count);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or XmlException) { } // not a usable DAT: skip it
                if (count >= MaxEntries) break;
            }
            return map;
        }
    }

    /// <summary>Which system a DAT's header name is for (null = another system, or the headered NES DAT, whose CRCs include the header).</summary>
    static ConsoleSystem? SystemOfDat(string name)
    {
        if (name.Contains("Nintendo Entertainment System", StringComparison.OrdinalIgnoreCase))
            return name.Contains("Headered", StringComparison.OrdinalIgnoreCase) ? null : ConsoleSystem.Nes;
        if (name.Contains("Family Computer Disk System", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Nes;
        if (name.Contains("Game Boy Advance", StringComparison.OrdinalIgnoreCase)) return null;
        if (name.Contains("Game Boy", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.GameBoy;
        return null;
    }

    static int Parse(string path, ConsoleSystem want, Dictionary<uint, List<(long Size, string Sha, string Name)>> map, int budget)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true, IgnoreWhitespace = true, MaxCharactersFromEntities = 0 };
        using var r = XmlReader.Create(path, settings);
        string game = "";
        bool headerChecked = false;
        int added = 0;
        while (r.Read() && added < budget)
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            if (!headerChecked && r.Name == "name" && r.Depth == 2)
            {
                headerChecked = true;
                if (SystemOfDat(r.ReadElementContentAsString()) != want) return added;
                continue;
            }
            if (r.Name is "game" or "machine") { game = r.GetAttribute("name") ?? ""; if (!headerChecked) return added; continue; }
            if (r.Name != "rom" || game.Length == 0) continue;
            if (!uint.TryParse(r.GetAttribute("crc"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint crc)) continue;
            if (!long.TryParse(r.GetAttribute("size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long size)) continue;
            string sha = (r.GetAttribute("sha256") ?? "").ToLowerInvariant();
            if (!map.TryGetValue(crc, out var list)) map[crc] = list = new List<(long Size, string Sha, string Name)>(1);
            list.Add((size, sha, game));
            added++;
        }
        return added;
    }
}
