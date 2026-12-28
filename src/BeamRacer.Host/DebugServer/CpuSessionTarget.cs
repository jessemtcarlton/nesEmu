using NesCore.Inspect.Cpu;
using NesCore.Systems;

namespace NesEmu.DebugServer;

/// <summary>The debug servers' view of a console with the processor debugger (<see cref="CpuDebugSession"/>): every system the
/// debugger has except the NES.</summary>
public sealed class CpuSessionTarget : DebugTarget
{
    readonly CpuDebugSession _session;
    readonly IConsoleCore _core;
    readonly Action _release;
    readonly List<TargetBreakpoint> _mine = [];
    bool _released;

    /// <param name="session">The open session (the host's, shared with the debugger window).</param>
    /// <param name="core">The console.</param>
    /// <param name="release">Gives the session back (the host closes it when nothing else holds it).</param>
    public CpuSessionTarget(CpuDebugSession session, IConsoleCore core, Action release)
    {
        _session = session;
        _core = core;
        _release = release;
    }

    /// <summary>The session behind the target.</summary>
    public CpuDebugSession Session => _session;

    public override object Lock => _session.Lock;
    public override IReadOnlyList<DebugCpu> Cpus => [.. _session.Hooks.Select(h => h.Cpu)];
    public override IReadOnlyList<MemorySpace> Regions => _core.Memory;
    public override bool Alive => !_released && !_session.Released;
    public override bool Broken => _session.Broken;
    public override int StopCount => _session.StopCount;
    public override int StoppedCpu => _session.StoppedOn?.Index ?? 0;
    public override string StopReason => _session.Reason;

    public override StopCause StopCause
    {
        get
        {
            var b = _session.StoppedBreakpoint;
            if (b != null) return b.Kind == CpuBreakKind.Exec ? StopCause.Breakpoint : StopCause.Data;
            return _session.Reason switch { "step" => StopCause.Step, "break" => StopCause.Pause, _ => StopCause.Other };
        }
    }

    public override TargetBreakpoint? StoppedBreakpoint
    {
        get
        {
            var b = _session.StoppedBreakpoint;
            if (b == null) return null;
            foreach (var t in _mine) if (t.Handles.Contains(b)) return t;
            return null;
        }
    }

    CpuDebugHook Hook(int cpu) => _session.Hooks[Math.Clamp(cpu, 0, _session.Hooks.Count - 1)];

    public override void Continue() => _session.Continue();
    public override void Pause() => _session.RequestBreak();
    public override void StepInto(int cpu) => _session.StepInto(Hook(cpu));
    public override void StepOver(int cpu) => _session.StepOver(Hook(cpu));
    public override void StepOut(int cpu) => _session.StepOut(Hook(cpu));
    public override void StepUntil(int cpu, Func<bool> keepGoing) => _session.StepUntil(Hook(cpu), keepGoing);
    public override bool WaitForStop(int ms) => _session.WaitForStop(ms);

    public override TargetBreakpoint Add(int cpu, CpuBreakKind kind, long start, long end, bool both, string? condition, int hitCount, long romOffset, int id)
    {
        var hook = Hook(cpu);
        var symbols = Symbols;
        CpuBreakKind[] kinds = kind == CpuBreakKind.Exec ? [CpuBreakKind.Exec] : both ? [CpuBreakKind.Read, CpuBreakKind.Write] : [kind];
        var handles = new List<object>();
        try
        {
            foreach (var k in kinds)
            {
                var b = hook.Add(k, start, end);
                handles.Add(b);
                b.Owner = "ide";
                b.BreakAfter = Math.Max(0, hitCount);
                b.SetCondition(condition, symbols.Resolve);
            }
        }
        catch (FormatException)
        {
            foreach (var h in handles) hook.Remove((CpuBreakpoint)h);
            throw;
        }
        hook.Rebuild();
        var t = new TargetBreakpoint { Cpu = hook.Index, Kind = kind, Start = start, End = end, Both = both, RomOffset = romOffset, Id = id, Handles = [.. handles] };
        _mine.Add(t);
        return t;
    }

    public override void Remove(TargetBreakpoint bp)
    {
        ArgumentNullException.ThrowIfNull(bp);
        var hook = Hook(bp.Cpu);
        foreach (var h in bp.Handles) hook.Remove((CpuBreakpoint)h);
        _mine.Remove(bp);
    }

    public override int Hits(TargetBreakpoint bp) => bp?.Handles.Sum(h => ((CpuBreakpoint)h).Passes) ?? 0;

    public override long RomOffsetOf(int cpu, long address) => _core is IRomMapping m ? m.RomOffsetOf(cpu, address) : -1;

    public override bool WriteMemory(int cpu, long address, ReadOnlySpan<byte> data)
    {
        if (cpu != 0) return false; // the other processors' spaces have no debugger write
        var bus = Bus(_core.Memory);
        if (bus == null || !bus.CanWrite) return false;
        long offset = address - bus.BaseAddress;
        if (offset < 0 || offset + data.Length > bus.Size) return false;
        bus.PokeBlock((int)offset, data);
        return true;
    }

    public override ICpuObserver? Observer
    {
        get => _session.Observer;
        set => _session.Observer = value;
    }

    public override void Release()
    {
        if (_released) return;
        lock (Lock)
        {
            foreach (var t in _mine.ToArray()) Remove(t);
            _released = true;
        }
        _release();
    }
}
