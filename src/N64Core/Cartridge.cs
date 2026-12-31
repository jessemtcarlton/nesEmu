using System.Buffers.Binary;

namespace N64Core;

/// <summary>The save chip a cartridge has.</summary>
public enum N64SaveType
{
    /// <summary>Not known yet: found from the game list, else from the game's first access.</summary>
    Auto,
    None,
    Eeprom4K,
    Eeprom16K,
    Sram,
    FlashRam,
}

/// <summary>The CIC lockout chip a cartridge has, found from its IPL3.</summary>
public enum N64Cic { Unknown, Cic6101, Cic6102, Cic6103, Cic6105, Cic6106, Cic7102 }

/// <summary>
/// The cartridge: the ROM in the console's byte order (a .z64; .v64 and .n64 dumps are converted when loaded), its header
/// (entry point, game code, region), the CIC found from the CRC-32 of its IPL3, and the save chips: EEPROM (4 or 16 Kbit,
/// on the joybus: <see cref="Pif"/>), SRAM (32 KB at 08000000h) and FlashRAM (128 KB, its command register at
/// 08010000h). The save type comes from a public list of game codes, from the user's override, or from what the game first
/// touches.
/// <para>Sources: n64brew "ROM Header", "CIC-NUS", "PIF-NUS", "Flash RAM", "SRAM", "EEPROM". docs/cleanroom/N64.md.</para>
/// </summary>
public sealed class Cartridge
{
    /// <summary>The ROM (big-endian; not in the state: it is the user's file).</summary>
    [field: NonState] public byte[] Rom { get; private set; } = new byte[0x1000];
    [field: NonState] public N64Cic Cic { get; private set; }
    /// <summary>The save type in use (Auto until the game shows it).</summary>
    public N64SaveType SaveType;
    /// <summary>The save type from the list or the user (Auto: decided by the game's access).</summary>
    [NonState] public N64SaveType ConfiguredSave;

    public const int EepromMax = 2048, SramSize = 0x8000, FlashSize = 0x20000;
    public readonly byte[] Eeprom = new byte[EepromMax];
    public readonly byte[] Sram = new byte[SramSize];
    public readonly byte[] Flash = new byte[FlashSize];
    /// <summary>The save memory was written since the host last saved it.</summary>
    [NonState] public bool SaveDirty;

    // FlashRAM: its mode, the erase sector / write page offset, the page buffer and the status register
    public int FlashMode;
    public uint FlashOffset, FlashStatus;
    public readonly byte[] FlashPage = new byte[128];
    const int FlashIdle = 0, FlashRead = 1, FlashStatusMode = 2, FlashWrite = 3, FlashErase = 4;

    /// <summary>The ROM's byte order as found in the file.</summary>
    public enum ByteOrder { BigEndian, ByteSwapped, LittleEndian }

    /// <summary>The byte order of a dump, from the first word of its header (80371240h in the console's order).</summary>
    public static ByteOrder? DetectOrder(ReadOnlySpan<byte> rom)
    {
        if (rom.Length < 4) return null;
        uint w = BinaryPrimitives.ReadUInt32BigEndian(rom);
        return w switch
        {
            0x80371240 => ByteOrder.BigEndian,
            0x37804012 => ByteOrder.ByteSwapped,
            0x40123780 => ByteOrder.LittleEndian,
            _ => (w & 0xFF000000) == 0x80000000 ? ByteOrder.BigEndian : null, // other PI settings in the first byte (homebrew)
        };
    }

    /// <summary>True when <paramref name="rom"/> looks like an N64 ROM in any byte order.</summary>
    public static bool IsN64Rom(ReadOnlySpan<byte> rom) => rom.Length >= 0x1000 && DetectOrder(rom) != null;

