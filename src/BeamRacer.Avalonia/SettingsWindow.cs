using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NesCore.Systems;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// File &gt; Settings… (Ctrl+,): every setting in one window, drawn from the shared <see cref="SettingsModel"/> (docs/site/ux-audit.md,
/// "One Settings window", step 3). The page list on the left (the running system's page first, marked "(running)") with a search
/// box over it; the page on the right, each row drawn by its <see cref="SettingRowKind"/>, with a callout beside it for "Restarts the
/// game." or the reason it is greyed. Changes apply at once; a row that restarts the game waits for OK, which restarts it once.
/// Cancel, Esc or closing the window puts every page back (<see cref="SettingsModel.Restore"/>); Reset this page sets the page's
/// defaults. Not modal: the game, the main window's menus and hotkeys keep running, and the rows follow changes made there.
/// It replaces this app's Display settings window (View &gt; Picture settings… opens it at Video).
/// </summary>
sealed class SettingsWindow : Window
{
    /// <summary>Rows of the model this window does not draw, with why (the model offers them to both desktop apps).</summary>
    internal static readonly Dictionary<string, string> NotHere = new(StringComparer.Ordinal)
    {
        ["ra-sound"] = "the cross-platform app plays no unlock sound",
    };

    static readonly IBrush Dim = new SolidColorBrush(Color.FromUInt32(Brand.Dim));
    static readonly IBrush Amber = new SolidColorBrush(Color.FromUInt32(Brand.Amber));
    static readonly IBrush Cyan = new SolidColorBrush(Color.FromUInt32(Brand.Cyan));
    const double LabelWidth = 200, ControlWidth = 300;

    readonly SettingsModel _model;
    readonly SettingsModel.Snapshot _snapshot;
    readonly ConsoleSystem? _running;
    readonly IReadOnlyList<SettingsPage> _pages;
    readonly Action<string> _status;
    readonly ListBox _list = new() { Width = 250 };
    readonly TextBox _search = new() { Watermark = "Search settings", Width = 250 };
    readonly TextBlock _found = new() { Foreground = Dim, Margin = new Thickness(2, 4, 0, 0), TextWrapping = TextWrapping.Wrap, Width = 250 };
    readonly TextBlock _heading = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
    readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    readonly TextBlock _restartNote = new() { Foreground = Amber, VerticalAlignment = VerticalAlignment.Center, Text = "OK restarts the game to apply the changes that need it.", IsVisible = false };
    readonly Button _reset = new() { Content = "_Reset this page", MinWidth = 120 };
    readonly Button _ok = new() { Content = "OK", MinWidth = 90 };
    readonly Button _cancel = new() { Content = "Cancel", MinWidth = 90 };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    /// <summary>The drawn rows of the shown page, by key: its main control, and how to bring it up to date.</summary>
    readonly Dictionary<string, (Control Control, TextBlock Callout, Action Refresh)> _rows = new(StringComparer.Ordinal);
    List<SettingsPage> _shown;
    HashSet<string> _hits = [];
    SettingsPage? _page;
    bool _loading, _done;

