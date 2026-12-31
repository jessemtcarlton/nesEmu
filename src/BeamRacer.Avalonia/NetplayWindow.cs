using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NesCore;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Netplay &gt; Host game / Join game, as the Windows app's dialog (the shared <see cref="NetplayDialog"/> texts and choices): the
/// host's port, players, netcode, input delay, speed and the offer to send the game, with Turn away waiting players; a joiner's
/// address. Start / Connect runs the session's handshake here and closes the window once the game runs; Cancel stops it.
/// </summary>
sealed class NetplayWindow : Window
{
    readonly AppCommands _c;
    readonly bool _host, _canSend;
    readonly TextBox _addr = new() { Width = 220 };
    readonly NumericUpDown _port = new() { Width = 140, Minimum = 1, Maximum = 65535, Value = NetplaySession.DefaultPort, FormatString = "0", Increment = 1 };
    readonly ComboBox _players = new() { Width = 320 }, _mode = new() { Width = 320 }, _delay = new() { Width = 220 };
    readonly AutoCompleteBox _speed = new() { Width = 140, FilterMode = AutoCompleteFilterMode.None, MinimumPrefixLength = 0 };
    readonly CheckBox _share = new() { Content = new TextBlock { Text = NetplayDialog.ShareText, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 } };
    readonly TextBlock _status = new() { Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Cyan)), TextWrapping = TextWrapping.Wrap, MaxWidth = 460, MinHeight = 40 };
    readonly Button _go, _cancel = new() { Content = "Cancel", MinWidth = 85 }, _turnAway = new() { Content = "Turn away waiting players", IsEnabled = false };
    CancellationTokenSource? _cts;
    NetplaySession? _lobby;
    bool _busy;

    public NetplayWindow(AppCommands c, bool host, bool canSend)
    {
        _c = c;
        _host = host;
        _canSend = canSend;
        Title = host ? "Host netplay game" : "Join netplay game";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        _go = new Button { Content = host ? "Start" : "Connect", IsDefault = true, MinWidth = 85 };
        _addr.Text = c.LastNetplayAddress;
        _players.ItemsSource = NetplayDialog.PlayerChoices;
        _players.SelectedIndex = Math.Clamp(c.LastNetplayPlayers, 0, NetplayDialog.PlayerChoices.Length - 1);
        _mode.ItemsSource = NetplayDialog.ModeChoices;
        _mode.SelectedIndex = Math.Clamp(c.LastNetplayMode, 0, 2);
        var delays = NetplayDialog.DelayChoices();
        _delay.ItemsSource = delays;
        _delay.SelectedIndex = Math.Clamp(c.LastNetplayDelay, 0, delays.Length - 1);
        _speed.ItemsSource = NetplayDialog.SpeedChoices();
        _speed.Text = c.LastNetplaySpeed;
        ToolTip.SetTip(_addr, NetplayDialog.AddressTip);
        ToolTip.SetTip(_port, NetplayDialog.PortTip);
        ToolTip.SetTip(_players, NetplayDialog.PlayersTip);
        ToolTip.SetTip(_mode, NetplayDialog.ModeTip);
        ToolTip.SetTip(_delay, NetplayDialog.DelayTip);
        ToolTip.SetTip(_speed, NetplayDialog.SpeedTip);
        ToolTip.SetTip(_share, NetplayDialog.ShareTip);
        ToolTip.SetTip(_turnAway, NetplayDialog.TurnAwayTip);
        ToolTip.SetTip(_go, NetplayDialog.GoTip(host));
        ToolTip.SetTip(_cancel, NetplayDialog.CancelTip(host));

        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 8, MaxWidth = 500 };
        panel.Children.Add(new TextBlock { Text = NetplayDialog.Intro(host), TextWrapping = TextWrapping.Wrap, MaxWidth = 460 });
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        int row = 0;
        void Row(string label, Control field)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 6) };
            Grid.SetRow(l, row);
            Grid.SetRow(field, row);
            Grid.SetColumn(field, 1);
            field.Margin = new Thickness(0, 0, 0, 6);
            field.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(l);
            grid.Children.Add(field);
            row++;
        }
        if (host)
        {
            Row("UDP port", _port);
            Row("Players", _players);
            Row("Netcode", _mode);
            Row("Input delay", _delay);
            Row("Speed", _speed);
        }
        else Row("Host address", _addr);
        panel.Children.Add(grid);
        if (host && canSend) panel.Children.Add(_share);
        panel.Children.Add(_status);
        var buttons = new DockPanel();
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(_go);
        right.Children.Add(_cancel);
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(right);
        if (host) buttons.Children.Add(_turnAway);
        panel.Children.Add(buttons);
        Content = panel;

        _turnAway.Click += (_, _) => _lobby?.TurnAwayWaiting();
        _cancel.Click += (_, _) => { if (_busy) _cts?.Cancel(); else Close(false); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { if (_busy) _cts?.Cancel(); else Close(false); e.Handled = true; } };
        Closing += (_, _) => { if (_busy) _cts?.Cancel(); };
        _go.Click += async (_, _) => await Go().ConfigureAwait(true);
        Opened += (_, _) => { if (host) _port.Focus(); else _addr.Focus(); };
    }

    internal string StatusText => _status.Text ?? "";
    internal AutoCompleteBox SpeedBox => _speed;
    internal NumericUpDown PortBox => _port;
    internal TextBox AddressBox => _addr;
    internal bool Busy => _busy;
    /// <summary>The selftest's answers to the joiner's questions (null: ask the user).</summary>
    internal Func<string, bool>? TestAnswer { get; set; }

    void Enable(bool on)
    {
        _go.IsEnabled = _addr.IsEnabled = _port.IsEnabled = _players.IsEnabled = _mode.IsEnabled = _delay.IsEnabled = _speed.IsEnabled = _share.IsEnabled = on;
    }

    void Say(string s)
    {
        // the host also sees who is waiting and what for (NetplaySession.LobbyPlayers)
        var waiting = _lobby?.LobbyPlayers is { Count: > 0 } lp ? "\n" + string.Join("; ", lp) : "";
        Dispatcher.UIThread.Post(() => { _status.Text = s + waiting; _turnAway.IsEnabled = waiting.Length > 0; });
    }

    Task<bool> Ask(string text, string title)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(async () =>
        {
            if (TestAnswer != null) { tcs.TrySetResult(TestAnswer(text)); return; }
            tcs.TrySetResult(await Dialogs.Ask(this, title, text, "Yes").ConfigureAwait(true));
        });
        return tcs.Task;
    }

    /// <summary>Start (host) or Connect (join): runs until the session is up (closes the window with true), cancelled or refused.</summary>
    internal async Task Go()
    {
        if (_busy) return;
        var h = _c.Session.Host;
        int pct = 100;
        if (_host && NetplayDialog.ParseSpeed(_speed.Text, h.Hardcore, out pct) is { } speedError) { _status.Text = speedError; return; }
        _busy = true;
        Enable(false);
        _cts = new CancellationTokenSource();
        try
        {
            if (_host)
            {
                _c.LastNetplayDelay = _delay.SelectedIndex;
                _c.LastNetplayMode = _mode.SelectedIndex;
                _c.LastNetplayPlayers = _players.SelectedIndex;
                _c.LastNetplaySpeed = pct + "%";
                var game = h.CreateHostGame(_canSend && _share.IsChecked == true, _c.NetplayDat);
                Say(NetplayDialog.Announcing(game));
                await h.StartNetplayHostAsync((int)(_port.Value ?? NetplaySession.DefaultPort), _delay.SelectedIndex - 1, NetplayDialog.RollbackWindow(_mode.SelectedIndex),
                    _players.SelectedIndex + 2, "Host", Say, _cts.Token, pct, game, s => _lobby = s).ConfigureAwait(true);
            }
            else
            {
                _c.LastNetplayAddress = _addr.Text ?? "";
                await h.StartNetplayJoinAsync(_addr.Text ?? "", "Guest", Say, _cts.Token, _c.JoinProvider(Ask)).ConfigureAwait(true);
            }
            _busy = false;
            Close(true);
        }
        catch (OperationCanceledException)
        {
            _busy = false;
            Close(false);
        }
        catch (Exception e) when (e is NetplayException or IOException or System.Net.Sockets.SocketException or InvalidDataException or InvalidOperationException or ArgumentException or FormatException)
        {
            _busy = false;
            Enable(true);
            _status.Text = e.Message;
        }
    }
}

/// <summary>Netplay &gt; Statistics: the shared lines, four times a second.</summary>
sealed class NetplayStatsWindow : Window
{
    readonly TextBlock _text = new() { FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"), Margin = new Thickness(10) };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public NetplayStatsWindow(NesEmu.EmulatorHost host)
    {
        Title = "Netplay statistics";
        Width = 420;
        Height = 300;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        Content = _text;
        void Update() => _text.Text = NetplayDialog.Statistics(host.Netplay, host.Nes.Region);
        Update();
        _timer.Tick += (_, _) => Update();
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }

    internal string Text => _text.Text ?? "";
}
