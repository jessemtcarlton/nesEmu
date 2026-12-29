using M68kCore;
using NesCore;
using NesCore.Inspect.Cpu;

namespace AtariCore;

// The processor debugger's view of the Jaguar (NesCore.Inspect.Cpu): the 68000, the GPU and the DSP, all at the 24-bit addresses
// of the shared bus; the cartridge at 800000h-DFFFFFh for the code/data logger; the frame and the display line the machine is
// on. The peek reads DRAM, the cartridge and the two processors' local RAMs; the registers read as zero (some change when
// read). Reading these changes nothing.
public sealed partial class Jaguar : ICpuDebugger, ICodeDataMap, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    static readonly string[] RiscRegisters = [.. Enumerable.Range(0, 32).Select(i => "R" + i), "PC", "FLAGS"];

    /// <inheritdoc/>
    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        DebugCpus68k.Of("68000", Cpu, a => DebugPeek((uint)a)),
        Risc("GPU", Gpu, DisasmJaguarRisc.Gpu),
        Risc("DSP", Dsp, DisasmJaguarRisc.Dsp),
    ];

    DebugCpu Risc(string name, JaguarRisc c, IDisassembler disasm) =>
        new DebugCpuOf(name, disasm, 24, RiscRegisters,
            i => i < 32 ? c.R[c.Bank + i] : i == 32 ? c.Pc : c.Flags,
            () => c.Pc & 0xFFFFFF, () => c.R[c.Bank + 31], () => c.Clock, a => DebugPeek((uint)a), h => c.Debug = h,
            flags: () => (c.Running ? "go " : "stopped ") + DebugCpuOf.Flags((int)(c.N << 2 | c.C << 1 | c.Z), "ncz") + (c.Imask ? " I" : ""),
            digits: [.. Enumerable.Repeat(8, 34)],
            // the registers of the bank the instructions see; PC and FLAGS go through the processor's own logic
            setRegister: (i, v) =>
            {
                if (i >= 32) return false;
                c.R[c.Bank + i] = (uint)v;
                return true;
            });

    /// <summary>A byte of the shared bus at <paramref name="a"/> without side effects.</summary>
    internal byte DebugPeek(uint a)
    {
        a &= 0xFFFFFF;
        if (a < 0x800000) return MemoryConfigured ? Dram[a & 0x1FFFFF] : (byte)0;
        if (a < 0xE00000)
        {
            uint off = (a - 0x800000) & _cartMask;
            return off < (uint)_cart.Length ? _cart[off] : (byte)0xFF;
        }
        if (a < 0xF00000) { byte[] rom = _bootRom; return rom[a & (uint)(rom.Length - 1)]; }
        if (a is >= 0xF03000 and < 0xF04000) return LocalByte(Gpu.Ram, a - 0xF03000);
        if (a is >= 0xF1B000 and < 0xF1D000) return LocalByte(Dsp.Ram, a - 0xF1B000);
        return 0;
    }

    static byte LocalByte(uint[] ram, uint off) => (uint)(off >> 2) < (uint)ram.Length ? (byte)(ram[off >> 2] >> (int)(24 - 8 * (off & 3))) : (byte)0;

    long ICodeDataMap.CdlRomLength => _cart.Length;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address)
    {
        uint a = (uint)address & 0xFFFFFF;
        if (a is < 0x800000 or >= 0xE00000) return -1;
        uint off = (a - 0x800000) & _cartMask;
        return off < (uint)_cart.Length ? off : -1;
    }

    long IDebugRaster.DebugFrame => Frame;
    int IDebugRaster.DebugScanline => Line;
}
