using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Direct3D 11 game view on Windows (Settings > Video output > Direct3D 11 game view, on by default): the Windows app's
// renderer on a native window over the game view (Platform/D3DSurface.cs, Platform/D3DView.cs), with its shaders, HDR output and
// vsync-locked presents. A native window hides whatever Avalonia draws beneath it, so while it shows, this control draws nothing
// of the picture: the TV frame, the slowdown mark, the Lua overlay and the input display are drawn by Direct3D from the shared
// GpuFrameBuilder, and the HUD is drawn here as Avalonia text into an image Direct3D blends on top. Linux and macOS, the
// headless selftest (no native windows), the setting off and a Direct3D failure all draw with Skia as before.
sealed partial class GameView
{
    D3DSurface? _surface;
    D3DView? _d3d;
    string _d3dFailure = "";
    string _hudKey = "";

    /// <summary>The native control to put over this view (Windows; null elsewhere).</summary>
    public Control? Surface => _surface;

    /// <summary>Raised (UI thread) when the renderer changed: Direct3D started, failed or stopped; the text says which.</summary>
    public event Action<string>? RendererChanged;

    void InitD3D()
    {
        if (!OperatingSystem.IsWindows()) return;
        _surface = new D3DSurface { IsVisible = false };
        _surface.Created += _ => StartD3D();
        _surface.Destroying += StopD3D;
    }

    /// <summary>The Direct3D view is asked for: Windows, the setting on, and it has not failed since it was last asked for.</summary>
    [System.Runtime.Versioning.SupportedOSPlatformGuard("windows")]
    public bool D3DWanted => OperatingSystem.IsWindows() && _session.Settings.Direct3DView && _d3dFailure.Length == 0;

    /// <summary>Direct3D draws the game now (its window shows over the view).</summary>
    [System.Runtime.Versioning.SupportedOSPlatformGuard("windows")]
    public bool D3DShown => OperatingSystem.IsWindows() && _d3d is { Shown: true };

    /// <summary>The Direct3D view, while it runs: the host's presenter (vsync-locked pacing), null otherwise.</summary>
    public IFramePresenter? D3DPresenter => OperatingSystem.IsWindows() ? _d3d : null;

    /// <summary>Why the Direct3D view stopped or could not start ("" when it did not).</summary>
    public string D3DFailure => _d3dFailure;

    /// <summary>What draws the game: "Direct3D 11 (adapter)", "GPU shaders (Skia)" or "CPU filters".</summary>
    public string RendererName => OperatingSystem.IsWindows() && _d3d != null ? _d3d.Name : UsesGpu ? "GPU shaders (Skia)" : "CPU filters";

    /// <summary>The Direct3D view (selftest).</summary>
    internal D3DView? D3D => OperatingSystem.IsWindows() ? _d3d : null;

    /// <summary>
    /// UI thread, every tick of the window's timer and after a settings change: the native window shows while Direct3D is asked
    /// for and a game's picture is shown; the renderer starts on it (or stops) as the setting asks; the drawn options and the HUD
    /// follow.
    /// </summary>
    public void SyncSurface()
    {
        if (!OperatingSystem.IsWindows() || _surface == null) return;
        bool wanted = D3DWanted;
        if (!wanted && _d3d != null) StopD3D();
        else if (wanted && _d3d == null && _surface.Window != null) StartD3D();
        bool show = wanted && IsVisible && _session.Host.IsLoaded;
        if (_surface.IsVisible != show) _surface.IsVisible = show;
        if (_d3d == null) return;
        _d3d.Shown = show && _surface.Window != null;
        _d3d.SetOptions(_session.View);
        if (_d3d.Shown) UpdateD3DHud();
    }

    /// <summary>The setting was turned on again: a failed start may be tried once more.</summary>
    public void RetryD3D() => _d3dFailure = "";

