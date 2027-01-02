using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NesCore.Library;
using NesCore.Systems;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The game library (File &gt; Library, Ctrl+Shift+O), as the Windows app's LibraryForm and from the same shared code
/// (NesCore.Library: the scan and its cache, the query, the systems and folder views, box art, patched games; LibraryText):
/// search, the System button and its tiles (LibraryWindow.Systems.cs), region and mapper filters, the Favourites / Recent / All and
/// folder views, sortable columns, the BIOS / firmware section, the preview with the game's picture or its box art, and the
/// right-click menu (LibraryWindow.Actions.cs). Keys: type to search, Up / Down move while typing, Enter plays, Ctrl+D favourite,
/// F2 renames a patched game, F5 reloads, Ctrl+1 the Systems view, Ctrl+2 to Ctrl+9 the views, Esc clears the search or closes.
/// </summary>
sealed partial class LibraryWindow : Window
{
    readonly AppSession _session;
    readonly AppCommands _commands;
    LibrarySettings L => _session.Settings.Library;
    LibraryState State => L.State;

    readonly TextBox _search = new() { Watermark = "Search titles  (Ctrl+F)", Width = 340, Margin = new Thickness(0, 0, 8, 0) };
    readonly ComboBox _region = new() { Width = 130, Margin = new Thickness(0, 0, 8, 0) };
    readonly ComboBox _mapper = new() { Width = 190, Margin = new Thickness(0, 0, 8, 0) };
    readonly WrapPanel _views = new() { Margin = new Thickness(8, 0, 8, 4) };
    readonly Grid _header = new() { Background = new SolidColorBrush(Color.FromUInt32(Brand.Night)) };
    readonly ListBox _list = new() { SelectionMode = SelectionMode.Single };
    readonly Image _preview = new() { Height = 225, Stretch = Stretch.Uniform };
    readonly TextBlock _previewNote = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)) };
    readonly TextBlock _details = new() { Margin = new Thickness(8), TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    readonly TextBlock _status = new() { Margin = new Thickness(8, 4), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly Button _folderBtn = new() { Margin = new Thickness(4, 2, 8, 2) };
    readonly Grid _body = new();

    static readonly (string Id, string Label)[] SpecialViews = [("*fav", "★ Favourites"), ("*recent", "Recent"), ("*all", "All")];
    static readonly RegionGroup[] RegionChoices = [RegionGroup.None, RegionGroup.Usa, RegionGroup.Europe, RegionGroup.Japan, RegionGroup.World, RegionGroup.Other];
    /// <summary>The columns: header text, width (0 = the title's, which takes the rest), the sort it gives (null: none).</summary>
    static readonly (string Text, int Width, LibrarySort? Sort, string Tip)[] Columns =
    [
        ("★", 26, null, "Favourite (Ctrl+D)."), ("Title", 0, LibrarySort.Title, "Sort by title."), ("Version / tags", 170, LibrarySort.Title, "The file name's tags: revision, translation, hack."),
        ("System", 110, null, "The system the game runs on."), ("Category", 110, null, "The folder the game is in."), ("Region", 70, LibrarySort.Region, "Sort by region."),
        ("✓", 28, null, "A verified good dump [!]."), ("Mapper", 112, LibrarySort.Mapper, "Sort by cartridge board (NES games)."), ("Last played", 118, LibrarySort.LastPlayed, "Sort by when you last played."),
    ];
    const int CategoryColumn = 4, MapperColumn = 7;

    RomIndex? _index;
    List<RomEntry> _rows = [];
    List<RomEntry> _patched = [];
    HashSet<RomEntry> _missing = [];
    bool _patchedDirty = true;
    string _patchedSig = "";
    static readonly RomIndex EmptyIndex = new();
    CancellationTokenSource? _loadCts;
    string _scanStatus = "";
    List<string> _folderIds = [];
    bool _syncing;
    readonly List<Button> _headerButtons = [];

    /// <summary>The folder's games are loaded (selftest).</summary>
    public bool IndexLoaded => _index != null;
    /// <summary>The rows the list shows (selftest).</summary>
    public IReadOnlyList<RomEntry> Rows => _rows;
    /// <summary>The status line (selftest).</summary>
    public string StatusText => _status.Text ?? "";
    /// <summary>The details beside the list (selftest).</summary>
    public string DetailsText => _details.Text ?? "";
    /// <summary>The view shown ("*fav", "*all", a category).</summary>
    public string ViewShown => ShownView;

    public LibraryWindow(AppSession session, AppCommands commands)
    {
        _session = session;
        _commands = commands;
        Title = "Library";
        Width = 1240;
        Height = 720;
        MinWidth = 640;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // the search bar: search, System, Region, Mapper
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 7, 8, 4) };
        bar.Children.Add(_search);
        bar.Children.Add(_systemBtn);
        bar.Children.Add(_region);
        bar.Children.Add(_mapper);
        bar.Children.Add(_viewBtn); // LibraryWindow.Groups.cs: grouping and the preferred regions
        ToolTip.SetTip(_search, "Type words of the title; the list follows as you type (Ctrl+F).");
        ToolTip.SetTip(_region, "Show only the games released in this region.");
        ToolTip.SetTip(_mapper, "NES games only: show only the games on this cartridge board (iNES mapper).");
        foreach (var r in RegionChoices) _region.Items.Add(RomIndex.RegionLabel(r));
        _region.SelectedIndex = Math.Max(0, Array.IndexOf(RegionChoices, (RegionGroup)L.Region));
        _region.SelectionChanged += (_, _) => { if (!_syncing) { L.Region = (int)RegionChoices[Math.Max(0, _region.SelectedIndex)]; Refilter(); } };
        _mapper.SelectionChanged += (_, _) => { if (!_syncing) { L.Mapper = _mapper.SelectedItem is MapperItem m ? m.Mapper : -1; Refilter(); } };
        _search.TextChanged += (_, _) => Refilter();
        _search.AddHandler(KeyDownEvent, OnSearchKey, RoutingStrategies.Tunnel);
        MakeSystemButton(); // LibraryWindow.Systems.cs
        InitGroups(); // LibraryWindow.Groups.cs

        // the list with its header
        for (int i = 0; i < Columns.Length; i++)
        {
            int col = i;
            var b = new Button
            {
                Content = Columns[i].Text, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(6, 3),
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = i is 0 or 6 ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                FontSize = 12, Focusable = false,
            };
            ToolTip.SetTip(b, Columns[i].Tip);
            b.Click += (_, _) => SortBy(col);
            Grid.SetColumn(b, i);
            _header.Children.Add(b);
            _headerButtons.Add(b);
        }
        _list.ItemTemplate = new FuncDataTemplate<Row>((row, _) => MakeRowControl(row), true);
        _list.Background = new SolidColorBrush(Color.FromUInt32(Brand.Void));
        // rows as dense as the Windows app's list (the theme's items are touch-sized)
        _list.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x))
        {
            Setters = { new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(0, 3)), new Avalonia.Styling.Setter(ListBoxItem.MinHeightProperty, 0d) },
        });
        _list.SelectionChanged += (_, _) => UpdatePreview();
        _list.DoubleTapped += (_, _) => OpenSelected();
        _list.AddHandler(KeyDownEvent, OnListKey, RoutingStrategies.Tunnel);
        _list.AddHandler(TextInputEvent, (_, e) =>
        {
            if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
            _search.Focus();
            _search.Text += e.Text;
            _search.CaretIndex = _search.Text.Length;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        _list.ContextMenu = _menu;
        _menu.Opening += (_, e) => { if (!BuildContextMenu()) e.Cancel = true; };
        var listArea = new DockPanel();
        DockPanel.SetDock(_header, Dock.Top);
        DockPanel.SetDock(_firmwareBox, Dock.Top);
        listArea.Children.Add(_firmwareBox); // LibraryWindow.Systems.cs
        listArea.Children.Add(_header);
        listArea.Children.Add(_list);
        _body.Children.Add(listArea);
        _body.Children.Add(_systemsPanel); // in the list's place while the Systems view shows
        _systemsPanel.IsVisible = false;

        // the preview: the picture over the details
        var pic = new Grid { Height = 225, Background = new SolidColorBrush(Color.FromUInt32(Brand.Void)) };
        pic.Children.Add(_previewNote);
        pic.Children.Add(_preview);
        var side = new DockPanel { Width = 300, Background = new SolidColorBrush(Color.FromUInt32(Brand.Night)) };
        DockPanel.SetDock(pic, Dock.Top);
        side.Children.Add(pic);
        side.Children.Add(new ScrollViewer { Content = _details });
        var sideBorder = new Border { BorderBrush = new SolidColorBrush(Color.FromUInt32(Brand.Rim)), BorderThickness = new Thickness(1, 0, 0, 0), Child = side };

        // the status line with the folder menu
        var statusBar = new DockPanel { Background = new SolidColorBrush(Color.FromUInt32(Brand.Night)) };
        DockPanel.SetDock(_folderBtn, Dock.Right);
        statusBar.Children.Add(_folderBtn);
        statusBar.Children.Add(_status);
        ToolTip.SetTip(_folderBtn, "Change the library folder, reload it (F5), open it, box art, show at start.");
        BuildFolderMenu();

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_views, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        DockPanel.SetDock(sideBorder, Dock.Right);
        dock.Children.Add(bar);
        dock.Children.Add(_views);
        dock.Children.Add(statusBar);
        dock.Children.Add(sideBorder);
        dock.Children.Add(_body);
        Content = dock;
        SizeColumns();

        AddHandler(KeyDownEvent, OnWindowKey, RoutingStrategies.Tunnel);
        ContextHelp.Attach(this, commands.Ui.ShowHelp); // F1: this window's page of the help
        Opened += (_, _) => { _search.Focus(); LoadFolder(false); };
        Closed += (_, _) => { _loadCts?.Cancel(); _firmwareCts?.Cancel(); ClearPreview(); DisposeTileImages(); };
        // a patch applied in the main window meanwhile: show its entry
        Activated += (_, _) => { if (PatchedSignature() != _patchedSig) { _patchedDirty = true; BuildViews(); Refilter(); } };
    }

    // ------------------------------------------------------------------ columns

    bool ColumnHidden(int i) => i == CategoryColumn && _folderIds.Count == 0 || i == MapperColumn && !MapperShown;

    /// <summary>The header's and every row's column widths (the Category column shows with the folder buttons, the Mapper column
    /// with the mapper filter).</summary>
    ColumnDefinitions ColumnDefs()
    {
        var defs = new ColumnDefinitions();
        for (int i = 0; i < Columns.Length; i++)
            defs.Add(new ColumnDefinition(Columns[i].Width == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(ColumnHidden(i) ? 0 : Columns[i].Width)));
        return defs;
    }

    string _columnsKey = "";

    void SizeColumns()
    {
        string key = $"{_folderIds.Count > 0}{MapperShown}";
        if (key == _columnsKey) return;
        _columnsKey = key;
        _header.ColumnDefinitions = ColumnDefs();
        for (int i = 0; i < _headerButtons.Count; i++) _headerButtons[i].IsVisible = !ColumnHidden(i);
        // the rows are made again with the new widths
        var keep = _list.SelectedIndex;
        _list.ItemsSource = ListRows();
        if (keep >= 0 && keep < _rows.Count) _list.SelectedIndex = keep;
    }

    Control MakeRowControl(Row? row)
    {
        var g = new Grid { ColumnDefinitions = ColumnDefs(), Background = Brushes.Transparent };
        if (row == null) return g;
        var e = row.Entry;
        bool missing = _missing.Contains(e) || GroupDimmed(row);
        string[] texts = GroupTexts(row) ?? // a game's row or a version's (LibraryWindow.Groups.cs)
        [
            State.IsFavourite(e) ? "★" : "", e.Title, e.Tags, e.SystemLabel, e.CategoryLabel, e.Region, e.Verified ? "✓" : "",
            LibraryText.MapperColumn(e.Mapper), LibraryText.When(State.LastPlayed(e)),
        ];
        var arrow = GroupArrow(row);
        for (int i = 0; i < texts.Length; i++)
        {
            if (ColumnHidden(i)) continue;
            var t = new TextBlock
            {
                Text = texts[i], TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(6, 1), FontSize = 13,
                HorizontalAlignment = i is 0 or 6 ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            };
            if (missing) t.Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim));
            Grid.SetColumn(t, i);
            if (i == 1 && arrow != null)
            {
                var cell = new DockPanel();
                DockPanel.SetDock(arrow, Dock.Left);
                cell.Children.Add(arrow);
                cell.Children.Add(t);
                Grid.SetColumn(cell, i);
                g.Children.Add(cell);
                continue;
            }
            g.Children.Add(t);
        }
        if (e.Patched is { } pg) ToolTip.SetTip(g, (missing ? LibraryText.MissingText(pg) + "\n\n" : "") + "ROM: " + pg.Rom + "\nPatch: " + pg.Patch);
        return g;
    }

    /// <summary>One list row (the entry; its controls are made by the list's template).</summary>
    sealed record Row(RomEntry Entry, LibraryWindow Owner, GameGroup<RomEntry>? Group = null, bool Version = false)
    {
        public override string ToString() => Entry.Title;
    }

    // ------------------------------------------------------------------ folder / loading

    void BuildFolderMenu()
    {
        // a button's text takes "_" as its access key: the folder's own underscores are doubled
        _folderBtn.Content = (L.EffectiveFolder is string f ? "Folder: " + f.Replace("_", "__", StringComparison.Ordinal) : "Choose library folder…") + "  ▾";
        var menu = new MenuFlyout();
        void Add(string text, Action click, string? gesture = null, bool? check = null)
        {
            var it = new MenuItem { Header = text };
            if (gesture != null) it.InputGesture = KeyGesture.Parse(gesture);
            if (check is bool c) { it.ToggleType = MenuItemToggleType.CheckBox; it.IsChecked = c; }
            it.Click += (_, _) => click();
            menu.Items.Add(it);
        }
        Add("_Change folder…", () => _ = ChooseFolder());
        Add("_Reload", () => LoadFolder(true), "F5");
        Add("_Open the folder", () => { if (L.EffectiveFolder is string d && Directory.Exists(d)) _ = Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(d)); });
        menu.Items.Add(new Separator());
        Add("Show the library when BeamRacer starts without a game", () => { L.ShowOnStartup = !L.ShowOnStartup; _session.Settings.Save(); BuildFolderMenu(); }, check: L.ShowOnStartup);
        Add("Download _box art (libretro-thumbnails on GitHub)", () => _ = SetBoxArt(!L.BoxArt), check: L.BoxArt);
        _folderBtn.Flyout = menu;
    }

    async Task ChooseFolder()
    {
        var start = L.EffectiveFolder is string cur && Directory.Exists(cur) ? await StorageProvider.TryGetFolderFromPathAsync(cur).ConfigureAwait(true) : null;
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the folder with your games (a folder with an index.csv is used as is; others are scanned)", AllowMultiple = false, SuggestedStartLocation = start,
        }).ConfigureAwait(true);
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } folder) return;
        L.Folder = folder;
        _session.Settings.Save();
        BuildFolderMenu();
        LoadFolder(true);
    }

    /// <summary>Loads the folder: its index.csv in the background, or a scan (the cached list first, then the files that changed),
    /// with the folder's firmware scanned beside it (LibraryWindow.Systems.cs).</summary>
    void LoadFolder(bool noPrompt)
    {
        string? folder = L.EffectiveFolder;
        if (folder == null || !Directory.Exists(folder))
        {
            _index = null;
            _patchedDirty = true;
            BuildViews();
            Refilter();
            _status.Text = folder == null ? "No library folder - choose one (bottom right)" : "Folder not found: " + folder;
            _details.Text = "Choose the folder that holds your games.\n\nA folder with an index.csv gives titles, categories, regions and mappers; any other folder is scanned.";
            if (!noPrompt && folder == null) Dispatcher.UIThread.Post(() => _ = ChooseFolder());
            return;
        }
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        _scanStatus = "";
        _status.Text = "Loading " + folder + "…";
        StartFirmwareScan(folder);
        if (!File.Exists(Path.Combine(folder, RomIndex.IndexFileName))) { StartScan(folder, cts); return; }
        Task.Run(() => RomIndex.Load(folder, true, cts.Token), cts.Token).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (cts.IsCancellationRequested) return;
            if (t.IsFaulted) { _index = null; _status.Text = "Could not load the library: " + t.Exception?.GetBaseException().Message; return; }
            ShowIndex(t.Result);
        }), TaskScheduler.Default);
    }

    void ShowIndex(RomIndex idx)
    {
        _index = idx;
        DropFirmwareGames();
        _patchedDirty = true;
        BuildViews();
        BuildMapperChoices();
        Refilter();
    }

    /// <summary>Scans a folder without index.csv on a below-normal thread: the cached list (the data folder's library-cache) first,
    /// else the games in batches as they are found; the final list replaces it and the cache is saved.</summary>
    void StartScan(string folder, CancellationTokenSource cts)
    {
        string cacheFile = Path.Combine(Settings.DataDir, "library-cache", ScanCache.FileNameFor(folder));
        var live = new RomIndex { Root = folder };
        bool fromCache = false;
        long lastUi = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Ui(Action a) => Dispatcher.UIThread.Post(() => { if (!cts.IsCancellationRequested) a(); });
        var thread = new Thread(() =>
        {
            ScanCache cache;
            try { cache = ScanCache.Load(cacheFile, folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { cache = new ScanCache(folder); }
            if (cache.Count > 0)
            {
                var quick = RomIndex.FromCache(folder, cache);
                fromCache = true;
                Ui(() => { _scanStatus = "checking for changes…"; ShowIndex(quick); });
            }
            RomIndex? result = null;
            string? error = null;
            try
            {
                result = RomIndex.Scan(folder, cache, p =>
                {
                    string text = p.Done ? "" : p.Total < 0 ? $"listing files… {p.Scanned}" : (fromCache ? "checking for changes… " : "scanning… ") + $"{p.Scanned} of {p.Total} files, {p.Games} games";
                    var batch = fromCache ? null : p.Added.ToList();
                    if (p.Done || (batch == null || batch.Count == 0) && sw.ElapsedMilliseconds - lastUi < 1000) return;
                    lastUi = sw.ElapsedMilliseconds;
                    Ui(() =>
                    {
                        _scanStatus = text;
                        if (batch is { Count: > 0 })
                        {
                            live.Entries.AddRange(batch);
                            if (_index != live) ShowIndex(live);
                            else { _patchedDirty = true; BuildViews(); Refilter(); }
                        }
                        else UpdateStatus();
                    });
                }, cts.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = e.Message; }
            try { Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!); cache.Save(cacheFile); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the next open scans again
            Ui(() =>
            {
                _scanStatus = "";
                if (result != null) ShowIndex(result);
                else if (error != null) _status.Text = "Could not scan the library: " + error;
            });
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Library folder scan" };
        thread.Start();
    }

    sealed record MapperItem(int Mapper, string Text) { public override string ToString() => Text; }

    void BuildMapperChoices()
    {
        _syncing = true;
        var items = new List<MapperItem> { new(-1, "All mappers") };
        if (_index != null)
            foreach (var g in _index.Entries.Where(e => e.Mapper >= 0).GroupBy(e => e.Mapper).OrderBy(g => g.Key))
                items.Add(new MapperItem(g.Key, LibraryText.MapperChoice(g.Key, g.Count())));
        _mapper.ItemsSource = items;
        _mapper.SelectedIndex = Math.Max(0, items.FindIndex(m => m.Mapper == L.Mapper));
        _syncing = false;
    }

    string PatchedSignature() => string.Join("\n", _session.Settings.PatchedGames.Select(g => g.KeyOf() + "\t" + g.Name + "\t" + g.LastPlayed + "\t" + g.Favourite));

    /// <summary>Rebuilds the patched games' entries (after a load, a rename or removal, a patch applied in the main window).</summary>
    void EnsurePatched()
    {
        if (!_patchedDirty) return;
        _patchedDirty = false;
        _patchedSig = PatchedSignature();
        _patched = PatchedGame.Entries(_session.Settings.PatchedGames, _index);
        _missing = _patched.Where(e => !File.Exists(e.Patched!.Rom) || !File.Exists(e.Patched.Patch)).ToHashSet();
    }

    /// <summary>The view buttons: Favourites, Recent, All (with its count), then the folders that say more than the system filter.</summary>
    void BuildViews()
    {
        EnsurePatched();
        _views.Children.Clear();
        var all = (_index?.Entries ?? []).Concat(_patched).ToList();
        AddSystemTiles(all); // LibraryWindow.Systems.cs
        var cats = _index?.Categories ?? [];
        foreach (var c in _patched.Select(e => e.Category).Distinct()) if (!cats.Contains(c)) cats.Add(c);
        var shown = ShownSystem >= 0 ? (ConsoleSystem?)ShownSystem : null;
        var folders = LibrarySystems.FolderViews(all, cats, shown);
        _folderIds = folders.Select(f => f.Category).ToList();
        int inView = shown is { } s ? all.Count(e => RomIndex.ShowsUnder(e, s)) : all.Count;
        int n = 1; // Ctrl+1 is the Systems view
        foreach (var id in SpecialViews.Select(v => v.Id).Concat(_folderIds))
        {
            string label = SpecialViews.FirstOrDefault(v => v.Id == id).Label ?? RomIndex.CategoryLabel(id);
            if (id == "*all" && inView > 0) label += "  " + inView;
            else if (folders.FirstOrDefault(f => f.Category == id) is { Games: > 0 } f) label += "  " + f.Games;
            var b = new ToggleButton { Content = label.Replace("_", "__", StringComparison.Ordinal), Tag = id, IsChecked = id == ShownView && !_systemsPanel.IsVisible, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(8, 2) };
            ToolTip.SetTip(b, (id switch { "*fav" => "Your favourite games", "*recent" => "The games you played last, newest first", "*all" => "Every game of the system shown", _ => "The games in the folder " + RomIndex.CategoryLabel(id) })
                + (++n <= 9 ? $" (Ctrl+{n})" : "") + ".");
            b.Click += (_, _) => SelectView((string)b.Tag!);
            _views.Children.Add(b);
        }
        SizeColumns();
    }

    /// <summary>The view shown: the remembered one while it has a button, else All.</summary>
    string ShownView => L.View.StartsWith('*') || _folderIds.Contains(L.View) ? L.View : "*all";

    /// <summary>The view buttons' ids, in order (Ctrl+2 is the first).</summary>
    public IReadOnlyList<string> ViewIds => _views.Children.OfType<ToggleButton>().Select(b => (string)b.Tag!).ToList();

    /// <summary>A view's button text (its name and, for All and the folders, its count).</summary>
    public string ViewLabel(string id) => (_views.Children.OfType<ToggleButton>().FirstOrDefault(b => (string?)b.Tag == id)?.Content as string ?? "").Replace("__", "_", StringComparison.Ordinal);

    /// <summary>Shows a view: a category, or "*all" / "*fav" / "*recent".</summary>
    public void SelectView(string id)
    {
        if (id == SystemsViewId) { ShowSystems(); return; }
        L.View = id;
        HideSystems();
        foreach (var b in _views.Children.OfType<ToggleButton>()) b.IsChecked = (string)b.Tag! == id;
        Refilter();
    }

    // ------------------------------------------------------------------ filtering

    void Refilter()
    {
        var keep = SelectedEntry;
        EnsurePatched();
        if (_index == null && _patched.Count == 0) ArrangeRows([]);
        else
        {
            var q = new LibraryQuery
            {
                Text = _search.Text ?? "",
                Category = ShownView.StartsWith('*') ? null : ShownView,
                FavouritesOnly = ShownView == "*fav",
                PlayedOnly = ShownView == "*recent",
                Regions = (RegionGroup)L.Region,
                Mapper = MapperShown && L.Mapper >= 0 ? L.Mapper : null,
                System = ShownSystem >= 0 ? (ConsoleSystem)ShownSystem : null,
                Sort = ShownView == "*recent" ? LibrarySort.LastPlayed : (LibrarySort)L.Sort,
                Descending = ShownView != "*recent" && L.Descending,
            };
            ArrangeRows((_index ?? EmptyIndex).Query(q, State, _patched)); // one row per game, or per file (LibraryWindow.Groups.cs)
        }
        _list.ItemsSource = ListRows();
        int sel = keep != null && string.IsNullOrEmpty(_search.Text) ? RowOf(keep, preferVersion: true) : -1;
        if (sel < 0 && _rows.Count > 0) sel = 0;
        if (sel >= 0) Select(sel);
        UpdateHeaders();
        UpdateStatus();
        UpdatePreview();
        UpdateFirmwareBox();
    }

    void UpdateStatus()
    {
        if (_index == null) return;
        string src = _index.FromIndex ? "index.csv" : "folder scan";
        string filt = (ShownSystem >= 0 ? " · " + ConsoleSystems.Name((ConsoleSystem)ShownSystem) : "") + (L.Region != 0 ? " · " + RomIndex.RegionLabel((RegionGroup)L.Region) : "") +
                      (MapperShown && L.Mapper >= 0 ? " · mapper " + L.Mapper : "");
        string shown = L.Grouped ? GameGroups.CountText(_groups.Count, _fileCount) : _rows.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _status.Text = $"{shown} shown{filt}   ·   {_index.Entries.Count} in library ({src}, " +
                       (_scanStatus.Length > 0 ? _scanStatus + ")" : $"loaded in {_index.LoadMs:0} ms)") +
                       (_patched.Count > 0 ? $" + {_patched.Count} patched" : "") + "   ·   " +
                       LibraryText.Favourites(State.Favourites.Count + _session.Settings.PatchedGames.Count(g => g.Favourite));
    }

    void UpdateHeaders()
    {
        var sort = ShownView == "*recent" ? LibrarySort.LastPlayed : (LibrarySort)L.Sort;
        bool desc = ShownView != "*recent" && L.Descending;
        int col = sort switch { LibrarySort.Region => 5, LibrarySort.Mapper => 7, LibrarySort.LastPlayed => 8, _ => 1 };
        for (int i = 0; i < Columns.Length; i++) _headerButtons[i].Content = Columns[i].Text + (i == col ? desc ? "  ▼" : "  ▲" : "");
    }

    /// <summary>A click on a column's header: sorts by it, a second click the other way (the Recent view stays newest first).</summary>
    public void SortBy(int column)
    {
        if (column < 0 || column >= Columns.Length || Columns[column].Sort is not LibrarySort s || ShownView == "*recent") return;
        if ((LibrarySort)L.Sort == s) L.Descending = !L.Descending;
        else { L.Sort = (int)s; L.Descending = false; }
        Refilter();
    }

    // ------------------------------------------------------------------ selection / keys

    RomEntry? SelectedEntry => _list.SelectedItem is Row r ? r.Entry : null;

    void Select(int i)
    {
        if (_rows.Count == 0) return;
        i = Math.Clamp(i, 0, _rows.Count - 1);
        _list.SelectedIndex = i;
        _list.ScrollIntoView(i);
    }

    /// <summary>Up / Down / Page Up / Page Down in the search box move the selection, so typing and choosing go together.</summary>
    void OnSearchKey(object? sender, KeyEventArgs e)
    {
        int page = Math.Max(1, (int)(_list.Bounds.Height / 24) - 1);
        int step = e.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => page, Key.PageUp => -page, _ => 0 };
        if (step == 0 || _rows.Count == 0) return;
        Select(Math.Max(0, _list.SelectedIndex) + step);
        e.Handled = true;
    }

    void OnListKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Up && _list.SelectedIndex <= 0) { _search.Focus(); e.Handled = true; }
        else if (e.Key is Key.Right or Key.Left && e.KeyModifiers == KeyModifiers.None && GroupKey(e.Key)) e.Handled = true; // a game's versions
        else if (e.Key == Key.Back && !string.IsNullOrEmpty(_search.Text)) { _search.Text = _search.Text[..^1]; e.Handled = true; }
    }

    /// <summary>The window's keys (the Windows app's ProcessCmdKey); true when one was handled.</summary>
    public bool HandleKey(Key key, KeyModifiers mods)
    {
        if (SystemsKey(key)) return true;
        switch (key, mods)
        {
            case (Key.F, KeyModifiers.Control) or (Key.F3, KeyModifiers.None):
                _search.Focus(); _search.SelectAll(); return true;
            case (Key.Escape, KeyModifiers.None):
                if (!string.IsNullOrEmpty(_search.Text)) { _search.Text = ""; _search.Focus(); }
                else Close();
                return true;
            case (Key.Enter, KeyModifiers.None):
                if (_region.IsDropDownOpen || _mapper.IsDropDownOpen) return false;
                if (FocusManager?.GetFocusedElement() is Button) return false; // a focused button (System, a tile) does its own job, not Play
                OpenSelected(); return true;
            case (Key.D, KeyModifiers.Control):
                ToggleFavourite(); return true;
            case (Key.F2, KeyModifiers.None):
                if (SelectedEntry?.Patched is { } pg) _ = RenamePatched(pg);
                return true;
            case (Key.F5, KeyModifiers.None):
                LoadFolder(true); return true;
        }
        if (mods == KeyModifiers.Control && key is >= Key.D1 and <= Key.D9)
        {
            int n = key - Key.D1;
            var ids = ViewIds;
            if (n == 0) ShowSystems();
            else if (n - 1 < ids.Count) SelectView(ids[n - 1]);
            return true;
        }
        return false;
    }

    void OnWindowKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1) return; // the help (ContextHelp)
        if (HandleKey(e.Key, e.KeyModifiers)) e.Handled = true;
    }
}
