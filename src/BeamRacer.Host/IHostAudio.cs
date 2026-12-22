namespace NesEmu;

/// <summary>
/// The sound device as the emulation host drives it: always stereo, fed frames of the console's samples (mono played on both
/// sides) and read back for pacing (the queue fill the loop and the dynamic rate control steer to). Windows: WASAPI with a
/// waveOut fallback (src/NesEmu/AudioOutput.cs); elsewhere SDL. Counts are in frames (one sample per channel).
/// </summary>
public interface IHostAudio : IDisposable
{
    /// <summary>The rate the device plays at; the host emulates at this rate so nothing resamples.</summary>
    int SampleRate { get; }
    /// <summary>The queue fill (ring + device) the emulation loop paces to; a backend may raise it after underruns.</summary>
    int TargetSamples { get; }
    /// <summary>Frames queued now (ring + device).</summary>
    int QueuedSamples { get; }
    /// <summary>The device is open and playing.</summary>
    bool Available { get; }
    /// <summary>Backend and latency, for diagnostics.</summary>
    string Info { get; }
    /// <summary>The queue fill as exactly as the backend knows it (dynamic rate control).</summary>
    int PreciseQueued { get; }
    /// <summary>Audible gaps so far (underruns).</summary>
    long Starved { get; }

    /// <summary>Queues <paramref name="n"/> frames of <paramref name="channels"/> channels (1 = mono, 2 = interleaved left/right).</summary>
    void Enqueue(float[] samples, int n, int channels);
    /// <summary>Moves queued sound to a polled device (no-op for callback devices). Emulation thread.</summary>
    void Pump();
    /// <summary>Drops everything queued.</summary>
    void Clear();
    /// <summary>Drops the oldest queued frames above <paramref name="samples"/>.</summary>
    void TrimTo(int samples);
}
