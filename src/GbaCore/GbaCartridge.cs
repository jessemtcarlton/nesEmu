using System.Text;

namespace GbaCore;

/// <summary>Thrown for a cartridge whose hardware is not emulated and without which the software does nothing useful.</summary>
public sealed class GbaUnsupportedCartException : Exception
{
    public GbaUnsupportedCartException(string message) : base(message) { }
}

/// <summary>Kind of backup memory on a cartridge (GBATEK "GBA Cart Backup IDs").</summary>
public enum GbaSaveKind : byte
{
    None,
    Sram,
    Flash64,
    Flash128,
    /// <summary>An EEPROM whose size is not known yet (it is learnt from the first DMA transfer to it).</summary>
    Eeprom,
    Eeprom512,
    Eeprom8K,
}

/// <summary>
/// A Game Boy Advance cartridge image: the ROM, the header (GBATEK "GBA Cartridge Header": title at A0h, game code at ACh,
/// fixed value 96h at B2h), the backup memory kind found from the library ID strings Nintendo's tools put in the ROM ("GBA
/// Cart Backup IDs"), whether it has the GPIO real-time clock, and notices for hardware that is not emulated.
/// </summary>
public sealed class GbaCartridge
{
    public const int MaxRomSize = 32 << 20;

    public byte[] Rom { get; }
    public string Title { get; }
    /// <summary>The four-character game code (e.g. "AXVE"), or "" when the header has none.</summary>
    public string GameCode { get; }
    /// <summary>Backup memory found from ID strings; <see cref="GbaSaveKind.None"/> with <see cref="DetectSaveByAccess"/> when
    /// the ROM has no ID string (the kind is then learnt from how the game accesses the backup area).</summary>
    public GbaSaveKind SaveKind { get; }
    public bool DetectSaveByAccess { get; }
    /// <summary>The cartridge has the GPIO port with the S-3511 real-time clock.</summary>
    public bool HasRtc { get; }
    /// <summary>Hardware on the cartridge that is not emulated (solar sensor, tilt sensor, gyro, rumble), or null.</summary>
    public string? Notice { get; }
    /// <summary>The ROM repeats through the game pak's address space instead of the bus floating past its end: the Famicom Mini
    /// / Classic NES Series (game codes starting with F), whose 8 Mbit mask ROM ignores the upper address lines (the board
    /// database at gbhwdb.gekkio.fi lists an MR27V810F on Classic NES Series - Pac-Man). Classic NES Series - Metroid takes the
    /// pad only when a ROM byte equals the one 3 MB above it; with open bus there it ignored Start.</summary>
    public bool Mirrored { get; }

    GbaCartridge(byte[] rom, string title, string code, GbaSaveKind save, bool detect, bool rtc, string? notice)
    {
        Rom = rom; Title = title; GameCode = code; SaveKind = save; DetectSaveByAccess = detect; HasRtc = rtc; Notice = notice;
        Mirrored = code.StartsWith('F') && (rom.Length & (rom.Length - 1)) == 0;
    }

    /// <summary>Reads a .gba image. Throws <see cref="InvalidDataException"/> when it is not one and
    /// <see cref="GbaUnsupportedCartException"/> for the e-Reader and the Band-Brothers DS expansion cartridge.</summary>
    public static GbaCartridge Parse(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length < 0xC0) throw new InvalidDataException("Too small to be a Game Boy Advance ROM");
        if (rom.Length > MaxRomSize) throw new InvalidDataException("Larger than the 32 MiB a Game Boy Advance cartridge can hold");
        // the header's fixed byte, or at least an ARM branch at the entry point (homebrew without a full header)
        bool header = rom[0xB2] == 0x96;
        bool branch = rom[3] == 0xEA;
        if (!header && !branch) throw new InvalidDataException("Not a Game Boy Advance ROM (no cartridge header)");
        string title = Ascii(rom, 0xA0, 12);
        string code = Ascii(rom, 0xAC, 4);
        if (code.Length != 4) code = "";
        string code3 = code.Length == 4 ? code[..3] : "";
        if (code3 is "PSA" or "PEA")
            throw new GbaUnsupportedCartException("The e-Reader needs its card scanner, which is not emulated");
        // song data for the Nintendo DS game Daigassou! Band-Brothers, read by the DS from the GBA slot; it has no GBA program
        if (code3 == "ZBB")
            throw new GbaUnsupportedCartException("A Nintendo DS expansion cartridge (song data for Daigassou! Band-Brothers), not a Game Boy Advance game");
        var save = FindSaveKind(rom);
        bool rtc = Contains(rom, "SIIRTC_V"u8) || RtcGames.Contains(code3);
        string? notice = code3 switch
        {
            "U3I" or "U32" or "U33" => "This game's solar sensor is not emulated (the gauge stays dark)",
            "KHP" or "KYG" => "This game's tilt sensor is not emulated",
            "RZW" => "This game's gyro sensor and rumble are not emulated",
            "V49" => "This game's rumble is not emulated",
            _ => null,
        };
        return new GbaCartridge(rom, title, code, save ?? GbaSaveKind.None, save == null, rtc, notice);
    }

    /// <summary>Game codes (first three characters) of cartridges with the GPIO clock (GBATEK "RTC Games" and the Pokémon
    /// titles that store the time), for ROMs that lack the library's ID string.</summary>
    static readonly HashSet<string> RtcGames = ["AXV", "AXP", "BPE", "U3I", "U32", "U33", "BR4", "BKA"];

    static string Ascii(byte[] rom, int at, int len)
    {
        var sb = new StringBuilder(len);
        for (int i = 0; i < len; i++)
        {
            byte b = rom[at + i];
            if (b == 0) break;
            sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '?');
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>The backup kind from the first library ID string at a word-aligned position, or null when there is none.</summary>
    static GbaSaveKind? FindSaveKind(byte[] rom)
    {
        var span = rom.AsSpan();
        for (int i = 0; i + 8 <= span.Length; i += 4)
        {
            byte c = span[i];
            if (c != (byte)'E' && c != (byte)'S' && c != (byte)'F') continue;
            var s = span[i..];
            if (s.StartsWith("EEPROM_V"u8)) return GbaSaveKind.Eeprom;
            if (s.StartsWith("SRAM_V"u8) || s.StartsWith("SRAM_F_V"u8)) return GbaSaveKind.Sram;
            if (s.StartsWith("FLASH1M_V"u8)) return GbaSaveKind.Flash128;
            if (s.StartsWith("FLASH512_V"u8) || s.StartsWith("FLASH_V"u8)) return GbaSaveKind.Flash64;
        }
        return null;
    }

    static bool Contains(byte[] rom, ReadOnlySpan<byte> text) => rom.AsSpan().IndexOf(text) >= 0;

    /// <summary>ROMs of 16 MiB or less answer the EEPROM anywhere in 0x0D000000-0x0DFFFFFF; larger ones only at the top 256 bytes.</summary>
    public bool IsEepromAddress(uint a) =>
        (a >> 24) == 0x0D && (Rom.Length <= 0x1000000 || (a & 0xFFFFFF) >= 0xFFFF00);
}
