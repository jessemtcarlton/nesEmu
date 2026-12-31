using System.Buffers.Binary;

namespace N64Core;

/// <summary>
/// The RDP: its command registers (DPC_START / END / CURRENT / STATUS, the clock and busy counters), the command fetch from
/// RDRAM or, with XBUS set, from the RSP's DMEM, and the rasteriser (<c>Rdp.Commands.cs</c>, <c>Rdp.Raster.cs</c>). Whole
/// commands go to a worker thread through a bounded ring of command words, so the rasteriser runs beside the CPU
/// (docs/site/feasibility.md); the emulation thread waits for it at SYNC_FULL (before raising the DP interrupt), before the VI
/// makes a picture and before a save state, so what the game sees does not depend on the worker's timing.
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
    /// <summary>The time the emulation thread waited for the worker, in Stopwatch ticks (the speed report).</summary>
    [NonState] public long WaitTicks;

    [NonState] readonly N64 _m;

    /// <summary>Run the rasteriser on its own thread (off: on the emulation thread, for tests).</summary>
    [NonState] public bool Threaded = true;

    internal Rdp(N64 m)
    {
        _m = m;
        _ram = m.Rdram;
    }

    public void Reset()
    {
        WaitIdle();
        Start = End = Current = 0;
        Status = 0x80;
        StartValid = false;
        PartialCount = 0;
        ResetRenderer();
    }

    internal void AfterStateLoad() => WaitIdle();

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
                if (StartValid)
                {
                    Current = Start;
                    StartValid = false;
                }
                Fetch();
                break;
            case 3:
                if ((v & 0x01) != 0) Status &= ~1u;
                if ((v & 0x02) != 0) Status |= 1;
                if ((v & 0x04) != 0) Status &= ~2u;
                if ((v & 0x08) != 0) Status |= 2;
                if ((v & 0x10) != 0) Status &= ~4u;
                if ((v & 0x20) != 0) Status |= 4;
                break;
        }
    }

    /// <summary>Reads the commands from CURRENT to END and sends the complete ones on.</summary>
    void Fetch()
    {
        bool xbus = (Status & 1) != 0;
        int guard = 0;
        while (Current < End && guard++ < 0x40000)
        {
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
                // SYNC_FULL: everything before it is drawn, then the DP interrupt
                FullSyncs++;
                WaitIdle();
                _m.Schedule(N64.EvDp, _m.Cycles + 500);
            }
        }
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
    [NonState] int _head, _tail; // read and write positions, under _lock
    [NonState] bool _working;
    [NonState] readonly object _lock = new();
    [NonState] Thread? _worker;

    void Submit(ReadOnlySpan<ulong> cmd)
    {
        if (!Threaded)
        {
            long t0 = global::System.Diagnostics.Stopwatch.GetTimestamp();
            Execute(cmd);
            Ticks += global::System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            return;
        }
        lock (_lock)
        {
            // the ring is bounded: the emulation thread waits for room
            while (QueueWords - (_tail - _head) < cmd.Length) Monitor.Wait(_lock);
            for (int i = 0; i < cmd.Length; i++) _queue[(_tail + i) & (QueueWords - 1)] = cmd[i];
            _tail += cmd.Length;
            if (_worker == null)
            {
                _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "N64 RDP", Priority = ThreadPriority.BelowNormal };
                _worker.Start();
            }
            Monitor.PulseAll(_lock);
        }
    }

    /// <summary>Waits until the worker has drawn every command sent.</summary>
    public void WaitIdle()
    {
        if (_worker == null) return;
        long t0 = global::System.Diagnostics.Stopwatch.GetTimestamp();
        lock (_lock)
        {
            while (_head != _tail || _working) Monitor.Wait(_lock);
        }
        WaitTicks += global::System.Diagnostics.Stopwatch.GetTimestamp() - t0;
    }

    void WorkerLoop()
    {
        var cmd = new ulong[44];
        while (true)
        {
            int n;
            lock (_lock)
            {
                while (_head == _tail) { _working = false; Monitor.PulseAll(_lock); Monitor.Wait(_lock); }
                _working = true;
                int op = (int)(_queue[_head & (QueueWords - 1)] >> 56) & 0x3F;
                n = CommandLength(op);
                for (int i = 0; i < n; i++) cmd[i] = _queue[(_head + i) & (QueueWords - 1)];
                _head += n;
                Monitor.PulseAll(_lock);
            }
            long t0 = global::System.Diagnostics.Stopwatch.GetTimestamp();
            Execute(cmd.AsSpan(0, n));
            Ticks += global::System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }
    }
}