    /// <summary>Loads a ROM, converting .v64 (byte-swapped) and .n64 (little-endian) dumps.</summary>
    public void Load(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        var order = DetectOrder(file);
        if (file.Length < 0x1000 || order == null) throw new InvalidDataException("This file is not a Nintendo 64 ROM (its header does not start with 80371240h in any byte order).");
        if (file.Length > 64 << 20) throw new InvalidDataException("A Nintendo 64 ROM is at most 64 MB.");
        var rom = new byte[(file.Length + 3) & ~3];
        file.CopyTo(rom, 0);
        if (order == ByteOrder.ByteSwapped)
            for (int i = 0; i + 1 < rom.Length; i += 2) (rom[i], rom[i + 1]) = (rom[i + 1], rom[i]);
        else if (order == ByteOrder.LittleEndian)
            for (int i = 0; i + 3 < rom.Length; i += 4) { (rom[i], rom[i + 3]) = (rom[i + 3], rom[i]); (rom[i + 1], rom[i + 2]) = (rom[i + 2], rom[i + 1]); }
        Rom = rom;
        Cic = DetectCic(rom);
        ConfiguredSave = SaveList.Lookup(GameCode);
    }

    /// <summary>The entry point the IPL3 jumps to (header word 8).</summary>
    public uint EntryPoint => BinaryPrimitives.ReadUInt32BigEndian(Rom.AsSpan(8));
    /// <summary>The game's name in the header (20 characters, trimmed).</summary>
    public string Title => global::System.Text.Encoding.ASCII.GetString(Rom, 0x20, 20).Replace('\0', ' ').Trim();
    /// <summary>The four-letter game code at 3Bh (media, two-letter id, region), for example "NSME".</summary>
    public string GameCode => global::System.Text.Encoding.ASCII.GetString(Rom, 0x3B, 4);
    /// <summary>The region letter of the game code.</summary>
    public char Region => (char)Rom[0x3E];
    /// <summary>A PAL game (Europe, Germany, France, Italy, Spain, Australia and the like): the console's TV type is PAL.</summary>
    public bool Pal => Region is 'D' or 'F' or 'I' or 'P' or 'S' or 'U' or 'X' or 'Y' or 'L';

