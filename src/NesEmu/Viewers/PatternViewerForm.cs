using NesCore;
using NesEmu.Controls;
using System.Globalization;

namespace NesEmu.Viewers;

public sealed class PatternViewerForm : ViewerForm
{
    const int GridCols = 8;

    readonly PixelView _pt0 = new(128, 128, 2), _pt1 = new(128, 128, 2);
    readonly PixelView _grid = new(GridCols * 9, 8 * 9, 3);
    readonly PixelView _layer = new(256, 240, 2);
    readonly PaletteStrip _strip = new() { Size = new Size(16 * 26 + 1, 2 * 26 + 1) };
    readonly ComboBox _palCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    readonly Label _info = new() { AutoSize = false, Size = new Size(540, 22) };
    readonly Label _spriteInfo = new() { AutoSize = false, Size = new Size(540, 22) };
    readonly ListView _list = new()
    {
        View = View.Details, VirtualMode = true, FullRowSelect = true, MultiSelect = false,
        HideSelection = false, Size = new Size(300, 300), VirtualListSize = 64, GridLines = true,
    };

    readonly byte[] _chr = new byte[0x2000];
    readonly byte[] _oam = new byte[256];
    readonly byte[] _oamShown = new byte[256];
    readonly byte[] _pal = new byte[32];
    readonly int[] _sysPal = new int[64];
    readonly int[][] _colors = { new int[4], new int[4], new int[4], new int[4], new int[4], new int[4], new int[4], new int[4] };
    int _selPalette;
    int _hoverSprite = -1, _selSprite = -1;
    bool _tall;
    byte _ctrl;

