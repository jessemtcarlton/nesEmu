using Android.Graphics;
using Android.Opengl;
using Android.Runtime;
using Java.Nio;
using NesCore;
using NesCore.Display;
using NesCore.Systems;
using NesCore.Vr;

namespace NesAndroid;

/// <summary>
/// Stereo 3-D on the phone. A Famicom 3D System or Master System 3-D glasses game shows its eyes on alternate frames; with a 3-D
/// view chosen (<see cref="GlassesViewSetting"/>) the screen shows both eyes the core kept (IStereoCore) composed like the
/// Virtual Boy's. The Cardboard view (<see cref="Cardboard"/>) fills the landscape screen with the two eyes' pictures side by
/// side, each pre-warped for the viewer's lenses (CardboardDistortion's shader): each eye its own picture for the Virtual Boy and
/// a glasses game, the same picture to both for everything else. Recordings, movies and netplay keep the console's own frames.
/// </summary>
public sealed unsafe partial class EmulatorHost
{
    /// <summary>How a 3-D glasses game's eyes show (null: as the console sends them, eyes on alternate frames).</summary>
    public StereoView? GlassesViewSetting { get; private set; }
    uint[] _glassesPic = new uint[2 * Ppu.Width * Ppu.Height];
    (int W, int H) _glassesShown;

    /// <summary>The Cardboard viewer when the Cardboard view is on (null: the normal view). Set from the UI thread.</summary>
    public volatile CardboardParams? Cardboard;
    /// <summary>The picture's size in the Cardboard view (0.1-1.2, the half height in tan-angle; 0.4 by default).</summary>
    public volatile float CardboardScreenSize = 0.4f;
    /// <summary>The screen's density across and down in pixels per inch (DisplayMetrics.Xdpi / Ydpi), set by the activity.</summary>
    public volatile float ScreenXdpi = 400, ScreenYdpi = 400;

    /// <summary>A 3-D glasses game drives its glasses now.</summary>
    public bool GlassesActive => (NesActive || SmsActive) && _core is IStereoCore { StereoActive: true };

    /// <summary>The view of glasses games (null = off); the picture is composed again at once.</summary>
    public void SetGlassesView(StereoView? view)
    {
        lock (EmuLock)
        {
            GlassesViewSetting = view;
            if (_core.IsLoaded) { ConvertFrame(); _redraw = true; }
        }
    }

    /// <summary>Under EmuLock, after a frame: composes a glasses game's eyes into the picture buffer when a 3-D view is chosen
    /// and the game drives the glasses (side by side through the Virtual Boy's wide path); false otherwise.</summary>
    bool ConvertGlassesFrame()
    {
        if (GlassesViewSetting is not { } view || !GlassesActive || _core is not IStereoCore s)
        {
            if (_glassesShown.W != 0) { _glassesShown = default; ApplyDisplay(UserDisplay); }
            return false;
        }
        int h = s.EyeHeight, w = StereoComposer.Width(view, s.EyeWidth);
        if (_glassesPic.Length < w * h) _glassesPic = new uint[w * h];
        StereoComposer.Compose(s, view, _glassesPic);
        if (_glassesShown != (w, h)) { _glassesShown = (w, h); ApplyDisplay(UserDisplay); }
        if (w > Ppu.Width)
        {
            ConvertWideFrame(_glassesPic, w, h);
            return true;
        }
        _hdValid = false;
        uint* d = _pix;
        for (int y = 0; y <= h && y < H; y++)
        {
            int sy = Math.Min(y, h - 1);
            for (int x = 0; x <= w && x < W; x++) d[y * W + x] = Swap(_glassesPic[sy * w + Math.Min(x, w - 1)]);
        }
        return true;
    }

    // ------------------------------------------------------------------ red / blue 3-D pictures (NesCore.Display.Anaglyph)

    /// <summary>Whether a game's own red / blue 3-D picture is split between the eyes in the Cardboard view. Auto acts only on
    /// the games on <see cref="AnaglyphGames"/> (their picture decides, or they are always split); Split and On are the
    /// player's choice for any game.</summary>
    public volatile AnaglyphMode AnaglyphSetting = AnaglyphMode.Auto;
    readonly AnaglyphDetector _anaglyph = new();
    uint[] _anaLeft = [], _anaRight = [];
    /// <summary>The running game's entry on the Auto list (null: not on it, so Auto does nothing). Set under EmuLock on load.</summary>
    volatile AnaglyphGame? _anaglyphGame;
    /// <summary>The detector starts over on the next picture (set on load under EmuLock; FeedAnaglyph clears it on the emulation
    /// thread), so the last game's picture does not show as the new game's 3-D.</summary>
    volatile bool _anaglyphReset = true;

