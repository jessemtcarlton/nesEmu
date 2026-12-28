using System.Text;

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
    int _shown = -1;
    long _dropped;

    public StrictForm(EmulatorHost host, Action changed)
    {
        _host = host;
        _changed = changed;
        Text = "Strict hardware warnings and profiler";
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
        foreach (var (text, cmd) in new[] { ("Start", "start"), ("Stop", "stop"), ("Reset", "reset"), ("Report", "report 60") })
        {
            var b = new Button { Text = text, AutoSize = true };
            string c = cmd;
            b.Click += (_, _) =>
            {
                string r = _host.ProfileCommand(c);
                _profile.Text = (c.StartsWith("report", StringComparison.Ordinal) ? r : r + "\r\n\r\n" + _host.ProfileCommand("report 60")).Replace("\n", "\r\n", StringComparison.Ordinal);
            };
            profBar.Controls.Add(b);
        }
        profPage.Controls.Add(_profile);
        profPage.Controls.Add(profBar);
        _profile.Text = "Start counts every instruction's clocks; Report groups them by function (from the game's symbol file beside it, if there is one).";

        tabs.TabPages.Add(warnPage);
        tabs.TabPages.Add(profPage);
        Controls.Add(tabs);
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
        _timer.Tick += (_, _) => Tick();
        Load += (_, _) => { Tick(); _timer.Start(); };
        FormClosed += (_, _) => _timer.Dispose();
    }

    void Tick()
    {
        _on.Checked = _host.StrictMode;
        var log = _host.StrictWarnings;
        if (log == null)
        {
            if (_shown != -2) { _warnings.Text = "Strict hardware mode is off. Turn it on to see warnings about what real hardware punishes."; _shown = -2; }
            _count.Text = "";
            return;
        }
        int n = log.Count;
        if (n == _shown && log.Dropped == _dropped) return;
        _shown = n;
        _dropped = log.Dropped;
        var sb = new StringBuilder();
        foreach (var w in log.Since(0)) sb.Append(w).Append("\r\n");
        _warnings.Text = n == 0 ? "No warnings yet." : sb.ToString();
        _count.Text = $"{n} warning(s){(log.Dropped > 0 ? $", {log.Dropped} more not kept" : "")}";
    }
}