    public SettingsWindow(SettingsModel model, ConsoleSystem? running, string? pageId, Action<string> status)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
        _running = running;
        _status = status ?? (_ => { });
        _snapshot = model.TakeSnapshot();
        _pages = [.. model.PagesFor(running).Select(p => p with { Rows = [.. p.Rows.Where(Drawn)], AlsoShows = [.. p.AlsoShows.Where(Drawn)] }).Where(p => p.Rows.Count + p.AlsoShows.Count > 0)];
        _shown = [.. _pages];
        Title = "Settings";
        Width = 1100;
        Height = 700;
        MinWidth = 760;
        MinHeight = 420;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));

        ToolTip.SetTip(_search, "Finds a setting by its words: its name, description, choices or other names.");
        ToolTip.SetTip(_list, "The pages of settings; the running system's page is first.");
        ToolTip.SetTip(_reset, "Put this page's settings back to a new settings file's values.");
        ToolTip.SetTip(_ok, "Keep the changes; a change that needs it restarts the game once.");
        ToolTip.SetTip(_cancel, "Put every page back as it was when the window opened (Esc).");
        _search.TextChanged += (_, _) => RunSearch();
        _search.KeyDown += (_, e) => { if (e.Key == Key.Enter && _shown.Count > 0) { _list.Focus(); e.Handled = true; } };
        _list.ItemsSource = _shown.Select(ListTitle).ToList();
        _list.SelectionChanged += (_, _) => { if (!_loading && _list.SelectedIndex >= 0 && _list.SelectedIndex < _shown.Count) ShowPage(_shown[_list.SelectedIndex]); };
        _reset.Click += (_, _) => ResetPage();
        _ok.Click += (_, _) => Accept();
        _cancel.Click += (_, _) => Cancel();

        var left = new DockPanel { Margin = new Thickness(12, 12, 6, 12) };
        var top = new StackPanel { Spacing = 0 };
        top.Children.Add(_search);
        top.Children.Add(_found);
        DockPanel.SetDock(top, Dock.Top);
        left.Children.Add(top);
        _list.Margin = new Thickness(0, 6, 0, 0);
        left.Children.Add(_list);

        var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        DockPanel.SetDock(_reset, Dock.Left);
        buttons.Children.Add(_reset);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        right.Children.Add(_restartNote);
        right.Children.Add(_ok);
        right.Children.Add(_cancel);
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right);
        var page = new DockPanel { Margin = new Thickness(6, 12, 12, 12) };
        DockPanel.SetDock(_heading, Dock.Top);
        page.Children.Add(_heading);
        DockPanel.SetDock(buttons, Dock.Bottom);
        page.Children.Add(buttons);
        page.Children.Add(_scroll);

        var body = new DockPanel();
        DockPanel.SetDock(left, Dock.Left);
        body.Children.Add(left);
        body.Children.Add(page);
        Content = body;

        // Esc is Cancel (the window's own key: a game key never reaches it while it has the focus)
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None) { Cancel(); e.Handled = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // closed without OK (the title bar's close button): Cancel
        Closing += (_, _) => { if (!_done) { _done = true; _model.Restore(_snapshot); _status("Settings: the changes were put back"); } };
        // the rows follow what changes outside the window (a menu, a hotkey) while it is open
        _timer.Tick += (_, _) => RefreshRows();
        Opened += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
        Select(pageId);
    }

    /// <summary>The row is drawn here (offered to this app, bound, not listed in <see cref="NotHere"/>).</summary>
    bool Drawn(SettingRow r) => _model.Offers(r) && SettingsModel.Bound(r) && !NotHere.ContainsKey(r.Key);

    string ListTitle(SettingsPage p) => SettingsModel.PageTitle(p, _running) + (_hits.Count > 0 ? $" ({p.AllRows.Count(r => _hits.Contains(r.Key))})" : "");

    /// <summary>The pages in the list (the search's when it has words).</summary>
    internal IReadOnlyList<SettingsPage> ShownPages => _shown;

    /// <summary>The page on the right.</summary>
    internal SettingsPage? Page => _page;

    /// <summary>Shows a page by its id (null or unknown: the first page in the list).</summary>
    internal void Select(string? pageId)
    {
        if (_search.Text is { Length: > 0 }) _search.Text = ""; // a page asked for by id: the whole list
        int at = Math.Max(0, _shown.FindIndex(p => p.Id == pageId));
        if (_shown.Count == 0) return;
        _loading = true;
        _list.SelectedIndex = at;
        _loading = false;
        ShowPage(_shown[at]);
    }

    // ------------------------------------------------------------------ drawing a page

    void ShowPage(SettingsPage page)
    {
        _page = page;
        _heading.Text = SettingsModel.PageTitle(page, _running);
        _rows.Clear();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},{ControlWidth},*"), RowSpacing = 6, ColumnSpacing = 12, Margin = new Thickness(0, 0, 12, 0) };
        int row = 0;
        Control? firstHit = null;
        void Line(Control? label, Control control, TextBlock? callout)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            if (label != null) { Grid.SetRow(label, row); grid.Children.Add(label); }
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            if (callout != null) { Grid.SetRow(callout, row); Grid.SetColumn(callout, 2); grid.Children.Add(callout); }
            row++;
        }
        void Caption(string text)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var t = new TextBlock { Text = text, Foreground = Dim, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 10, 0, 0) };
            Grid.SetRow(t, row);
            Grid.SetColumnSpan(t, 3);
            grid.Children.Add(t);
            row++;
        }
        bool alsoCaption = false;
        foreach (var r in page.AllRows)
        {
            if (!alsoCaption && page.Rows.Count > 0 && !page.Rows.Contains(r))
            {
                Caption("Also on other pages");
                alsoCaption = true;
            }
            var (label, control, callout) = MakeRow(r);
            Line(label, control, callout);
            if (firstHit == null && _hits.Contains(r.Key)) firstHit = control;
            // the crop presets under the four edges, as the Display settings window had them
            if (r.Key == "right")
            {
                var presets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                foreach (var p in DisplaySettingsModel.CropPresets)
                {
                    var b = new Button { Content = p.Name };
                    ToolTip.SetTip(b, p.Tip);
                    var preset = p;
                    b.Click += (_, _) => SetCrop(preset.Top, preset.Bottom, preset.Left, preset.Right);
                    presets.Children.Add(b);
                }
                _cropPresets = presets;
                Line(new TextBlock { Text = "Crop presets", VerticalAlignment = VerticalAlignment.Center }, presets, null);
            }
        }
        _scroll.Content = grid;
        _scroll.Offset = default;
        RefreshRows();
        if (firstHit != null) Dispatcher.UIThread.Post(() => firstHit.BringIntoView());
    }

    StackPanel? _cropPresets;

    /// <summary>A row's label (null for a switch or a button, which carry their own), its control and its callout.</summary>
    (Control? Label, Control Control, TextBlock Callout) MakeRow(SettingRow r)
    {
        string tip = TipOf(r);
        var callout = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = Dim };
        Control? label = null;
        if (r.Kind is not (SettingRowKind.Switch or SettingRowKind.Button))
        {
            var text = new TextBlock { Text = LabelOf(r), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            label = _hits.Contains(r.Key) ? Mark(text) : text;
        }
        Control control;
        Action refresh;
        switch (r.Kind)
        {
            case SettingRowKind.Choice:
            {
                var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
                string[] shown = [];
                combo.SelectionChanged += (_, _) => Changed(r, combo.SelectedIndex);
                refresh = () =>
                {
                    var now = _model.Choices(r);
                    if (!now.SequenceEqual(shown))
                    {
                        shown = [.. now];
                        combo.ItemsSource = shown.Select((t, i) => new ComboBoxItem { Content = t, IsEnabled = ChoiceOn(r, i) }).ToList();
                    }
                    else if (combo.ItemsSource is List<ComboBoxItem> items)
                        for (int i = 0; i < items.Count; i++) items[i].IsEnabled = ChoiceOn(r, i);
                    int v = _model.Value(r);
                    if (combo.SelectedIndex != v) combo.SelectedIndex = v;
                };
                control = combo;
                break;
            }
            case SettingRowKind.Switch:
            {
                var check = new CheckBox { Content = LabelOf(r) };
                check.IsCheckedChanged += (_, _) => Changed(r, check.IsChecked == true ? 1 : 0);
                refresh = () => { bool on = _model.Value(r) != 0; if (check.IsChecked != on) check.IsChecked = on; };
                control = check;
                if (_hits.Contains(r.Key)) { label = Mark(new TextBlock()); }
                break;
            }
            case SettingRowKind.Slider:
            {
                var slider = new Slider { Minimum = r.Min, Maximum = r.Max, Width = ControlWidth - 70, IsSnapToTickEnabled = true, TickFrequency = Math.Max(1, r.Step), SmallChange = Math.Max(1, r.Step) };
                var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), MinWidth = 50 };
                slider.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) Changed(r, (int)Math.Round(slider.Value)); };
                refresh = () =>
                {
                    int v = _model.Value(r);
                    if ((int)Math.Round(slider.Value) != v) slider.Value = v;
                    value.Text = SettingsModel.ValueText(r, v);
                };
                ToolTip.SetTip(slider, tip);
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                line.Children.Add(slider);
                line.Children.Add(value);
                _rows[r.Key] = (slider, callout, () => { refresh(); Common(r, slider, callout); });
                return (label, line, callout);
            }
            case SettingRowKind.Number:
            {
                var box = new NumericUpDown { Minimum = r.Min, Maximum = r.Max, Increment = Math.Max(1, r.Step), FormatString = "0", Width = 130, HorizontalAlignment = HorizontalAlignment.Left };
                box.ValueChanged += (_, _) => Changed(r, (int)(box.Value ?? 0));
                refresh = () => { int v = _model.Value(r); if ((int)(box.Value ?? 0) != v) box.Value = v; };
                control = box;
                break;
            }
            case SettingRowKind.File:
            {
                var path = new TextBox { IsReadOnly = true, Width = ControlWidth - 150 };
                var choose = new Button { Content = "Choose…" };
                var clear = new Button { Content = "Clear" };
                ToolTip.SetTip(choose, "Pick the " + r.Label.ToLowerInvariant() + ".");
                ToolTip.SetTip(clear, "No " + r.Label.ToLowerInvariant() + ".");
                choose.Click += (_, _) => { _model.Press(r); RefreshRows(); };
                clear.Click += (_, _) => { if (!_loading) { _model.SetText(r, ""); RefreshRows(); } };
                ToolTip.SetTip(path, tip);
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                line.Children.Add(path);
                line.Children.Add(choose);
                line.Children.Add(clear);
                _rows[r.Key] = (path, callout, () =>
                {
                    string t = _model.Text(r);
                    if (path.Text != t) path.Text = t;
                    clear.IsEnabled = t.Length > 0 && _model.OffReason(r) == null;
                    choose.IsEnabled = _model.OffReason(r) == null;
                    Common(r, path, callout);
                });
                return (label, line, callout);
            }
            case SettingRowKind.Info:
            {
                var line = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                refresh = () => { string t = _model.Text(r); if (line.Text != t) line.Text = t; };
                control = line;
                break;
            }
            case SettingRowKind.Preview:
            {
                var strip = new SwatchStrip();
                refresh = () => strip.Show(_model.Preview(r));
                control = strip;
                break;
            }
            default:
            {
                var button = new Button { Content = LabelOf(r) + (OpensWindow(r) ? "…" : ""), MinWidth = 160 };
                button.Click += (_, _) => { _model.Press(r); RefreshRows(); };
                refresh = () => { };
                control = button;
                if (_hits.Contains(r.Key)) label = Mark(new TextBlock());
                break;
            }
        }
        ToolTip.SetTip(control, tip);
        _rows[r.Key] = (control, callout, () => { refresh(); Common(r, control, callout); });
        return (label, control, callout);
    }

    /// <summary>A row's label; under "Also on other pages" with its own page's name after it when the label does not say it ("BIOS
    /// (Game Boy Advance)" on the Firmware page).</summary>
    string LabelOf(SettingRow r)
    {
        if (_page == null || _page.Rows.Contains(r) || SettingsModel.Pages.FirstOrDefault(p => p.Id == r.Page) is not { } own) return r.Label;
        return r.Label.Contains(own.Title, StringComparison.Ordinal) ? r.Label : r.Label + " (" + own.Title + ")";
    }

    /// <summary>Whether a choice can be chosen now: the model's answer, and this app's own (lock to display refresh needs a display
    /// clock this system has).</summary>
    bool ChoiceOn(SettingRow r, int i) => _model.ChoiceEnabled(r, i)
        && (r.Key != "sync" || i >= EmulatorHost.SyncChoices.Length || EmulatorHost.SyncChoices[i].Mode != EmulatorHost.SyncMode.Display || VBlankPresenter.Supported);

    /// <summary>A search hit's label: a cyan bar beside it.</summary>
    static Border Mark(TextBlock text) => new()
    {
        Child = text, BorderBrush = Cyan, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(6, 0, 0, 0), MinHeight = 24,
    };

    /// <summary>A button row that opens one of the app's windows (its label gets "…").</summary>
    static bool OpensWindow(SettingRow r) => r.Key is "controllers" or "gb-tilt" or "ra-login" or "plugins" or "plugin-settings" or "vr-settings"
        || r.Label.StartsWith("Set ", StringComparison.Ordinal);

    /// <summary>The row's tooltip: its description, within the house limit for a dialog tip (150 characters, two sentences).</summary>
    string TipOf(SettingRow r)
    {
        string t = _model.Description(r);
        if (t.Length == 0) t = r.Label + ".";
        if (t.Length > 150)
        {
            // keep whole sentences that fit; the restart is said in the callout as well
            var parts = t.Split(". ", StringSplitOptions.RemoveEmptyEntries);
            string kept = "";
            foreach (var p in parts)
            {
                string next = (kept.Length > 0 ? kept + " " : "") + p.TrimEnd('.') + ".";
                if (next.Length > 150) break;
                kept = next;
            }
            t = kept.Length > 0 ? kept : t[..147].TrimEnd() + "…";
        }
        return t;
    }

    /// <summary>What every row shows: enabled unless it gives a reason, and its callout (the reason, or "Restarts the game.").</summary>
    void Common(SettingRow r, Control control, TextBlock callout)
    {
        string? off = _model.OffReason(r);
        control.IsEnabled = off == null;
        string text = off ?? (r.Restarts ? SettingsModel.RestartsText : "");
        if (callout.Text != text) callout.Text = text;
        callout.Foreground = off != null ? Amber : Dim;
    }

    /// <summary>Brings every drawn row up to date (one row can change another, and the menus and hotkeys change rows too).</summary>
    internal void RefreshRows()
    {
        bool was = _loading;
        _loading = true;
        try { foreach (var (_, (_, _, refresh)) in _rows) refresh(); }
        finally { _loading = was; }
        _restartNote.IsVisible = _model.RestartPending;
        _reset.IsEnabled = _page != null && Resettable(_page);
        if (_cropPresets != null) _cropPresets.IsEnabled = _rows.TryGetValue("top", out var top) && top.Control.IsEnabled;
    }

    bool Resettable(SettingsPage p) => p.Rows.Any(r => _model.Offers(r) && r.Saved && SettingsModel.Bound(r) && r.Kind != SettingRowKind.Button);

    // ------------------------------------------------------------------ changes

    void Changed(SettingRow r, int value)
    {
        if (_loading || value < 0) return;
        if (r.Key == "ra-hardcore" && value != 0 && _model.Value(r) == 0) { _ = ConfirmHardcore(r); return; }
        _model.SetValue(r, value);
        RefreshRows();
    }

    /// <summary>Hardcore mode on during a game with achievements power-cycles it: asked first, as the menu asks.</summary>
    async Task ConfirmHardcore(SettingRow r)
    {
        if (HardcoreQuestion is { } ask && !await ask().ConfigureAwait(true)) { RefreshRows(); return; }
        _model.SetValue(r, 1);
        RefreshRows();
    }

    /// <summary>The app's question before hardcore mode goes on (true: go on); null: none.</summary>
    internal Func<Task<bool>>? HardcoreQuestion { get; init; }

    void SetCrop(int top, int bottom, int left, int right)
    {
        foreach (var (key, v) in new[] { ("top", top), ("bottom", bottom), ("left", left), ("right", right) })
            _model.SetValue(SettingsModel.Row(key), v);
        RefreshRows();
    }

    void ResetPage()
    {
        if (_page == null) return;
        _model.ResetPage(_page);
        RefreshRows();
        _status("Settings: " + _page.Title + " set to the defaults");
    }

    /// <summary>OK: the changes stay; one restart of the game for the rows that need it.</summary>
    internal void Accept()
    {
        if (_done) return;
        _done = true;
        bool restarted = _model.Commit();
        _status(restarted ? "Settings kept; the game restarted for the changes that need it" : "Settings kept");
        Close();
    }

    /// <summary>Cancel (and Esc): every page back as it was when the window opened.</summary>
    internal void Cancel()
    {
        if (_done) return;
        _done = true;
        _model.Restore(_snapshot);
        _status("Settings: the changes were put back");
        Close();
    }

    // ------------------------------------------------------------------ search

    void RunSearch()
    {
        string q = _search.Text ?? "";
        var hits = q.Trim().Length == 0 ? [] : _model.Search(q).Where(Drawn).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        _hits = hits;
        string? keep = _page?.Id;
        _shown = hits.Count == 0 && q.Trim().Length == 0 ? [.. _pages] : [.. _pages.Where(p => p.AllRows.Any(r => hits.Contains(r.Key)))];
        _found.Text = q.Trim().Length == 0 ? "" : hits.Count == 0 ? "No setting has these words." : hits.Count == 1 ? "1 setting found." : hits.Count + " settings found.";
        _loading = true;
        _list.ItemsSource = _shown.Select(ListTitle).ToList();
        int at = _shown.FindIndex(p => p.Id == keep);
        if (hits.Count > 0 && (at < 0 || !_shown[at].AllRows.Any(r => hits.Contains(r.Key)))) at = 0;
        _list.SelectedIndex = at;
        _loading = false;
        if (at >= 0) ShowPage(_shown[at]);
        else if (_page != null) ShowPage(_page);
    }

    /// <summary>A Preview row's swatches: <see cref="SettingsModel.PreviewColumns"/> square cells to a line, dimmed while the row
    /// is greyed (IsEnabled off).</summary>
    internal sealed class SwatchStrip : UniformGrid
    {
        const double Cell = 18;
        uint[] _colours = [];

        public SwatchStrip()
        {
            Columns = SettingsModel.PreviewColumns;
            HorizontalAlignment = HorizontalAlignment.Left;
            Width = SettingsModel.PreviewColumns * Cell;
        }

        /// <summary>The colours drawn (0xAARRGGBB; selftest).</summary>
        public IReadOnlyList<uint> Colours => _colours;

        public void Show(IReadOnlyList<uint> colours)
        {
            if (colours.SequenceEqual(_colours)) return;
            _colours = [.. colours];
            while (Children.Count > _colours.Length) Children.RemoveAt(Children.Count - 1);
            while (Children.Count < _colours.Length) Children.Add(new Border { Height = Cell, Margin = new Thickness(0, 0, 1, 1) });
            for (int i = 0; i < _colours.Length; i++) ((Border)Children[i]).Background = new SolidColorBrush(Color.FromUInt32(_colours[i] | 0xFF000000u));
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsEffectivelyEnabledProperty) Opacity = IsEffectivelyEnabled ? 1 : 0.35; // greyed with the knobs above it
        }
    }

    // ------------------------------------------------------------------ the selftest's handles

    /// <summary>The drawn control of a row of the shown page (a combo box, check box, slider, number box, path box or button).</summary>
    internal Control ControlOf(string key) => _rows[key].Control;

    /// <summary>The rows drawn on the shown page.</summary>
    internal IReadOnlyCollection<string> RowKeys => _rows.Keys;

    /// <summary>The callout beside a row ("Restarts the game.", a reason, or "").</summary>
    internal string CalloutOf(string key) => _rows.TryGetValue(key, out var row) ? row.Callout.Text ?? "" : "";

    /// <summary>The search box's words (the selftest types into it).</summary>
    internal string SearchText { get => _search.Text ?? ""; set => _search.Text = value; }

    internal string FoundText => _found.Text ?? "";
    internal bool RestartNoteShown => _restartNote.IsVisible;
    internal void PressReset() => ResetPage();
    internal void PressCropPreset(int i) { var p = DisplaySettingsModel.CropPresets[i]; SetCrop(p.Top, p.Bottom, p.Left, p.Right); }
    internal string PageTitleShown => _heading.Text ?? "";
    internal TextBox SearchBox => _search;
}
