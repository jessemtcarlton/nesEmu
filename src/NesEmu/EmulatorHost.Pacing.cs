using System.Diagnostics;
using NesCore.Audio;
using NesCore.Pacing;

namespace NesEmu;

/// <summary>A GPU view the emulation thread draws to and (when vsync-locked) waits on. Implemented by DisplayControl's Direct3D path.</summary>
public interface IFramePresenter
{
    /// <summary>The presenter draws the game (false: the GDI view paints from FrameReady as before).</summary>
    bool Active { get; }
    /// <summary>Waiting for a vblank means something right now (window shown, not minimized).</summary>
    bool CanWaitVBlank { get; }
    /// <summary>OS refresh rate of the monitor showing the view (0 = unknown).</summary>
    double RefreshHz { get; }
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
    public enum SyncMode { Auto = 0, Timer = 1, Vrr = 2 }

    /// <summary>GPU view (null = GDI). Set from the UI thread.</summary>
    public volatile IFramePresenter? Presenter;
    /// <summary>Auto: lock to the display's vblank when its refresh matches (DRC); Timer: always timer pacing; Vrr: timer pacing,
    /// frames presented immediately (tearing allowed) so a G-Sync / FreeSync display refreshes at the game's rate.</summary>
    public volatile SyncMode Sync;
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

    /// <summary>
    /// Registers the emulation thread with the Multimedia Class Scheduler ("Games" task), as games and audio engines do: it
    /// then preempts ordinary threads, so a busy machine (builds, browsers) no longer delays a frame past its vblank.
    /// </summary>
    static void JoinMmcss()
    {
        try { uint idx = 0; AvSetMmThreadCharacteristics("Games", ref idx); } catch { }
    }

    double GameFps => Nes.Region == NesCore.Region.Pal ? PalFps : NtscFps;

    /// <summary>Top of each loop iteration: lock to vblank or not for the coming frame.</summary>
    void ChoosePacing(int speed, bool ff, bool netplay, bool step, long now)
    {
        _trStart = Stopwatch.GetTimestamp();
        var p = Presenter;
        bool eligible = p is { Active: true, CanWaitVBlank: true } && Sync == SyncMode.Auto && speed == 100 && !ff && !netplay && !step
                        && !IsRewinding && FrameSkip <= 0 && now >= _vsyncBadUntil;
        if (p != null && p.RefreshHz > 0) _pacer.Vsync.Nominal = p.RefreshHz;
        _pacer.Update(eligible, GameFps);
        if (_pacer.Locked && !_wasLocked)
        {
            DrainVBlankSignals(p!); // start the lock with an empty frame queue (see DrainVBlankSignals)
            _lastVblank = 0;
        }
        _wasLocked = _pacer.Locked;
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

    void IdlePacing()
    {
        _wasLocked = false;
        Presenter?.PresentIfDirty();
    }

    /// <summary>
    /// Audio output stage hook: queues device-rate samples resampled by the dynamic-rate-control ratio (exactly 1 unless
    /// vsync-locked; within 1 +- 0.5% when locked). Emulation thread, inside EmuLock.
    /// </summary>
    void EnqueueAudio(float[] buf, int n)
    {
        var a = _audio!;
        double ratio = _pacer.AudioRatio(a.PreciseQueued, AudioOutput.TargetSamples, GameFps);
        var o = _drcResampler.Process(buf, n, ratio, out int m);
        if (m > 0) a.Enqueue(o, m);
    }

    /// <summary>Hands the frame just copied to Front to the GPU presenter (no-op for GDI, which paints from FrameReady).</summary>
    /// <param name="faster">Running above 100% (fast-forward, unlimited): the frame is only presented if the swap chain can
    /// take it right now (its frame-latency signal is set) and skipped otherwise. A Present on a full queue blocks until the
    /// vblank, which tied unlimited speed to the refresh rate (60-120 fps instead of ~475); and consuming one signal per
    /// present keeps the signal count balanced, so none are banked for the next vsync lock (see DrainVBlankSignals).</param>
    void PresentToDisplay(bool lockedFrame, Stopwatch sw, bool faster = false)
    {
        var p = Presenter;
        if (p is not { Active: true }) return;
        if (!lockedFrame && faster && Sync != SyncMode.Vrr && !p.WaitForVBlank(0)) return;
        long t0 = Stopwatch.GetTimestamp();
        p.Present(lockedFrame ? _pacer.Interval : 0, Sync == SyncMode.Vrr);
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
