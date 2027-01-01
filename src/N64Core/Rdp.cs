using System.Buffers.Binary;

namespace N64Core;

/// <summary>
/// The RDP: its command registers (DPC_START / END / CURRENT / STATUS, the clock and busy counters), the command fetch from
/// RDRAM or, with XBUS set, from the RSP's DMEM, and the rasteriser (<c>Rdp.Commands.cs</c>, <c>Rdp.Raster.cs</c>). Whole
/// commands go to a worker thread through a bounded ring of command words, so the rasteriser runs beside the CPU
/// (docs/site/feasibility.md). The emulation thread waits for it only where its work can be seen: an access to an RDRAM page
/// a command still in flight writes or reads (<c>Rdp.Hazards.cs</c>), the VI's scan-out of such a page, a save state, so
/// what the game sees does not depend on the worker's timing.
/// <para>Sources: n64brew "Reality Display Processor", "RDP commands", "DP registers". docs/cleanroom/N64.md.</para>
/// </summary>
public sealed partial class Rdp
{
    public uint Start, End, Current, Status = 0x80; // CBUF_READY
    /// <summary>A start address was written and is used at the next END write.</summary>
    public bool StartValid;
    /// <summary>The words of a command not yet complete (it continues in the next buffer).</summary>
    public readonly ulong[] Partial = new ulong[44];
    public int PartialCount;
    /// <summary>Commands and SYNC_FULLs seen (the speed report and the tests).</summary>
    [NonState] public long CommandCount, FullSyncs;
    /// <summary>The time spent drawing, in Stopwatch ticks (the speed report; read after <see cref="WaitIdle"/>).</summary>
    [NonState] public long Ticks;
    /// <summary>The time the emulation thread waited for the worker, in Stopwatch ticks, and how many times (the speed report).</summary>
    [NonState] public long WaitTicks, Waits;

    [NonState] readonly N64 _m;

    /// <summary>Run the rasteriser on its own thread (off: on the emulation thread, for tests).</summary>
    [NonState] public bool Threaded = true;
    /// <summary>For the tests: the worker sleeps this long before each batch, so the emulation thread runs ahead of it.</summary>
    [NonState] public int WorkerDelayMs;

    internal Rdp(N64 m)
    {
        _m = m;
        _ram = m.Rdram;
        _fence = m.Fence;
        _fence.Rdp = this;
    }

    public void Reset()
    {
        WaitIdle();
        Start = End = Current = 0;
        Status = 0x80;
        StartValid = false;
        PartialCount = 0;
        ResetRenderer();
        CopyHazardState();
    }

    internal void AfterStateLoad()
    {
        WaitIdle();
        CopyHazardState();
        InvalidateFast();
    }

    public uint ReadReg(uint p)
    {
        if (p >= 0x04200000) return 0; // DPS (the test span registers)
        return ((p >> 2) & 7) switch
        {
            0 => Start,
            1 => End,
            2 => Current,
            3 => Status | (StartValid ? 0x400u : 0),
            4 => (uint)(_m.Cycles / 3) & 0xFFFFFF, // DPC_CLOCK
            _ => 0, // the busy counters: the commands are done
        };
    }

    public void WriteReg(uint p, uint v)
    {
        if (p >= 0x04200000) return;
        switch ((p >> 2) & 7)
        {
            case 0:
                Start = v & 0xFFFFF8;
                StartValid = true;
                break;
            case 1:
                End = v & 0xFFFFF8;
                _m.Trace?.Invoke($"DPC_END {End:X6} (start {Start:X6}, current {Current:X6}, status {Status:X3})");
                if (StartValid)
                {
                    Current = Start;
                    StartValid = false;
                }
                Fetch();
                break;
            case 3:
                _m.Trace?.Invoke($"DPC_STATUS <- {v:X3} (was {Status:X3})");
                if ((v & 0x01) != 0) Status &= ~1u;
                if ((v & 0x02) != 0) Status |= 1;
                bool wasFrozen = (Status & 2) != 0;
                if ((v & 0x04) != 0) Status &= ~2u;
                if ((v & 0x08) != 0) Status |= 2;
                // the commands sent while frozen run when the freeze ends (Banjo-Kazooie freezes the RDP after each DP
                // interrupt and sends the next frame before it thaws it: its DP interrupt must come after the thaw)
                if (wasFrozen && (Status & 2) == 0) Fetch();
                if ((v & 0x10) != 0) Status &= ~4u;
                if ((v & 0x20) != 0) Status |= 4;
                break;
        }
    }

    /// <summary>Reads the commands from CURRENT to END and sends the complete ones on (none while the RDP is frozen).</summary>
    void Fetch()
    {
        if ((Status & 2) != 0) return;
        bool xbus = (Status & 1) != 0;
        int guard = 0;
        while (Current < End && guard++ < 0x40000)
        {
            if (!xbus) _fence.BeforeRead(Current); // a command list the RDP itself drew (never seen, but kept exact)
            ulong w = xbus
                ? BinaryPrimitives.ReadUInt64BigEndian(_m.Rsp.Mem.AsSpan((int)(Current & 0xFF8)))
                : Current + 8 <= _m.RdramSize ? BinaryPrimitives.ReadUInt64BigEndian(_m.Rdram.AsSpan((int)Current)) : 0;
            Current += 8;
            Partial[PartialCount++] = w;
            int need = CommandLength((int)(Partial[0] >> 56) & 0x3F);
            if (PartialCount < need) continue;
            int op = (int)(Partial[0] >> 56) & 0x3F;
            CommandCount++;
            Submit(Partial.AsSpan(0, PartialCount));
            PartialCount = 0;
            if (op == 0x29)
            {
                // SYNC_FULL: the DP interrupt. The worker may still be drawing: what the CPU can see of its work (RDRAM pages
                // it writes, pages it reads) is fenced page by page (Rdp.Hazards.cs), so the game sees the same as if it were done.
                FullSyncs++;
                _m.Schedule(N64.EvDp, _m.Cycles + 500);
            }
        }
        Publish();
    }

