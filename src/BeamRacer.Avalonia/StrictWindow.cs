using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NesEmu;
using Brand = NesCore.Branding.Theme;
using I = NesEmu.IdeToolsModel;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Debug > Strict hardware warnings &amp; profiler, as the Windows app's StrictForm: strict-hardware mode's warnings as they come
/// (each once, with how often it happened), and the cycle profiler's report by function. Stays open across games; reads the
/// warning list twice a second (IdeToolsModel, shared with the Windows app); costs nothing while the mode is off.
/// </summary>
sealed class StrictWindow : Window
{
    readonly EmulatorHost _host;
    readonly Settings _settings;
    readonly CheckBox _on = new() { Content = "Strict hardware mode", Margin = new Thickness(0, 0, 8, 0) };
    readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
    readonly TextBox _warnings = Mono(), _profile = Mono();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    int _shown = -1;
    long _dropped;
    bool _updating;

    public StrictWindow(EmulatorHost host, Settings settings)
    {
        _host = host;
        _settings = settings;
        Title = I.WindowTitle;
        Width = 760;
        Height = 560;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        ToolTip.SetTip(_on, I.OnTip);
        ToolTip.SetTip(_warnings, I.WarningsTip);
        ToolTip.SetTip(_profile, I.ProfileTip);
        _on.IsCheckedChanged += (_, _) =>
        {
            if (_updating || _on.IsChecked == _host.StrictMode) return;
            _count.Text = I.SetStrict(_host, _settings, _on.IsChecked == true);
            _shown = -1;
            Tick();
        };
        var clear = Button("Clear", I.ClearTip, () => { _host.StrictWarnings?.Clear(); _shown = -1; Tick(); });
        var warnBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
        warnBar.Children.Add(_on);
        warnBar.Children.Add(clear);
        warnBar.Children.Add(_count);
        var profBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4), Spacing = 4 };
        foreach (var (text, command, tip) in I.ProfileButtons) profBar.Children.Add(Button(text, tip, () => _profile.Text = I.Profile(_host, command)));
        _profile.Text = I.ProfilerHelp;
        Content = new TabControl
        {
            Margin = new Thickness(4),
            Items =
            {
                new TabItem { Header = "Warnings", Content = Page(warnBar, _warnings) },
                new TabItem { Header = "Profiler", Content = Page(profBar, _profile) },
            },
        };
        _timer.Tick += (_, _) => Tick();
        Opened += (_, _) => { Tick(); _timer.Start(); };
        Closed += (_, _) => _timer.Stop();
    }

    static TextBox Mono() => new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = DisasmView.Mono.FontFamily, TextWrapping = TextWrapping.NoWrap };

    static DockPanel Page(Control bar, Control body)
    {
        var d = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        d.Children.Add(bar);
        d.Children.Add(body);
        return d;
    }

    static Button Button(string text, string tip, Action click)
    {
        var b = new Button { Content = text };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Reads the warnings again (the timer, and the selftest).</summary>
    internal void Tick()
    {
        _updating = true;
        _on.IsChecked = _host.StrictMode;
        _updating = false;
        if (I.WarningsText(_host, ref _shown, ref _dropped, out string count) is { } text) _warnings.Text = text;
        if (_host.StrictWarnings != null || count.Length > 0) _count.Text = count;
    }

    // the selftest's handles
    internal string WarningsShown => _warnings.Text ?? "";
    internal string ProfileShown => _profile.Text ?? "";
    internal void SetOn(bool on) => _on.IsChecked = on;
    internal void Profile(string command) => _profile.Text = I.Profile(_host, command);
}
