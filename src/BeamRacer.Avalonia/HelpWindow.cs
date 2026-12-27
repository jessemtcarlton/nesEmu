using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using NesCore.Help;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The in-app help (Help &gt; BeamRacer help, F1 with this window's page: ContextHelp): the contents tree (the user manual, the
/// tool tutorials and the Lua manual, each in its index's order), search, Back and Forward (Alt+Left / Alt+Right, the mouse's
/// side buttons), and the page drawn from the shared reader's blocks (NesCore.Help): headings, paragraphs with bold, italics,
/// code and links, code blocks, nested lists, tables and pictures, in the Night Drive colours. Tab and Shift+Tab walk the
/// page's links and Enter follows one. The pages are the ones the Windows app embeds (src/Help.props, through
/// BeamRacer.Host).
/// </summary>
sealed class HelpWindow : Window
{
    static IBrush B(uint argb) => new SolidColorBrush(Color.FromUInt32(argb));
    static readonly IBrush Ink = B(NesCore.Branding.Theme.Ink), Dim = B(NesCore.Branding.Theme.Dim), Hot = B(NesCore.Branding.Theme.Hot),
        Link = B(NesCore.Branding.Theme.Cyan), Raised = B(NesCore.Branding.Theme.Raised), Night = B(NesCore.Branding.Theme.Night),
        Rim = B(NesCore.Branding.Theme.Rim), Void = B(NesCore.Branding.Theme.Void), Selected = B(NesCore.Branding.Theme.Selection);
    static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");

    readonly HelpLibrary _lib = HelpContent.Library;
    readonly TreeView _tree = new() { MinWidth = 220 };
    readonly StackPanel _page = new() { Margin = new Thickness(20, 12, 20, 32), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
    readonly ScrollViewer _scroll = new();
    readonly TextBox _search = new() { Watermark = "Search the help", MinWidth = 240 };
    readonly Button _back = new() { Content = "\u2190 Back" }, _forward = new() { Content = "Forward \u2192" };
    readonly List<string> _history = [];
    readonly List<PageLink> _links = [];
    int _at = -1, _focusLink = -1;
    bool _movingFocus;

    /// <summary>A link on the page: the run that draws it, the text block it is in, where its text starts there, its target.</summary>
    sealed record PageLink(TextBlock Owner, Run Run, int Start, int Length, string Href);
    readonly Dictionary<string, Control> _anchors = new(StringComparer.Ordinal);
    readonly List<Bitmap> _bitmaps = [];
    HelpPage? _shown;
    bool _treeSync;

    /// <summary>The target on show ("manual/controls.md#players", "search:q"); for the selftest.</summary>
    public string Current => _at >= 0 ? _history[_at] : "";

    /// <summary>Whether the contents tree is wider than its pane (a sideways scroll bar), after layout (selftest).</summary>
    public bool TreeScrollsSideways => _tree.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } sv
        && (sv.HorizontalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled || sv.Extent.Width > sv.Viewport.Width + 0.5);

    /// <summary>How many links the page has (selftest).</summary>
    public int LinkCount => _links.Count;

    /// <summary>A link's target as written on the page (selftest).</summary>
    public string LinkHref(int i) => _links[i].Href;

    /// <summary>The link the keyboard is on, or -1 (selftest).</summary>
    public int FocusedLink => _focusLink >= 0 && _links[_focusLink].Owner.IsFocused ? _focusLink : -1;

    /// <summary>The search box (selftest).</summary>
    public TextBox SearchBox => _search;

    /// <summary>Whether the page shown has a heading with this anchor (selftest).</summary>
    public bool HasAnchor(string anchor) => _anchors.ContainsKey(anchor);

    /// <summary>Whether Back and Forward can be used now (selftest).</summary>
    public (bool Back, bool Forward) CanGo => (_back.IsEnabled, _forward.IsEnabled);

    public HelpWindow(string target)
    {
        Title = "BeamRacer help";
        Width = 1100;
        Height = 760;
        Background = Void;
        _scroll.Content = _page;
        foreach (var part in _lib.Contents) _tree.Items.Add(Node(part));
        // no sideways scroll bar: a title too long for the pane ends in "…" and shows whole in its tooltip
        ScrollViewer.SetHorizontalScrollBarVisibility(_tree, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        _tree.SelectionChanged += (_, _) =>
        {
            if (!_treeSync && _tree.SelectedItem is TreeViewItem { Tag: string t }) Navigate(t);
        };
        var contents = new Button { Content = "Contents" };
        contents.Click += (_, _) => Navigate(HelpLibrary.Home);
        _back.Click += (_, _) => Go(-1);
        _forward.Click += (_, _) => Go(+1);
        ToolTip.SetTip(_back, "Go back to the page before (Alt+Left).");
        ToolTip.SetTip(_forward, "Go forward again (Alt+Right).");
        ToolTip.SetTip(contents, "The manual's contents page (Alt+Home).");
        ToolTip.SetTip(_search, "Find sections that hold all of these words, in every page (Ctrl+F).");
        var go = new Button { Content = "Search" };
        go.Click += (_, _) => RunSearch();
        ToolTip.SetTip(go, "Search the help for the words typed (Enter).");
        _search.KeyDown += (_, e) => { if (e.Key == Key.Enter) { RunSearch(); e.Handled = true; } };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(8) };
        bar.Children.Add(_back);
        bar.Children.Add(_forward);
        bar.Children.Add(contents);
        bar.Children.Add(_search);
        bar.Children.Add(go);
        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("260,1,*") };
        var line = new Border { Background = Rim };
        Grid.SetColumn(_tree, 0);
        Grid.SetColumn(line, 1);
        Grid.SetColumn(_scroll, 2);
        split.Children.Add(_tree);
        split.Children.Add(line);
        split.Children.Add(_scroll);
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(split);
        Content = dock;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        // before the focused control sees them (the contents tree takes the arrows): the history keys, Ctrl+F, and Enter or
        // Space on a focused link
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt) { Go(-1); e.Handled = true; }
            else if (e.Key == Key.Right && e.KeyModifiers == KeyModifiers.Alt) { Go(+1); e.Handled = true; }
            else if (e.Key == Key.Home && e.KeyModifiers == KeyModifiers.Alt) { Navigate(HelpLibrary.Home); e.Handled = true; }
            else if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control) { _search.Focus(); _search.SelectAll(); e.Handled = true; }
            else if (FocusedLink is int on and >= 0)
            {
                if (e.Key is Key.Enter or Key.Space && e.KeyModifiers == KeyModifiers.None) { Follow(_links[on].Href); e.Handled = true; }
                else if (e.Key == Key.Tab && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
                {
                    // Tab walks the links; past the last (or before the first) it leaves the page as usual
                    int next = on + (e.KeyModifiers == KeyModifiers.Shift ? -1 : 1);
                    if (next >= 0 && next < _links.Count) { FocusLink(next); e.Handled = true; }
                    else MarkLink(-1);
                }
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // the mouse's back and forward buttons, as in a browser
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.XButton1) { Go(-1); e.Handled = true; }
            else if (e.InitialPressMouseButton == MouseButton.XButton2) { Go(+1); e.Handled = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Closed += (_, _) => { foreach (var b in _bitmaps) b.Dispose(); _bitmaps.Clear(); };
        Navigate(target.Length > 0 ? target : HelpLibrary.Home);
    }

    static TreeViewItem Node(HelpContentsNode n)
    {
        var title = new TextBlock { Text = n.Title, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(title, n.Title);
        var item = new TreeViewItem { Header = title, Tag = n.Target, IsExpanded = n.Page.EndsWith("index.md", StringComparison.Ordinal) && n.Anchor.Length == 0 };
        foreach (var c in n.Children) item.Items.Add(Node(c));
        return item;
    }

    /// <summary>Opens a target and adds it to the history (anything forward of the page shown is dropped, as in a browser).</summary>
    public void Navigate(string target)
    {
        if (_at < 0 || _history[_at] != target)
        {
            _history.RemoveRange(_at + 1, _history.Count - _at - 1);
            _history.Add(target);
            _at = _history.Count - 1;
        }
        Show(target);
    }

    /// <summary>Back (-1) or forward (+1) through the history.</summary>
    public void Go(int step)
    {
        int to = _at + step;
        if (to < 0 || to >= _history.Count) return;
        _at = to;
        Show(_history[_at]);
    }

    void RunSearch()
    {
        string q = _search.Text?.Trim() ?? "";
        if (q.Length > 0) Navigate("search:" + q);
    }

    void Show(string target)
    {
        _page.Children.Clear();
        _anchors.Clear();
        _links.Clear();
        _focusLink = -1;
        _back.IsEnabled = _at > 0;
        _forward.IsEnabled = _at < _history.Count - 1;
        string anchor = "";
        if (target.StartsWith("search:", StringComparison.Ordinal))
        {
            string q = target["search:".Length..];
            _shown = _lib.ResultsPage(q, _lib.Search(q));
        }
        else
        {
            var t = _lib.Topic(target);
            if (t.Kind != HelpTargetKind.Page) t = _lib.Topic(target.Split('#')[0]);
            _shown = t.Kind == HelpTargetKind.Page ? _lib.Page(t.Path) : null;
            _shown ??= _lib.Page(HelpLibrary.Home);
            anchor = t.Kind == HelpTargetKind.Page ? t.Anchor : "";
        }
        if (_shown == null) return;
        Title = "BeamRacer help - " + _shown.Title;
        foreach (var b in _shown.Blocks) if (Block(b, 0) is { } c) _page.Children.Add(c);
        SyncTree(_shown.Path);
        _scroll.Offset = default;
        if (anchor.Length > 0 && _anchors.TryGetValue(anchor, out var at))
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (at.TranslatePoint(default, _page) is { } p) _scroll.Offset = new Vector(0, Math.Max(0, p.Y - 8));
            }, Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <summary>Selects the page's node in the contents, without opening it again.</summary>
    void SyncTree(string path)
    {
        static TreeViewItem? Find(IEnumerable<object?> items, string path)
        {
            foreach (var o in items)
                if (o is TreeViewItem i)
                {
                    if (i.Tag is string t && t == path) return i;
                    if (Find(i.Items, path) is { } f) return f;
                }
            return null;
        }
        _treeSync = true;
        try { if (Find(_tree.Items, path) is { } item) _tree.SelectedItem = item; }
        finally { _treeSync = false; }
    }

    Control? Block(HelpBlock b, int depth)
    {
        var gap = new Thickness(0, 0, 0, depth > 0 ? 3 : 8);
        switch (b)
        {
            case HelpBlock.Heading h:
            {
                var t = Text(h.Text, h.Level switch { 1 => 26, 2 => 20, 3 => 16, _ => 14 });
                t.FontWeight = FontWeight.Bold;
                t.Margin = new Thickness(0, h.Level <= 2 ? 16 : 10, 0, 4);
                Control c = t;
                if (h.Level <= 2) c = new Border { Child = t, BorderBrush = Rim, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 6) };
                if (h.Anchor.Length > 0) _anchors.TryAdd(h.Anchor, c);
                return c;
            }
            case HelpBlock.Paragraph p:
            {
                var t = Text(p.Text, 14);
                t.Margin = gap;
                return t;
            }
            case HelpBlock.CodeBlock code:
                return new Border
                {
                    Background = Night, BorderBrush = Rim, BorderThickness = new Thickness(1), Padding = new Thickness(10, 8), Margin = gap,
                    Child = new ScrollViewer
                    {
                        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                        Content = new SelectableTextBlock { Text = code.Text, FontFamily = Mono, FontSize = 13, Foreground = Ink },
                    },
                };
            case HelpBlock.ItemList l:
            {
                var list = new StackPanel { Margin = gap };
                for (int k = 0; k < l.Items.Count; k++)
                {
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("26,*") };
                    var mark = new TextBlock
                    {
                        Text = l.Ordered ? (l.Start + k).ToString(System.Globalization.CultureInfo.InvariantCulture) + "." : (depth % 3) switch { 0 => "\u2022", 1 => "\u25E6", _ => "\u25AA" },
                        Foreground = l.Ordered ? Dim : Link, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0),
                    };
                    var body = new StackPanel();
                    foreach (var inner in l.Items[k]) if (Block(inner, depth + 1) is { } c) body.Children.Add(c);
                    Grid.SetColumn(body, 1);
                    row.Children.Add(mark);
                    row.Children.Add(body);
                    list.Children.Add(row);
                }
                return list;
            }
            case HelpBlock.Table t:
            {
                int cols = t.Header.Count;
                var grid = new Grid { Background = Rim };
                for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
                void Row(IReadOnlyList<IReadOnlyList<HelpRun>> cells, int r, bool head)
                {
                    grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    for (int c = 0; c < cols; c++)
                    {
                        var text = Text(c < cells.Count ? cells[c] : [], 13);
                        if (head) text.FontWeight = FontWeight.SemiBold;
                        text.MaxWidth = 360;
                        var cell = new Border { Background = head ? Raised : Night, Padding = new Thickness(7, 5), Margin = new Thickness(c == 0 ? 1 : 0, r == 0 ? 1 : 0, 1, 1), Child = text };
                        Grid.SetRow(cell, r);
                        Grid.SetColumn(cell, c);
                        grid.Children.Add(cell);
                    }
                }
                Row(t.Header, 0, true);
                for (int r = 0; r < t.Rows.Count; r++) Row(t.Rows[r], r + 1, false);
                return new ScrollViewer
                {
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                    Content = grid, Margin = new Thickness(0, 0, 0, 10), HorizontalAlignment = HorizontalAlignment.Left,
                };
            }
            case HelpBlock.Picture pic:
            {
                var box = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                var data = _shown == null ? null : _lib.Picture(_lib.Resolve(_shown.Path, pic.Source).Path);
                if (data != null)
                {
                    try
                    {
                        using var ms = new MemoryStream(data);
                        var bmp = new Bitmap(ms);
                        _bitmaps.Add(bmp);
                        box.Children.Add(new Image { Source = bmp, MaxWidth = bmp.PixelSize.Width, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left });
                    }
                    catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException) { data = null; }
                }
                box.Children.Add(new TextBlock { Text = data == null ? "[picture: " + pic.Alt + "]" : pic.Alt, Foreground = Dim, FontStyle = FontStyle.Italic, FontSize = 12, TextWrapping = TextWrapping.Wrap });
                return box;
            }
            case HelpBlock.Rule:
                return new Border { Height = 1, Background = Rim, Margin = new Thickness(0, 8, 0, 12) };
        }
        return null;
    }

    /// <summary>
    /// Inline text: bold in the theme's Hot, italics, code in a monospace face on the raised colour, links cyan and underlined
    /// runs of the same text (they sit on its baseline and wrap with it). A click on a link opens the page here, or a web address
    /// in the browser; a text block with links takes the keyboard focus, and Tab walks its links (<see cref="FocusLink"/>).
    /// </summary>
    TextBlock Text(IReadOnlyList<HelpRun> runs, double size)
    {
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = Ink, LineHeight = size * 1.45 };
        int pos = 0, first = _links.Count;
        foreach (var r in runs)
        {
            var run = new Run(r.Text);
            if (r.Code) { run.FontFamily = Mono; run.FontSize = size * 0.92; if (r.Link == null) run.Background = Raised; }
            if (r.Bold) { run.FontWeight = FontWeight.Bold; if (!r.Code && r.Link == null) run.Foreground = Hot; }
            if (r.Italic) run.FontStyle = FontStyle.Italic;
            if (r.Link is { } href)
            {
                run.Foreground = Link;
                run.TextDecorations = TextDecorations.Underline;
                _links.Add(new PageLink(t, run, pos, r.Text.Length, href));
            }
            t.Inlines!.Add(run);
            pos += r.Text.Length;
        }
        if (_links.Count == first) return t;
        int last = _links.Count - 1;
        t.Focusable = true;
        t.FocusAdorner = null; // the focused link is marked instead (MarkLink), not the whole paragraph
        t.PointerMoved += (_, e) =>
        {
            int at = LinkAt(t, e.GetPosition(t), first, last);
            t.Cursor = at >= 0 ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            ToolTip.SetTip(t, at >= 0 ? _links[at].Href : null);
        };
        t.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left && LinkAt(t, e.GetPosition(t), first, last) is int at and >= 0) Follow(_links[at].Href);
        };
        // reached with Tab: its first link (its last with Shift+Tab); a click on its plain text leaves the mark off
        t.GotFocus += (_, e) =>
        {
            if (_movingFocus || (_focusLink >= first && _focusLink <= last)) return;
            if (e.NavigationMethod == NavigationMethod.Tab) MarkLink(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? last : first);
        };
        t.LostFocus += (_, _) => { if (!_movingFocus && _focusLink >= first && _focusLink <= last) MarkLink(-1); };
        return t;
    }

    /// <summary>The link under a point of a text block (one of its links, <paramref name="first"/> to <paramref name="last"/>), or -1.</summary>
    int LinkAt(TextBlock t, Point p, int first, int last)
    {
        var hit = t.TextLayout.HitTestPoint(p);
        if (!hit.IsInside) return -1;
        for (int i = first; i <= last; i++)
            if (hit.TextPosition >= _links[i].Start && hit.TextPosition < _links[i].Start + _links[i].Length) return i;
        return -1;
    }

    /// <summary>Puts the keyboard on a link: its text block takes the focus, the link is drawn Ink on the selection colour.</summary>
    public void FocusLink(int i)
    {
        if (i < 0 || i >= _links.Count) return;
        _movingFocus = true;
        try { _links[i].Owner.Focus(NavigationMethod.Tab); }
        finally { _movingFocus = false; }
        MarkLink(i);
        _links[i].Owner.BringIntoView();
    }

    /// <summary>Draws the focused link (and only it) marked; -1 = none.</summary>
    void MarkLink(int i)
    {
        if (_focusLink >= 0 && _focusLink < _links.Count) { _links[_focusLink].Run.Background = null; _links[_focusLink].Run.Foreground = Link; }
        _focusLink = i;
        if (i >= 0) { _links[i].Run.Background = Selected; _links[i].Run.Foreground = Ink; }
    }

    void Follow(string href)
    {
        var t = _lib.Resolve(_shown?.Path ?? HelpLibrary.Home, href);
        if (t.Kind == HelpTargetKind.Page && _lib.Page(t.Path) != null) Navigate(t.PageAndAnchor);
        else if (t.Kind == HelpTargetKind.External && Uri.TryCreate(t.Url, UriKind.Absolute, out var uri)) _ = Launcher.LaunchUriAsync(uri);
    }
}
