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
    }
}

[Activity(Label = "NES Emu", MainLauncher = true, Exported = true,
    Theme = "@android:style/Theme.Material.NoActionBar.Fullscreen",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density | ConfigChanges.LayoutDirection,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class MainActivity : Activity
{
    const int RequestOpen = 1, RequestBios = 2;
    const string Prefs = "nesemu", PrefUri = "last_uri", PrefFps = "show_fps", PrefRewind = "rewind";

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

    public MainActivity() { _fpsTick = UpdateFps; }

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

        _host = new EmulatorHost(_input, FilesDir!.AbsolutePath);
        _host.InitFds();
        NesAndroid.Debug.DebugHub.Host = _host;
        _host.Error += msg => RunOnUiThread(() => Toast.MakeText(this, msg, ToastLength.Long)!.Show());

        float d = Resources!.DisplayMetrics!.Density;
        var root = new GameLayout(this);
        root.SetBackgroundColor(Color.Black);

        _surface = new SurfaceView(this);
        _surface.Holder!.AddCallback(_host);
        _controls = new TouchControlsView(this, _input);
        _host.RewindEnabled = _controls.RewindVisible = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefRewind, true);
        _controls.Touched = () => { };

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

        root.Game = _surface; root.Controls = _controls; root.MenuButton = menu; root.OpenButton = _openButton; root.FpsText = _fpsText;
        root.AddView(_surface);
        root.AddView(_controls);
        root.AddView(_fpsText);
        root.AddView(menu);
        root.AddView(_openButton);
        SetContentView(root);

        _host.Start();
        LoadLastRom();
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
        m.Add(0, 1, 0, "Open ROM");
        m.Add(0, 2, 1, "Reset")!.SetEnabled(_host.IsLoaded);
        m.Add(0, 3, 2, _host.UserPaused ? "Resume" : "Pause")!.SetEnabled(_host.IsLoaded);
        m.Add(0, 4, 3, _showFps ? "Hide FPS" : "Show FPS");
        m.Add(0, 7, 3, "Rewind enabled")!.SetCheckable(true)!.SetChecked(_host.RewindEnabled);
        m.Add(0, 9, 6, "Controllers…");
        m.Add(0, 8, 7, "Debug");
        var ss = m.AddSubMenu(0, 5, 4, "Save State")!;
        var ls = m.AddSubMenu(0, 6, 5, "Load State")!;
        for (int i = 1; i <= 3; i++) { ss.Add(0, 10 + i, i, "Slot " + i)!.SetEnabled(_host.IsLoaded); ls.Add(0, 20 + i, i, "Slot " + i)!.SetEnabled(_host.IsLoaded); }
        m.Add(0, 30, 8, _host.HasBios ? "Set FDS BIOS… (set)" : "Set FDS BIOS…");
        if (_host.IsFds)
        {
            var dm = m.AddSubMenu(0, 31, 9, "Disk side…")!;
            int cur = _host.DiskSide;
            dm.Add(0, 300, 0, "Eject")!.SetCheckable(true)!.SetChecked(cur == -1);
            for (int s = 0; s < _host.DiskSides; s++)
                dm.Add(0, 310 + s, s + 1, $"Disk {s / 2 + 1} side {(char)('A' + (s & 1))}")!.SetCheckable(true)!.SetChecked(cur == s);
        }
        popup.MenuItemClick += (_, e) =>
        {
            switch (e.Item!.ItemId)
            {
                case 1: OpenRomPicker(); break;
                case 30: OpenBiosPicker(); break;
                case 300: _host.EjectDisk(); break;
                case >= 310 and <= 389: _host.InsertDisk(e.Item.ItemId - 310); break;
                case 9: StartActivity(new Intent(this, typeof(ControllerSetupActivity))); break;
                case 8: StartActivity(new Intent(this, typeof(NesAndroid.Debug.DebugActivity))); break;
                case 2: _host.Reset(); break;
                case 3: _host.UserPaused = !_host.UserPaused; break;
                case >= 11 and <= 13: DoState(e.Item.ItemId - 10, save: true); break;
                case >= 21 and <= 23: DoState(e.Item.ItemId - 20, save: false); break;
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
        };
        popup.DismissEvent += (_, _) => _menuOpen = false;
        popup.Show();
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
        _fpsText.Text = _host.Fps.ToString("0.0") + " fps";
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

    bool LoadRomFromUri(Android.Net.Uri uri, bool quiet = false)
    {
        try
        {
            string name = DisplayName(uri);
            byte[] bytes;
            using (var s = ContentResolver!.OpenInputStream(uri) ?? throw new IOException("Cannot open file"))
            using (var ms = new MemoryStream())
            {
                s.CopyTo(ms);
                bytes = ms.ToArray();
            }
            try { _host.LoadRom(bytes, name); }
            catch (NesCore.FdsBiosMissingException)
            {
                if (quiet) return false;
                _pendingDisk = (bytes, name);
                AskForBios();
                return false;
            }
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
