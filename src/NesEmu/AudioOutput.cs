using System.Runtime.InteropServices;

namespace NesEmu;

/// <summary>16-bit mono waveOut output with polling (no callback). Silence when starved or unavailable.</summary>
public sealed class AudioOutput : IDisposable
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
    readonly short[] _ring = new short[BufSamples * 8];
    int _head, _count;
    readonly short[] _tmp = new short[BufSamples];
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

    public AudioOutput(int sampleRate)
    {
        try
        {
            var fmt = new WaveFormatEx
            {
                Tag = 1, Channels = 1, SamplesPerSec = (uint)sampleRate, BitsPerSample = 16,
                BlockAlign = 2, AvgBytesPerSec = (uint)sampleRate * 2, Size = 0
            };
            if (waveOutOpen(out _wave, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL) != 0) { _wave = IntPtr.Zero; return; }
            for (int i = 0; i < BufCount; i++)
            {
                _data[i] = Marshal.AllocHGlobal(BufSamples * 2);
                _hdr[i] = Marshal.AllocHGlobal(HdrSize);
                var h = new WaveHdr { Data = _data[i], BufferLength = BufSamples * 2 };
                Marshal.StructureToPtr(h, _hdr[i], false);
                waveOutPrepareHeader(_wave, _hdr[i], HdrSize);
            }
        }
        catch { _wave = IntPtr.Zero; }
    }

    /// <summary>Queue samples (emulation thread only).</summary>
    public void Enqueue(float[] samples, int n)
    {
        if (_wave == IntPtr.Zero) return;
        for (int i = 0; i < n; i++)
        {
            float f = samples[i] * 32767f;
            short s = f > 32767f ? (short)32767 : f < -32768f ? (short)-32768 : (short)f;
            if (_count == _ring.Length) { _head = (_head + 1) % _ring.Length; _count--; }
            _ring[(_head + _count) % _ring.Length] = s;
            _count++;
        }
        int max = BufSamples * 4; // bound latency
        if (_count > max) { int drop = _count - max; _head = (_head + drop) % _ring.Length; _count = max; }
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
            for (int k = 0; k < n; k++) _tmp[k] = _ring[(_head + k) % _ring.Length];
            _head = (_head + n) % _ring.Length; _count -= n;
            for (int k = n; k < BufSamples; k++) _tmp[k] = 0;
            if (n < BufSamples) Starved++;
            Marshal.Copy(_tmp, 0, _data[i], BufSamples);
            if (waveOutWrite(_wave, _hdr[i], HdrSize) == 0) { _inFlight[i] = true; _submitted += BufSamples; }
        }
    }

    public void Clear() { _head = _count = 0; }

    public void Dispose()
    {
        if (_wave == IntPtr.Zero) return;
        var w = _wave; _wave = IntPtr.Zero;
        waveOutReset(w);
        for (int i = 0; i < BufCount; i++)
        {
            waveOutUnprepareHeader(w, _hdr[i], HdrSize);
            Marshal.FreeHGlobal(_hdr[i]); Marshal.FreeHGlobal(_data[i]);
        }
        waveOutClose(w);
    }
}
