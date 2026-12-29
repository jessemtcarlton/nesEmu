using NesCore;
using NesCore.HdPacks;

namespace SmsCore;

/// <summary>
/// HD packs (<see cref="HdTileCapture"/>) in mode 4 (Master System, Game Gear): while <see cref="HdTiles"/> is set the
/// background and the sprites note the tile source of every pixel they leave in the line, and the line's winners are recorded.
/// A tile's key is its 32 pattern bytes (4 bit planes per row) from VRAM; its palette is the 16 CRAM entries it uses (background
/// palette 0 or 1, sprites 1), 1 byte each on the Master System and 2 on the Game Gear. The Game Gear's capture is the 160x144
/// it shows. The TMS9918A modes, the blanked left column and lines with layer switches on record nothing.
/// </summary>
public sealed partial class SmsVdp
{
    /// <summary>Set to capture tiles for an HD pack (null = off; the renderer then tests it per line and per tile).</summary>
    [NonState] public HdTileCapture? HdTiles;
    [NonState] readonly int[] _hdSrc = new int[256];
    [NonState] readonly byte[] _hdOfs = new byte[256];
    [NonState] readonly byte[] _hdData = new byte[32];

    const int HdSpriteFlag = 1 << 16;

    static int HdSource(int patternAddr, bool palette1) => (patternAddr & 0x3FE0) | (palette1 ? 1 << 15 : 0);

    (int X, int Y) HdOrigin => Kind == Chip.GameGear ? (48, (ActiveLines - 144) / 2) : (0, 0);

    void HdLineStart(int line)
    {
        var hd = HdTiles!;
        if (line == 0)
        {
            if (Kind == Chip.GameGear) hd.BeginFrame(160, 144);
            else hd.BeginFrame(256, ActiveLines);
        }
        hd.NextLine();
        if (!Mode4) hd.Spoil();
        Array.Fill(_hdSrc, -1);
    }

    void HdLineEnd(int line)
    {
        if (_viewEdit) return;
        var hd = HdTiles!;
        var (ox, oy) = HdOrigin;
        int y = line - oy;
        if ((uint)y >= (uint)hd.H) return;
        bool gg = Kind == Chip.GameGear;
        for (int x = 0; x < 256; x++)
        {
            int src = _hdSrc[x];
            if (src < 0 || (uint)(x - ox) >= (uint)hd.W) continue;
            int t = hd.Find(src);
            if (t < 0)
            {
                int addr = src & 0x3FE0, pal = (src >> 15 & 1) * 16;
                for (int i = 0; i < 32; i++) _hdData[i] = Vram[(addr + i) & 0x3FFF];
                t = hd.Add(src, _hdData, gg ? Cram.AsSpan(pal * 2, 32) : Cram.AsSpan(pal, 16));
            }
            hd.Set(x - ox, y, t, _hdOfs[x]);
        }
    }
}
