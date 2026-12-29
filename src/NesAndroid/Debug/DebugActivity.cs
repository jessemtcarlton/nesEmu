using Android.Content.PM;
using Android.OS;
using Android.Views;

namespace NesAndroid.Debug;

/// <summary>Debug screen: CPU/PPU, memory, pattern tables, nametables, sprites on the NES; on the other systems the shared viewers
/// (tiles, layers, sprites, palettes, sound, memory: <see cref="CorePanel"/>). Shares the host via <see cref="DebugHub"/>.</summary>
[Activity(Label = "Debug", Theme = "@style/BeamRacer",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class DebugActivity : Activity
{
    static readonly string[] TabNames = { "CPU/PPU", "Memory", "Patterns", "Nametables", "Sprites", "Audio", "Debugger", "RAM search", "Chips", "Strict" };
    /// <summary>The tabs on the systems other than the NES (the RAM search keeps its index, <see cref="RamSearchTab"/>).</summary>
    static readonly string[] CoreTabNames = { "Tiles", "Layers", "Sprites", "Palettes", "Audio", "Memory", "Debugger", "RAM search", "Chips", "Strict" };
    /// <summary>Index of the "RAM search" tab (menu Game > RAM search opens the screen on it via the "tab" intent extra).</summary>
    public const int RamSearchTab = 7;
    /// <summary>Index of the "Debugger" tab (the NES's 6502 debugger, or the processor debugger).</summary>
    public const int DebuggerTab = 6;
    /// <summary>Index of the "Chips" tab (the chip debugger).</summary>
    public const int ChipsTab = 8;
    /// <summary>Index of the "Strict" tab (strict-hardware mode and the profiler).</summary>
    public const int StrictTab = 9;

    EmulatorHost? _host;
    DebugPanel[] _panels = null!;
    Button[] _tabButtons = null!;
    Button _runBtn = null!;
    FrameLayout _content = null!;
    int _tab;
    Handler? _handler;
    Java.Lang.IRunnable? _tick;
    bool _active;

    protected override void AttachBaseContext(Android.Content.Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _host = DebugHub.Host;
        if (_host == null) { Finish(); return; }
        Window!.AddFlags(WindowManagerFlags.KeepScreenOn);
        float d = Resources!.DisplayMetrics!.Density;

        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetBackgroundColor(UiUtil.Bg);
        root.SetFitsSystemWindows(true);

        bool nes = _host.NesActive;
        string[] tabNames;
        if (nes)
        {
            _panels = new DebugPanel[] { new CpuPanel(this), new MemoryPanel(this), new PatternPanel(this), new NametablePanel(this), new SpritesPanel(this), new AudioPanel(this),
                new DebuggerPanel(this, _host), new RamSearchPanel(this, _host), new ChipDebugPanel(this, _host), new StrictPanel(this, _host) };
            tabNames = TabNames;
        }
        else
        {
            // the shared viewers (InspectPanels.cs), the processor debugger (CpuDebugPanel.cs) and the tabs of every system
            _panels = new DebugPanel[] { new CoreTilesPanel(this), new CoreLayersPanel(this), new CoreSpritesPanel(this), new CorePalettesPanel(this), new CoreAudioPanel(this), new CoreMemoryPanel(this),
                new CpuDebugPanel(this, _host), new RamSearchPanel(this, _host), new ChipDebugPanel(this, _host), new StrictPanel(this, _host) };
            tabNames = CoreTabNames;
        }

        var bar = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        bar.SetPadding((int)(4 * d), (int)(4 * d), (int)(4 * d), (int)(4 * d));
        _tabButtons = new Button[tabNames.Length];
        for (int i = 0; i < tabNames.Length; i++)
        {
            int idx = i;
            var b = UiUtil.Btn(this, tabNames[i]);
            b.Click += (_, _) => SelectTab(idx);
            _tabButtons[i] = b;
            bar.AddView(b, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = (int)(4 * d) });
        }
        _runBtn = UiUtil.Btn(this, "Pause");
        _runBtn.Click += (_, _) =>
        {
            _host.UserPaused = !_host.UserPaused;
            if (!_host.UserPaused) { DebugSession.ContinueIfBroken(_host); _host.CpuDebug?.Continue(); }
            UpdateRunButton();
        };
        var step = UiUtil.Btn(this, "Step frame");
        step.Click += (_, _) =>
        {
            if (!_host.IsLoaded) return;
            if (_host.CpuDebug is { Broken: true }) { Toast.MakeText(this, "The processor debugger has the console stopped: Continue first", ToastLength.Short)!.Show(); return; }
            _host.UserPaused = true;
            UpdateRunButton();
            _host.StepFrame();
            RefreshNow();
        };
        // Portrait: the tabs fill the width, so the run controls get their own row (otherwise they'd be scrolled off-screen).
        bool portrait = Resources!.Configuration!.Orientation == Android.Content.Res.Orientation.Portrait;
        var ctl = portrait ? new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal } : bar;
        ctl.AddView(_runBtn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = (int)((portrait ? 0 : 12) * d), RightMargin = (int)(4 * d) });
        ctl.AddView(step);
        var help = UiUtil.Btn(this, "Help");
        help.Click += (_, _) => HelpActivity.Open(this, _tab switch // context help
        {
            RamSearchTab => NesCore.Help.HelpTopics.RamSearch,
            ChipsTab => NesCore.Help.HelpTopics.AndroidChipStudio,
            StrictTab => NesCore.Help.HelpTopics.AndroidStrict,
            _ => NesCore.Help.HelpTopics.AndroidDebugger,
        });
        ctl.AddView(help, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = (int)(4 * d) });
        var hs = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        hs.AddView(bar);

        _content = new FrameLayout(this);
        root.AddView(hs, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        if (portrait) root.AddView(ctl, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = (int)(4 * d) });
        root.AddView(_content, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        SetContentView(root);
        Tv.Setup(this); // focus ring; on a TV landscape and overscan margins

        _handler = new Handler(Looper.MainLooper!);
        _tick = new Java.Lang.Runnable(Tick);
        _vsync = new VsyncCallback(OnVsync);
        int first = savedInstanceState?.GetInt("tab", Intent?.GetIntExtra("tab", 0) ?? 0) ?? Intent?.GetIntExtra("tab", 0) ?? 0;
        SelectTab(Math.Clamp(first, 0, _panels.Length - 1));
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        outState.PutInt("tab", _tab);
    }

    void DetachPanel()
    {
        if (_host != null && _panels != null && _host.IsLoaded && Applies(_panels[_tab])) lock (_host.EmuLock) _panels[_tab].Detach(_host.Nes);
    }

    /// <summary>The NES's panels read the NES; the shared viewers (<see cref="CorePanel"/>) and the processor debugger any other system;
    /// the RAM search, chip debugger and strict tabs every system.</summary>
    bool Applies(DebugPanel panel) => panel.AppliesTo(_host!.NesActive);

    protected override void OnActivityResult(int requestCode, Result resultCode, Android.Content.Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (resultCode != Result.Ok || data?.Data is not { } uri) return;
        foreach (var p in _panels)
        {
            if (requestCode == CpuDebugPanel.RequestSymbols && p is CpuDebugPanel cp) cp.SymbolsPicked(uri);
            if (requestCode == CpuDebugPanel.RequestCdl && p is CpuDebugPanel cc) cc.CdlPicked(uri);
            if (requestCode == ChipDebugPanel.RequestOpen && p is ChipDebugPanel ch) ch.Opened(uri);
        }
    }

    protected override void OnDestroy()
    {
        if (_panels != null) foreach (var p in _panels) p.Close(); // the processor debugger's session, the chip loop's sound
        base.OnDestroy();
    }

    void SelectTab(int i)
    {
        if (_content.ChildCount > 0) DetachPanel();
        _tab = i;
        _content.RemoveAllViews();
        _content.AddView(_panels[i].View, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        for (int k = 0; k < _tabButtons.Length; k++)
            UiUtil.Select(this, _tabButtons[k], k == i);
        RefreshNow();
    }

    void UpdateRunButton() => _runBtn.Text = _host!.UserPaused ? "Run" : "Pause";

    protected override void OnResume()
    {
        base.OnResume();
        if (_host == null) return;
        _host.LifecyclePaused = false; // keep the game running behind the debug screen (unless user-paused)
        UpdateRunButton();
        _active = true;
        RefreshNow();
        _handler!.RemoveCallbacks(_tick!);
        _handler.PostDelayed(_tick!, FallbackMs);
        Choreographer.Instance!.RemoveFrameCallback(_vsync);
        Choreographer.Instance!.PostFrameCallback(_vsync);
    }

    protected override void OnPause()
    {
        _active = false;
        DetachPanel();
        _handler?.RemoveCallbacks(_tick!);
        if (_vsync != null) Choreographer.Instance!.RemoveFrameCallback(_vsync);
        if (_host != null) { DebugSession.Leave(_host); _host.LifecyclePaused = true; _host.SaveBatteryLocked(); }
        base.OnPause();
    }

    // Refresh scheduling: once per display vsync (Choreographer) whenever the emulator produced a new frame since the last
    // refresh, i.e. at the game's 50/60 Hz even on 90/120 Hz screens, never more often than anything can change. The slow
    // fallback tick keeps paused state and edits current. A refresh that overruns a vsync just delays the next callback.
    const int FallbackMs = 200;
    VsyncCallback? _vsync;
    long _lastFrame = -1, _lastRefreshMs;

    void OnVsync()
    {
        if (!_active || _host == null) return;
        long f = _host.FrameCounter;
        if (f != _lastFrame) { _lastFrame = f; RefreshNow(); }
        Choreographer.Instance!.PostFrameCallback(_vsync);
    }

    void Tick()
    {
        if (!_active) return;
        if (Android.OS.SystemClock.UptimeMillis() - _lastRefreshMs >= FallbackMs) RefreshNow();
        _handler!.PostDelayed(_tick!, FallbackMs);
    }

    sealed class VsyncCallback : Java.Lang.Object, Choreographer.IFrameCallback
    {
        readonly Action _a;
        public VsyncCallback(Action a) => _a = a;
        public void DoFrame(long frameTimeNanos) => _a();
    }

    int _statN; double _statMs; long _statStart;
    void RefreshNow()
    {
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        _lastRefreshMs = Android.OS.SystemClock.UptimeMillis();
        try { RefreshCore(); }
        finally
        {
            _statN++; _statMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            if (_lastRefreshMs - _statStart >= 2000)
            {
                if (_statStart != 0) Android.Util.Log.Debug("NesDebug", $"tab {_tab}: {_statN * 1000.0 / (_lastRefreshMs - _statStart):0.0} refreshes/s, {_statMs / _statN:0.00} ms each");
                _statStart = _lastRefreshMs; _statN = 0; _statMs = 0;
            }
        }
    }

    void RefreshCore()
    {
        if (_host == null) return;
        var panel = _panels[_tab];
        try
        {
            bool loaded = _host.IsLoaded && Applies(panel); // NES panels on the NES, the shared viewers elsewhere
            panel.Loaded = loaded;
            if (loaded)
                lock (_host.EmuLock) { panel.MutesRestricted = _host.Hardcore || _host.NetplayActive; panel.Capture(_host.Nes); } // between frames: the emulation thread holds EmuLock while running a frame
            panel.Render();
        }
        catch { }
    }
}
