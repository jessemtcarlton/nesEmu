using Android.Content;
using Android.Hardware.Input;
using Android.OS;
using Android.Views;

namespace NesAndroid;

/// <summary>
/// Android side of the controller mapping: turns KeyEvent / MotionEvent into <see cref="InputRouter"/> calls (InputMap.cs holds
/// the bindings, players and hotkeys) and publishes the result to <see cref="InputState"/> for the emulation thread.
/// All of it runs on the UI thread. Settings live in the "nesemu_pad" SharedPreferences (old map{p}_{i} data migrates on load).
/// </summary>
public static class GamepadInput
{
    public const int MaxSlots = InputSettings.Players;
    const string PrefsName = "nesemu_pad";

    static InputRouter? _router;
    static InputState? _input;
    static PrefsStore? _store;
    static Listener? _listener;
    static int _players = 2;

    /// <summary>Raised (UI thread) when a hotkey fires (press-type hotkeys; hold-type ones show up in InputState).</summary>
    public static Action<HotkeyAction>? HotkeyPressed;
    /// <summary>Raised when a gamepad is actually used (to hide the touch overlay).</summary>
    public static Action? PadUsed;
    /// <summary>Raw transitions for the setup screen (capture, press-a-button, live view).</summary>
    public static Action<InputDev, InputRef, bool>? Raw;

    public static InputRouter Router => _router ?? throw new InvalidOperationException("GamepadInput.Init first");
    public static InputSettings Settings => Router.S;
    public static bool Ready => _router != null;

    /// <summary>2, or 4 when a Four Score / Famicom 4-player adapter is selected, or the running system's ports (up to 8 with a
    /// multitap): gamepads can claim the slots past P2 only then.</summary>
    public static int PlayerCount
    {
        get => _players;
        set { _players = value; if (_router != null) _router.PlayerCount = value; }
    }

    /// <summary>Setup screen open: inputs are tracked but no hotkeys / overlay hiding.</summary>
    public static bool Monitoring { get => _router?.Monitoring ?? false; set { if (_router != null) _router.Monitoring = value; } }

    public static void Init(Context ctx, InputState? input)
    {
        if (input != null) _input = input;
        if (_router != null) { Publish(); return; }
        _store = new PrefsStore(ctx.ApplicationContext!.GetSharedPreferences(PrefsName, FileCreationMode.Private)!);
        InputNames.KeyName = k => KeyEvent.KeyCodeToString((Keycode)k) ?? ("Key " + k);
        var settings = InputSettings.Load(_store);
        // never chosen: no on-screen controls on a TV or without a touch screen (TvMode)
        if (!_store.Contains("touch_mode")) settings.TouchMode = TvMode.DefaultTouchMode(Tv.Is(ctx), Tv.HasTouchscreen(ctx));
        _router = new InputRouter(settings) { PlayerCount = _players };
        _router.SlotsChanged = () => { if (_store != null) _router.S.SaveSlots(_store); };
        _router.HotkeyPressed = h => HotkeyPressed?.Invoke(h);
        _router.PadUsed = () => PadUsed?.Invoke();
        _router.Raw = (d, r, down) => Raw?.Invoke(d, r, down);
        foreach (int id in InputDevice.GetDeviceIds() ?? []) Added(id);
        _router.Recompute(); // controllers assigned to a player are active without a press
        _listener = new Listener();
        var im = (InputManager?)ctx.GetSystemService(Context.InputService);
        im?.RegisterInputDeviceListener(_listener, new Handler(Looper.MainLooper!));
    }

    sealed class Listener : Java.Lang.Object, InputManager.IInputDeviceListener
    {
        public void OnInputDeviceAdded(int deviceId) { Added(deviceId); Router.Recompute(); Publish(); Changed?.Invoke(); }
        public void OnInputDeviceChanged(int deviceId) { Added(deviceId); Router.Recompute(); Publish(); Changed?.Invoke(); }
        public void OnInputDeviceRemoved(int deviceId)
        {
            var r = Router;
            r.Disconnected("p" + deviceId); r.Disconnected("k" + deviceId); r.Disconnected("m" + deviceId);
            UpdateNames();
            Publish();
            Changed?.Invoke();
        }
    }

