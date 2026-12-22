using SDL;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Sound through an SDL audio stream on the default output device: 32-bit float stereo at the rate the host emulates at (SDL
/// converts to the device's own rate). The queue the host paces to is the stream's queued data; underruns are counted when the
/// queue is found empty after it held sound.
/// </summary>
sealed unsafe class SdlAudio : IHostAudio
{
    SDL_AudioStream* _stream;
    float[] _stereo = new float[8192];
    readonly float[] _drop = new float[4096];
    bool _hadSound;
    long _underruns;
    readonly string _driver;

    public SdlAudio(int preferredRate)
    {
        SdlRuntime.Start(SDL_InitFlags.SDL_INIT_AUDIO);
        var spec = new SDL_AudioSpec { format = SDL_AudioFormat.SDL_AUDIO_F32LE, channels = 2, freq = preferredRate };
        _stream = SDL3.SDL_OpenAudioDeviceStream(SDL3.SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, &spec, null, IntPtr.Zero);
        if (_stream == null) throw new InvalidOperationException("SDL audio: " + SDL3.SDL_GetError());
        SDL3.SDL_ResumeAudioStreamDevice(_stream);
        SampleRate = preferredRate;
        // about 50 ms queued: room for a late frame on a busy machine, as the Windows app's WASAPI target
        TargetSamples = preferredRate / 20;
        _driver = SDL3.SDL_GetCurrentAudioDriver() ?? "?";
    }

    public int SampleRate { get; }
    public int TargetSamples { get; }
    public int QueuedSamples => _stream == null ? 0 : Math.Max(0, SDL3.SDL_GetAudioStreamQueued(_stream)) / 8;
    public bool Available => _stream != null;
    public string Info => $"SDL {_driver} {SampleRate} Hz, target {TargetSamples} frames = {TargetSamples * 1000.0 / SampleRate:F1} ms, underruns {_underruns}";
    public int PreciseQueued => QueuedSamples;
    public long Starved => Interlocked.Read(ref _underruns);

    public void Enqueue(float[] samples, int n, int channels)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (_stream == null || n <= 0) return;
        int q = QueuedSamples;
        if (q == 0 && _hadSound) Interlocked.Increment(ref _underruns);
        _hadSound = true;
        float[] src = samples;
        if (channels == 1)
        {
            if (_stereo.Length < n * 2) _stereo = new float[n * 2];
            for (int i = 0; i < n; i++) _stereo[2 * i] = _stereo[2 * i + 1] = samples[i];
            src = _stereo;
        }
        fixed (float* p = src) SDL3.SDL_PutAudioStreamData(_stream, (IntPtr)p, n * 8);
    }

    public void Pump() { }

    public void Clear()
    {
        if (_stream != null) SDL3.SDL_ClearAudioStream(_stream);
        _hadSound = false;
    }

    public void TrimTo(int samples)
    {
        if (_stream == null) return;
        int excess = QueuedSamples - Math.Max(0, samples);
        // the oldest frames come out first: read and drop them
        fixed (float* p = _drop)
            while (excess > 0)
            {
                int frames = Math.Min(excess, _drop.Length / 2);
                int got = SDL3.SDL_GetAudioStreamData(_stream, (IntPtr)p, frames * 8);
                if (got <= 0) break;
                excess -= got / 8;
            }
    }

    public void Dispose()
    {
        if (_stream != null) { SDL3.SDL_DestroyAudioStream(_stream); _stream = null; }
    }
}
