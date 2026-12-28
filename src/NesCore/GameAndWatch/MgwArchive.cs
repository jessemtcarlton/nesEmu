using System.Text;

namespace NesCore.GameAndWatch;

/// <summary>
/// The files of an .mgw package (another project's Game &amp; Watch simulator: its scripts, sounds and pictures of the real unit).
/// The package is a bzip2 stream (<see cref="Bzip2"/>) holding a tar-like archive: 512-byte headers with the name in bytes 0-99
/// and the size in octal ASCII in bytes 124-135, each file's data padded to 512 bytes. The header checksums are not valid and
/// are not checked; every file is followed by a header of the same name and size 0, which is skipped (the first non-empty file
/// of a name is kept). Format inferred from the user's files: docs/cleanroom/GWARTWORK.md. Only the pictures are used.
/// </summary>
public sealed class MgwArchive
{
    /// <summary>Largest .mgw file read (the biggest of 59 is 2.4 MB).</summary>
    public const int MaxPackageBytes = 32 << 20;
    /// <summary>Largest archive after bzip2 (the biggest of 59 is under 8 MB).</summary>
    public const int MaxArchiveBytes = 64 << 20;
    /// <summary>Most files kept from one archive (the most of 59 is 237 pictures).</summary>
    public const int MaxFiles = 4096;
    /// <summary>Largest single file kept.</summary>
    public const int MaxFileBytes = 16 << 20;

    readonly Dictionary<string, byte[]> _files;

    MgwArchive(Dictionary<string, byte[]> files) => _files = files;

    /// <summary>The names of the files, as stored.</summary>
    public IEnumerable<string> Names => _files.Keys;

    /// <summary>How many files the archive holds.</summary>
    public int Count => _files.Count;

    /// <summary>The bytes of the file named <paramref name="name"/> (case-insensitive), or null.</summary>
    public byte[]? Get(string name) => _files.TryGetValue(name, out var b) ? b : null;

    /// <summary>Reads an .mgw package from <paramref name="s"/> (read to the end, at most <see cref="MaxPackageBytes"/>). Throws
    /// <see cref="InvalidDataException"/> for anything else, damaged or oversized data.</summary>
    public static MgwArchive Read(Stream s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return Parse(ZipLimits.ReadAll(s, 0, MaxPackageBytes, ".mgw package"));
    }

    /// <summary>Parses the bytes of an .mgw package (see <see cref="Read"/>).</summary>
    public static MgwArchive Parse(ReadOnlySpan<byte> package)
    {
        if (package.Length > MaxPackageBytes) throw new InvalidDataException($".mgw package larger than {MaxPackageBytes >> 20} MB.");
        if (!Bzip2.LooksLikeBzip2(package)) throw new InvalidDataException("Not an .mgw package (it is not bzip2 data).");
        return ParseArchive(Bzip2.Decompress(package, MaxArchiveBytes));
    }

    /// <summary>Parses the archive inside a package (after bzip2).</summary>
    public static MgwArchive ParseArchive(ReadOnlySpan<byte> tar)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long at = 0;
        int headers = 0;
        while (at + 512 <= tar.Length)
        {
            var h = tar.Slice((int)at, 512);
            if (h[..100].IndexOfAnyExcept((byte)0) < 0) break;   // an empty header ends the archive
            if (++headers > MaxFiles * 2) throw new InvalidDataException("The .mgw archive has too many entries.");
            string name = Name(h[..100]);
            long size = Octal(h.Slice(124, 12));
            long dataAt = at + 512;
            if (size > MaxFileBytes) throw new InvalidDataException($".mgw entry {name} is too large ({size} bytes).");
            if (dataAt + size > tar.Length) throw new InvalidDataException($".mgw entry {name} runs past the end of the archive.");
            if (size > 0 && !files.ContainsKey(name))
            {
                if (files.Count >= MaxFiles) throw new InvalidDataException("The .mgw archive has too many files.");
                files[name] = tar.Slice((int)dataAt, (int)size).ToArray();
            }
            at = dataAt + ((size + 511) / 512 * 512);
        }
        if (files.Count == 0) throw new InvalidDataException("The .mgw archive holds no files.");
        return new MgwArchive(files);
    }

    static string Name(ReadOnlySpan<byte> field)
    {
        int end = field.IndexOf((byte)0);
        if (end < 0) end = field.Length;
        var raw = field[..end];
        foreach (byte b in raw)
            if (b is < 0x20 or >= 0x7F || b == '/' || b == '\\') throw new InvalidDataException("An .mgw entry has a bad name.");
        if (raw.Length == 0) throw new InvalidDataException("An .mgw entry has no name.");
        return Encoding.ASCII.GetString(raw);
    }

    static long Octal(ReadOnlySpan<byte> field)
    {
        long v = 0;
        int digits = 0;
        foreach (byte b in field)
        {
            if (b is 0 or (byte)' ')
            {
                if (digits > 0) break;
                continue;
            }
            if (b is < (byte)'0' or > (byte)'7') throw new InvalidDataException("An .mgw entry has a bad size field.");
            v = (v * 8) + (b - '0');
            if (++digits > 11) throw new InvalidDataException("An .mgw entry has a bad size field.");
        }
        return v;
    }
}
