namespace NesEmu;

/// <summary>Tools > Lua Script Window: load / run / stop / restart a Lua script, console output, auto-reload when the file changes.</summary>
public sealed class LuaForm : Form
{
    readonly EmulatorHost _host;
    readonly Settings _settings;
    readonly ComboBox _path = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown };
    readonly TextBox _console = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f),
        BackColor = Color.FromArgb(24, 24, 28), ForeColor = Color.Gainsboro, WordWrap = true,
    };
    readonly Label _status = new() { AutoSize = true, Margin = new Padding(8, 7, 0, 0) };
    readonly CheckBox _auto = new() { Text = "Auto-reload on change", AutoSize = true, Margin = new Padding(12, 4, 0, 0) };
    readonly CheckBox _shot = new() { Text = "Overlay in screenshots", AutoSize = true, Margin = new Padding(8, 4, 0, 0) };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 150 };
    int _version = -1;
    DateTime _stamp;
    DateTime _pendingStamp;
    string _loadedPath = "";

    public LuaForm(EmulatorHost host, Settings settings)
    {
        _host = host; _settings = settings;
        Text = "Lua Script";
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(640, 420);
        MinimumSize = new Size(420, 240);
        ShowInTaskbar = false;

        var browse = new Button { Text = "Browse...", AutoSize = true, Dock = DockStyle.Right };
        browse.Click += (_, _) => Browse();
        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(6, 6, 6, 0) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(_path, 0, 0);
        top.Controls.Add(browse, 1, 0);

        var run = new Button { Text = "Run", AutoSize = true };
        run.Click += (_, _) => RunCurrent();
        var stop = new Button { Text = "Stop", AutoSize = true };
        stop.Click += (_, _) => { _host.StopLuaScript(); UpdateStatus(); };
        var restart = new Button { Text = "Restart", AutoSize = true };
        restart.Click += (_, _) => RunCurrent();
        var clear = new Button { Text = "Clear console", AutoSize = true };
        clear.Click += (_, _) => { _host.Lua.ClearConsole(); };
        var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(6, 4, 6, 4), WrapContents = true };
        row.Controls.AddRange(new Control[] { run, stop, restart, clear, _auto, _shot, _status });

        _auto.Checked = settings.LuaAutoReload;
        _auto.CheckedChanged += (_, _) => { _settings.LuaAutoReload = _auto.Checked; _settings.Save(); };
        _shot.Checked = settings.LuaScreenshotOverlay;
        _shot.CheckedChanged += (_, _) => { _settings.LuaScreenshotOverlay = _shot.Checked; _settings.Save(); };

        var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 6, 6) };
        pad.Controls.Add(_console);
        Controls.Add(pad);
        Controls.Add(row);
        Controls.Add(top);

        foreach (var p in settings.LuaRecent) _path.Items.Add(p);
        if (settings.LuaRecent.Count > 0) _path.Text = settings.LuaRecent[0];
        _path.SelectedIndexChanged += (_, _) => { if (_path.SelectedItem is string s) _path.Text = s; };
        _path.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RunCurrent(); } };

        AllowDrop = true;
        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) { _path.Text = f[0]; RunCurrent(); }
        };

        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        FormClosed += (_, _) => _timer.Stop();
        Tick();
        this.AutoScale96();
    }

    void Browse()
    {
        using var dlg = new OpenFileDialog { Filter = "Lua scripts (*.lua)|*.lua|All files|*.*", Title = "Open Lua script" };
        var cur = _path.Text;
        try { if (File.Exists(cur)) dlg.InitialDirectory = Path.GetDirectoryName(cur); } catch { }
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _path.Text = dlg.FileName;
        RunCurrent();
    }

    void RunCurrent()
    {
        string path = _path.Text.Trim().Trim('"');
        if (path.Length == 0) { Browse(); return; }
        if (!File.Exists(path)) { _host.Lua.Print("File not found: " + path); return; }
        _loadedPath = path;
        try { _stamp = File.GetLastWriteTimeUtc(path); } catch { }
        _pendingStamp = _stamp;
        _host.Lua.ClearConsole();
        _host.Lua.Print("--- " + Path.GetFileName(path) + " ---");
        _host.RunLuaScript(path);
        _settings.LuaRecent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        _settings.LuaRecent.Insert(0, path);
        if (_settings.LuaRecent.Count > 10) _settings.LuaRecent.RemoveRange(10, _settings.LuaRecent.Count - 10);
        _settings.Save();
        _path.Items.Clear();
        foreach (var p in _settings.LuaRecent) _path.Items.Add(p);
        _path.Text = path;
        UpdateStatus();
    }

    void Tick()
    {
        if (_version != _host.Lua.ConsoleVersion)
        {
            _version = _host.Lua.ConsoleVersion;
            _console.Text = string.Join("\r\n", _host.Lua.ConsoleSnapshot());
            _console.SelectionStart = _console.TextLength;
            _console.ScrollToCaret();
        }
        UpdateStatus();
        if (_auto.Checked && _loadedPath.Length > 0)
        {
            try
            {
                var t = File.GetLastWriteTimeUtc(_loadedPath);
                if (t != _stamp)
                {
                    if (t == _pendingStamp) RunCurrent(); // unchanged for one more tick: the editor finished writing
                    else _pendingStamp = t;
                }
            }
            catch { }
        }
    }

    void UpdateStatus()
    {
        var l = _host.Lua;
        _status.Text = l.Running ? "Running" + (l.ScriptName != null ? ": " + l.ScriptName : "") : l.Failed ? "Stopped (error)" : "Stopped";
        _status.ForeColor = l.Running ? Color.ForestGreen : l.Failed ? Color.Firebrick : SystemColors.GrayText;
    }
}
