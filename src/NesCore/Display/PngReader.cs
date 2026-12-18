using System.Buffers.Binary;
using System.IO.Compression;

namespace NesCore.Display;

/// <summary>
/// Managed PNG decoder (PNG spec, ISO/IEC 15948): every colour type (grey, RGB, palette, grey+alpha, RGBA), bit depths 1-16,
/// tRNS transparency and Adam7 interlacing. Output is straight (non-premultiplied) 0xAARRGGBB, row-major.
/// Used for HD pack images; ancillary chunks other than tRNS (gamma, ICC, ...) are ignored, as in most emulators.
/// </summary>
public static class PngReader
{
    public static uint[] Decode(byte[] data, out int width, out int height)
    {
        ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (data.Length < 33 || !data.AsSpan(0, 8).SequenceEqual(sig)) throw new InvalidDataException("not a PNG file");
        int pos = 8, w = 0, h = 0, depth = 0, ctype = 0, interlace = 0;
        byte[]? plte = null, trns = null;
        using var idat = new MemoryStream();
        while (pos + 8 <= data.Length)
        {
            int len = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos));
            string type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
            pos += 8;
            if (len < 0 || (long)pos + len + 4 > data.Length) throw new InvalidDataException("truncated PNG chunk " + type);
            var body = data.AsSpan(pos, len);
            switch (type)
            {
                case "IHDR":
                    if (len < 13) throw new InvalidDataException("bad PNG header");
                    w = (int)BinaryPrimitives.ReadUInt32BigEndian(body); h = (int)BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
                    depth = body[8]; ctype = body[9]; interlace = body[12];
                    break;
                case "PLTE": plte = body.ToArray(); break;
                case "tRNS": trns = body.ToArray(); break;
                case "IDAT": idat.Write(body); break;
            }
            pos += len + 4; // + CRC
            if (type == "IEND") break;
        }
        if (w <= 0 || h <= 0 || (long)w * h > 64L * 1024 * 1024) throw new InvalidDataException("bad PNG size");
        int channels = ctype switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new InvalidDataException("bad PNG colour type") };
        if (depth is not (1 or 2 or 4 or 8 or 16) || (ctype != 0 && ctype != 3 && depth < 8) || (ctype == 3 && depth == 16)) throw new InvalidDataException("bad PNG bit depth");
        if (interlace > 1) throw new InvalidDataException("bad PNG interlace method");
        if (ctype == 3 && plte == null) throw new InvalidDataException("PNG palette missing");
        int bpp = Math.Max(1, channels * depth / 8);   // filter unit in bytes
        idat.Position = 0;
        byte[] raw;
        try
        {
            using (var z = new ZLibStream(idat, CompressionMode.Decompress))
            using (var ms = new MemoryStream())
            {
                // a few KB of IDAT can inflate to gigabytes: stop at what the image needs (Adam7 adds at most 7 filter bytes per row)
                long need = (long)h * (((long)w * channels * depth + 7) / 8 + 1) + 7L * h + 64;
                var chunk = new byte[81920];
                int n;
                while ((n = z.Read(chunk, 0, chunk.Length)) > 0)
                {
                    if (ms.Length + n > need) throw new InvalidDataException("PNG image data is larger than the image");
                    ms.Write(chunk, 0, n);
                }
                raw = ms.ToArray();
            }
        }
        catch (IOException e) { throw new InvalidDataException("PNG image data is damaged: " + e.Message, e); } // zlib reports some errors as ZLibException
        var px = new uint[w * h];
        int rp = 0;
        if (interlace == 0) DecodePass(raw, ref rp, px, w, 0, 0, 1, 1, w, h, depth, ctype, channels, bpp, plte, trns);
        else
        {
            // Adam7
            ReadOnlySpan<int> sx = [0, 4, 0, 2, 0, 1, 0], sy = [0, 0, 4, 0, 2, 0, 1], dx = [8, 8, 4, 4, 2, 2, 1], dy = [8, 8, 8, 4, 4, 2, 2];
            for (int p = 0; p < 7; p++)
            {
                int pw = (w - sx[p] + dx[p] - 1) / dx[p], ph = (h - sy[p] + dy[p] - 1) / dy[p];
                if (pw <= 0 || ph <= 0) continue;
                DecodePass(raw, ref rp, px, w, sx[p], sy[p], dx[p], dy[p], pw, ph, depth, ctype, channels, bpp, plte, trns);
            }
        }
        width = w; height = h;
        return px;
    }

    static void DecodePass(byte[] raw, ref int rp, uint[] px, int imgW, int x0, int y0, int dx, int dy, int pw, int ph,
        int depth, int ctype, int channels, int bpp, byte[]? plte, byte[]? trns)
    {
        int stride = (pw * channels * depth + 7) / 8;
        var prev = new byte[stride];
        var cur = new byte[stride];
        for (int y = 0; y < ph; y++)
        {
            if (rp + 1 + stride > raw.Length) throw new InvalidDataException("truncated PNG image data");
            int filter = raw[rp++];
            Array.Copy(raw, rp, cur, 0, stride);
            rp += stride;
            Unfilter(filter, cur, prev, bpp);
            int yy = y0 + y * dy;
            for (int x = 0; x < pw; x++) px[yy * imgW + x0 + x * dx] = Pixel(cur, x, depth, ctype, plte, trns);
            (prev, cur) = (cur, prev);
        }
    }

    static void Unfilter(int f, byte[] cur, byte[] prev, int bpp)
    {
        int n = cur.Length;
        switch (f)
        {
            case 0: break;
            case 1: for (int i = bpp; i < n; i++) cur[i] += cur[i - bpp]; break;
            case 2: for (int i = 0; i < n; i++) cur[i] += prev[i]; break;
            case 3:
                for (int i = 0; i < n; i++) cur[i] += (byte)(((i >= bpp ? cur[i - bpp] : 0) + prev[i]) >> 1);
                break;
            case 4:
                for (int i = 0; i < n; i++)
                {
                    int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                    cur[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                }
                break;
            default: throw new InvalidDataException("bad PNG filter " + f);
        }
    }

    /// <summary>Sample <paramref name="i"/> (0-based, of <paramref name="depth"/> bits) of a row, unscaled.</summary>
    static int Sample(byte[] row, int i, int depth) => depth switch
    {
        8 => row[i],
        16 => (row[i * 2] << 8) | row[i * 2 + 1],
        _ => (row[i * depth >> 3] >> (8 - depth - (i * depth & 7))) & ((1 << depth) - 1),
    };

    static byte To8(int v, int depth) => depth switch
    {
        8 => (byte)v, 16 => (byte)(v >> 8), 4 => (byte)(v * 17), 2 => (byte)(v * 85), _ => (byte)(v * 255),
    };

    static uint Pixel(byte[] row, int x, int depth, int ctype, byte[]? plte, byte[]? trns)
    {
        switch (ctype)
        {
            case 3:
            {
                int i = Sample(row, x, depth);
                if (i * 3 + 2 >= plte!.Length) return 0;
                uint a = trns != null && i < trns.Length ? trns[i] : 255u;
                return a << 24 | (uint)plte[i * 3] << 16 | (uint)plte[i * 3 + 1] << 8 | plte[i * 3 + 2];
            }
            case 0:
            {
                int v = Sample(row, x, depth);
                uint g = To8(v, depth);
                uint a = trns != null && trns.Length >= 2 && v == ((trns[0] << 8) | trns[1]) ? 0u : 255u;
                return a << 24 | g << 16 | g << 8 | g;
            }
            case 4:
            {
                uint g = To8(Sample(row, x * 2, depth), depth), a = To8(Sample(row, x * 2 + 1, depth), depth);
                return a << 24 | g << 16 | g << 8 | g;
            }
            case 2:
            {
                int r = Sample(row, x * 3, depth), g = Sample(row, x * 3 + 1, depth), b = Sample(row, x * 3 + 2, depth);
                uint a = 255;
                if (trns != null && trns.Length >= 6 && r == ((trns[0] << 8) | trns[1]) && g == ((trns[2] << 8) | trns[3]) && b == ((trns[4] << 8) | trns[5])) a = 0;
                return a << 24 | (uint)To8(r, depth) << 16 | (uint)To8(g, depth) << 8 | To8(b, depth);
            }
            default:
            {
                uint r = To8(Sample(row, x * 4, depth), depth), g = To8(Sample(row, x * 4 + 1, depth), depth);
                uint b = To8(Sample(row, x * 4 + 2, depth), depth), a = To8(Sample(row, x * 4 + 3, depth), depth);
                return a << 24 | r << 16 | g << 8 | b;
            }
        }
    }
}
