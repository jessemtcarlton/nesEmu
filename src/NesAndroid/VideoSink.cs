using Android.Content;
using Android.Media;
using Android.Provider;
using NesCore.Video;

namespace NesAndroid;

/// <summary>
/// Writes a recording on Android: the hardware H.264 and AAC encoders (MediaCodec, synchronous, on the recorder's thread) into an
/// MP4 (MediaMuxer) in the app's cache folder; <see cref="Finish"/> moves the finished file to Movies/BeamRacer (MediaStore,
/// API 29+: no permission) or, on Android 7 to 9, the app's own Movies folder. A recording that fails or a crash leaves no file
/// in the gallery (the cache file is deleted, or cleaned up by the system).
/// </summary>
public sealed class VideoSink : IVideoSink
{
    const string Avc = "video/avc", Aac = "audio/mp4a-latm";
    const int Yuv420Flexible = 0x7F420888; // MediaCodecInfo.CodecCapabilities.COLOR_FormatYUV420Flexible
    const long WaitUs = 10_000;
    const int StallMs = 3000;

    readonly Context _ctx;
    readonly string _name, _temp;
    MediaCodec? _video, _audio;
    MediaMuxer? _mux;
    int _videoTrack = -1, _audioTrack = -1, _audioRate, _audioChannels = 1, _frameBytes;
    bool _muxing, _videoEnd, _audioEnd, _finished;
    long _lastVideoUs, _lastAudioUs;
    readonly MediaCodec.BufferInfo _info = new();
    readonly List<(bool Video, byte[] Data, long Us, MediaCodecBufferFlags Flags)> _pending = new();

    /// <summary>Where the finished file went (for the message), once <see cref="Finish"/> has run.</summary>
    public string? Location { get; private set; }

