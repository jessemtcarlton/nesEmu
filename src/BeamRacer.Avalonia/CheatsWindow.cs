using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NesCore;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Tools > Cheats (every system): the running game's codes (Game Genie, GameShark, Action Replay, ROM and RAM codes) with their ticks, add and remove, import of
/// a .cht file, a pasted list and the built-in cheat database: the shared <see cref="CheatEditing"/> drawn as the Windows
/// app's dialog. Saved with the game as &lt;rom&gt;.cht.
/// </summary>
sealed class CheatsWindow : Window
{
    readonly EmulatorHost _host;
    readonly IAppUi _ui;
    readonly TextTable _list;
    readonly TextBox _code, _desc;
    readonly TextBlock _error = new() { Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Amber)), Margin = new Avalonia.Thickness(8, 2), TextWrapping = TextWrapping.Wrap };
    Cheat[] _cheats = [];

    public CheatsWindow(EmulatorHost host, IAppUi ui)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _ui = ui;
        Title = CheatEditing.Title(host);
        Width = 700;
        Height = 420;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        _list = new TextTable(("Code", 120, CheatEditing.ColumnTips[0]), ("Decoded", 250, CheatEditing.ColumnTips[1]), ("Description", 280, CheatEditing.ColumnTips[2]))
        {
            RowCount = () => _cheats.Length,
            Ticked = r => r < _cheats.Length && _cheats[r].Enabled,
        };
        _list.Cell = (r, c) => r >= _cheats.Length ? "" : c switch { 0 => _cheats[r].Code, 1 => _cheats[r].Describe(), _ => _cheats[r].Description };
        _list.TickClicked += r => { if (r < _cheats.Length) { CheatEditing.SetEnabled(_host, _cheats[r], !_cheats[r].Enabled); Refill(); } };
        _list.DeletePressed += RemoveSelected;
        _code = new TextBox { Width = 210, Watermark = CheatEditing.CodeHintFor(host) };
        ToolTip.SetTip(_code, CheatEditing.CodeTipFor(host));
        _desc = new TextBox { Width = 210, Watermark = CheatEditing.DescriptionHint };
        ToolTip.SetTip(_desc, CheatEditing.DescriptionTip);
        foreach (var box in new[] { _code, _desc }) box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Add(); e.Handled = true; } };
        var add = Button("Add", CheatEditing.AddTip, Add);
        var remove = Button("Remove", CheatEditing.RemoveTip, RemoveSelected);
        var browse = Button("Browse cheat database…", CheatEditing.BrowseTip, Browse);
        var import = Button("Import .cht…", CheatEditing.ImportTip, Import);
        var paste = Button("Paste list…", CheatEditing.PasteTip, Paste);
        var close = Button("Close", CheatEditing.CloseTip, Close);
        var row1 = Row(new TextBlock { Text = "Code", VerticalAlignment = VerticalAlignment.Center }, _code, _desc, add, remove);
        var row2 = Row(browse, import, paste);
        var closeRow = Row(close);
        closeRow.HorizontalAlignment = HorizontalAlignment.Right;
        var bottom = new StackPanel();
        bottom.Children.Add(_error);
        bottom.Children.Add(row1);
        bottom.Children.Add(row2);
        bottom.Children.Add(closeRow);
        var dock = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(bottom);
        dock.Children.Add(_list);
        Content = dock;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        if (CheatEditing.Unavailable(host) is { } why)
        {
            foreach (var c in new Control[] { _code, _desc, add, remove, browse, import, paste }) c.IsEnabled = false;
            _error.Text = why;
        }
        Refill();
    }

    static Button Button(string text, string tip, Action click)
    {
        var b = new Button { Content = text };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    static StackPanel Row(params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Avalonia.Thickness(6, 3) };
        foreach (var c in items) p.Children.Add(c);
        return p;
    }

    void Refill()
    {
        _cheats = _host.IsLoaded ? CheatEditing.List(_host) : [];
        _list.Refresh();
    }

    /// <summary>Adds the code typed (also the selftest's way in).</summary>
    internal void Add()
    {
        if (!CheatEditing.TryAdd(_host, _code.Text ?? "", _desc.Text ?? "", out var err)) { _error.Text = err; return; }
        _error.Text = "";
        _code.Text = _desc.Text = "";
        Refill();
        _code.Focus();
    }

    void RemoveSelected()
    {
        foreach (int r in _list.SelectedRows.Reverse()) if (r < _cheats.Length) CheatEditing.Remove(_host, _cheats[r]);
        Refill();
    }

    /// <summary>Adds what an import read and says how many.</summary>
    internal void AddImported(CheatImportResult r, string source)
    {
        _error.Text = CheatEditing.AddImported(_host, r, source, out bool nothing);
        _error.Foreground = new SolidColorBrush(Color.FromUInt32(nothing ? Brand.Amber : Brand.Ink));
        Refill();
    }

    async void Import()
    {
        var path = await _ui.PickFile(CheatEditing.ImportTitle, [("Cheat files", ["*.cht", "*.txt"]), ("All files", ["*"])], null).ConfigureAwait(true);
        if (path == null) return;
        var read = CheatEditing.ReadFile(path, CheatEditing.System(_host), out var error);
        if (read == null) { _error.Text = error; return; }
        AddImported(read, Path.GetFileName(path));
    }

    async void Paste()
    {
        var w = new CheatPasteWindow(CheatEditing.System(_host), CheatEditing.PasteIntroFor(_host));
        var r = await w.ShowDialog<CheatImportResult?>(this).ConfigureAwait(true);
        if (r != null) AddImported(r, "Pasted list");
    }

    async void Browse()
    {
        var w = new CheatDatabaseWindow(CheatEditing.System(_host), CheatEditing.RomNames(_host));
        var chosen = await w.ShowDialog<List<Cheat>?>(this).ConfigureAwait(true);
        if (chosen is not { Count: > 0 }) return;
        var r = new CheatImportResult();
        r.Cheats.AddRange(chosen);
        AddImported(r, "Cheat database");
    }

    // ---- the selftest's handles
    internal TextBox CodeBox => _code;
    internal TextBox DescriptionBox => _desc;
    internal string Error => _error.Text ?? "";
    internal TextTable List => _list;
}

