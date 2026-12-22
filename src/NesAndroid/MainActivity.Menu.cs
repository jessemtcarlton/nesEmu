using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using NesCore;
using NesCore.Achievements;
using Brand = NesCore.Branding.Theme;

namespace NesAndroid;

/// <summary>
/// Full-size overlay for the menu panel: a translucent scrim (tap = close) plus the panel itself.
/// Landscape: the panel is a column on the right (~40% of the width). Portrait: a sheet that fills the area below
/// the game picture (the controls area), so the game stays fully visible above it.
/// </summary>
public sealed class MenuOverlay : ViewGroup
{
    public readonly View Scrim;
    public readonly View Panel;

    public MenuOverlay(Context c, View panel) : base(c)
    {
        Scrim = new View(c) { Focusable = false, Clickable = true };
        Scrim.SetBackgroundColor(Color.Argb(110, 0x0A, 0x0A, 0x14));
        Panel = panel;
        AddView(Scrim);
        AddView(panel);
    }

    public static bool IsPortrait(int w, int h) => h > w;

    Rect PanelRect(int w, int h)
    {
        float d = Resources!.DisplayMetrics!.Density;
        if (IsPortrait(w, h))
        {
            int top = Math.Min(GameLayout.GameHeight(w, h), h * 55 / 100); // at least 45% of the height for the sheet
            return new Rect(0, top, w, h);
        }
        // a TV: clear of the overscan on the right, top and bottom (the scrim still covers the whole screen), and wider for
        // the larger text
        int ox = GameLayout.OverscanX, oy = GameLayout.OverscanY;
        int pw = Math.Max(w * (ox > 0 ? 46 : 40) / 100, (int)(340 * d));
        pw = Math.Min(pw, w * 65 / 100);
        return new Rect(w - pw - ox, oy, w - ox, h - oy);
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int w = MeasureSpec.GetSize(widthMeasureSpec), h = MeasureSpec.GetSize(heightMeasureSpec);
        SetMeasuredDimension(w, h);
        Scrim.Measure(MeasureSpec.MakeMeasureSpec(w, MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(h, MeasureSpecMode.Exactly));
        var r = PanelRect(w, h);
        Panel.Measure(MeasureSpec.MakeMeasureSpec(r.Width(), MeasureSpecMode.Exactly), MeasureSpec.MakeMeasureSpec(r.Height(), MeasureSpecMode.Exactly));
    }

    int _rimFor = -1;

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        int w = r - l, h = b - t;
        Scrim.Layout(0, 0, w, h);
        var p = PanelRect(w, h);
        Panel.Layout(p.Left, p.Top, p.Right, p.Bottom);
        int portrait = IsPortrait(w, h) ? 1 : 0;
        if (portrait != _rimFor) { _rimFor = portrait; Panel.Background = new PanelRim(portrait == 1, Resources!.DisplayMetrics!.Density); }
    }
}

/// <summary>Spinner adapter: light text with a ▾ marker on the closed spinner.</summary>
sealed class DropAdapter : ArrayAdapter<string>
{
    readonly string[] _items;

    public DropAdapter(Context c, string[] items) : base(c, Android.Resource.Layout.SimpleSpinnerItem, items)
    {
        _items = items;
        SetDropDownViewResource(Android.Resource.Layout.SimpleSpinnerDropDownItem);
    }

    public override View GetView(int position, View? convertView, ViewGroup parent)
    {
        var v = base.GetView(position, convertView, parent);
        if (v is TextView t)
        {
            t.Text = _items[position] + "  ▾";
            t.SetTextColor(UiUtil.Fg);
            t.Typeface = UiUtil.Body(Context);
            t.SetSingleLine(true);
            t.Ellipsize = TextUtils.TruncateAt.End;
        }
        return v;
    }

    public override View? GetDropDownView(int position, View? convertView, ViewGroup? parent)
    {
        var v = base.GetDropDownView(position, convertView, parent);
        if (v is TextView t) { t.SetTextColor(UiUtil.Fg); t.Typeface = UiUtil.Body(Context); }
        return v;
    }
}

sealed class BackCallback : Java.Lang.Object, Android.Window.IOnBackInvokedCallback
{
    readonly Action _a;
    public BackCallback(Action a) => _a = a;
    public void OnBackInvoked() => _a();
}

/// <summary>
/// The in-game menu: a persistent panel (not a popup) that stays open while settings are changed. Every setting shows
/// all of its values at once (segmented buttons, switches, dropdowns, steppers) and re-binds after each change.
/// Closes via ✕, a tap outside, Back, the ☰ button / pad menu button, or pad B / Start. Anything that leaves the
/// panel (another screen, a file picker or a dialog) closes it first.
/// "Pause while menu is open" holds emulation through <see cref="EmulatorHost.MenuPaused"/> (never during netplay).
/// </summary>
public partial class MainActivity
{
    const string PrefMenuPause = "menu_pause";
    bool _pauseInMenu = true;
    MenuOverlay _overlay = null!;
    LinearLayout _panelList = null!, _panelNav = null!;
    ScrollView _panelScroll = null!;
    TextView _panelSub = null!, _panelTitle = null!;
    readonly List<(View header, TextView tab)> _sections = new();
    Android.Animation.ValueAnimator? _wipe;
    readonly List<Action> _panelRefresh = new();
    readonly HashSet<Keycode> _swallowUp = new();
    int _mp4, _mp8;
    float _md;

