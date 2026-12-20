using NesCore.Systems;

namespace NesCore.Video;

/// <summary>
/// Timestamps of a video recording. A recording has one video frame per emulated frame, so frame <c>n</c> starts at exactly
/// <c>n / fps</c> seconds, worked out from the frame number every time (never by adding up frame durations, which drifts), and
/// audio sample <c>s</c> at <c>s / rate</c>. Times are in 100-nanosecond ticks (Media Foundation's unit; Android's microseconds
/// are ticks / 10).
/// </summary>
public static class VideoTiming
{
    /// <summary>100-ns ticks per second.</summary>
    public const long TicksPerSecond = 10_000_000;

    /// <summary>The NTSC NES: 236.25 MHz / 11 master clock, a dot every 4 master clocks, 89341.5 dots per frame on average (the
    /// odd frames skip a dot): 60.0988138... frames per second, the rate the APU's samples follow.</summary>
    public const double NesNtscFps = 236.25e6 / 11 / 4 / 89341.5;

    /// <summary>The PAL NES and the Dendy: 26.6017125 MHz master clock, a dot every 5, 312 lines of 341 dots: 50.0069789...</summary>
    public const double NesPalFps = 26601712.5 / 5 / (312 * 341);

    /// <summary>
    /// The frame rate a recording of <paramref name="core"/> uses: the console's exact rate (the NES's <see cref="IConsoleCore.FrameRate"/>
    /// is rounded to 60.0988 / 50.007 for pacing; its sound is made at the exact rate, so the video must use it too or the
    /// picture drifts from the sound by about 50 ms an hour).
    /// </summary>
    public static double ExactFrameRate(IConsoleCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (core is Nes nes) return nes.Region == Region.Ntsc ? NesNtscFps : NesPalFps;
        return core.FrameRate;
    }

    /// <summary>Start of frame <paramref name="frame"/> in 100-ns ticks (rounded to the nearest tick, never accumulated).</summary>
    public static long FrameTime(long frame, double fps) => (long)Math.Round(frame * (double)TicksPerSecond / fps, MidpointRounding.AwayFromZero);

    /// <summary>Duration of frame <paramref name="frame"/>: the next frame's start minus its own (so the durations add up to the
    /// start times exactly).</summary>
    public static long FrameDuration(long frame, double fps) => FrameTime(frame + 1, fps) - FrameTime(frame, fps);

    /// <summary>Start of audio sample <paramref name="sample"/> at <paramref name="rate"/> Hz in 100-ns ticks (exact integer maths,
    /// rounded to the nearest tick).</summary>
    public static long SampleTime(long sample, int rate) => (sample * TicksPerSecond + rate / 2) / rate;

    /// <summary>Samples the console makes by the end of frame <paramref name="frame"/> (counting from 0) at <paramref name="rate"/>:
    /// where the audio of a recording should be after that frame.</summary>
    public static long SamplesBy(long frame, double fps, int rate) => (long)Math.Round((frame + 1) * (double)rate / fps, MidpointRounding.AwayFromZero);

    /// <summary>
    /// A fraction num / den equal to <paramref name="fps"/> (continued fractions, denominator at most 2^20): 39375000 / 655171
    /// for the NTSC NES, 4194304 / 70224 reduced for the Game Boy. For the frame-rate field of a video stream.
    /// </summary>
    public static (uint Num, uint Den) FrameRateRatio(double fps)
    {
        if (!(fps > 0) || fps > 1000) throw new ArgumentOutOfRangeException(nameof(fps), "frame rate out of range");
        long h0 = 0, h1 = 1, k0 = 1, k1 = 0;
        double x = fps;
        for (int i = 0; i < 40; i++)
        {
            long a = (long)Math.Floor(x);
            long h2 = a * h1 + h0, k2 = a * k1 + k0;
            if (k2 > 1 << 20 || h2 > uint.MaxValue) break;
            h0 = h1; h1 = h2; k0 = k1; k1 = k2;
            double frac = x - a;
            if (frac < 1e-12 || Math.Abs((double)h1 / k1 - fps) < fps * 1e-15) break;
            x = 1 / frac;
        }
        return ((uint)h1, (uint)k1);
    }

    /// <summary>"m:ss" or "h:mm:ss" of a duration in seconds (the REC indicators).</summary>
    public static string Clock(double seconds)
    {
        long s = (long)Math.Max(0, seconds);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return s >= 3600 ? string.Create(inv, $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}") : string.Create(inv, $"{s / 60}:{s % 60:00}");
    }
}
