using Vortice.DXGI;

namespace NesEmu.Controls;

/// <summary>
/// The HDR choice for a Direct3D view's window (see <see cref="HdrOutput"/>): finds the monitor showing the window and whether it
/// runs in HDR, reads Windows' SDR content brightness for it, and asks the renderer for FP16 scRGB or 8-bit output from the
/// settings (Settings.HdrOutput, Settings.HdrWhiteNits). Both desktop apps' views use it on their UI thread: <see cref="Update"/>
/// when the view starts, moves or the settings change, <see cref="NeedsUpdate"/> about once a second (a display change, a new
/// brightness setting).
/// </summary>
public sealed class HdrMonitor : IDisposable
{
    IDXGIFactory1? _dxgi;
    (bool Hdr, double White)? _applied;
    int _mode, _nits;

    /// <summary>The DXGI output (monitor) showing the view, as last detected.</summary>
    public HdrOutput.OutputInfo? Output { get; private set; }
    /// <summary>Windows' SDR content brightness for the view's monitor (nits), 0 if unknown.</summary>
    public double WindowsSdrWhiteNits { get; private set; }

    /// <summary>Settings.HdrOutput (<see cref="HdrOutput.Auto"/>, <see cref="HdrOutput.ForceSdr"/>) and Settings.HdrWhiteNits (0 = Windows'
    /// SDR brightness). Takes effect at the next <see cref="Update"/>.</summary>
    public void SetOptions(int mode, int nits)
    {
        _mode = mode;
        _nits = nits;
    }

    /// <summary>The renderer is new: the next <see cref="Update"/> tells it the output mode even if nothing changed.</summary>
    public void Forget() => _applied = null;

    /// <summary>Re-detects the monitor's HDR state and SDR white level for <paramref name="hwnd"/> and tells <paramref name="gpu"/>
    /// (cheap, no present). True when the output mode or white level changed.</summary>
    public bool Update(D3DRenderer gpu, IntPtr hwnd)
    {
        ArgumentNullException.ThrowIfNull(gpu);
        try
        {
            if (_dxgi == null || !_dxgi.IsCurrent) { _dxgi?.Dispose(); _dxgi = DXGI.CreateDXGIFactory1<IDXGIFactory1>(); }
            Output = HdrOutput.Find(_dxgi, hwnd);
        }
        catch { Output = null; } // no DXGI factory or output query (a remote session, a driver fault): the picture goes out as SDR
        WindowsSdrWhiteNits = DisplayTiming.SdrWhiteNits(hwnd);
        bool hdr = Output?.Hdr == true && _mode != HdrOutput.ForceSdr;
        double white = _nits > 0 ? Math.Clamp(_nits, HdrOutput.MinNits, HdrOutput.MaxNits) : WindowsSdrWhiteNits > 0 ? WindowsSdrWhiteNits : 80;
        var want = (hdr, hdr ? white : 0);
        if (_applied == want) return false;
        _applied = want;
        gpu.SetOutput(hdr, white);
        return true;
    }

    /// <summary>A display change (the DXGI factory went stale) or a new Windows SDR brightness calls for an <see cref="Update"/>.</summary>
    public bool NeedsUpdate(IntPtr hwnd) =>
        _dxgi == null || !_dxgi.IsCurrent || (Output?.Hdr == true && _nits == 0 && Math.Abs(DisplayTiming.SdrWhiteNits(hwnd) - WindowsSdrWhiteNits) > 0.01);

    /// <summary>One line for the menu and the Settings window: what the view outputs and why.</summary>
    public string Status(D3DRenderer? gpu)
    {
        if (gpu == null) return "HDR: needs the Direct3D 11 renderer";
        if (Output is not { } o) return "Display: unknown (SDR output)";
        if (!o.Hdr) return "Display: SDR - standard 8-bit output";
        if (_mode == HdrOutput.ForceSdr) return "Display: HDR - SDR output forced (Windows Auto HDR may apply)";
        if (gpu.HdrError is { } err) return "Display: HDR - scRGB unavailable (" + err + "), SDR output";
        double w = _applied?.White ?? 0;
        return $"Display: HDR - scRGB output, white {w:0} nits" + (_nits > 0 ? "" : " (Windows SDR content brightness)");
    }

    /// <summary>Lets go of the DXGI factory (the view's window is gone); a later <see cref="Update"/> makes a new one.</summary>
    public void Dispose()
    {
        _dxgi?.Dispose();
        _dxgi = null;
    }
}
