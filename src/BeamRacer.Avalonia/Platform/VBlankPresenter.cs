using System.Runtime.InteropServices;
using Avalonia.Controls;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Vsync-locked pacing for the cross-platform app on Windows (Emulation &gt; Sync: lock to display refresh): the host's
/// <see cref="IFramePresenter"/> with the display's vertical blank as its clock. The picture is still drawn by the window from
/// <see cref="EmulatorHost.FrameReady"/> (Avalonia's compositor shows it), so <see cref="Present"/> draws nothing; the emulation
/// thread waits in <see cref="WaitForVBlank"/> on the monitor the window is on (gdi32's D3DKMTWaitForVerticalBlankEvent, the
/// documented kernel-mode thunk), and the host's rate control keeps the sound in step. Off the window (minimized, hidden, no
/// native handle as in the headless selftest) it cannot wait, and the host paces by its timer. Linux and macOS have no clock
/// here yet (unverified there: those builds are not run).
/// </summary>
sealed class VBlankPresenter : IFramePresenter, IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct OpenAdapterFromHdc { public IntPtr Hdc; public uint Adapter; public uint LuidLow; public int LuidHigh; public uint VidPnSourceId; }
    [StructLayout(LayoutKind.Sequential)]
    struct WaitForVerticalBlankEvent { public uint Adapter; public uint Device; public uint VidPnSourceId; }
    [StructLayout(LayoutKind.Sequential)]
    struct CloseAdapter { public uint Adapter; }
    [DllImport("gdi32.dll")] static extern int D3DKMTOpenAdapterFromHdc(ref OpenAdapterFromHdc request);
    [DllImport("gdi32.dll")] static extern int D3DKMTWaitForVerticalBlankEvent(ref WaitForVerticalBlankEvent request);
    [DllImport("gdi32.dll")] static extern int D3DKMTCloseAdapter(ref CloseAdapter request);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDCW(string driver, string? device, IntPtr output, IntPtr init);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);

    readonly object _lock = new();
    WaitForVerticalBlankEvent _wait;
    string? _device;
    volatile bool _canWait;
    volatile float _hz;

    /// <summary>Whether this platform has the vblank clock (Windows).</summary>
    public static bool Supported => OperatingSystem.IsWindows();

    public bool Active => true;
    public bool CanWaitVBlank => _canWait;
    public double RefreshHz => _hz;
    public (double Min, double Max) VrrRange => (0, 0);
    public bool TearingSupported => false;

    /// <summary>The window draws the frame from FrameReady; nothing to hand over here.</summary>
    public void Present(int syncInterval, bool tearing) { }

    public void PresentIfDirty() { }

    /// <summary>Blocks until the next vertical blank of the window's monitor. A zero timeout never waits (the host drains with
    /// it): false. False too when the window cannot wait (then the host paces by its timer).</summary>
    public bool WaitForVBlank(int timeoutMs)
    {
        if (timeoutMs <= 0 || !_canWait) return false;
        WaitForVerticalBlankEvent w;
        lock (_lock) w = _wait;
        return w.Adapter != 0 && D3DKMTWaitForVerticalBlankEvent(ref w) == 0;
    }

    /// <summary>UI thread, a few times a second: follows the window (shown or not, its monitor and that monitor's refresh).</summary>
    public void Follow(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        var handle = window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        bool shown = handle != IntPtr.Zero && window.IsVisible && window.WindowState != WindowState.Minimized;
        string? device = shown ? DisplayTiming.MonitorDevice(handle) : null;
        if (device != _device)
        {
            Reopen(device);
            _device = device;
        }
        if (shown) _hz = (float)DisplayTiming.RefreshRate(handle);
        _canWait = shown && _wait.Adapter != 0 && _hz > 0;
    }

    void Reopen(string? device)
    {
        lock (_lock)
        {
            Close();
            if (device == null) return;
            IntPtr hdc = CreateDCW("DISPLAY", device, IntPtr.Zero, IntPtr.Zero);
            if (hdc == IntPtr.Zero) return;
            try
            {
                var open = new OpenAdapterFromHdc { Hdc = hdc };
                if (D3DKMTOpenAdapterFromHdc(ref open) == 0) _wait = new WaitForVerticalBlankEvent { Adapter = open.Adapter, VidPnSourceId = open.VidPnSourceId };
            }
            finally { DeleteDC(hdc); }
        }
    }

    void Close()
    {
        if (_wait.Adapter == 0) return;
        var close = new CloseAdapter { Adapter = _wait.Adapter };
        _ = D3DKMTCloseAdapter(ref close); // nothing to do when it fails: the handle is dropped either way
        _wait = default;
    }

    public void Dispose()
    {
        _canWait = false;
        lock (_lock) Close();
    }
}
