using NesCore.Inspect;
using NesEmu.Controls;
using System.Globalization;
using System.Runtime.InteropServices;

namespace NesEmu.Viewers;

/// <summary>
/// Tile sheets (pattern tables), palettes and sprites of any core that implements the viewer interfaces (<see cref="NesCore.Inspect"/>).
/// The viewer copies what it shows and reads only through the interfaces, which have no side effects.
/// </summary>
public sealed class PatternViewerForm : ViewerForm
{
    const int MaxCell = 32; // a sprite larger than this is drawn at half size in its grid cell

    readonly ISpriteInspector _spr;
    readonly ITileInspector _til;
    readonly IPaletteInspector _pal;

    readonly PixelView _pt0 = new(128, 128, 2), _pt1 = new(128, 128, 2);
    readonly Label _pt0Label = new() { AutoSize = true }, _pt1Label = new() { AutoSize = true };
    readonly Label _tableLabel = new() { Text = "Sprite table", AutoSize = true }, _layerLabel = new() { Text = "Sprite layer", AutoSize = true };
    readonly PixelView _grid = new(8 * 9, 8 * 9, 3);
    readonly ComboBox _sheet0 = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, Visible = false };
    readonly ComboBox _sheet1 = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, Visible = false };
    readonly PixelView _layer = new(256, 240, 2);
    readonly PaletteStrip _strip;
    readonly ComboBox _palCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
    readonly Label _info = new() { AutoSize = false, Size = new Size(540, 22) };
    readonly Label _spriteInfo = new() { AutoSize = false, Size = new Size(540, 22) };
    readonly ListView _list = new()
    {
        View = View.Details, VirtualMode = true, FullRowSelect = true, MultiSelect = false,
        HideSelection = false, Size = new Size(300, 300), VirtualListSize = 0, GridLines = true,
    };

    readonly ToolTip _tips = Tips.Track(new ToolTip());
    SpriteInfo[] _sprites = Array.Empty<SpriteInfo>();
    TileSheetInfo[] _sheets = Array.Empty<TileSheetInfo>();
    uint[] _spriteBuf = new uint[8 * 16];
    uint[] _argb = Array.Empty<uint>();
    int[] _raw = Array.Empty<int>();
    string[] _palNames = Array.Empty<string>(); // the core's palette names, copied under EmuLock
    int _perPal = 4;
    int _cellW = 9, _cellH = 9, _gridCols = 8, _gridRows = 8, _scaleDown = 1;
    int _show0, _show1 = 1; // the sheets the two panes show
    int _selPalette;
    int _hoverSprite = -1, _selSprite = -1;
    int _checkW, _checkH;
    uint[] _checker = Array.Empty<uint>();

    public PatternViewerForm(EmulatorHost host) : base(host, "Pattern Tables & Sprites")
    {
        _spr = (ISpriteInspector)host.Core;
        _til = (ITileInspector)host.Core;
        _pal = (IPaletteInspector)host.Core;
        int entries;
        lock (host.EmuLock) entries = _pal.PaletteCount * _pal.ColorsPerPalette;
        _argb = new uint[entries];
        _raw = new int[entries];
        // a large palette (the Super NES's 256 colours, the GBA's 512) is drawn in small swatches without text; the hover names each
        _strip = new PaletteStrip { Cols = entries > 256 ? 32 : 16, CellSize = entries > 64 ? 13 : 26 };
        _strip.Size = new Size(_strip.Cols * _strip.CellSize + 1, ((entries + _strip.Cols - 1) / _strip.Cols) * _strip.CellSize + 1);

        Disposed += (_, _) => _tips.Dispose(); // the window's one ToolTip
        ClientSize = new Size(1110, 880);
        AutoScroll = true;
        DoubleBuffer(_list);

        Add(_pt0Label, 8, 4);
        Add(_pt0, 8, 30);
        Add(_pt1Label, 280, 4);
        Add(_pt1, 280, 30);
        // more than two sheets (the Super NES's VRAM at each depth, the GBA's character blocks): each pane picks its sheet
        int sheetCount;
        lock (host.EmuLock)
        {
            sheetCount = _til.TileSheetCount;
            if (sheetCount > 2)
                for (int s = 0; s < sheetCount; s++)
                {
                    _til.GetTileSheet(s, out var info);
                    _sheet0.Items.Add(info.Name);
                    _sheet1.Items.Add(info.Name);
                }
        }
        if (sheetCount > 2)
        {
            _sheet0.SelectedIndex = 0;
            _sheet1.SelectedIndex = 1;
            _sheet0.Visible = _sheet1.Visible = true;
            _pt0Label.Visible = false;
            Add(_sheet0, 8, 2);
            Add(_sheet1, 280, 2);
            _tips.SetToolTip(_sheet0, "The tile memory this pane shows.");
            _tips.SetToolTip(_sheet1, "The tile memory this pane shows.");
            _sheet0.SelectedIndexChanged += (_, _) => { _show0 = Math.Max(0, _sheet0.SelectedIndex); SafeRefresh(); };
            _sheet1.SelectedIndexChanged += (_, _) => { _show1 = Math.Max(0, _sheet1.SelectedIndex); SafeRefresh(); };
        }

        Add(new Label { Text = "Palette", AutoSize = true }, 560, 8);
        _palNames = PaletteNames();
        lock (host.EmuLock) _perPal = _pal.ColorsPerPalette;
        foreach (var n in _palNames) _palCombo.Items.Add(n);
        _palCombo.SelectedIndex = 0;
        _tips.SetToolTip(_palCombo, "The palette the pattern tables are drawn with; clicking a row of the palette RAM picks it too.");
        Add(_palCombo, 650, 4);
        Add(new Label { Text = "Palette RAM (click a row group to select)", AutoSize = true }, 560, 40);
        Add(_strip, 560, 68);
        Add(_info, 8, 292);

        Add(new Label { Text = "Sprites (OAM)", AutoSize = true }, 8, 344);
        Add(_grid, 8, 366);
        Add(_spriteInfo, 8, 316);
        Add(_tableLabel, 250, 344);
        foreach (var (name, w) in new[] { ("#", 32), ("X", 30), ("Y", 30), ("Tile", 36), ("Pal", 56), ("Pri", 44), ("H", 30), ("V", 26) })
            _list.Columns.Add(name, w);
        Tips.Columns(_list, _tips, "The sprite's number in sprite memory (OAM).", "Its left edge on the screen, in pixels.",
            "Its top edge on the screen, in pixels.", "The tile it is drawn with.", "Its palette.",
            "Its priority: in front of the background or behind it.", "Flipped left to right.", "Flipped upside down.");
        // the column widths are 96-DPI values: Theme.Apply (at the end of the constructor) scales them once, so no second pass here
        Add(_list, 250, 366);
        Add(_layerLabel, 560, 344);
        Add(_layer, 560, 366);

        _list.Size = new Size(304, 8 * 9 * 3 + 40); // the columns add to 284: the list must hold them with its scrollbar
        _layer.Left = 560;
        _layer.Top = 366;
        _layer.Zoom = 2;

        _palCombo.SelectedIndexChanged += (_, _) => { _selPalette = _palCombo.SelectedIndex; SafeRefresh(); };
        _strip.PaletteClicked += p => { _palCombo.SelectedIndex = p; };
        // the hover reads only what the refresh copied (names, raw values): no core call on the UI thread outside the lock
        _strip.SwatchHover += i => _info.Text = i < 0 ? "" : $"{_palNames[i / _perPal]} colour {i % _perPal}: ${_raw[i]:X2}";
        _strip.Group = _perPal;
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
            var s = _sprites[i];
            e.Item = new ListViewItem(new[]
            {
                i.ToString("D2", CultureInfo.InvariantCulture), $"{s.RawX:X2}", $"{s.RawY:X2}", $"{s.Tile:X2}", PaletteLabel(s.Palette),
                s.BehindBackground ? "back" : "front", s.FlipX ? "H" : "", s.FlipY ? "V" : "",
            });
        };

        _grid.Overlay = g => DrawHighlight(g, true);
        _layer.Overlay = g => DrawHighlight(g, false);
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    void Add(Control c, int x, int y) { c.Location = new Point(x, y); Controls.Add(c); }

    int SpriteAt(int x, int y)
    {
        int cx = x / _cellW, cy = y / _cellH;
        int i = cy * _gridCols + cx;
        return cx < _gridCols && i < _sprites.Length ? i : -1;
    }

    void DrawHighlight(Graphics g, bool grid)
    {
        int s = _hoverSprite >= 0 ? _hoverSprite : _selSprite;
        if (s < 0 || s >= _sprites.Length) return;
        var info = _sprites[s];
        using var pen = new Pen(Color.Yellow, 0.5f);
        if (grid)
            g.DrawRectangle(pen, (s % _gridCols) * _cellW - 0.5f, (s / _gridCols) * _cellH - 0.5f, _cellW, _cellH);
        else
            g.DrawRectangle(pen, info.X - 0.5f, info.Y - 0.5f, info.Width, info.Height);
    }

    void UpdateSpriteInfo()
    {
        int s = _hoverSprite >= 0 ? _hoverSprite : _selSprite;
        if (s < 0 || s >= _sprites.Length) { _spriteInfo.Text = "Hover or click a sprite."; return; }
        var v = _sprites[s];
        _spriteInfo.Text = $"Sprite {s}: X={v.RawX} Y={v.RawY} tile=${v.Tile:X2} pal={v.Palette} " +
            $"{(v.BehindBackground ? "behind BG" : "in front")}{(v.FlipX ? " flipH" : "")}{(v.FlipY ? " flipV" : "")}  {v.Width}x{v.Height}{(v.Note is { } note ? "  " + note : "")}";
    }

    void TileHover(int sheet, int x, int y)
    {
        if (x < 0 || sheet >= _sheets.Length) { _info.Text = ""; return; }
        var info = _sheets[sheet];
        int tile = (y / 8) * info.Columns + x / 8;
        _info.Text = $"{info.Name}  tile ${tile:X2}  address ${info.BaseAddress + tile * info.BytesPerTile:X4}";
    }

    /// <summary>The core's name for a sprite's palette ("Sprite 1", "OBP0", "Object 3"); the number when the core has no such palette.</summary>
    string PaletteLabel(int palette) =>
        palette >= 0 && palette < _palNames.Length ? _palNames[palette] : palette.ToString(CultureInfo.InvariantCulture);

    /// <summary>The core's palette names, read under EmuLock (the names do not change while the system runs).</summary>
    string[] PaletteNames()
    {
        lock (Host.EmuLock)
        {
            var names = new string[_pal.PaletteCount];
            for (int i = 0; i < names.Length; i++) names[i] = _pal.PaletteName(i);
            return names;
        }
    }

    /// <summary>The viewer's copies of what the core shows: sprites, sheets, palette entries (no core state is read by the UI thread after this).</summary>
    protected override void RefreshView()
    {
        int n = _spr.SpriteCount;
        if (_sprites.Length != n)
        {
            _sprites = new SpriteInfo[n];
            _list.VirtualListSize = n;
        }
        if (_palNames.Length != _pal.PaletteCount) _palNames = PaletteNames();
        _perPal = _pal.ColorsPerPalette;
        int maxW = 8, maxH = 8;
        for (int i = 0; i < n; i++)
        {
            _spr.GetSprite(i, out _sprites[i]);
            maxW = Math.Max(maxW, _sprites[i].Width);
            maxH = Math.Max(maxH, _sprites[i].Height);
        }
        // cells as big as the largest sprite (up to MaxCell; larger ones drawn at half size), 16 columns for a big table
        _scaleDown = Math.Max(maxW, maxH) > MaxCell ? 2 : 1;
        _cellW = maxW / _scaleDown + 1;
        _cellH = maxH / _scaleDown + 1;
        _gridCols = n > 64 ? 16 : 8;
        _gridRows = (n + _gridCols - 1) / _gridCols;
        if (_grid.ImgH != _gridRows * _cellH || _grid.ImgW != _gridCols * _cellW)
        {
            _grid.SetImageSize(_gridCols * _cellW, _gridRows * _cellH);
            _grid.Zoom = _cellW <= 9 ? 3 : _cellW <= 17 ? 2 : 1;
            LayOutSprites();
        }
        if (_spriteBuf.Length < maxW * maxH) _spriteBuf = new uint[maxW * maxH];

        // palettes: the strip and the combo's selection
        for (int i = 0; i < _argb.Length; i++)
        {
            int p = i / _pal.ColorsPerPalette, c = i % _pal.ColorsPerPalette;
            _argb[i] = _pal.PaletteColor(p, c);
            _raw[i] = _pal.PaletteRawValue(p, c);
        }
        _strip.Update(_argb, _raw, _selPalette);

        // tile sheets, drawn with the palette chosen in the combo; with more than two, the two the panes picked
        int count = _til.TileSheetCount;
        int sheets = Math.Min(count, 2);
        if (_sheets.Length != sheets) _sheets = new TileSheetInfo[sheets];
        int first = Math.Min(_show0, count - 1), second = Math.Min(_show1, count - 1);
        if (sheets > 0) _til.GetTileSheet(first, out _sheets[0]);
        if (sheets > 1) _til.GetTileSheet(second, out _sheets[1]);
        _pt1.Visible = sheets > 1;
        _pt1Label.Visible = sheets == 2;
        if (sheets > 0) { _pt0Label.Text = _sheets[0].Name; SizeSheet(_pt0, _sheets[0]); _til.RenderTileSheet(first, _selPalette, Pixels(_pt0)); _pt0.Flush(); }
        if (sheets > 1) { _pt1Label.Text = _sheets[1].Name; SizeSheet(_pt1, _sheets[1]); _til.RenderTileSheet(second, _selPalette, Pixels(_pt1)); _pt1.Flush(); }

        // sprite grid: each sprite as it draws, on the dark background
        var gp = Pixels(_grid);
        gp.Fill(0xFF202028);
        for (int i = 0; i < n; i++)
        {
            var v = _sprites[i];
            _spr.RenderSprite(i, _spriteBuf.AsSpan(0, v.Width * v.Height));
            Blit(gp, _grid.ImgW, _grid.ImgH, (i % _gridCols) * _cellW, (i / _gridCols) * _cellH, v.Width, v.Height, _scaleDown);
        }
        _grid.Flush();

        // sprite layer: the sprites from the last to the first over a checker the size of the screen
        int fw = Math.Max(1, Core.FrameWidth), fh = Math.Max(1, Core.FrameHeight);
        if (_layer.ImgW != fw || _layer.ImgH != fh) _layer.SetImageSize(fw, fh);
        if (_checkW != fw || _checkH != fh) MakeChecker(fw, fh);
        var lp = Pixels(_layer);
        _checker.AsSpan().CopyTo(lp);
        for (int i = n - 1; i >= 0; i--)
        {
            var v = _sprites[i];
            _spr.RenderSprite(i, _spriteBuf.AsSpan(0, v.Width * v.Height));
            Blit(Pixels(_layer), fw, fh, v.X, v.Y, v.Width, v.Height);
        }
        _layer.Flush();
        if (_hoverSprite < 0) UpdateSpriteInfo();
        _list.Invalidate();
    }

    void SizeSheet(PixelView view, TileSheetInfo info)
    {
        int w = info.Columns * 8, h = info.Rows * 8;
        if (view.ImgW != w || view.ImgH != h) view.SetImageSize(w, h);
        view.Zoom = h * 2 > 256 ? 1 : 2; // a 16-row sheet at 2x (the NES's pattern tables); taller sheets (the Game Boy's 24 rows) at 1x to keep the layout
    }

    /// <summary>The viewer's int buffer as the uint pixels the core writes (same size, same bits).</summary>
    static Span<uint> Pixels(PixelView view) => MemoryMarshal.Cast<int, uint>(view.Pixels.AsSpan());

    void MakeChecker(int w, int h)
    {
        _checker = new uint[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                _checker[y * w + x] = ((x >> 3) + (y >> 3) & 1) == 0 ? 0xFF303038u : 0xFF282830u;
        _checkW = w; _checkH = h;
    }

    /// <summary>Places the sprite table and the sprite layer to the right of the grid, whose width follows the sprite sizes.</summary>
    void LayOutSprites()
    {
        int gap = LogicalToDeviceUnits(12);
        _list.Left = Math.Max(_grid.Right + gap, LogicalToDeviceUnits(250)); // the NES and Game Boy keep their layout
        _layer.Left = Math.Max(_list.Right + gap, LogicalToDeviceUnits(560));
        _layerLabel.Left = _layer.Left;
        _tableLabel.Left = _list.Left;
    }

    /// <summary>Copies the sprite last rendered into <see cref="_spriteBuf"/> into an image, every <paramref name="step"/>th pixel
    /// (2: half size); 0 is transparent.</summary>
    void Blit(Span<uint> dst, int dw, int dh, int dx, int dy, int sw, int sh, int step = 1)
    {
        for (int row = 0; row < sh; row += step)
        {
            int py = dy + row / step;
            if ((uint)py >= (uint)dh) continue;
            for (int c = 0; c < sw; c += step)
            {
                int px = dx + c / step;
                if ((uint)px >= (uint)dw) continue;
                uint v = _spriteBuf[row * sw + c];
                if (v != 0) dst[py * dw + px] = v;
            }
        }
    }

    /// <summary>Two rows of 16 palette swatches (BG, sprite) with hex labels.</summary>
    sealed class PaletteStrip : Control
    {
        int[] _argb = Array.Empty<int>();
        int[] _raw = Array.Empty<int>();
        int _sel;
        public int Group = 4;
        public event Action<int>? PaletteClicked;
        public event Action<int>? SwatchHover;
        public PaletteStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Font = new Font("Consolas", 8f);
        }
        public void Update(uint[] argb, int[] raw, int sel)
        {
            // the buffers are kept while the palette's size holds: a refresh allocates nothing
            if (_argb.Length != argb.Length) { _argb = new int[argb.Length]; _raw = new int[raw.Length]; }
            for (int i = 0; i < argb.Length; i++) _argb[i] = unchecked((int)argb[i]);
            raw.AsSpan().CopyTo(_raw);
            _sel = sel;
            Invalidate();
        }

        public int Cols = 16, CellSize = 26;
        int Cell => LogicalToDeviceUnits(CellSize);
        int Hit(Point p) { int k = Cell, c = p.X / k, r = p.Y / k; int i = r * Cols + c; return c < Cols && i < _argb.Length ? i : -1; }
        protected override void OnMouseDown(MouseEventArgs e) { int i = Hit(e.Location); if (i >= 0) PaletteClicked?.Invoke(i / Group); }
        protected override void OnMouseMove(MouseEventArgs e) { SwatchHover?.Invoke(Hit(e.Location)); }
        protected override void OnMouseLeave(EventArgs e) { SwatchHover?.Invoke(-1); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            int k = Cell, sw = k - 2;
            for (int i = 0; i < _argb.Length; i++)
            {
                int x = (i % Cols) * k, y = (i / Cols) * k;
                int rgb = _argb[i];
                using (var b = new SolidBrush(Color.FromArgb(rgb | unchecked((int)0xFF000000)))) g.FillRectangle(b, x + 1, y + 1, sw, sw);
                int lum = ((rgb >> 16 & 255) * 3 + (rgb >> 8 & 255) * 6 + (rgb & 255)) / 10;
                if (CellSize < 26) continue; // small swatches: the value is in the hover
                TextRenderer.DrawText(g, _raw[i].ToString("X2", CultureInfo.InvariantCulture), Font, new Point(x + LogicalToDeviceUnits(4), y + LogicalToDeviceUnits(7)), lum > 110 ? Color.Black : Color.White,
                    TextFormatFlags.NoPadding);
            }
            using var pen = new Pen(Color.Red, LogicalToDeviceUnits(2));
            int first = _sel * Group;
            g.DrawRectangle(pen, (first % Cols) * k + 1, (first / Cols) * k + 1, Group * k - 2, sw);
        }
    }
}
