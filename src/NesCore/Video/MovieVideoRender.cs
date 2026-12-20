using NesCore.Systems;

namespace NesCore.Video;

/// <summary>
/// Renders a movie (an input recording) to video as fast as the machine allows: the movie is played read-only on a core of its
/// own (not the one on screen), every frame goes to the recorder, which is waited for instead of dropping frames. The result is
/// the same as recording the movie's playback live, without the real-time wait.
/// </summary>
public static class MovieVideoRender
{
    /// <summary>
    /// Plays <paramref name="movie"/> from its start on <paramref name="core"/> (loaded with the movie's game, sample rate set)
    /// into <paramref name="recorder"/> (started; its <see cref="VideoRecorder.AudioChannels"/> the core's, or 1 to mix a stereo
    /// console down). <paramref name="progress"/> gets (frames done, frames in all) now and then.
    /// Returns the frames rendered; stops early (throwing <see cref="OperationCanceledException"/>) when <paramref name="cancel"/>
    /// is signalled, and when the recorder fails (<see cref="IOException"/> with its error).
    /// </summary>
    public static int Run(IConsoleCore core, Movie movie, VideoRecorder recorder, Action<int, int>? progress, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(movie);
        ArgumentNullException.ThrowIfNull(recorder);
        var session = new MovieSession();
        session.StartPlayback(core, movie, readOnly: true); // checks the system and the game, then loads the movie's start
        var nes = core as Nes;
        if (nes != null) nes.Ppu.CaptureIndices = recorder.WantsIndices;
        core.ClearAudio();
        float[] samples = new float[16384], chunk = new float[8192];
        int total = movie.Length;
        bool stereo = recorder.AudioChannels == 2 && core.AudioChannels == 2;
        for (int f = 0; f < total; f++)
        {
            cancel.ThrowIfCancellationRequested();
            core.ApplyInput(session.Process(default(InputFrame)));
            core.RunFrame();
            session.AfterFrame(core);
            int n = 0;
            for (int got; (got = stereo ? core.ReadSamples(chunk) : core.ReadMonoSamples(chunk)) > 0;)
            {
                if (n + got > samples.Length) Array.Resize(ref samples, Math.Max(samples.Length * 2, n + got));
                Array.Copy(chunk, 0, samples, n, got);
                n += got;
            }
            if (!recorder.AddFrame(core.FrameBuffer, core.FrameWidth, core.FrameHeight, nes?.Ppu.IndexBuffer, nes?.Ppu.ColorPhase ?? 0,
                    samples.AsSpan(0, n), Timeout.Infinite))
                throw new IOException(recorder.Error ?? "The video encoder stopped");
            if ((f & 63) == 0) progress?.Invoke(f, total);
        }
        progress?.Invoke(total, total);
        return total;
    }
}
