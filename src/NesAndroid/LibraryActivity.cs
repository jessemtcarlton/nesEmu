using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Views;
using Android.Views.InputMethods;
using NesCore.Library;
using NesCore.Systems;
using System.Globalization;

namespace NesAndroid;

/// <summary>
/// Game library: favourites, recently played ROMs and ROMs found in user-added folders (ACTION_OPEN_DOCUMENT_TREE).
/// A folder with an index.csv (the Definitive set, tools/romset/definitive.py) is read through the shared NesCore RomIndex:
/// titles from the index, category / region chips, search. Other folders are scanned as before.
/// Tap = play (returns the uri to MainActivity), long-press = favourite / remove / apply patch. Optional box art: image with the same base name next to the ROM.
/// Patched games (ROM + patch, PatchStore) are listed right after their base ROM with its art and metadata, and in favourites / recent.
/// </summary>
[Activity(Label = "Library", Theme = "@style/BeamRacer",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified, WindowSoftInputMode = SoftInput.StateHidden | SoftInput.AdjustResize)]
public partial class LibraryActivity : Activity
{
    public const string ExtraPick = "pick", ExtraName = "name", ExtraPatch = "patch";
    /// <summary>Result extra: open the game in the Cardboard view (the details' "Play in Cardboard").</summary>
    public const string ExtraCardboard = "cardboard";
    const int RequestTree = 1, RequestPatchPick = 2;
    const string PrefsName = "library_ui";

    sealed class Row
    {
        public string? Header;                  // non-null: section header
        public string? FolderUri;               // header of a folder section (long-press removes it)
        public LibEntry? Entry;
        public bool IsRecent;
        /// <summary>A game of a folder's shelf (not a favourite or recent copy): what the A-Z picker jumps to.</summary>
        public bool Shelf;
        /// <summary>The game of a shelf card while grouping is on (LibraryActivity.Groups.cs); with <see cref="Version"/> the card is
        /// one of its versions, listed under the game's card.</summary>
        public GameGroup<LibEntry>? Group;
        public bool Version;
    }

    readonly List<Row> _rows = new();
    readonly Dictionary<string, string?> _artByUri = new();           // rom uri -> art uri, from scans
    readonly Dictionary<string, RomEntry> _romByUri = new();          // rom uri -> library entry, from scans of folders without index.csv
    readonly Dictionary<string, List<LibEntry>?> _scans = new();      // folder uri -> games (null = inaccessible), folders without index
    readonly Dictionary<string, string> _scanStatus = new();          // folder uri -> "scanning… 1200 files, 900 games" while a scan runs
    readonly Dictionary<string, IndexedFolder> _indexed = new();      // folder uri -> index + resolved games
    readonly Dictionary<string, LibEntry> _byKey = new();             // CRC key -> indexed game (titles / art for recents and favourites)
    readonly Dictionary<string, Bitmap?> _thumbs = new();
    readonly Dictionary<string, long> _playedByKey = new();           // key -> last played (from the recent list)
    List<LibEntry> _recent = new();
    List<PatchRecord> _patched = new();
    readonly Dictionary<string, string> _patchProblems = new();         // "rom\tpatch" -> why it cannot be opened
    string? _patchForRom;                                             // ROM uri waiting for the "Apply patch…" picker
    List<(string uri, string name)> _folders = new();
    HashSet<string> _favs = new();
    ListView _list = null!;
    Button _openBtn = null!;
    TextView _empty = null!;
    EditText _search = null!;
    LinearLayout _catRow = null!, _regionRow = null!, _systemRow = null!;
    View _catScroll = null!; // the folder chips' scroller: gone with them
    View _chips = null!, _systems = null!;
    /// <summary>System filter (null = all), shown when the library holds games of more than one system.</summary>
    ConsoleSystem? _system;
    RowAdapter _adapter = null!;
    CancellationTokenSource? _cts;
    bool _destroyed;
    string _category = "Games";              // "" = all
    RegionGroup _region;
    /// <summary>The shelves' order (A-Z, recently played, most played), kept in the preferences.</summary>
    ShelfSort _sort;
    PlayStats _stats = new();
    LetterStrip _letters = null!;
    /// <summary>The shelf and its A-Z picker (the Systems view takes their place).</summary>
    View _shelf = null!;
    Button _sortBtn = null!;

    protected override void AttachBaseContext(Android.Content.Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var prefs = GetSharedPreferences(PrefsName, FileCreationMode.Private)!;
        _category = prefs.GetString("category", "Games") ?? "Games";
        _region = (RegionGroup)prefs.GetInt("region", 0);
        _sort = (ShelfSort)Math.Clamp(prefs.GetInt("sort", 0), 0, 2);
        int sys = prefs.GetInt("system", -1);
        _system = sys < 0 ? null : (ConsoleSystem)sys;
        float d = Resources!.DisplayMetrics!.Density;
        int p8 = (int)(8 * d);
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(p8, p8, p8, p8);
        frame.AddView(root, new FrameLayout.LayoutParams(-1, -1));

        // the wordmark: BEAM in Ink, RACER in the beam gradient, a streak under it
        root.AddView(Wordmark(), new LinearLayout.LayoutParams(-2, -2) { TopMargin = p8 });
        root.AddView(new View(this) { Background = new BeamLine { Height = 3 * d } }, new LinearLayout.LayoutParams((int)(170 * d), (int)(4 * d)) { BottomMargin = p8 / 2 });
        var lib = UiUtil.Header(this, "Library", 12);
        lib.SetPadding(0, p8, 0, 0);
        // context help at the heading's end, as on the other screens (at the end of the button bar a phone held upright
        // showed only half of it, and Close not at all)
        root.AddView(HelpActivity.TitleRow(this, lib, NesCore.Help.HelpTopics.AndroidLibrary));

        var bar = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        bar.SetPadding(0, p8, 0, p8);
        var open = _openBtn = UiUtil.Btn(this, "Open game…");
        open.Click += (_, _) => { var i = new Intent(); i.PutExtra(ExtraPick, true); SetResult(Result.Ok, i); Finish(); };
        var add = UiUtil.PrimaryBtn(this, "+ Add folder…"); // the main way in: the beam gradient (cyan means chosen)
        add.Click += (_, _) => AddFolder();
        var close = UiUtil.Btn(this, "Close");
        close.Click += (_, _) => Finish();
        _artBtn = UiUtil.Btn(this, "Box art");
        _artBtn.Click += (_, _) => MainActivity.SetBoxArt(this, !BoxArtPref, OnBoxArtChanged);
        bar.AddView(open, new LinearLayout.LayoutParams(-2, -2) { RightMargin = p8 });
        bar.AddView(add, new LinearLayout.LayoutParams(-2, -2) { RightMargin = p8 });
        bar.AddView(_artBtn, new LinearLayout.LayoutParams(-2, -2) { RightMargin = p8 });
        bar.AddView(close);
        // one line of buttons of one height: on a narrow screen the bar scrolls sideways instead of wrapping its last button
        foreach (var b in new[] { open, add, _artBtn, close }) b.SetSingleLine(true);
        var barScroll = Scroller();
        barScroll.AddView(bar);
        root.AddView(barScroll);

        _search = UiUtil.StyleInput(this, new EditText(this) { Hint = "Search the shelf" });
        _search.SetSingleLine(true);
        _search.ImeOptions = ImeAction.Search;
        _search.TextChanged += (_, _) => Rebuild();
        _search.EditorAction += (_, e) =>
        {
            e.Handled = true;
            var top = _rows.FirstOrDefault(r => r.Entry != null);
            if (top != null) OnTap(top);
        };
        // the search box and the order (one button that steps A-Z > Recent > Most played)
        var searchRow = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        searchRow.SetGravity(GravityFlags.CenterVertical);
        searchRow.AddView(_search, UiUtil.RowParams(this, 1f));
        _sortBtn = UiUtil.Btn(this, "");
        // as wide as its longest text, so the search box beside it keeps its width when the order changes
        _sortBtn.SetMinWidth((int)Math.Ceiling(new[] { "Order: recent", "Order: most played", "Order: A–Z" }.Max(t => _sortBtn.Paint!.MeasureText(t)))
            + _sortBtn.PaddingLeft + _sortBtn.PaddingRight);
        _sortBtn.Click += (_, _) => { _sort = (ShelfSort)(((int)_sort + 1) % 3); UpdateSortButton(); Rebuild(); };
        UpdateSortButton();
        searchRow.AddView(_sortBtn, UiUtil.RowParams(this, last: true));
        root.AddView(searchRow, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = p8 / 2 });

