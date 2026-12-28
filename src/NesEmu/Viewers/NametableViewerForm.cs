using NesCore.Inspect;
using NesEmu.Controls;
using System.Runtime.InteropServices;

namespace NesEmu.Viewers;

/// <summary>
/// The background layers of any core that implements <see cref="ILayerInspector"/>: the whole map (the NES's four nametables, the
/// Game Boy's background and window), the scroll viewport, and the tile and attribute grids where the layer has them.
/// </summary>
public sealed class NametableViewerForm : ViewerForm
{
    readonly ILayerInspector _layers;
    readonly PixelView _view = new(512, 480, 1);
    readonly CheckBox _tileGrid = new() { Text = "Tile grid", AutoSize = true };
    readonly CheckBox _attrGrid = new() { Text = "Attribute grid", AutoSize = true };
    readonly CheckBox _viewport = new() { Text = "Scroll viewport", AutoSize = true, Checked = true };
    readonly ComboBox _zoom = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 60 };
    readonly ComboBox _layer = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    readonly Label _info = new() { AutoSize = false, Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(4, 2, 4, 2) };
    readonly Label _mirror = new() { AutoSize = true, Margin = new Padding(12, 6, 3, 0) };
    readonly Panel _scroll = new() { Dock = DockStyle.Fill, AutoScroll = true };

    readonly ToolTip _tips = Tips.Track(new ToolTip());
    LayerInfo _info0;
    bool _renaming; // the layer names are being brought up to date (a Super NES mode change renames its layers)

    public NametableViewerForm(EmulatorHost host) : base(host, "Nametable Viewer")
    {
        _layers = (ILayerInspector)host.Core;
        Disposed += (_, _) => _tips.Dispose(); // the window's one ToolTip
        ClientSize = new Size(800, 640);
        _tips.SetToolTip(_zoom, "Draw the map at its own size or twice it.");
        _tips.SetToolTip(_layer, "Which background layer the map shows, on systems with more than one.");
        _tips.SetToolTip(_tileGrid, "Lines between the tiles.");
        _tips.SetToolTip(_attrGrid, "Lines around each block that shares one palette.");
        _tips.SetToolTip(_viewport, "Outline the part of the map the screen shows at its scroll position.");
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(4, 6, 0, 0), WrapContents = false };
        _zoom.Items.AddRange(new object[] { "1x", "2x" });
        _zoom.SelectedIndex = 0;
        lock (host.EmuLock) for (int i = 0; i < _layers.LayerCount; i++) _layer.Items.Add(LayerName(i));
        _layer.SelectedIndex = 0;
        top.Controls.Add(new Label { Text = "Zoom", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
        top.Controls.Add(_zoom);
        if (_layers.LayerCount > 1) { top.Controls.Add(new Label { Text = "Layer", AutoSize = true, Margin = new Padding(12, 6, 3, 0) }); top.Controls.Add(_layer); }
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
        _layer.SelectedIndexChanged += (_, _) => { if (!_renaming) SafeRefresh(); };
        _tileGrid.CheckedChanged += (_, _) => _view.Invalidate();
        _attrGrid.CheckedChanged += (_, _) => _view.Invalidate();
        _viewport.CheckedChanged += (_, _) => _view.Invalidate();
        _view.Overlay = DrawOverlay;
        _view.PixelHover += OnHover;
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    string LayerName(int i)
    {
        _layers.GetLayer(i, out var info);
        return info.Name;
    }

    void DrawOverlay(Graphics g)
    {
        int mw = _info0.MapWidth, mh = _info0.MapHeight;
        if (mw <= 0) return;
        float w = 1f / _view.PixelScale;
        if (_tileGrid.Checked)
        {
            using var pen = new Pen(Color.FromArgb(70, 255, 255, 255), w);
            for (int x = 0; x <= mw; x += 8) g.DrawLine(pen, x, 0, x, mh);
            for (int y = 0; y <= mh; y += 8) g.DrawLine(pen, 0, y, mw, y);
        }
        if (_attrGrid.Checked && _info0.AttributeBlock > 0)
        {
            int b = _info0.AttributeBlock;
            using var pen = new Pen(Color.FromArgb(160, 0, 200, 255), w);
            for (int x = 0; x <= mw; x += b) g.DrawLine(pen, x, 0, x, mh);
            for (int y = 0; y <= mh; y += b) g.DrawLine(pen, 0, y, mw, y);
        }
        if (_viewport.Checked)
        {
            using var pen = new Pen(Color.Red, Math.Max(w, 1.5f / _view.PixelScale));
            foreach (int ox in new[] { 0, -mw })
                foreach (int oy in new[] { 0, -mh })
                    g.DrawRectangle(pen, _info0.ScrollX + ox, _info0.ScrollY + oy, _info0.ViewWidth - 1, _info0.ViewHeight - 1);
        }
    }

    void OnHover(int x, int y)
    {
        if (x < 0) { _info.Text = ""; return; }
        string text;
        lock (Host.EmuLock) text = _layers.DescribeMapPosition(Math.Max(0, _layer.SelectedIndex), x, y);
        _info.Text = text; // the label is set after the lock is let go: the core is read under it only
    }

    protected override void RefreshView()
    {
        int li = Math.Max(0, _layer.SelectedIndex);
        _layers.GetLayer(li, out _info0);
        if (_view.ImgW != _info0.MapWidth || _view.ImgH != _info0.MapHeight) _view.SetImageSize(_info0.MapWidth, _info0.MapHeight);
        _layers.RenderLayer(li, MemoryMarshal.Cast<int, uint>(_view.Pixels.AsSpan()));
        _view.Flush();
        _mirror.Text = _info0.Note ?? "";
        _renaming = true;
        try
        {
            for (int i = 0; i < _layer.Items.Count && i < _layers.LayerCount; i++)
            {
                _layers.GetLayer(i, out var other);
                if (_layer.Items[i] as string != other.Name) _layer.Items[i] = other.Name;
            }
        }
        finally { _renaming = false; }
    }
}
