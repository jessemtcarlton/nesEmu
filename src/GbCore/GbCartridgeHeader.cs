using System.Text;

namespace GbCore;

/// <summary>Cartridge hardware named by the header's type byte (0x0147, Pan Docs "The Cartridge Header").</summary>
public enum GbMapperKind : byte { RomOnly, Mbc1, Mbc2, Mbc3, Mbc5, HuC1, Mbc7, Camera }

/// <summary>
/// The cartridge header at 0x0100-0x014F (Pan Docs "The Cartridge Header"): title, CGB flag, cartridge type, ROM and RAM
/// sizes, and both checksums. Parsing never trusts the sizes: the mapper is built from the file's real length.
/// </summary>
public sealed class GbCartridgeHeader
{
    public string Title { get; private init; } = "";
    /// <summary>0x0143: 0x80 = CGB enhanced (runs on DMG too), 0xC0 = CGB only; anything else is a DMG game.</summary>
    public byte CgbFlag { get; private init; }
    public bool SupportsCgb => (CgbFlag & 0x80) != 0;
    public bool CgbOnly => CgbFlag == 0xC0;
    public byte SgbFlag { get; private init; }
    public byte CartridgeType { get; private init; }
    public byte RomSizeCode { get; private init; }
    public byte RamSizeCode { get; private init; }
    public byte OldLicensee { get; private init; }
    /// <summary>0x0144-0x0145, meaningful when <see cref="OldLicensee"/> is 0x33.</summary>
    public string NewLicensee { get; private init; } = "";
    public byte HeaderChecksum { get; private init; }
    public ushort GlobalChecksum { get; private init; }
    /// <summary>The header checksum computed over 0x0134-0x014C (the boot ROM refuses a cartridge where it differs).</summary>
    public byte ComputedHeaderChecksum { get; private init; }
    /// <summary>Sum of every ROM byte except the two global checksum bytes (not checked by any hardware).</summary>
    public ushort ComputedGlobalChecksum { get; private init; }
    public bool HeaderChecksumOk => HeaderChecksum == ComputedHeaderChecksum;
    public bool GlobalChecksumOk => GlobalChecksum == ComputedGlobalChecksum;

    public GbMapperKind Mapper { get; private init; }
    public bool HasRam { get; private init; }
    public bool HasBattery { get; private init; }
    public bool HasRtc { get; private init; }
    public bool HasRumble { get; private init; }
    /// <summary>Cartridge RAM size in bytes from 0x0149 (MBC2's built-in 512 half-bytes are not counted here).</summary>
    public int RamSize { get; private init; }
    /// <summary>ROM size in bytes the header claims (the file's own length is what is used).</summary>
    public long DeclaredRomSize { get; private init; }

    /// <summary>Reads the header of <paramref name="rom"/>; throws <see cref="InvalidDataException"/> for a file too short to hold
    /// one or for a cartridge type this core does not emulate.</summary>
    public static GbCartridgeHeader Parse(byte[] rom)
    {
        if (rom.Length < 0x150) throw new InvalidDataException("Not a Game Boy ROM (too short for a cartridge header)");
        byte type = rom[0x147];
        var (mapper, ram, battery, rtc, rumble) = type switch
        {
            0x00 => (GbMapperKind.RomOnly, false, false, false, false),
            0x01 => (GbMapperKind.Mbc1, false, false, false, false),
            0x02 => (GbMapperKind.Mbc1, true, false, false, false),
            0x03 => (GbMapperKind.Mbc1, true, true, false, false),
            0x05 => (GbMapperKind.Mbc2, true, false, false, false),
            0x06 => (GbMapperKind.Mbc2, true, true, false, false),
            0x08 => (GbMapperKind.RomOnly, true, false, false, false),
            0x09 => (GbMapperKind.RomOnly, true, true, false, false),
            0x0F => (GbMapperKind.Mbc3, false, true, true, false),
            0x10 => (GbMapperKind.Mbc3, true, true, true, false),
            0x11 => (GbMapperKind.Mbc3, false, false, false, false),
            0x12 => (GbMapperKind.Mbc3, true, false, false, false),
            0x13 => (GbMapperKind.Mbc3, true, true, false, false),
            0x19 => (GbMapperKind.Mbc5, false, false, false, false),
            0x1A => (GbMapperKind.Mbc5, true, false, false, false),
            0x1B => (GbMapperKind.Mbc5, true, true, false, false),
            0x1C => (GbMapperKind.Mbc5, false, false, false, true),
            0x1D => (GbMapperKind.Mbc5, true, false, false, true),
            0x1E => (GbMapperKind.Mbc5, true, true, false, true),
            0x22 => (GbMapperKind.Mbc7, true, true, false, false), // MBC7+SENSOR+RUMBLE+RAM+BATTERY: the RAM is a 256-byte EEPROM
            0xFC => (GbMapperKind.Camera, true, true, false, false),
            0xFF => (GbMapperKind.HuC1, true, true, false, false),
            _ => throw new InvalidDataException($"Unsupported Game Boy cartridge type 0x{type:X2}"),
        };
        int ramSize = rom[0x149] switch { 0x02 => 8 << 10, 0x03 => 32 << 10, 0x04 => 128 << 10, 0x05 => 64 << 10, _ => 0 };
        if (!ram || mapper == GbMapperKind.Mbc2) ramSize = 0;
        else if (ramSize == 0 && rom[0x149] == 0x01) ramSize = 2 << 10; // homebrew tag (Pan Docs: "unused"); give them a bank
        if (mapper == GbMapperKind.Mbc7) ramSize = 256;
        if (mapper == GbMapperKind.Camera) ramSize = 128 << 10; // the camera's RAM chip, whatever the header says
        byte hc = 0;
        for (int i = 0x134; i <= 0x14C; i++) hc = (byte)(hc - rom[i] - 1);
        ushort gc = 0;
        for (int i = 0; i < rom.Length; i++) if (i != 0x14E && i != 0x14F) gc += rom[i];
        return new GbCartridgeHeader
        {
            Title = ReadTitle(rom),
            CgbFlag = rom[0x143],
            SgbFlag = rom[0x146],
            CartridgeType = type,
            RomSizeCode = rom[0x148],
            RamSizeCode = rom[0x149],
            OldLicensee = rom[0x14B],
            NewLicensee = Encoding.ASCII.GetString(rom, 0x144, 2),
            HeaderChecksum = rom[0x14D],
            GlobalChecksum = (ushort)(rom[0x14E] << 8 | rom[0x14F]),
            ComputedHeaderChecksum = hc,
            ComputedGlobalChecksum = gc,
            Mapper = mapper,
            HasRam = ram,
            HasBattery = battery,
            HasRtc = rtc,
            HasRumble = rumble,
            RamSize = ramSize,
            DeclaredRomSize = rom[0x148] <= 8 ? 32L << 10 << rom[0x148] : 0,
        };
    }

    /// <summary>Title: up to 16 bytes from 0x0134, cut at the first NUL, and at 15 bytes when 0x0143 is a CGB flag.</summary>
    static string ReadTitle(byte[] rom)
    {
        int len = (rom[0x143] & 0x80) != 0 ? 15 : 16;
        var sb = new StringBuilder(len);
        for (int i = 0; i < len; i++)
        {
            byte c = rom[0x134 + i];
            if (c == 0) break;
            sb.Append(c is >= 0x20 and < 0x7F ? (char)c : '?');
        }
        return sb.ToString().TrimEnd();
    }
}