        // category + region chips (only when a folder with an index.csv is loaded)
        var chips = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _catRow = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        _regionRow = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        foreach (var row in new[] { _catRow, _regionRow })
        {
            var hs = Scroller();
            hs.AddView(row);
            chips.AddView(hs, new LinearLayout.LayoutParams(-1, -2) { BottomMargin = p8 / 2 });
            if (row == _catRow) _catScroll = hs;
        }
        _chips = chips;
        _chips.Visibility = ViewStates.Gone;
        root.AddView(chips);
        // system chips: the library's one system filter (a chip per system with games, and All), for indexed and scanned folders
        // alike. The tile grid (LibraryActivity.Systems.cs) is only where Close game lands; it is not a second filter in the bar.
        _systemRow = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        var sysScroll = Scroller();
        sysScroll.AddView(_systemRow);
        _systems = sysScroll;
        _systems.Visibility = ViewStates.Gone;
        // the system row first, above the category and region chips: the widest choice before the narrower ones
        root.AddView(sysScroll, root.IndexOfChild(chips), new LinearLayout.LayoutParams(-1, -2) { BottomMargin = p8 / 2 });

        _empty = UiUtil.Label(this, 14);
        _empty.SetTextColor(UiUtil.Dim);
        _empty.Text = "Empty garage.\nAdd a folder of your own game backups (\"Add folder…\") and they line up here, or open a single file with \"Open game…\".\n\nCopy your Definitive folder to the phone and add it here: its index.csv gives titles, categories (Games, Translations, Homebrew, …) and regions.";
        _empty.SetPadding(0, p8 * 2, 0, 0);
        root.AddView(_empty);

