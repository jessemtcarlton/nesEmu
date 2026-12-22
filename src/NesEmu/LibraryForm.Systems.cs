using System.Drawing.Imaging;
using NesCore.Library;
using NesCore.Systems;
using SystemIcons = NesCore.Systems.SystemIcons;

namespace NesEmu;

// The library's Systems view: a tile per system with games in the library folder (plugin platforms included; NesCore.Library.LibrarySystems),
// each with its picture (NesCore.Systems.SystemIcons, no maker's logos) and the number of games. Choosing one filters the list to that
// system. Reached from the "Systems" button at the top of the views (Ctrl+1) and where Close game lands when the library holds more
// than one system. Keyboard: arrows or Tab move between tiles, Enter or Space chooses, Esc goes back to the list.
public sealed partial class LibraryForm
{
    const string SystemsViewId = "*systems";
    const int TileScale = 3;

    readonly FlowLayoutPanel _systemsPanel = new()
    {
        Visible = false, Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(16), BackColor = Theme.Void, WrapContents = true, TabStop = false,
    };
    readonly Dictionary<ConsoleSystem, Bitmap> _tileImages = new();
    List<SystemTile> _tiles = new();
    bool _systemsPending;

    /// <summary>The Systems view is showing (selftest).</summary>
    internal bool SystemsShown => _systemsPanel.Visible;
    /// <summary>The tiles of the Systems view (selftest).</summary>
    internal IReadOnlyList<SystemTile> SystemTiles => _tiles;

    /// <summary>The "Systems" button at the start of the view tabs, and the tiles for the library's games.</summary>
    void AddSystemsButton(List<RomEntry> all)
    {
        _tiles = LibrarySystems.Tiles(all.SelectMany(RomIndex.TileSystems));
        var b = new ToolStripButton("▦ Systems  " + _tiles.Count) { Tag = SystemsViewId, Padding = new Padding(4, 1, 4, 1), ToolTipText = "Ctrl+1: a tile per system", Checked = _systemsPanel.Visible };
        b.Click += (_, _) => ShowSystems();
        _views.Items.Add(b);
        _views.Items.Add(new ToolStripSeparator());
        if (_systemsPanel.Visible) BuildTiles();
        if (_systemsPending && IndexLoaded)
        {
            _systemsPending = false;
            if (LibrarySystems.OpenSystemsAfterClose(_tiles)) BeginInvoke(ShowSystems);
        }
    }

    /// <summary>Close game: shows the Systems view when the library holds more than one system (once the folder is loaded).</summary>
    public void ShowSystemsIfMany()
    {
        if (!IndexLoaded) { _systemsPending = true; return; }
        if (LibrarySystems.OpenSystemsAfterClose(_tiles)) ShowSystems();
    }

    /// <summary>Shows the tiles over the list, the focus on the system now filtered (or the first).</summary>
    public void ShowSystems()
    {
        BuildTiles();
        // the tiles take the list's place (both fill the same area; the hidden one is left out of the layout)
        _systemsPanel.Visible = true;
        _list.Visible = false;
        UpdateFirmwareBox();
        foreach (var b in _views.Items.OfType<ToolStripButton>()) b.Checked = (string)b.Tag! == SystemsViewId;
        var focus = _systemsPanel.Controls.OfType<Button>().FirstOrDefault(t => (int)(ConsoleSystem)t.Tag! == L.System) ?? _systemsPanel.Controls.OfType<Button>().FirstOrDefault();
        focus?.Focus();
    }

    /// <summary>Back to the list (Esc, or a system chosen).</summary>
    void HideSystems()
    {
        if (!_systemsPanel.Visible) return;
        _list.Visible = true;
        _systemsPanel.Visible = false;
        UpdateFirmwareBox();
        foreach (var b in _views.Items.OfType<ToolStripButton>()) b.Checked = (string)b.Tag! == L.View;
        _list.Focus();
    }

    /// <summary>Filters the library to a system (or all) and goes back to the list.</summary>
    internal void ChooseSystem(ConsoleSystem? system)
    {
        L.System = system is { } s ? (int)s : -1;
        _syncing = true;
        _system.SelectedIndex = Math.Max(0, Array.FindIndex(SystemChoices, c => c.Value == L.System));
        _syncing = false;
        HideSystems();
        Refilter();
    }

