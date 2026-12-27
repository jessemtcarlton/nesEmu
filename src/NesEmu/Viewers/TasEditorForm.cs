using NesCore;
using NesCore.Tas;
using System.Globalization;

namespace NesEmu.Viewers;

/// <summary>
/// Tools > TAS Editor: piano-roll input editor in the style of BizHawk TAStudio / the FCEUX TAS Editor. The game follows the
/// edited input log (the host feeds it from <see cref="EmulatorHost.Tas"/>); clicking a frame seeks there through the greenzone;
/// edits re-synchronise the emulation; markers, branches, undo/redo, copy/paste (fm2 / bk2 rows), recording per pad, autosave.
/// Projects are saved as .nesmov (version 2 when markers / lag / branches are present); fm2 and bk2 can be opened and exported.
/// </summary>
public sealed class TasEditorForm : ViewerForm
{
    readonly Settings _settings;
    readonly PianoRoll _roll;
    readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel _gzLabel = new();
    readonly CheckBox _record = new() { Text = "Record", AutoSize = true, Appearance = Appearance.Button };
    readonly CheckBox[] _recPad = new CheckBox[4];
    readonly CheckBox _follow = new() { Text = "Follow cursor", AutoSize = true, Checked = true };
    readonly TextBox _seekBox = new() { Width = 70 };
    readonly Button _play = new() { Text = "Play", AutoSize = true };
    readonly ListBox _markers = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly ListBox _branches = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly System.Windows.Forms.Timer _autosave = new();
    readonly ContextMenuStrip _ctx = new();
    ToolStripMenuItem? _undoItem, _redoItem, _pauseAtEnd, _autoRestore;
    string? _path;
    int _markerVersion = -1, _lastLength = -1, _lastCursor = -1;
    readonly Func<bool>? _closeTas;

    public TasEditor? Editor => Host.Tas;
    public string? ProjectPath => _path;

    readonly ToolTip _tips = Tips.Track(new ToolTip());