        _adapter = new RowAdapter(this);
        _list = new ListView(this) { Adapter = _adapter };
        _list.Divider = null;
        _list.FastScrollEnabled = true;
        _list.ItemClick += (_, e) => OnTap(_rows[e.Position]);
        _list.ItemLongClick += (_, e) => OnLong(_rows[e.Position]);
        root.AddView(CreateFirmwareView(), new LinearLayout.LayoutParams(-1, -2)); // the filtered system's BIOS files (LibraryActivity.Firmware.cs)
        // the shelf with the A-Z picker down its right edge (LetterStrip: tap, drag, or D-pad Up / Down)
        var shelf = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        _list.FastScrollEnabled = false; // the picker replaces the plain fast-scroll thumb
        shelf.AddView(_list, new LinearLayout.LayoutParams(0, -1, 1f));
        _letters = new LetterStrip(this) { Jump = pos => _list.SetSelectionFromTop(pos, 0) };
        _letters.SetPadding(0, (int)(4 * d), 0, (int)(4 * d));
        shelf.AddView(_letters, new LinearLayout.LayoutParams((int)(30 * d), -1) { LeftMargin = p8 / 2 });
        _shelf = shelf;
        root.AddView(shelf, new LinearLayout.LayoutParams(-1, 0, 1f));
        root.AddView(CreateSystemsView(), new LinearLayout.LayoutParams(-1, 0, 1f)); // in the shelf's place when shown
        // D-pad: the search box sits between the buttons and the shelf (the focus search would skip it from the right-hand
        // buttons and from the list)
        _search.Id = View.GenerateViewId();
        _list.NextFocusUpId = _search.Id;
        _list.Id = View.GenerateViewId();
        _letters.NextFocusLeftId = _list.Id;
        foreach (var v in new View[] { open, add, _artBtn, close }) v.NextFocusDownId = _search.Id;
        SetContentView(frame);
        Tv.Setup(this); // focus ring; on a TV landscape and overscan margins
    }

    bool _focusPlaced;

    /// <summary>D-pad / remote: once the shelf has games, the focus starts on the first one (not on the buttons above), unless
    /// the user already moved it there. Once per visit.</summary>
    void FocusFirstGame()
    {
        if (_focusPlaced || _list.IsInTouchMode) return;
        int first = _rows.FindIndex(r => r.Entry != null);
        if (first < 0) return;
        var f = CurrentFocus;
        if (f != null && f != _openBtn) return; // the user is somewhere already
        _focusPlaced = true;
        _list.RequestFocus();
        _list.SetSelection(first);
    }

    protected override void OnResume()
    {
        base.OnResume();
        _focusPlaced = false;
        OnBoxArtChanged();
        Reload();
    }

    protected override void OnPause()
    {
        _cts?.Cancel();
        GetSharedPreferences(PrefsName, FileCreationMode.Private)!.Edit()!.PutString("category", _category)!.PutInt("region", (int)_region)!.PutInt("system", _system is { } s ? (int)s : -1)!.PutInt("sort", (int)_sort)!.Apply();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        _destroyed = true;
        _cts?.Cancel();
        _artCts.Cancel();
        RecycleSystemBitmaps();
        base.OnDestroy();
    }

    void Reload()
    {
        LoadGroupSettings(); // LibraryActivity.Groups.cs
        (_recent, _folders, _favs) = LibraryStore.LoadAll(this);
        _stats = LibraryStore.LoadStats(this);
        _patched = PatchStore.Load(this);
        Rebuild();
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var patched = _patched.ToList();
        if (patched.Count > 0)
            Task.Run(() =>
            {
                var problems = new Dictionary<string, string>();
                foreach (var p in patched) if (PatchProblem(p) is { } why) problems[ProblemKey(p)] = why;
                RunOnUiThread(() =>
                {
                    if (_destroyed || cts.IsCancellationRequested) return;
                    _patchProblems.Clear();
                    foreach (var kv in problems) _patchProblems[kv.Key] = kv.Value;
                    Rebuild();
                });
            });
        var folders = _folders.ToList();
        StartFirmwareScan(folders.Select(f => f.uri).ToList(), cts.Token); // LibraryActivity.Firmware.cs
        foreach (var (uri, name) in folders)
        {
            string u = uri, n = name;
            Task.Run(() =>
            {
                IndexedFolder? idx = null;
                List<LibEntry>? games = null;
                void Partial(List<LibEntry> list, string status) => RunOnUiThread(() =>
                {
                    if (_destroyed || cts.IsCancellationRequested) return;
                    _scans[u] = list;
                    _scanStatus[u] = status;
                    foreach (var g in list) { _artByUri[g.Uri] = g.Art; if (g.Rom != null) _romByUri[g.Uri] = g.Rom; }
                    Rebuild();
                });
                try
                {
                    idx = LibraryStore.ScanIndexed(this, u, n, cts.Token);
                    if (idx == null && !cts.IsCancellationRequested)
                    {
                        // the list the last scan saved at once, then a scan that opens only new or changed files
                        var quick = LibraryStore.FromCache(this, u, n);
                        if (quick != null) Partial(quick, "checking for changes…");
                        games = LibraryStore.Scan(this, u, n, cts.Token, quick != null ? (_, st) => Partial(quick, st) : Partial);
                    }
                }
                catch { idx = null; games = null; }   // permission revoked / folder deleted
                if (cts.IsCancellationRequested) return;
                RunOnUiThread(() =>
                {
                    if (_destroyed || cts.IsCancellationRequested) return;
                    if (idx != null)
                    {
                        _indexed[u] = idx;
                        _scans.Remove(u);
                        foreach (var g in idx.Games) { _artByUri[g.Uri] = g.Art; if (g.Key != null) _byKey[g.Key] = g; }
                        BuildChips();
                    }
                    else
                    {
                        _indexed.Remove(u);
                        _scanStatus.Remove(u);
                        _scans[u] = games;
                        if (games != null) foreach (var g in games) { _artByUri[g.Uri] = g.Art; if (g.Rom != null) _romByUri[g.Uri] = g.Rom; }
                    }
                    Rebuild();
                });
            });
        }
    }

    /// <summary>BEAMRACER in Chakra Petch Bold Italic: BEAM in Ink, RACER in the beam gradient (decoration only).</summary>
    TextView Wordmark()
    {
        var w = new TextView(this) { Typeface = UiUtil.Display(this), TextSize = 30 };
        var s = new Android.Text.SpannableString("BEAMRACER");
        s.SetSpan(new Android.Text.Style.ForegroundColorSpan(UiUtil.Fg), 0, 4, Android.Text.SpanTypes.ExclusiveExclusive);
        s.SetSpan(new BeamSpan(), 4, 9, Android.Text.SpanTypes.ExclusiveExclusive);
        w.TextFormatted = s;
        w.LetterSpacing = 0.02f;
        return w;
    }

    /// <summary>Fills "RACER" of the wordmark with the beam gradient (magenta to amber), measured from the text itself.</summary>
    sealed class BeamSpan : Android.Text.Style.CharacterStyle, Android.Text.Style.IUpdateAppearance
    {
        public override void UpdateDrawState(Android.Text.TextPaint? tp)
        {
            if (tp == null) return;
            float x0 = tp.MeasureText("BEAM"), x1 = x0 + tp.MeasureText("RACER");
            int[] cols = { unchecked((int)NesCore.Branding.Theme.Magenta), unchecked((int)NesCore.Branding.Theme.Orange), unchecked((int)NesCore.Branding.Theme.Amber) };
            tp.SetShader(new LinearGradient(x0, 0, x1, 0, cols, new[] { 0f, 0.55f, 1f }, Shader.TileMode.Clamp!));
        }
    }

    // ------------------------------------------------------------ chips (category / region)
    TextView Chip(string text, bool on, Action click) => UiUtil.FilterChip(this, text, on, click);

    /// <summary>A sideways-scrolling row with faded edges (24 dp), so a row that goes on past the screen shows that it does.</summary>
    HorizontalScrollView Scroller()
    {
        var hs = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false, HorizontalFadingEdgeEnabled = true };
        hs.SetFadingEdgeLength(UiUtil.Px(this, 24));
        return hs;
    }

    /// <summary>The console a library entry is for: its library entry's (indexed and scanned folders read it from the file, zips
    /// included), else by its file name (a recent zip opened from outside the folders counts as NES).</summary>
    static ConsoleSystem SystemOf(LibEntry e) => e.Rom?.System ?? e.RanAs ?? RomFiles.SystemOfName(e.Name) ?? NesCore.Music.MusicFormats.SystemOfName(e.Name) ?? ConsoleSystem.Nes;

    /// <summary>A music rip: listed under its console and under "Music" too.</summary>
    static bool IsMusic(LibEntry e) => e.Rom?.IsMusic ?? NesCore.Music.MusicFormats.IsMusicName(e.Name);

    /// <summary>The systems an entry counts under (its own, and "Music" for a music rip).</summary>
    static IEnumerable<ConsoleSystem> SystemsOf(LibEntry e)
    {
        var s = SystemOf(e);
        yield return s;
        if (s != ConsoleSystem.Music && IsMusic(e)) yield return ConsoleSystem.Music;
    }

    /// <summary>The system chips: only when the library has games of more than one system (or a filter is set).</summary>
    void BuildSystemChips()
    {
        UpdateSystemsView(); // LibraryActivity.Systems.cs
        _systemRow.RemoveAllViews();
        // the same tiles as the Systems view (LibrarySystems: firmware files are not games, the PC Engine CD has its own chip)
        var tiles = SystemTiles();
        if (tiles.Count < 2 && _system == null) { _systems.Visibility = ViewStates.Gone; return; }
        _systems.Visibility = ViewStates.Visible;
        foreach (var c in LibrarySystems.Chips(tiles, _system, GameCount()))
        {
            var sys = c.System; // null: All systems
            _systemRow.AddView(Chip(c.System == null ? "All systems " + c.Games : c.Name + " " + c.Games, _system == sys, () => { _system = sys; BuildChips(); Rebuild(); }));
        }
    }

    void BuildChips()
    {
        _catRow.RemoveAllViews();
        _regionRow.RemoveAllViews();
        if (_indexed.Count == 0) { _chips.Visibility = ViewStates.Gone; return; }
        _chips.Visibility = ViewStates.Visible;
        // folder chips only where they say more than the system chips (a one-folder-per-system tree would list every system twice)
        var games = _indexed.Values.SelectMany(f => f.Games).Select(g => g.Rom!); // the folder rule: LibrarySystems.FolderViews
        var folders = LibrarySystems.FolderViews(games, RomIndex.KnownCategories, _system);
        if (_category.Length > 0 && !folders.Any(f => f.Category == _category)) _category = "";
        _catScroll.Visibility = folders.Count > 0 ? ViewStates.Visible : ViewStates.Gone;
        if (folders.Count > 0)
            _catRow.AddView(Chip("All folders " + folders.Sum(f => f.Games), _category.Length == 0, () => { _category = ""; BuildChips(); Rebuild(); }));
        foreach (var (c, n) in folders)
        {
            string cat = c;
            _catRow.AddView(Chip(RomIndex.CategoryLabel(c) + " " + n, _category == c, () => { _category = cat; BuildChips(); Rebuild(); }));
        }
        foreach (var r in new[] { RegionGroup.None, RegionGroup.Usa, RegionGroup.Europe, RegionGroup.Japan, RegionGroup.World, RegionGroup.Other })
        {
            var rg = r;
            _regionRow.AddView(Chip(RomIndex.RegionLabel(r), _region == r, () => { _region = rg; BuildChips(); Rebuild(); }));
        }
    }

    // ------------------------------------------------------------ rows
    bool IsFav(LibEntry e) => e.Patch != null ? e.Patch.Game.Favourite : _favs.Contains(e.FavKey) || _favs.Contains(e.Uri);

    static string ProblemKey(PatchRecord p) => p.Game.Rom + "\t" + p.Game.Patch;

    /// <summary>Why a patched game cannot be opened (ROM / patch moved, deleted, access revoked, or the ROM not found yet), or null.</summary>
    string? PatchProblem(PatchRecord p)
    {
        if (p.Game.Rom.Length == 0) return "ROM not found yet: open \"" + p.RomFile + "\" once and this entry picks it up";
        if (!LibraryStore.CanRead(this, p.Game.Rom)) return "ROM missing: " + p.RomFile;
        if (!LibraryStore.CanRead(this, p.Game.Patch)) return "Patch missing: " + p.PatchFile;
        return null;
    }

    /// <summary>A patched game as a row: the base ROM's index entry, art and folder when it is in a scanned folder.</summary>
    LibEntry PatchedEntry(PatchRecord p, Dictionary<string, LibEntry> baseByUri)
    {
        var e = new LibEntry { Uri = p.Game.Rom, Name = p.RomFile, LastPlayed = p.Game.LastPlayed, Key = p.RomKey, Patch = p,
                               Problem = _patchProblems.GetValueOrDefault(ProblemKey(p)) };
        LibEntry? b = null;
        if (p.Game.Rom.Length > 0) baseByUri.TryGetValue(p.Game.Rom, out b);
        if (b == null && p.RomKey != null) _byKey.TryGetValue(p.RomKey, out b);
        if (b != null) { e.Rom = b.Rom; e.Art = b.Art; e.Folder = b.Folder; }
        else if (p.Game.Rom.Length > 0 && _artByUri.TryGetValue(p.Game.Rom, out var a)) e.Art = a;
        return e;
    }

    static bool MatchPatched(LibEntry e, string[] words) => words.Length == 0 ||
        RomIndex.MatchesText(e.Title + " patched " + e.Patch!.PatchFile + " " + (e.Rom != null ? e.Rom.Title + " " + e.Rom.Tags : e.Name), words);

    // a recent / favourite entry shown with the index's title and art when its CRC key is in an indexed folder
    LibEntry Resolve(LibEntry r)
    {
        if (r.Key != null && _byKey.TryGetValue(r.Key, out var g))
            return new LibEntry { Uri = r.Uri, Name = r.Name, LastPlayed = r.LastPlayed, Key = r.Key, Rom = g.Rom, Art = g.Art, Folder = g.Folder, RanAs = r.RanAs };
        if (r.Art == null && _artByUri.TryGetValue(r.Uri, out var a)) r.Art = a;
        if (r.Rom == null && _romByUri.TryGetValue(r.Uri, out var rom)) r.Rom = rom; // its system, title and region from the scan
        return r;
    }

    void Rebuild()
    {
        _rows.Clear();
        _playedByKey.Clear();
        foreach (var r in _recent) if (r.Key != null && r.LastPlayed > _playedByKey.GetValueOrDefault(r.Key)) _playedByKey[r.Key] = r.LastPlayed;
        var words = RomIndex.SearchWords(_search.Text ?? "");
        BuildSystemChips();
        UpdateFirmwareView();
        bool Match(LibEntry e) => !IsFirmware(e) && (_system == null || SystemsOf(e).Contains(_system.Value)) &&
            (e.Patch != null ? MatchPatched(e, words) : words.Length == 0 || (e.Rom != null ? RomIndex.Matches(e.Rom, words) : RomIndex.MatchesText(e.Name, words)));

        // patched games: built against the base ROMs found in the folders
        var baseByUri = new Dictionary<string, LibEntry>();
        foreach (var f in _indexed.Values) foreach (var g in f.Games) baseByUri.TryAdd(g.Uri, g);
        foreach (var sc in _scans.Values) if (sc != null) foreach (var g in sc) baseByUri.TryAdd(g.Uri, g);
        var patchedRows = _patched.Select(p => PatchedEntry(p, baseByUri)).OrderBy(e => e.Title, StringComparer.OrdinalIgnoreCase).ToList();
        var placed = new HashSet<LibEntry>();
        // the patched games of a base ROM, right after it (each listed once, at its first base)
        void AddPatchedAfter(LibEntry g)
        {
            foreach (var pe in patchedRows)
                if (!placed.Contains(pe) && pe.Patch!.OfRom(g.Uri, g.Key) && Match(pe)) { placed.Add(pe); _rows.Add(new Row { Entry = pe }); }
        }

        // favourites: indexed games, scanned games and recents whose key is starred (deduplicated by key)
        var favRows = new List<LibEntry>();
        if (_favs.Count > 0 || patchedRows.Any(p => p.Patch!.Game.Favourite))
        {
            var seen = new HashSet<string>();
            void Consider(LibEntry e) { if (IsFav(e) && seen.Add(e.FavKey) && Match(e)) favRows.Add(e); }
            foreach (var pe in patchedRows) if (pe.Patch!.Game.Favourite && Match(pe)) favRows.Add(pe);
            foreach (var r in _recent) Consider(Resolve(r));
            foreach (var f in _indexed.Values) foreach (var g in f.Games) Consider(g);
            foreach (var s in _scans.Values) if (s != null) foreach (var g in s) Consider(g);
            favRows.Sort((a, b) => string.Compare(a.Rom?.SortTitle ?? a.Title, b.Rom?.SortTitle ?? b.Title, StringComparison.OrdinalIgnoreCase));
        }
        if (favRows.Count > 0)
        {
            _rows.Add(new Row { Header = "★ Favourites" });
            foreach (var e in favRows) _rows.Add(new Row { Entry = e });
        }
        var recentRows = _recent.Select(Resolve).Concat(patchedRows.Where(p => p.LastPlayed > 0)).Where(Match)
            .OrderByDescending(e => e.LastPlayed).Take(LibraryStore.MaxRecent).ToList();
        if (recentRows.Count > 0)
        {
            _rows.Add(new Row { Header = "Recently played" });
            foreach (var r in recentRows) _rows.Add(new Row { Entry = r, IsRecent = true });
        }
        foreach (var (uri, name) in _folders)
        {
            if (_indexed.TryGetValue(uri, out var idx))
            {
                var byRom = new Dictionary<RomEntry, LibEntry>(idx.Games.Count);
                foreach (var g in idx.Games) byRom[g.Rom!] = g;
                var q = new LibraryQuery { Text = _search.Text ?? "", Category = _category.Length == 0 ? null : _category, Regions = _region, System = _system };
                var shown = Ordered(idx.Index.Query(q).Where(byRom.ContainsKey).Select(r => byRom[r]), sorted: true);
                string what = (_category.Length == 0 ? "all" : RomIndex.CategoryLabel(_category)) + (_region != RegionGroup.None ? ", " + RomIndex.RegionLabel(_region) : "");
                var head = new Row { FolderUri = uri };
                _rows.Add(head);
                int n = AddShelf(shown, AddPatchedAfter); // a card per game (LibraryActivity.Groups.cs)
                string count = _grouped ? GameGroups.CountText(n, shown.Count) : shown.Count.ToString(CultureInfo.CurrentCulture);
                head.Header = $"{name} · {what} ({count} of {idx.Games.Count})" + (idx.Missing > 0 ? $" · {idx.Missing} files from index.csv not found" : "") +
                              (idx.FromCache ? "" : $" · indexed in {idx.TotalMs:0} ms");
            }
            else if (_scans.TryGetValue(uri, out var games))
            {
                if (games == null) _rows.Add(new Row { Header = name + " - not accessible (long-press to remove)", FolderUri = uri });
                else
                {
                    var shown = Ordered(games.Where(Match), sorted: false);
                    var head = new Row { FolderUri = uri };
                    _rows.Add(head);
                    int n = AddShelf(shown, AddPatchedAfter); // a card per game (LibraryActivity.Groups.cs)
                    bool filtered = words.Length > 0 || _system != null;
                    string count = _grouped ? GameGroups.CountText(n, shown.Count) + (filtered ? " of " + games.Count : "")
                        : (filtered ? shown.Count + " of " : "") + games.Count;
                    head.Header = name + " (" + count + ")" + (_scanStatus.TryGetValue(uri, out var st) ? " · " + st : "");
                }
            }
            else _rows.Add(new Row { Header = name + " - scanning…", FolderUri = uri });
        }
        // patched games whose ROM is not in a folder (opened with "Open game…"), or found by a search that hid their base ROM
        var rest = patchedRows.Where(pe => !placed.Contains(pe) && Match(pe) &&
                                           (words.Length > 0 || pe.Patch!.Game.Rom.Length == 0 || !baseByUri.ContainsKey(pe.Patch.Game.Rom))).ToList();
        if (rest.Count > 0)
        {
            _rows.Add(new Row { Header = "Patched games" });
            foreach (var pe in rest) _rows.Add(new Row { Entry = pe });
        }
        _empty.Visibility = _rows.Count == 0 && words.Length == 0 && _systemsView.Visibility != ViewStates.Visible ? ViewStates.Visible : ViewStates.Gone;
        _adapter.NotifyDataSetChanged();
        UpdateLetters();
        FocusFirstGame();
        DumpIfAsked(); // the test hook (LibraryActivity.Groups.cs)
    }

    /// <summary>A folder's games in the shelf's order: A-Z by sort title (an index is in that order already), or played games
    /// first (PlayStats: most recent / most often), the rest after in title order.</summary>
    List<LibEntry> Ordered(IEnumerable<LibEntry> games, bool sorted)
    {
        var list = sorted ? games.ToList() : games.OrderBy(SortTitle, StringComparer.Ordinal).ToList();
        if (_sort == ShelfSort.Name) return list;
        return _stats.Order(list, _sort, e => e.PlayKey, HistoryLast);
    }

    /// <summary>A game's last play from the library's own history (its recent entry, or the recent list's entry for its key), for
    /// the play stats that do not know it yet (a game played before the counts were kept sorts as played too). 0 = never.</summary>
    long HistoryLast(LibEntry e) => e.LastPlayed > 0 ? e.LastPlayed : e.Key != null ? _playedByKey.GetValueOrDefault(e.Key) : 0;

    static string SortTitle(LibEntry e) => e.Rom?.SortTitle is { Length: > 0 } st ? st : RomIndex.SortKey(e.Title);

    /// <summary>The A-Z picker's letters for the shelf rows (shown for the A-Z order only, with a few dozen games or more).</summary>
    void UpdateLetters()
    {
        int shelfRows = 0;
        foreach (var r in _rows) if (r.Shelf) shelfRows++;
        bool show = _sort == ShelfSort.Name && shelfRows >= 20 && _systemsView.Visibility != ViewStates.Visible;
        _letters.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
        if (!show) return;
        _letters.SetStarts(ShelfLetters.Starts(_rows.Count, i => _rows[i] is { Shelf: true, Entry: { } e } ? LetterOf(e) : '\0'));
    }

    static char LetterOf(LibEntry e)
    {
        string st = SortTitle(e);
        char c = st.Length > 0 ? char.ToUpperInvariant(st[0]) : '#';
        return c is >= 'A' and <= 'Z' ? c : '#';
    }

    void UpdateSortButton()
    {
        _sortBtn.Text = _sort switch { ShelfSort.Recent => "Order: recent", ShelfSort.MostPlayed => "Order: most played", _ => "Order: A–Z" };
        _sortBtn.ContentDescription = _sortBtn.Text + ". Tap for the next order.";
    }

    // ------------------------------------------------------------ actions
    void OnTap(Row r)
    {
        if (r.Entry != null) OpenEntry(r.Entry, cardboard: false);
    }

    /// <summary>Returns the game to MainActivity (cardboard: to open it in the Cardboard view).</summary>
    void OpenEntry(LibEntry e, bool cardboard)
    {
        if (e.Patch != null) { OpenPatched(e.Patch, cardboard); return; }
        if (!LibraryStore.CanRead(this, e.Uri))
        {
            new AlertDialog.Builder(this)!.SetTitle("File not accessible")!
                .SetMessage("\"" + e.Name + "\" can no longer be opened (moved, deleted or access revoked). Remove it from the list?")!
                .SetPositiveButton("Remove", (_, _) => { LibraryStore.RemoveRecent(this, e.Uri); Reload(); })!
                .SetNegativeButton("Keep", (_, _) => { })!.Show();
            return;
        }
        var i = new Intent();
        i.SetData(Android.Net.Uri.Parse(e.Uri));
        i.PutExtra(ExtraName, e.Name);
        if (cardboard) i.PutExtra(ExtraCardboard, true);
        SetResult(Result.Ok, i);
        Finish();
    }

    /// <summary>Returns ROM + patch to MainActivity, or explains why the patched game cannot be opened.</summary>
    void OpenPatched(PatchRecord p, bool cardboard = false)
    {
        var why = PatchProblem(p);
        if (why != null)
        {
            new AlertDialog.Builder(this)!.SetTitle("Cannot open " + p.Name)!
                .SetMessage(why + ".\n\n" + (p.Game.Rom.Length == 0 ? "" : "The file was moved, deleted or access to it was revoked. ") +
                            "Remove this patched game from the library? Its saves are kept.")!
                .SetPositiveButton("Remove", (_, _) => { PatchStore.Remove(this, p); Reload(); })!
                .SetNegativeButton("Keep", (_, _) => { })!.Show();
            return;
        }
        Return(p.Game.Rom, p.RomFile, p.Game.Patch, cardboard);
    }

    void Return(string romUri, string name, string? patchUri, bool cardboard = false)
    {
        var i = new Intent();
        i.SetData(Android.Net.Uri.Parse(romUri));
        i.PutExtra(ExtraName, name);
        if (patchUri != null) i.PutExtra(ExtraPatch, patchUri);
        if (cardboard) i.PutExtra(ExtraCardboard, true);
        SetResult(Result.Ok, i);
        Finish();
    }

    void OnLongPatched(PatchRecord p)
    {
        var items = new List<(string text, Action act)>
        {
            ("Open", () => OpenPatched(p)),
            ("Play in Cardboard (3-D viewer)", () => OpenPatched(p, cardboard: true)),
            ("Rename…", () => RenamePatched(p)),
            (p.Game.Favourite ? "Remove from favourites" : "Add to favourites", () => { PatchStore.SetFavourite(this, p, !p.Game.Favourite); Rebuild(); }),
            ("Remove from library", () =>
                new AlertDialog.Builder(this)!.SetTitle("Remove " + p.Name)!
                    .SetMessage("Forget this ROM + patch combination? The ROM, the patch file and the patched game's saves are not deleted; " +
                                "applying the patch again brings the saves back.")!
                    .SetPositiveButton("Remove", (_, _) => { PatchStore.Remove(this, p); Reload(); })!
                    .SetNegativeButton("Cancel", (_, _) => { })!.Show()),
        };
        // a list dialog cannot also show a message: the patch / ROM file names go into a two-line title
        float d = Resources!.DisplayMetrics!.Density;
        var head = new TextView(this) { Text = p.Name + "\nPatched: " + p.PatchFile + " · ROM: " + p.RomFile, TextSize = 15 };
        head.SetPadding((int)(24 * d), (int)(18 * d), (int)(24 * d), (int)(6 * d));
        new AlertDialog.Builder(this)!.SetCustomTitle(head)!
            .SetItems(items.Select(i => i.text).ToArray(), (_, a) => items[a.Which].act())!
            .SetNegativeButton("Cancel", (_, _) => { })!.Show();
    }

    void RenamePatched(PatchRecord p)
    {
        var edit = new EditText(this) { Text = p.Name };
        UiUtil.StyleInput(this, edit); // the control tokens (NesCore.Branding.ControlTokens)
        edit.SetSingleLine(true);
        edit.SelectAll();
        float d = Resources!.DisplayMetrics!.Density;
        var frame = new FrameLayout(this);
        frame.SetPadding((int)(20 * d), (int)(8 * d), (int)(20 * d), 0);
        frame.AddView(edit);
        FocusRing.Attach(new AlertDialog.Builder(this)!.SetTitle("Rename patched game")!
            .SetMessage("Empty = default name (" + NesCore.Library.PatchedGame.DefaultName(p.RomFile, p.PatchFile) + "). Its saves keep their file names.")!
            .SetView(frame)!
            .SetPositiveButton("Rename", (_, _) => { PatchStore.Rename(this, p, edit.Text ?? ""); Rebuild(); })!
            .SetNegativeButton("Cancel", (_, _) => { })!.Show()!);
    }

    /// <summary>Long-press "Apply patch…" on a ROM: pick the patch, then open the ROM patched (remembered once it loads).</summary>
    void PickPatchFor(LibEntry e)
    {
        if (!LibraryStore.CanRead(this, e.Uri)) { Toast.MakeText(this, "\"" + e.Name + "\" can no longer be opened", ToastLength.Long)!.Show(); return; }
        _patchForRom = e.Uri;
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
        try { StartActivityForResult(intent, RequestPatchPick); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void OnLong(Row r)
    {
        if (r.Entry?.Patch != null) { OnLongPatched(r.Entry.Patch); return; }
        if (r.FolderUri != null)
        {
            string u = r.FolderUri;
            new AlertDialog.Builder(this)!.SetTitle("Remove folder")!.SetMessage("Stop scanning this folder? Your files are not touched.")!
                .SetPositiveButton("Remove", (_, _) => { LibraryStore.RemoveFolder(this, u); _scans.Remove(u); _indexed.Remove(u); BuildChips(); Reload(); })!
                .SetNegativeButton("Cancel", (_, _) => { })!.Show();
            return;
        }
        if (r.Entry == null) return;
        ShowDetails(r);
    }

    /// <summary>
    /// A game's details (long press, or the remote's long press on OK): its title, system, region, category, file, folder and
    /// how often and when it was played, with Play, Play in Cardboard (the game opens straight in the Cardboard view, for a phone
    /// VR viewer), the favourite star, Apply patch and, for a recent copy, Remove from recently played.
    /// </summary>
    void ShowDetails(Row r)
    {
        var e = r.Entry!;
        float d = Resources!.DisplayMetrics!.Density;
        int p8 = (int)(8 * d);
        var box = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetPadding(p8 * 3, p8 * 2, p8 * 3, p8);
        var title = UiUtil.TitleText(this, e.Title, 20);
        box.AddView(title);
        if (e.Rom?.Tags is { Length: > 0 } tags) { var t = UiUtil.Mono(this, 12); t.SetTextColor(UiUtil.Dim); t.Text = tags; box.AddView(t); }
        var facts = new List<(string, string)> { ("System", ConsoleSystems.Name(SystemOf(e))) };
        if (e.Rom != null)
        {
            facts.Add(("Category", e.Rom.CategoryLabel));
            if (e.Rom.Region.Length > 0) facts.Add(("Region", e.Rom.Region));
            if (e.Rom.Verified) facts.Add(("Dump", "verified ✓"));
        }
        facts.Add(("File", e.Rom?.FileName ?? e.Name));
        if (e.Folder != null) facts.Add(("Folder", e.Folder));
        int plays = _stats.Plays(e.PlayKey);
        long last = Math.Max(_stats.Last(e.PlayKey), HistoryLast(e));
        facts.Add(("Played", plays == 0 && last == 0 ? "never" : (plays > 0 ? plays + (plays == 1 ? " time" : " times") : "")
            + (last > 0 ? (plays > 0 ? ", last " : "last ") + DateTimeOffset.FromUnixTimeMilliseconds(last).LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture) : "")));
        foreach (var (k, v) in facts)
        {
            var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
            var kt = UiUtil.Label(this, 13); kt.SetTextColor(UiUtil.Dim); kt.Text = k;
            var vt = UiUtil.Label(this, 13); vt.Text = v;
            row.AddView(kt, new LinearLayout.LayoutParams((int)(84 * d), -2));
            row.AddView(vt, new LinearLayout.LayoutParams(0, -2, 1f));
            box.AddView(row, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p8 / 2 });
        }
        AlertDialog? dlg = null;
        Button Act(string text, Action a, bool primary = false)
        {
            var b = primary ? UiUtil.PrimaryBtn(this, text) : UiUtil.Btn(this, text);
            b.Click += (_, _) => { dlg?.Dismiss(); a(); };
            box.AddView(b, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p8 });
            return b;
        }
        var play = Act("Play", () => OnTap(r), primary: true);
        Act("Play in Cardboard (3-D viewer)", () => OpenEntry(e, cardboard: true));
        bool fav = IsFav(e);
        Act(fav ? "Remove from favourites" : "★ Add to favourites", () =>
        {
            if (!fav) LibraryStore.ToggleFavourite(this, e.FavKey);
            else foreach (var k in new[] { e.FavKey, e.Uri }.Distinct()) if (_favs.Contains(k)) LibraryStore.ToggleFavourite(this, k);
            _favs = LibraryStore.LoadAll(this).favourites;
            Rebuild();
        });
        AddGroupActions(r, (text, a) => Act(text, a)); // a game's versions and its default (LibraryActivity.Groups.cs)
        Act("Apply patch… (IPS / UPS / BPS)", () => PickPatchFor(e));
        if (r.IsRecent) Act("Remove from recently played", () => { LibraryStore.RemoveRecent(this, e.Uri); Reload(); });
        var scroll = new ScrollView(this);
        scroll.AddView(box);
        dlg = new AlertDialog.Builder(this)!.SetView(scroll)!.SetNegativeButton("Close", (_, _) => { })!.Create()!;
        dlg.Show();
        FocusRing.Attach(dlg);
        UiUtil.StyleDialog(this, dlg);
        play.RequestFocus();
    }

    /// <summary>Every picker this screen opens goes through <see cref="Tv.Picker"/> (TVs often have none).</summary>
    public override void StartActivityForResult(Intent? intent, int requestCode)
    {
        if (Tv.Picker(this, intent) is { } i) base.StartActivityForResult(i, requestCode);
    }

    void AddFolder()
    {
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission | ActivityFlags.GrantPrefixUriPermission);
        try { StartActivityForResult(intent, RequestTree); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open folder picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == RequestPatchPick)
        {
            var rom = _patchForRom;
            _patchForRom = null;
            if (resultCode != Result.Ok || data?.Data == null || rom == null) return;
            try { ContentResolver!.TakePersistableUriPermission(data.Data, ActivityFlags.GrantReadUriPermission); } catch { }
            Return(rom, "", data.Data.ToString());
            return;
        }
        if (requestCode != RequestTree || resultCode != Result.Ok || data?.Data == null) return;
        var uri = data.Data;
        try { ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission); }
        catch (Exception ex) { Toast.MakeText(this, "Could not keep access to the folder: " + ex.Message, ToastLength.Long)!.Show(); return; }
        string name = uri.LastPathSegment ?? "Folder";
        int c = name.LastIndexOfAny(new[] { ':', '/' });
        if (c >= 0 && c < name.Length - 1) name = name.Substring(c + 1);
        LibraryStore.AddFolder(this, uri.ToString()!, name);
        // OnResume follows and reloads
    }

    // ------------------------------------------------------------ thumbnails
    void LoadThumb(ImageView iv, string artUri)
    {
        iv.SetTag(Resource_TagKey, artUri);
        if (_thumbs.TryGetValue(artUri, out var cached)) { iv.SetImageBitmap(cached); return; }
        Task.Run(() =>
        {
            Bitmap? bmp = null;
            try
            {
                var uri = Android.Net.Uri.Parse(artUri)!;
                var o = new BitmapFactory.Options { InJustDecodeBounds = true };
                using (var s = ContentResolver!.OpenInputStream(uri)) BitmapFactory.DecodeStream(s, null, o);
                int sample = 1;
                while (o.OutWidth / (sample * 2) >= 128 && o.OutHeight / (sample * 2) >= 128) sample *= 2;
                var o2 = new BitmapFactory.Options { InSampleSize = sample };
                using (var s = ContentResolver!.OpenInputStream(uri)) bmp = BitmapFactory.DecodeStream(s, null, o2);
            }
            catch { }
            RunOnUiThread(() =>
            {
                if (_destroyed) return;
                // bounded: up to ~256 KB a thumbnail and a library can have thousands. Only references are dropped (no Recycle):
                // a cleared bitmap may still be on screen and is collected once its ImageView lets go
                if (_thumbs.Count >= MaxThumbs) _thumbs.Clear();
                _thumbs[artUri] = bmp;
                if (bmp != null && (iv.GetTag(Resource_TagKey)?.ToString() == artUri)) iv.SetImageBitmap(bmp);
            });
        });
    }

    const int Resource_TagKey = unchecked((int)0x7f0b0001);
    const int MaxThumbs = 256;

    // ------------------------------------------------------------ box art (optional, off by default; NesCore.Library.BoxArt)
    Button _artBtn = null!;
    bool _boxArtOn;
    BoxArtCache? _boxCache;
    readonly CancellationTokenSource _artCts = new();
    readonly SemaphoreSlim _artGate = new(2);
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _wantedArt = new(); // keys of rows on screen
    readonly Dictionary<ImageView, string> _artOfView = new();

    bool BoxArtPref => GetSharedPreferences("nesemu", FileCreationMode.Private)!.GetBoolean(MainActivity.PrefBoxArt, false);

    void OnBoxArtChanged()
    {
        bool on = BoxArtPref;
        _artBtn.Text = on ? "Box art: on" : "Box art: off";
        if (on == _boxArtOn) return;
        _boxArtOn = on;
        _adapter?.NotifyDataSetChanged();
    }

    BoxArtCache BoxCache => _boxCache ??= new BoxArtCache(System.IO.Path.Combine(CacheDir!.AbsolutePath, "boxart"));

    void UnwantArt(ImageView iv)
    {
        if (_artOfView.Remove(iv, out var old)) _wantedArt.TryRemove(old, out _);
    }

    /// <summary>Cached cover at once; else (once per game) downloads it in the background - only while the row is on screen.</summary>
    void LoadBoxArt(ImageView iv, LibEntry e)
    {
        var names = BoxArt.Candidates(e.Rom?.FileName ?? e.Name, e.Rom?.Title, e.Rom?.Region, e.Rom?.Category);
        if (names.Count == 0) return;
        var cache = BoxCache;
        if (cache.CachedPath(names) is { } hit) { LoadThumb(iv, Android.Net.Uri.FromFile(new Java.IO.File(hit))!.ToString()!); return; }
        if (cache.KnownMissing(names)) return;
        string key = "boxart:" + names[0];
        iv.SetTag(Resource_TagKey, key);
        _artOfView[iv] = key;
        _wantedArt[key] = 0;
        var ct = _artCts.Token;
        Task.Run(async () =>
        {
            string? path = null;
            await _artGate.WaitAsync(ct);
            try
            {
                if (!_wantedArt.ContainsKey(key)) return; // scrolled away meanwhile
                path = await cache.GetAsync(names, BoxArtKind.Boxart, ct);
            }
            catch { }
            finally { _artGate.Release(); }
            if (path == null) return;
            RunOnUiThread(() =>
            {
                if (_destroyed || iv.GetTag(Resource_TagKey)?.ToString() != key) return;
                LoadThumb(iv, Android.Net.Uri.FromFile(new Java.IO.File(path))!.ToString()!);
            });
        }, ct);
    }

    sealed class Holder : Java.Lang.Object
    {
        public ImageView Art = null!;
        public TextView Name = null!, Sub = null!;
        /// <summary>A game's number of versions (a tap opens or closes them); gone for one file.</summary>
        public TextView Count = null!;
        public View Card = null!;
    }

    sealed class RowAdapter : BaseAdapter
    {
        readonly LibraryActivity _a;
        public RowAdapter(LibraryActivity a) { _a = a; }
        public override int Count => _a._rows.Count;
        public override Java.Lang.Object? GetItem(int position) => null;
        public override long GetItemId(int position) => position;
        public override int ViewTypeCount => 2;
        public override int GetItemViewType(int position) => _a._rows[position].Header != null ? 0 : 1;
        public override bool IsEnabled(int position) => _a._rows[position].Entry != null || _a._rows[position].FolderUri != null;

        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var a = _a;
            var r = a._rows[position];
            float d = a.Resources!.DisplayMetrics!.Density;
            int p8 = (int)(8 * d);
            if (r.Header != null)
            {
                var h = convertView as TextView;
                if (h == null)
                {
                    h = UiUtil.Label(a, 12);
                    h.Typeface = UiUtil.Semi(a);
                    h.LetterSpacing = 0.08f;
                    h.SetTextColor(UiUtil.Accent);
                    h.SetPadding(p8 / 2, p8 * 3, p8, p8);
                }
                h.Text = r.Header.ToUpperInvariant();
                return h;
            }
            var e = r.Entry!;
            Holder? vh = convertView?.Tag as Holder;
            View view;
            if (convertView == null || vh == null)
            {
                // a cut card: art, then the title in Chakra Petch SemiBold and the details in mono
                var row = new LinearLayout(a) { Orientation = Android.Widget.Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.Background = UiUtil.Card(a);
                row.SetPadding(p8, p8 - p8 / 4, p8, p8 - p8 / 4);
                var iv = new ImageView(a);
                iv.SetScaleType(ImageView.ScaleType.CenterCrop);
                iv.SetBackgroundColor(UiUtil.Bg);
                row.AddView(iv, new LinearLayout.LayoutParams((int)(52 * d), (int)(52 * d)) { RightMargin = p8 + p8 / 2 });
                var col = new LinearLayout(a) { Orientation = Android.Widget.Orientation.Vertical };
                var name = UiUtil.Label(a, 15);
                name.Typeface = UiUtil.Semi(a);
                name.SetSingleLine(true);
                name.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                col.AddView(name);
                var sub = UiUtil.Mono(a, 11);
                sub.SetTextColor(UiUtil.Dim);
                sub.SetSingleLine(true);
                sub.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
                col.AddView(sub);
                row.AddView(col, new LinearLayout.LayoutParams(0, -2, 1f));
                // a game's versions: a chip with their number, tapped to list them under the card
                var count = UiUtil.FilterChip(a, "", false, () => { });
                count.Focusable = false;
                row.AddView(count, new LinearLayout.LayoutParams(-2, -2) { LeftMargin = p8 });
                // spacing between rows
                var wrap = new FrameLayout(a);
                wrap.SetPadding(0, 0, 0, (int)(5 * d));
                wrap.AddView(row);
                wrap.LayoutParameters = new AbsListView.LayoutParams(-1, -2);
                vh = new Holder { Art = iv, Name = name, Sub = sub, Count = count, Card = row };
                var holder = vh;
                count.Click += (_, _) => { if (holder.Count.Tag is Java.Lang.Integer at && at.IntValue() < a._rows.Count && a._rows[at.IntValue()].Group is { } grp) a.ToggleVersions(grp); };
                wrap.Tag = vh;
                view = wrap;
            }
            else view = convertView;

            bool fav = r.Group is { } rg && !r.Version && e.Patch == null ? a.AnyFavourite(rg) : a.IsFav(e);
            vh.Name.Text = r.Version ? (a.IsFav(e) ? "★ " : "") + VersionLine(r)
                : (fav ? "★ " : "") + e.Title + (e.Patch != null ? "  Patched: " + e.Patch.PatchFile : e.Rom != null && e.Rom.Tags.Length > 0 ? "  " + e.Rom.Tags : "");
            string? chip = a.CountChip(r);
            vh.Count.Visibility = chip != null ? ViewStates.Visible : ViewStates.Gone;
            vh.Count.Text = chip ?? "";
            vh.Count.Tag = Java.Lang.Integer.ValueOf(position);
            vh.Count.ContentDescription = chip != null ? GameGroups.VersionsText(r.Group!) + ". Tap to " + (a._expanded.Contains(r.Group!.Key) ? "hide" : "show") + " them." : null;
            var lp = (ViewGroup.MarginLayoutParams)vh.Card.LayoutParameters!;
            int indent = r.Version ? (int)(28 * d) : 0; // a version's card sits under its game's
            if (lp.LeftMargin != indent) { lp.LeftMargin = indent; vh.Card.LayoutParameters = lp; }
            view.Alpha = e.Problem != null ? NesCore.Branding.Theme.DisabledAlpha : 1f;
            var parts = new List<string>();
            if (SystemOf(e) is var sys && sys != ConsoleSystem.Nes) parts.Add(ConsoleSystems.Name(sys)); // NES rows stay as they were
            if (e.Rom != null)
            {
                parts.Add(e.Rom.CategoryLabel);
                if (r.Group is { Expandable: true, RegionTags.Length: > 0 } tg && !r.Version) parts.Add(tg.RegionTags);
                else if (e.Rom.Region.Length > 0) parts.Add(e.Rom.Region);
                if (e.Rom.Verified) parts.Add("✓");
                if (e.Rom.Mapper >= 0) parts.Add("mapper " + e.Rom.Mapper);
            }
            long played = e.Patch != null ? e.LastPlayed : e.LastPlayed > 0 ? e.LastPlayed : e.Key != null ? a._playedByKey.GetValueOrDefault(e.Key) : 0;
            if (e.Problem != null) parts.Insert(0, e.Problem);
            int plays = a._stats.Plays(e.PlayKey);
            if (plays > 1) parts.Add(plays + "× played");
            if (played > 0) parts.Add("Played " + DateTimeOffset.FromUnixTimeMilliseconds(played).LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture));
            else if (e.Rom == null && e.Folder != null) parts.Add(e.Folder);
            vh.Sub.Text = string.Join(" · ", parts);
            vh.Art.SetImageBitmap(null);
            vh.Art.SetTag(Resource_TagKey, null);
            a.UnwantArt(vh.Art);
            if (e.Art != null) a.LoadThumb(vh.Art, e.Art);
            else if (a._boxArtOn) a.LoadBoxArt(vh.Art, e); // optional download (libretro-thumbnails on GitHub)
            return view;
        }
    }
}
