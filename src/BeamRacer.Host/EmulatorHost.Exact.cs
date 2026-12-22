using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NesEmu;

/// <summary>
/// Exact-speed pacing (Sync: automatic / timer / VRR - everything but "lock to display refresh"):
/// - The emulation thread keeps an absolute schedule: frame k starts at start + k * (1 / 60.0988 s) (PAL 50.007), so emulated
///   time follows the wall clock exactly. It never waits on the GPU: frames are handed to a separate present thread, so a
///   blocked Present (window being dragged or resized, the system menu open, alt-tab, DWM busy) freezes the picture for a
///   moment but never the emulation or the sound.
/// - Late frames (the thread was starved: GC, a busy machine) are caught up by running frames back to back without showing
///   them, up to <see cref="MaxCatchUpSeconds"/> behind; beyond that (sleep/resume, a debugger) the schedule restarts.
/// - The audio device's clock never exactly matches the PC's: its queue is steered by resampling within +-0.5%
///   (dynamic rate control), not by changing the emulation speed.
/// Every slip is counted and flashes the slowdown indicator (<see cref="AlertActive"/>): a red mark at the picture's top left.
/// </summary>
public sealed partial class EmulatorHost
{
    /// <summary>Behind by more than this: give up catching up (the time is lost) and restart the schedule.</summary>
    public const double MaxCatchUpSeconds = 1.0;

    /// <summary>Frames that started more than one frame late and had to be caught up (emulation was slowed, then recovered).</summary>
    public long SlowEvents;
    /// <summary>Times the emulation fell too far behind and real time was dropped; <see cref="DroppedMs"/> in total.</summary>
    public long DropEvents, DroppedMs;
    /// <summary>Audible gaps (audio device underruns) so far.</summary>
    public long AudioGaps => _audio?.Starved ?? 0;
    /// <summary>Show the slowdown indicator (View menu).</summary>
    public volatile bool ShowSlowdownIndicator = true;
    long _alertUntil, _lastGaps;
    bool _catchingUp;

    /// <summary>The slowdown indicator should be lit now (a slip in the last half second).</summary>
    public bool AlertActive => ShowSlowdownIndicator && Stopwatch.GetTimestamp() < Volatile.Read(ref _alertUntil);
    void Alert() => Volatile.Write(ref _alertUntil, Stopwatch.GetTimestamp() + Stopwatch.Frequency / 2);

    /// <summary>One line for the status bar / tooltip.</summary>
    public string SlowdownSummary => $"slowed {SlowEvents}x, dropped {DropEvents}x ({DroppedMs} ms), audio gaps {AudioGaps}";

    /// <summary>After each frame: an audio gap since the last frame also lights the indicator.</summary>
    void CheckAudioGaps()
    {
        long g = AudioGaps;
        if (g != _lastGaps) { if (g > _lastGaps) Alert(); _lastGaps = g; }
    }

    /// <summary>
    /// Exact pacing: the frame just run was due at <paramref name="due"/>; returns the start of the next one, sleeping until then
    /// unless the emulation is behind (then the next frame runs at once, catching up).
    /// </summary>
    long ExactNext(long due, double frameTicks, Stopwatch sw, long freq)
    {
        long next = due + (long)Math.Round(frameTicks);
        long now = sw.ElapsedTicks;
        long behind = now - next;
        if (behind > MaxCatchUpSeconds * freq)
        {
            DropEvents++;
            DroppedMs += behind * 1000 / freq;
            Alert();
            _catchingUp = false;
            _audio?.TrimTo(_audio.TargetSamples); // the device played silence meanwhile; start again at the normal latency
            return now;
        }
        if (behind > frameTicks)
        {
            if (!_catchingUp) { _catchingUp = true; SlowEvents++; }
            Alert();
            return next; // run the next frame immediately
        }
        if (_catchingUp)
        {
            _catchingUp = false;
            // the frames run back to back queued their audio at once: drop what is above the normal latency
            _audio?.TrimTo(_audio.TargetSamples);
        }
        WaitUntil(next, sw, freq);
        return next;
    }

