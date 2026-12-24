using System.IO.Compression;

namespace NesCore;

/// <summary>
/// Bounded reads from zip entries. The sizes in a zip header are claims made by whoever wrote the file, and a few KB of
/// deflate data can expand to gigabytes, so every entry the emulator reads goes through here with a cap that fits its use.
/// </summary>
public static class ZipLimits
{
    /// <summary>Largest ROM / disk / music image taken from a zip (the biggest real multicarts are 8-16 MB).</summary>
    public const int MaxRomBytes = 64 << 20;
    /// <summary>Largest text file (movie input log, header) taken from a zip.</summary>
    public const int MaxTextBytes = 256 << 20;
    /// <summary>The most bytes a zip's images hold together when a game's set is read (see <see cref="ZipBudget"/>).</summary>
    public const long MaxZipBytes = 256L << 20;
    /// <summary>The most images a zip's set takes (the disks of a multi-disk game, a few tens at most).</summary>
    public const int MaxZipImages = 16;

    /// <summary>Reads a whole entry; throws <see cref="InvalidDataException"/> when it holds more than <paramref name="max"/> bytes.</summary>
    public static byte[] ReadAll(ZipArchiveEntry e, int max)
    {
        if (e.Length > max) throw new InvalidDataException($"{e.Name}: too large ({e.Length >> 20} MB)");
        using var s = e.Open();
        return ReadAll(s, (int)e.Length, max, e.Name);
    }

    /// <summary>Reads <paramref name="s"/> to the end (<paramref name="sizeHint"/> = the claimed size, used only as the first buffer size).</summary>
    public static byte[] ReadAll(Stream s, int sizeHint, long max, string what)
    {
        var ms = new MemoryStream(sizeHint > 0 && sizeHint <= max ? sizeHint : 0);
        var buf = new byte[81920];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            if (ms.Length + n > max) throw new InvalidDataException($"{what}: too large (over {max >> 20} MB)");
            ms.Write(buf, 0, n);
        }
        return ms.Length == ms.Capacity ? ms.GetBuffer() : ms.ToArray();
    }

    /// <summary>Reads a text entry (UTF-8, or as its byte order mark says) with the <see cref="MaxTextBytes"/> cap.</summary>
    public static string ReadText(ZipArchiveEntry e)
    {
        using var r = new StreamReader(new MemoryStream(ReadAll(e, MaxTextBytes)), System.Text.Encoding.UTF8);
        return r.ReadToEnd();
    }
}
