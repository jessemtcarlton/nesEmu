using M68kCore;

namespace AtariCore;

/// <summary>
/// The Jaguar's address space (Technical Reference Manual, "Memory Map" and "Internal Memory Map"; docs/cleanroom/JAGUAR.md):
/// 2 MB of DRAM at 000000h, the cartridge (ROM1) at 800000h-DFFFFFh, the boot ROM (ROM0) at E00000h, Tom's registers and
/// memories at F00000h, Jerry's at F10000h. Until MEMCON1 is written the boot ROM appears throughout the space ("so the system
/// boots whatever the processor's reset vector"). All data is big-endian (MEMCON2 BIGEND, the 68000's order).
/// </summary>
public sealed partial class Jaguar : IM68kBus
{
    /// <summary>The 2 MB of DRAM.</summary>
    public readonly byte[] Dram = new byte[0x200000];
    /// <summary>MEMCON1 has been written: the boot ROM no longer fills the space.</summary>
    public bool MemoryConfigured;
    /// <summary>A watcher of the 68000's and the RISCs' writes to the vectors (below 400h) and the I/O space (tests' black-box
    /// observation): address, value, size in bytes.</summary>
    [NesCore.NonState] public Action<uint, uint, int>? WriteProbe;
    /// <summary>A watcher of the reads (tests' black-box observation): address, the word there.</summary>
    [NesCore.NonState] public Action<uint, ushort>? ReadProbe;

    // ---------------------------------------------------------------- the 68000's bus (IM68kBus)

    /// <summary>A 68000 byte read.</summary>
    public byte Read8(uint a)
    {
        a &= 0xFFFFFF;
        if (ReadProbe is { } probe) probe(a, Read16Raw(a & 0xFFFFFE));
        if (a < 0x800000 && MemoryConfigured) return Dram[a & 0x1FFFFF];
        ushort w = Read16(a & 0xFFFFFE);
        return (byte)((a & 1) == 0 ? w >> 8 : w);
    }

    /// <summary>A 16-bit read at an even address (any bus master).</summary>
    public ushort Read16(uint a)
    {
        a &= 0xFFFFFE;
        if (ReadProbe is { } probe) { ushort v = Read16Raw(a); probe(a, v); return v; }
        return Read16Raw(a);
    }

    ushort Read16Raw(uint a)
    {
        if (!MemoryConfigured) return BootWord(a & 0x1FFFFF);
        if (a < 0x800000) { int i = (int)(a & 0x1FFFFF); return (ushort)(Dram[i] << 8 | Dram[i + 1]); }
        if (a < 0xE00000) return CartWord(a - 0x800000);
        if (a < 0xF00000) return BootWord(a & 0x1FFFF);
        if (a < 0xF10000) return Tom.Read16(a);
        if (a < 0xF20000) return Jerry.Read16(a);
        return 0xFFFF;
    }

    /// <summary>A byte write.</summary>
    public void Write8(uint a, byte v)
    {
        a &= 0xFFFFFF;
        if (a < 0x800000) { if (MemoryConfigured) Dram[a & 0x1FFFFF] = v; return; }
        if (a < 0xF00000) return;
        // the I/O space is 16 bits wide: a byte write puts the byte on its half (the other half keeps its value where the
        // register can be read; BeamRacer's model)
        ushort old = Read16(a & 0xFFFFFE);
        ushort w = (a & 1) == 0 ? (ushort)(v << 8 | (old & 0xFF)) : (ushort)((old & 0xFF00) | v);
        Write16(a & 0xFFFFFE, w);
    }

    /// <summary>A 16-bit write at an even address.</summary>
    public void Write16(uint a, ushort v)
    {
        a &= 0xFFFFFE;
        if (WriteProbe is { } probe && (a < 0x400 || a >= 0xF00000)) probe(a, v, 2);
        if (a < 0x800000)
        {
            if (!MemoryConfigured) return;
            int i = (int)(a & 0x1FFFFF);
            Dram[i] = (byte)(v >> 8);
            Dram[i + 1] = (byte)v;
            return;
        }
        if (a < 0xF00000) return;
        if (a < 0xF10000) { Tom.Write16(a, v); return; }
        if (a < 0xF20000) Jerry.Write16(a, v);
    }

