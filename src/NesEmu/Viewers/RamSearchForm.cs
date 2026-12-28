using NesCore;

namespace NesEmu.Viewers;

/// <summary>
/// Tools > RAM Search (Ctrl+F): Cheat-Engine-style search of CPU RAM / PRG-RAM with First/Next scan, an address list with
/// live values, poke and freeze (frozen values are re-written at the start of every frame), export to the cheat list,
/// per-ROM persistence (&lt;rom&gt;.ramwatch.json). The search, the list's edits and the texts are the shared
/// <see cref="RamSearchModel"/> (the cross-platform app's window draws the same model); this form only draws it.
/// </summary>
public sealed class RamSearchForm : ViewerForm
{
    readonly RamSearchModel _m;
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
    bool _updatingGrid, _filling, _kindsActive;

    readonly ToolTip _tips = Tips.Track(new ToolTip());

    public RamSearchForm(EmulatorHost host) : base(host, "RAM Search")
    {
        _m = new RamSearchModel(host);
        Disposed += (_, _) => _tips.Dispose(); // the window's one ToolTip
        _tips.SetToolTip(_undo, RamSearchModel.UndoTip);
        _tips.SetToolTip(_reset, RamSearchModel.ResetTip);
        _tips.SetToolTip(_kind, RamSearchModel.KindTip);
        _tips.SetToolTip(_size, RamSearchModel.SizeTip);
        _tips.SetToolTip(_signed, RamSearchModel.SignedTip);
        _tips.SetToolTip(_bcd, RamSearchModel.BcdTip);
        _tips.SetToolTip(_hex, RamSearchModel.HexTip);
        _tips.SetToolTip(_prg, RamSearchModel.PrgTip);
        _tips.SetToolTip(_first, RamSearchModel.FirstTip);
        _tips.SetToolTip(_next, RamSearchModel.NextTip);
        ClientSize = new Size(860, 640);
        MinimumSize = new Size(760, 480);

        foreach (var s in RamSearchModel.Sizes) _size.Items.Add(s.Label);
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
        Tips.Columns(_results, _tips, RamSearchModel.ResultColumnTips);

        // address list
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Freeze", Width = 50, Name = "freeze" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Description", Width = 220, Name = "desc" });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Address", Width = 70, Name = "addr" });
        var typeCol = new DataGridViewComboBoxColumn { HeaderText = "Type", Width = 190, Name = "type", FlatStyle = FlatStyle.Flat };
        foreach (var fmt in RamSearchModel.AllFormats) typeCol.Items.Add(fmt.ToString());
        _grid.Columns.Add(typeCol);
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Value (editable)", Width = 140, Name = "value" });
        _grid.Columns["addr"]!.ReadOnly = true;
        _grid.Columns["freeze"]!.ToolTipText = RamSearchModel.FreezeTip;
        _grid.Columns["desc"]!.ToolTipText = RamSearchModel.DescriptionTip;
        _grid.Columns["addr"]!.ToolTipText = RamSearchModel.ResultColumnTips[0];
        _grid.Columns["type"]!.ToolTipText = RamSearchModel.TypeTip;
        _grid.Columns["value"]!.ToolTipText = RamSearchModel.EditValueTip;
        DpiUi.ScaleColumns(_grid);
        _grid.DefaultCellStyle.Font = new Font("Consolas", 9.5f);

        var addRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4, 2, 0, 0) };
        var addSel = new Button { Text = "Add selected results", AutoSize = true };
        var addMan = new Button { Text = "Add address", AutoSize = true };
        var toCheat = new Button { Text = "Add to cheat list", AutoSize = true };
        var del = new Button { Text = "Remove", AutoSize = true };
        addRow.Controls.Add(new Label { Text = "Address list", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 6, 12, 0) });
        _tips.SetToolTip(addSel, RamSearchModel.AddResultsTip);
        _tips.SetToolTip(addMan, RamSearchModel.AddAddressTip);
        _tips.SetToolTip(toCheat, RamSearchModel.ToCheatTip);
        _tips.SetToolTip(del, RamSearchModel.RemoveTip);
        addRow.Controls.Add(addSel); addRow.Controls.Add(_addAddr); addRow.Controls.Add(addMan); addRow.Controls.Add(toCheat); addRow.Controls.Add(del);

        var top = new Panel { Dock = DockStyle.Fill };
        top.Controls.Add(_results); top.Controls.Add(row2); top.Controls.Add(row1);
        var bottom = new Panel { Dock = DockStyle.Fill };
        bottom.Controls.Add(_grid); bottom.Controls.Add(addRow);
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 300 };
        split.Panel1.Controls.Add(top); split.Panel2.Controls.Add(bottom);
        var ss = new StatusStrip(); ss.Items.Add(_status);
        Controls.Add(split); Controls.Add(ss);

        _kind.SelectedIndexChanged += (_, _) => { if (_filling) return; _m.KindIndex = _kind.SelectedIndex; UpdateEnabled(); };
        _size.SelectedIndexChanged += (_, _) => _m.SizeIndex = _size.SelectedIndex;
        _signed.CheckedChanged += (_, _) => _m.Signed = _signed.Checked;
        _hex.CheckedChanged += (_, _) => { _m.Hex = _hex.Checked; _results.Invalidate(); };
        _prg.CheckedChanged += (_, _) => _m.IncludePrgRam = _prg.Checked;
        _first.Click += (_, _) => { if (_m.First(_v1.Text, _v2.Text)) AfterScan(); else Said(); };
        _next.Click += (_, _) => { if (_m.Next(_v1.Text, _v2.Text)) AfterScan(); else Said(); };
        _undo.Click += (_, _) => { if (_m.Undo()) AfterScan(); };
        _reset.Click += (_, _) => { _m.Reset(); AfterScan(); };
        _v1.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; (_m.Active ? _next : _first).PerformClick(); } };
        _v2.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; (_m.Active ? _next : _first).PerformClick(); } };
        _bcd.CheckedChanged += (_, _) => { _m.Bcd = _bcd.Checked; if (_bcd.Checked) _signed.Checked = false; _signed.Enabled = !_bcd.Checked; };
        _results.RetrieveVirtualItem += OnRetrieve;
        _results.DoubleClick += (_, _) => AddSelectedResults();
        _results.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) AddSelectedResults(); };
        addSel.Click += (_, _) => AddSelectedResults();
        addMan.Click += (_, _) => AddManual();
        _addAddr.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; AddManual(); } };
        toCheat.Click += (_, _) => { _m.ToCheats(SelectedEntries()); Said(); };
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
        mHex.Click += (_, _) => _m.ToggleHex(SelectedEntries());
        mBreak.Click += (_, _) => { _m.BreakOnWrite(SelectedEntries()); Said(); };
        mMem.Click += (_, _) => Application.OpenForms.OfType<MainForm>().FirstOrDefault()?.ShowMemory();

        UpdateEnabled();
        Load += (_, _) => SyncGrid(true);
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    static Label Lbl(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(8, 6, 3, 0) };

    /// <summary>--selftest helpers: scripted first scan / next scan + address list so a screenshot shows something.</summary>
    public void DemoFirst() { _m.DemoFirst(); AfterScan(); }
    public void DemoNext() { _m.DemoNext(); AfterScan(); SyncGrid(true); }

    void Said() => _status.Text = _m.Status;

    /// <summary>The scan types offered (a first or a next scan's) and what can be changed now.</summary>
    void UpdateEnabled()
    {
        bool active = _m.Active;
        if (_kind.Items.Count == 0 || _kindsActive != active)
        {
            _kindsActive = active;
            _filling = true;
            _kind.Items.Clear();
            foreach (var k in _m.Kinds) _kind.Items.Add(k.Label);
            _filling = false;
        }
        if (_kind.SelectedIndex != _m.KindIndex) { _filling = true; _kind.SelectedIndex = _m.KindIndex; _filling = false; }
        _v1.Enabled = _m.NeedsValue;
        _v2.Enabled = _m.NeedsSecondValue;
        _first.Text = _m.FirstButton;
        _next.Enabled = active;
        _undo.Enabled = _m.CanUndo;
        _reset.Enabled = active;
        _size.Enabled = _bcd.Enabled = !active;
        _signed.Enabled = !active && !_bcd.Checked;
        _prg.Enabled = _m.PrgRamChoice;
        _hex.Enabled = true;
    }

    void AfterScan()
    {
        _results.VirtualListSize = _m.Count;
        _results.Invalidate();
        _info.Text = _m.Info;
        Said();
        UpdateEnabled();
    }

    /// <summary>Repaints only the visible result rows whose value or highlight changed (a full ListView repaint every frame is costly).</summary>
    void RedrawChangedRows()
    {
        int n = _results.VirtualListSize;
        if (n == 0) return;
        int top = _results.TopItem?.Index ?? 0;
        int rowH = Math.Max(1, _results.GetItemRect(top).Height);
        int last = Math.Min(n - 1, top + _results.ClientSize.Height / rowH + 1);
        for (int k = top; k <= last; k++) if (_m.RowChanged(k)) _results.RedrawItems(k, k, true);
    }

    void OnRetrieve(object? sender, RetrieveVirtualItemEventArgs e)
    {
        if (e.ItemIndex >= _m.Count) { e.Item = new ListViewItem("?"); return; }
        int k = e.ItemIndex;
        var (now, previous, first) = _m.Values(k);
        var it = new ListViewItem(_m.AddressText(k));
        it.SubItems.Add(now);
        it.SubItems.Add(previous);
        it.SubItems.Add(first);
        if (_m.Flashing(k)) it.ForeColor = Theme.Amber;
        e.Item = it;
    }

    // ------------------------------------------------------------------ address list
    List<WatchEntry> SelectedEntries()
        => _grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<WatchEntry>().ToList();

    void AddSelectedResults()
    {
        _m.AddResults(_results.SelectedIndices.Cast<int>());
        SyncGrid(true);
    }

    void AddManual()
    {
        if (!_m.AddAddress(_addAddr.Text)) { Said(); return; }
        _addAddr.Clear();
        SyncGrid(true);
    }

    void RemoveSelectedRows()
    {
        _m.Remove(SelectedEntries());
        SyncGrid(true);
    }

    void SyncGrid(bool force)
    {
        var items = _m.Entries;
        if (!force && _grid.Rows.Count == items.Count) return;
        _updatingGrid = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var e in items.ToArray())
            {
                int i = _grid.Rows.Add(e.Frozen, e.Description, RamSearchModel.AddressText(e), e.Format.ToString(), "");
                _grid.Rows[i].Tag = e;
            }
        }
        finally { _updatingGrid = false; }
        RefreshGridValues();
    }

    void RefreshGridValues()
    {
        var cell = _grid.CurrentCell;
        for (int i = 0; i < _grid.Rows.Count; i++)
        {
            if (_grid.Rows[i].Tag is not WatchEntry e) continue;
            var c = _grid.Rows[i].Cells["value"];
            if (_grid.IsCurrentCellInEditMode && cell == c) continue;
            string t = _m.ValueText(e);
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
        switch (col)
        {
            case "freeze": _m.SetFrozen(e, cellVal is true); break;
            case "desc": _m.SetDescription(e, (cellVal as string) ?? ""); break;
            case "type": _m.SetFormat(e, (cellVal as string) ?? ""); break;
            case "value": if (!_m.SetValue(e, (cellVal as string) ?? "")) Said(); break;
        }
        if (col is "value" or "type") BeginInvoke(() => { _m.Tick(); RefreshGridValues(); });
    }

    // ------------------------------------------------------------------ live refresh
    protected override void RefreshView()
    {
        // RefreshView runs under the emulation lock (ViewerForm.SafeRefresh); the model takes it again, which is re-entrant
        if (_m.Tick()) { AfterScan(); SyncGrid(true); }
        RefreshGridValues();
        if (_m.Active) RedrawChangedRows();
        if (string.IsNullOrEmpty(_status.Text)) Said();
    }
}
