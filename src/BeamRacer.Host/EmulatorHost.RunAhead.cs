namespace NesEmu;

// Run-ahead (input-lag reduction): see NesCore/RunAhead.cs for the mechanics and what is kept off the real timeline.
public sealed partial class EmulatorHost
{
    /// <summary>Run-ahead frames 0-4 (0 = off). Ignored during netplay, fast-forward / unlimited speed and while a debugger is attached.</summary>
    public volatile int RunAhead;

    /// <summary>Frames actually run ahead for the last host frame (diagnostics / OSD).</summary>
    public int RunAheadActive { get; private set; }

    /// <summary>
    /// Emulates one host frame (under EmuLock, input already applied): the real frame plus the run-ahead speculative frames.
    /// Afterwards the state is the real frame's, the APU queue holds only the real frame's audio and the PPU frame buffer
    /// holds the picture to present. Returns like <see cref="NesCore.Nes.RunFrame"/>.
    /// </summary>
    bool RunHostFrame(bool netplay, int speed)
    {
        BlockExtraTime(); // EmulatorHost.ReduceSlowdown.cs
        int ahead = netplay || speed == 0 || speed > 100 || NesDebugger != null || _cpuDebug != null || MusicMode ? 0 : Math.Clamp(RunAhead, 0, 4);
        RunAheadActive = ahead;
        return NesActive ? Nes.RunFrameAhead(ahead) : NesCore.Systems.RunAhead.RunFrame(_core, ahead, _aheadState);
    }
}