    /// <summary>A 32-bit read by a 32- or 64-bit master (the RISCs, the blitter, the Object Processor).</summary>
    public uint Read32(uint a)
    {
        a &= 0xFFFFFC;
        if (a < 0x800000 && MemoryConfigured)
        {
            int i = (int)(a & 0x1FFFFF);
            return (uint)(Dram[i] << 24 | Dram[i + 1] << 16 | Dram[i + 2] << 8 | Dram[i + 3]);
        }
        if (a >= 0xF00000 && a < 0xF20000) return a < 0xF10000 ? Tom.Read32(a) : Jerry.Read32(a);
        return (uint)Read16(a) << 16 | Read16(a + 2);
    }

    /// <summary>A 32-bit write by a 32- or 64-bit master.</summary>
    public void Write32(uint a, uint v)
    {
        a &= 0xFFFFFC;
        if (WriteProbe is { } probe && (a < 0x400 || a >= 0xF00000)) probe(a, v, 4);
        if (a < 0x800000)
        {
            if (!MemoryConfigured) return;
            int i = (int)(a & 0x1FFFFF);
            Dram[i] = (byte)(v >> 24);
            Dram[i + 1] = (byte)(v >> 16);
            Dram[i + 2] = (byte)(v >> 8);
            Dram[i + 3] = (byte)v;
            return;
        }
        if (a < 0xF00000) return;
        if (a < 0xF10000) { Tom.Write32(a, v); return; }
        if (a < 0xF20000) Jerry.Write32(a, v);
    }

    /// <summary>A 64-bit read (the blitter, the Object Processor): the phrase at an 8-byte boundary, big-endian.</summary>
    public ulong Read64(uint a)
    {
        a &= 0xFFFFF8;
        if (a < 0x800000 && MemoryConfigured)
        {
            int i = (int)(a & 0x1FFFFF);
            return System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(Dram.AsSpan(i, 8));
        }
        if (a >= 0x800000 && a < 0xE00000)
        {
            long off = (a - 0x800000) & _cartMask;
            if (off + 8 <= _cart.Length) return System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(_cart.AsSpan((int)off, 8));
        }
        return (ulong)Read32(a) << 32 | Read32(a + 4);
    }

    /// <summary>A 64-bit write.</summary>
    public void Write64(uint a, ulong v)
    {
        a &= 0xFFFFF8;
        if (a < 0x800000)
        {
            if (!MemoryConfigured) return;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(Dram.AsSpan((int)(a & 0x1FFFFF), 8), v);
            return;
        }
        Write32(a, (uint)(v >> 32));
        Write32(a + 4, (uint)v);
    }

    /// <summary>A word of the cartridge. A cartridge answers through the whole 6 MB window with only the address lines it needs:
    /// a 2 MB one repeats every 2 MB (the image's size rounded up to a power of two; BeamRacer's reading of the cartridge port,
    /// unverified). Flip Out! checks a pointer against a value it reads 2 MB above its own copy.</summary>
    ushort CartWord(uint off)
    {
        off &= _cartMask;
        return off + 1 < (uint)_cart.Length ? (ushort)(_cart[off] << 8 | _cart[off + 1]) : (ushort)0xFFFF;
    }

    /// <summary>The cartridge's address mask: its size rounded up to a power of two, less one.</summary>
    [NesCore.NonState] uint _cartMask = 0x7FFFFF;

    ushort BootWord(uint off)
    {
        byte[] rom = _bootRom;
        off &= (uint)(rom.Length - 1);
        return (ushort)(rom[off] << 8 | rom[off + 1]);
    }

    /// <summary>The 68000's interrupt acknowledge: Tom answers with vector 64 (BeamRacer's reading of how games install their
    /// handler at 100h; docs/cleanroom/JAGUAR.md).</summary>
    public int InterruptAck(int level) => 64;

    /// <summary>The RESET instruction: nothing else on the Jaguar's bus listens (unverified).</summary>
    public void ResetDevices() { }

    // ---------------------------------------------------------------- the RISCs' local buses

    /// <summary>A 32-bit read of a RISC's own local space (its registers, the blitter's for the GPU, Jerry's DSP-space
    /// peripherals for the DSP).</summary>
    public uint ReadLocal32(JaguarRisc cpu, uint a) => cpu.IsDsp ? Jerry.Read32(a) : Tom.Read32(a);

    /// <summary>A 32-bit write of a RISC's own local space.</summary>
    public void WriteLocal32(JaguarRisc cpu, uint a, uint v)
    {
        if (cpu.IsDsp) Jerry.Write32(a, v);
        else Tom.Write32(a, v);
    }
}
