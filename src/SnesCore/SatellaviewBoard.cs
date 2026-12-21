using System.Text;
using NesCore;

namespace SnesCore;

/// <summary>
/// The Satellaview's BS-X cartridge with a memory pack in its slot (fullsnes "SNES Cart Satellaview"): the MCC memory
/// controller (16 control bits at [bit*10000h+5000h], applied by bit 14), the 1 MiB BIOS ROM, 512 KiB PSRAM, the 32 KiB
/// battery SRAM at 10-17:5000-5FFF (the console's cartridge RAM, saved as the game's battery file) and the memory pack's
/// FLASH, mapped as LoROM or HiROM, as work storage at 60-6F, and with read/write access at C0-FF. The FLASH answers the
/// chip-detection and status commands as a 1 MiB "type 1" pack; programming and erasing are ignored (the pack is kept
/// read-only, so that it need not be part of save states). The satellite receiver (ports 2188h-2199h) is not connected:
/// they read 0, as with no receiver unit.
/// </summary>
public sealed class SatellaviewBoard : SnesBoard
{
    /// <summary>Sizes of the cartridge's memories.</summary>
    public const int BiosSize = 0x100000, PsramSize = 0x80000, SramSize = 0x8000;

    /// <summary>MCC bits (fullsnes "I/O Ports of MCC Memory Controller").</summary>
    internal const int McPsramLow = 1, McHiRom = 2, McPsram60 = 3, McFlash40 = 5, McFlash50 = 6, McBiosLow = 7, McBiosHigh = 8,
        McFlashRead = 12, McFlashWrite = 13, McApply = 14;

    /// <summary>The MCC's value at power on and reset: the BIOS in banks 00-1F and 80-9F, everything else off.</summary>
    internal const ushort McPowerOn = 1 << McBiosLow | 1 << McBiosHigh;

    [NonState] internal byte[] Bios;
    [NonState] internal bool BuiltInBios;
    [NonState] internal readonly byte[] Flash;
    internal readonly byte[] Psram = new byte[PsramSize];
    internal readonly byte[] Sram;
    /// <summary>The BIOS the state was made with (<see cref="NesCore.Systems.IBiosCore.BiosId"/>).</summary>
    internal uint BiosId;
    /// <summary>The MCC's active bits and the bits written since the last "apply".</summary>
    internal ushort Mcc = McPowerOn, MccLatch = McPowerOn;
    /// <summary>FLASH command state: 0 = reading the array, 1 = status, 2 = chip information.</summary>
    byte _flashMode;
    /// <summary>The previous command byte (0x72 then 0x75 selects the chip information).</summary>
    byte _flashLast;

    internal SatellaviewBoard(byte[] bios, bool builtIn, uint biosId, byte[] flash, byte[] sram)
    {
        Bios = bios; BuiltInBios = builtIn; BiosId = biosId; Flash = flash; Sram = sram;
    }

    // ---------------------------------------------------------------- the pack's header

    /// <summary>Offset of a memory pack file's header (fullsnes "Satellaview FLASH File Header": 7FB0h or FFB0h), or -1 when
    /// the image has none: fixed byte 33h at DAh (FFh in files as transmitted, before the BIOS wrote it), map mode 20h/21h/30h/31h at D8h (a cartridge header has its RAM size there,
    /// 0-8), and the checksum complement pair (the file's own, not checked against the content).</summary>
    public static int HeaderOffset(byte[] rom)
    {
        foreach (int h in (ReadOnlySpan<int>)[0x7FB0, 0xFFB0])
        {
            if (rom.Length < h + 0x50) continue;
            int map = rom[h + 0x28];
            if (rom[h + 0x2A] is not (0x33 or 0xFF) || map is not (0x20 or 0x21 or 0x30 or 0x31)) continue;
            if ((map & 1) != (h == 0xFFB0 ? 1 : 0)) continue; // a LoROM file has its header in the first 32 KiB bank
            int comp = rom[h + 0x2C] | rom[h + 0x2D] << 8, sum = rom[h + 0x2E] | rom[h + 0x2F] << 8;
            if ((comp ^ sum) != 0xFFFF) continue;
            return h;
        }
        return -1;
    }

    /// <summary>The file is a program in the BIOS's token language (Program Type 00000100h), which only the original BIOS runs.</summary>
    public static bool IsTokenProgram(byte[] rom, int header) =>
        rom[header + 2] == 0 && rom[header + 3] == 1 && rom[header + 4] == 0 && rom[header + 5] == 0;

    /// <summary>The title in the header (16 bytes; bytes outside ASCII shown as '?').</summary>
    public static string Title(byte[] rom, int header)
    {
        var sb = new StringBuilder(16);
        for (int i = 0; i < 16; i++)
        {
            byte c = rom[header + 0x10 + i];
            sb.Append(c is >= 0x20 and < 0x7F ? (char)c : '?');
        }
        return sb.ToString().Trim();
    }

    /// <summary>The BS-X BIOS cartridge image (its game code "ZBSJ" at 7FB2h).</summary>
    public static bool IsBios(byte[] rom) => rom.Length >= 0x8000 && rom.AsSpan(0x7FB2, 4).SequenceEqual("ZBSJ"u8);

    // ---------------------------------------------------------------- the map

    bool Bit(int n) => (Mcc >> n & 1) != 0;

