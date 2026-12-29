using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NesCore.Inspect;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Debug > Pattern tables and sprites: the tile sheets of a core that implements the viewer interfaces (NesCore.Inspect),
/// drawn with the palette picked, its palettes, its sprite table as a grid and a list, and the sprites on a screen-sized
/// layer, as the Windows app's. A hover names the tile, the colour or the sprite under the pointer.
/// </summary>
sealed class TilesWindow : ViewerWindow
{
    const int MaxCell = 32; // a sprite larger than this is drawn at half size in its grid cell
    readonly ISpriteInspector _spr;
    readonly ITileInspector _til;
    readonly IPaletteInspector _pal;
    readonly PixelCanvas _sheet0 = new(128, 128, 2), _sheet1 = new(128, 128, 2), _strip = new(16, 4, 20), _grid = new(72, 72, 3), _layer = new(256, 240, 2);
    readonly ComboBox _palette, _pick0, _pick1;
    readonly TextBlock _name0 = new(), _name1 = new();
    readonly TextBlock _info = new() { Margin = new Thickness(6, 2) }, _spriteInfo = new() { Margin = new Thickness(6, 2) };
    readonly TextTable _list;
    SpriteInfo[] _sprites = [];
    TileSheetInfo[] _sheets = [new(), new()];
    string[] _palNames = [];
    int[] _raw = [];
    uint[] _spriteBuf = new uint[8 * 16];
    int _perPal = 4, _cols = 16, _cellW = 9, _cellH = 9, _gridCols = 8, _scaleDown = 1, _hover = -1, _selected = -1;

