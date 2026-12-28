using System.Runtime.InteropServices;
using NesCore.Library;
using NesCore.Systems;
using System.Globalization;

namespace NesEmu;

/// <summary>
/// Game library browser (File > Library..., Ctrl+Shift+O): the configured folder's index.csv (or a scan of it), with instant search,
/// system / category / region / mapper filters, favourites and play history, and a screenshot preview. Keyboard: type to search, Up/Down
/// move the selection while typing, Enter plays, Ctrl+D favourite, Ctrl+1 the Systems view, Ctrl+2..9 views, Esc clears the search / closes. The Systems view
/// (LibraryForm.Systems.cs) shows a tile per system.
/// </summary>
public sealed partial class LibraryForm : Form
{
    readonly MainForm _main;
    readonly Settings _settings;
    LibrarySettings L => _settings.Library;

    // one row: search, the System button (its tiles are the only system filter: LibraryForm.Systems.cs), region, and mapper for
    // NES games
    readonly TextBox _search = new() { PlaceholderText = "Search titles  (Ctrl+F)", Width = 340, Margin = new Padding(0, 0, 8, 0) };
    readonly ComboBox _region = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, Margin = new Padding(0, 0, 8, 0) };
    readonly ComboBox _mapper = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(0, 0, 8, 0) };
    readonly ToolStrip _views = new() { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2), RenderMode = ToolStripRenderMode.System, Dock = DockStyle.Top, LayoutStyle = ToolStripLayoutStyle.Flow, AutoSize = true };
    readonly ListView _list = new()
    {
        View = View.Details, VirtualMode = true, FullRowSelect = true, MultiSelect = false, HideSelection = false, Dock = DockStyle.Fill,
        BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Clickable, Font = new Font("Segoe UI", 9.75f),
    };
    readonly PictureBox _preview = new() { Dock = DockStyle.Top, Height = 225, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Void };
    readonly Label _details = new() { Dock = DockStyle.Fill, Padding = new Padding(8, 8, 8, 8), Font = new Font("Segoe UI", 9f), AutoEllipsis = true };
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripDropDownButton _folderBtn = new() { ShowDropDownArrow = true };
    readonly ContextMenuStrip _menu = new();

    static readonly (string id, string label)[] SpecialViews = { ("*fav", "★ Favourites"), ("*recent", "Recent"), ("*all", "All") };
    static readonly RegionGroup[] RegionChoices = { RegionGroup.None, RegionGroup.Usa, RegionGroup.Europe, RegionGroup.Japan, RegionGroup.World, RegionGroup.Other };
    static readonly Dictionary<int, string> MapperNames = new()
    {
        [0] = "NROM", [1] = "MMC1", [2] = "UxROM", [3] = "CNROM", [4] = "MMC3", [5] = "MMC5", [7] = "AxROM", [9] = "MMC2", [10] = "MMC4",
        [11] = "Color Dreams", [16] = "Bandai FCG", [19] = "Namco 163", [21] = "VRC4", [22] = "VRC2", [23] = "VRC2/4", [24] = "VRC6", [25] = "VRC4",
        [26] = "VRC6", [34] = "BNROM", [66] = "GxROM", [69] = "FME-7", [71] = "Camerica", [85] = "VRC7", [206] = "Namco 108",
    };
    static readonly string[] Headers = { "★", "Title", "Version / tags", "System", "Category", "Region", "✓", "Mapper", "Last played" };
    static readonly LibrarySort?[] HeaderSort = { null, LibrarySort.Title, LibrarySort.Title, null, null, LibrarySort.Region, null, LibrarySort.Mapper, LibrarySort.LastPlayed };

    RomIndex? _index;
    List<RomEntry> _rows = new();
    // remembered ROM + patch combinations (settings.PatchedGames) as entries of their own, listed with the index's entries
    List<RomEntry> _patched = new();
    HashSet<RomEntry> _missing = new();
    bool _patchedDirty = true;
    string _patchedSig = "";
    static readonly RomIndex EmptyIndex = new();
    CancellationTokenSource? _loadCts;
    Dictionary<string, string>? _shots;   // sanitized rom name -> newest screenshot
    string? _previewFor;
    bool _syncing;

    public bool IndexLoaded => _index != null;
    public int RowCount => _rows.Count;

    public LibraryForm(MainForm main, Settings settings)
    {
        _main = main;
        _settings = settings;
        Text = "Library";
        Icon = main.Icon;
        ShowInTaskbar = false;
        KeyPreview = true;
        MinimumSize = new Size(640, 360);
        StartPosition = FormStartPosition.Manual;
        Font = new Font("Segoe UI", 9f);

        // list (fill)
        foreach (var (h, i) in Headers.Select((h, i) => (h, i)))
            _list.Columns.Add(h, 50, i is 0 or 6 ? HorizontalAlignment.Center : HorizontalAlignment.Left);
        InitHeader(); // LibraryForm.Header.cs: header tooltips and minimum widths
        _list.HandleCreated += (_, _) => SizeColumns();
        _list.Resize += (_, _) => SizeColumns();
        _list.DpiChangedAfterParent += (_, _) => SizeColumns();
        _list.RetrieveVirtualItem += (_, e) => e.Item = MakeItem(e.ItemIndex);
        _list.ColumnClick += (_, e) => SortBy(e.Column);
        _list.ItemActivate += (_, _) => OpenSelected();
        _list.SelectedIndexChanged += (_, _) => UpdatePreview();
        _list.VirtualItemsSelectionRangeChanged += (_, _) => UpdatePreview();
        _list.KeyPress += OnListKeyPress;
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Up && SelectedIndex <= 0) { _search.Focus(); e.Handled = true; }
            else if (e.KeyCode == Keys.Back && _search.Text.Length > 0) { _search.Text = _search.Text[..^1]; e.Handled = true; }
        };
        _list.ContextMenuStrip = _menu;
        _list.ShowItemToolTips = true;
        _list.HandleCreated += (_, _) => { try { _ = SetWindowTheme(_list.Handle, "Explorer", null); } catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { /* cosmetic only */ } };
        _menu.Opening += (_, e) => { if (!BuildContextMenu()) e.Cancel = true; };
        MenuHints.Attach(_menu, new MenuHints.StatusLine
        {
            Shown = () => true,
            Get = () => _status.Text ?? "",
            Set = t => _status.Text = t,
            Font = () => _status.Font,
            Room = () => (_status.Owner?.ClientSize.Width ?? 0) - _status.Padding.Horizontal - 16,
        }); // the right-click menu's descriptions in the status line
        Controls.Add(_list);
        Controls.Add(_systemsPanel); // in the list's place while the Systems view shows (LibraryForm.Systems.cs)
        Controls.Add(_firmwareBox); // above the list: the filtered system's BIOS files (LibraryForm.Firmware.cs)

        // preview (right)
        _preview.Height = 225;
        var side = new Panel { Dock = DockStyle.Right, Width = 300, Padding = new Padding(1, 0, 0, 0), BackColor = Theme.Rim };
        var sideInner = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Night };
        sideInner.Controls.Add(_details);
        sideInner.Controls.Add(_preview);
        side.Controls.Add(sideInner);
        _preview.Paint += (_, e) =>
        {
            if (_preview.Image != null) return;
            TextRenderer.DrawText(e.Graphics, _previewFor == null ? "" : "No screenshot", Font, _preview.ClientRectangle, Theme.Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };
        Controls.Add(side);

        // view tabs + search bar (top)
        Controls.Add(_views);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(8, 7, 8, 4), WrapContents = false };
        bar.Controls.Add(_search);
        bar.Controls.Add(_systemBtn);
        bar.Controls.Add(_region);
        bar.Controls.Add(_mapper);
        Controls.Add(bar);

        // status (bottom)
        var strip = new StatusStrip { SizingGrip = true };
        strip.Items.Add(_status);
        strip.Items.Add(_folderBtn);
        Controls.Add(strip);
        BuildFolderMenu();

        MakeSystemButton(); // LibraryForm.Systems.cs
        _headerTip.SetToolTip(_region, "Show only the games released in this region.");
        _headerTip.SetToolTip(_mapper, "NES games only: show only the games on this cartridge board (iNES mapper).");
        foreach (var r in RegionChoices) _region.Items.Add(RomIndex.RegionLabel(r));
        _region.SelectedIndex = Math.Max(0, Array.IndexOf(RegionChoices, (RegionGroup)L.Region));
        _region.SelectedIndexChanged += (_, _) => { if (!_syncing) { L.Region = (int)RegionChoices[Math.Max(0, _region.SelectedIndex)]; Refilter(); } };
        _mapper.SelectedIndexChanged += (_, _) => { if (!_syncing) { L.Mapper = _mapper.SelectedItem is MapperItem m ? m.Mapper : -1; Refilter(); } };
        _search.TextChanged += (_, _) => Refilter();
        _search.KeyDown += OnSearchKeyDown;

        Theme.Apply(this);
        this.AutoScale96(); // sizes above are 96-DPI values
        Load += (_, _) => RestoreBounds_(); // the window exists: its monitor's DPI is known
        Shown += (_, _) => { _search.Focus(); LoadFolder(false); };
        FormClosing += (_, _) =>
        {
            _loadCts?.Cancel();
            L.Maximized = WindowState == FormWindowState.Maximized;
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            L.Bounds = new[] { b.X, b.Y, b.Width, b.Height, DeviceDpi };
            _settings.Save();
        };
        FormClosed += (_, _) => { _preview.Image?.Dispose(); _preview.Image = null; DisposeTileImages(); _firmwareCts?.Cancel(); };
        // a patch applied in the main window meanwhile: show its entry
        Activated += (_, _) => { if (PatchedSignature() != _patchedSig) { _patchedDirty = true; BuildViews(); Refilter(); } };
    }

    // fixed columns scale with the DPI; the title column takes the rest
    static readonly int[] ColWidths = { 26, 0, 170, 100, 110, 70, 28, 112, 118 };
    /// <summary>The Mapper column: shown with the mapper filter only (NES games).</summary>
    const int MapperColumn = 7;

    /// <summary>The Category column: shown with the folder buttons only.</summary>
    const int CategoryColumn = 4;
    static string Favourites(int n) => n == 1 ? "1 favourite" : n + " favourites";

    void SizeColumns()
    {
        if (!_list.IsHandleCreated || _list.Columns.Count < ColWidths.Length) return;
        float k = _list.DeviceDpi / 96f;
        int rest = _list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth;
        _sizingColumns = true;
        try
        {
            for (int i = 0; i < ColWidths.Length; i++)
                if (i != 1) { int w = ColumnHidden(i) ? 0 : Math.Max((int)(ColWidths[i] * k), MinColumnWidth(i)); if (_list.Columns[i].Width != w) _list.Columns[i].Width = w; rest -= w; }
            int tw = Math.Max(Math.Max((int)(200 * k), MinColumnWidth(1)), rest);
            if (_list.Columns[1].Width != tw) _list.Columns[1].Width = tw;
        }
        finally { _sizingColumns = false; }
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string? app, string? idList);

    void RestoreBounds_()
    {
        // Bounds: x, y, width, height in physical pixels, then the DPI they were saved at (older settings: no DPI)
        var r = L.Bounds is { Length: >= 4 } b ? new Rectangle(b[0], b[1], b[2], b[3]) : Rectangle.Empty;
        int savedDpi = L.Bounds is { Length: >= 5 } b5 ? b5[4] : 0;
        if (r.Width >= 200 && r.Height >= 150 && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r)))
            DpiUi.PlaceAt(this, r, savedDpi);
        else
        {
            var wa = Screen.FromControl(_main).WorkingArea;
            var c = _main.Visible ? new Point(_main.Left + _main.Width / 2, _main.Top + _main.Height / 2) : new Point(wa.Left + wa.Width / 2, wa.Top + wa.Height / 2);
            Location = c; // onto the main window's monitor first, so DeviceDpi is that monitor's
            var size = new Size(Math.Min(this.Px(1240), wa.Width - 40), Math.Min(this.Px(720), wa.Height - 40));
            Bounds = new Rectangle(Math.Clamp(c.X - size.Width / 2, wa.Left, wa.Right - size.Width), Math.Clamp(c.Y - size.Height / 2, wa.Top, wa.Bottom - size.Height), size.Width, size.Height);
        }
        if (L.Maximized) WindowState = FormWindowState.Maximized;
    }

    // ------------------------------------------------------------------ folder / loading
    void BuildFolderMenu()
    {
        _folderBtn.DropDownItems.Clear();
        _folderBtn.Text = L.EffectiveFolder is string f ? "Folder: " + f : "Choose library folder…";
        _folderBtn.DropDownItems.Add(new ToolStripMenuItem("&Change folder…", null, (_, _) => ChooseFolder()));
        _folderBtn.DropDownItems.Add(new ToolStripMenuItem("&Reload", null, (_, _) => LoadFolder(true)) { ShortcutKeyDisplayString = "F5" });
        _folderBtn.DropDownItems.Add(new ToolStripMenuItem("&Open in Explorer", null, (_, _) => { if (L.EffectiveFolder is string d && Directory.Exists(d)) StartExplorer("\"" + d + "\""); }));
        _folderBtn.DropDownItems.Add(new ToolStripSeparator());
        var startup = new ToolStripMenuItem("Show library when BeamRacer starts without a game") { CheckOnClick = true, Checked = L.ShowOnStartup };
        startup.Click += (_, _) => { L.ShowOnStartup = startup.Checked; _settings.Save(); };
        _folderBtn.DropDownItems.Add(startup);
        var art = new ToolStripMenuItem("Download &box art (libretro-thumbnails on GitHub)") { Checked = L.BoxArt };
        art.Click += (_, _) => SetBoxArt(!L.BoxArt);
        _folderBtn.DropDownItems.Add(art);
    }

    // ------------------------------------------------------------------ box art (optional download, NesCore.Library.BoxArt)
    static NesCore.Library.BoxArtCache? _boxArt;
    static NesCore.Library.BoxArtCache BoxArtCache => _boxArt ??= new NesCore.Library.BoxArtCache(Settings.BoxArtDir);

    void SetBoxArt(bool on)
    {
        if (on && MessageBox.Show(this, "Show cover pictures from the libretro-thumbnails collection (on GitHub) in the preview?\n\n" +
                "Only the name of the selected game is sent (to find its picture); pictures are cached in BeamRacer's settings folder.",
                "BeamRacer - box art", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        L.BoxArt = on;
        _settings.Save();
        BuildFolderMenu();
        _previewFor = null;
        UpdatePreview();
    }

    /// <summary>Box art names to look up for an entry (the base ROM's for a patched game).</summary>
    static List<string> BoxArtNames(RomEntry e)
    {
        var b = e.Patched != null ? e.Base : e;
        return b == null ? new() : NesCore.Library.BoxArt.Candidates(b.FileName, b.Title, b.Region, b.Category);
    }

    /// <summary>Preview fallback: cached box art at once, else downloads it and shows it if the entry is still selected.</summary>
    void ShowBoxArt(RomEntry e)
    {
        var names = BoxArtNames(e);
        if (names.Count == 0) return;
        var cache = BoxArtCache;
        if (cache.CachedPath(names) is { } hit) { SetPreviewImage(hit); return; }
        if (cache.KnownMissing(names)) return;
        string? want = e.File;
        _ = Task.Run(async () =>
        {
            var p = await cache.GetAsync(names);
            if (p != null && !IsDisposed) try { BeginInvoke(() => { if (_previewFor == want && _preview.Image == null) { SetPreviewImage(p); } }); } catch { }
        });
    }

    void SetPreviewImage(string path)
    {
        try { using var fs = File.OpenRead(path); using var tmp = Image.FromStream(fs); _preview.Image?.Dispose(); _preview.Image = new Bitmap(tmp); } catch { }
        _preview.Invalidate();
    }

    void ChooseFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Choose the folder with your ROMs (a folder with an index.csv, e.g. the Definitive set, is used as is; others are scanned)", UseDescriptionForTitle = true };
        if (L.EffectiveFolder is string cur && Directory.Exists(cur)) dlg.InitialDirectory = cur;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        L.Folder = dlg.SelectedPath;
        _settings.Save();
        BuildFolderMenu();
        LoadFolder(true);
    }

    /// <summary>Loads the folder's index in the background. index.csv: ~10 ms for 3000+ games. Without one the folder is scanned
    /// (<see cref="StartScan"/>): the list the last scan saved shows at once, and the scan opens only new or changed files.</summary>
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
            _details.Text = "Choose the folder that holds your ROMs.\n\nA folder with an index.csv (e.g. the Definitive set made by tools/romset/definitive.py) gives titles, categories, regions and mappers; any other folder is scanned.";
            if (!noPrompt && folder == null) BeginInvoke(() => { ChooseFolder(); });
            return;
        }
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        _scanStatus = "";
        _status.Text = "Loading " + folder + "…";
        StartFirmwareScan(folder); // LibraryForm.Firmware.cs
        if (!File.Exists(Path.Combine(folder, RomIndex.IndexFileName))) { StartScan(folder, cts); return; }
        Task.Run(() => RomIndex.Load(folder, true, cts.Token), cts.Token).ContinueWith(t =>
        {
            if (cts.IsCancellationRequested || IsDisposed) return;
            BeginInvoke(() =>
            {
                if (cts.IsCancellationRequested || IsDisposed) return;
                if (t.IsFaulted) { _index = null; _status.Text = "Could not load the library: " + t.Exception?.GetBaseException().Message; return; }
                _index = t.Result;
                DropFirmwareGames();
                _patchedDirty = true;
                BuildViews();
                BuildMapperChoices();
                Refilter();
            });
        }, TaskScheduler.Default);
    }

    /// <summary>Shown after the counts while a folder scan runs ("checking for changes…", "scanning… 1200 of 3400 files").</summary>
    string _scanStatus = "";

    /// <summary>
    /// Scans a folder without index.csv on a below-normal background thread (the scan opens files on two more). The cached list
    /// (Settings.DataDir/library-cache, one file per folder) is shown first; without one, games appear in batches as they are
    /// found. The final list replaces it, and the cache is saved (also when cancelled: what was probed stays valid).
    /// </summary>
    void StartScan(string folder, CancellationTokenSource cts)
    {
        string cacheFile = Path.Combine(Settings.DataDir, "library-cache", ScanCache.FileNameFor(folder));
        var live = new RomIndex { Root = folder };
        bool fromCache = false;
        long lastUi = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Ui(Action a) { if (!cts.IsCancellationRequested && !IsDisposed) BeginInvoke(() => { if (!cts.IsCancellationRequested && !IsDisposed) a(); }); }
        void Show(RomIndex idx)
        {
            _index = idx;
            DropFirmwareGames();
            _patchedDirty = true;
            BuildViews();
            BuildMapperChoices();
            Refilter();
        }
        var thread = new Thread(() =>
        {
            ScanCache cache;
            try { cache = ScanCache.Load(cacheFile, folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { cache = new ScanCache(folder); }
            if (cache.Count > 0)
            {
                var quick = RomIndex.FromCache(folder, cache);
                fromCache = true;
                Ui(() => { _scanStatus = "checking for changes…"; Show(quick); });
            }
            RomIndex? result = null;
            string? error = null;
            try
            {
                result = RomIndex.Scan(folder, cache, p =>
                {
                    string text = p.Done ? "" : p.Total < 0 ? $"listing files… {p.Scanned}" : (fromCache ? "checking for changes… " : "scanning… ") +
                        $"{p.Scanned} of {p.Total} files, {p.Games} games";
                    var batch = fromCache ? null : p.Added.ToList();
                    if (p.Done || (batch == null || batch.Count == 0) && sw.ElapsedMilliseconds - lastUi < 1000) return;
                    lastUi = sw.ElapsedMilliseconds;
                    Ui(() =>
                    {
                        _scanStatus = text;
                        if (batch is { Count: > 0 })
                        {
                            live.Entries.AddRange(batch);
                            if (_index != live) Show(live);
                            else { _patchedDirty = true; BuildViews(); Refilter(); }
                        }
                        else UpdateStatus();
                    });
                }, cts.Token);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = e.Message; }
            try { cache.Save(cacheFile); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // the next open scans again
            Ui(() =>
            {
                _scanStatus = "";
                if (result != null) Show(result);
                else _status.Text = "Could not scan the library: " + error;
            });
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Library folder scan" };
        thread.Start();
    }

    sealed record MapperItem(int Mapper, string Text) { public override string ToString() => Text; }

    void BuildMapperChoices()
    {
        _syncing = true;
        _mapper.Items.Clear();
        _mapper.Items.Add(new MapperItem(-1, "All mappers"));
        if (_index != null)
            foreach (var g in _index.Entries.Where(e => e.Mapper >= 0).GroupBy(e => e.Mapper).OrderBy(g => g.Key))
                _mapper.Items.Add(new MapperItem(g.Key, $"{g.Key}{(MapperNames.TryGetValue(g.Key, out var n) ? " " + n : "")}  ({g.Count()})"));
        int sel = 0;
        for (int i = 0; i < _mapper.Items.Count; i++) if (((MapperItem)_mapper.Items[i]!).Mapper == L.Mapper) sel = i;
        _mapper.SelectedIndex = sel;
        _syncing = false;
    }

    string PatchedSignature() => string.Join("\n", _settings.PatchedGames.Select(g => g.KeyOf() + "\t" + g.Name + "\t" + g.LastPlayed + "\t" + g.Favourite));

    /// <summary>Rebuilds the patched entries (after a load of the index, a rename / removal, or a patch applied in the main window).</summary>
    void EnsurePatched()
    {
        if (!_patchedDirty) return;
        _patchedDirty = false;
        _patchedSig = PatchedSignature();
        _patched = PatchedGame.Entries(_settings.PatchedGames, _index);
        _missing = _patched.Where(e => !File.Exists(e.Patched!.Rom) || !File.Exists(e.Patched.Patch)).ToHashSet();
    }

    void BuildViews()
    {
        EnsurePatched();
        _views.Items.Clear();
        var all = (_index?.Entries ?? new List<RomEntry>()).Concat(_patched).ToList();
        AddSystemsButton(all); // LibraryForm.Systems.cs
        var cats = _index?.Categories ?? new List<string>();
        foreach (var c in _patched.Select(e => e.Category).Distinct()) if (!cats.Contains(c)) cats.Add(c);
        // folder buttons only where they say more than the system filter (a one-folder-per-system tree would list every system twice)
        var shown = ShownSystem >= 0 ? (ConsoleSystem?)ShownSystem : null;
        var folders = LibrarySystems.FolderViews(all, cats, shown); // the folder rule: LibrarySystems.FolderViews
        _folderIds = folders.Select(f => f.Category).ToList();
        int inView = shown is { } s ? all.Count(e => RomIndex.ShowsUnder(e, s)) : all.Count;
        var ids = SpecialViews.Select(v => v.id).Concat(_folderIds).ToList();
        int n = 1; // Ctrl+1 is the Systems view
        foreach (var id in ids)
        {
            string label = SpecialViews.FirstOrDefault(v => v.id == id).label ?? RomIndex.CategoryLabel(id);
            if (id == "*all" && inView > 0) label += "  " + inView;
            else if (folders.FirstOrDefault(f => f.Category == id) is { Games: > 0 } f) label += "  " + f.Games;
            var b = new ToolStripButton(label) { Tag = id, Checked = id == ShownView, Padding = new Padding(4, 1, 4, 1), ToolTipText = ++n <= 9 ? "Ctrl+" + n : null };
            b.Click += (_, _) => SelectView((string)b.Tag!);
            _views.Items.Add(b);
            if (id == "*all" && _folderIds.Count > 0) _views.Items.Add(new ToolStripSeparator());
        }
        SizeColumns(); // the Category column shows with the folder buttons
    }

    List<string> _folderIds = new();

    /// <summary>The view shown: the remembered one while it has a button, else All (a folder view of another system is kept, not
    /// forgotten: choosing that system again brings it back).</summary>
    string ShownView => L.View.StartsWith('*') || _folderIds.Contains(L.View) ? L.View : "*all";

    /// <summary>Whether the Category column says anything: only with the folder buttons (each folder is a system set otherwise).</summary>
    internal bool CategoryShown => _folderIds.Count > 0;

    /// <summary>The folder buttons now in the view row (selftest).</summary>
    internal IReadOnlyList<string> FolderViewIds => _folderIds;

    /// <summary>Selects a view: a category name or "*all" / "*fav" / "*recent".</summary>
    public void SelectView(string id)
    {
        if (id == SystemsViewId) { ShowSystems(); return; } // LibraryForm.Systems.cs
        L.View = id;
        HideSystems(); // a view (Ctrl+2 to Ctrl+9 too) shows the list, not the tiles
        foreach (var b in _views.Items.OfType<ToolStripButton>()) b.Checked = (string)b.Tag! == id;
        Refilter();
    }

    // ------------------------------------------------------------------ filtering
    LibraryState State => L.State;

    void Refilter()
    {
        var keep = SelectedEntry;
        EnsurePatched();
        if (_index == null && _patched.Count == 0) _rows = new();
        else
        {
            var q = new LibraryQuery
            {
                Text = _search.Text,
                Category = ShownView.StartsWith('*') ? null : ShownView,
                FavouritesOnly = ShownView == "*fav",
                PlayedOnly = ShownView == "*recent",
                Regions = (RegionGroup)L.Region,
                Mapper = MapperShown && L.Mapper >= 0 ? L.Mapper : null, // kept while another system is shown, applied with NES again
                System = ShownSystem >= 0 ? (ConsoleSystem)ShownSystem : null,
                Sort = ShownView == "*recent" ? LibrarySort.LastPlayed : (LibrarySort)L.Sort,
                Descending = ShownView != "*recent" && L.Descending,
            };
            _rows = (_index ?? EmptyIndex).Query(q, State, _patched);
        }
        _list.BeginUpdate();
        _list.SelectedIndices.Clear();
        _list.VirtualListSize = _rows.Count;
        _list.EndUpdate();
        int sel = keep != null && _search.Text.Length == 0 ? _rows.FindIndex(r => r == keep || (keep.Patched != null && r.Key == keep.Key)) : -1;
        if (sel < 0 && _rows.Count > 0) sel = 0;
        if (sel >= 0) Select(sel);
        _list.Invalidate();
        UpdateHeaders();
        UpdateStatus();
        UpdatePreview();
        UpdateFirmwareBox();
    }

    void UpdateStatus()
    {
        if (_index == null) return;
        string src = _index.FromIndex ? "index.csv" : "folder scan";
        string filt = (ShownSystem >= 0 ? " · " + ConsoleSystems.Name((ConsoleSystem)ShownSystem) : "") + (L.Region != 0 ? " · " + RomIndex.RegionLabel((RegionGroup)L.Region) : "") + (MapperShown && L.Mapper >= 0 ? " · mapper " + L.Mapper : "");
        _status.Text = $"{_rows.Count} shown{filt}   ·   {_index.Entries.Count} in library ({src}, " +
                       (_scanStatus.Length > 0 ? _scanStatus + ")" : $"loaded in {_index.LoadMs:0} ms)") +
                       (_patched.Count > 0 ? $" + {_patched.Count} patched" : "") + $"   ·   {Favourites(State.Favourites.Count + _settings.PatchedGames.Count(g => g.Favourite))}";
    }

    void UpdateHeaders()
    {
        var sort = ShownView == "*recent" ? LibrarySort.LastPlayed : (LibrarySort)L.Sort;
        bool desc = ShownView != "*recent" && L.Descending;
        int[] cols = sort switch { LibrarySort.Region => new[] { 5 }, LibrarySort.Mapper => new[] { 7 }, LibrarySort.LastPlayed => new[] { 8 }, _ => new[] { 1 } };
        for (int i = 0; i < Headers.Length; i++)
        {
            string t = Headers[i] + (cols.Contains(i) ? (desc ? "  ▼" : "  ▲") : "");
            if (_list.Columns[i].Text != t) _list.Columns[i].Text = t;
        }
        SizeColumns(); // a sort arrow needs room in its header
    }

    void SortBy(int column)
    {
        if (HeaderSort[column] is not LibrarySort s) return;
        if (ShownView == "*recent") return;
        if ((LibrarySort)L.Sort == s) L.Descending = !L.Descending;
        else { L.Sort = (int)s; L.Descending = false; }
        Refilter();
    }

    ListViewItem MakeItem(int i)
    {
        if (i < 0 || i >= _rows.Count) return new ListViewItem(new string[Headers.Length]);
        var e = _rows[i];
        long played = State.LastPlayed(e);
        var item = new ListViewItem(new[]
        {
            State.IsFavourite(e) ? "★" : "",
            e.Title,
            e.Tags,
            e.SystemLabel,
            e.CategoryLabel,
            e.Region,
            e.Verified ? "✓" : "",
            e.Mapper < 0 ? "" : e.Mapper + (MapperNames.TryGetValue(e.Mapper, out var n) ? "  " + n : ""),
            played == 0 ? "" : When(played),
        });
        if (e.Patched is { } pg)
        {
            bool missing = _missing.Contains(e);
            if (missing) item.ForeColor = Theme.Dim;
            item.ToolTipText = (missing ? MissingText(pg) + "\n\n" : "") + "ROM: " + pg.Rom + "\nPatch: " + pg.Patch;
        }
        return item;
    }

    static string MissingText(PatchedGame g)
    {
        var parts = new List<string>();
        if (!File.Exists(g.Rom)) parts.Add("ROM not found: " + g.Rom);
        if (!File.Exists(g.Patch)) parts.Add("Patch not found: " + g.Patch);
        return string.Join("\n", parts);
    }

    static string When(long unixMs)
    {
        var t = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime;
        var days = (DateTime.Today - t.Date).TotalDays;
        return days switch
        {
            0 => "Today " + t.ToString("HH:mm", CultureInfo.CurrentCulture),
            1 => "Yesterday " + t.ToString("HH:mm", CultureInfo.CurrentCulture),
            < 7 => t.ToString("dddd", CultureInfo.CurrentCulture),
            _ => t.ToString("yyyy-MM-dd", CultureInfo.CurrentCulture),
        };
    }

    // ------------------------------------------------------------------ selection / keys
    int SelectedIndex => !_list.IsDisposed && _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : -1;
    RomEntry? SelectedEntry => SelectedIndex is int i && i >= 0 && i < _rows.Count ? _rows[i] : null;

    void Select(int i)
    {
        if (_rows.Count == 0) return;
        i = Math.Clamp(i, 0, _rows.Count - 1);
        _list.SelectedIndices.Clear();
        _list.SelectedIndices.Add(i);
        _list.FocusedItem = _list.Items[i];
        _list.EnsureVisible(i);
    }

    void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        int page = Math.Max(1, _list.ClientSize.Height / Math.Max(1, _list.Font.Height + 4) - 1);
        int step = e.KeyCode switch { Keys.Down => 1, Keys.Up => -1, Keys.PageDown => page, Keys.PageUp => -page, _ => 0 };
        if (step == 0 || _rows.Count == 0) return;
        Select(Math.Max(0, SelectedIndex) + step);
        e.Handled = e.SuppressKeyPress = true;
    }

    void OnListKeyPress(object? sender, KeyPressEventArgs e)
    {
        if (char.IsControl(e.KeyChar)) return;
        _search.Focus();
        _search.AppendText(e.KeyChar.ToString());
        e.Handled = true;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (SystemsKey(keyData)) return true; // the Systems view's own keys (LibraryForm.Systems.cs)
        switch (keyData)
        {
            case Keys.Control | Keys.F:
            case Keys.F3:
                _search.Focus(); _search.SelectAll(); return true;
            case Keys.Escape:
                if (_search.Text.Length > 0) { _search.Clear(); _search.Focus(); } else BeginInvoke(() => { if (!IsDisposed) Close(); });
                return true;
            case Keys.Enter:
                if (_region.DroppedDown || _mapper.DroppedDown) break;
                if (ActiveControl is IButtonControl focused) { focused.PerformClick(); return true; } // a focused button (System) does its own job, not Play
                OpenSelected(); return true;
            case Keys.Control | Keys.D:
                ToggleFavourite(); return true;
            case Keys.F2:
                if (SelectedEntry?.Patched is { } pg) RenamePatched(pg);
                return true;
            case Keys.F5:
                LoadFolder(true); return true;
        }
        if ((keyData & ~Keys.KeyCode) == Keys.Control && (keyData & Keys.KeyCode) is >= Keys.D1 and <= Keys.D9)
        {
            var ids = _views.Items.OfType<ToolStripButton>().Select(b => (string)b.Tag!).ToList();
            int n = (keyData & Keys.KeyCode) - Keys.D1;
            if (n == 0) ShowSystems(); // Ctrl+1: the System button's tiles; Ctrl+2 to Ctrl+9 the views
            else if (n - 1 < ids.Count) SelectView(ids[n - 1]);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ------------------------------------------------------------------ actions
    void OpenSelected()
    {
        var e = SelectedEntry ?? (_rows.Count > 0 ? _rows[0] : null);
        if (e?.Patched is { } pg)
        {
            if (!File.Exists(pg.Rom) || !File.Exists(pg.Patch))
            {
                MessageBox.Show(this, "\"" + pg.Name + "\" cannot be opened:\n\n" + MissingText(pg) +
                    "\n\nPut the file back, or right-click > Remove from library to forget this patched game.", "Library", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _patchedDirty = true; Refilter();
                return;
            }
            string rom = pg.Rom, patch = pg.Patch;
            BeginInvoke(() => { if (!IsDisposed && _main.OpenRom(rom, patch) && !IsDisposed) Close(); });
            return;
        }
        if (e?.FullPath == null) return;
        if (!File.Exists(e.FullPath))
        {
            MessageBox.Show(this, "File not found:\n" + e.FullPath + "\n\nThe index may be out of date (F5 reloads it).", "Library", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        // Deferred: this runs inside ListView/TextBox message handlers (ItemActivate, Enter); closing the form there
        // disposes the ListView while it is still processing the message -> ObjectDisposedException afterwards.
        string path = e.FullPath;
        BeginInvoke(() => { if (!IsDisposed && _main.OpenRom(path) && !IsDisposed) Close(); });
    }

    void ToggleFavourite()
    {
        if (SelectedEntry is not RomEntry e) return;
        State.ToggleFavourite(e);
        _settings.Save();
        if (ShownView == "*fav") Refilter(); else { _list.Invalidate(); UpdateStatus(); }
    }

    bool BuildContextMenu()
    {
        _menu.Items.Clear();
        if (SelectedEntry is not RomEntry e) return false;
        _menu.Items.Add(new ToolStripMenuItem("&Play", null, (_, _) => OpenSelected()) { ShortcutKeyDisplayString = "Enter", Font = new Font(_menu.Font, FontStyle.Bold) });
        _menu.Items.Add(new ToolStripMenuItem(State.IsFavourite(e) ? "Remove from &favourites" : "Add to &favourites", null, (_, _) => ToggleFavourite()) { ShortcutKeyDisplayString = "Ctrl+D" });
        if (State.LastPlayed(e) > 0)
            _menu.Items.Add(new ToolStripMenuItem("Remove from &recently played", null, (_, _) =>
            {
                if (e.Patched != null) { e.Patched.LastPlayed = 0; _patchedDirty = true; }
                else { State.Played.Remove(e.Key); State.Played.Remove(e.PathKey); }
                _settings.Save(); Refilter();
            }));
        _menu.Items.Add(new ToolStripSeparator());
        if (e.Patched is { } pg)
        {
            _menu.Items.Add(new ToolStripMenuItem("Re&name…", null, (_, _) => RenamePatched(pg)) { ShortcutKeyDisplayString = "F2" });
            _menu.Items.Add(new ToolStripMenuItem("Remove from &library", null, (_, _) => ForgetPatched(pg))
                { ToolTipText = "Forgets this ROM + patch combination. The ROM, the patch and the saves stay on disk." });
            _menu.Items.Add(new ToolStripMenuItem("Show &patch file in Explorer", null, (_, _) => { if (File.Exists(pg.Patch)) StartExplorer("/select,\"" + pg.Patch + "\""); }) { Enabled = File.Exists(pg.Patch) });
            _menu.Items.Add(new ToolStripMenuItem("Open containing &folder (ROM)", null, (_, _) => { if (File.Exists(pg.Rom)) StartExplorer("/select,\"" + pg.Rom + "\""); }) { Enabled = File.Exists(pg.Rom) });
            _menu.Items.Add(new ToolStripMenuItem("&Copy paths", null, (_, _) => Clipboard.SetText(pg.Rom + Environment.NewLine + pg.Patch)));
            return true;
        }
        _menu.Items.Add(new ToolStripMenuItem("&Apply patch…", null, (_, _) => ApplyPatchTo(e))
            { ToolTipText = "Play this game with an IPS, UPS or BPS patch; it keeps its own saves."});
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("Open containing &folder", null, (_, _) => { if (e.FullPath != null) StartExplorer("/select,\"" + e.FullPath + "\""); }));
        _menu.Items.Add(new ToolStripMenuItem("&Copy path", null, (_, _) => { if (e.FullPath != null) Clipboard.SetText(e.FullPath); }));
        return true;
    }

    void ApplyPatchTo(RomEntry e)
    {
        if (e.FullPath == null || !File.Exists(e.FullPath)) { MessageBox.Show(this, "File not found:\n" + e.FullPath, "Library", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        using var dlg = new OpenFileDialog { Filter = "Patches (*.ips;*.ups;*.bps)|*.ips;*.ups;*.bps|All files (*.*)|*.*", Title = "Apply patch to " + e.Title };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string rom = e.FullPath, patch = dlg.FileName;
        BeginInvoke(() => { if (!IsDisposed && _main.OpenRom(rom, patch) && !IsDisposed) Close(); });
    }

    void RenamePatched(PatchedGame g)
    {
        var r = NesEmu.Viewers.PromptDialog.Ask(this, "Rename patched game", ("Name", g.Name));
        if (r == null) return;
        string name = r[0].Trim();
        g.Name = name.Length > 0 ? name : PatchedGame.DefaultName(g.Rom, g.Patch);
        _previewFor = null;
        _settings.Save();
        _patchedDirty = true;
        Refilter();
        _main.RefreshGameName();
    }

    void ForgetPatched(PatchedGame g)
    {
        if (MessageBox.Show(this, $"Remove \"{g.Name}\" from the library?\n\nThis forgets the ROM + patch combination. The ROM, the patch and the saves stay on disk; applying the patch again brings it back.",
                "Library", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        _settings.ForgetPatched(g);
        _settings.Save();
        _patchedDirty = true;
        BuildViews();
        Refilter();
    }

    static void StartExplorer(string args)
    {
        bool select = args.StartsWith("/select,", StringComparison.Ordinal);
        string path = (select ? args["/select,".Length..] : args).Trim('"');
        if (select) ShellOpen.ShowFile(path); else ShellOpen.Folder(path);
    }

    /// <summary>Records a successful ROM load in the play history (CRC key, so it matches library entries, plus the path key).</summary>
    public static void RecordPlayed(Settings settings, string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            settings.Library.State.MarkPlayed(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 2000, RomIndex.KeyForFile(full), RomIndex.PathKey(full));
        }
        catch { }
    }

    // ------------------------------------------------------------------ preview
    void UpdatePreview()
    {
        if (IsDisposed || Disposing || _list.IsDisposed || _list.Disposing) return; // ListView raises selection events while being destroyed
        var e = SelectedEntry;
        if (e?.File == _previewFor && e != null) return;
        _previewFor = e?.File;
        _preview.Image?.Dispose();
        _preview.Image = null;
        if (e == null) { if (_index != null) _details.Text = _rows.Count == 0 ? "Nothing matches." : ""; _preview.Invalidate(); return; }
        string? img = FindImage(e);
        if (img != null)
        {
            try { using var fs = File.OpenRead(img); using var tmp = Image.FromStream(fs); _preview.Image = new Bitmap(tmp); } catch { }
        }
        else if (L.BoxArt) ShowBoxArt(e);
        _preview.Invalidate();
        long played = State.LastPlayed(e);
        var lines = new List<string> { e.Title };
        if (e.Patched is { } pg)
        {
            lines.Add("Patched game: " + Path.GetFileName(pg.Rom) + " + " + Path.GetFileName(pg.Patch));
            if (_missing.Contains(e)) lines.Add("⚠ " + MissingText(pg));
            lines.Add("Own saves: \"" + PatchedGame.SaveName(pg.Rom, pg.Patch) + "\"");
        }
        else if (e.Tags.Length > 0) lines.Add(e.Tags);
        lines.Add("");
        lines.Add($"{e.SystemLabel}   ·   {e.CategoryLabel}   ·   {(e.Region.Length > 0 ? e.Region : "no region")}   ·   {(e.Verified ? "verified good dump [!]" : "not verified")}");
        if (e.Mapper >= 0) lines.Add("Mapper " + e.Mapper + (MapperNames.TryGetValue(e.Mapper, out var mn) ? " (" + mn + ")" : ""));
        if (e.Crc32NoHeader is uint crc) lines.Add($"CRC32 {crc:X8} (without header)");
        if (e.Size > 0) lines.Add($"{e.Size / 1024.0:0.#} KB");
        if (e.Note.Length > 0) lines.Add("Note: " + e.Note);
        lines.Add(played > 0 ? "Last played " + DateTimeOffset.FromUnixTimeMilliseconds(played).LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture) : "Never played");
        if (State.IsFavourite(e)) lines.Add("★ Favourite");
        lines.Add("");
        lines.Add(e.Patched is { } p2 ? p2.Patch : e.File);
        _details.Text = string.Join("\n", lines);
    }

    /// <summary>Same-name .png/.jpg next to the ROM, else the newest screenshot of it in the app's screenshot folder.</summary>
    string? FindImage(RomEntry e)
    {
        if (e.FullPath == null) return null;
        if (e.Patched is { } pg)
        {
            // the patched game's own screenshots (named after its save name), else the base ROM's picture
            _shots ??= IndexScreenshots();
            string pn = string.Concat(PatchedGame.SaveName(pg.Rom, pg.Patch).Select(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c));
            if (_shots.TryGetValue(pn, out var ps)) return ps;
        }
        foreach (var ext in new[] { ".png", ".jpg" })
        {
            var p = Path.ChangeExtension(e.FullPath, ext);
            if (File.Exists(p)) return p;
        }
        _shots ??= IndexScreenshots();
        string name = string.Concat(Path.GetFileNameWithoutExtension(e.FullPath).Select(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c));
        return _shots.TryGetValue(name, out var s) ? s : null;
    }

    // screenshots are saved as "<rom name>_yyyyMMdd_HHmmss_fff[_filtered].png" (MainForm.TakeScreenshot)
    static Dictionary<string, string> IndexScreenshots()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(Settings.ScreenshotDir)) return d;
            var rx = new System.Text.RegularExpressions.Regex(@"^(.*)_(\d{8}_\d{6}_\d{3})(_filtered)?\.png$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (var f in Directory.EnumerateFiles(Settings.ScreenshotDir, "*.png").OrderBy(f => f, StringComparer.Ordinal))
                if (rx.Match(Path.GetFileName(f)) is { Success: true } m) d[m.Groups[1].Value] = f;   // later (newer) names win
        }
        catch { }
        return d;
    }

    // ------------------------------------------------------------------ selftest
    /// <summary>Test hook (BeamRacer --selftest): sets the search text as if typed.</summary>
    /// <summary>Selftest: a key through the window's own key handling (what ProcessCmdKey does with it); true when handled.</summary>
    internal bool TestKey(Keys key)
    {
        var m = Message.Create(Handle, 0x0100, (nint)(key & Keys.KeyCode), 0); // WM_KEYDOWN
        return ProcessCmdKey(ref m, key);
    }

    /// <summary>Selftest: focuses a control of the window (the System button).</summary>
    internal void TestFocus(Control c) { Activate(); ActiveControl = c; }

    /// <summary>The view shown ("*fav", "*all", a category) (selftest).</summary>
    internal string ViewShown => ShownView;
    /// <summary>A view's button text (its name and, for All and the folders, the count the view shows).</summary>
    internal string ViewLabel(string id) => _views.Items.OfType<ToolStripButton>().FirstOrDefault(b => (string?)b.Tag == id)?.Text ?? "";

    /// <summary>Selftest: shows a part of the folder's games the way a scan's batch does (the tiles, views and filter from them).</summary>
    internal void TestShowBatch(Func<RomEntry, bool> keep)
    {
        if (_index == null) return;
        var part = new RomIndex { Root = _index.Root };
        part.Entries.AddRange(_index.Entries.Where(keep));
        _full ??= _index;
        _index = part;
        _patchedDirty = true; BuildViews(); BuildMapperChoices(); Refilter();
    }

    /// <summary>Selftest: back to the whole folder after <see cref="TestShowBatch"/>.</summary>
    internal void TestShowFull()
    {
        if (_full == null) return;
        _index = _full; _full = null;
        _patchedDirty = true; BuildViews(); BuildMapperChoices(); Refilter();
    }

    RomIndex? _full;

    /// <summary>Selftest: selects the first row and posts Enter or a double-click to the list itself (real window messages,
    /// nothing goes to other applications).</summary>
    internal void TestActivateFirst(bool doubleClick)
    {
        if (_rows.Count == 0) return;
        _list.Focus();
        _list.SelectedIndices.Clear(); _list.SelectedIndices.Add(0); _list.FocusedItem = _list.Items[0];
        if (doubleClick)
        {
            var r = _list.GetItemRect(0);
            nint lp = ((r.Top + r.Height / 2) << 16) | (r.Left + 40);
            PostMessage(_list.Handle, 0x0201, 1, lp); PostMessage(_list.Handle, 0x0202, 0, lp);   // LBUTTONDOWN/UP
            PostMessage(_list.Handle, 0x0203, 1, lp); PostMessage(_list.Handle, 0x0202, 0, lp);   // LBUTTONDBLCLK/UP
        }
        else
        {
            PostMessage(_list.Handle, 0x0100, 0x0D, 0x001C0001); PostMessage(_list.Handle, 0x0101, 0x0D, unchecked((nint)0xC01C0001)); // WM_KEYDOWN/UP Enter
        }
    }
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool PostMessage(nint hWnd, int msg, nint wParam, nint lParam);

    public void SetSearch(string text) { _search.Focus(); _search.Text = text; _search.SelectionStart = text.Length; }
}
