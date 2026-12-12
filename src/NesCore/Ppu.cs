namespace NesCore;

/// <summary>
/// Ricoh 2C02 PPU. STUB — to be implemented by the PPU agent.
/// CONTRACT:
///  * Step() advances exactly one PPU dot (341 dots x 262 scanlines, odd-frame skip when rendering).
///  * Memory: pattern tables + nametables via _nes.Mapper.PpuRead/PpuWrite ($0000-$3EFF), palette RAM internal.
///  * FrameCount increments when a frame is complete (at the start of vblank, scanline 241 dot 1).
/// </summary>
public sealed class Ppu
{
    readonly Nes _nes;

    public const int Width = 256, Height = 240;
    /// <summary>Output image, ARGB32 (0xFFRRGGBB), row-major 256x240.</summary>
    public readonly uint[] FrameBuffer = new uint[Width * Height];
    public long FrameCount;
    public int Scanline, Dot;

    public readonly byte[] Oam = new byte[256];
    public readonly byte[] PaletteRam = new byte[32];

    // Registers / internal state exposed for debuggers
    public byte Ctrl, Mask, Status;
    public ushort V, T;
    public byte FineX;
    public bool W;

    public Ppu(Nes nes) { _nes = nes; }

    public void Reset(bool hard) { Scanline = 0; Dot = 0; }

    public void Step()
    {
        if (++Dot > 340)
        {
            Dot = 0;
            if (++Scanline > 261) Scanline = 0;
        }
        if (Scanline == 241 && Dot == 1) FrameCount++;
    }

    /// <summary>NMI output (level): vblank flag && NMI enable. CPU edge-detects.</summary>
    public bool NmiLine => false;

    public byte ReadRegister(ushort addr) => 0;
    public void WriteRegister(ushort addr, byte value) { }
    /// <summary>Side-effect-free register read for debuggers.</summary>
    public byte PeekRegister(ushort addr) => 0;

    /// <summary>Side-effect-free read of PPU address space $0000-$3FFF (viewers).</summary>
    public byte PeekVram(ushort addr)
    {
        addr &= 0x3FFF;
        if (addr >= 0x3F00) return PaletteRam[PaletteIndex(addr)];
        return _nes.Mapper.PpuPeek(addr);
    }

    public static int PaletteIndex(ushort addr)
    {
        int i = addr & 0x1F;
        if ((i & 0x13) == 0x10) i &= 0x0F;
        return i;
    }

    /// <summary>64-entry NTSC system palette, ARGB32.</summary>
    public static readonly uint[] SystemPalette = new uint[64];
}
