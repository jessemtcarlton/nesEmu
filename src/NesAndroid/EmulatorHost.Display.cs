using Android.Graphics;
using Android.Runtime;
using Java.Nio;
using NesCore;
using NesCore.Display;

namespace NesAndroid;

/// <summary>Display options (aspect, integer scale, crop, filters) for the Android renderer.</summary>
public sealed unsafe partial class EmulatorHost
{
    /// <summary>The options as drawn: <see cref="UserDisplay"/> for the running console's picture (the Game Boy's 160x144 has no
    /// crop, square pixels and no NTSC filter; see <see cref="DisplayOptions.ForSource(int, int, NesCore.Systems.ConsoleSystem)"/>). Replaced whole, never mutated.</summary>
    public volatile DisplayOptions Display = DisplayPrefs.Default;
    /// <summary>The user's options (Display settings). Set via <see cref="ApplyDisplay"/>.</summary>
    public DisplayOptions UserDisplay { get; private set; } = DisplayPrefs.Default;

    readonly FrameFilter _filter = new();
    Bitmap? _ntscBmp;
    ByteBuffer? _ntscBuf;
    uint* _ntscPix;
    int _ntscW, _ntscH;
    volatile bool _ntscValid;

    Bitmap? _overlay;
    int _ovW, _ovH, _ovStrength, _ovLines;
    bool _ovCrt, _ovVertical;
    CrtMask _ovMask;
    float _ovMaskAmount;
    Paint? _ovPaint;
    readonly Rect _cropSrc = new();
    readonly RectF _turnDst = new();

    public void ApplyDisplay(DisplayOptions o)
    {
        UserDisplay = o;
        var (w, h) = FrameSource;
        Display = o = o.ForSystem(RunningSystem, w, h).Widened(PictureWiden); // a PlayStation game in widescreen: shown 4/3 as wide
        // The NES's composite signal needs palette indices; every other signal leaves the PPU on its zero-cost path.
        Nes.Ppu.CaptureIndices = NesActive && (o.WantsNesIndices || VideoWantsIndices); // a recording of the composite picture wants them too (EmulatorHost.Video.cs)
        Gb.DmgPalette = UserDisplay.GameBoyPalette == GameBoyPalette.ClassicGreen ? GbCore.GbPpu.ClassicGreen : GbCore.GbPpu.Greyscale;
        _ntscValid = false;
        _redraw = true;
    }

    /// <summary>Where the picture is drawn inside the game surface (surface coordinates). Source of truth for touch/light-gun mapping.</summary>
    public Rect GetDisplayRect()
    {
        var r = DisplayGeometry.ComputeDestRect(Display, _surfW, _surfH);
        return new Rect(r.X, r.Y, r.Right, r.Bottom);
    }

    /// <summary>Maps a point in surface coordinates to NES frame coordinates; false if outside the picture.</summary>
    public bool SurfaceToNes(double x, double y, out int nx, out int ny) =>
        DisplayGeometry.ViewToNes(Display, _surfW, _surfH, x, y, out nx, out ny, crtWarp: CrtWarpActive);

    uint[] _signalSrc = []; // the front picture back in 0xAARRGGBB (every console but the NES) for the signal stage

    /// <summary>Called from ConvertFrame (under EmuLock): runs the signal stage (S-Video, composite, RF) for the finished frame.</summary>
    void ConvertDisplayExtras()
    {
        var o = Display;
        if (!o.SignalActive) { _ntscValid = false; return; }
        uint[] src;
        ushort[]? idx = null;
        int phase = 0;
        if (NesActive)
        {
            src = Nes.Ppu.FrameBuffer;
            if (Nes.Ppu.CaptureIndices && o.WantsNesIndices) { idx = Nes.Ppu.IndexBuffer; phase = Nes.Ppu.ColorPhase; }
        }
        else
        {
            // the front (_pix) is in Android's byte order: turned back for the RGB encoder
            if (_signalSrc.Length != W * H) _signalSrc = new uint[W * H];
            for (int i = 0; i < W * H; i++) { uint v = _pix[i]; _signalSrc[i] = 0xFF000000u | (v & 0x0000FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu); }
            src = _signalSrc;
        }
        _filter.Timing = SignalTiming.For(RunningSystem, _core.FrameRate);
        _filter.Frame = FramesRun;
        // not turned, no screen stage: the GL shaders (or the Canvas and its scanline overlay) draw the screen and turn the picture
        if (!_filter.RenderSignal(o, src, idx, phase, swapRb: true)) { _ntscValid = false; return; }
        int w = _filter.SignalWidth, h = _filter.SignalHeight;
        if (_ntscBmp == null || _ntscW != w || _ntscH != h)
        {
            _ntscBuf = ByteBuffer.AllocateDirect(w * h * 4)!;
            _ntscBuf.Order(ByteOrder.NativeOrder()!);
            _ntscPix = (uint*)JNIEnv.GetDirectBufferAddress(_ntscBuf.Handle);
            var old = _ntscBmp;
            _ntscBmp = Bitmap.CreateBitmap(w, h, Bitmap.Config.Argb8888!)!;
            old?.Recycle();
            _ntscW = w; _ntscH = h;
        }
        fixed (uint* s = _filter.Signal) System.Buffer.MemoryCopy(s, _ntscPix, (long)w * h * 4, (long)w * h * 4);
        _ntscValid = true;
    }

