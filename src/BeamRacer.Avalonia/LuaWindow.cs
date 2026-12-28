using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using NesCore.Scripting;
using NesEmu;
using Brand = NesCore.Branding.Theme;
using L = NesEmu.LuaScriptModel;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Tools > Lua Script Window, as the Windows app's LuaForm: a script editor above the console, with New / Open / Save / Save as,
/// Save &amp; Run (F5), Stop (Shift+F5), Restart, the recent scripts, auto-reload when the file changes on disk, and the error's
/// line selected. The files, the watcher and the error line are LuaScriptModel's, shared with the Windows app. The editor is
/// AvaloniaEdit's, with line numbers and the Windows app's colours from the shared lexer (NesCore.Scripting.LuaSyntax).
/// </summary>
sealed class LuaWindow : Window
{
    readonly EmulatorHost _host;
    readonly Settings _settings;
    readonly IAppUi _ui;
    readonly L _model;
    readonly AutoCompleteBox _path = new() { FilterMode = AutoCompleteFilterMode.Contains, MinimumPrefixLength = 0, Margin = new Thickness(0, 0, 4, 0) };
    readonly TextEditor _editor = new()
    {
        ShowLineNumbers = true, FontFamily = DisasmView.Mono.FontFamily, WordWrap = false, Padding = new Thickness(4, 2),
        Background = new SolidColorBrush(Color.FromUInt32(LuaColours.Back)), Foreground = new SolidColorBrush(Color.FromUInt32(LuaColours.Fore)),
        LineNumbersForeground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)),
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
    };
    readonly LuaColorizer _colours = new();
    readonly TextBox _console = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = DisasmView.Mono.FontFamily, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
    readonly TextBlock _caret = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)) };
    readonly CheckBox _auto = new() { Content = "Auto-reload" }, _shot = new() { Content = "Overlay in screenshots" };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    int _version = -1;
    string? _shownError;
    string _saved = "";
    bool _closeAsked;

    public LuaWindow(EmulatorHost host, Settings settings, IAppUi ui)
    {
        _host = host;
        _settings = settings;
        _ui = ui;
        _model = new L(host, settings);
        Width = 780;
        Height = 640;
        MinWidth = 480;
        MinHeight = 320;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        static Button Btn(string text, string tip, Action a)
        {
            var b = new Button { Content = text, Margin = new Thickness(1) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => a();
            return b;
        }
        var bar = new WrapPanel { Margin = new Thickness(4, 2) };
        foreach (var c in new Control[]
        {
            Btn("New", L.NewTip, () => _ = NewFile()), Btn("Open…", L.OpenTip, () => _ = Browse()), Btn("Save", L.SaveTip, () => _ = Save()),
            Btn("Save as…", L.SaveAsTip, () => _ = SaveAs()), Btn("▶ Save & Run", L.RunTip, () => _ = SaveAndRun()),
            Btn("■ Stop", L.StopTip, Stop), Btn("Restart", L.RestartTip, () => _ = Restart()), Btn("Clear console", L.ClearTip, () => _host.Lua.ClearConsole()),
            _auto, _shot, _status,
        }) bar.Children.Add(c);
        ToolTip.SetTip(_auto, L.AutoTip);
        ToolTip.SetTip(_shot, L.OverlayTip);
        ToolTip.SetTip(_path, L.PathTip);
        ToolTip.SetTip(_editor, L.EditorTip);
        ToolTip.SetTip(_console, L.ConsoleTip);
        _auto.IsChecked = settings.LuaAutoReload;
        _auto.IsCheckedChanged += (_, _) => { _settings.LuaAutoReload = _auto.IsChecked == true; _settings.Save(); };
        _shot.IsChecked = settings.LuaScreenshotOverlay;
        _shot.IsCheckedChanged += (_, _) => { _settings.LuaScreenshotOverlay = _shot.IsChecked == true; _settings.Save(); };
        var browse = Btn("Browse…", L.OpenTip, () => _ = Browse());
        var top = new DockPanel { Margin = new Thickness(6, 2) };
        DockPanel.SetDock(browse, Dock.Right);
        top.Children.Add(browse);
        top.Children.Add(_path);
        _path.ItemsSource = _model.Recent.ToList();
        _path.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _ = OpenScript((_path.Text ?? "").Trim().Trim('"'), run: true); } };
        _path.DropDownClosed += (_, _) => { if (_path.SelectedItem is string s) _ = OpenScript(s, run: true); };

        var split = new Grid { RowDefinitions = new RowDefinitions("68*,Auto,32*") };
        var editorDock = new DockPanel();
        DockPanel.SetDock(_caret, Dock.Bottom);
        editorDock.Children.Add(_caret);
        editorDock.Children.Add(_editor);
        var splitter = new GridSplitter { Height = 5, ResizeDirection = GridResizeDirection.Rows, Background = new SolidColorBrush(Color.FromUInt32(Brand.Rim)) };
        Grid.SetRow(splitter, 1);
        Grid.SetRow(_console, 2);
        split.Children.Add(editorDock);
        split.Children.Add(splitter);
        split.Children.Add(_console);
        var dock = new DockPanel { Margin = new Thickness(2) };
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(top);
        dock.Children.Add(split);
        Content = dock;

        _editor.TextArea.TextView.LineTransformers.Add(_colours);
        _editor.TextChanged += (_, _) => { _colours.Invalidate(); UpdateTitle(); };
        _editor.TextArea.Caret.PositionChanged += (_, _) => ShowCaret();
        KeyDown += OnKey;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (e.DataTransfer.TryGetFiles() is [var first, ..] && first.TryGetLocalPath() is { } p) _ = OpenScript(p, run: true);
        });
        Closing += OnClosing;
        _timer.Tick += (_, _) => Tick();
        Opened += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();

        // the last script (if any) is shown in the editor, not started
        if (_model.Last is { } last)
        {
            _model.Adopt(last);
            try { SetCode(_model.Read(last)); _path.Text = last; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SetCode(_model.New()); }
        }
        else SetCode(_model.New());
        Tick();
    }

    bool Modified => (_editor.Text ?? "") != _saved;

    void SetCode(string code, bool keepView = false)
    {
        int caret = _editor.CaretOffset;
        _saved = code;
        _editor.Text = code;
        _editor.CaretOffset = keepView ? Math.Min(caret, code.Length) : 0;
        UpdateTitle();
        ShowCaret();
    }

    void UpdateTitle() => Title = _model.Title(Modified);

    void ShowCaret()
    {
        var c = _editor.TextArea.Caret;
        _caret.Text = $"Ln {c.Line}, Col {c.Column}";
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0, shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        if (e.Key == Key.F5 && shift) Stop();
        else if (e.Key == Key.F5) _ = SaveAndRun();
        else if (ctrl && shift && e.Key == Key.S) _ = SaveAs();
        else if (ctrl && e.Key == Key.S) _ = Save();
        else if (ctrl && e.Key == Key.O) _ = Browse();
        else if (ctrl && e.Key == Key.N) _ = NewFile();
        else return;
        e.Handled = true;
    }

    async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeAsked || !Modified || _settings.NoSave) return;
        e.Cancel = true;
        if (!await ConfirmDiscard().ConfigureAwait(true)) return;
        _closeAsked = true;
        Close();
    }

    /// <summary>Asks to save unsaved changes; false when the user cancels.</summary>
    async Task<bool> ConfirmDiscard()
    {
        if (!Modified || _settings.NoSave) return true;
        int r = await Dialogs.Choose(this, L.WindowName, $"Save changes to {_model.Name}?", "Save", "Don't save", "Cancel").ConfigureAwait(true);
        return r == 1 || r == 0 && await Save().ConfigureAwait(true);
    }

    /// <summary>Opens a script in the editor (asking to save unsaved changes first) and runs it when asked.</summary>
    internal async Task OpenScript(string path, bool run)
    {
        if (path.Length == 0) { await Browse().ConfigureAwait(true); return; }
        if (!File.Exists(path)) { _host.Lua.Print("File not found: " + path); return; }
        if (!_model.Holds(path, Modified))
        {
            if (!await ConfirmDiscard().ConfigureAwait(true)) { _path.Text = _model.File ?? ""; return; }
            try { SetCode(_model.Read(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _host.Lua.Print("Cannot read script: " + ex.Message); return; }
        }
        AddRecent(path);
        if (run) RunFile(path);
    }

    async Task NewFile()
    {
        if (!await ConfirmDiscard().ConfigureAwait(true)) return;
        SetCode(_model.New());
        _path.Text = "";
        _editor.Focus();
    }

    async Task Browse()
    {
        var path = await _ui.PickFile("Open Lua script", [L.FileType, ("All files", ["*.*"])], _model.File != null ? Path.GetDirectoryName(_model.File) : null).ConfigureAwait(true);
        if (path != null) await OpenScript(path, run: true).ConfigureAwait(true);
    }

    /// <summary>Saves the editor to its file (Save as for an untitled script); false when cancelled or failed.</summary>
    internal async Task<bool> Save() => _model.File == null ? await SaveAs().ConfigureAwait(true) : Write(_model.File);

    async Task<bool> SaveAs()
    {
        var path = await _ui.PickSaveFile("Save Lua script", L.FileType, _model.Name).ConfigureAwait(true);
        if (path == null || !Write(path)) return false;
        AddRecent(path);
        return true;
    }

    bool Write(string path)
    {
        try { _model.Write(path, _editor.Text ?? ""); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _ui.Warn(L.WindowName, "Cannot save: " + ex.Message); return false; }
        _saved = _editor.Text ?? "";
        UpdateTitle();
        return true;
    }

    void AddRecent(string path)
    {
        _model.AddRecent(path);
        _path.ItemsSource = _model.Recent.ToList();
        _path.Text = path;
    }

    /// <summary>F5: saves (when the script has a file) and starts it again; an untitled script runs from the editor.</summary>
    internal async Task SaveAndRun()
    {
        if (_model.File == null)
        {
            _shownError = null;
            _model.RunUntitled(_editor.Text ?? "");
            UpdateStatus();
            return;
        }
        if (Modified && !await Save().ConfigureAwait(true)) return;
        RunFile(_model.File);
    }

    void Stop()
    {
        _host.StopLuaScript();
        UpdateStatus();
    }

    async Task Restart()
    {
        if (_model.File == null) { await SaveAndRun().ConfigureAwait(true); return; }
        if (!Modified) ReloadKeepView(_model.File);
        RunFile(_model.File);
    }

    void ReloadKeepView(string path)
    {
        try
        {
            string text = _model.Read(path);
            if (text != (_editor.Text ?? "")) SetCode(text, keepView: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    void RunFile(string path)
    {
        _shownError = null;
        _model.RunFile(path);
        UpdateStatus();
    }

    /// <summary>The console, the state, the error line and the auto-reload watcher (the timer, and the selftest).</summary>
    internal void Tick()
    {
        var lua = _host.Lua;
        if (_version != lua.ConsoleVersion)
        {
            _version = lua.ConsoleVersion;
            _console.Text = _model.Console("\n");
            _console.CaretIndex = _console.Text.Length;
        }
        UpdateStatus();
        ShowError(lua.LastError);
        if (_model.ChangedOnDisk() && _model.ExternalChange(Modified, out bool reload))
        {
            if (reload) ReloadKeepView(_model.LoadedPath);
            RunFile(_model.LoadedPath);
        }
    }

    /// <summary>Selects the line of a new script error in the editor (when the error is in the edited file).</summary>
    void ShowError(string? err)
    {
        if (err == _shownError) return;
        _shownError = err;
        ErrorLine = _model.ErrorLine(err);
        if (ErrorLine <= 0) return;
        string t = _editor.Text ?? "";
        int start = 0;
        for (int l = 1; l < ErrorLine && start < t.Length; l++) { int n = t.IndexOf('\n', start); if (n < 0) break; start = n + 1; }
        int end = t.IndexOf('\n', start);
        _editor.Select(start, (end < 0 ? t.Length : end) - start);
        _editor.ScrollToLine(ErrorLine);
    }

    void UpdateStatus()
    {
        var (text, colour) = _model.Status();
        _status.Text = text;
        _status.Foreground = new SolidColorBrush(Color.FromUInt32(colour));
    }

    // the selftest's handles
    internal int ErrorLine { get; private set; }
    internal string Code { get => _editor.Text ?? ""; set => _editor.Text = value; }
    internal string ConsoleText => _console.Text ?? "";
    internal string StatusText => _status.Text ?? "";
    internal string? FilePath => _model.File;
    internal (int Start, int End) Selection => (_editor.SelectionStart, _editor.SelectionStart + _editor.SelectionLength);
    internal LuaColorizer Colours => _colours;
    internal TextDocument Document => _editor.Document;
    internal bool LineNumbers => _editor.ShowLineNumbers;
}

/// <summary>
/// A Lua canvas (gui.createcanvas / gui.canvas) in its own window, as the Windows app's LuaCanvasForm: the published picture copied
/// once per new version and drawn with sharp pixels (whole multiples), the pointer's position and buttons reported to the canvas.
/// Closing the window only hides it; the script's close() or stopping closes it.
/// </summary>
sealed class LuaCanvasWindow : Window
{
    readonly PixelCanvas _view;
    readonly uint[] _px;
    int _shown = -1;
    bool _scriptClose;

    public LuaCanvasWindow(LuaCanvas canvas)
    {
        Canvas = canvas;
        _px = new uint[canvas.Width * canvas.Height];
        int k = Math.Max(canvas.Width, canvas.Height) <= 400 ? 2 : 1;
        _view = new PixelCanvas(canvas.Width, canvas.Height, k) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_view, "The script's canvas; the pointer's position and buttons go to the script.");
        Title = canvas.Title;
        ShowInTaskbar = false;
        ShowActivated = false; // keep the keyboard on the game
        SizeToContent = SizeToContent.WidthAndHeight;
        MinWidth = 120;
        MinHeight = 80;
        Background = new SolidColorBrush(Color.FromUInt32(0xFF101012));
        Content = _view;
        _view.PixelHover += (x, y) => { Canvas.MouseX = x; Canvas.MouseY = y; };
        _view.PointerPressed += (_, e) => Buttons(e.GetCurrentPoint(_view).Properties);
        _view.PointerReleased += (_, e) => Buttons(e.GetCurrentPoint(_view).Properties);
        _view.PointerExited += (_, _) => { Canvas.MouseX = Canvas.MouseY = -1; Canvas.MouseButtons = 0; };
        Closing += (_, e) =>
        {
            if (_scriptClose) return;
            e.Cancel = true; // the user hid it; the script keeps drawing
            Hide();
        };
    }

    public LuaCanvas Canvas { get; }

    void Buttons(PointerPointProperties p) =>
        Canvas.MouseButtons = (p.IsLeftButtonPressed ? 1 : 0) | (p.IsRightButtonPressed ? 2 : 0) | (p.IsMiddleButtonPressed ? 4 : 0);

    /// <summary>The script closed the canvas or stopped.</summary>
    public void CloseFromScript() { _scriptClose = true; Close(); }

    /// <summary>Copies a newly published picture into the window (UI thread).</summary>
    public void Pump()
    {
        if (Title != Canvas.Title) Title = Canvas.Title;
        if (Canvas.Version == _shown || !IsVisible) return;
        _shown = Canvas.CopyTo(_px);
        var dst = _view.Pixels;
        for (int i = 0; i < _px.Length && i < dst.Length; i++) dst[i] = _px[i] | 0xFF000000;
        _view.Flush();
    }

    internal int Shown => _shown;
}

/// <summary>The Lua editor's colours, the same as the Windows app's LuaEditor (0xAARRGGBB).</summary>
static class LuaColours
{
    public const uint Back = 0xFF1E1E22, Fore = 0xFFDCDCDC;
    /// <summary>By token kind: keyword, string, comment, number, API name.</summary>
    public static readonly uint[] Kinds = [0xFF569CD6, 0xFFD69D85, 0xFF6A9955, 0xFFB5CEA8, 0xFF4EC9B0];
}

/// <summary>Colours the Lua editor's lines from the shared lexer (NesCore.Scripting.LuaSyntax, which NesTest luatest checks): the
/// whole text is lexed once per change (long comments and strings opened above are known), then each line takes its tokens.</summary>
sealed class LuaColorizer : DocumentColorizingTransformer
{
    static readonly IBrush[] Brushes = [.. LuaColours.Kinds.Select(c => (IBrush)new SolidColorBrush(Color.FromUInt32(c)))];
    readonly List<LuaToken> _tokens = [];
    bool _stale = true;

    /// <summary>The text changed: lex again before the next line is drawn.</summary>
    public void Invalidate() => _stale = true;

    /// <summary>The tokens of the whole text (the selftest reads them).</summary>
    internal IReadOnlyList<LuaToken> Tokens(TextDocument doc)
    {
        if (_stale)
        {
            _tokens.Clear();
            string text = doc.Text;
            LuaSyntax.Tokenize(text, 0, text.Length, _tokens);
            _stale = false;
        }
        return _tokens;
    }

    protected override void ColorizeLine(DocumentLine line)
    {
        var tokens = Tokens(CurrentContext.Document);
        int start = line.Offset, end = line.EndOffset;
        // the first token that ends after the line starts (tokens are in order)
        int lo = 0, hi = tokens.Count;
        while (lo < hi) { int mid = (lo + hi) / 2; if (tokens[mid].Start + tokens[mid].Length <= start) lo = mid + 1; else hi = mid; }
        for (int i = lo; i < tokens.Count && tokens[i].Start < end; i++)
        {
            var t = tokens[i];
            int a = Math.Max(t.Start, start), b = Math.Min(t.Start + t.Length, end);
            if (b <= a) continue;
            var brush = Brushes[(int)t.Kind];
            ChangeLinePart(a, b, e => e.TextRunProperties.SetForegroundBrush(brush));
        }
    }
}
