using Avalonia.Threading;
using NesCore.Vr;
using NesEmu;
using NesEmu.Vr;

namespace BeamRacer.CrossPlatform;

// View > VR headset (OpenXR), as the Windows app's MainForm.Vr.cs: one session of the shared VrSession (src/BeamRacer.D3D/Vr), which
// runs on a thread of its own with a Direct3D 11 device on the runtime's adapter; the emulation thread hands it every shown frame
// (EmulatorHost.Stereo.cs). Windows only. The selftest never starts one (it would start the user's VR runtime).
sealed partial class AppCommands
{
    VrSession? _vr;

    /// <summary>This system has the headset view (OpenXR on Direct3D 11: Windows).</summary>
    public static bool CanVr => OperatingSystem.IsWindows();

    /// <summary>A headset session runs (or is starting).</summary>
    public bool VrRunning => _vr != null;

    /// <summary>View &gt; VR headset: starts a session, or asks the running one to end.</summary>
    public void ToggleVr()
    {
        if (!OperatingSystem.IsWindows()) { ui.Status("VR headset: Windows only"); return; }
        if (_vr != null)
        {
            _vr.Stop();
            ui.Status(VrSettingsModel.Leaving);
            return;
        }
        var vr = new VrSession(Host, VrSettingsModel.FromSettings(session.Settings),
            paused => Dispatcher.UIThread.Post(() => Host.Netplay?.SendPause(paused)),
            msg => Dispatcher.UIThread.Post(() => ui.Status(msg)));
        vr.Ended += msg => Dispatcher.UIThread.Post(() =>
        {
            if (_vr != vr) return;
            _vr = null;
            if (OperatingSystem.IsWindows()) vr.Dispose(); // always: the session is only made on Windows
            if (msg.Length > 0) ui.Status(msg);
            if (msg.StartsWith(XrSessionMachine.NoRuntimeMessage, StringComparison.Ordinal)) ui.Warn("VR headset", msg + ".");
        });
        _vr = vr;
        vr.SetDisplay(session.View.Clone());
        ui.Status(VrSettingsModel.Starting);
        vr.Start();
    }

    /// <summary>View &gt; Recenter VR view: the screen in front of the head again.</summary>
    public void RecenterVr()
    {
        if (OperatingSystem.IsWindows()) _vr?.Recenter();
    }

    /// <summary>The window's timer: the running session gets the drawn display options (crop, aspect, TV frame).</summary>
    public void FeedVrDisplay()
    {
        if (OperatingSystem.IsWindows()) _vr?.SetDisplay(session.View.Clone());
    }

    /// <summary>The VR settings window's OK: a running session takes the new placement at once.</summary>
    public void VrSettingsChanged()
    {
        if (!OperatingSystem.IsWindows() || _vr == null) return;
        _vr.Settings = VrSettingsModel.FromSettings(session.Settings);
        ui.Status("VR settings applied (" + _vr.Settings.ScreenWidth.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " m screen)");
    }

    /// <summary>The window closes: the session ends (waits a moment for the runtime to let go).</summary>
    public void CloseVr()
    {
        if (!OperatingSystem.IsWindows()) return;
        var vr = _vr;
        _vr = null;
        vr?.Dispose();
    }
}
