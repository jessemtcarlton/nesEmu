namespace AtariCore;

/// <summary>The 7800 cartridge kinds BeamRacer runs.</summary>
public enum Scheme7800 : byte
{
    /// <summary>Up to 48 KB, at the top of 4000h-FFFFh.</summary>
    Flat,
    /// <summary>SuperGame: 16 KB banks at 8000h-BFFFh (a write there picks the bank), the last bank at C000h-FFFFh; 4000h-7FFFh
    /// holds RAM, bank 6 or the image's first 16 KB (144 KB images) as the header says.</summary>
    SuperGame,
    /// <summary>Absolute (F-18 Hornet): two 16 KB banks at 4000h-7FFFh picked by a write to 8000h, 8000h-FFFFh fixed.</summary>
    Absolute,
    /// <summary>Activision (Double Dragon, Rampage): 128 KB, the bank at A000h-DFFFh picked by an access of FF80h-FF87h.</summary>
    Activision,
}

/// <summary>
/// A 7800 cartridge: the .a78 header (the public A78 format: "ATARI7800" at offset 1, the title, the ROM size, the cartridge
/// type bits, controllers, TV system, save device) and the bank switching schemes of the 7800 Software Guide's memory map and
/// the cartridge notes on AtariAge. RAM on the cartridge (SuperGame's 16 KB at 4000h, two banks with banked RAM) and a POKEY at
/// 4000h or 0450h.
/// </summary>
public sealed class Cart7800
{
    public const int HeaderSize = 128;

    [NesCore.NonState] public byte[] Rom = [];
    [NesCore.NonState] public Scheme7800 Scheme;
    [NesCore.NonState] public int Type;
    [NesCore.NonState] public bool Pal, HighScore, PokeyAt4000, PokeyAt450, RamAt4000, RomAt4000, Bank6At4000, BankedRam;
    [NesCore.NonState] public byte Controller1 = 1, Controller2 = 1;
    [NesCore.NonState] public string Title = "";

    public byte[] Ram = [];
    public int Bank, RamBank;

    /// <summary>Reads the header of an .a78 image (null when it has none: a headerless image is a flat or SuperGame image by
    /// size).</summary>
    public static Cart7800 Create(byte[] image)
    {
        var c = new Cart7800();
        bool header = HasHeader(image);
        byte[] rom = header ? image[HeaderSize..] : image;
        if (rom.Length == 0) throw new BeamRacer.Sdk.PlatformContentException("The 7800 cartridge image is empty.");
        c.Rom = rom;
        if (header)
        {
            c.Title = System.Text.Encoding.ASCII.GetString(image, 17, 32).TrimEnd('\0', ' ');
            c.Type = image[53] << 8 | image[54];
            c.Controller1 = image[55];
            c.Controller2 = image[56];
            c.Pal = (image[57] & 1) != 0;
            c.HighScore = (image[58] & 1) != 0;
        }
        else c.Type = HeaderlessType(rom);
        int t = c.Type;
        c.PokeyAt4000 = (t & 0x0001) != 0;
        c.RamAt4000 = (t & 0x0004) != 0 || (t & 0x0080) != 0;
        c.RomAt4000 = (t & 0x0008) != 0;
        c.Bank6At4000 = (t & 0x0010) != 0;
        c.BankedRam = (t & 0x0020) != 0;
        c.PokeyAt450 = (t & 0x0040) != 0;
        c.Scheme = (t & 0x0100) != 0 ? Scheme7800.Activision
            : (t & 0x0200) != 0 ? Scheme7800.Absolute
            : (t & 0x0002) != 0 ? Scheme7800.SuperGame
            : rom.Length > 0xC000 ? Scheme7800.SuperGame : Scheme7800.Flat;
        if (c.Scheme == Scheme7800.Flat && rom.Length > 0xC000) throw new BeamRacer.Sdk.PlatformContentException("This 7800 cartridge is larger than 48 KB but its header names no bank switching.");
        c.Ram = c.RamAt4000 ? new byte[c.BankedRam ? 0x8000 : 0x4000] : [];
        return c;
    }

    /// <summary>The header's cartridge type for an image without a header: from <see cref="KnownTypes"/>, else 144 KB = SuperGame
    /// with its first bank at 4000h, more than 48 KB = SuperGame, else a flat cartridge.</summary>
    internal static int HeaderlessType(ReadOnlySpan<byte> rom) =>
        KnownTypes.TryGetValue(Crc32(rom), out int t) ? t
        : rom.Length == 0x24000 ? 0x000A
        : rom.Length > 0xC000 ? 0x0002 : 0x0000;

