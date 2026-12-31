using System.Globalization;
using System.Text;
using NesCore.Display;
using NesCore.Sync;

namespace NesCore.HdPacks;

/// <summary>
/// "Record HD pack" for the <see cref="HdTileCapture"/> systems: collects every distinct tile (bytes and palette) the frames
/// show, with its pixels as the console showed them, and writes a pack an artist can edit: hires.txt (&lt;ver&gt;, &lt;scale&gt;,
/// &lt;system&gt;, one &lt;img&gt; per page, one &lt;tile&gt; per tile) and tiles-N.png pages of 16 x 16 tiles, each tile upscaled to
/// scale x 8 pixels square. A tile pixel never seen (always hidden by another layer, or transparent) stays transparent, so the
/// recorded pack draws the console's own pixel there. Pixels of lines at less than full brightness only fill pixels not seen
/// at full brightness (a fade does not darken the recorded tile); so do pixels drawn shadowed or highlighted
/// (<see cref="HdTileCapture.Shade"/>), recorded at the normal intensity they were drawn from.
/// </summary>
public sealed class HdPackRecorder
{
    public const int TilesPerRow = 16, TilesPerPage = 256;
    public readonly int Scale;
    public readonly string SystemName;
    readonly Dictionary<(HdTileKey, uint), int> _index = new();
    readonly List<Entry> _tiles = new();
    int[] _map = new int[4096];

    sealed class Entry
    {
        public string Hex = "";
        public uint Palette;
        public readonly uint[] Px = new uint[64];
        public readonly bool[] Full = new bool[64];
    }

    public HdPackRecorder(string systemName, int scale)
    {
        ArgumentNullException.ThrowIfNull(systemName);
        if (scale is < 1 or > HdTileRenderer.MaxScale) throw new ArgumentOutOfRangeException(nameof(scale));
        SystemName = systemName; Scale = scale;
    }

    /// <summary>Distinct tiles recorded so far.</summary>
    public int Count => _tiles.Count;

