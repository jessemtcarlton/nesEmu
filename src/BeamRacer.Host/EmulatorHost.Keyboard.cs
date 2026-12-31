using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace NesEmu;

// Emulated keyboards (VIC-20, C64, ...) and media changes: the PC keyboard is read by position every frame (IPositionalKeys; Windows: HidKeyboard) and
// handed to the shared KeyboardInput; with capture off only keys that are bound to nothing reach the machine, with capture on
// every key does (and none drives a pad or a held hotkey). Text typed in symbolic mode, pasted or typed by the on-screen keyboard
// goes through KeyboardInput's typer. The frame's tail (key bits, the media command) is made once per frame and added to the
// input of the running core before movies, netplay and Lua see it.
public sealed partial class EmulatorHost
{
    /// <summary>The emulated keyboard's host side (keys, typing, on-screen touches).</summary>
    public readonly KeyboardInput Keyboard = new();
    /// <summary>Media changes asked for by the menu and hotkeys, going into the input (one per frame).</summary>
    public readonly MediaQueue MediaRequests = new();
    /// <summary>The user's keyboard bindings for a system id (set by the window from the settings), or null for the defaults.</summary>
    public volatile Func<string, KeyboardBindings?>? KeyboardBindingsFor;

    long _loopTick, _tailTick = -1;
    InputTail _tail;
    readonly bool[] _hostDown = new bool[HidKeys.Count];

    /// <summary>The running core has a keyboard.</summary>
    public bool HasKeyboard => _core.Input.Keyboard != null;

    /// <summary>Keyboard capture (all PC keys go to the machine). Off: keys bound to pads or hotkeys keep their job.</summary>
    public bool KeyboardCapture
    {
        get => Keyboard.Capture;
        set { Keyboard.Capture = value; _input.KeyboardCaptured = value && HasKeyboard; Array.Clear(_hostDown); }
    }

    /// <summary>Points the keyboard at the running core's (EmuLock; after the core changed).</summary>
    void AttachKeyboard()
    {
        var kb = _core.Input.Keyboard;
        Keyboard.Use(kb, kb == null ? null : KeyboardBindingsFor?.Invoke(SystemIdOf(_core.System)));
        _input.KeyboardCaptured = kb != null && Keyboard.Capture;
        Array.Clear(_hostDown);
        MediaRequests.Clear();
    }

    /// <summary>Re-reads the bindings (the setup window changed them).</summary>
    public void ReloadKeyboardBindings() { lock (EmuLock) AttachKeyboard(); }

    /// <summary>The id settings use for a system ("c64", "vic20", a plugin's id).</summary>
    public static string SystemIdOf(ConsoleSystem s) => NesCore.Scripting.LuaHost.SystemId(s);

    /// <summary>Types text on the emulated keyboard (paste). Returns the characters queued.</summary>
    public int TypeText(string text) => HasKeyboard ? Keyboard.Typer.Type(text) : 0;

    /// <summary>Emulation thread, once per loop: reads the PC keys by position into the keyboard.</summary>
    void PollKeyboard()
    {
        _loopTick++;
        if (!HasKeyboard) return;
        bool active = Input.AppActive();
        bool capture = Keyboard.Capture;
        var res = _input.Resolver;
        var pk = _platform.PositionalKeys;
        foreach (int id in pk.Ids)
        {
            bool down = active && pk.Down(id);
            if (down && !capture && res.KeyBound(pk.VirtualKey(id))) down = false; // a pad button or hotkey: not the machine's
            if (down == _hostDown[id]) continue;
            _hostDown[id] = down;
            Keyboard.SetHost(id, down);
        }
    }

    /// <summary>The frame with the keyboard's keys and the media command added (made once per loop, so the netplay path and the
    /// normal path see the same keys and the typer moves one step per frame).</summary>
    PortInput WithTail(PortInput q)
    {
        if (_core.Input.Keyboard == null && _core is not IMediaCore) return q;
        if (_tailTick != _loopTick)
        {
            var f = new InputFrame();
            Keyboard.Fill(ref f);
            MediaRequests.Fill(ref f);
            _tail = PortInput.FromFrame(f).Tail;
            _tailTick = _loopTick;
        }
        q.Tail = InputTail.WithKeysAndMedia(q.Tail, _tail, _core.Input.Keyboard); // the sampler's own tail bytes stay (the PlayStation's pad 2 right stick)
        return q;
    }

    /// <summary>Asks for a media change (it happens on the next frame, through the input).</summary>
    public void PostMedia(MediaCommand c) => MediaRequests.Post(c);

    /// <summary>The running core's media bay, or null.</summary>
    public MediaBay? MediaBay => (_core as IMediaCore)?.Media;
}
