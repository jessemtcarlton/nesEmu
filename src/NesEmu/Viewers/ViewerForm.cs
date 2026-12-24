using NesCore;
using System.Globalization;

namespace NesEmu.Viewers;

/// <summary>
/// Base for debug windows. Every open viewer refreshes once per presented emulator frame (EmulatorHost.FrameReady, at most
/// ~60/s, which is as often as anything can change).
/// Scheduling: the emulation thread only raises a flag and wakes the UI thread; the refresh itself runs from
/// <see cref="Application.Idle"/>, i.e. after Windows has handled pending input and repaints (WM_PAINT is only generated
/// when the message queue is empty). So viewers can never starve the game window or the mouse/keyboard: if all open viewers
/// together cost more than a frame, they simply skip frames. A slow fallback timer keeps paused/stepped state and user
/// edits current. Never blocks the emulation thread.
/// </summary>
public abstract class ViewerForm : Form
{
    protected readonly EmulatorHost Host;
    protected Nes Nes => Host.Nes;
    /// <summary>The running core, for the viewers that work on any system (the interfaces in NesCore.Inspect).</summary>
    protected NesCore.Systems.IConsoleCore Core => Host.Core;
    readonly System.Windows.Forms.Timer _timer = new();

    // ---- shared frame-driven scheduler (UI thread state, except the two flags) ----
    static readonly List<ViewerForm> Open = new();
    static int _frameFlag, _wakeQueued;
    static bool _idleHooked;
    static readonly bool Trace = Environment.GetEnvironmentVariable("NES_TRACE_VIEW") == "1";

    readonly NesCore.Systems.ConsoleSystem _system;

    protected ViewerForm(EmulatorHost host, string title)
    {
        Host = host;
        _system = host.RunningSystem;
        Text = title;
        Font = new Font("Segoe UI", 9f);
        StartPosition = FormStartPosition.Manual;
        ShowIcon = false;
        _timer.Interval = RefreshInterval;
        _timer.Tick += (_, _) => { if (Environment.TickCount64 - _lastRefresh >= RefreshInterval) SafeRefresh(); };
        Load += (_, _) =>
        {
            SafeRefresh();
            _timer.Start();
            if (Open.Count == 0) host.FrameReady += OnFrame;
            Open.Add(this);
            if (!_idleHooked) { Application.Idle += OnIdle; _idleHooked = true; }
        };
        FormClosed += (_, _) =>
        {
            Open.Remove(this);
            if (Open.Count == 0) host.FrameReady -= OnFrame;
            _timer.Dispose();
        };
    }

    /// <summary>Emulation thread: note that a new frame exists and wake the UI thread once (Idle needs a message to follow).</summary>
    static void OnFrame()
    {
        Volatile.Write(ref _frameFlag, 1);
        if (Interlocked.Exchange(ref _wakeQueued, 1) != 0) return;
        var f = Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;
        if (f == null || f.IsDisposed || !f.IsHandleCreated) { Volatile.Write(ref _wakeQueued, 0); return; }
        try { f.BeginInvoke(() => Volatile.Write(ref _wakeQueued, 0)); }
        catch (Exception) { Volatile.Write(ref _wakeQueued, 0); }
    }

    /// <summary>UI thread, queue empty (input and paints done): refresh every open viewer if a frame arrived.</summary>
    static void OnIdle(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _frameFlag, 0) == 0) return;
        foreach (var v in Open.ToArray()) v.SafeRefresh();
    }

    /// <summary>Refresh now (also used by --selftest).</summary>
    public void SafeRefresh()
    {
        _lastRefresh = Environment.TickCount64;
        if (IsDisposed || !Visible && !Created) return;
        // a viewer belongs to the system it opened on: another system's core would make its reads meaningless (checked first,
        // so a minimized viewer on a closed system is closed too)
        if (Host.RunningSystem != _system) { Close(); return; }
        if (WindowState == FormWindowState.Minimized) return;
        long t0 = Trace ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        // every core read of a viewer runs under EmuLock, so the emulation thread never changes a size or a buffer between two reads
        try { lock (Host.EmuLock) RefreshView(); }
        catch (Exception) { RefreshFailures++; /* racy reads of live emulator state may fail transiently; the selftest counts them */ }
        if (Trace) { Update(); Console.Error.WriteLine("T " + GetType().Name + " " + System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds.ToString("0.00", CultureInfo.InvariantCulture) + " " + Environment.TickCount64); }
    }

    protected abstract void RefreshView();

    /// <summary>Refreshes that threw (a racy read of live state can; the selftest expects none while the viewer is open).</summary>
    public int RefreshFailures { get; private set; }

    long _lastRefresh;

    /// <summary>Fallback refresh period in ms when no frames arrive (paused, stopped in the debugger).</summary>
    protected virtual int RefreshInterval => 200;

    protected static void DoubleBuffer(Control c)
    {
        typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(c, true);
    }
}
