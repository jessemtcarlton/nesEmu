using NesCore;
using NesCore.Display;
using NesCore.Scripting;

namespace NesEmu.Controls;

/// <summary>
/// Gathers what one Direct3D draw needs from the host (<see cref="GpuFrame"/>): the front picture or the HD pack's, the signal stage
/// decoded on the CPU, the TV frame made in the background, the slowdown mark, the Lua overlay with the input display at view
/// resolution, and the HUD from <see cref="Hud"/>. Both desktop apps' Direct3D views build their frames here, so they draw the
/// same picture. Not thread-safe: the owner calls <see cref="Build"/> from one thread at a time (the emulation thread, or the UI
/// thread for a capture under the renderer's lock).
/// </summary>
public sealed class GpuFrameBuilder
{
    readonly EmulatorHost _host;
    readonly GpuFrame _gf = new();
    readonly FrameFilter _filter = new();
    readonly ushort[] _idx = new ushort[Ppu.Width * Ppu.Height];
    uint[] _hd = [];
    OverlayFrame? _ovFrame, _ovInput;
    int _ovKey;

    public GpuFrameBuilder(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    /// <summary>TV frame images, generated in the background (a resize never waits for one; captures do, briefly).</summary>
    public TvFrameBaker Tv { get; } = new();

    /// <summary>Fills the frame's HUD image (<see cref="GpuFrame.Hud"/>, its size, place and changed flag), or clears it; called at
    /// the end of every <see cref="Build"/>. Null: no HUD.</summary>
    public Action<GpuFrame>? Hud { get; set; }

    /// <summary>Captures include the input display (selftest); the live view always shows it.</summary>
    public bool CaptureInputDisplay { get; set; }

    /// <summary>The overlay is drawn again at the next build (after a capture left it at another size).</summary>
    public void ForgetOverlay()
    {
        _gf.OverlayChanged = true;
        _ovFrame = _ovInput = null;
    }

    /// <summary>
    /// The frame for a <paramref name="viewW"/> x <paramref name="viewH"/> view with the drawn options <paramref name="o"/>.
    /// <paramref name="live"/>: for the screen (the slowdown mark, the gui.margin sizes, a TV frame only once it is ready);
    /// otherwise a capture (no mark, waits for the TV frame). The same <see cref="GpuFrame"/> is returned every time.
    /// </summary>
    public GpuFrame Build(DisplayOptions o, int viewW, int viewH, bool live = false)
    {
        ArgumentNullException.ThrowIfNull(o);
        var f = _gf;
        f.Options = o;
        bool ntsc = o.WantsNesIndices;
        if (_host.NesActive) _host.Nes.Ppu.CaptureIndices = ntsc || _host.VideoWantsIndices;
        int phase = 0;
        bool idxValid;
        lock (_host.FrontLock)
        {
            Buffer.BlockCopy(_host.Front, 0, f.Frame, 0, f.Frame.Length * 4);
            idxValid = ntsc && _host.FrontIdxValid;
            if (idxValid) { Buffer.BlockCopy(_host.FrontIdx, 0, _idx, 0, _idx.Length * 2); phase = _host.FrontPhase; }
            _filter.Frame = _host.FrontFrameNumber;
            if (_host.HdShownWith(o))
            {
                int n = _host.HdW * _host.HdH;
                if (_hd.Length != n) _hd = new uint[n];
                Buffer.BlockCopy(_host.HdFront, 0, _hd, 0, n * 4);
                f.HdW = _host.HdW; f.HdH = _host.HdH; f.HdScale = _host.HdScale;
            }
            else f.HdScale = 0;
        }
        f.Hd = f.HdScale == 0 ? null : _hd;
        // the signal stage on the CPU (not for an HD picture); the shaders draw the screen stage over it and turn it
        f.Signal = null;
        _filter.Timing = _host.SignalTiming;
        if (f.Hd == null && _filter.RenderSignal(o, f.Frame, idxValid ? _idx : null, phase))
        {
            f.Signal = _filter.Signal; f.SignalW = _filter.SignalWidth; f.SignalH = _filter.SignalHeight;
        }

        // TV frame around the picture (CRT filter), generated in the background when the style, view size or layout changes:
        // the view shows the picture without it until it is ready (a capture waits for it)
        var tvImg = viewW <= 0 || viewH <= 0 ? null : live ? Tv.Get(o, viewW, viewH) : Tv.GetOrWait(o, viewW, viewH, 10000);
        if (tvImg != null)
        {
            f.TvFrame = tvImg.Pixels; f.TvFrameW = tvImg.Width; f.TvFrameH = tvImg.Height; f.TvFrameVersion = tvImg.Version;
        }
        else f.TvFrame = null;

        // slowdown indicator (on screen only, never in captures); with a TV frame it is drawn over the glass, inside the screen
        f.Alert = default;
        if (live && _host.AlertActive && f.TvFrame != null) f.Alert = Tv.Layout.AlertRect(SlowdownMark.Size, DisplayGeometry.ScreenRows(o));
        else if (live && _host.AlertActive)
        {
            if (f.Hd != null) SlowdownMark.Paint(f.Hd, f.HdW, f.HdH, o);
            else if (f.Signal != null) SlowdownMark.Paint(f.Signal, f.SignalW, f.SignalH, o);
            else SlowdownMark.Paint(f.Frame, Ppu.Width, Ppu.Height, o);
        }

        // Lua overlay and the input display at view resolution (re-rasterized only when the script drew something new, the input
        // shown changed or the view changed; the input display is the same object while the input is). Screenshots leave the
        // input display out, like the HUD.
        var lua = _host.Lua.Overlay;
        if (live && viewW > 0 && viewH > 0) ScriptMargins.Report(OverlayView.From(o, viewW, viewH)); // gui.margin sizes
        var input = live || CaptureInputDisplay ? _host.InputDisplay.Frame(_host.Core, o) : OverlayFrame.Empty;
        if ((lua.IsEmpty && input.IsEmpty) || viewW <= 0 || viewH <= 0) { f.Overlay = null; _ovFrame = _ovInput = null; }
        else
        {
            int key = HashCode.Combine(o.Aspect, o.IntegerScaling, o.CropLeft, o.CropTop, o.CropRight, o.CropBottom, o.ActiveTvFrame, o.Rotation);
            if (!ReferenceEquals(lua, _ovFrame) || !ReferenceEquals(input, _ovInput) || f.OverlayW != viewW || f.OverlayH != viewH || key != _ovKey || f.Overlay == null)
            {
                if (f.Overlay == null || f.Overlay.Length != viewW * viewH) f.Overlay = new uint[viewW * viewH];
                else Array.Clear(f.Overlay);
                var view = OverlayView.From(o, viewW, viewH);
                OverlayRenderer.Render(lua, view, f.Overlay);
                OverlayRenderer.RenderOnto(input, view, f.Overlay);
                f.OverlayW = viewW; f.OverlayH = viewH; f.OverlayChanged = true;
                _ovFrame = lua; _ovInput = input; _ovKey = key;
            }
        }

        // FPS counter, achievement lines and the on-screen display: drawn by the app (its own text drawing)
        if (Hud != null) Hud(f);
        else f.Hud = null;
        return f;
    }
}
