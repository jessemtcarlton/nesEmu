using System.Diagnostics;
using Android.OS;
using Android.Views;
using NesCore.Audio;
using NesCore.Pacing;

namespace NesAndroid;

/// <summary>
/// Vsync-locked frame pacing with dynamic audio rate control (see NesCore.Pacing.FramePacer). Vblanks come from Choreographer
/// callbacks on a dedicated looper thread; when the display refresh is a whole multiple of the game's rate the emulation
/// thread runs one frame per N vblanks and the audio is resampled by a ratio within +-0.5% to absorb the difference.
/// Otherwise (90 Hz, fast-forward, slow motion, rewind, frameskip) the timer pacing of the main loop is used. Netplay locks at
/// the session speed when that fits (200% on a 120 Hz screen); a side that runs ahead then holds a frame for one extra vblank.
/// </summary>
public sealed partial class EmulatorHost
{
    /// <summary>Lock emulation to the display's vblank when the refresh matches (default on). Set from the UI thread.</summary>
    public volatile bool VsyncLock = true;
    /// <summary>Refresh rate of the display (Display.RefreshRate), set by the activity.</summary>
    public volatile float DisplayRefreshHz = 60;
    /// <summary>Pacing instrumentation (null = off): present times for jitter / drop statistics.</summary>
    public volatile PacingStats? Stats;

    readonly FramePacer _pacer = new();
    readonly RateResampler _drcResampler = new();
    HandlerThread? _vsyncThread;
    VsyncCallback? _vsyncCb;
    long _vsyncCount, _lastFrameVsync;
    readonly AutoResetEvent _vsyncEvent = new(false);
    bool _wasLocked;
    int _badWaits;
    long _vsyncBadUntil;

    public bool PacingLocked => _pacer.Locked;
    public double AudioRatio => _pacer.Drc.Ratio;
    public double MeasuredRefreshHz => _pacer.Vsync.Hz;

    sealed class VsyncCallback : Java.Lang.Object, Choreographer.IFrameCallback
    {
        readonly EmulatorHost _h;
        public volatile bool Stop;
        public VsyncCallback(EmulatorHost h) { _h = h; }
        public void DoFrame(long frameTimeNanos)
        {
            if (Stop) return;
            _h._pacer.Vsync.Tick(frameTimeNanos / 1e9); // the vblank timestamp itself, not the callback time
            Interlocked.Increment(ref _h._vsyncCount);
            _h._vsyncEvent.Set();
            Choreographer.Instance!.PostFrameCallback(this);
        }
    }

    /// <summary>Starts the Choreographer looper thread (once).</summary>
    void StartVsync()
    {
        if (_vsyncThread != null) return;
        try
        {
            _vsyncThread = new HandlerThread("Vsync", (int)Android.OS.ThreadPriority.Display);
            _vsyncThread.Start();
            _vsyncCb = new VsyncCallback(this);
            var cb = _vsyncCb;
            new Handler(_vsyncThread.Looper!).Post(() => Choreographer.Instance!.PostFrameCallback(cb));
        }
        catch (Exception ex) { Android.Util.Log.Warn("BeamRacer", "Choreographer unavailable: " + ex.Message); _vsyncThread = null; }
    }

    void StopVsync()
    {
        if (_vsyncCb != null) _vsyncCb.Stop = true;
        try { _vsyncThread?.QuitSafely(); } catch { }
        _vsyncThread = null;
    }

    /// <summary>"Run 50 Hz games at 60 Hz" (off by default): a PAL / Dendy console is paced at the NTSC rate (NesCore.Pacing.HostRate).</summary>
    public volatile bool Pal60;
    /// <summary>The PAL-at-60-Hz choice in effect: the session's in netplay (the host's), else <see cref="Pal60"/>.</summary>
    bool Pal60Option => HostRate.Pal60Option(Pal60, Netplay);
    /// <summary>The option changes the running game's pacing now (a 50 Hz console, not the NSF player; in netplay the host's choice).</summary>
    public bool Pal60Active => _core.IsLoaded && HostRate.Pal60Applies(Pal60Option, _core.FrameRate, Nsf != null);
    /// <summary>The paced rate for the FPS / status lines: "netplay 150%" (the session speed), "PAL at 60 Hz", or empty.</summary>
    public string RateText => Netplay is { } np ? np.SpeedText : Pal60Active ? "PAL at 60 Hz" : "";
    /// <summary>The console's own frame rate (emulated time).</summary>
    double ConsoleFps => _core.FrameRate;
    /// <summary>Frames per second at 100% speed in real time: the console's rate, or the NTSC rate for a 50 Hz game paced at 60 Hz.
    /// The vsync lock, the frame rate requested from the display and the audio rate control all use it.</summary>
    double GameFps => HostRate.PacedFps(Pal60Option, _core.FrameRate, Nsf != null);
    /// <summary>Time-stretch tempo of the APU's samples at a speed percent (speed / 100, x1.2018 for a 50 Hz game paced at 60 Hz).</summary>
    double AudioTempo(int speed) => HostRate.AudioTempo(speed, Pal60Option, _core.FrameRate, Nsf != null);

    /// <summary>Highest refresh rate the display supports (e.g. 120 on a Pixel 7 Pro), set by the activity.</summary>
    public volatile float MaxRefreshHz = 60;
    float _requestedHz = -1;
    long _requestedAt;