    public PatternViewerForm(EmulatorHost host) : base(host, "Pattern Tables & Sprites")
    {
        ClientSize = new Size(1110, 880);
        AutoScroll = true;
        DoubleBuffer(_list);

        Add(new Label { Text = "Pattern table $0000", AutoSize = true }, 8, 4);
        Add(_pt0, 8, 30);
        Add(new Label { Text = "Pattern table $1000", AutoSize = true }, 280, 4);
        Add(_pt1, 280, 30);

        Add(new Label { Text = "Palette:", AutoSize = true }, 560, 8);
        for (int i = 0; i < 8; i++) _palCombo.Items.Add(i < 4 ? $"Background {i}" : $"Sprite {i - 4}");
        _palCombo.SelectedIndex = 0;
        Add(_palCombo, 650, 4);
        Add(new Label { Text = "Palette RAM (click a row group to select)", AutoSize = true }, 560, 40);
        Add(_strip, 560, 68);
        Add(_info, 8, 292);

        Add(new Label { Text = "Sprites (OAM)", AutoSize = true }, 8, 344);
        Add(_grid, 8, 366);
        Add(_spriteInfo, 8, 316);
        Add(new Label { Text = "Sprite table", AutoSize = true }, 250, 344);
        foreach (var (name, w) in new[] { ("#", 32), ("X", 36), ("Y", 36), ("Tile", 42), ("Pal", 34), ("Pri", 42), ("H", 28), ("V", 28) })
            _list.Columns.Add(name, w);
        DpiUi.ScaleColumns(_list);
        Add(_list, 250, 366);
        Add(new Label { Text = "Sprite layer (256x240)", AutoSize = true }, 560, 344);
        Add(_layer, 560, 366);

        _list.Size = new Size(300, 8 * 9 * 3 + 40);
        _layer.Left = 560;
        _layer.Top = 366;
        _layer.Zoom = 2;

        _palCombo.SelectedIndexChanged += (_, _) => { _selPalette = _palCombo.SelectedIndex; SafeRefresh(); };
        _strip.PaletteClicked += p => { _palCombo.SelectedIndex = p; };
        _strip.SwatchHover += i => _info.Text = i < 0 ? "" : $"Palette RAM ${0x3F00 + i:X4} = ${_pal[i]:X2}";
        _pt0.PixelHover += (x, y) => TileHover(0, x, y);
        _pt1.PixelHover += (x, y) => TileHover(1, x, y);
        _grid.PixelHover += (x, y) => { _hoverSprite = x < 0 ? -1 : SpriteAt(x, y); UpdateSpriteInfo(); _grid.Invalidate(); _layer.Invalidate(); };
        _grid.PixelClick += (x, y, _) =>
        {
            int s = SpriteAt(x, y);
            if (s < 0) return;
            _selSprite = s;
            _list.SelectedIndices.Clear();
            _list.SelectedIndices.Add(s);
            _list.EnsureVisible(s);
        };
        _list.SelectedIndexChanged += (_, _) =>
        {
            _selSprite = _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : -1;
            UpdateSpriteInfo(); _grid.Invalidate(); _layer.Invalidate();
        };
        _list.RetrieveVirtualItem += (_, e) =>
        {
            int i = e.ItemIndex;
            byte y = _oamShown[i * 4], t = _oamShown[i * 4 + 1], a = _oamShown[i * 4 + 2], x = _oamShown[i * 4 + 3];
            e.Item = new ListViewItem(new[]
            {
                i.ToString("D2", CultureInfo.InvariantCulture), $"{x:X2}", $"{y:X2}", $"{t:X2}", (a & 3).ToString(CultureInfo.InvariantCulture),
                (a & 0x20) != 0 ? "back" : "front", (a & 0x40) != 0 ? "H" : "", (a & 0x80) != 0 ? "V" : "",
            });
        };

        _grid.Overlay = g => DrawHighlight(g, true);
        _layer.Overlay = g => DrawHighlight(g, false);
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    void Add(Control c, int x, int y) { c.Location = new Point(x, y); Controls.Add(c); }

    int CellH => (_tall ? 16 : 8) + 1;

    int SpriteAt(int x, int y)
    {
        int cx = x / 9, cy = y / CellH;
        int i = cy * GridCols + cx;
        return cx < GridCols && i < 64 ? i : -1;
    }

    void DrawHighlight(Graphics g, bool grid)
    {
        int s = _hoverSprite >= 0 ? _hoverSprite : _selSprite;
        if (s < 0) return;
        int h = _tall ? 16 : 8;
        using var pen = new Pen(Color.Yellow, grid ? 0.5f : 0.5f);
        if (grid)
            g.DrawRectangle(pen, (s % GridCols) * 9 - 0.5f, (s / GridCols) * CellH - 0.5f, 9, CellH);
        else
            g.DrawRectangle(pen, _oam[s * 4 + 3] - 0.5f, _oam[s * 4] + 1 - 0.5f, 8, h);
    }

    void UpdateSpriteInfo()
    {
        int s = _hoverSprite >= 0 ? _hoverSprite : _selSprite;
        if (s < 0) { _spriteInfo.Text = "Hover or click a sprite."; return; }
        byte y = _oam[s * 4], t = _oam[s * 4 + 1], a = _oam[s * 4 + 2], x = _oam[s * 4 + 3];
        _spriteInfo.Text = $"Sprite {s}: X={x} Y={y} tile=${t:X2} pal={(a & 3)} " +
            $"{((a & 0x20) != 0 ? "behind BG" : "in front")}{((a & 0x40) != 0 ? " flipH" : "")}{((a & 0x80) != 0 ? " flipV" : "")}";
    }

    void TileHover(int table, int x, int y)
    {
        if (x < 0) { _info.Text = ""; return; }
        int tile = (y / 8) * 16 + x / 8;
        _info.Text = $"Pattern table ${table * 0x1000:X4}  tile ${tile:X2}  address ${table * 0x1000 + tile * 16:X4}";
    }

    int Color32(int paletteIndex) => _sysPal[_pal[Ppu.PaletteIndex((ushort)(0x3F00 + paletteIndex))] & 0x3F];

    static readonly int[] Checker = MakeChecker();
    static int[] MakeChecker()
    {
        var a = new int[256 * 240];
        for (int y = 0; y < 240; y++)
            for (int x = 0; x < 256; x++)
                a[y * 256 + x] = ((x >> 3) + (y >> 3) & 1) == 0 ? unchecked((int)0xFF303038) : unchecked((int)0xFF282830);
        return a;
    }
    readonly byte[] _chrShown = new byte[0x2000], _palShown = new byte[32], _oamDrawn = new byte[256];
    readonly int[] _sysPalShown = new int[64];
    int _ctrlShown = -1, _selShown = -1;

    protected override void RefreshView()
    {
        var ppu = Nes.Ppu;
        for (int i = 0; i < 64; i++) _sysPal[i] = (int)(ppu.Colorize(i) | 0xFF000000u);
        Array.Copy(ppu.PaletteRam, _pal, 32);
        Array.Copy(ppu.Oam, _oam, 256);
        _ctrl = ppu.Ctrl;
        bool tall = (_ctrl & 0x20) != 0;
        if (tall != _tall)
        {
            _tall = tall;
            _grid.SetImageSize(GridCols * 9, 8 * CellH);
        }
        if (Nes.IsLoaded)
            for (int a = 0; a < 0x2000; a++) _chr[a] = ppu.PeekVram((ushort)a);

        // Nothing the viewer shows changed since the last refresh (typical for CHR-ROM games standing still): skip the
        // re-render. Comparing 8 KB + 300 bytes is far cheaper than redrawing four bitmaps every frame.
        bool tablesSame = _chr.AsSpan().SequenceEqual(_chrShown) && _pal.AsSpan().SequenceEqual(_palShown)
                          && _sysPal.AsSpan().SequenceEqual(_sysPalShown) && _selPalette == _selShown;
        bool same = tablesSame && _oam.AsSpan().SequenceEqual(_oamDrawn) && _ctrl == _ctrlShown;
        if (same) { if (_hoverSprite < 0) UpdateSpriteInfo(); return; }
        Array.Copy(_chr, _chrShown, _chr.Length); Array.Copy(_pal, _palShown, 32); Array.Copy(_oam, _oamDrawn, 256);
        Array.Copy(_sysPal, _sysPalShown, 64); _ctrlShown = _ctrl; _selShown = _selPalette;

        for (int p = 0; p < 8; p++)
            for (int c = 0; c < 4; c++) _colors[p][c] = Color32(p * 4 + c);

        if (!tablesSame) _strip.Update(_pal, _sysPal, _selPalette);

        var pc = _colors[_selPalette];
        if (!tablesSame) // only sprites moved: the two pattern tables are unchanged
        {
            RenderTable(_pt0.Pixels, 0x0000, pc);
            RenderTable(_pt1.Pixels, 0x1000, pc);
            _pt0.Flush(); _pt1.Flush();
        }

        // Sprite grid
        var gp = _grid.Pixels;
        Array.Fill(gp, unchecked((int)0xFF202028));
        for (int i = 0; i < 64; i++)
            BlitSprite(gp, _grid.ImgW, _grid.ImgH, (i % GridCols) * 9, (i / GridCols) * CellH, i);
        _grid.Flush();

        // Sprite layer
        var lp = _layer.Pixels;
        Array.Copy(Checker, lp, Checker.Length);
        for (int i = 63; i >= 0; i--)
            BlitSprite(lp, 256, 240, _oam[i * 4 + 3], _oam[i * 4] + 1, i);
        _layer.Flush();

        if (!_oam.AsSpan().SequenceEqual(_oamShown))
        {
            Array.Copy(_oam, _oamShown, 256);
            _list.Invalidate();
        }
        if (_hoverSprite < 0) UpdateSpriteInfo();
    }

    void RenderTable(int[] dst, int baseAddr, int[] colors)
    {
        for (int t = 0; t < 256; t++)
        {
            int tx = (t & 15) * 8, ty = (t >> 4) * 8;
            for (int r = 0; r < 8; r++)
            {
                int lo = _chr[baseAddr + t * 16 + r], hi = _chr[baseAddr + t * 16 + r + 8];
                int o = (ty + r) * 128 + tx;
                for (int c = 0; c < 8; c++)
                {
                    int bit = 7 - c;
                    dst[o + c] = colors[((lo >> bit) & 1) | (((hi >> bit) & 1) << 1)];
                }
            }
        }
    }

    void BlitSprite(int[] dst, int dw, int dh, int dx, int dy, int i)
    {
        byte t = _oam[i * 4 + 1], a = _oam[i * 4 + 2];
        bool fh = (a & 0x40) != 0, fv = (a & 0x80) != 0;
        var col = _colors[4 + (a & 3)];
        int h = _tall ? 16 : 8;
        int spBase = (_ctrl & 0x08) != 0 ? 0x1000 : 0;
        for (int row = 0; row < h; row++)
        {
            int py = dy + row;
            if (py < 0 || py >= dh) continue;
            int sr = fv ? h - 1 - row : row;
            int addr;
            if (!_tall) addr = spBase + t * 16 + sr;
            else addr = ((t & 1) * 0x1000) + ((t & 0xFE) + (sr >> 3)) * 16 + (sr & 7);
            int lo = _chr[addr & 0x1FFF], hi = _chr[(addr + 8) & 0x1FFF];
            for (int c = 0; c < 8; c++)
            {
                int px = dx + c;
                if (px < 0 || px >= dw) continue;
                int bit = fh ? c : 7 - c;
                int v = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);
                if (v != 0) dst[py * dw + px] = col[v];
            }
        }
    }

