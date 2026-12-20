using NesCore.Display;

namespace NesCore;

/// <summary>
/// Save-state thumbnails, shared by the desktop and Android apps: a small PNG next to the state file ("Game.ss3" -> "Game.ss3.png",
/// half size, 128x120, 2x2 box filtered). A sidecar file rather than a field inside the state keeps the state format (and old
/// states) unchanged, lets any image viewer open it, and travels with the state through the sync folder (NesCore.Sync).
/// </summary>
public static class StateThumbnail
{
    public const int Width = Ppu.Width / 2, Height = Ppu.Height / 2;
    public const string Suffix = ".png";

    /// <summary>Thumbnail file of a state file.</summary>
    public static string PathFor(string statePath) => statePath + Suffix;

    /// <summary>Half-size 0xAARRGGBB image of a 256x240 0x??RRGGBB frame (each output pixel = average of a 2x2 block).</summary>
    public static uint[] Downscale(ReadOnlySpan<uint> frame)
    {
        if (frame.Length < Ppu.Width * Ppu.Height) throw new ArgumentException("Not a full NES frame", nameof(frame));
        var o = new uint[Width * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int i = y * 2 * Ppu.Width + x * 2;
                uint a = frame[i], b = frame[i + 1], c = frame[i + Ppu.Width], d = frame[i + Ppu.Width + 1];
                uint r = (((a >> 16) & 0xFF) + ((b >> 16) & 0xFF) + ((c >> 16) & 0xFF) + ((d >> 16) & 0xFF) + 2) / 4;
                uint g = (((a >> 8) & 0xFF) + ((b >> 8) & 0xFF) + ((c >> 8) & 0xFF) + ((d >> 8) & 0xFF) + 2) / 4;
                uint bl = ((a & 0xFF) + (b & 0xFF) + (c & 0xFF) + (d & 0xFF) + 2) / 4;
                o[y * Width + x] = 0xFF000000u | (r << 16) | (g << 8) | bl;
            }
        return o;
    }

    /// <summary>PNG bytes of the thumbnail of a 256x240 frame (Ppu.FrameBuffer layout).</summary>
    public static byte[] Encode(ReadOnlySpan<uint> frame)
    {
        var ms = new MemoryStream();
        PngWriter.Write(ms, Downscale(frame), Width, Height);
        return ms.ToArray();
    }

    /// <summary>Writes (or, when <paramref name="frame"/> is empty, removes) the thumbnail of a state file. Never throws: a
    /// thumbnail is decoration, the state itself is what matters.</summary>
    public static void Write(string statePath, ReadOnlySpan<uint> frame)
    {
        try
        {
            if (frame.IsEmpty) { File.Delete(PathFor(statePath)); return; }
            File.WriteAllBytes(PathFor(statePath), Encode(frame));
        }
        catch { }
    }

    /// <summary>Thumbnail of a console picture of <paramref name="width"/> x <paramref name="height"/> (rows of that width): the NES's
    /// 256x240 halved as above, a smaller picture (the Game Boy's 160x144) kept at its own size, a larger one (Super NES hi-res)
    /// at the console's low-resolution size. Never throws.</summary>
    public static void Write(string statePath, ReadOnlySpan<uint> frame, int width, int height)
    {
        if (width == Ppu.Width && height == Ppu.Height) { Write(statePath, frame); return; }
        try
        {
            if (width > Ppu.Width || height > Ppu.Height)
            {
                // a Super NES hi-res / interlaced picture: at its low-resolution size
                var half = new uint[Ppu.Width * Ppu.Height];
                height = Display.FrontFrame.CopyHalf(frame, width, height, half);
                width = Ppu.Width;
                frame = half;
            }
            if (width <= 0 || height <= 0 || frame.Length < width * height) { File.Delete(PathFor(statePath)); return; }
            var px = new uint[width * height];
            for (int i = 0; i < px.Length; i++) px[i] = 0xFF000000u | frame[i];
            var ms = new MemoryStream();
            PngWriter.Write(ms, px, width, height);
            File.WriteAllBytes(PathFor(statePath), ms.ToArray());
        }
        catch (IOException) { } // decoration only, as above
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Width and height from a PNG header, or null if the bytes are not a PNG (tests, sanity checks).</summary>
    public static (int w, int h)? PngSize(ReadOnlySpan<byte> png)
    {
        if (png.Length < 24 || png[0] != 0x89 || png[1] != 'P' || png[2] != 'N' || png[3] != 'G' || png[12] != 'I' || png[13] != 'H') return null;
        static int Be(ReadOnlySpan<byte> b) => (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
        return (Be(png[16..]), Be(png[20..]));
    }
}