    void BuildTiles()
    {
        _systemsPanel.SuspendLayout();
        foreach (Control c in _systemsPanel.Controls) c.Dispose();
        _systemsPanel.Controls.Clear();
        if (_tiles.Count == 0)
            _systemsPanel.Controls.Add(new Label { AutoSize = true, ForeColor = Theme.Dim, Text = "No games in the library folder yet: choose one at the bottom right." });
        int px = this.Px(SystemIcons.Size * TileScale);
        foreach (var t in _tiles)
        {
            var tile = new Button
            {
                Tag = t.System, Image = TileImage(t.System), ImageAlign = ContentAlignment.TopCenter, TextAlign = ContentAlignment.BottomCenter,
                Text = t.Name + "\n" + t.Games + (t.Games == 1 ? " game" : " games") + FirmwareTileLine(t.System), Size = new Size(px + this.Px(64), px + this.Px(72)),
                Margin = new Padding(this.Px(8)), FlatStyle = FlatStyle.Flat, BackColor = Theme.Night, ForeColor = Theme.Ink,
                Font = new Font("Segoe UI", 9.5f), Padding = new Padding(this.Px(6)),
            };
            tile.FlatAppearance.BorderColor = Theme.Rim;
            tile.FlatAppearance.BorderSize = 1;
            // the focused tile in the beam colour: the keyboard's place is always visible
            tile.GotFocus += (_, _) => { tile.FlatAppearance.BorderColor = Theme.Cyan; tile.FlatAppearance.BorderSize = 3; };
            tile.LostFocus += (_, _) => { tile.FlatAppearance.BorderColor = Theme.Rim; tile.FlatAppearance.BorderSize = 1; };
            var sys = t.System;
            tile.Click += (_, _) => ChooseSystem(sys);
            _systemsPanel.Controls.Add(tile);
        }
        var all = new Button
        {
            Text = "All systems\n" + _tiles.Sum(t => t.Games) + " games", Size = new Size(px + this.Px(64), this.Px(56)), Margin = new Padding(this.Px(8)),
            FlatStyle = FlatStyle.Flat, BackColor = Theme.Night, ForeColor = Theme.Dim, Font = new Font("Segoe UI", 9.5f), Tag = (ConsoleSystem)255,
        };
        all.FlatAppearance.BorderColor = Theme.Rim;
        all.GotFocus += (_, _) => { all.FlatAppearance.BorderColor = Theme.Cyan; all.FlatAppearance.BorderSize = 3; };
        all.LostFocus += (_, _) => { all.FlatAppearance.BorderColor = Theme.Rim; all.FlatAppearance.BorderSize = 1; };
        all.Click += (_, _) => ChooseSystem(null);
        _systemsPanel.Controls.Add(all);
        _systemsPanel.ResumeLayout();
    }

    /// <summary>A system's picture at <see cref="TileScale"/> times its size, nearest neighbour (made once per window).</summary>
    Bitmap TileImage(ConsoleSystem s)
    {
        if (_tileImages.TryGetValue(s, out var b)) return b;
        var px = SystemIcons.For(s);
        int n = SystemIcons.Size, k = Math.Max(1, this.Px(TileScale));
        b = new Bitmap(n * k, n * k, PixelFormat.Format32bppArgb);
        var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var row = new int[b.Width];
        for (int y = 0; y < b.Height; y++)
        {
            for (int x = 0; x < b.Width; x++) row[x] = unchecked((int)px[(y / k) * n + x / k]);
            System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, row.Length);
        }
        b.UnlockBits(data);
        _tileImages[s] = b;
        return b;
    }

    void DisposeTileImages()
    {
        foreach (var b in _tileImages.Values) b.Dispose();
        _tileImages.Clear();
    }

    /// <summary>Keys while the Systems view shows: Enter / Space choose the focused tile, Esc goes back to the list.</summary>
    bool SystemsKey(Keys keyData)
    {
        if (!_systemsPanel.Visible) return false;
        if (keyData == Keys.Escape) { HideSystems(); return true; }
        if (keyData is Keys.Enter && ActiveControl is Button { Parent: var p } b && p == _systemsPanel) { b.PerformClick(); return true; }
        return false;
    }
}
