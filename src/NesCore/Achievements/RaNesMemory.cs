namespace NesCore.Achievements;

/// <summary>
/// The RetroAchievements view of NES memory (rcheevos rc_consoleinfo.c, RC_CONSOLE_NINTENDO; 0x10000 bytes):
/// $0000-$07FF system RAM, $0800-$1FFF its mirrors, $2000-$401F PPU/APU/I-O registers (read as 0 here: reading them has
/// side effects on real hardware and RA sets do not use them), $4020-$5FFF cartridge space, $6000-$7FFF cartridge RAM,
/// $8000-$FFFF cartridge ROM. Every read is side-effect free (<see cref="Mapper.CpuPeek"/>).
/// </summary>
public static class RaNesMemory
{
    public const uint Size = 0x10000;

    public static byte Read(Nes nes, uint address)
    {
        if (address < 0x2000) return nes.Ram[address & 0x7FF];
        if (address < 0x4020 || address >= Size || nes.Cart == null) return 0;

        int v = nes.Mapper.CpuPeek((ushort)address);
        if (v >= 0) return (byte)v;

        // $6000-$7FFF with the RAM disabled/unmapped on the bus: emulators that expose cartridge RAM to rcheevos
        // expose the RAM itself, so read the backing store rather than open bus.
        if (address >= 0x6000 && address < 0x8000)
        {
            var ram = nes.Mapper.SaveRam;
            if (ram != null && ram.Length > 0) return ram[(address - 0x6000) % (uint)ram.Length];
        }
        return 0;
    }

    /// <summary>rc_read_memory_func_t: reads up to <paramref name="numBytes"/> bytes; returns how many were in range.</summary>
    public static uint Read(Nes nes, uint address, Span<byte> buffer, uint numBytes)
    {
        if (address >= Size) return 0;
        if (numBytes > Size - address) numBytes = Size - address;
        for (uint i = 0; i < numBytes; i++)
            buffer[(int)i] = Read(nes, address + i);
        return numBytes;
    }
}
