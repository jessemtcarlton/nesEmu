using System.Diagnostics;
using NesCore.Display;

namespace NesCore.Video;

/// <summary>
/// Records emulated frames and their sound into a video file through a platform's <see cref="IVideoSink"/>, off the emulation
/// thread. The emulation thread hands over each finished frame with the samples the console made during it (<see cref="AddFrame"/>,
/// a copy into a slot of a fixed pool: no allocation, memory bounded); a worker thread composes the picture
/// (<see cref="VideoComposer"/>), converts the sound and feeds the encoder. Frame <c>n</c> is stamped <c>n / fps</c> (the console's
/// exact rate) and the sound runs on its own sample count, so a recording made at fast-forward or with pauses plays at the
/// console's real speed, and picture and sound stay together over hours.
/// <para>When the encoder falls behind and no slot frees up within the caller's wait, the frame's picture and sound are dropped
/// (<see cref="DroppedFrames"/>): the previous picture stays up for that frame, and the sound is filled with silence so the
/// following frames keep their place.</para>
/// </summary>
public sealed class VideoRecorder : IDisposable
{
    /// <summary>Slots in the pool: how far the encoder may fall behind before frames are dropped.</summary>
    public const int DefaultSlots = 10;

    sealed class Slot
    {
        public readonly uint[] Pixels = new uint[Ppu.Width * Ppu.Height];
        public readonly ushort[] Indices = new ushort[Ppu.Width * Ppu.Height];
        public bool HasIndices;
        public int Phase;
        public float[] Audio = new float[4096];
        public int AudioCount;
        public long Frame;
    }

    readonly IVideoSink _sink;
    readonly VideoOptions _options;
    readonly DisplayOptions _display;
    readonly int _srcW, _srcH, _align;
    readonly double _fps;
    readonly int _inRate, _outRate;
    readonly bool _audio, _indices;
    readonly object _lk = new();
    readonly Queue<Slot> _work = new();
    readonly Stack<Slot> _free = new();
    readonly VideoComposer _composer = new();
    Thread? _thread;
    bool _stopping;
    volatile bool _failed;
    volatile string? _error;
    long _frames, _dropped;

    // sound (worker thread)
    long _inSamples;        // input samples taken so far, after drift correction
    long _outSamples;       // samples written to the sink
    double _resPos;         // resampler: position of the next output frame between _resLast and the next input
    float _resLast, _resLastR;
    short[] _pcm = new short[8192];

    /// <param name="sink">The encoder and file (disposed by the recorder).</param>
    /// <param name="options">Picture, size, quality, sound.</param>
    /// <param name="display">The game view's display options (crop, aspect, rotation; filter and TV frame for "as displayed").</param>
    /// <param name="fps">Frames per second (<see cref="VideoTiming.ExactFrameRate"/>).</param>
    /// <param name="sampleRate">The console's sample rate (what <see cref="AddFrame"/>'s samples are at).</param>
    /// <param name="sourceWidth">The console picture's width.</param>
    /// <param name="sourceHeight">The console picture's height.</param>
    /// <param name="align">The output size is a multiple of this (2; 16 for some phone encoders).</param>
    /// <param name="slots">Frames that may wait for the encoder.</param>
    public VideoRecorder(IVideoSink sink, VideoOptions options, DisplayOptions display, double fps, int sampleRate, int sourceWidth, int sourceHeight,
        int align = 2, int slots = DefaultSlots)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(display);
        if (!(fps is > 1 and < 1000)) throw new ArgumentOutOfRangeException(nameof(fps));
        if (sampleRate is < 8000 or > 384000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        _sink = sink;
        _options = options.Clone().Normalize();
        _display = display.Clone();
        _fps = fps;
        // a picture wider than the front (the Virtual Boy's 384 / 768) keeps its width: the composer draws it squeezed and
        // stretched back (DisplayOptions.ForSystem, FrontFrame.SqueezeWide)
        _srcW = Math.Clamp(sourceWidth, 1, FrontFrame.MaxWideWidth); _srcH = Math.Clamp(sourceHeight, 1, Ppu.Height);
        _align = align;
        _inRate = sampleRate;
        _outRate = sampleRate is 44100 or 48000 ? sampleRate : 48000; // what AAC encoders take everywhere
        _audio = _options.Audio;
        // the NES's composite / RF signal is decoded from its palette indices (DisplayOptions.WantsNesIndices; a 256x240 picture)
        var shown = _display.WithSignalStage();
        _indices = _options.Picture == VideoPicture.AsDisplayed && shown.Signal is SignalMode.Composite or SignalMode.Rf && _srcW == Ppu.Width && _srcH == Ppu.Height;
        for (int i = 0; i < Math.Max(2, slots); i++) _free.Push(new Slot());
        _composer.Parallel = true;
    }

