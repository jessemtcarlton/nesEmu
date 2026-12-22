using NesCore.Systems;

namespace NesCore;

/// <summary>
/// The host's side of an emulated keyboard, shared by both apps: which host keys are down (<see cref="SetHost"/>: a PC keyboard in
/// capture mode, a phone's Bluetooth / USB keyboard), which emulated keys are touched directly (<see cref="Touch"/>: the on-screen
/// keyboard, a click on the drawing; modifiers there are sticky), and text being typed (<see cref="Typer"/>: paste, symbolic
/// mapping). Once per frame the emulation thread turns it into the frame's key bits (<see cref="Fill"/>).
/// <para>Thread-safe: UI and input threads call the setters, the emulation thread calls <see cref="Fill"/>.</para>
/// </summary>
public sealed class KeyboardInput
{
    const int MaxBits = InputFrame.TailBytes * 8 + InputFrame.PadBytes * 8;

    readonly object _lock = new();
    readonly bool[] _host = new bool[HidKeys.Count];
    readonly bool[] _touch = new bool[MaxBits];
    readonly bool[] _latched = new bool[MaxBits];
    readonly int[] _hold = new int[MaxBits]; // frames a touched key stays down after a quick tap
    bool _releaseModifiers; // an ordinary key was let go: the sticky modifiers go once it has been seen

    /// <summary>Frames a touched key stays down at least, so a tap shorter than the firmware's keyboard scan (or than a frame
    /// on a slow device) still reaches the machine.</summary>
    public const int MinTouchFrames = 3;
    InputKeyboard? _keyboard;
    int[]?[] _map = new int[]?[HidKeys.Count];
    volatile bool _capture, _symbolic;

    /// <summary>Text typed into the machine.</summary>
    public KeyboardTyper Typer { get; } = new();

    /// <summary>The keyboard being driven (the running core's), or null.</summary>
    public InputKeyboard? Keyboard { get { lock (_lock) return _keyboard; } }

    /// <summary>Host keys go to the emulated keyboard (instead of hotkeys and pad bindings). Turning it off releases them.</summary>
    public bool Capture
    {
        get => _capture;
        set { _capture = value; if (!value) ReleaseHost(); }
    }

    /// <summary>Symbolic mapping: characters typed on the host are typed on the machine (<see cref="Typer"/>), whatever keys make
    /// them there; only keys that type no character (arrows, function keys, Return, Backspace...) are mapped by position. The
    /// host feeds the characters (<see cref="TypeChar"/>) and <see cref="SetHost"/> ignores character keys and modifiers.</summary>
    public bool Symbolic
    {
        get => _symbolic;
        set { _symbolic = value; ReleaseHost(); }
    }

    /// <summary>Drives <paramref name="keyboard"/> (null: none) with <paramref name="bindings"/>; releases everything.</summary>
    public void Use(InputKeyboard? keyboard, KeyboardBindings? bindings)
    {
        var map = keyboard != null ? (bindings ?? KeyboardBindings.Defaults).Resolve(keyboard) : new int[]?[HidKeys.Count];
        lock (_lock)
        {
            _keyboard = keyboard; _map = map;
            Array.Clear(_host); Array.Clear(_touch); Array.Clear(_latched); Array.Clear(_hold); _releaseModifiers = false;
        }
        Typer.Cancel();
    }

    /// <summary>The host key is a character key (letters, digits, punctuation, space): typed by character in symbolic mode.</summary>
    public static bool IsCharacterKey(int hid) => hid is >= HidKeys.A and <= HidKeys.D0 or HidKeys.Space or (>= HidKeys.Minus and <= HidKeys.Slash)
        or HidKeys.NonUsBackslash or HidKeys.International1 or HidKeys.International3;

