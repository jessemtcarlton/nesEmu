using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;
using System.Globalization;

namespace NesAndroid.Debug;

/// <summary>Both pattern tables plus a tappable palette strip.</summary>
public sealed unsafe class PatternPanel : DebugPanel
{
    sealed class PView : View
    {
        public readonly PatternPanel P;
        readonly Paint _paint = new() { FilterBitmap = false, Dither = false };
        readonly Paint _fill = new(PaintFlags.AntiAlias);
        readonly Paint _text = new(PaintFlags.AntiAlias) { Color = UiUtil.Fg };
        readonly RectF _dst = new();
        readonly float _d;
        readonly float _stripH;
        public PView(Context c, PatternPanel p) : base(c)
        {
            P = p; _d = c.Resources!.DisplayMetrics!.Density;
            _stripH = 56 * _d;
            _text.TextSize = 11 * _d;
            _fill.SetStyle(Paint.Style.Fill!);
            Clickable = true;
            Focusable = true; // D-pad / remote: left / right pick the palette
        }

        public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
        {
            int dir = keyCode == Keycode.DpadLeft ? -1 : keyCode == Keycode.DpadRight ? 1 : 0;
            if (dir == 0 || P._sel + dir < 0 || P._sel + dir > 7) return base.OnKeyDown(keyCode, e); // the edge: the focus moves on
            P._sel += dir;
            Invalidate();
            return true;
        }

        void Layout(out float s, out float x0, out float y0, out float x1, out float y1, out float gap)
        {
            float w = Width, h = Height - _stripH;
            gap = 12 * _d;
            float lab = 16 * _d;
            if (w >= h * 1.6f) { s = Math.Min((w - gap) / 2, h - lab); x0 = (w - 2 * s - gap) / 2; y0 = lab; x1 = x0 + s + gap; y1 = lab; }
            else { s = Math.Min(w, (h - 2 * lab - gap) / 2); x0 = (w - s) / 2; y0 = lab; x1 = x0; y1 = y0 + s + gap + lab; }
        }

        protected override void OnDraw(Canvas canvas)
        {
            canvas.DrawColor(UiUtil.Bg);
            Layout(out float s, out float x0, out float y0, out float x1, out float y1, out _);
            if (s <= 0) return;
            _dst.Set(x0, y0, x0 + s, y0 + s);
            canvas.DrawBitmap(P._bmp0.Bitmap, null, _dst, _paint);
            _dst.Set(x1, y1, x1 + s, y1 + s);
            canvas.DrawBitmap(P._bmp1.Bitmap, null, _dst, _paint);
            canvas.DrawText("$0000", x0, y0 - 4 * _d, _text);
            canvas.DrawText("$1000", x1, y1 - 4 * _d, _text);
            // palette strip: 8 groups of 4
            float sy = Height - _stripH + 8 * _d, sh = 28 * _d, gw = Width / 8f;
            for (int g = 0; g < 8; g++)
            {
                float cw = (gw - 6 * _d) / 4;
                for (int k = 0; k < 4; k++)
                {
                    uint v = P._colors[g * 4 + k];
                    _fill.Color = Color.Argb(255, (int)(v & 0xFF), (int)((v >> 8) & 0xFF), (int)((v >> 16) & 0xFF));
                    float x = g * gw + 3 * _d + k * cw;
                    canvas.DrawRect(x, sy, x + cw, sy + sh, _fill);
                }
                if (g == P._sel)
                {
                    _fill.Color = Color.Red;
                    _fill.SetStyle(Paint.Style.Stroke!);
                    _fill.StrokeWidth = 2 * _d;
                    canvas.DrawRect(g * gw + 2 * _d, sy - _d, (g + 1) * gw - 2 * _d, sy + sh + _d, _fill);
                    _fill.SetStyle(Paint.Style.Fill!);
                }
                canvas.DrawText(g < 4 ? "BG" + g : "SP" + (g - 4), g * gw + 4 * _d, sy + sh + 14 * _d, _text);
            }
        }

        public override bool OnTouchEvent(MotionEvent? e)
        {
            if (e != null && e.Action == MotionEventActions.Down && e.GetY() > Height - _stripH)
            {
                P._sel = Math.Clamp((int)(e.GetX() / (Width / 8f)), 0, 7);
                Invalidate();
                return true;
            }
            return base.OnTouchEvent(e);
        }
    }

