namespace NesCore.HdPacks;

/// <summary>
/// CPU compositor: builds the (256 x scale) x (240 x scale) picture from a frame's <see cref="HdFrameInfo"/> and an
/// <see cref="HdPack"/>. Every NES pixel becomes a scale x scale block, drawn back to front:
///   backdrop, backgrounds 0-9, background-priority sprites, backgrounds 10-19, background tile, backgrounds 20-29,
///   foreground sprites, backgrounds 30-39; then &lt;addition&gt; tiles on top.
/// A tile with a replacement draws the matching scale x scale part of its HD image (flipped with the sprite; alpha
/// blended, brightness applied); without one its original pixel is drawn (unless the pack sets disableOriginalTiles).
/// Rule choice (per recorded tile instance, i.e. once per tile per scanline): the first rule in file order whose tile,
/// palette and conditions match; else the first matching "default" rule for the tile (any palette); else its &lt;fallback&gt; tile.
/// Lines are composed in parallel (<see cref="Threads"/>).
/// </summary>
public sealed class HdRenderer
{
    public readonly HdPack Pack;
    public readonly int Scale;
    public int OutW => 256 * Scale;
    public int OutH => 240 * Scale;
    /// <summary>Worker threads for the line loop (1 = compose on the calling thread only).</summary>
    public int Threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);
    /// <summary>Draw original pixels where no replacement exists (forced off by the pack's disableOriginalTiles).</summary>
    public bool DrawOriginal;

    readonly bool[] _frameCond;
    readonly Dictionary<(HdTileKey, uint), int> _cache = new();
    const int MaxCacheEntries = 1 << 18;
    readonly HashSet<HdTileKey> _keysWithConds = new();
    readonly List<HdBackground>[] _bgLayers = [new(), new(), new(), new()];
    HdFrameInfo _c = null!;
    uint[] _colors = [];
    uint[] _out = [];
    uint[] _frame = [];
    readonly HashSet<(int, int, int)> _addDone = new();

    public HdRenderer(HdPack pack)
    {
        Pack = pack;
        Scale = pack.Scale;
        DrawOriginal = (pack.Options & HdPackOptions.DisableOriginalTiles) == 0;
        _frameCond = new bool[pack.ConditionList.Count];
        foreach (var r in pack.Tiles) if (r.Conds.Length > 0) _keysWithConds.Add(r.Key);
        foreach (var kv in pack.Fallbacks) if (_keysWithConds.Contains(kv.Value)) _keysWithConds.Add(kv.Key);
    }

    /// <summary>Composes one frame into <paramref name="output"/> (OutW x OutH, 0xFFRRGGBB).</summary>
    /// <param name="frame">The PPU's own 256x240 picture: pixels with no recorded tile or sprite (forced blanking) keep its colour.</param>
    public void Render(HdFrameInfo c, uint[] colorTable512, uint[] frame, uint[] output)
    {
        if (output.Length < OutW * OutH) throw new ArgumentException("output too small");
        _c = c; _colors = colorTable512; _out = output; _frame = frame;
        EvalFrameConditions();
        PickBackgrounds();
        bool noCache = (Pack.Options & HdPackOptions.DisableCache) != 0;
        // the cache is a pure memo: CHR-RAM games key tiles by their pixels, so without a cap it grows for the whole session
        if (noCache || _cache.Count > MaxCacheEntries) _cache.Clear();
        for (int i = 0; i < c.TileCount; i++) c.Tiles[i].Resolved = Resolve(ref c.Tiles[i]);
        if (Threads <= 1) for (int y = 0; y < 240; y++) ComposeLine(y);
        else Parallel.For(0, 240, new ParallelOptions { MaxDegreeOfParallelism = Threads }, ComposeLine);
        if (Pack.Additions.Count > 0) DrawAdditions();
    }

    // ------------------------------------------------------------------ conditions

    void EvalFrameConditions()
    {
        var c = _c;
        foreach (var cond in Pack.ConditionList)
        {
            bool v = false;
            switch (cond.Type)
            {
                case HdCondType.MemoryCheck: case HdCondType.PpuMemoryCheck:
                    v = Compare(c.Watched[cond.Slot1] & cond.Mask, cond.Op, c.Watched[cond.Slot2] & cond.Mask); break;
                case HdCondType.MemoryCheckConstant: case HdCondType.PpuMemoryCheckConstant:
                    v = Compare(c.Watched[cond.Slot1] & cond.Mask, cond.Op, cond.Operand); break;
                case HdCondType.FrameRange: v = c.Frame % cond.Divisor >= cond.Compare; break;
                case HdCondType.TileAtPosition: v = BgMatchAt(cond.X, cond.Y, cond); break;
                case HdCondType.SpriteAtPosition: v = SpriteMatchAt(cond.X, cond.Y, cond); break;
            }
            _frameCond[cond.Id] = v;
        }
    }

    static bool Compare(int a, int op, int b) => op switch
    {
        0 => a == b, 1 => a != b, 2 => a > b, 3 => a < b, 4 => a >= b, _ => a <= b,
    };

    bool BgMatchAt(int x, int y, HdCondition cond)
    {
        if ((uint)x >= 256 || (uint)y >= 240) return false;
        int ti = _c.BgTile[y * 256 + x];
        if (ti < 0) return false;
        ref var t = ref _c.Tiles[ti];
        return t.Key == cond.Tile && (cond.AnyPalette || t.Palette == cond.Palette);
    }

    bool SpriteMatchAt(int x, int y, HdCondition cond)
    {
        if ((uint)x >= 256 || (uint)y >= 240) return false;
        int px = y * 256 + x, n = _c.SprCount[px];
        for (int i = 0; i < n; i++)
        {
            ref var t = ref _c.Tiles[_c.SprTile[px * HdFrameInfo.MaxSprites + i]];
            if (t.Key == cond.Tile && (cond.AnyPalette || t.Palette == cond.Palette)) return true;
        }
        return false;
    }

    bool CondTrue(HdCondition cond, in HdTileInst t) => cond.Type switch
    {
        HdCondType.HMirror => t.Sprite && (t.Attr & 0x40) != 0,
        HdCondType.VMirror => t.Sprite && (t.Attr & 0x80) != 0,
        HdCondType.BgPriority => t.Sprite && (t.Attr & 0x20) != 0,
        HdCondType.TileNearby => BgMatchAt(t.X + cond.X, t.Y + cond.Y, cond),
        HdCondType.SpriteNearby => SpriteMatchAt(t.X + cond.X, t.Y + cond.Y, cond),
        _ => _frameCond[cond.Id],
    };

    bool CondsOk(HdCondRef[] conds, in HdTileInst t)
    {
        foreach (var r in conds) if (CondTrue(r.Cond, t) == r.Negate) return false;
        return true;
    }

    /// <summary>Conditions of a background (no tile context: tile-relative conditions are false).</summary>
    bool BgCondsOk(HdCondRef[] conds)
    {
        foreach (var r in conds)
        {
            bool v = r.Cond.PerFrame && _frameCond[r.Cond.Id];
            if (v == r.Negate) return false;
        }
        return true;
    }

    void PickBackgrounds()
    {
        foreach (var l in _bgLayers) l.Clear();
        foreach (var b in Pack.Backgrounds)
        {
            if (b.Image.Missing || !BgCondsOk(b.Conds)) continue;
            _bgLayers[Math.Clamp(b.Priority / 10, 0, 3)].Add(b);
            if (Pack.Version < 106) break; // older packs: the first matching background only
        }
    }

    int Resolve(ref HdTileInst t)
    {
        var key = t.Key;
        bool cacheable = !_keysWithConds.Contains(key);
        if (cacheable && _cache.TryGetValue((key, t.Palette), out int hit)) return hit;
        int res = ResolveKey(key, t);
        if (res < 0 && Pack.Fallbacks.TryGetValue(key, out var fb)) res = ResolveKey(fb, t);
        if (cacheable) _cache[(key, t.Palette)] = res;
        return res;
    }

    int ResolveKey(HdTileKey key, in HdTileInst t)
    {
        if (!Pack.TilesByKey.TryGetValue(key, out var rules)) return -1;
        foreach (var r in rules)
            if (r.Palette == t.Palette && (r.Conds.Length == 0 || CondsOk(r.Conds, t))) return r.Index;
        foreach (var r in rules)
            if (r.Default && (r.Conds.Length == 0 || CondsOk(r.Conds, t))) return r.Index;
        return -1;
    }

    /// <summary>Rule chosen for the tile instance (after <see cref="Render"/>), or null. For tests.</summary>
    public HdTileRule? RuleOf(int tileInst) => _c.Tiles[tileInst].Resolved is int r and >= 0 ? Pack.Tiles[r] : null;

    // ------------------------------------------------------------------ composition

    void ComposeLine(int y)
    {
        var c = _c;
        int S = Scale, W = OutW;
        uint backdrop = _colors[c.LineEmph[y] | (c.LineBackdrop[y] & c.LineGrey[y])];
        bool anyBg = _bgLayers[0].Count + _bgLayers[1].Count + _bgLayers[2].Count + _bgLayers[3].Count > 0;
        for (int x = 0; x < 256; x++)
        {
            int px = y * 256 + x;
            int ox = x * S, oy = y * S;
            int n = c.SprCount[px], bt = c.BgTile[px];
            Fill(ox, oy, bt < 0 && n == 0 ? _frame[px] : backdrop);
            if (anyBg) DrawBackgrounds(0, ox, oy);
            for (int i = n - 1; i >= 0; i--)
            {
                int ti = c.SprTile[px * HdFrameInfo.MaxSprites + i];
                if ((c.Tiles[ti].Attr & 0x20) != 0) DrawTile(ti, c.SprOfs[px * HdFrameInfo.MaxSprites + i], ox, oy, y);
            }
            if (anyBg) DrawBackgrounds(1, ox, oy);
            if (bt >= 0) DrawTile(bt, c.BgOfs[px], ox, oy, y);
            if (anyBg) DrawBackgrounds(2, ox, oy);
            for (int i = n - 1; i >= 0; i--)
            {
                int ti = c.SprTile[px * HdFrameInfo.MaxSprites + i];
                if ((c.Tiles[ti].Attr & 0x20) == 0) DrawTile(ti, c.SprOfs[px * HdFrameInfo.MaxSprites + i], ox, oy, y);
            }
            if (anyBg) DrawBackgrounds(3, ox, oy);
        }
        _ = W;
    }

    void Fill(int ox, int oy, uint color)
    {
        int S = Scale, W = OutW;
        color |= 0xFF000000u;
        for (int j = 0; j < S; j++) _out.AsSpan((oy + j) * W + ox, S).Fill(color);
    }

    void DrawTile(int ti, byte ofs, int ox, int oy, int line)
    {
        ref var t = ref _c.Tiles[ti];
        int col = ofs & 7, row = ofs >> 3;
        if (t.Resolved >= 0)
        {
            var r = Pack.Tiles[t.Resolved];
            bool hf = t.Sprite && (t.Attr & 0x40) != 0, vf = t.Sprite && (t.Attr & 0x80) != 0;
            // flipped sprite: the screen pixel shows CHR column col; inside the block the HD pixels run mirrored
            Blit(r.Image, r.X + col * Scale, r.Y + row * Scale, ox, oy, hf, vf, r.Brightness, r.Opaque);
            return;
        }
        if (!DrawOriginal) return;
        int v = t.PixelAt(col, row);
        if (v == 0) return;
        int raw = (int)(t.Palette >> (8 * (3 - v))) & 0x3F;
        Fill(ox, oy, _colors[_c.LineEmph[line] | (raw & _c.LineGrey[line])]);
    }

    /// <summary>Draws a Scale x Scale block of <paramref name="img"/> from (sx, sy) at (ox, oy), alpha blended.</summary>
    void Blit(HdImage img, int sx, int sy, int ox, int oy, bool hf, bool vf, float bright, bool opaque)
    {
        int S = Scale, W = OutW;
        if (img.Missing) return;
        bool inside = sx >= 0 && sy >= 0 && sx + S <= img.W && sy + S <= img.H;
        var src = img.Px;
        var dst = _out;
        if (inside && opaque && bright == 1f && !hf)
        {
            for (int j = 0; j < S; j++)
                Array.Copy(src, (sy + (vf ? S - 1 - j : j)) * img.W + sx, dst, (oy + j) * W + ox, S);
            return;
        }
        int b256 = (int)(bright * 256 + 0.5f);
        for (int j = 0; j < S; j++)
        {
            int yy = sy + (vf ? S - 1 - j : j);
            if ((uint)yy >= (uint)img.H) continue;
            int srow = yy * img.W, drow = (oy + j) * W + ox;
            for (int i = 0; i < S; i++)
            {
                int xx = sx + (hf ? S - 1 - i : i);
                if ((uint)xx >= (uint)img.W) continue;
                uint p = src[srow + xx];
                uint a = p >> 24;
                if (a == 0) continue;
                if (b256 != 256) p = Brighten(p, b256);
                dst[drow + i] = a == 255 ? p | 0xFF000000u : BlendOver(dst[drow + i], p, a);
            }
        }
    }

    static uint Brighten(uint p, int b256)
    {
        uint r = (uint)Math.Min(255, (int)((p >> 16) & 0xFF) * b256 >> 8);
        uint g = (uint)Math.Min(255, (int)((p >> 8) & 0xFF) * b256 >> 8);
        uint b = (uint)Math.Min(255, (int)(p & 0xFF) * b256 >> 8);
        return (p & 0xFF000000u) | r << 16 | g << 8 | b;
    }

    static uint BlendOver(uint d, uint s, uint a)
    {
        uint ia = 255 - a;
        uint r = (((s >> 16) & 0xFF) * a + ((d >> 16) & 0xFF) * ia + 127) / 255;
        uint g = (((s >> 8) & 0xFF) * a + ((d >> 8) & 0xFF) * ia + 127) / 255;
        uint b = ((s & 0xFF) * a + (d & 0xFF) * ia + 127) / 255;
        return 0xFF000000u | r << 16 | g << 8 | b;
    }

    void DrawBackgrounds(int layer, int ox, int oy)
    {
        foreach (var b in _bgLayers[layer])
        {
            int sx = b.Left + ox + (int)(_c.ScrollX * b.HScroll * Scale);
            int sy = b.Top + oy + (int)(_c.ScrollY * b.VScroll * Scale);
            Blit(b.Image, sx, sy, ox, oy, false, false, b.Brightness, false);
        }
    }

    void DrawAdditions()
    {
        var c = _c;
        _addDone.Clear();
        for (int i = 0; i < c.TileCount; i++)
        {
            ref var t = ref c.Tiles[i];
            if (!Pack.AdditionsByKey.TryGetValue(t.Key, out var list)) continue;
            foreach (var a in list)
            {
                if (a.Palette != t.Palette) continue;
                int x = t.X + a.X, y = t.Y + a.Y;
                if (!_addDone.Add((x, y, a.GetHashCode()))) continue;
                var probe = new HdTileInst { Key = a.AddKey, Palette = a.AddPalette, Attr = t.Attr, Sprite = t.Sprite, X = (short)x, Y = (short)y };
                int r = ResolveKey(a.AddKey, probe);
                if (r < 0) continue;
                var rule = Pack.Tiles[r];
                bool hf = t.Sprite && (t.Attr & 0x40) != 0, vf = t.Sprite && (t.Attr & 0x80) != 0;
                for (int row = 0; row < 8; row++)
                    for (int col = 0; col < 8; col++)
                    {
                        int sx = x + (hf ? 7 - col : col), sy = y + (vf ? 7 - row : row);
                        if ((uint)sx >= 256 || (uint)sy >= 240) continue;
                        Blit(rule.Image, rule.X + col * Scale, rule.Y + row * Scale, sx * Scale, sy * Scale, hf, vf, rule.Brightness, false);
                    }
            }
        }
    }
}
