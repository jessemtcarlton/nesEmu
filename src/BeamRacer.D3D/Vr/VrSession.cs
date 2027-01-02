using System.Diagnostics;
using NesCore.Display;
using NesCore.Vr;

namespace NesEmu.Vr;

/// <summary>
/// View &gt; VR headset: one OpenXR session on a thread of its own. The thread runs <see cref="XrSessionMachine"/> against
/// <see cref="OpenXrRuntime"/>; the headset's frame loop (xrWaitFrame) paces it at the headset's rate, independent of the
/// emulator, which keeps its own timing and hands every shown frame to the feed (the headset shows the newest). Input stays on
/// the gamepad and keyboard; a controller's menu button toggles the pause. The window keeps running; when the session ends
/// (the user, the runtime, an error) <see cref="Ended"/> is raised on the VR thread.
/// </summary>
sealed class VrSession : IDisposable
{
    readonly EmulatorHost _host;
    readonly Action<bool> _pauseChanged;
    volatile DisplayOptions? _drawn;
    readonly OpenXrRuntime _xr = new();
    readonly XrSessionMachine _machine;
    readonly Thread _thread;
    readonly TvFrameBaker _baker = new();
    volatile bool _quit;
    volatile VrSettings _settings;

    /// <summary>The session has ended; the message says why (VR thread).</summary>
    public event Action<string>? Ended;

    /// <param name="pauseChanged">Called on the VR thread after the session paused or resumed the game (the window updates its
    /// pause text and tells a netplay peer).</param>
    /// <param name="notify">A message for the status line (VR thread).</param>
    public VrSession(EmulatorHost host, VrSettings settings, Action<bool> pauseChanged, Action<string> notify)
    {
        _host = host;
        _pauseChanged = pauseChanged;
        _settings = settings.Clamped();
        _machine = new XrSessionMachine(_xr, new HostBridge(this, notify));
        _thread = new Thread(Run) { Name = "VR", IsBackground = true };
    }

    /// <summary>Where the machine is (for the menu's tick and the status line).</summary>
    public XrPhase Phase => _machine.Phase;
    public string Status => _machine.Status;

    /// <summary>New placement settings (any thread; used from the next frame).</summary>
    public VrSettings Settings { get => _settings; set => _settings = value.Clamped(); }

    public void Start()
    {
        _host.VrFeed = _xr.Scene.Feed;
        _xr.Scene.Feed.Wanted = true;
        _machine.Start();
        _thread.Start();
    }

    /// <summary>Asks the session to end (any thread); <see cref="Ended"/> follows.</summary>
    public void Stop() => _machine.Stop();

    /// <summary>The window's drawn display options (a copy: the UI thread hands a new one whenever they may have changed).</summary>
    public void SetDisplay(DisplayOptions drawn) => _drawn = drawn;

    /// <summary>Puts the screen in front of the head again.</summary>
    public void Recenter() => _xr.Recenter();

    void Run()
    {
        var clock = Stopwatch.StartNew();
        long nextView = 0;
        try
        {
            while (!_quit)
            {
                long now = clock.ElapsedMilliseconds;
                if (now >= nextView) { UpdateView(); nextView = now + 250; }
                _xr.Scene.Settings = _settings;
                int wait = _machine.Step(now);
                if (_machine.Finished) break;
                if (wait > 0) Thread.Sleep(wait);
            }
        }
        finally
        {
            _xr.Scene.Feed.Wanted = false;
            if (ReferenceEquals(_host.VrFeed, _xr.Scene.Feed)) _host.VrFeed = null;
            _xr.Dispose();
        }
        Ended?.Invoke(_machine.Status);
    }

    /// <summary>The window's display options as the headset needs them: the crop and aspect, the TV frame image.</summary>
    void UpdateView()
    {
        if (_drawn is not { } o) return;
        _host.VrView = VrViewInfo.From(o, _host.FrameSource.Width);
        var scene = _xr.Scene;
        if (!_settings.ShowFrame || o.ActiveTvFrame == TvFrameStyle.None) { scene.FrameImage = null; return; }
        // a 4:3 view at a size the headset shows sharply; the frame image is made in the background, shown once it is ready
        if (_baker.Get(o, 1600, 1200) is { } img && img.Version != scene.FrameVersion)
        {
            scene.FrameImage = img;
            scene.FramePicture = img.Layout.Picture;
            scene.FrameVersion = img.Version;
        }
    }

    public void Dispose()
    {
        _machine.Stop();
        if (_thread.IsAlive && !_thread.Join(XrSessionMachine.StopTimeoutMs + 1000)) _quit = true;
        if (_thread.IsAlive) _thread.Join(2000);
    }

    /// <summary>The app's pause and messages, as the state machine uses them (VR thread).</summary>
    sealed class HostBridge(VrSession owner, Action<string> notify) : IVrHost
    {
        public bool Paused
        {
            get => owner._host.Paused;
            set
            {
                owner._host.Paused = value;
                owner._pauseChanged(value);
            }
        }

        public void Notify(string message) => notify(message);
    }
}
