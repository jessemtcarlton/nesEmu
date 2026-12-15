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
            _h.Nes.Apu.ReadSamples(_h._sampleBuf); // drop stale audio
            _h._redraw = true;
        }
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
    OverlayFrame? _luaFrame;
    int _luaW, _luaH, _luaKey;
    Paint? _luaPaint;

    void DrawLuaOverlay(Canvas c, int sw, int sh, NesCore.Display.DisplayOptions o)
    {
        var frame = Lua.Overlay;
        if (frame.IsEmpty || sw <= 0 || sh <= 0) return;
        int key = HashCode.Combine(o.Aspect, o.IntegerScaling, o.CropLeft, o.CropTop, o.CropRight, o.CropBottom);
        if (!ReferenceEquals(frame, _luaFrame) || sw != _luaW || sh != _luaH || key != _luaKey || _luaBmp == null)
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
            OverlayRenderer.Render(frame, OverlayView.From(o, sw, sh), _luaTmp);
            // premultiplied 0xAARRGGBB -> Android ARGB_8888 memory order (R,G,B,A) = 0xAABBGGRR
            uint* d = _luaPix;
            fixed (uint* s = _luaTmp)
                for (int i = 0; i < _luaTmp.Length; i++) { uint v = s[i]; d[i] = (v & 0xFF00FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu); }
            _luaBuf!.Rewind();
            _luaBmp.CopyPixelsFromBuffer(_luaBuf);
            _luaFrame = frame; _luaW = sw; _luaH = sh; _luaKey = key;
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
