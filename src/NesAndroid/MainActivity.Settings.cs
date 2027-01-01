using Android.Content;
using Android.Views;
using Android.Views.InputMethods;
using Brand = NesCore.Branding.Theme;

namespace NesAndroid;

/// <summary>
/// The Settings screen (the menu's Settings… row): the desktop's Settings window pages (<see cref="SettingsPages"/>, written from
/// src/BeamRacer.Host/SettingsModel.Rows.cs) over the game, every system's pages whatever runs. The page list (a column, or a strip
/// on a narrow screen) is the first focus column; the page's rows are drawn by the panel's helpers (Choice, Toggle, Dropdown,
/// Stepper, Slider), each row by its one <c>Bind</c> call with the row's key (MainActivity.SettingsRows*.cs). A change applies at once, except
/// a change that needs a new console: it waits for Done. Cancel puts back every setting as it was when the screen opened; Reset this
/// page puts the page's own settings back to their defaults. A greyed row says why under it.
/// </summary>
public partial class MainActivity
{
    const string PrefSettingsPage = "settings_page";
    /// <summary>Preferences Cancel leaves alone: what the screen's actions did (a login, a folder, a file), not settings, and the
    /// screen's own bookkeeping.</summary>
    static readonly string[] KeepOnCancel = ["last_", "ra_token", "ra_user", "menu_collapsed", "lua_uri", "netplay_", "nsf_", "kb_height", "kb_shown",
        "recent", "sync_", PrefSettingsPage];

    bool _settingsOpen, _buildingSettings, _restartPending;
    readonly List<Action> _settingsRefresh = new();
    /// <summary>While a row of the screen is built: why it is greyed now (null: it is not). <see cref="BindEnabled"/> reads it.</summary>
    Func<string?>? _rowOff;
    /// <summary>The row being built: its binding reads the model's label and description from here (<see cref="RL"/>, <see cref="RT"/>).</summary>
    SettingsPages.Row? _row;
    SettingsFrame? _settingsView;
    LinearLayout _settingsBody = null!, _pageColumn = null!, _pageStrip = null!;
    ScrollView _pageScroll = null!, _pageColumnScroll = null!;
    HorizontalScrollView _pageStripScroll = null!;
    EditText _settingsSearch = null!;
    TextView _pageTitle = null!, _pageNote = null!;
    Button _settingsDone = null!, _settingsReset = null!;
    readonly List<(TextView tab, string id)> _pageTabs = new();
    string _settingsPageId = "";
    bool _settingsWide;
    Dictionary<string, object>? _settingsSnapshot;
    Action? _settingsUndo;

    sealed record SettingBinding(Action Build, string[] Prefs, Func<string?>? Off, Action? Reset);
    Dictionary<string, SettingBinding>? _bindings;

    /// <summary>The control of the row <paramref name="key"/> (the model's key): <paramref name="build"/> draws it with the panel's
    /// helpers. <paramref name="prefs"/>: the preferences it keeps (Reset this page removes them, so the default comes back);
    /// <paramref name="reset"/>: what Reset this page does instead or as well; <paramref name="off"/>: why it is greyed now (null: it
    /// is not), besides the model's limits. tools/NesTest settingspages checks every Android row has exactly one.</summary>
    void Bind(string key, Action build, string[]? prefs = null, Func<string?>? off = null, Action? reset = null) =>
        _bindings![key] = new SettingBinding(build, prefs ?? [], off, reset);

    /// <summary>The row being built: its label and description, as the model has them.</summary>
    string RL => _row?.Label ?? "";
    string? RT => _row is { Tip.Length: > 0 } r ? r.Tip : null;

    void EnsureBindings()
    {
        if (_bindings != null) return;
        _bindings = new Dictionary<string, SettingBinding>(StringComparer.Ordinal);
        BindVideoRows(); // MainActivity.SettingsRows.Video.cs
        BindPlayRows(); // MainActivity.SettingsRows.Play.cs: OSD, sound, speed, enhancements, input
        BindSystemRows(); // MainActivity.SettingsRows.Systems.cs
        BindOtherRows(); // MainActivity.SettingsRows.Other.cs: saves, recording, library, achievements, VR, debugging, interface
    }

