using NesCore;
using System.Globalization;

namespace NesEmu.Viewers;

/// <summary>
/// Tools > RAM Search (Ctrl+F): Cheat-Engine-style search of CPU RAM / PRG-RAM with First/Next scan, an address list with
/// live values, poke and freeze (frozen values are re-written at the start of every frame), export to the cheat list,
/// per-ROM persistence (&lt;rom&gt;.ramwatch.json). Live values refresh at ~10 Hz.
/// </summary>
public sealed class RamSearchForm : ViewerForm
{
    static readonly (string Label, ScanCompare Cmp)[] FirstKinds =
    {
        ("Exact value", ScanCompare.Equal), ("Unknown initial value", ScanCompare.Unknown), ("Greater than…", ScanCompare.Greater),
        ("Less than…", ScanCompare.Less), ("Between…", ScanCompare.Between), ("Not equal to…", ScanCompare.NotEqual),
    };
    static readonly (string Label, ScanCompare Cmp)[] NextKinds =
    {
        ("Exact value", ScanCompare.Equal), ("Not equal to…", ScanCompare.NotEqual), ("Greater than…", ScanCompare.Greater), ("Less than…", ScanCompare.Less),
        ("Between…", ScanCompare.Between), ("Increased", ScanCompare.Increased), ("Decreased", ScanCompare.Decreased),
        ("Increased by…", ScanCompare.IncreasedBy), ("Decreased by…", ScanCompare.DecreasedBy), ("Changed", ScanCompare.Changed),
        ("Unchanged", ScanCompare.Unchanged), ("Equal to first scan", ScanCompare.EqualToFirst), ("Different from first scan", ScanCompare.NotEqualToFirst),
    };
    static readonly (string Label, int Size, bool BE)[] Sizes =
    {
        ("1 byte", 1, false), ("2 bytes (little endian)", 2, false), ("2 bytes (big endian)", 2, true), ("3 bytes (little endian)", 3, false),
        ("3 bytes (big endian)", 3, true), ("4 bytes (little endian)", 4, false), ("4 bytes (big endian)", 4, true),
    };