    readonly PView _view;
    readonly PixelBitmap _bmp0 = new(128, 128), _bmp1 = new(128, 128);
    readonly byte[] _chr = new byte[0x2000], _pal = new byte[32];
    readonly uint[] _colors = new uint[32];
    int _sel;

    public PatternPanel(Context c) { _view = new PView(c, this); }
    public override View View => _view;

    public override void Capture(Nes nes)
    {
        var ppu = nes.Ppu;
        for (int a = 0; a < 0x2000; a++) _chr[a] = ppu.PeekVram((ushort)a);
        Array.Copy(ppu.PaletteRam, _pal, 32);
    }

    public override void Render()
    {
        if (!Loaded) return;
        Gfx.BuildColors(_pal, _colors);
        Gfx.RenderTable(_bmp0.Px, 128, _chr, 0, _colors, _sel * 4);
        Gfx.RenderTable(_bmp1.Px, 128, _chr, 0x1000, _colors, _sel * 4);
        _bmp0.Upload(); _bmp1.Upload();
        _view.Invalidate();
    }
}

/// <summary>All four nametables (512x480) fit to the view, with the scroll viewport outlined.</summary>
public sealed unsafe class NametablePanel : DebugPanel
{
    sealed class NView : View
    {
        readonly NametablePanel _owner;
        readonly Paint _paint = new() { FilterBitmap = false, Dither = false };
        readonly Paint _line = new(PaintFlags.AntiAlias);
        readonly Paint _text = new(PaintFlags.AntiAlias) { Color = Color.White };
        readonly RectF _dst = new();
        readonly float _d;
        public NView(Context c, NametablePanel p) : base(c)
        {
            _owner = p; _d = c.Resources!.DisplayMetrics!.Density;
            _line.SetStyle(Paint.Style.Stroke!);
            _line.Color = Color.Red;
            _line.StrokeWidth = 2 * _d;
            _text.TextSize = 11 * _d;
        }

        protected override void OnDraw(Canvas canvas)
        {
            canvas.DrawColor(UiUtil.Bg);
            float lab = 18 * _d;
            float s = Math.Min(Width / 512f, (Height - lab) / 480f);
            if (s <= 0) return;
            float ox = (Width - 512 * s) / 2, oy = lab;
            _dst.Set(ox, oy, ox + 512 * s, oy + 480 * s);
            canvas.DrawBitmap(_owner._bmp.Bitmap, null, _dst, _paint);
            canvas.DrawText(_owner._label, ox, 13 * _d, _text);
            canvas.Save();
            canvas.ClipRect(_dst);
            foreach (int sx in new[] { 0, -512 })
                foreach (int sy in new[] { 0, -480 })
                    canvas.DrawRect(ox + (_owner._scrollX + sx) * s, oy + (_owner._scrollY + sy) * s,
                                    ox + (_owner._scrollX + sx + 256) * s, oy + (_owner._scrollY + sy + 240) * s, _line);
            canvas.Restore();
        }
    }

    readonly NView _view;
    readonly PixelBitmap _bmp = new(512, 480);
    readonly byte[] _chr = new byte[0x1000], _pal = new byte[32], _nt = new byte[0x1000];
    readonly uint[] _bgPal = new uint[16];
    int _scrollX, _scrollY, _bgBase;
    string _label = "";

    public NametablePanel(Context c) { _view = new NView(c, this); }
    public override View View => _view;

    public override void Capture(Nes nes)
    {
        var ppu = nes.Ppu;
        _bgBase = (ppu.Ctrl & 0x10) != 0 ? 0x1000 : 0;
        for (int a = 0; a < 0x1000; a++) _chr[a] = ppu.PeekVram((ushort)(_bgBase + a));
        for (int a = 0; a < 0x1000; a++) _nt[a] = ppu.PeekVram((ushort)(0x2000 + a));
        Array.Copy(ppu.PaletteRam, _pal, 32);
        _scrollX = ppu.FrameScrollX;
        _scrollY = ppu.FrameScrollY;
        _label = "Mirroring: " + nes.Mapper.Mirroring + "  BG table $" + _bgBase.ToString("X4", CultureInfo.InvariantCulture) + "  scroll " + _scrollX + "," + _scrollY;
    }

