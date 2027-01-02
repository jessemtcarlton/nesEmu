using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NesCore.Library;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The library's games with their versions, as the Windows app's LibraryForm.Groups.cs and from the same shared code
// (NesCore.Library.GameGroups): one row per game playing its preferred version, with the number of versions and their regions;
// the row opens (the arrow, Right / Left) to list every version, and a version can be made the game's default. View > Group
// versions of a game turns it off.
sealed partial class LibraryWindow
{
    readonly GameGroups _grouper = new();
    List<GameGroup<RomEntry>> _groups = [];
    /// <summary>Per row: its game (null while grouping is off) and whether the row is one of the game's versions.</summary>
    List<(GameGroup<RomEntry>? Group, bool Version)> _rowInfo = [];
    readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    int _fileCount;
    string _orderText = "\u0001", _groupSig = "";
    readonly Button _viewBtn = new() { Content = "View ▾", Margin = new Thickness(0, 0, 8, 0) };

    /// <summary>The games shown (selftest); 0 while grouping is off.</summary>
    public int GameCount => L.Grouped ? _groups.Count : 0;
    /// <summary>The files the filters let through (selftest).</summary>
    public int FileCount => _fileCount;
    /// <summary>Whether a row is one of a game's versions (selftest).</summary>
    public bool IsVersionRow(int row) => RowIsVersion(row);
    /// <summary>The game of a row (selftest).</summary>
    public GameGroup<RomEntry>? GroupOfRow(int row) => RowGroup(row);
    /// <summary>The selected row (selftest).</summary>
    public int SelectedRow => _list.SelectedIndex;
    /// <summary>Selects a row (selftest).</summary>
    public void SelectRow(int row) => Select(row);
    /// <summary>The View button's menu items (selftest).</summary>
    public IReadOnlyList<string> ViewItems => (_viewBtn.Flyout as MenuFlyout)?.Items.OfType<MenuItem>().Select(i => i.Header as string ?? "").ToList() ?? [];

    /// <summary>A cell's text as the row shows it (selftest); the title or "" for a row without a game.</summary>
    public string CellText(int row, int column)
    {
        if (row < 0 || row >= _rows.Count) return "";
        var r = row < _rowInfo.Count ? new Row(_rows[row], this, _rowInfo[row].Group, _rowInfo[row].Version) : new Row(_rows[row], this);
        var arrow = GroupArrow(r) is TextBlock { Text: { Length: > 0 } a } ? a + " " : "";
        return GroupTexts(r) is { } t ? (column == 1 ? arrow : "") + t[column] : column == 1 ? r.Entry.Title : "";
    }

    string GroupSignature() => L.Grouped + "|" + L.RegionOrder;

    void InitGroups()
    {
        ToolTip.SetTip(_viewBtn, "Group the versions of a game into one row, and the regions the row prefers.");
        BuildViewMenu();
        _groupSig = GroupSignature();
        Activated += (_, _) => { if (GroupSignature() != _groupSig) { _groupSig = GroupSignature(); Refilter(); } };
    }

    void BuildViewMenu()
    {
        var menu = new MenuFlyout();
        MenuItem Add(ItemCollection into, string text, Action click, bool? check = null, string? tip = null)
        {
            var it = new MenuItem { Header = text };
            if (check is bool c) { it.ToggleType = MenuItemToggleType.CheckBox; it.IsChecked = c; }
            if (tip != null) it.PointerEntered += (_, _) => _status.Text = tip;
            it.Click += (_, _) => click();
            into.Add(it);
            return it;
        }
        Add(menu.Items, "_Group versions of a game", () => SetGrouped(!L.Grouped), L.Grouped, "One row per game; its regions, revisions and dumps open under it (Right).");
        var regions = new MenuItem { Header = "Preferred _regions" };
        regions.PointerEntered += (_, _) => _status.Text = "The version a game's row plays: the first of these regions it came out in.";
        foreach (var choice in GameGroups.RegionChoices)
        {
            string c = choice;
            Add(regions.Items, GameGroups.RegionChoiceName(c).Replace("_", "__", StringComparison.Ordinal), () => SetRegionOrder(c), L.RegionOrder == c);
        }
        bool custom = !GameGroups.RegionChoices.Contains(L.RegionOrder);
        Add(regions.Items, custom ? "Custom: " + L.RegionOrder + "…" : "Custom…", () => _ = AskRegionOrder(), custom, "Type the regions in order, such as \"Germany, Europe, World, USA\".");
        menu.Items.Add(regions);
        Add(menu.Items, "_Close every game's versions", () => { _expanded.Clear(); LayoutRows(SelectedEntry); }, tip: "Shows each game as one row again.");
        menu.Opening += (_, _) => { if (menu.Items.Count > 0 && menu.Items[^1] is MenuItem close) close.IsEnabled = L.Grouped && _expanded.Count > 0; };
        _viewBtn.Flyout = menu;
    }

