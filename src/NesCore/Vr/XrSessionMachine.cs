namespace NesCore.Vr;

/// <summary>
/// The OpenXR session lifecycle, apart from the graphics: creates the instance and the session, begins the session when the
/// runtime is ready, runs frames while it wants them, ends it when it stops, and follows the headset going away and coming back
/// (session loss: destroy and ask again every <see cref="RetryMs"/>), a missing runtime (stop with "No VR runtime found"), the
/// runtime quitting (exit back to the window) and the user ending VR (request exit, then wait at most <see cref="StopTimeoutMs"/>).
/// Losing input focus (a runtime menu, the headset taken off) pauses the game; getting it back resumes it if VR paused it. A
/// controller's menu button toggles the pause. Driven by <see cref="Step"/> on one thread; <see cref="Stop"/> may be called from
/// any thread. Time is passed in (milliseconds), so tests run it without waiting.
/// </summary>
public sealed class XrSessionMachine
{
    /// <summary>The message for a machine without an OpenXR runtime.</summary>
    public const string NoRuntimeMessage = "No VR runtime found: install SteamVR (or another OpenXR runtime) and set it as the active one";
    /// <summary>Wait between attempts while the headset is off.</summary>
    public const int RetryMs = 2000;
    /// <summary>Longest wait for the runtime to let the session go after the user ended VR.</summary>
    public const int StopTimeoutMs = 3000;

    readonly IXrRuntime _xr;
    readonly IVrHost _host;
    volatile bool _stopWanted;
    long _retryAt, _stopDeadline;
    bool _instance, _session, _begun, _focused, _pausedByVr;
    XrSessionState _state;

