using NesCore;

namespace MsxCore;

// Drawing: each picture line into a 512-pixel row (the 256-dot modes in its first half, marked narrow), sprites over it, and at
// the frame's end the rows into the picture: 512 wide when any row is (the narrow rows doubled), 256 otherwise; 192 or 212
// lines, 384 or 424 with interlace and alternate even / odd pages (the two fields woven). No border.
public sealed partial class V9938
{
    const int MaxRows = 424;
    [NonState] readonly uint[] _rows = new uint[512 * MaxRows];
    [NonState] readonly bool[] _wide = new bool[MaxRows];
    [NonState] readonly uint[] _frame = new uint[512 * MaxRows];
    [NonState] int _frameWidth = 256, _frameHeight = 192;
    [NonState] bool _weave;
    [NonState] readonly uint[] _palette = new uint[16];
    [NonState] readonly short[] _sprite = new short[256];

    public uint[] Frame => _frame;
    public int FrameWidth => _frameWidth;
    public int FrameHeight => _frameHeight;

    static readonly uint[] Graphic7Colours = BuildGraphic7();
    /// <summary>GRAPHIC 7's sprite colours: fixed 8-bit colours (GGGRRRBB) for the 16 codes (unverified).</summary>
    static readonly byte[] Graphic7Sprites =
        [0x00, 0x02, 0x18, 0x1B, 0x80, 0x82, 0x90, 0x92, 0x7D, 0x03, 0x1C, 0x1F, 0xE0, 0xE3, 0xFC, 0xFF];

    static uint Rgb(int r, int g, int b) => 0xFF000000u | (uint)(r * 255 / 7) << 16 | (uint)(g * 255 / 7) << 8 | (uint)(b * 255 / 7);

    static uint[] BuildGraphic7()
    {
        // GGGRRRBB; blue's two bits map onto 0, 2, 4, 7 (Grauw's VDP guide)
        ReadOnlySpan<int> blue = [0, 2, 4, 7];
        var t = new uint[256];
        for (int c = 0; c < 256; c++) t[c] = Rgb((c >> 2) & 7, c >> 5, blue[c & 3]);
        return t;
    }

    void UpdateColour(int c) =>
        _palette[c] = Rgb((PaletteData[c * 2] >> 4) & 7, PaletteData[c * 2 + 1] & 7, PaletteData[c * 2] & 7);

    void UpdatePalette()
    {
        for (int c = 0; c < 16; c++) UpdateColour(c);
    }

    /// <summary>After a state load: the colour cache from the palette.</summary>
    public void AfterStateLoad() => UpdatePalette();

    bool InterlacedPages => (Regs[9] & 0x0C) == 0x0C;

    void BeginFrame()
    {
        bool weave = InterlacedPages;
        if (weave != _weave) { Array.Clear(_wide); _weave = weave; }
    }

    public void EndFrame()
    {
        int lines = ActiveLines;
        int rows = _weave ? lines * 2 : lines;
        bool wide = false;
        for (int r = 0; r < rows; r++) wide |= _wide[r];
        int w = wide ? 512 : 256;
        for (int r = 0; r < rows; r++)
        {
            var src = _rows.AsSpan(r * 512, 512);
            var dst = _frame.AsSpan(r * w, w);
            if (!wide || _wide[r]) src[..w].CopyTo(dst);
            else for (int x = 0; x < 256; x++) dst[x * 2] = dst[x * 2 + 1] = src[x];
        }
        _frameWidth = w;
        _frameHeight = rows;
    }

    uint Backdrop => Mode == ScreenMode.Graphic7 ? Graphic7Colours[Regs[7]] : _palette[Mode == ScreenMode.Graphic5 ? Regs[7] & 3 : Regs[7] & 15];
    bool Transparent0 => (Regs[8] & 0x20) == 0;
    uint Colour(int c) => c == 0 && Transparent0 ? Backdrop : _palette[c & 15];

