using System.IO.Compression;
using NesCore.Systems;

namespace NesCore.NetplayContent;

/// <summary>
/// Finds the host's game among a joiner's files by content (<see cref="GameContent"/>): a different header, no header, or a zip
/// around it do not matter. Files are ruled out cheaply first (system by extension, size, an index CRC) and only the rest are read,
/// within limits on the number of files and bytes read. When several match, the pick is deterministic: the host's exact file
/// first, then unzipped before zipped, recent before library, then the ordinal order of the path.
/// </summary>
public static class NetplayGameMatcher
{
    public const int MaxFiles = 4000;
    public const long MaxBytesRead = 512L << 20;

    /// <summary>Searches <paramref name="candidates"/>; <paramref name="progress"/> gets (files checked, files to check). Null when no file holds the game.</summary>
    public static NetplayMatch? Find(NetplayGameOffer offer, IEnumerable<NetplayCandidate> candidates, Action<int, int>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(candidates);
        if (!offer.HasContent) return null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<NetplayCandidate>();
        foreach (var c in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (list.Count >= MaxFiles) break;
            if (!seen.Add(c.Key) || !Plausible(c, offer)) continue;
            list.Add(c);
        }
        // likely ones first (the index says so, the host's file name, recent files) so the limits cut the unlikely ones
        string hostName = offer.FileName;
        list = list.OrderBy(c => c.ContentCrc == offer.ContentCrc32 ? 0 : 1)
                   .ThenBy(c => string.Equals(Path.GetFileNameWithoutExtension(c.Name), Path.GetFileNameWithoutExtension(hostName), StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                   .ThenBy(c => c.Tier).ThenBy(c => c.Key, StringComparer.Ordinal).ToList();
        long read = 0;
        var found = new List<NetplayMatch>();
        for (int i = 0; i < list.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke(i, list.Count);
            if (read > MaxBytesRead) break;
            try
            {
                var m = Check(list[i], offer, ref read);
                if (m != null) found.Add(m);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException) { } // unreadable: not a match
        }
        progress?.Invoke(list.Count, list.Count);
        return found.OrderBy(m => m.Exact ? 0 : 1).ThenBy(m => m.Zipped ? 1 : 0).ThenBy(m => m.Candidate.Tier)
                    .ThenBy(m => m.Candidate.Key, StringComparer.Ordinal).FirstOrDefault();
    }

    static bool IsZipName(string name) => RomFiles.IsArchiveName(name); // a zip or a 7z

    /// <summary>The extension fits the system (a Game Boy game can be a .gb or a .gbc whatever model it runs on).</summary>
    static bool SystemFits(string name, ConsoleSystem system) => RomFiles.SystemOfName(name) is { } s && (s == system || (RomFiles.IsGameBoy(s) && RomFiles.IsGameBoy(system)));

    static bool SizeFits(long size, NetplayGameOffer offer) =>
        offer.System switch
        {
            ConsoleSystem.Nes => size == offer.ContentSize || size == offer.ContentSize + 16 || size == offer.ContentSize + 16 + 512,
            ConsoleSystem.SuperNes => size == offer.ContentSize || size == offer.ContentSize + 512, // with or without a copier header
            _ when Platforms.Find(offer.System)?.Info is { } p => size == offer.ContentSize || size == offer.ContentSize + p.ContentHeaderBytes,
            _ => size == offer.ContentSize,
        };

    static bool Plausible(NetplayCandidate c, NetplayGameOffer offer)
    {
        if (RomFiles.IsCdName(c.Name)) return c.OpenDisc != null && (SystemFits(c.Name, offer.System) || offer.System is ConsoleSystem.FmTowns or ConsoleSystem.PlayStation); // a disc: by its identity (the name says the Sega CD for any disc)
        if (c.ContentCrc is uint crc && crc != offer.ContentCrc32) return false;
        if (IsZipName(c.Name)) return c.Size < 0 || c.Size <= NetplayGameOffer.MaxContentBytes + 1024;
        if (!SystemFits(c.Name, offer.System)) return false;
        return c.Size < 0 || SizeFits(c.Size, offer);
    }

    static NetplayMatch? Check(NetplayCandidate c, NetplayGameOffer offer, ref long read)
    {
        if (RomFiles.IsCdName(c.Name))
        {
            byte[] id;
            using (var disc = c.OpenDisc!()) id = disc.Identity();
            read += id.Length;
            return GameContent.Matches(id, offer) ? Made(c, id, c.Name, offer, false) : null;
        }
        byte[] file;
        using (var s = c.Open()) file = ReadBounded(s, NetplayGameOffer.MaxContentBytes + 1024);
        read += file.Length;
        if (RomFiles.IsArchive(file))
        {
            using var za = new ZipArchive(new MemoryStream(RomFiles.AsZip(file), false), ZipArchiveMode.Read); // a 7z as a zip
            foreach (var e in za.Entries.OrderBy(e => e.FullName, StringComparer.Ordinal))
            {
                if (e.Length <= 0 || !SystemFits(e.Name, offer.System) || !SizeFits(e.Length, offer)) continue;
                var raw = ZipLimits.ReadAll(e, NetplayGameOffer.MaxContentBytes + 1024);
                read += raw.Length;
                if (GameContent.Matches(raw, offer)) return Made(c, raw, e.Name, offer, true);
            }
            return null;
        }
        if (!SizeFits(file.Length, offer) || !GameContent.Matches(file, offer)) return null;
        return Made(c, file, c.Name, offer, false);
    }

    static NetplayMatch Made(NetplayCandidate c, byte[] raw, string name, NetplayGameOffer offer, bool zipped) => new()
    {
        Candidate = c, Raw = raw, EntryName = Path.GetFileName(name), Zipped = zipped,
        Exact = raw.AsSpan(0, GameContent.PrefixLength(raw, offer.System)).SequenceEqual(offer.Prefix),
    };

    /// <summary>Reads a whole stream, refusing (InvalidDataException) one longer than <paramref name="max"/>.</summary>
    public static byte[] ReadBounded(Stream s, int max)
    {
        ArgumentNullException.ThrowIfNull(s);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            if (ms.Length + n > max) throw new InvalidDataException("file too large");
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }
}