    public override void Render()
    {
        if (!Loaded) { _bmp.Clear(); _bmp.Upload(); _view.Invalidate(); return; }
        for (int i = 0; i < 16; i++) _bgPal[i] = Gfx.PalColor(_pal, i);
        uint* px = _bmp.Px;
        for (int n = 0; n < 4; n++)
        {
            int ox = (n & 1) * 256, oy = (n >> 1) * 240, nb = n * 0x400;
            for (int ty = 0; ty < 30; ty++)
                for (int tx = 0; tx < 32; tx++)
                {
                    int tile = _nt[nb + ty * 32 + tx];
                    int attr = _nt[nb + 0x3C0 + (ty >> 2) * 8 + (tx >> 2)];
                    int pbase = ((attr >> (((ty & 2) << 1) | (tx & 2))) & 3) * 4;
                    int cb = tile * 16;
                    for (int r = 0; r < 8; r++)
                    {
                        int lo = _chr[cb + r], hi = _chr[cb + r + 8];
                        uint* o = px + (oy + ty * 8 + r) * 512 + ox + tx * 8;
                        for (int c = 0; c < 8; c++)
                        {
                            int bit = 7 - c;
                            int v = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);
                            o[c] = _bgPal[v == 0 ? 0 : pbase + v];
                        }
                    }
                }
        }
        _bmp.Upload();
        _view.Invalidate();
    }
}

/// <summary>64 OAM entries as thumbnails with text, plus the 32 palette RAM colours. Scrolls vertically.</summary>
public sealed unsafe class SpritesPanel : DebugPanel
{
    sealed class SView : View
    {
        readonly SpritesPanel _owner;
        readonly Paint _paint = new() { FilterBitmap = false, Dither = false };
        readonly Paint _fill = new(PaintFlags.AntiAlias);
        readonly Paint _text = new(PaintFlags.AntiAlias);
        readonly RectF _dst = new();
        readonly Rect _src = new();
        readonly float _d;
        float Scale => 3 * _d;
        float CellW => 8 * Scale + 8 * _d + _text.MeasureText("X:000 Y:000") + 6 * _d;
        float CellH => 16 * Scale + 6 * _d;
        float StripH => 70 * _d;
        public SView(Context c, SpritesPanel p) : base(c)
        {
            _owner = p; _d = c.Resources!.DisplayMetrics!.Density;
            _text.TextSize = 10 * _d;
            _text.SetTypeface(Typeface.Monospace);
        }

        int Cols => Math.Max(1, (int)(Width / CellW));

        protected override void OnMeasure(int wSpec, int hSpec)
        {
            int w = MeasureSpec.GetSize(wSpec);
            float cw = CellW;
            int cols = Math.Max(1, (int)(w / cw));
            int rows = (64 + cols - 1) / cols;
            SetMeasuredDimension(w, (int)(StripH + rows * CellH + 8 * _d));
        }

