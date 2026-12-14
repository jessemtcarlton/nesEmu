using Android.Content;
using Android.Hardware.Input;
using Android.OS;
using Android.Views;

namespace NesAndroid;

// New actions must be appended at the END (saved mappings store the action index).
public enum PadAction { Up, Down, Left, Right, A, B, Select, Start, Rewind, Menu, FastForward, TurboA, TurboB }

/// <summary>Per-player gamepad key bindings. A custom binding (keycode, 0 = none) wins; unbound keys fall back to built-in defaults.</summary>
public sealed class PadMapping
{
    public const int Count = 13;
    public readonly int[] Keys = new int[Count];

    public static readonly string[] Names = { "Up", "Down", "Left", "Right", "A", "B", "Select", "Start", "Rewind (hold)", "Open menu", "Fast forward (hold)", "Turbo A (hold)", "Turbo B (hold)" };
    public static readonly string[] DefaultText =
    {
        "D-pad up / stick", "D-pad down / stick", "D-pad left / stick", "D-pad right / stick",
        "Button B, Button Y", "Button A, Button X", "Select", "Start", "L1", "Mode", "R1", "(unbound)", "(unbound)",
    };

    static int Default(Keycode k) => k switch
    {
        Keycode.DpadUp => (int)PadAction.Up,
        Keycode.DpadDown => (int)PadAction.Down,
        Keycode.DpadLeft => (int)PadAction.Left,
        Keycode.DpadRight => (int)PadAction.Right,
        Keycode.ButtonB or Keycode.ButtonY => (int)PadAction.A,
        Keycode.ButtonA or Keycode.ButtonX => (int)PadAction.B,
        Keycode.ButtonSelect => (int)PadAction.Select,
        Keycode.ButtonStart => (int)PadAction.Start,
        Keycode.ButtonL1 => (int)PadAction.Rewind,
        Keycode.ButtonMode => (int)PadAction.Menu,
        Keycode.ButtonR1 => (int)PadAction.FastForward,
        _ => -1,
    };

    /// <summary>Action index for a key code or -1.</summary>
    public int Resolve(int keycode)
    {
        if (keycode == 0) return -1;
        for (int i = 0; i < Count; i++) if (Keys[i] == keycode) return i;
        return Default((Keycode)keycode);
    }

    public void Reset() => Array.Clear(Keys);

    /// <summary>Bind a key to an action; the key is removed from any other action.</summary>
    public void Bind(int action, int keycode)
    {
        for (int i = 0; i < Count; i++) if (Keys[i] == keycode) Keys[i] = 0;
        Keys[action] = keycode;
    }

    /// <summary>NES button bits (NesCore.Controller) plus GamepadInput.RewindBit for the action.</summary>
    public static int ActionBit(int a) => a switch
    {
        (int)PadAction.Up => NesCore.Controller.Up,
        (int)PadAction.Down => NesCore.Controller.Down,
        (int)PadAction.Left => NesCore.Controller.Left,
        (int)PadAction.Right => NesCore.Controller.Right,
        (int)PadAction.A => NesCore.Controller.A,
        (int)PadAction.B => NesCore.Controller.B,
        (int)PadAction.Select => NesCore.Controller.Select,
        (int)PadAction.Start => NesCore.Controller.Start,
        (int)PadAction.Rewind => GamepadInput.RewindBit,
        (int)PadAction.FastForward => GamepadInput.FastForwardBit,
        (int)PadAction.TurboA => GamepadInput.TurboABit,
        (int)PadAction.TurboB => GamepadInput.TurboBBit,
        _ => 0,
    };
}

/// <summary>
/// Per-device input tracking and player assignment. All mutation happens on the UI thread; results are published
/// to <see cref="InputState"/> (volatile ints) for the emulation thread.
/// Keyboards always drive player 1 with fixed keys. Gamepads/joysticks get a slot on their first real input:
/// first one is P1, the next distinct one P2. Slots are remembered by device descriptor.
/// </summary>
public static class GamepadInput
{
    public const int RewindBit = 0x100;
    public const int FastForwardBit = 0x200;
    public const int TurboABit = 0x400, TurboBBit = 0x800;
    const int None = int.MinValue;
    const string PrefsName = "nesemu_pad";

    public const int MaxSlots = 4;
    public static readonly PadMapping[] Maps = { new(), new(), new(), new() };
    static readonly int[] SlotDev = { None, None, None, None };
    static readonly string?[] SlotDesc = new string?[MaxSlots];
    /// <summary>2, or 4 when a Four Score / Famicom 4-player adapter is selected: gamepads can claim slots P3/P4 only then.</summary>
    public static int PlayerCount { get; set; } = 2;

    sealed class Dev { public bool Pad; public readonly HashSet<int> Held = new(); public int Axes; }
    static readonly Dictionary<int, Dev> Devs = new();

    static InputState? _input;
    static ISharedPreferences? _prefs;
    static Listener? _listener;

