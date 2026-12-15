namespace NesCore.HdPacks;

/// <summary>
/// One tile as the PPU drew it on one scanline: a background tile fetch (8 pixels) or a sprite slot. Recorded at fetch time,
/// so CHR bank switches, CHR RAM updates and palette changes during the frame are seen exactly as rendered.
/// </summary>
public struct HdTileInst
{
    /// <summary>Pack lookup key: CHR ROM tile index, or the tile data for CHR RAM (or CHR ROM whose mapping is unknown).</summary>
    public HdTileKey Key;
    /// <summary>The tile's 16 bytes (plane 0 bytes 0-7, plane 1 bytes 8-15; byte 0 in the top bits), for original-pixel fallback and data matching.</summary>
    public ulong Lo, Hi;
    /// <summary>4 palette bytes as a pack writes them: $3F00 (or $FF for sprites), then the 3 colours of the tile's palette.</summary>
    public uint Palette;
    /// <summary>Sprite attribute byte (bit 5 behind background, 6 h-flip, 7 v-flip); 0 for background tiles.</summary>
    public byte Attr;
    public bool Sprite;
    /// <summary>Tile row drawn (0-7, in CHR space, i.e. after a vertical flip was applied).</summary>
    public byte Row;
    /// <summary>Screen position of the tile's top-left pixel (sprites: X and the 8x8 tile's top line; background: from the first recorded pixel).</summary>
    public short X, Y;
    /// <summary>Compositor cache: -2 unresolved, -1 no replacement, else index into the pack's tile rules.</summary>
    public int Resolved;

    /// <summary>2-bit pixel value at (col, row) of the tile (CHR space).</summary>
    public readonly int PixelAt(int col, int row)
    {
        int sh = (7 - row) * 8 + (7 - col);
        return (int)((Lo >> sh) & 1) | (int)((Hi >> sh) & 1) << 1;
    }
}

/// <summary>
/// Per-pixel record of what produced each pixel of a frame (filled by the PPU only while an HD pack is active): the background
/// tile and column/row inside it, and up to <see cref="MaxSprites"/> sprites covering the pixel in priority order (even where
/// the sprite's own pixel is transparent: an HD tile replaces its whole 8x8 area). Also the frame-level data conditions need.
/// </summary>
public sealed class HdFrameInfo
{
    public const int W = 256, H = 240, MaxSprites = 4;
    /// <summary>Background tile per pixel (index into <see cref="Tiles"/>), -1 = background not shown there.</summary>
    public readonly int[] BgTile = new int[W * H];
    /// <summary>Column (bits 0-2) and row (bits 3-5) inside the background tile.</summary>
    public readonly byte[] BgOfs = new byte[W * H];
    public readonly byte[] SprCount = new byte[W * H];
    /// <summary>Sprites per pixel: [pixel * MaxSprites + n], n = 0 is the highest priority.</summary>
    public readonly int[] SprTile = new int[W * H * MaxSprites];
    /// <summary>Column / row (CHR space, i.e. flips undone) inside the sprite's tile.</summary>
    public readonly byte[] SprOfs = new byte[W * H * MaxSprites];
    public HdTileInst[] Tiles = new HdTileInst[16384];
    public int TileCount;
    /// <summary>Colour emphasis (bits 6-8) and greyscale mask of each line, for drawing original pixels.</summary>
    public readonly int[] LineEmph = new int[H], LineGrey = new int[H];
    /// <summary>Palette RAM $3F00 at each line (backdrop).</summary>
    public readonly byte[] LineBackdrop = new byte[H];
    /// <summary>Values of the pack's watched addresses at the end of the frame (scanline 240).</summary>
    public byte[] Watched = [];
    /// <summary>Addresses to snapshot (CPU 0-$FFFF, PPU $10000+).</summary>
    public int[] WatchAddresses = [];
    public long Frame;
    /// <summary>Scroll at the start of the frame (Ppu.FrameScrollX/Y), for parallax backgrounds.</summary>
    public int ScrollX, ScrollY;
    /// <summary>A complete frame has been recorded since the capture was attached.</summary>
    public bool Valid;

    public HdFrameInfo(IEnumerable<int>? watch = null)
    {
        WatchAddresses = watch?.ToArray() ?? [];
        Watched = new byte[WatchAddresses.Length];
        Array.Fill(BgTile, -1);
    }

    internal int AddTile(in HdTileInst t)
    {
        if (TileCount == Tiles.Length) Array.Resize(ref Tiles, Tiles.Length * 2);
        Tiles[TileCount] = t;
        return TileCount++;
    }
}