    /// <summary>The console recorded (set before <see cref="Start"/>): how its picture is shown (<see cref="DisplayOptions.ForSystem"/>).
    /// A Super NES's source size is its low-resolution one; its hi-res and interlaced frames are halved (<see cref="FrontFrame.CopyHalf"/>).</summary>
    public Systems.ConsoleSystem System { get; init; }

    /// <summary>The sound's channels (set before <see cref="Start"/>): 1 for a mono console (the NES), 2 for a stereo one, whose
    /// <see cref="AddFrame"/> samples are interleaved left/right. The file's sound has as many.</summary>
    public int AudioChannels { get; init; } = 1;

    /// <summary>The "as displayed" picture (filter, scaling, TV frame) is made with the thread pool's help (default; set false
    /// before <see cref="Start"/> to keep a recording on one thread, as the tests do).</summary>
    public bool ParallelPicture { get => _composer.Parallel; set => _composer.Parallel = value; }

    /// <summary>The file's streams (valid after <see cref="Start"/>).</summary>
    public VideoStreamFormat Format { get; private set; }
    /// <summary>Frames recorded so far, dropped ones included (the recording's length is this / fps).</summary>
    public long Frames => Interlocked.Read(ref _frames);
    /// <summary>Frames whose picture and sound were dropped because the encoder fell behind.</summary>
    public long DroppedFrames => Interlocked.Read(ref _dropped);
    long _composeTicks, _encodeTicks, _written;
    /// <summary>Average time the encoder thread spent per frame on the picture (filter, scaling, TV frame), in ms; read after <see cref="Stop"/>.</summary>
    public double ComposeMs => _written == 0 ? 0 : _composeTicks * 1000.0 / Stopwatch.Frequency / _written;
    /// <summary>Average time per frame in the sink (colour conversion and encoding, picture and sound), in ms; read after <see cref="Stop"/>.</summary>
    public double EncodeMs => _written == 0 ? 0 : _encodeTicks * 1000.0 / Stopwatch.Frequency / _written;
    /// <summary>Length of the recording so far, seconds.</summary>
    public double Seconds => Frames / _fps;
    /// <summary>Frames per second of the recording.</summary>
    public double Fps => _fps;
    /// <summary>Why the recording failed, or null. Set on the worker thread; the recording stops taking frames then.</summary>
    public string? Error => _error;
    /// <summary>The recording failed (<see cref="Error"/>); <see cref="Stop"/> still releases the file.</summary>
    public bool Failed => _failed;
    /// <summary>The emulator should copy the NES's palette indices (the composite signal of an "as displayed" recording).</summary>
    public bool WantsIndices => _indices;