    /// <summary>The running game's Auto entry (its title and mode), or null when it is not on the list.</summary>
    public AnaglyphGame? AnaglyphListed => _anaglyphGame;

    /// <summary>The detector runs for this game now: On, or Auto on a listed game that is detected (a Split listing needs none).</summary>
    bool AnaglyphDetecting => _core.IsLoaded && !StereoCoreActive
        && (AnaglyphSetting == AnaglyphMode.On || AnaglyphSetting == AnaglyphMode.Auto && _anaglyphGame is { Mode: AnaglyphGameMode.Detect });

    /// <summary>The running game's picture looks red / blue now (the detector's answer, for a game the setting may detect; not
    /// for a core that has its own two eyes).</summary>
    public bool AnaglyphSeen => AnaglyphDetecting && !_anaglyphReset && _anaglyph.Active;

    /// <summary>The Cardboard view splits the picture between the eyes now: On for any game, Auto for a listed game only.</summary>
    public bool AnaglyphShown => !StereoCoreActive && _core.IsLoaded && RunningSystem != ConsoleSystem.VirtualBoy && !_anaglyphReset
        && (AnaglyphSetting == AnaglyphMode.On || AnaglyphSetting == AnaglyphMode.Auto && AnaglyphGames.AutoSplits(_anaglyphGame, _anaglyph.Active));

    bool StereoCoreActive => _core is IStereoCore { StereoActive: true };

    /// <summary>Under EmuLock, after a game is loaded (any core): its Auto entry (none for a disc or NSF, or another system's
    /// game) and the detector starts over.</summary>
    void AnaglyphLoaded(Cartridge? cart)
    {
        _anaglyphGame = cart is { IsFds: false, IsNsf: false } ? AnaglyphGames.Find(cart.Crc) : null;
        _anaglyphReset = true;
    }

    /// <summary>After each picture (ConvertFrame, emulation thread): counts every 4th pixel of the shown part (the picture
    /// buffer is R,G,B,A in memory) for the detector.</summary>
    void FeedAnaglyph()
    {
        if (_anaglyphReset) { _anaglyphReset = false; _anaglyph.Reset(); }
        if (!AnaglyphDetecting) { if (_anaglyph.Active) _anaglyph.Reset(); return; }
        var d = Display;
        int cw = Math.Max(1, d.CroppedWidth), ch = Math.Max(1, d.CroppedHeight), x0 = d.CropLeft, y0 = d.CropTop;
        if (x0 + cw > W || y0 + ch > H) return;
        int red = 0, blue = 0, other = 0, total = 0;
        uint* src = _pix;
        for (int y = 0; y < ch; y += 4)
            for (int x = 0; x < cw; x += 4)
            {
                total++;
                switch (Anaglyph.Classify(Swap(src[(y0 + y) * W + x0 + x])))
                {
                    case Anaglyph.Hue.Red: red++; break;
                    case Anaglyph.Hue.Blue: blue++; break;
                    case Anaglyph.Hue.Other: other++; break;
                }
            }
        bool was = _anaglyph.Active;
        if (_anaglyph.Feed(Anaglyph.Looks((red, blue, other, total))) && !was) AnaglyphStarted?.Invoke();
    }

    /// <summary>Raised (emulation thread) when the running game's picture starts to look red / blue: the activity's 3-D hint.</summary>
    public event Action? AnaglyphStarted;

    // ------------------------------------------------------------------ the Cardboard view

    int _cbProgram, _cbLens, _cbScale, _cbK, _cbFov, _cbHalf, _cbBackground, _cbSrc;
    bool _cbFailed;
    readonly int[] _cbTex = new int[2];
    readonly (int W, int H)[] _cbTexSize = new (int, int)[2];
    readonly ByteBuffer?[] _cbBuf = new ByteBuffer?[2];
    CardboardDistortion? _cbGeometry;
    (CardboardParams? P, int W, int H, float Size, float Xdpi, float Ydpi) _cbKey;
    Bitmap? _cbBitmap;
    int[] _cbCpu = [];
    uint[] _cbLeft = [], _cbRight = [];
    readonly Paint _cbPaint = new() { FilterBitmap = true };

    /// <summary>The geometry for this screen (made again when the viewer, size or density changes).</summary>
    CardboardDistortion CardboardGeometry(CardboardParams p, int sw, int sh, int divide = 1)
    {
        var key = (p, sw / divide, sh / divide, CardboardScreenSize, ScreenXdpi / divide, ScreenYdpi / divide);
        if (_cbGeometry == null || _cbKey != key)
        {
            _cbGeometry = new CardboardDistortion(p, key.Item2, key.Item3, key.Item5 / 0.0254, key.Item6 / 0.0254, key.CardboardScreenSize);
            _cbKey = key;
        }
        return _cbGeometry;
    }