    /// <summary>Grouping on or off, as View &gt; Group versions of a game does (selftest too).</summary>
    public void SetGrouped(bool on)
    {
        L.Grouped = on;
        _groupSig = GroupSignature();
        _session.Settings.Save();
        BuildViewMenu();
        Refilter();
    }

    /// <summary>Sets the preferred regions ("" = Auto) and shows the list again (selftest too).</summary>
    public void SetRegionOrder(string order)
    {
        L.RegionOrder = order;
        _groupSig = GroupSignature();
        _session.Settings.Save();
        BuildViewMenu();
        Refilter();
    }

    async Task AskRegionOrder()
    {
        string? text = await Dialogs.Prompt(this, "Preferred regions", "Regions, best first (empty: Auto)", L.RegionOrder.Length > 0 ? L.RegionOrder : RegionOrder.Parse("").ToString()).ConfigureAwait(true);
        if (text == null) return;
        text = text.Trim();
        SetRegionOrder(text.Length == 0 ? "" : RegionOrder.Parse(text).ToString());
    }

    /// <summary>The query's files as rows: one per game with its open games' versions under it, or the files while grouping is off.</summary>
    void ArrangeRows(List<RomEntry> files)
    {
        _fileCount = files.Count;
        if (!L.Grouped) { _groups = []; _rows = files; _rowInfo = []; return; }
        if (L.RegionOrder != _orderText) { _orderText = L.RegionOrder; _grouper.Order = RegionOrder.Parse(_orderText); }
        _grouper.Defaults = L.GroupDefaults;
        _groups = _grouper.Arrange(files, e => e);
        LayoutRows(null, refresh: false);
    }

    void LayoutRows(RomEntry? keep, bool refresh = true)
    {
        if (!L.Grouped) return;
        var rows = new List<RomEntry>(_groups.Count + 16);
        var info = new List<(GameGroup<RomEntry>?, bool)>(_groups.Count + 16);
        foreach (var g in _groups)
        {
            rows.Add(g.Preferred);
            info.Add((g, false));
            if (!g.Expandable || !_expanded.Contains(g.Key)) continue;
            foreach (var v in g.Versions) { rows.Add(v); info.Add((g, true)); }
        }
        _rows = rows;
        _rowInfo = info;
        if (!refresh) return;
        _list.ItemsSource = ListRows();
        int sel = keep == null ? 0 : RowOf(keep, preferVersion: true);
        Select(Math.Max(0, sel));
        UpdateStatus();
        _previewFor = null;
        UpdatePreview();
    }

    /// <summary>The list's items for the rows.</summary>
    List<Row> ListRows()
    {
        var list = new List<Row>(_rows.Count);
        for (int i = 0; i < _rows.Count; i++) list.Add(i < _rowInfo.Count ? new Row(_rows[i], this, _rowInfo[i].Group, _rowInfo[i].Version) : new Row(_rows[i], this));
        return list;
    }

    GameGroup<RomEntry>? RowGroup(int row) => row >= 0 && row < _rowInfo.Count ? _rowInfo[row].Group : null;
    bool RowIsVersion(int row) => row >= 0 && row < _rowInfo.Count && _rowInfo[row].Version;

    /// <summary>The row of an entry: its own (a version's row when its game is open), else its game's.</summary>
    int RowOf(RomEntry e, bool preferVersion)
    {
        int first = -1;
        for (int i = 0; i < _rows.Count; i++)
        {
            if (_rows[i] != e && !(e.Patched != null && _rows[i].Key == e.Key)) continue;
            if (!preferVersion || RowIsVersion(i) || RowGroup(i) is not { } g || !_expanded.Contains(g.Key)) return i;
            if (first < 0) first = i;
        }
        if (first >= 0) return first;
        for (int i = 0; i < _rows.Count; i++) if (!RowIsVersion(i) && RowGroup(i) is { } g && g.Versions.Contains(e)) return i;
        return -1;
    }

    /// <summary>Opens or closes the game of a row; the selection stays on the game's row (selftest too).</summary>
    public void SetExpanded(int row, bool open)
    {
        if (RowGroup(row) is not { Expandable: true } g || _expanded.Contains(g.Key) == open) return;
        if (open) _expanded.Add(g.Key); else _expanded.Remove(g.Key);
        LayoutRows(null);
        for (int i = 0; i < _rows.Count; i++) if (_rowInfo[i].Group == g && !_rowInfo[i].Version) { Select(i); break; }
    }

    /// <summary>Right opens the selected game (then moves into its versions), Left closes it.</summary>
    public bool GroupKey(Key key)
    {
        int row = _list.SelectedIndex;
        if (!L.Grouped || RowGroup(row) is not { } g) return false;
        bool open = _expanded.Contains(g.Key);
        if (key == Key.Right)
        {
            if (!g.Expandable) return false;
            if (!open) SetExpanded(row, true);
            else if (!RowIsVersion(row)) Select(row + 1);
            return true;
        }
        if (key == Key.Left && open) { SetExpanded(row, false); return true; }
        return false;
    }

