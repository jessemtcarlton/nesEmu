using BeamRacer.Sdk;
using NesCore.Help;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// File &gt; Settings (Ctrl+,): every setting in one window over the shared model (src/BeamRacer.Host, SettingsModel;
/// docs/site/ux-audit.md, "One Settings window"). The page list is on the left, the running system's page first and marked
/// "(running)", with a search box over it; the page is on the right, each row drawn from its kind (a drop-down, a tick box, a
/// slider, a number, a file with Choose and Clear, a button). Changes show at once; OK keeps them, Cancel, Esc or closing the
/// window put every page back as it was when the window opened, Reset this page sets the page's defaults. A row that needs a new
/// console says "Restarts the game." and waits for OK, where all such changes restart the game once. A greyed row says why under
/// it. The window is not modal: the game and the hotkeys keep running. The Windows app adds the Plugins list and a page per plugin
/// platform (made from the platform's settings schema) to the model's pages.
/// </summary>
sealed class SettingsForm : Form
{
    /// <summary>The id of a plugin platform's page: this prefix and the platform's id.</summary>
    internal const string PluginPrefix = "plugin:";

    /// <summary>The heading every plugin platform's page opens in the help.</summary>
    internal const string PluginPlatformsHeading = "Plugin platforms";

    /// <summary>A page's F1 topic: its heading on the window's manual page (a plugin platform's page: "Plugin platforms").</summary>
    internal static string HelpTopicFor(string pageId) => HelpTopics.SettingsPage(
        pageId.StartsWith(PluginPrefix, StringComparison.Ordinal) ? PluginPlatformsHeading
            : SettingsModel.Pages.FirstOrDefault(p => p.Id == pageId)?.Title ?? PluginPlatformsHeading);

    /// <summary>Every page's topic, for the selftest's help pass.</summary>
    internal static IEnumerable<string> HelpTopicsAll =>
        SettingsModel.Pages.Select(p => HelpTopics.SettingsPage(p.Title)).Append(HelpTopics.SettingsPage(PluginPlatformsHeading));

    /// <summary>A page as the window shows it: the model's page, or a plugin platform's.</summary>
    sealed class PageView
    {
        public required string Id { get; init; }
        public required string Title { get; init; }
        public SettingsPage? Page { get; init; }
        public PlatformSettingsPanel? Plugin { get; init; }
        public required TableLayoutPanel Panel { get; init; }
        public List<RowView> Rows { get; } = [];
        public bool Built { get; set; }
    }

    /// <summary>A row's controls (hidden together by the search) and how it reads the model again.</summary>
    sealed class RowView
    {
        public required SettingRow Row { get; init; }
        public required Control[] Parts { get; init; }
        public Label? Callout { get; init; }
        public required Action Refresh { get; init; }
        public bool Matches { get; set; } = true;
        /// <summary>The callout's text when the row is greyed (its reason), else null.</summary>
        public string? Off { get; set; }
        /// <summary>The callout is left to the next row, greyed for the same reason (one line under a run of such rows).</summary>
        public bool Merged { get; set; }
    }

    const int ControlWidth = 320, SliderWidth = 250;

