using System.Buffers.Binary;
using System.Text;
using NesCore.Media;

namespace Ps1Core;

/// <summary>
/// What the core reads from a PlayStation disc's file system by itself (ISO 9660, ECMA-119): the boot program named in
/// SYSTEM.CNF (psx-spx "CDROM File Playstation EXE and SYSTEM.CNF"), for fast boot, and the licence region of sector 4.
/// Every length and position is checked against the image; a damaged disc gives null, not an exception.
/// </summary>
public static class Ps1Disc
{
    /// <summary>The region letter of the licence text in sector 4 ('A' America, 'E' Europe, 'I' Japan), 0 when none.</summary>
    public static byte Region(CdImage disc)
    {
        ArgumentNullException.ThrowIfNull(disc);
        Span<byte> user = stackalloc byte[CdImage.UserDataSize];
        if (!disc.ReadUser(4, user)) return 0;
        var text = Encoding.ASCII.GetString(user[..0x80]);
        if (text.Contains("Amer", StringComparison.Ordinal)) return (byte)'A';
        if (text.Contains("Euro", StringComparison.Ordinal)) return (byte)'E';
        return text.Contains("Sony Computer Entertainment", StringComparison.Ordinal) ? (byte)'I' : (byte)0;
    }

    /// <summary>Whether the image looks like a PlayStation disc: an ISO 9660 volume whose system id is "PLAYSTATION".</summary>
    public static bool IsPlayStation(CdImage disc)
    {
        ArgumentNullException.ThrowIfNull(disc);
        Span<byte> pvd = stackalloc byte[CdImage.UserDataSize];
        if (!disc.ReadUser(16, pvd)) return false;
        return pvd[0] == 1 && pvd[1..6].SequenceEqual("CD001"u8) && pvd[8..19].SequenceEqual("PLAYSTATION"u8);
    }

    /// <summary>A file's first sector and size, or null when the path is not on the disc. <paramref name="path"/>: "\DIR\NAME.EXT"
    /// (case ignored, the ";1" version optional).</summary>
    public static (int Lba, int Size)? Find(CdImage disc, string path)
    {
        ArgumentNullException.ThrowIfNull(disc);
        ArgumentNullException.ThrowIfNull(path);
        var sector = new byte[CdImage.UserDataSize];
        if (!disc.ReadUser(16, sector) || sector[0] != 1) return null;
        int lba = BinaryPrimitives.ReadInt32LittleEndian(sector.AsSpan(156 + 2));
        int size = BinaryPrimitives.ReadInt32LittleEndian(sector.AsSpan(156 + 10));
        var parts = path.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int p = 0; p < parts.Length; p++)
        {
            string want = parts[p];
            int semi = want.IndexOf(';', StringComparison.Ordinal);
            if (semi >= 0) want = want[..semi];
            bool found = false;
            int sectors = Math.Min((size + CdImage.UserDataSize - 1) / CdImage.UserDataSize, 64); // a directory of 128 KB at most
            for (int s = 0; s < sectors && !found; s++)
            {
                if (!disc.ReadUser(lba + s, sector)) return null;
                int pos = 0;
                while (pos < CdImage.UserDataSize - 33)
                {
                    int len = sector[pos];
                    if (len == 0) break; // the rest of the sector is unused
                    if (pos + len > CdImage.UserDataSize || len < 34) return null;
                    int nameLen = sector[pos + 32];
                    if (33 + nameLen > len) return null;
                    string name = Encoding.ASCII.GetString(sector, pos + 33, nameLen);
                    int sc = name.IndexOf(';', StringComparison.Ordinal);
                    if (sc >= 0) name = name[..sc];
                    if (name.Equals(want, StringComparison.OrdinalIgnoreCase))
                    {
                        lba = BinaryPrimitives.ReadInt32LittleEndian(sector.AsSpan(pos + 2));
                        size = BinaryPrimitives.ReadInt32LittleEndian(sector.AsSpan(pos + 10));
                        bool dir = (sector[pos + 25] & 2) != 0;
                        if (dir != (p < parts.Length - 1)) return null;
                        found = true;
                        break;
                    }
                    pos += len;
                }
            }
            if (!found || lba < 0 || size < 0) return null;
        }
        return (lba, size);
    }

    /// <summary>Reads a whole file (null when missing or larger than <paramref name="max"/>).</summary>
    public static byte[]? Read(CdImage disc, string path, int max)
    {
        if (Find(disc, path) is not { } f || f.Size > max) return null;
        var data = new byte[f.Size];
        var sector = new byte[CdImage.UserDataSize];
        for (int o = 0, s = 0; o < f.Size; o += CdImage.UserDataSize, s++)
        {
            if (!disc.ReadUser(f.Lba + s, sector)) return null;
            Array.Copy(sector, 0, data, o, Math.Min(CdImage.UserDataSize, f.Size - o));
        }
        return data;
    }

    /// <summary>The boot program's path from SYSTEM.CNF ("BOOT = cdrom:\SLUS_000.00;1"), or "PSX.EXE" without one.</summary>
    public static string? BootPath(CdImage disc)
    {
        var cnf = Read(disc, "SYSTEM.CNF", 0x10000);
        if (cnf == null) return Find(disc, "PSX.EXE") != null ? "PSX.EXE" : null;
        foreach (var raw in Encoding.ASCII.GetString(cnf).Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("BOOT", StringComparison.OrdinalIgnoreCase)) continue;
            int eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq < 0) continue;
            var v = line[(eq + 1)..].Trim();
            int sp = v.IndexOfAny([' ', '\t']);
            if (sp >= 0) v = v[..sp];
            int colon = v.IndexOf(':', StringComparison.Ordinal);
            if (colon >= 0) v = v[(colon + 1)..];
            return v.TrimStart('\\');
        }
        return null;
    }

    /// <summary>
    /// The hash RetroAchievements identifies a PlayStation disc by, as docs.retroachievements.org "Game Identification" gives it:
    /// SYSTEM.CNF's BOOT= line names the primary executable; its name and path, then its contents, go into one buffer, which is
    /// hashed (MD5, as RetroAchievements' other hashes). The name is written as <see cref="BootPath"/> gives it: without the
    /// "cdrom:" device and the leading backslash, with its ";1" version (the page does not say which form: unverified). Null
    /// when the disc has no SYSTEM.CNF (the page names no fallback) or the executable is missing.
    /// </summary>
    public static string? AchievementsHash(CdImage disc)
    {
        ArgumentNullException.ThrowIfNull(disc);
        if (Find(disc, "SYSTEM.CNF") == null || BootPath(disc) is not { } boot) return null;
        if (Read(disc, boot, 64 * 1024 * 1024) is not { } exe) return null;
        var name = Encoding.ASCII.GetBytes(boot);
        var buffer = new byte[name.Length + exe.Length];
        name.CopyTo(buffer, 0);
        exe.CopyTo(buffer, name.Length);
        return Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(buffer));
    }

    /// <summary>The game's code from its boot file name ("SLUS_000.67" gives "SLUS-00067"), or null.</summary>
    public static string? Serial(CdImage disc)
    {
        if (BootPath(disc) is not { } p) return null;
        string name = Path.GetFileName(p.Replace('\\', '/'));
        int semi = name.IndexOf(';', StringComparison.Ordinal);
        if (semi >= 0) name = name[..semi];
        name = name.Replace(".", "", StringComparison.Ordinal).Replace('_', '-');
        return name.Length is >= 8 and <= 12 ? name.ToUpperInvariant() : null;
    }
}
