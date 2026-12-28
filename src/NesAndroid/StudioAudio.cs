using Android.Media;

namespace NesAndroid;

/// <summary>
/// The chip studio's and the chip debugger's loop's own sound output on Android: a thread that asks for blocks of 44 100 Hz stereo
/// (MusicCore's <see cref="MusicCore.Studio.SoundChip.Rate"/>) and writes them to an AudioTrack of its own, blocking, so the track's
/// buffer paces it (about a tenth of a second). The render callback runs on that thread: callers lock what it reads.
/// </summary>
public sealed class StudioAudio : IDisposable
{
    const int Block = 1024;
    readonly AudioTrack _track;
    readonly Action<float[]> _render;
    readonly Thread _thread;
    readonly float[] _buf = new float[Block * 2];
    volatile bool _stop;

    /// <summary>Starts playing what <paramref name="render"/> writes (a block of interleaved stereo at 44 100 Hz each call).</summary>
    public StudioAudio(Action<float[]> render)
    {
        _render = render;
        int rate = MusicCore.Studio.SoundChip.Rate;
        int min = AudioTrack.GetMinBufferSize(rate, ChannelOut.Stereo, Encoding.PcmFloat);
        _track = new AudioTrack.Builder()
            .SetAudioAttributes(new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Media)!.SetContentType(AudioContentType.Music)!.Build()!)!
            .SetAudioFormat(new AudioFormat.Builder()!.SetEncoding(Encoding.PcmFloat)!.SetSampleRate(rate)!.SetChannelMask(ChannelOut.Stereo)!.Build()!)!
            .SetBufferSizeInBytes(Math.Max(min, rate / 10 * 8))!
            .SetTransferMode(AudioTrackMode.Stream)!
            .Build()!;
        _track.Play();
        _thread = new Thread(Run) { IsBackground = true, Name = "Chip studio audio" };
        _thread.Start();
    }

    void Run()
    {
        while (!_stop)
        {
            try { _render(_buf); }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or IndexOutOfRangeException) { Array.Clear(_buf); }
            int done = 0;
            while (done < _buf.Length && !_stop)
            {
                int w = _track.Write(_buf, done, _buf.Length - done, WriteMode.Blocking);
                if (w <= 0) return; // the track is gone
                done += w;
            }
        }
    }

    /// <summary>Stops the thread and releases the track.</summary>
    public void Dispose()
    {
        _stop = true;
        try { _track.Pause(); _track.Flush(); } catch (Java.Lang.IllegalStateException) { } // already stopped: nothing to flush
        _thread.Join(1000);
        _track.Stop();
        _track.Release();
        _track.Dispose();
    }
}
