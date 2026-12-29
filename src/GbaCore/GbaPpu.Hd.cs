using NesCore;
using NesCore.HdPacks;

namespace GbaCore;

/// <summary>
/// HD packs (<see cref="HdTileCapture"/>) in the tile modes: while <see cref="HdTiles"/> is set, the text and rotation/scaling
/// backgrounds and the sprites note the tile source of every pixel they draw (a mosaic pixel the tile pixel it repeats), and
/// the composition records the layer that won each pixel. A tile's key is its bytes in VRAM: 32 (16 colours) or 64 (256
/// colours) from the tile's first byte; its palette is the 16 colours of its palette bank or the 256 colours of the background
/// or sprite palette (2 bytes each). Pixels changed by blending, brightness or green swap, the bitmap modes, the backdrop and
/// lines with layer switches on record nothing. A rotated sprite or background pixel records the tile pixel it samples.
/// </summary>
public sealed partial class GbaPpu
{
    /// <summary>Set to capture tiles for an HD pack (null = off; the renderer then tests it per line and per drawn pixel).</summary>
    [NonState] public HdTileCapture? HdTiles;
    [NonState] readonly int[][] _hdBgSrc = [new int[240], new int[240], new int[240], new int[240]];
    [NonState] readonly byte[][] _hdBgOfs = [new byte[240], new byte[240], new byte[240], new byte[240]];
    [NonState] readonly int[] _hdObjSrc = new int[240];
    [NonState] readonly byte[] _hdObjOfs = new byte[240];
    [NonState] readonly byte[] _hdData = new byte[64];

    // a source: bits 0-16 the tile's VRAM address (sprites at 10000h), bit 17 256 colours, bits 18-21 the palette bank, bit 22 sprite
    const int HdObjFlag = 1 << 22;

    static int HdSource(int addr, bool c256, int bank) => (addr & 0x1FFFF) | (c256 ? 1 << 17 : 0) | (bank & 15) << 18;

    void HdLineStart(int line)
    {
        var hd = HdTiles!;
        if (line == 0) hd.BeginFrame(240, 160);
        hd.NextLine();
        if (BitmapMode) hd.Spoil();
    }

    /// <summary>Background <paramref name="bg"/> drew pixel <paramref name="x"/> from tile column / row <paramref name="col"/>,
    /// <paramref name="row"/> (tile space) with the flips of map entry <paramref name="entry"/>.</summary>
    void HdNote(int bg, int x, int src, int col, int row, int entry)
    {
        _hdBgSrc[bg][x] = src;
        _hdBgOfs[bg][x] = (byte)((col & 7) | (row & 7) << 3 | ((entry & 0x400) != 0 ? 0x40 : 0) | ((entry & 0x800) != 0 ? 0x80 : 0));
    }

    /// <summary>Layer <paramref name="layer"/> (0-3 BG, 4 OBJ, 5 backdrop) won pixel <paramref name="x"/>; <paramref name="changed"/>:
    /// a colour effect changed it.</summary>
    void HdPixel(int x, int layer, bool changed)
    {
        if (changed || layer > 4 || _viewEdit) return;
        var hd = HdTiles!;
        int src = layer == 4 ? _hdObjSrc[x] : _hdBgSrc[layer][x];
        int ofs = layer == 4 ? _hdObjOfs[x] : _hdBgOfs[layer][x];
        int t = hd.Find(src);
        if (t < 0)
        {
            bool c256 = (src >> 17 & 1) != 0, obj = (src & HdObjFlag) != 0;
            int addr = src & 0x1FFFF, n = c256 ? 64 : 32;
            for (int i = 0; i < n; i++) _hdData[i] = addr + i < Vram.Length ? Vram[addr + i] : (byte)0;
            int first = (obj ? 256 : 0) + (c256 ? 0 : (src >> 18 & 15) * 16);
            t = hd.Add(src, _hdData.AsSpan(0, n), Palette.AsSpan(first * 2, (c256 ? 256 : 16) * 2));
        }
        hd.Set(x, VCount, t, ofs);
    }
}