    /// <summary>Words in a command with opcode <paramref name="op"/>.</summary>
    public static int CommandLength(int op) => op switch
    {
        >= 0x08 and <= 0x0F => 4 + ((op & 4) != 0 ? 8 : 0) + ((op & 2) != 0 ? 8 : 0) + ((op & 1) != 0 ? 2 : 0),
        0x24 or 0x25 => 2,
        _ => 1,
    };

    internal void Event() => _m.Irq(N64.IntrDp);

    // ------------------------------------------------------------------ the worker

    const int QueueWords = 1 << 15; // 256 KB of commands at most in flight
    [NonState] readonly ulong[] _queue = new ulong[QueueWords];
    // positions in words since power on: _tail written by the emulation thread, _published the part the worker may read,
    // _head what the worker has finished (written by the worker)
    [NonState] long _tail, _published, _head;
    // 1 while the worker sleeps for commands, or while the emulation thread sleeps for the worker (the Dekker pair with the
    // positions: each side stores its flag with a full fence, then reads the other's position)
    [NonState] int _workerSleeping, _emuWaiting;
    // the position the sleeping emulation thread waits for (written before _emuWaiting): the worker wakes it only there, not
    // after every command (a wake-up per command cost the worker an eighth of its time in Ocarina of Time)
    [NonState] long _waitPos;
    [NonState] readonly object _lock = new();
    [NonState] Thread? _worker;
    /// <summary>The worker and the helper end (<see cref="StopWorkers"/>).</summary>
    [NonState] volatile bool _stopping;

    /// <summary>Draws what was sent, then ends the worker and helper threads (a console that is thrown away: a movie render's
    /// copy). The RDP draws on the calling thread after this.</summary>
    public void StopWorkers()
    {
        WaitIdle();
        Threaded = false;
        _stopping = true;
        lock (_lock) Monitor.PulseAll(_lock);
        lock (_helperLock) Monitor.PulseAll(_helperLock);
    }

    void Submit(ReadOnlySpan<ulong> cmd)
    {
        if (!Threaded)
        {
            long t0 = global::System.Diagnostics.Stopwatch.GetTimestamp();
            Execute(cmd);
            Ticks += global::System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            return;
        }
        // the ring is bounded: the emulation thread waits for room
        if (QueueWords - (_tail - Volatile.Read(ref _head)) < cmd.Length)
        {
            Publish();
            WaitUntil(_tail + cmd.Length - QueueWords);
        }
        for (int i = 0; i < cmd.Length; i++) _queue[(_tail + i) & (QueueWords - 1)] = cmd[i];
        _tail += cmd.Length;
        MarkPages(cmd, _tail);
    }

    /// <summary>Hands the commands sent so far to the worker (the end of a fetch).</summary>
    void Publish()
    {
        if (_published == _tail) return;
        if (_worker == null)
        {
            _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "N64 RDP", Priority = ThreadPriority.BelowNormal };
            _worker.Start();
        }
        Interlocked.Exchange(ref _published, _tail);
        if (Volatile.Read(ref _workerSleeping) != 0) lock (_lock) Monitor.PulseAll(_lock);
    }

    /// <summary>Waits until the worker has drawn every command sent.</summary>
    public void WaitIdle()
    {
        if (_worker == null) return;
        Publish();
        WaitUntil(_tail);
    }

    /// <summary>Waits until the worker has finished the commands up to word position <paramref name="pos"/>.</summary>
    void WaitUntil(long pos)
    {
        if (Volatile.Read(ref _head) >= pos) { _fence.Retired = Volatile.Read(ref _head); return; }
        long t0 = global::System.Diagnostics.Stopwatch.GetTimestamp();
        var spin = new SpinWait();
        while (Volatile.Read(ref _head) < pos && spin.Count < 40) spin.SpinOnce(-1);
        if (Volatile.Read(ref _head) < pos)
        {
            lock (_lock)
            {
                _waitPos = pos;
                Interlocked.Exchange(ref _emuWaiting, 1);
                while (Volatile.Read(ref _head) < pos) Monitor.Wait(_lock);
                _emuWaiting = 0;
            }
        }
        _fence.Retired = Volatile.Read(ref _head);
        WaitTicks += global::System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        Waits++;
    }

    void WorkerLoop()
    {
        var cmd = new ulong[44];
        long head = Volatile.Read(ref _head);
        while (true)
        {
            long end = Volatile.Read(ref _published);
            if (head == end)
            {
                lock (_lock)
                {
                    Interlocked.Exchange(ref _workerSleeping, 1);
                    while (Volatile.Read(ref _published) == head && !_stopping) Monitor.Wait(_lock);
                    _workerSleeping = 0;
                }
                if (_stopping) return;
                continue;
            }
            if (WorkerDelayMs > 0) Thread.Sleep(WorkerDelayMs);
            long t0 = global::System.Diagnostics.Stopwatch.GetTimestamp();
            while (head < end)
            {
                int op = (int)(_queue[head & (QueueWords - 1)] >> 56) & 0x3F;
                int n = CommandLength(op);
                for (int i = 0; i < n; i++) cmd[i] = _queue[(head + i) & (QueueWords - 1)];
                Execute(cmd.AsSpan(0, n));
                head += n;
                Interlocked.Exchange(ref _head, head);
                if (Volatile.Read(ref _emuWaiting) != 0 && head >= Volatile.Read(ref _waitPos)) lock (_lock) Monitor.PulseAll(_lock);
            }
            Ticks += global::System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }
    }
}
