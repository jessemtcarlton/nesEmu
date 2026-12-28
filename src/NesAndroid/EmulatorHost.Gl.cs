using System.Diagnostics;
using Android.Opengl;
using Android.Views;
using NesCore.Display;
using NesCore.Scripting;

namespace NesAndroid;

/// <summary>
/// OpenGL ES 3.0 renderer for the game surface: EGL on the SurfaceView's surface, owned by the emulation thread (which already
/// does all drawing), the frame / NTSC image / Lua overlay uploaded as textures and drawn with the filter shaders shared with
/// the desktop renderer (NesCore/Display/Shaders, GLSL ES flavour). Any EGL / shader failure falls back to the Canvas path.
/// </summary>
public sealed unsafe partial class EmulatorHost
{
    /// <summary>Draw with OpenGL ES (default) instead of the Canvas renderer. Set from the UI thread.</summary>
    public volatile bool UseGl = true;
    /// <summary>Set when GL could not start (reason); the Canvas renderer is used until the next surface.</summary>
    public volatile string? GlError;
    public bool GlActive => _glSurface != null;

    EGLDisplay? _eglDisplay;
    EGLContext? _eglContext;
    EGLConfig? _eglConfig;
    EGLSurface? _glSurface;
    ISurfaceHolder? _glHolder;
    bool _glFailed;
    readonly Dictionary<int, GlProgram> _glPrograms = new();
    int _texFrame, _texNtsc, _texOverlay, _vao;
    /// <summary>The frame as an sRGB texture for the CRT filter (the GPU converts to linear light on fetch, which the shader
    /// otherwise does with three pow() per texel, 31 texels per pixel); 0 when the device can't compile that variant.</summary>
    int _texFrameSrgb;
    /// <summary>Program id of the CRT filter reading <see cref="_texFrameSrgb"/>.</summary>
    const int CrtSrgbProgram = 100;
    int _ntscTexW, _ntscTexH, _ovTexW, _ovTexH;
    OverlayFrame? _glOvFrame, _glOvInput;
    int _glOvKey;
    readonly float[] _glParams = new float[ShaderSources.ParamCount];
    // set by SurfaceDestroyed (UI thread): the emulation thread must let go of the surface before the callback returns
    volatile bool _glReleaseReq;
    readonly ManualResetEventSlim _glReleased = new(true);

    sealed class GlProgram { public int Id, SrcRect, TexSize, OutSize, Params, Orient, Src; }

    /// <summary>UI thread, from SurfaceDestroyed: makes the emulation thread drop the EGL surface (waits up to 1 s).</summary>
    void GlSurfaceGone()
    {
        if (_glSurface == null) return;
        _glReleased.Reset();
        _glReleaseReq = true;
        if (_thread == null || !_thread.IsAlive) { GlReleaseSurface(); return; }
        _glReleased.Wait(1000);
    }

    /// <summary>Emulation thread: honours a pending release request (call at the top of every loop iteration).</summary>
    void GlServiceRelease()
    {
        if (!_glReleaseReq) return;
        GlReleaseSurface();
    }

    void GlReleaseSurface()
    {
        try
        {
            if (_eglDisplay != null && _glSurface != null)
            {
                EGL14.EglMakeCurrent(_eglDisplay, EGL14.EglNoSurface, EGL14.EglNoSurface, _eglContext ?? EGL14.EglNoContext);
                EGL14.EglDestroySurface(_eglDisplay, _glSurface);
            }
        }
        catch { }
        _glSurface = null; _glHolder = null;
        _glReleaseReq = false;
        _glReleased.Set();
    }

    /// <summary>Tears GL down completely (emulation thread, on exit or after an error).</summary>
    void GlShutdown()
    {
        GlReleaseSurface();
        try
        {
            if (_eglDisplay != null)
            {
                EGL14.EglMakeCurrent(_eglDisplay, EGL14.EglNoSurface, EGL14.EglNoSurface, EGL14.EglNoContext);
                if (_eglContext != null) EGL14.EglDestroyContext(_eglDisplay, _eglContext);
                EGL14.EglTerminate(_eglDisplay);
            }
        }
        catch { }
        _eglContext = null; _eglDisplay = null; _glPrograms.Clear();
        _texFrame = _texNtsc = _texOverlay = _vao = _texHd = _texFrameSrgb = 0;
        CardboardForget(); // EmulatorHost.Stereo.cs
        GlTvForget();
        _ntscTexW = _ntscTexH = _ovTexW = _ovTexH = 0;
        _glOvFrame = _glOvInput = null;
    }

