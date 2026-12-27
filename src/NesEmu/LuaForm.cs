using NesCore.Scripting;
using NesEmu.Controls;

namespace NesEmu;

/// <summary>
/// Tools > Lua Script Window: a script editor (line numbers, syntax highlighting, error line marking) above the console, with
/// New / Open / Save / Save As, Save &amp; Run (F5), Stop, Restart, a recent-files list and auto-reload when the file changes on disk.
/// Saving from the editor restarts the script once (the auto-reload watcher is told about our own write).
/// </summary>
public sealed class LuaForm : Form
{
    const string UntitledName = "untitled.lua";
    const string NewScript = "-- New script: runs once per frame. F5 = save & run.\n\nwhile true do\n  gui.text(8, 8, \"frame \" .. emu.framecount())\n  emu.frameadvance()\nend\n";

    readonly EmulatorHost _host;
    readonly Settings _settings;
    readonly ComboBox _path = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
    readonly LuaEditor _editor = new() { Dock = DockStyle.Fill };
    readonly TextBox _console = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f),
        BackColor = Theme.Void, ForeColor = Theme.Ink, WordWrap = true,
    };
    readonly SplitContainer _split = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 5 };
    readonly ToolStripLabel _status = new() { Alignment = ToolStripItemAlignment.Right };
    readonly ToolStripLabel _caret = new() { Alignment = ToolStripItemAlignment.Right, ForeColor = Theme.Dim };
    readonly ToolStripButton _auto = new("Auto-reload") { CheckOnClick = true, ToolTipText = "Restart the script when its file changes on disk (an external editor saved it)" };
    readonly ToolStripButton _shot = new("Overlay in screenshots") { CheckOnClick = true, ToolTipText = "Burn the script's drawing into screenshots" };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 150 };
    int _version = -1;
    DateTime _stamp, _pendingStamp;
    /// <summary>The file in the editor (null = untitled) and the file the running script was loaded from.</summary>
    string? _file;
    string _loadedPath = "";
    bool _crlf = true;
    string? _shownError;

    public LuaForm(EmulatorHost host, Settings settings)
    {
        _host = host; _settings = settings;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(780, 640);
        MinimumSize = new Size(480, 320);
        ShowInTaskbar = false;
        KeyPreview = true;

        var tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4, 2, 4, 2), Stretch = true };
        ToolStripButton Btn(string text, string tip, Action a) { var b = new ToolStripButton(text) { ToolTipText = tip }; b.Click += (_, _) => a(); return b; }
        tools.Items.AddRange(new ToolStripItem[]
        {
            Btn("New", "New script (Ctrl+N)", NewFile),
            Btn("Open…", "Open a script and run it (Ctrl+O)", Browse),
            Btn("Save", "Save (Ctrl+S)", () => Save()),
            Btn("Save as…", "Save under a new name (Ctrl+Shift+S)", () => SaveAs()),
            new ToolStripSeparator(),
            Btn("▶ Save && Run", "Save the script and (re)start it (F5); an untitled script runs without saving", SaveAndRun),
            Btn("■ Stop", "Stop the script (Shift+F5)", () => { _host.StopLuaScript(); UpdateStatus(); }),
            Btn("Restart", "Reload the file from disk and restart it", Restart),
            new ToolStripSeparator(),
            Btn("Clear console", "Clear the console", () => _host.Lua.ClearConsole()),
            _auto, _shot, _status, _caret,
        });

        var browse = new Button { Text = "Browse…", AutoSize = true, Dock = DockStyle.Right };
        browse.Click += (_, _) => Browse();
        var tips = Tips.Of(this);
        tips.SetToolTip(browse, "Open a script and run it (Ctrl+O).");
        tips.SetToolTip(_path, "The script file: type a path or pick a recent one, then Enter runs it.");
        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(6, 4, 6, 4) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(_path, 0, 0);
        top.Controls.Add(browse, 1, 0);

        _auto.Checked = settings.LuaAutoReload;
        _auto.CheckedChanged += (_, _) => { _settings.LuaAutoReload = _auto.Checked; _settings.Save(); };
        _shot.Checked = settings.LuaScreenshotOverlay;
        _shot.CheckedChanged += (_, _) => { _settings.LuaScreenshotOverlay = _shot.Checked; _settings.Save(); };

        _split.Panel1.Controls.Add(_editor);
        _split.Panel2.Controls.Add(_console);
        _split.Panel2.Padding = new Padding(0, 2, 0, 0);
        Controls.Add(_split);
        Controls.Add(top);
        Controls.Add(tools);

        _editor.TextEdited += (_, _) => UpdateTitle();
        _editor.CaretMoved += (_, _) => _caret.Text = $"Ln {_editor.CaretLine}, Col {_editor.CaretColumn}";

        foreach (var p in settings.LuaRecent) _path.Items.Add(p);
        _path.SelectionChangeCommitted += (_, _) => { if (_path.SelectedItem is string s) BeginInvoke(() => OpenScript(s, run: true)); };
        _path.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenScript(_path.Text.Trim().Trim('"'), run: true); } };

        AllowDrop = true;
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) OpenScript(f[0], run: true); };

        FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing && !ConfirmDiscard()) e.Cancel = true; };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        FormClosed += (_, _) => _timer.Stop();
        Theme.Apply(this);
        this.AutoScale96();
        Load += (_, _) => { _split.SplitterDistance = Math.Max(80, (int)(_split.Height * 0.68)); };

        // the last script (if any) is shown in the editor, not started
        string? last = settings.LuaRecent.FirstOrDefault(File.Exists);
        if (_host.Lua.Running && last != null && string.Equals(_host.Lua.ScriptName, Path.GetFileName(last), StringComparison.OrdinalIgnoreCase)) { _loadedPath = last; TryStamp(last); }
        if (last != null) LoadIntoEditor(last); else { _editor.SetCode(NewScript); _file = null; }
        UpdateTitle();
        Tick();
    }

    /// <summary>The editor (selftest).</summary>
    public LuaEditor Editor => _editor;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.F5: SaveAndRun(); return true;
            case Keys.Shift | Keys.F5: _host.StopLuaScript(); UpdateStatus(); return true;
            case Keys.Control | Keys.S: Save(); return true;
            case Keys.Control | Keys.Shift | Keys.S: SaveAs(); return true;
            case Keys.Control | Keys.O: Browse(); return true;
            case Keys.Control | Keys.N: NewFile(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ------------------------------------------------------------------ files

    void UpdateTitle()
    {
        string name = _file != null ? Path.GetFileName(_file) : UntitledName;
        Text = "Lua Script - " + name + (_editor.Modified ? " *" : "");
    }

    /// <summary>Asks to save unsaved changes. False = the user cancelled.</summary>
    bool ConfirmDiscard()
    {
        if (!_editor.Modified) return true;
        var r = MessageBox.Show(this, $"Save changes to {(_file != null ? Path.GetFileName(_file) : UntitledName)}?", "Lua Script",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (r == DialogResult.Cancel) return false;
        if (r == DialogResult.Yes) return Save();
        return true;
    }

    void LoadIntoEditor(string path)
    {
        string text = File.ReadAllText(path);
        _crlf = text.Contains("\r\n") || !text.Contains('\n');
        _editor.SetCode(text);
        _file = path;
        _path.Text = path;
        UpdateTitle();
    }

    /// <summary>Opens a script in the editor (asking to save unsaved changes first) and optionally runs it.</summary>
    public void OpenScript(string path, bool run)
    {
        if (path.Length == 0) { Browse(); return; }
        if (!File.Exists(path)) { _host.Lua.Print("File not found: " + path); return; }
        if (!(_file != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(_file), StringComparison.OrdinalIgnoreCase) && !_editor.Modified))
        {
            if (!ConfirmDiscard()) { _path.Text = _file ?? ""; return; }
            try { LoadIntoEditor(path); }
            catch (Exception ex) { _host.Lua.Print("Cannot read script: " + ex.Message); return; }
        }
        AddRecent(path);
        if (run) RunFile(path);
    }

    void NewFile()
    {
        if (!ConfirmDiscard()) return;
        _editor.SetCode(NewScript);
        _file = null;
        _crlf = true;
        _path.Text = "";
        UpdateTitle();
        _editor.Box.Focus();
    }

    void Browse()
    {
        using var dlg = new OpenFileDialog { Filter = "Lua scripts (*.lua)|*.lua|All files|*.*", Title = "Open Lua script" };
        try { if (_file != null && File.Exists(_file)) dlg.InitialDirectory = Path.GetDirectoryName(_file); } catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        OpenScript(dlg.FileName, run: true);
    }

    /// <summary>Saves the editor to its file (Save As for an untitled script). False when cancelled or failed.</summary>
    public bool Save()
    {
        if (_file == null) return SaveAs();
        return WriteFile(_file);
    }

    bool SaveAs()
    {
        using var dlg = new SaveFileDialog { Filter = "Lua scripts (*.lua)|*.lua|All files|*.*", Title = "Save Lua script", DefaultExt = "lua", FileName = _file != null ? Path.GetFileName(_file) : UntitledName };
        try { if (_file != null) dlg.InitialDirectory = Path.GetDirectoryName(_file); } catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        if (!WriteFile(dlg.FileName)) return false;
        _file = dlg.FileName;
        _path.Text = _file;
        AddRecent(_file);
        UpdateTitle();
        return true;
    }

    bool WriteFile(string path)
    {
        try
        {
            string text = _editor.Code;
            if (_crlf) text = text.Replace("\n", "\r\n");
            File.WriteAllText(path, text);
            // our own write: the auto-reload watcher must not restart the script a second time
            if (string.Equals(path, _loadedPath, StringComparison.OrdinalIgnoreCase)) TryStamp(path);
            _editor.Modified = false;
            UpdateTitle();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Cannot save: " + ex.Message, "Lua Script", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    void TryStamp(string path)
    {
        try { _stamp = _pendingStamp = File.GetLastWriteTimeUtc(path); } catch { }
    }

    void AddRecent(string path)
    {
        _settings.LuaRecent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        _settings.LuaRecent.Insert(0, path);
        if (_settings.LuaRecent.Count > 10) _settings.LuaRecent.RemoveRange(10, _settings.LuaRecent.Count - 10);
        _settings.Save();
        _path.Items.Clear();
        foreach (var p in _settings.LuaRecent) _path.Items.Add(p);
        _path.Text = path;
    }

    // ------------------------------------------------------------------ running

    /// <summary>F5: save (if the script has a file) and (re)start it; an untitled script runs from the editor.</summary>
    public void SaveAndRun()
    {
        if (_file == null)
        {
            _editor.ClearError();
            _shownError = null;
            _host.Lua.ClearConsole();
            _host.Lua.Print("--- " + UntitledName + " (not saved) ---");
            _loadedPath = "";
            _host.RunLuaCode(_editor.Code, UntitledName, null);
            UpdateStatus();
            return;
        }
        if (_editor.Modified && !Save()) return;
        RunFile(_file);
    }

    void Restart()
    {
        if (_file == null) { SaveAndRun(); return; }
        if (!_editor.Modified) { try { LoadIntoEditorKeepView(_file); } catch { } }
        RunFile(_file);
    }

    void LoadIntoEditorKeepView(string path)
    {
        string text = File.ReadAllText(path);
        if (text.Replace("\r\n", "\n") == _editor.Code) return;
        _crlf = text.Contains("\r\n") || !text.Contains('\n');
        _editor.SetCode(text, keepView: true);
        UpdateTitle();
    }

    void RunFile(string path)
    {
        _loadedPath = path;
        TryStamp(path);
        _editor.ClearError();
        _shownError = null;
        _host.Lua.ClearConsole();
        _host.Lua.Print("--- " + Path.GetFileName(path) + " ---");
        _host.RunLuaScript(path);
        UpdateStatus();
    }

    void Tick()
    {
        var lua = _host.Lua;
        if (_version != lua.ConsoleVersion)
        {
            _version = lua.ConsoleVersion;
            _console.Text = string.Join("\r\n", lua.ConsoleSnapshot());
            _console.SelectionStart = _console.TextLength;
            _console.ScrollToCaret();
        }
        UpdateStatus();
        ShowError(lua.LastError);
        if (_auto.Checked && _loadedPath.Length > 0)
        {
            try
            {
                var t = File.GetLastWriteTimeUtc(_loadedPath);
                if (t != _stamp)
                {
                    if (t == _pendingStamp) ExternalChange(); // unchanged for one more tick: the other editor finished writing
                    else _pendingStamp = t;
                }
            }
            catch { }
        }
    }

    /// <summary>The running script's file was changed by another program: reload it into the editor (unless it has unsaved edits) and restart.</summary>
    void ExternalChange()
    {
        string path = _loadedPath;
        bool inEditor = _file != null && string.Equals(path, _file, StringComparison.OrdinalIgnoreCase);
        if (inEditor && _editor.Modified)
        {
            TryStamp(path);
            _host.Lua.Print("Note: " + Path.GetFileName(path) + " changed on disk, but the editor has unsaved changes: not reloaded (Save & Run uses the editor's text).");
            return;
        }
        if (inEditor) { try { LoadIntoEditorKeepView(path); } catch { } }
        RunFile(path);
    }

    /// <summary>Marks the line of a new script error in the editor (when the error is in the edited file).</summary>
    void ShowError(string? err)
    {
        if (err == _shownError) return;
        _shownError = err;
        if (err == null) { _editor.ClearError(); return; }
        if (!LuaSyntax.TryParseError(err, out string chunk, out int line, out _)) return;
        string mine = _file != null ? Path.GetFileName(_file) : UntitledName;
        bool same = string.Equals(chunk, mine, StringComparison.OrdinalIgnoreCase)
                    && (_file == null ? _loadedPath.Length == 0 : string.Equals(_loadedPath, _file, StringComparison.OrdinalIgnoreCase));
        if (same) _editor.GoToLine(line, error: true);
    }

    void UpdateStatus()
    {
        var l = _host.Lua;
        _status.Text = l.Running ? "Running" + (l.ScriptName != null ? ": " + l.ScriptName : "") : l.Failed ? "Stopped (error)" : "Stopped";
        _status.ForeColor = l.Running ? Theme.Green : l.Failed ? Theme.Amber : Theme.Dim;
    }

    /// <summary>Selftest screenshot: the window with the editor's text (DrawToBitmap leaves RichEdit text out).</summary>
    public Bitmap CaptureWindow()
    {
        var bmp = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
        using var g = Graphics.FromImage(bmp);
        var origin = PointToScreen(Point.Empty);
        var ed = _editor.PointToScreen(Point.Empty);
        g.TranslateTransform(origin.X - Left, origin.Y - Top);
        _editor.RenderTo(g, new Point(ed.X - origin.X, ed.Y - origin.Y));
        return bmp;
    }
}
