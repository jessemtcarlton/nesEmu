using NesCore;
using NesCore.GameAndWatch;

namespace GwCore;

// The picture: the unit's artwork when the user's .mgw package and this project's map for the game were found (Artwork,
// NesCore.GameAndWatch.GwArtwork), else a generic grid of the chip's LCD outputs. No public document places a game's segments,
// so the grid gives every (common, segment output) pair a cell: rows are the commons of the first segment group, then of the second
// (SM510: a1-a16 then b1-b16, with bs in the last column; SM-5A: W1-W4 on H1, then W1'-W4' on H2), columns the segment
// outputs. Each common has its own shape (H1 a bar, H2 an upright bar, H3 a dot, H4 a square) so a segment's common can be
// told at a glance. A segment's darkness is the share of the frame it was on (the LCD averages its drive).
public sealed partial class Gw
{
    const int Cell = 16, Margin = 8, Columns = 17, Rows = 8, GroupGap = 8;
    /// <summary>How many times a frame the LCD outputs are sampled.</summary>
    const int LcdSamples = 8;
    const int SegmentCount = 132;

    /// <summary>Width of the segment grid (the picture without artwork; with it, <see cref="PictureWidth"/>).</summary>
    public const int FrameWidth = (2 * Margin) + (Columns * Cell);
    /// <summary>Height of the segment grid (the picture without artwork; with it, <see cref="PictureHeight"/>).</summary>
    public const int FrameHeight = (2 * Margin) + (Rows * Cell) + GroupGap;

    const uint Background = 0xFFC3CCB4;   // the light grey-green of an unlit LCD
    const uint Ghost = 0xFFB6C0A6;        // an off segment, faintly
    const uint Ink = 0xFF2B2F29;          // an on segment

    [NonState] readonly uint[] _grid = new uint[FrameWidth * FrameHeight];
    [NonState] uint[] _picture = [];
    [NonState] uint[] _hd = [];
    [NonState] GwArtwork? _artwork;
    /// <summary>The segment levels and buttons the artwork picture was last drawn for (a frame that changes neither is not drawn again).</summary>
    [NonState] readonly byte[] _drawnLevels = new byte[SegmentCount];
    [NonState] uint _drawnButtons;
    [NonState] bool _drawn;

    /// <summary>The picture of the last frame (0xAARRGGBB, <see cref="PictureWidth"/> x <see cref="PictureHeight"/>).</summary>
    public uint[] FrameBuffer => _artwork != null ? _picture : _grid;

    /// <summary>The unit's artwork the picture shows, or null (the segment grid). Set by <see cref="Load"/>.</summary>
    public GwArtwork? Artwork => _artwork;

    /// <summary>Width of the picture: the artwork's console picture, else the grid's.</summary>
    public int PictureWidth => _artwork?.Width ?? FrameWidth;
    /// <summary>Height of the picture: the artwork's console picture, else the grid's.</summary>
    public int PictureHeight => _artwork?.Height ?? FrameHeight;

    /// <summary>With artwork wider than <see cref="NarrowArtwork"/>: the same frame at <see cref="GwArtwork.HdWidth"/> x
    /// (<see cref="PictureHeight"/> * <see cref="GwArtwork.HdScale"/>), for the renderers' HD picture over the squeezed front
    /// (FrontFrame.SqueezeWide's layout); null without artwork or for a narrower one (the apps show that picture as it is and
    /// never read an HD picture, so it is not composed).</summary>
    public uint[]? ArtworkHd => _artwork != null && _hd.Length > 0 ? _hd : null;

    /// <summary>The widest artwork picture shown as it is, without an HD picture (the front buffer's 256 pixels).</summary>
    public const int NarrowArtwork = 256;

    /// <summary>Uses <paramref name="artwork"/> (null = the grid) for the picture from now on; the picture is drawn again.</summary>
    void UseArtwork(GwArtwork? artwork)
    {
        _artwork = artwork;
        _picture = artwork == null ? [] : new uint[artwork.Width * artwork.Height];
        _hd = artwork == null || artwork.Width <= NarrowArtwork ? [] : new uint[GwArtwork.HdWidth * artwork.HdHeight];
        _drawn = false;
    }

    /// <summary>How many of this frame's samples saw each segment on (SM510 index common * 33 + column; SM-5A (common * 4 +
    /// line) * 9 + column).</summary>
    [NonState] readonly byte[] _segmentLevel = new byte[SegmentCount];
    [NonState] readonly bool[] _segmentNow = new bool[SegmentCount];

