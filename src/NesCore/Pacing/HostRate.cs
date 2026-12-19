namespace NesCore.Pacing;

/// <summary>
/// The frame rate a host paces the emulation at, shared by both hosts and the pal60test. Normally that is the console's own
/// rate (<see cref="Systems.IConsoleCore.FrameRate"/>: NES NTSC 60.0988 fps, PAL and Dendy 50.007 fps, Game Boy 59.7275). With "Run 50 Hz games at 60 Hz" on, a console running at about
/// 50 Hz (a PAL game, or any game on a PAL or Dendy console revision / region) is paced at the NTSC rate instead: the game
/// runs 20.2% faster, and a 60 Hz display can lock to it (one frame per vblank) like an NTSC game.
///
/// Only the host's clock changes. The CPU, PPU and APU still run PAL / Dendy timing, so every emulated frame is the same as
/// at 50 Hz. The APU still makes one second of samples per emulated second, which is now 1/<see cref="Pal60Tempo"/> of a
/// real second: the hosts time-stretch it by <see cref="AudioTempo(int, bool, double, bool)"/> (NesCore.Audio.SpeedAudio), so the music is faster
/// but keeps its pitch, and the stretched audio arrives at the device rate of a game paced at <see cref="PacedFps(bool, double, bool)"/>.
///
/// Speed settings and fast-forward apply on top: 100% is the 60 Hz rate (50% = 30 fps, fast-forward 2x = 120 fps).
/// In netplay every peer must pace at the same rate: the session's choice (the host's, <see cref="NetplaySession.Pal60"/> and
/// <see cref="NetplaySession.SpeedPercent"/>) replaces the local option and speed (<see cref="Pal60Option"/>). The NSF player
/// plays a PAL tune at its own rate.
/// </summary>
public static class HostRate
{
    public const double NtscFps = 60.0988, PalFps = 50.0070;

    /// <summary>Tempo of a 50 Hz game paced at the NTSC rate (about 1.2018).</summary>
    public const double Pal60Tempo = NtscFps / PalFps;

    /// <summary>The console's own frame rate for a region (Dendy runs PAL's 312-line frame at 50 Hz too).</summary>
    public static double ConsoleFps(Region region) => region == Region.Ntsc ? NtscFps : PalFps;

    /// <summary>The "Run 50 Hz games at 60 Hz" choice in effect: the session's in netplay (the host's, the same on every peer),
    /// otherwise the local setting.</summary>
    public static bool Pal60Option(bool local, NetplaySession? netplay) => netplay != null ? netplay.Pal60 : local;

    /// <summary>"Run 50 Hz games at 60 Hz" changes this game's pacing: the option (see <see cref="Pal60Option"/>) is on, the
    /// console runs at 50 Hz, and the game is not in the NSF player.</summary>
    public static bool Pal60Applies(bool option, Region region, bool nsf) => option && region != Region.Ntsc && !nsf;

    /// <summary>Frames per second at 100% speed: what the timer schedule, the vsync lock and the audio rate control use.</summary>
    public static double PacedFps(bool option, Region region, bool nsf) =>
        Pal60Applies(option, region, nsf) ? NtscFps : ConsoleFps(region);

    /// <summary>Time-stretch tempo for the APU's samples at a speed percent (100 = normal; not for unlimited speed, which is
    /// measured): speed / 100, times <see cref="Pal60Tempo"/> when the option applies.</summary>
    public static double AudioTempo(int speedPercent, bool option, Region region, bool nsf) =>
        speedPercent / 100.0 * (Pal60Applies(option, region, nsf) ? Pal60Tempo : 1.0);

    // ---- the same for any core, from its frame rate (IConsoleCore.FrameRate). For the NES (60.0988 / 50.007 fps) these give
    // exactly what the Region overloads above give.

    /// <summary>Below this frame rate a console counts as a 50 Hz one for "Run 50 Hz games at 60 Hz".</summary>
    public const double FiftyHzBelow = 55;

    /// <summary>The option changes this game's pacing: it is on, the console runs at about 50 Hz, and it is not the NSF player.</summary>
    public static bool Pal60Applies(bool option, double consoleFps, bool nsf) => option && consoleFps < FiftyHzBelow && !nsf;

    /// <summary>Frames per second at 100% speed for a console running at <paramref name="consoleFps"/>.</summary>
    public static double PacedFps(bool option, double consoleFps, bool nsf) =>
        Pal60Applies(option, consoleFps, nsf) ? NtscFps : consoleFps;

    /// <summary>Time-stretch tempo at a speed percent for a console running at <paramref name="consoleFps"/>.</summary>
    public static double AudioTempo(int speedPercent, bool option, double consoleFps, bool nsf) =>
        speedPercent / 100.0 * (Pal60Applies(option, consoleFps, nsf) ? NtscFps / consoleFps : 1.0);
}
