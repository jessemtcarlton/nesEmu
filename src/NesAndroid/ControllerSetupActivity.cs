using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Text.Style;
using Android.Views;

namespace NesAndroid;

/// <summary>
/// Controllers: which device is which player (press-a-button assignment, swap, forget, live button view), per-player remapping
/// of controller and keyboard / mouse buttons, and hotkeys (with combos). Everything is navigable with a controller:
/// D-pad / stick moves, pad A activates, Done (or Back) leaves; pad B and the other pad buttons only light up the live view here.
/// The model is InputMap.cs; GamepadInput feeds it.
/// </summary>
[Activity(Label = "Controllers", Theme = "@style/BeamRacer",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize |
                           ConfigChanges.ScreenLayout | ConfigChanges.KeyboardHidden | ConfigChanges.Keyboard |
                           ConfigChanges.Navigation | ConfigChanges.UiMode | ConfigChanges.Density,
    ScreenOrientation = ScreenOrientation.Unspecified)]
public class ControllerSetupActivity : Activity
{
    enum Tab { Players, Buttons, Hotkeys }
    enum Mode { None, Detect, Capture }

    Tab _tab;
    int _player;
    bool _kbProfile;
    /// <summary>The console whose buttons the Buttons tab and the live view show (starts at the running one's).</summary>
    NesCore.Systems.ConsoleSystem _console = !GamepadInput.Ready ? NesCore.Systems.ConsoleSystem.Nes : GamepadInput.Router.System switch
    {
        NesCore.Systems.ConsoleSystem.SuperNes or NesCore.Systems.ConsoleSystem.GameBoyAdvance or NesCore.Systems.ConsoleSystem.GameGear
            or NesCore.Systems.ConsoleSystem.MegaDrive or NesCore.Systems.ConsoleSystem.VirtualBoy or NesCore.Systems.ConsoleSystem.PokemonMini
            or NesCore.Systems.ConsoleSystem.GameAndWatch or NesCore.Systems.ConsoleSystem.PcEngine or NesCore.Systems.ConsoleSystem.PlayStation
            or NesCore.Systems.ConsoleSystem.Nintendo64 or NesCore.Systems.ConsoleSystem.Saturn => GamepadInput.Router.System,
        NesCore.Systems.ConsoleSystem.MasterSystem or NesCore.Systems.ConsoleSystem.Sg1000 => NesCore.Systems.ConsoleSystem.MasterSystem,
        _ => NesCore.Systems.ConsoleSystem.Nes,
    };
    /// <summary>The Master System and Game Gear rows are the NES's (SmsCore.SegaInput) under the Sega pads' names.</summary>
    static readonly (NesCore.Systems.ConsoleSystem System, string Name)[] Consoles =
        [(NesCore.Systems.ConsoleSystem.Nes, "NES / Game Boy"), (NesCore.Systems.ConsoleSystem.SuperNes, "Super NES"), (NesCore.Systems.ConsoleSystem.GameBoyAdvance, "GBA"),
         (NesCore.Systems.ConsoleSystem.MasterSystem, "Master System"), (NesCore.Systems.ConsoleSystem.GameGear, "Game Gear"),
         (NesCore.Systems.ConsoleSystem.MegaDrive, "Mega Drive"),
         (NesCore.Systems.ConsoleSystem.VirtualBoy, "Virtual Boy"), (NesCore.Systems.ConsoleSystem.PokemonMini, "Pokémon Mini"),
         (NesCore.Systems.ConsoleSystem.GameAndWatch, "Game & Watch"), (NesCore.Systems.ConsoleSystem.PcEngine, "PC Engine"), (NesCore.Systems.ConsoleSystem.PlayStation, "PlayStation"),
         (NesCore.Systems.ConsoleSystem.Nintendo64, "Nintendo 64"), (NesCore.Systems.ConsoleSystem.Saturn, "Saturn"), (NesCore.JissenMahjong.SetupId, "Jissen Mahjong")];
    Mode _mode;
    int _detectPlayer, _capAction, _capSlot;
    bool _capHot;
    BindCapture? _capture;
    string? _focusTag;
    string _devSig = "";

