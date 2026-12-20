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
    /// <summary>A two-wire serial EEPROM (<see cref="MdCartridge.EepromWiring"/> says which chip and which data lines).</summary>
    Eeprom,
}

/// <summary>How a cartridge's serial EEPROM is wired: the byte address and data bit the console writes SDA through, the one it
/// reads SDA from, the one it writes SCL through; the chip's size and addressing mode (<see cref="MdEeprom.Configure"/>).</summary>
public readonly record struct MdEepromWiring(uint SdaIn, int SdaInBit, uint SdaOut, int SdaOutBit, uint Scl, int SclBit, int Size, int Mode)
{
    /// <summary>Sega's own: an X24C01 with SDA on D0 and SCL on D1 at 200001h (what the header's EEPROM type 40h means).</summary>
    public static readonly MdEepromWiring Sega = new(0x200001, 0, 0x200001, 0, 0x200001, 1, 128, 1);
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
    /// <summary>The serial EEPROM's wiring when <see cref="Save"/> is <see cref="MdSaveKind.Eeprom"/>.</summary>
    public MdEepromWiring EepromWiring { get; }

    public const int RegionJapan = 1, RegionAsia = 2, RegionAmericas = 4, RegionEurope = 8;

    MdCartridge(byte[] rom, MdSaveKind save, uint start, uint end, int saveSize, bool ssf2, string title, string serial, int regions, bool six,
        MdEepromWiring eeprom)
    {
        Rom = rom; Save = save; SaveStart = start; SaveEnd = end; SaveSize = saveSize; Ssf2Mapper = ssf2; Title = title; Serial = serial;
        RegionBits = regions; SixButton = six; EepromWiring = eeprom;
    }

    /// <summary>
    /// The games with a serial EEPROM their header does not describe (or describes with Sega's type when the wiring differs), by
    /// product code (and header checksum where one code covers a RAM and an EEPROM release). From the public per-game list of
    /// chips and wiring (docs/cleanroom/MDCORE.md): Acclaim's 24C02 / 24C16 / 24C64 boards, Electronic Arts' 24C01 on D7 / D6 at
    /// 200000h, Sega's and Capcom's 24C01 on D0 / D1 at 200001h. The Codemasters J-Cart boards (Micro Machines) are not here.
    /// </summary>
    static readonly (string Code, int Checksum, MdEepromWiring Wiring)[] EepromGames =
    [
        ("T-81326", -1, new(0x200000, 0, 0x200000, 1, 0x200000, 1, 256, 2)),   // NBA Jam
        ("T-81033", -1, new(0x200000, 0, 0x200000, 1, 0x200000, 1, 256, 2)),   // NBA Jam (Japan)
        ("T-81406", -1, new(0x200001, 0, 0x200001, 0, 0x200000, 0, 256, 2)),   // NBA Jam Tournament Edition, Blockbuster World Video Game Championship II
        ("T-81276", -1, new(0x200001, 0, 0x200001, 0, 0x200000, 0, 256, 2)),   // NFL Quarterback Club
        ("T-81586", -1, new(0x200001, 0, 0x200001, 0, 0x200000, 0, 2048, 2)),  // NFL Quarterback Club 96
        ("T-81576", -1, new(0x200001, 0, 0x200001, 0, 0x200000, 0, 8192, 3)),  // College Slam
        ("T-81476", -1, new(0x200001, 0, 0x200001, 0, 0x200000, 0, 8192, 3)),  // Frank Thomas Big Hurt Baseball
        ("T-12046", -1, MdEepromWiring.Sega),                                   // Mega Man - The Wily Wars
        ("T-12053", 0xEA80, MdEepromWiring.Sega),                               // Rockman Mega World (the EEPROM release)
        ("T-50396", -1, new(0x200000, 7, 0x200000, 7, 0x200000, 6, 128, 1)),   // NHLPA Hockey 93
        ("T-50176", -1, new(0x200000, 7, 0x200000, 7, 0x200000, 6, 128, 1)),   // Rings of Power
        ("MK-1215", -1, MdEepromWiring.Sega),                                   // Evander Holyfield's "Real Deal" Boxing
        ("MK-1228", -1, MdEepromWiring.Sega),                                   // Greatest Heavyweights
        ("G-5538", -1, MdEepromWiring.Sega),                                    // Greatest Heavyweights (Japan)
        ("PR-1993", -1, MdEepromWiring.Sega),                                   // Greatest Heavyweights (Europe)
        ("G-4060", -1, MdEepromWiring.Sega),                                    // Wonder Boy in Monster World / Wonder Boy V
    ];

    /// <summary>A product code reduced to letters, a dash and the number without leading zeros ("GM T-081326 -00" -> "T-81326").</summary>
    internal static string ProductCode(string serial)
    {
        var m = System.Text.RegularExpressions.Regex.Match(serial, @"([A-Z]{1,2})\s*-\s*0*(\d{3,6})");
        return m.Success ? m.Groups[1].Value + "-" + m.Groups[2].Value : "";
    }

    /// <summary>The largest image accepted: 10 MB (the Super Street Fighter II mapper reaches 16 MB of address space; the
    /// biggest released game is 5 MB).</summary>
    public const int MaxRom = 10 << 20;

    /// <summary>The file is a Mega Drive image: "SEGA" at 100h (or 101h, as a few early games have it), directly or after
    /// de-interleaving an .smd file. Used to place an ambiguous .bin.</summary>
    public static bool LooksLikeMegaDrive(ReadOnlySpan<byte> data)
    {
        if (HasSega(data) || IsSwapped(data)) return true;
        if (data.Length >= 512 + 0x4000 && IsSmd(data))
        {
            var block = Deinterleave(data.Slice(512, 0x4000));
            return HasSega(block);
        }
        return false;
    }

    static bool HasSega(ReadOnlySpan<byte> d) =>
        d.Length >= 0x200 && (d.Slice(0x100, 4).SequenceEqual("SEGA"u8) || d.Slice(0x101, 4).SequenceEqual("SEGA"u8));

    /// <summary>An image with the two bytes of every word swapped ("ESAG" at 100h): how the Triple Play cartridges' ROMs read
    /// out, their data lines wired the other way round.</summary>
    static bool IsSwapped(ReadOnlySpan<byte> d) => d.Length >= 0x200 && (d.Length & 1) == 0 && d.Slice(0x100, 4).SequenceEqual("ESAG"u8);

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

    /// <summary>The image a file holds as the 68000 sees it: an .smd file de-interleaved, a byte-swapped image put right, a 512-byte copier header removed. This
    /// is what RetroAchievements hashes.</summary>
    public static byte[] Normalize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (IsSmd(data)) return Deinterleave(data.AsSpan(512));
        if (IsSwapped(data))
        {
            var o = new byte[data.Length];
            for (int i = 0; i < o.Length; i += 2) { o[i] = data[i + 1]; o[i + 1] = data[i]; }
            return o;
        }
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
        // Virtua Racing carries its own processor (the SVP, a DSP that draws its 3-D scenes), which is not emulated
        if (ProductCode(serial) is "MK-1229" or "G-7001" || serial.Contains("MK-1229", StringComparison.Ordinal))
            throw new NotSupportedException("Virtua Racing needs the SVP processor in its cartridge, which this emulator does not have.");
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
        // a 4 MB image whose last megabyte is blank with save RAM at 200000h (Triple Play): the cartridge answers 200000h-2FFFFFh
        // with its RAM and the image's third megabyte at 300000h-3FFFFFh (its code jumps there)
        if (rom.Length == 0x400000 && save != MdSaveKind.None && start >> 20 == 2 && !rom.AsSpan(0x300000).ContainsAnyExcept((byte)0xFF))
            rom.AsSpan(0x200000, 0x100000).CopyTo(rom.AsSpan(0x300000));
        // QuackShot: two 256 KB ROMs, the second answering at 100000h (its header's ROM range ends at 13FFFFh; it checksums
        // 200h-3FFFFh and 100000h-13FFFFh); the image holds them one after the other
        if (rom.Length == 0x80000 && Be32(rom, 0x1A4) == 0x13FFFF)
        {
            var q = new byte[0x140000];
            rom.CopyTo(q, 0);
            rom.AsSpan(0x40000, 0x40000).CopyTo(q.AsSpan(0x100000));
            rom = q;
        }
        int regions = ParseRegions(rom);
        bool ssf2 = rom.Length > 0x400000;
        var wiring = MdEepromWiring.Sega;
        string code = ProductCode(Text(rom, 0x180, 14).Replace("GM", "", StringComparison.Ordinal));
        int checksum = rom[0x18E] << 8 | rom[0x18F];
        foreach (var (c, sum, w) in EepromGames)
            if (code == c && (sum < 0 || sum == checksum)) { save = MdSaveKind.Eeprom; wiring = w; break; }
        if (save == MdSaveKind.Eeprom)
        {
            start = Math.Min(wiring.SdaIn, Math.Min(wiring.SdaOut, wiring.Scl)) & ~1u;
            end = Math.Max(wiring.SdaIn, Math.Max(wiring.SdaOut, wiring.Scl)) | 1;
            size = wiring.Size;
        }
        return new MdCartridge(rom, save, start, end, size, ssf2, title, serial, regions, io.Contains('6', StringComparison.Ordinal), wiring);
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
