namespace NesCore.HdPacks;

/// <summary>One tile as a tile-based core (Super NES, Game Boy, Mega Drive, PC Engine...) drew it on one line: its key, its palette and its bytes.</summary>
public struct HdTileRef
{
    /// <summary>Pack lookup key of the tile's bytes (<see cref="HdTileKey.FromData"/>).</summary>
    public HdTileKey Key;
    /// <summary>The palette as a pack writes it: a 32-bit FNV-1a hash of the colours the tile can use (<see cref="HdTileCapture.PaletteHash"/>).</summary>
    public uint Palette;
    /// <summary>The tile's bytes, as the console holds them, at <see cref="HdTileCapture.Data"/>[DataOfs..DataOfs + DataLen].</summary>
    public int DataOfs, DataLen;
    /// <summary>Compositor cache: -2 unresolved, -1 no replacement, else the index of the pack's tile rule.</summary>
    public int Resolved;
}

/// <summary>
/// What a tile-based console drew at each pixel of a frame, for HD packs on the systems other than the NES (BeamRacer's
/// extension of the NES format, docs/site/tools/hd-packs.md): the tile seen there (the layer that won the pixel), the pixel's
/// column and row in the tile (tile space: flips undone) and the flips. A core fills it only while a pack or a recording is
/// attached (<see cref="Systems.IHdTileCore.HdTiles"/>); without one the core's cost is one null check per line or per pixel.
/// A pixel is left out (-1) where the console changed the tile's colour on its way out (Super NES colour math), so the
/// compositor draws the console's own pixel there. Filled on the emulation thread.
/// </summary>
public sealed class HdTileCapture
{
    /// <summary>Largest picture captured: 512 wide for the PC Engine's widest dot clock, 320 is the Mega Drive's H40 (a core
    /// spoils the frames it cannot compose, such as Super NES hi-res; taller frames are not composed).</summary>
    public const int MaxW = 512, MaxH = 240;
    /// <summary>Size of the frame being captured (the console's picture).</summary>
    public int W, H;
    /// <summary>Tile instance per pixel (index into <see cref="Tiles"/>), -1 = none recorded there.</summary>
    public readonly int[] Tile = new int[MaxW * MaxH];
    /// <summary>Per pixel: column (bits 0-2) and row (bits 3-5) in the tile, horizontal flip (bit 6), vertical flip (bit 7).</summary>
    public readonly byte[] Ofs = new byte[MaxW * MaxH];
    /// <summary>Per line: the console's master brightness (1 = full), applied to replacement pixels.</summary>
    public readonly float[] LineBright = new float[MaxH];
    public HdTileRef[] Tiles = new HdTileRef[4096];
    public int TileCount;
    /// <summary>The bytes of every instance (<see cref="HdTileRef.DataOfs"/>).</summary>
    public byte[] Data = new byte[4096 * 32];
    int _dataUsed;
    /// <summary>A complete, composable frame has been captured (false after a frame the compositor cannot use).</summary>
    public bool Valid;
    /// <summary>Frames captured since the capture was attached.</summary>
    public long Frames;
    bool _usable;

    // per-line cache: the core's own description of a tile source (address, format, palette) -> instance
    const int CacheSize = 1024;
    readonly int[] _cacheSrc = new int[CacheSize], _cacheVal = new int[CacheSize], _cacheGen = new int[CacheSize];
    int _gen = 1;

    public HdTileCapture() => Array.Fill(Tile, -1);

    /// <summary>A frame of <paramref name="w"/> x <paramref name="h"/> starts (the core's first line).</summary>
    public void BeginFrame(int w, int h)
    {
        W = Math.Min(w, MaxW); H = Math.Min(h, MaxH);
        _usable = w <= MaxW && h <= MaxH;
        TileCount = 0; _dataUsed = 0;
        Array.Fill(Tile, -1);
        Array.Fill(LineBright, 1f);
        NextLine();
    }

    /// <summary>The frame cannot be composed (a hi-res or interlaced Super NES frame): the console's own picture is shown.</summary>
    public void Spoil() => _usable = false;

    /// <summary>The frame is complete.</summary>
    public void EndFrame()
    {
        Valid = _usable;
        Frames++;
    }

    /// <summary>Forgets the sources of the line before (a tile's bytes may change between lines).</summary>
    public void NextLine()
    {
        if (++_gen == int.MaxValue) { Array.Clear(_cacheGen); _gen = 1; }
    }

    /// <summary>The instance this line already made for the core's source <paramref name="src"/>, or -1.</summary>
    public int Find(int src)
    {
        int i = Slot(src);
        for (int n = 0; n < CacheSize; n++, i = (i + 1) & (CacheSize - 1))
        {
            if (_cacheGen[i] != _gen) return -1;
            if (_cacheSrc[i] == src) return _cacheVal[i];
        }
        return -1;
    }

    static int Slot(int src) => (int)((uint)(src * -1640531535) >> 22);

    /// <summary>A new instance for source <paramref name="src"/>: the tile's <paramref name="data"/> and the colours it can use
    /// (<paramref name="palette"/>, hashed). Returns its index.</summary>
    public int Add(int src, ReadOnlySpan<byte> data, ReadOnlySpan<byte> palette) => Add(src, data, PaletteHash(palette));

    /// <summary>A new instance with an already hashed palette.</summary>
    public int Add(int src, ReadOnlySpan<byte> data, uint paletteHash)
    {
        if (TileCount == Tiles.Length) Array.Resize(ref Tiles, Tiles.Length * 2);
        if (_dataUsed + data.Length > Data.Length) Array.Resize(ref Data, Math.Max(Data.Length * 2, _dataUsed + data.Length));
        data.CopyTo(Data.AsSpan(_dataUsed));
        int t = TileCount++;
        Tiles[t] = new HdTileRef { Key = HdTileKey.FromData(data), Palette = paletteHash, DataOfs = _dataUsed, DataLen = data.Length, Resolved = -2 };
        _dataUsed += data.Length;
        int i = Slot(src);
        for (int n = 0; n < CacheSize; n++, i = (i + 1) & (CacheSize - 1))
            if (_cacheGen[i] != _gen || _cacheSrc[i] == src)
            {
                _cacheGen[i] = _gen; _cacheSrc[i] = src; _cacheVal[i] = t;
                break;
            }
        return t;
    }

    /// <summary>Pixel (<paramref name="x"/>, <paramref name="y"/>) shows instance <paramref name="tile"/> at <paramref name="ofs"/>
    /// (column | row &lt;&lt; 3 | h-flip &lt;&lt; 6 | v-flip &lt;&lt; 7).</summary>
    public void Set(int x, int y, int tile, int ofs)
    {
        if ((uint)x >= (uint)W || (uint)y >= (uint)H) return;
        int p = y * MaxW + x;
        Tile[p] = tile; Ofs[p] = (byte)ofs;
    }

    /// <summary>Nothing recorded at the pixel (the console's own colour is shown).</summary>
    public void Clear(int x, int y)
    {
        if ((uint)x < (uint)W && (uint)y < (uint)H) Tile[y * MaxW + x] = -1;
    }

    /// <summary>The palette field of a pack line for these colour bytes (32-bit FNV-1a).</summary>
    public static uint PaletteHash(ReadOnlySpan<byte> palette)
    {
        uint h = 0x811C9DC5u;
        foreach (byte b in palette) h = (h ^ b) * 0x01000193u;
        return h;
    }
}
