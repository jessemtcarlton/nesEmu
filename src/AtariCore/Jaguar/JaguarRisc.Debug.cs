using NesCore;
using NesCore.Inspect.Cpu;

namespace AtariCore;

// The processor debugger's hook in the GPU and the DSP (NesCore.Inspect.Cpu, Jaguar.Debug.cs): called before each instruction but
// not before a jump's delay slot, which Execute runs as part of the jump (a stop there would leave the jump half done in a saved
// state), and on each load and store an instruction makes. Nothing here is state.
public sealed partial class JaguarRisc
{
    /// <summary>The debugger's hook; null when no debugger is open.</summary>
    [NonState] public CpuDebugHook? Debug;

    /// <summary>Where the bank the instructions see starts in <see cref="R"/> (0 or 32).</summary>
    public int Bank => _bank;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    void Watch(uint a, uint v, bool write, int size)
    {
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, (int)v, write, size);
    }

    uint ReadB(uint a) { uint v = LoadByte(a); Watch(a, v, false, 1); return v; }
    uint ReadW(uint a) { uint v = LoadWord(a); Watch(a & ~1u, v, false, 2); return v; }
    uint ReadL(uint a) { uint v = Load32(a); Watch(a & ~3u, v, false, 4); return v; }
    uint ReadP(uint a) { uint v = LoadPhrase(a); Watch(a & ~7u, v, false, 8); return v; }
    void WriteB(uint a, uint v) { Watch(a, v & 0xFF, true, 1); StoreByte(a, v); }
    void WriteW(uint a, uint v) { Watch(a & ~1u, v & 0xFFFF, true, 2); StoreWord(a, v); }
    void WriteL(uint a, uint v) { Watch(a & ~3u, v, true, 4); Store32(a, v); }
    void WriteP(uint a, uint v) { Watch(a & ~7u, v, true, 8); StorePhrase(a, v); }
}