    void RenderLine(int line)
    {
        int row = _weave ? line * 2 + (_eoField ? 1 : 0) : line;
        if (row >= MaxRows) return;
        var o = _rows.AsSpan(row * 512, 512);
        var mode = Mode;
        bool wide = mode is ScreenMode.Text2 or ScreenMode.Graphic5 or ScreenMode.Graphic6;
        _wide[row] = wide;
        if (!DisplayOn) { o[..(wide ? 512 : 256)].Fill(Backdrop); return; }
        int y = (line + Regs[23]) & 0xFF;
        switch (mode)
        {
            case ScreenMode.Text1: Text1(o, y); if (_viewEdit) ViewText(o, wide); if (Layers != null) LayerLine(o, mode, false); return;
            case ScreenMode.Text2: Text2(o, y); if (_viewEdit) ViewText(o, wide); if (Layers != null) LayerLine(o, mode, false); return;
            case ScreenMode.Graphic1: Graphic1(o, y); break;
            case ScreenMode.Graphic2: case ScreenMode.Graphic3: Graphic2(o, y); break;
            case ScreenMode.Multicolour: Multicolour(o, y); break;
            case ScreenMode.Graphic4: case ScreenMode.Graphic5: case ScreenMode.Graphic6: case ScreenMode.Graphic7: Bitmap(o, y, mode); break;
            default: o[..256].Fill(Backdrop); return;
        }
        bool any = !SpritesOff && (mode is ScreenMode.Graphic1 or ScreenMode.Graphic2 or ScreenMode.Multicolour ? Sprites1(y) : Sprites2(y));
        if (Layers != null) LayerLine(o, mode, any);
        if (_viewEdit) { ViewLine(o, wide, any, mode); return; } // the layer switches (V9938.View.cs): picture only
        if (any) DrawSprites(o, mode);
    }

    void Text1(Span<uint> o, int y)
    {
        uint fg = Colour(Regs[7] >> 4), bg = Colour(Regs[7] & 15);
        o[..256].Fill(bg);
        int name = (Regs[2] & 0x7F) << 10, pat = (Regs[4] & 0x3F) << 11;
        int cy = y >> 3, fine = y & 7;
        if (cy >= 24) return;
        for (int col = 0; col < 40; col++)
        {
            byte ch = VramData[(name + cy * 40 + col) & 0x1FFFF];
            byte p = VramData[(pat + ch * 8 + fine) & 0x1FFFF];
            int x0 = 8 + col * 6;
            for (int b = 0; b < 6; b++) o[x0 + b] = (p & (0x80 >> b)) != 0 ? fg : bg;
        }
    }

    void Text2(Span<uint> o, int y)
    {
        uint fg = Colour(Regs[7] >> 4), bg = Colour(Regs[7] & 15);
        uint bfg = Colour(Regs[12] >> 4), bbg = Colour(Regs[12] & 15);
        o.Fill(bg);
        int name = (Regs[2] & 0x7C) << 10, pat = (Regs[4] & 0x3F) << 11;
        int blink = (Regs[10] & 7) << 14 | (Regs[3] & 0xF8) << 6;
        int cy = y >> 3, fine = y & 7;
        if (cy >= 27) return;
        for (int col = 0; col < 80; col++)
        {
            int cell = cy * 80 + col;
            byte ch = VramData[(name + cell) & 0x1FFFF];
            byte p = VramData[(pat + ch * 8 + fine) & 0x1FFFF];
            bool blinking = _blinkOn && (VramData[(blink + cell / 8) & 0x1FFFF] & (0x80 >> (cell & 7))) != 0;
            uint f = blinking ? bfg : fg, g = blinking ? bbg : bg;
            int x0 = 16 + col * 6;
            for (int b = 0; b < 6; b++) o[x0 + b] = (p & (0x80 >> b)) != 0 ? f : g;
        }
    }

    void Graphic1(Span<uint> o, int y)
    {
        int name = (Regs[2] & 0x7F) << 10, pat = (Regs[4] & 0x3F) << 11, col = (Regs[10] & 7) << 14 | Regs[3] << 6;
        int cy = y >> 3, fine = y & 7;
        for (int cx = 0; cx < 32; cx++)
        {
            byte ch = VramData[(name + ((cy * 32 + cx) & 0x3FF)) & 0x1FFFF];
            byte p = VramData[(pat + ch * 8 + fine) & 0x1FFFF];
            byte c = VramData[(col + (ch >> 3)) & 0x1FFFF];
            uint f = Colour(c >> 4), g = Colour(c & 15);
            for (int b = 0; b < 8; b++) o[cx * 8 + b] = (p & (0x80 >> b)) != 0 ? f : g;
        }
    }

