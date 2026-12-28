using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using NesCore.Tas;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Tools &gt; TAS editor, as the Windows app's TasEditorForm: the piano roll (<see cref="PianoRollView"/>), transport and seek,
/// recording per pad, markers and branches beside it, undo and redo, copy and paste as fm2 / bk2 rows, the greenzone budget and
/// autosave. The project, its files and its texts are the shared <see cref="TasProject"/>; the game follows the edited input
/// log through the host (EmulatorHost.Tas.cs).
/// </summary>
sealed class TasEditorWindow : ViewerWindow
{
    readonly TasProject _p;
    readonly IAppUi _ui;
    readonly PianoRollView _roll;
    readonly TextBlock _status = new() { Margin = new Thickness(8, 3), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _gz = new() { Margin = new Thickness(8, 3), Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)) };
    readonly ToggleButton _record = new() { Content = "Record" };
    readonly CheckBox[] _recPad = new CheckBox[TasProject.MaxRecordPads];
    readonly int[] _recPort = [0, 1, 2, 3, 4]; // the port each Record box records (the controllers shown, SyncOptions)
    readonly CheckBox _follow;
    readonly TextBox _seekBox;
    readonly Button _play;
    readonly ListBox _markers = new();
    readonly ListBox _branches = new();
    readonly Avalonia.Threading.DispatcherTimer _autosave = new();
    int _markerVersion = -1, _lastCursor = -1;
    bool _syncing;

    public TasEditorWindow(AppSession session, IAppUi ui) : base(session.Host, "TAS editor", 860, 640)
    {
        _ui = ui;
        _p = new TasProject(session.Host, session.Settings);
        _roll = new PianoRollView(session.Host);
        _follow = Tick("Follow cursor", TasProject.FollowTip);
        _follow.IsChecked = true;
        _seekBox = Box(70, TasProject.SeekBoxTip, "frame");
        _play = Btn("Play", TasProject.PlayTip, () => Host.Paused = !Host.Paused);
        ToolTip.SetTip(_record, TasProject.RecordTip);
        _record.IsCheckedChanged += (_, _) => { if (!_syncing) lock (Host.EmuLock) if (_p.Editor is { } e) e.Recording = _record.IsChecked == true; };
        _follow.IsCheckedChanged += (_, _) => _roll.FollowCursor = _follow.IsChecked == true;
        _seekBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { SeekFromBox(); e.Handled = true; } };

        var bar = Row(Btn("|◀ Start", TasProject.StartTip, () => { Host.Paused = true; Host.TasSeek(0); }),
            Btn("◀ Frame", TasProject.BackTip, () => { var t = Host.FrameRewind(); if (t.Length > 0) _status.Text = t; }),
            _play, Btn("Frame ▶", TasProject.ForwardTip, () => { Host.Paused = true; Host.StepFrame(); }),
            Lbl("Frame"), _seekBox, Btn("Seek", TasProject.SeekTip, SeekFromBox), _record);
        for (int i = 0; i < _recPad.Length; i++)
        {
            int box = i;
            var c = _recPad[i] = Tick("P" + (i + 1), TasProject.PadTip(i));
            c.IsChecked = true;
            c.IsCheckedChanged += (_, _) =>
            {
                if (_syncing) return;
                int pad = _recPort[box];
                lock (Host.EmuLock) if (_p.Editor is { } e) e.RecordPads = c.IsChecked == true ? e.RecordPads | 1 << pad : e.RecordPads & ~(1 << pad);
            };
            bar.Children.Add(c);
        }
        bar.Children.Add(_follow);

        // markers and branches beside the grid
        ToolTip.SetTip(_markers, TasProject.MarkersTip);
        ToolTip.SetTip(_branches, TasProject.BranchesTip);
        _markers.DoubleTapped += (_, _) => { if (_markers.SelectedItem is TasProject.MarkerItem m) { _roll.Select(m.Frame); Host.TasSeek(m.Frame); } };
        _branches.DoubleTapped += (_, _) => LoadBranch();
        var branchBar = Row(Btn("Save", TasProject.BranchSaveTip, SaveBranch), Btn("Load", TasProject.BranchLoadTip, LoadBranch), Btn("Delete", TasProject.BranchDeleteTip, DeleteBranch));
        var markersPanel = new DockPanel();
        markersPanel.Children.Add(_markers);
        var branchesPanel = new DockPanel();
        DockPanel.SetDock(branchBar, Dock.Bottom);
        branchesPanel.Children.Add(branchBar);
        branchesPanel.Children.Add(_branches);
        var tabs = new TabControl { Width = 240, ItemsSource = new[] { new TabItem { Header = "Markers", FontSize = 14, Content = markersPanel }, new TabItem { Header = "Branches", FontSize = 14, Content = branchesPanel } } };

        var status = new DockPanel { Background = new SolidColorBrush(Color.FromUInt32(Brand.Raised)) };
        DockPanel.SetDock(_gz, Dock.Right);
        status.Children.Add(_gz);
        status.Children.Add(_status);

        var menu = new Menu();
        foreach (var n in Menus()) menu.Items.Add(MenuBuilder.Make(n, () => Host.IsLoaded ? Host.RunningSystem : null));
        _roll.ContextMenu = new ContextMenu { ItemsSource = EditNodes(withUndo: true).Select(n => MenuBuilder.Make(n, () => null)).ToList() };
        _roll.RowClicked += row => Host.TasSeek(row);
        _roll.SelectionChanged += () => _seekBox.Text = _roll.SelEnd.ToString(CultureInfo.InvariantCulture);

        var dock = new DockPanel();
        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        DockPanel.SetDock(tabs, Dock.Right);
        dock.Children.Add(menu);
        dock.Children.Add(bar);
        dock.Children.Add(status);
        dock.Children.Add(tabs);
        dock.Children.Add(_roll);
        Content = dock;

        AddHandler(KeyDownEvent, OnKeys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Host.TasSeekDone += OnSeekDone;
        _autosave.Tick += (_, _) => { if (_p.Autosave() is { } said) _status.Text = said; };
        StartAutosave();
        Closing += OnClosing;
        Closed += (_, _) => { Host.TasSeekDone -= OnSeekDone; _autosave.Stop(); };
        Attach();
    }

    // ---- menus
    List<MenuNode> Menus()
    {
        var file = new MenuNode { Text = "_File" };
        file.Items.Add(new MenuNode { Text = "_New project (from power on)", Click = () => NewProject(false) });
        file.Items.Add(new MenuNode { Text = "New project from the current _state", Click = () => NewProject(true) });
        file.Items.Add(new MenuNode { Text = "New project from the last _movie (Movie menu)", Click = async () => { if (await ConfirmDiscard().ConfigureAwait(true)) _status.Text = _p.FromLastMovie(); Attach(); } });
        file.Items.Add(new MenuNode { Text = "_Open movie (.nesmov / .fm2 / .bk2)…", Click = OpenProject, Shortcut = () => "Ctrl+O" });
        file.Items.Add(new MenuNode { Text = "_Save", Click = () => _ = Save(false), Shortcut = () => "Ctrl+S" });
        file.Items.Add(new MenuNode { Text = "Save _as…", Click = () => _ = Save(true) });
        file.Items.Add(MenuNode.Separator());
        file.Items.Add(new MenuNode
        {
            Text = "Export FCEUX ._fm2…", Click = () => Export(false), Enabled = () => { lock (Host.EmuLock) return _p.Editor?.Layout.IsNes != false; },
            DisabledReason = () => TasProject.Fm2NesOnly,
        });
        file.Items.Add(new MenuNode { Text = "Export BizHawk ._bk2…", Click = () => Export(true) });
        file.Items.Add(MenuNode.Separator());
        file.Items.Add(new MenuNode { Text = "_Close", Click = Close });
        var edit = new MenuNode { Text = "_Edit" };
        foreach (var n in EditNodes(withUndo: true)) edit.Items.Add(n);
        var markers = new MenuNode { Text = "_Markers" };
        markers.Items.Add(new MenuNode { Text = "_Set marker / edit note…", Click = EditMarker, Shortcut = () => "Ctrl+M" });
        markers.Items.Add(new MenuNode { Text = "_Remove marker", Click = () => Do(e => e.RemoveMarker(_roll.SelMin)) });
        markers.Items.Add(new MenuNode { Text = "_Next marker", Click = () => JumpMarker(true), Shortcut = () => "Ctrl+PageDown" });
        markers.Items.Add(new MenuNode { Text = "_Previous marker", Click = () => JumpMarker(false), Shortcut = () => "Ctrl+PageUp" });
        var branches = new MenuNode { Text = "_Branches" };
        branches.Items.Add(new MenuNode { Text = "_Save branch…", Click = SaveBranch, Shortcut = () => "Ctrl+B" });
        branches.Items.Add(new MenuNode { Text = "_Load selected branch", Click = LoadBranch });
        branches.Items.Add(new MenuNode { Text = "_Delete selected branch", Click = DeleteBranch });
        var options = new MenuNode { Text = "_Options" };
        options.Items.Add(new MenuNode { Text = "_Pause at the end of the input log", Checked = () => _p.Editor?.PauseAtEnd ?? true, Click = () => Do(e => e.PauseAtEnd = !e.PauseAtEnd) });
        options.Items.Add(new MenuNode { Text = "_Re-sync the emulation after editing the past (auto-restore)", Checked = () => _p.Editor?.AutoRestore ?? true, Click = () => Do(e => e.AutoRestore = !e.AutoRestore) });
        var budget = new MenuNode { Text = "_Greenzone memory" };
        foreach (int mb in TasProject.GreenzoneChoicesMb) { int v = mb; budget.Items.Add(new MenuNode { Text = v + " MB", Checked = () => _p.GreenzoneMb == v, Click = () => _p.SetGreenzoneMb(v) }); }
        options.Items.Add(budget);
        var autosave = new MenuNode { Text = "_Autosave" };
        foreach (int min in TasProject.AutosaveChoicesMin)
        {
            int v = min;
            autosave.Items.Add(new MenuNode { Text = TasProject.AutosaveName(v), Checked = () => _p.AutosaveMinutes == v, Click = () => { _p.SetAutosaveMinutes(v); StartAutosave(); } });
        }
        options.Items.Add(autosave);
        return [file, edit, markers, branches, options];
    }

    List<MenuNode> EditNodes(bool withUndo)
    {
        var l = new List<MenuNode>();
        if (withUndo)
        {
            l.Add(new MenuNode { Text = "_Undo", Label = () => _p.UndoText, Click = () => Do(e => e.Undo()), Enabled = () => _p.CanUndo, Shortcut = () => "Ctrl+Z" });
            l.Add(new MenuNode { Text = "_Redo", Label = () => _p.RedoText, Click = () => Do(e => e.Redo()), Enabled = () => _p.CanRedo, Shortcut = () => "Ctrl+Y" });
            l.Add(MenuNode.Separator());
        }
        l.Add(new MenuNode { Text = "_Copy", Click = CopySel, Shortcut = () => "Ctrl+C" });
        l.Add(new MenuNode { Text = "_Paste (overwrite)", Click = () => PasteSel(false), Shortcut = () => "Ctrl+V" });
        l.Add(new MenuNode { Text = "Paste _insert", Click = () => PasteSel(true), Shortcut = () => "Ctrl+Shift+V" });
        l.Add(new MenuNode { Text = "Cu_t", Click = () => { CopySel(); Do(e => e.Delete(_roll.SelMin, _roll.SelCount)); }, Shortcut = () => "Ctrl+X" });
        l.Add(MenuNode.Separator());
        l.Add(new MenuNode { Text = "_Insert frame(s)", Click = () => Do(e => e.Insert(_roll.SelMin, _roll.SelCount)), Shortcut = () => "Insert" });
        l.Add(new MenuNode { Text = "Insert # frames…", Click = InsertNumber });
        l.Add(new MenuNode { Text = "_Delete frame(s)", Click = () => Do(e => e.Delete(_roll.SelMin, _roll.SelCount)), Shortcut = () => "Ctrl+Delete" });
        l.Add(new MenuNode { Text = "Clo_ne frame(s)", Click = () => Do(e => e.Clone(_roll.SelMin, _roll.SelCount)), Shortcut = () => "Ctrl+Insert" });
        l.Add(new MenuNode { Text = "C_lear input", Click = () => Do(e => e.Clear(_roll.SelMin, _roll.SelCount)), Shortcut = () => "Delete" });
        l.Add(new MenuNode { Text = "_Truncate movie after selection", Click = () => Do(e => e.Truncate(_roll.SelMax + 1)) });
        l.Add(MenuNode.Separator());
        l.Add(new MenuNode { Text = "Set _marker…", Click = EditMarker });
        l.Add(new MenuNode { Text = "Seek _here", Click = () => Host.TasSeek(_roll.SelEnd) });
        l.Add(new MenuNode { Text = "Select _all", Click = () => { _roll.SelStart = 0; _roll.SelEnd = Math.Max(0, _p.Length - 1); _roll.InvalidateVisual(); }, Shortcut = () => "Ctrl+A" });
        return l;
    }

    void OnKeys(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox) return;
        bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0, shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        Action? a = (e.Key, ctrl, shift) switch
        {
            (Key.Z, true, _) => () => Do(ed => ed.Undo()),
            (Key.Y, true, _) => () => Do(ed => ed.Redo()),
            (Key.C, true, _) => CopySel,
            (Key.V, true, false) => () => PasteSel(false),
            (Key.V, true, true) => () => PasteSel(true),
            (Key.X, true, _) => () => { CopySel(); Do(ed => ed.Delete(_roll.SelMin, _roll.SelCount)); },
            (Key.S, true, _) => () => _ = Save(false),
            (Key.O, true, _) => OpenProject,
            (Key.M, true, _) => EditMarker,
            (Key.B, true, _) => SaveBranch,
            (Key.A, true, _) => () => { _roll.SelStart = 0; _roll.SelEnd = Math.Max(0, _p.Length - 1); _roll.InvalidateVisual(); },
            (Key.PageDown, true, _) => () => JumpMarker(true),
            (Key.PageUp, true, _) => () => JumpMarker(false),
            (Key.Insert, false, _) => () => Do(ed => ed.Insert(_roll.SelMin, _roll.SelCount)),
            (Key.Insert, true, _) => () => Do(ed => ed.Clone(_roll.SelMin, _roll.SelCount)),
            (Key.Delete, false, _) => () => Do(ed => ed.Clear(_roll.SelMin, _roll.SelCount)),
            (Key.Delete, true, _) => () => Do(ed => ed.Delete(_roll.SelMin, _roll.SelCount)),
            _ => null,
        };
        if (a == null) return;
        a();
        e.Handled = true;
    }

    // ---- the project
    void Attach()
    {
        if (_p.Editor == null && Host.IsLoaded) _status.Text = _p.OpenDefault();
        _roll.Editor = _p.Editor;
        _markerVersion = -1;
        SyncOptions();
        string note;
        lock (Host.EmuLock) note = _p.Editor?.Layout.Note ?? "";
        if (note.Length > 0 && string.IsNullOrEmpty(_status.Text)) _status.Text = note;
        if (_roll.GridWidth + 260 > Width) Width = Math.Min(_roll.GridWidth + 260, 1800);
        Title = _p.Title;
        _roll.InvalidateVisual();
    }

    void SyncOptions()
    {
        if (_p.Editor is not { } e) return;
        _syncing = true;
        lock (Host.EmuLock)
        {
            _record.IsChecked = e.Recording;
            var groups = e.Layout.Groups;
            for (int i = 0; i < _recPad.Length; i++)
            {
                int port = i < groups.Count ? groups[i].Port : i;
                _recPort[i] = port;
                _recPad[i].Content = "P" + (port + 1);
                ToolTip.SetTip(_recPad[i], TasProject.PadTip(port));
                _recPad[i].IsChecked = (e.RecordPads >> port & 1) != 0;
                _recPad[i].IsVisible = i < groups.Count;
            }
        }
        _syncing = false;
    }

    async Task<bool> ConfirmDiscard() => !_p.Dirty || !IsVisible || await Dialogs.Ask(this, "TAS editor", TasProject.DiscardQuestion, "Discard").ConfigureAwait(true);

    async void NewProject(bool fromState)
    {
        if (!await ConfirmDiscard().ConfigureAwait(true)) return;
        try { _status.Text = _p.NewProject(fromState); }
        catch (InvalidOperationException e) { _ui.Warn("TAS editor", e.Message); }
        _roll.Select(0);
        Attach();
    }

    async void OpenProject()
    {
        if (!await ConfirmDiscard().ConfigureAwait(true)) return;
        string? path = await _ui.PickFile("Open movie in the TAS editor", MovieFiles.PlayTypes, null).ConfigureAwait(true);
        if (path == null) return;
        try { _status.Text = _p.Open(path); }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or UnauthorizedAccessException or InvalidOperationException) { _ui.Warn("TAS editor", e.Message); }
        _roll.Select(0);
        Attach();
    }

    async Task<bool> Save(bool saveAs)
    {
        if (_p.Editor == null) return false;
        string? path = _p.Path;
        if (saveAs || path == null) path = await _ui.PickSaveFile("Save TAS project", ("BeamRacer movie (*.nesmov)", ["*.nesmov"]), _p.DefaultName(".nesmov")).ConfigureAwait(true);
        if (path == null) return false;
        try { _status.Text = _p.Save(path); Title = _p.Title; return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _ui.Warn("TAS editor", e.Message); return false; }
    }

    async void Export(bool bk2)
    {
        if (_p.Editor == null) return;
        var type = bk2 ? ("BizHawk movie (*.bk2)", new[] { "*.bk2" }) : ("FCEUX movie (*.fm2)", new[] { "*.fm2" });
        string? path = await _ui.PickSaveFile("Export movie", type, _p.DefaultName(bk2 ? ".bk2" : ".fm2")).ConfigureAwait(true);
        if (path == null) return;
        try { _status.Text = _p.Export(path, bk2); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { _ui.Warn("TAS editor", e.Message); }
    }

    void StartAutosave()
    {
        _autosave.Stop();
        if (_p.AutosaveMinutes <= 0) return;
        _autosave.Interval = TimeSpan.FromMinutes(_p.AutosaveMinutes);
        _autosave.Start();
    }

    async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closingConfirmed || !_p.Dirty) { Host.CloseTas(); return; }
        e.Cancel = true;
        if (!await ConfirmDiscard().ConfigureAwait(true)) return;
        _closingConfirmed = true;
        Close();
    }
    bool _closingConfirmed;

    // ---- editing
    void Do(Action<TasEditor> a)
    {
        if (_p.Do(a) is { } error) _status.Text = error;
        _roll.InvalidateVisual();
        Title = _p.Title;
    }

    void CopySel()
    {
        string t = _p.Copy(_roll.SelMin, _roll.SelCount);
        if (t.Length == 0 || Clipboard == null) return;
        _ = Clipboard.SetTextAsync(t);
        _status.Text = $"Copied {_roll.SelCount} frame(s)";
    }

    async void PasteSel(bool insert)
    {
        if (Clipboard == null) return;
        string? t = await Clipboard.TryGetTextAsync().ConfigureAwait(true);
        _status.Text = _p.Paste(_roll.SelMin, t ?? "", insert);
        _roll.InvalidateVisual();
        Title = _p.Title;
    }

    async void InsertNumber()
    {
        var s = await Dialogs.Prompt(this, "Insert frames", "Number of empty frames to insert before frame " + _roll.SelMin + ":", "1").ConfigureAwait(true);
        if (s != null && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0 && n <= 1_000_000) Do(e => e.Insert(_roll.SelMin, n));
    }

    async void EditMarker()
    {
        int f = _roll.SelMin;
        var s = await Dialogs.Prompt(this, "Marker", "Note for the marker at frame " + f + ":", _p.MarkerNote(f)).ConfigureAwait(true);
        if (s != null) Do(e => e.SetMarker(f, s));
    }

    void JumpMarker(bool next)
    {
        int f = _p.JumpMarker(_roll.SelMin, next);
        if (f >= 0) { _roll.Select(f); Host.TasSeek(f); }
    }

    void SeekFromBox()
    {
        if (int.TryParse(_seekBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int f)) { Host.TasSeek(f); _roll.Select(f); }
        else _status.Text = "Enter a frame number";
    }

    async void SaveBranch()
    {
        if (_p.Editor == null) return;
        var name = await Dialogs.Prompt(this, "Save branch", "Branch name (saves the input log and the state at the cursor):", _p.NextBranchName).ConfigureAwait(true);
        if (name == null) return;
        _status.Text = _p.SaveBranch(name);
        _markerVersion = -1;
    }

    void LoadBranch()
    {
        if (_branches.SelectedIndex < 0) return;
        _status.Text = _p.LoadBranch(_branches.SelectedIndex);
        Host.Paused = true;
        _markerVersion = -1;
        _roll.InvalidateVisual();
    }

    void DeleteBranch()
    {
        if (_branches.SelectedIndex < 0) return;
        _p.DeleteBranch(_branches.SelectedIndex);
        _markerVersion = -1;
    }

    // ---- refresh
    void OnSeekDone() => Avalonia.Threading.Dispatcher.UIThread.Post(SafeRefresh);

    protected override void RefreshView()
    {
        var e = _p.Editor;
        if (!ReferenceEquals(e, _roll.Editor)) { _roll.Editor = e; _markerVersion = -1; SyncOptions(); }
        if (e == null) { _status.Text = Host.IsLoaded ? "No project (File > New project)" : "Load a game first"; return; }
        var v = _p.View(_markerVersion);
        if (v.Markers != null)
        {
            _markerVersion = v.Version;
            _markers.ItemsSource = v.Markers;
            int sel = _branches.SelectedIndex;
            _branches.ItemsSource = v.Branches;
            if (sel >= 0 && sel < v.Branches!.Count) _branches.SelectedIndex = sel;
        }
        if (_roll.FollowCursor && (v.Cursor != _lastCursor || !Host.Paused)) _roll.EnsureVisible(v.Cursor);
        _lastCursor = v.Cursor;
        _syncing = true;
        _record.IsChecked = v.Recording;
        _syncing = false;
        _play.Content = Host.Paused ? "Play" : "Pause";
        _status.Text = v.Status;
        _gz.Text = v.Greenzone;
        Title = _p.Title;
        _roll.InvalidateVisual();
    }

    // ---- the selftest's handles
    internal TasProject Project => _p;
    internal PianoRollView Roll => _roll;
    internal string StatusText => _status.Text ?? "";
    internal int MarkerRows => _markers.ItemCount;
    internal int BranchRows => _branches.ItemCount;
}