    readonly ComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    readonly ComboBox _size = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    readonly CheckBox _signed = new() { Text = "Signed", AutoSize = true };
    readonly CheckBox _bcd = new() { Text = "BCD", AutoSize = true };
    readonly CheckBox _hex = new() { Text = "Hex", AutoSize = true };
    readonly CheckBox _prg = new() { Text = "Include PRG-RAM ($6000)", AutoSize = true };
    readonly TextBox _v1 = new() { Width = 80 }, _v2 = new() { Width = 80 };
    readonly Button _first = new() { Text = "First scan", AutoSize = true }, _next = new() { Text = "Next scan", AutoSize = true };
    readonly Button _undo = new() { Text = "Undo", AutoSize = true }, _reset = new() { Text = "Reset", AutoSize = true };
    readonly Label _info = new() { AutoSize = true, Margin = new Padding(12, 6, 0, 0) };
    readonly ListView _results = new()
    {
        View = View.Details, VirtualMode = true, FullRowSelect = true, GridLines = true, HideSelection = false,
        Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f),
    };
    readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Theme.Void, AutoGenerateColumns = false,
        EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
    };
    readonly TextBox _addAddr = new() { Width = 120, PlaceholderText = "Address ($00D2)" };
    readonly ToolStripStatusLabel _status = new();

    RamSearch? _search;
    byte[] _snap = Array.Empty<byte>();
    int[] _flash = Array.Empty<int>();   // per search-space index: refresh ticks left to highlight a live change
    bool _builtKinds, _kindsFirst = true;
    /// <summary>The game the search and the list were made for (a NES cartridge or a Game Boy cartridge).</summary>
    object? _cart;
    bool _updatingGrid;


    readonly ToolTip _tips = Tips.Track(new ToolTip());

    public RamSearchForm(EmulatorHost host) : base(host, "RAM Search")
    {
        Disposed += (_, _) => _tips.Dispose(); // the window's one ToolTip
        _tips.SetToolTip(_undo, "Back to the previous result.");
        _tips.SetToolTip(_reset, "Forget the search.");
        _tips.SetToolTip(_kind, "How each address's value is compared: with the values typed, or with its value at the last scan.");
        _tips.SetToolTip(_size, "How many bytes make one value, and their order.");
        _tips.SetToolTip(_signed, "Read values as signed numbers (-128 to 127 for one byte).");
        _tips.SetToolTip(_bcd, "Read values as decimal digits, one per nibble, as many games keep scores.");
        _tips.SetToolTip(_hex, "Type and show values in hexadecimal.");
        _tips.SetToolTip(_prg, "Search the cartridge's work RAM at $6000-$7FFF as well as the console's RAM.");
        _tips.SetToolTip(_first, "Start a search: every address that matches is a result (Enter).");
        _tips.SetToolTip(_next, "Keep only the results that still match (Enter).");
        ClientSize = new Size(860, 640);
        MinimumSize = new Size(760, 480);

        foreach (var s in Sizes) _size.Items.Add(s.Label);
        _size.SelectedIndex = 0;

        var row1 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4, 4, 0, 0), WrapContents = true };
        row1.Controls.Add(Lbl("Scan type")); row1.Controls.Add(_kind);
        row1.Controls.Add(Lbl("Value")); row1.Controls.Add(_v1);
        row1.Controls.Add(Lbl("and")); row1.Controls.Add(_v2);
        row1.Controls.Add(_first); row1.Controls.Add(_next); row1.Controls.Add(_undo); row1.Controls.Add(_reset);
        var row2 = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4, 0, 0, 2), WrapContents = true };
        row2.Controls.Add(Lbl("Value type")); row2.Controls.Add(_size);
        row2.Controls.Add(_signed); row2.Controls.Add(_bcd); row2.Controls.Add(_hex); row2.Controls.Add(_prg); row2.Controls.Add(_info);

        _results.Columns.Add("Address", 95); _results.Columns.Add("Value", 110); _results.Columns.Add("Previous", 110); _results.Columns.Add("First scan", 120);
        Tips.Columns(_results, _tips, "Where the value is in memory.", "The value now, updated while the game runs.",
            "The value at the last scan.", "The value at the first scan.");

        // address list
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Freeze", Width = 50, Name = "freeze" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Description", Width = 220, Name = "desc" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Address", Width = 70, Name = "addr" });
        var typeCol = new DataGridViewComboBoxColumn { HeaderText = "Type", Width = 190, Name = "type", FlatStyle = FlatStyle.Flat };
        foreach (var s in Sizes) foreach (var fmt in FormatsFor(s.Size, s.BE)) typeCol.Items.Add(fmt.ToString());
        _grid.Columns.Add(typeCol);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Value (editable)", Width = 140, Name = "value" });
        _grid.Columns["addr"]!.ReadOnly = true;
        _grid.Columns["freeze"]!.ToolTipText = "Tick to hold the value: it is written back at the start of every frame.";
        _grid.Columns["desc"]!.ToolTipText = "Your name for the value; double-click to edit.";
        _grid.Columns["addr"]!.ToolTipText = "Where the value is in memory.";
        _grid.Columns["type"]!.ToolTipText = "How the value is read: its size, byte order and number format.";
        _grid.Columns["value"]!.ToolTipText = "The value now; type a new one to write it into memory.";
        DpiUi.ScaleColumns(_grid);
        _grid.DefaultCellStyle.Font = new Font("Consolas", 9.5f);

        var addRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4, 2, 0, 0) };
        var addSel = new Button { Text = "Add selected results", AutoSize = true };
        var addMan = new Button { Text = "Add address", AutoSize = true };
        var toCheat = new Button { Text = "Add to cheat list", AutoSize = true };
        var del = new Button { Text = "Remove", AutoSize = true };
        addRow.Controls.Add(new Label { Text = "Address list", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 6, 12, 0) });
        _tips.SetToolTip(addSel, "Put the selected results in the address list (Enter or double-click).");
        _tips.SetToolTip(addMan, "Put the address typed beside it in the address list (Enter).");
        _tips.SetToolTip(toCheat, "Add the selected rows to the game's cheat list as RAM codes (NES games).");
        _tips.SetToolTip(del, "Remove the selected rows from the address list (Delete).");
        addRow.Controls.Add(addSel); addRow.Controls.Add(_addAddr); addRow.Controls.Add(addMan); addRow.Controls.Add(toCheat); addRow.Controls.Add(del);

        var top = new Panel { Dock = DockStyle.Fill };
        top.Controls.Add(_results); top.Controls.Add(row2); top.Controls.Add(row1);
        var bottom = new Panel { Dock = DockStyle.Fill };
        bottom.Controls.Add(_grid); bottom.Controls.Add(addRow);
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 300 };
        split.Panel1.Controls.Add(top); split.Panel2.Controls.Add(bottom);
        var ss = new StatusStrip(); ss.Items.Add(_status);
        Controls.Add(split); Controls.Add(ss);

        BuildKinds(true);
        _kind.SelectedIndexChanged += (_, _) => UpdateEnabled();
        _first.Click += (_, _) => DoFirst();
        _next.Click += (_, _) => DoNext();
        _undo.Click += (_, _) => { if (_search != null && _search.Undo()) { AfterScan(); } };
        _reset.Click += (_, _) => DoReset();
        _v1.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; (_search is { Active: true } ? _next : _first).PerformClick(); } };
        _v2.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; (_search is { Active: true } ? _next : _first).PerformClick(); } };
        _bcd.CheckedChanged += (_, _) => { if (_bcd.Checked) _signed.Checked = false; _signed.Enabled = !_bcd.Checked; };
        _results.RetrieveVirtualItem += OnRetrieve;
        _results.DoubleClick += (_, _) => AddSelectedResults();
        _results.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) AddSelectedResults(); };
        addSel.Click += (_, _) => AddSelectedResults();
        addMan.Click += (_, _) => AddManual();
        _addAddr.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddManual(); } };
        toCheat.Click += (_, _) => ExportCheats();
        del.Click += (_, _) => RemoveSelectedRows();
        _grid.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete && !_grid.IsCurrentCellInEditMode) RemoveSelectedRows(); };
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _grid.CellValueChanged += OnGridEdited;
        _grid.DataError += (_, e) => e.ThrowException = false;

        var menu = new ContextMenuStrip();
        var mHex = new ToolStripMenuItem("Show as hex");
        var mBreak = new ToolStripMenuItem("Break on write (debugger watchpoint)");
        var mMem = new ToolStripMenuItem("Show in memory viewer");
        menu.Items.AddRange(new ToolStripItem[] { mHex, mBreak, mMem });
        _grid.ContextMenuStrip = menu;
        mHex.Click += (_, _) => { foreach (var e in SelectedEntries()) e.Hex = !e.Hex; Host.WatchChanged(); };
        mBreak.Click += (_, _) =>
        {
            foreach (var e in SelectedEntries())
                lock (Host.EmuLock)
                {
                    var d = Host.NesActive ? Nes.Debugger : null;
                    if (d == null) { _status.Text = "Open the debugger first (Debug > Debugger) to use watchpoints."; return; }
                    d.AddWatchpoint((ushort)e.Address, (ushort)(e.Address + e.Format.Size - 1), false, true);
                    _status.Text = $"Watchpoint added for writes to ${e.Address:X4}; emulation pauses in the debugger when it is written.";
                }
        };
        mMem.Click += (_, _) => Application.OpenForms.OfType<MainForm>().FirstOrDefault()?.ShowMemory();

        UpdateEnabled();
        Load += (_, _) => { SyncRom(); };
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    static Label Lbl(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(8, 6, 3, 0) };

    /// <summary>--selftest helpers: scripted first scan / next scan + address list so a screenshot shows something.</summary>
    public void DemoFirst() { _kind.SelectedIndex = 1; DoFirst(); }
    public void DemoNext()
    {
        _kind.SelectedIndex = Array.FindIndex(NextKinds, k => k.Cmp == ScanCompare.Changed);
        DoNext();
        if (_search == null) return;
        for (int k = 0; k < Math.Min(4, _search.Count); k++) AddEntry(_search.Address(k), _search.Format);
        lock (Host.EmuLock) if (Nes.Watch.Items.Count > 0) { Nes.Watch.SetFrozen(Host.Core, Nes.Watch.Items[0], true); Nes.Watch.Items[0].Description = "demo (frozen)"; }
        Host.WatchChanged();
        SyncGrid(true);
    }

    static IEnumerable<RamFormat> FormatsFor(int size, bool be)
    {
        yield return new RamFormat(size, false, be);
        yield return new RamFormat(size, true, be);
        yield return new RamFormat(size, false, be, true);
    }

    RamFormat CurFormat()
    {
        var s = Sizes[Math.Max(0, _size.SelectedIndex)];
        return new RamFormat(s.Size, _signed.Checked && !_bcd.Checked, s.BE, _bcd.Checked);
    }

    void BuildKinds(bool first)
    {
        if (_builtKinds && _kindsFirst == first) return;
        _builtKinds = true; _kindsFirst = first;
        var list = first ? FirstKinds : NextKinds;
        var cur = _kind.SelectedIndex >= 0 && _kind.SelectedIndex < _kind.Items.Count ? (_kind.SelectedItem as string) : null;
        _kind.Items.Clear();
        foreach (var k in list) _kind.Items.Add(k.Label);
        int idx = cur == null ? -1 : Array.FindIndex(list, k => k.Label == cur);
        _kind.SelectedIndex = idx >= 0 ? idx : 0;
    }

    ScanCompare CurCompare() => (_kindsFirst ? FirstKinds : NextKinds)[Math.Max(0, _kind.SelectedIndex)].Cmp;

    static bool NeedsValue(ScanCompare c) => c is ScanCompare.Equal or ScanCompare.NotEqual or ScanCompare.Greater or ScanCompare.Less
        or ScanCompare.GreaterOrEqual or ScanCompare.LessOrEqual or ScanCompare.Between or ScanCompare.IncreasedBy or ScanCompare.DecreasedBy;

    void UpdateEnabled()
    {
        bool active = _search is { Active: true };
        BuildKinds(!active);
        var c = CurCompare();
        _v1.Enabled = NeedsValue(c);
        _v2.Enabled = c == ScanCompare.Between;
        _first.Text = active ? "New scan" : "First scan";
        _next.Enabled = active;
        _undo.Enabled = _search is { CanUndo: true };
        _reset.Enabled = active;
        _size.Enabled = _signed.Enabled = _bcd.Enabled = !active;
        if (_bcd.Checked) _signed.Enabled = false;
        _prg.Enabled = !active;
        _hex.Enabled = true;
    }

    bool ParseValues(RamFormat fmt, ScanCompare c, out long v1, out long v2)
    {
        v1 = v2 = 0;
        if (NeedsValue(c) && !fmt.TryParse(_v1.Text, _hex.Checked, out v1)) { _status.Text = $"Enter a valid value ({fmt}: {fmt.Range.min}..{fmt.Range.max}; prefix $ for hex)."; _v1.Focus(); return false; }
        if (c == ScanCompare.Between && !fmt.TryParse(_v2.Text, _hex.Checked, out v2)) { _status.Text = "Enter the upper bound of the range."; _v2.Focus(); return false; }
        return true;
    }

    void DoFirst()
    {
        if (!Host.IsLoaded) { _status.Text = "Load a ROM first."; return; }
        if (_search is { Active: true }) { DoReset(); return; } // "New scan"
        var fmt = CurFormat();
        var c = CurCompare();
        if (!ParseValues(fmt, c, out long v1, out long v2)) return;
        lock (Host.EmuLock)
        {
            _search = Host.NesActive ? RamSearch.ForNes(Nes, _prg.Checked && Nes.Cart != null) : RamSearch.ForCore(Host.Core); // Game Boy: work, high and cartridge RAM
            _search.FirstScan(fmt, c, v1, v2);
            _snap = _search.Capture();
        }
        _flash = new int[_snap.Length];
        _cart = Game;
        AfterScan();
    }

    void DoNext()
    {
        if (_search is not { Active: true }) return;
        var fmt = _search.Format;
        var c = CurCompare();
        if (!ParseValues(fmt, c, out long v1, out long v2)) return;
        lock (Host.EmuLock) { _search.NextScan(c, v1, v2); _snap = _search.Capture(); }
        AfterScan();
    }

    void DoReset()
    {
        _search?.Reset(); _search = null;
        _results.VirtualListSize = 0;
        _info.Text = ""; _status.Text = "Search reset.";
        UpdateEnabled();
    }

    void AfterScan()
    {
        if (_search == null) return;
        _results.VirtualListSize = _search.Count;
        _results.Invalidate();
        _info.Text = _search.Active ? $"{_search.Count:N0} {(_search.Count == 1 ? "result" : "results")} after scan {_search.ScanCount}" : "";
        _status.Text = _search.Count == 0 ? "No matches. Undo, or Reset and start a new scan." : "";
        UpdateEnabled();
    }

    string Fmt(long v) => _search == null ? "" : _search.Format.Format(v, _hex.Checked);

    bool[] _rowDirty = Array.Empty<bool>();
    /// <summary>Repaints only the visible result rows whose value or highlight changed (a full ListView repaint every frame is costly).</summary>
    void RedrawChangedRows()
    {
        var s = _search;
        int n = _results.VirtualListSize;
        if (s == null || n == 0) return;
        int top = _results.TopItem?.Index ?? 0;
        int rowH = Math.Max(1, _results.GetItemRect(top).Height);
        int last = Math.Min(n - 1, top + _results.ClientSize.Height / rowH + 1);
        for (int k = top; k <= last; k++)
        {
            int idx = IndexOf(s, k);
            if (idx >= 0 && idx < _rowDirty.Length && _rowDirty[idx]) _results.RedrawItems(k, k, true);
        }
    }

    void OnRetrieve(object? sender, RetrieveVirtualItemEventArgs e)
    {
        var s = _search;
        if (s == null || e.ItemIndex >= s.Count) { e.Item = new ListViewItem("?"); return; }
        int k = e.ItemIndex;
        var it = new ListViewItem("$" + s.Address(k).ToString("X4", CultureInfo.InvariantCulture));
        it.SubItems.Add(Fmt(s.ValueIn(k, _snap)));
        it.SubItems.Add(Fmt(s.Previous(k)));
        it.SubItems.Add(Fmt(s.First(k)));
        int idx = IndexOf(s, k);
        if (idx >= 0 && idx < _flash.Length && _flash[idx] > 0) it.ForeColor = Theme.Amber;
        e.Item = it;
    }

    // linear-space index of result k (ToCpu is monotonic, so invert via regions)
    static int IndexOf(RamSearch s, int k)
    {
        int a = s.Address(k);
        foreach (var r in s.Regions) if (a >= r.CpuBase && a < r.CpuBase + r.Length) return r.Start + a - r.CpuBase;
        return -1;
    }

    // ------------------------------------------------------------------ address list
    IEnumerable<WatchEntry> SelectedEntries()
        => _grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<WatchEntry>().ToList();

    void AddSelectedResults()
    {
        if (_search == null) return;
        var fmt = _search.Format;
        foreach (int k in _results.SelectedIndices.Cast<int>().Take(200))
            AddEntry(_search.Address(k), fmt);
        Host.WatchChanged();
    }

    void AddManual()
    {
        if (!int.TryParse(_addAddr.Text.Trim().TrimStart('$'), System.Globalization.NumberStyles.HexNumber, null, out int a) || a < 0 || (a > 0xFFFF && Host.Core is Nes))
        { _status.Text = "Enter an address in hex, e.g. 075A."; return; }
        AddEntry(a, CurFormat());
        Host.WatchChanged();
        _addAddr.Clear();
    }

    void AddEntry(int addr, RamFormat fmt)
    {
        lock (Host.EmuLock) Nes.Watch.Add(addr, fmt, "", _hex.Checked);
        SyncGrid(true);
    }

    void RemoveSelectedRows()
    {
        var sel = SelectedEntries().ToList();
        if (sel.Count == 0) return;
        lock (Host.EmuLock) { foreach (var e in sel) Nes.Watch.Items.Remove(e); }
        Host.WatchChanged();
        SyncGrid(true);
    }

    void ExportCheats()
    {
        int n = 0;
        var sel = SelectedEntries().ToList();
        if (sel.Count == 0) { _status.Text = "Select address-list rows first."; return; }
        if (!Host.NesActive) { _status.Text = "Cheat codes are for NES games only."; return; }
        lock (Host.EmuLock) foreach (var e in sel) n += Nes.Watch.ExportCheats(Nes, e);
        Host.CheatsChanged();
        _status.Text = n == 0 ? "Nothing exported (only RAM/PRG-RAM addresses can become cheats)." : $"Added {n} RAM cheat code(s) to Tools > Cheats.";
    }

    /// <summary>The running game's cartridge, whichever console runs it.</summary>
    object? Game => Host.NesActive ? Nes.Cart : Host.GameImage;

    void SyncRom()
    {
        if (_cart != Game && _cart != null) { _search?.Reset(); _search = null; _results.VirtualListSize = 0; _info.Text = ""; UpdateEnabled(); }
        _prg.Enabled = Host.NesActive; // the Game Boy's search always covers its cartridge RAM
        _cart = Game;
        SyncGrid(true);
    }


    void SyncGrid(bool force)
    {
        var items = Nes.Watch.Items;
        if (!force && _grid.Rows.Count == items.Count) return;
        _updatingGrid = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var e in items.ToArray())
            {
                int i = _grid.Rows.Add(e.Frozen, e.Description, "$" + e.Address.ToString("X4", CultureInfo.InvariantCulture), e.Format.ToString(), "");
                _grid.Rows[i].Tag = e;
            }
        }
        finally { _updatingGrid = false; }
        RefreshGridValues();
    }

    readonly Dictionary<WatchEntry, long> _gridValues = new();
    void ReadGridValues()
    {
        _gridValues.Clear();
        for (int i = 0; i < _grid.Rows.Count; i++)
            if (_grid.Rows[i].Tag is WatchEntry e) _gridValues[e] = WatchList.Read(Host.Core, e);
    }

    void RefreshGridValues()
    {
        var cell = _grid.CurrentCell;
        for (int i = 0; i < _grid.Rows.Count; i++)
        {
            if (_grid.Rows[i].Tag is not WatchEntry e || !_gridValues.TryGetValue(e, out long v)) continue;
            var c = _grid.Rows[i].Cells["value"];
            if (_grid.IsCurrentCellInEditMode && cell == c) continue;
            string t = e.Format.Format(v, e.Hex);
            if ((string?)c.Value != t) { _updatingGrid = true; c.Value = t; _updatingGrid = false; }
            var back = e.Frozen ? Theme.Lit : Theme.Void;
            if (_grid.Rows[i].DefaultCellStyle.BackColor != back) _grid.Rows[i].DefaultCellStyle.BackColor = back; // setting it repaints the row
        }
    }

    void OnGridEdited(object? sender, DataGridViewCellEventArgs ev)
    {
        if (_updatingGrid || ev.RowIndex < 0 || _grid.Rows[ev.RowIndex].Tag is not WatchEntry e) return;
        string col = _grid.Columns[ev.ColumnIndex].Name;
        var cellVal = _grid.Rows[ev.RowIndex].Cells[ev.ColumnIndex].Value;
        lock (Host.EmuLock)
        {
            switch (col)
            {
                case "freeze": Nes.Watch.SetFrozen(Host.Core, e, cellVal is true); break;
                case "desc": e.Description = (cellVal as string) ?? ""; break;
                case "type":
                    foreach (var s in Sizes)
                        foreach (var f in FormatsFor(s.Size, s.BE))
                            if (f.ToString() == cellVal as string) { e.Format = f; if (e.Frozen) Nes.Watch.SetFrozen(Host.Core, e, true); }
                    break;
                case "value":
                    if (e.Format.TryParse((cellVal as string) ?? "", e.Hex, out long v))
                    {
                        WatchList.Poke(Host.Core, e, v);
                        if (e.Frozen) e.FrozenValue = v;
                    }
                    else _status.Text = $"Invalid value for {e.Format} ({e.Format.Range.min}..{e.Format.Range.max}).";
                    break;
            }
        }
        Host.WatchChanged();
        if (col is "value" or "type") BeginInvoke(RefreshGridValues);
    }

    // ------------------------------------------------------------------ live refresh
    protected override void RefreshView()
    {
        if (Game != _cart) SyncRom();
        byte[]? snap = null;
        // read under the emulation lock, touch the UI outside it (refreshes run once per emulated frame)
        lock (Host.EmuLock)
        {
            if (_search is { Active: true }) snap = _search.Capture();
            ReadGridValues();
        }
        RefreshGridValues();
        if (snap != null)
        {
            if (_flash.Length != snap.Length) _flash = new int[snap.Length];
            if (_rowDirty.Length != snap.Length) _rowDirty = new bool[snap.Length];
            for (int i = 0; i < snap.Length; i++)
            {
                bool changed = i < _snap.Length && snap[i] != _snap[i];
                bool wasRed = _flash[i] > 0;
                if (_flash[i] > 0) _flash[i]--;
                if (changed) _flash[i] = 30; // ~0.5 s highlight at 60 Hz
                _rowDirty[i] = changed || (wasRed && _flash[i] == 0);
            }
            _snap = snap;
            RedrawChangedRows();
        }
        if (string.IsNullOrEmpty(_status.Text) && _search == null) _status.Text = Host.IsLoaded ? "Pick a value type and scan type, then press First Scan. Change the value in the game and press Next Scan." : "Load a ROM first.";
    }
}
