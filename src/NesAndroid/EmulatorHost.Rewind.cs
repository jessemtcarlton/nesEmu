using NesCore;

namespace NesAndroid;

// Rewind support. Everything except the volatile flags runs on the emulation thread under EmuLock.
public sealed unsafe partial class EmulatorHost
{
    RewindBuffer? _rewind;
    bool _wasRewinding, _rewindRefusalSaid, _rewindScrub;
    /// <summary>The history came from a save state's file (RewindPlan.AfterLoad): a rewind into it that fails drops it.</summary>
    bool _rewindFromFile;
    byte[]? _rewindUndo;

    /// <summary>Master switch (persisted by MainActivity). When off nothing is captured and the button is ignored.</summary>
    public volatile bool RewindEnabled = true;
    public volatile bool IsRewinding;
    /// <summary>Snapshots stepped back per shown frame (1, 2, 4 or 8; persisted by MainActivity).</summary>
    public volatile int RewindSpeed = 1;
    /// <summary>History length in seconds (30 to 600; persisted by MainActivity); a change keeps the history that still fits.</summary>
    public volatile int RewindSeconds = 30;
    /// <summary>Save states also store the rewind history (persisted by MainActivity).</summary>
    public volatile bool RewindInStates;

    /// <summary>UI thread: what the history costs the running game at <paramref name="seconds"/> (the menu's memory line).</summary>
    public string RewindMemoryText(int seconds) { lock (EmuLock) return RewindPlan.MemoryText(_rewind, seconds, RewindPlan.Budget(true)); }
    /// <summary>UI thread: what keeping the history in states adds to each state of the running game.</summary>
    public string RewindStateText() { lock (EmuLock) return RewindPlan.StateText(_rewind); }

    void ResetRewind() { _rewind?.Clear(); _rewindFromFile = false; }

    void RewindCapture()
    {
        if (!RewindEnabled || Hardcore) { _rewind = null; _rewindFromFile = false; return; }
        int seconds = RewindBuffer.ValidLength(RewindSeconds), interval = RewindPlan.Interval(_core.System, true);
        long budget = RewindPlan.Budget(true);
        if (_rewind == null || (_rewind.Count == 0 && _rewind.Interval != interval)) _rewind = new RewindBuffer(seconds, interval, budget);
        else _rewind.Reconfigure(seconds, budget);
        _rewind.Capture(_core);
    }

    /// <summary>Rewind is held and can act (before the frame's pacing is chosen: a rewind is paced at the normal speed, and
    /// fast-forward held with it scrubs instead).</summary>
    bool RewindHeldNow() => RewindEnabled && !Hardcore && _rewind != null && _input.RewindHeld;

    /// <summary>If the rewind button is held, steps back (the speed's snapshots, times RewindBuffer.ScrubFactor while
    /// fast-forward is held) and returns true (caller skips normal emulation).</summary>
    bool RewindTick()
    {
        bool held = RewindEnabled && _input.RewindHeld;
        if (RewindRefusal.Notice(held, Hardcore, ref _rewindRefusalSaid)) HardcoreBlocks("Rewind");
        if (held && _rewind != null && !Hardcore)
        {
            // false = at oldest snapshot: keep showing it (silent). Otherwise the APU holds the re-rendered frame's sound, which
            // the loop plays reversed: the rewind sound (EmulatorHost.cs)
            if (!StepBack()) _core.ClearAudio();
            IsRewinding = _wasRewinding = true;
            return true;
        }
        if (_wasRewinding) { _wasRewinding = IsRewinding = false; Achievements?.OnStateLoaded(); }
        return false;
    }

    /// <summary>One rewind step. Into history read from a file: if its snapshot fails to run (a damaged or hand-made file), the
    /// console goes back to where the rewind started and the history is dropped.</summary>
    bool StepBack()
    {
        int steps = RewindBuffer.StepsPerFrame(RewindSpeed, _rewindScrub);
        if (!_rewindFromFile) return _rewind!.StepBack(_core, keepAudio: true, steps);
        if (!_wasRewinding) { var ms = new MemoryStream(); _core.SaveStateRaw(ms); _rewindUndo = ms.ToArray(); }
        try { return _rewind!.StepBack(_core, keepAudio: true, steps); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (_rewindUndo != null) _core.LoadStateRaw(_rewindUndo);
            _rewind = null; _rewindFromFile = false;
            Notice?.Invoke("The rewind history from the save state could not be played back and was dropped");
            return false;
        }
    }

    /// <summary>The state file for a slot: the state, and the history when "Save states keep rewind history" is on (under EmuLock).</summary>
    byte[] StateFileBytes(byte[] state) => RewindPlan.StateFile(state, _core, RewindEnabled && !Hardcore ? _rewind : null, RewindInStates);

    /// <summary>After a state file's console state was loaded: its history, if it has one that fits (under EmuLock).</summary>
    void LoadStateHistory(ReadOnlyMemory<byte>? history, int version)
    {
        ResetRewind();
        if (!RewindEnabled || Hardcore) return;
        var rb = RewindPlan.AfterLoad(_core, history, version, RewindBuffer.ValidLength(RewindSeconds), RewindPlan.Budget(true), out var note);
        if (note != null) Notice?.Invoke(note);
        if (rb == null) return;
        _rewind = rb;
        _rewindFromFile = true;
    }
}
