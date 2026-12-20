using NesCore.Systems;

namespace NesCore.Audio;

/// <summary>
/// The hosts' sound comes in frames: one sample for a mono console (the NES), a left/right pair for a stereo one (Game Boy and
/// Color, Super NES, GBA), interleaved. These helpers are the steps both hosts share between the core and the speed / rate
/// processing (<see cref="SpeedAudio"/>, <see cref="RateResampler"/>, which take the same frames). None of them allocates.
/// </summary>
public static class AudioFrames
{
    /// <summary>Moves the core's queued sound into <paramref name="dest"/> as it comes (mono or interleaved stereo); returns the
    /// number of frames, and the channels in <paramref name="channels"/>.</summary>
    public static int Read(IConsoleCore core, float[] dest, out int channels)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(dest);
        channels = core.AudioChannels == 2 ? 2 : 1;
        return core.ReadSamples(dest) / channels;
    }

    /// <summary>The "Mono" sound setting (one speaker): stereo frames become their mean, in place. Returns the channels left (1).
    /// Mono input is left as it is.</summary>
    public static int FoldToMono(float[] buf, int frames, int channels)
    {
        ArgumentNullException.ThrowIfNull(buf);
        if (channels != 2) return channels;
        for (int i = 0; i < frames; i++) buf[i] = (buf[2 * i] + buf[2 * i + 1]) * 0.5f;
        return 1;
    }

    /// <summary>Reverses the order of the frames in place (the rewind sound): a frame's left and right stay in their places. A
    /// plain reverse of the floats would swap the channels.</summary>
    public static void Reverse(float[] buf, int frames, int channels)
    {
        ArgumentNullException.ThrowIfNull(buf);
        if (channels != 2) { Array.Reverse(buf, 0, frames); return; }
        for (int i = 0, j = frames - 1; i < j; i++, j--)
        {
            int a = 2 * i, b = 2 * j;
            (buf[a], buf[b]) = (buf[b], buf[a]);
            (buf[a + 1], buf[b + 1]) = (buf[b + 1], buf[a + 1]);
        }
    }

    /// <summary>Sum of squares of each channel over <paramref name="frames"/> frames (tests and diagnostics: which side the sound is on).</summary>
    public static (double Left, double Right) Energy(ReadOnlySpan<float> buf, int frames, int channels)
    {
        double l = 0, r = 0;
        if (channels != 2) { for (int i = 0; i < frames; i++) l += buf[i] * buf[i]; return (l, l); }
        for (int i = 0; i < frames; i++) { float a = buf[2 * i], b = buf[2 * i + 1]; l += a * a; r += b * b; }
        return (l, r);
    }
}