    /// <summary>
    /// Asks the display for a refresh rate that fits the emulation speed (Surface.setFrameRate, Android 11+): the game's
    /// frame rate at 100% and below (60 Hz: one frame per refresh), game fps x speed above it, capped at the fastest mode
    /// (200% / fast-forward on a 120 Hz screen: 120 Hz, every frame shown instead of every other). FIXED_SOURCE lets the
    /// system pick a whole multiple when that is the closer fit; on LTPO panels (Pixel) the switch is seamless.
    /// </summary>
    void RequestFrameRate(int speed, bool ff, long now)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30)) return;
        if (ff) speed = FastForwardPercent;
        float max = Math.Max(60f, MaxRefreshHz);
        float want = speed == 0 ? max : (float)Math.Min(max, GameFps * Math.Max(100, speed) / 100.0);
        if (Math.Abs(want - _requestedHz) < 0.5f) return;
        if (now - _requestedAt < Stopwatch.Frequency / 4) return; // a fast-forward tap must not flip the mode back and forth
        Surface? surf;
        lock (_surfLock) surf = _surfW > 0 ? _holder?.Surface : null;
        if (surf == null || !surf.IsValid) return;
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
                surf.SetFrameRate(want, (int)SurfaceFrameRateCompatibility.FixedSource, 1 /* Surface.CHANGE_FRAME_RATE_ALWAYS */);
            else
                surf.SetFrameRate(want, (int)SurfaceFrameRateCompatibility.FixedSource);
            _requestedHz = want; _requestedAt = now;
        }
        catch (Exception ex) { Android.Util.Log.Warn("BeamRacer", "setFrameRate: " + ex.Message); _requestedHz = want; }
    }

    /// <summary>Top of each running loop iteration: lock to vblank or not for the coming frame.</summary>
    void ChoosePacing(int speed, bool ff, bool netplay, long now)
    {
        StartVsync();
        RequestFrameRate(speed, ff && !netplay, now); // netplay: the session speed
        bool eligible = VsyncLock && _vsyncThread != null && (speed == 100 || netplay) && !ff && !IsRewinding && FrameSkip <= 0
                        && now >= _vsyncBadUntil && _surfW > 0 && Nsf == null;
        _pacer.Vsync.Nominal = DisplayRefreshHz;
        _lockFps = GameFps * (netplay ? speed / 100.0 : 1);
        _pacer.Update(eligible, _lockFps);
        _holdVblank = _pacer.Locked && netplay && NetTimeSyncHold(Netplay);
        if (_pacer.Locked && !_wasLocked) _lastFrameVsync = _prevFrameVsync = Interlocked.Read(ref _vsyncCount);
        _wasLocked = _pacer.Locked;
    }

    double _lockFps = NtscFps;
    bool _holdVblank;
    int _sinceHold;

    /// <summary>Netplay while vsync-locked: the frame time cannot stretch (FrameTimeScale), so a side that runs ahead waits one extra
    /// vblank instead, at most every 30 frames, until the others catch up.</summary>
    bool NetTimeSyncHold(NesCore.NetplaySession? np)
    {
        if (np == null || ++_sinceHold < 30 || np.FrameTimeScale <= 1.001) return false;
        _sinceHold = 0;
        return true;
    }

    /// <summary>
    /// Audio output stage hook: resamples this frame's device-rate samples by the dynamic-rate-control ratio (exactly 1 unless
    /// vsync-locked) before they go to the AudioTrack. Kept separate from the AudioTrack setup / latency tuner. <paramref name="n"/>
    /// frames of <paramref name="channels"/> channels in, <paramref name="m"/> frames out (queue and target are in frames too).
    /// </summary>
    float[] ResampleForRate(float[] buf, int n, int channels, out int m)
    {
        double ratio = _pacer.AudioRatio(AudioQueued(), _targetSamples, _lockFps);
        _drcResampler.Channels = channels;
        return _drcResampler.Process(buf, n, ratio, out m);
    }

    /// <summary>Vsync-locked frames are always shown (no frameskip); resets the frameskip run.</summary>
    bool ShowLocked() { _skipRun = 0; return true; }

    /// <summary>
    /// Vsync-locked: waits until N vblanks have passed since the previous frame's. Returns false when Choreographer is not
    /// delivering (activity paused, display off): timer pacing is then used for a second. <paramref name="watch"/>: count missed
    /// vblanks for the slowdown indicator (EmulatorHost.Slowdown.cs).
    /// </summary>
    bool WaitVsync(bool watch)
    {
        long target = _lastFrameVsync + _pacer.Interval + (_holdVblank ? 1 : 0);
        var sw = Stopwatch.StartNew();
        while (Interlocked.Read(ref _vsyncCount) < target)
        {
            if (_quit || sw.ElapsedMilliseconds > 100)
            {
                if (++_badWaits >= 2) { _vsyncBadUntil = Stopwatch.GetTimestamp() + Stopwatch.Frequency; _badWaits = 0; }
                _lastFrameVsync = Interlocked.Read(ref _vsyncCount);
                return false;
            }
            _vsyncEvent.WaitOne(20);
        }
        _badWaits = 0;
        long c = Interlocked.Read(ref _vsyncCount);
        _lastFrameVsync = c - target > 2 ? c : target; // far behind (a long frame): resynchronise instead of racing to catch up
        TrackVsyncLateness(c, c - target, watch, _holdVblank ? 1 : 0); // EmulatorHost.Slowdown.cs
        return true;
    }
}
