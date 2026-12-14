using NesCore;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Provider;
using Android.Views;
using Android.Widget;
using Android.Util;

namespace NesAndroid;

/// <summary>Portrait: game on top (4:3), controls below. Landscape: game fills the screen, controls overlay the sides.</summary>
public sealed class GameLayout : FrameLayout
{
    public View Game = null!;
    public View Controls = null!;
    public View MenuButton = null!;
    public View OpenButton = null!;
    public View FpsText = null!;
    public View InfoText = null!;

    public GameLayout(Context c) : base(c) { }

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        int w = r - l, h = b - t;
        bool portrait = h > w;
        Game.Layout(0, 0, w, portrait ? Math.Min(h, w * 3 / 4) : h);
        Controls.Layout(0, 0, w, h);
        int pad = (int)(8 * Resources!.DisplayMetrics!.Density);
        MenuButton.Layout(w - MenuButton.MeasuredWidth - pad, pad, w - pad, pad + MenuButton.MeasuredHeight);
        FpsText.Layout(pad, pad, pad + FpsText.MeasuredWidth, pad + FpsText.MeasuredHeight);
        int iy = pad + FpsText.MeasuredHeight + pad;
        InfoText.Layout(pad, iy, pad + InfoText.MeasuredWidth, iy + InfoText.MeasuredHeight);
        int gh = portrait ? Math.Min(h, w * 3 / 4) : h;
        int ow = OpenButton.MeasuredWidth, oh = OpenButton.MeasuredHeight;
        OpenButton.Layout((w - ow) / 2, (gh - oh) / 2, (w + ow) / 2, (gh + oh) / 2);
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int w = MeasureSpec.GetSize(widthMeasureSpec), h = MeasureSpec.GetSize(heightMeasureSpec);
        SetMeasuredDimension(w, h);
        int wrap = MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified);
        MenuButton.Measure(wrap, wrap);
        OpenButton.Measure(wrap, wrap);
        FpsText.Measure(wrap, wrap);
        InfoText.Measure(wrap, wrap);
    }
}

