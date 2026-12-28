using System.Drawing.Imaging;
using NesCore.Library;
using NesCore.Firmware;
using NesCore.Systems;
using SystemIcons = NesCore.Systems.SystemIcons;

namespace NesEmu;

// The library's Systems view: a tile per system with games in the library folder (plugin platforms included; NesCore.Library.LibrarySystems),
// each with its picture (NesCore.Systems.SystemIcons, no maker's logos) and the number of games. Choosing one filters the list to that
// system: it is the library's only system filter. The System button between the search box and Region (drawn like the drop-downs
// beside it) names the system shown and opens the tiles; Ctrl+1 does too, and Close game lands here when the library holds more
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
    int _allGames; // the games, each once (the All systems tile's count)
    bool _systemsPending;

    /// <summary>The Systems view is showing (selftest).</summary>
    internal bool SystemsShown => _systemsPanel.Visible;
    /// <summary>The tiles of the Systems view (selftest).</summary>
    internal IReadOnlyList<SystemTile> SystemTiles => _tiles;
    /// <summary>The text of the All systems tile (its games, each once).</summary>
    internal string AllSystemsTileText => _systemsPanel.Controls.OfType<Button>().FirstOrDefault(b => b.Tag is ConsoleSystem c && (byte)c == 255)?.Text ?? "";

    /// <summary>The mapper filter applies to NES games only: shown while the NES is the system filtered, or while every game in
    /// the library is an NES game.</summary>
    internal bool MapperShown => ShownSystem == (int)ConsoleSystem.Nes || (ShownSystem < 0 && _tiles.Any(t => t.Games > 0) && _tiles.Where(t => t.Games > 0).All(t => t.System == ConsoleSystem.Nes));

    /// <summary>
    /// The system the list is filtered to: the remembered one while it has a tile, else -1 (all). The setting itself is written only
    /// by a choice, so a folder scan still in progress (its first batches without that system), or a folder without it for now,
    /// leaves it for when its games are back.
    /// </summary>
    internal int ShownSystem => L.System >= 0 && _tiles.Any(t => (int)t.System == L.System) ? L.System : -1;

    /// <summary>A tile's text (selftest), or null without one.</summary>
    internal string? TileText(ConsoleSystem system) => _systemsPanel.Controls.OfType<Button>().FirstOrDefault(b => b.Tag is ConsoleSystem s && s == system)?.Text;

    /// <summary>The tiles' controls now in the Systems view (selftest: none left behind by a rebuild).</summary>
    internal int TileControls => _systemsPanel.Controls.Count;

    /// <summary>The remembered system (selftest: kept while it is not shown).</summary>
    internal int SavedSystem => L.System;

    /// <summary>The System button's text: the system shown, or All (its chevron, drawn like the drop-downs', says it opens a choice).</summary>
    internal string SystemsButtonText => "System: " + (ShownSystem >= 0 ? ConsoleSystems.Name((ConsoleSystem)ShownSystem) : "All");

    /// <summary>The System button in the search bar, between the search box and Region.</summary>
    internal Button SystemButton => _systemBtn;

    readonly Button _systemBtn = new()
    {
        Margin = new Padding(0, 0, 8, 0), AccessibleRole = AccessibleRole.ButtonDropDown, AccessibleDescription = "Ctrl+1: a tile per system",
    };

    void MakeSystemButton()
    {
        Theme.AttachDropButton(_systemBtn);
        _systemBtn.Click += (_, _) => { if (_systemsPanel.Visible) HideSystems(); else ShowSystems(); };
        _headerTip.SetToolTip(_systemBtn, "Choose a system (Ctrl+1).");
        UpdateSystemButton();
    }

    void UpdateSystemButton()
    {
        _systemBtn.Text = SystemsButtonText;
        // wide enough for the longest system name, so the filters beside it don't move when the system changes
        string longest = _tiles.Select(t => "System: " + t.Name).Append("System: All").MaxBy(t => TextRenderer.MeasureText(t, _systemBtn.Font).Width)!;
        _systemBtn.Width = Theme.DropButtonWidth(_systemBtn, longest);
        _mapper.Visible = MapperShown;
        SizeColumns(); // the Mapper column shows with the mapper filter
    }

    /// <summary>The tiles for the library's games (after a load).</summary>
    void AddSystemsButton(List<RomEntry> all)
    {
        // a system with only its BIOS in the folder gets a tile too (0 games), so its BIOS / firmware section can be reached
        _tiles = LibrarySystems.WithFirmware(LibrarySystems.Tiles(all.SelectMany(RomIndex.TileSystems)), LibrarySystems.FirmwareSystems(FirmwareIndex.Current));
        _allGames = all.Count; // each game once: a music rip is in two tiles, but it is one game
        UpdateSystemButton();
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
        foreach (var b in _views.Items.OfType<ToolStripButton>()) b.Checked = false;
        var focus = _systemsPanel.Controls.OfType<Button>().FirstOrDefault(t => (int)(ConsoleSystem)t.Tag! == ShownSystem) ?? _systemsPanel.Controls.OfType<Button>().FirstOrDefault();
        focus?.Focus();
    }

    /// <summary>Back to the list (Esc, or a system chosen).</summary>
    void HideSystems()
    {
        if (!_systemsPanel.Visible) return;
        _list.Visible = true;
        _systemsPanel.Visible = false;
        UpdateFirmwareBox();
        foreach (var b in _views.Items.OfType<ToolStripButton>()) b.Checked = (string)b.Tag! == ShownView;
        _list.Focus();
    }

    /// <summary>Filters the library to a system (or all) and goes back to the list.</summary>
    internal void ChooseSystem(ConsoleSystem? system)
    {
        L.System = system is { } s ? (int)s : -1;
        UpdateSystemButton();
        HideSystems();
        BuildViews(); // the folder buttons and their counts follow the system
        Refilter();
    }

    void BuildTiles()
    {
        _systemsPanel.SuspendLayout();
        // disposing removes a tile from the collection, so take the first each time (a foreach skips every other one)
        while (_systemsPanel.Controls.Count > 0) _systemsPanel.Controls[0].Dispose();
        if (_tiles.Count == 0)
            _systemsPanel.Controls.Add(new Label { AutoSize = true, ForeColor = Theme.Dim, Text = "No games yet: choose a library folder at the bottom right." });
        int px = this.Px(SystemIcons.Size * TileScale);
        var size = new Size(px + this.Px(64), px + this.Px(90));
        // All systems first, the size of the others; the system shown says so in words, not by its fill alone
        var all = new Button
        {
            Text = "All systems\n" + _allGames + " games" + (ShownSystem < 0 ? "\n✓ shown" : ""), Size = size, Margin = new Padding(this.Px(8)),
            Padding = new Padding(this.Px(6)), Tag = (ConsoleSystem)255,
        };
        all.Click += (_, _) => ChooseSystem(null);
        AddTile(all, ShownSystem < 0, "Show the games of every system.");
        foreach (var t in _tiles)
        {
            var tile = new Button
            {
                Tag = t.System, Image = TileImage(t.System), ImageAlign = ContentAlignment.TopCenter, TextAlign = ContentAlignment.BottomCenter,
                Text = t.Name + "\n" + t.Games + (t.Games == 1 ? " game" : " games") + FirmwareTileLine(t.System) + ((int)t.System == ShownSystem ? "\n✓ shown" : ""), Size = size,
                Margin = new Padding(this.Px(8)), Padding = new Padding(this.Px(6)),
            };
            var sys = t.System;
            tile.Click += (_, _) => ChooseSystem(sys);
            AddTile(tile, (int)sys == ShownSystem, $"Show only the {t.Name} games.");
        }
        _systemsPanel.ResumeLayout();
    }

    /// <summary>
    /// A tile, themed like every button (Theme.Controls.cs), with a thicker outline while it has the focus so the keyboard's place
    /// shows from across the room; the system now filtered has the "on" fill.
    /// </summary>
    void AddTile(Button tile, bool current, string tip)
    {
        _headerTip.SetToolTip(tile, tip);
        tile.Disposed += (_, _) => _headerTip.SetToolTip(tile, null); // the tiles are made again on each rescan
        tile.Font = Theme.Font(FontRole.Semi, 9.5f);
        _systemsPanel.Controls.Add(tile); // themed here (ControlAdded)
        if (current) tile.BackColor = Theme.C(NesCore.Branding.ControlTokens.FillOn);
        tile.GotFocus += (_, _) => tile.FlatAppearance.BorderSize = 3;
        tile.LostFocus += (_, _) => tile.FlatAppearance.BorderSize = 1;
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