    void GlFail(string why)
    {
        GlError = why;
        _glFailed = true;
        Android.Util.Log.Warn("BeamRacer", "OpenGL ES renderer off: " + why);
        GlShutdown();
    }

    /// <summary>Makes sure context + window surface exist for this holder. False = use the Canvas path.</summary>
    bool GlEnsure(ISurfaceHolder h)
    {
        if (_glFailed) return false;
        if (_glSurface != null && ReferenceEquals(h, _glHolder)) return true;
        try
        {
            if (_eglDisplay == null)
            {
                _eglDisplay = EGL14.EglGetDisplay(EGL14.EglDefaultDisplay);
                var ver = new int[2];
                if (_eglDisplay == null || !EGL14.EglInitialize(_eglDisplay, ver, 0, ver, 1)) { GlFail("eglInitialize failed"); return false; }
                int[] attribs = { EGL14.EglRenderableType, EGLExt.EglOpenglEs3BitKhr, EGL14.EglRedSize, 8, EGL14.EglGreenSize, 8, EGL14.EglBlueSize, 8,
                                  EGL14.EglSurfaceType, EGL14.EglWindowBit, EGL14.EglNone };
                var configs = new EGLConfig[1];
                var num = new int[1];
                if (!EGL14.EglChooseConfig(_eglDisplay, attribs, 0, configs, 0, 1, num, 0) || num[0] < 1) { GlFail("no OpenGL ES 3 config"); return false; }
                _eglConfig = configs[0];
                _eglContext = EGL14.EglCreateContext(_eglDisplay, _eglConfig, EGL14.EglNoContext, new[] { EGL14.EglContextClientVersion, 3, EGL14.EglNone }, 0);
                if (_eglContext == null || _eglContext == EGL14.EglNoContext) { GlFail("eglCreateContext (ES 3) failed"); return false; }
            }
            if (_glSurface != null) GlReleaseSurface();
            var surf = EGL14.EglCreateWindowSurface(_eglDisplay, _eglConfig, h.Surface, new[] { EGL14.EglNone }, 0);
            if (surf == null || surf == EGL14.EglNoSurface) { GlError = "eglCreateWindowSurface failed"; return false; } // Canvas may still work
            if (!EGL14.EglMakeCurrent(_eglDisplay, surf, surf, _eglContext)) { EGL14.EglDestroySurface(_eglDisplay, surf); GlFail("eglMakeCurrent failed"); return false; }
            _glSurface = surf; _glHolder = h;
            EGL14.EglSwapInterval(_eglDisplay, 1);
            if (_glPrograms.Count == 0 && !GlInitResources()) return false;
            GlError = null;
            return true;
        }
        catch (Exception ex) { GlFail(ex.Message); return false; }
    }

    static int CompileShader(int type, string src, out string? log)
    {
        int s = GLES20.GlCreateShader(type);
        GLES20.GlShaderSource(s, src);
        GLES20.GlCompileShader(s);
        var ok = new int[1];
        GLES20.GlGetShaderiv(s, GLES20.GlCompileStatus, ok, 0);
        log = ok[0] == 0 ? GLES20.GlGetShaderInfoLog(s) : null;
        if (ok[0] == 0) { GLES20.GlDeleteShader(s); return 0; }
        return s;
    }

    /// <summary>Compiles <paramref name="fragment"/> and links it with <paramref name="vs"/>; 0 (and why) when that fails.</summary>
    static int LinkProgram(int vs, string fragment, out string? error)
    {
        error = null;
        int fs = CompileShader(GLES20.GlFragmentShader, fragment, out var flog);
        if (fs == 0) { error = "fragment shader: " + flog; return 0; }
        int prog = GLES20.GlCreateProgram();
        GLES20.GlAttachShader(prog, vs);
        GLES20.GlAttachShader(prog, fs);
        GLES20.GlLinkProgram(prog);
        GLES20.GlDeleteShader(fs);
        var ok = new int[1];
        GLES20.GlGetProgramiv(prog, GLES20.GlLinkStatus, ok, 0);
        if (ok[0] != 0) return prog;
        error = "link: " + GLES20.GlGetProgramInfoLog(prog);
        GLES20.GlDeleteProgram(prog);
        return 0;
    }

