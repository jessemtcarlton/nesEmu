using System.Runtime.InteropServices;

namespace NesEmu;

/// <summary>
/// Host audio sink. Prefers WASAPI shared event-driven output (<see cref="WasapiOutput"/>: device-rate float, ~25-35 ms
/// total queue); falls back to the polled waveOut path (<see cref="WaveOutOutput"/>, ~93 ms queue) if WASAPI cannot open
/// (or NES_AUDIO=waveout). The emulation loop paces itself to keep <see cref="QueuedSamples"/> near <see cref="TargetSamples"/>.
/// </summary>
public sealed class AudioOutput : IHostAudio
{
    readonly WasapiOutput? _wasapi;
    readonly WaveOutOutput? _wave;

    /// <summary>Creates the output. <see cref="SampleRate"/> may differ from <paramref name="preferredRate"/> (WASAPI uses the device mix rate): the host must emulate at <see cref="SampleRate"/>.</summary>
    public AudioOutput(int preferredRate)
    {
        if (Environment.GetEnvironmentVariable("NES_AUDIO") != "waveout") _wasapi = WasapiOutput.TryCreate();
        if (_wasapi == null) _wave = new WaveOutOutput(preferredRate);
        SampleRate = _wasapi?.SampleRate ?? preferredRate;
        TargetSamples = _wasapi?.TargetSamples ?? WaveOutOutput.TargetSamples;
    }

    public int SampleRate { get; }
    int IHostAudio.TargetSamples => TargetSamples;
    /// <summary>Fill level (samples queued, ring + device) the emulation loop paces to; the WASAPI path raises it on underruns.</summary>
    public static int TargetSamples { get; private set; } = WaveOutOutput.TargetSamples;
    public int QueuedSamples { get { if (_wasapi != null) { TargetSamples = _wasapi.TargetSamples; return _wasapi.QueuedSamples; } return _wave!.QueuedSamples; } }
    public bool Available => _wasapi != null || _wave!.Available;
    /// <summary>Backend / latency summary for diagnostics.</summary>
    public string Info => _wasapi != null
        ? $"WASAPI shared {SampleRate} Hz, period {_wasapi.PeriodFrames}, target {TargetSamples} samples = {TargetSamples * 1000.0 / SampleRate:F1} ms + engine {_wasapi.StreamLatencyMs:F1} ms, underruns {_wasapi.Underruns}"
        : $"waveOut {SampleRate} Hz, target {TargetSamples} samples = {TargetSamples * 1000.0 / SampleRate:F1} ms";

    /// <summary>Queue fill for dynamic rate control: WASAPI's is sample-exact already (ring + device padding); waveOut uses the play position.</summary>
    public int PreciseQueued => _wasapi != null ? QueuedSamples : _wave!.PreciseQueued;
    /// <summary>Audible gaps so far (WASAPI underruns / waveOut buffers sent short).</summary>
    public long Starved => _wasapi?.Underruns ?? _wave!.Starved;

    /// <summary>Queues <paramref name="n"/> frames of <paramref name="channels"/> channels (1 = mono, played on both sides; 2 =
    /// interleaved left/right). The output is always stereo, so a change between a mono and a stereo console needs no reopening.</summary>
    public void Enqueue(float[] samples, int n, int channels) { if (_wasapi != null) _wasapi.Enqueue(samples, n, channels); else _wave!.Enqueue(samples, n, channels); }
    public void Pump() => _wave?.Pump();
    public void Clear() { _wasapi?.Clear(); _wave?.Clear(); }
    /// <summary>Drops the oldest queued samples above <paramref name="samples"/> (after catching up: back to the normal latency).</summary>
    public void TrimTo(int samples) { _wasapi?.TrimTo(samples); _wave?.TrimTo(samples); }
    public void Dispose() { _wasapi?.Dispose(); _wave?.Dispose(); }
}

/// <summary>16-bit stereo waveOut output with polling (no callback). Silence when starved or unavailable. Counts are in frames.</summary>
sealed class WaveOutOutput : IDisposable
{
    const int WAVE_MAPPER = -1, CALLBACK_NULL = 0, WHDR_DONE = 1;
    const int BufCount = 6, BufSamples = 1024;

    [StructLayout(LayoutKind.Sequential)]
    struct WaveFormatEx { public ushort Tag, Channels; public uint SamplesPerSec, AvgBytesPerSec; public ushort BlockAlign, BitsPerSample, Size; }
    [StructLayout(LayoutKind.Sequential)]
    struct WaveHdr { public IntPtr Data; public uint BufferLength, BytesRecorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

