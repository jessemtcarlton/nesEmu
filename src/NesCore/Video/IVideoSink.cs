namespace NesCore.Video;

/// <summary>What a recording's file holds: an H.264 picture and, when <see cref="AudioRate"/> is not 0, AAC sound with
/// <see cref="AudioChannels"/> channels (the console's: mono for the NES, stereo for the Game Boy, Super NES and GBA).</summary>
/// <param name="Width">Picture width (even).</param>
/// <param name="Height">Picture height (even).</param>
/// <param name="Fps">Frames per second (the console's exact rate).</param>
/// <param name="VideoBitrate">H.264 bits per second.</param>
/// <param name="AudioRate">Samples per second of the sound (44100 or 48000), or 0 for no sound.</param>
/// <param name="AudioBitrate">AAC bits per second.</param>
/// <param name="AudioChannels">1 = mono, 2 = stereo (interleaved left/right in <see cref="IVideoSink.WriteAudio"/>).</param>
public readonly record struct VideoStreamFormat(int Width, int Height, double Fps, int VideoBitrate, int AudioRate, int AudioBitrate, int AudioChannels = 1)
{
    /// <summary>The frame rate as a fraction (<see cref="VideoTiming.FrameRateRatio"/>).</summary>
    public (uint Num, uint Den) FpsRatio => VideoTiming.FrameRateRatio(Fps);
}

/// <summary>
/// A platform's encoder and file writer (desktop: Media Foundation's sink writer; Android: MediaCodec and MediaMuxer). The
/// recorder calls every member from its own thread, in order: <see cref="Open"/>, any number of writes with rising times,
/// <see cref="Finish"/> (which completes the file), then Dispose (which also runs after a failure, without Finish).
/// </summary>
public interface IVideoSink : IDisposable
{
    /// <summary>Creates the file and the encoders. Throws <see cref="NotSupportedException"/> when the platform has no H.264 or AAC
    /// encoder, <see cref="IOException"/> when the file cannot be written.</summary>
    void Open(VideoStreamFormat format);

    /// <summary>One picture (0xFFRRGGBB, the format's size), starting at <paramref name="time"/> for <paramref name="duration"/>
    /// (100-ns ticks).</summary>
    void WriteVideo(uint[] argb, long time, long duration);

    /// <summary>Sound: <paramref name="count"/> frames of 16-bit samples (one per channel, interleaved left/right for stereo)
    /// starting at <paramref name="time"/> (100-ns ticks).</summary>
    void WriteAudio(short[] pcm, int count, long time, long duration);

    /// <summary>Flushes the encoders and completes the file.</summary>
    void Finish();
}
