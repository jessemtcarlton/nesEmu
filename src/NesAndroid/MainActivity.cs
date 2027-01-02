using NesCore;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Views;
using System.Globalization;

namespace NesAndroid;

/// <summary>Portrait: game on top (4:3, taller for a portrait picture), controls below. Landscape: game fills the screen,
/// controls overlay the sides.</summary>
public sealed class GameLayout : FrameLayout
{
    public View Game = null!;
    public View Controls = null!;
    public View MenuButton = null!;
    public View OpenButton = null!;
    public View FpsText = null!;
    public View InfoText = null!;
    /// <summary>The 3-D button left of the menu button (MainActivity.Cardboard.cs): shown while the game can show in 3-D.</summary>
    public View? VrButton;
    /// <summary>The REC indicator (MainActivity.Video.cs), under the menu button.</summary>
    public View? RecText;
    /// <summary>Optional pause / frame-advance bar (MainActivity.Tas.cs), top centre.</summary>
    public View? TasBar;
    /// <summary>The menu panel overlay (full size, on top of everything; it places its own panel).</summary>
    public View? MenuOverlay;
    /// <summary>The Settings screen (MainActivity.Settings.cs): full size, over everything while it is open.</summary>
    public View? SettingsView;
    /// <summary>NSF player screen (full size, above the game picture and touch controls, below the menu button).</summary>
    public View? PlayerView;
    /// <summary>Lua canvas panel (MainActivity.Lua.cs), under the touch controls; Gone when the script has no canvas.</summary>
    public View? CanvasPanel;
    /// <summary>The on-screen keyboard of a computer (KeyboardOverlayView: full size, it draws and takes touches only in its band).</summary>
    public View? ComputerKeyboardView;
    /// <summary>The on-screen Family BASIC keyboard (MainActivity.FamilyBasic.cs), over the touch controls; Gone while hidden.</summary>
    public View? KeyboardView;

    /// <summary>Where the on-screen keyboard goes: portrait the area under the picture, landscape the lower part of the screen.</summary>
    static Android.Graphics.Rect KeyboardRect(int w, int h)
    {
        var g = GameArea(w, h);
        int top = h > w ? Math.Max(g.Bottom, h - w * 3 / 4) : h * 11 / 20;
        return new Android.Graphics.Rect(0, top, w, h);
    }

    /// <summary>Where the canvas panel goes: portrait below the picture (upper part of the controls area); landscape in the left
    /// pillar beside the picture when it is wide enough, else a small panel at the picture's top left.</summary>
    Android.Graphics.Rect CanvasRect(int w, int h)
    {
        var g = GameArea(w, h);
        float d = Resources!.DisplayMetrics!.Density;
        int pad = (int)(6 * d);
        if (h > w)
        {
            int top = g.Bottom + pad;
            return new Android.Graphics.Rect(pad, top, w - pad, top + Math.Max(0, (h - top) * 2 / 5));
        }
        int pic = Math.Min(g.Width(), g.Height() * 4 / 3), side = (g.Width() - pic) / 2;
        if (side >= 96 * d) return new Android.Graphics.Rect(g.Left + pad, g.Top + h / 5, g.Left + side - pad, g.Top + h * 3 / 5);
        return new Android.Graphics.Rect(g.Left + pad, h / 5, g.Left + w * 3 / 10, h / 5 + h * 7 / 20);
    }

    public GameLayout(Context c) : base(c) { }

    /// <summary>The game picture fills the whole screen, cutout and corners included (the Cardboard view, MainActivity.Cardboard.cs).</summary>
    public static bool FullScreen;

    /// <summary>Keep the game picture (and the top-row buttons) clear of the camera cutout and the rounded screen corners.</summary>
    public static bool SafeZone = true;

    /// <summary>A TV's overscan-safe margins (px) for the overlays (buttons, text, the menu and the NSF player); the game picture
    /// is not inset (TvMode.OverscanXDp). 0 elsewhere.</summary>
    public static int OverscanX, OverscanY;
    // raw insets from the window (px): display cutout safe insets and the top rounded-corner radius
    static int _cutTop, _cutLeft, _cutRight, _cornerTop;

    /// <summary>The cutout's safe insets (px) whatever <see cref="SafeZone"/> says: the Settings screen's text keeps clear of them.</summary>
    public static (int top, int left, int right) CutoutInsets => (Math.Max(_cutTop, _cornerTop), _cutLeft, _cutRight);

    /// <summary>Insets in effect for a w x h layout. Portrait: the picture spans the full width at the top, so it moves below
    /// the cutout and below the corner curve. Landscape: the 4:3 picture is pillarboxed, so only a side cutout matters.</summary>
    public static (int top, int left, int right) Insets(int w, int h) =>
        !SafeZone ? (0, 0, 0) : h > w ? (Math.Max(_cutTop, _cornerTop), 0, 0) : (0, _cutLeft, _cutRight);

    /// <summary>Width / height of the picture shown (<see cref="NesCore.Display.DisplayGeometry.DisplayAspect"/>, set by
    /// MainActivity): a portrait picture, such as a vertical arcade game turned upright, gets a taller game area in portrait.</summary>
    public static double PictureAspect = 4.0 / 3;

    /// <summary>The game picture area for a w x h layout (portrait: 4:3 at the top, up to 3/5 of the height for a portrait
    /// picture so it shows large with room left for the controls; landscape: full height).</summary>
    public static Android.Graphics.Rect GameArea(int w, int h)
    {
        if (FullScreen) return new Android.Graphics.Rect(0, 0, w, h);
        var (top, left, right) = Insets(w, h);
        if (h <= w) return new Android.Graphics.Rect(left, 0, w - right, h);
        int ph = w * 3 / 4;
        if (PictureAspect is > 0 and < 1) ph = Math.Max(ph, Math.Min((int)(w / PictureAspect), (h - top) * 3 / 5));
        return new Android.Graphics.Rect(0, top, w, top + Math.Min(h - top, ph));
    }

    /// <summary>Bottom edge of the game picture area (portrait: where the touch controls / menu sheet start).</summary>
    public static int GameHeight(int w, int h) => GameArea(w, h).Bottom;

    public override WindowInsets OnApplyWindowInsets(WindowInsets? insets)
    {
        int ct = 0, cl = 0, cr = 0, rt = 0;
        if (insets != null && OperatingSystem.IsAndroidVersionAtLeast(28) && insets.DisplayCutout is { } c)
        { ct = c.SafeInsetTop; cl = c.SafeInsetLeft; cr = c.SafeInsetRight; }
        if (insets != null && OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            // the picture's top corners sit at the screen's corners: clear the larger of the two radii
            rt = Math.Max(insets.GetRoundedCorner((int)RoundedCornerPosition.TopLeft)?.Radius ?? 0,
                          insets.GetRoundedCorner((int)RoundedCornerPosition.TopRight)?.Radius ?? 0);
        }
        if (ct != _cutTop || cl != _cutLeft || cr != _cutRight || rt != _cornerTop)
        {
            _cutTop = ct; _cutLeft = cl; _cutRight = cr; _cornerTop = rt;
            RequestLayout();
            InsetsChanged?.Invoke();
        }
        return base.OnApplyWindowInsets(insets)!;
    }

