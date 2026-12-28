using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;
using NesCore.Systems;

namespace NesEmu.DebugServer;

/// <summary>Why the console stopped, in the words the debug protocols use.</summary>
public enum StopCause
{
    /// <summary>A break request (the IDE's pause, the window's Break).</summary>
    Pause,
    /// <summary>An execute breakpoint.</summary>
    Breakpoint,
    /// <summary>A read or write breakpoint.</summary>
    Data,
    /// <summary>A step finished.</summary>
    Step,
    /// <summary>Something else (an NMI or IRQ break on the NES, a frame step).</summary>
    Other,
}

/// <summary>One breakpoint a server set, as the target keeps it.</summary>
public sealed class TargetBreakpoint
{
    /// <summary>The processor's index.</summary>
    public int Cpu { get; init; }
    public long Start { get; init; }
    public long End { get; init; }
    /// <summary>Exec, read or write.</summary>
    public CpuBreakKind Kind { get; init; }
    /// <summary>Read and write both (a "readWrite" data breakpoint is two of the processor's).</summary>
    public bool Both { get; init; }
    /// <summary>The ROM offset the breakpoint's line or symbol lies at (-1: any bank): a stop there with another bank mapped is not
    /// reported, the console runs on.</summary>
    public long RomOffset { get; init; } = -1;
    /// <summary>The protocol's own number for it.</summary>
    public int Id { get; init; }
    /// <summary>The debugger's objects behind it.</summary>
    internal object[] Handles { get; set; } = [];
}

/// <summary>
/// The console as the debug servers see it, the same for every system: its processors (<see cref="DebugCpu"/>), stop and resume,
/// breakpoints by address with conditions and hit counts, data breakpoints, side-effect-free reads and debugger writes. Two kinds:
/// <see cref="CpuSessionTarget"/> on the processor debugger of the systems other than the NES, <see cref="NesTarget"/> on the NES's
/// own debugger. Every member is called with <see cref="Lock"/> held unless it says otherwise.
/// </summary>
public abstract class DebugTarget
{
    /// <summary>The lock the emulation thread holds while it runs (the host's EmuLock).</summary>
    public abstract object Lock { get; }

    /// <summary>The console's processors, the main one first.</summary>
    public abstract IReadOnlyList<DebugCpu> Cpus { get; }

    /// <summary>The console's memory spaces (for the IDE's memory views).</summary>
    public abstract IReadOnlyList<MemorySpace> Regions { get; }

    /// <summary>The program's symbols and source lines (empty when none were found).</summary>
    public SourceMap Symbols { get; set; } = new();

    /// <summary>False once the debugger behind it was closed (another game, hardcore mode): the servers then open a new one.</summary>
    public abstract bool Alive { get; }

    /// <summary>True while the console is stopped (any thread).</summary>
    public abstract bool Broken { get; }

    /// <summary>Incremented on every stop (any thread).</summary>
    public abstract int StopCount { get; }

    /// <summary>The processor of the last stop.</summary>
    public abstract int StoppedCpu { get; }

    /// <summary>Why it stopped, and in words.</summary>
    public abstract StopCause StopCause { get; }
    public abstract string StopReason { get; }

    /// <summary>The breakpoint of the last stop, or null.</summary>
    public abstract TargetBreakpoint? StoppedBreakpoint { get; }

    /// <summary>Runs on (any thread).</summary>
    public abstract void Continue();

    /// <summary>Stops at the next instruction (any thread).</summary>
    public abstract void Pause();

    public abstract void StepInto(int cpu);
    public abstract void StepOver(int cpu);
    public abstract void StepOut(int cpu);

    /// <summary>Runs while <paramref name="keepGoing"/> holds, asked at each instruction of <paramref name="cpu"/> (on the emulation
    /// thread: it must only read).</summary>
    public abstract void StepUntil(int cpu, Func<bool> keepGoing);

    /// <summary>Waits up to <paramref name="ms"/> for a stop (any thread, without the lock); true when stopped.</summary>
    public abstract bool WaitForStop(int ms);

    /// <summary>Adds a breakpoint. Throws <see cref="FormatException"/> for a condition it cannot read.</summary>
    public abstract TargetBreakpoint Add(int cpu, CpuBreakKind kind, long start, long end, bool both, string? condition, int hitCount, long romOffset, int id);

    /// <summary>Removes a breakpoint <see cref="Add"/> made.</summary>
    public abstract void Remove(TargetBreakpoint bp);

    /// <summary>Times <paramref name="bp"/> was met with its condition holding.</summary>
    public abstract int Hits(TargetBreakpoint bp);

    /// <summary>The ROM offset at an address now (-1: not banked ROM).</summary>
    public virtual long RomOffsetOf(int cpu, long address) => -1;

    /// <summary>Writes memory as a debugger does (no side effects where possible); false when the processor's space cannot be
    /// written that way.</summary>
    public abstract bool WriteMemory(int cpu, long address, ReadOnlySpan<byte> data);

    /// <summary>Strict mode and the profiler: see every instruction (null: none).</summary>
    public abstract ICpuObserver? Observer { get; set; }

    /// <summary>Gives the debugger back (the console runs on). Any thread, without the lock.</summary>
    public abstract void Release();

    /// <summary>The bus space of the main processor, for writes.</summary>
    protected static MemorySpace? Bus(IReadOnlyList<MemorySpace> regions)
    {
        foreach (var r in regions) if (r.Kind == MemoryKind.Bus) return r;
        return null;
    }
}
