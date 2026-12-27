using System.Diagnostics;
using System.Runtime.InteropServices;
using NesCore.Help;
using NesEmu.Controls;

namespace NesEmu;

/// <summary>
/// Help > BeamRacer Help (F1): the user manual, the tool tutorials and the Lua manual, embedded in the app (NesCore.Help,
/// src/Help.props), offline. The contents on the left in each part's own order, search across every page (results with the
/// page, the section and a snippet), back and forward, and the page drawn by <see cref="HelpView"/>. Links between pages and
/// to headings open here; web addresses (and documentation pages the app does not carry) open in the browser when clicked.
/// F1 in another window opens its own page (<see cref="ContextHelp"/>).
/// </summary>
sealed partial class HelpForm : Form
{
    readonly HelpLibrary _lib = HelpContent.Library;
    readonly NoSideScrollTree _tree = new() { Dock = DockStyle.Fill, HideSelection = false, ShowLines = false, FullRowSelect = true, BorderStyle = BorderStyle.None,
        ShowNodeToolTips = true, DrawMode = TreeViewDrawMode.OwnerDrawText };
    readonly HelpView _view = new() { Dock = DockStyle.Fill };
    readonly TextBox _search = new() { PlaceholderText = "Search the help", Anchor = AnchorStyles.Left | AnchorStyles.Right };
    readonly Button _back = new() { Text = "\u2190 Back", AutoSize = true }, _forward = new() { Text = "Forward \u2192", AutoSize = true };
    readonly Button _home = new() { Text = "Contents", AutoSize = true }, _go = new() { Text = "Search", AutoSize = true };
    readonly Label _status = new() { Dock = DockStyle.Bottom, AutoSize = false, ForeColor = Theme.Dim, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolTip _tip = Tips.Track(new ToolTip());
    readonly System.Windows.Forms.Timer _typing = new() { Interval = 450 };
    readonly Dictionary<string, Image?> _images = new(StringComparer.Ordinal);
    readonly List<(string Target, int Scroll)> _history = [];
    int _at = -1;
    bool _syncing;

    public HelpForm(Icon? icon)
    {
        Text = "BeamRacer Help";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1180, 780);
        MinimumSize = new Size(640, 420);
        KeyPreview = true;
        if (icon != null) Icon = icon;

        var bar = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 5, RowCount = 1, Padding = new Padding(8, 8, 8, 6) };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _search.Margin = new Padding(16, 3, 4, 3);
        bar.Controls.Add(_back, 0, 0);
        bar.Controls.Add(_forward, 1, 0);
        bar.Controls.Add(_home, 2, 0);
        bar.Controls.Add(_search, 3, 0);
        bar.Controls.Add(_go, 4, 0);
        _tip.SetToolTip(_back, "Go back to the page before (Alt+Left).");
        _tip.SetToolTip(_forward, "Go forward again (Alt+Right).");
        _tip.SetToolTip(_home, "The manual's contents page (Alt+Home).");
        _tip.SetToolTip(_search, "Find sections that hold all of these words, in every page (Ctrl+F).");
        _tip.SetToolTip(_go, "Search the help for the words typed (Enter).");

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 5 };
        split.Panel1.Controls.Add(_tree);
        split.Panel2.Controls.Add(_view);
        Controls.Add(split);
        Controls.Add(bar);
        Controls.Add(_status);
        _status.Height = 24;
        _status.Padding = new Padding(8, 0, 8, 0);

        FillTree();
        _tree.AfterSelect += (_, e) => { if (!_syncing && e.Node?.Tag is string target) Open(target); };
        _back.Click += (_, _) => Go(-1);
        _forward.Click += (_, _) => Go(+1);
        _home.Click += (_, _) => Open(HelpLibrary.Home);
        _go.Click += (_, _) => RunSearch();
        _search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { RunSearch(); e.Handled = e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Escape && _search.TextLength > 0) { _search.Clear(); e.Handled = e.SuppressKeyPress = true; }
        };
        _search.TextChanged += (_, _) => { _typing.Stop(); if (_search.Text.Trim().Length >= 3) _typing.Start(); };
        _typing.Tick += (_, _) => { _typing.Stop(); RunSearch(focusResults: false); };
        _view.PictureFor = Picture;
        _view.MouseUp += (_, e) => { if (e.Button == MouseButtons.XButton1) Go(-1); else if (e.Button == MouseButtons.XButton2) Go(+1); }; // the mouse's back and forward buttons
        _view.LinkClicked += Follow;
        _view.LinkHovered += href => _status.Text = href == null ? "" : Describe(href);
        Theme.Apply(this);
        ActiveControl = _view; // the page takes the keys (scrolling, Tab through links); the search box shows its hint until chosen
        this.AutoScale96();
        split.SplitterDistance = LogicalToDeviceUnits(290);
        _tree.Font = Theme.Font(FontRole.Body, 9.5f);
        _tree.ItemHeight = LogicalToDeviceUnits(24);
        // no sideways scroll bar (NoSideScrollTree): a title too long for the pane ends in "…" and shows whole in its tooltip
        _tree.DrawNode += DrawNode;
        split.SplitterMoved += (_, _) => _tree.Invalidate();
        UpdateButtons();
    }

    /// <summary>The page and anchor shown ("manual/hotkeys.md#desktop-hotkeys"), or "search:words" for search results.</summary>
    public string CurrentTarget => _at >= 0 ? _history[_at].Target : "";

    /// <summary>The page shown (selftest).</summary>
    internal HelpView View => _view;

    void FillTree()
    {
        _tree.BeginUpdate();
        foreach (var part in _lib.Contents)
        {
            var node = new TreeNode(part.Title) { Tag = part.Target, ToolTipText = part.Title };
            foreach (var page in part.Children)
            {
                var pn = new TreeNode(page.Title) { Tag = page.Target, ToolTipText = page.Title };
                foreach (var section in page.Children) pn.Nodes.Add(new TreeNode(section.Title) { Tag = section.Target, ToolTipText = section.Title });
                node.Nodes.Add(pn);
            }
            _tree.Nodes.Add(node);
            node.Expand();
        }
        _tree.EndUpdate();
        if (_tree.Nodes.Count > 0) _tree.Nodes[0].EnsureVisible();
    }

    /// <summary>A contents title, cut with "…" at the pane's edge; the selected one in Ink on the selection colour.</summary>
    void DrawNode(object? sender, DrawTreeNodeEventArgs e)
    {
        if (e.Node is not { } node || e.Bounds.IsEmpty) return;
        bool selected = (e.State & TreeNodeStates.Selected) != 0;
        var r = Rectangle.FromLTRB(e.Bounds.Left, e.Bounds.Top, Math.Max(e.Bounds.Left + 1, _tree.ClientSize.Width - LogicalToDeviceUnits(2)), e.Bounds.Bottom);
        var back = selected ? (_tree.Focused ? Theme.Selection : Theme.SelectionIdle) : _tree.BackColor;
        using (var b = new SolidBrush(back)) e.Graphics.FillRectangle(b, r);
        TextRenderer.DrawText(e.Graphics, node.Text, node.NodeFont ?? _tree.Font, r, Theme.Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    /// <summary>Whether the contents can scroll sideways (selftest: never).</summary>
    internal bool TreeScrollsSideways => _tree.IsHandleCreated && (GetWindowLongPtrW(_tree.Handle, -16) & 0x00100000) != 0; // WS_HSCROLL

    /// <summary>Titles in the contents wider than the pane, shown with "…" (selftest).</summary>
    internal int TreeTitlesCut
    {
        get
        {
            int n = 0;
            void Walk(TreeNodeCollection nodes)
            {
                foreach (TreeNode t in nodes)
                {
                    if (t.IsVisible && t.Bounds.Left + TextRenderer.MeasureText(t.Text, _tree.Font).Width > _tree.ClientSize.Width) n++;
                    Walk(t.Nodes);
                }
            }
            Walk(_tree.Nodes);
            return n;
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetWindowLongPtrW(IntPtr hWnd, int index);

    /// <summary>
    /// Opens a page ("manual/controls.md#players"), or the contents page for "" or a target the help does not have. The page
    /// is added to the history (anything forward of the current page is dropped, as in a browser).
    /// </summary>
    public void Open(string target)
    {
        if (target.Length == 0) target = HelpLibrary.Home;
        if (!target.StartsWith("search:", StringComparison.Ordinal) && _lib.Topic(target).Kind != HelpTargetKind.Page)
        {
            // a page with no such heading opens at its top; an unknown page at the contents
            var t = _lib.Topic(target.Split('#')[0]);
            target = t.Kind == HelpTargetKind.Page ? t.Path : HelpLibrary.Home;
        }
        if (_at >= 0) _history[_at] = (_history[_at].Target, _view.ScrollY);
        if (_at >= 0 && _history[_at].Target == target) { Show(target, -1); return; }
        _history.RemoveRange(_at + 1, _history.Count - _at - 1);
        _history.Add((target, 0));
        _at = _history.Count - 1;
        Show(target, -1);
    }

    void Go(int step)
    {
        int to = _at + step;
        if (to < 0 || to >= _history.Count) return;
        _history[_at] = (_history[_at].Target, _view.ScrollY);
        _at = to;
        Show(_history[_at].Target, _history[_at].Scroll);
    }

    void Show(string target, int scroll)
    {
        if (target.StartsWith("search:", StringComparison.Ordinal))
        {
            string q = target["search:".Length..];
            _view.ShowPage(_lib, _lib.ResultsPage(q, _lib.Search(q)), "");
            Text = "BeamRacer Help - search";
        }
        else
        {
            int hash = target.IndexOf('#', StringComparison.Ordinal);
            string path = hash >= 0 ? target[..hash] : target, anchor = hash >= 0 ? target[(hash + 1)..] : "";
            if (_lib.Page(path) is not { } page) return;
            _view.ShowPage(_lib, page, anchor);
            Text = "BeamRacer Help - " + page.Title;
            SelectInTree(target, path);
        }
        if (scroll >= 0) _view.ScrollY = scroll;
        _status.Text = "";
        UpdateButtons();
    }

    void SelectInTree(string target, string path)
    {
        TreeNode? best = null;
        foreach (TreeNode part in _tree.Nodes)
        {
            if ((string?)part.Tag == target || (string?)part.Tag == path && best == null) best = part;
            foreach (TreeNode page in part.Nodes)
            {
                if ((string?)page.Tag == path) best ??= page;
                if ((string?)page.Tag == target) best = page;
                foreach (TreeNode s in page.Nodes)
                    if ((string?)s.Tag == target) best = s;
            }
        }
        if (best == null || _tree.SelectedNode == best) return;
        _syncing = true;
        try { _tree.SelectedNode = best; best.EnsureVisible(); }
        finally { _syncing = false; }
    }

    void UpdateButtons()
    {
        _back.Enabled = _at > 0;
        _forward.Enabled = _at >= 0 && _at < _history.Count - 1;
    }

    void RunSearch(bool focusResults = true)
    {
        _typing.Stop();
        string q = _search.Text.Trim();
        if (q.Length == 0) return;
        Open("search:" + q);
        if (focusResults) _view.Focus();
    }

    /// <summary>A link on the page shown: another page or heading opens here, a web address in the browser.</summary>
    void Follow(string href)
    {
        string from = _view.Page?.Path ?? HelpLibrary.Home;
        var t = _lib.Resolve(from, href);
        switch (t.Kind)
        {
            case HelpTargetKind.Page when _lib.Page(t.Path) != null:
                Open(t.PageAndAnchor);
                break;
            case HelpTargetKind.External:
                try { Process.Start(new ProcessStartInfo(t.Url) { UseShellExecute = true })?.Dispose(); _status.Text = "Opened in the browser: " + t.Url; }
                catch (System.ComponentModel.Win32Exception ex) { _status.Text = "Could not open the browser: " + ex.Message; }
                break;
            default:
                _status.Text = "The help has no page " + href + ".";
                break;
        }
    }

    /// <summary>The status line for a link under the pointer: where it goes.</summary>
    string Describe(string href)
    {
        var t = _lib.Resolve(_view.Page?.Path ?? HelpLibrary.Home, href);
        return t.Kind switch
        {
            HelpTargetKind.Page => _lib.Page(t.Path)?.Title is { } title ? title + (t.Anchor.Length > 0 ? " > " + Section(t) : "") : t.Path,
            HelpTargetKind.External => "Opens in the browser: " + t.Url,
            _ => "Not in the help: " + href,
        };
    }

    string Section(HelpTarget t) =>
        _lib.Page(t.Path)?.Headings.FirstOrDefault(h => h.Anchor == t.Anchor) is { } h ? HelpRun.Plain(h.Text) : t.Anchor;

    /// <summary>A picture of the help, decoded once and kept until the window closes.</summary>
    Image? Picture(string path)
    {
        if (_images.TryGetValue(path, out var img)) return img;
        img = null;
        if (_lib.Picture(path) is { } data)
        {
            try
            {
                using var ms = new MemoryStream(data, false);
                using var decoded = Image.FromStream(ms);
                img = new Bitmap(decoded); // a copy that does not need the stream
            }
            catch (ArgumentException) { img = null; } // not a picture GDI+ reads: the page shows its text instead
        }
        return _images[path] = img;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Alt | Keys.Left: Go(-1); return true;
            case Keys.Alt | Keys.Right: Go(+1); return true;
            case Keys.Alt | Keys.Home: Open(HelpLibrary.Home); return true;
            case Keys.Control | Keys.F or Keys.F3: _search.Focus(); _search.SelectAll(); return true;
            case Keys.Escape when !_search.Focused || _search.TextLength == 0: Close(); return true;
            case Keys.Back when !_search.Focused: Go(-1); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>Whether Windows lets the window take input (a modal dialog opened after it disables it).</summary>
    public bool Usable => IsHandleCreated && IsWindowEnabled(Handle);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowEnabled(IntPtr hWnd);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tip.Dispose();
            _typing.Dispose();
            foreach (var img in _images.Values) img?.Dispose();
            _images.Clear();
        }
        base.Dispose(disposing);
    }
}