    public XrSessionMachine(IXrRuntime runtime, IVrHost host)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(host);
        _xr = runtime;
        _host = host;
    }

    /// <summary>Where the machine is.</summary>
    public XrPhase Phase { get; private set; } = XrPhase.Off;
    /// <summary>A line for the user about the phase ("Waiting for the headset", the error...).</summary>
    public string Status { get; private set; } = "";
    /// <summary>The session's last state as the runtime reported it.</summary>
    public XrSessionState SessionState => _state;
    /// <summary>The machine has ended (off, no runtime, failed): the VR thread can stop calling <see cref="Step"/>.</summary>
    public bool Finished => Phase is XrPhase.Off or XrPhase.NoRuntime or XrPhase.Failed && _started;
    /// <summary>Frames run (statistics, tests).</summary>
    public long Frames { get; private set; }
    bool _started;

    /// <summary>Starts VR (the next <see cref="Step"/> creates the instance).</summary>
    public void Start()
    {
        _started = true;
        _stopWanted = false;
        Phase = XrPhase.Starting;
        Status = "Starting VR";
        _retryAt = 0;
    }

    /// <summary>The user ends VR (any thread): the session is asked to exit and the machine ends at <see cref="XrPhase.Off"/>.</summary>
    public void Stop() => _stopWanted = true;

    /// <summary>
    /// Does the next piece of work at time <paramref name="nowMs"/>; returns how long to wait before calling again (0 after a
    /// frame: the runtime's xrWaitFrame already paced it).
    /// </summary>
    public int Step(long nowMs)
    {
        if (Finished) return 100;
        if (_stopWanted && Phase != XrPhase.Stopping) BeginStop(nowMs);
        if (Phase is XrPhase.Off or XrPhase.NoRuntime or XrPhase.Failed) return 100;

        if (Phase == XrPhase.Starting || (Phase == XrPhase.WaitingForHeadset && nowMs >= _retryAt))
        {
            Create(nowMs);
            return Phase == XrPhase.WaitingForHeadset ? (int)Math.Clamp(_retryAt - nowMs, 1, RetryMs) : 0;
        }
        if (Phase == XrPhase.WaitingForHeadset) return (int)Math.Clamp(_retryAt - nowMs, 1, RetryMs);

        while (_instance && _xr.PollEvent(out var e))
        {
            Handle(e, nowMs);
            if (Finished || !_instance) return 100;
        }
        if (Phase == XrPhase.Stopping && nowMs >= _stopDeadline)
        {
            TearDown();
            End("VR ended");
            return 100;
        }
        if (_begun && _state is XrSessionState.Ready or XrSessionState.Synchronized or XrSessionState.Visible or XrSessionState.Focused)
        {
            var r = _xr.Frame(_focused, out bool menu);
            Frames++;
            if (r != XrCallResult.Ok) { Failure(r, nowMs); return 100; }
            if (menu && _focused && !_stopWanted)
            {
                _pausedByVr = false;
                _host.Paused = !_host.Paused;
                _host.Notify(_host.Paused ? "Paused (controller menu button)" : "Resumed");
            }
            return 0;
        }
        return 50; // a session that is not running yet (Idle) or not shown: poll events now and then
    }

    void Create(long nowMs)
    {
        if (!_instance)
        {
            var r = _xr.CreateInstance();
            if (r == XrCallResult.RuntimeUnavailable) { Phase = XrPhase.NoRuntime; Status = NoRuntimeMessage; _host.Notify(Status); return; }
            if (r != XrCallResult.Ok) { Fail("VR could not start: " + (_xr.Error ?? r.ToString())); return; }
            _instance = true;
        }
        var s = _xr.GetSystem();
        if (s == XrCallResult.HeadsetUnavailable)
        {
            if (Phase != XrPhase.WaitingForHeadset) _host.Notify("Waiting for the VR headset: switch it on");
            Phase = XrPhase.WaitingForHeadset; Status = "Waiting for the VR headset";
            _retryAt = nowMs + RetryMs;
            return;
        }
        if (s != XrCallResult.Ok) { Failure(s, nowMs); return; }
        var c = _xr.CreateSession();
        if (c == XrCallResult.HeadsetUnavailable || c == XrCallResult.SessionLost)
        {
            Phase = XrPhase.WaitingForHeadset; Status = "Waiting for the VR headset";
            _retryAt = nowMs + RetryMs;
            return;
        }
        if (c != XrCallResult.Ok) { Failure(c, nowMs); return; }
        _session = true;
        _state = XrSessionState.Idle;
        Phase = XrPhase.Idle;
        Status = "VR session ready: put the headset on";
    }

    void Handle(XrEvent e, long nowMs)
    {
        if (e.InstanceLossPending)
        {
            TearDown();
            End("The VR runtime closed: VR ended");
            return;
        }
        var was = _state;
        _state = e.State;
        switch (e.State)
        {
            case XrSessionState.Ready:
                if (_xr.BeginSession() is var b && b != XrCallResult.Ok) { Failure(b, nowMs); return; }
                _begun = true;
                if (Phase != XrPhase.Stopping) { Phase = XrPhase.Running; Status = "VR running on " + _xr.RuntimeName; }
                break;
            case XrSessionState.Focused:
                _focused = true;
                if (_pausedByVr) { _pausedByVr = false; _host.Paused = false; }
                break;
            case XrSessionState.Synchronized:
            case XrSessionState.Visible:
                LoseFocus(was);
                break;
            case XrSessionState.Stopping:
                LoseFocus(was);
                if (_begun) { _xr.EndSession(); _begun = false; }
                if (Phase != XrPhase.Stopping) { Phase = XrPhase.Idle; Status = "VR session paused by the runtime"; }
                break;
            case XrSessionState.LossPending:
                LoseFocus(was);
                DropSession();
                if (Phase == XrPhase.Stopping) { TearDown(); End("VR ended"); return; }
                Phase = XrPhase.WaitingForHeadset; Status = "Waiting for the VR headset";
                _host.Notify("The VR headset went away: waiting for it");
                _retryAt = nowMs + RetryMs;
                break;
            case XrSessionState.Exiting:
            {
                bool user = Phase == XrPhase.Stopping;
                TearDown();
                End(user ? "VR ended" : "The VR runtime ended the session: back to the window");
                break;
            }
        }
    }

    void LoseFocus(XrSessionState was)
    {
        if (was != XrSessionState.Focused) { _focused = false; return; }
        _focused = false;
        if (!_host.Paused && !_stopWanted)
        {
            _host.Paused = true;
            _pausedByVr = true;
            _host.Notify("Paused: the headset lost focus");
        }
    }

    void BeginStop(long nowMs)
    {
        if (_begun)
        {
            Phase = XrPhase.Stopping; Status = "Ending VR";
            _stopDeadline = nowMs + StopTimeoutMs;
            if (_xr.RequestExitSession() == XrCallResult.Ok) return;
        }
        TearDown();
        End("VR ended");
    }

    void Failure(XrCallResult r, long nowMs)
    {
        switch (r)
        {
            case XrCallResult.SessionLost:
            case XrCallResult.HeadsetUnavailable:
                DropSession();
                if (_stopWanted) { TearDown(); End("VR ended"); return; }
                Phase = XrPhase.WaitingForHeadset; Status = "Waiting for the VR headset";
                _retryAt = nowMs + RetryMs;
                break;
            case XrCallResult.InstanceLost:
                TearDown();
                End("The VR runtime closed: VR ended");
                break;
            case XrCallResult.RuntimeUnavailable:
                TearDown();
                Phase = XrPhase.NoRuntime; Status = NoRuntimeMessage; _host.Notify(Status);
                break;
            default:
                TearDown();
                Fail("VR stopped: " + (_xr.Error ?? r.ToString()));
                break;
        }
    }

    void DropSession()
    {
        if (_session) _xr.DestroySession();
        _session = _begun = _focused = false;
        _state = XrSessionState.Unknown;
    }

    void TearDown()
    {
        DropSession();
        if (_instance) _xr.DestroyInstance();
        _instance = false;
        // the game was paused only because the headset lost focus: VR is over, so it plays on in the window
        if (_pausedByVr) { _pausedByVr = false; _host.Paused = false; }
    }

    void End(string message)
    {
        Phase = XrPhase.Off;
        Status = message;
        _host.Notify(message);
    }

    void Fail(string message)
    {
        TearDown();
        Phase = XrPhase.Failed;
        Status = message;
        _host.Notify(message);
    }
}
