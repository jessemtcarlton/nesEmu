using System.Runtime.CompilerServices;

namespace N64Core;

/// <summary>
/// The RDRAM pages (4 KB) that RDP commands still in flight on the worker will write or read, so the emulation thread waits
/// for the worker only where its work can be seen. Each page keeps the ring position (in command words since power on) at
/// the end of the last command sent that writes it (<see cref="Write"/>) or touches it at all (<see cref="Use"/>); the page
/// is busy while that position is past <see cref="Retired"/>, the worker's progress as last seen. A read of RDRAM waits for
/// the page's writes, a write for every use (the RDP might still read the old contents: a texture, the framebuffer to
/// blend, the Z buffer). The marks are set as commands are sent (<c>Rdp.Hazards.cs</c>), conservatively: a page may be
/// marked that the command does not touch in the end, never the other way round.
/// </summary>
sealed class RdpFence
{
    public const int PageShift = 12, Pages = N64.RdramMax >> PageShift;

    /// <summary>Per page: the position after the last command in flight that writes it.</summary>
    public readonly long[] Write = new long[Pages];
    /// <summary>Per page: the position after the last command in flight that reads or writes it.</summary>
    public readonly long[] Use = new long[Pages];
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
        long w = Write[(p >> PageShift) & (Pages - 1)];
        if (w > Retired) Wait(w);
    }

    /// <summary>The CPU or a DMA writes physical RDRAM address <paramref name="p"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void BeforeWrite(uint p)
    {
        long w = Use[(p >> PageShift) & (Pages - 1)];
        if (w > Retired) Wait(w);
    }

    /// <summary>A block of RDRAM is read (<paramref name="write"/> false) or written by a DMA or the VI.</summary>
    public void BeforeRange(uint p, long bytes, bool write)
    {
        if (bytes <= 0) return;
        var marks = write ? Use : Write;
        long first = p >> PageShift, last = (p + bytes - 1) >> PageShift;
        if (last - first >= Pages) last = first + Pages - 1;
        long most = 0;
        for (long pg = first; pg <= last; pg++) most = Math.Max(most, marks[pg & (Pages - 1)]);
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
        long first = addr >> PageShift, last = (addr + bytes - 1) >> PageShift;
        if (last - first >= Pages) last = first + Pages - 1;
        for (long pg = first; pg <= last; pg++)
        {
            int i = (int)(pg & (Pages - 1));
            Use[i] = pos;
            if (write) Write[i] = pos;
        }
    }
}
