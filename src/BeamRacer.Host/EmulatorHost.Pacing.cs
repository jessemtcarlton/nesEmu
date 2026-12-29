using System.Diagnostics;
using NesCore.Audio;
using NesCore.Pacing;

namespace NesEmu;

/// <summary>A GPU view the emulation thread draws to and (when vsync-locked) waits on. Implemented by the Windows app's DisplayControl (Direct3D 11).</summary>
public interface IFramePresenter
{
    /// <summary>The presenter draws the game (false: the GDI view paints from FrameReady as before).</summary>
    bool Active { get; }
    /// <summary>Waiting for a vblank means something right now (window shown, not minimized).</summary>
    bool CanWaitVBlank { get; }
    /// <summary>OS refresh rate of the monitor showing the view (0 = unknown).</summary>
    double RefreshHz { get; }
    /// <summary>Variable-refresh range the monitor advertises in its EDID (HDMI 2.1 VRR / FreeSync), (0, 0) if none.</summary>
    (double Min, double Max) VrrRange { get; }
    /// <summary>The swap chain can present immediately (DXGI allow-tearing): needed for VRR in a window.</summary>
    bool TearingSupported { get; }
    /// <summary>Emulation thread: draws the current Front buffer (+ overlays) and presents it; syncInterval 0 = newest frame wins at the next vblank.</summary>
    void Present(int syncInterval, bool tearing);
    /// <summary>Emulation thread: blocks until the swap chain takes the next frame (the vblank after the last present). False on timeout.</summary>
    bool WaitForVBlank(int timeoutMs);
    /// <summary>Emulation thread while idle (paused, debugger stop): redraws if the view changed (resize, options).</summary>
    void PresentIfDirty();
}

/// <summary>
/// Presentation and frame pacing (see NesCore.Pacing.FramePacer): vsync-locked emulation with dynamic audio rate control
/// when a GPU presenter is active and the display refresh matches the game, timer pacing otherwise.
/// </summary>
public sealed partial class EmulatorHost
{
    /// <summary>
    /// Auto: exact console speed (60.0988 / 50.007 fps on a precise timer, never waiting on the display; VRR presentation on a
    /// variable-refresh display). Timer: the same without VRR. Vrr: always present immediately (G-Sync / FreeSync).
    /// Display: lock to the display's refresh when it is close to the game's rate - every frame shown for the same time
    /// (smoothest scrolling on a fixed 60 Hz display), but the game then runs at the display's rate (59.94 Hz: 0.27% slow)
    /// and waits on the display, so anything that holds up the display (window moves, menus) holds up the game.
    /// </summary>
    public enum SyncMode { Auto = 0, Timer = 1, Vrr = 2, Display = 3 }

    /// <summary>The sync choices as both desktop apps' Renderer menus show them, in menu order.</summary>
    public static readonly (SyncMode Mode, string Name)[] SyncChoices =
    [
        (SyncMode.Auto, "Sync: automatic - exact console speed (VRR pacing on variable-refresh displays)"),
        (SyncMode.Display, "Sync: lock to display refresh (smoothest on a 60 Hz display; speed follows the display, can hitch with window moves)"),
        (SyncMode.Timer, "Sync: timer (exact speed, no VRR)"),
        (SyncMode.Vrr, "Sync: variable refresh (G-Sync / FreeSync)"),
    ];

    /// <summary>GPU view (null = GDI). Set from the UI thread.</summary>
    public volatile IFramePresenter? Presenter;
    /// <summary>Auto: lock to the display's vblank when its refresh matches (DRC); Timer: always timer pacing; Vrr: timer pacing,
    /// frames presented immediately (tearing allowed) so a G-Sync / FreeSync display refreshes at the game's rate.</summary>
    public volatile SyncMode Sync;

    /// <summary>The sync mode in effect: Auto becomes Vrr on a variable-refresh display (see <see cref="UpdateAutoVrr"/>).</summary>
    public SyncMode EffectiveSync => Sync is SyncMode.Auto or SyncMode.Display && AutoVrr ? SyncMode.Vrr : Sync;

    /// <summary>This frame is paced by the exact-speed schedule (EmulatorHost.Exact.cs): 100%, not vsync-locked, no netplay.</summary>
    bool ExactSpeed(int speed, bool ff, bool netplay) => speed == 100 && !ff && !netplay && !IsRewinding && !_pacer.Locked;
    /// <summary>Auto sync is pacing for a variable-refresh display (detected from the EDID, or from the display's refresh
    /// changing under a vsync lock, which a VRR display does e.g. while the mouse moves).</summary>
    public bool AutoVrr => _vrrEdid || _vrrSeen;
    /// <summary>Why <see cref="AutoVrr"/> is on (for the menu / status bar), or null.</summary>
    public string? AutoVrrReason { get; private set; }
    volatile bool _vrrEdid, _vrrSeen;
    long _vrrCheckAt; int _vrrOdd; double _dwmHzAtLock;
    /// <summary>Pacing instrumentation (null = off).</summary>
    public volatile PacingStats? Stats;