    public TasEditorForm(EmulatorHost host, Settings settings, Func<bool>? onClose = null) : base(host, "TAS Editor")
    {
        Disposed += (_, _) => _tips.Dispose(); // the window's one ToolTip
        _tips.SetToolTip(_record, "On: buttons you press are written at the cursor; off: the input log only plays.");
        _tips.SetToolTip(_follow, "Keep the playing frame in view.");
        _tips.SetToolTip(_play, "Play or pause.");
        _settings = settings;
        _closeTas = onClose;
        _roll = new PianoRoll(host) { Dock = DockStyle.Fill };
        ShowIcon = false;
        KeyPreview = true;

        var menu = new MenuStrip();
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(new ToolStripMenuItem("&New project (from power on)", null, (_, _) => NewProject(false)));
        file.DropDownItems.Add(new ToolStripMenuItem("New project from the current &state", null, (_, _) => NewProject(true)));
        file.DropDownItems.Add(new ToolStripMenuItem("New project from the last &movie (Movie menu)", null, (_, _) => { if (ConfirmDiscard()) FromLastMovie(); }));
        file.DropDownItems.Add(new ToolStripMenuItem("&Open movie (.nesmov / .fm2 / .bk2)…", null, (_, _) => OpenProject()) { ShortcutKeys = Keys.Control | Keys.O });
        file.DropDownItems.Add(new ToolStripMenuItem("&Save", null, (_, _) => Save(false)) { ShortcutKeys = Keys.Control | Keys.S });
        file.DropDownItems.Add(new ToolStripMenuItem("Save &as…", null, (_, _) => Save(true)));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("Export FCEUX .&fm2…", null, (_, _) => Export(false)));
        file.DropDownItems.Add(new ToolStripMenuItem("Export BizHawk .&bk2…", null, (_, _) => Export(true)));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("&Close", null, (_, _) => Close()));

        var edit = new ToolStripMenuItem("&Edit");
        _undoItem = new ToolStripMenuItem("&Undo", null, (_, _) => Do(e => e.Undo())) { ShortcutKeys = Keys.Control | Keys.Z };
        _redoItem = new ToolStripMenuItem("&Redo", null, (_, _) => Do(e => e.Redo())) { ShortcutKeys = Keys.Control | Keys.Y };
        edit.DropDownItems.AddRange(new ToolStripItem[] { _undoItem, _redoItem, new ToolStripSeparator() });
        AddEditItems(edit.DropDownItems, true);
        edit.DropDownOpening += (_, _) => UpdateUndoItems();

        var markers = new ToolStripMenuItem("&Markers");
        markers.DropDownItems.Add(new ToolStripMenuItem("&Set marker / edit note…", null, (_, _) => EditMarker()) { ShortcutKeys = Keys.Control | Keys.M });
        markers.DropDownItems.Add(new ToolStripMenuItem("&Remove marker", null, (_, _) => Do(e => e.RemoveMarker(_roll.SelMin))));
        markers.DropDownItems.Add(new ToolStripMenuItem("&Next marker", null, (_, _) => JumpMarker(true)) { ShortcutKeys = Keys.Control | Keys.PageDown });
        markers.DropDownItems.Add(new ToolStripMenuItem("&Previous marker", null, (_, _) => JumpMarker(false)) { ShortcutKeys = Keys.Control | Keys.PageUp });

        var branches = new ToolStripMenuItem("&Branches");
        branches.DropDownItems.Add(new ToolStripMenuItem("&Save branch…", null, (_, _) => SaveBranch()) { ShortcutKeys = Keys.Control | Keys.B });
        branches.DropDownItems.Add(new ToolStripMenuItem("&Load selected branch", null, (_, _) => LoadBranch()));
        branches.DropDownItems.Add(new ToolStripMenuItem("&Delete selected branch", null, (_, _) => DeleteBranch()));

        var options = new ToolStripMenuItem("&Options");
        _pauseAtEnd = new ToolStripMenuItem("&Pause at the end of the input log", null, (_, _) => { lock (Host.EmuLock) if (Editor != null) Editor.PauseAtEnd = _pauseAtEnd!.Checked; }) { CheckOnClick = true, Checked = true };
        _autoRestore = new ToolStripMenuItem("&Re-sync the emulation after editing the past (auto-restore)", null, (_, _) => { lock (Host.EmuLock) if (Editor != null) Editor.AutoRestore = _autoRestore!.Checked; }) { CheckOnClick = true, Checked = true };
        options.DropDownItems.Add(_pauseAtEnd);
        options.DropDownItems.Add(_autoRestore);
        var budget = new ToolStripMenuItem("&Greenzone memory");
        foreach (int mb in new[] { 128, 256, 512, 1024, 2048 })
        {
            int v = mb;
            var it = new ToolStripMenuItem(mb + " MB", null, (_, _) => { _settings.TasGreenzoneMb = v; lock (Host.EmuLock) if (Editor != null) { Editor.Greenzone.MemoryBudget = v * 1024L * 1024; Editor.Greenzone.Prune(Editor.Frame); } });
            budget.DropDownItems.Add(it);
        }
        budget.DropDownOpening += (_, _) => { foreach (ToolStripMenuItem it in budget.DropDownItems) it.Checked = it.Text == _settings.TasGreenzoneMb + " MB"; };
        options.DropDownItems.Add(budget);
        var autosave = new ToolStripMenuItem("&Autosave");
        foreach (int min in new[] { 0, 1, 2, 5, 10 })
        {
            int v = min;
            autosave.DropDownItems.Add(new ToolStripMenuItem(min == 0 ? "Off" : "Every " + min + " min", null, (_, _) => { _settings.TasAutosaveMinutes = v; StartAutosave(); }));
        }
        autosave.DropDownOpening += (_, _) => { int i = 0; foreach (ToolStripMenuItem it in autosave.DropDownItems) it.Checked = new[] { 0, 1, 2, 5, 10 }[i++] == _settings.TasAutosaveMinutes; };
        options.DropDownItems.Add(autosave);
        menu.Items.AddRange(new ToolStripItem[] { file, edit, markers, branches, options });

        // toolbar: transport, seek, recording
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(4, 2, 4, 2) };
        var back = new Button { Text = "◀ Frame", AutoSize = true };
        _tips.SetToolTip(back, "One frame back.");
        var fwd = new Button { Text = "Frame ▶", AutoSize = true };
        _tips.SetToolTip(fwd, "One frame forward.");
        var start = new Button { Text = "|◀ Start", AutoSize = true };
        _tips.SetToolTip(start, "Go to frame 0.");
        var go = new Button { Text = "Seek", AutoSize = true };
        _tips.SetToolTip(go, "Go to the frame typed beside it.");
        back.Click += (_, _) => { var t = Host.FrameRewind(); if (t.Length > 0) _status.Text = t; };
        fwd.Click += (_, _) => { Host.Paused = true; Host.StepFrame(); };
        start.Click += (_, _) => { Host.Paused = true; Host.TasSeek(0); };
        _play.Click += (_, _) => { Host.Paused = !Host.Paused; };
        go.Click += (_, _) => SeekFromBox();
        _seekBox.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { SeekFromBox(); e.SuppressKeyPress = true; } };
        _record.CheckedChanged += (_, _) => { lock (Host.EmuLock) if (Editor != null) Editor.Recording = _record.Checked; };
        _follow.CheckedChanged += (_, _) => _roll.FollowCursor = _follow.Checked;
        bar.Controls.AddRange(new Control[] { start, back, _play, fwd, new Label { Text = "Frame", AutoSize = true, Margin = new Padding(10, 7, 0, 0) }, _seekBox, go, _record });
        for (int i = 0; i < 4; i++)
        {
            int p = i;
            _recPad[i] = new CheckBox { Text = "P" + (i + 1), AutoSize = true, Checked = true, Margin = new Padding(4, 6, 0, 0) };
            _tips.SetToolTip(_recPad[i], $"Record player {i + 1}'s buttons; untick to keep what the log has for them.");
            _recPad[i].CheckedChanged += (_, _) => { lock (Host.EmuLock) if (Editor != null) Editor.RecordPads = _recPad[p].Checked ? Editor.RecordPads | 1 << p : Editor.RecordPads & ~(1 << p); };
            bar.Controls.Add(_recPad[i]);
        }
        _follow.Margin = new Padding(10, 6, 0, 0);
        bar.Controls.Add(_follow);

        // side panel: markers and branches
        var tabs = new TabControl { Dock = DockStyle.Right, Width = 230 };
        var tm = new TabPage("Markers"); tm.Controls.Add(_markers);
        var tb = new TabPage("Branches");
        var bbar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var bSave = new Button { Text = "Save", AutoSize = true }; bSave.Click += (_, _) => SaveBranch();
        var bLoad = new Button { Text = "Load", AutoSize = true }; bLoad.Click += (_, _) => LoadBranch();
        var bDel = new Button { Text = "Delete", AutoSize = true }; bDel.Click += (_, _) => DeleteBranch();
        _tips.SetToolTip(bSave, "Keep the input log and the state at the cursor as a new branch.");
        _tips.SetToolTip(bLoad, "Go back to the selected branch: its input log and its state (double-click).");
        _tips.SetToolTip(bDel, "Delete the selected branch.");
        bbar.Controls.AddRange(new Control[] { bSave, bLoad, bDel });
        tb.Controls.Add(_branches); tb.Controls.Add(bbar);
        tabs.TabPages.Add(tm); tabs.TabPages.Add(tb);
        _markers.DoubleClick += (_, _) => { if (_markers.SelectedItem is MarkerItem mi) { SelectRow(mi.Frame); Host.TasSeek(mi.Frame); } };
        _branches.DoubleClick += (_, _) => LoadBranch();

        var statusBar = new StatusStrip { SizingGrip = true };
        statusBar.Items.AddRange(new ToolStripItem[] { _status, _gzLabel });

        AddEditItems(_ctx.Items, false);
        _ctx.Opening += (_, _) => UpdateUndoItems();
        _roll.ContextMenuStrip = _ctx;
        _roll.RowClicked += row => Host.TasSeek(row);
        _roll.SelectionChanged += () => { int s = _roll.SelEnd; _seekBox.Text = s.ToString(CultureInfo.InvariantCulture); };

        Controls.Add(_roll);
        Controls.Add(tabs);
        Controls.Add(bar);
        Controls.Add(statusBar);
        Controls.Add(menu);
        MainMenuStrip = menu;
        ClientSize = new Size(Math.Max(640, _roll.PreferredGridWidth + 230), 640);
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();

        host.TasSeekDone += OnSeekDone;
        _autosave.Tick += (_, _) => Autosave();
        StartAutosave();
        FormClosing += OnClosing;
        FormClosed += (_, _) => { host.TasSeekDone -= OnSeekDone; _autosave.Dispose(); };
        Attach();
    }

    sealed record MarkerItem(int Frame, string Note) { public override string ToString() => Frame + ": " + Note; }

    void AddEditItems(ToolStripItemCollection items, bool shortcuts)
    {
        ToolStripMenuItem I(string text, Action a, Keys k = Keys.None) { var it = new ToolStripMenuItem(text, null, (_, _) => a()); if (shortcuts && k != Keys.None) it.ShortcutKeys = k; else if (k != Keys.None) it.ShortcutKeyDisplayString = KeyText(k); return it; }
        if (!shortcuts)
        {
            items.Add(I("Undo", () => Do(e => e.Undo()), Keys.Control | Keys.Z));
            items.Add(I("Redo", () => Do(e => e.Redo()), Keys.Control | Keys.Y));
            items.Add(new ToolStripSeparator());
        }
        items.Add(I("&Copy", CopySel, Keys.Control | Keys.C));
        items.Add(I("&Paste (overwrite)", () => PasteSel(false), Keys.Control | Keys.V));
        items.Add(I("Paste &insert", () => PasteSel(true), Keys.Control | Keys.Shift | Keys.V));
        items.Add(I("Cu&t", () => { CopySel(); Do(e => e.Delete(_roll.SelMin, _roll.SelCount)); }, Keys.Control | Keys.X));
        items.Add(new ToolStripSeparator());
        items.Add(I("&Insert frame(s)", () => Do(e => e.Insert(_roll.SelMin, _roll.SelCount)), Keys.Insert));
        items.Add(I("Insert # frames…", InsertNumber));
        items.Add(I("&Delete frame(s)", () => Do(e => e.Delete(_roll.SelMin, _roll.SelCount)), Keys.Control | Keys.Delete));
        items.Add(I("Clo&ne frame(s)", () => Do(e => e.Clone(_roll.SelMin, _roll.SelCount)), Keys.Control | Keys.Insert));
        items.Add(I("C&lear input", () => Do(e => e.Clear(_roll.SelMin, _roll.SelCount)), Keys.Delete));
        items.Add(I("&Truncate movie after selection", () => Do(e => e.Truncate(_roll.SelMax + 1))));
        items.Add(new ToolStripSeparator());
        items.Add(I("Set &marker…", EditMarker));
        items.Add(I("Seek &here", () => Host.TasSeek(_roll.SelEnd)));
        items.Add(I("Select &all", () => { int n; lock (Host.EmuLock) n = Editor?.Length ?? 0; _roll.SelStart = 0; _roll.SelEnd = Math.Max(0, n - 1); _roll.Invalidate(); }, Keys.Control | Keys.A));
    }

    static string KeyText(Keys k) => new KeysConverter().ConvertToString(k) ?? "";

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // context-menu shortcuts that are not menu ShortcutKeys (Insert / Delete act on the grid only)
        if (_roll.Focused)
            switch (keyData)
            {
                case Keys.Insert: Do(e => e.Insert(_roll.SelMin, _roll.SelCount)); return true;
                case Keys.Delete: Do(e => e.Clear(_roll.SelMin, _roll.SelCount)); return true;
                case Keys.Control | Keys.Delete: Do(e => e.Delete(_roll.SelMin, _roll.SelCount)); return true;
                case Keys.Control | Keys.Insert: Do(e => e.Clone(_roll.SelMin, _roll.SelCount)); return true;
            }
        if (base.ProcessCmdKey(ref msg, keyData)) return true;
        // the main window's hotkeys (frame advance / rewind, pause, OSD...) also work while the editor has the focus
        if (msg.Msg is 0x100 or 0x104 && ActiveControl is not TextBoxBase && Owner is MainForm mf && mf.ForwardHotkey(keyData)) return true;
        return false;
    }

    // ------------------------------------------------------------------ project
    /// <summary>Connects the grid to the host's current project (creates a new power-on project if none is open).</summary>
    void Attach()
    {
        if (Host.Tas == null && Host.IsLoaded)
        {
            try { if (!FromLastMovie()) NewProjectFrom(BlankMovie(), null); } catch (Exception ex) { _status.Text = ex.Message; }
        }
        _roll.Editor = Host.Tas;
        SyncOptions();
        _roll.UpdateScroll();
        UpdateTitle();
    }

    void SyncOptions()
    {
        var e = Editor;
        if (e == null) return;
        lock (Host.EmuLock)
        {
            _record.Checked = e.Recording;
            for (int i = 0; i < 4; i++) { _recPad[i].Checked = (e.RecordPads >> i & 1) != 0; _recPad[i].Visible = i < e.Pads; }
            _pauseAtEnd!.Checked = e.PauseAtEnd;
            _autoRestore!.Checked = e.AutoRestore;
        }
    }

    Movie BlankMovie()
    {
        lock (Host.EmuLock)
        {
            var nes = Host.Nes;
            if (!nes.IsLoaded) throw new InvalidOperationException("Load a ROM first");
            return new Movie { RomCrc = nes.Cart!.Crc, Region = nes.Region, CpuRevision = nes.CpuRevision, PpuRevision = nes.PpuRevision, InputConfig = nes.InputConfig };
        }
    }

    /// <summary>Opens a copy of the movie session's (current or last) movie, if there is one for this ROM.</summary>
    bool FromLastMovie()
    {
        Movie? copy; string? path;
        lock (Host.EmuLock)
        {
            var m = Host.Movies.Movie;
            if (m == null || (m.RomCrc != 0 && m.RomCrc != Host.Nes.Cart?.Crc)) { _status.Text = "No movie for this game in the movie session"; return false; }
            copy = Movie.FromBytes(m.ToBytes()); path = Host.MoviePath;
        }
        try { NewProjectFrom(copy, path); _status.Text = $"Opened the movie session's movie ({copy.Length} frames)"; return true; }
        catch (Exception ex) { _status.Text = ex.Message; return false; }
    }

    void NewProject(bool fromState)
    {
        if (!ConfirmDiscard()) return;
        try
        {
            var m = BlankMovie();
            if (fromState) lock (Host.EmuLock) m.StartState = Host.Nes.SaveState();
            NewProjectFrom(m, null);
            _status.Text = fromState ? "New project starting from the current state" : "New project from power on";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "TAS Editor", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    /// <summary>Opens a movie as the project (also used by the main window and the selftest).</summary>
    public void NewProjectFrom(Movie m, string? path)
    {
        var ed = new TasEditor(m);
        Host.OpenTas(ed, _settings.TasGreenzoneMb * 1024L * 1024);
        _path = path;
        _roll.Editor = ed;
        _roll.SelStart = _roll.SelEnd = 0;
        _roll.TopRow = 0;
        _markerVersion = -1;
        SyncOptions();
        _roll.UpdateScroll();
        _roll.Invalidate();
        UpdateTitle();
    }

    void OpenProject()
    {
        if (!ConfirmDiscard()) return;
        using var dlg = new OpenFileDialog { Filter = "Movies (*.nesmov;*.fm2;*.bk2)|*.nesmov;*.fm2;*.bk2|All files (*.*)|*.*", Title = "Open movie in the TAS editor" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var warnings = new List<string>();
            var m = LoadMovieFile(dlg.FileName, warnings);
            bool native = dlg.FileName.EndsWith(Movie.Extension, StringComparison.OrdinalIgnoreCase);
            NewProjectFrom(m, native ? dlg.FileName : null);
            _status.Text = $"Opened {Path.GetFileName(dlg.FileName)}: {m.Length} frames" + (warnings.Count > 0 ? " - " + string.Join("; ", warnings) : "");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "TAS Editor", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    /// <summary>.nesmov, FCEUX .fm2 or BizHawk .bk2.</summary>
    public static Movie LoadMovieFile(string path, List<string> warnings)
    {
        if (path.EndsWith(".fm2", StringComparison.OrdinalIgnoreCase)) return Movie.FromFm2(File.ReadAllText(path), warnings);
        if (path.EndsWith(Movie.Bk2Extension, StringComparison.OrdinalIgnoreCase)) return Movie.FromBk2(path, warnings);
        return Movie.Load(path);
    }

    bool Save(bool saveAs)
    {
        var e = Editor;
        if (e == null) return false;
        string? path = _path;
        if (saveAs || path == null)
        {
            using var dlg = new SaveFileDialog { Filter = "BeamRacer movie (*.nesmov)|*.nesmov", Title = "Save TAS project", FileName = (Host.RomName.Length > 0 ? Host.RomName : "movie") + ".nesmov" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return false;
            path = dlg.FileName;
        }
        try
        {
            byte[] data;
            lock (Host.EmuLock) { data = e.ToBytes(); e.Dirty = false; }
            File.WriteAllBytes(path, data);
            _path = path;
            _status.Text = "Saved " + Path.GetFileName(path);
            UpdateTitle();
            return true;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "TAS Editor", MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
    }

    void Export(bool bk2)
    {
        var e = Editor;
        if (e == null) return;
        using var dlg = new SaveFileDialog
        {
            Filter = bk2 ? "BizHawk movie (*.bk2)|*.bk2" : "FCEUX movie (*.fm2)|*.fm2", Title = "Export movie",
            FileName = (Host.RomName.Length > 0 ? Host.RomName : "movie") + (bk2 ? ".bk2" : ".fm2"),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            if (bk2) { byte[] d; lock (Host.EmuLock) d = MainForm.Bk2Bytes(Host, e.Movie); File.WriteAllBytes(dlg.FileName, d); }
            else { string t; lock (Host.EmuLock) t = e.Movie.ToFm2(); File.WriteAllText(dlg.FileName, t); }
            _status.Text = "Exported " + Path.GetFileName(dlg.FileName);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "TAS Editor", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    string AutosavePath()
    {
        if (_path != null) return _path;
        Directory.CreateDirectory(Settings.SaveDir);
        return Path.Combine(Settings.SaveDir, (Host.RomName.Length > 0 ? Host.RomName : "movie") + ".autosave.nesmov");
    }

    void StartAutosave()
    {
        _autosave.Stop();
        if (_settings.TasAutosaveMinutes <= 0) return;
        _autosave.Interval = _settings.TasAutosaveMinutes * 60_000;
        _autosave.Start();
    }

    void Autosave()
    {
        var e = Editor;
        if (e == null || !e.Dirty) return;
        try
        {
            byte[] data;
            lock (Host.EmuLock) data = e.ToBytes();
            var p = AutosavePath();
            File.WriteAllBytes(p, data);
            if (p == _path) lock (Host.EmuLock) e.Dirty = false;
            _status.Text = "Autosaved " + Path.GetFileName(p) + " at " + DateTime.Now.ToShortTimeString();
        }
        catch (Exception ex) { _status.Text = "Autosave failed: " + ex.Message; }
    }

    bool ConfirmDiscard()
    {
        var e = Editor;
        if (e == null || !e.Dirty || !Visible) return true;
        var r = MessageBox.Show(this, "Save the changes to the current TAS project?", "TAS Editor", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return r == DialogResult.No || (r == DialogResult.Yes && Save(false));
    }

    void OnClosing(object? sender, FormClosingEventArgs ev)
    {
        if (ev.CloseReason == CloseReason.UserClosing && !ConfirmDiscard()) { ev.Cancel = true; return; }
        if (_closeTas?.Invoke() ?? true) Host.CloseTas();
    }

    void UpdateTitle()
    {
        var e = Editor;
        string t = "TAS Editor" + (_path != null ? " - " + Path.GetFileName(_path) : e != null ? " - (new project)" : "") + (e?.Dirty == true ? " *" : "");
        if (Text != t) Text = t;
    }

    // ------------------------------------------------------------------ editing helpers
    void Do(Action<TasEditor> a)
    {
        var e = Editor;
        if (e == null) return;
        try { lock (Host.EmuLock) a(e); }
        catch (Exception ex) { _status.Text = ex.Message; }
        _roll.UpdateScroll();
        _roll.Invalidate();
        UpdateTitle();
    }

    void UpdateUndoItems()
    {
        var e = Editor;
        if (e == null || _undoItem == null || _redoItem == null) return;
        lock (Host.EmuLock)
        {
            _undoItem.Enabled = e.CanUndo; _undoItem.Text = "&Undo" + (e.CanUndo ? " " + e.UndoName : "");
            _redoItem.Enabled = e.CanRedo; _redoItem.Text = "&Redo" + (e.CanRedo ? " " + e.RedoName : "");
        }
    }

    void CopySel()
    {
        string t = "";
        lock (Host.EmuLock) if (Editor != null) t = Editor.Copy(_roll.SelMin, _roll.SelCount);
        if (t.Length > 0) { try { Clipboard.SetText(t); _status.Text = $"Copied {_roll.SelCount} frame(s)"; } catch (Exception ex) { _status.Text = ex.Message; } }
    }

    void PasteSel(bool insert)
    {
        string t;
        try { t = Clipboard.GetText(); } catch { return; }
        int n = 0;
        Do(e => n = e.Paste(_roll.SelMin, t, insert));
        _status.Text = n > 0 ? $"Pasted {n} frame(s)" : "Clipboard has no input rows (fm2 \"|0|RLDUTSBA|…\" or bk2 \"|..|UDLRSsBA|…\")";
    }

    void InsertNumber()
    {
        var s = Prompt("Insert frames", "Number of empty frames to insert before frame " + _roll.SelMin + ":", "1");
        if (s != null && int.TryParse(s, out int n) && n > 0 && n <= 1_000_000) Do(e => e.Insert(_roll.SelMin, n));
    }

    void EditMarker()
    {
        int f = _roll.SelMin;
        string note = "";
        lock (Host.EmuLock) Editor?.Movie.Markers.TryGetValue(f, out note!);
        var s = Prompt("Marker", "Note for the marker at frame " + f + ":", note ?? "");
        if (s != null) Do(e => e.SetMarker(f, s));
    }

    void JumpMarker(bool next)
    {
        int f = -1;
        lock (Host.EmuLock) if (Editor != null) f = next ? Editor.NextMarker(_roll.SelMin) : Editor.PreviousMarker(_roll.SelMin);
        if (f >= 0) { SelectRow(f); Host.TasSeek(f); }
    }

    void SelectRow(int f) { _roll.SelStart = _roll.SelEnd = f; _roll.EnsureVisible(f); _roll.Invalidate(); }

    void SeekFromBox()
    {
        if (int.TryParse(_seekBox.Text.Trim(), out int f)) { Host.TasSeek(f); SelectRow(f); }
        else _status.Text = "Enter a frame number";
    }

    void SaveBranch()
    {
        var e = Editor;
        if (e == null) return;
        int n; lock (Host.EmuLock) n = e.Movie.Branches.Count;
        var name = Prompt("Save branch", "Branch name (saves the input log and the state at the cursor):", "Branch " + (n + 1));
        if (name == null) return;
        Do(ed => { var b = ed.SaveBranch(Host.Nes, name); _status.Text = $"Branch \"{b.Name}\" saved at frame {b.Frame}"; });
        _markerVersion = -1;
    }

    void LoadBranch()
    {
        var e = Editor;
        if (e == null || _branches.SelectedIndex < 0) return;
        int i = _branches.SelectedIndex;
        Do(ed =>
        {
            if (i >= ed.Movie.Branches.Count) return;
            var b = ed.Movie.Branches[i];
            ed.LoadBranch(Host.Nes, b);
            lock (Host.FrontLock) Buffer.BlockCopy(Host.Nes.Ppu.FrameBuffer, 0, Host.Front, 0, Host.Front.Length * 4);
            _status.Text = $"Branch \"{b.Name}\" loaded (frame {b.Frame})";
        });
        Host.Paused = true;
        (Owner as MainForm)?.GameView.Redraw();
        _markerVersion = -1;
    }

    void DeleteBranch()
    {
        int i = _branches.SelectedIndex;
        if (i < 0) return;
        Do(ed => { if (i < ed.Movie.Branches.Count) ed.DeleteBranch(ed.Movie.Branches[i]); });
        _markerVersion = -1;
    }

    string? Prompt(string title, string text, string value)
    {
        using var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(380, 110), ShowInTaskbar = false };
        var l = new Label { Text = text, Left = 10, Top = 10, Width = 360, Height = 34 };
        var tb = new TextBox { Left = 10, Top = 46, Width = 360, Text = value };
        var ok = new Button { Text = "OK", Left = 214, Top = 76, Width = 75, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", Left = 295, Top = 76, Width = 75, DialogResult = DialogResult.Cancel };
        f.Controls.AddRange(new Control[] { l, tb, ok, cancel });
        f.AcceptButton = ok; f.CancelButton = cancel;
        Tips.Of(f).SetToolTip(ok, "Use the name typed (Enter).");
        Tips.Of(f).SetToolTip(cancel, "Close without saving anything (Esc).");
        Theme.Apply(f);
        f.AutoScale96();
        return f.ShowDialog(this) == DialogResult.OK ? tb.Text : null;
    }

    // ------------------------------------------------------------------ refresh
    void OnSeekDone() { if (!IsDisposed && IsHandleCreated) BeginInvoke(() => { (Owner as MainForm)?.GameView.Redraw(); SafeRefresh(); }); }

    protected override int RefreshInterval => 100;

    protected override void RefreshView()
    {
        var e = Editor;
        if (!ReferenceEquals(e, _roll.Editor)) { _roll.Editor = e; _markerVersion = -1; SyncOptions(); }
        if (e == null) { _status.Text = Host.IsLoaded ? "No project (File > New project)" : "Load a ROM first"; return; }
        int frame, len, gzCount, markerHash, lag; long gzBytes; uint rr; bool seeking, rec;
        List<MarkerItem>? mk = null; List<string>? br = null;
        lock (Host.EmuLock)
        {
            frame = e.Seeking ? e.SeekTarget : e.Frame; len = e.Length; gzCount = e.Greenzone.Count; gzBytes = e.Greenzone.MemoryUsed;
            rr = e.Movie.Rerecords; seeking = e.Seeking; rec = e.Recording; lag = e.Movie.LagFrameCount;
            markerHash = HashCode.Combine(e.Movie.Markers.Count, e.Movie.Branches.Count, e.Movie.Markers.Count > 0 ? e.Movie.Markers.Last().GetHashCode() : 0);
            if (markerHash != _markerVersion)
            {
                mk = e.Movie.Markers.Select(kv => new MarkerItem(kv.Key, kv.Value)).ToList();
                br = e.Movie.Branches.Select(b => $"{b.Name}  (frame {b.Frame}, {b.Time.LocalDateTime:t})").ToList();
            }
        }
        if (mk != null)
        {
            _markerVersion = markerHash;
            _markers.BeginUpdate(); _markers.Items.Clear(); foreach (var m in mk) _markers.Items.Add(m); _markers.EndUpdate();
            int sel = _branches.SelectedIndex;
            _branches.BeginUpdate(); _branches.Items.Clear(); foreach (var b in br!) _branches.Items.Add(b); _branches.EndUpdate();
            if (sel >= 0 && sel < _branches.Items.Count) _branches.SelectedIndex = sel;
        }
        if (len != _lastLength) { _lastLength = len; _roll.UpdateScroll(); }
        if (_roll.FollowCursor && (frame != _lastCursor || !Host.Paused)) _roll.EnsureVisible(frame);
        _lastCursor = frame;
        _record.Checked = rec;
        _play.Text = Host.Paused ? "Play" : "Pause";
        _status.Text = (seeking ? "Seeking to " : "Frame ") + frame + " / " + len + $"   lag {lag}   rerecords {rr}" + (rec ? "   RECORDING" : "");
        _gzLabel.Text = $"Greenzone: {gzCount} states, {gzBytes / (1024.0 * 1024):0.0} MB";
        UpdateTitle();
        _roll.Invalidate();
    }

    // ------------------------------------------------------------------ selftest
    /// <summary>--selftest: draws some input, sets a marker, saves a branch and seeks (synchronously).</summary>
    public string Demo()
    {
        var e = Editor ?? throw new InvalidOperationException("no project");
        lock (Host.EmuLock)
        {
            for (int f = 0; f < 240; f++) if (f % 40 > 30) e.SetButtons(f, 0, Controller.Start, f % 80 > 70);
            for (int f = 100; f < 200; f++) e.SetButtons(f, 0, f % 3 == 0 ? Controller.Right : Controller.A, true);
            e.SetMarker(120, "selftest marker");
            e.SeekTo(Host.Nes, 150);
            e.SaveBranch(Host.Nes, "selftest branch");
            e.SetButtons(140, 1, Controller.B, true);
            e.SeekTo(Host.Nes, 180);
            lock (Host.FrontLock) Buffer.BlockCopy(Host.Nes.Ppu.FrameBuffer, 0, Host.Front, 0, Host.Front.Length * 4);
            SelectRow(150);
            return $"frame {e.Frame}/{e.Length}, greenzone {e.Greenzone.Count} states, lag {e.Movie.LagFrameCount}, branches {e.Movie.Branches.Count}, undo '{e.UndoName}'";
        }
    }
}