    // ------------------------------------------------------------ open / close
    void CreateMenuPanel(GameLayout root)
    {
        _md = Resources!.DisplayMetrics!.Density;
        _mp4 = (int)(4 * _md); _mp8 = (int)(8 * _md);
        _pauseInMenu = Store.GetBoolean(PrefMenuPause, true);

        // "Pit stop": a Night panel with a beam rim on the edge facing the game (PanelRim, set by MenuOverlay)
        var panel = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical, Clickable = true };
        panel.SetPadding(_mp8 * 2, _mp8, _mp8 + _mp4, 0);
        panel.Elevation = 12 * _md;

        // header: PIT STOP + a short beam, the game's title, a mono status line; the close button
        var header = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var titles = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        var pit = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        pit.SetGravity(GravityFlags.CenterVertical);
        pit.AddView(UiUtil.Header(this, Brand.MenuTitle, 11));
        var beam = new View(this) { Background = new BeamLine { Height = 3 * _md } };
        pit.AddView(beam, new LinearLayout.LayoutParams((int)(56 * _md), (int)(6 * _md)) { LeftMargin = _mp8 });
        titles.AddView(pit);
        _panelTitle = UiUtil.TitleText(this, "", 19);
        _panelTitle.SetSingleLine(true);
        _panelTitle.Ellipsize = TextUtils.TruncateAt.End;
        _panelSub = UiUtil.Mono(this, 11);
        _panelSub.SetTextColor(UiUtil.Dim);
        _panelSub.SetSingleLine(true);
        _panelSub.Ellipsize = TextUtils.TruncateAt.End;
        titles.AddView(_panelTitle);
        titles.AddView(_panelSub);
        header.AddView(titles, new LinearLayout.LayoutParams(0, -2, 1f));
        var close = PanelButton("✕", CloseMenu);
        close.TextSize = 18;
        close.SetPadding(_mp8 * 2, _mp4, _mp8 * 2, _mp4);
        header.AddView(close, new LinearLayout.LayoutParams(-2, -2));
        panel.AddView(header, new LinearLayout.LayoutParams(-1, -2));

