using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using NesCore;
using NesCore.Achievements;
using Brand = NesCore.Branding.Theme;

namespace NesAndroid;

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
    HorizontalScrollView _navScroll = null!;
    TextView _panelSub = null!, _panelTitle = null!;
    Button _menuCardboard = null!;
    /// <summary>The sections built: the band, its tab in the nav strip, the body holding its rows, its title.</summary>
    readonly List<(View header, TextView tab, LinearLayout body, string name)> _sections = new();
    /// <summary>The pinned copy of the band of the section in view (over the top of the list).</summary>
    LinearLayout _sticky = null!;
    int _stickyFor = -1;
    /// <summary>Where the rows being built go: the current section's body (null before the first section).</summary>
    LinearLayout? _body;
    const string PrefMenuCollapsed = "menu_collapsed";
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
        // the Cardboard view, one tap from the top of the menu (MainActivity.Cardboard.cs)
        _menuCardboard = PanelButton("Cardboard", Leave(EnterCardboard), () => _host.IsLoaded);
        _menuCardboard.TextSize = 13;
        _menuCardboard.ContentDescription = "Cardboard view: the game in a phone VR viewer";
        header.AddView(_menuCardboard, new LinearLayout.LayoutParams(-2, -2) { RightMargin = _mp8 });
        var close = PanelButton("✕", CloseMenu);
        close.TextSize = 18;
        close.ContentDescription = "Close the menu";
        close.SetPadding(_mp8 * 2, _mp4, _mp8 * 2, _mp4);
        header.AddView(close, new LinearLayout.LayoutParams(-2, -2));
        panel.AddView(header, new LinearLayout.LayoutParams(-1, -2));

        // section tabs (jump to a section; the one in view gets the beam underline and is scrolled into view)
        _panelNav = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        _navScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false, HorizontalFadingEdgeEnabled = true };
        _navScroll.SetFadingEdgeLength((int)(24 * _md)); // the strip goes on past the screen: its edges fade
        _navScroll.AddView(_panelNav);
        panel.AddView(_navScroll, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp4 });
        var hair = new View(this);
        hair.SetBackgroundColor(UiUtil.Rim);
        panel.AddView(hair, new LinearLayout.LayoutParams(-1, Math.Max(1, (int)_md)));

        _panelList = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _panelList.SetPadding(0, 0, 0, _mp8 * 3);
        _panelScroll = new MenuScroll(this) { FillViewport = true, AfterLayout = () => KeepFocusBelowBand(CurrentFocus) };
        _panelScroll.AddView(_panelList);
        _panelScroll.ScrollChange += (_, _) => MarkSection();
        // the section in view stays pinned over the top of the list once its band has scrolled away (MainActivity.Menu.cs, MarkSection)
        var listFrame = new FrameLayout(this);
        listFrame.AddView(_panelScroll, new FrameLayout.LayoutParams(-1, -1));
        _sticky = SectionBand("", null, sticky: true);
        _sticky.Visibility = ViewStates.Gone;
        listFrame.AddView(_sticky, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Top));
        // a row the D-pad or a pad moves to is scrolled into view below the pinned band, not under it (KeepFocusBelowBand)
        _panelScroll.ViewTreeObserver!.GlobalFocusChange += (_, e) => { if (e.NewFocus is { } f) _panelScroll.Post(() => KeepFocusBelowBand(f)); };
        panel.AddView(listFrame, new LinearLayout.LayoutParams(-1, 0, 1f) { TopMargin = _mp4 });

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
        TidySections();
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
        _body = null;
        _stickyFor = -1;
        _skipRows = false;
        _collapsed = new HashSet<string>(Store.GetStringSet(PrefMenuCollapsed, null) ?? (ICollection<string>)Array.Empty<string>());

        Toggle("Pause while menu is open", () => _pauseInMenu, SetPauseInMenu, () => !_host.NetplayActive);
        Caption(() => _host.NetplayActive ? "Netplay: the game keeps running while the menu is open (pausing one side would stall the other player)." : "");

        // ---- Game
        Section(MenuScope.Game);
        Row(PanelButton("Open game…", Leave(OpenRomPicker)), PanelButton("Library…", Leave(OpenLibrary)));
        Row(PanelButton("Close game", CloseGame, () => _host.IsLoaded)); // back to the library (MainActivity.AutoStates.cs)
        if (_tv) Row(PanelButton("Quit BeamRacer…", AskQuit)); // a TV has no recent-apps swipe; holding Back asks the same (MainActivity.Tv.cs)
        var pause = PanelButton("Pause", TogglePause, () => _host.IsLoaded, primary: true);
        _panelRefresh.Add(() => pause.Text = _host.UserPaused ? "Resume ▶" : "Pause");
        Row(PanelButton("Reset", () => _host.Reset(), () => _host.IsLoaded), pause, PanelButton("Screenshot", TakeScreenshot, () => _host.IsLoaded));
        var ramSearch = PanelButton("RAM search…", () => { if (!HardcoreBlocked("RAM search")) Leave(OpenRamSearch)(); }, () => _host.IsLoaded && !_host.Hardcore);
        var lua = PanelButton("Lua script…", () => { if (!HardcoreBlocked("Lua scripting")) Leave(ShowLuaDialog)(); }, () => !_host.Hardcore); // every system
        // every system: the cheat screen reads the running game's codes (NesCore/Cheats/CheatCodes.cs)
        Row(PanelButton("Cheats…", () => { if (!HardcoreBlocked("Cheats")) Leave(OpenCheats)(); }, () => _host.IsLoaded && !_host.Hardcore), ramSearch, lua);
        Caption(() => _host.Hardcore ? "Off in hardcore mode." : "");
        BuildPatchRows();
        if (_host.IsFds)
        {
            var names = new List<string> { "Eject" };
            for (int s = 0; s < _host.DiskSides; s++) names.Add($"Disk {s / 2 + 1}{(char)('A' + (s & 1))}");
            Choice("FDS disk", names.ToArray(), () => _host.DiskSide < 0 ? (_host.DiskSide == -1 ? 0 : -1) : _host.DiskSide + 1,
                i => { if (i == 0) _host.EjectDisk(); else _host.InsertDisk(i - 1); }, perRow: 3);
        }
        if (Shows(MenuScope.FdsBios))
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
        if (_host.NesActive)
        {
            if (_host.Nes.Vs != null)
                Row(PanelButton("Insert coin (Vs.)", InsertVsCoin), PanelButton("Vs. System DIP switches…", Leave(ShowDipDialog)));
        }
        Label("Battery saves");
        Row(PanelButton("Export battery save…", Leave(() => BatteryTransfer.Start(this, _host, BatteryTransfer.ReqExportOne)), () => _host.HasBattery),
            PanelButton("Import battery save…", Leave(() => BatteryTransfer.Start(this, _host, BatteryTransfer.ReqImportOne)), () => _host.HasBattery));
        Row(PanelButton("Export all saves (.zip)…", Leave(() => BatteryTransfer.Start(this, _host, BatteryTransfer.ReqExportAll))),
            PanelButton("Import all saves (.zip)…", Leave(() => BatteryTransfer.Start(this, _host, BatteryTransfer.ReqImportAll))));

        // ---- RetroAchievements
        Section(MenuScope.Achievements);
        Caption(RaStatus);
        var raLogin = PanelButton("Log in…", RaLoginOrOut);
        _panelRefresh.Add(() => raLogin.Text = _host.Achievements?.IsLoggedIn == true ? "Log out" : "Log in…");
        Row(raLogin, PanelButton("Switch user…", RaSwitchUser, () => _host.Achievements?.IsLoggedIn == true),
            PanelButton("Achievements…", Leave(OpenAchievements)));
        Row(PanelButton("Profile (web)", () => RaAccount.Open(this, _host.Achievements?.ProfileUrl), () => _host.Achievements?.IsLoggedIn == true),
            PanelButton("Game page (web)", () => RaAccount.Open(this, RaLinks.Game(_host.Achievements?.GameId ?? 0)), () => (_host.Achievements?.GameId ?? 0) != 0));
        Toggle("Hardcore mode", () => _host.Achievements?.HardcoreEnabled == true, SetRaHardcore);
        Caption(() => HardcoreRules.Caption);

        // ---- Save / load state
        Section(MenuScope.States);
        Caption(() => !_host.IsLoaded ? "Load a game first." : _host.NetplayActive ? "Save states are not available during netplay." : "");
        BuildStateSlots(); // slot picker with thumbnails (MainActivity.States.cs)
        BuildAutoStateRows(); // auto states and their settings (MainActivity.AutoStates.cs)

        // ---- Input
        Section(MenuScope.Input);
        Caption(GamepadInput.Summary);
        Row(PanelButton("Controllers, buttons & hotkeys…", Leave(OpenControllerSetup)));
        var devNames = Enumerable.Range(0, 5).Select(i => DevName((PortDevice)i)).ToArray();
        if (Shows(MenuScope.NesPorts))
        {
            Label("NES ports");
            Dropdown("Port 1", devNames, () => (int)_host.Nes.InputConfig.Port1, i => SetPortDevice(1, (PortDevice)i), () => !_host.Nes.InputConfig.FourScore);
            Dropdown("Port 2", devNames, () => (int)_host.Nes.InputConfig.Port2, i => SetPortDevice(2, (PortDevice)i), () => !_host.Nes.InputConfig.FourScore);
            Caption(() => _host.Nes.InputConfig.FourScore ? "Four Score is plugged into both ports (4 controllers)." : "");
            Choice("Expansion port", new[] { "None", "Famicom 4-player", "Arkanoid (FC)", "Family BASIC", "Hyper Shot", "Jissen Mahjong" }, () => (int)_host.Nes.InputConfig.Expansion, i => SetExpansion((ExpansionDevice)i), perRow: 2);
            Toggle("Four Score (4 players)", () => _host.Nes.InputConfig.FourScore, SetFourScore);
            Toggle("Choose devices by the game", () => _autoDev, SetAutoDevices, help: "On: the game's header or name picks the devices (Zapper, paddle, Four Score). Off: your own choice.");
            BuildFamilyBasicRows(); // MainActivity.FamilyBasic.cs
            BuildBarcodeRows(); // MainActivity.Barcode.cs
            Label("Touch controls");
        }
        Stepper("Turbo rate", () => _turboRate + " / s", () => StepTurboRate(-1), () => StepTurboRate(1));
        Choice("Touch d-pad", new[] { "8-way (diagonals)", "4-way" }, () => _controls.FourWay ? 1 : 0, i => SetFourWay(i == 1));
        Toggle("Show turbo buttons", () => _showTurbo, SetShowTurbo);
        if (Shows(MenuScope.Microphone)) Toggle("Microphone button (Famicom)", () => _micBtn, SetMicButton);

        BuildKeyboardRows(); // computers and drives: MainActivity.Keyboard.cs

        // ---- Display
        Section(MenuScope.Display);
        Row(PanelButton("Display settings…", Leave(OpenDisplaySettings)));
        Toggle("Keep clear of camera cutout & rounded corners", () => GameLayout.SafeZone, SetSafeZone);
        Toggle("Show FPS", () => _showFps, SetShowFps);
        Toggle(NesCore.Display.SlowdownMark.MenuText, () => _host.Slowdown.Enabled, SetSlowdownMark, help: NesCore.Display.SlowdownMark.MenuTip);
        Caption(() => "So far: " + _host.Slowdown.Summary);
        if (Shows(MenuScope.NesPicture))
        {
            Label("NES picture and palette");
            Toggle("Emulate OAM corruption (accurate sprite glitches)", () => _host.EmulateOamCorruption, SetOamCorruption);
            Toggle("Use HD pack", () => _host.UseHdPacks, SetHdPacks);
            Row(PanelButton("Load HD pack (zip)…", Leave(PickHdPack), () => _host.IsLoaded && _host.NesActive));
            Caption(() => _host.HdPack is { } hd ? $"HD pack active: {hd.Scale}x, {hd.Pack.Tiles.Count} tiles, {hd.LastRenderMs:0.0} ms/frame" : _host.HdPackStatus ?? "");
            var palNames = Palettes.Names.Take(Palettes.HasCustom ? Palettes.Custom + 1 : Palettes.Custom).ToArray();
            Dropdown("Palette", palNames, () => Palettes.ActiveId, SelectPalette);
            Row(PanelButton("Load .pal file…", Leave(PickPalFile)), PanelButton("NTSC adjust…", Leave(ShowNtscDialog)));
        }
        if (Shows(MenuScope.TileHdPack)) BuildTileHdRows(); // MainActivity.HdPack.cs

        // ---- Layers (MainActivity.Layers.cs): the running core's layer switches and its sprite limit
        BuildLayerRows();

        // ---- Cardboard and 3-D (MainActivity.Cardboard.cs): every system can use the Cardboard view
        BuildStereoRows();

        // ---- each system's own settings: only the running system's while a game is loaded (MenuScope)
        BuildConsoleRows(); // plugin platforms' commands, Super NES ... Sega CD (MainActivity.Consoles.cs)
        BuildGameBoyRows(); // MainActivity.GameBoy.cs
        BuildCommodoreRows(); // VIC-20 and C64 (MainActivity.Commodore.cs)
        BuildAtari8Rows(); // MainActivity.Atari8.cs
        BuildMsxRows(); // MSX and MSX2 (MainActivity.Msx.cs)
        BuildTownsRows(); // MainActivity.FmTowns.cs

        // ---- NES console revision (chips of the emulated console; a change restarts the game)
        Section(MenuScope.ConsoleRevision);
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

        // ---- Speed & audio
        Section(MenuScope.Speed);
        // the same lists in the three apps (NesCore/Pacing/SpeedChoices.cs)
        int[] speeds = NesCore.Pacing.SpeedChoices.Speeds;
        Choice("Game speed", Array.ConvertAll(speeds, NesCore.Pacing.SpeedChoices.SpeedShortName), () => Array.IndexOf(speeds, _host.SpeedPercent),
            i => { if (speeds[i] is > 0 and < 100 && HardcoreBlocked("Slow motion")) return; SetGameSpeed(speeds[i]); }, () => !_host.NetplayActive, perRow: 4,
            help: "Below 100% is off in hardcore mode.");
        int[] ffs = NesCore.Pacing.SpeedChoices.FastForward;
        Choice("Fast-forward speed (hold)", Array.ConvertAll(ffs, NesCore.Pacing.SpeedChoices.FastForwardName), () => Array.IndexOf(ffs, _host.FastForwardPercent), i => SetFastForward(ffs[i]), () => !_host.NetplayActive, perRow: 5);
        // netplay: one speed for every player, chosen by the host (NetplaySession.RequestSpeed: the same frame everywhere)
        int[] sessionSpeeds = { 50, 75, 100, 125, 150, 200, 250, 300 };
        Choice("Netplay session speed (host)", Array.ConvertAll(sessionSpeeds, v => v + "%"), () => Array.IndexOf(sessionSpeeds, _host.Netplay?.SpeedPercent ?? -1),
            i => { if (_host.Netplay is { } np && _host.SetSessionSpeed(sessionSpeeds[i], np.Pal60) is { } err) Toast.MakeText(this, err, ToastLength.Long)!.Show(); },
            () => _host.Netplay is { Role: NetplayRole.Host }, perRow: 4);
        Caption(() => _host.Netplay is { } snp ? "Every player runs at " + snp.SpeedPercent + "%" + (snp.Role == NetplayRole.Host ? "." : ", set by the host.") : "");
        int[] skips = NesCore.Pacing.SpeedChoices.Frameskip;
        Choice("Frameskip", Array.ConvertAll(skips, NesCore.Pacing.SpeedChoices.FrameskipName), () => Array.IndexOf(skips, _host.FrameSkip), i => SetFrameSkip(skips[i]), perRow: 6);
        Choice("Run-ahead (frames)", new[] { "Off", "1", "2", "3", "4" }, () => _host.RunAhead, SetRunAhead);
        Caption(() => RunAheadHint);
        if (Shows(MenuScope.ReduceSlowdown))
        {
            Choice(NesCore.Systems.Enhancements.OverclockMenuText.Replace("&", "", StringComparison.Ordinal), new[] { "Off", "Adaptive", "+25%", "+50%", "+100%" }, () => (int)_host.ReduceSlowdown, SetReduceSlowdown, perRow: 5);
            Caption(() => ReduceSlowdownHint);
        }
        Toggle("Pitch-corrected audio at non-1x speed", () => _host.PitchCorrectAudio, SetPitchAudio);
        Choice("Sound", new[] { "Stereo", "Mono" }, () => _host.StereoAudio ? 0 : 1, i => SetStereoAudio(i == 0));
        var volumes = NesCore.Audio.MasterVolume.Choices;
        Dropdown("Volume", Array.ConvertAll(volumes, NesCore.Audio.MasterVolume.ChoiceName), () => Array.IndexOf(volumes, _host.Volume), i => SetVolume(volumes[i], _host.Muted, false),
            help: NesCore.Audio.MasterVolume.MenuTip);
        Toggle(NesCore.Audio.MasterVolume.MuteText, () => _host.Muted, on => SetVolume(_host.Volume, on, false), help: NesCore.Audio.MasterVolume.MuteTip);
        Caption(SoundHint);
        Toggle("Run 50 Hz games at 60 Hz", () => _host.Netplay is { Role: NetplayRole.Client } g ? g.Pal60 : _host.Pal60, SetPal60,
            () => _host.Netplay is not { Role: NetplayRole.Client }); // NesCore/Pacing/HostRate.cs
        Caption(() => _host.Netplay is { Role: NetplayRole.Client } ? "In netplay the host's choice counts."
            : (Shows(MenuScope.ReduceSlowdown) ? "PAL and Dendy games" : "PAL (50 Hz) games") + " run 20% faster, as smooth as 60 Hz ones; the music keeps its pitch.");
        Toggle("Rewind (hold the rewind button)", () => _host.RewindEnabled, SetRewind);
        Choice("Rewind speed", RewindBuffer.Speeds.Select(RewindPlan.SpeedName).ToArray(), () => Array.IndexOf(RewindBuffer.Speeds, _host.RewindSpeed), SetRewindSpeed,
            () => _host.RewindEnabled, help: "Frames stepped back per frame shown. Holding fast-forward while rewinding goes 4 times faster.");
        Choice("Rewind length", RewindBuffer.Lengths.Select(RewindPlan.LengthName).ToArray(), () => Array.IndexOf(RewindBuffer.Lengths, _host.RewindSeconds), SetRewindSeconds,
            () => _host.RewindEnabled, help: "How far back rewind can go. Longer takes more memory; the line below says how much for this game.");
        Caption(() => _host.RewindEnabled ? _host.RewindMemoryText(_host.RewindSeconds) : "");
        Toggle("Save states keep rewind history", () => _host.RewindInStates, SetRewindInStates, () => _host.RewindEnabled,
            help: "A save state also stores the rewind history, so after loading it you can rewind past the save point.");
        Caption(() => _host.RewindEnabled && _host.RewindInStates ? _host.RewindStateText() : "");

        // ---- Movie & netplay
        Section(MenuScope.Movie);
        bool CanMovie() => _host.IsLoaded && !_host.NetplayActive;
        Row(PanelButton("Record from power on…", Leave(() => PickMovieSave(true)), CanMovie),
            PanelButton("Record from now…", Leave(() => PickMovieSave(false)), CanMovie));
        var stop = PanelButton("Stop", () => _host.StopMovie(), () => _host.Movies.Active);
        _panelRefresh.Add(() => stop.Text = _host.Movies.Active ? "Stop (" + _host.Movies.Describe() + ")" : "Stop");
        Row(PanelButton(Shows(MenuScope.Fm2Export) ? "Play (.nesmov / .fm2)…" : "Play movie…", Leave(PickMovieOpen), () => CanMovie() && !_host.Hardcore), stop);
        Caption(() => _host.Hardcore ? "Off in hardcore mode." : "");
        Toggle("Read-only playback", () => _movieReadOnly, SetMovieReadOnly);
        if (Shows(MenuScope.Fm2Export)) Row(PanelButton("Export last movie as .fm2 (NES)…", Leave(PickFm2Save), () => _host.Movies.Movie != null && !_host.Movies.Active));
        var net = PanelButton("Netplay…", Leave(OpenNetplay));
        _panelRefresh.Add(() => net.Text = _host.NetplayActive ? "Netplay… (connected)" : "Netplay…");
        Row(net);

        // ---- Video recording (MainActivity.Video.cs)
        BuildVideoRows();

        // ---- TAS tools, save sync & box art (MainActivity.Tas.cs, MainActivity.Sync.cs)
        BuildTasRows();
        BuildSyncRows();

        // ---- debugger and viewers (the NES's, and the shared viewers of the other systems: Debug/InspectPanels.cs)
        Section(MenuScope.Debug);
        Row(PanelButton("Debugger / viewers…", () => { if (!HardcoreBlocked("The debugger")) Leave(OpenDebug)(); }, () => !_host.Hardcore));
        Caption(() => _host.Hardcore ? "Off in hardcore mode." : "Processor debugger, chip debugger and strict mode are tabs of the Debug screen.");
        Row(PanelButton("Chip studio…", Leave(() => StartActivity(new Intent(this, typeof(Studio.ChipStudioActivity)))))); // a tracker for any emulated chip (Studio/)

        // ---- Help & about
        Section(MenuScope.About);
        Row(PanelButton("BeamRacer help…", Leave(() => HelpActivity.Open(this, ""))), // the manual, tools and Lua manual, offline (HelpActivity.cs)
            PanelButton("This menu, explained…", Leave(() => HelpActivity.Open(this, NesCore.Help.HelpTopics.AndroidMenu))));
        if (_tv) Row(PanelButton("BeamRacer on a TV…", Leave(() => HelpActivity.Open(this, NesCore.Help.HelpTopics.AndroidTv))));
        Row(PanelButton("About BeamRacer…", ShowAbout));
        Row(PanelButton("Licences…", ShowLicences));

        _skipRows = false;
        _body = null;
        RefreshPanel();
        _panelList.Post(MarkSection);
    }

    /// <summary>The panel's share of the menus' separator rule (NesEmu.MenuTidy in the desktop apps): a section whose rows are all
    /// hidden would be a blank band, so it hides with its tab; it shows again when a row does. Run after every refresh.</summary>
    void TidySections()
    {
        foreach (var (header, tab, body, name) in _sections)
        {
            bool any = false;
            for (int i = 0; i < body.ChildCount && !any; i++) any = body.GetChildAt(i)?.Visibility == ViewStates.Visible;
            var v = any ? ViewStates.Visible : ViewStates.Gone;
            if (header.Visibility != v) header.Visibility = v;
            if (tab.Visibility != v) tab.Visibility = v;
            var b = any && !_collapsed.Contains(name) ? ViewStates.Visible : ViewStates.Gone; // a folded section stays folded
            if (body.Visibility != b) body.Visibility = b;
        }
    }

    /// <summary>The Sound caption for the running system: whether its sound is stereo (the core's channel count).</summary>
    string SoundHint() => !_host.IsLoaded
        ? "Mono mixes a stereo system's left and right to the middle, for one speaker."
        : _host.Core.AudioChannels == 2 ? "This system's sound is stereo. Mono mixes left and right to the middle, for one speaker."
        : "This system's sound is mono: both choices sound the same.";

    /// <summary>About > About BeamRacer: the version, build number (the git commit count) and commit (<see cref="NesCore.BuildInfo"/>).</summary>
    void ShowAbout()
    {
        var b = new AlertDialog.Builder(this).SetTitle("About BeamRacer")!.SetMessage(NesCore.BuildInfo.AboutText("Android app"))!
            .SetPositiveButton("OK", (_, _) => { })!
            .SetNeutralButton("Copy", (_, _) =>
            {
                if (GetSystemService(ClipboardService) is Android.Content.ClipboardManager cm) cm.PrimaryClip = ClipData.NewPlainText("BeamRacer", NesCore.BuildInfo.Line);
            })!;
        if (NesCore.BuildInfo.CommitUrl is { } url)
            b.SetNegativeButton("View commit", (_, _) =>
            {
                try { StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(url))); }
                catch (ActivityNotFoundException) { }
            });
        b.Show();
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

    /// <summary>The section in view: its tab gets the beam underline and Ink text (the others Dim) and is scrolled into the
    /// nav strip's view; once its band has scrolled above the list's top, a copy of it stays pinned there.</summary>
    void MarkSection()
    {
        if (_sections.Count == 0 || _sections[^1].header.Top == 0) return; // not laid out yet: BuildPanel posts another pass
        int y = _panelScroll.ScrollY, cur = 0;
        for (int i = 0; i < _sections.Count; i++) if (_sections[i].header.Top <= y) cur = i;
        if (!_panelScroll.CanScrollVertically(1) && _panelScroll.ScrollY > 0) cur = _sections.Count - 1; // at the end: the last one
        for (int i = 0; i < _sections.Count; i++)
        {
            var tab = _sections[i].tab;
            if (tab.Selected == (i == cur)) continue;
            tab.Selected = i == cur;
            tab.SetTextColor(i == cur ? UiUtil.Fg : UiUtil.Dim);
            if (i == cur) // keep the current tab in view in the strip (smooth: it follows the scrolling)
            {
                int left = tab.Left - _mp8 * 4, right = tab.Right + _mp8 * 4, sx = _navScroll.ScrollX, w = _navScroll.Width;
                if (left < sx) _navScroll.SmoothScrollTo(Math.Max(0, left), 0);
                else if (right > sx + w) _navScroll.SmoothScrollTo(right - w, 0);
            }
        }
        // pinned band: shown while the current section's own band is above the top of the list
        bool pin = _sections[cur].header.Bottom <= _panelScroll.ScrollY;
        if (pin && _stickyFor != cur)
        {
            _stickyFor = cur;
            ((TextView)_sticky.GetChildAt(1)!).Text = BandText(_sections[cur].name).ToUpperInvariant();
        }
        var vis = pin ? ViewStates.Visible : ViewStates.Gone;
        if (_sticky.Visibility != vis) _sticky.Visibility = vis;
        // the next section's band pushes the pinned one up out of the way, so two bands never stack
        float push = 0;
        if (pin && cur + 1 < _sections.Count && _sticky.Height > 0)
            push = Math.Min(0, _sections[cur + 1].header.Top - _panelScroll.ScrollY - _sticky.Height);
        if (_sticky.TranslationY != push) _sticky.TranslationY = push;
    }

    /// <summary>While the pinned band shows, a focused row that the list would scroll to the top of the viewport is scrolled
    /// to sit just below the band instead: the focus moves on under the band, and the next D-pad step still moves it.</summary>
    void KeepFocusBelowBand(View? focus)
    {
        if (focus == null || !_menuOpen || _sticky.Visibility != ViewStates.Visible || _sticky.Height <= 0) return;
        int top = 0;
        View? v = focus;
        while (v != null && v != _panelList) { top += v.Top; v = v.Parent as View; }
        if (v == null) return; // not a row of the list
        // a smooth scroll: it replaces the one the focus change may have started (a plain ScrollTo is undone by that animation)
        if (top < _panelScroll.ScrollY + _sticky.Height) _panelScroll.SmoothScrollTo(0, Math.Max(0, top - _sticky.Height));
    }

    /// <summary>A section's name for its band: the band's pixel font has no "&amp;", so it is spelt out.</summary>
    static string BandText(string name) => name.Replace(" & ", " and ");

    /// <summary>Whether a scoped row of a shared section shows for the running system (MenuScope; with no game loaded every
    /// system's rows show, to set them up in advance).</summary>
    bool Shows(MenuScope.Item item) => item.Shows(_host.IsLoaded ? _host.RunningSystem : null);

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

    /// <summary>Adds a row to the current section's body, unless the section belongs to another system than the running one
    /// (<see cref="Section"/>).</summary>
    void AddPanelView(View v, ViewGroup.LayoutParams? lp = null)
    {
        if (_skipRows) return;
        var to = (ViewGroup?)_body ?? _panelList;
        if (lp == null) to.AddView(v); else to.AddView(v, lp);
    }

    /// <summary>The rows being built belong to a section of another system than the running one: they are left out of the panel.</summary>
    bool _skipRows;
    /// <summary>Titles of the sections the user folded (kept in the preferences).</summary>
    HashSet<string> _collapsed = new();

    /// <summary>
    /// Starts a section (every section is declared in <see cref="MenuScope"/> with the systems it is for): its band (a raised
    /// strip with the beam mark, the title and a fold chevron) and a body for its rows, plus a tab in the nav strip. A section of
    /// another system than the running one is left out with its rows. A tap (or A / Enter) on the band folds or unfolds it.
    /// </summary>
    void Section(MenuScope.Item item, string? title = null)
    {
        _skipRows = false;
        _body = null;
        if (!item.IsSection || !Shows(item)) { _skipRows = true; return; }
        string name = title ?? item.Name;
        var body = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        body.SetPadding(_mp4, 0, 0, _mp8);
        bool folded = _collapsed.Contains(name);
        body.Visibility = folded ? ViewStates.Gone : ViewStates.Visible;
        var band = SectionBand(name, body, sticky: false);
        _panelList.AddView(band, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _sections.Count == 0 ? _mp8 : _mp8 * 3 });
        _panelList.AddView(body, new LinearLayout.LayoutParams(-1, -2));
        _body = body;
        // the tab: caps, Dim; the section in view gets the beam underline (state "selected") and Ink
        var nav = new TextView(this) { Text = name.ToUpperInvariant(), Typeface = UiUtil.Semi(this), TextSize = 13, Focusable = true, Clickable = true, LetterSpacing = 0.06f };
        nav.SetTextColor(UiUtil.Dim);
        nav.SetPadding(_mp8 + _mp4, _mp8 + _mp4, _mp8 + _mp4, _mp8 + _mp4);
        var bg = new StateListDrawable();
        bg.AddState(new[] { Android.Resource.Attribute.StateFocused }, new CutDrawable(0, Brand.Cyan, 2f * _md, Brand.Cut * _md));
        bg.AddState(new[] { Android.Resource.Attribute.StateSelected }, new BeamLine { Height = 3 * _md });
        bg.AddState(new[] { Android.Resource.Attribute.StatePressed }, new CutDrawable(Brand.Raised, 0, 0, Brand.Cut * _md));
        nav.Background = bg;
        nav.Click += (_, _) =>
        {
            if (body.Visibility != ViewStates.Visible) Fold(name, body, band, false); // a jump opens a folded section
            _panelScroll.SmoothScrollTo(0, band.Top);
        };
        _panelNav.AddView(nav, new LinearLayout.LayoutParams(-2, -2));
        _sections.Add((band, nav, body, name));
    }

    /// <summary>A section's band: the beam mark, the title in Silkscreen caps (cyan on Raised, WCAG AA) and the fold chevron
    /// (Dim). sticky: the pinned copy over the list (a tap scrolls back to the section's top; no fold).</summary>
    LinearLayout SectionBand(string name, LinearLayout? body, bool sticky)
    {
        var band = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal, Focusable = !sticky, Clickable = true };
        band.SetGravity(GravityFlags.CenterVertical);
        band.SetPadding(_mp8, _mp8 + _mp4 / 2, _mp8 + _mp4, _mp8 + _mp4 / 2);
        float cut = Brand.Cut * _md;
        var bg = new StateListDrawable();
        bg.AddState(new[] { Android.Resource.Attribute.StateFocused }, new CutDrawable(Brand.Raised, Brand.Cyan, 2.5f * _md, cut));
        bg.AddState(new[] { Android.Resource.Attribute.StatePressed }, new CutDrawable(Brand.SelectionIdle, Brand.Rim, _md, cut));
        bg.AddState(Array.Empty<int>(), new CutDrawable(Brand.Raised, sticky ? Brand.Edge : Brand.Rim, _md, cut));
        band.Background = bg;
        if (sticky) band.Elevation = 4 * _md;
        // the beam mark: a short slanted bar in the beam gradient, the brand's "section starts here"
        var mark = new View(this) { Background = new CutDrawable(0, 0, 0, 3 * _md) { Gradient = true } };
        band.AddView(mark, new LinearLayout.LayoutParams((int)(6 * _md), (int)(18 * _md)) { RightMargin = _mp8 + _mp4 / 2 });
        var t = UiUtil.Header(this, BandText(name), 13);
        t.SetSingleLine(true);
        t.Ellipsize = TextUtils.TruncateAt.End;
        band.AddView(t, new LinearLayout.LayoutParams(0, -2, 1f));
        var chev = UiUtil.Label(this, 14);
        chev.SetTextColor(UiUtil.Dim);
        band.AddView(chev, new LinearLayout.LayoutParams(-2, -2));
        if (sticky)
        {
            chev.Text = "▴"; // the small triangle, the size of the fold chevrons (▾ ▸)
            band.Click += (_, _) => { if (_stickyFor >= 0 && _stickyFor < _sections.Count) _panelScroll.SmoothScrollTo(0, _sections[_stickyFor].header.Top); };
            return band;
        }
        void Mark() { bool open = body!.Visibility == ViewStates.Visible; chev.Text = open ? "▾" : "▸"; band.ContentDescription = name + (open ? ", section, open" : ", section, folded"); }
        Mark();
        band.Click += (_, _) => { Fold(name, body!, band, body!.Visibility == ViewStates.Visible); Mark(); };
        return band;
    }

    /// <summary>Folds (or opens) a section and remembers it.</summary>
    void Fold(string name, LinearLayout body, View band, bool fold)
    {
        body.Visibility = fold ? ViewStates.Gone : ViewStates.Visible;
        if (fold) _collapsed.Add(name); else _collapsed.Remove(name);
        Store.Edit()!.PutStringSet(PrefMenuCollapsed, _collapsed)!.Apply();
        if (band is LinearLayout b && b.ChildCount > 2 && b.GetChildAt(2) is TextView chev) chev.Text = fold ? "▸" : "▾";
        _panelList.Post(MarkSection);
    }

    TextView Label(string text, string? help = null)
    {
        var t = UiUtil.Label(this, 13);
        t.Typeface = UiUtil.Semi(this);
        t.Text = text;
        t.SetTextColor(UiUtil.Dim);
        t.SetPadding(0, _mp8 + _mp4, 0, 0);
        SetHelp(t, help, text);
        AddPanelView(t);
        return t;
    }

    /// <summary>A setting's help line: its spoken description, and a long-press tooltip where the system shows one
    /// (Android 8.0, API 26, and up; the app runs from Android 7.0, so the tooltip is skipped below it).</summary>
    static void SetHelp(View v, string? help, string spoken)
    {
        if (string.IsNullOrEmpty(help)) return;
        v.ContentDescription = spoken + ". " + help;
        if (OperatingSystem.IsAndroidVersionAtLeast(26)) v.TooltipText = help;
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
    void Choice(string label, string[] names, Func<int> get, Action<int> set, Func<bool>? enabled = null, int perRow = 0, string? help = null)
    {
        Label(label, help);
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

    void Toggle(string text, Func<bool> get, Action<bool> set, Func<bool>? enabled = null, string? help = null)
    {
        var sw = new Switch(this) { Text = text, TextSize = 14, Focusable = true };
        SetHelp(sw, help, text);
        UiUtil.StyleSwitch(this, sw); // cut track, slanted thumb, cyan when on
        sw.Background = ChipBg(UiUtil.Bg, transparent: true);
        sw.SetPadding(_mp8, _mp8, _mp8, _mp8);
        sw.SwitchPadding = _mp8 * 2;
        sw.SetMinHeight(UiUtil.Target(this)); sw.SetMinimumHeight(UiUtil.Target(this)); // a 48 dp touch target
        sw.Click += (_, _) => { set(sw.Checked); RefreshPanel(); };
        _panelRefresh.Add(() => { bool v = get(); if (sw.Checked != v) sw.Checked = v; });
        BindEnabled(sw, enabled);
        AddPanelView(sw, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp4 });
    }

    void Dropdown(string label, string[] names, Func<int> get, Action<int> set, Func<bool>? enabled = null, string? help = null)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var l = UiUtil.Label(this, 14);
        l.Text = label;
        SetHelp(l, help, label);
        var sp = new Spinner(this, SpinnerMode.Dropdown) { Adapter = new DropAdapter(this, names), Focusable = true };
        SetHelp(sp, help, label);
        UiUtil.StyleSpinner(this, sp); // the control tokens (NesCore.Branding.ControlTokens)
        sp.Background = ChipBg(UiUtil.Panel);
        sp.SetPopupBackgroundDrawable(UiUtil.Card(this));
        sp.SetPadding(_mp8, _mp4, _mp8, _mp4);
        sp.ItemSelected += (_, e) => { if (e.Position != get()) { set(e.Position); RefreshPanel(); } };
        _panelRefresh.Add(() => { int v = get(); if (v >= 0 && v < names.Length && sp.SelectedItemPosition != v) sp.SetSelection(v, false); });
        BindEnabled(sp, enabled);
        row.AddView(l, new LinearLayout.LayoutParams(0, -2, 1f) { Gravity = GravityFlags.CenterVertical, RightMargin = UiUtil.Px(this, NesCore.Branding.ControlTokens.AndroidGap) });
        row.AddView(sp, new LinearLayout.LayoutParams(0, -2, 2f) { Gravity = GravityFlags.CenterVertical });
        AddPanelView(row, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _mp8 });
    }

    void Stepper(string label, Func<string> value, Action minus, Action plus, string? help = null)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var l = UiUtil.Label(this, 14);
        l.Text = label;
        SetHelp(l, help, label);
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