    // ------------------------------------------------------------ open / close

    /// <summary>Opens the screen, at <paramref name="page"/> (a page id) or at the page last shown.</summary>
    void OpenSettings(string? page = null)
    {
        if (_settingsOpen || _destroyed) return;
        CloseMenu();
        ExitCardboard();
        EnsureBindings();
        if (_settingsView == null) CreateSettingsView();
        _settingsSnapshot = SnapshotPrefs();
        _settingsUndo = SnapshotState();
        _restartPending = false;
        _settingsSearch.Text = ""; // before _settingsOpen: its TextChanged draws nothing while the screen is closed
        _settingsOpen = true;
        GamepadInput.ReleaseAll();
        _controls.ReleaseTouches();
        _controls.Blocked = true;
        ApplyMenuPause();
        _openButton.Focusable = false;
        BuildPageList();
        string id = page ?? Store.GetString(PrefSettingsPage, null) ?? "";
        if (!SettingsPages.All.Any(p => p.Id == id)) id = SettingsPages.For(Running)[0].Id;
        ShowPage(id);
        _settingsView!.Visibility = ViewStates.Visible;
        UpdateBackCallback(); // MainActivity.Tv.cs
        if (!_settingsView.IsInTouchMode) FocusPageTab();
    }

    /// <summary>Done: closes the screen; a change that waited for it restarts the game now.</summary>
    void SettingsDone()
    {
        if (!_settingsOpen) return;
        bool restart = _restartPending;
        CloseSettings();
        if (restart) _host.ApplyConsoleSettings();
    }

    /// <summary>Cancel: every setting back as it was when the screen opened, then closes it (nothing restarts).</summary>
    void SettingsCancel()
    {
        if (!_settingsOpen) return;
        if (_settingsSnapshot != null) RestorePrefs(_settingsSnapshot);
        _settingsUndo?.Invoke();
        ReloadSettings();
        CloseSettings();
    }

    /// <summary>Back (the key, pad B or the gesture): clears the search first, else Done.</summary>
    void SettingsBack()
    {
        if (_settingsSearch.Text?.Length > 0) { _settingsSearch.Text = ""; return; }
        SettingsDone();
    }

    void CloseSettings()
    {
        _settingsOpen = false;
        _restartPending = false;
        _settingsSnapshot = null;
        _settingsUndo = null;
        HideKeyboard();
        _settingsView!.Visibility = ViewStates.Gone;
        _settingsBody.RemoveAllViews();
        _settingsRefresh.Clear();
        _controls.Blocked = false;
        _openButton.Focusable = true;
        ApplyMenuPause();
        UpdateBackCallback();
        CurrentFocus?.ClearFocus();
        FocusOpenButtonOnTv();
    }

    /// <summary>A change that needs a new console: at once outside the screen, at Done while it is open.</summary>
    void RestartConsole()
    {
        if (_settingsOpen) { _restartPending = true; RefreshPanel(); }
        else _host.ApplyConsoleSettings();
    }

    /// <summary>Keys while the screen is open: the D-pad moves the focus, pad A activates, B / Back / Start / Menu are Back.</summary>
    bool SettingsKey(KeyEvent e)
    {
        var k = e.KeyCode;
        if (e.Action == KeyEventActions.Multiple) return false;
        bool down = e.Action == KeyEventActions.Down;
        if (k is Keycode.Back or Keycode.Escape or Keycode.ButtonB or Keycode.ButtonStart or Keycode.ButtonMode or Keycode.Menu || GamepadInput.IsMenuKey(e))
        {
            if (k == Keycode.Escape && CurrentFocus == _settingsSearch && _settingsSearch.Text?.Length > 0) { if (down) _settingsSearch.Text = ""; return true; }
            if (down && e.RepeatCount == 0) { _swallowUp.Add(k); SettingsBack(); }
            return true;
        }
        if (k == Keycode.ButtonA)
        {
            var c = new KeyEvent(e.DownTime, e.EventTime, e.Action, Keycode.DpadCenter, e.RepeatCount, e.MetaState, e.DeviceId, e.ScanCode, e.Flags, e.Source);
            base.DispatchKeyEvent(c);
            return true;
        }
        return false;
    }

