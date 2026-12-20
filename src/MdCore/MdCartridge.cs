using System.Text;

namespace MdCore;

/// <summary>What kind of save a cartridge carries.</summary>
public enum MdSaveKind
{
    None,
    /// <summary>Battery RAM on the odd bytes (the low data lines, D7-D0) of its range: the usual 8-bit SRAM.</summary>
    OddBytes,
    /// <summary>Battery RAM on the even bytes (D15-D8).</summary>
    EvenBytes,
    /// <summary>16-bit battery RAM (both bytes of each word).</summary>
    Word,
    /// <summary>A two-wire serial EEPROM (24C01-style) at 200001h, Sega's wiring: SDA in/out on D0, SCL on D1.</summary>
    Eeprom,
}

/// <summary>
/// A Mega Drive / Genesis cartridge image: the ROM (an .smd file de-interleaved, a 512-byte copier header removed), and what the
/// header at 100h-1FFh says: the system name ("SEGA" at 100h), the titles, the serial ("GM xxxxxxxx-xx"), the I/O devices, the
/// save RAM descriptor ("RA" at 1B0h, its type byte and range) and the regions (1F0h: the old "JUE" letters or a hexadecimal
/// digit of region bits). Sources: Sega's Genesis software manual (header format) and plutiedev.com's ROM header page
/// (docs/cleanroom/MDCORE.md).
/// </summary>
public sealed class MdCartridge
{
    /// <summary>ROM image as the 68000 sees it (even length, at least 512 bytes).</summary>
    public byte[] Rom { get; }
    /// <summary>The save on the cartridge.</summary>
    public MdSaveKind Save { get; }
    /// <summary>First and last 68000 address of the save RAM (inclusive).</summary>
    public uint SaveStart { get; }
    public uint SaveEnd { get; }
    /// <summary>Bytes the save holds (the RAM's own size: half the range for 8-bit RAM; 128 for the EEPROM).</summary>
    public int SaveSize { get; }
    /// <summary>Over 4 MB with the Super Street Fighter II bank registers at A130F3h-A130FFh.</summary>
    public bool Ssf2Mapper { get; }
    /// <summary>The header's domestic / overseas names and serial (trimmed), for the library and the OSD.</summary>
    public string Title { get; }
    public string Serial { get; }
    /// <summary>Regions the header allows: bit 0 Japan (NTSC), bit 1 Asia (PAL), bit 2 Americas (NTSC), bit 3 Europe (PAL).
    /// 0 when the header says nothing usable (the game then runs anywhere).</summary>
    public int RegionBits { get; }
    /// <summary>The header lists the six-button pad ("6" in the I/O field).</summary>
    public bool SixButton { get; }

    public const int RegionJapan = 1, RegionAsia = 2, RegionAmericas = 4, RegionEurope = 8;

    MdCartridge(byte[] rom, MdSaveKind save, uint start, uint end, int saveSize, bool ssf2, string title, string serial, int regions, bool six)
    {
        Rom = rom; Save = save; SaveStart = start; SaveEnd = end; SaveSize = saveSize; Ssf2Mapper = ssf2; Title = title; Serial = serial;
        RegionBits = regions; SixButton = six;
    }

    /// <summary>The largest image accepted: 10 MB (the Super Street Fighter II mapper reaches 16 MB of address space; the
    /// biggest released game is 5 MB).</summary>
    public const int MaxRom = 10 << 20;

    /// <summary>The file is a Mega Drive image: "SEGA" at 100h (or 101h, as a few early games have it), directly or after
    /// de-interleaving an .smd file. Used to place an ambiguous .bin.</summary>
    public static bool LooksLikeMegaDrive(ReadOnlySpan<byte> data)
    {
        if (HasSega(data)) return true;
        if (data.Length >= 512 + 0x4000 && IsSmd(data))
        {
            var block = Deinterleave(data.Slice(512, 0x4000));
            return HasSega(block);
        }
        return false;
    }

    static bool HasSega(ReadOnlySpan<byte> d) =>
        d.Length >= 0x200 && (d.Slice(0x100, 4).SequenceEqual("SEGA"u8) || d.Slice(0x101, 4).SequenceEqual("SEGA"u8));

    /// <summary>An .smd (Super Magic Drive) image: a 512-byte header (bytes 8-9 = AAh BBh), then 16 KB blocks with the odd bytes
    /// in the first half and the even bytes in the second.</summary>
    static bool IsSmd(ReadOnlySpan<byte> d) => d.Length % 0x4000 == 512 && d[8] == 0xAA && d[9] == 0xBB && !HasSega(d);

