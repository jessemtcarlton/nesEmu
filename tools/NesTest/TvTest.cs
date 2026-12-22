using NesAndroid;
using NesCore.Branding;

/// <summary>
/// "tvtest": the Android TV / Google TV decisions (src/NesAndroid/TvMode.cs) and the TV remote in the controller mapping
/// (InputMap.cs): TV detection and the on-screen controls default, which keys go to the views, the game or the Back handling,
/// a short / held Back (menu / quit), the remote as player 1 and with that turned off, the menu combo for controllers, and the
/// focus ring's contrast against every fill it is drawn on.
/// </summary>
static class TvTest
{
    static int _fail, _pass;
    static void Check(string what, bool ok, string detail = "")
    {
        if (ok) { _pass++; return; }
        _fail++; Console.WriteLine($"FAIL  {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }

    public static int Run()
    {
        Detection();
        Routes();
        Back();
        Remote();
        FocusRings();
        Console.WriteLine($"tvtest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    static void Detection()
    {
        Check("UI mode television is a TV", TvMode.IsTv(TvMode.UiModeTypeTelevision, false));
        Check("the leanback feature is a TV", TvMode.IsTv(1, true));
        Check("a phone (UI mode normal, no leanback) is not", !TvMode.IsTv(1, false));
        Check("TV: no on-screen controls by default", TvMode.DefaultTouchMode(true, false) == 2 && TvMode.DefaultTouchMode(true, true) == 2);
        Check("no touch screen: none either", TvMode.DefaultTouchMode(false, false) == 2);
        Check("phone: hidden while a controller is used", TvMode.DefaultTouchMode(false, true) == 0);
        // a saved choice wins: Load keeps it, GamepadInput applies the default only when "touch_mode" was never saved
        var st = new MemStore();
        st.PutString("touch_mode", "1");
        Check("a saved touch mode is kept", InputSettings.Load(st).TouchMode == 1 && st.Contains("touch_mode"));
        Check("overscan margins are Android TV's 5% of 960 x 540 dp", TvMode.OverscanXDp == 48 && TvMode.OverscanYDp == 27);
        Check("TV text is larger", TvMode.TextScale > 1f && TvMode.TextScale <= 1.3f);
    }

    static void Routes()
    {
        int[] nav = { AKey.DpadUp, AKey.DpadDown, AKey.DpadLeft, AKey.DpadRight, AKey.DpadCenter, AKey.Enter, AKey.NumpadEnter };
        foreach (int k in nav)
        {
            Check($"key {k}: no game -> views", TvMode.RouteKey(k, true, false, false) == TvMode.Route.Ui && TvMode.RouteKey(k, false, false, false) == TvMode.Route.Ui);
            Check($"key {k}: NSF player -> views", TvMode.RouteKey(k, true, true, true) == TvMode.Route.Ui);
            Check($"key {k}: game running -> game", TvMode.RouteKey(k, true, true, false) == TvMode.Route.Game);
        }
        Check("controller A presses the focused button without a game", TvMode.RouteKey(AKey.ButtonA, true, false, false) == TvMode.Route.Ui);
        Check("controller A plays with a game", TvMode.RouteKey(AKey.ButtonA, true, true, false) == TvMode.Route.Game);
        Check("TV + game: Back -> menu / quit handling", TvMode.RouteKey(AKey.Back, true, true, false) == TvMode.Route.Back
            && TvMode.RouteKey(AKey.Back, true, true, true) == TvMode.Route.Back);
        Check("TV without a game: Back leaves as usual", TvMode.RouteKey(AKey.Back, true, false, false) == TvMode.Route.Game);
        Check("phone: Back unchanged", TvMode.RouteKey(AKey.Back, false, true, false) == TvMode.Route.Game);
        Check("other keys go to the game side (hotkeys)", TvMode.RouteKey(AKey.Mode, true, false, false) == TvMode.Route.Game
            && TvMode.RouteKey(AKey.R1, true, true, true) == TvMode.Route.Game);
    }

    static void Back()
    {
        var b = new BackPress();
        Check("short press: nothing on down", b.Down(1000, 0) == BackPress.Result.None);
        Check("short press: menu on up", b.Up(1150, false) == BackPress.Result.Menu);
        Check("up without a down: nothing", b.Up(1200, false) == BackPress.Result.None);
        b.Down(2000, 0);
        Check("repeats before the hold time: nothing", b.Down(2400, 1) == BackPress.Result.None && b.Down(2650, 5) == BackPress.Result.None);
        Check("held: quit once", b.Down(2000 + BackPress.LongMs, 6) == BackPress.Result.Quit && b.Down(3000, 7) == BackPress.Result.None);
        Check("held: the up after it does nothing", b.Up(3100, false) == BackPress.Result.None);
        b.Down(4000, 0);
        Check("held without repeats (slow device): quit on up", b.Up(4000 + BackPress.LongMs + 50, false) == BackPress.Result.Quit);
        b.Down(5000, 0);
        Check("canceled press (the system took it): nothing", b.Up(5100, true) == BackPress.Result.None);
        b.Down(6000, 0);
        b.Reset();
        Check("reset forgets the press", b.Up(6100, false) == BackPress.Result.None);
        Check("a repeat without a first down starts a press", b.Down(7000, 3) == BackPress.Result.None && b.Up(7100, false) == BackPress.Result.Menu);
        // Pressed: the back-invoked callback (Android 13+) takes the release and asks whether the press was seen
        Check("no press: not pressed", !b.Pressed);
        b.Down(8000, 0);
        Check("after the down: pressed", b.Pressed);
        b.Up(8100, false);
        Check("after the up: not pressed", !b.Pressed);
        b.Down(9000, 0);
        b.Down(9000 + BackPress.LongMs, 4);
        Check("still pressed after asking to quit (its release is still to come)", b.Pressed);
        b.Reset();
        Check("reset: not pressed", !b.Pressed);
    }

    static void Remote()
    {
        Check("remote: no letter keys", TvMode.IsRemote(false, false, true, true));
        Check("remote: D-pad only source (adb input dpad)", TvMode.IsRemote(false, true, true, false));
        Check("keyboard with arrows is not a remote", !TvMode.IsRemote(false, true, true, true));
        Check("a controller is not a remote", !TvMode.IsRemote(true, false, true, false));

        var s = new InputSettings();
        var r = new InputRouter(s);
        var remote = r.Device("k7", "remote", "Remote", DevKind.Keyboard);
        remote.Remote = true;
        int Press(InputRef k) { r.Input(remote, k, true); int p1 = r.Output.P1; r.Input(remote, k, false); return p1; }
        Check("remote as player 1 by default", s.RemoteAsPad);
        Check("remote D-pad steers player 1", Press(InputRef.Key(AKey.DpadUp)) == NesCore.Controller.Up && Press(InputRef.Key(AKey.DpadLeft)) == NesCore.Controller.Left);
        Check("remote OK is A", Press(InputRef.Key(AKey.DpadCenter)) == NesCore.Controller.A && Press(InputRef.Key(AKey.Enter)) == NesCore.Controller.A);
        Check("remote Play / Pause is Start", Press(InputRef.Key(AKey.MediaPlayPause)) == NesCore.Controller.Start);
        Check("remote Back and Menu are not game buttons", !r.Input(remote, InputRef.Key(AKey.Back), true) & !r.Input(remote, InputRef.Key(AKey.Menu), true));
        r.Input(remote, InputRef.Key(AKey.Back), false); r.Input(remote, InputRef.Key(AKey.Menu), false);
        Check("remote OK is not the keyboard's Start", Press(InputRef.Key(AKey.Enter)) != NesCore.Controller.Start);
        r.System = NesCore.Systems.ConsoleSystem.SuperNes;
        Check("Super NES: remote OK is A", Press(InputRef.Key(AKey.DpadCenter)) == InputSettings.ActionBit((int)GameAction.SnesA, NesCore.Systems.ConsoleSystem.SuperNes));
        r.System = NesCore.Systems.ConsoleSystem.Nes;
        s.RemoteAsPad = false;
        Check("menus only: the remote's D-pad plays nothing and is not taken", Press(InputRef.Key(AKey.DpadUp)) == 0 && !r.Input(remote, InputRef.Key(AKey.DpadDown), true));
        r.Input(remote, InputRef.Key(AKey.DpadDown), false);
        var kb = r.Device("k8", "keyboard", "Keyboard", DevKind.Keyboard);
        r.Input(kb, InputRef.Key(AKey.DpadUp), true);
        Check("a keyboard still plays with the remote off", r.Output.P1 == NesCore.Controller.Up);
        r.Input(kb, InputRef.Key(AKey.DpadUp), false);

        // the setting is saved
        var st = new MemStore();
        s.SaveAll(st);
        Check("remote setting saved and loaded", !InputSettings.Load(st).RemoteAsPad);
        Check("remote setting defaults to on for older settings", InputSettings.Load(new MemStore()).RemoteAsPad);

        // controllers: both sticks pressed open the menu (TVs often keep the Mode / home button for themselves)
        var s2 = new InputSettings();
        var r2 = new InputRouter(s2);
        var pad = r2.Device("p1", "pad", "Pad", DevKind.Pad);
        int menus = 0;
        r2.HotkeyPressed = h => { if (h == HotkeyAction.Menu) menus++; };
        r2.Input(pad, InputRef.Key(AKey.ThumbL), true);
        r2.Input(pad, InputRef.Key(AKey.ThumbR), true);
        r2.Input(pad, InputRef.Key(AKey.ThumbR), false);
        r2.Input(pad, InputRef.Key(AKey.ThumbL), false);
        Check("L3 + R3 opens the menu", menus == 1);
        r2.Input(pad, InputRef.Key(AKey.Mode), true);
        r2.Input(pad, InputRef.Key(AKey.Mode), false);
        Check("Mode still opens the menu", menus == 2);
        r2.Input(pad, InputRef.Key(AKey.Select), true);
        r2.Input(pad, InputRef.Key(AKey.Start), true);
        Check("Select + Start stay game buttons (Game Boy soft reset)", menus == 2 && (r2.Output.P1 & (NesCore.Controller.Select | NesCore.Controller.Start)) == (NesCore.Controller.Select | NesCore.Controller.Start));
    }

    static void FocusRings()
    {
        // the ring drawn on each fill the app's controls use; the pixels it changes must differ by 3:1 or more (WCAG 2.2
        // focus appearance), and the outer ring must stand out from the surfaces around the control
        (string what, uint fill, bool gradient)[] fills =
        {
            ("a button", Theme.Raised, false), ("a transparent row", Theme.Night, false), ("the background", Theme.Void, false),
            ("a selected (cyan) chip", Theme.Cyan, false), ("the beam-gradient button", Theme.Magenta, true),
        };
        foreach (var (what, fill, gradient) in fills)
        {
            var (outer, inner) = TvMode.FocusRing(fill, gradient);
            double vsFill = Theme.Contrast(inner != 0 ? inner : outer, fill);
            Check($"focus ring on {what}: {vsFill:0.0}:1 against the fill", vsFill >= 3.0);
            if (gradient)
                foreach (var (_, c) in Theme.Beam.Take(3)) // the button's gradient runs magenta, orange, amber
                    Check($"focus ring on the beam gradient at {c:X8}", Theme.Contrast(inner, c) >= 3.0, $"{Theme.Contrast(inner, c):0.0}:1");
        }
        foreach (uint around in new[] { Theme.Void, Theme.Night, Theme.Raised })
            Check($"focus ring against the surface {around:X8}", Theme.Contrast(Theme.Cyan, around) >= 3.0);
    }

    sealed class MemStore : IInputStore
    {
        readonly Dictionary<string, string> _d = new();
        public bool Contains(string key) => _d.ContainsKey(key);
        public string? GetString(string key) => _d.TryGetValue(key, out var v) ? v : null;
        public int GetInt(string key, int def) => def;
        public void PutString(string key, string? value) { if (value == null) _d.Remove(key); else _d[key] = value; }
        public void Commit() { }
    }
}
