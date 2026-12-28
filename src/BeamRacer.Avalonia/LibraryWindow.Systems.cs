using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using NesCore.Firmware;
using NesCore.Library;
using NesCore.Systems;
using NesEmu;
using Brand = NesCore.Branding.Theme;
using Tok = NesCore.Branding.ControlTokens;

namespace BeamRacer.CrossPlatform;

// The library's Systems view and BIOS / firmware, as the Windows app's LibraryForm.Systems.cs and .Firmware.cs: a tile per system
// with games (or only its BIOS) in the folder (NesCore.Library.LibrarySystems), each with its picture (NesCore.Systems.SystemIcons)
// and its count; choosing one filters the list, the library's only system filter. The System button names the system shown and
// opens the tiles (Ctrl+1 too). The folder's firmware is scanned beside the games (NesCore.Firmware) and shows above the list
// while it is filtered to a system with firmware found, and as a line on the tiles.
sealed partial class LibraryWindow
{
    const string SystemsViewId = "*systems";
    const int TileScale = 3;

    readonly Button _systemBtn = new() { Margin = new Thickness(0, 0, 8, 0), MinWidth = 200, HorizontalContentAlignment = HorizontalAlignment.Left };
    readonly WrapPanel _tilePanel = new() { Margin = new Thickness(16) };
    readonly ScrollViewer _systemsPanel = new() { Background = new SolidColorBrush(Color.FromUInt32(Brand.Void)) };
    readonly TextBlock _firmwareText = new() { Margin = new Thickness(10, 6), FontSize = 12 };
    readonly Border _firmwareBox = new() { IsVisible = false, Background = new SolidColorBrush(Color.FromUInt32(Brand.Night)) };
    readonly Dictionary<ConsoleSystem, WriteableBitmap> _tileImages = [];
    List<SystemTile> _tiles = [];
    int _allGames;
    bool _systemsPending;
    CancellationTokenSource? _firmwareCts;

    /// <summary>Where the firmware scan's result is kept: EmulatorHost.FirmwarePath, or the selftest's own file.</summary>
    public static string? FirmwareFileOverride { get; set; }

    /// <summary>The Systems view is showing.</summary>
    public bool SystemsShown => _systemsPanel.IsVisible;
    /// <summary>The tiles (selftest).</summary>
    public IReadOnlyList<SystemTile> SystemTiles => _tiles;
    /// <summary>The firmware scan of the folder has finished (selftest).</summary>
    public bool FirmwareScanned { get; private set; }
    /// <summary>The BIOS / firmware section's lines now shown; empty when hidden.</summary>
    public IReadOnlyList<string> FirmwareLines => _firmwareBox.IsVisible ? (_firmwareText.Text ?? "").Split('\n') : [];
    /// <summary>A tile's text, or null without one ((ConsoleSystem)255 is All systems).</summary>
    public string? TileText(ConsoleSystem system) => _tilePanel.Children.OfType<Button>().FirstOrDefault(b => b.Tag is ConsoleSystem s && s == system)?.Content is StackPanel p
        ? string.Join("\n", p.Children.OfType<TextBlock>().Select(t => t.Text)) : null;
    /// <summary>The tile controls in the Systems view (selftest: none left behind by a rebuild).</summary>
    public int TileControls => _tilePanel.Children.Count;

    /// <summary>The mapper filter applies to NES games only: shown while the NES is the system filtered, or every game is an NES game.</summary>
    public bool MapperShown => ShownSystem == (int)ConsoleSystem.Nes || ShownSystem < 0 && _tiles.Any(t => t.Games > 0) && _tiles.Where(t => t.Games > 0).All(t => t.System == ConsoleSystem.Nes);

    /// <summary>The system the list is filtered to: the remembered one while it has a tile, else -1 (all); the setting changes only
    /// by a choice, so a scan still running, or a folder without that system, keeps it for later.</summary>
    public int ShownSystem => L.System >= 0 && _tiles.Any(t => (int)t.System == L.System) ? L.System : -1;

    /// <summary>The System button's text.</summary>
    public string SystemsButtonText => "System: " + (ShownSystem >= 0 ? ConsoleSystems.Name((ConsoleSystem)ShownSystem) : "All");