    static byte[] Deinterleave(ReadOnlySpan<byte> blocks)
    {
        var o = new byte[blocks.Length];
        for (int b = 0; b + 0x4000 <= blocks.Length; b += 0x4000)
            for (int i = 0; i < 0x2000; i++)
            {
                o[b + 2 * i + 1] = blocks[b + i];
                o[b + 2 * i] = blocks[b + 0x2000 + i];
            }
        return o;
    }

    /// <summary>The image a file holds as the 68000 sees it: an .smd file de-interleaved, a 512-byte copier header removed. This
    /// is what RetroAchievements hashes.</summary>
    public static byte[] Normalize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (IsSmd(data)) return Deinterleave(data.AsSpan(512));
        // a raw image behind a 512-byte copier header
        if (data.Length % 0x4000 == 512 && !HasSega(data) && HasSega(data.AsSpan(512))) return data.AsSpan(512).ToArray();
        return data;
    }

    /// <summary>Reads an image (see <see cref="Normalize"/>). Throws <see cref="InvalidDataException"/> for a file that is empty,
    /// too large or not a Mega Drive game.</summary>
    public static MdCartridge Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var img = Normalize(data);
        if (img.Length < 0x200) throw new InvalidDataException("The file is too small for a Mega Drive game.");
        if (img.Length > MaxRom) throw new InvalidDataException($"The file is {img.Length >> 20} MB; a Mega Drive cartridge holds at most {MaxRom >> 20} MB.");
        var rom = img;
        if ((rom.Length & 1) != 0) { rom = new byte[img.Length + 1]; img.CopyTo(rom, 0); }
        else if (ReferenceEquals(img, data)) rom = (byte[])img.Clone();

        string title = Text(rom, 0x150, 48);
        if (title.Length == 0) title = Text(rom, 0x120, 48);
        string serial = Text(rom, 0x180, 14);
        string io = Text(rom, 0x190, 16);

        // save RAM descriptor: "RA", type, 20h (40h: a serial EEPROM), start and end address
        var save = MdSaveKind.None;
        uint start = 0, end = 0;
        int size = 0;
        if (rom[0x1B0] == 'R' && rom[0x1B1] == 'A')
        {
            byte type = rom[0x1B2];
            start = Be32(rom, 0x1B4) & 0xFFFFFF;
            end = Be32(rom, 0x1B8) & 0xFFFFFF;
            if (rom[0x1B3] == 0x40) { save = MdSaveKind.Eeprom; start = 0x200001; end = 0x200001; size = 128; }
            else if (end >= start && end - start < 0x100000 && start >= 0x200000 && start < 0x400000)
            {
                save = ((type >> 3) & 3) switch
                {
                    2 => MdSaveKind.EvenBytes,
                    3 => MdSaveKind.OddBytes,
                    _ => MdSaveKind.Word,
                };
                // a 16-bit descriptor whose range starts on an odd byte is the usual 8-bit RAM written up loosely
                if (save == MdSaveKind.Word && (start & 1) != 0) save = MdSaveKind.OddBytes;
                if (save != MdSaveKind.Word) { start &= ~1u; end |= 1; size = (int)((end - start + 1) / 2); }
                else { start &= ~1u; end |= 1; size = (int)(end - start + 1); }
            }
        }
        int regions = ParseRegions(rom);
        bool ssf2 = rom.Length > 0x400000;
        return new MdCartridge(rom, save, start, end, size, ssf2, title, serial, regions, io.Contains('6', StringComparison.Ordinal));
    }

    /// <summary>Region field at 1F0h: old style letters J / U / E anywhere in the three bytes, or one hexadecimal digit of region
    /// bits (new style, from 1994).</summary>
    static int ParseRegions(byte[] rom)
    {
        int bits = 0;
        bool letters = false;
        for (int i = 0x1F0; i < 0x1F3; i++)
        {
            char c = (char)rom[i];
            if (c == 'J') { bits |= RegionJapan; letters = true; }
            else if (c == 'U') { bits |= RegionAmericas; letters = true; }
            else if (c == 'E') { bits |= RegionEurope; letters = true; }
        }
        if (letters) return bits;
        char h = (char)rom[0x1F0];
        int v = h is >= '0' and <= '9' ? h - '0' : h is >= 'A' and <= 'F' ? h - 'A' + 10 : -1;
        return v > 0 ? v : 0;
    }

    static uint Be32(byte[] d, int at) => (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]);

    static string Text(byte[] d, int at, int n)
    {
        var sb = new StringBuilder(n);
        for (int i = 0; i < n; i++)
        {
            char c = (char)d[at + i];
            sb.Append(c is >= ' ' and < (char)0x7F ? c : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
