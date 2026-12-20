namespace NesCore.Display;

/// <summary>
/// The hosts' front buffer is always 256x240 with rows of 256 pixels (what the renderers, filters and TV frames are built for). A
/// smaller console picture (the Game Boy's 160x144) goes into its top-left corner and <see cref="DisplayOptions.ForSource(int, int, NesCore.Systems.ConsoleSystem)"/>
/// tells the renderers to show only that part. One column right of it and one row below it repeat its edge, so bilinear filters
/// sampling just past the picture see the picture, not black.
/// </summary>
public static class FrontFrame
{
    /// <summary>Copies a <paramref name="width"/> x <paramref name="height"/> picture (rows of <paramref name="width"/>) into
    /// <paramref name="front"/>, a 256x240 array of 4-byte pixels (int or uint).</summary>
    public static void Copy(uint[] picture, int width, int height, Array front)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(front);
        const int Stride = Ppu.Width;
        if (width == Stride && height == Ppu.Height) { Buffer.BlockCopy(picture, 0, front, 0, Stride * Ppu.Height * 4); return; }
        width = Math.Min(width, Stride); height = Math.Min(height, Ppu.Height);
        if (width <= 0 || height <= 0 || picture.Length < width * height) return;
        for (int y = 0; y < height; y++)
        {
            Buffer.BlockCopy(picture, y * width * 4, front, y * Stride * 4, width * 4);
            if (width < Stride) Buffer.BlockCopy(picture, (y * width + width - 1) * 4, front, (y * Stride + width) * 4, 4);
        }
        if (height < Ppu.Height) Buffer.BlockCopy(front, (height - 1) * Stride * 4, front, height * Stride * 4, Math.Min(width + 1, Stride) * 4);
    }
}