    readonly MainForm _main;
    readonly SettingsModel _model;
    readonly SettingsModel.Snapshot _snapshot;
    readonly ToolTip _tips = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 15000 });
    readonly TextBox _search = new() { PlaceholderText = "Search settings", Dock = DockStyle.Top };
    readonly ListBox _list = new() { Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None };
    readonly Panel _body = new() { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8, 4, 8, 8) };
    readonly Label _none = new() { Text = "No setting has these words.", AutoSize = true, Location = new Point(12, 12), Visible = false };
    readonly Button _ok = new() { Text = "OK", AutoSize = true };
    readonly Button _cancel = new() { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
    readonly Button _reset = new() { Text = "&Reset this page", AutoSize = true };
    readonly Label _pending = new() { AutoSize = true, ForeColor = Theme.Amber, Anchor = AnchorStyles.Left, Margin = new Padding(12, 6, 3, 3) };
    readonly List<PageView> _all = [];
    readonly System.Windows.Forms.Timer _infoTimer = new() { Interval = 1000 };
    readonly List<PageView> _shown = [];
    PluginsPanel? _plugins;
    ConsoleSystem? _running;
    PageView? _current;
    HashSet<string>? _matches;
    bool _loading, _committed, _pluginRestart;

    /// <param name="main">The main window (the app's side of the changes).</param>
    /// <param name="model">The model over the app's settings and host, made for this window.</param>
    /// <param name="running">The running system, or null.</param>
    /// <param name="pluginPlatforms">The plugin platforms that get a page of their own.</param>
    /// <param name="gameOf">A plugin platform's running game (its settings identity), or null.</param>
    public SettingsForm(MainForm main, SettingsModel model, ConsoleSystem? running, IReadOnlyList<PlatformEntry> pluginPlatforms, Func<PlatformEntry, string?> gameOf)
    {
        _main = main;
        _model = model;
        _running = running;
        Text = "Settings";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(980, 640);
        MinimumSize = new Size(720, 420);
        MinimizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        _snapshot = model.TakeSnapshot();

        // the pages: the model's (with the rows this app offers), then a page per plugin platform after the system pages
        foreach (var p in model.PagesFor(null))
            _all.Add(new PageView { Id = p.Id, Title = p.Title, Page = p, Panel = NewPagePanel() });
        int afterSystems = _all.FindLastIndex(v => v.Page?.Systems != null) + 1;
        foreach (var platform in pluginPlatforms)
        {
            var panel = new PlatformSettingsPanel(platform, () => _main.AppSettings.PlatformSettings, gameOf(platform), _tips);
            panel.ValueChanged += def => PluginValueChanged(panel.Platform, def);
            _all.Insert(afterSystems++, new PageView { Id = PluginPrefix + platform.Id, Title = platform.Name, Plugin = panel, Panel = NewPagePanel() });
        }
        foreach (var v in _all) Build(v);

        // the page list with the search box over it, the page, the buttons
        var side = new Panel { Dock = DockStyle.Left, Width = 230, Padding = new Padding(8, 8, 0, 8) };
        var gap = new Panel { Dock = DockStyle.Top, Height = 6 };
        side.Controls.Add(_list);
        side.Controls.Add(gap);
        side.Controls.Add(_search);
        _tips.SetToolTip(_search, "Find a setting by its words: its name, what it does, its choices.");
        _body.Controls.Add(_none);
        foreach (var v in _all) _body.Controls.Add(v.Panel);
        _tips.SetToolTip(_ok, "Keep the changes; a change that restarts the game restarts it now.");
        _tips.SetToolTip(_cancel, "Put every page back as it was when the window opened (Esc).");
        _tips.SetToolTip(_reset, "Set this page's settings to their defaults.");
        var buttons = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 4, Padding = new Padding(8, 6, 8, 8) };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.Controls.Add(_reset, 0, 0);
        buttons.Controls.Add(_pending, 1, 0);
        buttons.Controls.Add(_ok, 2, 0);
        buttons.Controls.Add(_cancel, 3, 0);
        Controls.Add(_body);
        Controls.Add(side);
        Controls.Add(buttons);
        AcceptButton = null; // Enter belongs to the row being edited; OK is a click
        CancelButton = _cancel;

        _list.SelectedIndexChanged += (_, _) => { if (!_loading && _list.SelectedIndex >= 0 && _list.SelectedIndex < _shown.Count) Select(_shown[_list.SelectedIndex]); };
        _search.TextChanged += (_, _) => ApplySearch();
        _ok.Click += (_, _) => Ok();
        _cancel.Click += (_, _) => Close();
        _reset.Click += (_, _) => ResetPage();
        FormClosing += (_, _) =>
        {
            if (_committed) return;
            _model.Restore(_snapshot); // Cancel, Esc or the close box: every page back
            _pluginRestart = false;
        };
        // the read-only lines that change while the game runs (the slowdown counts, the HDR state) follow it
        _infoTimer.Tick += (_, _) => RefreshInfo();
        Shown += (_, _) => _infoTimer.Start();
        Disposed += (_, _) => { _infoTimer.Dispose(); _tips.Dispose(); };
        Theme.Apply(this);
        _list.BackColor = Theme.Void;
        _list.ItemHeight = Math.Max(_list.ItemHeight, TextRenderer.MeasureText("Ag", _list.Font).Height + 10);
        this.AutoScale96();
        LineUpPages();
        FillList();
        Shown += (_, _) => { if (_current != null) Theme.AlignRows(_current.Panel); };
    }

    // as wide as the window, as tall as its rows: the window scrolls a long page down, never sideways
    /// <summary>One label column for every page, as wide as the widest label, so the controls stand at the same place on
    /// each page as the list moves between them.</summary>
    void LineUpPages()
    {
        int w = 0;
        foreach (var v in _all.Where(v => v.Page != null))
            foreach (var l in v.Panel.Controls.OfType<Label>().Where(l => v.Panel.GetColumn(l) == 0 && v.Panel.GetColumnSpan(l) == 1))
                w = Math.Max(w, l.PreferredSize.Width + l.Margin.Horizontal);
        foreach (var v in _all.Where(v => v.Page != null))
            v.Panel.ColumnStyles[0] = new ColumnStyle(SizeType.Absolute, w);
    }

    static TableLayoutPanel NewPagePanel() => new() { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, Visible = false, Margin = Padding.Empty };

    /// <summary>The page shown now (its id: a model page's, or "plugin:" and a platform's id).</summary>
    public string CurrentPageId => _current?.Id ?? "";

    /// <summary>The ids of the pages in the list, in order (selftest).</summary>
    public IReadOnlyList<string> ListedPageIds => [.. _shown.Select(v => v.Id)];

    /// <summary>The titles in the list, as shown (selftest: the running page says so).</summary>
    public IReadOnlyList<string> ListedTitles => [.. _list.Items.Cast<object>().Select(o => o.ToString() ?? "")];

    /// <summary>Whether a change waits for OK to restart the game.</summary>
    public bool RestartWaits => _model.RestartPending || _pluginRestart;

    /// <summary>The model the window draws (selftest).</summary>
    internal SettingsModel Model => _model;

    /// <summary>The search box's text (selftest).</summary>
    public void SetSearch(string text) => _search.Text = text;

    /// <summary>Shows a page (by id; a plugin platform's page is "plugin:" and its id); null or an unknown id: the first page.</summary>
    public void ShowPage(string? id)
    {
        if (id != null && _matches != null && !_shown.Any(v => v.Id == id)) _search.Text = ""; // a page the search hides: the search goes
        var v = _shown.FirstOrDefault(p => p.Id == id) ?? _shown.FirstOrDefault();
        if (v == null) return;
        _loading = true;
        _list.SelectedIndex = _shown.IndexOf(v);
        _loading = false;
        Select(v);
    }

    /// <summary>Another game runs (or none): the running system's page moves to the top of the list.</summary>
    public void RunningChanged(ConsoleSystem? running)
    {
        if (running == _running) return;
        _running = running;
        FillList();
    }

    /// <summary>The control of a row on its page (selftest): its drop-down, tick box, slider, number box, path or button.</summary>
    internal Control? ControlOf(string pageId, string key) =>
        _all.FirstOrDefault(v => v.Id == pageId)?.Rows.FirstOrDefault(r => r.Row.Key == key)?.Parts.ElementAtOrDefault(1);

    /// <summary>The callout under a row as shown now ("" when none; selftest).</summary>
    internal string CalloutOf(string pageId, string key)
    {
        var rows = _all.FirstOrDefault(v => v.Id == pageId)?.Rows;
        int i = rows?.FindIndex(r => r.Row.Key == key) ?? -1;
        if (rows == null || i < 0) return "";
        while (rows[i].Merged && i + 1 < rows.Count) i++; // a run of rows greyed for one reason says it under the last
        return rows[i].Callout is { Visible: true } c ? c.Text : "";
    }

    /// <summary>The rows the shown page draws, by key (selftest).</summary>
    internal IReadOnlyList<string> RowKeysOf(string pageId) => [.. _all.FirstOrDefault(v => v.Id == pageId)?.Rows.Select(r => r.Row.Key) ?? []];

    /// <summary>The shown page's width against the room for it, and its widest control (selftest: no page scrolls sideways).</summary>
    internal (int Page, int Room, string Widest) WidthForTest()
    {
        if (_current == null) return (0, 0, "");
        var widest = _current.Panel.Controls.Cast<Control>().Where(c => c.Visible).OrderByDescending(c => c.Right).FirstOrDefault();
        return (widest?.Right ?? 0, _current.Panel.ClientSize.Width, widest == null ? "" : widest.GetType().Name + " \"" + widest.Text + "\"");
    }

    /// <summary>The labels of the shown page that do not stand beside their row's control (selftest): in every table of the
    /// page, a label of the first column whose middle is not within the height of what the second column holds in its row.</summary>
    internal List<string> LabelsAwayFromTheirRows()
    {
        var bad = new List<string>();
        void Walk(Control c)
        {
            if (c is TableLayoutPanel t)
                foreach (var l in t.Controls.OfType<Label>().Where(l => l.Visible && l.Text.Length > 0 && t.GetColumn(l) == 0 && t.GetColumnSpan(l) == 1))
                    if (t.GetControlFromPosition(1, t.GetRow(l)) is { Visible: true } other)
                    {
                        int mid = l.Top + l.Height / 2;
                        if (mid < other.Top || mid > other.Bottom) bad.Add($"\"{l.Text}\" at {l.Top} beside {other.Top} to {other.Bottom}");
                    }
            foreach (Control k in c.Controls) Walk(k);
        }
        if (_current != null) Walk(_current.Panel);
        return bad;
    }

    /// <summary>Reset this page (selftest).</summary>
    internal Button ResetButtonForTest => _reset;

    /// <summary>OK, as the button does (selftest).</summary>
    internal void PressOk() => _ok.PerformClick();

    // ------------------------------------------------------------------ the list

    void FillList()
    {
        var order = _model.PagesFor(_running).Select(p => p.Id).ToList();
        int afterSystems = order.FindLastIndex(id => _all.First(v => v.Id == id).Page?.Systems != null) + 1;
        if (afterSystems == 0) afterSystems = order.Count;
        foreach (var v in _all.Where(v => v.Plugin != null)) order.Insert(afterSystems++, v.Id);
        // a plugin platform's game: its page first
        if (_running is { } r && _all.FirstOrDefault(v => v.Plugin?.Platform.System == r) is { } runningPlugin)
        {
            order.Remove(runningPlugin.Id);
            order.Insert(0, runningPlugin.Id);
        }
        var keep = _current;
        _shown.Clear();
        foreach (var id in order)
        {
            var v = _all.First(p => p.Id == id);
            if (_matches == null || v.Rows.Any(x => x.Matches) || v.Plugin != null && Matches(v.Title)) _shown.Add(v);
        }
        _loading = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var v in _shown) _list.Items.Add(TitleOf(v));
        _list.EndUpdate();
        _loading = false;
        _none.Visible = _shown.Count == 0;
        if (_shown.Count == 0) { if (_current != null) _current.Panel.Visible = false; _current = null; UpdateButtons(); return; }
        ShowPage(keep != null && _shown.Contains(keep) ? keep.Id : _shown[0].Id);
    }

    string TitleOf(PageView v)
    {
        if (v.Page != null) return SettingsModel.PageTitle(v.Page, _running);
        return _running is { } r && v.Plugin!.Platform.System == r ? v.Title + " (running)" : v.Title;
    }

    bool Matches(string text)
    {
        var q = _search.Text.Trim();
        return q.Length > 0 && text.Contains(q, StringComparison.CurrentCultureIgnoreCase);
    }

    void ApplySearch()
    {
        string q = _search.Text.Trim();
        _matches = q.Length == 0 ? null : _model.Search(q).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var v in _all)
            foreach (var r in v.Rows)
            {
                r.Matches = _matches == null || _matches.Contains(r.Row.Key);
                foreach (var c in r.Parts) c.Visible = r.Matches;
            }
        foreach (var v in _all) ShowCallouts(v);
        FillList();
    }

    void Select(PageView v)
    {
        if (_current == v && v.Panel.Visible) return;
        _body.SuspendLayout();
        if (_current != null) _current.Panel.Visible = false;
        _current = v;
        RefreshPage(v);
        v.Panel.Visible = true;
        _body.AutoScrollPosition = Point.Empty;
        _body.ResumeLayout(true);
        Theme.AlignRows(v.Panel);
        UpdateButtons();
    }

    void UpdateButtons()
    {
        _reset.Enabled = _current != null && (_current.Plugin != null || _current.Page!.Rows.Any(r => r.Kind != SettingRowKind.Button && r.Saved));
        _pending.Text = RestartWaits ? "OK restarts the game to apply the changes that need it." : "";
    }

    // ------------------------------------------------------------------ OK, Cancel, Reset

    void Ok()
    {
        _committed = true;
        bool restarted = _model.Commit();
        if (_pluginRestart && !restarted) _main.RestartForSettings();
        _pluginRestart = false;
        Close();
    }

    void ResetPage()
    {
        if (_current == null) return;
        if (_current.Plugin != null) _current.Plugin.ResetToDefaults();
        else _model.ResetPage(_current.Page!);
        _plugins?.Reload();
        Changed();
    }

    void PluginValueChanged(PlatformEntry platform, SettingDef def)
    {
        _main.AppSettings.Save();
        if (_main.Host.PluginCore is { IsLoaded: true } running && running.Platform == platform)
        {
            if (def.Apply == SettingApply.Immediately) _main.Host.ApplyPluginSettings(platform);
            else _pluginRestart = true;
        }
        UpdateButtons();
    }

    /// <summary>After any change: the shown rows read the model again (one row can change another), the main window follows.</summary>
    void Changed()
    {
        if (_current != null) RefreshPage(_current);
        UpdateButtons();
        _main.SettingsTouched();
    }

    /// <summary>The shown page's read-only lines read again (once a second).</summary>
    void RefreshInfo()
    {
        if (_current == null) return;
        foreach (var r in _current.Rows) if (r.Row.Kind == SettingRowKind.Info) r.Refresh();
    }

    /// <summary>The shown page read again, as after a change (selftest: a value changed outside the window).</summary>
    internal void RefreshForTest() { if (_current != null) RefreshPage(_current); }

    void RefreshPage(PageView v)
    {
        _loading = true;
        try
        {
            foreach (var r in v.Rows) r.Refresh();
            v.Plugin?.LoadValues();
        }
        finally { _loading = false; }
        ShowCallouts(v);
    }

    /// <summary>The callouts under a page's rows: a row's reason or "Restarts the game."; a run of rows greyed for the same
    /// reason (the eight Vs. System switches) says it once, under the last.</summary>
    static void ShowCallouts(PageView v)
    {
        var rows = v.Rows;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            if (r.Callout == null) continue;
            var next = i + 1 < rows.Count ? rows[i + 1] : null;
            r.Merged = r.Off != null && r.Matches && next is { Callout: not null, Matches: true } && next.Off == r.Off;
            r.Callout.Visible = r.Matches && !r.Merged && r.Callout.Text.Length > 0;
        }
    }

    // ------------------------------------------------------------------ the rows

    void Build(PageView v)
    {
        var t = v.Panel;
        t.RowCount = 0;
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var title = new Label { Text = v.Title, AutoSize = true, Font = Theme.Font(FontRole.Title, 12f), ForeColor = Theme.Cyan, Margin = new Padding(3, 4, 3, 10), UseMnemonic = false };
        Put(t, null, title, span: true);
        if (v.Plugin != null)
        {
            Put(t, null, v.Plugin, span: true);
            return;
        }
        foreach (var r in v.Page!.AllRows)
        {
            if (r.Key == "plugins") { AddPluginsList(v, r); continue; }
            if (!SettingsModel.Bound(r)) continue; // a row only another app binds
            v.Rows.Add(AddRow(t, r, NameOn(v, r)));
            if (r.Key == "right") AddCropPresets(v, t);
        }
    }

    string TipOf(SettingRow r)
    {
        string d = _model.Description(r);
        return d.Length > 0 ? d : r.Label + ".";
    }

    static Label RowLabel(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3), MaximumSize = new Size(260, 0), UseMnemonic = false };

    /// <summary>A row's name on a page: a system's row shown on another page (Firmware, Sound, Library and folders, VR) says
    /// which system it is for ("Game Boy Advance: BIOS").</summary>
    static string NameOn(PageView v, SettingRow r)
    {
        if (r.Page == v.Id || SettingsModel.Pages.FirstOrDefault(p => p.Id == r.Page) is not { Systems: not null } home) return r.Label;
        return home.Title + ": " + r.Label;
    }

    RowView AddRow(TableLayoutPanel t, SettingRow r, string name)
    {
        string tip = TipOf(r);
        Control label;
        Control main;
        Control enable;
        Action read;
        switch (r.Kind)
        {
            case SettingRowKind.Choice:
            {
                var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = ControlWidth };
                cb.SelectedIndexChanged += (_, _) =>
                {
                    if (_loading || cb.SelectedIndex < 0) return;
                    int i = cb.SelectedIndex;
                    if (!_model.ChoiceEnabled(r, i)) { _main.SetStatus(r.Label + ": " + cb.Items[i] + " can't be chosen now."); Changed(); return; }
                    _model.SetValue(r, i);
                    Changed();
                };
                read = () =>
                {
                    var choices = _model.Choices(r);
                    if (cb.Items.Count != choices.Count || choices.Where((c, i) => !string.Equals(cb.Items[i] as string, c, StringComparison.Ordinal)).Any())
                    {
                        cb.Items.Clear();
                        foreach (var c in choices) cb.Items.Add(c);
                    }
                    int v = _model.Value(r);
                    int want = v >= 0 && v < cb.Items.Count ? v : -1;
                    if (cb.SelectedIndex != want) cb.SelectedIndex = want;
                };
                (label, main, enable) = (RowLabel(name), cb, cb);
                break;
            }
            case SettingRowKind.Switch:
            {
                var box = new CheckBox { Text = name, AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 5, 3, 3) };
                box.CheckedChanged += (_, _) => { if (_loading) return; _model.SetValue(r, box.Checked ? 1 : 0); Changed(); };
                read = () => { bool on = _model.Value(r) != 0; if (box.Checked != on) box.Checked = on; };
                (label, main, enable) = (new Label { AutoSize = true, Margin = Padding.Empty }, box, box);
                break;
            }
            case SettingRowKind.Slider:
            {
                var bar = new TrackBar { Minimum = r.Min, Maximum = r.Max, SmallChange = r.Step, LargeChange = Math.Max(r.Step, (r.Max - r.Min) / 10), TickFrequency = Math.Max(r.Step, (r.Max - r.Min) / 10), Width = SliderWidth, Margin = new Padding(3, 3, 3, 3) };
                var value = new Label { AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
                var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
                flow.Controls.Add(bar);
                flow.Controls.Add(value);
                bar.ValueChanged += (_, _) =>
                {
                    int v = bar.Value;
                    if (r.Step > 1) v = r.Min + (int)Math.Round((v - r.Min) / (double)r.Step) * r.Step;
                    value.Text = SettingsModel.ValueText(r, v);
                    if (_loading) return;
                    _model.SetValue(r, v);
                    Changed();
                };
                read = () => { int v = Math.Clamp(_model.Value(r), r.Min, r.Max); if (bar.Value != v) bar.Value = v; value.Text = SettingsModel.ValueText(r, v); };
                (label, main, enable) = (RowLabel(name), bar, flow);
                _tips.SetToolTip(value, tip);
                break;
            }
            case SettingRowKind.Number:
            {
                var num = new NumericUpDown { Minimum = r.Min, Maximum = r.Max, Increment = r.Step, Width = 80 };
                num.ValueChanged += (_, _) => { if (_loading) return; _model.SetValue(r, (int)num.Value); Changed(); };
                read = () => { int v = Math.Clamp(_model.Value(r), r.Min, r.Max); if ((int)num.Value != v) num.Value = v; };
                string text = r.PartOf == "overscan" || r.Entry == "overscan" ? "Overscan crop: " + r.Label.ToLowerInvariant() + " (px)" : name;
                (label, main, enable) = (RowLabel(text), num, num);
                break;
            }
            case SettingRowKind.File:
            {
                var path = new TextBox { Width = ControlWidth - 150, ReadOnly = true };
                var choose = new Button { Text = "Choose…", AutoSize = true };
                var clear = new Button { Text = "Clear", AutoSize = true };
                choose.Click += (_, _) => { _model.Press(r); Changed(); };
                clear.Click += (_, _) => { _model.SetText(r, ""); Changed(); };
                var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
                flow.Controls.AddRange([path, choose, clear]);
                read = () =>
                {
                    string p = _model.Text(r);
                    if (path.Text != p) path.Text = p;
                    path.PlaceholderText = p.Length == 0 ? "(none)" : "";
                    clear.Enabled = p.Length > 0;
                };
                _tips.SetToolTip(path, tip);
                _tips.SetToolTip(choose, "Choose the " + (r.Label.Contains("folder", StringComparison.OrdinalIgnoreCase) ? "folder." : "file."));
                _tips.SetToolTip(clear, "None: " + r.Label.ToLowerInvariant() + " is not used.");
                (label, main, enable) = (RowLabel(name), path, flow);
                break;
            }
            case SettingRowKind.Info:
            {
                var line = new Label { AutoSize = true, UseMnemonic = false, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3), MaximumSize = new Size(ControlWidth + 120, 0) };
                read = () => { string text = _model.Text(r); if (line.Text != text) line.Text = text; };
                (label, main, enable) = (RowLabel(name), line, line);
                break;
            }
            case SettingRowKind.Preview:
            {
                var strip = new SwatchStrip { Margin = new Padding(3, 3, 3, 3) };
                read = () => strip.Show(_model.Preview(r));
                (label, main, enable) = (RowLabel(name), strip, strip);
                break;
            }
            default:
            {
                var b = new Button { Text = name + (Opens(r) ? "…" : ""), AutoSize = true, UseMnemonic = false, Margin = new Padding(3, 3, 3, 3) };
                b.Click += (_, _) => { _model.Press(r); Changed(); };
                read = () => { };
                (label, main, enable) = (new Label { AutoSize = true, Margin = Padding.Empty }, b, b);
                break;
            }
        }
        if (r.Kind != SettingRowKind.File) _tips.SetToolTip(main, tip);
        if (label is Label { Text.Length: > 0 }) _tips.SetToolTip(label, tip);
        var callout = new Label { AutoSize = true, ForeColor = Theme.Dim, MaximumSize = new Size(ControlWidth + 120, 0), Margin = new Padding(3, 0, 3, 6), Visible = false, UseMnemonic = false };
        var shown = r.Kind is SettingRowKind.Slider or SettingRowKind.File ? enable : main;
        Put(t, label, shown);
        Put(t, null, callout);
        RowView? view = null;
        void Refresh()
        {
            read();
            string? off = _model.OffReason(r);
            enable.Enabled = off == null;
            string text = off ?? (r.Restarts ? SettingsModel.RestartsText : "");
            if (callout.Text != text) callout.Text = text;
            view?.Off = off;
        }
        view = new RowView { Row = r, Parts = [label, main, shown], Callout = callout, Refresh = Refresh };
        _loading = true;
        try { Refresh(); } finally { _loading = false; }
        callout.Visible = callout.Text.Length > 0;
        return view;
    }

    /// <summary>Puts a row of the page: <paramref name="first"/> in the label column (or nothing), <paramref name="second"/> beside it
    /// (or across both columns when <paramref name="first"/> is null and <paramref name="span"/>). Each row has its own cells, so a row
    /// hidden by the search or a callout with nothing to say takes no room.</summary>
    static void Put(TableLayoutPanel t, Control? first, Control second, bool span = false)
    {
        int row = t.RowCount;
        t.RowCount = row + 1;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        if (first != null) t.Controls.Add(first, 0, row);
        t.Controls.Add(second, first == null && span ? 0 : 1, row);
        if (first == null && span) t.SetColumnSpan(second, 2);
    }

    /// <summary>A button row that opens a window ("…" after its label, as in the menus).</summary>
    static bool Opens(SettingRow r) => r.Key is "controllers" or "hotkeys" or "gb-tilt" or "ra-login" or "vr-settings" || r.Label.StartsWith("Set ", StringComparison.Ordinal);

    void AddCropPresets(PageView v, TableLayoutPanel t)
    {
        var presets = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(3, 0, 0, 6) };
        foreach (var p in DisplaySettingsModel.CropPresets)
        {
            var preset = p;
            var b = new Button { Text = preset.Name, AutoSize = true, UseMnemonic = false };
            _tips.SetToolTip(b, preset.Tip);
            b.Click += (_, _) =>
            {
                foreach (var (key, value) in new[] { ("top", preset.Top), ("bottom", preset.Bottom), ("left", preset.Left), ("right", preset.Right) })
                    _model.SetValue(SettingsModel.Row(key), value);
                Changed();
            };
            presets.Controls.Add(b);
        }
        Put(t, null, presets);
        // hidden with the crop's rows by the search
        v.Rows.Add(new RowView { Row = SettingsModel.Row("right"), Parts = [presets], Refresh = () => { } });
    }

    /// <summary>A Preview row's swatches: <see cref="SettingsModel.PreviewColumns"/> to a line, square, dimmed while the row is
    /// greyed.</summary>
    internal sealed class SwatchStrip : Control
    {
        const int Cell = 18;
        uint[] _colours = [];

        public SwatchStrip()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable, false);
            Size = new Size(SettingsModel.PreviewColumns * Cell, 4 * Cell); // 64 colours; AutoScale96 scales it with the window
        }

        /// <summary>The colours drawn (0xAARRGGBB; selftest).</summary>
        public IReadOnlyList<uint> Colours => _colours;

        public void Show(IReadOnlyList<uint> colours)
        {
            if (colours.SequenceEqual(_colours)) return;
            _colours = [.. colours];
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int cols = SettingsModel.PreviewColumns, lines = Math.Max(1, (_colours.Length + cols - 1) / cols);
            int w = Width / cols, h = Height / lines;
            using var brush = new SolidBrush(Color.Black);
            for (int i = 0; i < _colours.Length; i++)
            {
                brush.Color = Color.FromArgb(unchecked((int)(_colours[i] | 0xFF000000u)));
                e.Graphics.FillRectangle(brush, i % cols * w, i / cols * h, w - 1, h - 1);
            }
            if (Enabled) return;
            brush.Color = Color.FromArgb(170, Theme.Void); // greyed with the knobs above it
            e.Graphics.FillRectangle(brush, ClientRectangle);
        }
    }

    void AddPluginsList(PageView v, SettingRow r)
    {
        _plugins = new PluginsPanel(_main.AppSettings, _tips) { Margin = new Padding(3, 3, 3, 9) };
        Put(v.Panel, null, _plugins, span: true);
        v.Rows.Add(new RowView { Row = r, Parts = [_plugins], Refresh = () => { } });
    }
}