    static int LinkProgram(int vs, string fragment) => LinkProgram(vs, fragment, out _);

    static GlProgram ProgramInfo(int prog) => new()
    {
        Id = prog,
        SrcRect = GLES20.GlGetUniformLocation(prog, "uSrcRect"), TexSize = GLES20.GlGetUniformLocation(prog, "uTexSize"),
        OutSize = GLES20.GlGetUniformLocation(prog, "uOutSize"), Params = GLES20.GlGetUniformLocation(prog, "uParams"),
        Orient = GLES20.GlGetUniformLocation(prog, "uOrient"),
        Src = GLES20.GlGetUniformLocation(prog, "uSrc"),
    };

    bool GlInitResources()
    {
        int vs = CompileShader(GLES20.GlVertexShader, ShaderSources.GlslVertex, out var vlog);
        if (vs == 0) { GlFail("vertex shader: " + vlog); return false; }
        foreach (int p in ShaderSources.AllPrograms)
        {
            int prog = LinkProgram(vs, ShaderSources.GlslFragment(p), out var err);
            if (prog == 0) { GlFail($"program {p}: {err}"); return false; }
            _glPrograms[p] = ProgramInfo(prog);
        }
        int srgbProg = LinkProgram(vs, ShaderSources.GlslFragment((int)FilterMode.Crt, srgbTexture: true));
        if (srgbProg != 0) _glPrograms[CrtSrgbProgram] = ProgramInfo(srgbProg);
        GLES20.GlDeleteShader(vs);
        var ids = new int[3];
        GLES20.GlGenTextures(3, ids, 0);
        _texFrame = ids[0]; _texNtsc = ids[1]; _texOverlay = ids[2];
        foreach (int t in ids)
        {
            GLES20.GlBindTexture(GLES20.GlTexture2d, t);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMinFilter, GLES20.GlLinear);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMagFilter, GLES20.GlLinear);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapS, GLES20.GlClampToEdge);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapT, GLES20.GlClampToEdge);
        }
        GLES20.GlBindTexture(GLES20.GlTexture2d, _texFrame);
        GLES20.GlTexImage2D(GLES20.GlTexture2d, 0, GLES20.GlRgba, W, H, 0, GLES20.GlRgba, GLES20.GlUnsignedByte, null);
        if (srgbProg != 0)
        {
            var sid = new int[1];
            GLES20.GlGenTextures(1, sid, 0);
            _texFrameSrgb = sid[0];
            GLES20.GlBindTexture(GLES20.GlTexture2d, _texFrameSrgb);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMinFilter, GLES20.GlNearest);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureMagFilter, GLES20.GlNearest);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapS, GLES20.GlClampToEdge);
            GLES20.GlTexParameteri(GLES20.GlTexture2d, GLES20.GlTextureWrapT, GLES20.GlClampToEdge);
            GLES20.GlTexImage2D(GLES20.GlTexture2d, 0, GLES30.GlSrgb8Alpha8, W, H, 0, GLES20.GlRgba, GLES20.GlUnsignedByte, null);
            if (GLES20.GlGetError() != GLES20.GlNoError) { _glPrograms.Remove(CrtSrgbProgram); _texFrameSrgb = 0; }
        }
        Android.Util.Log.Info("BeamRacer", "CRT sRGB texture path: " + (_texFrameSrgb != 0 ? "on" : "off (the CRT shader converts to linear itself)"));
        var vao = new int[1];
        GLES30.GlGenVertexArrays(1, vao, 0);
        _vao = vao[0];
        GLES20.GlPixelStorei(GLES20.GlUnpackAlignment, 4);
        return true;
    }

    void GlUpload(int tex, ref int curW, ref int curH, int w, int h, Java.Nio.ByteBuffer buf)
    {
        GLES20.GlBindTexture(GLES20.GlTexture2d, tex);
        buf.Rewind();
        if (curW != w || curH != h)
        {
            GLES20.GlTexImage2D(GLES20.GlTexture2d, 0, GLES20.GlRgba, w, h, 0, GLES20.GlRgba, GLES20.GlUnsignedByte, buf);
            curW = w; curH = h;
        }
        else GLES20.GlTexSubImage2D(GLES20.GlTexture2d, 0, 0, 0, w, h, GLES20.GlRgba, GLES20.GlUnsignedByte, buf);
    }

    void GlDraw(int program, int tex, int vx, int vy, int vw, int vh, int surfH)
    {
        var p = _glPrograms[program];
        GLES20.GlUseProgram(p.Id);
        var u = _glParams;
        GLES20.GlUniform4f(p.SrcRect, u[0], u[1], u[2], u[3]);
        GLES20.GlUniform4f(p.TexSize, u[4], u[5], u[6], u[7]);
        GLES20.GlUniform4f(p.OutSize, u[8], u[9], u[10], u[11]);
        GLES20.GlUniform4f(p.Params, u[12], u[13], u[14], u[15]);
        GLES20.GlUniform4f(p.Orient, u[16], u[17], u[18], u[19]); // (-1 when a program does not use it: ignored)
        GLES20.GlActiveTexture(GLES20.GlTexture0);
        GLES20.GlBindTexture(GLES20.GlTexture2d, tex);
        GLES20.GlUniform1i(p.Src, 0);
        GLES20.GlViewport(vx, surfH - (vy + vh), vw, vh); // GL's origin is bottom-left
        GLES20.GlDrawArrays(GLES20.GlTriangleStrip, 0, 4);
    }

    /// <summary>The CRT picture is drawn curved by the GL renderer (pointer mapping must follow).</summary>
    bool CrtWarpActive => GlActive && Display.Filter == FilterMode.Crt && Display.CrtCurvature;

    /// <summary>Draws the current frame with GL and swaps (emulation thread). False = GL unavailable, use the Canvas path.</summary>
    bool GlPresent(ISurfaceHolder h, int sw, int sh)
    {
        if (!UseGl || _glFailed)
        {
            if (_glSurface != null) GlReleaseSurface(); // let the Canvas connect to the surface
            return false;
        }
        if (!GlEnsure(h)) return false;
        try
        {
            GLES30.GlBindVertexArray(_vao);
            if (Cardboard is not { } cardboard || !GlDrawCardboard(cardboard, sw, sh)) // the Cardboard view (EmulatorHost.Stereo.cs)
                GlDrawGame(sw, sh);
            _swapStart = Stopwatch.GetTimestamp();
            bool swapped = EGL14.EglSwapBuffers(_eglDisplay, _glSurface);
            _swapEnd = Stopwatch.GetTimestamp();
            if (!swapped)
            {
                int err = EGL14.EglGetError();
                // the surface went away under us (EGL_BAD_SURFACE / BAD_NATIVE_WINDOW): drop it; the next surface gets a new one
                GlReleaseSurface();
                if (err == EGL14.EglContextLost) GlShutdown();
            }
            return true;
        }
        catch (Exception ex) { GlFail(ex.Message); return false; }
    }

    /// <summary>The game picture with its filter, TV frame and overlays (GlPresent's normal view).</summary>
    void GlDrawGame(int sw, int sh)
    {
        var o = Display;
        GLES20.GlViewport(0, 0, sw, sh);
        GLES20.GlClearColor(0, 0, 0, 1);
        GLES20.GlClear(GLES20.GlColorBufferBit);
        GLES20.GlDisable(GLES20.GlBlend);
        var d = DisplayGeometry.ComputeDestRect(o, sw, sh);
        if (d.W > 0 && d.H > 0)
        {
            bool curved = o.Filter == FilterMode.Crt && o.CrtCurvature;
            if (GlDrawHd(o, d, sh)) { } // HD pack picture (EmulatorHost.HdPack.cs)
            else if (o.SignalActive && _ntscValid && _ntscBuf != null)
            {
                // the signal stage's picture (decoded on the CPU) through the screen stage: one scanline per console line
                GlUpload(_texNtsc, ref _ntscTexW, ref _ntscTexH, _ntscW, _ntscH, _ntscBuf);
                GlMarkAlert(o, _ntscW, _ntscH, o.CropLeft, o.CropTop, _ntscW / (double)o.CroppedWidth, _ntscH / (double)o.CroppedHeight); // EmulatorHost.Slowdown.cs
                ShaderSources.FilterParams(_glParams, o, _ntscW, _ntscH, 0, 0, _ntscW, _ntscH, d.W, d.H, curved);
                ShaderSources.SignalTexels(_glParams, _ntscW / (float)Math.Max(1, o.CroppedWidth), _ntscH / (float)Math.Max(1, o.CroppedHeight));
                GlDraw(ShaderSources.ScreenProgram(o), _texNtsc, d.X, d.Y, d.W, d.H, sh);
            }
            else
            {
                int fw = W, fh = H;
                bool srgb = o.Filter == FilterMode.Crt && _texFrameSrgb != 0; // CRT: the GPU decodes sRGB for the shader
                int tex = srgb ? _texFrameSrgb : _texFrame;
                GlUpload(tex, ref fw, ref fh, W, H, _pixBuf!);
                GlMarkAlert(o, W, H, 0, 0, 1, 1); // slowdown indicator (EmulatorHost.Slowdown.cs)
                int prog = srgb ? CrtSrgbProgram : o.Filter == FilterMode.Ntsc ? (int)FilterMode.SharpBilinear : (int)o.Filter;
                ShaderSources.FilterParams(_glParams, o, W, H, o.CropLeft, o.CropTop, o.CroppedWidth, o.CroppedHeight, d.W, d.H, curved);
                GlDraw(prog, tex, d.X, d.Y, d.W, d.H, sh);
            }
            GlDrawTvFrame(o, sw, sh); // TV set around the CRT picture (EmulatorHost.TvFrame.cs)
            GlAlertOverTvFrame(o, sh); // slowdown indicator on the TV glass (EmulatorHost.Slowdown.cs)
            GlDrawLuaOverlay(o, sw, sh, d, curved);
        }
    }

    void GlDrawLuaOverlay(DisplayOptions o, int sw, int sh, IntRect d, bool curved)
    {
        var frame = Lua.Overlay;
        var input = InputDisplay.Frame(_core, o); // the input display, drawn like a script's overlay (cached per input state)
        if (sw > 0 && sh > 0) ScriptMargins.Report(OverlayView.From(o, sw, sh)); // gui.margin sizes
        if (frame.IsEmpty && input.IsEmpty) return;
        int key = HashCode.Combine(o.Aspect, o.IntegerScaling, o.CropLeft, o.CropTop, o.CropRight, o.CropBottom, o.ActiveTvFrame, o.Rotation);
        if (!ReferenceEquals(frame, _glOvFrame) || !ReferenceEquals(input, _glOvInput) || sw != _luaW || sh != _luaH || key != _glOvKey || _luaBuf == null)
        {
            if (_luaBuf == null || _luaW != sw || _luaH != sh)
            {
                _luaBuf = Java.Nio.ByteBuffer.AllocateDirect(sw * sh * 4)!;
                _luaBuf.Order(Java.Nio.ByteOrder.NativeOrder()!);
                _luaPix = (uint*)Android.Runtime.JNIEnv.GetDirectBufferAddress(_luaBuf.Handle);
                _luaTmp = new uint[sw * sh];
                _luaW = sw; _luaH = sh;
                _luaBmp?.Recycle(); _luaBmp = null; _luaFrame = null; // the Canvas path rebuilds its bitmap if it comes back
            }
            var view = OverlayView.From(o, sw, sh);
            OverlayRenderer.Render(frame, view, _luaTmp);
            OverlayRenderer.RenderOnto(input, view, _luaTmp);
            uint* dp = _luaPix;
            fixed (uint* s = _luaTmp)
                for (int i = 0; i < _luaTmp.Length; i++) { uint v = s[i]; dp[i] = (v & 0xFF00FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu); }
            GlUpload(_texOverlay, ref _ovTexW, ref _ovTexH, sw, sh, _luaBuf);
            _glOvFrame = frame; _glOvInput = input; _glOvKey = key;
        }
        var u = _glParams;
        Array.Clear(u);
        u[0] = d.X; u[1] = d.Y; u[2] = d.W; u[3] = d.H;
        u[4] = sw; u[5] = sh; u[6] = 1f / sw; u[7] = 1f / sh;
        u[8] = sw; u[9] = sh; u[10] = 1f / sw; u[11] = 1f / sh;
        u[13] = curved ? 1 : 0;
        ShaderSources.OverlayOrient(u, o);
        GLES20.GlEnable(GLES20.GlBlend);
        GLES20.GlBlendFunc(GLES20.GlOne, GLES20.GlOneMinusSrcAlpha);
        GlDraw(ShaderSources.Overlay, _texOverlay, 0, 0, sw, sh, sh);
        GLES20.GlDisable(GLES20.GlBlend);
    }
}
