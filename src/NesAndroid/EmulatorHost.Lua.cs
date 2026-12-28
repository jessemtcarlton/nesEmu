using Android.Graphics;
using Android.Runtime;
using Java.Nio;
using NesCore;
using NesCore.Scripting;

namespace NesAndroid;

/// <summary>Lua scripting glue (see scripts/README.md). The script runs on the emulation thread between frames; its overlay is rasterized by the shared core renderer and drawn over the game.</summary>
public sealed unsafe partial class EmulatorHost
{
    public readonly LuaHost Lua;

    sealed class LuaEnv : LuaEnvironment
    {
        readonly EmulatorHost _h;
        public LuaEnv(EmulatorHost h) { _h = h; }
        public override NesCore.InputDisplay? InputDisplay => _h.InputDisplay; // inputdisplay.* (LuaHost.InputDisplay.cs)
        public override NesCore.Systems.IConsoleCore? Core => _h.Core;
        public override NesCore.Systems.LayerSettings? Layers => _h.Layers;
        public override bool NetplayActive => _h.Netplay != null;
        public override bool Paused { get => _h.UserPaused; set => _h.UserPaused = value; }
        public override int SpeedPercent { get => _h.SpeedPercent; set => _h.SpeedPercent = value; }
        public override string RomName => _h.RomName ?? "";
        public override string? StateLoadBlocked() => _h.Hardcore ? "disabled in RetroAchievements hardcore mode"
            : _h.Movies.Active ? "not available while a movie is recording or playing" : null;
        public override string? WriteBlocked() => _h.Hardcore ? "disabled in RetroAchievements hardcore mode" : null;
        public override string? SaveSlot(int slot)
        {
            if (slot < 0 || slot > 9) return "slots are 0-9";
            try { _h.SaveState(slot); return null; } catch (Exception ex) { return ex.Message; }
        }
        public override string? LoadSlot(int slot)
        {
            if (slot < 0 || slot > 9) return "slots are 0-9";
            if (StateLoadBlocked() is { } why) return why;
            try { return _h.LoadState(slot) ? null : "slot " + slot + " is empty"; } catch (Exception ex) { return ex.Message; }
        }
        public override void StateLoaded()
        {
            _h.ResetRewind();
            _h.Achievements?.OnStateLoaded();
            _h._core.ReadSamples(_h._sampleBuf); // drop stale audio
            _h._redraw = true;
        }
        // ---- Mesen extras (debugger, rewind, keyboard / mouse, data folder)
        public override Debugger AcquireDebugger(Nes nes) => NesAndroid.Debug.DebugSession.Acquire(_h);
        public override void ReleaseDebugger(Nes nes, bool attachedByScript) { if (attachedByScript) NesAndroid.Debug.DebugSession.Leave(_h); }
        public override void ScriptBreak() => _h.LuaBreak?.Invoke();
        public override void StopEmulation(int exitCode) { _h.UserPaused = true; _h.LuaStopped?.Invoke(exitCode); }
        public override string? Rewind(int seconds) => _h.LuaRewind(seconds);
        public override bool IsKeyDown(int vk)
        {
            if (vk is MesenKeys.MouseLeft) return LuaPointer.Left;
            if (vk is MesenKeys.MouseRight) return LuaPointer.Right;
            if (vk is MesenKeys.MouseMiddle) return LuaPointer.Middle;
            int k = AndroidKey(vk);
            return k > 0 && k < _h._keys.Length && _h._keys[k];
        }
        public override LuaMouse Mouse => new(LuaPointer.X, LuaPointer.Y, LuaPointer.Left, LuaPointer.Right, LuaPointer.Middle, LuaPointer.ViewX, LuaPointer.ViewY);
        public override string? DataFolder => _h._saveDir;
    }

    /// <summary>A script stopped the emulation in the debugger (emu.breakExecution / step / execute): any thread.</summary>
    public event Action? LuaBreak;
    /// <summary>emu.stop(exitCode) paused the emulation.</summary>
    public event Action<int>? LuaStopped;

    /// <summary>Hardware keyboard / gamepad keys held (Android key codes), for emu.isKeyPressed. Written by MainActivity.</summary>
    readonly bool[] _keys = new bool[512];
    public void NoteKey(int keyCode, bool down) { if ((uint)keyCode < (uint)_keys.Length) _keys[keyCode] = down; }

