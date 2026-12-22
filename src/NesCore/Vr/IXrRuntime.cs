namespace NesCore.Vr;

/// <summary>
/// The VR runtime as <see cref="XrSessionMachine"/> drives it: the desktop app's OpenXR implementation (Direct3D 11, quad layers)
/// and the tests' scripted fake. Calls come from one thread (the VR thread). Each call maps to one or a few OpenXR calls; the
/// implementation keeps its own handles.
/// </summary>
public interface IXrRuntime : IDisposable
{
    /// <summary>What went wrong last, for the user (null after a success).</summary>
    string? Error { get; }
    /// <summary>The runtime's name once an instance exists ("SteamVR/OpenXR"), else "".</summary>
    string RuntimeName { get; }

    /// <summary>Loads OpenXR and creates the instance (xrCreateInstance with XR_KHR_D3D11_enable).</summary>
    XrCallResult CreateInstance();
    /// <summary>Finds the head-mounted display (xrGetSystem); <see cref="XrCallResult.HeadsetUnavailable"/> while it is off.</summary>
    XrCallResult GetSystem();
    /// <summary>Creates the session with the graphics device, its spaces and the controller actions (state Idle).</summary>
    XrCallResult CreateSession();
    /// <summary>The next queued event (xrPollEvent); false when none.</summary>
    bool PollEvent(out XrEvent e);
    /// <summary>xrBeginSession (state Ready).</summary>
    XrCallResult BeginSession();
    /// <summary>xrEndSession (state Stopping).</summary>
    XrCallResult EndSession();
    /// <summary>xrRequestExitSession: the runtime then goes Stopping, Idle, Exiting.</summary>
    XrCallResult RequestExitSession();
    /// <summary>Destroys the session and everything made for it (swapchains, spaces, actions).</summary>
    void DestroySession();
    /// <summary>Destroys the instance (and the session if there is one).</summary>
    void DestroyInstance();
    /// <summary>One headset frame: waits for the runtime's frame timing (xrWaitFrame paces the caller at the headset's rate),
    /// then begins, draws the latest picture if the runtime wants it and ends the frame. <paramref name="menuPressed"/> is set when
    /// a controller's menu button went down since the last frame (only while focused).</summary>
    XrCallResult Frame(bool focused, out bool menuPressed);
    /// <summary>Puts the screen in front of where the head looks now (world-locked mode); applied on the next frame.</summary>
    void Recenter();
}
