using System.IO.Compression;
using System.Security.Cryptography;

namespace NesCore.Firmware;

/// <summary>A firmware image found in the library folders. <see cref="Location"/>: a file path, or "zip path|entry name" for one
/// inside a zip. <see cref="Verified"/>: its SHA-1 matched as well as its size and CRC32.</summary>
public sealed record FirmwareFound(string Platform, string Role, string Variant, string FileName, string Location, uint Crc, bool Verified);

/// <summary>A file named like firmware ("[BIOS]", "bios") that matched no known image: listed, never used automatically.</summary>
public sealed record FirmwareUnknown(string Location, long Size);

/// <summary>A role's state for a platform's library section.</summary>
public sealed record FirmwareRoleStatus(FirmwareRole Role, List<FirmwareFound> Found)
{
    public bool Present => Found.Count > 0;
}

/// <summary>
/// The firmware found in the library folders (<see cref="FirmwareCatalog"/> says what is known), as the library scan saw it: kept in
/// a small file next to the settings, so the apps find a game's BIOS without scanning again. Loose files are hashed when their
/// size is a known firmware size; zips are looked into when their name or folder says firmware ("bios", "firmware",
/// "system card"), by the CRC32 their directory lists. Files found here are not games (<see cref="IsFirmwareFile"/>).
/// </summary>
public sealed class FirmwareIndex
{
    public List<FirmwareFound> Found { get; init; } = [];
    public List<FirmwareUnknown> Unrecognised { get; init; } = [];

    /// <summary>The index the apps use (set after a library scan, or read at start-up).</summary>
    public static FirmwareIndex Current { get => _current; set => _current = value ?? new FirmwareIndex(); }
    static volatile FirmwareIndex _current = new();

    /// <summary>The files (and zips holding only firmware) to leave out of the games.</summary>
    HashSet<string>? _files;

