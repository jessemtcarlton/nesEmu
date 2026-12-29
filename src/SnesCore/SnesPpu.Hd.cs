using NesCore;
using NesCore.HdPacks;

namespace SnesCore;

/// <summary>
/// HD packs (<see cref="HdTileCapture"/>): while <see cref="HdTiles"/> is set, each layer notes the tile source of every pixel
/// it draws (a source number: tile address, colour depth, first colour, or a mode 7 tile), and the mix records the source of
/// the layer that won the main screen. A pixel changed by colour math, forced black or the backdrop records nothing (the
/// console's own colour is shown there). Hi-res and interlaced frames are not captured (the picture is not 256 wide, one row
/// per line). A tile's key is its bytes in VRAM order: 16 (2 bpp), 32 (4 bpp) or 64 (8 bpp) bytes from the tile's first word,
/// low byte first; a mode 7 tile's 64 pixel bytes. Its palette is the CGRAM bytes of the colours it can use (2 bpp: 4 colours,
/// 4 bpp: 16, 8 bpp and mode 7: 256, EXTBG: 128), or for direct colour a marker byte and the tile's palette bits.
/// </summary>
public sealed partial class SnesPpu
{
    /// <summary>Set to capture tiles for an HD pack (null = off; then the renderer only tests it per line and per drawn pixel).</summary>
    [NonState] public HdTileCapture? HdTiles;
    [NonState] readonly int[][] _hdBgSrc = [new int[512], new int[512], new int[512], new int[512]];
    [NonState] readonly byte[][] _hdBgOfs = [new byte[512], new byte[512], new byte[512], new byte[512]];
    [NonState] readonly int[] _hdObjSrc = new int[256];
    [NonState] readonly byte[] _hdObjOfs = new byte[256];
    [NonState] readonly byte[] _hdData = new byte[64];
    [NonState] readonly byte[] _hdPal = new byte[2];

    const int HdMode7Flag = 1 << 26, HdDirectFlag = 1 << 25;

    /// <summary>Source number of a 2 / 4 / 8 bpp tile starting at VRAM word <paramref name="word"/>, colours from <paramref name="first"/>
    /// (direct colour: the tile's palette bits).</summary>
    static int HdBgSource(int word, int bpp, int first, bool direct) =>
        (word & 0x7FFF) | (bpp >> 2) << 15 | (first & 0xFF) << 17 | (direct ? HdDirectFlag : 0);

    static int HdMode7Source(int tile, bool extBg, bool direct) => HdMode7Flag | (tile & 0xFF) | (extBg ? 0x100 : 0) | (direct ? HdDirectFlag : 0);

    void HdLineStart(HdTileCapture hd, int row, bool hires, int bright)
    {
        if (hires || Interlace) hd.Spoil();
        hd.NextLine();
        if (row < HdTileCapture.MaxH) hd.LineBright[row] = (bright + 1) / 16f;
    }

    /// <summary>The main screen's pixel <paramref name="x"/> of output row <paramref name="row"/> came from <paramref name="layer"/>
    /// (0-3 BG, 4 OBJ, 5 backdrop); <paramref name="changed"/>: colour math or forced black changed it.</summary>
    void HdPixel(HdTileCapture hd, int x, int row, int layer, int bgx, bool changed)
    {
        if (changed || layer > 4) return;
        int src = layer == 4 ? _hdObjSrc[x] : _hdBgSrc[layer][bgx];
        int ofs = layer == 4 ? _hdObjOfs[x] : _hdBgOfs[layer][bgx];
        int t = hd.Find(src);
        if (t < 0) t = HdAddTile(hd, src);
        hd.Set(x, row, t, ofs);
    }

    int HdAddTile(HdTileCapture hd, int src)
    {
        bool direct = (src & HdDirectFlag) != 0;
        if ((src & HdMode7Flag) != 0)
        {
            int tile = src & 0xFF;
            for (int i = 0; i < 64; i++) _hdData[i] = Vram[(tile * 64 + i) * 2 + 1];
            if (direct) { _hdPal[0] = 0xD7; return hd.Add(src, _hdData, _hdPal.AsSpan(0, 1)); }
            return hd.Add(src, _hdData, Cgram.AsSpan(0, (src & 0x100) != 0 ? 256 : 512));
        }
        int word = src & 0x7FFF, bpp = 2 << (src >> 15 & 3), first = src >> 17 & 0xFF;
        int n = bpp * 8;
        for (int i = 0; i < n; i += 2)
        {
            int a = ((word + i / 2) & 0x7FFF) * 2;
            _hdData[i] = Vram[a]; _hdData[i + 1] = Vram[a + 1];
        }
        var data = _hdData.AsSpan(0, n);
        if (direct) { _hdPal[0] = 0xD8; _hdPal[1] = (byte)first; return hd.Add(src, data, _hdPal); }
        int colours = 1 << bpp;
        return hd.Add(src, data, Cgram.AsSpan(first * 2, Math.Min(colours * 2, Cgram.Length - first * 2)));
    }
}