    /// <summary>Windows virtual-key code (Mesen key names) -> Android key code, 0 if there is none.</summary>
    static int AndroidKey(int vk)
    {
        if (vk >= 'A' && vk <= 'Z') return (int)Android.Views.Keycode.A + (vk - 'A');
        if (vk >= '0' && vk <= '9') return (int)Android.Views.Keycode.Num0 + (vk - '0');
        if (vk >= 0x60 && vk <= 0x69) return (int)Android.Views.Keycode.Numpad0 + (vk - 0x60);
        if (vk >= 0x70 && vk <= 0x7B) return (int)Android.Views.Keycode.F1 + (vk - 0x70);
        return vk switch
        {
            0x08 => (int)Android.Views.Keycode.Del, 0x09 => (int)Android.Views.Keycode.Tab, 0x0D => (int)Android.Views.Keycode.Enter,
            0x13 => (int)Android.Views.Keycode.Break, 0x14 => (int)Android.Views.Keycode.CapsLock, 0x1B => (int)Android.Views.Keycode.Escape,
            0x20 => (int)Android.Views.Keycode.Space, 0x21 => (int)Android.Views.Keycode.PageUp, 0x22 => (int)Android.Views.Keycode.PageDown,
            0x23 => (int)Android.Views.Keycode.MoveEnd, 0x24 => (int)Android.Views.Keycode.MoveHome,
            0x25 => (int)Android.Views.Keycode.DpadLeft, 0x26 => (int)Android.Views.Keycode.DpadUp, 0x27 => (int)Android.Views.Keycode.DpadRight, 0x28 => (int)Android.Views.Keycode.DpadDown,
            0x2D => (int)Android.Views.Keycode.Insert, 0x2E => (int)Android.Views.Keycode.ForwardDel,
            0x10 or 0xA0 => (int)Android.Views.Keycode.ShiftLeft, 0xA1 => (int)Android.Views.Keycode.ShiftRight,
            0x11 or 0xA2 => (int)Android.Views.Keycode.CtrlLeft, 0xA3 => (int)Android.Views.Keycode.CtrlRight,
            0x12 or 0xA4 => (int)Android.Views.Keycode.AltLeft, 0xA5 => (int)Android.Views.Keycode.AltRight,
            0x6A => (int)Android.Views.Keycode.NumpadMultiply, 0x6B => (int)Android.Views.Keycode.NumpadAdd, 0x6D => (int)Android.Views.Keycode.NumpadSubtract,
            0x6E => (int)Android.Views.Keycode.NumpadDot, 0x6F => (int)Android.Views.Keycode.NumpadDivide, 0x90 => (int)Android.Views.Keycode.NumLock,
            0x91 => (int)Android.Views.Keycode.ScrollLock, 0xBA => (int)Android.Views.Keycode.Semicolon, 0xBB => 70 /* KEYCODE_EQUALS */,
            0xBC => (int)Android.Views.Keycode.Comma, 0xBD => (int)Android.Views.Keycode.Minus, 0xBE => (int)Android.Views.Keycode.Period,
            0xBF => (int)Android.Views.Keycode.Slash, 0xC0 => (int)Android.Views.Keycode.Grave, 0xDB => (int)Android.Views.Keycode.LeftBracket,
            0xDC => (int)Android.Views.Keycode.Backslash, 0xDD => (int)Android.Views.Keycode.RightBracket, 0xDE => (int)Android.Views.Keycode.Apostrophe,
            0xAD => (int)Android.Views.Keycode.VolumeMute, 0xAE => (int)Android.Views.Keycode.VolumeDown, 0xAF => (int)Android.Views.Keycode.VolumeUp,
            0xB0 => (int)Android.Views.Keycode.MediaNext, 0xB1 => (int)Android.Views.Keycode.MediaPrevious, 0xB2 => (int)Android.Views.Keycode.MediaStop,
            0xB3 => (int)Android.Views.Keycode.MediaPlayPause,
            _ => 0,
        };
    }

    /// <summary>emu.rewind(seconds) from a script (emulation thread, under EmuLock).</summary>
    string? LuaRewind(int seconds)
    {
        if (Hardcore) return "disabled in RetroAchievements hardcore mode";
        if (Nes.Debugger != null || Movies.Active || Netplay != null || MusicMode) return "not available while the debugger is attached, a movie plays or records, or during netplay";
        if (!RewindEnabled || _rewind == null || _rewind.Count < 2) return "no rewind history (turn rewind on in the settings)";
        _rewind.RewindSeconds(Nes, seconds);
        Nes.Apu.ReadSamples(_sampleBuf); // drop stale audio
        Achievements?.OnStateLoaded();
        _redraw = true;
        return null;
    }

    /// <summary>Starts (or restarts) a script from source text. Returns false when it failed to start (see <see cref="LuaHost.ConsoleSnapshot"/>).</summary>
    public bool RunLuaScript(string code, string name)
    {
        bool ok;
        lock (EmuLock) ok = Lua.Start(code, name);
        _redraw = true;
        return ok;
    }

