using NesCore;

namespace MsxCore;

/// <summary>
/// Something that sits in an MSX slot (or subslot) and answers the memory accesses of the pages that select it: RAM, a ROM, a
/// cartridge with its mapper, a disk interface. Addresses are the CPU's (0000h-FFFFh); a device decodes them itself.
/// </summary>
public abstract class MsxSlotDevice
{
    /// <summary>A read with side effects.</summary>
    public virtual byte Read(ushort address) => 0xFF;
    /// <summary>A write.</summary>
    public virtual void Write(ushort address, byte value) { }
    /// <summary>A read without side effects (debuggers, RAM search, the BIOS's slot scans).</summary>
    public virtual byte Peek(ushort address) => Read(address);
    /// <summary>The machine's /RESET.</summary>
    public virtual void Reset() { }
    /// <summary>Power on (RAM cleared, banks at their power-on values).</summary>
    public virtual void PowerOn() => Reset();
    /// <summary>Battery-backed memory, or null.</summary>
    public virtual byte[]? Sram => null;
    /// <summary>Advances the device's sound by 32 CPU cycles and returns its output (0 when it has none).</summary>
    public virtual float SoundTick() => 0;
    /// <summary>The device makes sound (the machine calls <see cref="SoundTick"/> only for these).</summary>
    public virtual bool HasSound => false;
}

/// <summary>An empty slot: reads FFh (the pull-ups of the data bus).</summary>
public sealed class EmptySlot : MsxSlotDevice
{
    /// <summary>The one empty slot (it holds nothing).</summary>
    public static readonly EmptySlot Instance = new();
}

/// <summary>Plain RAM covering the pages from <see cref="First"/> (16 KB pages; the MSX1's 64 KB is all four).</summary>
public sealed class MsxRam : MsxSlotDevice
{
    public readonly byte[] Data;
    /// <summary>First address the RAM answers.</summary>
    public readonly int First;

    public MsxRam(int kilobytes)
    {
        Data = new byte[kilobytes * 1024];
        First = 0x10000 - Data.Length;
    }

    public override byte Read(ushort address) => address >= First ? Data[address - First] : (byte)0xFF;
    public override void Write(ushort address, byte value) { if (address >= First) Data[address - First] = value; }

    public override void PowerOn()
    {
        // RAM chips power on in no fixed state; a fixed pattern keeps runs repeatable
        Array.Fill(Data, (byte)0xFF);
    }
}

/// <summary>
/// The MSX2 memory mapper (MSX2 Technical Handbook, "memory mapper"): RAM in 16 KB segments, page n showing the segment written
/// to I/O port FCh + n. Reading a port returns the segment with the unused high bits set.
/// </summary>
public sealed class MsxMapperRam : MsxSlotDevice
{
    public readonly byte[] Data;
    /// <summary>The segment each page shows (ports FCh-FFh).</summary>
    public readonly byte[] Segment = new byte[4];
    readonly int _mask;

    public MsxMapperRam(int kilobytes)
    {
        Data = new byte[kilobytes * 1024];
        _mask = kilobytes / 16 - 1;
    }

    /// <summary>Segments in the mapper.</summary>
    public int Segments => _mask + 1;

    int Offset(ushort a) => (Segment[a >> 14] & _mask) << 14 | (a & 0x3FFF);
    public override byte Read(ushort address) => Data[Offset(address)];
    public override void Write(ushort address, byte value) => Data[Offset(address)] = value;

    /// <summary>A write to port FCh-FFh.</summary>
    public void WritePort(int page, byte value) => Segment[page & 3] = value;
    /// <summary>A read of port FCh-FFh.</summary>
    public byte ReadPort(int page) => (byte)(Segment[page & 3] | ~_mask);

    public override void Reset()
    {
        // the documented power-on segments: page 0 = 3, 1 = 2, 2 = 1, 3 = 0
        for (int p = 0; p < 4; p++) Segment[p] = (byte)(3 - p);
    }

    public override void PowerOn()
    {
        Array.Fill(Data, (byte)0xFF);
        Reset();
    }
}

/// <summary>A fixed ROM image at an address (the BIOS, the SUB-ROM, a plain cartridge's chips); addresses outside it read FFh.</summary>
public class MsxRom : MsxSlotDevice
{
    [NonState] protected byte[] Image;
    [NonState] protected int Base;

    public MsxRom(byte[] image, int baseAddress)
    {
        Image = image ?? throw new ArgumentNullException(nameof(image));
        Base = baseAddress;
    }

    /// <summary>The ROM bytes (states leave them out).</summary>
    public byte[] Data => Image;
    /// <summary>The address of the first byte.</summary>
    public int Address => Base;

    public override byte Read(ushort address)
    {
        int i = address - Base;
        return (uint)i < (uint)Image.Length ? Image[i] : (byte)0xFF;
    }

    /// <summary>Replaces the image (the firmware choice); the same size keeps states valid.</summary>
    public void Replace(byte[] image) => Image = image ?? throw new ArgumentNullException(nameof(image));
}
