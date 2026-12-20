using NesCore.Video;
using static NesEmu.Video.MediaFoundation;

namespace NesEmu.Video;

/// <summary>
/// Writes a recording to an .mp4 file with Windows Media Foundation's sink writer: H.264 (High profile, BT.709 limited range,
/// fed NV12 converted by <see cref="Yuv"/>) and mono AAC from 16-bit PCM. The encoders are the software ones Windows ships
/// (hardware encoders are not asked for: no GPU work while a game runs). Windows editions without the media features (N / KN
/// without the Media Feature Pack) have no H.264 encoder: <see cref="Open"/> says so. Every member runs on the recorder's thread.
/// </summary>
sealed unsafe class MfVideoWriter : IVideoSink
{
    readonly string _path;
    IntPtr _writer;
    uint _video, _audio;
    bool _hasAudio, _entered, _uninitCom, _finished;
    int _channels = 1;
    int _w, _h;

    /// <summary>A writer for <paramref name="path"/> (replaced if it exists).</summary>
    public MfVideoWriter(string path) => _path = Path.GetFullPath(path);

    /// <summary>Creates the file and both encoders.</summary>
    public void Open(VideoStreamFormat format)
    {
        if (_writer != IntPtr.Zero) throw new InvalidOperationException("already open");
        if (format.Width <= 0 || format.Height <= 0 || ((format.Width | format.Height) & 1) != 0) throw new ArgumentException("the picture size must be even");
        _uninitCom = Enter();
        _entered = true;
        _w = format.Width; _h = format.Height;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        // No B-frames: with them the MP4 sink starts the video one frame late (a composition offset with no edit list), so the
        // picture would trail the sound. High profile with the B-frame count set to 0; Baseline if the encoder will not take that.
        if (Create(format, H264ProfileHigh)) return;
        Release(ref _writer);
        Create(format, H264ProfileBase);
    }

    /// <summary>Builds the sink writer with an H.264 <paramref name="profile"/>; false when B-frames could not be turned off.</summary>
    bool Create(VideoStreamFormat format, uint profile)
    {
        IntPtr attrs = IntPtr.Zero, type = IntPtr.Zero;
        try
        {
            Check(MFCreateAttributes(out attrs, 2), "MFCreateAttributes");
            SetUInt32(attrs, MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, 0);
            SetGuid(attrs, MF_TRANSCODE_CONTAINERTYPE, MFTranscodeContainerType_MPEG4);
            int hr = MFCreateSinkWriterFromURL(_path, IntPtr.Zero, attrs, out _writer);
            if (hr < 0) throw new IOException($"Cannot create {_path} (error 0x{hr:X8})", hr);

            var (num, den) = format.FpsRatio;
            // ---- H.264 out, NV12 in
            Check(MFCreateMediaType(out type), "MFCreateMediaType");
            VideoType(type, num, den);
            SetGuid(type, MF_MT_SUBTYPE, MFVideoFormat_H264);
            SetUInt32(type, MF_MT_AVG_BITRATE, (uint)format.VideoBitrate);
            SetUInt32(type, MF_MT_MPEG2_PROFILE, profile);
            hr = AddStream(_writer, type, out _video);
            Release(ref type);
            if (hr < 0) throw NoEncoder("H.264 video", hr);
            Check(MFCreateMediaType(out type), "MFCreateMediaType");
            VideoType(type, num, den);
            SetGuid(type, MF_MT_SUBTYPE, MFVideoFormat_NV12);
            SetUInt32(type, MF_MT_DEFAULT_STRIDE, (uint)_w);
            hr = SetInputMediaType(_writer, _video, type);
            Release(ref type);
            if (hr < 0) throw NoEncoder($"H.264 video at {_w}x{_h}", hr);
            if (profile != H264ProfileBase && !NoBFrames()) return false;

            // ---- AAC out, PCM in
            _hasAudio = format.AudioRate > 0;
            if (_hasAudio)
            {
                Check(MFCreateMediaType(out type), "MFCreateMediaType");
                _channels = Math.Clamp(format.AudioChannels, 1, 2);
                AudioType(type, format.AudioRate, _channels);
                SetGuid(type, MF_MT_SUBTYPE, MFAudioFormat_AAC);
                // the AAC encoder takes 12000, 16000, 20000 or 24000 bytes per second
                SetUInt32(type, MF_MT_AUDIO_AVG_BYTES_PER_SECOND, (uint)Math.Clamp(format.AudioBitrate / 8 / 4000 * 4000, 12000, 24000));
                hr = AddStream(_writer, type, out _audio);
                Release(ref type);
                if (hr < 0) throw NoEncoder("AAC audio", hr);
                Check(MFCreateMediaType(out type), "MFCreateMediaType");
                AudioType(type, format.AudioRate, _channels);
                SetGuid(type, MF_MT_SUBTYPE, MFAudioFormat_PCM);
                SetUInt32(type, MF_MT_AUDIO_BLOCK_ALIGNMENT, (uint)(2 * _channels));
                SetUInt32(type, MF_MT_AUDIO_AVG_BYTES_PER_SECOND, (uint)(format.AudioRate * 2 * _channels));
                hr = SetInputMediaType(_writer, _audio, type);
                Release(ref type);
                if (hr < 0) throw NoEncoder($"AAC audio at {format.AudioRate} Hz", hr);
            }
            Check(BeginWriting(_writer), "Cannot start the video file (IMFSinkWriter.BeginWriting)");
            return true;
        }
        finally
        {
            Release(ref type);
            Release(ref attrs);
        }
    }