    void MakeSystemButton()
    {
        _systemBtn.Click += (_, _) => { if (_systemsPanel.IsVisible) HideSystems(); else ShowSystems(); };
        ToolTip.SetTip(_systemBtn, "Choose a system (Ctrl+1).");
        _systemsPanel.Content = _tilePanel;
        _systemsPanel.AddHandler(KeyDownEvent, OnTilesKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _firmwareBox.Child = _firmwareText;
        UpdateSystemButton();
    }

    void UpdateSystemButton()
    {
        _systemBtn.Content = SystemsButtonText + "  ▾";
        _mapper.IsVisible = MapperShown;
        SizeColumns(); // the Mapper column shows with the mapper filter
    }

    /// <summary>The tiles for the library's games (after a load); a system with only its BIOS gets one too (0 games).</summary>
    void AddSystemTiles(List<RomEntry> all)
    {
        _tiles = LibrarySystems.WithFirmware(LibrarySystems.Tiles(all.SelectMany(RomIndex.TileSystems)), LibrarySystems.FirmwareSystems(FirmwareIndex.Current));
        _allGames = all.Count;
        UpdateSystemButton();
        if (_systemsPanel.IsVisible) BuildTiles();
        if (_systemsPending && IndexLoaded)
        {
            _systemsPending = false;
            if (LibrarySystems.OpenSystemsAfterClose(_tiles)) Dispatcher.UIThread.Post(ShowSystems);
        }
    }

    /// <summary>Close game: the Systems view when the library holds more than one system (once the folder is loaded).</summary>
    public void ShowSystemsIfMany()
    {
        if (!IndexLoaded) { _systemsPending = true; return; }
        if (LibrarySystems.OpenSystemsAfterClose(_tiles)) ShowSystems();
    }

    /// <summary>Shows the tiles over the list, the focus on the system now filtered (or the first).</summary>
    public void ShowSystems()
    {
        BuildTiles();
        _systemsPanel.IsVisible = true;
        _body.Children[0].IsVisible = false;
        UpdateFirmwareBox();
        foreach (var b in _views.Children.OfType<Avalonia.Controls.Primitives.ToggleButton>()) b.IsChecked = false;
        var focus = _tilePanel.Children.OfType<Button>().FirstOrDefault(t => t.Tag is ConsoleSystem s && (int)s == ShownSystem) ?? _tilePanel.Children.OfType<Button>().FirstOrDefault();
        Dispatcher.UIThread.Post(() => focus?.Focus());
    }

    /// <summary>Back to the list (Esc, or a system chosen).</summary>
    void HideSystems()
    {
        if (!_systemsPanel.IsVisible) return;
        _body.Children[0].IsVisible = true;
        _systemsPanel.IsVisible = false;
        UpdateFirmwareBox();
        foreach (var b in _views.Children.OfType<Avalonia.Controls.Primitives.ToggleButton>()) b.IsChecked = (string)b.Tag! == ShownView;
        _list.Focus();
    }

    /// <summary>Filters the library to a system (or all) and goes back to the list.</summary>
    public void ChooseSystem(ConsoleSystem? system)
    {
        L.System = system is { } s ? (int)s : -1;
        UpdateSystemButton();
        HideSystems();
        BuildViews(); // the folder buttons and their counts follow the system
        Refilter();
    }

    void BuildTiles()
    {
        _tilePanel.Children.Clear();
        if (_tiles.Count == 0)
            _tilePanel.Children.Add(new TextBlock { Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)), Text = "No games yet: choose a library folder at the bottom right." });
        double px = SystemIcons.Size * TileScale;
        AddTile((ConsoleSystem)255, null, ["All systems", _allGames + " games"], ShownSystem < 0, "Show the games of every system.", () => ChooseSystem(null), px);
        foreach (var t in _tiles)
        {
            var lines = new List<string> { t.Name, t.Games + (t.Games == 1 ? " game" : " games") };
            if (FirmwareReport.Summary(t.System, FirmwareIndex.Current) is { } fw) lines.Add(fw);
            var sys = t.System;
            AddTile(sys, TileImage(sys), lines, (int)sys == ShownSystem, $"Show only the {t.Name} games.", () => ChooseSystem(sys), px);
        }
    }

    /// <summary>A tile: the picture over the name and count; the system shown says so in words, and has the "on" fill; the focused
    /// tile has a thicker outline, so the keyboard's place shows from across the room.</summary>
    void AddTile(ConsoleSystem tag, IImage? image, List<string> lines, bool current, string tip, Action choose, double px)
    {
        if (current) lines.Add("✓ shown");
        var content = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(new Image { Source = image, Width = px, Height = px, Margin = new Thickness(0, 0, 0, 6) });
        foreach (var l in lines) content.Children.Add(new TextBlock { Text = l, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, FontSize = 12.5 });
        var tile = new Button
        {
            Tag = tag, Content = content, Width = px + 64, Height = px + 96, Margin = new Thickness(8), Padding = new Thickness(6),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Top,
        };
        if (current) tile.Background = new SolidColorBrush(Color.FromUInt32(Tok.FillOn));
        tile.GotFocus += (_, _) => tile.BorderThickness = new Thickness(3);
        tile.LostFocus += (_, _) => tile.BorderThickness = new Thickness(Tok.Border);
        tile.Click += (_, _) => choose();
        ToolTip.SetTip(tile, tip);
        _tilePanel.Children.Add(tile);
    }

    /// <summary>A system's picture at <see cref="TileScale"/> times its size, nearest neighbour (made once per window).</summary>
    unsafe WriteableBitmap TileImage(ConsoleSystem s)
    {
        if (_tileImages.TryGetValue(s, out var b)) return b;
        var px = SystemIcons.For(s);
        int n = SystemIcons.Size, k = TileScale;
        b = new WriteableBitmap(new PixelSize(n * k, n * k), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var fb = b.Lock())
            for (int y = 0; y < n * k; y++)
            {
                uint* row = (uint*)((byte*)fb.Address + (long)y * fb.RowBytes);
                for (int x = 0; x < n * k; x++) row[x] = px[(y / k) * n + x / k];
            }
        _tileImages[s] = b;
        return b;
    }

    void DisposeTileImages()
    {
        foreach (var b in _tileImages.Values) b.Dispose();
        _tileImages.Clear();
    }

    /// <summary>Keys while the Systems view shows: Esc goes back to the list (Enter and Space choose the focused tile, as a button).</summary>
    bool SystemsKey(Key key)
    {
        if (!_systemsPanel.IsVisible || key != Key.Escape) return false;
        HideSystems();
        return true;
    }

    /// <summary>The arrows move between tiles (a wrap panel has no arrow navigation of its own).</summary>
    void OnTilesKey(object? sender, KeyEventArgs e)
    {
        var tiles = _tilePanel.Children.OfType<Button>().ToList();
        int at = tiles.FindIndex(t => t.IsFocused);
        if (at < 0 || tiles.Count == 0) return;
        int perRow = Math.Max(1, (int)(_tilePanel.Bounds.Width / Math.Max(1, tiles[0].Bounds.Width + 16)));
        int to = e.Key switch { Key.Left => at - 1, Key.Right => at + 1, Key.Up => at - perRow, Key.Down => at + perRow, _ => -1 };
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        tiles[Math.Clamp(to, 0, tiles.Count - 1)].Focus();
        e.Handled = true;
    }

    // ------------------------------------------------------------------ BIOS / firmware

    /// <summary>Scans the folder for firmware on a below-normal thread; the result replaces the app's index (the BIOS settings'
    /// "From library" and the cores' searches use it).</summary>
    void StartFirmwareScan(string folder)
    {
        _firmwareCts?.Cancel();
        var cts = _firmwareCts = new CancellationTokenSource();
        var thread = new Thread(() =>
        {
            var idx = FirmwareIndex.Scan([folder], cts.Token);
            if (cts.IsCancellationRequested) return;
            try { idx.Save(FirmwareFileOverride ?? EmulatorHost.FirmwarePath); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // found again at the next scan
            Dispatcher.UIThread.Post(() =>
            {
                if (cts.IsCancellationRequested) return;
                FirmwareIndex.Current = idx;
                FirmwareScanned = true;
                if (DropFirmwareGames()) _patchedDirty = true;
                BuildViews();
                Refilter();
            });
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Library firmware scan" };
        thread.Start();
    }

    /// <summary>Leaves the firmware files out of the games (a BIOS can look like a game to the probe). True when some were.</summary>
    bool DropFirmwareGames()
    {
        var fw = FirmwareIndex.Current;
        return _index != null && fw.Found.Count > 0 && _index.Entries.RemoveAll(e => e.FullPath != null && fw.IsFirmwareFile(e.FullPath)) > 0;
    }

    /// <summary>The section for the system the list is filtered to; hidden without one, or when none of its firmware was found.</summary>
    void UpdateFirmwareBox()
    {
        var lines = ShownSystem >= 0 && !_systemsPanel.IsVisible ? FirmwareReport.Lines((ConsoleSystem)ShownSystem, FirmwareIndex.Current) : [];
        _firmwareBox.IsVisible = lines.Count > 0;
        if (lines.Count > 0) _firmwareText.Text = "BIOS / firmware in the library\n" + string.Join("\n", lines.Select(l => l.Text));
    }
}