    public TilesWindow(EmulatorHost host) : base(host, "Pattern Tables & Sprites", 1120, 860)
    {
        var target = InspectTarget.Of(host.Core);
        _spr = (ISpriteInspector)target!;
        _til = (ITileInspector)target!;
        _pal = (IPaletteInspector)target!;
        _list = new TextTable([.. ViewerTexts.SpriteColumns.Select(c => (c.Header, c.Width * 1.3, c.Tip))]) { RowCount = () => _sprites.Length, Width = 420, Height = 260 };
        _list.Cell = (r, c) => r < _sprites.Length ? ViewerTexts.SpriteCell(r, _sprites[r], c, PaletteLabel(_sprites[r].Palette)) : "";
        _list.SelectionChanged += () => { _selected = _list.Current; SpriteLine(); };

        int sheets;
        lock (host.EmuLock)
        {
            sheets = _til.TileSheetCount;
            _palNames = [.. Enumerable.Range(0, _pal.PaletteCount).Select(_pal.PaletteName)];
            _perPal = _pal.ColorsPerPalette;
        }
        _palette = Choice(_palNames, ViewerTexts.PaletteTip, 150);
        var sheetNames = new List<string>();
        lock (host.EmuLock) for (int s = 0; s < sheets; s++) { _til.GetTileSheet(s, out var info); sheetNames.Add(info.Name); }
        _pick0 = Choice(sheetNames, ViewerTexts.SheetTip, 260);
        _pick1 = Choice(sheetNames, ViewerTexts.SheetTip, 260);
        if (sheets > 1) _pick1.SelectedIndex = 1;
        _pick0.IsVisible = _pick1.IsVisible = sheets > 2; // two sheets: each pane has its own; more: each pane picks
        _pick1.IsVisible &= sheets > 1;
        _palette.SelectionChanged += (_, _) => SafeRefresh();
        _pick0.SelectionChanged += (_, _) => SafeRefresh();
        _pick1.SelectionChanged += (_, _) => SafeRefresh();

        int entries = _palNames.Length * _perPal;
        _cols = entries > 256 ? 32 : 16;
        _strip.Zoom = entries > 64 ? 12 : 22;
        _strip.SetSize(_cols, Math.Max(1, (entries + _cols - 1) / _cols));
        _strip.PixelHover += (x, y) => { int i = y * _cols + x; _info.Text = x < 0 || i >= _raw.Length ? "" : ViewerTexts.SwatchLine(_palNames[i / _perPal], i % _perPal, _raw[i]); };
        _strip.PixelClick += (x, y) => { int p = (y * _cols + x) / _perPal; if (p < _palNames.Length) _palette.SelectedIndex = p; };
        ToolTip.SetTip(_strip, "The palettes; click one to draw the tiles with it.");
        _sheet0.PixelHover += (x, y) => TileHover(0, x, y);
        _sheet1.PixelHover += (x, y) => TileHover(1, x, y);
        ToolTip.SetTip(_sheet0, "The tiles of this tile memory.");
        ToolTip.SetTip(_sheet1, "The tiles of this tile memory.");
        _grid.PixelHover += (x, y) => { _hover = x < 0 ? -1 : SpriteAt(x, y); SpriteLine(); };
        _grid.PixelClick += (x, y) => { _selected = SpriteAt(x, y); if (_selected >= 0) _list.Select(_selected); SpriteLine(); };
        ToolTip.SetTip(_grid, "Every entry of the sprite table, as it draws.");
        ToolTip.SetTip(_layer, "The sprites where they are on the screen, the first in front.");
        _grid.Overlay = g => Highlight(g, true);
        _layer.Overlay = g => Highlight(g, false);

        var sheetsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(6) };
        sheetsRow.Children.Add(Column(_name0, _pick0, _sheet0));
        sheetsRow.Children.Add(Column(_name1, _pick1, _sheet1));
        sheetsRow.Children.Add(Column(Row(Lbl("Palette"), _palette), _strip));
        var spritesRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(6) };
        spritesRow.Children.Add(Column(new TextBlock { Text = "Sprites (OAM)" }, _grid));
        spritesRow.Children.Add(Column(new TextBlock { Text = "Sprite table" }, _list));
        spritesRow.Children.Add(Column(new TextBlock { Text = "Sprite layer" }, _layer));
        var all = new StackPanel();
        all.Children.Add(sheetsRow);
        all.Children.Add(_info);
        all.Children.Add(_spriteInfo);
        all.Children.Add(spritesRow);
        Content = new ScrollViewer { Content = all, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        SpriteLine();
    }

    static StackPanel Column(params Control[] items)
    {
        var p = new StackPanel { Spacing = 4 };
        foreach (var c in items) p.Children.Add(c);
        return p;
    }

    string PaletteLabel(int palette) => palette >= 0 && palette < _palNames.Length ? _palNames[palette] : palette.ToString(System.Globalization.CultureInfo.InvariantCulture);

    void TileHover(int pane, int x, int y) => _info.Text = x < 0 ? "" : ViewerTexts.TileLine(_sheets[pane], x, y);

    int SpriteAt(int x, int y)
    {
        int i = (y / _cellH) * _gridCols + x / _cellW;
        return i >= 0 && i < _sprites.Length ? i : -1;
    }

    void SpriteLine()
    {
        int s = _hover >= 0 ? _hover : _selected;
        _spriteInfo.Text = s < 0 || s >= _sprites.Length ? ViewerTexts.NoSprite : ViewerTexts.SpriteLine(s, _sprites[s]);
        _grid.InvalidateVisual();
        _layer.InvalidateVisual();
    }

    void Highlight(DrawingContext g, bool inGrid)
    {
        int s = _hover >= 0 ? _hover : _selected;
        if (s < 0 || s >= _sprites.Length) return;
        var v = _sprites[s];
        var pen = new Pen(new SolidColorBrush(Color.FromUInt32(Brand.Cyan)), 1.0 / (inGrid ? _grid.Zoom : _layer.Zoom));
        var r = inGrid ? new Rect((s % _gridCols) * _cellW, (s / _gridCols) * _cellH, _cellW - 1, _cellH - 1) : new Rect(v.X, v.Y, v.Width, v.Height);
        g.DrawRectangle(null, pen, r);
    }

    /// <summary>Copies a rendered sprite into a picture (transparent pixels left alone), at half size when <paramref name="down"/> is 2.</summary>
    void Blit(uint[] dest, int dw, int dh, int x0, int y0, int w, int h, int down = 1)
    {
        for (int y = 0; y < h; y += down)
            for (int x = 0; x < w; x += down)
            {
                uint c = _spriteBuf[y * w + x];
                int dx = x0 + x / down, dy = y0 + y / down;
                if (c != 0 && dx >= 0 && dy >= 0 && dx < dw && dy < dh) dest[dy * dw + dx] = c;
            }
    }

    static void Size(PixelCanvas view, in TileSheetInfo info)
    {
        view.SetSize(info.Columns * 8, info.Rows * 8);
        view.Zoom = info.Rows * 8 * 2 > 256 ? 1 : 2;
    }

    protected override void RefreshView()
    {
        int n = _spr.SpriteCount;
        if (_sprites.Length != n) _sprites = new SpriteInfo[n];
        int maxW = 8, maxH = 8;
        for (int i = 0; i < n; i++)
        {
            _spr.GetSprite(i, out _sprites[i]);
            maxW = Math.Max(maxW, _sprites[i].Width);
            maxH = Math.Max(maxH, _sprites[i].Height);
        }
        _scaleDown = Math.Max(maxW, maxH) > MaxCell ? 2 : 1;
        _cellW = maxW / _scaleDown + 1;
        _cellH = maxH / _scaleDown + 1;
        _gridCols = n > 64 ? 16 : 8;
        int rows = Math.Max(1, (n + _gridCols - 1) / _gridCols);
        _grid.SetSize(_gridCols * _cellW, rows * _cellH);
        _grid.Zoom = _cellW <= 9 ? 3 : _cellW <= 17 ? 2 : 1;
        if (_spriteBuf.Length < maxW * maxH) _spriteBuf = new uint[maxW * maxH];

        // the palettes: the strip (one cell per entry) and their raw values for the hover
        int entries = _pal.PaletteCount * _pal.ColorsPerPalette;
        if (_raw.Length != entries) _raw = new int[entries];
        Array.Fill(_strip.Pixels, 0xFF000000u);
        for (int i = 0; i < entries && i < _strip.Pixels.Length; i++)
        {
            int p = i / _pal.ColorsPerPalette, c = i % _pal.ColorsPerPalette;
            _strip.Pixels[i] = _pal.PaletteColor(p, c) | 0xFF000000u;
            _raw[i] = _pal.PaletteRawValue(p, c);
        }
        _strip.Flush();

        int palette = Math.Max(0, _palette.SelectedIndex);
        int count = _til.TileSheetCount;
        int first = Math.Clamp(_pick0.SelectedIndex, 0, Math.Max(0, count - 1)), second = Math.Clamp(_pick1.SelectedIndex, 0, Math.Max(0, count - 1));
        if (count > 0)
        {
            _til.GetTileSheet(first, out _sheets[0]);
            _name0.Text = _sheets[0].Name;
            Size(_sheet0, _sheets[0]);
            _til.RenderTileSheet(first, palette, _sheet0.Pixels);
            _sheet0.Flush();
        }
        _sheet1.IsVisible = _name1.IsVisible = count > 1;
        if (count > 1)
        {
            _til.GetTileSheet(second, out _sheets[1]);
            _name1.Text = _sheets[1].Name;
            Size(_sheet1, _sheets[1]);
            _til.RenderTileSheet(second, palette, _sheet1.Pixels);
            _sheet1.Flush();
        }

        // the sprite grid: each entry as it draws, on a dark ground
        Array.Fill(_grid.Pixels, 0xFF202028u);
        for (int i = 0; i < n; i++)
        {
            var v = _sprites[i];
            _spr.RenderSprite(i, _spriteBuf.AsSpan(0, v.Width * v.Height));
            Blit(_grid.Pixels, _grid.ImageWidth, _grid.ImageHeight, (i % _gridCols) * _cellW, (i / _gridCols) * _cellH, v.Width, v.Height, _scaleDown);
        }
        _grid.Flush();

        // the sprite layer: the last entry first, so the first is in front, over a checker the size of the screen
        int fw = Math.Max(1, Host.Core.FrameWidth), fh = Math.Max(1, Host.Core.FrameHeight);
        _layer.SetSize(fw, fh);
        var lp = _layer.Pixels;
        for (int y = 0; y < fh; y++)
            for (int x = 0; x < fw; x++) lp[y * fw + x] = ((x >> 3) + (y >> 3) & 1) == 0 ? 0xFF1A1A22u : 0xFF24242Eu;
        for (int i = n - 1; i >= 0; i--)
        {
            var v = _sprites[i];
            _spr.RenderSprite(i, _spriteBuf.AsSpan(0, v.Width * v.Height));
            Blit(lp, fw, fh, v.X, v.Y, v.Width, v.Height);
        }
        _layer.Flush();
        _list.Refresh();
        if (_hover < 0) SpriteLine();
    }

    // ---- the selftest's handles
    internal int Sprites => _sprites.Length;
    internal PixelCanvas Sheet0 => _sheet0;
    internal PixelCanvas Strip => _strip;
    internal PixelCanvas Layer => _layer;
    internal string SpriteText => _spriteInfo.Text ?? "";
    internal void TestSelect(int sprite) { _selected = sprite; _list.Select(sprite); SpriteLine(); }
}
