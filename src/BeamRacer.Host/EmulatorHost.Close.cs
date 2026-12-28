using NesCore;

namespace NesEmu;

// Close game (File > Close game, the CloseGame hotkey) and the automatic save states (NesCore.AutoStates): the "on close" state
// written before a game is closed or replaced and when the app quits, the periodic autosave, and loading either back.
public sealed partial class EmulatorHost
{
    /// <summary>Write an auto state when a game is closed, replaced or the app quits (setting "Save state on close").</summary>
    public volatile bool AutoStateOnClose = true;
    /// <summary>The periodic autosave's clock (its interval is the setting; 0 = off).</summary>
    public readonly AutoSaveClock AutoSave = new();
    /// <summary>Periodic auto states written in the background (count, for the selftest).</summary>
    public int AutoSavesWritten;
    long _autoTick;
    bool _reinserting;
    volatile bool _exitStateWritten;
    Task _autoWrite = Task.CompletedTask;

    /// <summary>The running game's files without suffix (the numbered slots add ".ss0"...), or null for a game with no save identity.</summary>
    string? SaveBase => RomPath == null ? null : Path.Combine(Settings.SaveDir, RomName);

    /// <summary>The file of an auto state of the running game (0 = on close, 1..3 periodic), or null.</summary>
    public string? AutoStatePath(int index) => SaveBase is { } b ? AutoStates.PathFor(b, index) : null;

    /// <summary>The auto states of the running game, newest first.</summary>
    public List<(int Index, string Path, DateTime Time)> AutoStateList() => SaveBase is { } b ? AutoStates.List(b) : [];

    /// <summary>Why no auto state can be written for the running game now (null: it can).</summary>
    public string? AutoStateSkipReason() => AutoStates.SkipReason(_core.IsLoaded, RomPath != null, Hardcore,
        Netplay is { Role: NesCore.NetplayRole.Client }, Movies.Mode == MovieMode.Playing, Nsf != null);

    /// <summary>Writes the "on close" auto state of the running game when the setting is on. Returns a notice for the user when it
    /// was skipped or failed, else null. Takes EmuLock.</summary>
    public string? SaveCloseState()
    {
        if (!AutoStateOnClose) return null;
        lock (EmuLock)
        {
            if (!_core.IsLoaded) return null;
            if (AutoStateSkipReason() is { } why) return "No auto state saved: " + why;
            var path = AutoStatePath(0)!;
            try
            {
                var data = _core.SaveState();
                AutoStates.Write(path, data, _core.FrameBuffer, _core.FrameWidth, _core.FrameHeight);
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                return "The auto state could not be saved: " + e.Message;
            }
        }
    }

    /// <summary>The app is quitting: the "on close" auto state, once (the window calls this before its exit sync; <see cref="Dispose"/>
    /// writes it when the window did not).</summary>
    public string? SaveExitState()
    {
        if (_exitStateWritten) return null;
        _exitStateWritten = true;
        var note = SaveCloseState();
        WaitAutoSave();
        return note;
    }

    /// <summary>Loads an auto state of the running game (0 = on close, 1..3 periodic). Throws as <see cref="LoadState"/> does.</summary>
    public void LoadAutoState(int index)
    {
        var path = AutoStatePath(index) ?? throw new InvalidOperationException("No ROM loaded");
        LoadStateFile(path, -1);
    }

    /// <summary>The periodic autosave, once per finished frame on the emulation thread (EmuLock held): when the running time since
    /// the last one reaches the interval, the state is taken here (a frame boundary; it takes about a millisecond) and written,
    /// with its thumbnail, on a worker so the frame is not held up. Skipped while paused (the clock does not run) and where states
    /// are not allowed (<see cref="AutoStateSkipReason"/>).</summary>
    void AutoSaveTick()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double dt = _autoTick == 0 ? 0 : (now - _autoTick) / (double)System.Diagnostics.Stopwatch.Frequency;
        _autoTick = now;
        if (!AutoSave.Tick(dt, !Paused && Tas == null)) return;
        if (AutoStateSkipReason() != null || SaveBase is not { } b || !_autoWrite.IsCompleted) return;
        byte[] data;
        try { data = _core.SaveState(); }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException) { return; }
        var frame = (uint[])_core.FrameBuffer.Clone();
        int w = _core.FrameWidth, h = _core.FrameHeight;
        _autoWrite = Task.Run(() =>
        {
            int slot = AutoStates.NextPeriodic(i => AutoStates.TimeOf(b, i));
            try { AutoStates.Write(AutoStates.PathFor(b, slot), data, frame, w, h); Interlocked.Increment(ref AutoSavesWritten); }
            catch (IOException e) { Notice?.Invoke("Autosave failed: " + e.Message); }
            catch (UnauthorizedAccessException e) { Notice?.Invoke("Autosave failed: " + e.Message); }
        });
    }

    /// <summary>A game is about to be replaced or the app quits: its "on close" auto state, with a notice when it was skipped.</summary>
    void LeavingGame()
    {
        if (_reinserting) return;
        if (SaveCloseState() is { } note) Notice?.Invoke(note);
        WaitAutoSave();
        AutoSave.Restart();
    }

    /// <summary>Waits for a periodic autosave being written (closing, tests).</summary>
    public void WaitAutoSave() { try { _autoWrite.Wait(5000); } catch (AggregateException) { } }

    /// <summary>
    /// Close game: writes the "on close" auto state, then ends everything that belongs to the game, in this order: the video
    /// recording (finished), the movie (recording or playback), the TAS editor session, Lua scripts, the netplay session (a proper
    /// leave), the RetroAchievements session (UnloadGame), the cheats; then writes the battery save, the FDS disk and the
    /// Commodore disk overlays (and every other core's NVRAM through the battery path), lets go of the camera, tilt and keyboard
    /// capture, drops the rewind history and the run-ahead state, empties the console and clears the picture to the idle screen.
    /// Returns a notice for the user (an auto state that was skipped), or null. Nothing of the game stays referenced.
    /// </summary>
    public string? CloseGame()
    {
        if (!_core.IsLoaded) return null;
        string? note = SaveCloseState();
        WaitAutoSave();
        EndVideo("The game was closed");
        DisconnectNetplay();
        Achievements?.UnloadGame();
        lock (EmuLock)
        {
            StopMovieLocked();
            Tas?.Stop(_core); Tas = null;
            Lua.Stop();
            Nes.Cheats.Items.Clear(); Nes.Cheats.Changed();
            Nes.Watch.Items.Clear(); Nes.Watch.Changed();
            SaveBattery(); // battery RAM, FDS disk, Commodore disk overlays, NVRAM
            KeyboardCapture = false;
            ReleaseCamera();
            if (NesActive) LeaveNes();
            else { LeaveCartCore(); Nes.Eject(); }
            DropGameState();
            RomPath = null; PatchPath = null; EphemeralName = null; PatchStatus = null;
            _lastSaved = null;
            lock (FrontLock) { Array.Clear(Front); HdValid = false; FrontIdxValid = false; }
            Paused = false;
            Interlocked.Exchange(ref FramesRun, 0);
        }
        _saves.Flush(all: true); // the battery save and disk staged above, written outside EmuLock, before the game is let go
        RaiseFaultNotice(); // a plugin fault the save recorded (EmulatorHost.Plugins.cs)
        ClearAudio();
        AutoSave.Restart();
        return note;
    }

    /// <summary>Rewind history and run-ahead snapshots of the game that is going away (EmuLock).</summary>
    void DropGameState()
    {
        ResetRewind();
        _aheadState.SetLength(0);
        _aheadState.Capacity = 0;
    }
}
