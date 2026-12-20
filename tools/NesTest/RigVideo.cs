using System.Diagnostics;
using System.Text;

/// <summary>
/// Part of "gamerig": writes one video file (H.264 + AAC, .mp4) of the frames and sound it is given, through an ffmpeg found on
/// the PATH (or NES_FFMPEG). The picture goes to ffmpeg's stdin as raw BGRA, scaled 3x with nearest-neighbour pixels; the sound
/// is written to a WAV beside it while the video is encoded, and the two are joined when the file is closed. ffmpeg runs on the
/// CPU encoder with one thread (machine-wide thread limit; never the GPU encoders).
/// </summary>
sealed class RigVideo : IDisposable
{
    readonly string _path, _videoTmp, _wavTmp;
    readonly Process _ff;
    readonly Stream _stdin;
    readonly FileStream _wav;
    readonly byte[] _frame = new byte[256 * 240 * 4];
    readonly byte[] _pcm = new byte[8192 * 2];
    readonly int _rate;
    long _audioBytes;
    bool _closed;

    /// <summary>Starts ffmpeg for a new file; <paramref name="fps"/> is the console's frame rate, <paramref name="rate"/> its sample rate.</summary>
    public RigVideo(string path, double fps, int rate)
    {
        _path = path;
        _rate = rate;
        _videoTmp = path + ".video.mp4";
        _wavTmp = path + ".audio.wav";
        _wav = File.Create(_wavTmp);
        _wav.Write(new byte[44]); // header written on close, when the length is known
        var psi = new ProcessStartInfo(Ffmpeg())
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var s in new[]
        {
            "-hide_banner", "-loglevel", "error", "-y", "-f", "rawvideo", "-pix_fmt", "bgra", "-s", "256x240",
            "-r", fps.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture), "-i", "-",
            "-vf", "scale=768:720:flags=neighbor", "-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-pix_fmt", "yuv420p",
            "-threads", "1", _videoTmp,
        }) psi.ArgumentList.Add(s);
        _ff = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg did not start");
        try { _ff.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (InvalidOperationException) { } // it may have exited already: Close reports why
        _ff.ErrorDataReceived += (_, e) => { if (e.Data != null) Console.Error.WriteLine("ffmpeg: " + e.Data); };
        _ff.BeginErrorReadLine();
        _stdin = _ff.StandardInput.BaseStream;
    }

    /// <summary>ffmpeg from NES_FFMPEG or the PATH.</summary>
    public static string Ffmpeg()
    {
        if (Environment.GetEnvironmentVariable("NES_FFMPEG") is { Length: > 0 } env) return env;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                var p = Path.Combine(dir.Trim('"'), "ffmpeg.exe");
                if (File.Exists(p)) return p;
            }
            catch (ArgumentException) { } // a malformed PATH entry: skip it
        }
        throw new FileNotFoundException("ffmpeg was not found on the PATH (or set NES_FFMPEG): it is needed for --video");
    }

    /// <summary>Adds one frame (0xAARRGGBB, 256x240) and the samples the console made during it.</summary>
    public void Add(uint[] argb, ReadOnlySpan<float> samples)
    {
        Buffer.BlockCopy(argb, 0, _frame, 0, _frame.Length); // little-endian ARGB words are BGRA bytes
        _stdin.Write(_frame);
        while (samples.Length > 0)
        {
            int n = Math.Min(samples.Length, _pcm.Length / 2);
            for (int i = 0; i < n; i++)
            {
                short v = (short)Math.Clamp(samples[i] * 32767f, -32768f, 32767f);
                _pcm[i * 2] = (byte)v; _pcm[i * 2 + 1] = (byte)(v >> 8);
            }
            _wav.Write(_pcm, 0, n * 2);
            _audioBytes += n * 2;
            samples = samples[n..];
        }
    }

    /// <summary>Finishes the video, joins the sound to it and removes the temporary files.</summary>
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        _stdin.Close();
        _ff.WaitForExit();
        WriteWavHeader();
        _wav.Dispose();
        if (_ff.ExitCode != 0) throw new InvalidOperationException($"ffmpeg failed ({_ff.ExitCode}) writing {_path}");
        var psi = new ProcessStartInfo(Ffmpeg()) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var s in new[] { "-hide_banner", "-loglevel", "error", "-y", "-i", _videoTmp, "-i", _wavTmp, "-c:v", "copy", "-c:a", "aac", "-b:a", "128k", "-threads", "1", "-shortest", _path })
            psi.ArgumentList.Add(s);
        using (var mux = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg did not start"))
        {
            mux.WaitForExit();
            if (mux.ExitCode != 0) throw new InvalidOperationException($"ffmpeg failed ({mux.ExitCode}) joining sound to {_path}");
        }
        File.Delete(_videoTmp);
        File.Delete(_wavTmp);
    }

    void WriteWavHeader()
    {
        _wav.Position = 0;
        using var w = new BinaryWriter(_wav, Encoding.ASCII, leaveOpen: true);
        w.Write("RIFF"u8); w.Write((int)(36 + _audioBytes)); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(_rate); w.Write(_rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write((int)_audioBytes);
    }

    public void Dispose()
    {
        try { Close(); }
        finally { _ff.Dispose(); _wav.Dispose(); }
    }
}
