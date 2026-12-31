using NesCore;
using NesCore.Media;
using NesCore.Systems;

namespace NesAndroid;

// Emulated keyboards (VIC-20, C64, ...) and media changes: the on-screen keyboard (KeyboardOverlayView) touches keys, a
// physical Bluetooth / USB keyboard presses them by position (MainActivity.Keyboard.cs), pasted text is typed. The frame's tail
// (key bits, the media command) is made once per frame and added to the running core's input before movies, netplay and Lua.
public sealed partial class EmulatorHost
{
    /// <summary>The emulated keyboard's host side (keys, typing, on-screen touches).</summary>
    public readonly KeyboardInput Keyboard = new();
    /// <summary>Media changes asked for by the menu, going into the input (one per frame).</summary>
    public readonly MediaQueue MediaRequests = new();
    /// <summary>The user's keyboard bindings for a system id, or null for the defaults.</summary>
    public volatile Func<string, KeyboardBindings?>? KeyboardBindingsFor;
    /// <summary>Raised (emulation thread) when the running core's keyboard changed (the overlay redraws).</summary>
    public event Action? KeyboardChanged;

    long _loopTick, _tailTick = -1;
    InputTail _tail;

    /// <summary>The running core's keyboard, or null.</summary>
    public InputKeyboard? CoreKeyboard => _core.Input.Keyboard;

    /// <summary>The running core's media bay, or null.</summary>
    public MediaBay? MediaBay => (_core as IMediaCore)?.Media;

    void AttachKeyboard()
    {
        var kb = _core.Input.Keyboard;
        Keyboard.Use(kb, kb == null ? null : KeyboardBindingsFor?.Invoke(NesCore.Scripting.LuaHost.SystemId(_core.System)));
        MediaRequests.Clear();
        KeyboardChanged?.Invoke();
    }

    /// <summary>Types text on the emulated keyboard (paste). Returns the characters queued.</summary>
    public int TypeText(string text) => CoreKeyboard != null ? Keyboard.Typer.Type(text) : 0;

    /// <summary>Asks for a media change (it happens on the next frame, through the input).</summary>
    public void PostMedia(MediaCommand c) => MediaRequests.Post(c);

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
}