    LinearLayout _content = null!;
    ScrollView _scroll = null!;
    TextView _status = null!;
    Button _cancel = null!;
    Button[] _tabs = null!;
    readonly List<Action> _live = new();
    readonly HashSet<Keycode> _swallowUp = new();
    Handler _handler = null!;
    Action _tick = null!;
    bool _resumed;
    float _d;
    int _p4, _p8;

    static InputRouter R => GamepadInput.Router;
    static InputSettings S => GamepadInput.Settings;
    int Players => Math.Clamp(GamepadInput.PlayerCount, 2, GamepadInput.MaxSlots);

    protected override void AttachBaseContext(Android.Content.Context? @base) => base.AttachBaseContext(Tv.Wrap(@base)); // larger text on a TV

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        GamepadInput.Init(this, null); // normally done by MainActivity; this screen may be restored on its own
        _d = Resources!.DisplayMetrics!.Density;
        _p4 = (int)(4 * _d); _p8 = (int)(8 * _d);
        _handler = new Handler(Looper.MainLooper!);
        _tick = () => { if (!_resumed) return; Tick(); _handler.PostDelayed(_tick, 200); };

        var root = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        root.SetPadding(_p8, _p8, _p8, _p8);
        // fitsSystemWindows replaces a view's own padding with the insets, so it goes on an outer frame.
        var frame = new FrameLayout(this);
        frame.SetBackgroundColor(UiUtil.Bg);
        frame.SetFitsSystemWindows(true);
        frame.AddView(root, new FrameLayout.LayoutParams(-1, -1));

        var title = UiUtil.TitleText(this, "", 22);
        title.Text = "Controllers";
        root.AddView(HelpActivity.TitleRow(this, title, NesCore.Help.HelpTopics.AndroidControllers)); // context help

