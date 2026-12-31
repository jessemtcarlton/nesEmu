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
/// compositor draws the console's own pixel there, except a change the core describes as a fixed map of each colour channel
/// (the Mega Drive's shadow and highlight, <see cref="Shade"/> and <see cref="SetShadeLevels"/>), which the compositor applies to
/// the replacement. An interlaced core that draws each field into its own rows (the Mega Drive's double resolution) starts its
/// frames with <see cref="BeginField"/>: the other field's rows keep their tiles. Filled on the emulation thread.
/// </summary>
public sealed class HdTileCapture
{
    /// <summary>Largest picture captured: 512 wide for the PC Engine's widest dot clock, 320 is the Mega Drive's H40; 480 rows for
    /// the Mega Drive's double-resolution interlace (a core spoils the frames it cannot compose, such as Super NES hi-res; taller
    /// frames are not composed).</summary>
    public const int MaxW = 512, MaxH = 480;
    /// <summary>Size of the frame being captured (the console's picture).</summary>
    public int W, H;
    /// <summary>Tile instance per pixel (index into <see cref="Tiles"/>), -1 = none recorded there.</summary>
    public readonly int[] Tile = new int[MaxW * MaxH];
    /// <summary>Per pixel: column (bits 0-2) and row (bits 3-5) in the tile, horizontal flip (bit 6), vertical flip (bit 7).</summary>
    public readonly byte[] Ofs = new byte[MaxW * MaxH];
    /// <summary>Per pixel: the intensity the console drew the tile's colour at, applied to the replacement through
    /// <see cref="ShadeMap"/>: <see cref="Normal"/>, <see cref="Shadow"/> or <see cref="Highlight"/>.</summary>
    public readonly byte[] Shade = new byte[MaxW * MaxH];
    /// <summary>Values of <see cref="Shade"/>.</summary>
    public const byte Normal = 0, Shadow = 1, Highlight = 2;
    /// <summary>Per colour channel value: what shadow (0-255) and highlight (256-511) make of it, null when the core has no such
    /// intensities (a pixel is then drawn as recorded).</summary>
    public byte[]? ShadeMap { get; private set; }
    /// <summary>The way back (for the recorder): the normal channel value a shadowed (0-255) or highlighted (256-511) one was drawn from.</summary>
    public byte[]? UnshadeMap { get; private set; }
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

