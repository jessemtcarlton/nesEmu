namespace GbaCore;

/// <summary>
/// The memory side of the ARM7TDMI for a test harness (the single-step tests): reads and writes with their width and whether the
/// access is sequential, code fetches, and internal cycles. The console itself does not go through this interface (the CPU calls
/// <see cref="Gba"/> directly, which is faster); <see cref="Arm7.TestBus"/> switches a CPU over to it.
/// </summary>
public interface IArmBus
{
    /// <summary>Reads <paramref name="size"/> bytes (1, 2 or 4) at an address (aligned to the size by the caller).</summary>
    uint Read(uint address, int size, bool sequential, bool code);
    /// <summary>Writes <paramref name="size"/> bytes (1, 2 or 4).</summary>
    void Write(uint address, int size, uint value, bool sequential);
    /// <summary>One internal (I) cycle.</summary>
    void Idle();
}