    [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, ref WaveFormatEx fmt, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
    [StructLayout(LayoutKind.Sequential)] struct MmTime { public uint Type, Value, Pad; }
    [DllImport("winmm.dll")] static extern int waveOutGetPosition(IntPtr h, ref MmTime t, int size);
    const uint TIME_SAMPLES = 2;
    uint _submitted;
    /// <summary>Buffers that went out short or silent because the queue ran dry (each one is an audible gap).</summary>
    public long Starved;

    IntPtr _wave;
    readonly IntPtr[] _hdr = new IntPtr[BufCount];
    readonly IntPtr[] _data = new IntPtr[BufCount];
    readonly bool[] _inFlight = new bool[BufCount];
    int _prepared; // headers 0.._prepared-1 are prepared with the driver
    const int RingFrames = BufSamples * 8;
    readonly short[] _ring = new short[RingFrames * 2]; // interleaved left/right
    int _head, _count; // frames
    readonly short[] _tmp = new short[BufSamples * 2];
    static readonly int FlagsOffset = (int)Marshal.OffsetOf<WaveHdr>(nameof(WaveHdr.Flags));
    static readonly int HdrSize = Marshal.SizeOf<WaveHdr>();
    public const int TargetSamples = BufSamples * 4;
    /// <summary>Samples queued in ring plus in flight (approx. latency).</summary>
    public int QueuedSamples { get { int n = _count; foreach (bool b in _inFlight) if (b) n += BufSamples; return n; } }
    public bool Available => _wave != IntPtr.Zero;

    /// <summary>Samples queued (ring + submitted but not yet played) from the device's play position: sample-exact, for rate control.</summary>
    public int PreciseQueued
    {
        get
        {
            if (_wave == IntPtr.Zero) return _count;
            var t = new MmTime { Type = TIME_SAMPLES };
            if (waveOutGetPosition(_wave, ref t, Marshal.SizeOf<MmTime>()) != 0 || t.Type != TIME_SAMPLES) return QueuedSamples;
            uint pending = unchecked(_submitted - t.Value);
            return _count + (int)Math.Min(pending, (uint)(BufCount * BufSamples));
        }
    }

    public WaveOutOutput(int sampleRate)
    {
        try
        {
            var fmt = new WaveFormatEx
            {
                Tag = 1, Channels = 2, SamplesPerSec = (uint)sampleRate, BitsPerSample = 16,
                BlockAlign = 4, AvgBytesPerSec = (uint)sampleRate * 4, Size = 0
            };
            if (waveOutOpen(out _wave, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL) != 0) { _wave = IntPtr.Zero; return; }
            for (int i = 0; i < BufCount; i++)
            {
                _data[i] = Marshal.AllocHGlobal(BufSamples * 4);
                _hdr[i] = Marshal.AllocHGlobal(HdrSize);
                var h = new WaveHdr { Data = _data[i], BufferLength = BufSamples * 4 };
                Marshal.StructureToPtr(h, _hdr[i], false);
                if (waveOutPrepareHeader(_wave, _hdr[i], HdrSize) != 0) { _prepared = i; Dispose(); return; }
            }
            _prepared = BufCount;
        }
        catch { _wave = IntPtr.Zero; }
    }

    /// <summary>Queue frames (emulation thread only): mono samples go to both sides.</summary>
    public void Enqueue(float[] samples, int n, int channels)
    {
        if (_wave == IntPtr.Zero) return;
        bool stereo = channels == 2;
        for (int i = 0; i < n; i++)
        {
            short l = ToPcm(samples[stereo ? 2 * i : i]), r = stereo ? ToPcm(samples[2 * i + 1]) : l;
            if (_count == RingFrames) { _head = (_head + 1) % RingFrames; _count--; }
            int k = (_head + _count) % RingFrames * 2;
            _ring[k] = l; _ring[k + 1] = r;
            _count++;
        }
        int max = BufSamples * 4; // bound latency
        if (_count > max) { int drop = _count - max; _head = (_head + drop) % RingFrames; _count = max; }
    }

    static short ToPcm(float v)
    {
        float f = v * 32767f;
        return f > 32767f ? (short)32767 : f < -32768f ? (short)-32768 : (short)f;
    }

    /// <summary>Submit queued data to free buffers (silence if starved). Emulation thread only.</summary>
    public void Pump()
    {
        if (_wave == IntPtr.Zero) return;
        for (int i = 0; i < BufCount; i++)
            if (_inFlight[i] && (Marshal.ReadInt32(_hdr[i], FlagsOffset) & WHDR_DONE) != 0) _inFlight[i] = false;
        for (int i = 0; i < BufCount; i++)
        {
            if (_inFlight[i]) continue;
            int inFlight = 0;
            foreach (bool b in _inFlight) if (b) inFlight++;
            if (inFlight >= 3) break; // ~3 buffers of latency
            if (_count < BufSamples && inFlight > 0) break; // wait for more data unless about to underrun
            int n = Math.Min(_count, BufSamples);
            for (int k = 0; k < n; k++) { int f = (_head + k) % RingFrames * 2; _tmp[2 * k] = _ring[f]; _tmp[2 * k + 1] = _ring[f + 1]; }
            _head = (_head + n) % RingFrames; _count -= n;
            for (int k = 2 * n; k < 2 * BufSamples; k++) _tmp[k] = 0;
            if (n < BufSamples) Starved++;
            Marshal.Copy(_tmp, 0, _data[i], BufSamples * 2);
            if (waveOutWrite(_wave, _hdr[i], HdrSize) == 0) { _inFlight[i] = true; _submitted += BufSamples; }
        }
    }

    public void Clear() { _head = _count = 0; }
    public void TrimTo(int samples) { if (_count > samples) { _head = (_head + _count - samples) % RingFrames; _count = samples; } }

    public void Dispose()
    {
        if (_wave == IntPtr.Zero) return;
        var w = _wave; _wave = IntPtr.Zero;
        _ = waveOutReset(w); // returns every queued buffer as done
        for (int i = 0; i < BufCount; i++)
        {
            // A header the driver still owns (unprepare fails) is leaked rather than freed under it.
            bool free = i >= _prepared || waveOutUnprepareHeader(w, _hdr[i], HdrSize) == 0;
            if (free) { if (_hdr[i] != IntPtr.Zero) Marshal.FreeHGlobal(_hdr[i]); if (_data[i] != IntPtr.Zero) Marshal.FreeHGlobal(_data[i]); }
            _hdr[i] = _data[i] = IntPtr.Zero;
        }
        _ = waveOutClose(w);
    }
}
