using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Text;
using Android.Views;
using NesAndroid.Debug;
using NesCore;
using System.Globalization;

namespace NesAndroid;

/// <summary>Netplay (rollback over UDP, 2-5 players): host a game (shows this device's IP addresses and port) or join one (host:port).
/// The same ROM must be loaded on every side. While connected it shows live ping / delay / rollback statistics.</summary>
[Activity(Label = "Netplay", Theme = "@style/BeamRacer",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class NetplayActivity : Activity
{
    const string Prefs = "nesemu", PrefAddr = "netplay_addr", PrefPort = "netplay_port", PrefDelay = "netplay_delay2", PrefHostMode = "netplay_host", PrefMode = "netplay_mode", PrefPlayers = "netplay_players", PrefSpeed = "netplay_speed";
    static readonly int[] Speeds = { 50, 75, 100, 125, 150, 200, 250, 300 };
    int _speed = 100; // session speed percent (host)
    bool _host = true, _busy;
    int _delay = -1; // -1 = auto, else 0-8 frames
    int _mode; // 0 = rollback (default window), 1 = deep rollback, 2 = delay-based lockstep
    int _players = 2;
    readonly Handler _tick = new(Looper.MainLooper!);
    bool _destroyed;
    EditText _addr = null!, _port = null!;
    TextView _status = null!, _info = null!;
    Button _hostBtn = null!, _joinBtn = null!, _delayBtn = null!, _modeBtn = null!, _playersBtn = null!, _speedBtn = null!, _go = null!, _disc = null!, _turnAway = null!;
    string _said = "";
    CancellationTokenSource? _cts;

    protected override void AttachBaseContext(Android.Content.Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var prefs = GetSharedPreferences(Prefs, FileCreationMode.Private)!;
        _host = prefs.GetBoolean(PrefHostMode, true);
        _delay = Math.Clamp(prefs.GetInt(PrefDelay, -1), -1, NetplaySession.MaxDelay);
        _mode = Math.Clamp(prefs.GetInt(PrefMode, 0), 0, 2);
        _players = Math.Clamp(prefs.GetInt(PrefPlayers, 2), 2, NetplaySession.MaxPlayers);
        _speed = Array.IndexOf(Speeds, prefs.GetInt(PrefSpeed, 100)) >= 0 ? prefs.GetInt(PrefSpeed, 100) : 100;
        float d = Resources!.DisplayMetrics!.Density;
        int p4 = (int)(4 * d), p8 = (int)(8 * d);
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(p8, p8, p8, p8);
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        frame.AddView(new ScrollView(this) { }, new FrameLayout.LayoutParams(-1, -1));
        ((ScrollView)frame.GetChildAt(0)!).AddView(root);

        var title = UiUtil.TitleText(this, "", 22);
        title.Text = "Netplay (rollback, 2-5 players)";
        root.AddView(HelpActivity.TitleRow(this, title, NesCore.Help.HelpTopics.AndroidNetplay)); // context help

        var modes = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _hostBtn = UiUtil.Btn(this, "Host");
        _joinBtn = UiUtil.Btn(this, "Join");
        _hostBtn.Click += (_, _) => { if (!_busy) { _host = true; Refresh(); } };
        _joinBtn.Click += (_, _) => { if (!_busy) { _host = false; Refresh(); } };
        modes.AddView(_hostBtn, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = p4 });
        modes.AddView(_joinBtn, new LinearLayout.LayoutParams(0, -2, 1f));
        root.AddView(modes, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p8 });

        _info = UiUtil.Mono(this, 12);
        _info.SetTextColor(UiUtil.Dim);
        _info.SetPadding(0, p8, 0, p8);
        root.AddView(_info);

        _addr = new EditText(this) { Hint = "Host address, e.g. 192.168.1.20:" + NetplaySession.DefaultPort, Text = prefs.GetString(PrefAddr, "") };
        UiUtil.StyleInput(this, _addr); // the control tokens (NesCore.Branding.ControlTokens)
        _addr.SetTextColor(UiUtil.Fg); _addr.SetHintTextColor(UiUtil.Dim);
        _addr.InputType = InputTypes.ClassText | InputTypes.TextVariationUri;
        _addr.SetSingleLine(true);
        root.AddView(_addr);

        _port = new EditText(this) { Hint = "Port", Text = prefs.GetInt(PrefPort, NetplaySession.DefaultPort).ToString(CultureInfo.InvariantCulture) };
        UiUtil.StyleInput(this, _port); // the control tokens (NesCore.Branding.ControlTokens)
        _port.SetTextColor(UiUtil.Fg); _port.SetHintTextColor(UiUtil.Dim);
        _port.InputType = InputTypes.ClassNumber;
        root.AddView(_port);

        _delayBtn = UiUtil.Btn(this, "");
        _delayBtn.Click += (_, _) => { _delay = _delay >= NetplaySession.MaxDelay ? -1 : _delay + 1; Refresh(); };
        root.AddView(_delayBtn, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });
        _modeBtn = UiUtil.Btn(this, "");
        _modeBtn.Click += (_, _) => { _mode = (_mode + 1) % 3; Refresh(); };
        root.AddView(_modeBtn, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });
        _playersBtn = UiUtil.Btn(this, "");
        _playersBtn.Click += (_, _) => { _players = _players >= NetplaySession.MaxPlayers ? 2 : _players + 1; Refresh(); };
        root.AddView(_playersBtn, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });
        _speedBtn = UiUtil.Btn(this, "");
        _speedBtn.Click += (_, _) => NextSpeed();
        root.AddView(_speedBtn, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });

        _status = UiUtil.Mono(this, 13);
        _status.SetPadding(0, p8, 0, p8);
        root.AddView(_status);

        _go = UiUtil.Btn(this, "Start");
        _go.Click += (_, _) => Go();
        root.AddView(_go, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });
        // host lobby: players who joined but are not ready yet can be turned away (their place is freed)
        _turnAway = UiUtil.Btn(this, "Turn away waiting players");
        _turnAway.Click += (_, _) => { DebugHub.Host?.NetplayLobby?.TurnAwayWaiting(); Refresh(); };
        root.AddView(_turnAway, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });
        _disc = UiUtil.Btn(this, "Disconnect");
        _disc.Click += (_, _) => { DebugHub.Host?.DisconnectNetplay(); Refresh(); };
        root.AddView(_disc, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });
        var done = UiUtil.Btn(this, "Back");
        done.Click += (_, _) => { _cts?.Cancel(); Finish(); };
        root.AddView(done, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });

        SetContentView(frame);
        Tv.Setup(this); // focus ring; on a TV landscape and overscan margins
        Refresh();
        _tick.PostDelayed(Tick, 500);
    }

    void Tick()
    {
        if (_destroyed) return;
        if (DebugHub.Host?.Netplay != null || DebugHub.Host?.NetplayLobby != null) Refresh(); // live statistics, players waiting
        _tick.PostDelayed(Tick, 500);
    }

    protected override void OnDestroy() { _destroyed = true; base.OnDestroy(); }

    void Refresh()
    {
        var h = DebugHub.Host;
        var np = h?.Netplay;
        bool connected = np != null;
        _hostBtn.Alpha = _host ? 1f : 0.8f; _joinBtn.Alpha = _host ? 0.8f : 1f; // the other choice is still tappable: kept readable
        _addr.Visibility = _host ? ViewStates.Gone : ViewStates.Visible;
        _port.Visibility = _host ? ViewStates.Visible : ViewStates.Gone;
        _delayBtn.Visibility = _modeBtn.Visibility = _playersBtn.Visibility = _host ? ViewStates.Visible : ViewStates.Gone;
        _delayBtn.Text = "Input delay: " + (_delay < 0 ? "auto (from ping)" : _delay + " frame" + (_delay != 1 ? "s" : ""));
        _modeBtn.Text = "Netcode: " + _mode switch { 0 => $"rollback (up to {NetplaySession.DefaultMaxRollback} frames)", 1 => $"deep rollback (up to {NetplaySession.MaxRollbackLimit} frames, fast devices)", _ => "delay-based lockstep" };
        _playersBtn.Text = "Players: " + _players + (_players > 4 ? " (PC Engine multitap)" : _players > 2 ? " (game must support Four Score / multitap)" : "");
        // session speed: chosen before hosting, and changed live by the host while connected; a guest sees the host's
        _speedBtn.Visibility = _host || connected ? ViewStates.Visible : ViewStates.Gone;
        _speedBtn.Enabled = !connected || np!.Role == NetplayRole.Host;
        _speedBtn.Text = "Speed: " + (connected ? np!.SpeedPercent : _speed) + "%" + (connected && np!.Role != NetplayRole.Host ? " (set by the host)" : " (every player)");
        _info.Text = _host
            ? "This device (LAN): " + (NetplayAddress.LocalAddresses() is { Count: > 0 } l ? string.Join(", ", l.Select(a => a + ":" + (_port.Text is { Length: > 0 } pt ? pt : NetplaySession.DefaultPort.ToString(CultureInfo.InvariantCulture)))) : "no network") +
              "\nFor internet play forward the UDP port on your router. Players who have the game (any dump of it) get it loaded for them, with your patch if you play one. You are player 1."
            : "The host's game is looked for in your recent games and library folders (any dump of it: header or zip do not matter) and loaded; a patch the host plays with is sent to you. Your controller becomes the player number the host assigns (2-4).";
        _go.Text = _busy ? "Cancel" : _host ? "Host game" : "Join game";
        _go.Enabled = !connected && (_busy || !_host || (h?.IsLoaded ?? false)); // a joiner gets the host's game loaded
        _disc.Visibility = connected ? ViewStates.Visible : ViewStates.Gone;
        var waiting = h?.NetplayLobby?.LobbyPlayers;
        _turnAway.Visibility = waiting is { Count: > 0 } && !connected ? ViewStates.Visible : ViewStates.Gone;
        if (!connected && _busy && _said.Length > 0) _status.Text = _said + (waiting is { Count: > 0 } ? "\n" + string.Join("\n", waiting) : "");
        if (connected) _status.Text = $"Connected: player {np!.PlayerIndex + 1} of {np.PlayerCount} vs {np.PeerName}\n" +
            $"ping {np.RttMs:0} ms, input delay {np.Delay}, speed {np.SpeedPercent}%{(np.Pal60 && h!.Nes.Region != NesCore.Region.Ntsc ? " (PAL at 60 Hz)" : "")}\n" +
            (np.MaxRollback > 0 ? $"rollback {np.RecentRollbackFrames:0.0} frames now, deepest {np.MaxRollbackFramesSeen}/{np.MaxRollback}, {np.AvgRollbackMs:0.0} ms avg\n" : "delay-based lockstep\n") +
            $"advantage {np.FrameAdvantage:+0.0;-0.0}, stalls {np.StallCount}, " + (np.DesyncFrame >= 0 ? $"DESYNC at frame {np.DesyncFrame}" : $"in sync ({np.HashesCompared} checks)");
        else if (_host && (h == null || !h.IsLoaded)) _status.Text = "Load a ROM first.";
        else if (!_busy && _status.Text == "Load a ROM first.") _status.Text = "";
    }

    /// <summary>The speed button: the next session speed (below 100% skipped in RetroAchievements hardcore); live while hosting.</summary>
    void NextSpeed()
    {
        var h = DebugHub.Host;
        var np = h?.Netplay;
        bool hardcore = (h?.Hardcore ?? false) || (np?.AnyHardcore ?? false);
        int cur = np?.SpeedPercent ?? _speed, i = Array.IndexOf(Speeds, cur);
        do i = (i + 1) % Speeds.Length; while (hardcore && Speeds[i] < 100);
        if (np != null)
        {
            if (h!.SetSessionSpeed(Speeds[i], np.Pal60) is { } err) _status.Text = err;
            else _status.Text = $"Session speed {Speeds[i]}% for every player in a moment";
            return;
        }
        _speed = Speeds[i];
        Refresh();
    }

    void Go()
    {
        var h = DebugHub.Host;
        if (h == null) return;
        if (_busy) { _cts?.Cancel(); return; }
        _ = int.TryParse(_port.Text, out int port); // 0 when empty or bad: default port below
        if (port <= 0 || port > 65535) port = NetplaySession.DefaultPort;
        GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutString(PrefAddr, _addr.Text ?? "")!.PutInt(PrefPort, port)!.PutInt(PrefDelay, _delay)!.PutInt(PrefMode, _mode)!.PutInt(PrefPlayers, _players)!.PutInt(PrefSpeed, _speed)!.PutBoolean(PrefHostMode, _host)!.Apply();
        _busy = true; _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        string addr = _addr.Text ?? "";
        bool host = _host; int delay = _delay, players = _players, speed = _speed;
        int window = _mode switch { 0 => NetplaySession.DefaultMaxRollback, 1 => NetplaySession.MaxRollbackLimit, _ => 0 };
        Refresh();
        void Say(string s) => RunOnUiThread(() => { _said = s; _status.Text = s; Refresh(); });
        // sockets and the handshake never run on the UI thread
        Task.Run(async () =>
        {
            try
            {
                if (host) await h.StartNetplayHostAsync(port, delay, window, players, "Android", Say, ct, speed);
                else await h.StartNetplayJoinAsync(addr, "Android", Say, ct, new NetplayJoinProvider(this, h));
                RunOnUiThread(() => { _busy = false; _said = ""; Finish(); });
            }
            catch (System.OperationCanceledException) { RunOnUiThread(() => { _busy = false; Say("Cancelled"); Refresh(); }); }
            catch (Exception ex) { RunOnUiThread(() => { _busy = false; Say(ex.Message); Refresh(); }); }
        });
    }

#pragma warning disable CA1422 // obsolete on 33+, still called there while the app has no OnBackInvokedCallback (minSdk 24)
    public override void OnBackPressed() { _cts?.Cancel(); base.OnBackPressed(); }
#pragma warning restore CA1422
}