    /// <summary>The memory and offset a cartridge address reaches under the current MCC bits, or null for open bus.</summary>
    (byte[] Mem, int Offset)? Map(uint address)
    {
        int bank = (int)(address >> 16), a = (int)(address & 0xFFFF);
        if (bank < 0x40 || bank is >= 0x80 and < 0xC0)
        {
            int b = bank & 0x3F;
            if (a < 0x6000) return null;
            if (a < 0x8000) return (Psram, 0x6000 + (a - 0x6000)); // 8 KiB of PSRAM in every bank
            if (b < 0x20 && Bit(bank < 0x80 ? McBiosLow : McBiosHigh)) return (Bios, (b * 0x8000 + (a - 0x8000)) % Bios.Length);
            var mem = Bit(McPsramLow) ? Psram : Flash;
            int off = Bit(McHiRom) ? b * 0x10000 + a : b * 0x8000 + (a - 0x8000);
            return (mem, off % mem.Length);
        }
        if (bank < 0x60)
        {
            var mem = Bit(bank < 0x50 ? McFlash40 : McFlash50) ? Flash : Psram;
            return (mem, ((bank - 0x40) * 0x10000 + a) % mem.Length);
        }
        if (bank < 0x70)
        {
            var mem = Bit(McPsram60) ? Psram : Flash;
            return (mem, ((bank - 0x60) * 0x10000 + a) % mem.Length);
        }
        if (bank < 0x78) return (Psram, (bank - 0x70) * 0x10000 + a);
        if (bank >= 0xC0)
        {
            var mem = Bit(McPsramLow) ? Psram : Flash;
            return (mem, ((bank - 0xC0) * 0x10000 + a) % mem.Length);
        }
        return null;
    }

    public override byte Read(uint address, byte openBus)
    {
        if (Map(address) is not { } m) return openBus;
        if (m.Mem == Flash && _flashMode != 0) return FlashRegister(address);
        return m.Mem[m.Offset];
    }

    public override byte Peek(uint address, byte openBus) => Map(address) is { } m ? m.Mem[m.Offset] : openBus;

    public override void Write(uint address, byte value)
    {
        if (Map(address) is not { } m) return;
        if (m.Mem == Psram) Psram[m.Offset] = value;
        else if (m.Mem == Flash) FlashCommand(value);
    }

    public override void Poke(uint address, byte value)
    {
        if (Map(address) is { } m && m.Mem == Psram) Psram[m.Offset] = value;
    }

    /// <summary>FLASH reads in status or chip-information mode (fullsnes "FLASH Detection"): always ready, and the information
    /// bytes "M", "P", flags 0, type 1 with the pack's size, at FF00h + 2i.</summary>
    byte FlashRegister(uint address)
    {
        if (_flashMode == 1) return 0x80;
        int a = (int)(address & 0xFFFF);
        if (a < 0xFF00 || ((a - 0xFF00) & 1) != 0) return 0x80;
        int sizeCode = 7;
        while ((0x400 << sizeCode) < Flash.Length && sizeCode < 12) sizeCode++;
        return ((a - 0xFF00) >> 1) switch { 0 => 0x4D, 1 => 0x50, 2 => 0x00, 3 => (byte)(0x10 | sizeCode), _ => 0x00 };
    }

    void FlashCommand(byte v)
    {
        switch (v)
        {
            case 0xFF: case 0xF0: _flashMode = 0; break;                     // back to reading the array
            case 0x70: case 0x71: _flashMode = 1; break;                     // status
            case 0x75 when _flashLast == 0x72: _flashMode = 2; break;        // chip information
            case 0xD0: _flashMode = 1; break;                                // start (erase): done at once, ignored
        }
        _flashLast = v;
    }

    // ---------------------------------------------------------------- MCC, SRAM, receiver

    public override byte ReadLow(uint address, byte openBus)
    {
        int bank = (int)(address >> 16) & 0x7F, a = (int)(address & 0xFFFF);
        if (a is < 0x5000 or > 0x5FFF) return openBus;
        if (bank < 0x10) return (byte)((MccLatch >> bank & 1) << 7 | (openBus & 0x7F));
        if (bank < 0x20) return Sram[(bank & 7) * 0x1000 + (a - 0x5000)];
        return openBus;
    }

    public override void WriteLow(uint address, byte value)
    {
        int bank = (int)(address >> 16) & 0x7F, a = (int)(address & 0xFFFF);
        if (a is < 0x5000 or > 0x5FFF) return;
        if (bank < 0x10)
        {
            ushort mask = (ushort)(1 << bank);
            MccLatch = (ushort)((value & 0x80) != 0 ? MccLatch | mask : MccLatch & ~mask);
            if (bank is McFlashRead or McFlashWrite) Mcc = (ushort)((Mcc & ~mask) | (MccLatch & mask)); // R/W at once
            if (bank == McApply && (value & 0x80) != 0) Mcc = (ushort)(MccLatch & ~(1 << McApply));
            return;
        }
        if (bank < 0x20) Sram[(bank & 7) * 0x1000 + (a - 0x5000)] = value;
    }

    public override byte ReadB(int register, byte openBus) => register is >= 0x88 and <= 0x99 ? (byte)0 : openBus;

    public override void Reset()
    {
        Mcc = MccLatch = McPowerOn;
        _flashMode = 0; _flashLast = 0;
    }

    internal override void Trap(Snes snes, uint address)
    {
        if (!BuiltInBios) return;
        int bank = (int)(address >> 16), a = (int)(address & 0xFFFF);
        bool fromBios = (bank & 0x60) == 0 && a >= 0x8000 && Bit((bank & 0x80) == 0 ? McBiosLow : McBiosHigh);
        if (!fromBios) return;
        SatellaviewBios.Trap(snes, this, Bios[((bank & 0x1F) * 0x8000 + (a - 0x8000)) % Bios.Length]);
    }
}
