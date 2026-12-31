namespace Ps1Core;

/// <summary>What the debug viewers read of the GPU (Playstation.Inspect.cs): the display area's size, the texture page of the
/// drawing mode, the colour tables the last textured primitives used, and the page drawn as texels. Nothing here is state.</summary>
public sealed partial class Gpu
{
    /// <summary>The colour tables textured primitives used, the latest first: X / 16 in bits 0-5, Y in bits 6-14, bit 15 set for
    /// an 8-bit texture (the viewers' palettes).</summary>
    [NonState] public readonly int[] RecentCluts = new int[16];
    [NonState] public int RecentClutCount;

    /// <summary>A textured primitive used the CLUT at (<paramref name="x"/>, <paramref name="y"/>) for a texture of
    /// <paramref name="depth"/> (0 4-bit, 1 8-bit; 15-bit textures have none).</summary>
    void NoteClut(int x, int y, int depth)
    {
        if (depth > 1) return;
        int key = depth << 15 | y << 6 | x >> 4;
        var r = RecentCluts;
        if (RecentClutCount > 0 && r[0] == key) return;
        int at = Array.IndexOf(r, key, 0, RecentClutCount);
        if (at < 0)
        {
            if (RecentClutCount < r.Length) RecentClutCount++;
            at = RecentClutCount - 1; // a new one: the oldest falls off a full list
        }
        Array.Copy(r, 0, r, 1, at);
        r[0] = key;
    }

    /// <summary>The display area's width and height in VRAM pixels (24-bit colour: VRAM pixels the picture covers).</summary>
    public (int Width, int Height) DisplaySize
    {
        get
        {
            int w = (DisplayMode & 0x40) != 0 ? 368 : (DisplayMode & 3) switch { 0 => 256, 1 => 320, 2 => 512, _ => 640 };
            if ((DisplayMode & 0x10) != 0) w = w * 3 / 2;
            int lines = Math.Clamp(VRange2 - VRange1, 1, PalMode ? 288 : 240);
            return (w, Lines480 ? lines * 2 : lines);
        }
    }

    /// <summary>The VRAM position of the drawing mode's texture page (GP0 E1h).</summary>
    public (int X, int Y) TexturePageOrigin => ((int)(TexPage & 0xF) * 64, (int)((TexPage >> 4) & 1) * 256);

    /// <summary>The drawing mode's texture colour depth: 0 4-bit, 1 8-bit, 2 15-bit (3, reserved, reads as 15-bit).</summary>
    public int TexturePageDepth => Math.Min(2, (int)((TexPage >> 7) & 3));

    /// <summary>The drawing mode's texture page as 256 x 256 texels in colour depth <paramref name="depth"/> (0 4-bit, 1 8-bit,
    /// 2 15-bit), through the CLUT at (<paramref name="clutX"/>, <paramref name="clutY"/>), into <paramref name="dest"/>
    /// (0xAARRGGBB, row-major). Texels past VRAM's right edge wrap, as the GPU reads them.</summary>
    public void RenderTexturePage(int depth, int clutX, int clutY, Span<uint> dest)
    {
        var (px, py) = TexturePageOrigin;
        int clut = clutY * VramWidth;
        for (int v = 0; v < 256 && v * 256 < dest.Length; v++)
        {
            int row = ((py + v) & 511) * VramWidth;
            for (int u = 0; u < 256 && v * 256 + u < dest.Length; u++)
            {
                ushort t = depth switch
                {
                    0 => Vram[clut + ((clutX + ((Vram[row + ((px + (u >> 2)) & 1023)] >> ((u & 3) * 4)) & 0xF)) & 1023)],
                    1 => Vram[clut + ((clutX + ((Vram[row + ((px + (u >> 1)) & 1023)] >> ((u & 1) * 8)) & 0xFF)) & 1023)],
                    _ => Vram[row + ((px + u) & 1023)],
                };
                dest[v * 256 + u] = Rgb15(t);
            }
        }
    }
}
