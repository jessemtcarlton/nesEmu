using Android.Graphics;
using Android.Opengl;
using Android.Runtime;
using Java.Nio;
using NesCore;
using NesCore.Display;
using NesCore.HdPacks;

namespace NesAndroid;

/// <summary>
/// HD packs (Mesen format, NesCore/HdPacks) on Android: packs are looked up as HdPacks/&lt;ROM name&gt;/hires.txt or
/// HdPacks/&lt;ROM name&gt;.zip under <see cref="HdPackRoots"/> (the app's files folder, where "Load HD pack (zip)…" copies
/// one, and its external files folder, reachable with a file manager). The HD picture is composed on the emulation
/// thread after each presented frame (ConvertFrame) and drawn by the GL renderer (or Canvas) instead of the 256x240 frame.
/// </summary>
public sealed unsafe partial class EmulatorHost
{
    public volatile bool UseHdPacks = true;
    /// <summary>Folders searched for an HdPacks subfolder (set by the activity).</summary>
    public string[] HdPackRoots = [];
    HdPackSession? _hd;
    public HdPackSession? HdPack => _hd;
    public string? HdPackStatus { get; private set; }

    uint[] _hdTmp = [];
    ByteBuffer? _hdBuf;
    uint* _hdPix;
    int _hdW, _hdH, _hdScale;
    volatile bool _hdValid;
    /// <summary>The HD picture is the console's own (a Super NES hi-res or interlaced frame at 2x, EmulatorHost.System.cs), not a
    /// pack's: the scanline and CRT filters draw the low-resolution picture instead, one scanline per console line.</summary>
    bool _hdIsConsole;
    /// <summary>The part of the HD picture a narrow Game &amp; Watch artwork's fills (its top-left, FrontFrame.PlaceNarrowHd), or 0 x 0
    /// when the whole buffer is the picture.</summary>
    (int W, int H) _hdNarrow;

    /// <summary>The HD picture is drawn with these (drawn) options.</summary>
    bool HdShown(DisplayOptions o) => _hdValid && !(_hdIsConsole && o.Filter is FilterMode.Scanlines or FilterMode.Crt);
    Bitmap? _hdBmp;
    int _texHd, _hdTexW, _hdTexH;
    readonly Rect _hdSrc = new();

    static string RomBase(string displayName) => System.IO.Path.GetFileNameWithoutExtension(displayName);

    HdPack? FindHdPack(string displayName)
    {
        HdPackStatus = null;
        var path = HdPackLocator.Find(HdPackRoots, RomBase(displayName));
        if (path == null) return null;
        try { return NesCore.HdPacks.HdPack.Load(path); }
        catch (Exception ex) { HdPackStatus = "HD pack not loaded: " + ex.Message; return null; }
    }

    /// <summary>LoadRom, outside the lock: finds the pack, checks &lt;supportedRom&gt;, applies its &lt;patch&gt; (reloads the cartridge).</summary>
    Cartridge PrepareHdPack(Cartridge cart, byte[] data, string displayName, byte[]? patch, out HdPack? pack)
    {
        pack = UseHdPacks ? FindHdPack(displayName) : null;
        if (pack == null) return cart;
        string sha = HdPackLocator.PrgChrSha1(cart);
        if (pack.RejectsRom(sha)) { HdPackStatus = "HD pack is for another version of this game"; pack.Dispose(); pack = null; return cart; }
        if (patch == null && pack.FindPatch(sha) is { } p)
        {
            try { lock (EmuLock) cart = Cartridge.Load(Nes, data, displayName, p.Data, p.Name); }
            catch (Exception ex) { HdPackStatus = "HD pack patch not applied: " + ex.Message; }
        }
        return cart;
    }

    void AttachHdPackLocked(HdPack? pack)
    {
        _hd?.Dispose(); _hd = null;
        _hdValid = false;
        if (pack == null) return;
        _hd = new HdPackSession(Nes, pack);
        HdPackStatus ??= $"HD pack: {pack.Scale}x, {pack.Tiles.Count} tiles" + (pack.HasAudio ? $", {pack.Bgm.Count + pack.Sfx.Count} audio tracks" : "");
    }

    /// <summary>Turns packs on/off or reloads the running game's pack (UI thread).</summary>
    public void SetHdPacks(bool on)
    {
        UseHdPacks = on;
        if (!NesActive) { ReloadTileHd(); return; } // EmulatorHost.HdTiles.cs
        var pack = on && RomName != null ? FindHdPack(RomName) : null;
        lock (EmuLock)
        {
            if (pack != null && Nes.Cart != null && pack.RejectsRom(HdPackLocator.PrgChrSha1(Nes.Cart)))
            {
                HdPackStatus = "HD pack is for another version of this game"; pack.Dispose(); pack = null;
            }
            AttachHdPackLocked(pack);
            if (!on) HdPackStatus = "HD packs off";
            else if (pack == null) HdPackStatus ??= "No HD pack for " + RomName;
            _redraw = true;
        }
    }

