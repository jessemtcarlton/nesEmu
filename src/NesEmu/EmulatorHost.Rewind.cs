using NesCore;

namespace NesEmu;

// Rewind support for the emulation thread (hold Backspace). All members below run on the emulation thread under EmuLock.
public sealed partial class EmulatorHost
{
    RewindBuffer? _rewind;
    bool _wasRewinding;

    /// <summary>Master switch (persisted in Settings). When off nothing is captured.</summary>
    public volatile bool RewindEnabled = true;
    /// <summary>True while the rewind key is held and history is being played backwards.</summary>
    public volatile bool IsRewinding;
    /// <summary>Seconds of history currently available.</summary>
    public double RewindSecondsAvailable => _rewind?.SecondsAvailable ?? 0;

    void ResetRewind() => _rewind?.Clear();

    void RewindCapture()
    {
        if (!RewindEnabled || Hardcore) { _rewind = null; return; }
        (_rewind ??= new RewindBuffer()).Capture(Nes);
    }

    /// <summary>If rewind is held, steps back one frame and returns true (caller must skip normal emulation).</summary>
    bool RewindTick()
    {
        bool want = RewindEnabled && _rewind != null && !Paused && _input.RewindHeld && !Hardcore;
        if (want)
        {
            _rewind!.StepBack(Nes);   // false = at oldest snapshot: just keep showing it
            Nes.Apu.ClearAudioBuffer();
            IsRewinding = _wasRewinding = true;
            return true;
        }
        if (_wasRewinding) { _wasRewinding = IsRewinding = false; ClearAudio(); Achievements?.OnStateLoaded(); }
        return false;
    }
}
