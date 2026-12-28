using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>The Help menu's windows that are not tools: Help &gt; Licences… and Help &gt; Plugins….</summary>
enum InfoWindow { Licences, Plugins }

/// <summary>A Help window: dark, with a Close button.</summary>
abstract class InfoWindowBase : Window
{
    protected InfoWindowBase(string title, double width, double height)
    {
        Title = title;
        Width = width;
        Height = height;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
    }

    protected static Button Button(string text, string tip, Action click)
    {
        var b = new Button { Content = text.Replace('&', '_'), Margin = new Thickness(4, 0, 0, 0) };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    protected StackPanel Buttons(params Control[] items)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(4) };
        foreach (var c in items) bar.Children.Add(c);
        bar.Children.Add(Button("Close", "Close the window.", Close));
        return bar;
    }

    protected static TextBox Text(string text, bool mono) => new()
    {
        Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = mono ? TextWrapping.NoWrap : TextWrapping.Wrap,
        FontFamily = mono ? DisasmView.Mono.FontFamily : FontFamily.Default, Margin = new Thickness(8),
    };
}

/// <summary>Help &gt; Licences…: BeamRacer's licence and the third-party notices (NesCore.Licences, as the Windows app's window).</summary>
sealed class LicencesWindow : InfoWindowBase
{
    internal TextBox Box { get; }

    public LicencesWindow() : base("Licences", 760, 580)
    {
        Box = Text(NesCore.Licences.Text.Replace("\r\n", "\n"), mono: true);
        ToolTip.SetTip(Box, "BeamRacer's licence and the notices of what it is built with.");
        var dock = new DockPanel();
        var bar = Buttons();
        DockPanel.SetDock(bar, Dock.Bottom);
        dock.Children.Add(bar);
        dock.Children.Add(Box);
        Content = dock;
    }
}

/// <summary>Help &gt; Plugins…: the plugins found and the built-in platforms, the chosen plugin's details, switching it on or off
/// from the next start and the plugins folder (PluginsModel, shared with the Windows app's window).</summary>
sealed class PluginsWindow : InfoWindowBase
{
    readonly Settings _settings;
    readonly List<(PluginRecord? Rec, string[] Row)> _rows = [];
    readonly ListBox _list = new() { Margin = new Thickness(4) };
    readonly TextBox _details;
    readonly Button _toggle;

    internal int Rows => _rows.Count;
    internal string DetailsText => _details.Text ?? "";

    public PluginsWindow(Settings settings) : base(PluginsModel.Title, 900, 460)
    {
        _settings = settings;
        _details = Text(PluginsModel.Intro, mono: false);
        _details.Height = 130;
        ToolTip.SetTip(_details, "The chosen plugin's description, file and fingerprint.");
        ToolTip.SetTip(_list, "The plugins found, then the platforms built into BeamRacer.");
        _toggle = Button(PluginsModel.SwitchOff, PluginsModel.ToggleTip, Toggle);
        _toggle.IsEnabled = false;
        var folder = Button(PluginsModel.FolderButton, PluginsModel.FolderTip, () => { if (PluginsModel.EnsureFolder() is { } dir) _ = Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(dir)); });
        foreach (var rec in PluginLoader.Records) _rows.Add((rec, PluginsModel.Row(rec)));
        if (PluginLoader.Records.Count == 0) _rows.Add((null, [PluginsModel.NoneName, "", "", "", PluginsModel.NoneState]));
        foreach (var row in PluginsModel.BuiltInRows()) _rows.Add((null, row));
        Fill();
        _list.SelectionChanged += (_, _) => ShowSelected();
        var dock = new DockPanel();
        var bar = Buttons(_toggle, folder);
        DockPanel.SetDock(bar, Dock.Bottom);
        DockPanel.SetDock(_details, Dock.Bottom);
        dock.Children.Add(bar);
        dock.Children.Add(_details);
        var heading = new TextBlock { Text = PluginsModel.PluginsGroup, Margin = new Thickness(6, 6, 6, 0), Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)) };
        DockPanel.SetDock(heading, Dock.Top);
        dock.Children.Add(heading);
        dock.Children.Add(_list);
        Content = dock;
        Opened += (_, _) => { if (_rows.Count > 0 && _rows[0].Rec != null) _list.SelectedIndex = 0; };
    }

    /// <summary>The list's rows: a plugin's record, or null for the "no plugins" line, the heading and the built-in platforms.</summary>
    readonly List<PluginRecord?> _shown = [];

    void Fill()
    {
        int at = _list.SelectedIndex;
        _list.Items.Clear();
        _shown.Clear();
        bool heading = false;
        foreach (var (rec, row) in _rows)
        {
            if (rec == null && !heading && row[4] == "Built in")
            {
                heading = true;
                _list.Items.Add(new ListBoxItem { Content = PluginsModel.BuiltInGroup, IsEnabled = false, Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)) });
                _shown.Add(null);
            }
            var item = new ListBoxItem { Content = string.Join("   ", row.Where(t => t.Length > 0)) };
            if (rec != null && PluginsModel.Failed(rec)) item.Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Red));
            _list.Items.Add(item);
            _shown.Add(rec);
        }
        _list.SelectedIndex = at;
    }

    PluginRecord? Selected => _list.SelectedIndex is int i && i >= 0 && i < _shown.Count ? _shown[i] : null;

    void ShowSelected()
    {
        if (Selected is not { } rec) { _toggle.IsEnabled = false; _details.Text = PluginsModel.Intro; return; }
        _toggle.IsEnabled = PluginsModel.CanToggle(rec);
        _toggle.Content = (PluginsModel.IsOn(rec, _settings) ? PluginsModel.SwitchOff : PluginsModel.SwitchOn).Replace('&', '_');
        _details.Text = PluginsModel.Details(rec);
    }

    async void Toggle()
    {
        if (Selected is not { } rec) return;
        bool turnOn = !PluginsModel.IsOn(rec, _settings);
        if (turnOn && !await Dialogs.Ask(this, PluginsModel.Title, PluginsModel.TurnOnQuestion(rec)).ConfigureAwait(true)) return;
        string state = PluginsModel.SetEnabled(rec, _settings, turnOn);
        int i = _rows.FindIndex(r => r.Rec == rec);
        if (i >= 0) { var row = _rows[i].Row; row[4] = state; }
        Fill();
        ShowSelected();
    }
}