    void StartD3D()
    {
        if (!OperatingSystem.IsWindows() || _d3d != null || !D3DWanted || _surface?.Window is not { } win) return;
        var (w, h) = win.ClientSize;
        var view = D3DView.TryCreate(_session.Host, win.Handle, _session.View, w, h, out string? error);
        if (view == null)
        {
            Fail("Direct3D 11 could not start (" + error + ")");
            return;
        }
        _d3d = view;
        win.Resized += view.Resize;
        win.Exposed += view.Invalidate;
        view.Failed += why => Dispatcher.UIThread.Post(() => { if (_d3d == view) Fail(why); });
        view.SetHdrOptions(_session.Settings.HdrOutput, _session.Settings.HdrWhiteNits);
        _hudKey = "";
        RendererChanged?.Invoke("Renderer: " + view.Name);
    }

    void StopD3D()
    {
        if (!OperatingSystem.IsWindows() || _d3d == null) return;
        var view = _d3d;
        _d3d = null;
        if (_session.Host.Presenter == view) _session.Host.Presenter = null;
        if (_surface?.Window is { } win) { win.Resized -= view.Resize; win.Exposed -= view.Invalidate; }
        view.Dispose(); // waits for a draw in progress
        InvalidateVisual(); // Skia draws the picture again
    }

    /// <summary>The Direct3D view failed: Skia draws the game from now on (until the setting is turned off and on again).</summary>
    void Fail(string why)
    {
        _d3dFailure = why;
        StopD3D();
        if (_surface != null) _surface.IsVisible = false;
        RendererChanged?.Invoke(why + " - Skia draws the game");
    }

    /// <summary>Stops the Direct3D view for good (the window closes).</summary>
    public void ShutdownD3D() => StopD3D();

    /// <summary>UI thread, a few times a second: the monitor's refresh, the window minimized, a display or brightness change for HDR.</summary>
    public void FollowD3D(bool minimized)
    {
        if (!OperatingSystem.IsWindows() || _d3d == null) return;
        _d3d.Follow(minimized);
    }

    /// <summary>Settings.HdrOutput or Settings.HdrWhiteNits changed.</summary>
    public void ApplyHdrSettings()
    {
        if (!OperatingSystem.IsWindows() || _d3d == null) return;
        _d3d.SetHdrOptions(_session.Settings.HdrOutput, _session.Settings.HdrWhiteNits);
    }

    /// <summary>The HDR line for the Settings window.</summary>
    public string HdrStatus => !OperatingSystem.IsWindows() ? "HDR: Windows only" : _d3d != null ? _d3d.HdrStatus : "HDR: needs the Direct3D 11 game view";

    /// <summary>The HUD lines drawn again when they changed, into the image Direct3D blends over the picture.</summary>
    void UpdateD3DHud()
    {
        if (!OperatingSystem.IsWindows() || _d3d == null) return;
        var lines = HudLines();
        string key = string.Join('\n', lines.Select(l => l.Text + '\u0001' + (int)l.Color));
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        key += "\u0002" + scale;
        if (key == _hudKey) return;
        _hudKey = key;
        _d3d.SetHud(lines.Count == 0 ? null : HudImage(lines, scale));
    }

    /// <summary>The HUD lines as Avalonia draws them on the Skia path, at <paramref name="scale"/> device pixels per unit, as a
    /// premultiplied image for the Direct3D view (drawn at its top left).</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static unsafe D3DView.HudImage HudImage(List<HudLine> lines, double scale)
    {
        var size = LayOutHud(null, lines);
        int pw = Math.Max(1, (int)Math.Ceiling(size.Width * scale)), ph = Math.Max(1, (int)Math.Ceiling(size.Height * scale));
        using var rtb = new RenderTargetBitmap(new PixelSize(pw, ph), new Vector(96 * scale, 96 * scale));
        using (var ctx = rtb.CreateDrawingContext()) LayOutHud(ctx, lines);
        var px = new uint[pw * ph];
        fixed (uint* p = px) rtb.CopyPixels(new PixelRect(0, 0, pw, ph), (IntPtr)p, px.Length * 4, pw * 4);
        return new D3DView.HudImage(px, pw, ph);
    }

    /// <summary>Selftest: the Direct3D view fails as a lost device would make it.</summary>
    internal void TestFail(string why) => Fail(why);
}
