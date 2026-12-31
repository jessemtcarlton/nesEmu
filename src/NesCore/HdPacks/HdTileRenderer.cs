namespace NesCore.HdPacks;

/// <summary>
/// The compositor for <see cref="HdTileCapture"/> systems: every console pixel becomes a scale x scale block. Where the capture
/// names a tile with a replacement, the matching scale x scale part of the replacement image is drawn (flipped with the tile,
/// the console's shadow or highlight applied to it (<see cref="HdTileCapture.Shade"/>), alpha blended over the console's pixel,
/// the rule's brightness and the line's master brightness applied); everywhere else
/// the console's own pixel is drawn. Rule choice per tile instance: the first &lt;tile&gt; rule in file order with the tile's key
/// and palette, else the first "default" rule for the key (any palette), else the same for its &lt;fallback&gt; key. Rules with
/// conditions are skipped (conditions are NES-only).
/// </summary>
public sealed class HdTileRenderer
{
    public readonly HdPack Pack;
    public readonly int Scale;
    readonly Dictionary<(HdTileKey, uint), int> _cache = new();
    const int MaxCacheEntries = 1 << 16;
    /// <summary>Largest scale for these systems (4x: a 1024 x 960 picture).</summary>
    public const int MaxScale = 4;

    public HdTileRenderer(HdPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        Pack = pack;
        if (pack.Scale is < 1 or > MaxScale) throw new InvalidDataException($"HD pack scale {pack.Scale}: this system takes 1 to {MaxScale}");
        Scale = pack.Scale;
    }

    /// <summary>Composes the captured frame: <paramref name="frame"/> is the console's picture (rows of
    /// <paramref name="frameStride"/>), <paramref name="output"/> gets c.W*Scale x c.H*Scale pixels in rows of
    /// <paramref name="outStride"/>.</summary>
    public void Render(HdTileCapture c, ReadOnlySpan<uint> frame, int frameStride, Span<uint> output, int outStride)
    {
        ArgumentNullException.ThrowIfNull(c);
        int s = Scale;
        if (output.Length < (c.H * s - 1) * outStride + c.W * s || frame.Length < (c.H - 1) * frameStride + c.W)
            throw new ArgumentException("buffer too small");
        if (_cache.Count > MaxCacheEntries) _cache.Clear();
        for (int i = 0; i < c.TileCount; i++) c.Tiles[i].Resolved = Resolve(c.Tiles[i].Key, c.Tiles[i].Palette);
        var tiles = Pack.Tiles;
        var shadeMap = c.ShadeMap;
        for (int y = 0; y < c.H; y++)
        {
            float lineBright = c.LineBright[y];
            for (int x = 0; x < c.W; x++)
            {
                uint orig = frame[y * frameStride + x];
                int o = y * s * outStride + x * s;
                int t = c.Tile[y * HdTileCapture.MaxW + x];
                int r = t >= 0 ? c.Tiles[t].Resolved : -1;
                if (r < 0)
                {
                    for (int sy = 0; sy < s; sy++) output.Slice(o + sy * outStride, s).Fill(orig);
                    continue;
                }
                var rule = tiles[r];
                var img = rule.Image;
                int ofs = c.Ofs[y * HdTileCapture.MaxW + x];
                int col = ofs & 7, row = ofs >> 3 & 7;
                bool hf = (ofs & 0x40) != 0, vf = (ofs & 0x80) != 0;
                float bright = rule.Brightness * lineBright;
                int shade = shadeMap != null ? c.Shade[y * HdTileCapture.MaxW + x] : 0;
                for (int sy = 0; sy < s; sy++)
                {
                    int iy = rule.Y + row * s + (vf ? s - 1 - sy : sy);
                    for (int sx = 0; sx < s; sx++)
                    {
                        int ix = rule.X + col * s + (hf ? s - 1 - sx : sx);
                        uint p = img.Px[iy * img.W + ix];
                        if (shade != 0) p = HdTileCapture.ShadePixel(p, shadeMap!, shade);
                        output[o + sy * outStride + sx] = Blend(p, orig, bright);
                    }
                }
            }
        }
    }

    static uint Blend(uint p, uint under, float bright)
    {
        uint a = p >> 24;
        if (a == 0) return under;
        float r = (p >> 16 & 0xFF) * bright, g = (p >> 8 & 0xFF) * bright, b = (p & 0xFF) * bright;
        if (a != 0xFF)
        {
            float k = a / 255f, ik = 1 - k;
            r = r * k + (under >> 16 & 0xFF) * ik;
            g = g * k + (under >> 8 & 0xFF) * ik;
            b = b * k + (under & 0xFF) * ik;
        }
        return 0xFF000000u | (uint)Math.Clamp((int)(r + 0.5f), 0, 255) << 16 | (uint)Math.Clamp((int)(g + 0.5f), 0, 255) << 8 | (uint)Math.Clamp((int)(b + 0.5f), 0, 255);
    }

    int Resolve(HdTileKey key, uint palette)
    {
        if (_cache.TryGetValue((key, palette), out int r)) return r;
        r = Find(key, palette);
        if (r < 0 && Pack.Fallbacks.TryGetValue(key, out var fb)) r = Find(fb, palette);
        _cache[(key, palette)] = r;
        return r;
    }

    int Find(HdTileKey key, uint palette)
    {
        if (!Pack.TilesByKey.TryGetValue(key, out var rules)) return -1;
        int def = -1;
        foreach (var rule in rules)
        {
            if (rule.Conds.Length > 0 || !Fits(rule)) continue;
            if (rule.Palette == palette) return rule.Index;
            if (rule.Default && def < 0) def = rule.Index;
        }
        return def;
    }

    bool Fits(HdTileRule r) => !r.Image.Missing && r.X >= 0 && r.Y >= 0 && r.X + 8 * Scale <= r.Image.W && r.Y + 8 * Scale <= r.Image.H;
}