        protected override void OnDraw(Canvas canvas)
        {
            canvas.DrawColor(UiUtil.Bg);
            if (!_owner.Loaded) return;
            // palette RAM strip: two rows of 16
            float sw = Width / 16f, sh = 24 * _d;
            for (int i = 0; i < 32; i++)
            {
                uint v = Gfx.PalColor(_owner._pal, i);
                _fill.Color = Color.Argb(255, (int)(v & 0xFF), (int)((v >> 8) & 0xFF), (int)((v >> 16) & 0xFF));
                float x = (i & 15) * sw, y = (i >> 4) * (sh + 2 * _d);
                canvas.DrawRect(x + 1, y + 1, x + sw - 1, y + sh, _fill);
                int lum = (int)((v & 0xFF) * 3 + ((v >> 8) & 0xFF) * 6 + ((v >> 16) & 0xFF)) / 10;
                _text.Color = lum > 110 ? Color.Black : Color.White;
                canvas.DrawText(_owner._pal[i].ToString("X2", CultureInfo.InvariantCulture), x + 3 * _d, y + sh - 8 * _d, _text);
            }
            int cols = Cols;
            float cw = CellW, ch = CellH, scale = Scale;
            int h = _owner._tall ? 16 : 8;
            for (int i = 0; i < 64; i++)
            {
                float x = (i % cols) * cw + 4 * _d, y = StripH + (i / cols) * ch;
                _src.Set((i & 7) * 8, (i >> 3) * 16, (i & 7) * 8 + 8, (i >> 3) * 16 + h);
                _dst.Set(x, y, x + 8 * scale, y + h * scale);
                _fill.Color = Color.Rgb(0x14, 0x16, 0x1E);
                canvas.DrawRect(_dst, _fill);
                canvas.DrawBitmap(_owner._atlas.Bitmap, _src, _dst, _paint);
                _text.Color = UiUtil.Fg;
                float tx = x + 8 * scale + 6 * _d;
                int o = i * 4;
                byte yy = _owner._oam[o], t = _owner._oam[o + 1], a = _owner._oam[o + 2], xx = _owner._oam[o + 3];
                canvas.DrawText("#" + i.ToString("D2", CultureInfo.InvariantCulture) + " T:" + t.ToString("X2", CultureInfo.InvariantCulture), tx, y + 11 * _d, _text);
                canvas.DrawText("X:" + xx.ToString("D3", CultureInfo.InvariantCulture) + " Y:" + yy.ToString("D3", CultureInfo.InvariantCulture), tx, y + 23 * _d, _text);
                canvas.DrawText("A:" + a.ToString("X2", CultureInfo.InvariantCulture) + " p" + (a & 3) + ((a & 0x20) != 0 ? " bk" : "") , tx, y + 35 * _d, _text);
                if ((a & 0xC0) != 0) canvas.DrawText(((a & 0x40) != 0 ? "H" : "") + ((a & 0x80) != 0 ? "V" : ""), tx, y + 47 * _d, _text);
            }
        }
    }

    readonly ScrollView _scroll;
    readonly SView _view;
    readonly PixelBitmap _atlas = new(64, 128);
    readonly byte[] _chr = new byte[0x2000], _oam = new byte[256], _pal = new byte[32];
    readonly uint[] _colors = new uint[32];
    bool _tall;
    byte _ctrl;

    public SpritesPanel(Context c)
    {
        _scroll = new ScrollView(c);
        _view = new SView(c, this);
        _scroll.AddView(_view, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    public override View View => _scroll;

    public override void Capture(Nes nes)
    {
        var ppu = nes.Ppu;
        for (int a = 0; a < 0x2000; a++) _chr[a] = ppu.PeekVram((ushort)a);
        Array.Copy(ppu.Oam, _oam, 256);
        Array.Copy(ppu.PaletteRam, _pal, 32);
        _ctrl = ppu.Ctrl;
    }

    public override void Render()
    {
        if (!Loaded) { _view.Invalidate(); return; }
        bool tall = (_ctrl & 0x20) != 0;
        _tall = tall;
        Gfx.BuildColors(_pal, _colors);
        _atlas.Clear();
        int h = tall ? 16 : 8;
        int spBase = (_ctrl & 0x08) != 0 ? 0x1000 : 0;
        uint* px = _atlas.Px;
        for (int i = 0; i < 64; i++)
        {
            byte t = _oam[i * 4 + 1], a = _oam[i * 4 + 2];
            bool fh = (a & 0x40) != 0, fv = (a & 0x80) != 0;
            int cb = (4 + (a & 3)) * 4;
            int ax = (i & 7) * 8, ay = (i >> 3) * 16;
            for (int row = 0; row < h; row++)
            {
                int sr = fv ? h - 1 - row : row;
                int addr = !tall ? spBase + t * 16 + sr : ((t & 1) * 0x1000) + ((t & 0xFE) + (sr >> 3)) * 16 + (sr & 7);
                int lo = _chr[addr & 0x1FFF], hi = _chr[(addr + 8) & 0x1FFF];
                for (int c = 0; c < 8; c++)
                {
                    int bit = fh ? c : 7 - c;
                    int v = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);
                    if (v != 0) px[(ay + row) * 64 + ax + c] = _colors[cb + v];
                }
            }
        }
        _atlas.Upload();
        _view.Invalidate();
    }
}
