using System.Runtime.InteropServices;
using NesCore;
using NesCore.HdPacks;

namespace MdCore;

/// <summary>
/// HD packs (<see cref="HdTileCapture"/>): while <see cref="HdTiles"/> is set, planes A and B (and the window) and the sprites
/// note the tile source of every pixel they draw into the line, and the line's winner is recorded. A tile's key is its 32
/// pattern bytes from VRAM (8 rows of 4 bytes, a nibble per pixel, Sega's pattern layout); its palette is the 16 CRAM words of
/// the tile's palette line (2 bytes each, low byte first). A pixel drawn at shadow or highlight intensity (the planes shadowed,
/// or a shadow / highlight operator sprite over them) keeps its tile and its intensity (<see cref="HdTileCapture.Shade"/>), which
/// the compositor applies to the replacement with the VDP's own levels. In double-resolution interlace an 8x16 tile is two 8x8
/// tiles, its top and bottom halves (32 bytes each), and each field fills its own rows (<see cref="HdTileCapture.BeginField"/>).
/// Left out: the backdrop, the masked left column, pixels the 32X's picture covers, and lines with layer switches on. Frames
/// that change width are not composed.
/// </summary>
public sealed partial class MdVdp
{
    /// <summary>Set to capture tiles for an HD pack (null = off; the renderer then tests it per line and per tile row).</summary>
    [NonState] public HdTileCapture? HdTiles;
    // per layer and dot: the source (pattern address | palette line << 16, -1 none) and the column / row / flips
    [NonState] readonly int[] _hdSrcA = new int[336], _hdSrcB = new int[336], _hdSrcS = new int[336], _hdSrc = new int[336];
    [NonState] readonly byte[] _hdOfsA = new byte[336], _hdOfsB = new byte[336], _hdOfsS = new byte[336], _hdOfs = new byte[336];
    /// <summary>Per dot: the winner's intensity (<see cref="HdTileCapture.Shade"/>).</summary>
    [NonState] readonly byte[] _hdShade = new byte[336];
    [NonState] readonly byte[] _hdData = new byte[32];
    /// <summary>The VDP's own pixels of the line (a 32X game: where the 32X's picture covers them, nothing is recorded).</summary>
    [NonState] readonly uint[] _hdOwn = new uint[320];
    [NonState] int _hdLine = -1;

    /// <summary>The VDP's channel levels (<see cref="Level"/>): normal 2n, shadow n, highlight 7 + n, for the compositor.</summary>
    internal static void HdShadeLevels(HdTileCapture hd)
    {
        Span<byte> normal = stackalloc byte[8], shadow = stackalloc byte[8], highlight = stackalloc byte[8];
        for (int n = 0; n < 8; n++) { normal[n] = (byte)Level(n * 2); shadow[n] = (byte)Level(n); highlight[n] = (byte)Level(7 + n); }
        hd.SetShadeLevels(normal, shadow, highlight);
    }

    /// <summary>The source of the 8x8 tile holding row <paramref name="rowIn"/> (tile space) of the tile at
    /// <paramref name="patternAddr"/>: in double-resolution interlace the half of the 8x16 tile the row is in.</summary>
    static int HdSource(int patternAddr, int rowIn, int pal) => ((patternAddr + (rowIn & 8) * 4) & 0xFFE0) | (pal >> 4) << 16;

    /// <summary>Line <paramref name="y"/> starts (before anything is drawn).</summary>
    void HdLineStart(int y, int width)
    {
        var hd = HdTiles!;
        if (y == 0)
        {
            if (Interlace == 3) hd.BeginField(width, OutputLines, OddField ? 1 : 0);
            else hd.BeginFrame(width, PictureLines);
        }
        hd.NextLine();
        if (width != hd.W) hd.Spoil();
        _hdLine = -1;
        Array.Fill(_hdSrcA, -1, 0, width);
        Array.Fill(_hdSrcB, -1, 0, width);
        Array.Fill(_hdSrcS, -1, 0, width);
        Array.Fill(_hdSrc, -1, 0, width);
    }

    /// <summary>A plane's tile pixel went into <paramref name="line"/> at dot <paramref name="dx"/>.</summary>
    void HdPlanePixel(byte[] line, int dx, int src, int ofs)
    {
        if (ReferenceEquals(line, _lineA)) { _hdSrcA[dx] = src; _hdOfsA[dx] = (byte)ofs; }
        else { _hdSrcB[dx] = src; _hdOfsB[dx] = (byte)ofs; }
    }

    /// <summary>Dot <paramref name="x"/>'s winner (<paramref name="from"/>: 0 sprite, 1 plane A or the window, 2 plane B, 3 the
    /// backdrop; <paramref name="planeFrom"/>: the planes' winner). With shadow / highlight on, the intensity as the mix draws it: a
    /// shadow / highlight operator sprite shows the plane below it shadowed or highlighted, other pixels are shadowed unless a
    /// plane has its priority bit there (a high-priority sprite and colour 14 are drawn at normal intensity).</summary>
    void HdWinner(int x, int from, int planeFrom, bool sh, int s, int a, int b)
    {
        byte shade = HdTileCapture.Normal;
        if (sh)
        {
            bool planeBank = ((a | b) & 0x40) != 0;
            int sc = s & 0x3F;
            if (from == 0 && sc >= 0x3E)
            {
                from = planeFrom;
                shade = sc == 0x3F ? HdTileCapture.Shadow : planeBank ? HdTileCapture.Highlight : HdTileCapture.Normal;
            }
            else if (!planeBank && (from != 0 || ((s & 0x40) == 0 && (sc & 0x0F) != 0x0E))) shade = HdTileCapture.Shadow;
        }
        _hdSrc[x] = from switch { 0 => _hdSrcS[x], 1 => _hdSrcA[x], 2 => _hdSrcB[x], _ => -1 };
        _hdOfs[x] = from switch { 0 => _hdOfsS[x], 1 => _hdOfsA[x], 2 => _hdOfsB[x], _ => 0 };
        _hdShade[x] = shade;
    }

    /// <summary>The line's pixels are mixed: records each pixel's winning tile.</summary>
    void HdLineEnd(int y, int width, Span<uint> dst)
    {
        if (_viewEdit) return;
        var hd = HdTiles!;
        int row = RowOf(y);
        if ((uint)row >= (uint)hd.H) return;
        for (int x = 0; x < width; x++)
        {
            int src = _hdSrc[x];
            if (src < 0) continue;
            int t = hd.Find(src);
            if (t < 0)
            {
                int addr = src & 0xFFE0, pal = (src >> 16 & 3) * 16;
                for (int i = 0; i < 32; i++) _hdData[i] = Vram[(addr + i) & 0xFFFF];
                t = hd.Add(src, _hdData, MemoryMarshal.AsBytes(Cram.AsSpan(pal, 16)));
            }
            hd.Set(x, row, t, _hdOfs[x], _hdShade[x]);
        }
        if (Backdrop != null)
        {
            dst[..width].CopyTo(_hdOwn);
            _hdLine = y;
        }
    }

    /// <summary>After the 32X has drawn over line <paramref name="y"/> (<paramref name="row"/> of the screen): the pixels it
    /// changed show no tile of the VDP's.</summary>
    internal void HdAfterMars(int y, ReadOnlySpan<uint> row)
    {
        var hd = HdTiles;
        if (hd == null || _hdLine != y) return;
        int width = Math.Min(hd.W, row.Length), r = RowOf(y);
        for (int x = 0; x < width; x++)
            if (row[x] != _hdOwn[x]) hd.Clear(x, r);
    }
}
