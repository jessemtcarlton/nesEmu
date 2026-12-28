using System.Runtime.CompilerServices;
using NesCore;

namespace CommodoreCore;

// The picture. Register meanings: the MOS 6560 / 6561 data sheet and the VIC-20 Programmer's Reference Guide.
//   0 (9000h)  bit 7 interlace (6560 only, not emulated), bits 0-6 horizontal origin in 4-pixel (one-cycle) steps
//   1 (9001h)  vertical origin in 2-line steps
//   2 (9002h)  bit 7 screen / colour memory address bit 9, bits 0-6 number of columns
//   3 (9003h)  bit 7 raster bit 0 (read), bits 1-6 number of rows, bit 0 8 x 16 characters
//   4 (9004h)  raster bits 8-1 (read)
//   5 (9005h)  bits 4-7 screen memory A13-A10, bits 0-3 character memory A13-A10
//   14 (900Eh) bits 4-7 auxiliary colour (bits 0-3 volume, see the sound)
//   15 (900Fh) bits 4-7 background, bit 3 reverse (0 = inverted), bits 0-2 border
public sealed partial class Vic6560
{
    /// <summary>The 16 colours, 0xAARRGGBB, from the published YPbPr levels of the 6560 / 6561 (Y in quarter steps; Pb / Pr on a
    /// circle of 8 hues) converted with the BT.601 matrix at a chroma amplitude of 0.28 (docs/cleanroom/COMMODORE-VIC.md).</summary>
    public static readonly uint[] Palette = MakePalette();

    /// <summary>The picture, 0xAARRGGBB, <see cref="FrameWidth"/> x <see cref="FrameHeight"/> in chip pixels (4 per cycle). The
    /// chip's pixels are not square: see docs/cleanroom/COMMODORE-VIC.md for the aspect ratio a host should show them at.</summary>
    [NonState] public uint[] FrameBuffer;
    [NonState] VicBorder _border = VicBorder.Normal;
    [NonState] int _winX, _winY, _winW, _winH, _visX, _visY, _visW, _visH;

    // The text window: the vertical part runs over rows of 8 or 16 lines, the horizontal part over columns of 2 cycles.
    bool _vActive, _hActive, _hStarted;
    int _rowsLeft, _charLine, _rowBase, _colsLeft, _cell, _phase;
    byte _code, _color;

    /// <summary>Width of <see cref="FrameBuffer"/> in pixels for the current <see cref="Border"/>.</summary>
    public int FrameWidth => _winW;
    /// <summary>Height of <see cref="FrameBuffer"/> in lines for the current <see cref="Border"/>.</summary>
    public int FrameHeight => _winH;

    /// <summary>How much of the raster <see cref="FrameBuffer"/> holds (a host setting, not saved in states).</summary>
    public VicBorder Border
    {
        get => _border;
        set { _border = value; SetWindow(); }
    }

    /// <summary>The horizontal pixel (cycle x 4) and line where the default KERNAL screen (origin 5, 25 on the 6560 and 12, 38 on
    /// the 6561) starts: the <see cref="VicBorder.Cropped"/> window.</summary>
    public (int X, int Y) DefaultScreenOrigin => Model == VicModel.Pal6561 ? (48, 76) : (20, 50);

    void SetWindow()
    {
        bool pal = Model == VicModel.Pal6561;
        // What a television shows: 233 x 284 (6561) / 210 x 233 (6560) per the chip notes in COMMODORE-VIC.md, after the 28 lines
        // of vertical blanking, placed so that the default screen sits in the middle.
        (_visX, _visY, _visW, _visH) = pal ? (20, 28, 233, 284) : (4, 28, 210, 233);
        (_winX, _winY, _winW, _winH) = _border switch
        {
            VicBorder.Full => (0, 0, CyclesPerLine * 4, LinesPerFrame),
            VicBorder.Cropped => (DefaultScreenOrigin.X, DefaultScreenOrigin.Y, 176, 184),
            _ => (_visX, _visY, _visW, _visH),
        };
    }

    void ResetVideo()
    {
        _vActive = _hActive = _hStarted = false;
        _rowsLeft = _charLine = _rowBase = _colsLeft = _cell = _phase = 0;
        _code = _color = 0;
        StartOfLine();
    }

    void StartOfFrame() => _vActive = false;

    void StartOfLine()
    {
        _hActive = _hStarted = false;
        // The vertical comparator: the text window opens on the line equal to twice register 1.
        int rows = (Regs[3] >> 1) & 63;
        if (!_vActive && rows != 0 && Line == Regs[1] * 2)
        {
            _vActive = true;
            _rowsLeft = rows;
            _charLine = _rowBase = 0;
        }
    }

    void EndOfLine()
    {
        if (!_vActive) return;
        // One more line of the character row; after 8 (or 16) the matrix moves on by one row of columns.
        if (++_charLine >= ((Regs[3] & 1) != 0 ? 16 : 8))
        {
            _charLine = 0;
            _rowBase += Regs[2] & 0x7F;
            if (--_rowsLeft <= 0) _vActive = false;
        }
    }

