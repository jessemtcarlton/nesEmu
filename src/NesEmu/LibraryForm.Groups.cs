using NesCore.Library;

namespace NesEmu;

// The library's games with their versions (NesCore.Library.GameGroups): one row per game playing its preferred version, with the
// number of versions and their regions; the row opens (▸ / ▾, Right / Left, a click on the arrow) to list every version, and a
// version can be made the game's default. View > Group versions of a game turns it off (one row per file, as before).
public sealed partial class LibraryForm
{
    readonly GameGroups _grouper = new();
    List<GameGroup<RomEntry>> _groups = new();
    /// <summary>Per row: its game (null while grouping is off) and whether the row is one of the game's versions, listed under it.</summary>
    List<(GameGroup<RomEntry>? Group, bool Version)> _rowInfo = new();
    /// <summary>The games shown open (by group key), kept while the window is open.</summary>
    readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    /// <summary>The files the filters let through (the rows while grouping is off).</summary>
    int _fileCount;
    string _orderText = "\u0001", _groupSig = "";
    readonly Button _viewBtn = new() { Text = "View ▾", AutoSize = true, Margin = new Padding(0, 0, 8, 0) };
    readonly ContextMenuStrip _viewMenu = new();

    /// <summary>The settings grouping reads (checked when the window comes back to the front: the Settings window may have changed them).</summary>
    string GroupSignature() => L.Grouped + "|" + L.RegionOrder;

    void InitGroups()
    {
        _viewBtn.Click += (_, _) => { BuildViewMenu(); _viewMenu.Show(_viewBtn, new Point(0, _viewBtn.Height)); };
        _headerTip.SetToolTip(_viewBtn, "Group the versions of a game into one row, and the regions the row prefers.");
        MenuHints.Attach(_viewMenu, new MenuHints.StatusLine
        {
            Shown = () => true,
            Get = () => _status.Text ?? "",
            Set = t => _status.Text = t,
            Font = () => _status.Font,
            Room = () => (_status.Owner?.ClientSize.Width ?? 0) - _status.Padding.Horizontal - 16,
        });
        _list.MouseClick += (_, e) =>
        {
            // a click on the arrow at the start of the title opens or closes the game
            var hit = _list.HitTest(e.Location);
            if (hit.Item == null || hit.SubItem == null || hit.Item.SubItems.IndexOf(hit.SubItem) != 1) return;
            if (e.X - hit.SubItem.Bounds.Left > _list.LogicalToDeviceUnits(20)) return;
            int row = hit.Item.Index;
            if (RowGroup(row) is { Expandable: true } g && !_rowInfo[row].Version) SetExpanded(row, !_expanded.Contains(g.Key));
        };
        _groupSig = GroupSignature();
        Activated += (_, _) => { if (GroupSignature() != _groupSig) { _groupSig = GroupSignature(); Refilter(); } };
        Disposed += (_, _) => _viewMenu.Dispose();
    }

    void BuildViewMenu()
    {
        _viewMenu.Items.Clear();
        _viewMenu.Items.Add(new ToolStripMenuItem("&Group versions of a game", null, (_, _) => SetGrouped(!L.Grouped))
        {
            Checked = L.Grouped, ToolTipText = "One row per game; its regions, revisions and dumps open under it (Right).",
        });
        var regions = new ToolStripMenuItem("Preferred &regions") { ToolTipText = "The version a game's row plays: the first of these regions it came out in." };
        foreach (var choice in GameGroups.RegionChoices)
        {
            string c = choice;
            regions.DropDownItems.Add(new ToolStripMenuItem(GameGroups.RegionChoiceName(c), null, (_, _) => SetRegionOrder(c)) { Checked = L.RegionOrder == c });
        }
        bool custom = !GameGroups.RegionChoices.Contains(L.RegionOrder);
        regions.DropDownItems.Add(new ToolStripMenuItem(custom ? "Custom: " + L.RegionOrder + "…" : "Custom…", null, (_, _) => AskRegionOrder())
        {
            Checked = custom, ToolTipText = "Type the regions in order, such as \"Germany, Europe, World, USA\".",
        });
        _viewMenu.Items.Add(regions);
        _viewMenu.Items.Add(new ToolStripMenuItem("&Close every game's versions", null, (_, _) => { _expanded.Clear(); LayoutRows(SelectedEntry); })
        {
            Enabled = L.Grouped && _expanded.Count > 0, ToolTipText = "Shows each game as one row again.",
        });
    }

    void SetGrouped(bool on)
    {
        L.Grouped = on;
        _groupSig = GroupSignature();
        _settings.Save();
        Refilter();
    }

    void SetRegionOrder(string order)
    {
        L.RegionOrder = order;
        _groupSig = GroupSignature();
        _settings.Save();
        Refilter();
    }

