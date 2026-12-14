using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace NesAndroid.Debug;

/// <summary>Debug screen: CPU/PPU, memory, pattern tables, nametables, sprites. Shares the host via <see cref="DebugHub"/>.</summary>
[Activity(Label = "Debug", Theme = "@android:style/Theme.Material.NoActionBar",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class DebugActivity : Activity
{
    static readonly string[] TabNames = { "CPU/PPU", "Memory", "Patterns", "Nametables", "Sprites", "Audio" };
    /// <summary>Index of the "RAM search" tab (menu Game > RAM search opens the screen on it via the "tab" intent extra).</summary>
    public const int RamSearchTab = 7;

    // the Debugger tab is appended after whatever TabNames/_panels hold
    static string[] AllTabs => TabNames.Append("Debugger").Append("RAM search").ToArray();

    EmulatorHost? _host;
    DebugPanel[] _panels = null!;
    Button[] _tabButtons = null!;
    Button _runBtn = null!;
    FrameLayout _content = null!;
    int _tab;
    Handler? _handler;
    Java.Lang.IRunnable? _tick;
    bool _active;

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

        _panels = new DebugPanel[] { new CpuPanel(this), new MemoryPanel(this), new PatternPanel(this), new NametablePanel(this), new SpritesPanel(this), new AudioPanel(this) };

        _panels = _panels.Append(new DebuggerPanel(this, _host)).Append(new RamSearchPanel(this, _host)).ToArray();
        var tabNames = AllTabs;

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
        _runBtn.Click += (_, _) => { _host.UserPaused = !_host.UserPaused; if (!_host.UserPaused) DebugSession.ContinueIfBroken(_host); UpdateRunButton(); };
        var step = UiUtil.Btn(this, "Step frame");
        step.Click += (_, _) =>
        {
            if (!_host.IsLoaded) return;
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
        var hs = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        hs.AddView(bar);

        _content = new FrameLayout(this);
        root.AddView(hs, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        if (portrait) root.AddView(ctl, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = (int)(4 * d) });
        root.AddView(_content, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        SetContentView(root);

        _handler = new Handler(Looper.MainLooper!);
        _tick = new Java.Lang.Runnable(Tick);
        SelectTab(savedInstanceState?.GetInt("tab", Intent?.GetIntExtra("tab", 0) ?? 0) ?? Intent?.GetIntExtra("tab", 0) ?? 0);
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        base.OnSaveInstanceState(outState);
        outState.PutInt("tab", _tab);
    }

    void DetachPanel()
    {
        if (_host != null && _panels != null && _host.IsLoaded) lock (_host.EmuLock) _panels[_tab].Detach(_host.Nes);
    }

    void SelectTab(int i)
    {
        if (_content.ChildCount > 0) DetachPanel();
        _tab = i;
        _content.RemoveAllViews();
        _content.AddView(_panels[i].View, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        for (int k = 0; k < _tabButtons.Length; k++)
            _tabButtons[k].SetBackgroundColor(k == i ? UiUtil.Accent : UiUtil.Panel);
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
        _handler.PostDelayed(_tick!, _panels[_tab].RefreshMs);
    }

    protected override void OnPause()
    {
        _active = false;
        DetachPanel();
        _handler?.RemoveCallbacks(_tick!);
        if (_host != null) { DebugSession.Leave(_host); _host.LifecyclePaused = true; _host.SaveBatteryLocked(); }
        base.OnPause();
    }

    void Tick()
    {
        if (!_active) return;
        RefreshNow();
        _handler!.PostDelayed(_tick!, _panels[_tab].RefreshMs);
    }

    void RefreshNow()
    {
        if (_host == null) return;
        var panel = _panels[_tab];
        try
        {
            bool loaded = _host.IsLoaded;
            panel.Loaded = loaded;
            if (loaded)
                lock (_host.EmuLock) panel.Capture(_host.Nes); // between frames: the emulation thread holds EmuLock while running a frame
            panel.Render();
        }
        catch { }
    }
}