    /// <summary>Raised when the safe insets change (rotation) so dependants can re-place themselves.</summary>
    public static Action? InsetsChanged;

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        int w = r - l, h = b - t;
        var g = GameArea(w, h);
        var (top, left, right) = Insets(w, h);
        Game.Layout(g.Left, g.Top, g.Right, g.Bottom);
        Controls.Layout(0, 0, w, h);
        int pad = (int)(8 * Resources!.DisplayMetrics!.Density);
        int bt = top + pad + OverscanY;
        left += OverscanX; right += OverscanX; // the overlays only: the picture was placed above
        MenuButton.Layout(w - right - MenuButton.MeasuredWidth - pad, bt, w - right - pad, bt + MenuButton.MeasuredHeight);
        if (VrButton != null)
        {
            int vr = w - right - MenuButton.MeasuredWidth - 2 * pad, vy = bt + (MenuButton.MeasuredHeight - VrButton.MeasuredHeight) / 2;
            VrButton.Layout(vr - VrButton.MeasuredWidth, vy, vr, vy + VrButton.MeasuredHeight);
        }
        if (RecText != null) { int ry = bt + MenuButton.MeasuredHeight + pad; RecText.Layout(w - right - pad - RecText.MeasuredWidth, ry, w - right - pad, ry + RecText.MeasuredHeight); }
        FpsText.Layout(left + pad, bt, left + pad + FpsText.MeasuredWidth, bt + FpsText.MeasuredHeight);
        int iy = bt + FpsText.MeasuredHeight + pad;
        InfoText.Layout(left + pad, iy, left + pad + InfoText.MeasuredWidth, iy + InfoText.MeasuredHeight);
        int ow = OpenButton.MeasuredWidth, oh = OpenButton.MeasuredHeight;
        int cx = g.CenterX(), cy = g.CenterY();
        OpenButton.Layout(cx - ow / 2, cy - oh / 2, cx - ow / 2 + ow, cy - oh / 2 + oh);
        if (TasBar != null) { int tw = TasBar.MeasuredWidth; TasBar.Layout(g.CenterX() - tw / 2, bt, g.CenterX() - tw / 2 + tw, bt + TasBar.MeasuredHeight); }
        PlayerView?.Layout(left, top + OverscanY, w - right, h - OverscanY);
        ComputerKeyboardView?.Layout(0, 0, w, h);
        MenuOverlay?.Layout(0, 0, w, h);
        SettingsView?.Layout(0, 0, w, h);
        if (CanvasPanel is { Visibility: not ViewStates.Gone } cp) { var cr = CanvasRect(w, h); cp.Layout(cr.Left, cr.Top, cr.Right, cr.Bottom); }
        if (KeyboardView is { Visibility: not ViewStates.Gone } kv) { var kr = KeyboardRect(w, h); kv.Layout(kr.Left, kr.Top, kr.Right, kr.Bottom); }
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int w = MeasureSpec.GetSize(widthMeasureSpec), h = MeasureSpec.GetSize(heightMeasureSpec);
        SetMeasuredDimension(w, h);
        int wrap = MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified);
        MenuButton.Measure(wrap, wrap);
        VrButton?.Measure(wrap, wrap);
        OpenButton.Measure(wrap, wrap);
        FpsText.Measure(wrap, wrap);
        InfoText.Measure(wrap, wrap);
        RecText?.Measure(wrap, wrap);
        TasBar?.Measure(wrap, wrap);
        if (CanvasPanel is { Visibility: not ViewStates.Gone } cp)
        {
            var cr = CanvasRect(w, h);
            cp.Measure(MeasureSpec.MakeMeasureSpec(Math.Max(0, cr.Width()), MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(Math.Max(0, cr.Height()), MeasureSpecMode.Exactly));
        }
        MenuOverlay?.Measure(MeasureSpec.MakeMeasureSpec(w, MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(h, MeasureSpecMode.Exactly));
        SettingsView?.Measure(MeasureSpec.MakeMeasureSpec(w, MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(h, MeasureSpecMode.Exactly));
        ComputerKeyboardView?.Measure(MeasureSpec.MakeMeasureSpec(w, MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(h, MeasureSpecMode.Exactly));
        if (KeyboardView is { Visibility: not ViewStates.Gone } kv)
        {
            var kr = KeyboardRect(w, h);
            kv.Measure(MeasureSpec.MakeMeasureSpec(kr.Width(), MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(Math.Max(0, kr.Height()), MeasureSpecMode.Exactly));
        }
        if (PlayerView != null)
        {
            var (top, left, right) = Insets(w, h);
            PlayerView.Measure(MeasureSpec.MakeMeasureSpec(w - left - right - 2 * OverscanX, MeasureSpecMode.Exactly),
                MeasureSpec.MakeMeasureSpec(h - top - 2 * OverscanY, MeasureSpecMode.Exactly));
        }
    }
}

[Activity(Label = "@string/app_name", MainLauncher = true, Exported = true,
    Theme = "@style/BeamRacer.Fullscreen",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density | ConfigChanges.LayoutDirection,
    ScreenOrientation = ScreenOrientation.Unspecified)]
// Android TV / Google TV home screen (the banner is in AndroidManifest.xml)
[IntentFilter(new[] { Intent.ActionMain }, Categories = new[] { Intent.CategoryLeanbackLauncher })]
public partial class MainActivity : Activity
{
    const int RequestOpen = 1, RequestPatch = 2, RequestBios = 3, RequestLibrary = 70;
    const string PrefFdsBios = "fds_bios";   // NesCore.FdsBiosChoice: 0 auto, 1 built-in, 2 original only, 3 library
    const string Prefs = "nesemu", PrefUri = "last_uri", PrefPatch = "last_patch", PrefFps = "show_fps", PrefRewind = "rewind",
        PrefFfSpeed = "ff_speed", PrefSpeed = "emu_speed", PrefPitchAudio = "pitch_audio", PrefStereoAudio = "stereo_audio", PrefVolume = "volume", PrefMuted = "muted", PrefSkip = "frameskip", PrefRunAhead = "run_ahead", PrefZapper = "zapper", PrefNoSpriteLimit = "no_sprite_limit", PrefOamCorruption = "oam_corruption", PrefCpuRev = "cpu_revision", PrefPpuRev = "ppu_revision", PrefSuggestedRev = "suggested_revisions", PrefRegion = "console_region", PrefHdPacks = "hd_packs",
        PrefPort1 = "port1", PrefPort2 = "port2", PrefExp = "expansion", PrefFourScore = "fourscore", PrefAutoDev = "auto_devices",
        PrefTurbo = "turbo_rate", PrefShowTurbo = "show_turbo", PrefMic = "mic_button", PrefSafeZone = "safe_zone", PrefFourWay = "dpad_4way",
        PrefSlowdownMark = "slowdown_mark", PrefReduceSlowdown = "reduce_slowdown", PrefPal60 = "pal60",
        PrefRewindSpeed = "rewind_speed", PrefRewindSeconds = "rewind_seconds", PrefRewindStates = "rewind_states";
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

    public MainActivity() { _fpsTick = UpdateFps; _infoTick = UpdateInfo; _recTick = UpdateRec; }

    protected override void AttachBaseContext(Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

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
        GameLayout.SafeZone = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefSafeZone, true);
        ApplySavedPalette();

        _host = new EmulatorHost(_input, FilesDir!.AbsolutePath);
        InitLuaHostEvents(); // MainActivity.Lua.cs
        _host.InitFds();
        _host.InitPlugins(); // the plugin platforms built into the APK (src/NesAndroid/plugins, EmulatorHost.Plugins.cs)
        FdsBios.Choice = (FdsBiosChoice)Math.Clamp(Store.GetInt(PrefFdsBios, 0), 0, 3);
        _host.HdPackRoots = new[] { FilesDir!.AbsolutePath, GetExternalFilesDir(null)?.AbsolutePath }.Where(p => p != null).ToArray()!;
        _host.UseHdPacks = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefHdPacks, true);
        NesAndroid.Debug.DebugHub.Host = _host;
        _host.Nes.Ppu.RemoveSpriteLimit = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefNoSpriteLimit, false);
        _host.Nes.Ppu.EmulateOamCorruption = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefOamCorruption, false);
        LoadConsolePrefs();
        LoadGameBoyPrefs(); // MainActivity.GameBoy.cs
        LoadSnesGbaPrefs(); // MainActivity.Consoles.cs
        LoadCommodorePrefs(); // MainActivity.Commodore.cs
        LoadAtari8Prefs(); // MainActivity.Atari8.cs
        LoadN64Prefs(); // MainActivity.Nintendo64.cs
        LoadSaturnPrefs(); // MainActivity.Saturn.cs
        LoadMsxPrefs(); // MainActivity.Msx.cs
        InitSensors(); // camera and tilt (MainActivity.GameBoySensors.cs)
        _host.ApplyDisplay(DisplayPrefs.Load(this));
        _host.Error += msg => RunOnUiThread(() => Toast.MakeText(this, msg, ToastLength.Long)!.Show());
        InitAchievements();

        float d = Resources!.DisplayMetrics!.Density;
        var root = new GameLayout(this);
        root.SetBackgroundColor(Color.Black);

        _surface = new SurfaceView(this);
        _surface.Holder!.AddCallback(_host);
        InitCardboard(); // MainActivity.Cardboard.cs
        _controls = new TouchControlsView(this, _input) { Sampler = _host.Sampler };
        LoadRewindPrefs();
        _controls.Touched = () => { };
        LoadTownsPrefs(); // MainActivity.FmTowns.cs (after the touch controls exist)
        LoadSpeedPrefs();
        LoadInputPrefs(Store);

        var menu = new TextView(this) { Text = "☰" };
        menu.SetTextColor(Color.White);
        menu.TextSize = 22;
        menu.SetPadding((int)(12 * d), (int)(6 * d), (int)(12 * d), (int)(6 * d));
        menu.SetBackgroundColor(Color.Argb(90, 0, 0, 0));
        menu.Click += (_, _) => ToggleMenu();
        menu.Focusable = false; // touch opener; pads use their "Open menu" button
        GamepadInput.Init(this, _input);
        GamepadInput.HotkeyPressed = OnHotkey;
        GamepadInput.PadUsed = GamepadUsed;
        ApplyTouchMode();

        _openButton = UiUtil.StyleBtn(this, new Button(this) { Text = "Open game…" });
        _openButton.Click += (_, _) => OpenRomPicker();

        _fpsText = new TextView(this) { Typeface = UiUtil.MonoFace(this), TextSize = 11 }; // small: the timing lines under it fit a phone held upright
        _fpsText.SetTextColor(UiUtil.Good);
        _fpsText.SetShadowLayer(3, 1, 1, Color.Black);
        _fpsText.Visibility = _showFps ? ViewStates.Visible : ViewStates.Invisible;

        _infoText = new TextView(this);
        _infoText.SetTextColor(UiUtil.Warn);
        _infoText.TextSize = 12;
        _infoText.Typeface = UiUtil.MonoFace(this);
        _infoText.SetShadowLayer(3, 1, 1, Color.Black);
        root.InfoText = _infoText;
        root.Game = _surface; root.Controls = _controls; root.MenuButton = menu; root.OpenButton = _openButton; root.FpsText = _fpsText;
        GameLayout.InsetsChanged = () => _controls.Relayout();
        root.AddView(_surface);
        root.AddView(_controls);
        CreateFamilyKeyboard(root); // MainActivity.FamilyBasic.cs: over the touch controls while shown
        root.AddView(_fpsText);
        CreateKeyboardOverlay(root); // MainActivity.Keyboard.cs: above the touch controls
        root.AddView(_infoText); // after the SurfaceView: a view drawn before it is erased by its punch-through (the overlay was invisible)
        root.AddView(menu);
        CreateVrButton(root); // MainActivity.Cardboard.cs: next to the menu button
        root.AddView(_openButton);
        CreateTasBar(root); // MainActivity.Tas.cs
        InitNsf(root);
        CreateMenuPanel(root);
        CreateLuaCanvasPanel(root, 1); // MainActivity.Lua.cs: right above the game surface, under the touch controls
        SetContentView(root);
        InitTv(root); // MainActivity.Tv.cs

        _host.Start();
        LoadTasPrefs();
        InitMovieNetplay();
        InitVideo(root); // MainActivity.Video.cs
        MigrateOldPatches();
        LoadAutoStatePrefs(); // MainActivity.AutoStates.cs
        if (!OpenFromIntent(Intent)) LoadLastRom();
        MenuDumpFromIntent(Intent); // a test hook: logs the menu's rows for the scoping audit (MainActivity.Cardboard.cs)
        SettingsDumpFromIntent(Intent); // a test hook: shows and logs every page of Settings (MainActivity.Settings.cs)
        UpdateNsfView();
        if (LibraryActivity.DumpIntent(this, Intent) is { } dump) StartActivityForResult(dump, RequestLibrary); // a test hook: logs the library's rows
        else if (!_host.IsLoaded) StartActivityForResult(new Intent(this, typeof(LibraryActivity)), RequestLibrary);
    }

    void ApplyImmersive()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
