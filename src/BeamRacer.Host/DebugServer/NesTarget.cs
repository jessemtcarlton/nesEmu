using System.Globalization;
using NesCore;
using NesCore.Inspect.Cpu;
using NesCore.Systems;

namespace NesEmu.DebugServer;

/// <summary>The debug servers' view of the NES, through its own debugger (<see cref="Debugger"/>, shared with the debugger window):
/// one processor, the 6502. A stop ends the frame early and the host's loop waits, rather than parking the emulation thread.</summary>
public sealed class NesTarget : DebugTarget
{
    readonly Nes _nes;
    readonly Debugger _dbg;
    readonly object _lock;
    readonly Action _release;
    readonly List<TargetBreakpoint> _mine = [];
    readonly Dictionary<ushort, int> _execUsers = [];
    bool _released;

    /// <param name="nes">The console.</param>
    /// <param name="debugger">Its debugger, attached.</param>
    /// <param name="emuLock">The lock the emulation thread holds while it runs frames.</param>
    /// <param name="release">Gives the debugger back.</param>
    public NesTarget(Nes nes, Debugger debugger, object emuLock, Action release)
    {
        _nes = nes;
        _dbg = debugger;
        _lock = emuLock;
        _release = release;
    }

    public override object Lock => _lock;
    public override IReadOnlyList<DebugCpu> Cpus => [_dbg.DebugCpu];
    public override IReadOnlyList<MemorySpace> Regions => ((IConsoleCore)_nes).Memory;
    public override bool Alive => !_released && ReferenceEquals(_nes.Debugger, _dbg);
    public override bool Broken => _dbg.Broken;
    public override int StopCount => _dbg.StopCount;
    public override int StoppedCpu => 0;
    public override string StopReason => _dbg.ReasonText;

    public override StopCause StopCause => _dbg.Reason switch
    {
        BreakKind.Breakpoint => StopCause.Breakpoint,
        BreakKind.Watch => StopCause.Data,
        BreakKind.Step or BreakKind.Cursor => StopCause.Step,
        BreakKind.User => StopCause.Pause,
        _ => StopCause.Other,
    };

    public override TargetBreakpoint? StoppedBreakpoint
    {
        get
        {
            if (_dbg.Reason == BreakKind.Breakpoint)
            {
                long pc = _nes.Cpu.PC, rom = RomOffsetOf(0, pc);
                return _mine.FirstOrDefault(t => t.Kind == CpuBreakKind.Exec && t.Start == pc && (t.RomOffset < 0 || rom < 0 || t.RomOffset == rom))
                       ?? _mine.FirstOrDefault(t => t.Kind == CpuBreakKind.Exec && t.Start == pc);
            }
            if (_dbg.Reason == BreakKind.Watch)
            {
                // "Watchpoint: write $0300 = $12"
                string text = _dbg.ReasonText;
                int at = text.IndexOf('$', StringComparison.Ordinal);
                if (at >= 0 && at + 5 <= text.Length && int.TryParse(text.AsSpan(at + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int a))
                    return _mine.FirstOrDefault(t => t.Kind != CpuBreakKind.Exec && a >= t.Start && a <= t.End);
            }
            return null;
        }
    }

    public override void Continue() => _dbg.Continue();
    public override void Pause() => _dbg.RequestBreak();
    public override void StepInto(int cpu) => _dbg.StepInto();
    public override void StepOver(int cpu) => _dbg.StepOver();
    public override void StepOut(int cpu) => _dbg.StepOut();
    public override void StepUntil(int cpu, Func<bool> keepGoing) => _dbg.StepUntil(keepGoing);

    public override bool WaitForStop(int ms)
    {
        long until = Environment.TickCount64 + ms;
        while (!_dbg.Broken)
        {
            if (Environment.TickCount64 >= until) return false;
            Thread.Sleep(1);
        }
        return true;
    }

    public override TargetBreakpoint Add(int cpu, CpuBreakKind kind, long start, long end, bool both, string? condition, int hitCount, long romOffset, int id)
    {
        ushort s = (ushort)Math.Clamp(start, 0, 0xFFFF), e = (ushort)Math.Clamp(end, start, 0xFFFF);
        BreakItem item;
        if (kind == CpuBreakKind.Exec)
        {
            // the NES debugger keeps one breakpoint an address: several of ours (one line in two banks) share it
            var b = _dbg.FindBreakpoint(s) ?? _dbg.AddBreakpoint(s);
            b.Enabled = true;
            _execUsers[s] = _execUsers.GetValueOrDefault(s) + 1;
            item = b;
        }
        else item = _dbg.AddWatchpoint(s, e, both || kind == CpuBreakKind.Read, both || kind == CpuBreakKind.Write);
        try
        {
            _dbg.SetCondition(item, condition ?? "");
        }
        catch (ExprException ex)
        {
            Drop(kind, s, item);
            throw new FormatException(ex.Message, ex);
        }
        item.BreakAfter = Math.Max(0, hitCount);
        _dbg.Rebuild();
        var t = new TargetBreakpoint { Cpu = 0, Kind = kind, Start = s, End = e, Both = both, RomOffset = romOffset, Id = id, Handles = [item] };
        _mine.Add(t);
        return t;
    }

    void Drop(CpuBreakKind kind, ushort address, BreakItem item)
    {
        if (kind == CpuBreakKind.Exec)
        {
            int n = _execUsers.GetValueOrDefault(address) - 1;
            if (n <= 0) { _execUsers.Remove(address); _dbg.RemoveBreakpoint(address); }
            else _execUsers[address] = n;
        }
        else if (item is Watchpoint w) _dbg.RemoveWatchpoint(w);
    }

    public override void Remove(TargetBreakpoint bp)
    {
        ArgumentNullException.ThrowIfNull(bp);
        if (!_mine.Remove(bp)) return;
        Drop(bp.Kind, (ushort)bp.Start, (BreakItem)bp.Handles[0]);
    }

    public override int Hits(TargetBreakpoint bp) => bp?.Handles.Length > 0 ? ((BreakItem)bp.Handles[0]).HitCount : 0;

    public override long RomOffsetOf(int cpu, long address) => _nes.RomOffsetOf(cpu, address);

    public override bool WriteMemory(int cpu, long address, ReadOnlySpan<byte> data)
    {
        if (cpu != 0 || address < 0 || address + data.Length > 0x10000) return false;
        for (int i = 0; i < data.Length; i++) _nes.Poke((ushort)(address + i), data[i]);
        return true;
    }

    public override ICpuObserver? Observer
    {
        get => _dbg.Observer;
        set => _dbg.Observer = value;
    }

    public override void Release()
    {
        if (_released) return;
        lock (_lock)
        {
            foreach (var t in _mine.ToArray()) Remove(t);
            _released = true;
        }
        _release();
    }
}