    // ------------------------------------------------------------------ precise waiting
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern Microsoft.Win32.SafeHandles.SafeWaitHandle CreateWaitableTimerExW(IntPtr attrs, string? name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetWaitableTimerEx(Microsoft.Win32.SafeHandles.SafeWaitHandle timer, ref long dueTime, int period, IntPtr completion, IntPtr arg, IntPtr wakeContext, uint tolerableDelay);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(Microsoft.Win32.SafeHandles.SafeWaitHandle h, uint ms);
    const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 2, TIMER_ALL_ACCESS = 0x1F0003;
    Microsoft.Win32.SafeHandles.SafeWaitHandle? _timer; // high-resolution waitable timer (null = not available)
    bool _timerTried;
    const uint WaitFailed = 0xFFFFFFFF;

    /// <summary>
    /// Sleeps until <paramref name="target"/> (Stopwatch ticks): a high-resolution waitable timer (Windows 10 1803+, ~0.5 ms
    /// accurate, no timeBeginPeriod needed) for all but the last ~0.6 ms, then a short spin for the exact moment.
    /// </summary>
    void WaitUntil(long target, Stopwatch sw, long freq)
    {
        if (!_timerTried)
        {
            _timerTried = true;
            if (OperatingSystem.IsWindows()) // elsewhere Thread.Sleep and the spin below
                try { _timer = CreateWaitableTimerExW(IntPtr.Zero, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS); } catch (EntryPointNotFoundException) { _timer = null; }
            if (_timer is { IsInvalid: true }) { _timer.Dispose(); _timer = null; }
        }
        long spin = freq * 6 / 10000; // 0.6 ms
        while (true)
        {
            long rem = target - sw.ElapsedTicks;
            if (rem <= 0) return;
            if (rem > spin)
            {
                long sleepTicks = rem - spin;
                if (_timer != null)
                {
                    long due = -(sleepTicks * 10_000_000 / freq); // relative, 100 ns units
                    if (due < 0 && SetWaitableTimerEx(_timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0)) { if (WaitForSingleObject(_timer, 1000) != WaitFailed) continue; _timer.Dispose(); _timer = null; } // a failed wait: fall back to Sleep
                }
                Thread.Sleep(rem > freq / 500 ? 1 : 0);
            }
            else Thread.SpinWait(30);
        }
    }

    // ------------------------------------------------------------------ present thread
    Thread? _presentThread;
    readonly AutoResetEvent _presentEvt = new(false);
    volatile int _presentReq; // 0 none, 1 frame, 2 frame (faster than 100%: only if the swap chain has room)
    volatile bool _presentQuit;

    /// <summary>Hands the frame in Front to the present thread (never blocks the emulation).</summary>
    void PresentAsync(bool faster)
    {
        if (Presenter is not { Active: true }) return;
        if (_presentThread == null)
        {
            _presentThread = new Thread(() => RunInMmcss(PresentLoop)) { IsBackground = true, Name = "Present", Priority = ThreadPriority.AboveNormal };
            _presentThread.Start();
        }
        _presentReq = faster ? 2 : 1;
        _presentEvt.Set();
    }

    void PresentLoop()
    {
        while (!_presentQuit)
        {
            _presentEvt.WaitOne(100);
            if (_presentQuit) break;
            int req = Interlocked.Exchange(ref _presentReq, 0);
            var p = Presenter;
            if (req == 0 || p is not { Active: true }) continue;
            try
            {
                var sync = EffectiveSync;
                // faster than 100%: present only if the swap chain can take it now (see PresentToDisplay)
                if (req == 2 && sync != SyncMode.Vrr && !p.WaitForVBlank(0)) continue;
                long t0 = Stopwatch.GetTimestamp();
                p.Present(0, sync == SyncMode.Vrr);
                long t1 = Stopwatch.GetTimestamp();
                Interlocked.Exchange(ref _presentUs, (t1 - t0) * 1_000_000 / Stopwatch.Frequency);
                Stats?.Present(t1 / (double)Stopwatch.Frequency);
            }
            catch (Exception ex) { Notice?.Invoke("Display: " + ex.Message); }
        }
    }
    long _presentUs;
    /// <summary>How long the last present took on the present thread (µs): long values = the display was not taking frames.</summary>
    public long LastPresentMicroseconds => Interlocked.Read(ref _presentUs);

    void StopPresentThread()
    {
        _presentQuit = true;
        _presentEvt.Set();
        _presentThread?.Join(500);
        _timer?.Dispose(); _timer = null;
    }
}