    /// <summary>Opens the file and the encoders on the worker thread and waits for them. Throws what <see cref="IVideoSink.Open"/>
    /// throws (no encoder, file not writable).</summary>
    public void Start()
    {
        if (_thread != null) throw new InvalidOperationException("already started");
        if (AudioChannels is not (1 or 2)) throw new InvalidOperationException("A recording's sound has 1 or 2 channels");
        _composer.Setup(_options, _display, _srcW, _srcH, _align, System, _fps);
        var fmt = new VideoStreamFormat(_composer.Width, _composer.Height, _fps,
            _options.VideoBitrate(_composer.Width, _composer.Height, _fps), _audio ? _outRate : 0,
            AudioChannels == 2 ? VideoOptions.StereoAudioBitrate : VideoOptions.AudioBitrate, AudioChannels);
        Format = fmt;
        Exception? openError = null;
        using var opened = new ManualResetEventSlim(false);
        _thread = new Thread(() =>
        {
            // the sink lives on this thread from Open to Dispose (Media Foundation's COM objects stay with the thread that made them)
            try
            {
                try { _sink.Open(fmt); }
                catch (Exception ex) { openError = ex; return; }
                finally { opened.Set(); }
                Work();
            }
            finally { _sink.Dispose(); }
        }) { IsBackground = true, Name = "Video encoder" };
        _thread.Start();
        opened.Wait();
        if (openError != null)
        {
            _thread.Join();
            _thread = null;
            _failed = true;
            throw openError;
        }
    }

