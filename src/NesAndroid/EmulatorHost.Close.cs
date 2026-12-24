using NesCore;

namespace NesAndroid;

// Close game (the menu's Close game row) and the automatic save states (NesCore.AutoStates), as in the desktop app's
// EmulatorHost.Close.cs: the "on close" state written before a game is closed or replaced, when the app leaves the screen
// (onStop: Android may end the process afterwards) and when it quits; the periodic autosave; loading either back.
public sealed unsafe partial class EmulatorHost
{
    /// <summary>Write an auto state when a game is closed, replaced, or the app stops or quits (setting "Save state on close").</summary>
    public volatile bool AutoStateOnClose = true;
    /// <summary>The periodic autosave's clock (its interval is the setting; 0 = off).</summary>
    public readonly AutoSaveClock AutoSave = new();
    long _autoTick;
    bool _reinserting;
    Task _autoWrite = Task.CompletedTask;

    string? SaveBasePath => SaveBase == null ? null : System.IO.Path.Combine(_saveDir, SaveBase);

    /// <summary>The file of an auto state of the running game (0 = on close, 1..3 periodic), or null.</summary>
    public string? AutoStatePath(int index) => SaveBasePath is { } b ? AutoStates.PathFor(b, index) : null;

    /// <summary>The auto states of the running game, newest first.</summary>
    public List<(int Index, string Path, DateTime Time)> AutoStateList() => SaveBasePath is { } b ? AutoStates.List(b) : [];

    /// <summary>Why no auto state can be written for the running game now (null: it can).</summary>
    public string? AutoStateSkipReason() => AutoStates.SkipReason(_core.IsLoaded, SaveBase != null, Hardcore,
        Netplay is { Role: NetplayRole.Client }, Movies.Mode == MovieMode.Playing, Nsf != null);

    /// <summary>Writes the "on close" auto state when the setting is on. Returns a notice when it was skipped or failed, else null.</summary>
    public string? SaveCloseState()
    {
        if (!AutoStateOnClose) return null;
        lock (EmuLock)
        {
            if (!_core.IsLoaded) return null;
            if (AutoStateSkipReason() is { } why) return "No auto state saved: " + why;
            try
            {
                AutoStates.Write(AutoStatePath(0)!, _core.SaveState(), _core.FrameBuffer, _core.FrameWidth, _core.FrameHeight);
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                return "The auto state could not be saved: " + e.Message;
            }
        }
    }

    /// <summary>A game is about to be replaced: its "on close" auto state (not for a power cycle on new settings).</summary>
    void LeavingGame()
    {
        if (_reinserting) return;
        if (SaveCloseState() is { } note) Notice?.Invoke(note);
        WaitAutoSave();
        AutoSave.Restart();
    }

    /// <summary>Waits for a periodic autosave being written.</summary>
    public void WaitAutoSave() { try { _autoWrite.Wait(5000); } catch (AggregateException) { } }

    /// <summary>Loads an auto state of the running game (0 = on close, 1..3 periodic); false when it does not exist. Throws as
    /// <see cref="LoadState"/> does.</summary>
    public bool LoadAutoState(int index) => AutoStatePath(index) is { } p && LoadStateFile(p, -1);

    /// <summary>The periodic autosave, once per finished frame on the emulation thread (EmuLock held): the state is taken at this
    /// frame boundary and written, with its thumbnail, on a worker. The clock runs only while the game runs.</summary>
    void AutoSaveTick()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double dt = _autoTick == 0 ? 0 : (now - _autoTick) / (double)System.Diagnostics.Stopwatch.Frequency;
        _autoTick = now;
        if (!AutoSave.Tick(dt, true)) return;
        if (AutoStateSkipReason() != null || SaveBasePath is not { } b || !_autoWrite.IsCompleted) return;
        byte[] data;
        try { data = _core.SaveState(); }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException) { return; }
        var frame = (uint[])_core.FrameBuffer.Clone();
        int w = _core.FrameWidth, h = _core.FrameHeight;
        _autoWrite = Task.Run(() =>
        {
            int slot = AutoStates.NextPeriodic(i => AutoStates.TimeOf(b, i));
            try { AutoStates.Write(AutoStates.PathFor(b, slot), data, frame, w, h); }
            catch (IOException e) { Notice?.Invoke("Autosave failed: " + e.Message); }
            catch (UnauthorizedAccessException e) { Notice?.Invoke("Autosave failed: " + e.Message); }
        });
    }

    /// <summary>
    /// Close game: writes the "on close" auto state, then ends the video recording, the netplay session (a proper leave), the
    /// RetroAchievements session (UnloadGame), the movie, Lua scripts and the cheats; writes the battery save, FDS disk, Commodore
    /// disk overlays and NVRAM; lets go of the camera, tilt and shake sensors and the keyboard; drops the rewind history and the
    /// run-ahead state; empties the console and clears the picture. Returns a notice for the user, or null.
    /// </summary>
    public string? CloseGame()
    {
        if (!_core.IsLoaded) return null;
        string? note = SaveCloseState();
        WaitAutoSave();
        if (StopVideo() is { } msg) VideoEnded?.Invoke(msg);
        DisconnectNetplay();
        Achievements?.UnloadGame();
        lock (EmuLock)
        {
            StopMovieLocked();
            Lua.Stop();
            Nes.Cheats.Items.Clear(); Nes.Cheats.Changed();
            Nes.Watch.Items.Clear(); Nes.Watch.Changed();
            SaveBattery(); // battery RAM, FDS disk, Commodore disk overlays, NVRAM
            ReleaseSensors();
            if (NesActive) LeaveNes();
            else { LeaveCartCore(); Nes.Eject(); }
            ResetRewind();
            _aheadState.SetLength(0);
            _aheadState.Capacity = 0;
            _lastRom = null;
            RomName = null; PatchName = null; SaveBase = null; EphemeralName = null; GameTitle = null; PatchStatus = null;
            _saveFile = null; _lastSaved = null;
            FramesRun = 0;
            UserPaused = false;
            new Span<uint>(_pix, W * H).Clear();
            _hdValid = false;
            _redraw = true;
        }
        _saves.Flush(all: true); // the battery save and disk staged above, written outside EmuLock
        RaiseFaultNotice();
        _input.ReleaseLocks();
        AutoSave.Restart();
        return note;
    }
}
