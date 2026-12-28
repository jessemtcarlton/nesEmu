using NesCore;
using NesCore.Audio;

namespace NesEmu;

// Rewind support for the emulation thread (hold Backspace). All members below run on the emulation thread under EmuLock.
public sealed partial class EmulatorHost
{
    RewindBuffer? _rewind;
    bool _wasRewinding, _rewindRefusalSaid, _rewindScrub;
    /// <summary>The history came from a save state's file (RewindPlan.AfterLoad): a rewind into it that fails drops it.</summary>
    bool _rewindFromFile;
    byte[]? _rewindUndo;

    /// <summary>Test seam: the selftest holds rewind without a key (null: the input's state).</summary>
    internal bool? RewindHeldForTest;

    /// <summary>Master switch (persisted in Settings). When off nothing is captured.</summary>
    public volatile bool RewindEnabled = true;
    /// <summary>Snapshots stepped back per shown frame (1, 2, 4 or 8; Settings.RewindSpeed).</summary>
    public volatile int RewindSpeed = 1;
    /// <summary>History length in seconds (Settings.RewindSeconds); a change keeps the history that still fits.</summary>
    public volatile int RewindSeconds = 30;
    /// <summary>Save states also store the rewind history (Settings.RewindInStates).</summary>
    public volatile bool RewindInStates;
    /// <summary>True while the rewind key is held and history is being played backwards.</summary>
    public volatile bool IsRewinding;
    /// <summary>Seconds of history currently available.</summary>
    public double RewindSecondsAvailable => _rewind?.SecondsAvailable ?? 0;

    /// <summary>UI thread: what the history costs the running game at <paramref name="seconds"/> (the settings' memory line).</summary>
    public string RewindMemoryText(int seconds) { lock (EmuLock) return RewindPlan.MemoryText(_rewind, seconds, RewindPlan.Budget(false)); }
    /// <summary>UI thread: what keeping the history in states adds to each state of the running game.</summary>
    public string RewindStateText() { lock (EmuLock) return RewindPlan.StateText(_rewind); }

    void ResetRewind() { _rewind?.Clear(); _rewindFromFile = false; }

    void RewindCapture()
    {
        if (!RewindEnabled || Hardcore) { _rewind = null; _rewindFromFile = false; return; }
        int seconds = RewindBuffer.ValidLength(RewindSeconds);
        long budget = RewindPlan.Budget(false);
        if (_rewind == null) _rewind = new RewindBuffer(seconds, RewindPlan.Interval(_core.System, false), budget);
        else if (_rewind.Count == 0 && _rewind.Interval != RewindPlan.Interval(_core.System, false)) _rewind = new RewindBuffer(seconds, RewindPlan.Interval(_core.System, false), budget);
        else _rewind.Reconfigure(seconds, budget);
        _rewind.Capture(_core);
    }

    /// <summary>Rewind is held and can act (before the frame's pacing is chosen: a rewind is paced at the normal speed, and
    /// fast-forward held with it scrubs instead).</summary>
    bool RewindHeldNow() => RewindEnabled && !Paused && !Hardcore && _rewind != null && (RewindHeldForTest ?? _input.RewindHeld);

    /// <summary>If rewind is held, steps back (the speed's snapshots, times RewindBuffer.ScrubFactor while fast-forward is held)
    /// and returns true (caller must skip normal emulation).</summary>
    bool RewindTick()
    {
        bool held = RewindEnabled && !Paused && (RewindHeldForTest ?? _input.RewindHeld);
        if (RewindRefusal.Notice(held, Hardcore, ref _rewindRefusalSaid)) HardcoreBlocks("Rewind");
        bool want = held && _rewind != null && !Hardcore;
        if (want)
        {
            bool stepped;
            if (!_rewindFromFile) stepped = _rewind!.StepBack(_core, keepAudio: true, RewindBuffer.StepsPerFrame(RewindSpeed, _rewindScrub));
            else stepped = StepBackFromFile();
            RewindSound(stepped);   // false = at oldest snapshot: just keep showing it
            IsRewinding = _wasRewinding = true;
            return true;
        }
        if (_wasRewinding) { _wasRewinding = IsRewinding = false; ClearAudio(); Achievements?.OnStateLoaded(); }
        return false;
    }

    /// <summary>A step into history read from a file: if its snapshot fails to run (a damaged or hand-made file), the console goes
    /// back to where the rewind started and the history is dropped.</summary>
    bool StepBackFromFile()
    {
        if (!_wasRewinding) { var ms = new MemoryStream(); _core.SaveStateRaw(ms); _rewindUndo = ms.ToArray(); }
        try { return _rewind!.StepBack(_core, keepAudio: true, RewindBuffer.StepsPerFrame(RewindSpeed, _rewindScrub)); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (_rewindUndo != null) _core.LoadStateRaw(_rewindUndo);
            _rewind = null; _rewindFromFile = false;
            Notice?.Invoke("The rewind history from the save state could not be played back and was dropped");
            return false;
        }
    }

    /// <summary>
    /// The rewind sound: the re-rendered frame's samples, reversed. One frame per step at the normal frame rate, so holding
    /// rewind plays the game's sound backwards at its own speed; silent at the oldest snapshot or while paused. Stereo is reversed
    /// by frame (left stays left).
    /// </summary>
    void RewindSound(bool stepped)
    {
        int n = AudioFrames.Read(_core, _sampleBuf, out int ch);
        if (!_wasRewinding) _speedAudio.Reset(); // the forward stream ends here: no stretcher tail carried into the reversed one
        if (!stepped || n <= 0 || Paused || _audio == null) return;
        ch = PlaybackChannels(n, ch);
        AudioFrames.Reverse(_sampleBuf, n, ch);
        _speedAudio.Channels = ch;
        var o = _speedAudio.Process(_sampleBuf, n, 1.0, out int m);
        if (m > 0) EnqueueAudio(o, m, ch);
    }

    /// <summary>The state file for a slot: the state, and the history when "Save states keep rewind history" is on (under EmuLock).</summary>
    byte[] StateFileBytes(byte[] state) => RewindPlan.StateFile(state, _core, RewindEnabled && !Hardcore ? _rewind : null, RewindInStates);

    /// <summary>After a state file's console state was loaded: its history, if it has one that fits (under EmuLock).</summary>
    void LoadStateHistory(ReadOnlyMemory<byte>? history, int version)
    {
        ResetRewind();
        if (!RewindEnabled || Hardcore) return;
        var rb = RewindPlan.AfterLoad(_core, history, version, RewindBuffer.ValidLength(RewindSeconds), RewindPlan.Budget(false), out var note);
        if (note != null) Notice?.Invoke(note);
        if (rb == null) return;
        _rewind = rb;
        _rewindFromFile = true;
    }

    /// <summary>emu.rewind(seconds) from a script (emulation thread, under EmuLock). Null on success, otherwise the reason.</summary>
    internal string? LuaRewind(int seconds)
    {
        if (Hardcore) return "disabled in RetroAchievements hardcore mode";
        if (NesDebugger != null || _cpuDebug != null || Movies.Active || Tas != null || Netplay != null || MusicMode)
            return "not available while the debugger is attached, a movie or the TAS editor is active, or during netplay";
        if (!RewindEnabled || _rewind == null || _rewind.Count < 2) return "no rewind history (turn rewind on in the settings)";
        _rewind.RewindSeconds(_core, seconds);
        _core.ClearAudio();
        lock (FrontLock) CopyCoreFrame();
        Achievements?.OnStateLoaded();
        return null;
    }
}