    void Graphic2(Span<uint> o, int y)
    {
        int name = (Regs[2] & 0x7F) << 10;
        int patBase = (Regs[4] & 0x3C) << 11, patMask = (Regs[4] & 3) << 11 | 0x7FF;
        int colBase = (Regs[10] & 7) << 14 | (Regs[3] & 0x80) << 6, colMask = (Regs[3] & 0x7F) << 6 | 0x3F;
        int cy = y >> 3, fine = y & 7, third = (y >> 6) & 3;
        for (int cx = 0; cx < 32; cx++)
        {
            byte ch = VramData[(name + ((cy * 32 + cx) & 0x3FF)) & 0x1FFFF];
            int idx = (third * 256 + ch) * 8 + fine;
            byte p = VramData[(patBase | (idx & patMask)) & 0x1FFFF];
            byte c = VramData[(colBase | (idx & colMask)) & 0x1FFFF];
            uint f = Colour(c >> 4), g = Colour(c & 15);
            for (int b = 0; b < 8; b++) o[cx * 8 + b] = (p & (0x80 >> b)) != 0 ? f : g;
        }
    }

    void Multicolour(Span<uint> o, int y)
    {
        int name = (Regs[2] & 0x7F) << 10, pat = (Regs[4] & 0x3F) << 11;
        int cy = y >> 3;
        for (int cx = 0; cx < 32; cx++)
        {
            byte ch = VramData[(name + ((cy * 32 + cx) & 0x3FF)) & 0x1FFFF];
            byte c = VramData[(pat + ch * 8 + (cy & 3) * 2 + ((y >> 2) & 1)) & 0x1FFFF];
            uint l = Colour(c >> 4), r = Colour(c & 15);
            for (int b = 0; b < 4; b++) { o[cx * 8 + b] = l; o[cx * 8 + 4 + b] = r; }
        }
    }

    /// <summary>The page the bitmap modes show: R2's, or with alternate pages (R9's EO bit) the even page in the even field (with
    /// interlace) or for R13's even time (without).</summary>
    int BitmapBase(ScreenMode mode)
    {
        bool g67 = mode is ScreenMode.Graphic6 or ScreenMode.Graphic7;
        int b = g67 ? (Regs[2] & 0x20) << 11 : (Regs[2] & 0x60) << 10;
        if ((Regs[9] & 0x04) == 0) return b;
        bool odd = (Regs[9] & 0x08) != 0 ? _eoField : Regs[13] == 0 || _blinkOn;
        return odd ? b : b & ~(g67 ? 0x10000 : 0x8000);
    }

    void Bitmap(Span<uint> o, int y, ScreenMode mode)
    {
        int b = BitmapBase(mode);
        switch (mode)
        {
            case ScreenMode.Graphic4:
                {
                    int a = b + (y << 7);
                    for (int i = 0; i < 128; i++)
                    {
                        byte v = VramData[(a + i) & 0x1FFFF];
                        o[i * 2] = Colour(v >> 4); o[i * 2 + 1] = Colour(v & 15);
                    }
                    break;
                }
            case ScreenMode.Graphic5:
                {
                    int a = b + (y << 7);
                    for (int i = 0; i < 128; i++)
                    {
                        byte v = VramData[(a + i) & 0x1FFFF];
                        o[i * 4] = Colour(v >> 6); o[i * 4 + 1] = Colour((v >> 4) & 3);
                        o[i * 4 + 2] = Colour((v >> 2) & 3); o[i * 4 + 3] = Colour(v & 3);
                    }
                    break;
                }
            case ScreenMode.Graphic6:
                {
                    int a = b + (y << 8);
                    for (int i = 0; i < 256; i++)
                    {
                        byte v = VramData[Interleave((a + i) & 0x1FFFF)];
                        o[i * 2] = Colour(v >> 4); o[i * 2 + 1] = Colour(v & 15);
                    }
                    break;
                }
            default:
                {
                    int a = b + (y << 8);
                    bool t0 = Transparent0;
                    uint back = Backdrop;
                    for (int i = 0; i < 256; i++)
                    {
                        byte v = VramData[Interleave((a + i) & 0x1FFFF)];
                        o[i] = v == 0 && t0 ? back : Graphic7Colours[v];
                    }
                    break;
                }
        }
    }
}