        var tabs = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        string[] names = { "Players", "Buttons", "Hotkeys" };
        _tabs = new Button[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            var t = (Tab)i;
            _tabs[i] = Chip(names[i], UiUtil.Panel, () => { StopMode(); _tab = t; Rebuild(); }, "tab" + i);
            tabs.AddView(_tabs[i], new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = i < names.Length - 1 ? _p4 : 0 });
        }
        root.AddView(tabs, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p8 });

        _content = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical };
        _content.SetPadding(0, 0, 0, _p8 * 2);
        _scroll = new ScrollView(this);
        _scroll.AddView(_content);
        root.AddView(_scroll, new LinearLayout.LayoutParams(-1, 0, 1f) { TopMargin = _p8 });

        _status = UiUtil.Mono(this, 12);
        _status.SetTextColor(UiUtil.Dim);
        _status.SetPadding(0, _p4, 0, _p4);
        root.AddView(_status);

        var bottom = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        _cancel = Chip("Cancel", UiUtil.Panel, () => { StopMode(); Rebuild(); }, "cancel");
        bottom.AddView(_cancel, new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = _p4 });
        // Explicit exit so a controller-only user doesn't depend on the pad mapping a button to system Back.
        var done = Chip("Done", UiUtil.Panel, Finish, "done");
        bottom.AddView(done, new LinearLayout.LayoutParams(0, -2, 1f));
        root.AddView(bottom, new LinearLayout.LayoutParams(-1, -2));

        SetContentView(frame);
        Tv.Setup(this); // focus ring; on a TV landscape and overscan margins
        Rebuild();
    }

    protected override void OnResume()
    {
        base.OnResume();
        _resumed = true;
        GamepadInput.Monitoring = true; // live view only: no hotkeys while this screen is open
        GamepadInput.ReleaseAll();
        GamepadInput.Raw = OnRaw;
        GamepadInput.Changed = () => { if (_resumed) Tick(); };
        R.Recompute();
        _devSig = DeviceSignature();
        Rebuild();
        _handler.PostDelayed(_tick, 200);
    }

    protected override void OnPause()
    {
        _resumed = false;
        StopMode();
        GamepadInput.Raw = null;
        GamepadInput.Changed = null;
        GamepadInput.Monitoring = false;
        GamepadInput.ReleaseAll();
        _handler.RemoveCallbacks(_tick);
        base.OnPause();
    }

    // ------------------------------------------------------------ building blocks
    Drawable ChipBg(Color fill) => UiUtil.Chip(this, fill);

    Button Chip(string text, Color fill, Action click, string? tag, bool enabled = true)
    {
        var b = UiUtil.Btn(this, text);
        b.Background = ChipBg(fill);
        if (fill == UiUtil.Accent) b.SetTextColor(UiUtil.Bg);
        b.Focusable = true;
        b.SetPadding(_p8, _p8, _p8, _p8);
        if (tag != null) b.Tag = new Java.Lang.String(tag);
        b.Click += (_, _) => { if (tag != null) _focusTag = tag; click(); };
        b.Enabled = enabled;
        b.Alpha = enabled ? 1f : NesCore.Branding.Theme.DisabledAlpha;
        return b;
    }

    TextView Text(string s, float sp = 12, Color? color = null)
    {
        var t = UiUtil.Mono(this, sp);
        t.Text = s;
        if (color != null) t.SetTextColor(color.Value);
        return t;
    }

    void Header(string s)
    {
        var h = Text(s, 13, UiUtil.Accent);
        h.SetPadding(0, _p8 * 2, 0, _p4);
        _content.AddView(h);
    }

    void Caption(string s)
    {
        var t = Text(s, 11, UiUtil.Dim);
        t.SetPadding(0, _p4, 0, 0);
        _content.AddView(t);
    }

    LinearLayout Row(params View[] views)
    {
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        for (int i = 0; i < views.Length; i++)
            row.AddView(views[i], new LinearLayout.LayoutParams(0, -2, 1f) { RightMargin = i < views.Length - 1 ? _p4 : 0 });
        _content.AddView(row, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });
        return row;
    }

    void Choice(string label, string[] names, int current, Action<int> set, string tagPrefix)
    {
        if (label.Length > 0) { var l = Text(label, 12); l.SetPadding(0, _p8, 0, 0); _content.AddView(l); }
        var views = new View[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            int idx = i;
            views[i] = Chip(names[i], i == current ? UiUtil.Accent : UiUtil.Panel, () => { set(idx); Rebuild(); }, tagPrefix + i);
        }
        Row(views);
    }

    // ------------------------------------------------------------ content
    void Rebuild()
    {
        UpdateBackCallback();
        _live.Clear();
        _content.RemoveAllViews();
        for (int i = 0; i < _tabs.Length; i++)
        {
            bool on = i == (int)_tab;
            _tabs[i].Background = ChipBg(on ? UiUtil.Accent : UiUtil.Panel);
            _tabs[i].SetTextColor(on ? UiUtil.Bg : UiUtil.Fg);
        }
        switch (_tab)
        {
            case Tab.Players: BuildPlayers(); break;
            case Tab.Buttons: BuildButtons(); break;
            case Tab.Hotkeys: BuildHotkeys(); break;
        }
        _cancel.Visibility = _mode == Mode.None ? ViewStates.Gone : ViewStates.Visible;
        UpdateStatus();
        Live();
        if (_focusTag != null && !_content.IsInTouchMode)
            _content.FindViewWithTag(new Java.Lang.String(_focusTag))?.RequestFocus();
    }

    void UpdateStatus()
    {
        _status.SetTextColor(_mode == Mode.None ? UiUtil.Dim : UiUtil.Accent);
        _status.Text = _mode switch
        {
            Mode.Detect => $"Player {_detectPlayer + 1}: press any button on the controller or a key on the keyboard that should be player {_detectPlayer + 1}. Back / Cancel aborts.",
            Mode.Capture when _capHot => $"{InputSettings.HotkeyNames[_capAction]}: hold the button(s) - several together for a combo, e.g. Select + R1 - then let go. Back / Cancel aborts.",
            Mode.Capture => $"P{_player + 1} {InputSettings.ActionNames[_capAction]}: " +
                            (_kbProfile ? "press a key or mouse button." : "press a controller button or move a stick / trigger.") + " Back / Cancel aborts.",
            _ => _tab switch
            {
                Tab.Players => "Press buttons on any controller to see it light up below.",
                Tab.Buttons => "Tap a binding (or +), then press the input. ✕ clears a row.",
                _ => "Hotkeys work from every controller and keyboard.",
            },
        };
    }

    // ---- players
    void BuildPlayers()
    {
        int n = Players;
        for (int p = 0; p < GamepadInput.MaxSlots; p++)
        {
            int pl = p;
            bool on = p < n;
            Header($"Player {p + 1}" + (on ? "" : p < 4 ? "  (needs a 4-player adapter)" : "  (needs a multitap)"));
            var info = Text("", 12, on ? UiUtil.Fg : UiUtil.Dim);
            _content.AddView(info);
            _live.Add(() => info.Text = PlayerText(pl));
            if (!on) Caption(p < 4 ? "Select Four Score or Famicom 4-player in Menu > Input (NES), or a multitap in Controller ports, to use players 3 and 4."
                : "Players 5-8 play on a multitap (Super NES, Mega Drive, PlayStation: Controller ports) and in netplay.");
            bool detecting = _mode == Mode.Detect && _detectPlayer == p;
            Row(Chip(detecting ? "Press a button now…" : "Press a button…", detecting ? UiUtil.Accent : UiUtil.Panel,
                    () => { StartDetect(pl); }, "det" + p, on),
                Chip("Forget device", UiUtil.Panel, () => { StopMode(); R.Forget(pl); Rebuild(); }, "fgt" + p,
                    on && (S.Slots[p].PadDesc != null || S.Slots[p].KbDesc != null)));
            var swaps = new List<View>();
            var lbl = Text("Swap with", 12, UiUtil.Dim);
            lbl.Gravity = GravityFlags.CenterVertical;
            swaps.Add(lbl);
            for (int q = 0; q < GamepadInput.MaxSlots; q++)
            {
                if (q == p) continue;
                int other = q;
                swaps.Add(Chip("P" + (q + 1), UiUtil.Panel, () => { StopMode(); R.Swap(pl, other); Rebuild(); }, $"swp{p}{q}", on && q < n));
            }
            Row(swaps.ToArray());
        }

        Header("Connected devices");
        var devs = R.Devices.OrderBy(d => d.Kind).ThenBy(d => d.Name).ToList();
        if (devs.Count == 0) Caption("No controller, keyboard or mouse found. Plug one in or pair it over Bluetooth.");
        foreach (var d in devs)
        {
            var dv = d;
            var t = Text("", 12);
            t.SetPadding(0, _p4, 0, _p4);
            _content.AddView(t);
            _live.Add(() => t.TextFormatted = DeviceText(dv));
        }

        Header("On-screen controls");
        Choice("", new[] { "Hide when a controller is used", "Always show", "Never show" }, S.TouchMode,
            i => { S.TouchMode = i; GamepadInput.SaveAll(); }, "touch");
        Caption("Touch always drives player 1, together with player 1's controller and keyboard.");
        Header("TV remote");
        Choice("", new[] { "Plays as player 1", "Menus only" }, S.RemoteAsPad ? 0 : 1,
            i => { S.RemoteAsPad = i == 0; GamepadInput.SaveAll(); }, "remote");
        Caption("Plays as player 1: the remote's D-pad steers, OK is A and Play / Pause is Start, for simple games. Back opens the menu " +
                "either way (on a TV; hold Back to quit) and the Menu key too. A controller is better for most games.");
        Header("Mouse");
        Caption("With a Zapper plugged in, the mouse aims at the pointer on the game picture and the left button fires. " +
                "With an Arkanoid paddle, the paddle follows the pointer and the left button is the paddle button. " +
                "Mouse buttons can also be bound in the keyboard & mouse profile (Buttons tab) and as hotkeys.");
    }

    string PlayerText(int p)
    {
        var lines = new List<string>();
        var sl = S.Slots[p];
        if (p == 0)
            lines.Add("Touch screen: " + (S.TouchMode == 2 ? "off (never shown)" : S.TouchMode == 1 ? "on-screen controls, always shown" : "on-screen controls (hidden while a controller is used)"));
        var c = R.ClaimedBy(p);
        if (c != null) lines.Add("Controller: " + c.Name + (sl.Locked ? "  - assigned" : "  - first to press"));
        else if (sl.PadDesc != null)
            lines.Add("Controller: " + (sl.PadName ?? "controller") + (R.IsConnected(sl.PadDesc, true) ? "" : "  - disconnected") +
                      (sl.Locked ? " (kept for it)" : " (remembered; another controller may take this player)"));
        else lines.Add("Controller: any unassigned controller" + (p < Players ? " (first one to press a button)" : ""));
        if (sl.KbDesc != null) lines.Add("Keyboard / mouse: " + (sl.KbName ?? "keyboard") + (R.IsConnected(sl.KbDesc, false) ? "" : "  - disconnected"));
        else if (p == 0 || !S.Kb[p].IsEmpty) lines.Add("Keyboard / mouse: any" + (p == 0 ? "" : " (keys bound for this player)"));
        else lines.Add("Keyboard / mouse: none (assign one, or bind keys in Buttons)");
        return string.Join("\n", lines);
    }

    /// <summary>Short names of the buttons in the live view.</summary>
    static string LiveName(GameAction a) => a switch
    {
        GameAction.Up => "↑", GameAction.Down => "↓", GameAction.Left => "←", GameAction.Right => "→",
        GameAction.Select => "SEL", GameAction.Start => "STA", GameAction.TurboA => "tA", GameAction.TurboB => "tB",
        GameAction.SnesA => "A", GameAction.SnesB => "B", GameAction.SnesX => "X", GameAction.SnesY => "Y",
        _ => a.ToString(),
    };

    Java.Lang.ICharSequence DeviceText(InputDev d)
    {
        var sb = new SpannableStringBuilder();
        string kind = d.Kind switch { DevKind.Pad => "controller", DevKind.Keyboard => d.Remote ? "TV remote" : "keyboard", _ => "mouse" };
        string who;
        if (d.Kind == DevKind.Pad)
        {
            int p = R.PadPlayer(d, false);
            who = p >= 0 ? "P" + (p + 1) : "no player yet (press a button)";
        }
        else
        {
            var ps = R.KbPlayers(d);
            who = ps.Count == 0 ? "no player" : string.Join(", ", ps.Select(x => "P" + (x + 1)));
        }
        sb.Append(d.Name + "  (" + kind + ") → " + who + "\n  ");
        foreach (var a in InputSettings.RowsFor(R.System)) // the device's buttons on the running console
        {
            string name = LiveName(a);
            int start = sb.Length();
            bool lit = (d.Buttons >> (int)a & 1) != 0;
            sb.Append(lit ? "[" + name + "]" : " " + name + " ");
            sb.SetSpan(new ForegroundColorSpan(lit ? UiUtil.Accent : UiUtil.Dim), start, sb.Length(), SpanTypes.ExclusiveExclusive);
            if (lit) sb.SetSpan(new StyleSpan(TypefaceStyle.Bold), start, sb.Length(), SpanTypes.ExclusiveExclusive);
        }
        if (d.Held.Count > 0)
        {
            int start = sb.Length();
            sb.Append("\n  held: " + string.Join(", ", d.Held.Select(r => InputNames.Ref(r, d.IsKeyboardLike, d.Family))));
            sb.SetSpan(new ForegroundColorSpan(UiUtil.Fg), start, sb.Length(), SpanTypes.ExclusiveExclusive);
        }
        return sb;
    }

    void StartDetect(int p)
    {
        _mode = Mode.Detect;
        _detectPlayer = p;
        Rebuild();
    }

    // ---- buttons
    void BuildButtons()
    {
        var pv = new View[GamepadInput.MaxSlots];
        for (int p = 0; p < pv.Length; p++)
        {
            int pl = p;
            pv[p] = Chip("P" + (p + 1), p == _player ? UiUtil.Accent : UiUtil.Panel, () => { StopMode(); _player = pl; Rebuild(); }, "pl" + p);
            if (p >= Players) pv[p].Alpha = p == _player ? 0.85f : NesCore.Branding.Theme.DisabledAlpha;
        }
        Row(pv);
        Row(Chip("Controller", !_kbProfile ? UiUtil.Accent : UiUtil.Panel, () => { StopMode(); _kbProfile = false; Rebuild(); }, "prof0"),
            Chip("Keyboard & mouse", _kbProfile ? UiUtil.Accent : UiUtil.Panel, () => { StopMode(); _kbProfile = true; Rebuild(); }, "prof1"));
        Row(Consoles.Select(c => Chip(c.Name, _console == c.System ? UiUtil.Accent : UiUtil.Panel, () => { StopMode(); _console = c.System; Rebuild(); }, "con" + (int)c.System)).ToArray());
        if (_kbProfile && _player > 0 && S.Kb[_player].IsEmpty && S.Slots[_player].KbDesc == null)
            Caption($"Keys bound here make any keyboard drive player {_player + 1} too (two players on one keyboard), unless a keyboard is assigned to it.");
        var t = _kbProfile ? S.Kb[_player] : S.Pad[_player];
        DiagramRow(t);
        foreach (var a in InputSettings.RowsFor(_console)) BindingRow(t, (int)a, false);
        if (_console == NesCore.JissenMahjong.SetupId)
            Caption("While it is plugged in, player 1's buttons drive this controller; Select and Start are the NES ones.");
        else if (_console != NesCore.Systems.ConsoleSystem.Nes && !_kbProfile)
            Caption("L and R are on the triggers (L2 / R2): L1 / R1 are the rewind and fast-forward hotkeys. Rebind them here, or change the hotkeys.");
        if (!_kbProfile)
        {
            int[] dz = { 25, 35, 50, 65, 80 };
            int cur = Array.IndexOf(dz, (int)Math.Round(S.DeadZone * 100));
            Choice("Analog dead zone (sticks and triggers)", dz.Select(v => v + "%").ToArray(), cur,
                i => { S.DeadZone = dz[i] / 100f; GamepadInput.SaveAll(); }, "dz");
        }
        Row(Chip($"Reset P{_player + 1} {(_kbProfile ? "keyboard & mouse" : "controller")} to defaults", UiUtil.Panel, () =>
        {
            StopMode();
            t.CopyFrom(_kbProfile ? InputSettings.DefaultKb(_player) : InputSettings.DefaultPad());
            GamepadInput.SaveAll();
            Rebuild();
        }, "reset"));
    }

    // ---- hotkeys
    void BuildHotkeys()
    {
        Caption("Combos (e.g. Select + R1) let a controller do everything: the first button still reaches the game until the combo is complete. " +
                "Save / load state use the slot chosen with the slot hotkeys (1-3, marked ◂ in the menu).");
        string[] roles = ["Nothing", "Rewind / fast-forward", "Load / save state"];
        Choice("L1 / R1 on consoles without L / R buttons", roles, (int)S.UpperShoulders, i => { S.UpperShoulders = (NesCore.ShoulderRole)i; GamepadInput.SaveAll(); }, "shup");
        Choice("L2 / R2 (triggers) on consoles without L / R buttons", roles, (int)S.LowerShoulders, i => { S.LowerShoulders = (NesCore.ShoulderRole)i; GamepadInput.SaveAll(); }, "shlo");
        Caption("Left: rewind or load state; right: fast-forward or save state. A button bound to a hotkey below, or to a button the console reads, keeps that.");
        for (int h = 0; h < S.Hot.Count; h++) BindingRow(S.Hot, h, true);
        var all = S.Conflicts(Players);
        if (all.Count > 0)
        {
            Header("Conflicts (both happen)");
            foreach (var c in all) Caption("• " + c);
        }
        Row(Chip("Reset hotkeys to defaults", UiUtil.Panel, () => { StopMode(); S.Hot.CopyFrom(InputSettings.DefaultHot()); GamepadInput.SaveAll(); Rebuild(); }, "hreset"));
    }

    /// <summary>The console's controller with the player's first binding of each button (BindingDiagramView.cs): tap a button to
    /// bind it again (the first binding is replaced), lit while the player holds it.</summary>
    void DiagramRow(BindingTable t)
    {
        var rows = InputSettings.RowsFor(_console);
        var view = new BindingDiagramView(this) { Tag = new Java.Lang.String("diagram") };
        view.SetButtons(_console, rows.Select(a => InputSettings.ActionLabel((int)a, _console)).ToArray());
        view.SetBindings(rows.Select(a =>
        {
            var list = t[(int)a];
            return list.Count == 0 ? "-" : InputNames.Binding(list[0], _kbProfile) + (list.Count > 1 ? $"  +{list.Count - 1}" : "");
        }).ToArray());
        if (_mode == Mode.Capture && !_capHot && _capSlot == 0) view.Capturing = rows.ToList().IndexOf((GameAction)_capAction);
        view.ButtonActivated += i => { _focusTag = "diagram"; StartCapture((int)rows[i], 0, false); };
        _live.Add(() => view.Held = DiagramHeld(rows));
        _content.AddView(view, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p8 });
    }

    /// <summary>The buttons the selected player holds now on the console shown (bit n = row n), from every device driving it.</summary>
    uint DiagramHeld(IReadOnlyList<GameAction> rows)
    {
        long held = 0;
        foreach (var d in R.Devices)
        {
            if (d.Held.Count == 0) continue;
            bool pad = d.Kind == DevKind.Pad;
            if (pad ? R.PadPlayer(d, false) != _player : !R.KbPlayers(d).Contains(_player)) continue;
            held |= InputRouter.Held(pad ? S.Pad[_player] : S.Kb[_player], d, rows);
        }
        uint m = 0;
        for (int i = 0; i < rows.Count; i++) if ((held >> (int)rows[i] & 1) != 0) m |= 1u << i;
        return m;
    }

    /// <summary>"Up   [D-pad ↑] [Hat ↑] [Stick ↑] [+]   ✕" plus a conflict note.</summary>
    void BindingRow(BindingTable t, int a, bool hot)
    {
        bool kb = !hot && _kbProfile;
        string prefix = hot ? "h" : "b";
        var row = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var label = Text(hot ? InputSettings.HotkeyNames[a] : InputSettings.ActionLabel(a, _console), 13);
        row.AddView(label, new LinearLayout.LayoutParams((int)((hot ? 120 : 72) * _d), -2));
        var chips = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Horizontal };
        var list = t[a];
        int count = Math.Min(list.Count + 1, BindingTable.MaxPerAction);
        for (int i = 0; i < count; i++)
        {
            int slot = i;
            bool capturing = _mode == Mode.Capture && _capHot == hot && _capAction == a && _capSlot == i;
            string text = capturing ? "press…" : i < list.Count ? InputNames.Binding(list[i], kb) : "+";
            chips.AddView(Chip(text, capturing ? UiUtil.Accent : UiUtil.Panel, () => StartCapture(a, slot, hot), $"{prefix}{a}_{i}"),
                new LinearLayout.LayoutParams(-2, -2) { RightMargin = _p4 });
        }
        var hs = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        hs.AddView(chips);
        row.AddView(hs, new LinearLayout.LayoutParams(0, -2, 1f));
        row.AddView(Chip("✕", UiUtil.Panel, () =>
        {
            StopMode();
            t.Clear(a);
            GamepadInput.SaveAll();
            Rebuild();
        }, $"{prefix}x{a}", list.Count > 0), new LinearLayout.LayoutParams(-2, -2));
        _content.AddView(row, new LinearLayout.LayoutParams(-1, -2) { TopMargin = _p4 });
        string? note = hot ? S.HotkeyConflict(a, Players) : S.ActionConflict(t, a, kb);
        if (note != null)
        {
            var c = Text("  ⚠ " + note, 11, UiUtil.Warn);
            _content.AddView(c);
        }
    }

    void StartCapture(int action, int slot, bool hot)
    {
        _mode = Mode.Capture;
        _capAction = action; _capSlot = slot; _capHot = hot;
        _capture = new BindCapture(combo: hot);
        Rebuild();
    }

    void StopMode()
    {
        _mode = Mode.None;
        _capture = null;
    }

    // ------------------------------------------------------------ input
    /// <summary>Every raw input transition (from HandleKey / HandleMotion below): assignment, capture, live view.</summary>
    void OnRaw(InputDev d, InputRef r, bool down)
    {
        if (_mode == Mode.Detect && down)
        {
            int p = _detectPlayer;
            StopMode();
            R.AssignToPlayer(d, p);
            Toast.MakeText(this, d.Name + " is now player " + (p + 1), ToastLength.Short)!.Show();
            Rebuild();
            return;
        }
        if (_mode == Mode.Capture && _capture != null)
        {
            // the controller profile takes controller inputs, the keyboard profile keys and mouse buttons; hotkeys anything
            if (!_capHot && (d.Kind == DevKind.Pad) == _kbProfile) return;
            var b = _capture.Feed(r, down);
            if (b == null) return;
            var t = _capHot ? S.Hot : _kbProfile ? S.Kb[_player] : S.Pad[_player];
            t.Set(_capAction, _capSlot, b, exclusive: !_capHot);
            StopMode();
            GamepadInput.SaveAll();
            Rebuild();
            return;
        }
        _handler.Post(Live);
    }

    void Live() { foreach (var a in _live) a(); }

    string DeviceSignature() => string.Join("|", R.Devices.Select(d => d.Key + d.Desc).OrderBy(x => x));

    void Tick()
    {
        var sig = DeviceSignature();
        if (sig != _devSig) { _devSig = sig; if (_tab == Tab.Players && _mode == Mode.None) { Rebuild(); return; } }
        Live();
    }

    BackCallback? _backCb;
    bool _backCbOn;

    /// <summary>Android 13+: the Back key's release reaches the back-invoked callbacks before the views, so while Back means
    /// "stop waiting for an input" (or its press just did that) ours takes it instead of the default, which closes the screen.</summary>
    void UpdateBackCallback()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33)) return;
        bool want = _mode != Mode.None || _swallowUp.Contains(Keycode.Back);
        if (want == _backCbOn) return;
        _backCb ??= new BackCallback(() =>
        {
            if (!_swallowUp.Remove(Keycode.Back) && _mode != Mode.None) { StopMode(); Rebuild(); }
            UpdateBackCallback();
        });
        if (want) OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0, _backCb);
        else OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(_backCb);
        _backCbOn = want;
    }

    static bool IsPadButton(Keycode k) => k >= Keycode.ButtonA && k <= Keycode.ButtonMode;

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e == null) return base.DispatchKeyEvent(e);
        if (e.Action == KeyEventActions.Up && _swallowUp.Remove(e.KeyCode)) { GamepadInput.HandleKey(e); UpdateBackCallback(); return true; }
        var (dev, _) = GamepadInput.Describe(e);
        if (_mode != Mode.None)
        {
            if (e.KeyCode == Keycode.Back)
            {
                if (e.Action == KeyEventActions.Down && e.RepeatCount == 0) { StopMode(); _swallowUp.Add(Keycode.Back); Rebuild(); }
                return true;
            }
            var before = _mode;
            GamepadInput.HandleKey(e); // -> OnRaw: assigns / captures
            if (before != Mode.None && _mode == Mode.None && e.Action == KeyEventActions.Down) _swallowUp.Add(e.KeyCode);
            return true; // nothing reaches the UI while waiting for an input
        }
        GamepadInput.HandleKey(e); // live view only; the key still works below
        if (dev.Kind == DevKind.Pad && IsPadButton(e.KeyCode))
        {
            if (e.KeyCode == Keycode.ButtonA)
            {
                var c = new KeyEvent(e.DownTime, e.EventTime, e.Action, Keycode.DpadCenter, e.RepeatCount, e.MetaState, e.DeviceId, e.ScanCode, e.Flags, e.Source);
                base.DispatchKeyEvent(c);
            }
            return true; // no system fallbacks (B = Back, Mode = Menu): pressing them here only lights the live view
        }
        return base.DispatchKeyEvent(e);
    }

    public override bool DispatchGenericMotionEvent(MotionEvent? e)
    {
        if (e != null)
        {
            bool joy = (e.Source & InputSourceType.Joystick) == InputSourceType.Joystick;
            bool mouseBtn = (e.Source & InputSourceType.Mouse) == InputSourceType.Mouse &&
                            (e.Action == MotionEventActions.ButtonPress || e.Action == MotionEventActions.ButtonRelease);
            if (joy || mouseBtn)
            {
                GamepadInput.HandleMotion(e);
                if (_mode != Mode.None) return true;
            }
        }
        return base.DispatchGenericMotionEvent(e);
    }

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        // while capturing, a mouse click is an input to bind, not a tap on the screen (fingers still reach Cancel)
        if (e != null && _mode != Mode.None && (e.Source & InputSourceType.Mouse) == InputSourceType.Mouse && e.GetToolType(0) == MotionEventToolType.Mouse)
            return true;
        return base.DispatchTouchEvent(e);
    }
}
