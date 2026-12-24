using NesCore;
using NesCore.Audio;

namespace NesEmu;

// Rewind support for the emulation thread (hold Backspace). All members below run on the emulation thread under EmuLock.
public sealed partial class EmulatorHost
{
    RewindBuffer? _rewind;
    bool _wasRewinding, _rewindRefusalSaid;

    /// <summary>Hardcore mode refuses the rewind hold: the first held frame says so once (true), not on every frame it is held.</summary>
    public static bool RewindRefusalNotice(bool held, bool hardcore, ref bool said)
    {
        if (!(held && hardcore)) { said = false; return false; }
        if (said) return false;
        said = true;
        return true;
    }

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
        // a 32X state is ~680 KB (SDRAM and both frame buffers), a Sega CD one ~1 MB (program RAM, Word RAM, PCM RAM): every
        // second frame, in twice the memory, keeps a few seconds; an FM Towns state is 0.4-1 MB (its non-zero memory pages):
        // every third frame in 192 MB keeps about 10 s
        bool big = _core.System is NesCore.Systems.ConsoleSystem.Sega32X or NesCore.Systems.ConsoleSystem.SegaCd;
        bool towns = _core.System == NesCore.Systems.ConsoleSystem.FmTowns;
        int interval = towns ? 3 : big ? 2 : 1;
        if (_rewind != null && _rewind.Interval != interval) _rewind = null;
        (_rewind ??= towns ? new RewindBuffer(30, 3, 192L * 1024 * 1024) : big ? new RewindBuffer(30, 2, 128L * 1024 * 1024) : new RewindBuffer()).Capture(_core);
    }

    /// <summary>If rewind is held, steps back one frame and returns true (caller must skip normal emulation).</summary>
    bool RewindTick()
    {
        bool held = RewindEnabled && !Paused && _input.RewindHeld;
        if (RewindRefusalNotice(held, Hardcore, ref _rewindRefusalSaid)) HardcoreBlocks("Rewind");
        bool want = held && _rewind != null && !Hardcore;
        if (want)
        {
            bool stepped = _rewind!.StepBack(_core, keepAudio: true);   // false = at oldest snapshot: just keep showing it
            RewindSound(stepped);
            IsRewinding = _wasRewinding = true;
            return true;
        }
        if (_wasRewinding) { _wasRewinding = IsRewinding = false; ClearAudio(); Achievements?.OnStateLoaded(); }
        return false;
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

    /// <summary>emu.rewind(seconds) from a script (emulation thread, under EmuLock). Null on success, otherwise the reason.</summary>
    internal string? LuaRewind(int seconds)
    {
        if (Hardcore) return "disabled in RetroAchievements hardcore mode";
        if (NesDebugger != null || Movies.Active || Tas != null || Netplay != null || MusicMode)
            return "not available while the debugger is attached, a movie or the TAS editor is active, or during netplay";
        if (!RewindEnabled || _rewind == null || _rewind.Count < 2) return "no rewind history (turn rewind on in the settings)";
        _rewind.RewindSeconds(_core, seconds);
        _core.ClearAudio();
        lock (FrontLock) CopyCoreFrame();
        Achievements?.OnStateLoaded();
        return null;
    }
}