[Activity(Label = "NES Emu", MainLauncher = true, Exported = true,
    Theme = "@android:style/Theme.Material.NoActionBar.Fullscreen",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density | ConfigChanges.LayoutDirection,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public partial class MainActivity : Activity
{
    const int RequestOpen = 1, RequestPatch = 2, RequestBios = 3, RequestLibrary = 70;
    const string Prefs = "nesemu", PrefUri = "last_uri", PrefFps = "show_fps", PrefRewind = "rewind",
        PrefFfSpeed = "ff_speed", PrefSpeed = "emu_speed", PrefPitchAudio = "pitch_audio", PrefSkip = "frameskip", PrefRunAhead = "run_ahead", PrefZapper = "zapper", PrefNoSpriteLimit = "no_sprite_limit",
        PrefPort1 = "port1", PrefPort2 = "port2", PrefExp = "expansion", PrefFourScore = "fourscore", PrefAutoDev = "auto_devices",
        PrefTurbo = "turbo_rate", PrefShowTurbo = "show_turbo", PrefMic = "mic_button";
    InputConfig _manualCfg;
    bool _autoDev = true, _showTurbo, _micBtn;
    int _turboRate = 15;
    Android.Net.Uri? _romUri;

    readonly InputState _input = new();
    EmulatorHost _host = null!;
    SurfaceView _surface = null!;
    TouchControlsView _controls = null!;
    Button _openButton = null!;
    TextView _fpsText = null!;
    bool _showFps;
    bool _destroyed;
    readonly Action _fpsTick;

    // pad/keyboard bookkeeping (UI thread only)
    bool _menuOpen;
    View _menuButton = null!;

    public MainActivity() { _fpsTick = UpdateFps; _infoTick = UpdateInfo; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            var lp = Window.Attributes!;
            lp.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
            Window.Attributes = lp;
        }
        _showFps = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefFps, false);
        ApplySavedPalette();

        _host = new EmulatorHost(_input, FilesDir!.AbsolutePath);
        _host.InitFds();
        NesAndroid.Debug.DebugHub.Host = _host;
        _host.Nes.Ppu.RemoveSpriteLimit = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefNoSpriteLimit, false);
        _host.ApplyDisplay(DisplayPrefs.Load(this));
        _host.Error += msg => RunOnUiThread(() => Toast.MakeText(this, msg, ToastLength.Long)!.Show());

        float d = Resources!.DisplayMetrics!.Density;
        var root = new GameLayout(this);
        root.SetBackgroundColor(Color.Black);

        _surface = new SurfaceView(this);
        _surface.Holder!.AddCallback(_host);
        _controls = new TouchControlsView(this, _input) { Sampler = _host.Sampler };
        _host.RewindEnabled = _controls.RewindVisible = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefRewind, true);
        _controls.Touched = () => { };
        {
            var p = GetSharedPreferences(Prefs, FileCreationMode.Private)!;
            _host.FastForwardPercent = p.GetInt(PrefFfSpeed, 300);
            _host.FrameSkip = p.GetInt(PrefSkip, -1);
            _host.RunAhead = Math.Clamp(p.GetInt(PrefRunAhead, 0), 0, 4);
            _host.SpeedPercent = p.GetInt(PrefSpeed, 100);
            _host.PitchCorrectAudio = p.GetBoolean(PrefPitchAudio, true);
            LoadInputPrefs(p);
        }

        var menu = new TextView(this) { Text = "☰" };
        menu.SetTextColor(Color.White);
        menu.TextSize = 22;
        menu.SetPadding((int)(12 * d), (int)(6 * d), (int)(12 * d), (int)(6 * d));
        menu.SetBackgroundColor(Color.Argb(90, 0, 0, 0));
        menu.Click += (_, _) => ShowMenu(menu);
        _menuButton = menu;
        GamepadInput.Init(this, _input);
        GamepadInput.MenuRequested = () => { if (!_menuOpen) ShowMenu(_menuButton); };
        GamepadInput.PadUsed = GamepadUsed;

        _openButton = new Button(this) { Text = "Open ROM" };
        _openButton.Click += (_, _) => OpenRomPicker();

        _fpsText = new TextView(this);
        _fpsText.SetTextColor(Color.Yellow);
        _fpsText.SetShadowLayer(3, 1, 1, Color.Black);
        _fpsText.Visibility = _showFps ? ViewStates.Visible : ViewStates.Invisible;

        _infoText = new TextView(this);
        _infoText.SetTextColor(Color.Rgb(255, 160, 160));
        _infoText.TextSize = 12;
        _infoText.Typeface = Typeface.Monospace;
        _infoText.SetShadowLayer(3, 1, 1, Color.Black);
        root.InfoText = _infoText;
        root.AddView(_infoText);
        root.Game = _surface; root.Controls = _controls; root.MenuButton = menu; root.OpenButton = _openButton; root.FpsText = _fpsText;
        root.AddView(_surface);
        root.AddView(_controls);
        root.AddView(_fpsText);
        root.AddView(menu);
        root.AddView(_openButton);
        SetContentView(root);

        _host.Start();
        InitMovieNetplay();
        LoadLastRom();
        if (!_host.IsLoaded) StartActivityForResult(new Intent(this, typeof(LibraryActivity)), RequestLibrary);
    }

    void ApplyImmersive()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            Window!.SetDecorFitsSystemWindows(false);
            var c = Window.InsetsController;
            if (c != null)
            {
                c.Hide(WindowInsets.Type.SystemBars());
                c.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
            }
        }
        else
        {
#pragma warning disable CS0618
            Window!.DecorView.SystemUiVisibility = (StatusBarVisibility)(
                (int)SystemUiFlags.ImmersiveSticky | (int)SystemUiFlags.HideNavigation | (int)SystemUiFlags.Fullscreen |
                (int)SystemUiFlags.LayoutStable | (int)SystemUiFlags.LayoutHideNavigation | (int)SystemUiFlags.LayoutFullscreen);
#pragma warning restore CS0618
        }
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) ApplyImmersive();
    }

    protected override void OnResume()
    {
        base.OnResume();
        _host.ApplyDisplay(DisplayPrefs.Load(this)); // may have been changed in DisplayActivity
        _host.UseGl = DisplayPrefs.LoadGl(this);
        _host.VsyncLock = DisplayPrefs.LoadVsync(this);
        try { _host.DisplayRefreshHz = WindowManager!.DefaultDisplay!.RefreshRate; } catch { }
        ApplyImmersive();
        _host.LifecyclePaused = false;
        UpdateOpenButton();
        ScheduleFps();
    }

    protected override void OnPause()
    {
        _host.LifecyclePaused = true;
        _host.SaveBatteryLocked();
        _input.Touch = 0; GamepadInput.ReleaseAll();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        _destroyed = true;
        if (NesAndroid.Debug.DebugHub.Host == _host) NesAndroid.Debug.DebugHub.Host = null;
        GamepadInput.MenuRequested = null; GamepadInput.PadUsed = null;
        _host.Stop();
        base.OnDestroy();
    }

    // ------------------------------------------------------------ menu
    void ShowMenu(View anchor)
    {
        if (_menuOpen) return;
        _menuOpen = true;
        GamepadInput.ReleaseAll();
        var popup = new PopupMenu(this, anchor);
        var m = popup.Menu!;
        // Top level stays short; Android popup menus nest only one level, so related items are grouped into submenus.
        m.Add(0, 1, 0, "Open ROM");
        m.Add(0, 70, 1, "Library…");

        var game = m.AddSubMenu(0, 100, 2, "Game")!;
        game.Add(0, 2, 0, "Reset")!.SetEnabled(_host.IsLoaded);
        game.Add(0, 3, 1, _host.UserPaused ? "Resume" : "Pause")!.SetEnabled(_host.IsLoaded);
        game.Add(0, 26, 2, "Cheats…")!.SetEnabled(_host.IsLoaded);
        game.Add(0, 28, 2, "RAM search…")!.SetEnabled(_host.IsLoaded);
        game.Add(0, 29, 3, "Lua script…");
        game.Add(0, 24, 3, "Apply patch…")!.SetEnabled(_romUri != null && _host.IsLoaded);
        if (_host.RomName != null && GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetString("patch_" + _host.RomName, null) != null)
            game.Add(0, 25, 4, "Clear patch");
        game.Add(0, 61, 5, "Screenshot")!.SetEnabled(_host.IsLoaded);
        game.Add(0, 710, 6, "Export battery save…")!.SetEnabled(_host.HasBattery);
        game.Add(0, 711, 7, "Import battery save…")!.SetEnabled(_host.HasBattery);
        game.Add(0, 712, 8, "Export all saves (.zip)…");
        game.Add(0, 713, 9, "Import all saves (.zip)…");
        if (_host.Nes.Vs != null)
        {
            game.Add(0, 41, 10, "Insert coin (Vs.)");
            game.Add(0, 42, 11, "Vs. DIP switches…");
        }
        if (_host.IsFds)
        {
            int curSide = _host.DiskSide;
            game.Add(0, 300, 12, "Eject disk")!.SetCheckable(true)!.SetChecked(curSide == -1);
            for (int s = 0; s < _host.DiskSides; s++)
                game.Add(0, 310 + s, 13 + s, $"Disk {s / 2 + 1} side {(char)('A' + (s & 1))}")!.SetCheckable(true)!.SetChecked(curSide == s);
        }
        game.Add(0, 30, 90, _host.HasBios ? "Set FDS BIOS… (set)" : "Set FDS BIOS…");

        var ss = m.AddSubMenu(0, 5, 3, "Save State")!;
        var ls = m.AddSubMenu(0, 6, 4, "Load State")!;
        for (int i = 1; i <= 3; i++) { ss.Add(0, 10 + i, i, "Slot " + i)!.SetEnabled(_host.IsLoaded); ls.Add(0, 20 + i, i, "Slot " + i)!.SetEnabled(_host.IsLoaded); }

        var cur = _host.Nes.InputConfig;
        var im = m.AddSubMenu(0, 80, 5, "Input")!;
        im.Add(0, 9, 0, "Controllers / remap…");
        im.Add(1, 800, 1, "Port 1: " + (cur.FourScore ? "Four Score" : DevName(cur.Port1)))!.SetEnabled(!cur.FourScore);
        im.Add(1, 801, 2, "Port 2: " + (cur.FourScore ? "Four Score" : DevName(cur.Port2)))!.SetEnabled(!cur.FourScore);
        im.Add(1, 802, 3, "Expansion: " + cur.Expansion switch { ExpansionDevice.Famicom4Player => "Famicom 4-player", ExpansionDevice.ArkanoidFamicom => "Arkanoid (Famicom)", _ => "None" });
        im.Add(1, 803, 4, "Four Score (4 players)")!.SetCheckable(true)!.SetChecked(cur.FourScore);
        im.Add(1, 804, 5, "Auto-select from ROM")!.SetCheckable(true)!.SetChecked(_autoDev);
        im.Add(1, 805, 6, "Turbo rate: " + _turboRate + " / s");
        im.Add(1, 806, 7, "Show turbo buttons")!.SetCheckable(true)!.SetChecked(_showTurbo);
        im.Add(1, 807, 8, "Microphone button")!.SetCheckable(true)!.SetChecked(_micBtn);

        BuildPaletteMenu(m);

        var st = m.AddSubMenu(0, 101, 7, "Settings")!;
        st.Add(0, 60, 0, "Display…");
        st.Add(0, 4, 1, "Show FPS")!.SetCheckable(true)!.SetChecked(_showFps);
        st.Add(0, 7, 2, "Rewind enabled")!.SetCheckable(true)!.SetChecked(_host.RewindEnabled);
        st.Add(0, 27, 3, "Remove sprite limit")!.SetCheckable(true)!.SetChecked(_host.RemoveSpriteLimit);
        st.Add(0, 51, 4, "Fast-forward speed: " + (_host.FastForwardPercent == 0 ? "Max" : _host.FastForwardPercent / 100 + "x"));
        st.Add(0, 53, 6, "Game speed: " + (_host.SpeedPercent == 100 ? "Normal" : _host.SpeedPercent + "% (slow motion)"));
        st.Add(0, 54, 7, "Pitch-corrected audio at non-1x speed")!.SetCheckable(true)!.SetChecked(_host.PitchCorrectAudio);
        st.Add(0, 52, 5, "Frameskip: " + (_host.FrameSkip < 0 ? "Auto" : _host.FrameSkip.ToString()));
        st.Add(0, 55, 8, "Run-ahead: " + (_host.RunAhead == 0 ? "Off" : _host.RunAhead + (_host.RunAhead == 1 ? " frame" : " frames")));

        BuildMovieNetplayMenu(m);
        m.Add(0, 8, 9, "Debug");
        popup.MenuItemClick += (_, e) => HandleMenuId(e.Item!.ItemId);
        popup.DismissEvent += (_, _) => _menuOpen = false;
        popup.Show();
    }

    void HandleMenuId(int id)
    {
        switch (id)
        {
            case 1: OpenRomPicker(); break;
            case >= 800 and <= 807: OnInputMenu(id); break;
            case 51: HandleMenuId(_host.FastForwardPercent switch { 200 => 511, 300 => 512, 400 => 513, _ => 510 }); break;
            case 53: HandleMenuId(_host.SpeedPercent switch { 100 => 531, 75 => 532, 50 => 533, _ => 530 }); break; // cycles 100 -> 75 -> 50 -> 25 -> 100
            case >= 530 and <= 533:
                _host.SpeedPercent = id switch { 531 => 75, 532 => 50, 533 => 25, _ => 100 };
                GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutInt(PrefSpeed, _host.SpeedPercent)!.Apply();
                Toast.MakeText(this, _host.SpeedPercent == 100 ? "Normal speed" : "Speed " + _host.SpeedPercent + "%", ToastLength.Short)!.Show();
                break;
            case 54:
                _host.PitchCorrectAudio = !_host.PitchCorrectAudio;
                GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutBoolean(PrefPitchAudio, _host.PitchCorrectAudio)!.Apply();
                break;
            case 55: HandleMenuId(550 + (_host.RunAhead + 1) % 5); break; // cycles Off -> 1 -> 2 -> 3 -> 4 -> Off
            case >= 550 and <= 554:
                _host.RunAhead = id - 550;
                GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutInt(PrefRunAhead, _host.RunAhead)!.Apply();
                Toast.MakeText(this, _host.RunAhead == 0 ? "Run-ahead off"
                    : "Run-ahead " + _host.RunAhead + ": " + (_host.RunAhead + 1) + "x emulation CPU per frame (more battery; lower setting if the game slows down)", ToastLength.Long)!.Show();
                break;
            case 52: HandleMenuId(_host.FrameSkip switch { -1 => 521, 0 => 522, 1 => 523, 2 => 524, _ => 520 }); break;
            case >= 510 and <= 513:
                _host.FastForwardPercent = id switch { 510 => 200, 511 => 300, 512 => 400, _ => 0 };
                GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutInt(PrefFfSpeed, _host.FastForwardPercent)!.Apply();
                break;
            case >= 520 and <= 524:
                _host.FrameSkip = id - 521;
                GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutInt(PrefSkip, _host.FrameSkip)!.Apply();
                break;
            case 70: StartActivityForResult(new Intent(this, typeof(LibraryActivity)), RequestLibrary); break;
            case 710: BatteryTransfer.Start(this, _host, BatteryTransfer.ReqExportOne); break;
            case 711: BatteryTransfer.Start(this, _host, BatteryTransfer.ReqImportOne); break;
            case 712: BatteryTransfer.Start(this, _host, BatteryTransfer.ReqExportAll); break;
            case 713: BatteryTransfer.Start(this, _host, BatteryTransfer.ReqImportAll); break;
            case 60: StartActivity(new Intent(this, typeof(DisplayActivity))); break;
            case 61: TakeScreenshot(); break;
            case 30: OpenBiosPicker(); break;
            case 300: _host.EjectDisk(); break;
            case >= 310 and <= 389: _host.InsertDisk(id - 310); break;
            case 9: StartActivity(new Intent(this, typeof(ControllerSetupActivity))); break;
            case >= 40 and <= 49: case >= 400 and <= 499: HandlePaletteMenu(id); break;
            case 24: PickPatch(); break;
            case 25: ClearPatch(); break;
            case 26: StartActivity(new Intent(this, typeof(CheatsActivity))); break;
            case 28: StartActivity(new Intent(this, typeof(NesAndroid.Debug.DebugActivity)).PutExtra("tab", NesAndroid.Debug.DebugActivity.RamSearchTab)); break;
            case 29: ShowLuaDialog(); break;
            case 27:
                _host.RemoveSpriteLimit = !_host.RemoveSpriteLimit;
                GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutBoolean(PrefNoSpriteLimit, _host.RemoveSpriteLimit)!.Apply();
                break;
            case 8: StartActivity(new Intent(this, typeof(NesAndroid.Debug.DebugActivity))); break;
            case 2: _host.Reset(); break;
            case 3: _host.SetPausedSynced(!_host.UserPaused); break;
            case 90: case 91: case >= 900 and <= 999: HandleMovieNetplayMenu(id); break;
            case >= 11 and <= 13: DoState(id - 10, save: true); break;
            case >= 21 and <= 23: DoState(id - 20, save: false); break;
            case 7:
                _host.RewindEnabled = _controls.RewindVisible = !_host.RewindEnabled;
                GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutBoolean(PrefRewind, _host.RewindEnabled)!.Apply();
                _controls.Invalidate();
                break;
            case 4:
                _showFps = !_showFps;
                GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutBoolean(PrefFps, _showFps)!.Apply();
                _fpsText.Visibility = _showFps ? ViewStates.Visible : ViewStates.Invisible;
                ScheduleFps();
                break;
        }
}

    static string DevName(PortDevice d) => d switch
    {
        PortDevice.Zapper => "Zapper (tap to shoot)", PortDevice.Arkanoid => "Arkanoid paddle (drag, tap)",
        PortDevice.PowerPadA => "Power Pad side A", PortDevice.PowerPadB => "Power Pad side B", _ => "Controller",
    };

    void LoadInputPrefs(ISharedPreferences p)
    {
        var c = new InputConfig
        {
            Port1 = (PortDevice)p.GetInt(PrefPort1, 0), Port2 = (PortDevice)p.GetInt(PrefPort2, 0),
            Expansion = (ExpansionDevice)p.GetInt(PrefExp, 0), FourScore = p.GetBoolean(PrefFourScore, false),
        };
        if (!p.Contains(PrefPort2) && p.GetBoolean(PrefZapper, false)) c.Port2 = PortDevice.Zapper; // old "Zapper" toggle
        _manualCfg = c;
        _autoDev = p.GetBoolean(PrefAutoDev, true);
        _turboRate = p.GetInt(PrefTurbo, 15);
        _showTurbo = p.GetBoolean(PrefShowTurbo, false);
        _micBtn = p.GetBoolean(PrefMic, false);
        _controls.ShowTurbo = _showTurbo; _controls.MicVisible = _micBtn;
        _host.Sampler.TurboPeriod = TurboPeriod();
        SetInputConfig(c, false);
    }

    int TurboPeriod() => Math.Max(2, 60 / Math.Max(1, _turboRate));

    /// <summary>Plugs in devices and switches the touch overlay to match. <paramref name="persist"/> = the user chose it (remembered); auto-selected configs are not saved.</summary>
    void SetInputConfig(InputConfig c, bool persist)
    {
        if (persist)
        {
            _manualCfg = c;
            GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutInt(PrefPort1, (int)c.Port1)!.PutInt(PrefPort2, (int)c.Port2)!
                .PutInt(PrefExp, (int)c.Expansion)!.PutBoolean(PrefFourScore, c.FourScore)!.Apply();
        }
        _host.SetInputConfig(c);
        GamepadInput.PlayerCount = c.PlayerCount;
        bool Is(PortDevice d) => !c.FourScore && (c.Port1 == d || c.Port2 == d);
        _controls.ZapperMode = Is(PortDevice.Zapper);
        _controls.MapToNes = _host.SurfaceToNes; // aim through the display geometry (aspect, crop, scaling)
        _controls.PaddleMode = Is(PortDevice.Arkanoid) || c.Expansion == ExpansionDevice.ArkanoidFamicom;
        _controls.PowerPadMode = Is(PortDevice.PowerPadA) || Is(PortDevice.PowerPadB);
        if (!_controls.ZapperMode) _host.Sampler.AimX = _host.Sampler.AimY = -1;
        _controls.Invalidate();
    }

    void OnInputMenu(int id)
    {
        var p = GetSharedPreferences(Prefs, FileCreationMode.Private)!;
        var c = _host.Nes.InputConfig;
        switch (id)
        {
            case 800: c.Port1 = (PortDevice)(((int)c.Port1 + 1) % 5); SetInputConfig(c, true); break;
            case 801: c.Port2 = (PortDevice)(((int)c.Port2 + 1) % 5); SetInputConfig(c, true); break;
            case 802: c.Expansion = (ExpansionDevice)(((int)c.Expansion + 1) % 3); SetInputConfig(c, true); break;
            case 803: c.FourScore = !c.FourScore; SetInputConfig(c, true); break;
            case 804: _autoDev = !_autoDev; p.Edit()!.PutBoolean(PrefAutoDev, _autoDev)!.Apply(); break;
            case 805:
                _turboRate = _turboRate switch { 30 => 20, 20 => 15, 15 => 10, _ => 30 };
                _host.Sampler.TurboPeriod = TurboPeriod();
                p.Edit()!.PutInt(PrefTurbo, _turboRate)!.Apply();
                Toast.MakeText(this, "Turbo rate " + _turboRate + " / s", ToastLength.Short)!.Show();
                break;
            case 806: _showTurbo = _controls.ShowTurbo = !_showTurbo; p.Edit()!.PutBoolean(PrefShowTurbo, _showTurbo)!.Apply(); _controls.Invalidate(); break;
            case 807: _micBtn = _controls.MicVisible = !_micBtn; p.Edit()!.PutBoolean(PrefMic, _micBtn)!.Apply(); _controls.Invalidate(); break;
        }
    }

    /// <summary>After a ROM load: devices from the header / known titles, else the user's own selection.</summary>
    void AutoSelectDevices()
    {
        var cart = _host.Nes.Cart;
        if (cart == null) return;
        var c = _autoDev ? InputDb.Suggest(cart) : null;
        SetInputConfig(c ?? _manualCfg, false);
        if (c != null) Toast.MakeText(this, "Input: " + (c.Value.FourScore ? "Four Score" : c.Value.Expansion != ExpansionDevice.None ? c.Value.Expansion.ToString() : DevName(c.Value.Port2)), ToastLength.Short)!.Show();
    }

    void TakeScreenshot()
    {
        try
        {
            var px = _host.GrabFrame();
            if (px == null) { Toast.MakeText(this, "No ROM loaded", ToastLength.Short)!.Show(); return; }
            int sw = NesCore.Ppu.Width, sh = NesCore.Ppu.Height;
            px = _host.AddLuaOverlay(px, ref sw, ref sh); // Lua overlay (if a script is drawing) burned in at 4x
            string where = ScreenshotSaver.Save(this, px, sw, sh, _host.RomName ?? "nes");
            Toast.MakeText(this, "Screenshot saved: " + where, ToastLength.Long)!.Show();
        }
        catch (Exception ex) { Toast.MakeText(this, "Screenshot failed: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void DoState(int slot, bool save)
    {
        try
        {
            if (save) { _host.SaveState(slot); Toast.MakeText(this, "Saved state " + slot, ToastLength.Short)!.Show(); }
            else if (_host.LoadState(slot)) Toast.MakeText(this, "Loaded state " + slot, ToastLength.Short)!.Show();
            else Toast.MakeText(this, "State slot " + slot + " is empty", ToastLength.Short)!.Show();
        }
        catch (Exception ex) { Toast.MakeText(this, "State error: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void ScheduleFps()
    {
        if (!_showFps || _destroyed) return;
        _fpsText.RemoveCallbacks(_fpsTick);
        _fpsText.PostDelayed(_fpsTick, 500);
    }

    void UpdateFps()
    {
        if (!_showFps || _destroyed) return;
        _fpsText.Text = _host.Fps.ToString("0.0") + " fps" + (_host.PacingLocked ? $" vsync {_host.MeasuredRefreshHz:0.00} Hz, audio x{_host.AudioRatio:0.0000}" : "") + (_host.GlActive ? " GL" : "");
        _fpsText.PostDelayed(_fpsTick, 500);
    }

    void UpdateOpenButton() => _openButton.Visibility = _host.IsLoaded ? ViewStates.Gone : ViewStates.Visible;

    // ------------------------------------------------------------ ROM loading
    void OpenRomPicker()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
        try { StartActivityForResult(intent, RequestOpen); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (HandlePaletteResult(requestCode, resultCode, data)) return;
        if (HandleMovieResult(requestCode, resultCode, data)) return;
        if (HandleLuaResult(requestCode, resultCode, data)) return;
        if (BatteryTransfer.HandleResult(this, _host, requestCode, resultCode, data)) return;
        if (requestCode == RequestLibrary && resultCode == Result.Ok && data != null)
        {
            if (data.GetBooleanExtra(LibraryActivity.ExtraPick, false)) { OpenRomPicker(); return; }
            if (data.Data != null && LoadRomFromUri(data.Data))
                GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutString(PrefUri, data.Data.ToString())!.Apply();
            return;
        }
        if (requestCode == RequestPatch && resultCode == Result.Ok && data?.Data != null && _romUri != null)
        {
            try { ContentResolver!.TakePersistableUriPermission(data.Data, ActivityFlags.GrantReadUriPermission); } catch { }
            LoadRomFromUri(_romUri, explicitPatch: data.Data);
            return;
        }
        if (requestCode == RequestBios)
        {
            if (resultCode != Result.Ok || data?.Data == null) return;
            try
            {
                using var s = ContentResolver!.OpenInputStream(data.Data) ?? throw new IOException("Cannot open file");
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                _host.SetBios(ms.ToArray());
                Toast.MakeText(this, "FDS BIOS installed", ToastLength.Short)!.Show();
                if (_pendingDisk != null)
                {
                    var (b, n) = _pendingDisk.Value; _pendingDisk = null;
                    try { _host.LoadRom(b, n); UpdateOpenButton(); } catch (Exception ex) { Toast.MakeText(this, "Could not load ROM: " + ex.Message, ToastLength.Long)!.Show(); }
                }
            }
            catch (Exception ex) { Toast.MakeText(this, "BIOS error: " + ex.Message, ToastLength.Long)!.Show(); }
            return;
        }
        if (requestCode != RequestOpen || resultCode != Result.Ok || data?.Data == null) return;
        var uri = data.Data;
        try { ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission); } catch { }
        if (LoadRomFromUri(uri))
            GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutString(PrefUri, uri.ToString())!.Apply();
    }

    (byte[], string)? _pendingDisk;

    /// <summary>Document picker for the user's FDS BIOS (disksys.rom, or a .nes that contains it). Copied into the app files dir.</summary>
    void OpenBiosPicker()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestBios); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void AskForBios()
    {
        new AlertDialog.Builder(this)!
            .SetTitle("FDS BIOS required")!
            .SetMessage("Famicom Disk System games need the FDS BIOS (disksys.rom, 8 KB). It is not included; choose your own copy.")!
            .SetPositiveButton("Choose file…", (_, _) => OpenBiosPicker())!
            .SetNegativeButton("Cancel", (_, _) => _pendingDisk = null)!
            .Show();
    }

    void LoadLastRom()
    {
        var s = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetString(PrefUri, null);
        if (string.IsNullOrEmpty(s)) return;
        try { LoadRomFromUri(Android.Net.Uri.Parse(s)!, quiet: true); } catch { }
    }

    string DisplayName(Android.Net.Uri uri)
    {
        try
        {
            using var cur = ContentResolver!.Query(uri, new[] { IOpenableColumns.DisplayName }, null, null, null);
            if (cur != null && cur.MoveToFirst())
            {
                int i = cur.GetColumnIndex(IOpenableColumns.DisplayName);
                if (i >= 0) { var n = cur.GetString(i); if (!string.IsNullOrEmpty(n)) return n; }
            }
        }
        catch { }
        return uri.LastPathSegment ?? "rom.nes";
    }

    byte[] ReadUri(Android.Net.Uri uri)
    {
        using var s = ContentResolver!.OpenInputStream(uri) ?? throw new IOException("Cannot open file");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    void PickPatch()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
        try { StartActivityForResult(intent, RequestPatch); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void ClearPatch()
    {
        if (_host.RomName == null || _romUri == null) return;
        GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.Remove("patch_" + _host.RomName)!.Apply();
        LoadRomFromUri(_romUri);
    }

    /// <summary>Loads a ROM; applies <paramref name="explicitPatch"/> (and remembers it for this ROM) or else the patch remembered for it.</summary>
    bool LoadRomFromUri(Android.Net.Uri uri, bool quiet = false, Android.Net.Uri? explicitPatch = null)
    {
        try
        {
            string name = DisplayName(uri);
            byte[] bytes = ReadUri(uri);
            var prefs = GetSharedPreferences(Prefs, FileCreationMode.Private)!;
            string? patchSrc = explicitPatch?.ToString() ?? prefs.GetString("patch_" + name, null);
            byte[]? patch = null; string? patchName = null;
            if (patchSrc != null)
            {
                try { var pu = Android.Net.Uri.Parse(patchSrc)!; patch = ReadUri(pu); patchName = DisplayName(pu); }
                catch (Exception) when (explicitPatch == null) { patch = null; }
            }
            try { _host.LoadRom(bytes, name, patch, patchName); }
            catch (NesCore.FdsBiosMissingException)
            {
                if (quiet) return false;
                _pendingDisk = (bytes, name);
                AskForBios();
                return false;
            }
            catch (InvalidDataException ex) when (patch != null && explicitPatch == null)
            {
                _host.LoadRom(bytes, name);
                Toast.MakeText(this, "Saved patch not applied: " + ex.Message, ToastLength.Long)!.Show();
            }
            if (explicitPatch != null) prefs.Edit()!.PutString("patch_" + name, explicitPatch.ToString())!.Apply();
            _romUri = uri;
            if (_host.PatchStatus != null) Toast.MakeText(this, _host.PatchStatus, ToastLength.Short)!.Show();
            LibraryStore.Touch(this, uri.ToString()!, name, NesCore.Library.RomIndex.KeyForRom(bytes));
            AutoSelectDevices();
            UpdateOpenButton();
            return true;
        }
        catch (Exception ex)
        {
            if (!quiet) Toast.MakeText(this, "Could not load ROM: " + ex.Message, ToastLength.Long)!.Show();
            return false;
        }
    }

    // ------------------------------------------------------------ gamepad / keyboard
    void GamepadUsed()
    {
        if (!_controls.Hidden) { _controls.Hidden = true; _controls.Invalidate(); }
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        // While the popup menu is open it gets D-pad/A navigation; game input is paused.
        if (e != null && !_menuOpen)
        {
            if (e.KeyCode == Keycode.Menu && e.Action != KeyEventActions.Multiple)
            {
                if (e.Action == KeyEventActions.Down && e.RepeatCount == 0) ShowMenu(_menuButton);
                return true;
            }
            if (GamepadInput.HandleKey(e)) return true;
        }
        return base.DispatchKeyEvent(e);
    }

    public override bool DispatchGenericMotionEvent(MotionEvent? e)
    {
        if (e != null && !_menuOpen && GamepadInput.HandleMotion(e)) return true;
        return base.DispatchGenericMotionEvent(e);
    }
}