    void VideoCycle()
    {
        if (!_hActive)
        {
            // The horizontal comparator: the columns start at the cycle equal to register 0 (bits 0-6), once per line.
            if (_vActive && !_hStarted && Cycle == (Regs[0] & 0x7F) && (Regs[2] & 0x7F) != 0)
            {
                _hActive = _hStarted = true;
                _colsLeft = Regs[2] & 0x7F;
                _cell = _rowBase;
                _phase = 0;
            }
            else
            {
                if (!DiscardOutput) DrawBorder();
                return;
            }
        }
        if (_phase == 0)
        {
            // Φ1 fetch 1: the screen code and its colour nibble, 12 bits at once.
            int a = ((Regs[5] >> 4) << 10 | (Regs[2] & 0x80) << 2) + _cell & 0x3FFF;
            _code = Bus.VicRead(a);
            _color = (byte)(Bus.ColorRead(a) & 15);
            _phase = 1;
            return; // these 4 pixels are drawn with the next cycle's, once the pattern is known
        }
        // Φ1 fetch 2: the character's pattern byte for this line.
        int ca = ((Regs[5] & 15) << 10) + ((Regs[3] & 1) != 0 ? _code << 4 : _code << 3) + _charLine & 0x3FFF;
        byte pattern = Bus.VicRead(ca);
        if (!DiscardOutput) DrawCell(pattern);
        _phase = 0;
        _cell++;
        if (--_colsLeft == 0) _hActive = false;
    }

    void DrawBorder()
    {
        int fy = Line - _winY;
        if ((uint)fy >= (uint)_winH) return;
        uint c = Palette[Regs[15] & 7];
        int x = Cycle * 4;
        for (int i = 0; i < 4; i++) Plot(fy, x + i, c);
    }

    void DrawCell(byte pattern)
    {
        int fy = Line - _winY;
        if ((uint)fy >= (uint)_winH) return;
        int x = Cycle * 4 - 4;
        uint bg = Palette[Regs[15] >> 4], fg = Palette[_color & 7];
        if (Layers != null) LayerCell(pattern);
        if (_viewEdit)
        {
            // the layer switches (Vic6560.View.cs): the characters hidden, the cell in the background colour
            for (int i = 0; i < 8; i++) Plot(fy, x + i, bg);
            return;
        }
        if ((_color & 8) == 0)
        {
            // High resolution: 1 bits in the character colour, 0 bits in the background; register 15 bit 3 clear swaps them.
            if ((Regs[15] & 8) == 0) (bg, fg) = (fg, bg);
            for (int i = 0; i < 8; i++) Plot(fy, x + i, (pattern << i & 0x80) != 0 ? fg : bg);
            return;
        }
        // Multicolour: pairs of bits, each a double-wide pixel: 00 background, 01 border, 10 character colour, 11 auxiliary.
        for (int i = 0; i < 8; i += 2)
        {
            uint c = ((pattern << i) >> 6 & 3) switch
            {
                0 => bg,
                1 => Palette[Regs[15] & 7],
                2 => fg,
                _ => Palette[Regs[14] >> 4],
            };
            Plot(fy, x + i, c);
            Plot(fy, x + i + 1, c);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Plot(int fy, int x, uint c)
    {
        int fx = x - _winX;
        if ((uint)fx >= (uint)_winW) return;
        // Blanking (only inside the Full window): black.
        if ((uint)(x - _visX) >= (uint)_visW || (uint)(Line - _visY) >= (uint)_visH) c = 0xFF000000;
        FrameBuffer[fy * _winW + fx] = c;
    }

    static uint[] MakePalette()
    {
        // (Y, Pb, Pr) of colours 0-15: Y in 0, .25, .5, .75, 1; the chroma on a unit circle at multiples of 22.5 degrees.
        const double s = 0.3826834, c = 0.9238795, h = 0.7071068, a = 0.28;
        double[,] ypp =
        {
            { 0, 0, 0 }, { 1, 0, 0 }, { 0.25, -s, c }, { 0.75, s, -c }, { 0.5, h, h }, { 0.5, -h, -h }, { 0.25, 1, 0 }, { 0.75, -1, 0 },
            { 0.5, -h, h }, { 0.75, -h, h }, { 0.5, -s, c }, { 1, s, -c }, { 0.75, h, h }, { 0.75, -h, -h }, { 0.5, 1, 0 }, { 1, -1, 0 },
        };
        var p = new uint[16];
        for (int i = 0; i < 16; i++)
        {
            double y = ypp[i, 0], pb = ypp[i, 1] * a, pr = ypp[i, 2] * a;
            p[i] = 0xFF000000u | (uint)To8(y + 1.402 * pr) << 16 | (uint)To8(y - 0.344136 * pb - 0.714136 * pr) << 8 | (uint)To8(y + 1.772 * pb);
        }
        return p;
    }

    static int To8(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
}