#pragma warning disable CA1422 // obsolete on 35+, where edge-to-edge is enforced and the call does nothing; still needed on 30-34
            Window!.SetDecorFitsSystemWindows(false);
#pragma warning restore CA1422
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
        _host.ApplyDisplay(DisplayPrefs.Load(this));
        UpdatePictureArea();
        _host.UseGl = DisplayPrefs.LoadGl(this);
        _host.VsyncLock = DisplayPrefs.LoadVsync(this);
        UpdateRefresh();
        ApplyPreferredDisplayMode();
        if (_displayListener == null)
            try
            {
                _displayListener = new DisplayListener(this);
                ((Android.Hardware.Display.DisplayManager)GetSystemService(DisplayService)!).RegisterDisplayListener(_displayListener, null);
            }
            catch { _displayListener = null; }
        ApplyImmersive();
        RefreshGameTitle(); // a patched game may have been renamed in the library
        GamepadInput.Monitoring = false;
        ApplyTouchMode(); // may have been changed on the controller setup screen
        NsfLeaveBackground();
        _host.LifecyclePaused = false;
        UpdateOpenButton();
        ScheduleFps();
        if (_settingsOpen) RefreshPanel(); // back from a file picker or a screen the Settings screen opened: its rows say what changed
    }

    protected override void OnPause()
    {
        if (!NsfEnterBackground()) _host.LifecyclePaused = true; // NSF music keeps playing in the background (NsfPlaybackService)
        _host.SaveBatteryLocked();
        _host.ReleaseSensors(); // camera off and tilt sensor unregistered in the background; reopened when the game needs them
        SyncInBackground(null); // save sync folder (MainActivity.Sync.cs)
        _input.Touch = 0; GamepadInput.ReleaseAll();
        base.OnPause();
    }

    protected override void OnStop()
    {
        StopVideoForBackground(); // a recording is saved when the app leaves the screen (MainActivity.Video.cs)
        // Android may end the process while the app is in the background: the "on close" auto state is written now
        // (EmulatorHost.Close.cs), so the next start can resume where the user left off
        if (_host.SaveCloseState() is { } note) Toast.MakeText(this, note, ToastLength.Short)!.Show();
        base.OnStop();
    }

    protected override void OnDestroy()
    {
        _destroyed = true;
        if (_displayListener != null)
            try { ((Android.Hardware.Display.DisplayManager)GetSystemService(DisplayService)!).UnregisterDisplayListener(_displayListener); } catch { }
        if (NesAndroid.Debug.DebugHub.Host == _host) NesAndroid.Debug.DebugHub.Host = null;
        GamepadInput.HotkeyPressed = null; GamepadInput.PadUsed = null;
        NsfLeaveBackground();
        _host.Stop();
        _host.Achievements?.Dispose();
        base.OnDestroy();
    }

    /// <summary>
    /// Current and highest refresh rate of this window's display. The emulation asks for 60 or 120 Hz to suit the speed
    /// (EmulatorHost.RequestFrameRate); the listener tracks the mode it actually got, which the pacing and frame cap use.
    /// </summary>
    void UpdateRefresh()
    {
        try
        {
            var d = WindowManager!.DefaultDisplay!;
            _host.DisplayRefreshHz = d.RefreshRate;
            float max = 0;
            foreach (var m in d.GetSupportedModes() ?? []) max = Math.Max(max, m.RefreshRate);
            if (max > 0) _host.MaxRefreshHz = max;
        }
        catch { }
    }

    DisplayListener? _displayListener;
    sealed class DisplayListener(MainActivity a) : Java.Lang.Object, Android.Hardware.Display.DisplayManager.IDisplayListener
    {
        public void OnDisplayAdded(int displayId) { }
        public void OnDisplayRemoved(int displayId) { }
        public void OnDisplayChanged(int displayId) { if (!a._destroyed) a.UpdateRefresh(); }
    }

    // ------------------------------------------------------------ menu actions (called by the menu panel, MainActivity.Menu.cs)
    ISharedPreferences Store => GetSharedPreferences(Prefs, FileCreationMode.Private)!;

    void OpenLibrary() => StartActivityForResult(new Intent(this, typeof(LibraryActivity)), RequestLibrary);
    void OpenControllerSetup() => StartActivity(new Intent(this, typeof(ControllerSetupActivity)));
    void OpenCheats() => StartActivity(new Intent(this, typeof(CheatsActivity)));
    void OpenRamSearch() => StartActivity(new Intent(this, typeof(NesAndroid.Debug.DebugActivity)).PutExtra("tab", NesAndroid.Debug.DebugActivity.RamSearchTab));
    void OpenDebug() => StartActivity(new Intent(this, typeof(NesAndroid.Debug.DebugActivity)));
    void OpenNetplay() => StartActivity(new Intent(this, typeof(NetplayActivity)));
    void TogglePause() { _host.SetPausedSynced(!_host.UserPaused); UpdateTasBar(); }

    /// <summary>Game speed while fast-forward is not held: 100 normal, 25-75 slow motion, 150-300 faster, 0 unlimited (NesCore.Pacing.SpeedChoices).</summary>
    /// <summary>A turned picture, or a portrait handheld frame (the whole case is shown above the touch controls), changes the
    /// portrait game area's height (<see cref="GameLayout.PictureAspect"/>): re-places the picture and the touch controls when
    /// it changed.</summary>
    void UpdatePictureArea()
    {
        double aspect = NesCore.Display.TvFrame.PreferredViewAspect(_host.Display);
        if (aspect == GameLayout.PictureAspect) return;
        GameLayout.PictureAspect = aspect;
        _surface.Parent?.RequestLayout();
        _controls.Relayout();
    }

    /// <summary>Camera cutout / rounded-corner safe zone on or off: re-places the picture, buttons and touch controls.</summary>
    void SetSafeZone(bool on)
    {
        GameLayout.SafeZone = on;
        Store.Edit()!.PutBoolean(PrefSafeZone, on)!.Apply();
        _surface.Parent?.RequestLayout();
        _controls.Relayout();
    }

    void SetGameSpeed(int percent) { _host.SpeedPercent = percent; Store.Edit()!.PutInt(PrefSpeed, percent)!.Apply(); }
    /// <summary>Fast-forward speed percent (0 = unlimited).</summary>
    void SetFastForward(int percent) { _host.FastForwardPercent = percent; Store.Edit()!.PutInt(PrefFfSpeed, percent)!.Apply(); }
    /// <summary>-1 = auto, else frames skipped per shown frame.</summary>
    void SetFrameSkip(int skip) { _host.FrameSkip = skip; Store.Edit()!.PutInt(PrefSkip, skip)!.Apply(); }
    void SetRunAhead(int frames) { _host.RunAhead = Math.Clamp(frames, 0, 4); Store.Edit()!.PutInt(PrefRunAhead, _host.RunAhead)!.Apply(); }
    void SetReduceSlowdown(int mode)
    {
        _host.ReduceSlowdown = (SlowdownReduction)Math.Clamp(mode, 0, (int)SlowdownReduction.Fixed100);
        Store.Edit()!.PutInt(PrefReduceSlowdown, (int)_host.ReduceSlowdown)!.Apply();
    }
    void SetPitchAudio(bool on) { _host.PitchCorrectAudio = on; Store.Edit()!.PutBoolean(PrefPitchAudio, on)!.Apply(); }
    void SetStereoAudio(bool on) { _host.StereoAudio = on; Store.Edit()!.PutBoolean(PrefStereoAudio, on)!.Apply(); }
    /// <summary>The master volume and mute (Speed &amp; audio, the Volume / Mute hotkeys); <paramref name="announce"/>: a toast names the level.</summary>
    void SetVolume(int volume, bool muted, bool announce)
    {
        _host.Volume = NesCore.Audio.MasterVolume.Clamp(volume);
        _host.Muted = muted;
        Store.Edit()!.PutInt(PrefVolume, _host.Volume)!.PutBoolean(PrefMuted, muted)!.Apply();
        if (announce) Toast.MakeText(this, NesCore.Audio.MasterVolume.Message(_host.Volume, muted), ToastLength.Short)!.Show();
    }
    void SetPal60(bool on)
    {
        _host.Pal60 = on; Store.Edit()!.PutBoolean(PrefPal60, on)!.Apply();
        if (_host.Netplay is { Role: NetplayRole.Host } np && _host.SetSessionSpeed(np.SpeedPercent, on) is { } err) Toast.MakeText(this, err, ToastLength.Long)!.Show(); // the session follows the host
    }
    void SetRemoveSpriteLimit(bool on) { _host.RemoveSpriteLimit = on; Store.Edit()!.PutBoolean(PrefNoSpriteLimit, on)!.Apply(); }
    void LoadConsolePrefs()
    {
        var p = Store;
        _host.CpuRevisionSetting = ConsoleRevisions.ParseCpu(p.GetString(PrefCpuRev, "auto"));
        _host.PpuRevisionSetting = ConsoleRevisions.ParsePpu(p.GetString(PrefPpuRev, "auto"));
        _host.UseSuggestedRevisions = p.GetBoolean(PrefSuggestedRev, false);
        _host.RegionSetting = ConsoleRevisions.ParseRegion(p.GetString(PrefRegion, "auto"));
    }

    /// <summary>Stores the console settings and re-inserts a running NES game on the new console.</summary>
    void SaveConsolePrefs()
    {
        Store.Edit()!.PutString(PrefCpuRev, ConsoleRevisions.Key(_host.CpuRevisionSetting))!
            .PutString(PrefPpuRev, ConsoleRevisions.Key(_host.PpuRevisionSetting))!
            .PutBoolean(PrefSuggestedRev, _host.UseSuggestedRevisions)!
            .PutString(PrefRegion, ConsoleRevisions.RegionKey(_host.RegionSetting))!.Apply();
        if (_host.NesActive) RestartConsole(); // another system's game runs on: it has no NES revision
    }

    void SetOamCorruption(bool on) { _host.EmulateOamCorruption = on; Store.Edit()!.PutBoolean(PrefOamCorruption, on)!.Apply(); }

    void SetRewind(bool on)
    {
        _host.RewindEnabled = _controls.RewindVisible = on;
        Store.Edit()!.PutBoolean(PrefRewind, on)!.Apply();
        _controls.Invalidate();
    }

    /// <summary>Rewind on / off, its speed and length, and whether states keep the history (OnCreate, and Cancel in Settings).</summary>
    void LoadRewindPrefs()
    {
        var rp = Store;
        _host.RewindEnabled = _controls.RewindVisible = rp.GetBoolean(PrefRewind, true);
        _host.RewindSpeed = RewindBuffer.ValidSpeed(rp.GetInt(PrefRewindSpeed, 1));
        _host.RewindSeconds = RewindBuffer.ValidLength(rp.GetInt(PrefRewindSeconds, 30));
        _host.RewindInStates = rp.GetBoolean(PrefRewindStates, false);
    }

    /// <summary>Speed, fast-forward, frameskip, run-ahead, the NES's overclock, the sound and the slowdown mark (OnCreate, and Cancel
    /// in Settings).</summary>
    void LoadSpeedPrefs()
    {
        var p = Store;
        _host.FastForwardPercent = p.GetInt(PrefFfSpeed, 300);
        _host.FrameSkip = p.GetInt(PrefSkip, -1);
        _host.RunAhead = Math.Clamp(p.GetInt(PrefRunAhead, 0), 0, 4);
        _host.ReduceSlowdown = (SlowdownReduction)Math.Clamp(p.GetInt(PrefReduceSlowdown, 0), 0, (int)SlowdownReduction.Fixed100);
        _host.SpeedPercent = p.GetInt(PrefSpeed, 100);
        _host.PitchCorrectAudio = p.GetBoolean(PrefPitchAudio, true);
        _host.StereoAudio = p.GetBoolean(PrefStereoAudio, true);
        _host.Volume = NesCore.Audio.MasterVolume.Clamp(p.GetInt(PrefVolume, NesCore.Audio.MasterVolume.Max));
        _host.Muted = p.GetBoolean(PrefMuted, false);
        _host.Pal60 = p.GetBoolean(PrefPal60, false);
        _host.Slowdown.Enabled = p.GetBoolean(PrefSlowdownMark, true);
    }

    void SetRewindSpeed(int i) { _host.RewindSpeed = RewindBuffer.Speeds[i]; Store.Edit()!.PutInt(PrefRewindSpeed, _host.RewindSpeed)!.Apply(); }
    void SetRewindSeconds(int i) { _host.RewindSeconds = RewindBuffer.Lengths[i]; Store.Edit()!.PutInt(PrefRewindSeconds, _host.RewindSeconds)!.Apply(); }
    void SetRewindInStates(bool on) { _host.RewindInStates = on; Store.Edit()!.PutBoolean(PrefRewindStates, on)!.Apply(); }

    void SetSlowdownMark(bool on) { _host.Slowdown.Enabled = on; Store.Edit()!.PutBoolean(PrefSlowdownMark, on)!.Apply(); }

    void SetShowFps(bool on)
    {
        _showFps = on;
        Store.Edit()!.PutBoolean(PrefFps, on)!.Apply();
        _fpsText.Visibility = on ? ViewStates.Visible : ViewStates.Invisible;
        ScheduleFps();
    }

    string RunAheadHint => _host.RunAhead == 0
        ? "Run-ahead hides input lag by emulating extra frames ahead."
        : "Run-ahead " + _host.RunAhead + ": " + (_host.RunAhead + 1) + "x emulation CPU per frame (more battery; lower it if the game slows down).";

    static string ReduceSlowdownHint => "Gives games extra processing time so they slow down less than on a real NES. Adaptive adds it only while "
        + "a game is slowing down; the fixed amounts add it to every frame (more battery). Off for netplay, movies and hardcore achievements.";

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
        _host.AutoDevicesSetting = _autoDev = p.GetBoolean(PrefAutoDev, true);
        LoadPortPrefs(); // MainActivity.Ports.cs
        _turboRate = p.GetInt(PrefTurbo, 15);
        _showTurbo = p.GetBoolean(PrefShowTurbo, false);
        _micBtn = p.GetBoolean(PrefMic, false);
        _controls.ShowTurbo = _showTurbo; _controls.MicVisible = _micBtn;
        _controls.FourWay = p.GetBoolean(PrefFourWay, false);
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
        if (GamepadInput.Ready) GamepadInput.Router.Mahjong = c.Expansion == ExpansionDevice.JissenMahjong; // player 1's bindings drive it
        bool Is(PortDevice d) => !c.FourScore && (c.Port1 == d || c.Port2 == d);
        _controls.ZapperMode = Is(PortDevice.Zapper);
        _controls.MapToNes = (double x, double y, out int nx, out int ny) => _host.SurfaceToNes(x - _surface.Left, y - _surface.Top, out nx, out ny); // aim through the display geometry (aspect, crop, scaling); the surface may sit below the safe zone
        _controls.PaddleMode = Is(PortDevice.Arkanoid) || c.Expansion == ExpansionDevice.ArkanoidFamicom;
        _controls.PowerPadMode = Is(PortDevice.PowerPadA) || Is(PortDevice.PowerPadB);
        if (c.Expansion != ExpansionDevice.FamilyBasicKeyboard && _fbView != null) SetFamilyKeyboard(false);
        if (!_controls.ZapperMode) _host.Sampler.AimX = _host.Sampler.AimY = -1;
        _controls.Invalidate();
    }

    /// <summary>Turbo rates offered by the menu stepper (presses per second; the period is 60 / rate frames).</summary>
    static readonly int[] TurboRates = { 5, 6, 10, 12, 15, 20, 30 };

    void SetPortDevice(int port, PortDevice d)
    {
        var c = _host.Nes.InputConfig;
        if (port == 1) c.Port1 = d; else c.Port2 = d;
        SetInputConfig(c, true);
    }

    void SetExpansion(ExpansionDevice d) { var c = _host.Nes.InputConfig; c.Expansion = d; SetInputConfig(c, true); }
    void SetFourScore(bool on) { var c = _host.Nes.InputConfig; c.FourScore = on; SetInputConfig(c, true); }
    void SetAutoDevices(bool on) { _host.AutoDevicesSetting = _autoDev = on; Store.Edit()!.PutBoolean(PrefAutoDev, on)!.Apply(); }

    void SetTurboRate(int rate)
    {
        _turboRate = rate;
        _host.Sampler.TurboPeriod = TurboPeriod();
        Store.Edit()!.PutInt(PrefTurbo, rate)!.Apply();
    }

    /// <summary>Next / previous entry of <see cref="TurboRates"/> from the current rate.</summary>
    void StepTurboRate(int dir)
    {
        int i = 0;
        while (i < TurboRates.Length - 1 && TurboRates[i] < _turboRate) i++;
        if (dir < 0 && TurboRates[i] >= _turboRate) i--;
        else if (dir > 0 && TurboRates[i] <= _turboRate) i++;
        SetTurboRate(TurboRates[Math.Clamp(i, 0, TurboRates.Length - 1)]);
    }

    void SetFourWay(bool on) { _controls.FourWay = on; Store.Edit()!.PutBoolean(PrefFourWay, on)!.Apply(); }
    void SetShowTurbo(bool on) { _showTurbo = _controls.ShowTurbo = on; Store.Edit()!.PutBoolean(PrefShowTurbo, on)!.Apply(); _controls.Invalidate(); }
    void SetMicButton(bool on) { _micBtn = _controls.MicVisible = on; Store.Edit()!.PutBoolean(PrefMic, on)!.Apply(); _controls.Invalidate(); }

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
            var px = _host.GrabHdFrame(out int sw, out int sh); // HD pack picture at its own resolution
            if (px == null)
            {
                px = _host.GrabFrame(out sw, out sh); // the console's picture: 256x240 (NES), 160x144 (Game Boy)
                if (px == null) { Toast.MakeText(this, "No ROM loaded", ToastLength.Short)!.Show(); return; }
                if (_host.NesActive) px = _host.AddLuaOverlay(px, ref sw, ref sh); // Lua overlay (if a script is drawing) burned in at 4x
            }
            int q = _host.Display.QuarterTurns;
            if (q != 0) // as the screen shows it: a tate game upright
            {
                var u = new uint[px.Length];
                System.Buffer.BlockCopy(px, 0, u, 0, px.Length * 4);
                u = NesCore.Display.FrameFilter.Turned(u, sw, sh, q, out sw, out sh);
                System.Buffer.BlockCopy(u, 0, px, 0, px.Length * 4);
            }
            string where = ScreenshotSaver.Save(this, px, sw, sh, _host.SaveBase ?? "nes");
            Toast.MakeText(this, "Screenshot saved: " + where, ToastLength.Long)!.Show();
        }
        catch (Exception ex) { Toast.MakeText(this, "Screenshot failed: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    void DoState(int slot, bool save)
    {
        try
        {
            if (save) { _host.SaveState(slot); Toast.MakeText(this, "Saved state " + slot, ToastLength.Short)!.Show(); SyncInBackground(_host.SaveBase); }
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
        _fpsText.Text = _host.Fps.ToString("0.0", CultureInfo.InvariantCulture) + " fps" + (_host.RateText is { Length: > 0 } rt ? " " + rt : "") + (_host.PacingLocked ? $" vsync {_host.MeasuredRefreshHz:0.00} Hz, audio x{_host.AudioRatio:0.0000}" : "") + (_host.GlActive ? " GL" : "") + "\n" + _host.FrameTimingText; // frame timing (EmulatorHost.FrameTiming.cs)
        _fpsText.PostDelayed(_fpsTick, 500);
    }

    void UpdateOpenButton()
    {
        _openButton.Visibility = _host.IsLoaded ? ViewStates.Gone : ViewStates.Visible;
        FocusOpenButtonOnTv(); // MainActivity.Tv.cs
        UpdateBackCallback();
    }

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
        if (HandleHdPackResult(requestCode, resultCode, data)) return;
        if (HandleBootRomResult(requestCode, resultCode, data)) return;
        if (HandleGbaBiosResult(requestCode, resultCode, data)) return;
        if (HandleCbmRomResult(requestCode, resultCode, data)) return;
        if (HandleA8RomResult(requestCode, resultCode, data)) return;
        if (HandleMsxRomResult(requestCode, resultCode, data)) return;
        if (HandleTownsRomResult(requestCode, resultCode, data)) return;
        if (HandleAddOnResult(requestCode, resultCode, data)) return;
        if (HandleMarsBiosResult(requestCode, resultCode, data)) return;
        if (HandleMcdBiosResult(requestCode, resultCode, data)) return; // MainActivity.SegaCd.cs
        if (HandlePs1BiosResult(requestCode, resultCode, data)) return; // MainActivity.PlayStation.cs
        if (HandleSaturnBiosResult(requestCode, resultCode, data)) return; // MainActivity.Saturn.cs
        if (HandleCameraPictureResult(requestCode, resultCode, data)) return;
        if (HandleMovieResult(requestCode, resultCode, data)) return;
        if (HandleLuaResult(requestCode, resultCode, data)) return;
        if (HandleMusicListResult(requestCode, resultCode, data)) return; // MainActivity.Playlists.cs
        if (BatteryTransfer.HandleResult(this, _host, requestCode, resultCode, data)) return;
        if (HandleSyncResult(requestCode, resultCode, data)) return;
        if (HandleNsfResult(requestCode, resultCode, data)) return;
        if (HandleTapeResult(requestCode, resultCode, data)) return; // MainActivity.FamilyBasic.cs
        if (requestCode == RequestLibrary && resultCode == Result.Ok && data != null)
        {
            if (data.GetBooleanExtra(LibraryActivity.ExtraPick, false)) { OpenRomPicker(); return; }
            var patch = data.GetStringExtra(LibraryActivity.ExtraPatch);
            bool cardboard = data.GetBooleanExtra(LibraryActivity.ExtraCardboard, false); // the library's "Play in Cardboard"
            if (data.Data != null)
            {
                // entered once the screen is back, and after the resume / save copy dialogs of the load (MainActivity.AutoStates.cs)
                if (patch != null) { if (OpenPatched(data.Data, Android.Net.Uri.Parse(patch)!) && cardboard) EnterCardboardWhenDialogsClose(); }
                else if (LoadRomFromUri(data.Data) && cardboard) EnterCardboardWhenDialogsClose();
            }
            return;
        }
        if (requestCode == RequestPatch)
        {
            if (resultCode == Result.Ok && data?.Data != null) OnPatchPicked(data.Data);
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
                    var (u, p) = _pendingDisk.Value; _pendingDisk = null;
                    LoadRomFromUri(u, patchUri: p);
                }
            }
            catch (Exception ex) { Toast.MakeText(this, "BIOS error: " + ex.Message, ToastLength.Long)!.Show(); }
            return;
        }
        if (requestCode != RequestOpen || resultCode != Result.Ok || data?.Data == null) return;
        var uri = data.Data;
        try { ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission); } catch { }
        LoadRomFromUri(uri);
    }

    /// <summary>An FDS image waiting for the BIOS to be chosen: its uri and patch.</summary>
    (Android.Net.Uri uri, Android.Net.Uri? patch)? _pendingDisk;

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
            .SetMessage("FDS BIOS is set to \"Original only\", and no disksys.rom (8 KB) has been chosen yet. Choose your own copy, or set FDS BIOS to Built-in in the menu.")!
            .SetPositiveButton("Choose file…", (_, _) => OpenBiosPicker())!
            .SetNegativeButton("Cancel", (_, _) => _pendingDisk = null)!
            .Show();
    }

    /// <summary>A game handed over by <see cref="OpenWithActivity"/> ("Open with" in a file manager). Returns true if it loaded.</summary>
    bool OpenFromIntent(Intent? i)
    {
        if (i?.Data is not { } uri || !i.GetBooleanExtra(OpenWithActivity.ExtraOpen, false)) return false;
        i.PutExtra(OpenWithActivity.ExtraOpen, false); // once
        CloseMenu();
        return LoadRomFromUri(uri);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        if (OpenFromIntent(intent)) Intent = intent;
        MenuDumpFromIntent(intent); // any intent with the test hook, not only one that opens a game (a warm start: am start without -S)
        SettingsDumpFromIntent(intent);
    }

    /// <summary>Every picker this screen opens goes through <see cref="Tv.Picker"/> (TVs often have none).</summary>
    public override void StartActivityForResult(Intent? intent, int requestCode)
    {
        if (Tv.Picker(this, intent) is { } i) base.StartActivityForResult(i, requestCode);
    }

    void LoadLastRom()
    {
        var s = Store.GetString(PrefUri, null);
        if (string.IsNullOrEmpty(s)) return;
        var p = Store.GetString(PrefPatch, null); // the last game was a patched one: reopen it patched
        try { LoadRomFromUri(Android.Net.Uri.Parse(s)!, quiet: true, patchUri: string.IsNullOrEmpty(p) ? null : Android.Net.Uri.Parse(p), resume: true); } catch { }
    }

    string DisplayName(Android.Net.Uri uri) => PatchStore.DisplayName(this, uri, "rom.nes");

    byte[] ReadUri(Android.Net.Uri uri)
    {
        using var s = ContentResolver!.OpenInputStream(uri) ?? throw new IOException("Cannot open file");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Loads a ROM, unpatched or with <paramref name="patchUri"/> (a patched game: its own identity, saves and library entry, remembered
    /// on success). Opening a ROM never applies a patch by itself. A patch that does not fit (or cannot be read) is reported and the
    /// running game keeps running unchanged. Remembers the game for the next start. <paramref name="resume"/>: the game the last
    /// start resumed (not a play: the "Most played" count is left as it is).
    /// </summary>
    bool LoadRomFromUri(Android.Net.Uri uri, bool quiet = false, Android.Net.Uri? patchUri = null, bool resume = false)
    {
        try
        {
            string name = DisplayName(uri);
            if (name.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase)) { OpenPlaylist(uri); return true; } // its files are its library folder's (MainActivity.Playlists.cs)
            bool disc = NesCore.Systems.RomFiles.IsCdName(name) || IsZippedDisc(uri, name);
            if (disc) PrepareDiscSource(uri, name); // a CD (or a zip holding one) is read in place (MainActivity.SegaCd.cs)
            else _host.DiscSource = null;
            PrepareGwArtwork(uri); // a Game & Watch unit's .mgw beside it or in the library (MainActivity.GameAndWatch.cs)
            byte[] bytes = disc ? [] : ReadUri(uri);
            byte[]? patch = null; string? patchName = null;
            if (patchUri != null)
            {
                try { patch = ReadUri(patchUri); patchName = PatchStore.DisplayName(this, patchUri, "patch.ips"); }
                catch (Exception ex)
                {
                    if (!quiet) ShowMessage("Patch not accessible", "The patch file can no longer be opened (moved, deleted or access revoked).\n\n" + ex.Message +
                                            (_host.IsLoaded ? "\n\nThe current game keeps running." : ""));
                    return false;
                }
            }
            SyncBeforeLoad(EmulatorHost.SaveBaseFor(name, patch != null ? patchName ?? "patch" : null)); // newest saves of this game (MainActivity.Sync.cs)
            _gameDoc = uri; // the music's folder, for adding a track to a playlist (MainActivity.Playlists.cs)
            try { _host.MsuMedia = disc ? null : SnesMsuMediaFor(uri, name); _host.LoadRom(bytes, name, patch, patchName); }
            catch (NesCore.FdsBiosMissingException)
            {
                if (quiet) return false;
                _pendingDisk = (uri, patchUri);
                AskForBios();
                return false;
            }
            catch (Exception ex) when (UnsupportedGameMessage(ex) is { } why) // MainActivity.Consoles.cs
            {
                if (!quiet) ShowMessage("Cannot run this game", why + (_host.IsLoaded ? "\n\nThe current game keeps running." : ""));
                return false;
            }
            catch (InvalidDataException ex) when (patch != null)
            {
                if (!quiet) ShowMessage("Patch does not fit", "\"" + patchName + "\" cannot be applied to \"" + name + "\":\n" + ex.Message +
                                        (_host.IsLoaded ? "\n\nThe current game keeps running unchanged." : ""));
                return false;
            }
            finally { _host.MsuMedia = null; }
            string key = NesCore.Library.RomIndex.KeyForRom(disc ? _host.GameImage ?? bytes : bytes); // a disc: by its identity
            _romUri = uri; _patchUri = patchUri; _romKey = key;
            var count = NesCore.Library.PlayCount.ForLoad(patched: patchUri != null, resumed: resume); // a resumed game is no play
            if (patchUri != null)
            {
                PatchStore.Touch(this, uri.ToString()!, patchUri.ToString()!, name, patchName!, key);
                if (count.Patched) LibraryStore.CountPatchedPlay(this, uri.ToString()!, patchUri.ToString()!);
            }
            else
            {
                LibraryStore.Touch(this, uri.ToString()!, name, key, _host.RunningSystem, count: count.Plain);
                PatchStore.AdoptRom(this, uri.ToString()!, name, key);
            }
            var ed = Store.Edit()!.PutString(PrefUri, uri.ToString())!;
            if (patchUri != null) ed.PutString(PrefPatch, patchUri.ToString()); else ed.Remove(PrefPatch);
            ed.Apply();
            RefreshGameTitle();
            UpdatePictureArea(); // a handheld system's frame wants a taller portrait game area
            if (_host.PatchStatus != null) Toast.MakeText(this, _host.PatchStatus, ToastLength.Short)!.Show();
            AutoSelectDevices();
            ApplyConsoleControls(); // MainActivity.Consoles.cs
            AskCameraPermissionIfNeeded(); // a camera game (MainActivity.GameBoySensors.cs)
            UpdateOpenButton();
            ApplyPreferredDisplayMode(); // 50 / 60 Hz to suit the game's region (MainActivity.Tas.cs)
            SyncInBackground(null); // the previous game's battery save was flushed by the load
            UpdateNsfView();
            GameStarted3D(); // the 3-D button and hint (MainActivity.Cardboard.cs)
            OfferResume(); // "Resume where you left off" (MainActivity.AutoStates.cs)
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
        if (GamepadInput.Settings.TouchMode == 0 && !_controls.Hidden) { _controls.Hidden = true; _controls.Invalidate(); }
    }

    /// <summary>On-screen controls: hide when a controller is used (default), always shown, or never shown.</summary>
    void ApplyTouchMode()
    {
        int m = GamepadInput.Settings.TouchMode;
        _controls.TouchMode = m;
        if (m == 1 && _controls.Hidden) _controls.Hidden = false;
        _controls.Invalidate();
    }

    int _stateSlot = 1;

    /// <summary>Hotkeys from a controller / keyboard (InputMap.cs). Hold-type ones (fast forward, rewind, mic) arrive through InputState.</summary>
    void OnHotkey(HotkeyAction h)
    {
        if (_destroyed) return;
        switch (h)
        {
            case HotkeyAction.Menu: OpenMenu(); break;
            case HotkeyAction.Pause: if (_host.IsLoaded) TogglePause(); break;
            case HotkeyAction.FastForwardToggle:
                _input.FastForwardLatched = !_input.FastForwardLatched;
                Toast.MakeText(this, _input.FastForwardLatched ? "Fast-forward on" : "Fast-forward off", ToastLength.Short)!.Show();
                break;
            case HotkeyAction.SaveState: if (_host.IsLoaded && !_host.NetplayActive) DoState(_stateSlot, save: true); break;
            case HotkeyAction.LoadState: if (_host.IsLoaded && !_host.NetplayActive) DoState(_stateSlot, save: false); break;
            case HotkeyAction.NextSlot:
            case HotkeyAction.PrevSlot:
                _stateSlot = (_stateSlot + (h == HotkeyAction.NextSlot ? 1 : StateSlots - 1)) % StateSlots;
                var t = _host.StateTime(_stateSlot);
                Toast.MakeText(this, "State slot " + _stateSlot + (t == null ? " (empty)" : " (" + t.Value.ToString("g", CultureInfo.CurrentCulture) + ")"), ToastLength.Short)!.Show();
                break;
            case HotkeyAction.Screenshot: TakeScreenshot(); break;
            case HotkeyAction.Reset: if (_host.IsLoaded) { _host.Reset(); Toast.MakeText(this, "Reset", ToastLength.Short)!.Show(); } break;
            case HotkeyAction.VsCoin: if (_host.Nes.Vs != null) InsertVsCoin(); break;
            case HotkeyAction.RecordVideo: ToggleVideo(); break; // MainActivity.Video.cs
            case HotkeyAction.VolumeUp: SetVolume(NesCore.Audio.MasterVolume.Up(_host.Volume), false, true); break;
            case HotkeyAction.VolumeDown: SetVolume(NesCore.Audio.MasterVolume.Down(_host.Volume), false, true); break;
            case HotkeyAction.Mute: SetVolume(_host.Volume, !_host.Muted, true); break;
            case >= HotkeyAction.NextFilter and <= HotkeyAction.PreviousTvFrame: CycleDisplay(h); break; // MainActivity.Palette.cs
        }
    }

    /// <summary>State slots 0-9 (as on desktop, so a shared sync folder lines up), shown in the menu's slot picker and cycled by the slot hotkeys.</summary>
    const int StateSlots = 10;

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e != null && e.Action != KeyEventActions.Multiple) _host.NoteKey((int)e.KeyCode, e.Action == KeyEventActions.Down); // emu.isKeyPressed
        // While the menu panel is open it gets D-pad/A/B navigation (MenuPanelKey); no game input.
        if (e != null && _settingsOpen) return SettingsKey(e) || base.DispatchKeyEvent(e); // the Settings screen (MainActivity.Settings.cs)
        if (e != null && _menuOpen) return MenuPanelKey(e) || base.DispatchKeyEvent(e);
        if (e != null && _swallowUp.Count > 0 && e.Action == KeyEventActions.Up && _swallowUp.Remove(e.KeyCode))
        {
            if (e.KeyCode == Keycode.Back) UpdateBackCallback();
            return true;
        }
        if (e != null)
        {
            if (e.KeyCode == Keycode.Menu && e.Action != KeyEventActions.Multiple)
            {
                if (e.Action == KeyEventActions.Down && e.RepeatCount == 0) OpenMenu();
                return true;
            }
            // a TV: Back opens the menu (held: quit); the D-pad moves the focus while no game runs or the NSF player shows
            switch (TvMode.RouteKey((int)e.KeyCode, _tv, _host.IsLoaded, UiScreenShown))
            {
                case TvMode.Route.Back: return TvBackKey(e); // MainActivity.Tv.cs
                case TvMode.Route.Ui: return UiKey(e);
            }
            if (KeyboardKey(e)) return true; // a physical keyboard on a computer (MainActivity.Keyboard.cs)
            if (HandleFamilyKey(e)) return true; // typing on the Family BASIC keyboard (MainActivity.FamilyBasic.cs)
            if (GamepadInput.HandleKey(e)) return true;
        }
        return base.DispatchKeyEvent(e);
    }

    public override bool DispatchGenericMotionEvent(MotionEvent? e)
    {
        // no game (or the NSF player): sticks and hats are left to the system, which turns them into D-pad keys for the focus
        if (e != null && !_menuOpen && !_settingsOpen && _host.IsLoaded && !UiScreenShown && GamepadInput.HandleMotion(e)) return true;
        return base.DispatchGenericMotionEvent(e);
    }
}
