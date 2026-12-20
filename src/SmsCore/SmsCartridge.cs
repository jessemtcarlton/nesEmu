using System.Buffers.Binary;

namespace SmsCore;

/// <summary>
/// A Sega 8-bit cartridge image: the ROM (a 512-byte copier header removed), the mapper it needs and what its header says.
/// Mapper detection: the Codemasters header (a checksum word and its complement at 7FE6h / 7FE8h, SMS Power "Codemasters
/// header"), else the Sega mapper for anything over 48 KB (the Korean and MSX variants are recognised by the first bank write the
/// game makes, <see cref="Sms"/>), else no mapper. The Sega header ("TMR SEGA" at 7FF0h, 3FF0h or 1FF0h) gives the region code.
/// </summary>
public sealed class SmsCartridge
{
    /// <summary>ROM image, padded to a whole number of 8 KB banks.</summary>
    public byte[] Rom { get; }
    /// <summary>The mapper the header asks for (games without a Codemasters header start as <see cref="SmsMapper.Sega"/> when
    /// banked).</summary>
    public SmsMapper Mapper { get; }
    /// <summary>The "TMR SEGA" header was found.</summary>
    public bool HasSegaHeader { get; }
    /// <summary>The header's region code (bits 7-4 of the last header byte): 3 SMS Japan, 4 SMS export, 5 GG Japan, 6 GG export,
    /// 7 GG international; 0 without a header.</summary>
    public int RegionCode { get; }
    /// <summary>Size of the original image (without a copier header).</summary>
    public int Size { get; }
    /// <summary>The cartridge carries a 93C46 EEPROM where others map RAM (<see cref="SmsEeprom"/>).</summary>
    public bool HasEeprom { get; }

    SmsCartridge(byte[] rom, SmsMapper mapper, bool header, int region, int size, bool eeprom)
    {
        Rom = rom; Mapper = mapper; HasSegaHeader = header; RegionCode = region; Size = size; HasEeprom = eeprom;
    }

    /// <summary>The header says the game is for a Japanese console (or has no header and the caller decides).</summary>
    public bool JapaneseHeader => RegionCode is 3 or 5;

    /// <summary>The header names a Game Gear region code.</summary>
    public bool GameGearHeader => RegionCode is 5 or 6 or 7;

    const int MaxRom = 4 << 20;

    /// <summary>Reads an image. Throws <see cref="InvalidDataException"/> for an empty or oversized file.</summary>
    public static SmsCartridge Parse(byte[] data, SmsModel model)
    {
        ArgumentNullException.ThrowIfNull(data);
        int skip = data.Length % 0x4000 == 512 ? 512 : 0;
        int size = data.Length - skip;
        if (size <= 0) throw new InvalidDataException("The file is empty.");
        if (size > MaxRom) throw new InvalidDataException($"The file is {size >> 10} KB; a Sega 8-bit cartridge holds at most {MaxRom >> 20} MB.");
        int padded = (size + 0x1FFF) & ~0x1FFF;
        var rom = new byte[padded];
        Array.Fill(rom, (byte)0xFF);
        Array.Copy(data, skip, rom, 0, size);

        int headerAt = -1;
        foreach (int at in (int[])[0x7FF0, 0x3FF0, 0x1FF0])
            if (at + 16 <= size && rom.AsSpan(at, 8).SequenceEqual("TMR SEGA"u8)) { headerAt = at; break; }
        int region = headerAt >= 0 ? rom[headerAt + 15] >> 4 : 0;

        SmsMapper mapper;
        if (model == SmsModel.Sg1000) mapper = SmsMapper.None;
        else if (IsCodemasters(rom, size)) mapper = SmsMapper.Codemasters;
        else mapper = size > 0xC000 ? SmsMapper.Sega : SmsMapper.None;
        return new SmsCartridge(rom, mapper, headerAt >= 0, region, size, mapper == SmsMapper.Sega && HasEepromCode(rom, size));
    }

    /// <summary>The Game Gear baseball games' EEPROM driver (the only Sega-mapper games with one): it switches the chip in with
    /// "LD A,08h / LD (FFFCh),A" and starts each access with "LD HL,8000h / ADD A,A / BIT 1,(HL)", reading which kind of chip
    /// is fitted. Found by that code rather than by checksum, so patched copies (translations) keep their saves.</summary>
    static bool HasEepromCode(byte[] rom, int size)
    {
        var r = rom.AsSpan(0, size);
        return r.IndexOf((ReadOnlySpan<byte>)[0x3E, 0x08, 0x32, 0xFC, 0xFF]) >= 0 && r.IndexOf((ReadOnlySpan<byte>)[0x21, 0x00, 0x80, 0x87, 0xCB, 0x4E]) >= 0;
    }

    /// <summary>The Codemasters header: a checksum and 10000h minus it at 7FE6h / 7FE8h, and zeros at 7FEAh-7FEFh.</summary>
    static bool IsCodemasters(byte[] rom, int size)
    {
        if (size < 0x8000) return false;
        int sum = BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(0x7FE6));
        int inverse = BinaryPrimitives.ReadUInt16LittleEndian(rom.AsSpan(0x7FE8));
        if (((sum + inverse) & 0xFFFF) != 0 || sum == 0) return false;
        for (int i = 0x7FEA; i < 0x7FF0; i++) if (rom[i] != 0) return false;
        return true;
    }
}