    /// <param name="ctx">For the content resolver and the folders.</param>
    /// <param name="fileName">The file's name in the gallery (".mp4").</param>
    public VideoSink(Context ctx, string fileName)
    {
        _ctx = ctx;
        _name = fileName;
        string dir = Path.Combine(ctx.CacheDir!.AbsolutePath, "video");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, "*.mp4")) // left by a crash
            try { File.Delete(old); } catch (IOException) { }
        _temp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".mp4");
    }

    /// <inheritdoc/>
    public void Open(VideoStreamFormat format)
    {
        try
        {
            _frameBytes = format.Width * format.Height * 3 / 2;
            var vf = MediaFormat.CreateVideoFormat(Avc, format.Width, format.Height);
            vf.SetInteger(MediaFormat.KeyColorFormat, Yuv420Flexible);
            vf.SetInteger(MediaFormat.KeyBitRate, format.VideoBitrate);
            vf.SetFloat(MediaFormat.KeyFrameRate, (float)format.Fps);
            vf.SetInteger(MediaFormat.KeyIFrameInterval, 2);
            vf.SetInteger(MediaFormat.KeyColorStandard, 1 /* COLOR_STANDARD_BT709 */);
            vf.SetInteger(MediaFormat.KeyColorRange, 2 /* COLOR_RANGE_LIMITED */);
            vf.SetInteger(MediaFormat.KeyColorTransfer, 3 /* COLOR_TRANSFER_SDR_VIDEO */);
            _video = MediaCodec.CreateEncoderByType(Avc);
            _video.Configure(vf, null, null, MediaCodecConfigFlags.Encode);
            _video.Start();
            if (format.AudioRate > 0)
            {
                _audioRate = format.AudioRate;
                _audioChannels = Math.Clamp(format.AudioChannels, 1, 2);
                var af = MediaFormat.CreateAudioFormat(Aac, format.AudioRate, _audioChannels);
                af.SetInteger(MediaFormat.KeyBitRate, format.AudioBitrate);
                af.SetInteger(MediaFormat.KeyAacProfile, 2 /* AACObjectLC */);
                af.SetInteger(MediaFormat.KeyMaxInputSize, 16384);
                _audio = MediaCodec.CreateEncoderByType(Aac);
                _audio.Configure(af, null, null, MediaCodecConfigFlags.Encode);
                _audio.Start();
            }
            else _audioEnd = true;
            _mux = new MediaMuxer(_temp, MuxerOutputType.Mpeg4);
        }
        catch (Java.Lang.Exception ex) when (ex is Java.IO.IOException or Java.Lang.IllegalArgumentException or Java.Lang.IllegalStateException or MediaCodec.CodecException)
        {
            throw new NotSupportedException("This device's video encoder refused the recording (" + format.Width + "x" + format.Height + "): " + ex.Message
                + ". Try a smaller size.", ex);
        }
    }

    /// <inheritdoc/>
    public unsafe void WriteVideo(uint[] argb, long time, long duration)
    {
        var codec = _video!;
        int index = InputIndex(codec, true);
        using (var image = codec.GetInputImage(index) ?? throw new IOException("The video encoder gave no picture buffer"))
        {
            var planes = image.GetPlanes()!;
            int w = image.Width, h = image.Height;
            byte* y = Plane(planes[0], out int yLen, out int yStride, out _);
            byte* u = Plane(planes[1], out int uLen, out int uvStride, out int pixel);
            byte* v = Plane(planes[2], out int vLen, out _, out _);
            Yuv.ToYuv420(argb, w, h, new Span<byte>(y, yLen), yStride, new Span<byte>(u, uLen), new Span<byte>(v, vLen), uvStride, pixel);
        }
        _lastVideoUs = time / 10;
        codec.QueueInputBuffer(index, 0, _frameBytes, _lastVideoUs, 0); // an Image input: the size of a YUV 4:2:0 picture (0 would be an empty buffer)
        Drain(codec, true, false);
        if (_audio != null) Drain(_audio, false, false);
    }

    static unsafe byte* Plane(Android.Media.Image.Plane p, out int length, out int rowStride, out int pixelStride)
    {
        var buf = p.Buffer!;
        var addr = (byte*)Android.Runtime.JNIEnv.GetDirectBufferAddress(buf.Handle);
        if (addr == null) throw new IOException("The video encoder's picture buffer is not direct");
        length = buf.Remaining();
        rowStride = p.RowStride;
        pixelStride = p.PixelStride;
        return addr + buf.Position();
    }

    /// <inheritdoc/>
    public unsafe void WriteAudio(short[] pcm, int count, long time, long duration)
    {
        var codec = _audio;
        if (codec == null) return;
        int ch = _audioChannels, done = 0; // frames (one 16-bit sample per channel, interleaved)
        while (done < count)
        {
            int index = InputIndex(codec, false);
            var buf = codec.GetInputBuffer(index) ?? throw new IOException("The audio encoder gave no buffer");
            int n = Math.Min(count - done, buf.Capacity() / (2 * ch));
            var addr = (byte*)Android.Runtime.JNIEnv.GetDirectBufferAddress(buf.Handle);
            new ReadOnlySpan<short>(pcm, done * ch, n * ch).CopyTo(new Span<short>(addr, n * ch));
            _lastAudioUs = time / 10 + done * 1_000_000L / _audioRate;
            codec.QueueInputBuffer(index, 0, n * 2 * ch, _lastAudioUs, 0);
            done += n;
        }
        Drain(codec, false, false);
    }

    /// <summary>A free input buffer, writing out finished output meanwhile; throws if the encoder stops taking input.</summary>
    int InputIndex(MediaCodec codec, bool video)
    {
        long end = Environment.TickCount64 + StallMs;
        while (true)
        {
            int i = codec.DequeueInputBuffer(WaitUs);
            if (i >= 0) return i;
            Drain(codec, video, false);
            var other = video ? _audio : _video;
            if (other != null) Drain(other, !video, false);
            if (Environment.TickCount64 > end) throw new IOException("The " + (video ? "video" : "audio") + " encoder stopped taking input");
        }
    }

    /// <summary>Moves the encoder's finished output into the file (held back until both tracks are known and the muxer runs).</summary>
    void Drain(MediaCodec codec, bool video, bool untilEnd)
    {
        long end = Environment.TickCount64 + StallMs;
        while (true)
        {
            if (video ? _videoEnd : _audioEnd) return;
            int i = codec.DequeueOutputBuffer(_info, untilEnd ? WaitUs : 0);
            if (i == (int)MediaCodecInfoState.TryAgainLater)
            {
                if (!untilEnd) return;
                if (Environment.TickCount64 > end) throw new IOException("The " + (video ? "video" : "audio") + " encoder did not finish");
                continue;
            }
            if (i == (int)MediaCodecInfoState.OutputFormatChanged)
            {
                int t = _mux!.AddTrack(codec.OutputFormat);
                if (video) _videoTrack = t; else _audioTrack = t;
                if (_videoTrack >= 0 && (_audio == null || _audioTrack >= 0)) StartMuxer();
                continue;
            }
            if (i < 0) continue; // output buffers changed (old API): nothing to do
            var flags = _info.Flags;
            if ((flags & MediaCodecBufferFlags.CodecConfig) == 0 && _info.Size > 0)
            {
                var buf = codec.GetOutputBuffer(i)!;
                buf.Position(_info.Offset);
                buf.Limit(_info.Offset + _info.Size);
                if (_muxing) _mux!.WriteSampleData(video ? _videoTrack : _audioTrack, buf, _info);
                else
                {
                    var data = new byte[_info.Size]; // only the first few, before the muxer starts
                    buf.Get(data);
                    _pending.Add((video, data, _info.PresentationTimeUs, flags));
                }
            }
            codec.ReleaseOutputBuffer(i, false);
            if ((flags & MediaCodecBufferFlags.EndOfStream) != 0)
            {
                if (video) _videoEnd = true; else _audioEnd = true;
                return;
            }
        }
    }

    void StartMuxer()
    {
        _mux!.Start();
        _muxing = true;
        using var info = new MediaCodec.BufferInfo();
        foreach (var (video, data, us, flags) in _pending)
        {
            using var bb = Java.Nio.ByteBuffer.Wrap(data)!;
            info.Set(0, data.Length, us, flags);
            _mux.WriteSampleData(video ? _videoTrack : _audioTrack, bb, info);
        }
        _pending.Clear();
    }

    /// <inheritdoc/>
    public void Finish()
    {
        if (_finished) return;
        _finished = true;
        EndInput(_video!, true, _lastVideoUs);
        if (_audio != null) EndInput(_audio, false, _lastAudioUs);
        Drain(_video!, true, true);
        if (_audio != null) Drain(_audio, false, true);
        if (!_muxing) throw new IOException("The encoders produced nothing");
        _mux!.Stop();
        _mux.Release();
        _mux = null;
        Publish();
    }

    void EndInput(MediaCodec codec, bool video, long us)
    {
        int i = InputIndex(codec, video);
        codec.QueueInputBuffer(i, 0, 0, us, MediaCodecBufferFlags.EndOfStream);
    }

    /// <summary>The finished file into the gallery (Movies/BeamRacer) or, before Android 10, the app's Movies folder.</summary>
    void Publish()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            var cr = _ctx.ContentResolver!;
            var values = new ContentValues();
            values.Put(MediaStore.IMediaColumns.DisplayName, _name);
            values.Put(MediaStore.IMediaColumns.MimeType, "video/mp4");
            values.Put(MediaStore.IMediaColumns.RelativePath, Android.OS.Environment.DirectoryMovies + "/BeamRacer");
            values.Put(MediaStore.IMediaColumns.IsPending, 1);
            var uri = cr.Insert(MediaStore.Video.Media.ExternalContentUri!, values) ?? throw new IOException("The gallery refused the video");
            try
            {
                using (var os = cr.OpenOutputStream(uri) ?? throw new IOException("Cannot write to the gallery"))
                using (var fs = File.OpenRead(_temp))
                    fs.CopyTo(os);
                var done = new ContentValues();
                done.Put(MediaStore.IMediaColumns.IsPending, 0);
                cr.Update(uri, done, null, null);
            }
            catch
            {
                cr.Delete(uri, null, null);
                throw;
            }
            Location = Android.OS.Environment.DirectoryMovies + "/BeamRacer/" + _name;
        }
        else
        {
            var dir = _ctx.GetExternalFilesDir(Android.OS.Environment.DirectoryMovies)?.AbsolutePath ?? _ctx.FilesDir!.AbsolutePath;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, _name);
            File.Move(_temp, path, true);
            Location = path;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        try { _video?.Stop(); } catch (Java.Lang.IllegalStateException) { }
        try { _audio?.Stop(); } catch (Java.Lang.IllegalStateException) { }
        _video?.Release(); _video?.Dispose(); _video = null;
        _audio?.Release(); _audio?.Dispose(); _audio = null;
        if (_mux != null)
        {
            try { if (_muxing) _mux.Stop(); } catch (Java.Lang.IllegalStateException) { }
            _mux.Release(); _mux.Dispose(); _mux = null;
        }
        _info.Dispose();
        try { File.Delete(_temp); } catch (IOException) { } // the gallery has its copy (or the recording failed)
    }
}
