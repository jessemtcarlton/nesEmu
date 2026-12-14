using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using NesAndroid.Debug;
using NesCore;

namespace NesAndroid;

/// <summary>Netplay: host a game (shows this device's IP addresses and port) or join one (host:port). The same ROM must be loaded on both sides.</summary>
[Activity(Label = "Netplay", Theme = "@android:style/Theme.Material.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class NetplayActivity : Activity
{
    const string Prefs = "nesemu", PrefAddr = "netplay_addr", PrefPort = "netplay_port", PrefDelay = "netplay_delay", PrefHostMode = "netplay_host";
    bool _host = true, _busy;
    int _delay; // 0 = auto
    EditText _addr = null!, _port = null!;
    TextView _status = null!, _info = null!;
    Button _hostBtn = null!, _joinBtn = null!, _delayBtn = null!, _go = null!, _disc = null!;
    CancellationTokenSource? _cts;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var prefs = GetSharedPreferences(Prefs, FileCreationMode.Private)!;
        _host = prefs.GetBoolean(PrefHostMode, true);
        _delay = prefs.GetInt(PrefDelay, 0);
        float d = Resources!.DisplayMetrics!.Density;
        int p4 = (int)(4 * d), p8 = (int)(8 * d);
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        root.SetPadding(p8, p8, p8, p8);
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        frame.AddView(new ScrollView(this) { }, new FrameLayout.LayoutParams(-1, -1));
        ((ScrollView)frame.GetChildAt(0)!).AddView(root);

        var title = UiUtil.Mono(this, 16);
        title.Text = "Netplay (2 players)";
        root.AddView(title);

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
        _addr.SetTextColor(UiUtil.Fg); _addr.SetHintTextColor(UiUtil.Dim);
        _addr.InputType = InputTypes.ClassText | InputTypes.TextVariationUri;
        _addr.SetSingleLine(true);
        root.AddView(_addr);

        _port = new EditText(this) { Hint = "Port", Text = prefs.GetInt(PrefPort, NetplaySession.DefaultPort).ToString() };
        _port.SetTextColor(UiUtil.Fg); _port.SetHintTextColor(UiUtil.Dim);
        _port.InputType = InputTypes.ClassNumber;
        root.AddView(_port);

        _delayBtn = UiUtil.Btn(this, "");
        _delayBtn.Click += (_, _) => { _delay = (_delay + 1) % 9; Refresh(); };
        root.AddView(_delayBtn, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });

        _status = UiUtil.Mono(this, 13);
        _status.SetPadding(0, p8, 0, p8);
        root.AddView(_status);

        _go = UiUtil.Btn(this, "Start");
        _go.Click += (_, _) => Go();
        root.AddView(_go, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });
        _disc = UiUtil.Btn(this, "Disconnect");
        _disc.Click += (_, _) => { DebugHub.Host?.DisconnectNetplay(); Refresh(); };
        root.AddView(_disc, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });
        var done = UiUtil.Btn(this, "Back");
        done.Click += (_, _) => { _cts?.Cancel(); Finish(); };
        root.AddView(done, new LinearLayout.LayoutParams(-1, -2) { TopMargin = p4 });

        SetContentView(frame);
        Refresh();
    }

    void Refresh()
    {
        var h = DebugHub.Host;
        var np = h?.Netplay;
        bool connected = np != null;
        _hostBtn.Alpha = _host ? 1f : 0.5f; _joinBtn.Alpha = _host ? 0.5f : 1f;
        _addr.Visibility = _host ? ViewStates.Gone : ViewStates.Visible;
        _port.Visibility = _host ? ViewStates.Visible : ViewStates.Gone;
        _delayBtn.Visibility = _host ? ViewStates.Visible : ViewStates.Gone;
        _delayBtn.Text = "Input delay: " + (_delay == 0 ? "auto (from ping)" : _delay + " frame" + (_delay > 1 ? "s" : ""));
        _info.Text = _host
            ? "This device (LAN): " + (NetplayListener.LocalAddresses() is { Count: > 0 } l ? string.Join(", ", l.Select(a => a + ":" + (_port.Text.Length > 0 ? _port.Text : NetplaySession.DefaultPort.ToString()))) : "no network") +
              "\nFor internet play forward the TCP port on your router. Player 2 must load the same ROM file. You are player 1."
            : "Load the same ROM file as the host first. Your controller is player 2.";
        _go.Text = _busy ? "Cancel" : _host ? "Host game" : "Join game";
        _go.Enabled = !connected && (_busy || (h?.IsLoaded ?? false));
        _disc.Visibility = connected ? ViewStates.Visible : ViewStates.Gone;
        if (connected) _status.Text = $"Connected ({np!.Role}) vs {np.PeerName}, ping {np.RttMs:0} ms, delay {np.Delay}";
        else if (h == null || !h.IsLoaded) _status.Text = "Load a ROM first.";
    }

    void Go()
    {
        var h = DebugHub.Host;
        if (h == null) return;
        if (_busy) { _cts?.Cancel(); return; }
        int.TryParse(_port.Text, out int port);
        if (port <= 0 || port > 65535) port = NetplaySession.DefaultPort;
        GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutString(PrefAddr, _addr.Text ?? "")!.PutInt(PrefPort, port)!.PutInt(PrefDelay, _delay)!.PutBoolean(PrefHostMode, _host)!.Apply();
        _busy = true; _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        string addr = _addr.Text ?? "";
        bool host = _host; int delay = _delay;
        Refresh();
        void Say(string s) => RunOnUiThread(() => _status.Text = s);
        // sockets and the handshake never run on the UI thread
        Task.Run(async () =>
        {
            try
            {
                if (host) await h.StartNetplayHostAsync(port, delay, "Android", Say, ct);
                else await h.StartNetplayJoinAsync(addr, "Android", Say, ct);
                RunOnUiThread(() => { _busy = false; Finish(); });
            }
            catch (System.OperationCanceledException) { RunOnUiThread(() => { _busy = false; Say("Cancelled"); Refresh(); }); }
            catch (Exception ex) { RunOnUiThread(() => { _busy = false; Say(ex.Message); Refresh(); }); }
        });
    }

    public override void OnBackPressed() { _cts?.Cancel(); base.OnBackPressed(); }
}
