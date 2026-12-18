using NesCore;
using NesEmu.Controls;
using System.Globalization;

namespace NesEmu.Viewers;

public sealed class NametableViewerForm : ViewerForm
{
    readonly PixelView _view = new(512, 480, 1);
    readonly CheckBox _tileGrid = new() { Text = "Tile grid", AutoSize = true };
    readonly CheckBox _attrGrid = new() { Text = "Attribute grid", AutoSize = true };
    readonly CheckBox _viewport = new() { Text = "Scroll viewport", AutoSize = true, Checked = true };
    readonly ComboBox _zoom = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 60 };
    readonly Label _info = new() { AutoSize = false, Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(4, 2, 4, 2) };
    readonly Label _mirror = new() { AutoSize = true, Margin = new Padding(12, 6, 3, 0) };
    readonly Panel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true };

    readonly byte[] _chr = new byte[0x2000];
    readonly byte[][] _nt = { new byte[0x400], new byte[0x400], new byte[0x400], new byte[0x400] };
    readonly int[] _sysPal = new int[64];
    readonly int[] _bgPal = new int[16];
    int _scrollX, _scrollY, _bgBase;

    public NametableViewerForm(EmulatorHost host) : base(host, "Nametable Viewer")
    {
        ClientSize = new Size(800, 640);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(4, 6, 0, 0), WrapContents = false };
        _zoom.Items.AddRange(new object[] { "1x", "2x" });
        _zoom.SelectedIndex = 0;
        top.Controls.Add(new Label { Text = "Zoom:", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
        top.Controls.Add(_zoom);
        top.Controls.Add(_tileGrid);
        top.Controls.Add(_attrGrid);
        top.Controls.Add(_viewport);
        top.Controls.Add(_mirror);
        foreach (var c in new Control[] { _tileGrid, _attrGrid, _viewport }) c.Margin = new Padding(8, 5, 0, 0);

        _scroll.Controls.Add(_view);
        Controls.Add(_scroll);
        Controls.Add(_info);
        Controls.Add(top);

        _zoom.SelectedIndexChanged += (_, _) => _view.Zoom = _zoom.SelectedIndex + 1;
        _tileGrid.CheckedChanged += (_, _) => _view.Invalidate();
        _attrGrid.CheckedChanged += (_, _) => _view.Invalidate();
        _viewport.CheckedChanged += (_, _) => _view.Invalidate();
        _view.Overlay = DrawOverlay;
        _view.PixelHover += OnHover;
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    void DrawOverlay(Graphics g)
    {
        float w = 1f / _view.PixelScale;
        if (_tileGrid.Checked)
        {
            using var pen = new Pen(Color.FromArgb(70, 255, 255, 255), w);
            for (int x = 0; x <= 512; x += 8) g.DrawLine(pen, x, 0, x, 480);
            for (int y = 0; y <= 480; y += 8) g.DrawLine(pen, 0, y, 512, y);
        }
        if (_attrGrid.Checked)
        {
            using var pen = new Pen(Color.FromArgb(160, 0, 200, 255), w);
            for (int x = 0; x <= 512; x += 32) g.DrawLine(pen, x, 0, x, 480);
            for (int y = 0; y <= 480; y += 32) g.DrawLine(pen, 0, y, 512, y);
        }
        if (_viewport.Checked)
        {
            using var pen = new Pen(Color.Red, Math.Max(w, 1.5f / _view.PixelScale));
            foreach (int ox in new[] { 0, -512 })
                foreach (int oy in new[] { 0, -480 })
                    g.DrawRectangle(pen, _scrollX + ox, _scrollY + oy, 255, 239);
        }
    }

    void OnHover(int x, int y)
    {
        if (x < 0) { _info.Text = ""; return; }
        int ntIdx = (y / 240 >= 1 ? 2 : 0) + (x / 256 >= 1 ? 1 : 0);
        // tile rows are 8px so 240px = 30 tiles per nametable
        int tx = (x % 256) / 8, ty = (y % 240) / 8;
        int addr = 0x2000 + ntIdx * 0x400 + ty * 32 + tx;
        int tile = _nt[ntIdx][ty * 32 + tx];
        int attr = _nt[ntIdx][0x3C0 + (ty / 4) * 8 + tx / 4];
        int shift = ((ty & 2) << 1) | (tx & 2);
        int pal = (attr >> shift) & 3;
        _info.Text = $"Nametable {ntIdx} (${0x2000 + ntIdx * 0x400:X4})  tile ({tx},{ty})  address ${addr:X4}\r\n" +
                     $"tile index ${tile:X2}  attribute ${attr:X2} @ ${0x2000 + ntIdx * 0x400 + 0x3C0 + (ty / 4) * 8 + tx / 4:X4}  BG palette {pal}";
    }

    protected override void RefreshView()
    {
        var ppu = Nes.Ppu;
        if (!Nes.IsLoaded) { Array.Clear(_view.Pixels); _view.Flush(); _mirror.Text = ""; return; }
        for (int i = 0; i < 64; i++) _sysPal[i] = (int)(ppu.Colorize(i) | 0xFF000000u);
        for (int i = 0; i < 16; i++) _bgPal[i] = _sysPal[ppu.PaletteRam[Ppu.PaletteIndex((ushort)(0x3F00 + i))] & 0x3F];
        _bgBase = (ppu.Ctrl & 0x10) != 0 ? 0x1000 : 0;
        for (int a = 0; a < 0x1000; a++) _chr[_bgBase + a] = ppu.PeekVram((ushort)(_bgBase + a));
        for (int n = 0; n < 4; n++)
            for (int a = 0; a < 0x400; a++) _nt[n][a] = ppu.PeekVram((ushort)(0x2000 + n * 0x400 + a));

        _scrollX = ppu.FrameScrollX;
        _scrollY = ppu.FrameScrollY;

        var px = _view.Pixels;
        for (int n = 0; n < 4; n++)
        {
            int ox = (n & 1) * 256, oy = (n >> 1) * 240;
            var nt = _nt[n];
            for (int ty = 0; ty < 30; ty++)
                for (int tx = 0; tx < 32; tx++)
                {
                    int tile = nt[ty * 32 + tx];
                    int attr = nt[0x3C0 + (ty >> 2) * 8 + (tx >> 2)];
                    int pal = (attr >> (((ty & 2) << 1) | (tx & 2))) & 3;
                    int pbase = pal * 4;
                    int cb = _bgBase + tile * 16;
                    for (int r = 0; r < 8; r++)
                    {
                        int lo = _chr[cb + r], hi = _chr[cb + r + 8];
                        int o = (oy + ty * 8 + r) * 512 + ox + tx * 8;
                        for (int c = 0; c < 8; c++)
                        {
                            int bit = 7 - c;
                            int v = ((lo >> bit) & 1) | (((hi >> bit) & 1) << 1);
                            px[o + c] = _bgPal[v == 0 ? 0 : pbase + v];
                        }
                    }
                }
            // Attribute-table area rows 30..: not displayed
        }
        _view.Flush();
        _mirror.Text = "Mirroring: " + Nes.Mapper.Mirroring + "   BG pattern table: $" + _bgBase.ToString("X4", CultureInfo.InvariantCulture);
    }
}
