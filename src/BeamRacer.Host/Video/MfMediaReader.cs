using static NesEmu.Video.MediaFoundation;

namespace NesEmu.Video;

/// <summary>What <see cref="MfMediaReader"/> found in a video file.</summary>
sealed class MfMediaInfo
{
    /// <summary>Length of the presentation, 100-ns ticks.</summary>
    public long Duration;
    public int Width, Height;
    public uint FpsNum, FpsDen;
    public bool HasVideo, HasAudio;
    public int AudioRate, AudioChannels;
    public double Fps => FpsDen == 0 ? 0 : FpsNum / (double)FpsDen;
}

/// <summary>One decoded picture: its time and its luma plane (with the chroma behind it, NV12).</summary>
readonly ref struct MfFrame(long time, long duration, ReadOnlySpan<byte> nv12, int stride, int width, int height, int alignedHeight)
{
    public long Time { get; } = time;
    public long Duration { get; } = duration;
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int Stride { get; } = stride;
    readonly ReadOnlySpan<byte> _nv12 = nv12;
    readonly int _alignedHeight = alignedHeight;

    /// <summary>Luma at (x, y), 16-235.</summary>
    public int Y(int x, int y) => _nv12[y * Stride + x];

    /// <summary>The pixel at (x, y) as 0xFFRRGGBB (BT.709, limited range).</summary>
    public uint Rgb(int x, int y)
    {
        int c = _alignedHeight * Stride + y / 2 * Stride + (x & ~1);
        return NesCore.Video.Yuv.ToRgb(Y(x, y), _nv12[c], _nv12[c + 1]);
    }

    /// <summary>Mean luma of the whole picture.</summary>
    public double MeanY()
    {
        long sum = 0;
        for (int y = 0; y < Height; y++) for (int x = 0; x < Width; x++) sum += _nv12[y * Stride + x];
        return sum / (double)Math.Max(1, Width * Height);
    }
}

/// <summary>
/// Reads a video file back with Media Foundation's source reader, decoding the picture to NV12 and the sound to 16-bit PCM: for
/// the tests that check a recording (NesTest videotest, the app's --selftest). Not used while recording.
/// </summary>
static unsafe class MfMediaReader
{
    public delegate void FrameHandler(in MfFrame frame);

    /// <summary>The streams and length of <paramref name="path"/>. Throws <see cref="IOException"/> when Media Foundation cannot open it.</summary>
    public static MfMediaInfo Probe(string path)
    {
        var info = new MfMediaInfo();
        Use(path, r =>
        {
            _ = GetDuration(r, out info.Duration);
            if (GetCurrentMediaType(r, MF_SOURCE_READER_FIRST_VIDEO_STREAM, out var vt) >= 0)
            {
                info.HasVideo = true;
                if (GetUInt64(vt, MF_MT_FRAME_SIZE, out ulong size) >= 0) { info.Width = (int)(size >> 32); info.Height = (int)(uint)size; }
                if (GetUInt64(vt, MF_MT_FRAME_RATE, out ulong rate) >= 0) { info.FpsNum = (uint)(rate >> 32); info.FpsDen = (uint)rate; }
                Release(ref vt);
            }
            if (GetCurrentMediaType(r, MF_SOURCE_READER_FIRST_AUDIO_STREAM, out var at) >= 0)
            {
                info.HasAudio = true;
                if (GetUInt32(at, MF_MT_AUDIO_SAMPLES_PER_SECOND, out uint sr) >= 0) info.AudioRate = (int)sr;
                if (GetUInt32(at, MF_MT_AUDIO_NUM_CHANNELS, out uint ch) >= 0) info.AudioChannels = (int)ch;
                Release(ref at);
            }
        });
        return info;
    }

