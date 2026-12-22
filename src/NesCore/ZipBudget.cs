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
    /// left; null, and <see cref="Full"/> set, when it does not.</summary>
    public byte[]? Read(ZipArchiveEntry e, int max)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Full) return null;
        if (e.Length > max) throw new InvalidDataException($"{e.Name}: too large ({e.Length >> 20} MB)");
        if (e.Length > Remaining) { Full = true; return null; }
        try
        {
            // the claimed size is a claim: the read itself stops at what is left
            using var s = e.Open();
            var data = ZipLimits.ReadAll(s, (int)e.Length, Remaining, e.Name);
            Remaining -= data.Length;
            return data;
        }
        catch (InvalidDataException)
        {
            // an entry that is bigger than its claim and runs past what is left: the same as one that did not fit
            Full = true;
            return null;
        }
    }
}
