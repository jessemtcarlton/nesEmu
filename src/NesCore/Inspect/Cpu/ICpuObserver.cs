namespace NesCore.Inspect.Cpu;

/// <summary>
/// Watches a console's processors through their debugger hooks without stopping them: the strict-hardware checks and the cycle
/// profiler (<see cref="CpuDebugSession.Observer"/>). Called on the emulation thread inside the instruction loop, so it must not
/// allocate per call, take locks or throw.
/// </summary>
public interface ICpuObserver
{
    /// <summary>True when <see cref="Access"/> should be called (it makes every processor report every access).</summary>
    bool WantsAccess { get; }

    /// <summary>Processor <paramref name="index"/> (its place in the core's list) is about to run the instruction at <paramref name="pc"/>.</summary>
    void Exec(int index, DebugCpu cpu, long pc);

    /// <summary>The processor reads or writes <paramref name="address"/>; <paramref name="size"/> is the width in bytes where the
    /// processor reports it (0: not reported).</summary>
    void Access(int index, DebugCpu cpu, long address, int value, bool write, int size);
}