    /// <summary>A device was plugged in / removed (setup screen refresh).</summary>
    public static Action? Changed;

    static bool Has(InputSourceType s, InputSourceType f) => (s & f) == f;

    /// <summary>Registers a connected device so that assigned controllers are active at once and the setup screen lists it.</summary>
    static void Added(int id)
    {
        var d = InputDevice.GetDevice(id);
        if (d == null || d.IsVirtual) return;
        var s = d.Sources;
        string desc = d.Descriptor ?? ("id:" + id), name = d.Name ?? ("Device " + id);
        if (Has(s, InputSourceType.Gamepad) || Has(s, InputSourceType.Joystick))
        {
            Router.Device("p" + id, desc, name, DevKind.Pad).Family = NesCore.PadFamilies.Of(d.VendorId, d.ProductId, d.Name);
            UpdateNames();
        }
        else if (d.KeyboardType == InputKeyboardType.Alphabetic) Router.Device("k" + id, desc, name, DevKind.Keyboard);
        if (Has(s, InputSourceType.Mouse) && !Has(s, InputSourceType.Touchscreen)) Router.Device("m" + id, desc, name, DevKind.Mouse);
    }

    /// <summary>Binding names follow the connected controllers (PlayStation names when only PlayStation pads are there).</summary>
    static void UpdateNames()
    {
        NesCore.PadFamily? f = null;
        bool mixed = false;
        foreach (var d in Router.Devices)
        {
            if (d.Kind != DevKind.Pad) continue;
            if (f == null) f = d.Family; else if (f != d.Family) mixed = true;
        }
        InputNames.Family = mixed || f == null ? NesCore.PadFamily.Generic : f.Value;
    }

    static InputDev Dev(int id, DevKind kind)
    {
        string key = (kind == DevKind.Pad ? "p" : kind == DevKind.Keyboard ? "k" : "m") + id;
        var known = Router.Find(key);
        if (known != null) return known;
        var d = InputDevice.GetDevice(id);
        var dev = Router.Device(key, d?.Descriptor ?? ("id:" + id), d?.Name ?? (id < 0 ? "Virtual keyboard" : "Device " + id), kind);
        if (kind == DevKind.Pad && d != null) { dev.Family = NesCore.PadFamilies.Of(d.VendorId, d.ProductId, d.Name); UpdateNames(); }
        return dev;
    }

    public static void SaveAll() { if (_store != null) Router.S.SaveAll(_store); Router.Recompute(); Publish(); }
    public static void SaveSlots() { if (_store != null) Router.S.SaveSlots(_store); }

    /// <summary>Drop all held state (activity paused, menu opened, setup screen).</summary>
    public static void ReleaseAll()
    {
        _router?.ReleaseAll();
        Publish();
    }

    // ---------------------------------------------------------------- events
    static bool IsPad(KeyEvent e)
    {
        var s = e.Source;
        if (Has(s, InputSourceType.Gamepad) || Has(s, InputSourceType.Joystick)) return true;
        return e.KeyCode >= Keycode.ButtonA && e.KeyCode <= Keycode.ButtonMode;
    }

    /// <summary>The router device and input of a key event. A TV remote is a keyboard-class device marked
    /// <see cref="InputDev.Remote"/> (TvMode.IsRemote: no letter keys, or D-pad only).</summary>
    public static (InputDev dev, InputRef r) Describe(KeyEvent e)
    {
        bool pad = IsPad(e);
        var d = Dev(e.DeviceId, pad ? DevKind.Pad : DevKind.Keyboard);
        if (!pad)
        {
            var s = e.Source;
            d.Remote = TvMode.IsRemote(false, e.Device?.KeyboardType == InputKeyboardType.Alphabetic, Has(s, InputSourceType.Dpad), Has(s, InputSourceType.Keyboard));
        }
        return (d, InputRef.Key((int)e.KeyCode));
    }

