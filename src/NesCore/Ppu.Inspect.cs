using NesCore.Inspect;

namespace NesCore;

/// <summary>
/// What the debug viewers draw from the PPU (<see cref="NesCore.Inspect"/>): sprites, pattern tables, the background map and
/// palette RAM. Reads only, through <see cref="PeekVram"/> and the register copies: no $2002 latch, $2007 buffer, scroll or mapper
/// counter moves. The pixel rules are the ones the picture uses (the mirrored palette entries of the picture's palettes), so a
/// viewer shows what the screen shows.
/// </summary>
public sealed partial class Ppu
{
    // the background viewer's scratch, kept between refreshes (a refresh allocates nothing)
    [NonState] readonly byte[] _bgChr = new byte[0x1000];
    [NonState] readonly byte[][] _bgNt = { new byte[0x400], new byte[0x400], new byte[0x400], new byte[0x400] };
    [NonState] readonly uint[] _bgPal = new uint[16];

    /// <summary>Palette RAM entry <paramref name="index"/> (0-31, as stored) as 0xAARRGGBB.</summary>
    internal uint StoredColor(int index) => Colorize(PaletteRam[index] & 0x3F) | 0xFF000000u;

    /// <summary>The colour the picture uses for colour <paramref name="index"/> of background or sprite palette
    /// <paramref name="palette"/> (0-3 background, 4-7 sprite): the mirrored entries read the background's, as the PPU does.</summary>
    internal uint RenderColor(int palette, int index) =>
        Colorize(PaletteRam[PaletteIndex((ushort)(0x3F00 + palette * 4 + index))] & 0x3F) | 0xFF000000u;

    /// <summary>Renders pattern table <paramref name="table"/> (0 = $0000, 1 = $1000) with palette <paramref name="palette"/>:
    /// 16 x 16 tiles, 128 x 128 pixels.</summary>
    internal void RenderPatternTable(int table, int palette, Span<uint> dest)
    {
        int baseAddr = table * 0x1000;
        for (int t = 0; t < 256; t++)
        {
            int tx = (t & 15) * 8, ty = (t >> 4) * 8;
            for (int r = 0; r < 8; r++)
            {
                int lo = PeekVram((ushort)(baseAddr + t * 16 + r)), hi = PeekVram((ushort)(baseAddr + t * 16 + r + 8));
                int o = (ty + r) * 128 + tx;
                for (int c = 0; c < 8; c++)
                {
                    int bit = 7 - c;
                    dest[o + c] = RenderColor(palette, ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1));
                }
            }
        }
    }

    /// <summary>The OAM entry <paramref name="i"/> as the picture draws it: its top line is the stored Y plus one.</summary>
    internal void SpriteEntry(int i, out SpriteInfo info)
    {
        int o = i * 4, attr = Oam[o + 2];
        bool tall = (Ctrl & 0x20) != 0;
        info = new SpriteInfo
        {
            X = Oam[o + 3],
            Y = Oam[o] + 1,
            RawX = Oam[o + 3],
            RawY = Oam[o],
            Width = 8,
            Height = tall ? 16 : 8,
            Tile = Oam[o + 1],
            Palette = 4 + (attr & 3),
            Bank = tall ? Oam[o + 1] & 1 : (Ctrl >> 3) & 1,
            BehindBackground = (attr & 0x20) != 0,
            FlipX = (attr & 0x40) != 0,
            FlipY = (attr & 0x80) != 0,
        };
    }

    /// <summary>Renders OAM entry <paramref name="i"/> (8 x 8 or 8 x 16; transparent pixels 0).</summary>
    internal void RenderSpriteEntry(int i, Span<uint> dest)
    {
        SpriteEntry(i, out var s);
        int t = Oam[i * 4 + 1], h = s.Height;
        int spBase = (Ctrl & 8) != 0 ? 0x1000 : 0;
        int rows = Math.Min(h, dest.Length / 8); // a span smaller than the sprite gets the rows that fit
        for (int row = 0; row < rows; row++)
        {
            int sr = s.FlipY ? h - 1 - row : row;
            int addr = h == 16 ? ((t & 1) * 0x1000) + ((t & 0xFE) + (sr >> 3)) * 16 + (sr & 7) : spBase + t * 16 + sr;
            int lo = PeekVram((ushort)(addr & 0x1FFF)), hi = PeekVram((ushort)((addr + 8) & 0x1FFF));
            for (int c = 0; c < 8; c++)
            {
                int bit = s.FlipX ? c : 7 - c;
                int v = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);
                dest[row * 8 + c] = v == 0 ? 0 : RenderColor(s.Palette, v);
            }
        }
    }

    /// <summary>Renders the whole background: the four nametables (512 x 480 pixels, in the order 0 1 / 2 3) with the background
    /// pattern table of PPUCTRL and the attribute table.</summary>
    internal void RenderBackground(Span<uint> px)
    {
        int bgBase = (Ctrl & 0x10) != 0 ? 0x1000 : 0;
        var chr = _bgChr;
        for (int a = 0; a < 0x1000; a++) chr[a] = PeekVram((ushort)(bgBase + a));
        var nt = _bgNt;
        for (int n = 0; n < 4; n++)
            for (int a = 0; a < 0x400; a++) nt[n][a] = PeekVram((ushort)(0x2000 + n * 0x400 + a));
        var bgPal = _bgPal;
        for (int i = 0; i < 16; i++) bgPal[i] = RenderColor(i >> 2, i & 3);
        for (int n = 0; n < 4; n++)
        {
            int ox = (n & 1) * 256, oy = (n >> 1) * 240;
            var map = nt[n];
            for (int ty = 0; ty < 30; ty++)
                for (int tx = 0; tx < 32; tx++)
                {
                    int tile = map[ty * 32 + tx];
                    int attr = map[0x3C0 + (ty >> 2) * 8 + (tx >> 2)];
                    int pbase = ((attr >> (((ty & 2) << 1) | (tx & 2))) & 3) * 4;
                    int cb = tile * 16;
                    for (int r = 0; r < 8; r++)
                    {
                        int lo = chr[cb + r], hi = chr[cb + r + 8];
                        int o = (oy + ty * 8 + r) * 512 + ox + tx * 8;
                        for (int c = 0; c < 8; c++)
                        {
                            int bit = 7 - c;
                            int v = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);
                            px[o + c] = bgPal[v == 0 ? 0 : pbase + v];
                        }
                    }
                }
        }
    }
}
