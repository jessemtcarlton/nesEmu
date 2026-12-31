using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NesCore;
using NesCore.Systems;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Input &gt; Controllers, buttons and hotkeys: the Windows app's Controllers dialog over the same shared model
/// (<see cref="ControllersEditor"/>): what is plugged into the NES's ports, which device drives each player (with live activity so
/// pads can be told apart, "Press a button..." to pick one, swapping players), each player's buttons per console (with the
/// controller diagram), the hotkeys and the shoulder roles. Keys are read from the window's own key events and the SDL pads are
/// polled; a binding is captured with the shared <see cref="CaptureTracker"/>. OK keeps the copy.
/// </summary>
sealed class ControllersWindow : Window
{
    readonly ControllersEditor _ed;
    readonly IPadBackend _pads;
    readonly KeyState _keys = new() { WindowActive = true };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly TabControl _tabs = new();
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MinHeight = 34 };
    readonly TextBlock _conflicts = new() { Foreground = B(Brand.Amber), TextTrimming = TextTrimming.CharacterEllipsis };
    bool _loading;

    // players
    readonly ComboBox _port1 = new() { Width = 320 }, _port2 = new() { Width = 320 }, _exp = new() { Width = 320 };
    readonly CheckBox _four = new() { Content = "Four Score (4 players)" }, _auto = new() { Content = "Choose devices by the game" };
    readonly ComboBox[] _kb = new ComboBox[InputMap.Players], _pad = new ComboBox[InputMap.Players];
    readonly Button[] _detect = new Button[InputMap.Players];
    readonly Border[] _now = new Border[InputMap.Players];
    readonly ComboBox _swapA = new() { Width = 60 }, _swapB = new() { Width = 60 };
    readonly StackPanel _devRows = new();
    readonly CheckBox _background = new() { Content = "Controllers keep working while BeamRacer is in the background (keyboard and mouse never do)" };
    readonly CheckBox _playerLights = new() { Content = "PlayStation controllers: the light bar shows the player's colour" };
    PadDevice? _selectedDev;
    int _devVersion = -1;

    // buttons
    readonly ComboBox _player = new() { Width = 110 }, _console = new() { Width = 220 };
    readonly TextBlock _kbInfo = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock[] _rowNames = new TextBlock[ControllersEditor.ShownRows], _colHead = new TextBlock[4];
    readonly Button[,] _bindBtn = new Button[ControllersEditor.ShownRows, 4];
    readonly Border[] _lights = new Border[ControllersEditor.ShownRows];
    readonly Button _resetKb = new() { Width = ControllersEditor.ResetKeyboardWidth }, _resetPad = new() { Content = "Reset controller to defaults" };
    readonly NumericUpDown _threshold = new() { Minimum = 5, Maximum = 95, Increment = 1, FormatString = "0", Width = 110 };
    readonly BindingDiagramView _diagram = new();
    int _capDiagram = -1;

    // hotkeys
    readonly ComboBox _upperRole = new() { Width = 320 }, _lowerRole = new() { Width = 320 };
    readonly Button[,] _hotBtn = new Button[InputMap.HotkeyCount, 2];

    // capture
    CaptureTracker? _cap;
    PadDevice[] _capDevs = [], _maskDevs = [];
    BindTarget _capTarget;
    Button? _capButton;
    int _detectPlayer = -1;
    long _ignoreClickUntil;
    InputResolver? _liveRes;

    /// <summary>The bindings as edited.</summary>
    public InputMap Map => _ed.Map;
    /// <summary>The NES's devices as edited.</summary>
    public InputConfig Config => _ed.Config;
    /// <summary>Plug in the devices a game is known to want.</summary>
    public bool AutoDevices => _ed.AutoDevices;
    /// <summary>OK was chosen.</summary>
    public bool Accepted { get; private set; }

    ConsoleSystem ShownConsole => ControllersEditor.Consoles[Math.Max(0, _console.SelectedIndex)].System;
    int Player => Math.Max(0, _player.SelectedIndex);
    int RowAction(int row) => ControllersEditor.RowAction(ShownConsole, row);

    static SolidColorBrush B(uint c) => new(Color.FromUInt32(c));
    static readonly uint Waiting = Brand.Mix(Brand.Raised, Brand.Amber, 0.35f), Lit = Brand.Mix(Brand.Raised, Brand.Green, 0.4f);

    /// <param name="keyboard">The running machine's keyboard, or null for no Keyboard tab; <paramref name="keyboardBindings"/> its PC keys (null = defaults).</param>
    public ControllersWindow(IPadBackend pads, InputMap map, InputConfig config, bool autoDevices, ConsoleSystem console,
        InputKeyboard? keyboard = null, KeyboardBindings? keyboardBindings = null)
    {
        _pads = pads;
        _ed = new ControllersEditor(map, config, autoDevices);
        Title = "Controllers";
        Width = 860; Height = 900;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = B(Brand.Night);
        foreach (var (_, name) in ControllersEditor.Consoles) _console.Items.Add(name);
        _console.SelectedIndex = ControllersEditor.ConsoleIndexFor(console);

        _tabs.Items.Add(new TabItem { Header = "Players", Content = BuildPlayersTab() });
        _tabs.Items.Add(new TabItem { Header = "Buttons", Content = BuildButtonsTab() });
        _tabs.Items.Add(new TabItem { Header = "Hotkeys", Content = BuildHotkeysTab() });
        if (keyboard != null) _tabs.Items.Add(new TabItem { Header = KeyboardBindingEditor.TabName, Content = BuildKeyboardTab(keyboard, keyboardBindings, console) });
        var ok = new Button { Content = "OK", Width = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
        ToolTip.SetTip(ok, "Keep the changes.");
        ToolTip.SetTip(cancel, "Forget the changes made in this window.");
        ok.Click += (_, _) => { Accepted = true; Close(); };
        cancel.Click += (_, _) => { if (_cap == null) Close(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };
        var bottom = new DockPanel { Margin = new Thickness(8, 4, 8, 8) };
        DockPanel.SetDock(buttons, Avalonia.Controls.Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(new StackPanel { Children = { _status, _conflicts } });
        var root = new DockPanel();
        DockPanel.SetDock(bottom, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(_tabs);
        Content = root;

        ToolTip.SetTip(_port1, "The device plugged into this port.");
        ToolTip.SetTip(_port2, "The device plugged into this port.");
        ToolTip.SetTip(_exp, "Famicom-only devices for the expansion port.");
        ToolTip.SetTip(_four, "NES 4-player adapter in both ports; needs a game that supports it.");
        ToolTip.SetTip(_auto, "Plug in the Zapper, Power Pad or other device a game is known to want when it starts.");

        AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyUp, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, (_, e) => Mouse(e.GetCurrentPoint(this).Properties), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, e) => Mouse(e.GetCurrentPoint(this).Properties), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) => _keys.ReleaseAll();
        LoadAll();
        _timer.Tick += (_, _) => Tick();
        Opened += (_, _) => _timer.Start();
        Closing += (_, _) => { EndCapture(); _timer.Stop(); };
        _status.Text = "Press buttons on a controller to see which row lights up. \"Press a button…\" assigns the next device you press to that player.";
        if (_pads.Status is { Length: > 0 } why) { _status.Foreground = B(Brand.Amber); _status.Text = why; }
    }

    static TextBlock Label(string text, double width = double.NaN) => new() { Text = text, Width = width, VerticalAlignment = VerticalAlignment.Center };

    static HeaderedContentControl Group(string header, Control content) => new()
    {
        Header = header, Content = content, Margin = new Thickness(0, 0, 0, 8), BorderBrush = B(Brand.Rim), BorderThickness = new Thickness(1), Padding = new Thickness(8),
        Template = new Avalonia.Controls.Templates.FuncControlTemplate<HeaderedContentControl>((c, _) => new Border
        {
            BorderBrush = c.BorderBrush, BorderThickness = c.BorderThickness, Padding = c.Padding, CornerRadius = new CornerRadius(3),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = c.Header as string, Foreground = B(Brand.Dim), FontWeight = FontWeight.SemiBold },
                    new Avalonia.Controls.Presenters.ContentPresenter { Content = c.Content },
                },
            },
        }),
    };

    // ================================================================ players tab
    Control BuildPlayersTab()
    {
        foreach (var n in InputSetup.DeviceNames) { _port1.Items.Add(n); _port2.Items.Add(n); }
        foreach (var (_, n) in InputSetup.ExpansionNames) _exp.Items.Add(n);
        _port1.SelectionChanged += (_, _) => { if (!_loading && _port1.SelectedIndex >= 0) _ed.Config.Port1 = (PortDevice)_port1.SelectedIndex; };
        _port2.SelectionChanged += (_, _) => { if (!_loading && _port2.SelectedIndex >= 0) _ed.Config.Port2 = (PortDevice)_port2.SelectedIndex; };
        _exp.SelectionChanged += (_, _) => { if (!_loading && _exp.SelectedIndex >= 0) _ed.Config.Expansion = InputSetup.ExpansionNames[_exp.SelectedIndex].Device; };
        _four.IsCheckedChanged += (_, _) => { if (!_loading) _ed.Config.FourScore = _four.IsChecked == true; _port1.IsEnabled = _port2.IsEnabled = _four.IsChecked != true; };
        _auto.IsCheckedChanged += (_, _) => { if (!_loading) _ed.AutoDevices = _auto.IsChecked == true; };
        var ports = new Grid { ColumnDefinitions = new("80,Auto,Auto,Auto"), RowDefinitions = new("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 6 };
        void At(Control c, int col, int row) { Grid.SetColumn(c, col); Grid.SetRow(c, row); ports.Children.Add(c); }
        At(Label("Port 1"), 0, 0); At(_port1, 1, 0); At(Label("Port 2"), 2, 0); At(_port2, 3, 0);
        At(Label("Expansion"), 0, 1); At(_exp, 1, 1);
        var checks = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { _four, _auto } };
        Grid.SetColumn(checks, 2); Grid.SetColumnSpan(checks, 2); Grid.SetRow(checks, 1);
        ports.Children.Add(checks);

        var players = new Grid { ColumnDefinitions = new("70,130,260,130,*"), ColumnSpacing = 6, RowSpacing = 4 };
        for (int r = 0; r < InputMap.Players + 2; r++) players.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        void P(Control c, int col, int row) { Grid.SetColumn(c, col); Grid.SetRow(c, row); players.Children.Add(c); }
        P(Label("Keyboard"), 1, 0); P(Label("Controller"), 2, 0);
        var nowDriven = Label("Now driven by");
        ToolTip.SetTip(nowDriven, "The device this player answers to right now.");
        P(nowDriven, 4, 0);
        for (int p = 0; p < InputMap.Players; p++)
        {
            int pl = p;
            P(Label("Player " + (p + 1)), 0, p + 1);
            _kb[p] = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = new[] { "None", "Keyboard 1", "Keyboard 2" } };
            ToolTip.SetTip(_kb[p], "The key set this player uses. Profiles 1 and 2 can be shared by players.");
            _kb[p].SelectionChanged += (_, _) => { if (_loading || _kb[pl].SelectedIndex < 0) return; _ed.Map.Player[pl].Keyboard = _kb[pl].SelectedIndex; Changed(); };
            _pad[p] = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            ToolTip.SetTip(_pad[p], "Any unassigned controller: the next free one. Pick one to keep it on this player.");
            _pad[p].SelectionChanged += (_, _) =>
            {
                if (_loading || _pad[pl].SelectedItem is not ControllersEditor.DevItem it) return;
                _ed.SetController(pl, it);
                Changed();
            };
            _detect[p] = new Button { Content = "Press a button…", HorizontalAlignment = HorizontalAlignment.Stretch };
            ToolTip.SetTip(_detect[p], "Then press a button on the controller this player should use. Esc cancels.");
            _detect[p].Click += (_, _) => StartDetect(pl);
            _now[p] = new Border { Padding = new Thickness(4, 2), Child = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis } };
            P(_kb[p], 1, p + 1); P(_pad[p], 2, p + 1); P(_detect[p], 3, p + 1); P(_now[p], 4, p + 1);
        }
        for (int p = 1; p <= InputMap.Players; p++) { _swapA.Items.Add(p.ToString(CultureInfo.InvariantCulture)); _swapB.Items.Add(p.ToString(CultureInfo.InvariantCulture)); }
        _swapA.SelectedIndex = 0; _swapB.SelectedIndex = 1;
        var swap = new Button { Content = "Swap" };
        ToolTip.SetTip(_swapA, "The first player of the two to swap.");
        ToolTip.SetTip(_swapB, "The second player of the two to swap.");
        ToolTip.SetTip(swap, "Swap the two players' devices and controller bindings.");
        swap.Click += (_, _) => SwapPlayers(_swapA.SelectedIndex, _swapB.SelectedIndex);
        var swapRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { Label("Swap player"), _swapA, Label("with"), _swapB, swap, new TextBlock { Text = "(devices and controller bindings change places)", Foreground = B(Brand.Dim), VerticalAlignment = VerticalAlignment.Center } },
        };
        Grid.SetRow(swapRow, InputMap.Players + 1); Grid.SetColumnSpan(swapRow, 5);
        players.Children.Add(swapRow);

        var identify = new Button { Content = "Identify (rumble)" };
        ToolTip.SetTip(identify, "Make the selected controller rumble.");
        identify.Click += (_, _) => Identify();
        ToolTip.SetTip(_background, "Controllers still drive the game while another window has the focus; the keyboard and mouse never do.");
        ToolTip.SetTip(_playerLights, "A PlayStation controller's light bar takes its player's colour.");
        _background.IsCheckedChanged += (_, _) => { if (!_loading) { _ed.Map.BackgroundControllers = _background.IsChecked == true; Changed(); } };
        _playerLights.IsCheckedChanged += (_, _) => { if (!_loading) { _ed.Map.PlayerLights = _playerLights.IsChecked == true; Changed(); } };
        var head = DeviceRow("Device", "Drives", "Pressed", null, header: true);
        var list = new Border
        {
            BorderBrush = B(Brand.Rim), BorderThickness = new Thickness(1), Background = B(Brand.Void), Height = 170,
            Child = new DockPanel { Children = { Docked(head, Avalonia.Controls.Dock.Top), new ScrollViewer { Content = _devRows } } },
        };
        var devs = new StackPanel { Spacing = 6, Children = { list, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { identify, new StackPanel { Children = { _background, _playerLights } } } } } };
        return new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(8),
                Children = { Group("Console ports", ports), Group("Players: which device drives each player", players), Group("Devices: press a button and watch its row light up", devs) },
            },
        };
    }

    static Control Docked(Control c, Avalonia.Controls.Dock d) { DockPanel.SetDock(c, d); return c; }

    Grid DeviceRow(string a, string b, string c, PadDevice? d, bool header = false)
    {
        var g = new Grid { ColumnDefinitions = new("330,110,*"), Background = header ? B(Brand.Night) : Brushes.Transparent, Tag = d };
        string[] texts = [a, b, c];
        string[] tips = ["Each controller, keyboard and mouse that is connected.", "The player the device drives now.", "The buttons held on it now: press one to find its row."];
        for (int i = 0; i < 3; i++)
        {
            var t = new TextBlock { Text = texts[i], Margin = new Thickness(6, 3), TextTrimming = TextTrimming.CharacterEllipsis, Foreground = B(header ? Brand.Dim : Brand.Ink) };
            if (header) ToolTip.SetTip(t, tips[i]);
            Grid.SetColumn(t, i);
            g.Children.Add(t);
        }
        if (!header) g.PointerPressed += (_, _) => { _selectedDev = d; foreach (var r in _devRows.Children.OfType<Grid>()) r.Background = r == g ? B(Brand.Rim) : Brushes.Transparent; };
        return g;
    }

    void Identify()
    {
        if (_selectedDev is not { } d) { _status.Text = "Select a controller in the list first."; return; }
        if (!_pads.Rumble(d, 0.6f, 0.6f)) { _status.Text = "That controller cannot rumble; press a button on it and watch the list instead."; return; }
        _status.Text = d.Name + " rumbles.";
        DispatcherTimer.RunOnce(() => _pads.Rumble(d, 0, 0), TimeSpan.FromMilliseconds(400));
    }

    void RebuildDeviceCombos()
    {
        var devs = _pads.Connected;
        bool was = _loading;
        _loading = true;
        for (int p = 0; p < InputMap.Players; p++)
        {
            var items = _ed.ControllerChoices(p, devs, out int sel);
            _pad[p].ItemsSource = items;
            _pad[p].SelectedIndex = sel;
        }
        _loading = was;
        _devRows.Children.Clear();
        _devRows.Children.Add(DeviceRow("Keyboard", "", "", null));
        _devRows.Children.Add(DeviceRow("Mouse buttons", "", "", null));
        foreach (var d in devs) _devRows.Children.Add(DeviceRow(d.Name, "", "", d));
        if (devs.Length == 0) _devRows.Children.Add(DeviceRow("(no controllers connected)", "", "", null));
        _devVersion = _pads.Version;
        RefreshConflicts();
    }

    void SwapPlayers(int a, int b)
    {
        if (a == b || a < 0 || b < 0) return;
        _status.Text = _ed.SwapPlayers(_pads.Connected, a, b);
        LoadAll();
        Changed();
    }

    // ================================================================ buttons tab
    Control BuildButtonsTab()
    {
        for (int p = 1; p <= InputMap.Players; p++) _player.Items.Add("Player " + p);
        _player.SelectedIndex = 0;
        _player.SelectionChanged += (_, _) => { EndCapture(); RefreshBindings(); };
        _console.SelectionChanged += (_, _) => { EndCapture(); RefreshBindings(); };
        ToolTip.SetTip(_player, "The player whose buttons are shown.");
        ToolTip.SetTip(_console, "The console whose buttons are shown: each family of consoles has its own bindings.");
        ToolTip.SetTip(_resetKb, "Put the keys of this player's keyboard profile back to the defaults; players who share it change too.");
        ToolTip.SetTip(_resetPad, "Put this player's controller buttons back to the defaults.");
        ToolTip.SetTip(_threshold, "How far a stick must move before it counts (5-95%).");
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Label("Player"), _player, Label("Console"), _console, _kbInfo } };
        var table = new Grid { ColumnDefinitions = new("110,150,150,150,150,60"), ColumnSpacing = 4, RowSpacing = 2 };
        table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        void T(Control c, int col, int row) { Grid.SetColumn(c, col); Grid.SetRow(c, row); table.Children.Add(c); }
        T(Label("Button"), 0, 0);
        for (int c = 0; c < 4; c++) { _colHead[c] = Label(""); T(_colHead[c], c + 1, 0); }
        T(Label("Live"), 5, 0);
        for (int b = 0; b < ControllersEditor.ShownRows; b++)
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _rowNames[b] = Label("");
            T(_rowNames[b], 0, b + 1);
            for (int c = 0; c < 4; c++)
            {
                int row = b, col = c;
                var btn = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(4, 2) };
                ToolTip.SetTip(btn, "Click, then press the key or button for this action.");
                btn.Click += (_, _) => { if (RowAction(row) >= 0) StartCapture(btn, _ed.ButtonTarget(Player, RowAction(row), col)); };
                _bindBtn[b, c] = btn;
                T(btn, c + 1, b + 1);
            }
            _lights[b] = new Border { BorderBrush = B(Brand.Edge), BorderThickness = new Thickness(1), Margin = new Thickness(0, 2), Child = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            T(_lights[b], 5, b + 1);
        }
        _resetKb.Click += (_, _) => { if (_ed.Map.Player[Player].Keyboard == 0) return; _status.Text = _ed.ResetKeyboard(Player); Changed(); };
        _resetPad.Click += (_, _) => { _status.Text = _ed.ResetPad(Player); Changed(); };
        _threshold.ValueChanged += (_, _) => { if (!_loading && _threshold.Value is decimal v) { _ed.DeadZonePercent = (int)v; Changed(); } };
        _diagram.ButtonActivated += StartDiagramCapture;
        var resets = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _resetKb, _resetPad, Label("Stick deadzone"), _threshold, Label("%") } };
        var help = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Foreground = B(Brand.Dim),
            Text = "Click a binding (or a button on the drawing: the key or controller button you press next goes to the keyboard or controller column), " +
                   "then press the key, controller button, trigger or stick direction. For a mouse button, click it on the binding itself. " +
                   "Esc cancels, Delete clears. Keyboard columns edit the player's keyboard profile (two players can share the keyboard with profiles 1 and 2); " +
                   "controller columns apply to whichever controller drives the player. Controller buttons are named as on the player's controller (Cross, A, B…) and stored by position, so they carry over to any pad.",
        };
        return new ScrollViewer { Content = new StackPanel { Margin = new Thickness(8), Spacing = 8, Children = { top, table, _diagram, resets, help } } };
    }

    void RefreshBindings()
    {
        int p = Player;
        var pl = _ed.Map.Player[p];
        int k = pl.Keyboard;
        for (int c = 0; c < 4; c++) _colHead[c].Text = _ed.ColumnHead(p, c);
        var (info, tip) = _ed.KeyboardInfo(p);
        _kbInfo.Text = info;
        ToolTip.SetTip(_kbInfo, tip);
        _resetKb.Content = ControllersEditor.ResetKeyboardText(k);
        _resetKb.IsEnabled = k > 0;
        var family = _ed.PlayerFamily(p, _pads.Connected);
        var names = ControllersEditor.DiagramNames(ShownConsole);
        // two columns of boxes: a controller with many buttons (the Jissen Mahjong controller's 21) gets a taller drawing
        _diagram.Height = Math.Max(BindingDiagramView.DesignHeight, (names.Length + 1) / 2 * (BindingDiagramView.BoxH + BindingDiagramView.Gap) + 8);
        _diagram.SetButtons(ShownConsole, names);
        var (shortText, full) = _ed.DiagramTexts(p, ShownConsole, family);
        _diagram.SetBindings(shortText, full);
        for (int b = 0; b < ControllersEditor.ShownRows; b++)
        {
            int action = RowAction(b);
            _rowNames[b].Text = action < 0 ? "" : InputMap.ButtonLabel((NesButton)action, ShownConsole);
            _rowNames[b].IsVisible = action >= 0;
            _lights[b].IsVisible = action >= 0;
            for (int c = 0; c < 4; c++)
            {
                var btn = _bindBtn[b, c];
                btn.IsVisible = action >= 0;
                if (btn == _capButton || action < 0) continue;
                btn.IsEnabled = c >= 2 || k > 0;
                btn.Content = _ed.BindingText(p, action, c, family, out bool none);
                btn.Foreground = B(none ? Brand.Dim : Brand.Ink);
            }
        }
    }

    // ================================================================ hotkeys tab
    Control BuildHotkeysTab()
    {
        foreach (var c in new[] { _upperRole, _lowerRole }) c.ItemsSource = ControllersEditor.RoleNames;
        ToolTip.SetTip(_upperRole, "What LB / RB do where the game's pad has no such button. A hotkey or game button on them wins.");
        ToolTip.SetTip(_lowerRole, "What LT / RT do where the game's pad has no such button. A hotkey or game button on them wins.");
        _upperRole.SelectionChanged += (_, _) => { if (!_loading && _upperRole.SelectedIndex >= 0) { _ed.Map.UpperShoulders = (ShoulderRole)_upperRole.SelectedIndex; Changed(); } };
        _lowerRole.SelectionChanged += (_, _) => { if (!_loading && _lowerRole.SelectedIndex >= 0) { _ed.Map.LowerShoulders = (ShoulderRole)_lowerRole.SelectedIndex; Changed(); } };
        var grid = new Grid { ColumnDefinitions = new("250,260,260"), ColumnSpacing = 6, RowSpacing = 3 };
        void G(Control c, int col, int row) { while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); Grid.SetColumn(c, col); Grid.SetRow(c, row); grid.Children.Add(c); }
        G(Label("LB / RB on consoles without them"), 0, 0); G(_upperRole, 1, 0);
        G(Label("LT / RT on consoles without them"), 0, 1); G(_lowerRole, 1, 1);
        for (int h = 0; h < InputMap.HotkeyCount; h++)
        {
            G(Label(InputMap.HotkeyName((Hotkey)h)), 0, h + 2);
            for (int s = 0; s < 2; s++)
            {
                int row = h, slot = s;
                var btn = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(4, 2) };
                ToolTip.SetTip(btn, "Click, then press the key or button for this action.");
                btn.Click += (_, _) => StartCapture(btn, new BindTarget(BindTarget.HotkeyTable, row, slot));
                _hotBtn[h, s] = btn;
                G(btn, s + 1, h + 2);
            }
        }
        var reset = new Button { Content = "Reset hotkeys to defaults" };
        ToolTip.SetTip(reset, "Put every hotkey back to its default keys and buttons.");
        reset.Click += (_, _) => { _status.Text = _ed.ResetHotkeys(); Changed(); };
        var help = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Foreground = B(Brand.Dim), VerticalAlignment = VerticalAlignment.Center,
            Text = "Keys may use Ctrl / Alt / Shift. Controller hotkeys may be a combination: hold the first button, press the second (e.g. Back + RB). " +
                   "Held hotkeys act while held; the others fire on press.",
        };
        var foot = new DockPanel { Margin = new Thickness(8), Children = { Docked(reset, Avalonia.Controls.Dock.Left), help } };
        reset.Margin = new Thickness(0, 0, 8, 0);
        return new DockPanel { Children = { Docked(foot, Avalonia.Controls.Dock.Bottom), new ScrollViewer { Content = new Border { Padding = new Thickness(8), Child = grid } } } };
    }

    void RefreshHotkeys()
    {
        for (int h = 0; h < InputMap.HotkeyCount; h++)
            for (int s = 0; s < 2; s++)
            {
                if (_hotBtn[h, s] == _capButton) continue;
                _hotBtn[h, s].Content = _ed.HotkeyText(h, s, out bool none);
                _hotBtn[h, s].Foreground = B(none ? Brand.Dim : Brand.Ink);
            }
    }

    // ================================================================ common
    void LoadAll()
    {
        _loading = true;
        var c = _ed.Config;
        _port1.SelectedIndex = (int)c.Port1; _port2.SelectedIndex = (int)c.Port2;
        _exp.SelectedIndex = Math.Max(0, Array.FindIndex(InputSetup.ExpansionNames, e => e.Device == c.Expansion));
        _four.IsChecked = c.FourScore; _port1.IsEnabled = _port2.IsEnabled = !c.FourScore; _auto.IsChecked = _ed.AutoDevices;
        for (int p = 0; p < InputMap.Players; p++) _kb[p].SelectedIndex = Math.Clamp(_ed.Map.Player[p].Keyboard, 0, 2);
        _background.IsChecked = _ed.Map.BackgroundControllers;
        _playerLights.IsChecked = _ed.Map.PlayerLights;
        _upperRole.SelectedIndex = (int)_ed.Map.UpperShoulders;
        _lowerRole.SelectedIndex = (int)_ed.Map.LowerShoulders;
        _threshold.Value = _ed.DeadZonePercent;
        _loading = false;
        RebuildDeviceCombos();
        RefreshBindings();
        RefreshHotkeys();
        RefreshConflicts();
    }

    void Changed()
    {
        _liveRes = null;
        RefreshBindings();
        RefreshHotkeys();
        RefreshConflicts();
    }

    void RefreshConflicts() => _conflicts.Text = _ed.ConflictText(_pads.Connected);

    ulong[] PadMasks()
    {
        var m = _ed.PadMasks(_pads, out var devs);
        _maskDevs = devs;
        return m;
    }

    void StartCapture(Button b, BindTarget t)
    {
        if (Environment.TickCount64 < _ignoreClickUntil) return;
        EndCapture();
        if (t.IsKeyboard && _ed.Map.Player[Player].Keyboard == 0) return;
        var mode = t.IsHotkey ? CaptureTracker.Mode.Hotkey : t.IsKeyboard ? CaptureTracker.Mode.Keyboard : CaptureTracker.Mode.Pad;
        _cap = new CaptureTracker(mode, _keys, PadMasks());
        _capDevs = _maskDevs;
        _capTarget = t;
        _capButton = b;
        b.Content = mode switch { CaptureTracker.Mode.Keyboard => "Press a key…", CaptureTracker.Mode.Pad => "Press a button / stick…", _ => "Press a key or button…" };
        b.Background = B(Waiting);
        _tabs.Focus(); // keep Space / Enter from clicking the button again
        _status.Foreground = B(Brand.Ink);
        _status.Text = "Waiting for input for " + t.Describe() + " - Esc cancels, Delete clears.";
    }

    void StartDetect(int p)
    {
        EndCapture();
        _cap = new CaptureTracker(CaptureTracker.Mode.AnyDevice, _keys, PadMasks());
        _capDevs = _maskDevs;
        _detectPlayer = p;
        _capButton = _detect[p];
        _detect[p].Content = "Waiting…";
        _detect[p].Background = B(Waiting);
        _tabs.Focus();
        _status.Foreground = B(Brand.Ink);
        _status.Text = $"Press a button on the controller (or a key on the keyboard) for player {p + 1} - Esc cancels.";
    }

    void EndCapture()
    {
        _capButton?.ClearValue(BackgroundProperty);
        if (_detectPlayer >= 0) _detect[_detectPlayer].Content = "Press a button…";
        _cap = null; _capButton = null; _detectPlayer = -1; _capDiagram = -1;
        _diagram.Capturing = -1;
        RefreshBindings();
        RefreshHotkeys();
    }

    void FinishCapture()
    {
        var cap = _cap!;
        var st = cap.Result;
        if (cap.Bind.IsMouse) _ignoreClickUntil = Environment.TickCount64 + 500; // the click that bound it must not restart capture
        if (_detectPlayer >= 0)
        {
            int p = _detectPlayer;
            if (st == CaptureTracker.State.Done)
            {
                string t = _ed.AssignDetected(p, cap, _capDevs);
                if (t.Length > 0) _status.Text = t;
                _status.Foreground = B(Brand.Ink);
            }
            else _status.Text = "Cancelled.";
            EndCapture();
            LoadAll();
            return;
        }
        var target = _capTarget;
        if (_capDiagram >= 0)
        {
            var dt = _ed.DiagramTarget(cap, Player, ShownConsole, _capDiagram, out string why);
            if (dt == null) { _status.Text = why; EndCapture(); Changed(); return; }
            target = dt.Value;
        }
        _status.Text = _ed.Store(cap, target, _capDevs, out bool warn);
        if (st == CaptureTracker.State.Done) _status.Foreground = B(warn ? Brand.Amber : Brand.Ink);
        EndCapture();
        Changed();
    }

    void StartDiagramCapture(int row)
    {
        if (Environment.TickCount64 < _ignoreClickUntil || RowAction(row) < 0) return;
        EndCapture();
        bool keys = _ed.Map.Player[Player].Keyboard > 0;
        _cap = new CaptureTracker(keys ? CaptureTracker.Mode.AnyDevice : CaptureTracker.Mode.Pad, _keys, PadMasks());
        _capDevs = _maskDevs;
        _capTarget = _ed.ButtonTarget(Player, RowAction(row), keys ? 0 : 2);
        _capDiagram = row;
        _diagram.Capturing = row;
        _status.Foreground = B(Brand.Ink);
        _status.Text = $"Player {Player + 1}: press a {(keys ? "key or a " : "")}controller button for {InputMap.ButtonLabel((NesButton)RowAction(row), ShownConsole)} - Esc cancels, Delete clears.";
    }

    // ================================================================ keys and the live view
    /// <summary>The Keyboard tab: the machine's keyboard with the PC keys of each key, and Reset all.</summary>
    Control BuildKeyboardTab(InputKeyboard keyboard, KeyboardBindings? bindings, ConsoleSystem console)
    {
        _kbView = new KeyboardBindingView(new KeyboardBindingEditor(keyboard, bindings)) { Height = 520 };
        _kbView.Status += t => _status.Text = t;
        var reset = new Button { Content = ControllersEditor.ResetComputerKeyboardText };
        ToolTip.SetTip(reset, KeyboardBindingEditor.ResetTip);
        reset.Click += (_, _) => { _status.Text = _kbView.Editor.ResetAll(); _kbView.InvalidateVisual(); };
        var page = new StackPanel { Margin = new Thickness(10), Spacing = 8 };
        page.Children.Add(new TextBlock { Text = KeyboardBindingEditor.Help(console), TextWrapping = TextWrapping.Wrap });
        page.Children.Add(_kbView);
        page.Children.Add(reset);
        return page;
    }

    KeyboardBindingView? _kbView;

    /// <summary>The Keyboard tab's bindings as edited, or null when the window has no Keyboard tab.</summary>
    public KeyboardBindings? KeyboardBindings => _kbView?.Editor.Bindings;

    void OnKey(object? sender, KeyEventArgs e)
    {
        if (_kbView?.Editor.Waiting != null && _kbView.TakeKey(e.Key == Key.Escape, AvaloniaKeys.ToHid(e.PhysicalKey))) { e.Handled = true; return; } // the keyboard tab waits for a key
        _keys.Set(AvaloniaKeys.ToVk(e.Key, e.PhysicalKey), AvaloniaKeys.ToHid(e.PhysicalKey), true);
        if (_cap != null) { e.Handled = true; Tick(); } // every key goes to the capture
    }

    void OnKeyUp(object? sender, KeyEventArgs e)
    {
        _keys.Set(AvaloniaKeys.ToVk(e.Key, e.PhysicalKey), AvaloniaKeys.ToHid(e.PhysicalKey), false);
        if (_cap != null) { e.Handled = true; Tick(); }
    }

    void Mouse(PointerPointProperties p)
    {
        _keys.SetMouse(Vk.LButton, p.IsLeftButtonPressed);
        _keys.SetMouse(Vk.RButton, p.IsRightButtonPressed);
        _keys.SetMouse(Vk.MButton, p.IsMiddleButtonPressed);
        _keys.SetMouse(Vk.XButton1, p.IsXButton1Pressed);
        _keys.SetMouse(Vk.XButton2, p.IsXButton2Pressed);
    }

    /// <summary>One look at the keys and controllers: feeds a capture, follows hot-plugging and lights the live views.</summary>
    public void Tick()
    {
        var masks = PadMasks();
        var devs = _maskDevs;
        if (_cap != null)
        {
            bool over = _capButton?.IsPointerOver == true;
            if (_cap.Feed(_keys, masks, over) != CaptureTracker.State.Pending) { _capDevs = devs; FinishCapture(); }
        }
        if (_pads.Version != _devVersion) RebuildDeviceCombos();
        if (_tabs.SelectedIndex == 0) UpdatePlayersLive(devs, masks);
        else if (_tabs.SelectedIndex == 1) UpdateLights(devs, masks);
    }

    void UpdatePlayersLive(PadDevice[] devs, ulong[] masks)
    {
        var (rows, players) = _ed.Live(devs, masks, IsActive || TestKeysLive ? _keys : null);
        int i = 0;
        foreach (var g in _devRows.Children.OfType<Grid>())
        {
            var row = i < rows.Count ? rows[i] : default;
            i++;
            if (row.Device == null) continue;
            ((TextBlock)g.Children[1]).Text = row.Drives;
            ((TextBlock)g.Children[2]).Text = row.Pressed;
            if (g.Tag != _selectedDev || g.Tag == null) g.Background = row.Pressed.Length > 0 ? B(Lit) : Brushes.Transparent;
        }
        for (int p = 0; p < InputMap.Players; p++)
        {
            ((TextBlock)_now[p].Child!).Text = players[p].Text;
            _now[p].Background = B(players[p].Lit ? Lit : Brand.Night);
        }
    }

    void UpdateLights(PadDevice[] devs, ulong[] masks)
    {
        _liveRes ??= new InputResolver(_ed.Map);
        int p = Player;
        var assign = _ed.Assign(devs);
        ulong m = 0;
        foreach (int i in assign[p]) m |= masks[i];
        long v = _cap != null ? 0 : _liveRes.ResolveRows(p, IsActive || TestKeysLive ? _keys : null, m, false, ShownConsole);
        for (int b = 0; b < ControllersEditor.ShownRows; b++)
        {
            int action = RowAction(b);
            bool on = action >= 0 && (v >> action & 1) != 0;
            _lights[b].Background = B(on ? Lit : Brand.Raised);
            ((TextBlock)_lights[b].Child!).Text = on ? "ON" : "";
        }
        _diagram.Held = TestHeld ?? ControllersEditor.DiagramHeld(ShownConsole, v);
    }

    // ================================================================ selftest hooks
    internal bool TestKeysLive;
    internal uint? TestHeld;
    internal void TestSelectTab(int i) => _tabs.SelectedIndex = i;
    internal KeyboardBindingView? TestKeyboardView => _kbView;
    internal string SelectedTabName => (_tabs.SelectedItem as TabItem)?.Header as string ?? "";
    internal void TestShowConsole(ConsoleSystem s) => _console.SelectedIndex = Math.Max(0, Array.FindIndex(ControllersEditor.Consoles, c => c.System == s));
    internal void TestSelectPlayer(int p) => _player.SelectedIndex = p;
    internal Button TestBindButton(int row, int col) => _bindBtn[row, col];
    internal string TestBindText(int row, int col) => _bindBtn[row, col].Content as string ?? "";
    internal string TestHotkeyText(int h, int slot) => _hotBtn[h, slot].Content as string ?? "";
    internal Button TestHotkeyButton(int h, int slot) => _hotBtn[h, slot];
    internal void TestSetBind(BindTarget t, Bind b) { InputConflicts.Table(_ed.Map, t.Table)[t.Row, t.Slot] = b; Changed(); }
    internal string TestConflictText => _conflicts.Text ?? "";
    internal string TestStatus => _status.Text ?? "";
    internal bool TestCapturing => _cap != null;
    internal BindingDiagramView TestDiagram => _diagram;
    internal void TestDiagramClick(int row) => StartDiagramCapture(row);
    internal KeyState TestKeys => _keys;
    internal void TestOk() { Accepted = true; Close(); }
    internal void TestSwap(int a, int b) => SwapPlayers(a, b);
    internal string TestNowDriven(int p) => ((TextBlock)_now[p].Child!).Text ?? "";
    internal IEnumerable<string> TestDeviceRows => _devRows.Children.OfType<Grid>().Select(g => ((TextBlock)g.Children[0]).Text ?? "");
    internal void TestPort(int port, PortDevice d) => (port == 0 ? _port1 : _port2).SelectedIndex = (int)d;
}