    NesCore.Systems.ConsoleSystem? Running => _host.IsLoaded ? _host.RunningSystem : null;

    // ------------------------------------------------------------ the view

    /// <summary>The screen's frame: it re-arranges the page list when its width crosses the two-column width (a phone turned).</summary>
    sealed class SettingsFrame : FrameLayout
    {
        public Action<int>? Resized;
        public SettingsFrame(Context c) : base(c) { }
        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            if (w != oldw) Post(() => Resized?.Invoke(w));
        }
    }

    void CreateSettingsView()
    {
        var root = (GameLayout)_surface.Parent!;
        var frame = new SettingsFrame(this) { Visibility = ViewStates.Gone, Clickable = true, Focusable = false };
        frame.SetBackgroundColor(UiUtil.Bg);
        var col = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        frame.AddView(col, new FrameLayout.LayoutParams(-1, -1));
        frame.Resized = w => ArrangeSettings(w);
        PadForInsets(col);

        // the title (SETTINGS + the beam, as the panel's PIT STOP) with the help button; the search under it
        var title = UiUtil.TitleText(this, "Settings", 22);
        // Help opens the shown page's heading of the Settings window's manual page (the same page as the desktop's)
        col.AddView(HelpActivity.TitleRow(this, title, () => _settingsPageId.Length > 0 && !(_settingsSearch.Text?.Trim().Length > 0)
            ? NesCore.Help.HelpTopics.SettingsPage(SettingsPages.All.First(p => p.Id == _settingsPageId).Title)
            : NesCore.Help.HelpTopics.AndroidSettings));
        _settingsSearch = UiUtil.StyleInput(this, new EditText(this) { Hint = "Search settings", ImeOptions = ImeAction.Search });
        _settingsSearch.SetSingleLine(true);
        _settingsSearch.ContentDescription = "Search settings";
        _settingsSearch.TextChanged += (_, _) => { if (_settingsOpen) ShowSearchOrPage(); };
        _settingsSearch.EditorAction += (_, e) => { if (e.ActionId == ImeAction.Search) { HideKeyboard(); e.Handled = true; } };
        col.AddView(_settingsSearch, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp8 });

        // the page list: a strip on a narrow screen, a column beside the page on a wide one (ArrangeSettings)
        _pageStrip = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        _pageStripScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false, HorizontalFadingEdgeEnabled = true };
        _pageStripScroll.SetFadingEdgeLength((int)(24 * _md));
        _pageStripScroll.AddView(_pageStrip);
        col.AddView(_pageStripScroll, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp4 });
        var hair = new View(this);
        hair.SetBackgroundColor(UiUtil.Rim);
        col.AddView(hair, new LinearLayout.LayoutParams(-1, Math.Max(1, (int)_md)));

        var split = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        _pageColumn = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _pageColumnScroll = new ScrollView(this) { VerticalScrollBarEnabled = false };
        _pageColumnScroll.AddView(_pageColumn);
        split.AddView(_pageColumnScroll, new LinearLayout.LayoutParams((int)(200 * _md), -1) { RightMargin = _mp8 * 2 });
        var page = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _pageTitle = UiUtil.Header(this, "", 13);
        _pageTitle.SetPadding(0, _mp8, 0, 0);
        page.AddView(_pageTitle);
        _pageNote = UiUtil.Label(this, 12);
        _pageNote.SetTextColor(UiUtil.Dim);
        page.AddView(_pageNote);
        _settingsBody = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _settingsBody.SetPadding(_mp4, 0, _mp4, _mp8 * 3);
        _pageScroll = new ScrollView(this) { FillViewport = true };
        _pageScroll.AddView(_settingsBody);
        page.AddView(_pageScroll, new LinearLayout.LayoutParams(-1, 0, 1f));
        split.AddView(page, new LinearLayout.LayoutParams(0, -1, 1f));
        col.AddView(split, new LinearLayout.LayoutParams(-1, 0, 1f) { TopMargin = _mp4 });

        // Reset this page / Cancel / Done
        // not baseline-aligned: a label that wraps would push its button down and cut it off at the bottom
        var bar = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal, BaselineAligned = false };
        _settingsReset = UiUtil.Btn(this, "Reset this page");
        _settingsReset.Click += (_, _) => ResetPage();
        var cancel = UiUtil.Btn(this, "Cancel");
        cancel.ContentDescription = "Cancel: every setting back as it was when Settings opened";
        cancel.Click += (_, _) => SettingsCancel();
        _settingsDone = UiUtil.PrimaryBtn(this, "Done");
        _settingsDone.Click += (_, _) => SettingsDone();
        bar.AddView(_settingsReset, new LinearLayout.LayoutParams(0, -1, 1.4f) { RightMargin = _mp4 });
        bar.AddView(cancel, new LinearLayout.LayoutParams(0, -1, 1f) { RightMargin = _mp4 });
        bar.AddView(_settingsDone, new LinearLayout.LayoutParams(0, -1, 1.2f));
        col.AddView(bar, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp8 });

        _settingsView = frame;
        root.SettingsView = frame;
        root.AddView(frame);
    }

    /// <summary>Keeps the screen's text clear of the camera cutout and the system bars, and on a TV inside the overscan margins.</summary>
    void PadForInsets(View col)
    {
        var (top, left, right) = GameLayout.CutoutInsets;
        int p = _mp8 * 2;
        col.SetPadding(p + left, p + top, p + right, p);
        if (_tv) Tv.Overscan(col, this);
    }

    /// <summary>Two columns from 600 dp wide; below, the page list is a strip over the page.</summary>
    void ArrangeSettings(int width)
    {
        bool wide = width >= 600 * _md;
        if (wide == _settingsWide && _pageTabs.Count > 0 && _pageTabs[0].tab.Parent != null) return;
        _settingsWide = wide;
        PadForInsets((View)_settingsView!.GetChildAt(0)!);
        _pageStripScroll.Visibility = wide ? ViewStates.Gone : ViewStates.Visible;
        _pageColumnScroll.Visibility = wide ? ViewStates.Visible : ViewStates.Gone;
        _pageColumn.RemoveAllViews();
        _pageStrip.RemoveAllViews();
        foreach (var (tab, _) in _pageTabs)
        {
            (tab.Parent as ViewGroup)?.RemoveView(tab);
            if (wide) _pageColumn.AddView(tab, new LinearLayout.LayoutParams(-1, -2));
            else _pageStrip.AddView(tab, new LinearLayout.LayoutParams(-2, -2));
        }
    }

    /// <summary>The page list: the running system's page first and marked "(running)" (SettingsPages.For).</summary>
    void BuildPageList()
    {
        _pageTabs.Clear();
        foreach (var p in SettingsPages.For(Running))
        {
            var tab = new TextView(this) { Text = SettingsPages.TitleOf(p, Running), Typeface = UiUtil.Semi(this), TextSize = 14, Focusable = true, Clickable = true };
            tab.SetTextColor(UiUtil.Dim);
            tab.SetPadding(_mp8 + _mp4, _mp8 + _mp4, _mp8 + _mp4, _mp8 + _mp4);
            tab.SetMinHeight(UiUtil.Target(this));
            var bg = new Android.Graphics.Drawables.StateListDrawable();
            bg.AddState([Android.Resource.Attribute.StateFocused], new CutDrawable(0, Brand.Cyan, 2f * _md, Brand.Cut * _md));
            bg.AddState([Android.Resource.Attribute.StateSelected], new CutDrawable(Brand.Raised, Brand.Rim, _md, Brand.Cut * _md));
            bg.AddState([Android.Resource.Attribute.StatePressed], new CutDrawable(Brand.Raised, 0, 0, Brand.Cut * _md));
            tab.Background = bg;
            string id = p.Id;
            tab.Click += (_, _) => { if (_settingsSearch.Text?.Length > 0) _settingsSearch.Text = ""; ShowPage(id); };
            _pageTabs.Add((tab, id));
        }
        _settingsWide = !(_settingsView!.Width >= 600 * _md); // forces the arrangement
        ArrangeSettings(_settingsView.Width > 0 ? _settingsView.Width : Resources!.DisplayMetrics!.WidthPixels);
    }

    void FocusPageTab()
    {
        var at = _pageTabs.FindIndex(t => t.id == _settingsPageId);
        (at >= 0 ? _pageTabs[at].tab : _pageTabs.FirstOrDefault().tab)?.RequestFocus();
    }

    void ShowSearchOrPage()
    {
        if (_settingsSearch.Text?.Trim().Length > 0) ShowSearch(_settingsSearch.Text!);
        else ShowPage(_settingsPageId);
    }

    /// <summary>Draws a page's rows: its own, then the rows of other pages it shows too.</summary>
    void ShowPage(string id)
    {
        var page = SettingsPages.All.FirstOrDefault(p => p.Id == id) ?? SettingsPages.For(Running)[0];
        id = page.Id;
        _settingsPageId = id;
        Store.Edit()!.PutString(PrefSettingsPage, id)!.Apply();
        _pageTitle.Text = page.Title.ToUpperInvariant();
        _pageNote.Text = page.Systems == null ? ""
            : Running is { } r && page.Systems.Contains(r) ? "The running game's system."
            : "Takes effect when a game of this system runs.";
        _pageNote.Visibility = _pageNote.Text!.Length > 0 ? ViewStates.Visible : ViewStates.Gone;
        BeginRows();
        foreach (var row in page.Rows) BuildSettingRow(row);
        if (page.Also.Length > 0)
        {
            SubHeader("Also here");
            // rows from several pages (Firmware: every system's BIOS) are named by their page, as "BIOS" alone would not say whose
            bool many = page.Also.Select(k => SettingsPages.HomeOf(k).Id).Distinct().Count() > 1;
            string? home = null;
            foreach (var key in page.Also)
            {
                var from = SettingsPages.HomeOf(key);
                if (many && from.Id != home) { home = from.Id; Label(from.Title); }
                BuildSettingRow(SettingsPages.Find(key));
            }
        }
        EndRows();
        for (int i = 0; i < _pageTabs.Count; i++)
        {
            bool on = _pageTabs[i].id == id;
            _pageTabs[i].tab.Selected = on;
            _pageTabs[i].tab.SetTextColor(on ? UiUtil.Fg : UiUtil.Dim);
            if (!on) continue;
            var t = _pageTabs[i].tab; // keep the shown page's name in sight: the strip scrolls sideways, the column up and down
            if (!_settingsWide) _pageStripScroll.Post(() => _pageStripScroll.SmoothScrollTo(Math.Max(0, t.Left - _mp8 * 4), 0));
            else _pageColumnScroll.Post(() =>
            {
                int top = _pageColumnScroll.ScrollY, h = _pageColumnScroll.Height;
                if (t.Top < top || t.Bottom > top + h) _pageColumnScroll.SmoothScrollTo(0, Math.Max(0, t.Top - h / 3));
            });
        }
    }

    /// <summary>The rows the search finds, under the title of their page.</summary>
    void ShowSearch(string query)
    {
        var found = SettingsPages.Search(query);
        _pageTitle.Text = "SEARCH";
        _pageNote.Text = found.Count == 0 ? "No setting matches \"" + query.Trim() + "\"." : found.Count == 1 ? "1 setting." : found.Count + " settings.";
        _pageNote.Visibility = ViewStates.Visible;
        BeginRows();
        string? at = null;
        foreach (var (page, row) in found)
        {
            if (page.Id != at) { SubHeader(page.Title); at = page.Id; }
            BuildSettingRow(row);
        }
        EndRows();
        foreach (var (tab, _) in _pageTabs) { tab.Selected = false; tab.SetTextColor(UiUtil.Dim); }
    }

    void BeginRows()
    {
        _settingsBody.RemoveAllViews();
        _settingsRefresh.Clear();
        _buildingSettings = true;
    }

    void EndRows()
    {
        _buildingSettings = false;
        _row = null;
        _rowOff = null;
        _pageScroll.ScrollTo(0, 0);
        RefreshSettings();
    }

    /// <summary>A heading inside the page (a search result's page, "Also here"): never last, a row always follows it.</summary>
    void SubHeader(string text)
    {
        var t = UiUtil.Header(this, text, 12);
        t.SetPadding(0, _mp8 * 3, 0, 0);
        _settingsBody.AddView(t);
    }

    /// <summary>One row: its binding's controls, greyed with the reason under them while a limit holds, and "Restarts the game." for a
    /// row that needs a new console.</summary>
    void BuildSettingRow(SettingsPages.Row row)
    {
        var b = _bindings![row.Key];
        Func<string?> off = () => RowOffReason(row, b);
        _row = row;
        _rowOff = off;
        b.Build();
        _rowOff = null;
        Caption(() => off() ?? "");
        if (row.Restarts) Caption(() => SettingsPages.RestartsText); // at Done (RestartConsole)
        _row = null;
    }

    string? RowOffReason(SettingsPages.Row row, SettingBinding b) =>
        SettingsPages.LimitReason(row.Limits, _host.Movies.Active, _host.NetplayActive, _host.Netplay is { Role: NesCore.NetplayRole.Client }, _host.Hardcore)
        ?? (row.Restarts && _host.NetplayActive ? SettingsPages.OffNetplay : null)
        ?? b.Off?.Invoke();

    void RefreshSettings()
    {
        if (!_settingsOpen || _buildingSettings) return;
        foreach (var r in _settingsRefresh) r();
        _settingsDone.Text = _restartPending && _host.IsLoaded ? "Done (restarts the game)" : "Done";
        bool searching = _settingsSearch.Text?.Trim().Length > 0;
        _settingsReset.Enabled = !searching;
        _settingsReset.Alpha = searching ? Brand.DisabledAlpha : 1f;
    }

    void HideKeyboard()
    {
        if (GetSystemService(InputMethodService) is InputMethodManager im) im.HideSoftInputFromWindow(_settingsSearch?.WindowToken, HideSoftInputFlags.None);
    }

    /// <summary>A slider from <paramref name="min"/> to <paramref name="max"/> with its value beside the label.</summary>
    void Slider(string label, Func<int> get, Action<int> set, int min = 0, int max = 100, string unit = "%", string? help = null)
    {
        var l = UiUtil.Label(this, 14);
        l.SetPadding(0, _mp8, 0, 0);
        SetHelp(l, help, label);
        var bar = new SeekBar(this) { Max = max - min, Focusable = true }; // a SeekBar starts at 0: its progress is the value less min
        UiUtil.StyleSeek(this, bar);
        SetHelp(bar, help, label);
        bar.ContentDescription ??= label;
        bar.ProgressChanged += (_, e) => { if (e.FromUser) { set(e.Progress + min); RefreshPanel(); } };
        OnRefresh(() => { int v = get(); l.Text = label + ": " + (min < 0 && v > 0 ? "+" : "") + v + unit; if (bar.Progress != v - min) bar.Progress = v - min; });
        BindEnabled(bar, null);
        AddPanelView(l);
        AddPanelView(bar, new LinearLayout.LayoutParams(-1, -2));
    }

    // ------------------------------------------------------------ reset, cancel

    /// <summary>Reset this page: the page's own settings back to their defaults (the rows it also shows belong to other pages).</summary>
    void ResetPage()
    {
        var page = SettingsPages.All.First(p => p.Id == _settingsPageId);
        var e = Store.Edit()!;
        var actions = new List<Action>();
        foreach (var row in page.Rows)
        {
            var b = _bindings![row.Key];
            if (RowOffReason(row, b) != null) continue; // a greyed row keeps its value
            foreach (var k in b.Prefs) e.Remove(k);
            if (b.Reset != null) actions.Add(b.Reset);
        }
        e.Commit();
        foreach (var a in actions) a();
        ReloadSettings();
        if (page.Rows.Any(r => r.Restarts) && _host.IsLoaded) _restartPending = true;
        ShowPage(page.Id);
    }

    /// <summary>The preferences as they are, to put back on Cancel.</summary>
    Dictionary<string, object> SnapshotPrefs()
    {
        var d = new Dictionary<string, object>(StringComparer.Ordinal);
        if (Store.All is { } all)
            foreach (var (k, v) in all)
                if (Plain(v) is { } p) d[k] = p;
        return d;
    }

    /// <summary>What is not a preference but a setting of the screen, to put back on Cancel: strict mode, the Vs. System DIP switches
    /// of the running game, hardcore mode.</summary>
    Action SnapshotState()
    {
        bool strict = _host.StrictMode;
        byte? dip = _host.IsLoaded && _host.NesActive && _host.Nes.Vs is { } vs ? vs.Dip : null;
        bool hardcore = _host.Achievements?.HardcoreEnabled == true;
        return () =>
        {
            if (_host.StrictMode != strict) _host.SetStrictMode(strict, out _);
            if (dip is { } d && _host.IsLoaded && _host.NesActive && _host.Nes.Vs is { } v2) v2.Dip = d;
            if (_host.Achievements is { } a && a.HardcoreEnabled != hardcore) a.HardcoreEnabled = hardcore;
        };
    }

    static bool KeptOnCancel(string key) => KeepOnCancel.Any(k => key.StartsWith(k, StringComparison.Ordinal));

    void RestorePrefs(Dictionary<string, object> was)
    {
        var now = SnapshotPrefs();
        var e = Store.Edit()!;
        foreach (var k in now.Keys)
            if (!KeptOnCancel(k) && !was.ContainsKey(k)) e.Remove(k);
        foreach (var (k, v) in was)
        {
            if (KeptOnCancel(k) || now.TryGetValue(k, out var n) && Same(n, v)) continue;
            switch (v)
            {
                case bool b: e.PutBoolean(k, b); break;
                case int i: e.PutInt(k, i); break;
                case long l: e.PutLong(k, l); break;
                case float f: e.PutFloat(k, f); break;
                case string s: e.PutString(k, s); break;
                case string[] set: e.PutStringSet(k, set); break;
            }
        }
        e.Commit();
    }

    static bool Same(object a, object b) => a is string[] x && b is string[] y ? x.Order().SequenceEqual(y.Order()) : a.Equals(b);

    /// <summary>A preference's value as a plain .NET value (bool, int, long, float, string, or a string set as string[]).</summary>
    static object? Plain(object? v) => v switch
    {
        null => null,
        bool or int or long or float or string => v,
        Java.Lang.Boolean b => b.BooleanValue(),
        Java.Lang.Integer i => i.IntValue(),
        Java.Lang.Long l => l.LongValue(),
        Java.Lang.Float f => f.FloatValue(),
        Java.Lang.String s => s.ToString(),
        System.Collections.IEnumerable set => set.Cast<object>().Select(x => x.ToString() ?? "").ToArray(),
        _ => null,
    };

    /// <summary>Every setting read again from the preferences (Cancel, Reset this page): what OnCreate and OnResume load.</summary>
    void ReloadSettings()
    {
        var p = Store;
        SetShowFps(p.GetBoolean(PrefFps, false));
        SetSafeZone(p.GetBoolean(PrefSafeZone, true));
        ApplySavedPalette();
        NesCore.FdsBios.Choice = (NesCore.FdsBiosChoice)Math.Clamp(p.GetInt(PrefFdsBios, 0), 0, 3);
        _host.SetHdPacks(p.GetBoolean(PrefHdPacks, true));
        _host.RemoveSpriteLimit = p.GetBoolean(PrefNoSpriteLimit, false);
        _host.EmulateOamCorruption = p.GetBoolean(PrefOamCorruption, false);
        LoadConsolePrefs();
        LoadGameBoyPrefs();
        LoadSnesGbaPrefs();
        LoadAddOnPrefs();
        LoadSegaCdPrefs();
        LoadPs1Prefs();
        LoadCommodorePrefs();
        LoadAtari8Prefs();
        LoadN64Prefs();
        LoadSaturnPrefs();
        LoadMsxPrefs();
        LoadTownsPrefs();
        LoadRewindPrefs();
        LoadSpeedPrefs();
        LoadInputPrefs(p);
        LoadTasPrefs();
        LoadAutoStatePrefs();
        LoadStereoPrefs();
        LoadEnhancementPrefs();
        ApplySensorPrefs();
        _videoOptions = p.GetString(PrefVideo, null) is { } saved ? NesCore.Video.VideoOptions.Parse(saved) : new NesCore.Video.VideoOptions { Scale = 2 };
        _kbView.Opacity = p.GetFloat(PrefKbOpacity, 0.7f);
        _pauseInMenu = p.GetBoolean(PrefMenuPause, true);
        _host.ApplyDisplay(DisplayPrefs.Load(this));
        UpdatePictureArea();
        _host.UseGl = DisplayPrefs.LoadGl(this);
        _host.VsyncLock = DisplayPrefs.LoadVsync(this);
        UpdateRefresh();
        ApplyMenuPause();
        RefreshPanel();
    }

    // ------------------------------------------------------------ the test hook

    /// <summary>The test hook behind <c>adb shell am start ... --ez settings_dump true</c>: opens the screen, shows every page in turn
    /// and logs its rows (tag BeamRacerSettings: page, text), then a search, and closes it with Cancel. Changes no setting.</summary>
    void SettingsDumpFromIntent(Intent? i)
    {
        if (i == null || !i.GetBooleanExtra("settings_dump", false)) return;
        i.PutExtra("settings_dump", false); // once
        _surface.PostDelayed(() =>
        {
            if (_destroyed) return;
            OpenSettings();
            DumpPage(0);
        }, 3000);
    }

    void DumpPage(int at)
    {
        var pages = SettingsPages.For(Running);
        if (!_settingsOpen) return;
        if (at < pages.Count) ShowPage(pages[at].Id);
        else _settingsSearch.Text = "scanline";
        _settingsBody.PostDelayed(() =>
        {
            if (!_settingsOpen) return;
            string name = at < pages.Count ? pages[at].Id : "search";
            int rows = 0;
            void Walk(View v)
            {
                if (v.Visibility != ViewStates.Visible) return;
                if (v is Spinner sp) { Log(sp.SelectedItem?.ToString() ?? "", v); return; }
                if (v is TextView tv) { if (tv.Text is { Length: > 0 } t) Log(t.Replace('\n', ' '), v); return; }
                if (v is ViewGroup g) for (int k = 0; k < g.ChildCount; k++) Walk(g.GetChildAt(k)!);
            }
            void Log(string text, View v) { rows++; Android.Util.Log.Info("BeamRacerSettings", name + "\t" + (v.Enabled ? "" : "(greyed) ") + text); }
            Walk(_settingsBody);
            Android.Util.Log.Info("BeamRacerSettings", name + "\t(end)\t" + rows + " texts");
            if (at < pages.Count) DumpPage(at + 1);
            else { Android.Util.Log.Info("BeamRacerSettings", "(done)\t" + pages.Count + " pages"); SettingsCancel(); }
        }, 400);
    }
}