/// <summary>The paste box for a cheat list (one code per line, a GameHacking.org copy, RetroArch .cht text), with a live count.</summary>
sealed class CheatPasteWindow : Window
{
    readonly TextBox _text = new() { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace") };
    readonly TextBlock _info = new() { Margin = new Avalonia.Thickness(6, 2), TextWrapping = TextWrapping.Wrap };

    readonly NesCore.Systems.ConsoleSystem _system;

    public CheatPasteWindow() : this(NesCore.Systems.ConsoleSystem.Nes, CheatEditing.PasteIntro) { }

    /// <summary>The paste box for a system's codes, with the first line of text <paramref name="introText"/>.</summary>
    public CheatPasteWindow(NesCore.Systems.ConsoleSystem system, string introText)
    {
        _system = system;
        Title = CheatEditing.PasteTitle;
        Width = 640;
        Height = 420;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        ToolTip.SetTip(_text, CheatEditing.PasteTip);
        _text.TextChanged += (_, _) => _info.Text = CheatEditing.PastePreview(_text.Text ?? "", _system);
        var ok = new Button { Content = "Import" };
        ToolTip.SetTip(ok, CheatEditing.PasteImportTip);
        ok.Click += (_, _) => Close(CheatImport.Parse(_text.Text ?? "", _system));
        var cancel = new Button { Content = "Cancel" };
        ToolTip.SetTip(cancel, CheatEditing.CancelTip);
        cancel.Click += (_, _) => Close(null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Avalonia.Thickness(6) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var intro = new TextBlock { Text = introText, TextWrapping = TextWrapping.Wrap, Margin = new Avalonia.Thickness(6) };
        var dock = new DockPanel();
        DockPanel.SetDock(intro, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(_info, Dock.Bottom);
        dock.Children.Add(intro);
        dock.Children.Add(buttons);
        dock.Children.Add(_info);
        dock.Children.Add(_text);
        Content = dock;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(null); e.Handled = true; } };
    }

    internal TextBox Text => _text;
    internal string Preview => _info.Text ?? "";
}

/// <summary>The built-in cheat database (libretro-database, CC-BY-SA 4.0): the games matching the running one, a search for
/// another, and its cheats to tick; the ticked ones are added to the game's list, turned off.</summary>
sealed class CheatDatabaseWindow : Window
{
    readonly TextBox _search = new() { Watermark = CheatEditing.DbSearchHint, Margin = new Avalonia.Thickness(6) };
    readonly ListBox _games = new();
    readonly TextTable _cheats;
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Avalonia.Thickness(8, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    readonly List<CheatDatabase.MatchResult> _matches;
    IReadOnlyList<CheatDbGame> _shown = [];
    List<Cheat> _list = [];
    readonly HashSet<Cheat> _ticked = [];

    readonly NesCore.Systems.ConsoleSystem _system;

    public CheatDatabaseWindow(params string?[] romNames) : this(NesCore.Systems.ConsoleSystem.Nes, romNames) { }

    /// <summary>The database of <paramref name="system"/>, matched to the game by <paramref name="romNames"/>.</summary>
    public CheatDatabaseWindow(NesCore.Systems.ConsoleSystem system, params string?[] romNames)
    {
        _system = system;
        Title = CheatEditing.DbTitle;
        Width = 880;
        Height = 520;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        ToolTip.SetTip(_search, CheatEditing.DbSearchTip);
        ToolTip.SetTip(_games, "The games of the database; the best matches for this game come first.");
        _cheats = new TextTable(("Cheat", 400, CheatEditing.DbColumnTips[0]), ("Code", 200, CheatEditing.DbColumnTips[1]))
        {
            RowCount = () => _list.Count,
            Ticked = r => r < _list.Count && _ticked.Contains(_list[r]),
        };
        _cheats.Cell = (r, c) => r >= _list.Count ? "" : c == 0 ? CheatEditing.DbName(_list[r]) : _list[r].Code;
        _cheats.TickClicked += r => { if (r < _list.Count && !_ticked.Remove(_list[r])) _ticked.Add(_list[r]); Status(); };
        var all = new Button { Content = "Tick all" };
        ToolTip.SetTip(all, CheatEditing.DbAllTip);
        all.Click += (_, _) => { foreach (var c in _list) _ticked.Add(c); _cheats.Refresh(); Status(); };
        var none = new Button { Content = "Untick all" };
        ToolTip.SetTip(none, CheatEditing.DbNoneTip);
        none.Click += (_, _) => { _ticked.Clear(); _cheats.Refresh(); Status(); };
        var add = new Button { Content = "Add ticked" };
        ToolTip.SetTip(add, CheatEditing.DbAddTip);
        add.Click += (_, _) => Close(_list.Where(_ticked.Contains).ToList());
        var cancel = new Button { Content = "Cancel" };
        ToolTip.SetTip(cancel, CheatEditing.CancelTip);
        cancel.Click += (_, _) => Close(null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Avalonia.Thickness(6) };
        foreach (var b in new[] { all, none, add, cancel }) buttons.Children.Add(b);
        var bottom = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(_status);
        var credit = new TextBlock { Text = CheatDatabase.HasDatabase(system) ? CheatEditing.DbCredit : "The cheat database has no " + NesCore.Systems.ConsoleSystems.Name(system) + " games.", Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)), Margin = new Avalonia.Thickness(8, 2) };
        var left = new DockPanel { Width = 290 };
        DockPanel.SetDock(_search, Dock.Top);
        left.Children.Add(_search);
        left.Children.Add(_games);
        var dock = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(credit, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        dock.Children.Add(bottom);
        dock.Children.Add(credit);
        dock.Children.Add(left);
        dock.Children.Add(_cheats);
        Content = dock;
        _matches = CheatDatabase.Match(system, romNames);
        _search.TextChanged += (_, _) => FillGames();
        _games.SelectionChanged += (_, _) => FillCheats();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(null); e.Handled = true; } };
        FillGames();
    }

    void FillGames()
    {
        _shown = CheatEditing.DbGames(_matches, _search.Text ?? "", _system);
        _games.ItemsSource = _shown.Select(g => g.Name).ToList();
        if (_shown.Count > 0) _games.SelectedIndex = 0; else FillCheats();
    }

    CheatDbGame? Game => _games.SelectedIndex >= 0 && _games.SelectedIndex < _shown.Count ? _shown[_games.SelectedIndex] : null;

    void FillCheats()
    {
        _list = Game is { } g ? CheatDatabase.Cheats(g) : [];
        _ticked.Clear();
        _cheats.Refresh();
        Status();
    }

    void Status()
    {
        _status.Text = CheatEditing.DbStatus(_matches, _search.Text ?? "", Game, _list.Count, _ticked.Count);
        _cheats.Refresh();
    }

    internal string StatusText => _status.Text ?? "";
    internal int GamesShown => _shown.Count;
    internal int CheatsShown => _list.Count;
}