    /// <summary>Draws the current frame into the surface canvas using the display options.</summary>
    void DrawGame(Canvas c, int sw, int sh)
    {
        var o = Display;
        var d = DisplayGeometry.ComputeDestRect(o, sw, sh);
        if (d.W <= 0) return;
        _dst.Set(d.X, d.Y, d.Right, d.Bottom);
        if (DrawHdCanvas(c, o, _dst)) { DrawTvFrame(c, sw, sh, o); DrawAlertCanvas(c, o); DrawLuaOverlay(c, sw, sh, o); return; } // HD pack picture (EmulatorHost.HdPack.cs)
        Bitmap bmp;
        Rect src;
        if (o.SignalActive && _ntscValid && _ntscBmp != null)
        {
            _ntscBuf!.Rewind();
            _ntscBmp.CopyPixelsFromBuffer(_ntscBuf);
            bmp = _ntscBmp; src = _cropSrc; src.Set(0, 0, _ntscW, _ntscH);
        }
        else
        {
            bmp = _bitmap!; src = _cropSrc;
            src.Set(o.CropLeft, o.CropTop, o.SourceWidth - o.CropRight, o.SourceHeight - o.CropBottom);
        }
        _paint.FilterBitmap = o.SignalActive || o.Filter is FilterMode.Smooth or FilterMode.Crt or FilterMode.SharpBilinear; // (sharp bilinear: plain bilinear on Canvas; a decoded signal's columns smoothly)
        DrawTurned(c, bmp, src, _dst, o.QuarterTurns, _paint);

        if (o.Filter is FilterMode.Scanlines && o.ScanlineStrength > 0 || o.Filter == FilterMode.Crt && (o.ScanlineStrength > 0 || DisplayGeometry.CrtMaskAmount(o) > 0))
        {
            bool crt = o.Filter == FilterMode.Crt;
            int lines = DisplayGeometry.ScanLines(o); // one per console line across the tube (turned with the picture)
            bool vertical = o.VerticalScan;
            var mask = DisplayGeometry.CrtMaskOf(o); // chosen, or the TV frame's era (aperture grille without one)
            float maskAmount = DisplayGeometry.CrtMaskAmount(o);
            if (_overlay == null || _ovW != d.W || _ovH != d.H || _ovStrength != o.ScanlineStrength || _ovCrt != crt || _ovLines != lines || _ovVertical != vertical || _ovMask != mask || _ovMaskAmount != maskAmount)
            {
                var px = FrameFilter.BuildOverlay(d.W, d.H, lines, o.ScanlineStrength, crt, mask, maskAmount, vertical);
                var ints = new int[px.Length];
                System.Buffer.BlockCopy(px, 0, ints, 0, px.Length * 4);
                var old = _overlay;
                _overlay = Bitmap.CreateBitmap(ints, d.W, d.H, Bitmap.Config.Argb8888!)!;
                old?.Recycle();
                _ovW = d.W; _ovH = d.H; _ovStrength = o.ScanlineStrength; _ovCrt = crt; _ovLines = lines; _ovVertical = vertical; _ovMask = mask; _ovMaskAmount = maskAmount;
            }
            _ovPaint ??= new Paint { FilterBitmap = false };
            _ovPaint.SetXfermode(new PorterDuffXfermode(PorterDuff.Mode.Multiply!));
            c.DrawBitmap(_overlay, d.X, d.Y, _ovPaint);
        }
        DrawTvFrame(c, sw, sh, o); // TV set around the CRT picture (EmulatorHost.TvFrame.cs)
        DrawAlertCanvas(c, o); // slowdown indicator (EmulatorHost.Slowdown.cs), above the TV glass
        DrawLuaOverlay(c, sw, sh, o);
    }

    /// <summary>
    /// Draws <paramref name="src"/> of <paramref name="bmp"/> into <paramref name="dst"/> turned <paramref name="quarterTurns"/>
    /// quarters clockwise (the turned picture fills dst; <see cref="DisplayOptions.Rotation"/>).
    /// </summary>
    void DrawTurned(Canvas c, Bitmap bmp, Rect src, Rect dst, int quarterTurns, Paint p)
    {
        if ((quarterTurns & 3) == 0) { c.DrawBitmap(bmp, src, dst, p); return; }
        bool side = (quarterTurns & 1) != 0;
        float hw = (side ? dst.Height() : dst.Width()) / 2f, hh = (side ? dst.Width() : dst.Height()) / 2f;
        c.Save();
        c.Translate(dst.ExactCenterX(), dst.ExactCenterY());
        c.Rotate(90f * (quarterTurns & 3)); // clockwise on screen (y points down)
        _turnDst.Set(-hw, -hh, hw, hh);
        c.DrawBitmap(bmp, src, _turnDst, p);
        c.Restore();
    }

    /// <summary>The raw console picture as 0xAARRGGBB ints (for screenshots: 256x240 for the NES, 160x144 for the Game Boy, 384 or
    /// 768 x 224 for the Virtual Boy),
    /// or null when nothing is loaded.</summary>
    public int[]? GrabFrame(out int w, out int h)
    {
        lock (EmuLock)
        {
            (w, h) = FrameSource;
            if (!_core.IsLoaded) return null;
            if (w > Ppu.Width) // the Virtual Boy's wide picture: exact from its HD picture (EmulatorHost.System.cs)
                return Array.ConvertAll(FrontFrame.FromWideHd(_hdTmp, w, h), v => (int)v);
            var px = new int[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    uint v = _pix[y * W + x]; // 0xAABBGGRR
                    px[y * w + x] = (int)(0xFF000000u | (v & 0xFF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu));
                }
            return px;
        }
    }
}