    /// <summary>A host key went down or up. Returns true when the emulated keyboard uses it (the host should then not treat it
    /// as a hotkey).</summary>
    public bool SetHost(int hid, bool down)
    {
        if ((uint)hid >= HidKeys.Count) return false;
        if (_symbolic && (IsCharacterKey(hid) || HidKeys.IsModifier(hid))) return false;
        lock (_lock)
        {
            var bits = _map[hid];
            if (bits == null || _keyboard is not { } kb) return false;
            bool was = _host[hid];
            _host[hid] = down;
            if (down && !was)
                foreach (int b in bits)
                    if (kb.ByBit(b) is { Locking: true }) _latched[b] = !_latched[b]; // a locking key toggles
            return true;
        }
    }

    /// <summary>All host keys up (capture turned off, the window lost focus).</summary>
    public void ReleaseHost() { lock (_lock) Array.Clear(_host); }

    /// <summary>The host key is bound to an emulated key now.</summary>
    public bool Bound(int hid) { lock (_lock) return (uint)hid < HidKeys.Count && _map[hid] != null; }

    /// <summary>
    /// An emulated key touched on screen or clicked (by <see cref="KeyboardKey.Bit"/>). Modifiers (a <see cref="KeyRole"/>) and
    /// locking keys are sticky: a touch latches them, the next ordinary key's release lets the modifiers go (once the machine has
    /// seen that key: a touched key is down for at least <see cref="MinTouchFrames"/> frames) (a locking key stays
    /// until touched again); a second touch of a latched modifier releases it.
    /// </summary>
    public void Touch(int bit, bool down)
    {
        lock (_lock)
        {
            if (_keyboard?.ByBit(bit) is not { } k) return;
            if (k.Role != KeyRole.None || k.Locking)
            {
                if (down) _latched[bit] = !_latched[bit];
                return;
            }
            _touch[bit] = down;
            if (down) _hold[bit] = MinTouchFrames;
            else _releaseModifiers = true;
        }
    }

    /// <summary>Releases touched and latched keys (the on-screen keyboard closed).</summary>
    public void ReleaseTouch() { lock (_lock) { Array.Clear(_touch); Array.Clear(_latched); Array.Clear(_hold); _releaseModifiers = false; } }

    /// <summary>The key is held on screen or latched (for drawing the on-screen keyboard).</summary>
    public bool TouchDown(int bit) { lock (_lock) return (uint)bit < MaxBits && (_touch[bit] || _latched[bit] || _hold[bit] > 0); }

    /// <summary>A character typed on the host in symbolic mode (or pasted one by one).</summary>
    public void TypeChar(char c) => Typer.Type(c.ToString());

    /// <summary>Emulation thread, once per frame: sets the keyboard's bits of <paramref name="frame"/> from the host keys, the
    /// touched and latched keys and the text being typed.</summary>
    public void Fill(ref InputFrame frame)
    {
        InputKeyboard? kb;
        lock (_lock)
        {
            kb = _keyboard;
            if (kb == null) return;
            kb.Clear(ref frame);
            for (int h = 0; h < _host.Length; h++)
            {
                if (!_host[h] || _map[h] is not { } bits) continue;
                foreach (int b in bits)
                    if (kb.ByBit(b) is { Locking: false }) kb.Set(ref frame, b, true);
            }
            // the sticky modifiers are let go once no ordinary key they modified is still down (a tapped key keeps them for its
            // minimum frames)
            bool ordinaryDown = false;
            foreach (var k in kb.Keys)
                if (k.Role == KeyRole.None && !k.Locking && (_touch[k.Bit] || _hold[k.Bit] > 0)) ordinaryDown = true;
            if (_releaseModifiers && !ordinaryDown)
            {
                _releaseModifiers = false;
                foreach (var m in kb.Keys)
                    if (m.Role != KeyRole.None && !m.Locking) _latched[m.Bit] = false;
            }
            foreach (var k in kb.Keys)
            {
                if (_touch[k.Bit] || _hold[k.Bit] > 0 || _latched[k.Bit]) kb.Set(ref frame, k.Bit, true);
                if (_hold[k.Bit] > 0) _hold[k.Bit]--;
            }
        }
        Typer.Step(kb, ref frame);
    }
}