    void AskRegionOrder()
    {
        var r = NesEmu.Viewers.PromptDialog.Ask(this, "Preferred regions", ("Regions, best first (empty: Auto)", L.RegionOrder.Length > 0 ? L.RegionOrder : RegionOrder.Parse("").ToString()));
        if (r == null) return;
        string text = r[0].Trim();
        SetRegionOrder(text.Length == 0 ? "" : RegionOrder.Parse(text).ToString());
    }

    /// <summary>The query's files as the list's rows: one per game with its open games' versions under it, or the files as
    /// they are while grouping is off.</summary>
    void ArrangeRows(List<RomEntry> files, RomEntry? keep)
    {
        _fileCount = files.Count;
        if (!L.Grouped)
        {
            _groups = new();
            _rows = files;
            _rowInfo = new(0);
            return;
        }
        if (L.RegionOrder != _orderText) { _orderText = L.RegionOrder; _grouper.Order = RegionOrder.Parse(_orderText); }
        _grouper.Defaults = L.GroupDefaults;
        _groups = _grouper.Arrange(files, e => e);
        LayoutRows(keep, refresh: false);
    }

    /// <summary>The rows from the games (after a game was opened or closed), the selection kept on <paramref name="keep"/>.</summary>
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
        _list.BeginUpdate();
        _list.SelectedIndices.Clear();
        _list.VirtualListSize = _rows.Count;
        _list.EndUpdate();
        int sel = keep == null ? 0 : RowOf(keep, preferVersion: true);
        Select(Math.Max(0, sel));
        _list.Invalidate();
        UpdateStatus();
        _previewFor = null;
        UpdatePreview();
    }

    GameGroup<RomEntry>? RowGroup(int row) => row >= 0 && row < _rowInfo.Count ? _rowInfo[row].Group : null;
    bool RowIsVersion(int row) => row >= 0 && row < _rowInfo.Count && _rowInfo[row].Version;

    /// <summary>The row of an entry: its own, else its game's (a version of a game shown closed).</summary>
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

    /// <summary>Opens or closes the game of a row; the selection stays on the game's row.</summary>
    void SetExpanded(int row, bool open)
    {
        if (RowGroup(row) is not { Expandable: true } g) return;
        bool now = _expanded.Contains(g.Key);
        if (now == open) return;
        if (open) _expanded.Add(g.Key); else _expanded.Remove(g.Key);
        LayoutRows(null);
        int at = -1;
        for (int i = 0; i < _rows.Count; i++) if (_rowInfo[i].Group == g && !_rowInfo[i].Version) { at = i; break; }
        if (at >= 0) Select(at);
    }

    /// <summary>Right opens the selected game (then moves into its versions), Left closes it (from a version: back to the game).</summary>
    bool GroupKeyDown(Keys key)
    {
        int row = SelectedIndex;
        if (!L.Grouped || RowGroup(row) is not { } g) return false;
        bool open = _expanded.Contains(g.Key);
        if (key == Keys.Right)
        {
            if (!g.Expandable) return false;
            if (!open) SetExpanded(row, true);
            else if (!RowIsVersion(row)) Select(row + 1);
            return true;
        }
        if (key == Keys.Left)
        {
            if (!open) return false;
            SetExpanded(row, false);
            return true;
        }
        return false;
    }

    /// <summary>Makes the version of a row its game's default (what the game's row plays), or clears the default.</summary>
    void SetDefault(int row, bool on)
    {
        if (RowGroup(row) is not { } g || g.Key.Length == 0) return;
        var e = _rows[row];
        if (on) L.GroupDefaults[g.Key] = e.PathKey;
        else L.GroupDefaults.Remove(g.Key);
        _settings.Save();
        Refilter();
        int at = RowOf(e, preferVersion: true);
        if (at >= 0) Select(at);
    }

    bool AnyFavourite(GameGroup<RomEntry> g)
    {
        foreach (var v in g.Versions) if (State.IsFavourite(v)) return true;
        return false;
    }

    long LastPlayedOf(GameGroup<RomEntry> g)
    {
        long t = 0;
        foreach (var v in g.Versions) t = Math.Max(t, State.LastPlayed(v));
        return t;
    }

    /// <summary>A game's row or one of its versions' rows (the list is virtual: made when it is drawn).</summary>
    ListViewItem MakeGroupItem(RomEntry e, GameGroup<RomEntry> g, bool version)
    {
        string[] texts;
        if (!version)
        {
            string arrow = g.Expandable ? (_expanded.Contains(g.Key) ? "▾ " : "▸ ") : "   ";
            string count = g.Expandable ? "   · " + (g.Releases == 1 ? "1 version" : g.Releases + " versions") : "";
            texts =
            [
                AnyFavourite(g) ? "★" : "", arrow + e.Title + count, e.Tags, e.SystemLabel, e.CategoryLabel, g.Versions.Count > 1 ? g.RegionTags : e.Region,
                e.Verified ? "✓" : "", LibraryText.MapperColumn(e.Mapper), LibraryText.When(LastPlayedOf(g)),
            ];
        }
        else
        {
            var v = GameVersion.Of(e);
            bool isDefault = g.HasDefault && g.Preferred == e;
            texts =
            [
                State.IsFavourite(e) ? "★" : "", "        " + e.FileName + (isDefault ? "   (default)" : ""), v.Describe(), e.SystemLabel, e.CategoryLabel, e.Region,
                e.Verified ? "✓" : "", LibraryText.MapperColumn(e.Mapper), LibraryText.When(State.LastPlayed(e)),
            ];
        }
        var item = new ListViewItem(texts);
        if (version && GameVersion.Of(e).Tier >= 2) item.ForeColor = Theme.Dim; // bad dumps and hacks: listed, not pushed
        item.ToolTipText = version ? e.File : GameGroups.VersionsText(g) is { Length: > 0 } vt ? vt + " (Right shows them)" : e.File;
        return item;
    }

    /// <summary>The details pane's lines about the versions of the selected game.</summary>
    List<string> GroupDetails(int row, RomEntry e)
    {
        var lines = new List<string>(3);
        if (RowGroup(row) is not { } g) return lines;
        lines.Add("Version: " + GameVersion.Of(e).Describe());
        if (GameGroups.VersionsText(g) is { Length: > 0 } t) lines.Add("This game: " + t);
        if (g.HasDefault && g.Preferred == e) lines.Add("The game's default version (right-click to change).");
        return lines;
    }

    /// <summary>The right-click menu's items for a game's versions.</summary>
    void AddGroupMenuItems(int row)
    {
        if (RowGroup(row) is not { } g || g.Key.Length == 0) return;
        bool version = RowIsVersion(row);
        if (!version && g.Expandable)
        {
            bool open = _expanded.Contains(g.Key);
            _menu.Items.Add(new ToolStripMenuItem(open ? "Hide the &versions" : "Show the &versions (" + g.Versions.Count + ")", null, (_, _) => SetExpanded(row, !open))
            { ShortcutKeyDisplayString = open ? "Left" : "Right", ToolTipText = "Lists every region, revision and dump of this game under it." });
        }
        if (version)
        {
            var e = _rows[row];
            bool isDefault = g.HasDefault && g.Preferred == e;
            _menu.Items.Add(isDefault
                ? new ToolStripMenuItem("Clear this game's &default", null, (_, _) => SetDefault(row, false)) { ToolTipText = "The game's row plays the preferred region's version again." }
                : new ToolStripMenuItem("Set as this game's &default", null, (_, _) => SetDefault(row, true)) { ToolTipText = "The game's row plays this version from now on." });
        }
        else if (g.HasDefault)
            _menu.Items.Add(new ToolStripMenuItem("Clear this game's &default", null, (_, _) => SetDefault(row, false)) { ToolTipText = "The game's row plays the preferred region's version again." });
    }

    // ------------------------------------------------------------------ selftest
    /// <summary>The games shown (selftest); 0 while grouping is off.</summary>
    internal int GameCount => L.Grouped ? _groups.Count : 0;
    /// <summary>The files the filters let through (selftest).</summary>
    internal int FileCount => _fileCount;
    /// <summary>A cell's text as drawn (selftest).</summary>
    internal string CellText(int row, int column) => MakeItem(row).SubItems[column].Text;
    /// <summary>Whether a row is one of a game's versions (selftest).</summary>
    internal bool IsVersionRow(int row) => RowIsVersion(row);
    /// <summary>The selected row (selftest).</summary>
    internal int SelectedRow => SelectedIndex;
    /// <summary>Selftest: selects a row.</summary>
    internal void TestSelect(int row) => Select(row);
    /// <summary>Selftest: a key to the list (Right, Left), as the list's own key handling gets it.</summary>
    internal bool TestListKey(Keys key) => GroupKeyDown(key);
    /// <summary>Selftest: the selected version becomes its game's default (or the default is cleared).</summary>
    internal void TestSetDefault(bool on) => SetDefault(SelectedIndex, on);
    /// <summary>Selftest: grouping on or off, as View > Group versions of a game does.</summary>
    internal void TestSetGrouped(bool on) => SetGrouped(on);
    /// <summary>Selftest: the right-click menu's items for the selected row.</summary>
    internal List<string> TestMenuItems() { BuildContextMenu(); return _menu.Items.OfType<ToolStripMenuItem>().Select(i => i.Text?.Replace("&", "", StringComparison.Ordinal) ?? "").ToList(); }
    /// <summary>Selftest: selects a row and posts Enter to the list (a real window message, as a user's key).</summary>
    internal void TestActivate(int row)
    {
        if (row < 0 || row >= _rows.Count) return;
        _list.Focus();
        Select(row);
        PostMessage(_list.Handle, 0x0100, 0x0D, 0x001C0001); PostMessage(_list.Handle, 0x0101, 0x0D, unchecked((nint)0xC01C0001)); // WM_KEYDOWN/UP Enter
    }
    /// <summary>The status line (selftest).</summary>
    internal string StatusText => _status.Text ?? "";
    /// <summary>The View button (selftest).</summary>
    internal Button ViewButton => _viewBtn;
}