    /// <summary>Decodes every picture of the first video stream, in order. Returns the number of pictures.</summary>
    public static int DecodeVideo(string path, FrameHandler onFrame)
    {
        int count = 0;
        Use(path, r =>
        {
            Check(SetStreamSelection(r, MF_SOURCE_READER_ALL_STREAMS, false), "SetStreamSelection");
            Check(SetStreamSelection(r, MF_SOURCE_READER_FIRST_VIDEO_STREAM, true), "SetStreamSelection");
            IntPtr type = IntPtr.Zero;
            Check(MFCreateMediaType(out type), "MFCreateMediaType");
            try
            {
                SetGuid(type, MF_MT_MAJOR_TYPE, MFMediaType_Video);
                SetGuid(type, MF_MT_SUBTYPE, MFVideoFormat_NV12);
                Check(SetCurrentMediaType(r, MF_SOURCE_READER_FIRST_VIDEO_STREAM, type), "no H.264 decoder (SetCurrentMediaType NV12)");
            }
            finally { Release(ref type); }
            Check(GetCurrentMediaType(r, MF_SOURCE_READER_FIRST_VIDEO_STREAM, out var cur), "GetCurrentMediaType");
            int w, h, stride;
            try
            {
                Check(GetUInt64(cur, MF_MT_FRAME_SIZE, out ulong size), "frame size");
                w = (int)(size >> 32); h = (int)(uint)size;
                stride = GetUInt32(cur, MF_MT_DEFAULT_STRIDE, out uint st) >= 0 ? (int)st : w;
            }
            finally { Release(ref cur); }
            while (true)
            {
                Check(ReadSample(r, MF_SOURCE_READER_FIRST_VIDEO_STREAM, out uint flags, out long time, out var sample), "ReadSample (video)");
                if (sample != IntPtr.Zero)
                {
                    try
                    {
                        _ = GetSampleDuration(sample, out long dur);
                        Check(ConvertToContiguousBuffer(sample, out var buf), "ConvertToContiguousBuffer");
                        try
                        {
                            Check(Lock(buf, out byte* p, out _, out uint len), "Lock");
                            try
                            {
                                // the decoder's buffer may have rows padded to 16: the chroma starts after the aligned height
                                int alignedH = stride > 0 ? (int)(len * 2 / 3 / (uint)stride) : h;
                                onFrame(new MfFrame(time, dur, new ReadOnlySpan<byte>(p, (int)len), stride, w, h, Math.Max(h, alignedH)));
                            }
                            finally { _ = Unlock(buf); }
                        }
                        finally { Release(ref buf); }
                    }
                    finally { Release(ref sample); }
                    count++;
                }
                if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0) break;
            }
        });
        return count;
    }

    /// <summary>Decodes the first audio stream to 16-bit PCM: one channel (<paramref name="channel"/>, 0 = left or mono; a mono
    /// stream gives its only channel for any). Returns the samples, the rate and the time of the first decoded sample (100-ns ticks).</summary>
    public static (short[] Samples, int Rate, long FirstTime) DecodeAudio(string path, int channel = 0)
    {
        var all = new List<short>();
        int rate = 0, channels = 1;
        long first = -1;
        Use(path, r =>
        {
            Check(SetStreamSelection(r, MF_SOURCE_READER_ALL_STREAMS, false), "SetStreamSelection");
            Check(SetStreamSelection(r, MF_SOURCE_READER_FIRST_AUDIO_STREAM, true), "SetStreamSelection");
            IntPtr type = IntPtr.Zero;
            Check(MFCreateMediaType(out type), "MFCreateMediaType");
            try
            {
                SetGuid(type, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
                SetGuid(type, MF_MT_SUBTYPE, MFAudioFormat_PCM);
                SetUInt32(type, MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
                Check(SetCurrentMediaType(r, MF_SOURCE_READER_FIRST_AUDIO_STREAM, type), "no AAC decoder (SetCurrentMediaType PCM)");
            }
            finally { Release(ref type); }
            Check(GetCurrentMediaType(r, MF_SOURCE_READER_FIRST_AUDIO_STREAM, out var cur), "GetCurrentMediaType");
            try
            {
                _ = GetUInt32(cur, MF_MT_AUDIO_SAMPLES_PER_SECOND, out uint sr); rate = (int)sr;
                if (GetUInt32(cur, MF_MT_AUDIO_NUM_CHANNELS, out uint ch) >= 0) channels = Math.Max(1, (int)ch);
            }
            finally { Release(ref cur); }
            while (true)
            {
                Check(ReadSample(r, MF_SOURCE_READER_FIRST_AUDIO_STREAM, out uint flags, out long time, out var sample), "ReadSample (audio)");
                if (sample != IntPtr.Zero)
                {
                    if (first < 0) first = time;
                    try
                    {
                        Check(ConvertToContiguousBuffer(sample, out var buf), "ConvertToContiguousBuffer");
                        try
                        {
                            Check(Lock(buf, out byte* p, out _, out uint len), "Lock");
                            try
                            {
                                var s = new ReadOnlySpan<short>(p, (int)(len / 2));
                                int c = Math.Clamp(channel, 0, channels - 1);
                                for (int i = c; i < s.Length; i += channels) all.Add(s[i]);
                            }
                            finally { _ = Unlock(buf); }
                        }
                        finally { Release(ref buf); }
                    }
                    finally { Release(ref sample); }
                }
                if ((flags & MF_SOURCE_READERF_ENDOFSTREAM) != 0) break;
            }
        });
        return (all.ToArray(), rate, Math.Max(0, first));
    }

    static void Use(string path, Action<IntPtr> body)
    {
        bool com = Enter();
        IntPtr reader = IntPtr.Zero;
        try
        {
            int hr = MFCreateSourceReaderFromURL(Path.GetFullPath(path), IntPtr.Zero, out reader);
            if (hr < 0) throw new IOException($"Media Foundation cannot open {path} (error 0x{hr:X8})", hr);
            body(reader);
        }
        finally
        {
            Release(ref reader);
            Leave(com);
        }
    }
}