    /// <summary>True if the key is a single-button "Open menu" hotkey (the menu panel closes on it). Does not assign players.</summary>
    public static bool IsMenuKey(KeyEvent e) => _router != null && _router.IsSingleHotkey(InputRef.Key((int)e.KeyCode), HotkeyAction.Menu);

    /// <summary>Returns true if the event was consumed (game button or hotkey).</summary>
    public static bool HandleKey(KeyEvent e)
    {
        if (_router == null || e.Action == KeyEventActions.Multiple) return false;
        if (e.Action != KeyEventActions.Down && e.Action != KeyEventActions.Up) return false;
        var (d, r) = Describe(e);
        bool used = _router.Input(d, r, e.Action == KeyEventActions.Down);
        Publish();
        return used;
    }

    /// <summary>Joystick axes (sticks, hat, triggers) and mouse buttons.</summary>
    public static bool HandleMotion(MotionEvent e)
    {
        if (_router == null) return false;
        if (Has(e.Source, InputSourceType.Joystick) && e.Action == MotionEventActions.Move)
        {
            var d = Dev(e.DeviceId, DevKind.Pad);
            foreach (int ax in AKey.Axes) _router.Axis(d, ax, e.GetAxisValue((Axis)ax));
            Publish();
            return true;
        }
        if (Has(e.Source, InputSourceType.Mouse) && (e.Action == MotionEventActions.ButtonPress || e.Action == MotionEventActions.ButtonRelease))
        {
            int b = (int)e.ActionButton;
            if (b == 0) return false;
            bool used = _router.Input(Dev(e.DeviceId, DevKind.Mouse), InputRef.Mouse(b), e.Action == MotionEventActions.ButtonPress);
            Publish();
            return used;
        }
        return false;
    }

    static void Publish()
    {
        if (_input == null || _router == null) return;
        var o = _router.Output;
        _input.Keys = o.P1;
        _input.Axes = 0;
        _input.Pad2 = o.P2;
        _input.Pad3 = o.P3;
        _input.Pad4 = o.P4;
        Volatile.Write(ref _input.MorePads[0], o.P5); Volatile.Write(ref _input.MorePads[1], o.P6);
        Volatile.Write(ref _input.MorePads[2], o.P7); Volatile.Write(ref _input.MorePads[3], o.P8);
        _input.Mahjong = o.Mahjong;
        _input.PadRewind = o.Rewind;
        _input.PadFastForward = o.FastForward;
        _input.PadMic = o.Mic;
        _input.TurboPad = o.Turbo;
        _input.Sticks1 = o.Sticks1;
        _input.Sticks2 = o.Sticks2;
    }

    /// <summary>Menu summary: "P1: Touch + Xbox Wireless Controller\nP2: any controller".</summary>
    public static string Summary()
    {
        if (_router == null) return "";
        int n = Math.Clamp(_players, 2, MaxSlots);
        var lines = new List<string>();
        for (int p = 0; p < n; p++) lines.Add($"P{p + 1}: {_router.Describe(p)}");
        return string.Join("\n", lines);
    }

    /// <summary>SharedPreferences as an <see cref="IInputStore"/> (edits batched until Commit).</summary>
    sealed class PrefsStore(ISharedPreferences p) : IInputStore
    {
        ISharedPreferencesEditor? _ed;
        public bool Contains(string key) => p.Contains(key);
        public string? GetString(string key) { try { return p.GetString(key, null); } catch (Java.Lang.ClassCastException) { return null; } }
        public int GetInt(string key, int def) { try { return p.GetInt(key, def); } catch (Java.Lang.ClassCastException) { return def; } }
        public void PutString(string key, string? value)
        {
            _ed ??= p.Edit()!;
            if (value == null) _ed.Remove(key); else _ed.PutString(key, value);
        }
        public void Commit() { _ed?.Apply(); _ed = null; }
    }
}
