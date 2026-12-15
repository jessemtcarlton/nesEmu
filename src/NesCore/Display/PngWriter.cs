using System.IO.Compression;

namespace NesCore.Display;

/// <summary>Minimal 24-bit PNG encoder for 0xAARRGGBB pixel arrays.</summary>
public static class PngWriter
{
    public static void Write(Stream s, ReadOnlySpan<uint> argb, int w, int h)
    {
        var raw = new byte[h * (w * 3 + 1)];
        int o = 0;
        for (int y = 0; y < h; y++)
        {
            raw[o++] = 0;
            for (int x = 0; x < w; x++)
            {
                uint c = argb[y * w + x];
                raw[o++] = (byte)(c >> 16); raw[o++] = (byte)(c >> 8); raw[o++] = (byte)c;
            }
        }
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(raw);
        s.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        Be(ihdr, 0, (uint)w); Be(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 2;
        Chunk(s, "IHDR", ihdr);
        Chunk(s, "IDAT", ms.ToArray());
        Chunk(s, "IEND", []);
    }

    /// <summary>32-bit RGBA PNG (keeps the alpha channel of 0xAARRGGBB pixels).</summary>
    public static void WriteRgba(Stream s, ReadOnlySpan<uint> argb, int w, int h)
    {
        var raw = new byte[h * (w * 4 + 1)];
        int o = 0;
        for (int y = 0; y < h; y++)
        {
            raw[o++] = 1; // "Sub" filter: smooth images compress far better
            uint prev = 0;
            for (int x = 0; x < w; x++)
            {
                uint c = argb[y * w + x];
                raw[o++] = (byte)((c >> 16) - (prev >> 16)); raw[o++] = (byte)((c >> 8) - (prev >> 8));
                raw[o++] = (byte)(c - prev); raw[o++] = (byte)((c >> 24) - (prev >> 24));
                prev = c;
            }
        }
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(raw);
        s.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        Be(ihdr, 0, (uint)w); Be(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 6;
        Chunk(s, "IHDR", ihdr);
        Chunk(s, "IDAT", ms.ToArray());
        Chunk(s, "IEND", []);
    }

    public static void Save(string path, ReadOnlySpan<uint> argb, int w, int h)
    {
        using var fs = File.Create(path);
        Write(fs, argb, w, h);
    }

    static void Be(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    static void Chunk(Stream s, string type, byte[] data)
    {
        var hdr = new byte[8];
        Be(hdr, 0, (uint)data.Length);
        for (int i = 0; i < 4; i++) hdr[4 + i] = (byte)type[i];
        s.Write(hdr);
        s.Write(data);
        uint crc = 0xFFFFFFFF;
        foreach (var b in hdr.AsSpan(4)) crc = Crc(crc, b);
        foreach (var b in data) crc = Crc(crc, b);
        var c = new byte[4];
        Be(c, 0, ~crc);
        s.Write(c);
    }

    static readonly uint[] CrcTable = MakeTable();
    static uint[] MakeTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[n] = c; }
        return t;
    }
    static uint Crc(uint crc, byte b) => CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
}
