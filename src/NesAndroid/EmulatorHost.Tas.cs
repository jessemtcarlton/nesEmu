using NesCore;

namespace NesAndroid;

// TAS basics: frame advance (one real frame through the same input path as the main loop: Lua, movie recording / playback,
// movie lag log) and the on-screen display snapshot (NesCore.Osd, the same text as the desktop HUD).
public sealed unsafe partial class EmulatorHost
{
    /// <summary>OSD items to show (MainActivity draws them over the game, see MainActivity.Tas.cs).</summary>
    public volatile OsdItems Osd;

    /// <summary>OSD snapshot (read without the emulation lock: values may be one frame apart).</summary>
    public OsdInfo GetOsd() => OsdInfo.From(Nes, Movies);

    /// <summary>
    /// Pauses (if running) and emulates exactly one frame with the current input; while paused, each call advances one frame.
    /// Returns false when it cannot (no game, netplay, the debugger stopped the console).
    /// </summary>
    public bool FrameAdvance()
    {
        if (Netplay != null || HardcoreBlocks("Frame advance")) return false; // RetroAchievements hardcore: no frame advance
        UserPaused = true;
        lock (EmuLock)
        {
            if (!Nes.IsLoaded || Nes.Debugger is { Broken: true }) return false;
            ApplyHostInput();             // Lua joypad / movie input, like a normal frame
            BlockExtraTime();
            bool done = Nes.RunFrame();   // no run-ahead: the frame shown is the real one
            if (done) { Movies.AfterFrame(Nes); Lua.AfterFrame(); FramesRun++; AchievementsFrame(); }
            Nes.Apu.ReadSamples(_sampleBuf); // a single frame of sound would only click
            if (done && !Movies.Active) RewindCapture(); // rewind history keeps the advanced frames (as in the main loop)
            ConvertFrame();
            _redraw = true;
            return done;
        }
    }
}
