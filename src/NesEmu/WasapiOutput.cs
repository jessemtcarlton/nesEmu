using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NesEmu;

/// <summary>
/// WASAPI shared-mode, event-driven float output (COM interop, no extra dependencies). A dedicated MTA thread owns all COM
/// objects: it waits on the engine's buffer event (one device period, typically 10 ms) - and is also woken by every
/// Enqueue - and moves queued samples from the ring into the endpoint buffer, so new audio reaches the device at once.
/// The stream runs at the mix format's rate (no resampling; the host emulates at that rate). Default-device changes /
/// invalidation re-open the stream (auto-converting if the new device's rate differs). Latency control: the host paces
/// emulation to keep <see cref="QueuedSamples"/> at <see cref="TargetSamples"/>; underruns during continuous playback
/// raise the target by one period (Oboe-style latency tuner, capped at 100 ms); 30 s without one gives a period back.
/// The ring holds stereo frames (left, right): a mono console's sample goes to both sides at <see cref="Enqueue"/>. Every count
/// here (queue, target, period) is in frames.
/// </summary>
sealed class WasapiOutput : IDisposable
{
    // ---- COM interop
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
    }

    const int ERender = 0, EConsole = 0, CLSCTX_ALL = 0x17, SHARED = 0;
    const uint EVENTCALLBACK = 0x00040000, AUTOCONVERTPCM = 0x80000000, SRC_DEFAULT_QUALITY = 0x08000000;
    const long BufferDuration = 500_000; // 50 ms endpoint buffer (capacity only; the fill level is what the host paces to)
    static readonly Guid IidAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    static readonly Guid IidRenderClient = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
    static readonly Guid FloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");

    // ---- shared state (guarded by _lock)
    readonly object _lock = new();
    const int RingFrames = 1 << 15, RingMask = RingFrames - 1;
    readonly float[] _ring = new float[RingFrames * 2]; // interleaved left/right
    int _head, _count; // frames
    uint _padding;
    long _lastEnqueue, _paddingTs;

    readonly Thread _thread;
    readonly AutoResetEvent _event = new(false);
    readonly ManualResetEventSlim _ready = new(false);
    volatile bool _quit, _ok;
    IAudioClient? _client;
    IAudioRenderClient? _render;
    int _channels;
    uint _bufferFrames;

    public int SampleRate { get; private set; }
    public int PeriodFrames { get; private set; }
    /// <summary>Engine-reported stream latency (on top of the queued samples), ms.</summary>
    public double StreamLatencyMs { get; private set; }
    public int Underruns { get; private set; }
    int _baseTarget;
    long _lastTune;
    public volatile int TargetSamples;
    long _playStart; // when playback last (re)started after a gap

    // Debug: NES_AUDIO_DUMP=<file prefix> records the enqueued stream (<prefix>.in.raw, float32 stereo, interleaved) and a per-wake
    // log of the render thread (<prefix>.log.csv: time ms, device padding, frames written, ring count, dropped, padded).
    static readonly string? DumpPrefix = Environment.GetEnvironmentVariable("NES_AUDIO_DUMP");
    readonly BinaryWriter? _dumpIn = DumpPrefix == null ? null : new BinaryWriter(File.Create(DumpPrefix + ".in.raw"));
    readonly StreamWriter? _dumpLog = DumpPrefix == null ? null : new StreamWriter(DumpPrefix + ".log.csv") { AutoFlush = false };
    int _dropped, _padded;

    WasapiOutput()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Audio (WASAPI)", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    /// <summary>Opens the default render endpoint; null when WASAPI is unavailable.</summary>
    public static WasapiOutput? TryCreate()
    {
        var w = new WasapiOutput();
        w._thread.Start();
        w._ready.Wait(3000);
        if (w._ok) return w;
        w.Dispose();
        return null;
    }

    /// <summary>Samples not yet played: ring + endpoint padding, the latter extrapolated from the last buffer event.</summary>
    public int QueuedSamples { get { lock (_lock) return _count + DevicePadding(Stopwatch.GetTimestamp()); } }
    int DevicePadding(long now) => (int)Math.Max(0, _padding - (now - _paddingTs) * SampleRate / Stopwatch.Frequency);

    /// <summary>Queues <paramref name="n"/> frames of <paramref name="channels"/> channels (1: each sample to both sides; 2:
    /// interleaved left/right).</summary>
    public void Enqueue(float[] samples, int n, int channels)
    {
        lock (_lock)
        {
            long now = Stopwatch.GetTimestamp();
            bool restart = now - _lastEnqueue > Stopwatch.Frequency / 20;
            if (restart) _playStart = now;
            if (restart || now - _playStart < Stopwatch.Frequency / 2)
            {
                // (re)starting after a gap (start-up, pause, rewind, muted fast-forward), and for the first half second
                // after it (frames still arrive unevenly; game audio almost always starts silent): queue a silent cushion
                // up to the target so playback does not start on the edge of an underrun or with a deficit the +-0.5%
                // rate control needs ~10 s to make up
                int pad = TargetSamples - n - _count - DevicePadding(now);
                for (int i = 0; i < pad && _count < RingFrames; i++) { int k = ((_head + _count) & RingMask) * 2; _ring[k] = _ring[k + 1] = 0; _count++; _padded++; }
            }
            bool stereo = channels == 2;
            if (_dumpIn != null)
                for (int i = 0; i < n; i++) { _dumpIn.Write(samples[i * channels]); _dumpIn.Write(samples[i * channels + (stereo ? 1 : 0)]); }
            for (int i = 0; i < n; i++)
            {
                if (_count == RingFrames) { _head = (_head + 1) & RingMask; _count--; }
                int k = ((_head + _count) & RingMask) * 2;
                if (stereo) { _ring[k] = samples[2 * i]; _ring[k + 1] = samples[2 * i + 1]; }
                else _ring[k] = _ring[k + 1] = samples[i];
                _count++;
            }
            int max = Math.Max(SampleRate / 10, TargetSamples * 2); // bound latency if the device stalls
            if (_count > max) { _dropped += _count - max; _head = (_head + _count - max) & RingMask; _count = max; }
            _lastEnqueue = now;
        }
        _event.Set(); // wake the audio thread now: the new frame goes into the endpoint buffer immediately, not at the next period
    }

    public void Clear() { lock (_lock) _head = _count = 0; }
    /// <summary>Drops the oldest samples so that at most <paramref name="samples"/> are waiting (ring + device buffer).</summary>
    public void TrimTo(int samples)
    {
        lock (_lock)
        {
            int excess = _count + DevicePadding(Stopwatch.GetTimestamp()) - samples;
            if (excess <= 0) return;
            excess = Math.Min(excess, _count);
            _head = (_head + excess) & RingMask;
            _count -= excess;
            _dropped += excess;
        }
    }

    bool Open(int rate)
    {
        Close();
        IntPtr mix = IntPtr.Zero, fmt = IntPtr.Zero;
        // COM objects of this attempt: whatever is not handed over to _client / _render is released in finally
        IMMDeviceEnumerator? en = null; IMMDevice? dev = null; IAudioClient? client = null; object? ro = null;
        try
        {
            en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
            if (en.GetDefaultAudioEndpoint(ERender, EConsole, out dev) != 0 || dev == null) return false;
            var iid = IidAudioClient;
            if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var o) != 0) return false;
            client = (IAudioClient)o;
            if (client.GetMixFormat(out mix) != 0) return false;
            int mixCh = Marshal.ReadInt16(mix, 2);
            int mixRate = Marshal.ReadInt32(mix, 4);
            if (rate == 0) rate = mixRate;
            // Always a plain stereo stream (front left + right), like any other app: Windows maps it onto the device layout.
            // Copying the mono signal into every channel of a 5.1/7.1 mix format put full-range audio into the LFE and
            // surround channels, which bass management / virtual surround then filtered and mixed into a thin, wrong sound
            // (pulse channels seemed to be missing).
            int ch = 2, mask = 3;
            // float32 stereo, our rate
            fmt = Marshal.AllocHGlobal(40);
            Marshal.WriteInt16(fmt, 0, unchecked((short)0xFFFE));
            Marshal.WriteInt16(fmt, 2, (short)ch);
            Marshal.WriteInt32(fmt, 4, rate);
            Marshal.WriteInt32(fmt, 8, rate * ch * 4);
            Marshal.WriteInt16(fmt, 12, (short)(ch * 4));
            Marshal.WriteInt16(fmt, 14, 32);
            Marshal.WriteInt16(fmt, 16, 22);
            Marshal.WriteInt16(fmt, 18, 32);
            Marshal.WriteInt32(fmt, 20, mask);
            Marshal.Copy(FloatSubtype.ToByteArray(), 0, fmt + 24, 16);
            uint flags = EVENTCALLBACK | (rate != mixRate || ch != mixCh ? AUTOCONVERTPCM | SRC_DEFAULT_QUALITY : 0);
            if (client.Initialize(SHARED, flags, BufferDuration, 0, fmt, IntPtr.Zero) != 0) return false;
            if (client.SetEventHandle(_event.SafeWaitHandle.DangerousGetHandle()) != 0) return false;
            client.GetBufferSize(out _bufferFrames);
            client.GetDevicePeriod(out long defPeriod, out _);
            client.GetStreamLatency(out long lat);
            var riid = IidRenderClient;
            if (client.GetService(ref riid, out ro) != 0) return false;
            _render = (IAudioRenderClient)ro;
            _client = client;
            _channels = ch;
            SampleRate = rate;
            PeriodFrames = (int)Math.Max(1, defPeriod * rate / 10_000_000);
            StreamLatencyMs = lat / 10_000.0;
            if (TargetSamples == 0) TargetSamples = _baseTarget = rate / 60 + PeriodFrames + rate / 200; // one video frame + one period + 5 ms
            return client.Start() == 0;
        }
        catch { Close(); return false; }
        finally
        {
            if (mix != IntPtr.Zero) Marshal.FreeCoTaskMem(mix);
            if (fmt != IntPtr.Zero) Marshal.FreeHGlobal(fmt);
            if (ro != null && !ReferenceEquals(ro, _render)) ReleaseCom(ro);
            if (client != null && !ReferenceEquals(client, _client)) ReleaseCom(client);
            if (dev != null) ReleaseCom(dev);
            if (en != null) ReleaseCom(en);
        }
    }

    static void ReleaseCom(object o)
    {
        try { Marshal.ReleaseComObject(o); } catch (ArgumentException) { } catch (InvalidComObjectException) { }
    }

    void Close()
    {
        try { _client?.Stop(); } catch { }
        if (_render != null) { try { Marshal.ReleaseComObject(_render); } catch { } _render = null; }
        if (_client != null) { try { Marshal.ReleaseComObject(_client); } catch { } _client = null; }
        lock (_lock) _padding = 0;
    }

    void Run()
    {
        _ok = Open(0);
        _ready.Set();
        if (!_ok) { Close(); return; }
        int lastFill = -1; // endpoint fill after the previous wake's write (-1 = not playing; 0 = already counted as dry)
        while (!_quit)
        {
            _event.WaitOne(100);
            if (_quit) break;
            var c = _client; var r = _render;
            if (c == null || r == null || c.GetCurrentPadding(out uint pad) != 0)
            {
                // device lost / default device changed: reopen at the same rate (the engine converts if the device differs)
                Thread.Sleep(200);
                if (!_quit) Open(SampleRate);
                lastFill = -1;
                continue;
            }
            lock (_lock)
            {
                bool playing = Stopwatch.GetTimestamp() - _lastEnqueue < Stopwatch.Frequency / 20;
                if (pad == 0 && lastFill > 0 && lastFill < PeriodFrames && playing)
                {
                    // the engine pulled a period but less than that was queued (a glitch) while the game was producing
                    // audio: raise the target by one period (max 100 ms)
                    Underruns++;
                    // the first second of playback (JIT, refresh measurement, vsync lock) is not representative: refill
                    // but do not raise the target for it, or start-up hiccups would cost latency for the next 30 s+
                    if (Stopwatch.GetTimestamp() - _playStart > Stopwatch.Frequency)
                        TargetSamples = Math.Min(SampleRate / 10, TargetSamples + PeriodFrames);
                    _lastTune = Stopwatch.GetTimestamp();
                    // put the cushion back at once (silence ahead of what is queued). The rate control may only move
                    // +-0.5%, which takes ~15 s to rebuild a cushion, so without this the queue hovers near empty and
                    // every late frame is another dropout.
                    int refill = TargetSamples - _count;
                    for (int i = 0; i < refill && _count < RingFrames; i++) { _head = (_head - 1) & RingMask; _ring[_head * 2] = _ring[_head * 2 + 1] = 0; _count++; _padded++; }
                }
                else if (playing && TargetSamples > _baseTarget && Stopwatch.GetTimestamp() - _lastTune > 30 * Stopwatch.Frequency)
                {
                    // 30 s without a glitch: give one period back (a transient load spike should not cost latency forever)
                    TargetSamples = Math.Max(_baseTarget, TargetSamples - PeriodFrames);
                    _lastTune = Stopwatch.GetTimestamp();
                }
                int n = (int)Math.Min(_bufferFrames - pad, (uint)_count);
                if (n > 0 && r.GetBuffer((uint)n, out IntPtr data) == 0)
                {
                    unsafe
                    {
                        float* d = (float*)data;
                        int ch = _channels;
                        for (int i = 0; i < n; i++)
                        {
                            int k = ((_head + i) & RingMask) * 2;
                            if (ch == 2) { *d++ = _ring[k]; *d++ = _ring[k + 1]; }
                            else for (int j = 0; j < ch; j++) *d++ = (_ring[k] + _ring[k + 1]) * 0.5f;
                        }
                    }
                    r.ReleaseBuffer((uint)n, 0);
                    _head = (_head + n) & RingMask; _count -= n;
                    pad += (uint)n;
                }
                _dumpLog?.WriteLine($"{Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency:0.00},{pad - (uint)Math.Max(0, n)},{Math.Max(0, n)},{_count},{_dropped},{_padded}");
                _padding = pad; _paddingTs = Stopwatch.GetTimestamp();
                lastFill = playing ? (int)pad : -1;
            }
        }
        Close();
        lock (_lock) { _dumpIn?.Dispose(); _dumpLog?.Dispose(); }
    }

    public void Dispose()
    {
        _quit = true;
        _event.Set();
        // the audio thread releases the COM objects itself when it leaves; the event is freed only once it has gone
        if (!_thread.IsAlive || _thread.Join(2000)) _event.Dispose();
    }
}
