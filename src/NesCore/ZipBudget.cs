using System.IO.Compression;

namespace NesCore;

/// <summary>
/// The bytes a zip's entries may hold together while a game's set is read. Each entry is capped on its own by
/// <see cref="ZipLimits"/>; this caps the total, because a zip of many images, each just under its cap, is many times the cap.
/// An entry that does not fit what is left is not read and the reader stops there (<see cref="Full"/>): the images before it stay.
/// </summary>
public sealed class ZipBudget(long total)
{
    /// <summary>Bytes still free for entries.</summary>
    public long Remaining { get; private set; } = total;
    /// <summary>True once an entry did not fit: nothing after it is read.</summary>
    public bool Full { get; private set; }

    /// <summary>Reads an entry (at most <paramref name="max"/> bytes, else <see cref="InvalidDataException"/>) when it fits what is
    /// left; null, and <see cref="Full"/> set, when it does not. Damage (bad deflate data, a size or CRC that the entry's header
    /// does not match) is an <see cref="InvalidDataException"/> and propagates: it is not a full budget.</summary>
    public byte[]? Read(ZipArchiveEntry e, int max)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Full) return null;
        if (e.Length > max) throw new InvalidDataException($"{e.Name}: too large ({e.Length >> 20} MB)");
        if (e.Length > Remaining) { Full = true; return null; }
        // the claimed size is a claim: the read stops as soon as more than what is left has come out of the entry
        using var s = e.Open();
        var ms = new MemoryStream((int)e.Length);
        var buf = new byte[81920];
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            if (ms.Length + n > Remaining) { Full = true; return null; }
            ms.Write(buf, 0, n);
        }
        var data = ms.Length == ms.Capacity ? ms.GetBuffer() : ms.ToArray();
        Remaining -= data.Length;
        return data;
    }

    /// <summary>Takes the bytes of an image that is not in a zip (a playlist's plain file, sized before it is read); false, and
    /// <see cref="Full"/> set, when they do not fit what is left.</summary>
    public bool Take(long bytes)
    {
        if (Full) return false;
        if (bytes > Remaining) { Full = true; return false; }
        Remaining -= bytes;
        return true;
    }
}