        // section tabs (jump to a section; the one in view gets the beam underline)
        _panelNav = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        var navScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        navScroll.AddView(_panelNav);
        panel.AddView(navScroll, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp4 });
        var hair = new View(this);
        hair.SetBackgroundColor(UiUtil.Rim);
        panel.AddView(hair, new LinearLayout.LayoutParams(-1, Math.Max(1, (int)_md)));

        _panelList = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _panelList.SetPadding(0, 0, 0, _mp8 * 3);
        _panelScroll = new ScrollView(this) { FillViewport = true };
        _panelScroll.AddView(_panelList);
        _panelScroll.ScrollChange += (_, _) => MarkSection();
        panel.AddView(_panelScroll, new LinearLayout.LayoutParams(-1, 0, 1f) { TopMargin = _mp4 });

        _overlay = new MenuOverlay(this, panel) { Visibility = ViewStates.Gone };
        _overlay.Scrim.Click += (_, _) => CloseMenu();
        root.MenuOverlay = _overlay;
        root.AddView(_overlay);
    }

    void ToggleMenu() { if (_menuOpen) CloseMenu(); else OpenMenu(); }

    void OpenMenu()
    {
        if (_menuOpen || _destroyed) return;
        _backPress.Reset();
        ExitCardboard(); // the menu is read without the viewer (MainActivity.Cardboard.cs)
        _menuOpen = true;
        GamepadInput.ReleaseAll();
        _controls.ReleaseTouches();
        _controls.Blocked = true; // touches under / beside the panel never reach the game
        ApplyMenuPause();
        BuildPanel();
        _openButton.Focusable = false;
        _overlay.Visibility = ViewStates.Visible;
        var p = _overlay.Panel;
        p.Animate()!.Cancel();
        p.Alpha = 0;
        p.Post(() =>
        {
            if (!_menuOpen) return;
            p.TranslationX = p.TranslationY = 0;
            p.Alpha = 1;
            Wipe(p, opening: true, 180, null);
        });
        UpdateBackCallback(); // MainActivity.Tv.cs
        // opened from a pad / keyboard (not in touch mode): put the focus in the panel so D-pad + A work at once
        if (!_overlay.IsInTouchMode && _panelNav.ChildCount > 0) _panelNav.GetChildAt(0)!.RequestFocus();
    }

    void CloseMenu()
    {
        if (!_menuOpen) return;
        _menuOpen = false;
        _controls.Blocked = false;
        ApplyMenuPause();
        _openButton.Focusable = true;
        UpdateBackCallback();
        CurrentFocus?.ClearFocus();
        var p = _overlay.Panel;
        p.Animate()!.Cancel();
        Wipe(p, opening: false, 120, () => { if (!_menuOpen) _overlay.Visibility = ViewStates.Gone; });
    }

    /// <summary>
    /// The scanline wipe: the panel is revealed top to bottom (or hidden bottom to top) by animating its clip bounds, the
    /// way the beam draws a picture. The game is paused or keeps running untouched underneath; only the panel redraws.
    /// </summary>
    void Wipe(View p, bool opening, int ms, Action? done)
    {
        _wipe?.Cancel();
        int w = p.Width, h = p.Height;
        if (w <= 0 || h <= 0) { p.ClipBounds = null; done?.Invoke(); return; }
        var a = Android.Animation.ValueAnimator.OfInt(opening ? 0 : h, opening ? h : 0)!;
        a.SetDuration(ms);
        a.SetInterpolator(new Android.Views.Animations.DecelerateInterpolator());
        a.Update += (_, e) => p.ClipBounds = new Rect(0, 0, w, (int)e.Animation.AnimatedValue!);
        a.AnimationEnd += (_, _) => { if (_wipe != a) return; _wipe = null; p.ClipBounds = opening ? null : new Rect(0, 0, w, 0); done?.Invoke(); };
        _wipe = a;
        a.Start();
    }

    /// <summary>Holds emulation while the panel is open if the user wants that. The host ignores it during netplay.</summary>
    void ApplyMenuPause() => _host.MenuPaused = _menuOpen && _pauseInMenu;

    void SetPauseInMenu(bool on)
    {
        _pauseInMenu = on;
        Store.Edit()!.PutBoolean(PrefMenuPause, on)!.Apply();
        ApplyMenuPause();
    }

    /// <summary>Closes the panel, then runs an action that leaves it (another screen, file picker or dialog).</summary>
    Action Leave(Action a) => () => { CloseMenu(); a(); };

    /// <summary>Key handling while the panel is open. D-pad moves the focus (default handling; analog sticks and hats are
    /// turned into D-pad keys by the system), pad A activates, B / Start / Menu / Back close.</summary>
    bool MenuPanelKey(KeyEvent e)
    {
        var k = e.KeyCode;
        if (e.Action == KeyEventActions.Multiple) return false;
        bool down = e.Action == KeyEventActions.Down;
        if (k is Keycode.Back or Keycode.Escape or Keycode.ButtonB or Keycode.ButtonStart or Keycode.ButtonMode or Keycode.Menu
            || GamepadInput.IsMenuKey(e))
        {
            if (down && e.RepeatCount == 0) { _swallowUp.Add(k); CloseMenu(); }
            return true;
        }
        if (k == Keycode.ButtonA)
        {
            var c = new KeyEvent(e.DownTime, e.EventTime, e.Action, Keycode.DpadCenter, e.RepeatCount, e.MetaState, e.DeviceId, e.ScanCode, e.Flags, e.Source);
            base.DispatchKeyEvent(c);
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------ content
    void RefreshPanel()
    {
        if (!_menuOpen) return;
        foreach (var r in _panelRefresh) r();
        string status = !_host.IsLoaded ? "Open a game from the library" : _host.NetplayActive ? "Netplay (running)" : _host.UserPaused ? "Paused"
            : _host.MenuPaused ? "Paused while the menu is open" : "Running";
        _panelTitle.Text = !_host.IsLoaded ? "No game loaded" : _host.GameTitle ?? _host.RomName ?? "";
        _panelSub.Text = status.ToUpperInvariant();
        MarkSection();
    }

    void BuildPanel()
    {
        _panelList.RemoveAllViews();
        _panelNav.RemoveAllViews();
        _panelRefresh.Clear();
        _sections.Clear();
        bool loaded = _host.IsLoaded;
        bool nes = ShowsFor(NesCore.Systems.SystemScope.Nes); // NES-only settings and tools are left out while another system's game runs

        Toggle("Pause while menu is open", () => _pauseInMenu, SetPauseInMenu, () => !_host.NetplayActive);
        Caption(() => _host.NetplayActive ? "Netplay: the game keeps running while the menu is open (pausing one side would stall the other player)." : "");

        // ---- Game
        Section("Game");
        Row(PanelButton("Open ROM…", Leave(OpenRomPicker)), PanelButton("Library…", Leave(OpenLibrary)));
        Row(PanelButton("Close game", CloseGame, () => _host.IsLoaded)); // back to the library (MainActivity.AutoStates.cs)
        if (_tv) Row(PanelButton("Quit BeamRacer…", AskQuit)); // a TV has no recent-apps swipe; holding Back asks the same (MainActivity.Tv.cs)
        var pause = PanelButton("Pause", TogglePause, () => _host.IsLoaded, primary: true);
        _panelRefresh.Add(() => pause.Text = _host.UserPaused ? "Resume ▶" : "Pause");
        Row(PanelButton("Reset", () => _host.Reset(), () => _host.IsLoaded), pause, PanelButton("Screenshot", TakeScreenshot, () => _host.IsLoaded));
        var ramSearch = PanelButton("RAM search…", () => { if (!HardcoreBlocked("RAM search")) Leave(OpenRamSearch)(); }, () => _host.IsLoaded);
        if (nes)
            Row(PanelButton("Cheats…", () => { if (!HardcoreBlocked("Cheats")) Leave(OpenCheats)(); }, () => _host.IsLoaded),
                ramSearch, PanelButton("Lua script…", () => { if (!HardcoreBlocked("Lua scripting")) Leave(ShowLuaDialog)(); }));
        else Row(ramSearch);
        BuildPatchRows();
        if (_host.IsFds)
        {
            var names = new List<string> { "Eject" };
            for (int s = 0; s < _host.DiskSides; s++) names.Add($"Disk {s / 2 + 1}{(char)('A' + (s & 1))}");
            Choice("FDS disk", names.ToArray(), () => _host.DiskSide < 0 ? (_host.DiskSide == -1 ? 0 : -1) : _host.DiskSide + 1,
                i => { if (i == 0) _host.EjectDisk(); else _host.InsertDisk(i - 1); }, perRow: 3);
        }
        if (nes)
        {
            // Auto: the user's disksys.rom when one was chosen, else BeamRacer's own BIOS; applies from the next disk loaded
            Choice("FDS BIOS", new[] { "Auto", "Built-in", "Original only", "Library" }, () => (int)NesCore.FdsBios.Choice, i =>
            {
                if (!LibraryFirmwareOk(i == 3, "fds")) return;
                NesCore.FdsBios.Choice = (NesCore.FdsBiosChoice)i;
                Store.Edit()!.PutInt(PrefFdsBios, i)!.Apply();
            });
            var bios = PanelButton("Set disksys.rom…", Leave(OpenBiosPicker));
            _panelRefresh.Add(() => bios.Text = _host.HasBios ? "Set disksys.rom… (set)" : "Set disksys.rom…");
            Row(bios);
        }
        if (_host.Nes.Vs != null)
            Row(PanelButton("Insert coin (Vs.)", InsertVsCoin), PanelButton("Vs. DIP switches…", Leave(ShowDipDialog)));
        Label("Battery saves");
        Row(PanelButton("Export battery save…", Leave(() => BatteryTransfer.Start(this, _host, BatteryTransfer.ReqExportOne)), () => _host.HasBattery),
            PanelButton("Import battery save…", Leave(() => BatteryTransfer.Start(this, _host, BatteryTransfer.ReqImportOne)), () => _host.HasBattery));
        Row(PanelButton("Export all saves (.zip)…", Leave(() => BatteryTransfer.Start(this, _host, BatteryTransfer.ReqExportAll))),
            PanelButton("Import all saves (.zip)…", Leave(() => BatteryTransfer.Start(this, _host, BatteryTransfer.ReqImportAll))));

        // ---- RetroAchievements
        Section("RetroAchievements");
        Caption(RaStatus);
        var raLogin = PanelButton("Log in…", RaLoginOrOut);
        _panelRefresh.Add(() => raLogin.Text = _host.Achievements?.IsLoggedIn == true ? "Log out" : "Log in…");
        Row(raLogin, PanelButton("Switch user…", RaSwitchUser, () => _host.Achievements?.IsLoggedIn == true),
            PanelButton("Achievements…", Leave(OpenAchievements)));
        Row(PanelButton("Profile (web)", () => RaAccount.Open(this, _host.Achievements?.ProfileUrl), () => _host.Achievements?.IsLoggedIn == true),
            PanelButton("Game page (web)", () => RaAccount.Open(this, RaLinks.Game(_host.Achievements?.GameId ?? 0)), () => (_host.Achievements?.GameId ?? 0) != 0));
        Toggle("Hardcore mode", () => _host.Achievements?.HardcoreEnabled == true, SetRaHardcore);
        Caption(() => "Hardcore: no save-state loading, rewind, cheats, slow motion, frame advance, movie playback, Lua writes or debug tools. Turning it on restarts the game.");

        // ---- Save / load state
        Section("Save / load state");
        Caption(() => !_host.IsLoaded ? "Load a game first." : _host.NetplayActive ? "Save states are not available during netplay." : "");
        BuildStateSlots(); // slot picker with thumbnails (MainActivity.States.cs)
        BuildAutoStateRows(); // auto states and their settings (MainActivity.AutoStates.cs)

        // ---- Input
        Section("Input");
        Caption(GamepadInput.Summary);
        Row(PanelButton("Controllers / remap…", Leave(OpenControllerSetup)));
        var devNames = Enumerable.Range(0, 5).Select(i => DevName((PortDevice)i)).ToArray();
        if (nes)
        {
            Dropdown("Port 1", devNames, () => (int)_host.Nes.InputConfig.Port1, i => SetPortDevice(1, (PortDevice)i), () => !_host.Nes.InputConfig.FourScore);
            Dropdown("Port 2", devNames, () => (int)_host.Nes.InputConfig.Port2, i => SetPortDevice(2, (PortDevice)i), () => !_host.Nes.InputConfig.FourScore);
            Caption(() => _host.Nes.InputConfig.FourScore ? "Four Score is plugged into both ports (4 controllers)." : "");
            Choice("Expansion port", new[] { "None", "Famicom 4-player", "Arkanoid (FC)", "Family BASIC" }, () => (int)_host.Nes.InputConfig.Expansion, i => SetExpansion((ExpansionDevice)i), perRow: 2);
            Toggle("Four Score (4 players)", () => _host.Nes.InputConfig.FourScore, SetFourScore);
            Toggle("Auto-select devices from ROM", () => _autoDev, SetAutoDevices);
            BuildFamilyBasicRows(); // MainActivity.FamilyBasic.cs
        }
        Stepper("Turbo rate", () => _turboRate + " / s", () => StepTurboRate(-1), () => StepTurboRate(1));
        Choice("Touch d-pad", new[] { "8-way (diagonals)", "4-way" }, () => _controls.FourWay ? 1 : 0, i => SetFourWay(i == 1));
        Toggle("Show turbo buttons", () => _showTurbo, SetShowTurbo);
        if (nes) Toggle("Microphone button", () => _micBtn, SetMicButton);

        BuildKeyboardRows(); // computers: MainActivity.Keyboard.cs

        // ---- Display & palette
        Section("Display & palette");
        Row(PanelButton("Display… (aspect, filter, renderer)", Leave(OpenDisplaySettings)));
        Toggle("Keep clear of camera cutout & rounded corners", () => GameLayout.SafeZone, SetSafeZone);
        Toggle("Show FPS", () => _showFps, SetShowFps);
        Toggle("Flash a red mark when the emulation slows down or drops time", () => _host.Slowdown.Enabled, SetSlowdownMark);
        Caption(() => "So far: " + _host.Slowdown.Summary);
        if (nes)
        {
            Toggle("Remove sprite limit (less flicker)", () => _host.RemoveSpriteLimit, SetRemoveSpriteLimit);
            Toggle("Emulate OAM corruption (accurate sprite glitches)", () => _host.EmulateOamCorruption, SetOamCorruption);
            Toggle("Use HD pack", () => _host.UseHdPacks, SetHdPacks);
            Row(PanelButton("Load HD pack (zip)…", Leave(PickHdPack), () => _host.IsLoaded));
            Caption(() => _host.HdPack is { } hd ? $"HD pack active: {hd.Scale}x, {hd.Pack.Tiles.Count} tiles, {hd.LastRenderMs:0.0} ms/frame" : _host.HdPackStatus ?? "");
            var palNames = Palettes.Names.Take(Palettes.HasCustom ? Palettes.Custom + 1 : Palettes.Custom).ToArray();
            Dropdown("Palette", palNames, () => Palettes.ActiveId, SelectPalette);
            Row(PanelButton("Load .pal file…", Leave(PickPalFile)), PanelButton("NTSC adjust…", Leave(ShowNtscDialog)));
        }

        // ---- Game Boy model and boot ROMs (MainActivity.GameBoy.cs)
        BuildGameBoyRows();
        BuildConsoleRows(); // Super NES and Game Boy Advance (MainActivity.Consoles.cs)
        BuildCommodoreRows(); // VIC-20 and C64 (MainActivity.Commodore.cs)
        BuildAtari8Rows(); // MainActivity.Atari8.cs
        BuildMsxRows(); // MSX and MSX2 (MainActivity.Msx.cs)
        BuildTownsRows(); // MainActivity.FmTowns.cs

        // ---- Console revision (chips of the emulated console; a change power-cycles the game)
        if (nes)
        {
            Section("Console revision");
            Caption(() => _host.ConsoleSummary());
            var cpuRevs = ConsoleRevisions.AllCpu;
            var ppuRevs = ConsoleRevisions.AllPpu;
            Dropdown("CPU", cpuRevs.Select(ConsoleRevisions.Name).ToArray(), () => Array.IndexOf(cpuRevs, _host.CpuRevisionSetting),
                i => { _host.CpuRevisionSetting = cpuRevs[i]; SaveConsolePrefs(); }, () => !_host.NetplayActive);
            Dropdown("PPU", ppuRevs.Select(ConsoleRevisions.Name).ToArray(), () => Array.IndexOf(ppuRevs, _host.PpuRevisionSetting),
                i => { _host.PpuRevisionSetting = ppuRevs[i]; SaveConsolePrefs(); }, () => !_host.NetplayActive);
            Caption(() => (_host.CpuRevisionSetting == CpuRevision.Auto ? "" : "CPU: " + ConsoleRevisions.Describe(_host.CpuRevisionSetting) + "\n")
                + "PPU: " + ConsoleRevisions.Describe(_host.PpuRevisionSetting));
            NesCore.Region?[] regions = { null, NesCore.Region.Ntsc, NesCore.Region.Pal, NesCore.Region.Dendy };
            Choice("Region (with Auto revisions)", new[] { "Auto", "NTSC", "PAL", "Dendy" }, () => Array.IndexOf(regions, _host.RegionSetting),
                i => { _host.RegionSetting = regions[i]; SaveConsolePrefs(); }, () => !_host.NetplayActive);
            Toggle("Use the game's suggested revisions (Vs. System, Dendy)", () => _host.UseSuggestedRevisions,
                on => { _host.UseSuggestedRevisions = on; SaveConsolePrefs(); }, () => !_host.NetplayActive);
        }

        // ---- Speed & audio
        Section("Speed & audio");
        int[] speeds = { 25, 50, 75, 100, 125, 150, 200, 300 };
        Choice("Game speed", Array.ConvertAll(speeds, v => v + "%"), () => Array.IndexOf(speeds, _host.SpeedPercent),
            i => { if (speeds[i] < 100 && HardcoreBlocked("Slow motion")) return; SetGameSpeed(speeds[i]); }, () => !_host.NetplayActive, perRow: 4);
        int[] ffs = { 200, 300, 400, 0 };
        Choice("Fast-forward speed (hold)", new[] { "2x", "3x", "4x", "Max" }, () => Array.IndexOf(ffs, _host.FastForwardPercent), i => SetFastForward(ffs[i]), () => !_host.NetplayActive);
        // netplay: one speed for every player, chosen by the host (NetplaySession.RequestSpeed: the same frame everywhere)
        int[] sessionSpeeds = { 50, 75, 100, 125, 150, 200, 250, 300 };
        Choice("Netplay session speed (host)", Array.ConvertAll(sessionSpeeds, v => v + "%"), () => Array.IndexOf(sessionSpeeds, _host.Netplay?.SpeedPercent ?? -1),
            i => { if (_host.Netplay is { } np && _host.SetSessionSpeed(sessionSpeeds[i], np.Pal60) is { } err) Toast.MakeText(this, err, ToastLength.Long)!.Show(); },
            () => _host.Netplay is { Role: NetplayRole.Host }, perRow: 4);
        Caption(() => _host.Netplay is { } snp ? "Every player runs at " + snp.SpeedPercent + "%" + (snp.Role == NetplayRole.Host ? "." : ", set by the host.") : "");
        Choice("Frameskip", new[] { "Auto", "0", "1", "2", "3" }, () => _host.FrameSkip + 1, i => SetFrameSkip(i - 1));
        Choice("Run-ahead (frames)", new[] { "Off", "1", "2", "3", "4" }, () => _host.RunAhead, SetRunAhead);
        Caption(() => RunAheadHint);
        if (nes)
        {
            Choice("Reduce slowdown", new[] { "Off", "Adaptive", "+25%", "+50%", "+100%" }, () => (int)_host.ReduceSlowdown, SetReduceSlowdown, perRow: 5);
            Caption(() => ReduceSlowdownHint);
        }
        Toggle("Pitch-corrected audio at non-1x speed", () => _host.PitchCorrectAudio, SetPitchAudio);
        Choice("Sound", new[] { "Stereo", "Mono" }, () => _host.StereoAudio ? 0 : 1, i => SetStereoAudio(i == 0));
        Caption(() => "Game Boy, Super NES and GBA sound is stereo. Mono mixes left and right to the middle, for one speaker.");
        Toggle("Run 50 Hz games at 60 Hz", () => _host.Netplay is { Role: NetplayRole.Client } g ? g.Pal60 : _host.Pal60, SetPal60,
            () => _host.Netplay is not { Role: NetplayRole.Client }); // NesCore/Pacing/HostRate.cs
        Caption(() => _host.Netplay is { Role: NetplayRole.Client } ? "In netplay the host's choice counts."
            : "PAL and Dendy games run 20% faster, as smooth as NTSC; the music keeps its pitch.");
        Toggle("Rewind enabled", () => _host.RewindEnabled, SetRewind);

        // ---- Movie & netplay
        Section("Movie & netplay");
        bool CanMovie() => _host.IsLoaded && !_host.NetplayActive;
        Row(PanelButton("Record from power on…", Leave(() => PickMovieSave(true)), CanMovie),
            PanelButton("Record from now…", Leave(() => PickMovieSave(false)), CanMovie));
        var stop = PanelButton("Stop", () => _host.StopMovie(), () => _host.Movies.Active);
        _panelRefresh.Add(() => stop.Text = _host.Movies.Active ? "Stop (" + _host.Movies.Describe() + ")" : "Stop");
        Row(PanelButton("Play (.nesmov / .fm2)…", Leave(PickMovieOpen), () => CanMovie() && !_host.Hardcore), stop);
        Toggle("Read-only playback", () => _movieReadOnly, SetMovieReadOnly);
        if (nes) Row(PanelButton("Export last movie as .fm2…", Leave(PickFm2Save), () => _host.Movies.Movie != null && !_host.Movies.Active));
        var net = PanelButton("Netplay…", Leave(OpenNetplay));
        _panelRefresh.Add(() => net.Text = _host.NetplayActive ? "Netplay… (connected)" : "Netplay…");
        Row(net);

        // ---- Video recording (MainActivity.Video.cs)
        BuildVideoRows();

        // ---- TAS tools, save sync & box art (MainActivity.Tas.cs, MainActivity.Sync.cs)
        BuildTasRows();
        BuildSyncRows();

        // ---- Debug
        if (nes)
        {
            Section("Debug");
            Row(PanelButton("Debugger / viewers…", () => { if (!HardcoreBlocked("The debugger")) Leave(OpenDebug)(); }));
        }

        // ---- About
        Section("About");
        Row(PanelButton("Licences…", ShowLicences));

        _skipRows = false;
        RefreshPanel();
        _panelList.Post(MarkSection);
    }

    /// <summary>About > Licences: BeamRacer's MIT licence and the third-party notices, in a scrolling dialog.</summary>
    void ShowLicences()
    {
        var text = new TextView(this) { Text = NesCore.Licences.Text, TextSize = 11 };
        text.SetTypeface(UiUtil.MonoFace(this), TypefaceStyle.Normal);
        text.SetTextColor(UiUtil.Fg);
        text.SetTextIsSelectable(true);
        int pad = (int)(16 * _md);
        text.SetPadding(pad, pad, pad, pad);
        var scroll = new ScrollView(this);
        var hscroll = new HorizontalScrollView(this);
        hscroll.AddView(text);
        scroll.AddView(hscroll);
        UiUtil.StyleDialog(this, FocusRing.Attach(new AlertDialog.Builder(this)!.SetTitle("Licences")!.SetView(scroll)!.SetPositiveButton("OK", (_, _) => { })!.Show()!));
    }

    // ------------------------------------------------------------ control builders
    Drawable ChipBg(Color fill, bool transparent = false) => UiUtil.Chip(this, fill, transparent);

    /// <summary>The section tab in view gets the beam underline and Ink text; the others are Dim.</summary>
    void MarkSection()
    {
        if (_sections.Count == 0 || _sections[^1].header.Top == 0) return; // not laid out yet: BuildPanel posts another pass
        int y = _panelScroll.ScrollY + _mp8 * 3, cur = 0;
        for (int i = 0; i < _sections.Count; i++) if (_sections[i].header.Top <= y) cur = i;
        if (!_panelScroll.CanScrollVertically(1) && _panelScroll.ScrollY > 0) cur = _sections.Count - 1; // at the end: the last one
        for (int i = 0; i < _sections.Count; i++)
        {
            var tab = _sections[i].tab;
            if (tab.Selected == (i == cur)) continue;
            tab.Selected = i == cur;
            tab.SetTextColor(i == cur ? UiUtil.Fg : UiUtil.Dim);
        }
    }

    void BindEnabled(View v, Func<bool>? enabled)
    {
        if (enabled == null) return;
        _panelRefresh.Add(() => { bool e = enabled(); v.Enabled = e; v.Alpha = e ? 1f : NesCore.Branding.Theme.DisabledAlpha; });
    }

    Button PanelButton(string text, Action onClick, Func<bool>? enabled = null, bool primary = false)
    {
        var b = primary ? UiUtil.PrimaryBtn(this, text) : UiUtil.Btn(this, text);
        b.Focusable = true;
        b.SetPadding(_mp8, _mp8, _mp8, _mp8);
        b.Click += (_, _) => { onClick(); RefreshPanel(); };
        BindEnabled(b, enabled);
        return b;
    }

    LinearLayout Row(params View[] views)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        for (int i = 0; i < views.Length; i++)
            row.AddView(views[i], new LinearLayout.LayoutParams(0, -1, 1f) { RightMargin = i < views.Length - 1 ? _mp4 : 0 });
        AddPanelView(row, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp4 });
        return row;
    }

    /// <summary>Adds a row to the panel, unless it belongs to a section of another system than the running one
    /// (<see cref="SectionFor"/>).</summary>
    void AddPanelView(View v, ViewGroup.LayoutParams? lp = null)
    {
        if (_skipRows) return;
        if (lp == null) _panelList.AddView(v); else _panelList.AddView(v, lp);
    }

    /// <summary>The rows being built belong to another system than the running one: they are left out of the panel.</summary>
    bool _skipRows;

    /// <summary>Whether a system's settings show: with no game loaded every system's (to set them up in advance), while a game
    /// runs only its own (NesCore.Systems.SystemScope).</summary>
    bool ShowsFor(params NesCore.Systems.ConsoleSystem[] systems) =>
        NesCore.Systems.SystemScope.Shows(systems, _host.IsLoaded ? _host.RunningSystem : null);

    /// <summary>A section of one system's (or family's) settings: it and its rows are left out while another system's game
    /// runs. A new system's rows start with this (docs/ARCHITECTURE.md, Front ends).</summary>
    void SectionFor(string name, params NesCore.Systems.ConsoleSystem[] systems)
    {
        bool show = ShowsFor(systems);
        _skipRows = false;
        if (show) Section(name);
        _skipRows = !show;
    }

    void Section(string name)
    {
        _skipRows = false;
        var h = UiUtil.Header(this, name, 12);
        h.SetPadding(0, _mp8 * 3, 0, _mp4);
        AddPanelView(h);
        // the tab: caps, Dim; the section in view gets the beam underline (state "selected") and Ink
        var nav = new TextView(this) { Text = name.ToUpperInvariant(), Typeface = UiUtil.Semi(this), TextSize = 13, Focusable = true, Clickable = true, LetterSpacing = 0.06f };
        nav.SetTextColor(UiUtil.Dim);
        nav.SetPadding(_mp8 + _mp4, _mp8 + _mp4, _mp8 + _mp4, _mp8 + _mp4);
        var bg = new StateListDrawable();
        bg.AddState(new[] { Android.Resource.Attribute.StateFocused }, new CutDrawable(0, Brand.Cyan, 2f * _md, Brand.Cut * _md));
        bg.AddState(new[] { Android.Resource.Attribute.StateSelected }, new BeamLine { Height = 3 * _md });
        bg.AddState(new[] { Android.Resource.Attribute.StatePressed }, new CutDrawable(Brand.Raised, 0, 0, Brand.Cut * _md));
        nav.Background = bg;
        nav.Click += (_, _) => _panelScroll.SmoothScrollTo(0, h.Top);
        _panelNav.AddView(nav, new LinearLayout.LayoutParams(-2, -2));
        _sections.Add((h, nav));
    }

    void Label(string text)
    {
        var t = UiUtil.Label(this, 13);
        t.Typeface = UiUtil.Semi(this);
        t.Text = text;
        t.SetTextColor(UiUtil.Dim);
        t.SetPadding(0, _mp8 + _mp4, 0, 0);
        AddPanelView(t);
    }

    void Caption(Func<string> text)
    {
        var t = UiUtil.Label(this, 12);
        t.SetTextColor(UiUtil.Dim);
        t.SetPadding(0, _mp4, 0, 0);
        _panelRefresh.Add(() => { var s = text(); t.Text = s; t.Visibility = s.Length == 0 ? ViewStates.Gone : ViewStates.Visible; });
        AddPanelView(t);
    }

    /// <summary>Segmented buttons: all values visible, the current one highlighted. get() may return -1 (none matches).</summary>
    void Choice(string label, string[] names, Func<int> get, Action<int> set, Func<bool>? enabled = null, int perRow = 0)
    {
        Label(label);
        if (perRow <= 0) perRow = names.Length;
        var btns = new Button[names.Length];
        LinearLayout? row = null;
        for (int i = 0; i < names.Length; i++)
        {
            if (i % perRow == 0)
            {
                row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal, WeightSum = perRow };
                AddPanelView(row, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp4 });
            }
            int idx = i;
            var b = UiUtil.Btn(this, names[i]);
            b.Focusable = true;
            b.SetPadding(_mp4 / 2, _mp8, _mp4 / 2, _mp8);
            b.Click += (_, _) => { set(idx); RefreshPanel(); };
            BindEnabled(b, enabled);
            row!.AddView(b, new LinearLayout.LayoutParams(0, -1, 1f) { RightMargin = (i % perRow) < perRow - 1 ? _mp4 : 0 });
            btns[i] = b;
        }
        int shown = int.MinValue;
        _panelRefresh.Add(() =>
        {
            int cur = get();
            if (cur == shown) return;
            shown = cur;
            for (int i = 0; i < btns.Length; i++)
            {
                UiUtil.Select(this, btns[i], i == cur);
            }
        });
    }

    void Toggle(string text, Func<bool> get, Action<bool> set, Func<bool>? enabled = null)
    {
        var sw = new Switch(this) { Text = text, TextSize = 14, Focusable = true };
        UiUtil.StyleSwitch(this, sw); // cut track, slanted thumb, cyan when on
        sw.Background = ChipBg(UiUtil.Bg, transparent: true);
        sw.SetPadding(_mp8, _mp8, _mp8, _mp8);
        sw.SwitchPadding = _mp8 * 2;
        sw.Click += (_, _) => { set(sw.Checked); RefreshPanel(); };
        _panelRefresh.Add(() => { bool v = get(); if (sw.Checked != v) sw.Checked = v; });
        BindEnabled(sw, enabled);
        AddPanelView(sw, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp4 });
    }

    void Dropdown(string label, string[] names, Func<int> get, Action<int> set, Func<bool>? enabled = null)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var l = UiUtil.Label(this, 14);
        l.Text = label;
        var sp = new Spinner(this, SpinnerMode.Dropdown) { Adapter = new DropAdapter(this, names), Focusable = true };
        sp.Background = ChipBg(UiUtil.Panel);
        sp.SetPopupBackgroundDrawable(UiUtil.Card(this));
        sp.SetPadding(_mp8, _mp4, _mp8, _mp4);
        sp.ItemSelected += (_, e) => { if (e.Position != get()) { set(e.Position); RefreshPanel(); } };
        _panelRefresh.Add(() => { int v = get(); if (v >= 0 && v < names.Length && sp.SelectedItemPosition != v) sp.SetSelection(v, false); });
        BindEnabled(sp, enabled);
        row.AddView(l, new LinearLayout.LayoutParams(0, -2, 1f));
        row.AddView(sp, new LinearLayout.LayoutParams(0, -2, 2f));
        AddPanelView(row, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp8 });
    }

    void Stepper(string label, Func<string> value, Action minus, Action plus)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var l = UiUtil.Label(this, 14);
        l.Text = label;
        var v = UiUtil.Mono(this, 14);
        v.Gravity = GravityFlags.Center;
        _panelRefresh.Add(() => v.Text = value());
        row.AddView(l, new LinearLayout.LayoutParams(0, -2, 1f));
        row.AddView(PanelButton("  −  ", minus), new LinearLayout.LayoutParams(-2, -2));
        row.AddView(v, new LinearLayout.LayoutParams((int)(80 * _md), -2));
        row.AddView(PanelButton("  +  ", plus), new LinearLayout.LayoutParams(-2, -2));
        AddPanelView(row, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp8 });
    }
}