    /// <summary>Copies a pack zip into the app's HdPacks folder for the running game and attaches it.</summary>
    public void InstallHdPackZip(byte[] zip)
    {
        if (RomName == null) throw new InvalidOperationException("No ROM loaded");
        var root = HdPackRoots.FirstOrDefault() ?? throw new InvalidOperationException("No storage folder");
        var dir = System.IO.Path.Combine(root, "HdPacks");
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, RomBase(RomName) + ".zip");
        File.WriteAllBytes(path, zip);
        using (var test = HdPackSource.Open(path)) if (test == null) { File.Delete(path); throw new InvalidDataException("The zip has no hires.txt"); }
        SetHdPacks(true);
    }

    /// <summary>ConvertFrame (under EmuLock, after a completed frame): composes the HD picture into the direct buffer (RGBA order).</summary>
    void ConvertHd()
    {
        var hd = _hd;
        if (hd == null || !hd.HasGraphics) { _hdValid = false; return; }
        int n = hd.OutW * hd.OutH;
        if (_hdTmp.Length != n) _hdTmp = new uint[n];
        if (!hd.Render(_hdTmp)) { _hdValid = false; return; }
        if (_hdBuf == null || _hdW != hd.OutW || _hdH != hd.OutH)
        {
            _hdBuf = ByteBuffer.AllocateDirect(n * 4)!;
            _hdBuf.Order(ByteOrder.NativeOrder()!);
            _hdPix = (uint*)JNIEnv.GetDirectBufferAddress(_hdBuf.Handle);
            var old = _hdBmp;
            _hdBmp = Bitmap.CreateBitmap(hd.OutW, hd.OutH, Bitmap.Config.Argb8888!)!;
            old?.Recycle();
            _hdW = hd.OutW; _hdH = hd.OutH;
        }
        _hdScale = hd.Scale;
        _hdIsConsole = false;
        fixed (uint* s = _hdTmp)
        {
            uint* d = _hdPix;
            for (int i = 0; i < n; i++) { uint v = s[i]; d[i] = 0xFF000000u | (v & 0x0000FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu); }
        }
        _hdValid = true;
    }

    /// <summary>Canvas path: draws the HD picture (true) or returns false to draw the normal frame.</summary>
    bool DrawHdCanvas(Canvas c, DisplayOptions o, Rect dst)
    {
        if (!HdShown(o) || _hdBmp == null || _hdBuf == null) return false;
        _hdBuf.Rewind();
        _hdBmp.CopyPixelsFromBuffer(_hdBuf);
        // across: _hdW / 256 HD pixels per picture pixel (the scale, or 1.25 for the Mega Drive's 320-pixel mode)
        int k = _hdScale;
        _hdSrc.Set(o.CropLeft * _hdW / Ppu.Width, o.CropTop * k, (o.CropLeft + o.CroppedWidth) * _hdW / Ppu.Width, (o.CropTop + o.CroppedHeight) * k);
        var (tw, th) = DisplayGeometry.ScaledSize(o, k); // the crop's size turned, at one screen pixel per HD pixel
        _paint.FilterBitmap = o.Filter != FilterMode.Nearest || dst.Height() % Math.Max(1, th) != 0 || dst.Width() % Math.Max(1, tw) != 0;
        DrawTurned(c, _hdBmp, _hdSrc, dst, o.QuarterTurns, _paint);
        return true;
    }

    /// <summary>GL path: draws the HD picture (true) or returns false to draw the normal frame.</summary>
    bool GlDrawHd(DisplayOptions o, IntRect d, int sh)
    {
        if (!HdShown(o) || _hdBuf == null) return false;
        if (_texHd == 0)
        {
            var ids = new int[1];
            GLES20.GlGenTextures(1, ids, 0);
            _texHd = ids[0];
            GLES20.GlBindTexture(GLES20.GlTexture2d, _texHd);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMinFilter, GLES20.GlLinear);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMagFilter, GLES20.GlLinear);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapS, GLES20.GlClampToEdge);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapT, GLES20.GlClampToEdge);
            _hdTexW = _hdTexH = 0;
        }
        GlUpload(_texHd, ref _hdTexW, ref _hdTexH, _hdW, _hdH, _hdBuf);
        int k = _hdScale;
        GlMarkAlert(o, _hdW, _hdH, 0, 0, k, k); // slowdown indicator (EmulatorHost.Slowdown.cs)
        int prog = o.Filter is FilterMode.Nearest or FilterMode.Smooth or FilterMode.SharpBilinear ? (int)o.Filter : (int)FilterMode.SharpBilinear;
        ShaderSources.FilterParams(_glParams, o, _hdW, _hdH, o.CropLeft * _hdW / Ppu.Width, o.CropTop * k, o.CroppedWidth * _hdW / Ppu.Width, o.CroppedHeight * k, d.W, d.H, false);
        GlDraw(prog, _texHd, d.X, d.Y, d.W, d.H, sh);
        return true;
    }

    /// <summary>The raw HD picture as 0xAARRGGBB ints (screenshots), or null when no HD frame is shown.</summary>
    public int[]? GrabHdFrame(out int w, out int h)
    {
        lock (EmuLock)
        {
            int stride = _hdW;
            (w, h) = _hdNarrow.W > 0 ? _hdNarrow : (_hdW, _hdH); // a narrow artwork's picture: only the part it fills
            if (!_hdValid || _hdTmp.Length != _hdW * _hdH || w > _hdW || h > _hdH) return null;
            var px = new int[w * h];
            for (int y = 0; y < h; y++) System.Buffer.BlockCopy(_hdTmp, y * stride * 4, px, y * w * 4, w * 4);
            return px;
        }
    }
}
