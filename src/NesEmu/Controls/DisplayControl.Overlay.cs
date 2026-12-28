using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using NesCore;
using NesCore.Display;
using NesCore.Scripting;

namespace NesEmu.Controls;

public sealed unsafe partial class DisplayControl
{
    // Lua overlay and the input display: rasterized by the shared core renderer at output resolution into a premultiplied bitmap,
    // then alpha-blended over the frame (so text stays crisp at any window size and looks identical to the Android build).
    uint[] _ovBuf = Array.Empty<uint>();
    Bitmap? _ovBmp;
    OverlayFrame? _ovFrame, _ovInput;
    int _ovW, _ovH, _ovKey;

    void DrawLuaOverlay(Graphics g, DisplayOptions o)
    {
        var frame = _host.Lua.Overlay;
        var input = _host.InputDisplay.Frame(_host.Core, o); // cached per input state: the same object while nothing changes
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w > 0 && h > 0) ScriptMargins.Report(OverlayView.From(o, w, h)); // gui.margin sizes
        if (frame.IsEmpty && input.IsEmpty) return;
        if (w <= 0 || h <= 0) return;
        int key = HashCode.Combine(o.Aspect, o.IntegerScaling, o.CropLeft, o.CropTop, o.CropRight, o.CropBottom, o.Rotation);
        if (!ReferenceEquals(frame, _ovFrame) || !ReferenceEquals(input, _ovInput) || w != _ovW || h != _ovH || key != _ovKey || _ovBmp == null)
        {
            if (_ovBuf.Length != w * h) _ovBuf = new uint[w * h];
            if (_ovBmp == null || _ovBmp.Width != w || _ovBmp.Height != h) { _ovBmp?.Dispose(); _ovBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb); }
            var view = OverlayView.From(o, w, h);
            OverlayRenderer.Render(frame, view, _ovBuf);
            OverlayRenderer.RenderOnto(input, view, _ovBuf);
            var bd = _ovBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try { fixed (uint* p = _ovBuf) Buffer.MemoryCopy(p, (void*)bd.Scan0, (long)w * h * 4, (long)w * h * 4); }
            finally { _ovBmp.UnlockBits(bd); }
            _ovFrame = frame; _ovInput = input; _ovW = w; _ovH = h; _ovKey = key;
        }
        g.CompositingMode = CompositingMode.SourceOver;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImageUnscaled(_ovBmp, 0, 0);
    }

    /// <summary>Burns the current Lua overlay into a captured frame. <paramref name="cropped"/>: the image is already cropped (filtered capture); otherwise it is the raw 256x240 frame, which is first enlarged 4x so the overlay text stays sharp.</summary>
    public uint[] ApplyOverlay(uint[] px, ref int w, ref int h, bool cropped)
    {
        var frame = _host.Lua.Overlay;
        if (frame.IsEmpty) return px;
        var o = View;
        int k = cropped ? 1 : 4;
        if (k > 1)
        {
            var big = new uint[w * k * h * k];
            for (int y = 0; y < h * k; y++)
                for (int x = 0; x < w * k; x++) big[y * w * k + x] = px[(y / k) * w + x / k];
            px = big; w *= k; h *= k;
        }
        var view = cropped
            ? new OverlayView(w, h, 0, 0, w, h, o.CropLeft, o.CropTop, o.CroppedWidth, o.CroppedHeight)
            : new OverlayView(w, h, 0, 0, w, h, 0, 0, Ppu.Width, Ppu.Height);
        var ov = new uint[w * h];
        OverlayRenderer.Render(frame, view, ov);
        OverlayRenderer.CompositeOnto(px, ov, w * h);
        return px;
    }
}
