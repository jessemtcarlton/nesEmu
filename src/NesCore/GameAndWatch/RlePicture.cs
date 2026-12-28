using System.Buffers.Binary;

namespace NesCore.GameAndWatch;

/// <summary>
/// A picture of an .mgw package (.rle): run-length coded RGB565 with transparent runs. Big-endian throughout: width (16 bits),
/// height (16 bits), the count of opaque pixels (32 bits), then one 32-bit offset per row (from the end of the offset table), and
/// per row a 16-bit field (1 in every row seen), a 16-bit count of runs and the runs: a 16-bit word with bit 15 set is that many
/// (bits 0-14) RGB565 pixels following it, with bit 15 clear that many transparent pixels. The pictures carry no position: an
/// element's place on the background is in the game's artwork map (<see cref="GwArtMap"/>). Format inferred from the user's
/// files and checked by decoding all 6,534 pictures of 59 packages exactly (docs/cleanroom/GWARTWORK.md).
/// </summary>
public sealed class RlePicture
{
    /// <summary>Largest width or height taken (the biggest background of 59 packages is 1,073 x 580).</summary>
    public const int MaxSide = 4096;
    /// <summary>Most pixels a picture may have (4 Mpx; the biggest of 59 packages has about 0.6 Mpx): a picture is decoded into
    /// width x height words whatever its size in the package, and a few bytes can claim 4096 x 4096 empty rows.</summary>
    public const int MaxPixels = 4 * 1024 * 1024;

    /// <summary>Width in pixels.</summary>
    public int Width { get; }
    /// <summary>Height in pixels.</summary>
    public int Height { get; }
    /// <summary>The pixels, rows top to bottom, 0xAARRGGBB: alpha FF where the picture has a pixel, 0 where it is transparent.</summary>
    public uint[] Pixels { get; }

    RlePicture(int w, int h, uint[] px) { Width = w; Height = h; Pixels = px; }

    /// <summary>A picture of the given pixels (tests and the compositor; not copied).</summary>
    public static RlePicture FromPixels(int width, int height, uint[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide || pixels.Length != width * height) throw new ArgumentException("Bad picture size.", nameof(pixels));
        return new RlePicture(width, height, pixels);
    }

    /// <summary>RGB565 to 0xFFRRGGBB (each channel's top bits repeated into its low bits).</summary>
    public static uint FromRgb565(int v)
    {
        int r = (v >> 11) & 31, g = (v >> 5) & 63, b = v & 31;
        return 0xFF000000u | (uint)(((r << 3) | (r >> 2)) << 16) | (uint)(((g << 2) | (g >> 4)) << 8) | (uint)((b << 3) | (b >> 2));
    }

    /// <summary>Decodes an .rle picture. Throws <see cref="InvalidDataException"/> when a size, an offset or a run does not fit.</summary>
    public static RlePicture Decode(ReadOnlySpan<byte> d)
    {
        if (d.Length < 8) throw new InvalidDataException("The picture is truncated.");
        int w = BinaryPrimitives.ReadUInt16BigEndian(d);
        int h = BinaryPrimitives.ReadUInt16BigEndian(d[2..]);
        long opaque = BinaryPrimitives.ReadUInt32BigEndian(d[4..]);
        if (w is < 1 or > MaxSide || h is < 1 or > MaxSide) throw new InvalidDataException($"Bad picture size {w} x {h}.");
        if ((long)w * h > MaxPixels) throw new InvalidDataException($"The picture is too big ({w} x {h}).");
        if (opaque > (long)w * h) throw new InvalidDataException("The picture claims more pixels than it has.");
        long table = 8 + (4L * h);
        if (table > d.Length) throw new InvalidDataException("The picture's row table is truncated.");
        var px = new uint[w * h];
        long seen = 0;
        for (int y = 0; y < h; y++)
        {
            long at = table + BinaryPrimitives.ReadUInt32BigEndian(d[(8 + (4 * y))..]);
            if (at + 4 > d.Length) throw new InvalidDataException($"Picture row {y} starts past the end.");
            int p = (int)at;
            int runs = BinaryPrimitives.ReadUInt16BigEndian(d[(p + 2)..]);
            p += 4;
            int x = 0;
            for (int i = 0; i < runs; i++)
            {
                if (p + 2 > d.Length) throw new InvalidDataException($"Picture row {y} is truncated.");
                int run = BinaryPrimitives.ReadUInt16BigEndian(d[p..]);
                p += 2;
                int n = run & 0x7FFF;
                if (x + n > w) throw new InvalidDataException($"Picture row {y} is wider than the picture.");
                if ((run & 0x8000) == 0) { x += n; continue; }
                if (p + (2L * n) > d.Length) throw new InvalidDataException($"Picture row {y} is truncated.");
                int o = y * w;
                for (int k = 0; k < n; k++, p += 2) px[o + x + k] = FromRgb565(BinaryPrimitives.ReadUInt16BigEndian(d[p..]));
                x += n;
                seen += n;
            }
        }
        if (seen != opaque) throw new InvalidDataException("The picture's pixel count does not match its runs.");
        return new RlePicture(w, h, px);
    }
}