    /// <summary>The CIC from the CRC-32 of the IPL3 (ROM 40h-FFFh). The values are public (n64brew "CIC-NUS" and its
    /// sources) and were checked here against the user's cartridges (docs/cleanroom/N64.md).</summary>
    public static N64Cic DetectCic(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length < 0x1000) return N64Cic.Unknown;
        uint crc = RomPatcher.Crc32(rom.AsSpan(0x40, 0x1000 - 0x40));
        return crc switch
        {
            0x6170A4A1 => N64Cic.Cic6101,
            0x90BB6CB5 => N64Cic.Cic6102,
            0x0B050EE0 => N64Cic.Cic6103,
            0x98BC2C86 => N64Cic.Cic6105,
            0xACC8580A => N64Cic.Cic6106,
            0x009E9EA3 => N64Cic.Cic7102,
            _ => N64Cic.Unknown,
        };
    }

    /// <summary>The CIC's seed (PIF-RAM boot info; n64brew "PIF-NUS").</summary>
    public static uint Seed(N64Cic cic) => cic switch
    {
        N64Cic.Cic6103 => 0x78,
        N64Cic.Cic6105 => 0x91,
        N64Cic.Cic6106 => 0x85,
        _ => 0x3F,
    };

    // ------------------------------------------------------------------ ROM reads

    public uint ReadRom32(uint offset)
    {
        var rom = Rom;
        if (offset + 4 <= (uint)rom.Length) return BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan((int)offset));
        return (offset & 0xFFFF) | (offset & 0xFFFF) << 16; // open bus beyond the ROM: the address's low half twice (n64brew "PI")
    }

    public byte PeekRom(uint offset) => offset < (uint)Rom.Length ? Rom[offset] : (byte)0;

    /// <summary>Copies the bytes of the cartridge bus at <paramref name="cartAddr"/> (ROM, SRAM, FlashRAM)
    /// into <paramref name="dest"/> (the PI's cartridge-to-RDRAM DMA).</summary>
    public void ReadBus(uint cartAddr, Span<byte> dest)
    {
        if (cartAddr >= 0x10000000)
        {
            uint o = cartAddr - 0x10000000;
            for (int i = 0; i < dest.Length; i++)
            {
                uint a = o + (uint)i;
                // beyond the ROM each halfword reads as the low half of its own address
                dest[i] = a < (uint)Rom.Length ? Rom[a] : (byte)((a & 0xFFFE) >> (int)((1 - (a & 1)) * 8));
            }
            return;
        }
        if (cartAddr >= 0x08000000 && cartAddr < 0x10000000)
        {
            Resolve(cartAddr == 0x08010000 ? N64SaveType.FlashRam : N64SaveType.Auto);
            uint o = cartAddr - 0x08000000;
            if (SaveType == N64SaveType.FlashRam)
            {
                if (FlashMode == FlashStatusMode)
                {
                    for (int i = 0; i < dest.Length; i++) dest[i] = (byte)(FlashStatusWord(i >> 2) >> ((3 - (i & 3)) * 8));
                    return;
                }
                // in read mode the DMA's address is half the flash offset (the libraries halve it: n64brew "Flash RAM")
                uint fo = (o * 2) & (FlashSize - 1);
                for (int i = 0; i < dest.Length; i++) dest[i] = Flash[(fo + (uint)i) & (FlashSize - 1)];
                return;
            }
            if (SaveType == N64SaveType.Sram)
            {
                for (int i = 0; i < dest.Length; i++) dest[i] = Sram[(o + (uint)i) & (SramSize - 1)];
                return;
            }
        }
        dest.Fill(0xFF); // the 64DD and empty domains
    }

    /// <summary>Copies RDRAM bytes to the cartridge bus (the PI's RDRAM-to-cartridge DMA): SRAM, or FlashRAM's page buffer.</summary>
    public void WriteBus(uint cartAddr, ReadOnlySpan<byte> src)
    {
        if (cartAddr < 0x08000000 || cartAddr >= 0x10000000) return;
        Resolve(N64SaveType.Auto);
        uint o = cartAddr - 0x08000000;
        if (SaveType == N64SaveType.Sram)
        {
            for (int i = 0; i < src.Length; i++) Sram[(o + (uint)i) & (SramSize - 1)] = src[i];
            SaveDirty = true;
        }
        else if (SaveType == N64SaveType.FlashRam && FlashMode == FlashWrite)
            for (int i = 0; i < src.Length; i++) FlashPage[i & 127] = src[i];
    }

    /// <summary>The first access to the save domain decides SRAM or FlashRAM when the list does not know the game.</summary>
    void Resolve(N64SaveType hint)
    {
        if (SaveType is not (N64SaveType.Auto or N64SaveType.Eeprom4K or N64SaveType.Eeprom16K or N64SaveType.None)) return;
        if (ConfiguredSave is N64SaveType.Sram or N64SaveType.FlashRam) { SaveType = ConfiguredSave; return; }
        if (ConfiguredSave != N64SaveType.Auto) return;
        SaveType = hint == N64SaveType.FlashRam ? N64SaveType.FlashRam : N64SaveType.Sram;
    }

    uint FlashStatusWord(int i) => i == 0 ? 0x11118001u : 0x00C2001Eu; // the FlashRAM's identifier (MX29L1100; unverified id)

    public uint ReadSave32(uint p)
    {
        if (SaveType == N64SaveType.FlashRam || ConfiguredSave == N64SaveType.FlashRam)
        {
            Resolve(N64SaveType.FlashRam);
            return FlashMode == FlashStatusMode || FlashMode == FlashIdle ? FlashStatus : 0;
        }
        Resolve(N64SaveType.Auto);
        if (SaveType == N64SaveType.Sram) return BinaryPrimitives.ReadUInt32BigEndian(Sram.AsSpan((int)((p - 0x08000000) & (SramSize - 4))));
        return 0;
    }

    public void WriteSave32(uint p, uint v)
    {
        if (p == 0x08010000 && ConfiguredSave is N64SaveType.Auto or N64SaveType.FlashRam)
        {
            Resolve(N64SaveType.FlashRam);
            if (SaveType == N64SaveType.FlashRam) { FlashCommand(v); return; }
        }
        Resolve(N64SaveType.Auto);
        if (SaveType == N64SaveType.Sram)
        {
            BinaryPrimitives.WriteUInt32BigEndian(Sram.AsSpan((int)((p - 0x08000000) & (SramSize - 4))), v);
            SaveDirty = true;
        }
    }

    /// <summary>FlashRAM commands (the top byte of the word written to 08010000h).</summary>
    void FlashCommand(uint v)
    {
        switch (v >> 24)
        {
            case 0xD2: // execute: the erase or the page write
                if (FlashMode == FlashErase)
                {
                    if (FlashOffset == uint.MaxValue) Array.Fill(Flash, (byte)0xFF);
                    else Flash.AsSpan((int)((FlashOffset * 128) & (FlashSize - 1) & ~0x3FFF), 0x4000).Fill(0xFF);
                    FlashStatus |= 0x08;
                    SaveDirty = true;
                }
                else if (FlashMode == FlashWrite)
                {
                    FlashPage.CopyTo(Flash.AsSpan((int)((FlashOffset * 128) & (FlashSize - 1))));
                    FlashStatus |= 0x04;
                    SaveDirty = true;
                }
                break;
            case 0xE1: FlashMode = FlashStatusMode; FlashStatus |= 0x01; break;
            case 0xF0: FlashMode = FlashRead; FlashStatus = 0; break;
            case 0xB4: FlashMode = FlashWrite; break;
            case 0x4B: FlashMode = FlashErase; FlashOffset = v & 0xFFFF; break;
            case 0x78: FlashMode = FlashErase; FlashStatus |= 0x02; break; // erase mode
            case 0xA5: FlashOffset = v & 0xFFFF; FlashStatus |= 0x04; break;
            case 0x3C: FlashMode = FlashErase; FlashOffset = uint.MaxValue; break; // chip erase
        }
    }

    /// <summary>Power on: the save chips keep their contents, the FlashRAM's mode does not.</summary>
    public void Reset()
    {
        FlashMode = FlashIdle;
        FlashOffset = FlashStatus = 0;
        if (SaveType != ConfiguredSave && ConfiguredSave != N64SaveType.Auto) SaveType = ConfiguredSave;
        if (SaveType == N64SaveType.Auto && ConfiguredSave != N64SaveType.Auto) SaveType = ConfiguredSave;
    }

    /// <summary>The cartridge's save memory as it goes into the save file (EEPROM 512 / 2048 bytes, SRAM 32 KB, FlashRAM
    /// 128 KB), or an empty span without one.</summary>
    public ReadOnlySpan<byte> SaveData => SaveType switch
    {
        N64SaveType.Eeprom4K => Eeprom.AsSpan(0, 512),
        N64SaveType.Eeprom16K => Eeprom.AsSpan(0, 2048),
        N64SaveType.Sram => Sram,
        N64SaveType.FlashRam => Flash,
        _ => [],
    };

    /// <summary>The size of the save of type <paramref name="t"/>.</summary>
    public static int SaveSize(N64SaveType t) => t switch
    {
        N64SaveType.Eeprom4K => 512,
        N64SaveType.Eeprom16K => 2048,
        N64SaveType.Sram => SramSize,
        N64SaveType.FlashRam => FlashSize,
        _ => 0,
    };

    /// <summary>Loads save memory of <paramref name="data"/>'s size: 512 / 2048 bytes are EEPROM, 32 KB SRAM, 128 KB FlashRAM
    /// (as other tools write them). The save type follows unless the list or the user set another.</summary>
    public void LoadSave(ReadOnlySpan<byte> data)
    {
        N64SaveType t = data.Length switch
        {
            512 => N64SaveType.Eeprom4K,
            2048 => N64SaveType.Eeprom16K,
            SramSize => N64SaveType.Sram,
            FlashSize => N64SaveType.FlashRam,
            _ => throw new InvalidDataException($"A Nintendo 64 save is 512 or 2048 bytes (EEPROM), 32 KB (SRAM) or 128 KB (FlashRAM); this one has {data.Length} bytes."),
        };
        switch (t)
        {
            case N64SaveType.Eeprom4K: case N64SaveType.Eeprom16K: data.CopyTo(Eeprom); break;
            case N64SaveType.Sram: data.CopyTo(Sram); break;
            default: data.CopyTo(Flash); break;
        }
        if (ConfiguredSave == N64SaveType.Auto) SaveType = t;
    }

    /// <summary>Clears the save memory (a new game).</summary>
    public void ClearSaves()
    {
        Array.Fill(Eeprom, (byte)0xFF);
        Array.Clear(Sram);
        Array.Fill(Flash, (byte)0xFF);
        SaveType = ConfiguredSave;
        SaveDirty = false;
    }
}
