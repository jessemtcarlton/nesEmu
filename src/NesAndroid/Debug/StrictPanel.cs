using System.Globalization;
using System.Text;
using Android.Graphics;
using Android.Views;
using NesCore;

namespace NesAndroid.Debug;

/// <summary>
/// The Strict tab: strict-hardware mode (on / off, the warnings as they come, each once with how often it happened) and the cycle
/// profiler (Start, Stop, Reset, and a table of the clocks by function, from the symbols opened on the Debugger tab, by address
/// without). NesCore.Inspect.Strict.StrictTools through the host, the same as the desktop's window. Strict mode stays on after the
/// Debug screen closes, until it is turned off; refused in hardcore mode and netplay.
/// </summary>
public sealed class StrictPanel : DebugPanel
{
    const int TableRows = 60;
    readonly Activity _act;
    readonly EmulatorHost _host;
    readonly float _d;
    readonly LinearLayout _root;
    readonly Switch _on;
    readonly TextView _count, _warnings, _profStatus, _cpuName;
    readonly TableLayout _table;
    readonly Button _warnTab, _profTab;
    readonly View _warnPage, _profPage;
    bool _showProfiler, _updating;
    int _shown = -1, _cpu;
    long _dropped, _lastTable;

    public StrictPanel(Activity act, EmulatorHost host)
    {
        _act = act;
        _host = host;
        _d = act.Resources!.DisplayMetrics!.Density;
        _root = new LinearLayout(act) { Orientation = Android.Widget.Orientation.Vertical };
        _root.SetPadding((int)(6 * _d), (int)(4 * _d), (int)(6 * _d), (int)(4 * _d));

        var tabs = Row();
        _warnTab = Btn(tabs, "Warnings", () => Show(false));
        _profTab = Btn(tabs, "Profiler", () => Show(true));
        _root.AddView(tabs);

        // warnings
        var warn = new LinearLayout(act) { Orientation = Android.Widget.Orientation.Vertical };
        var wbar = Row();
        _count = UiUtil.Label(act, 12);
        _count.SetTextColor(UiUtil.Warn);
        _on = new Switch(act) { Text = "Strict hardware mode" };
        UiUtil.StyleSwitch(act, _on);
        _on.CheckedChange += (_, e) =>
        {
            if (_updating || e.IsChecked == _host.StrictMode) return;
            if (!_host.SetStrictMode(e.IsChecked, out string? error)) { _count.Text = error; Sync(); }
            _shown = -1;
            Refresh();
        };
        wbar.AddView(_on, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        Btn(wbar, "Clear", () => { _host.StrictWarnings?.Clear(); _shown = -1; Refresh(); }, weight: 0);
        warn.AddView(wbar);
        warn.AddView(_count);
        _warnings = UiUtil.Mono(act, 11);
        _warnings.SetTextIsSelectable(true);
        warn.AddView(Scroll(_warnings, wrap: true), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        _warnPage = warn;

        // profiler
        var prof = new LinearLayout(act) { Orientation = Android.Widget.Orientation.Vertical };
        var pbar = Row();
        Btn(pbar, "Start", () => Command("start"));
        Btn(pbar, "Stop", () => Command("stop"));
        Btn(pbar, "Reset", () => Command("reset"));
        prof.AddView(pbar);
        var cbar = Row();
        Btn(cbar, "‹", () => PickCpu(-1), weight: 0);
        _cpuName = UiUtil.Label(act, 13);
        _cpuName.Gravity = GravityFlags.Center;
        cbar.AddView(_cpuName, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        Btn(cbar, "›", () => PickCpu(1), weight: 0);
        prof.AddView(cbar);
        _profStatus = UiUtil.Label(act, 12);
        _profStatus.SetTextColor(UiUtil.Warn);
        _profStatus.Text = "Start counts every instruction's clocks; the table groups them by function (from the symbols opened on the Debugger tab).";
        prof.AddView(_profStatus);
        _table = new TableLayout(act) { StretchAllColumns = false };
        _table.SetColumnStretchable(3, true);
        prof.AddView(Scroll(_table, wrap: false), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        _profPage = prof;

        _root.AddView(_warnPage, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        _root.AddView(_profPage, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        Show(false);
    }

    LinearLayout Row() => new(_act) { Orientation = Android.Widget.Orientation.Horizontal };

    Button Btn(LinearLayout row, string text, Action click, float weight = 1f)
    {
        var b = UiUtil.Btn(_act, text);
        b.Click += (_, _) => click();
        row.AddView(b, new LinearLayout.LayoutParams(weight > 0 ? 0 : ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, weight) { RightMargin = (int)(3 * _d), BottomMargin = (int)(3 * _d) });
        return b;
    }

    ScrollView Scroll(View v, bool wrap)
    {
        var s = new ScrollView(_act);
        s.SetBackgroundColor(Color.Rgb(0x18, 0x1B, 0x24));
        if (wrap) { s.AddView(v); return s; } // warnings wrap on a phone; the table scrolls sideways
        var hs = new HorizontalScrollView(_act);
        hs.AddView(v);
        s.AddView(hs);
        return s;
    }

    public override View View => _root;

    public override bool AppliesTo(bool nes) => true;

    void Show(bool profiler)
    {
        _showProfiler = profiler;
        _warnPage.Visibility = profiler ? ViewStates.Gone : ViewStates.Visible;
        _profPage.Visibility = profiler ? ViewStates.Visible : ViewStates.Gone;
        UiUtil.Select(_act, _warnTab, !profiler);
        UiUtil.Select(_act, _profTab, profiler);
        _lastTable = 0;
        Refresh();
    }

    void Command(string verb)
    {
        string r = _host.ProfileCommand(verb);
        _profStatus.Text = r.Replace("!profile report to see the clocks by function", "the table fills as the game runs", StringComparison.Ordinal)
            .Replace(" for !profile report", "", StringComparison.Ordinal);
        _lastTable = 0;
        FillTable();
    }

    void PickCpu(int delta)
    {
        int n = Math.Max(1, _host.StrictTools.CpuNames.Count);
        _cpu = ((_cpu + delta) % n + n) % n;
        _lastTable = 0;
        FillTable();
    }

    void Sync()
    {
        _updating = true;
        _on.Checked = _host.StrictMode;
        _updating = false;
    }

    void Refresh() => Render();

    public override void Capture(Nes nes) { } // the tools' own lists are thread-safe: read in Render

    public override void Render()
    {
        Sync();
        if (_showProfiler)
        {
            long now = Android.OS.SystemClock.UptimeMillis();
            if (now - _lastTable >= 500) FillTable(); // twice a second while it counts
            return;
        }
        var log = _host.StrictWarnings;
        if (log == null)
        {
            if (_shown != -2) { _warnings.Text = "Strict hardware mode is off. Turn it on to see warnings about what real hardware punishes."; _shown = -2; }
            if (_host.DebugRefusal is { } r) _count.Text = r;
            else _count.Text = "";
            return;
        }
        int n = log.Count;
        if (n == _shown && log.Dropped == _dropped) return;
        _shown = n;
        _dropped = log.Dropped;
        var sb = new StringBuilder();
        foreach (var w in log.Since(0)) sb.Append(w).Append('\n');
        _warnings.Text = n == 0 ? "No warnings yet." : sb.ToString();
        _count.Text = $"{n} warning(s){(log.Dropped > 0 ? $", {log.Dropped} more not kept" : "")}";
    }

    void FillTable()
    {
        _lastTable = Android.OS.SystemClock.UptimeMillis();
        var tools = _host.StrictTools;
        var names = tools.CpuNames;
        _cpu = Math.Clamp(_cpu, 0, Math.Max(0, names.Count - 1));
        _cpuName.Text = names.Count > 0 ? names[_cpu] : "(no processor yet)";
        _table.RemoveAllViews();
        var p = tools.Profiler;
        if (p == null) return;
        var rows = tools.Report(_cpu);
        Header();
        foreach (var e in rows.Take(TableRows))
            AddRow(e.Name, e.Cycles.ToString(CultureInfo.InvariantCulture), e.Percent.ToString("0.00", CultureInfo.InvariantCulture) + "%",
                e.Instructions.ToString(CultureInfo.InvariantCulture), UiUtil.Fg);
        if (rows.Count > TableRows) AddRow($"… {rows.Count - TableRows} more", "", "", "", UiUtil.Dim);
        if (tools.Profiling)
            _profStatus.Text = $"Counting: {p.Instructions.ToString("N0", CultureInfo.InvariantCulture)} instructions"
                + (_host.CpuDebug is { Broken: true } ? " (the console is stopped on the Debugger tab)" : "");
    }

    void Header() => AddRow("function", "clocks", "share", "instructions", UiUtil.Accent);

    void AddRow(string fn, string clocks, string share, string count, Color color)
    {
        var row = new TableRow(_act);
        foreach (var (text, right) in new[] { (clocks, true), (share, true), (count, true), (fn, false) })
        {
            var t = UiUtil.Mono(_act, 11);
            t.Text = text;
            t.SetTextColor(color);
            t.Gravity = right ? GravityFlags.End : GravityFlags.Start;
            t.SetPadding((int)(4 * _d), (int)(2 * _d), (int)(8 * _d), (int)(2 * _d));
            row.AddView(t);
        }
        _table.AddView(row);
    }
}