    /// <summary>Adds a captured frame (emulation thread, after the frame).</summary>
    public void Feed(HdTileCapture c, ReadOnlySpan<uint> frame, int frameStride)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (!c.Valid) return;
        if (_map.Length < c.TileCount) _map = new int[c.TileCount * 2];
        Array.Fill(_map, -1, 0, c.TileCount);
        for (int y = 0; y < c.H; y++)
        {
            bool full = c.LineBright[y] >= 1f;
            for (int x = 0; x < c.W; x++)
            {
                int t = c.Tile[y * HdTileCapture.MaxW + x];
                if (t < 0) continue;
                int e = _map[t];
                if (e < 0) _map[t] = e = EntryOf(c, t);
                var en = _tiles[e];
                int ofs = c.Ofs[y * HdTileCapture.MaxW + x], k = (ofs >> 3 & 7) * 8 + (ofs & 7);
                int shade = c.UnshadeMap != null ? c.Shade[y * HdTileCapture.MaxW + x] : 0;
                bool normal = full && shade == 0;
                if (en.Full[k] || (!normal && en.Px[k] != 0)) continue;
                uint px = frame[y * frameStride + x] | 0xFF000000u;
                en.Px[k] = shade != 0 ? HdTileCapture.ShadePixel(px, c.UnshadeMap!, shade) : px;
                en.Full[k] = normal;
            }
        }
    }

    int EntryOf(HdTileCapture c, int t)
    {
        ref var r = ref c.Tiles[t];
        if (_index.TryGetValue((r.Key, r.Palette), out int e)) return e;
        return NewEntry(r.Key, r.Palette, Convert.ToHexString(c.Data, r.DataOfs, r.DataLen));
    }

    int NewEntry(HdTileKey key, uint palette, string hex)
    {
        int e = _tiles.Count;
        _tiles.Add(new Entry { Hex = hex, Palette = palette });
        _index[(key, palette)] = e;
        return e;
    }

    /// <summary>Adds a NES frame (the PPU's <see cref="HdFrameInfo"/>, emulation thread): per pixel the tile that shows there
    /// (the first sprite with an opaque pixel unless it is behind an opaque background pixel, else the background tile), keyed
    /// as a Mesen pack keys it (CHR ROM tile index or the CHR RAM tile's 16 bytes, and the 4 palette bytes).</summary>
    public void FeedNes(HdFrameInfo f, ReadOnlySpan<uint> frame)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (!f.Valid) return;
        if (_map.Length < f.TileCount) _map = new int[f.TileCount * 2];
        Array.Fill(_map, -1, 0, f.TileCount);
        for (int p = 0; p < HdFrameInfo.W * HdFrameInfo.H; p++)
        {
            int ti = NesTileAt(f, p, out int ofs);
            if (ti < 0) continue;
            int e = _map[ti];
            if (e < 0)
            {
                ref var t = ref f.Tiles[ti];
                _map[ti] = e = _index.TryGetValue((t.Key, t.Palette), out int k) ? k : NewEntry(t.Key, t.Palette, t.Key.ToString());
            }
            var en = _tiles[e];
            int cell = (ofs >> 3 & 7) * 8 + (ofs & 7);
            if (en.Full[cell]) continue;
            en.Px[cell] = frame[p] | 0xFF000000u;
            en.Full[cell] = true;
        }
    }

    /// <summary>The tile instance that shows at NES pixel <paramref name="p"/> (-1: the backdrop), and its column / row in CHR
    /// space: the first sprite with an opaque pixel there unless it is behind an opaque background pixel, else the background
    /// tile if its pixel is opaque.</summary>
    public static int NesTileAt(HdFrameInfo f, int p, out int ofs)
    {
        ArgumentNullException.ThrowIfNull(f);
        ofs = 0;
        int bg = f.BgTile[p];
        int bgPix = bg >= 0 && bg < f.TileCount ? f.Tiles[bg].PixelAt(f.BgOfs[p] & 7, f.BgOfs[p] >> 3 & 7) : 0;
        for (int n = 0; n < f.SprCount[p]; n++)
        {
            int s = f.SprTile[p * HdFrameInfo.MaxSprites + n], so = f.SprOfs[p * HdFrameInfo.MaxSprites + n];
            if (s < 0 || s >= f.TileCount || f.Tiles[s].PixelAt(so & 7, so >> 3 & 7) == 0) continue;
            if ((f.Tiles[s].Attr & 0x20) == 0 || bgPix == 0) { ofs = so; return s; }
            break;
        }
        if (bgPix == 0) return -1;
        ofs = f.BgOfs[p];
        return bg;
    }

    /// <summary>A folder under <paramref name="root"/> for a new recording of <paramref name="romName"/>: HdPacks/&lt;name&gt; when
    /// it holds no pack yet (so the recording is found for the game at once), else "&lt;name&gt; (recorded 2)" and on.</summary>
    public static string NewFolder(string root, string romName)
    {
        ArgumentNullException.ThrowIfNull(romName);
        string dir = Path.Combine(root, romName);
        for (int n = 2; File.Exists(Path.Combine(dir, "hires.txt")); n++)
            dir = Path.Combine(root, $"{romName} (recorded {n})");
        return dir;
    }

    /// <summary>Writes the pack into <paramref name="folder"/> (created; an existing hires.txt is replaced). Returns the number of tiles.</summary>
    public int Save(string folder)
    {
        Directory.CreateDirectory(folder);
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("# Recorded by BeamRacer: one <tile> per tile seen. Edit the PNG pages (each tile is ").Append(8 * Scale)
          .Append(" pixels square), or point a line at your own image.\n");
        sb.Append("<ver>").Append(HdPack.LatestVersion.ToString(inv)).Append('\n');
        sb.Append("<scale>").Append(Scale.ToString(inv)).Append('\n');
        if (SystemName != "nes") sb.Append("<system>").Append(SystemName).Append('\n'); // a NES pack stays a plain Mesen pack
        int pages = (_tiles.Count + TilesPerPage - 1) / TilesPerPage;
        int cell = 8 * Scale;
        for (int p = 0; p < pages; p++)
        {
            string name = $"tiles-{p}.png";
            sb.Append("<img>").Append(name).Append('\n');
            int count = Math.Min(TilesPerPage, _tiles.Count - p * TilesPerPage);
            int rows = (count + TilesPerRow - 1) / TilesPerRow;
            int w = TilesPerRow * cell, h = rows * cell;
            var px = new uint[w * h];
            for (int i = 0; i < count; i++)
            {
                var en = _tiles[p * TilesPerPage + i];
                int ox = i % TilesPerRow * cell, oy = i / TilesPerRow * cell;
                for (int y = 0; y < cell; y++)
                    for (int x = 0; x < cell; x++)
                        px[(oy + y) * w + ox + x] = en.Px[y / Scale * 8 + x / Scale];
            }
            using (var f = File.Create(Path.Combine(folder, name))) PngWriter.WriteRgba(f, px, w, h);
        }
        for (int i = 0; i < _tiles.Count; i++)
        {
            var en = _tiles[i];
            int p = i / TilesPerPage, j = i % TilesPerPage;
            sb.Append(inv, $"<tile>{p},{en.Hex},{en.Palette:X8},{j % TilesPerRow * cell},{j / TilesPerRow * cell},1,N\n");
        }
        SaveSync.WriteAtomic(Path.Combine(folder, "hires.txt"), Encoding.UTF8.GetBytes(sb.ToString()));
        return _tiles.Count;
    }
}