    /// <summary>Raised (UI thread) when a mapped "open menu" pad button goes down.</summary>
    public static Action? MenuRequested;
    /// <summary>Raised when a gamepad is actually used (to hide the touch overlay).</summary>
    public static Action? PadUsed;

    public static void Init(Context ctx, InputState input)
    {
        _input = input;
        if (_prefs != null) return;
        _prefs = ctx.ApplicationContext!.GetSharedPreferences(PrefsName, FileCreationMode.Private);
        for (int p = 0; p < MaxSlots; p++)
        {
            SlotDesc[p] = _prefs!.GetString("slot" + p, null);
            for (int i = 0; i < PadMapping.Count; i++) Maps[p].Keys[i] = _prefs.GetInt($"map{p}_{i}", 0);
        }
        _listener = new Listener();
        var im = (InputManager?)ctx.GetSystemService(Context.InputService);
        im?.RegisterInputDeviceListener(_listener, new Handler(Looper.MainLooper!));
    }

    sealed class Listener : Java.Lang.Object, InputManager.IInputDeviceListener
    {
        public void OnInputDeviceAdded(int deviceId) { }
        public void OnInputDeviceChanged(int deviceId) { }
        public void OnInputDeviceRemoved(int deviceId) => Removed(deviceId);
    }

    public static void SaveMap(int p)
    {
        var e = _prefs?.Edit();
        if (e == null) return;
        for (int i = 0; i < PadMapping.Count; i++) e.PutInt($"map{p}_{i}", Maps[p].Keys[i]);
        e.Apply();
        Recompute();
    }

    static void SaveSlots()
    {
        var e = _prefs?.Edit();
        if (e == null) return;
        for (int p = 0; p < MaxSlots; p++) { if (SlotDesc[p] == null) e.Remove("slot" + p); else e.PutString("slot" + p, SlotDesc[p]); }
        e.Apply();
    }

    // ---------------------------------------------------------------- queries for the setup screen
    public static string SlotName(int p)
    {
        int id = SlotDev[p];
        if (id != None)
        {
            var d = InputDevice.GetDevice(id);
            if (d != null) return d.Name ?? ("Device " + id);
            return "Device " + id;
        }
        return SlotDesc[p] != null ? "(not connected)" : "(none yet - press a button)";
    }

    public static void Swap()
    {
        (SlotDev[0], SlotDev[1]) = (SlotDev[1], SlotDev[0]);
        (SlotDesc[0], SlotDesc[1]) = (SlotDesc[1], SlotDesc[0]);
        SaveSlots();
        Recompute();
    }

    /// <summary>Drop all held state (activity paused, menu opened, remap screen).</summary>
    public static void ReleaseAll()
    {
        foreach (var d in Devs.Values) { d.Held.Clear(); d.Axes = 0; }
        Recompute();
    }

    // ---------------------------------------------------------------- assignment
    static string Descriptor(int id) => InputDevice.GetDevice(id)?.Descriptor ?? ("id:" + id);
    static bool SlotFree(int s) => SlotDev[s] == None || InputDevice.GetDevice(SlotDev[s]) == null;

    static int SlotOf(int id, bool assign)
    {
        for (int i = 0; i < MaxSlots; i++) if (SlotDev[i] == id) return i;
        if (!assign) return -1;
        string desc = Descriptor(id);
        int s = -1, n = Math.Clamp(PlayerCount, 2, MaxSlots);
        for (int i = 0; i < n && s < 0; i++) if (SlotDesc[i] == desc && SlotFree(i)) s = i;
        for (int i = 0; i < n && s < 0; i++) if (SlotFree(i)) s = i;
        if (s < 0) return -1;
        for (int o = 0; o < MaxSlots; o++)
        {
            if (o == s) continue;
            if (SlotDesc[o] == desc) SlotDesc[o] = null;
            if (SlotDev[o] == id) SlotDev[o] = None;
        }
        SlotDev[s] = id; SlotDesc[s] = desc;
        SaveSlots();
        return s;
    }

    static void Removed(int id)
    {
        Devs.Remove(id);
        for (int s = 0; s < MaxSlots; s++)
            if (SlotDev[s] == id)
            {
                SlotDev[s] = None;
                // P1 vanished and another pad is connected: the first of them becomes P1 (the old P1 is remembered in its slot).
                if (s == 0)
                    for (int j = 1; j < MaxSlots; j++)
                        if (SlotDev[j] != None)
                        {
                            (SlotDev[0], SlotDev[j]) = (SlotDev[j], None);
                            (SlotDesc[0], SlotDesc[j]) = (SlotDesc[j], SlotDesc[0]);
                            SaveSlots();
                            break;
                        }
            }
        Recompute();
    }

    static Dev GetDev(int id, bool pad)
    {
        if (!Devs.TryGetValue(id, out var d)) Devs[id] = d = new Dev { Pad = pad };
        d.Pad = pad;
        return d;
    }

