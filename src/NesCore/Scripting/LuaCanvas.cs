namespace NesCore.Scripting;

/// <summary>
/// A script's drawing surface outside the game picture (gui.createcanvas / gui.canvas). Retained like BizHawk's LuaCanvas:
/// drawing stays until Clear(). Commands are queued on the emulation thread and rasterized at canvas resolution (small, cheap)
/// by the shared <see cref="OverlayRenderer"/> when the script calls Refresh() or at the end of the frame; the finished picture
/// is published under a lock for the UI thread (<see cref="CopyTo"/>), which only scales it to its window.
/// </summary>
public sealed class LuaCanvas
{
    public const int MaxSize = 2048;
    /// <summary>Pending commands are rasterized early above this count (a script drawing a lot without Refresh).</summary>
    internal const int FlushAt = 8192;

    public readonly int Id;
    public readonly int Width, Height;
    volatile string _title;
    public string Title => _title;
    /// <summary>Requested window position in screen pixels (BizHawk createcanvas(w, h, x, y) / SetLocation), or int.MinValue.</summary>
    public volatile int LocationX = int.MinValue, LocationY = int.MinValue;
    /// <summary>Set when the script stops or calls close(): the frontend closes its window.</summary>
    public volatile bool Closed;
    /// <summary>Mouse position over the canvas in canvas pixels (set by the frontend; -1 = outside) and buttons (bit 0 left, 1 right, 2 middle).</summary>
    public volatile int MouseX = -1, MouseY = -1, MouseButtons;

    readonly uint[] _work, _shown;
    readonly object _sync = new();
    int _version;
    bool _dirty;
    internal readonly OverlayBuilder Pending = new();
    readonly OverlayView _view;

    internal LuaCanvas(int id, int w, int h, string title)
    {
        Id = id; Width = w; Height = h; _title = title;
        _work = new uint[w * h];
        _shown = new uint[w * h];
        _view = new OverlayView(w, h, 0, 0, w, h, 0, 0, w, h);
        Array.Fill(_work, 0xFF000000u);
        _dirty = true;
    }

    /// <summary>Increments whenever a new picture is published.</summary>
    public int Version => Volatile.Read(ref _version);

    internal void SetTitle(string t) => _title = t;

    /// <summary>Discards queued drawing and fills the canvas (alpha is applied over black: the canvas is opaque).</summary>
    internal void Clear(uint color)
    {
        Pending.Clear();
        uint a = color >> 24;
        uint r = ((color >> 16) & 255) * a / 255, g = ((color >> 8) & 255) * a / 255, b = (color & 255) * a / 255;
        Array.Fill(_work, 0xFF000000u | (r << 16) | (g << 8) | b);
        _dirty = true;
    }

    /// <summary>Rasterizes queued commands into the working picture (not yet visible).</summary>
    internal void RenderPending()
    {
        if (Pending.Count == 0) return;
        OverlayRenderer.RenderOnto(Pending.Snapshot(0), _view, _work);
        Pending.Clear();
        _dirty = true;
    }

    /// <summary>Rasterizes queued commands and publishes the picture when anything changed.</summary>
    internal void Flush()
    {
        RenderPending();
        if (!_dirty) return;
        lock (_sync) Array.Copy(_work, _shown, _work.Length);
        _dirty = false;
        Interlocked.Increment(ref _version);
    }

    /// <summary>Copies the published picture (opaque 0xFFRRGGBB, Width x Height) into <paramref name="dst"/>; returns its version. Any thread.</summary>
    public int CopyTo(uint[] dst)
    {
        lock (_sync)
        {
            Array.Copy(_shown, dst, Math.Min(dst.Length, _shown.Length));
            return _version;
        }
    }

    /// <summary>A copy of the published picture.</summary>
    public uint[] Snapshot()
    {
        var a = new uint[Width * Height];
        CopyTo(a);
        return a;
    }
}