    public void StopLuaScript()
    {
        lock (EmuLock) Lua.Stop();
        _redraw = true;
    }

    // ---- overlay drawing (emulation thread, inside Present)
    Bitmap? _luaBmp;
    ByteBuffer? _luaBuf;
    uint* _luaPix;
    uint[] _luaTmp = Array.Empty<uint>();
    OverlayFrame? _luaFrame, _luaInput;
    int _luaW, _luaH, _luaKey;
    Paint? _luaPaint;

    void DrawLuaOverlay(Canvas c, int sw, int sh, NesCore.Display.DisplayOptions o)
    {
        var frame = Lua.Overlay;
        var input = InputDisplay.Frame(_core, o); // the input display, drawn like a script's overlay (cached per input state)
        if (sw > 0 && sh > 0) ScriptMargins.Report(OverlayView.From(o, sw, sh)); // gui.margin sizes
        if ((frame.IsEmpty && input.IsEmpty) || sw <= 0 || sh <= 0) return;
        int key = HashCode.Combine(o.Aspect, o.IntegerScaling, o.CropLeft, o.CropTop, o.CropRight, o.CropBottom, o.ActiveTvFrame, o.Rotation);
        if (!ReferenceEquals(frame, _luaFrame) || !ReferenceEquals(input, _luaInput) || sw != _luaW || sh != _luaH || key != _luaKey || _luaBmp == null)
        {
            if (_luaBmp == null || _luaW != sw || _luaH != sh)
            {
                var old = _luaBmp;
                _luaBuf = ByteBuffer.AllocateDirect(sw * sh * 4)!;
                _luaBuf.Order(ByteOrder.NativeOrder()!);
                _luaPix = (uint*)JNIEnv.GetDirectBufferAddress(_luaBuf.Handle);
                _luaBmp = Bitmap.CreateBitmap(sw, sh, Bitmap.Config.Argb8888!)!;
                old?.Recycle();
                _luaTmp = new uint[sw * sh];
            }
            var view = OverlayView.From(o, sw, sh);
            OverlayRenderer.Render(frame, view, _luaTmp);
            OverlayRenderer.RenderOnto(input, view, _luaTmp);
            // premultiplied 0xAARRGGBB -> Android ARGB_8888 memory order (R,G,B,A) = 0xAABBGGRR
            uint* d = _luaPix;
            fixed (uint* s = _luaTmp)
                for (int i = 0; i < _luaTmp.Length; i++) { uint v = s[i]; d[i] = (v & 0xFF00FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu); }
            _luaBuf!.Rewind();
            _luaBmp.CopyPixelsFromBuffer(_luaBuf);
            _luaFrame = frame; _luaInput = input; _luaW = sw; _luaH = sh; _luaKey = key;
        }
        _luaPaint ??= new Paint { FilterBitmap = false };
        c.DrawBitmap(_luaBmp, 0, 0, _luaPaint);
    }

    /// <summary>Burns the current overlay into a raw 256x240 screenshot (enlarged 4x so text stays sharp). Returns the input unchanged when nothing is drawn.</summary>
    public int[] AddLuaOverlay(int[] px, ref int w, ref int h)
    {
        var frame = Lua.Overlay;
        if (frame.IsEmpty) return px;
        const int k = 4;
        int bw = w * k, bh = h * k;
        var big = new uint[bw * bh];
        for (int y = 0; y < bh; y++)
            for (int x = 0; x < bw; x++) big[y * bw + x] = (uint)px[(y / k) * w + x / k];
        var ov = new uint[bw * bh];
        OverlayRenderer.Render(frame, new OverlayView(bw, bh, 0, 0, bw, bh, 0, 0, w, h), ov);
        OverlayRenderer.CompositeOnto(big, ov, bw * bh);
        w = bw; h = bh;
        var res = new int[bw * bh];
        System.Buffer.BlockCopy(big, 0, res, 0, res.Length * 4);
        return res;
    }
}

/// <summary>Pointer over the game picture for scripts (emu.getMouseState, input.get): NES pixels (-1 = none) and buttons.
/// A finger counts as the left button while it touches the picture. Written by the touch view (UI thread), read by the emulation thread.</summary>
public static class LuaPointer
{
    public static volatile int X = -1, Y = -1;
    /// <summary>The pointer in the game surface's pixels, the overlay's own (gui.mouse, the bars' m:mouse()); -1 when none.</summary>
    public static volatile int ViewX = -1, ViewY = -1;
    public static volatile bool Left, Right, Middle;
}