    /// <summary>The eye pictures (0xAARRGGBB) of the running game, with their size and shown aspect (emulation thread): each eye's
    /// own picture for a stereo core, else the shown part of the picture buffer for both.</summary>
    (uint[] Left, uint[] Right, int W, int H, double Aspect)? CardboardEyes()
    {
        if (!_core.IsLoaded) return null;
        if (_core is IStereoCore { StereoActive: true } s)
        {
            var o = UserDisplay.ForSystem(RunningSystem, s.EyeWidth, s.EyeHeight);
            double aspect = o.SourceWidth * DisplayGeometry.PixelAspect(o) / Math.Max(1, o.SourceHeight);
            int n = s.EyeWidth * s.EyeHeight;
            if (_cbLeft.Length < n) _cbLeft = new uint[n];
            if (_cbRight.Length < n) _cbRight = new uint[n];
            s.EyePicture(StereoEye.Left)[..n].CopyTo(_cbLeft);
            s.EyePicture(StereoEye.Right)[..n].CopyTo(_cbRight);
            return (_cbLeft, _cbRight, s.EyeWidth, s.EyeHeight, aspect);
        }
        var d = Display;
        int cw = Math.Max(1, d.CroppedWidth), ch = Math.Max(1, d.CroppedHeight), x0 = d.CropLeft, y0 = d.CropTop;
        if (x0 + cw > W || y0 + ch > H) return null;
        if (_cbLeft.Length < cw * ch) _cbLeft = new uint[cw * ch];
        uint* src = _pix; // R,G,B,A memory order: back to 0xAARRGGBB
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++) _cbLeft[y * cw + x] = Swap(src[(y0 + y) * W + x0 + x]);
        double shown = cw * DisplayGeometry.PixelAspect(d) / ch;
        if (AnaglyphShown) // a red / blue picture: each eye its colour's part, in grey (NesCore.Display.Anaglyph)
        {
            if (_anaLeft.Length < cw * ch) { _anaLeft = new uint[cw * ch]; _anaRight = new uint[cw * ch]; }
            Anaglyph.Split(_cbLeft.AsSpan(0, cw * ch), _anaLeft, _anaRight);
            return (_anaLeft, _anaRight, cw, ch, shown);
        }
        return (_cbLeft, _cbLeft, cw, ch, shown);
    }

    /// <summary>Draws the Cardboard view with GL (emulation thread, context current). False: the program could not be made.</summary>
    bool GlDrawCardboard(CardboardParams p, int sw, int sh)
    {
        if (_cbFailed) return false;
        if (_cbProgram == 0 && !CardboardInit()) { _cbFailed = true; return false; }
        GLES20.GlViewport(0, 0, sw, sh);
        GLES20.GlClearColor(0, 0, 0, 1);
        GLES20.GlClear(GLES20.GlColorBufferBit);
        if (CardboardEyes() is not { } eyes) return true;
        var geo = CardboardGeometry(p, sw, sh);
        int n = eyes.W * eyes.H;
        bool stereo = !ReferenceEquals(eyes.Left, eyes.Right);
        CardboardUpload(0, eyes.Left.AsSpan(0, n), eyes.W, eyes.H);
        if (stereo) CardboardUpload(1, eyes.Right.AsSpan(0, n), eyes.W, eyes.H);
        GLES20.GlUseProgram(_cbProgram);
        GLES20.GlDisable(GLES20.GlBlend);
        for (int e = 0; e < 2; e++)
        {
            var u = geo.Uniforms(e == 1, eyes.Aspect);
            GLES20.GlUniform4f(_cbLens, u[0], u[1], u[2], u[3]);
            GLES20.GlUniform4f(_cbScale, u[4], u[5], u[6], u[7]);
            GLES20.GlUniform4f(_cbK, u[8], u[9], u[10], u[11]);
            GLES20.GlUniform4f(_cbFov, u[12], u[13], u[14], u[15]);
            GLES20.GlUniform4f(_cbHalf, u[16], u[17], u[18], u[19]);
            GLES20.GlUniform4f(_cbBackground, 0.07f, 0.07f, 0.08f, 1);
            GLES20.GlActiveTexture(GLES20.GlTexture0);
            GLES20.GlBindTexture(GLES20.GlTexture2d, _cbTex[stereo ? e : 0]);
            GLES20.GlUniform1i(_cbSrc, 0);
            int x = e == 0 ? 0 : sw / 2, w = e == 0 ? sw / 2 : sw - sw / 2;
            GLES20.GlViewport(x, 0, w, sh);
            GLES20.GlDrawArrays(GLES20.GlTriangleStrip, 0, 4);
        }
        return true;
    }

    bool CardboardInit()
    {
        int vs = CompileShader(GLES20.GlVertexShader, CardboardDistortion.VertexShader, out var vlog);
        if (vs == 0) { Android.Util.Log.Warn("BeamRacer", "Cardboard vertex shader: " + vlog); return false; }
        int prog = LinkProgram(vs, CardboardDistortion.FragmentShader, out var err);
        GLES20.GlDeleteShader(vs);
        if (prog == 0) { Android.Util.Log.Warn("BeamRacer", "Cardboard program: " + err); return false; }
        _cbProgram = prog;
        _cbLens = GLES20.GlGetUniformLocation(prog, "uLens"); _cbScale = GLES20.GlGetUniformLocation(prog, "uScale");
        _cbK = GLES20.GlGetUniformLocation(prog, "uK"); _cbFov = GLES20.GlGetUniformLocation(prog, "uFov");
        _cbHalf = GLES20.GlGetUniformLocation(prog, "uHalf"); _cbBackground = GLES20.GlGetUniformLocation(prog, "uBackground");
        _cbSrc = GLES20.GlGetUniformLocation(prog, "uSrc");
        GLES20.GlGenTextures(2, _cbTex, 0);
        foreach (int t in _cbTex)
        {
            GLES20.GlBindTexture(GLES20.GlTexture2d, t);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMinFilter, GLES20.GlLinear);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMagFilter, GLES20.GlLinear);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapS, GLES20.GlClampToEdge);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapT, GLES20.GlClampToEdge);
        }
        _cbTexSize[0] = _cbTexSize[1] = default;
        return true;
    }

    /// <summary>Forgets the Cardboard program and textures (the GL context went away).</summary>
    void CardboardForget()
    {
        _cbProgram = 0; _cbTex[0] = _cbTex[1] = 0;
        _cbTexSize[0] = _cbTexSize[1] = default;
        _cbFailed = false;
    }

    void CardboardUpload(int i, ReadOnlySpan<uint> px, int w, int h)
    {
        int n = w * h;
        if (_cbBuf[i] == null || _cbBuf[i]!.Capacity() < n * 4)
        {
            _cbBuf[i] = ByteBuffer.AllocateDirect(n * 4)!;
            _cbBuf[i]!.Order(ByteOrder.NativeOrder()!);
        }
        var buf = _cbBuf[i]!;
        uint* d = (uint*)JNIEnv.GetDirectBufferAddress(buf.Handle);
        for (int k = 0; k < n; k++) d[k] = Swap(px[k]);
        int tw = _cbTexSize[i].W, th = _cbTexSize[i].H;
        GlUpload(_cbTex[i], ref tw, ref th, w, h, buf);
        _cbTexSize[i] = (tw, th);
    }

    /// <summary>The Cardboard view without GL (the Canvas renderer): drawn on the CPU at a quarter of the screen's pixels and
    /// scaled up (CardboardDistortion.Render).</summary>
    void CanvasDrawCardboard(Canvas c, CardboardParams p, int sw, int sh)
    {
        if (CardboardEyes() is not { } eyes) return;
        var geo = CardboardGeometry(p, sw, sh, 2);
        int w = geo.ScreenWidth, h = geo.ScreenHeight, n = eyes.W * eyes.H;
        if (_cbCpu.Length != w * h) _cbCpu = new int[w * h];
        geo.Render(eyes.Left.AsSpan(0, n), eyes.Right.AsSpan(0, n), eyes.W, eyes.H, eyes.Aspect, 0xFF121214,
            System.Runtime.InteropServices.MemoryMarshal.Cast<int, uint>(_cbCpu.AsSpan()));
        if (_cbBitmap == null || _cbBitmap.Width != w || _cbBitmap.Height != h)
        {
            _cbBitmap?.Recycle();
            _cbBitmap = Bitmap.CreateBitmap(w, h, Bitmap.Config.Argb8888!)!;
        }
        _cbBitmap.SetPixels(_cbCpu, 0, w, 0, 0, w, h); // Bitmap.SetPixels takes 0xAARRGGBB ints
        c.DrawBitmap(_cbBitmap, new Rect(0, 0, w, h), new Rect(0, 0, sw, sh), _cbPaint);
    }
}
