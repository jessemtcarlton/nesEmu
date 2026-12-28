using NesCore.Inspect.Cpu;

namespace NesCore.Inspect.Strict;

/// <summary>Two observers on one session (strict mode and the profiler at once).</summary>
public sealed class ObserverPair(ICpuObserver first, ICpuObserver second) : ICpuObserver
{
    public bool WantsAccess => first.WantsAccess || second.WantsAccess;

    public void Exec(int index, DebugCpu cpu, long pc) { first.Exec(index, cpu, pc); second.Exec(index, cpu, pc); }

    public void Access(int index, DebugCpu cpu, long address, int value, bool write, int size)
    {
        if (first.WantsAccess) first.Access(index, cpu, address, value, write, size);
        if (second.WantsAccess) second.Access(index, cpu, address, value, write, size);
    }

    /// <summary>The observer made of <paramref name="a"/> and <paramref name="b"/>, either of which may be null.</summary>
    public static ICpuObserver? Of(ICpuObserver? a, ICpuObserver? b) => a == null ? b : b == null ? a : new ObserverPair(a, b);
}
