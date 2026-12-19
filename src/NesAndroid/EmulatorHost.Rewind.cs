using NesCore;

namespace NesAndroid;

// Rewind support. Everything except the volatile flags runs on the emulation thread under EmuLock.
public sealed unsafe partial class EmulatorHost
{
    RewindBuffer? _rewind;
    bool _wasRewinding;

    /// <summary>Master switch (persisted by MainActivity). When off nothing is captured and the button is ignored.</summary>
    public volatile bool RewindEnabled = true;
    public volatile bool IsRewinding;

    void ResetRewind() => _rewind?.Clear();

    void RewindCapture()
    {
        if (!RewindEnabled || Hardcore) { _rewind = null; return; }
        (_rewind ??= new RewindBuffer(30, 1, 32L * 1024 * 1024)).Capture(Nes);
    }

    /// <summary>If the rewind button is held, steps back one frame and returns true (caller skips normal emulation).</summary>
    bool RewindTick()
    {
        if (RewindEnabled && _rewind != null && _input.RewindHeld && !Hardcore)
        {
            // false = at oldest snapshot: keep showing it (silent). Otherwise the APU holds the re-rendered frame's sound, which
            // the loop plays reversed: the rewind sound (EmulatorHost.cs)
            if (!_rewind.StepBack(Nes, keepAudio: true)) Nes.Apu.ClearAudioBuffer();
            IsRewinding = _wasRewinding = true;
            return true;
        }
        if (_wasRewinding) { _wasRewinding = IsRewinding = false; Achievements?.OnStateLoaded(); }
        return false;
    }
}