    /// <summary>Two rows of 16 palette swatches (BG, sprite) with hex labels.</summary>
    sealed class PaletteStrip : Control
    {
        byte[] _pal = new byte[32];
        int[] _sys = new int[64];
        int _sel;
        public event Action<int>? PaletteClicked;
        public event Action<int>? SwatchHover;
        public PaletteStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Font = new Font("Consolas", 8f);
        }
        public void Update(byte[] pal, int[] sys, int sel) { _pal = (byte[])pal.Clone(); _sys = sys; _sel = sel; Invalidate(); }

        int Cell => LogicalToDeviceUnits(26);
        int Hit(Point p) { int k = Cell, c = p.X / k, r = p.Y / k; return c < 16 && r < 2 ? r * 16 + c : -1; }
        protected override void OnMouseDown(MouseEventArgs e) { int i = Hit(e.Location); if (i >= 0) PaletteClicked?.Invoke(i / 4); }
        protected override void OnMouseMove(MouseEventArgs e) { SwatchHover?.Invoke(Hit(e.Location)); }
        protected override void OnMouseLeave(EventArgs e) { SwatchHover?.Invoke(-1); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            int k = Cell, sw = k - 2;
            for (int i = 0; i < 32; i++)
            {
                int x = (i & 15) * k, y = (i >> 4) * k;
                int v = _pal[i];
                int rgb = _sys[v & 0x3F];
                using (var b = new SolidBrush(Color.FromArgb(rgb | unchecked((int)0xFF000000)))) g.FillRectangle(b, x + 1, y + 1, sw, sw);
                int lum = ((rgb >> 16 & 255) * 3 + (rgb >> 8 & 255) * 6 + (rgb & 255)) / 10;
                TextRenderer.DrawText(g, v.ToString("X2", CultureInfo.InvariantCulture), Font, new Point(x + LogicalToDeviceUnits(4), y + LogicalToDeviceUnits(7)), lum > 110 ? Color.Black : Color.White,
                    TextFormatFlags.NoPadding);
            }
            using var pen = new Pen(Color.Red, LogicalToDeviceUnits(2));
            g.DrawRectangle(pen, (_sel & 3) * 4 * k + 1, (_sel >> 2) * k + 1, 4 * k - 2, sw);
        }
    }
}
