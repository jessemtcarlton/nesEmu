namespace AtariCore;

/// <summary>
/// A Lynx cartridge as the console addresses it (Epyx hardware notes, "Cartridge"): an 8-bit page number shifted in one bit at a
/// time (Mikey IODAT bit 1, clocked by the CART ADDRESS STROBE in SYSCTL1 bit 0) and a counter inside the page that a read of
/// RCART0 / RCART1 advances and a high strobe resets. The page size comes from the .lnx header (bank 0's page size) or, for a
/// headerless .lyx image, from the image size (256 pages). The .lnx header also gives the title, the rotation and the EEPROM.
/// </summary>
public sealed class LynxCart
{
    public const int HeaderSize = 64;

    [NesCore.NonState] public byte[] Rom = [];
    [NesCore.NonState] public int PageSize = 1024, Bank1PageSize;
    [NesCore.NonState] public string Title = "";
    /// <summary>0 none, 1 left, 2 right (the .lnx header's rotation byte).</summary>
    [NesCore.NonState] public int Rotation;
    /// <summary>The serial EEPROM the .lnx header names (0 none, 1 93C46 ... 5 93C86), its size in 16-bit words.</summary>
    [NesCore.NonState] public int EepromType;

    public int Page, Offset;
    public bool Strobe;

    public static bool HasHeader(ReadOnlySpan<byte> image) => image.Length > HeaderSize && HasSignature(image);

    /// <summary>The header's signature ("LYNX"): enough for the platform's probe, which sees 16 bytes.</summary>
    public static bool HasSignature(ReadOnlySpan<byte> head) => head.Length >= 4 && head[..4].SequenceEqual("LYNX"u8);

    public static LynxCart Create(byte[] image, string fileName)
    {
        var c = new LynxCart();
        if (HasHeader(image))
        {
            c.PageSize = image[4] | image[5] << 8;
            c.Bank1PageSize = image[6] | image[7] << 8;
            c.Title = System.Text.Encoding.ASCII.GetString(image, 10, 32).TrimEnd('\0', ' ');
            c.Rotation = image[58];
            c.EepromType = image[60] & 7;
            c.Rom = image[HeaderSize..];
        }
        else
        {
            c.Rom = image;
            c.PageSize = Math.Max(256, image.Length / 256);
            c.Rotation = RotationByName(fileName);
        }
        if (c.PageSize is not (256 or 512 or 1024 or 2048)) c.PageSize = Math.Clamp(1 << (int)Math.Ceiling(Math.Log2(Math.Max(256, c.Rom.Length / 256))), 256, 2048);
        if (c.Rom.Length == 0) throw new BeamRacer.Sdk.PlatformContentException("The Lynx cartridge image is empty.");
        return c;
    }

    /// <summary>The games that are played with the Lynx turned on its side (a .lyx image has no header to say so).</summary>
    static int RotationByName(string name)
    {
        string[] left = ["Gauntlet - The Third Encounter", "Klax", "Lexis"];
        foreach (var g in left) if (name.Contains(g, StringComparison.OrdinalIgnoreCase)) return 1;
        // NFL Football is held the other way: its own text reads upside down turned left (seen in the libretro comparison)
        string[] right = ["NFL Football"];
        foreach (var g in right) if (name.Contains(g, StringComparison.OrdinalIgnoreCase)) return 2;
        return 0;
    }

    public void PowerOn()
    {
        Page = 0;
        Offset = 0;
        Strobe = false;
    }

    /// <summary>The strobe line (SYSCTL1 bit 0): its rising edge shifts <paramref name="data"/> into the page number; while high
    /// the counter inside the page stays at 0.</summary>
    public void SetStrobe(bool high, bool data)
    {
        if (high && !Strobe) Page = ((Page << 1) | (data ? 1 : 0)) & 0xFF;
        Strobe = high;
        if (high) Offset = 0;
    }

    /// <summary>A read of RCART0: the byte at the page and counter; the counter advances.</summary>
    public byte Read()
    {
        int a = Page * PageSize + (Offset & (PageSize - 1));
        if (!Strobe) Offset = (Offset + 1) & 0x7FF;
        return Rom.Length == 0 ? (byte)0xFF : Rom[a % Rom.Length];
    }

    public bool IsConsistent() => Page is >= 0 and < 256 && Offset is >= 0 and < 0x800;
}
