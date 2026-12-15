using NesCore.HdPacks;

namespace NesCore;

/// <summary>
/// HD pack support: per-pixel source recording (<see cref="HdFrameInfo"/>). Only active while <see cref="HdCapture"/> is set;
/// otherwise the cost is one null check per pixel, per background shifter reload and per sprite-fetch line.
///  * Background: every shifter reload (8 dots) creates a tile instance (CHR ROM tile index via the mapper's current banking,
///    or the 16 CHR bytes; palette bytes at that moment). Two instances are in flight like the two halves of the 16-bit
///    pattern shifters; a pixel's tile and column follow from fine X and the dot within the 8-dot group.
///  * Sprites: each fetched slot creates an instance; when the line has been drawn (dot 257 of the next line, before the
///    slots are refetched) every slot is stamped on the pixels its 8 columns cover, in priority order.
/// </summary>
public sealed partial class Ppu
{
    /// <summary>Set to record per-pixel tile/sprite sources for an HD pack (null = off, zero cost).</summary>
    [NonState] public HdFrameInfo? HdCapture;
    [NonState] int _hdBgA = -1, _hdBgB = -1;
    [NonState] readonly int[] _hdSlot = [-1, -1, -1, -1, -1, -1, -1, -1];
    [NonState] readonly byte[] _hdSlotX = new byte[8];
    [NonState] readonly int[] _hdEx = new int[56];
    [NonState] readonly byte[] _hdExX = new byte[56];
    [NonState] int _hdExCount;

    /// <summary>The 512-entry colour table in use (emphasis &lt;&lt; 6 | palette value), for the HD compositor's original pixels.</summary>
    public uint[] ColorTable512 => _colors;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void HdFrameStart()
    {
        var c = HdCapture!;
        c.TileCount = 0;
        _hdBgA = _hdBgB = -1;
        Array.Fill(_hdSlot, -1);
        _hdExCount = 0;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void HdFrameEnd()
    {
        var c = HdCapture!;
        for (int i = 0; i < c.WatchAddresses.Length; i++)
        {
            int a = c.WatchAddresses[i];
            c.Watched[i] = a >= 0x10000 ? PeekVram((ushort)(a & 0x3FFF)) : _nes.Peek((ushort)a);
        }
        c.Frame = FrameCount;
        c.ScrollX = FrameScrollX; c.ScrollY = FrameScrollY;
        c.Valid = true;
    }

    HdTileInst HdMakeTile(int chrAddr, bool sprite)
    {
        var m = _nes.Mapper;
        int b = chrAddr & 0x1FF0;
        ulong lo = 0, hi = 0;
        for (int i = 0; i < 8; i++)
        {
            lo = lo << 8 | m.ChrPeek((ushort)(b + i));
            hi = hi << 8 | m.ChrPeek((ushort)(b + 8 + i));
        }
        int off = m.PpuToChrOffset((ushort)b);
        return new HdTileInst
        {
            Key = off >= 0 ? HdTileKey.Index(off >> 4) : new HdTileKey(lo, hi, true),
            Lo = lo, Hi = hi, Sprite = sprite, Row = (byte)(chrAddr & 7), Resolved = -2,
        };
    }

    /// <summary>A background tile was loaded into the shifters (_tileAddr / _atBits hold it).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void HdBgReload()
    {
        var t = HdMakeTile(_tileAddr, false);
        int p = (_atBits & 3) * 4;
        t.Palette = (uint)(PaletteRam[0] & 0x3F) << 24 | (uint)(PaletteRam[p + 1] & 0x3F) << 16 | (uint)(PaletteRam[p + 2] & 0x3F) << 8 | (uint)(PaletteRam[p + 3] & 0x3F);
        _hdBgA = _hdBgB;
        _hdBgB = HdCapture!.AddTile(t);
    }

    /// <summary>Sprite slot fetched (after its high plane; in range of the line).</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void HdSpriteFetched(int slot, int chrAddr, int attr, int x, int y)
    {
        var t = HdMakeTile(chrAddr, true);
        int p = 0x10 + (attr & 3) * 4;
        t.Palette = 0xFF000000u | (uint)(PaletteRam[p + 1] & 0x3F) << 16 | (uint)(PaletteRam[p + 2] & 0x3F) << 8 | (uint)(PaletteRam[p + 3] & 0x3F);
        t.Attr = (byte)attr;
        t.X = (short)x;
        int row = chrAddr & 7, line = (attr & 0x80) != 0 ? 7 - row : row; // screen line inside the 8x8 tile
        t.Y = (short)(y - line);
        _hdSlot[slot] = HdCapture!.AddTile(t);
        _hdSlotX[slot] = (byte)x;
    }

    /// <summary>Line <paramref name="sl"/> has been drawn: stamp its sprites (8 slots, then the limit-removal extras) on its pixels.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void HdStampSprites(int sl)
    {
        var c = HdCapture!;
        int mask = Mask;
        if ((mask & 0x10) == 0) return;
        int minX = (mask & 4) != 0 ? 0 : 8;
        for (int s = 0; s < 8 + _hdExCount; s++)
        {
            int ti = s < 8 ? _hdSlot[s] : _hdEx[s - 8];
            if (ti < 0 || ti >= c.TileCount) continue;
            int x0 = s < 8 ? _hdSlotX[s] : _hdExX[s - 8];
            bool hflip = (c.Tiles[ti].Attr & 0x40) != 0;
            int row = c.Tiles[ti].Row;
            for (int d = 0; d < 8; d++)
            {
                int x = x0 + d;
                if (x > 255) break;
                if (x < minX) continue;
                int px = sl * Width + x;
                int n = c.SprCount[px];
                if (n >= HdFrameInfo.MaxSprites) continue;
                c.SprTile[px * HdFrameInfo.MaxSprites + n] = ti;
                c.SprOfs[px * HdFrameInfo.MaxSprites + n] = (byte)((hflip ? 7 - d : d) | row << 3);
                c.SprCount[px] = (byte)(n + 1);
            }
        }
        for (int s = 0; s < 8; s++) _hdSlot[s] = -1;
        _hdExCount = 0;
    }

    /// <summary>Extra (beyond 8) sprite <paramref name="n"/> found by the sprite-limit removal for the next line.</summary>
    void HdExtraSprite(int n, int chrAddr, int attr, int x, int y)
    {
        HdSpriteFetched(0, chrAddr, attr, x, y); // reuse the instance builder through slot 0's scratch
        _hdEx[n] = _hdSlot[0]; _hdExX[n] = (byte)x;
        _hdSlot[0] = -1;
        _hdExCount = n + 1;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void HdRecordPixel(int sl, int x)
    {
        var c = HdCapture!;
        int px = sl * Width + x;
        c.SprCount[px] = 0;
        if (x == 0) { c.LineEmph[sl] = _emph; c.LineGrey[sl] = _greyMask; c.LineBackdrop[sl] = (byte)(PaletteRam[0] & 0x3F); }
        int mask = Mask;
        if ((!_rend1 && (V & 0x3F00) == 0x3F00) || (mask & 8) == 0 || (x < 8 && (mask & 2) == 0)) { c.BgTile[px] = -1; return; }
        int col = FineX + (x & 7);
        int ti = col < 8 ? _hdBgA : _hdBgB;
        col &= 7;
        if (ti < 0 || ti >= c.TileCount) { c.BgTile[px] = -1; return; }
        ref var t = ref c.Tiles[ti];
        c.BgTile[px] = ti;
        c.BgOfs[px] = (byte)(col | t.Row << 3);
        t.X = (short)(x - col); t.Y = (short)(sl - t.Row);
    }
}
