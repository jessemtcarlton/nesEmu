using NesCore;
using NesCore.HdPacks;

namespace GbCore;

/// <summary>
/// HD packs (<see cref="HdTileCapture"/>): while <see cref="HdTiles"/> is set, every pixel the fetchers push carries its tile
/// source (VRAM address of the tile, column and row in it, flips) through the FIFOs and the LCD delay, and where it reaches the
/// LCD the layer that wins (as <see cref="Mix"/> decides) is recorded. A tile's key is its 16 bytes as in VRAM (the NES's CHR
/// layout: two bytes per row, low plane first). Its palette is what the mix colours it with: on the Color the 8 bytes of its
/// palette in palette RAM; on a Game Boy (and Game Boy games on the Color) the layer (0 BG / window, 1 OBP0, 2 OBP1) and the
/// palette register's value, plus on Color hardware the 8 bytes of the palette the register indexes. The DMG shades chosen
/// in the app are not part of it, so a pack fits every shade setting. Pixels drawn with layer switches on, blank (BG off on a
/// Game Boy) or by objects past the 10-per-line limit record nothing.
/// </summary>
public sealed partial class GbPpu
{
    /// <summary>Set to capture tiles for an HD pack (null = off; then the PPU only tests it per pushed tile and per pixel).</summary>
    [NonState] public HdTileCapture? HdTiles;
    [NonState] readonly int[] _hdBgFifo = new int[8], _hdObjFifo = new int[8], _hdLcdBg = new int[8], _hdLcdOb = new int[8];
    [NonState] int _hdFetchAddr;
    [NonState] bool _hdNeedBegin = true;
    [NonState] readonly byte[] _hdData = new byte[16];
    [NonState] readonly byte[] _hdPal = new byte[10];

    // a FIFO entry's source: bits 0-13 VRAM address of the tile (bank 1 at 0x2000), bit 14 object; bits 16-23 the pixel's
    // column, row (tile space) and flips as HdTileCapture.Ofs has them
    static int HdSource(int rowAddr, int col, bool hflip, bool vflip, bool obj) =>
        (rowAddr & 0x3FF0) | (obj ? 0x4000 : 0) | (col | (rowAddr >> 1 & 7) << 3 | (hflip ? 0x40 : 0) | (vflip ? 0x80 : 0)) << 16;

    void HdLineStart()
    {
        var hd = HdTiles!;
        if (_hdNeedBegin || _line == 0) { hd.BeginFrame(Width, Height); _hdNeedBegin = false; }
        hd.NextLine();
    }

    void HdFrameEnd(bool blank)
    {
        var hd = HdTiles!;
        if (blank || _hdNeedBegin) hd.Spoil();
        hd.EndFrame();
        _hdNeedBegin = true;
    }

    /// <summary>The background fetcher pushed a tile (its row address in <see cref="_hdFetchAddr"/>).</summary>
    void HdPushBg(byte attr)
    {
        bool hf = (attr & 0x20) != 0, vf = (attr & 0x40) != 0;
        for (int i = 0; i < 8; i++) _hdBgFifo[(_bgHead + i) & 7] = HdSource(_hdFetchAddr, hf ? 7 - i : i, hf, vf, false);
    }

    int HdObjSource(int rowAddr, int attr, int col) => HdSource(rowAddr, col, (attr & 0x20) != 0, (attr & 0x40) != 0, true);

    /// <summary>The pixel in LCD slot <paramref name="k"/> reached the screen with FIFO entries <paramref name="bg"/> / <paramref name="ob"/>.</summary>
    void HdPixel(byte bg, byte ob, int k, bool extra)
    {
        var hd = HdTiles!;
        if (_viewEdit) return;
        int bgColor = bg & 3, obColor = ob & 3;
        int lcdc = Past(_hLcdc, MixDelay);
        bool objOn = obColor != 0 && (lcdc & 2) != 0;
        bool obj;
        int n;
        if (_gb.CgbMode)
        {
            bool bgWins = (lcdc & 1) != 0 && bgColor != 0 && ((bg & 0x80) != 0 || (ob & 0x80) != 0);
            obj = objOn && !bgWins;
            int pal = (obj ? ob : bg) >> 2 & 7;
            (obj ? ObjPalette : BgPalette).AsSpan(pal * 8, 8).CopyTo(_hdPal);
            n = 8;
        }
        else
        {
            if ((lcdc & 1) == 0) bgColor = 0;
            obj = objOn && !((ob & 0x80) != 0 && bgColor != 0);
            if (!obj && (lcdc & 1) == 0) return; // blank: no tile
            int pal = ob >> 2 & 1;
            _hdPal[0] = (byte)(obj ? 1 + pal : 0);
            _hdPal[1] = (byte)PastPalette(obj ? pal != 0 ? _hObp1 : _hObp0 : _hBgp, PaletteDelay);
            n = 2;
            if (_gb.IsCgbHardware)
            {
                (obj ? ObjPalette : BgPalette).AsSpan(obj ? pal * 8 : 0, 8).CopyTo(_hdPal.AsSpan(2));
                n = 10;
            }
        }
        if (obj && extra) return;
        int src = obj ? _hdLcdOb[k] : _hdLcdBg[k];
        int addr = src & 0x3FF0;
        // the line cache knows a source by its tile, layer and palette (a DMG register can change between pixels)
        int key = (src & 0x7FFF) | (_gb.CgbMode ? ((obj ? ob : bg) >> 2 & 7) << 15 : _hdPal[0] << 15 | _hdPal[1] << 18);
        int t = hd.Find(key);
        if (t < 0)
        {
            Vram.AsSpan(addr, 16).CopyTo(_hdData);
            t = hd.Add(key, _hdData, _hdPal.AsSpan(0, n));
        }
        hd.Set(_lcdX[k], _line, t, src >> 16 & 0xFF);
    }
}
