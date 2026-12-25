using NesCore;

namespace NesAndroid;

// Rewind support. Everything except the volatile flags runs on the emulation thread under EmuLock.
public sealed unsafe partial class EmulatorHost
{
    RewindBuffer? _rewind;
    bool _wasRewinding, _rewindRefusalSaid;

    /// <summary>Master switch (persisted by MainActivity). When off nothing is captured and the button is ignored.</summary>
    public volatile bool RewindEnabled = true;
    public volatile bool IsRewinding;

    void ResetRewind() => _rewind?.Clear();

    void RewindCapture()
    {
        if (!RewindEnabled || Hardcore) { _rewind = null; return; }
        // a 32X state is ~680 KB (SDRAM and both frame buffers): every third frame in 48 MB keeps about 3.5 s
        // ~680 KB (32X) / ~1 MB (Sega CD) states every third frame; an FM Towns state is 0.4-1 MB (its non-zero memory pages):
        // every fourth frame; both in 48 MB
        bool big = _core.System is NesCore.Systems.ConsoleSystem.Sega32X or NesCore.Systems.ConsoleSystem.SegaCd;
        bool towns = _core.System == NesCore.Systems.ConsoleSystem.FmTowns;
        int interval = towns ? 4 : big ? 3 : 1;
        if (_rewind != null && _rewind.Interval != interval) _rewind = null;
        (_rewind ??= big || towns ? new RewindBuffer(30, interval, 48L * 1024 * 1024) : new RewindBuffer(30, 1, 32L * 1024 * 1024)).Capture(_core);
    }

    /// <summary>If the rewind button is held, steps back one frame and returns true (caller skips normal emulation).</summary>
    bool RewindTick()
    {
        bool held = RewindEnabled && _input.RewindHeld;
        if (RewindRefusal.Notice(held, Hardcore, ref _rewindRefusalSaid)) HardcoreBlocks("Rewind");
        if (held && _rewind != null && !Hardcore)
        {
            // false = at oldest snapshot: keep showing it (silent). Otherwise the APU holds the re-rendered frame's sound, which
            // the loop plays reversed: the rewind sound (EmulatorHost.cs)
            if (!_rewind.StepBack(_core, keepAudio: true)) _core.ClearAudio();
            IsRewinding = _wasRewinding = true;
            return true;
        }
        if (_wasRewinding) { _wasRewinding = IsRewinding = false; Achievements?.OnStateLoaded(); }
        return false;
    }
}
