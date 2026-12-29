using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NesCore.Inspect;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Debug > Nametable (background) viewer: the background layers of a core that implements <see cref="ILayerInspector"/> (the
/// NES's four nametables, the Game Boy's background and window, the Super NES's layers), with the tile and attribute grids,
/// the scroll viewport and the map position under the pointer, as the Windows app's.
/// </summary>
sealed class LayersViewerWindow : ViewerWindow
{
    readonly ILayerInspector _layers;
    readonly PixelCanvas _view = new(512, 480, 1);
    readonly ComboBox _zoom, _layer;
    readonly CheckBox _tileGrid, _attrGrid, _viewport;
    readonly TextBlock _info = new() { Margin = new Thickness(8, 4), MinHeight = 36, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _note = new() { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Thickness(12, 0) };
    LayerInfo _shown;
    bool _renaming;

    public LayersViewerWindow(EmulatorHost host) : base(host, "Nametable Viewer", 820, 660)
    {
        _layers = (ILayerInspector)InspectTarget.Of(host.Core)!;
        _zoom = Choice(["1x", "2x"], ViewerTexts.ZoomTip, 70);
        List<string> names;
        lock (host.EmuLock) names = [.. Enumerable.Range(0, _layers.LayerCount).Select(LayerName)];
        _layer = Choice(names, ViewerTexts.LayerTip, 170);
        _tileGrid = Tick("Tile grid", ViewerTexts.TileGridTip);
        _attrGrid = Tick("Attribute grid", ViewerTexts.AttributeGridTip);
        _viewport = Tick("Scroll viewport", ViewerTexts.ViewportTip);
        _viewport.IsChecked = true;
        _zoom.SelectionChanged += (_, _) => _view.Zoom = _zoom.SelectedIndex + 1;
        _layer.SelectionChanged += (_, _) => { if (!_renaming) SafeRefresh(); };
        foreach (var c in new[] { _tileGrid, _attrGrid, _viewport }) c.IsCheckedChanged += (_, _) => _view.InvalidateVisual();
        _view.Overlay = DrawOverlay;
        _view.PixelHover += OnHover;
        ToolTip.SetTip(_view, "The map; the red box is the part the screen shows.");
        var top = names.Count > 1 ? Row(Lbl("Zoom"), _zoom, Lbl("Layer"), _layer, _tileGrid, _attrGrid, _viewport, _note)
            : Row(Lbl("Zoom"), _zoom, _tileGrid, _attrGrid, _viewport, _note);
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_info, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(_info);
        dock.Children.Add(new ScrollViewer { Content = _view, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Content = dock;
    }

    string LayerName(int i)
    {
        _layers.GetLayer(i, out var info);
        return info.Name;
    }

    int Layer => Math.Max(0, _layer.SelectedIndex);

    void DrawOverlay(DrawingContext g)
    {
        int mw = _shown.MapWidth, mh = _shown.MapHeight;
        if (mw <= 0) return;
        double w = 1.0 / _view.Zoom;
        if (_tileGrid.IsChecked == true)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), w);
            for (int x = 0; x <= mw; x += 8) g.DrawLine(pen, new Point(x, 0), new Point(x, mh));
            for (int y = 0; y <= mh; y += 8) g.DrawLine(pen, new Point(0, y), new Point(mw, y));
        }
        if (_attrGrid.IsChecked == true && _shown.AttributeBlock > 0)
        {
            int b = _shown.AttributeBlock;
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(160, 0, 200, 255)), w);
            for (int x = 0; x <= mw; x += b) g.DrawLine(pen, new Point(x, 0), new Point(x, mh));
            for (int y = 0; y <= mh; y += b) g.DrawLine(pen, new Point(0, y), new Point(mw, y));
        }
        if (_viewport.IsChecked == true)
        {
            var pen = new Pen(Brushes.Red, Math.Max(w, 1.5 / _view.Zoom));
            // the viewport wraps around the map's edges: drawn four times
            foreach (int ox in new[] { 0, -mw })
                foreach (int oy in new[] { 0, -mh })
                    g.DrawRectangle(null, pen, new Rect(_shown.ScrollX + ox, _shown.ScrollY + oy, _shown.ViewWidth - 1, _shown.ViewHeight - 1));
        }
    }

    void OnHover(int x, int y)
    {
        if (x < 0) { _info.Text = ""; return; }
        string text;
        lock (Host.EmuLock) text = _layers.DescribeMapPosition(Layer, x, y);
        _info.Text = text;
    }

    protected override void RefreshView()
    {
        int li = Layer;
        _layers.GetLayer(li, out _shown);
        _view.SetSize(_shown.MapWidth, _shown.MapHeight);
        _layers.RenderLayer(li, _view.Pixels);
        _view.Flush();
        _note.Text = _shown.Note ?? "";
        // a Super NES mode change renames its layers
        if (_layer.ItemsSource is List<string> names)
        {
            bool renamed = false;
            for (int i = 0; i < names.Count && i < _layers.LayerCount; i++)
            {
                string now = LayerName(i);
                if (names[i] != now) { names[i] = now; renamed = true; }
            }
            if (renamed)
            {
                _renaming = true;
                _layer.ItemsSource = names.ToList();
                _layer.SelectedIndex = li;
                _renaming = false;
            }
        }
    }

    // ---- the selftest's handles
    internal PixelCanvas View => _view;
    internal LayerInfo Shown => _shown;
    internal string InfoText => _info.Text ?? "";
    internal void TestHover(int x, int y) => OnHover(x, y);
}
