namespace PceCore;

/// <summary>The HuCard boards the core knows.</summary>
public enum PceMapper : byte
{
    /// <summary>ROM only (up to 1 MB, with the two-chip layouts of 384 KB and 768 KB cards).</summary>
    Plain = 0,
    /// <summary>Street Fighter II' Champion Edition: 512 KB fixed, four 512 KB banks at 40h-7Fh chosen by writes to 1FF0h-1FF3h.</summary>
    StreetFighter2 = 1,
    /// <summary>Populous: 32 KB of RAM on the card at pages 40h-43h.</summary>
    Populous = 2,
}

/// <summary>
/// A HuCard image made ready to run: the 512-byte copier header removed, a TurboGrafx-16 card's bit-reversed data bus undone,
/// the board recognised. HuCards hold their game at physical pages 00h-7Fh; images smaller than 1 MB are mirrored the way the
/// two-chip boards wire them (archaicpixels, pcetech.txt).
/// </summary>
public sealed class PceCartridge
{
    /// <summary>The ROM as the CPU sees it.</summary>
    public byte[] Rom { get; }
    public PceMapper Mapper { get; }
    /// <summary>The image was stored with its data bits reversed (a TurboGrafx-16 card dumped as wired) and was turned back.</summary>
    public bool WasBitReversed { get; }
    /// <summary>A SuperGrafx game (by the file's extension or a caller's choice).</summary>
    public bool SuperGrafx { get; }

    /// <summary>Largest image accepted: Street Fighter II's 2.5 MB plus a header.</summary>
    public const int MaxSize = 0x280000 + 512;

    PceCartridge(byte[] rom, PceMapper mapper, bool reversed, bool sgx) { Rom = rom; Mapper = mapper; WasBitReversed = reversed; SuperGrafx = sgx; }

    /// <summary>The bytes a game's hash and identity use: the image without a copier header and with the bit order undone.</summary>
    public static byte[] Normalize(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var rom = image.Length % 0x2000 == 512 ? image.AsSpan(512).ToArray() : (byte[])image.Clone();
        if (IsBitReversed(rom)) ReverseBits(rom);
        return rom;
    }

    /// <summary>Makes a cartridge from an image; throws <see cref="InvalidDataException"/> for one that cannot be a HuCard.</summary>
    public static PceCartridge Load(byte[] image, bool superGrafx)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length > MaxSize) throw new InvalidDataException($"This file is {image.Length / 1024} KB; the largest HuCard is 2.5 MB.");
        bool header = image.Length % 0x2000 == 512;
        var rom = header ? image.AsSpan(512).ToArray() : (byte[])image.Clone();
        if (rom.Length < 0x2000) throw new InvalidDataException("This file is too small to be a HuCard (less than 8 KB).");
        bool reversed = IsBitReversed(rom);
        if (reversed) ReverseBits(rom);
        var mapper = rom.Length > 0x100000 ? PceMapper.StreetFighter2 : IsPopulous(rom) ? PceMapper.Populous : PceMapper.Plain;
        return new PceCartridge(rom, mapper, reversed, superGrafx);
    }

    /// <summary>The reset vector (in the first 8 KB, which MPR7 maps at E000h when the console starts) points into E000h-FFFFh on
    /// a normal image; on a bit-reversed one its high byte only does after reversing.</summary>
    static bool IsBitReversed(byte[] rom)
    {
        if (rom.Length < 0x2000) return false;
        byte hi = rom[0x1FFF];
        return hi < 0xE0 && Reverse(hi) >= 0xE0;
    }

    /// <summary>A byte with its bits in the opposite order.</summary>
    public static byte Reverse(byte b)
    {
        int x = b;
        x = ((x >> 1) & 0x55) | ((x & 0x55) << 1);
        x = ((x >> 2) & 0x33) | ((x & 0x33) << 2);
        return (byte)((x >> 4) | (x << 4));
    }

    static void ReverseBits(byte[] rom)
    {
        for (int i = 0; i < rom.Length; i++) rom[i] = Reverse(rom[i]);
    }

    static bool IsPopulous(byte[] rom)
    {
        if (rom.Length != 0x80000) return false;
        var key = "POPULOUS"u8;
        return rom.AsSpan().IndexOf(key) >= 0;
    }

    /// <summary>The ROM offset of 8 KB page <paramref name="page"/> (00h-7Fh) on a plain board. Sizes of a power of two mirror.
    /// A 768 KB card is two chips chosen by bank bit 6: 512 KB at banks 00h-3Fh, 256 KB at 40h-7Fh (repeated). A 384 KB card
    /// answers as three 128 KB parts: the first 256 KB at 00h-1Fh, the last 128 KB at 20h-3Fh (twice) and 40h-4Fh / 60h-6Fh, the
    /// second 128 KB again at 50h-5Fh / 70h-7Fh. Inferred from what games bank (they use 00h-1Fh and 40h-4Fh; Military Madness
    /// needs the last part at 4Ch-4Fh, Dungeon Explorer the last part at 20h and the second at 50h).</summary>
    public int PlainPageOffset(int page)
    {
        int pages = Rom.Length / 0x2000;
        if (pages <= 0) return 0;
        page &= 0x7F;
        if ((pages & (pages - 1)) == 0) return page % pages * 0x2000;
        int a = 1;
        while (a * 2 < pages) a <<= 1; // the larger chip
        if (a > 0x40) return page % pages * 0x2000; // not a two-chip card (over 1 MB): plain repeat
        if (pages == 48) // 384 KB: see above
        {
            bool last = (page & 0x60) == 0x20 || (page & 0x50) == 0x40;
            return (last ? 0x20 | (page & 0x0F) : page & 0x1F) * 0x2000;
        }
        return page < 0x40 ? page % a * 0x2000 : (a + (page - 0x40) % (pages - a)) * 0x2000;
    }

}