    /// <summary>Makes the selected version its game's default, or clears the default (selftest too).</summary>
    public void SetDefault(bool on)
    {
        int row = _list.SelectedIndex;
        if (RowGroup(row) is not { } g || g.Key.Length == 0) return;
        var e = _rows[row];
        if (on) L.GroupDefaults[g.Key] = e.PathKey;
        else L.GroupDefaults.Remove(g.Key);
        _session.Settings.Save();
        Refilter();
        int at = RowOf(e, preferVersion: true);
        if (at >= 0) Select(at);
    }

    bool AnyFavourite(GameGroup<RomEntry> g) => g.Versions.Exists(State.IsFavourite);

    /// <summary>The star of a row: a game's row has it when any version is a favourite.</summary>
    bool FavouriteShown(int row, RomEntry e) => !RowIsVersion(row) && RowGroup(row) is { } g && e.Patched == null ? AnyFavourite(g) : State.IsFavourite(e);

    /// <summary>A row's cells: a game's row (the arrow, title and "N versions", its regions) or one of its versions (the file, what
    /// the version is); null for a row without a game (grouping off, a patched game).</summary>
    string[]? GroupTexts(Row row)
    {
        if (row.Group is not { } g || row.Entry.Patched != null) return null;
        var e = row.Entry;
        if (!row.Version)
        {
            string count = g.Expandable ? "   · " + (g.Releases == 1 ? "1 version" : g.Releases + " versions") : "";
            long played = 0;
            foreach (var v in g.Versions) played = Math.Max(played, State.LastPlayed(v));
            return [AnyFavourite(g) ? "★" : "", e.Title + count, e.Tags, e.SystemLabel, e.CategoryLabel, g.Versions.Count > 1 ? g.RegionTags : e.Region,
                e.Verified ? "✓" : "", LibraryText.MapperColumn(e.Mapper), LibraryText.When(played)];
        }
        bool isDefault = g.HasDefault && g.Preferred == e;
        return [State.IsFavourite(e) ? "★" : "", e.FileName + (isDefault ? "   (default)" : ""), GameVersion.Of(e).Describe(), e.SystemLabel, e.CategoryLabel, e.Region,
            e.Verified ? "✓" : "", LibraryText.MapperColumn(e.Mapper), LibraryText.When(State.LastPlayed(e))];
    }

    /// <summary>The arrow before a game's title (a click opens or closes it), or the indent of a version's row.</summary>
    Control? GroupArrow(Row row)
    {
        if (row.Group is not { } g || row.Entry.Patched != null) return null;
        if (row.Version) return new Border { Width = 34 };
        var arrow = new TextBlock
        {
            Text = g.Expandable ? (_expanded.Contains(g.Key) ? "▾" : "▸") : "", Width = 18, FontSize = 13, Margin = new Thickness(6, 1, 0, 1),
            Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
        };
        if (g.Expandable)
        {
            ToolTip.SetTip(arrow, GameGroups.VersionsText(g) + " (Right opens, Left closes).");
            arrow.PointerPressed += (_, e) =>
            {
                int at = _rows.IndexOf(row.Entry);
                for (int i = 0; i < _rows.Count; i++) if (_rowInfo[i].Group == g && !_rowInfo[i].Version) { at = i; break; }
                SetExpanded(at, !_expanded.Contains(g.Key));
                e.Handled = true;
            };
        }
        return arrow;
    }

    /// <summary>Dims a bad dump's or a hack's version row.</summary>
    static bool GroupDimmed(Row row) => row.Version && GameVersion.Of(row.Entry).Tier >= 2;

    /// <summary>The details' lines about the versions of the selected game.</summary>
    List<string> GroupDetails(RomEntry e)
    {
        var lines = new List<string>(3);
        if (RowGroup(_list.SelectedIndex) is not { } g) return lines;
        lines.Add("Version: " + GameVersion.Of(e).Describe());
        if (GameGroups.VersionsText(g) is { Length: > 0 } t) lines.Add("This game: " + t);
        if (g.HasDefault && g.Preferred == e) lines.Add("The game's default version (right-click to change).");
        return lines;
    }

    /// <summary>The right-click menu's items for a game's versions.</summary>
    void AddGroupMenuItems(Func<string, Action, string?, string?, bool, MenuItem> item)
    {
        int row = _list.SelectedIndex;
        if (RowGroup(row) is not { } g || g.Key.Length == 0) return;
        bool version = RowIsVersion(row);
        if (!version && g.Expandable)
        {
            bool open = _expanded.Contains(g.Key);
            item(open ? "Hide the _versions" : "Show the _versions (" + g.Versions.Count + ")", () => SetExpanded(row, !open), open ? "Left" : "Right",
                "Lists every region, revision and dump of this game under it.", true);
        }
        bool isDefault = g.HasDefault && g.Preferred == _rows[row];
        if (version && !isDefault) item("Set as this game's _default", () => SetDefault(true), null, "The game's row plays this version from now on.", true);
        else if (g.HasDefault && (isDefault || !version)) item("Clear this game's _default", () => SetDefault(false), null, "The game's row plays the preferred region's version again.", true);
    }
}