    /// <summary>Sets the video encoder's B-frame count to 0 (ICodecAPI); false if the encoder does not allow it.</summary>
    bool NoBFrames()
    {
        if (GetServiceForStream(_writer, _video, Guid.Empty, IID_ICodecAPI, out var api) < 0) return false;
        try { return CodecSetUInt32(api, CODECAPI_AVEncMPVDefaultBPictureCount, 0) >= 0; }
        finally { Release(ref api); }
    }

    void VideoType(IntPtr type, uint num, uint den)
    {
        SetGuid(type, MF_MT_MAJOR_TYPE, MFMediaType_Video);
        SetUInt32(type, MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive);
        SetPair(type, MF_MT_FRAME_SIZE, (uint)_w, (uint)_h);
        SetPair(type, MF_MT_FRAME_RATE, num, den);
        SetPair(type, MF_MT_PIXEL_ASPECT_RATIO, 1, 1);
        SetUInt32(type, MF_MT_YUV_MATRIX, MFVideoTransferMatrix_BT709);
        SetUInt32(type, MF_MT_VIDEO_PRIMARIES, MFVideoPrimaries_BT709);
        SetUInt32(type, MF_MT_TRANSFER_FUNCTION, MFVideoTransFunc_709);
        SetUInt32(type, MF_MT_VIDEO_NOMINAL_RANGE, MFNominalRange_16_235);
    }

    static void AudioType(IntPtr type, int rate, int channels)
    {
        SetGuid(type, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
        SetUInt32(type, MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
        SetUInt32(type, MF_MT_AUDIO_SAMPLES_PER_SECOND, (uint)rate);
        SetUInt32(type, MF_MT_AUDIO_NUM_CHANNELS, (uint)channels);
    }

    static NotSupportedException NoEncoder(string what, int hr) => new(
        $"Windows has no encoder for {what} (error 0x{hr:X8}). On Windows N / KN editions install the Media Feature Pack " +
        "(Settings > Apps > Optional features), then record again.");

    public void WriteVideo(uint[] argb, long time, long duration)
    {
        int len = _w * _h * 3 / 2;
        var buffer = NewBuffer((uint)len, out byte* p);
        try { Yuv.ToNv12(argb, _w, _h, new Span<byte>(p, len)); }
        finally { _ = Unlock(buffer); }
        Submit(_video, buffer, (uint)len, time, duration);
    }

    public void WriteAudio(short[] pcm, int count, long time, long duration)
    {
        if (!_hasAudio || count <= 0) return;
        int n = count * _channels; // interleaved samples
        var buffer = NewBuffer((uint)n * 2, out byte* p);
        try { new ReadOnlySpan<short>(pcm, 0, n).CopyTo(new Span<short>(p, n)); }
        finally { _ = Unlock(buffer); }
        Submit(_audio, buffer, (uint)n * 2, time, duration);
    }

    /// <summary>A new media buffer of <paramref name="length"/> bytes, locked for writing (the caller unlocks it).</summary>
    IntPtr NewBuffer(uint length, out byte* data)
    {
        if (_writer == IntPtr.Zero) throw new InvalidOperationException("not open");
        Check(MFCreateMemoryBuffer(length, out var buffer), "MFCreateMemoryBuffer");
        int hr = Lock(buffer, out data, out _, out _);
        if (hr < 0) { Release(ref buffer); Check(hr, "IMFMediaBuffer.Lock"); }
        return buffer;
    }

    /// <summary>Wraps the filled buffer in a sample and hands it to the sink writer; releases the buffer.</summary>
    void Submit(uint stream, IntPtr buffer, uint length, long time, long duration)
    {
        IntPtr sample = IntPtr.Zero;
        try
        {
            Check(SetCurrentLength(buffer, length), "IMFMediaBuffer.SetCurrentLength");
            Check(MFCreateSample(out sample), "MFCreateSample");
            Check(AddBuffer(sample, buffer), "IMFSample.AddBuffer");
            Check(SetSampleTime(sample, time), "IMFSample.SetSampleTime");
            Check(SetSampleDuration(sample, duration), "IMFSample.SetSampleDuration");
            int hr = WriteSample(_writer, stream, sample);
            if (hr < 0) throw new IOException($"Writing the video failed (error 0x{hr:X8}): is the disk full?", hr);
        }
        finally
        {
            Release(ref sample);
            Release(ref buffer);
        }
    }

    /// <summary>Flushes the encoders and writes the file's index (an .mp4 is only playable after this).</summary>
    public void Finish()
    {
        if (_writer == IntPtr.Zero || _finished) return;
        _finished = true;
        int hr = FinalizeWriter(_writer);
        if (hr < 0) throw new IOException($"Completing the video file failed (error 0x{hr:X8})", hr);
    }

    public void Dispose()
    {
        Release(ref _writer);
        if (_entered) { _entered = false; Leave(_uninitCom); }
    }
}
