using System.Buffers.Binary;

namespace AtariCore;

/// <summary>
/// The Jaguar's program files: cartridge images (.j64 / .jag: the whole cartridge from 800000h, with the boot ROM's 8 KB
/// signature block first and the start address in the long at 800404h), header-stripped cartridge images (.rom: the cartridge
/// from 802000h, a whole number of megabytes less those 8 KB) and programs to load into DRAM (.abs: the DRI / Alcyon header
/// 601Ah or 601Bh, or COFF 0150h).
/// </summary>
public static class JaguarCart
{
    /// <summary>The largest cartridge: 800000h-DFFFFFh.</summary>
    public const int MaxCart = 0x600000;
    /// <summary>The signature block the boot ROM checks, before the program at 802000h.</summary>
    public const int HeaderSize = 0x2000;

    /// <summary>A program to put in DRAM: its bytes, where they go, where it starts.</summary>
    public sealed record Program(byte[] Data, uint Address, uint Entry, uint BssSize);

    /// <summary>What a file holds: the cartridge space's bytes from 800000h, the start address, whether the boot ROM's
    /// signature block is present (the real boot ROM can start it), and a program for DRAM (.abs).</summary>
    public sealed record Image(byte[] Cart, uint Entry, bool Signed, Program? Program);

    /// <summary>A .rom of a size a header-stripped cartridge has.</summary>
    public static bool IsStrippedSize(long size) => size is 0x100000 - HeaderSize or 0x200000 - HeaderSize or 0x400000 - HeaderSize or 0x600000 - HeaderSize;

    /// <summary>The file has the cartridge layout: the start address at 404h in cartridge space.</summary>
    public static bool HasCartHeader(ReadOnlySpan<byte> d) =>
        d.Length >= 0x408 && BinaryPrimitives.ReadUInt32BigEndian(d[0x404..]) is >= 0x800000 and < 0xE00000;

    /// <summary>An .abs header (DRI 601Ah/601Bh or COFF 0150h).</summary>
    public static bool IsProgram(ReadOnlySpan<byte> d) =>
        d.Length >= 0x24 && BinaryPrimitives.ReadUInt16BigEndian(d) is 0x601A or 0x601B or 0x0150;

    public static Image Parse(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        string ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        if (ext == ".abs" || (ext is ".cof" or ".prg" && IsProgram(data)))
        {
            var p = ParseProgram(data) ?? throw new InvalidDataException("Not a Jaguar program: no DRI or COFF header.");
            return new Image([], p.Entry, false, p);
        }
        if (!HasCartHeader(data) && (ext == ".rom" || IsStrippedSize(data.Length)))
        {
            // the cartridge from 802000h: the signature block is missing (the built-in boot starts it)
            var cart = new byte[Math.Min(MaxCart, HeaderSize + data.Length)];
            cart.AsSpan(0, HeaderSize).Fill(0xFF);
            data.AsSpan(0, cart.Length - HeaderSize).CopyTo(cart.AsSpan(HeaderSize));
            return new Image(cart, 0x802000, false, null);
        }
        if (data.Length < 0x408) throw new InvalidDataException("Too small for a Jaguar cartridge.");
        var c = data.Length <= MaxCart ? data : data[..MaxCart];
        uint entry = BinaryPrimitives.ReadUInt32BigEndian(c.AsSpan(0x404));
        if (entry is not (>= 0x800000 and < 0xE00000)) entry = 0x802000;
        return new Image(c, entry, true, null);
    }

    /// <summary>The DRI header (Atari's ST format: 601Ah, sizes of text, data, bss, symbols; 601Bh adds the load addresses at
    /// 16h / 1Ah / 1Eh and the text follows at 24h) or COFF (0150h: the a.out header's entry at 24h + 10h, the section headers'
    /// physical address, size and file offset). Both as BeamRacer reads them (unverified against an assembler's output).</summary>
    public static Program? ParseProgram(byte[] d)
    {
        ushort magic = BinaryPrimitives.ReadUInt16BigEndian(d);
        if (magic is 0x601A or 0x601B)
        {
            uint text = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(2)), dat = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(6));
            uint bss = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(10));
            int start = magic == 0x601B ? 0x24 : 0x1C;
            uint load = magic == 0x601B ? BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(0x16)) : 0x4000;
            long len = Math.Min((long)text + dat, d.Length - start);
            if (len <= 0 || load + len > 0x200000) return null;
            return new Program(d.AsSpan(start, (int)len).ToArray(), load, load, bss);
        }
        if (magic == 0x0150)
        {
            int sections = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(2));
            int opt = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(16));
            if (opt < 28 || 20 + opt + sections * 40 > d.Length) return null;
            uint entry = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(20 + 16));
            uint lo = uint.MaxValue, hi = 0;
            for (int s = 0; s < sections; s++)
            {
                int h = 20 + opt + s * 40;
                uint pa = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(h + 8)), size = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(h + 16));
                uint ptr = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(h + 20));
                if (ptr == 0 || size == 0) continue;
                lo = Math.Min(lo, pa);
                hi = Math.Max(hi, pa + size);
            }
            if (lo >= hi || hi > 0x200000) return null;
            var image = new byte[hi - lo];
            for (int s = 0; s < sections; s++)
            {
                int h = 20 + opt + s * 40;
                uint pa = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(h + 8)), size = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(h + 16));
                uint ptr = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(h + 20));
                if (ptr == 0 || size == 0 || ptr + size > d.Length) continue;
                d.AsSpan((int)ptr, (int)size).CopyTo(image.AsSpan((int)(pa - lo)));
            }
            return new Program(image, lo, entry, 0);
        }
        return null;
    }
}