    // BeginField: the field the frame before was (-1: not a field), and the instance map of the compaction
    int _field = -1;
    int[] _keep = new int[4096];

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
        _field = -1;
        Array.Fill(Tile, -1);
        Array.Fill(LineBright, 1f);
        NextLine();
    }

    /// <summary>A field of an interlaced picture of <paramref name="w"/> x <paramref name="h"/> starts, drawn into the rows of
    /// parity <paramref name="field"/> (0 or 1). When the frame before was the other field at the same size and complete, its rows
    /// keep their tiles (the console's picture keeps them too), and the instances only they use are kept; else this is
    /// <see cref="BeginFrame"/> (the other field's rows show the console's own pixels for one frame).</summary>
    public void BeginField(int w, int h, int field)
    {
        field &= 1;
        if (_field != (field ^ 1) || !Valid || W != Math.Min(w, MaxW) || H != Math.Min(h, MaxH))
        {
            BeginFrame(w, h);
            _field = field;
            return;
        }
        _usable = w <= MaxW && h <= MaxH;
        _field = field;
        // the instances the other field's rows show, in their order (so the bytes move only down, in place)
        if (_keep.Length < TileCount) _keep = new int[TileCount * 2];
        Array.Fill(_keep, -1, 0, TileCount);
        for (int y = field ^ 1; y < H; y += 2)
            for (int x = 0, p = y * MaxW; x < W; x++, p++)
                if (Tile[p] >= 0) _keep[Tile[p]] = 0;
        int n = 0, used = 0;
        for (int t = 0; t < TileCount; t++)
        {
            if (_keep[t] < 0) continue;
            ref var r = ref Tiles[t];
            if (r.DataOfs != used) Array.Copy(Data, r.DataOfs, Data, used, r.DataLen);
            r.DataOfs = used;
            used += r.DataLen;
            if (n != t) Tiles[n] = r;
            _keep[t] = n++;
        }
        TileCount = n; _dataUsed = used;
        for (int y = 0; y < H; y++)
        {
            var row = Tile.AsSpan(y * MaxW, W);
            if ((y & 1) == field) { row.Fill(-1); continue; }
            for (int x = 0; x < row.Length; x++) if (row[x] >= 0) row[x] = _keep[row[x]];
        }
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
        Tile[p] = tile; Ofs[p] = (byte)ofs; Shade[p] = Normal;
    }

    /// <summary><see cref="Set(int, int, int, int)"/> for a pixel the console drew at intensity <paramref name="shade"/> (<see cref="Shadow"/>,
    /// <see cref="Highlight"/>).</summary>
    public void Set(int x, int y, int tile, int ofs, byte shade)
    {
        if ((uint)x >= (uint)W || (uint)y >= (uint)H) return;
        int p = y * MaxW + x;
        Tile[p] = tile; Ofs[p] = (byte)ofs; Shade[p] = shade;
    }

    /// <summary>The console's intensities as levels of a colour channel: <paramref name="normal"/>[i] drawn shadowed is
    /// <paramref name="shadow"/>[i], highlighted <paramref name="highlight"/>[i] (<paramref name="normal"/> rising). Values between the
    /// levels (a replacement's own colours) are mapped along the straight line between the neighbouring levels, so the console's
    /// own colours map exactly both ways.</summary>
    public void SetShadeLevels(ReadOnlySpan<byte> normal, ReadOnlySpan<byte> shadow, ReadOnlySpan<byte> highlight)
    {
        if (normal.Length < 2 || shadow.Length != normal.Length || highlight.Length != normal.Length)
            throw new ArgumentException("one shadow and one highlight level for each of two or more normal levels");
        var map = new byte[512];
        var back = new byte[512];
        Fill(map.AsSpan(0, 256), normal, shadow);
        Fill(map.AsSpan(256), normal, highlight);
        Fill(back.AsSpan(0, 256), shadow, normal);
        Fill(back.AsSpan(256), highlight, normal);
        ShadeMap = map; UnshadeMap = back;
    }

    /// <summary>Piecewise-linear map from levels <paramref name="from"/> (rising) to <paramref name="to"/>, flat beyond the ends.</summary>
    static void Fill(Span<byte> dst, ReadOnlySpan<byte> from, ReadOnlySpan<byte> to)
    {
        for (int v = 0; v < 256; v++)
        {
            int i = 1;
            while (i < from.Length - 1 && v > from[i]) i++;
            int x0 = from[i - 1], x1 = from[i];
            int y;
            if (v <= x0) y = to[i - 1];
            else if (v >= x1) y = to[i];
            else y = to[i - 1] + ((to[i] - to[i - 1]) * (v - x0) * 2 + (x1 - x0)) / ((x1 - x0) * 2);
            dst[v] = (byte)Math.Clamp(y, 0, 255);
        }
    }

    /// <summary><paramref name="argb"/>'s colour channels through <paramref name="map"/> (<see cref="ShadeMap"/> or
    /// <see cref="UnshadeMap"/>) for intensity <paramref name="shade"/>; alpha kept.</summary>
    public static uint ShadePixel(uint argb, byte[] map, int shade)
    {
        ArgumentNullException.ThrowIfNull(map);
        int o = shade == Highlight ? 256 : 0;
        return argb & 0xFF000000u | (uint)map[o + (int)(argb >> 16 & 0xFF)] << 16 | (uint)map[o + (int)(argb >> 8 & 0xFF)] << 8 | map[o + (int)(argb & 0xFF)];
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
