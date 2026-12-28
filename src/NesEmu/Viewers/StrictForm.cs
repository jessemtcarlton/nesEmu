namespace NesEmu.Viewers;

/// <summary>
/// Strict-hardware mode's window: its warnings as they come (each once, with how often it happened), and the cycle profiler's
/// report by function. Stays open across games. Reads the warning list twice a second; costs nothing while the mode is off.
/// </summary>
public sealed class StrictForm : Form
{
    readonly EmulatorHost _host;
    readonly Action _changed;
    readonly TextBox _warnings = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f), ScrollBars = ScrollBars.Both, WordWrap = false,
        BorderStyle = BorderStyle.None,
    };
    readonly TextBox _profile = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f), ScrollBars = ScrollBars.Both, WordWrap = false,
        BorderStyle = BorderStyle.None,
    };
    readonly CheckBox _on = new() { Text = "Strict hardware mode", AutoSize = true };
    readonly Label _count = new() { AutoSize = true, Padding = new Padding(8, 4, 0, 0) };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    readonly ToolTip _tips = new();
    int _shown = -1;
    long _dropped;

    public StrictForm(EmulatorHost host, Action changed)
    {
        _host = host;
        _changed = changed;
        Text = IdeToolsModel.WindowTitle;
        Font = new Font("Segoe UI", 9f);
        ShowIcon = false;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(760, 560);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var warnPage = new TabPage("Warnings");
        var warnBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        var clear = new Button { Text = "Clear", AutoSize = true };
        clear.Click += (_, _) => { _host.StrictWarnings?.Clear(); _shown = -1; Tick(); };
        _on.CheckedChanged += (_, _) =>
        {
            if (_on.Checked == _host.StrictMode) return;
            if (!_host.SetStrictMode(_on.Checked, out string? error)) { _count.Text = error; _on.Checked = _host.StrictMode; }
            _changed();
            Tick();
        };
        warnBar.Controls.AddRange([_on, clear, _count]);
        warnPage.Controls.Add(_warnings);
        warnPage.Controls.Add(warnBar);

        var profPage = new TabPage("Profiler");
        var profBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        foreach (var (text, cmd, tip) in IdeToolsModel.ProfileButtons)
        {
            var b = new Button { Text = text, AutoSize = true };
            _tips.SetToolTip(b, tip);
            string c = cmd;
            b.Click += (_, _) => _profile.Text = IdeToolsModel.Profile(_host, c).Replace("\n", "\r\n", StringComparison.Ordinal);
            profBar.Controls.Add(b);
        }
        profPage.Controls.Add(_profile);
        profPage.Controls.Add(profBar);
        _profile.Text = IdeToolsModel.ProfilerHelp;
        _tips.SetToolTip(_on, IdeToolsModel.OnTip);
        _tips.SetToolTip(clear, IdeToolsModel.ClearTip);
        _tips.SetToolTip(_warnings, IdeToolsModel.WarningsTip);
        _tips.SetToolTip(_profile, IdeToolsModel.ProfileTip);

        tabs.TabPages.Add(warnPage);
        tabs.TabPages.Add(profPage);
        Controls.Add(tabs);
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
        _timer.Tick += (_, _) => Tick();
        Load += (_, _) => { Tick(); _timer.Start(); };
        FormClosed += (_, _) => { _timer.Dispose(); _tips.Dispose(); };
    }

    void Tick()
    {
        _on.Checked = _host.StrictMode;
        if (IdeToolsModel.WarningsText(_host, ref _shown, ref _dropped, out string count, "\r\n") is { } text) _warnings.Text = text;
        _count.Text = count;
    }
}