    // ---------------------------------------------------------------- events
    static bool IsPad(KeyEvent e)
    {
        var s = e.Source;
        if ((s & InputSourceType.Gamepad) == InputSourceType.Gamepad || (s & InputSourceType.Joystick) == InputSourceType.Joystick) return true;
        return e.KeyCode >= Keycode.ButtonA && e.KeyCode <= Keycode.ButtonMode;
    }

    public static int KeyboardBit(Keycode k) => k switch
    {
        Keycode.DpadUp or Keycode.W => NesCore.Controller.Up,
        Keycode.DpadDown or Keycode.S => NesCore.Controller.Down,
        Keycode.DpadLeft or Keycode.A => NesCore.Controller.Left,
        Keycode.DpadRight or Keycode.D => NesCore.Controller.Right,
        Keycode.X => NesCore.Controller.A,
        Keycode.Z => NesCore.Controller.B,
        Keycode.Enter or Keycode.NumpadEnter => NesCore.Controller.Start,
        Keycode.ShiftRight or Keycode.ShiftLeft or Keycode.Space => NesCore.Controller.Select,
        _ => 0,
    };

    /// <summary>True if the key is bound to "Open menu" for this pad (its player slot's mapping, else the defaults). Does not assign slots.</summary>
    public static bool IsMenuKey(KeyEvent e)
    {
        if (!IsPad(e)) return false;
        int slot = SlotOf(e.DeviceId, false);
        return Maps[slot < 0 ? 0 : slot].Resolve((int)e.KeyCode) == (int)PadAction.Menu;
    }

    /// <summary>Returns true if the event was consumed as game input.</summary>
    public static bool HandleKey(KeyEvent e)
    {
        if (e.Action == KeyEventActions.Multiple) return false;
        bool down = e.Action == KeyEventActions.Down;
        int key = (int)e.KeyCode, id = e.DeviceId;
        if (IsPad(e))
        {
            int slot = SlotOf(id, down);
            if (slot < 0) return false;
            int a = Maps[slot].Resolve(key);
            if (a < 0) return false;
            var dev = GetDev(id, true);
            if (down)
            {
                dev.Held.Add(key);
                PadUsed?.Invoke();
                if (a == (int)PadAction.Menu && e.RepeatCount == 0) MenuRequested?.Invoke();
            }
            else dev.Held.Remove(key);
            Recompute();
            return true;
        }
        if (KeyboardBit(e.KeyCode) == 0) return false;
        var kd = GetDev(id, false);
        if (down) kd.Held.Add(key); else kd.Held.Remove(key);
        Recompute();
        return true;
    }

    public static bool HandleMotion(MotionEvent e)
    {
        if ((e.Source & InputSourceType.Joystick) != InputSourceType.Joystick || e.Action != MotionEventActions.Move) return false;
        float x = e.GetAxisValue(Axis.X), y = e.GetAxisValue(Axis.Y);
        float hx = e.GetAxisValue(Axis.HatX), hy = e.GetAxisValue(Axis.HatY);
        int m = 0;
        if (x < -0.5f || hx < -0.5f) m |= NesCore.Controller.Left;
        if (x > 0.5f || hx > 0.5f) m |= NesCore.Controller.Right;
        if (y < -0.5f || hy < -0.5f) m |= NesCore.Controller.Up;
        if (y > 0.5f || hy > 0.5f) m |= NesCore.Controller.Down;
        int id = e.DeviceId;
        // only real deflection may claim a slot
        int slot = SlotOf(id, m != 0);
        if (slot < 0 && m != 0) return true; // third pad: ignored
        var dev = GetDev(id, true);
        dev.Axes = slot < 0 ? 0 : m;
        if (m != 0) PadUsed?.Invoke();
        Recompute();
        return true;
    }

    static void Recompute()
    {
        if (_input == null) return;
        var m = new int[MaxSlots];
        foreach (var (id, d) in Devs)
        {
            int slot = d.Pad ? SlotOf(id, false) : 0;
            if (slot < 0) continue;
            int bits = d.Axes;
            foreach (int k in d.Held)
                bits |= d.Pad ? PadMapping.ActionBit(Maps[slot].Resolve(k)) : KeyboardBit((Keycode)k);
            m[slot] |= bits;
        }
        _input.Keys = m[0] & 0xFF;
        _input.Axes = 0;
        _input.Pad2 = m[1] & 0xFF;
        _input.Pad3 = m[2] & 0xFF;
        _input.Pad4 = m[3] & 0xFF;
        int all = m[0] | m[1] | m[2] | m[3];
        _input.PadRewind = (all & RewindBit) != 0;
        _input.PadFastForward = (all & FastForwardBit) != 0;
        int turbo = 0;
        for (int i = 0; i < MaxSlots; i++) turbo |= ((m[i] >> 10) & 3) << (i * 2);
        _input.TurboPad = turbo;
    }
}