    /// <summary>True when <paramref name="path"/> is a firmware file or a zip of firmware (not a game).</summary>
    public bool IsFirmwareFile(string path)
    {
        _files ??= Found.Select(f => Outer(f.Location)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _files.Contains(path);
    }

    static string Outer(string location) { int i = location.IndexOf('|', StringComparison.Ordinal); return i < 0 ? location : location[..i]; }

    /// <summary>What was found for a platform (empty: its library section is hidden).</summary>
    public List<FirmwareFound> For(string platform) => Found.FindAll(f => f.Platform == platform);

    /// <summary>A platform's roles with what was found for each, in the catalog's order.</summary>
    public List<FirmwareRoleStatus> Roles(FirmwarePlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        return platform.Roles.Select(r => new FirmwareRoleStatus(r, Found.FindAll(f => f.Platform == platform.Key && f.Role == r.Id))).ToList();
    }

    /// <summary>The required roles not found (a set is complete when this is empty).</summary>
    public List<FirmwareRole> Missing(FirmwarePlatform platform) =>
        Roles(platform).Where(s => s.Role.Required && !s.Present).Select(s => s.Role).ToList();

    /// <summary>
    /// The library's image for one role, the variant chosen by <paramref name="prefer"/> (the game's region or model first; a
    /// verified image before an unverified one). Null when none, and for a <see cref="FirmwareCoupling.Set"/> platform's non-separate
    /// role while the set is incomplete: such a core cannot mix originals with built-in parts.
    /// </summary>
    public FirmwareFound? Pick(string platform, string role, params string[] prefer)
    {
        var p = FirmwareCatalog.Platform(platform);
        if (p == null) return null;
        var r = Array.Find(p.Roles, x => x.Id == role);
        if (r == null) return null;
        if (p.Coupling == FirmwareCoupling.Set && !r.Separate && Missing(p).Count > 0) return null;
        return Found.Where(f => f.Platform == platform && f.Role == role)
            .OrderBy(f => Rank(f.Variant, prefer)).ThenByDescending(f => f.Verified).FirstOrDefault();
    }

    static int Rank(string variant, string[] prefer)
    {
        int i = Array.FindIndex(prefer, v => string.Equals(v, variant, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? prefer.Length : i;
    }

    /// <summary>Whether mixing an original for <paramref name="role"/> with built-in parts is allowed on the platform.</summary>
    public static bool CanMix(string platform, string role)
    {
        var p = FirmwareCatalog.Platform(platform);
        var r = p == null ? null : Array.Find(p.Roles, x => x.Id == role);
        return p != null && r != null && (p.Coupling == FirmwareCoupling.PerRole || r.Separate);
    }

    /// <summary>The image's bytes, checked again against its CRC32 (the file may have changed since the scan); null if unreadable.</summary>
    public static byte[]? Read(FirmwareFound f)
    {
        ArgumentNullException.ThrowIfNull(f);
        try
        {
            byte[] data;
            int bar = f.Location.IndexOf('|', StringComparison.Ordinal);
            string outer = bar < 0 ? f.Location : f.Location[..bar];
            using var file = Open(outer);
            if (file == null) return null;
            if (bar < 0) { using var ms0 = new MemoryStream(); file.CopyTo(ms0); data = ms0.ToArray(); }
            else
            {
                using var zip = new ZipArchive(file, ZipArchiveMode.Read);
                var e = zip.GetEntry(f.Location[(bar + 1)..]);
                if (e == null || e.Length > 16 << 20) return null;
                using var s = e.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                data = ms.ToArray();
            }
            return RomPatcher.Crc32(data) == f.Crc ? data : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>Opens a location that is not a file path (Android: a content URI); null when it cannot.</summary>
    public static Func<string, Stream?>? OpenLocation { get; set; }

    static Stream? Open(string outer)
    {
        if (outer.Contains("://", StringComparison.Ordinal)) return OpenLocation?.Invoke(outer);
        return File.OpenRead(outer);
    }

    /// <summary>The bytes of the role's pick (<see cref="Pick"/>), or null.</summary>
    public byte[]? ReadPick(string platform, string role, params string[] prefer) => Pick(platform, role, prefer) is { } f ? Read(f) : null;

    /// <summary>The bytes of the role's pick when its SHA-1 was verified too (used without asking: a Game Boy boot ROM), or null.</summary>
    public byte[]? ReadVerified(string platform, string role, params string[] prefer) =>
        Pick(platform, role, prefer) is { Verified: true } f ? Read(f) : null;

    /// <summary>The library's image of a platform's role with this CRC32 (a state or movie made with it), or null.</summary>
    public byte[]? WithCrc(string platform, uint crc) =>
        Found.FirstOrDefault(f => f.Platform == platform && f.Crc == crc) is { } f ? Read(f) : null;

    // ---- scanning ----

    static bool NamedLikeFirmware(string path)
    {
        string s = path.Replace('\\', '/').ToLowerInvariant();
        return s.Contains("bios", StringComparison.Ordinal) || s.Contains("firmware", StringComparison.Ordinal) || s.Contains("system card", StringComparison.Ordinal)
            || s.Contains("syscard", StringComparison.Ordinal) || s.Contains("boot rom", StringComparison.Ordinal);
    }

    /// <summary>Scans folders (up to 8 levels down) for firmware. Cancelling returns what was found so far.</summary>
    public static FirmwareIndex Scan(IEnumerable<string> folders, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(folders);
        var idx = new FirmwareIndex();
        foreach (var folder in folders.Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dirs = new Stack<(string, int)>();
            dirs.Push((folder, 0));
            while (dirs.Count > 0 && !ct.IsCancellationRequested)
            {
                var (dir, depth) = dirs.Pop();
                try
                {
                    foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                    {
                        if ((info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        if (info is DirectoryInfo sub) { if (depth < 8) dirs.Push((sub.FullName, depth + 1)); }
                        else if (info is FileInfo fi) idx.Check(fi.FullName, fi.Length, () => fi.OpenRead());
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
        }
        return idx;
    }

    /// <summary>
    /// Looks at one file of a library (the Android scan calls it for its documents): a loose file whose size is a known firmware
    /// size is hashed; a .zip named like firmware is looked into. <paramref name="location"/> is how the file is found again (a path
    /// or a content URI).
    /// </summary>
    public void Check(string location, long size, Func<Stream> open)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(open);
        try
        {
            if (location.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                if (!NamedLikeFirmware(location)) return;
                using var s = open();
                using var zip = new ZipArchive(s, ZipArchiveMode.Read);
                foreach (var e in zip.Entries)
                {
                    if (e.FullName.EndsWith('/')) continue;
                    var hits = FirmwareCatalog.IsCandidateSize(e.Length) ? FirmwareCatalog.Match(e.Length, e.Crc32) : [];
                    if (hits.Count == 0) { if (NamedLikeFirmware(e.FullName) || NamedLikeFirmware(location)) Unrecognised.Add(new(location + "|" + e.FullName, e.Length)); continue; }
                    using var es = e.Open();
                    Add(hits, location + "|" + e.FullName, es);
                }
                return;
            }
            if (!FirmwareCatalog.IsCandidateSize(size))
            {
                if (NamedLikeFirmware(Path.GetFileName(location)) && size <= 4 << 20 && !IsGameOrMedia(location)) Unrecognised.Add(new(location, size));
                return;
            }
            using var fs = open();
            var data = new byte[size];
            fs.ReadExactly(data);
            var known = FirmwareCatalog.Match(size, RomPatcher.Crc32(data));
            if (known.Count > 0) Add(known, location, new MemoryStream(data));
            else if (NamedLikeFirmware(location)) Unrecognised.Add(new(location, size));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException) { }
        _files = null;
    }

    static bool IsGameOrMedia(string location)
    {
        string ext = Path.GetExtension(location).ToLowerInvariant();
        return ext is ".cue" or ".iso" or ".chd" or ".png" or ".jpg" or ".txt" or ".pdf" or ".nfo";
    }

    void Add(List<FirmwareKnown> known, string location, Stream data)
    {
        string sha = Convert.ToHexStringLower(SHA1.HashData(data));
        // a file listed under two names (dmg_boot.bin and gb_bios.bin) is found once per platform and role
        foreach (var k in known.GroupBy(k => (k.Platform, k.Role, k.Variant)).Select(g => g.First()))
            Found.Add(new(k.Platform, k.Role, k.Variant, k.FileName, location, k.Crc, string.Equals(k.Sha1, sha, StringComparison.OrdinalIgnoreCase)));
    }

    // ---- the file next to the settings: one line per image, tab-separated ----

    public void Save(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var sb = new System.Text.StringBuilder("BeamRacer firmware 1\n");
        foreach (var f in Found)
            sb.Append("F\t").Append(f.Platform).Append('\t').Append(f.Role).Append('\t').Append(f.Variant).Append('\t').Append(f.FileName).Append('\t')
              .Append(f.Location).Append('\t').Append(f.Crc.ToString("X8", System.Globalization.CultureInfo.InvariantCulture)).Append('\t').Append(f.Verified ? '1' : '0').Append('\n');
        foreach (var u in Unrecognised)
            sb.Append("U\t").Append(u.Location).Append('\t').Append(u.Size.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        Sync.SaveSync.WriteAtomic(path, System.Text.Encoding.UTF8.GetBytes(sb.ToString()));
    }

    public static FirmwareIndex Load(string path)
    {
        var idx = new FirmwareIndex();
        try
        {
            if (!File.Exists(path)) return idx;
            foreach (var line in File.ReadAllLines(path))
            {
                var p = line.Split('\t');
                if (p.Length == 8 && p[0] == "F" && uint.TryParse(p[6], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out uint crc))
                    idx.Found.Add(new(p[1], p[2], p[3], p[4], p[5], crc, p[7] == "1"));
                else if (p.Length == 3 && p[0] == "U" && long.TryParse(p[2], System.Globalization.CultureInfo.InvariantCulture, out long size))
                    idx.Unrecognised.Add(new(p[1], size));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return idx;
    }
}