    /// <summary>The share of the last frame each LCD segment was on, 0..<see cref="LcdSamplesPerFrame"/>, in the order of
    /// <see cref="SegmentName"/>'s index (SM510: 132, SM-5A: 72 entries are used).</summary>
    public ReadOnlySpan<byte> SegmentLevels => _segmentLevel.AsSpan(0, Cpu.Chip == GwChip.Sm510 ? 132 : 72);

    /// <summary>Samples per frame behind <see cref="SegmentLevels"/>.</summary>
    public const int LcdSamplesPerFrame = LcdSamples;

    /// <summary>The name of segment <paramref name="index"/> of <see cref="SegmentLevels"/> ("H2 a5", "H1 bs", "H2 O3.7").</summary>
    public string SegmentName(int index)
    {
        if (Cpu.Chip == GwChip.Sm510)
        {
            int h = index / 33, c = index % 33;
            return c == 32 ? $"H{h + 1} bs" : $"H{h + 1} {(c < 16 ? 'a' : 'b')}{(c % 16) + 1}";
        }
        int row = index / 9;
        return $"H{(row / 4) + 1} O{(row % 4) + 1}.{(index % 9) + 1}";
    }

    void SampleLcd()
    {
        var now = _segmentNow.AsSpan();
        now.Clear();
        if (Cpu.Chip == GwChip.Sm510) Cpu.LcdSm510(now);
        else Cpu.LcdSm5a(now[..72]);
        for (int i = 0; i < SegmentCount; i++)
            if (now[i]) _segmentLevel[i]++;
    }

    /// <summary>Cell shapes, 16 x 16 each: H1 bar, H2 upright bar, H3 dot, H4 square.</summary>
    static readonly bool[] Shapes = MakeShapes();

    static bool[] MakeShapes()
    {
        var s = new bool[4 * Cell * Cell];
        for (int y = 0; y < Cell; y++)
            for (int x = 0; x < Cell; x++)
            {
                int dx = (2 * x) - (Cell - 1), dy = (2 * y) - (Cell - 1);   // twice the offset from the centre
                s[(0 * Cell * Cell) + (y * Cell) + x] = x is >= 2 and <= 13 && y is >= 6 and <= 9;
                s[(1 * Cell * Cell) + (y * Cell) + x] = x is >= 6 and <= 9 && y is >= 2 and <= 13;
                s[(2 * Cell * Cell) + (y * Cell) + x] = (dx * dx) + (dy * dy) <= 10 * 10;
                s[(3 * Cell * Cell) + (y * Cell) + x] = x is >= 4 and <= 11 && y is >= 4 and <= 11;
            }
        return s;
    }

    static uint Blend(uint a, uint b, int level)
    {
        uint Ch(int shift) => (uint)(((((a >> shift) & 0xFF) * (LcdSamples - level)) + (((b >> shift) & 0xFF) * level)) / LcdSamples) << shift;
        return 0xFF000000 | Ch(16) | Ch(8) | Ch(0);
    }

    void Draw()
    {
        if (_artwork != null)
        {
            // the LCD often holds still for many frames: draw only when a segment or a button changed
            var levels = _segmentLevel.AsSpan();
            if (_drawn && levels.SequenceEqual(_drawnLevels) && _buttons == _drawnButtons) return;
            levels.CopyTo(_drawnLevels);
            _drawnButtons = _buttons;
            _drawn = true;
            _artwork.Compose(SegmentLevels, LcdSamples, _buttons, _picture, _hd);
            return;
        }
        DrawGrid();
    }

    void DrawGrid()
    {
        var frame = _grid;
        Array.Fill(frame, Background);
        bool sm510 = Cpu.Chip == GwChip.Sm510;
        for (int row = 0; row < Rows; row++)
        {
            int common = sm510 ? row % 4 : row / 4;
            int y0 = Margin + (row * Cell) + (row >= 4 ? GroupGap : 0);
            int cellColumns = sm510 ? (row < 4 ? 17 : 16) : 9;
            for (int col = 0; col < cellColumns; col++)
            {
                int index = sm510
                    ? (common * 33) + (row < 4 ? (col == 16 ? 32 : col) : 16 + col)
                    : (row * 9) + col;
                uint color = Blend(Ghost, Ink, Math.Min(_segmentLevel[index], (byte)LcdSamples));
                int x0 = Margin + (col * Cell);
                int shape = common * Cell * Cell;
                for (int y = 0; y < Cell; y++)
                {
                    int o = ((y0 + y) * FrameWidth) + x0;
                    for (int x = 0; x < Cell; x++)
                        if (Shapes[shape + (y * Cell) + x]) frame[o + x] = color;
                }
            }
        }
    }
}
