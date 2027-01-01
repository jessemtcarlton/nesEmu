using System.Runtime.CompilerServices;

namespace N64Core;

/// <summary>
/// The RDRAM pages (4 KB) that RDP commands still in flight on the worker will write or read, so the emulation thread waits
/// for the worker only where its work can be seen. Each page keeps the ring position (in command words since power on) at
/// the end of the last command sent that writes it (<see cref="Write"/>) or touches it at all (<see cref="Use"/>), and the
/// bytes of the page those commands cover (8-byte words, the union of every command still in flight there); the page is busy
/// while that position is past <see cref="Retired"/>, the worker's progress as last seen, and an access waits only inside the
/// bytes covered (a framebuffer's last page is often shared with the next buffer or a command list). A read of RDRAM waits for
/// the writes, a write for every use (the RDP might still read the old contents: a texture, the framebuffer to blend, the Z
/// buffer). The marks are set as commands are sent (<c>Rdp.Hazards.cs</c>), conservatively: bytes may be marked that the
/// command does not touch in the end, never the other way round.
/// </summary>
sealed class RdpFence
{
    public const int PageShift = 12, Pages = N64.RdramMax >> PageShift;

    /// <summary>Per page: the position after the last command in flight that writes it.</summary>
    public readonly long[] Write = new long[Pages];
    /// <summary>Per page: the position after the last command in flight that reads or writes it.</summary>
    public readonly long[] Use = new long[Pages];
    /// <summary>Per page: the bytes from <c>Lo</c> to <c>Hi</c> (exclusive) that the writes in flight, and all the uses, cover.</summary>
    readonly short[] _writeLo = new short[Pages], _writeHi = new short[Pages], _useLo = new short[Pages], _useHi = new short[Pages];
    const int PageBytes = 1 << PageShift;
    /// <summary>The worker's position as the emulation thread last read it (commands up to here are done).</summary>
    public long Retired;
    /// <summary>The RDP that waits for its worker (set once, after the machine is built).</summary>
    public Rdp? Rdp;
    /// <summary>Waits made, for the tests and the speed report.</summary>
    public long Hits;

    /// <summary>The CPU or a DMA reads physical RDRAM address <paramref name="p"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void BeforeRead(uint p)
    {
        int i = (int)(p >> PageShift) & (Pages - 1);
        long w = Write[i];
        if (w > Retired && Inside(p, _writeLo[i], _writeHi[i])) Wait(w);
    }

    /// <summary>Address <paramref name="p"/> (an access of at most an aligned 8-byte word) falls in the bytes
    /// <paramref name="lo"/> to <paramref name="hi"/> of its page.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool Inside(uint p, int lo, int hi)
    {
        int o = (int)(p & (PageBytes - 1));
        return o >= lo && o < hi;
    }

    /// <summary>The CPU or a DMA writes physical RDRAM address <paramref name="p"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void BeforeWrite(uint p)
    {
        int i = (int)(p >> PageShift) & (Pages - 1);
        long w = Use[i];
        if (w > Retired && Inside(p, _useLo[i], _useHi[i])) Wait(w);
    }

    /// <summary>A block of RDRAM is read (<paramref name="write"/> false) or written by a DMA or the VI.</summary>
    public void BeforeRange(uint p, long bytes, bool write)
    {
        if (bytes <= 0) return;
        var marks = write ? Use : Write;
        short[] los = write ? _useLo : _writeLo, his = write ? _useHi : _writeHi;
        long end = p + bytes;
        long first = p >> PageShift, last = (end - 1) >> PageShift;
        bool whole = last - first >= Pages;
        if (whole) last = first + Pages - 1;
        long most = 0;
        for (long pg = first; pg <= last; pg++)
        {
            int i = (int)(pg & (Pages - 1));
            long m = marks[i];
            if (m <= most || m <= Retired) continue;
            // the range's part of this page against the bytes marked there
            long pageStart = pg << PageShift;
            long lo = Math.Max(p, pageStart) - pageStart, hi = whole ? PageBytes : Math.Min(end, pageStart + PageBytes) - pageStart;
            if (lo < his[i] && hi > los[i]) most = m;
        }
        if (most > Retired) Wait(most);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void Wait(long pos)
    {
        Hits++;
        Rdp!.WaitFor(pos);
    }

    /// <summary>Marks the pages of [<paramref name="addr"/>, + <paramref name="bytes"/>) (wrapping at 8 MB, as the RDP's
    /// addresses do) as used by the command ending at <paramref name="pos"/>.</summary>
    public void Mark(long addr, long bytes, long pos, bool write)
    {
        if (bytes <= 0) return;
        long end = addr + bytes;
        long first = addr >> PageShift, last = (end - 1) >> PageShift;
        bool whole = last - first >= Pages;
        if (whole) last = first + Pages - 1;
        for (long pg = first; pg <= last; pg++)
        {
            int i = (int)(pg & (Pages - 1));
            // the 8-byte words of this page inside [addr, end)
            long pageStart = pg << PageShift;
            int lo = whole ? 0 : (int)(Math.Max(addr, pageStart) - pageStart) & ~7;
            int hi = whole ? PageBytes : (int)(((Math.Min(end, pageStart + PageBytes) - pageStart) + 7) & ~7L);
            Widen(_useLo, _useHi, Use[i] > Retired, i, lo, hi);
            Use[i] = pos;
            if (write)
            {
                Widen(_writeLo, _writeHi, Write[i] > Retired, i, lo, hi);
                Write[i] = pos;
            }
        }
    }

    /// <summary>Page <paramref name="i"/>'s marked bytes become <paramref name="lo"/> to <paramref name="hi"/>, or take them in
    /// when the page is still <paramref name="busy"/> with commands whose bytes may differ.</summary>
    static void Widen(short[] los, short[] his, bool busy, int i, int lo, int hi)
    {
        if (busy)
        {
            if (lo < los[i]) los[i] = (short)lo;
            if (hi > his[i]) his[i] = (short)hi;
        }
        else
        {
            los[i] = (short)lo;
            his[i] = (short)hi;
        }
    }
}