    /// <summary>
    /// Adds one emulated frame (emulation thread): its picture (<paramref name="width"/> x <paramref name="height"/>, rows of
    /// <paramref name="width"/>; any size up to 256x240, or up to 512x480 halved, a Virtual Boy picture up to 768 wide squeezed; the size the recording
    /// started with: a Virtual Boy display mode change must end the recording), the NES's palette indices when <see cref="WantsIndices"/>, and the
    /// samples the console made during it (interleaved left/right when <see cref="AudioChannels"/> is 2). Waits up to <paramref name="timeoutMs"/> (-1 = as long as it takes) for a free slot,
    /// then drops the frame. Returns false when the frame was dropped or the recording has failed.
    /// </summary>
    public bool AddFrame(uint[] picture, int width, int height, ushort[]? indices, int colorPhase, ReadOnlySpan<float> samples, int timeoutMs)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (_failed || _thread == null) return false;
        Slot? s = null;
        lock (_lk)
        {
            if (_stopping) return false;
            if (_free.Count == 0 && timeoutMs != 0)
            {
                long until = Environment.TickCount64 + timeoutMs;
                while (_free.Count == 0 && !_failed)
                {
                    int left = timeoutMs < 0 ? Timeout.Infinite : (int)Math.Max(0, until - Environment.TickCount64);
                    if (left == 0 || !Monitor.Wait(_lk, left)) break;
                }
            }
            if (_free.Count > 0) s = _free.Pop();
        }
        long frame = Interlocked.Increment(ref _frames) - 1;
        if (s == null) { Interlocked.Increment(ref _dropped); return false; }
        s.Frame = frame;
        if (System is Systems.ConsoleSystem.VirtualBoy or Systems.ConsoleSystem.GameAndWatch && width > Ppu.Width) FrontFrame.SqueezeWide(picture, width, height, s.Pixels, default);
        else if (width > Ppu.Width || height > Ppu.Height) FrontFrame.CopyHalf(picture, width, height, s.Pixels);
        else if (width == Ppu.Width && height == Ppu.Height) Buffer.BlockCopy(picture, 0, s.Pixels, 0, Ppu.Width * Ppu.Height * 4);
        else FrontFrame.Copy(picture, Math.Min(width, Ppu.Width), Math.Min(height, Ppu.Height), s.Pixels);
        s.HasIndices = _indices && indices != null && indices.Length >= s.Indices.Length;
        if (s.HasIndices) Buffer.BlockCopy(indices!, 0, s.Indices, 0, s.Indices.Length * 2);
        s.Phase = colorPhase;
        s.AudioCount = 0;
        if (_audio)
        {
            if (s.Audio.Length < samples.Length) s.Audio = new float[samples.Length]; // a long frame after a pause: rare, grows once
            samples.CopyTo(s.Audio);
            s.AudioCount = samples.Length;
        }
        lock (_lk) { _work.Enqueue(s); Monitor.PulseAll(_lk); }
        return true;
    }

    void Work()
    {
        while (true)
        {
            Slot s;
            lock (_lk)
            {
                while (_work.Count == 0 && !_stopping) Monitor.Wait(_lk);
                if (_work.Count == 0) break;
                s = _work.Dequeue();
            }
            try
            {
                if (!_failed)
                {
                    long t0 = Stopwatch.GetTimestamp();
                    _composer.Compose(s.Pixels, s.HasIndices ? s.Indices : null, s.Phase);
                    long t1 = Stopwatch.GetTimestamp();
                    _sink.WriteVideo(_composer.Output, VideoTiming.FrameTime(s.Frame, _fps), VideoTiming.FrameDuration(s.Frame, _fps));
                    if (_audio) Sound(s.Audio, s.AudioCount, s.Frame);
                    _composeTicks += t1 - t0;
                    _encodeTicks += Stopwatch.GetTimestamp() - t1;
                    _written++;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Fail(ex);
            }
            finally
            {
                lock (_lk) { _free.Push(s); Monitor.PulseAll(_lk); }
            }
        }
        try { if (!_failed) _sink.Finish(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Fail(ex); }
    }

    void Fail(Exception ex)
    {
        _error ??= ex.Message;
        _failed = true;
        lock (_lk) Monitor.PulseAll(_lk);
    }

    /// <summary>
    /// The frame's samples, kept in step with the frame count: by the end of frame <paramref name="frame"/> the sound holds
    /// <see cref="VideoTiming.SamplesBy"/> samples, give or take half a frame. A dropped frame (no samples) is filled with silence;
    /// a frame with too many (a resumed device queue) loses the excess. At the console's exact rate neither happens otherwise.
    /// </summary>
    void Sound(float[] samples, int floats, long frame)
    {
        int ch = AudioChannels;
        int count = floats / ch; // frames: one sample per channel
        long want = VideoTiming.SamplesBy(frame, _fps, _inRate);
        long have = _inSamples + count;
        double perFrame = _inRate / _fps;
        int pad = 0;
        if (have - want > perFrame / 2) count = (int)Math.Max(0, count - (have - want));
        else if (want - have > perFrame / 2) pad = (int)(want - have);
        _inSamples += count + pad;
        int outMax = ((int)((count + pad) * (double)_outRate / _inRate) + 4) * ch;
        if (_pcm.Length < outMax) _pcm = new short[outMax];
        int n = 0; // frames written
        if (_outRate == _inRate)
        {
            for (int i = 0; i < pad * ch; i++) _pcm[i] = 0;
            for (int i = 0; i < count * ch; i++) _pcm[pad * ch + i] = ToPcm(samples[i]);
            n = pad + count;
        }
        else
        {
            // linear interpolation: output frame k sits at input position _resPos (0 = _resLast, 1 = this input frame); both
            // channels at the same position
            double step = (double)_inRate / _outRate;
            for (int i = 0; i < pad + count; i++)
            {
                float cur = i < pad ? 0 : samples[(i - pad) * ch];
                float curR = ch == 2 && i >= pad ? samples[(i - pad) * 2 + 1] : 0;
                while (_resPos <= 1)
                {
                    float f = (float)_resPos;
                    if (ch == 1) _pcm[n] = ToPcm(_resLast + f * (cur - _resLast));
                    else
                    {
                        _pcm[2 * n] = ToPcm(_resLast + f * (cur - _resLast));
                        _pcm[2 * n + 1] = ToPcm(_resLastR + f * (curR - _resLastR));
                    }
                    n++;
                    _resPos += step;
                }
                _resPos -= 1;
                _resLast = cur; _resLastR = curR;
            }
        }
        if (n == 0) return;
        long t = VideoTiming.SampleTime(_outSamples, _outRate);
        _outSamples += n;
        _sink.WriteAudio(_pcm, n, t, VideoTiming.SampleTime(_outSamples, _outRate) - t);
    }

    static short ToPcm(float v) => (short)Math.Clamp((int)MathF.Round(v * 32767f), -32768, 32767);

    /// <summary>Stops taking frames, encodes the ones waiting and completes the file (or, after a failure, just closes it).
    /// Returns <see cref="Error"/>. Safe to call more than once.</summary>
    public string? Stop()
    {
        var t = _thread;
        if (t == null) return _error;
        lock (_lk) { _stopping = true; Monitor.PulseAll(_lk); }
        t.Join();
        _thread = null;
        return _error;
    }

    public void Dispose() => Stop();
}
