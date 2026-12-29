using NesCore;
using NesCore.Inspect.Cpu;

namespace X86Core;

// The processor debugger's hooks in the 386 (NesCore.Inspect.Cpu, FmTowns.Debug.cs): before each instruction at its linear address
// (CS base + EIP), and at each physical read and write (as the Lua hooks see them: page-table walks included; the same addresses
// as linear while paging is off). The peek reads linear addresses through the page tables without setting their accessed bits
// and without touching the I/O bus. Nothing here is state.
public sealed partial class Cpu386
{
    /// <summary>The debugger's hook; null when no debugger is open.</summary>
    [NonState] public CpuDebugHook? Debug;

    [System.Runtime.CompilerServices.MethodImpl(Inline)]
    void Watch(uint a, int v, bool write, int size)
    {
        if (Debug is { WatchesAccess: true } d) d.Access(a, v, write, size);
    }

    /// <summary>The code segment is a 32-bit one (the disassembler's mode bit 0).</summary>
    public bool CodeIs32 => Code32;

    /// <summary>A byte at physical <paramref name="a"/> from memory (0 where the address is on the I/O bus: reading it could
    /// change it).</summary>
    public byte PeekPhysical(uint a)
    {
        var d = _dir[a >> 22];
        if (d == null) return 0;
        ref var p = ref d[(a >> 12) & 1023];
        return p.Mem != null ? p.Mem[p.Offset + (int)(a & 0xFFF)] : (byte)0;
    }

    uint PeekPhysical32(uint a) =>
        (uint)(PeekPhysical(a) | PeekPhysical(a + 1) << 8 | PeekPhysical(a + 2) << 16 | PeekPhysical(a + 3) << 24);

    /// <summary>A byte at linear <paramref name="lin"/> (through the page tables while paging is on; 0 where a page is not present).</summary>
    public byte PeekLinear(uint lin)
    {
        if (!_paging) return PeekPhysical(lin);
        uint pde = PeekPhysical32((Cr3 & 0xFFFFF000) | ((lin >> 20) & 0xFFC));
        if ((pde & 1) == 0) return 0;
        uint pte = PeekPhysical32((pde & 0xFFFFF000) | ((lin >> 10) & 0xFFC));
        return (pte & 1) == 0 ? (byte)0 : PeekPhysical((pte & 0xFFFFF000) | (lin & 0xFFF));
    }
}