    /// <summary>Per-frame trace for the pacing test (null = off): QPC ticks of frame start, present return, vblank wait return (0 = none), flags (1 locked, 2 wait failed).</summary>
    public volatile List<(long Start, long Present, long Wake, int Flags)>? Trace;
    long _trStart, _trPresent;
    int _trPresentUs;

    readonly FramePacer _pacer = new();
    readonly RateResampler _drcResampler = new();
    long _lastVblank, _vsyncBadUntil;
    bool _wasLocked;

    public bool PacingLocked => _pacer.Locked;
    public int PacingInterval => _pacer.Interval;
    public double AudioRatio => _pacer.Drc.Ratio;
    public double MeasuredRefreshHz => _pacer.Vsync.Hz;
    public long AudioStarved => _audio?.Starved ?? 0;
    public int AudioQueued => _audio?.PreciseQueued ?? 0;
    public string AudioInfo => _audio?.Info ?? "no audio";

    [System.Runtime.InteropServices.DllImport("avrt.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr AvSetMmThreadCharacteristics(string task, ref uint index);
    [System.Runtime.InteropServices.DllImport("avrt.dll")]
    static extern bool AvRevertMmThreadCharacteristics(IntPtr handle);

    /// <summary>
    /// Registers the emulation thread with the Multimedia Class Scheduler ("Games" task), as games and audio engines do: it
    /// then preempts ordinary threads, so a busy machine (builds, browsers) no longer delays a frame past its vblank.
    /// </summary>
    static IntPtr JoinMmcss()
    {
        if (!OperatingSystem.IsWindows()) return IntPtr.Zero; // MMCSS is Windows'; other systems schedule the thread by its priority
        try { uint idx = 0; return AvSetMmThreadCharacteristics("Games", ref idx); } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
        return IntPtr.Zero;
    }

    /// <summary>Runs <paramref name="body"/> registered with MMCSS and leaves the class again when it returns (thread start helper).</summary>
    static void RunInMmcss(Action body)
    {
        IntPtr mm = JoinMmcss();
        try { body(); }
        finally { if (mm != IntPtr.Zero) AvRevertMmThreadCharacteristics(mm); }
    }

    /// <summary>"Run 50 Hz games at 60 Hz" (off by default): a PAL / Dendy console is paced at the NTSC rate (NesCore.Pacing.HostRate).</summary>
    public volatile bool Pal60;
    /// <summary>The PAL-at-60-Hz choice in effect: the session's in netplay (the host's), else <see cref="Pal60"/>.</summary>
    bool Pal60Option => HostRate.Pal60Option(Pal60, Netplay);
    /// <summary>The option changes the running game's pacing now (a 50 Hz console, not the NSF player; in netplay the host's choice).</summary>
    public bool Pal60Active => _core.IsLoaded && HostRate.Pal60Applies(Pal60Option, _core.FrameRate, MusicMode);
    /// <summary>The paced rate for the FPS / status lines: "netplay 150%" (the session speed), "PAL at 60 Hz", or empty.</summary>
    public string RateText => Netplay is { } np ? np.SpeedText : Pal60Active ? "PAL at 60 Hz" : "";
    /// <summary>The console's own frame rate (emulated time).</summary>
    double ConsoleFps => _core.FrameRate;
    /// <summary>Frames per second at 100% speed in real time: the console's rate, or the NTSC rate for a 50 Hz game paced at 60 Hz.</summary>
    double GameFps => HostRate.PacedFps(Pal60Option, _core.FrameRate, MusicMode);
    /// <summary>Paced frame rate at 100% (pacing test / status).</summary>
    public double PacedFps => GameFps;
    /// <summary>Time-stretch tempo of the APU's samples at a speed percent (speed / 100, x1.2018 for a 50 Hz game paced at 60 Hz).</summary>
    double AudioTempo(int speed) => HostRate.AudioTempo(speed, Pal60Option, _core.FrameRate, MusicMode);

    /// <summary>Top of each loop iteration: lock to vblank or not for the coming frame.</summary>
    void ChoosePacing(int speed, bool ff, bool netplay, bool step, long now)
    {
        _trStart = Stopwatch.GetTimestamp();
        var p = Presenter;
        UpdateAutoVrr(p, now);
        // netplay: the session speed (e.g. 200% on a 120 Hz display) may lock too, when it is a whole-number fit
        bool eligible = p is { Active: true, CanWaitVBlank: true } && EffectiveSync == SyncMode.Display && (speed == 100 || netplay) && !ff && !step
                        && !IsRewinding && FrameSkip <= 0 && now >= _vsyncBadUntil && !MusicMode;
        if (p != null && p.RefreshHz > 0) _pacer.Vsync.Nominal = p.RefreshHz;
        _lockFps = GameFps * (netplay ? speed / 100.0 : 1);
        _pacer.Update(eligible, _lockFps);
        _holdVblank = _pacer.Locked && netplay && NetTimeSyncHold(Netplay);
        if (_pacer.Locked && !_wasLocked)
        {
            DrainVBlankSignals(p!); // start the lock with an empty frame queue (see DrainVBlankSignals)
            _lastVblank = 0;
        }
        _wasLocked = _pacer.Locked;
        _exactAudio = ExactSpeed(speed, ff, netplay) && !step;
    }
    bool _exactAudio;
    double _lockFps = NtscFps;
    bool _holdVblank;
    int _sinceHold;

    /// <summary>Netplay while vsync-locked: the frame time cannot stretch (FrameTimeScale), so a side that runs ahead shows one frame for
    /// one extra vblank instead, at most every 30 frames, until the others catch up.</summary>
    bool NetTimeSyncHold(NesCore.NetplaySession? np)
    {
        if (np == null || ++_sinceHold < 30 || np.FrameTimeScale <= 1.001) return false;
        _sinceHold = 0;
        return true;
    }

    /// <summary>
    /// The swap chain's frame-latency waitable object is a semaphore that is released once per retired present. Unlocked
    /// (timer pacing: speed != 100%, unlimited, fast-forward, rewind...) nothing waits on it, so its count grows by one per
    /// present; back at 100% the locked loop used to drain only 8, every remaining count let a "vblank wait" return at
    /// once, frames were presented ahead of the display and queued, and from then on exactly one frame per vblank kept
    /// that queue (up to ~1 s of input lag) full forever - surviving reset/power cycle. Draining it completely on entering
    /// the lock starts the locked loop with an empty queue. (Do not consume it while unlocked: once the app waits on the
    /// object, DXGI holds later Present(0) calls until the vblank, which capped unlimited speed at 60 fps.)
    /// </summary>
    static void DrainVBlankSignals(IFramePresenter p)
    {
        for (int i = 0; i < 100_000 && p.WaitForVBlank(0); i++) { }
    }

    /// <summary>
    /// Auto sync on a variable-refresh display: locking to its "vblank" does not work there - the refresh follows what is
    /// presented (Windows raises it while the mouse cursor moves), so the locked loop misses frames (57-58 fps, audio
    /// dips) whenever it changes. Such displays get VRR pacing instead (timer-paced, presented at once; the display
    /// follows the game's 60.1 Hz). Detected (1) from the EDID's VRR range, if it covers the game's rate and the swap
    /// chain can present immediately, or (2) at run time: while vsync-locked, DWM's refresh drifts more than 5% away from
    /// the rate it had when the lock started on two checks 0.5 s apart. (2) sticks for the session.
    /// </summary>
    void UpdateAutoVrr(IFramePresenter? p, long now)
    {
        if (p is not { Active: true }) return;
        var (min, max) = p.VrrRange;
        bool edid = p.TearingSupported && max > 0 && min <= GameFps + 0.5 && GameFps <= max;
        if (edid != _vrrEdid)
        {
            _vrrEdid = edid;
            if (edid) { AutoVrrReason = $"variable-refresh display ({min:0}-{max:0} Hz)"; if (Sync is SyncMode.Auto or SyncMode.Display) Notice?.Invoke("Sync: " + AutoVrrReason + " - using VRR pacing"); }
            else if (!_vrrSeen) AutoVrrReason = null;
        }
        if (_vrrEdid || _vrrSeen || Sync != SyncMode.Display || !p.TearingSupported) return; // run-time detection needs the vsync lock
        if (!_pacer.Locked) { _dwmHzAtLock = 0; _vrrOdd = 0; return; }
        if (now < _vrrCheckAt) return;
        _vrrCheckAt = now + Stopwatch.Frequency / 2;
        if (!_platform.CompositorRefresh(out double hz) || hz <= 0) return;
        if (_dwmHzAtLock == 0)
        {
            // only trust DWM's clock if it matches this window's monitor when the lock starts (multi-monitor: it may not)
            _dwmHzAtLock = Math.Abs(hz - p.RefreshHz) < p.RefreshHz * 0.01 ? hz : -1;
            return;
        }
        if (_dwmHzAtLock < 0) return;
        _vrrOdd = Math.Abs(hz - _dwmHzAtLock) > _dwmHzAtLock * 0.05 ? _vrrOdd + 1 : 0;
        if (_vrrOdd >= 2)
        {
            _vrrSeen = true;
            AutoVrrReason = $"display refresh changes on its own ({_dwmHzAtLock:0} -> {hz:0} Hz): variable refresh";
            Notice?.Invoke("Sync: " + AutoVrrReason + " - using VRR pacing");
        }
    }

    void IdlePacing()
    {
        _wasLocked = false;
        Presenter?.PresentIfDirty();
    }

    /// <summary>
    /// Audio output stage hook: queues device-rate samples resampled by the dynamic-rate-control ratio (exactly 1 unless
    /// vsync-locked; within 1 +- 0.5% when locked). <paramref name="n"/> frames of <paramref name="channels"/> channels; the
    /// queue fill and target are in frames, so the rate control is the same for mono and stereo. Emulation thread, inside EmuLock.
    /// </summary>
    void EnqueueAudio(float[] buf, int n, int channels)
    {
        var a = _audio!;
        // vsync-locked: the ratio absorbs the display/game rate difference; exact speed: only the audio device's clock drift
        double ratio = _exactAudio ? _pacer.Drc.Update(1.0, a.PreciseQueued, a.TargetSamples)
                                   : _pacer.AudioRatio(a.PreciseQueued, a.TargetSamples, _lockFps);
        _drcResampler.Channels = channels;
        var o = _drcResampler.Process(buf, n, ratio, out int m);
        if (m <= 0) return;
        MasterVolume.Apply(o, m * channels, MasterVolume.Gain(Volume, Muted)); // the resampler's own buffer: the recording has its copy
        a.Enqueue(o, m, channels);
    }

    /// <summary>Hands the frame just copied to Front to the GPU presenter (no-op for GDI, which paints from FrameReady).</summary>
    /// <param name="faster">Running above 100% (fast-forward, unlimited): the frame is only presented if the swap chain can
    /// take it right now (its frame-latency signal is set) and skipped otherwise. A Present on a full queue blocks until the
    /// vblank, which tied unlimited speed to the refresh rate (60-120 fps instead of ~475); and consuming one signal per
    /// present keeps the signal count balanced, so none are banked for the next vsync lock (see DrainVBlankSignals).</param>
    void PresentToDisplay(bool lockedFrame, bool faster = false)
    {
        var p = Presenter;
        if (p is not { Active: true }) return;
        var sync = EffectiveSync;
        if (!lockedFrame && faster && sync != SyncMode.Vrr && !p.WaitForVBlank(0)) return;
        long t0 = Stopwatch.GetTimestamp();
        p.Present(lockedFrame ? _pacer.Interval + (_holdVblank ? 1 : 0) : 0, sync == SyncMode.Vrr);
        _trPresent = Stopwatch.GetTimestamp(); // absolute QPC: comparable with DWM vblank times
        _trPresentUs = (int)Math.Min(1 << 20, (_trPresent - t0) * 1000000 / Stopwatch.Frequency);
        Stats?.Present(_trPresent / (double)Stopwatch.Frequency);
    }

    /// <summary>
    /// Vsync-locked: waits for the vblank that takes the frame just presented. Returns false when the wait did not behave
    /// like a vblank (timeout, or returned far too early: window hidden / occluded); timer pacing is then used for a second.
    /// </summary>
    bool WaitVBlank(Stopwatch sw, long freq)
    {
        var p = Presenter;
        if (p == null) return false;
        bool ok = p.WaitForVBlank(100);
        long t = sw.ElapsedTicks;
        Trace?.Add((_trStart, _trPresent, Stopwatch.GetTimestamp(), 1 | (ok ? 0 : 2) | (Math.Min(_trPresentUs, 65535) << 4)));
        double expect = _pacer.Interval / _pacer.Vsync.Hz;
        bool early = _lastVblank != 0 && (t - _lastVblank) < expect * 0.5 * freq;
        _lastVblank = t;
        if (!ok || early)
        {
            if (++_badWaits >= 3) { _vsyncBadUntil = t + freq; _badWaits = 0; }
            return false;
        }
        _badWaits = 0;
        _pacer.Vsync.Tick(t / (double)freq);
        return true;
    }
    int _badWaits;
}