    /// <summary>Headerless dumps whose bank switching cannot be told from their size, by CRC-32. The types were found by running
    /// each game under every header type and keeping the one that shows the game (NesTest a78probe; docs/cleanroom/ATARI.md).</summary>
    static readonly Dictionary<uint, int> KnownTypes = new()
    {
        [0xC8B9D7B5u] = 0x0012, // Basketbrawl: SuperGame, bank 6 at 4000h
        [0x4A8F2171u] = 0x0012, // Meltdown
        [0x187EC84Eu] = 0x0012, // Midnight Mutants
        [0x5CC8C34Fu] = 0x0012, // Scrapyard Dog
        [0x5FD9A141u] = 0x0012, // Xenophobe
        [0xA44DF354u] = 0x0012, // Fatal Run
        [0x4407BA04u] = 0x0012, // Tower Toppler
        [0x05A2B94Cu] = 0x0012, // Ace of Aces
        [0x3B1F2F47u] = 0x0006, // Impossible Mission: SuperGame, RAM at 4000h
        [0x65C6DF3Fu] = 0x0006, // Summer Games
        [0xAAE12695u] = 0x0006, // Touchdown Football
        [0x39A316AAu] = 0x0100, // Rampage: Activision
        [0xAA265865u] = 0x0100, // Double Dragon
        [0x63D1C7C1u] = 0x0200, // F-18 Hornet: Absolute
    };

    static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }

    public static bool HasHeader(ReadOnlySpan<byte> image) =>
        image.Length > HeaderSize && HasSignature(image);

    /// <summary>The header's signature ("ATARI7800" at byte 1): enough for the platform's probe, which sees 16 bytes.</summary>
    public static bool HasSignature(ReadOnlySpan<byte> head) => head.Length >= 10 && head[1..10].SequenceEqual("ATARI7800"u8);

    int Banks16 => Math.Max(1, Rom.Length / 0x4000);

    public void PowerOn()
    {
        Array.Clear(Ram);
        Bank = 0;
        RamBank = 0;
    }

    /// <summary>A read of 4000h-FFFFh.</summary>
    public byte Read(int a, byte bus)
    {
        switch (Scheme)
        {
            case Scheme7800.SuperGame:
                if (a < 0x8000) return Read4000(a, bus);
                if (a < 0xC000) return Rom[(Bank % Banks16) * 0x4000 + (a & 0x3FFF)];
                return Rom[(Banks16 - 1) * 0x4000 + (a & 0x3FFF)];
            case Scheme7800.Absolute:
                if (a < 0x8000) return Rom[(Bank & 1) * 0x4000 + (a & 0x3FFF)];
                return Rom[Math.Min(Rom.Length - 0x8000, 0x8000) + (a & 0x7FFF)];
            case Scheme7800.Activision:
                // 128 KB as eight 16 KB banks: A000h-DFFFh the selected bank, E000h-FFFFh bank 7's first half, C000h... per the
                // cartridge notes: 4000h-5FFFh bank 6's second half, 6000h-7FFFh bank 6's first half, 8000h-9FFFh bank 7's second
                // half, E000h-FFFFh bank 7's first half
                if (a < 0x6000) return RomAt(6 * 0x4000 + 0x2000 + (a & 0x1FFF));
                if (a < 0x8000) return RomAt(6 * 0x4000 + (a & 0x1FFF));
                if (a < 0xA000) return RomAt(7 * 0x4000 + 0x2000 + (a & 0x1FFF));
                if (a < 0xE000) return RomAt(Bank * 0x4000 + (a - 0xA000));
                return RomAt(7 * 0x4000 + (a & 0x1FFF));
            default:
                if (PokeyAt4000 && a < 0x8000) return bus;
                if (RamAt4000 && a < 0x8000) return Ram[a & 0x3FFF];
                int off = a - (0x10000 - Rom.Length);
                return off >= 0 ? Rom[off] : bus;
        }
    }

    byte RomAt(int off) => off < Rom.Length ? Rom[off] : (byte)0xFF;

    byte Read4000(int a, byte bus)
    {
        if (RamAt4000) return Ram[(BankedRam ? (RamBank & 1) * 0x4000 : 0) + (a & 0x3FFF)];
        if (Bank6At4000) return Rom[Math.Min(6, Banks16 - 1) * 0x4000 + (a & 0x3FFF)];
        if (RomAt4000) return Rom[a & 0x3FFF];
        return bus;
    }

    /// <summary>A write to 4000h-FFFFh (bank switching, cartridge RAM).</summary>
    public void Write(int a, byte v)
    {
        switch (Scheme)
        {
            case Scheme7800.SuperGame:
                if (a < 0x8000) { if (RamAt4000) Ram[(BankedRam ? (RamBank & 1) * 0x4000 : 0) + (a & 0x3FFF)] = v; return; }
                if (a < 0xC000)
                {
                    // with RomAt4000 (144 KB images) the image's first 16 KB is at 4000h and the banks start after it
                    Bank = RomAt4000 ? (v & 7) + 1 : v & 0x0F;
                    if (BankedRam) RamBank = v >> 4 & 1;
                }
                return;
            case Scheme7800.Absolute:
                if (a is >= 0x8000 and < 0xC000) Bank = v == 2 ? 1 : 0;
                return;
            case Scheme7800.Activision:
                if (a is >= 0xFF80 and <= 0xFF87) Bank = a & 7;
                return;
            default:
                if (RamAt4000 && a < 0x8000) Ram[a & 0x3FFF] = v;
                return;
        }
    }

    /// <summary>Activision's bank switch is an access of any kind (its games switch with reads too).</summary>
    public void Access(int a)
    {
        if (Scheme == Scheme7800.Activision && a is >= 0xFF80 and <= 0xFF87) Bank = a & 7;
    }

    public bool IsConsistent() => Bank is >= 0 and < 16 && RamBank is 0 or 1;
}
