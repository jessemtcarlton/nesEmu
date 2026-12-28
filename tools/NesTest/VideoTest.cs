using System.Diagnostics;
using System.Globalization;
using GbCore;
using NesCore;
using NesCore.Display;
using NesCore.Systems;
using NesCore.Video;
using NesEmu.Video;

/// <summary>
///   NesTest videotest [--out dir] [--rom nes] [--gbrom gb] [--frames n]
///   NesTest videotest check &lt;file.mp4&gt; [--seconds s]
/// Video recording (NesCore.Video + the desktop app's Media Foundation writer): the timestamp maths (no drift over an hour),
/// the options, the picture sizes, the colour conversion, the recorder's sound bookkeeping (dropped frames, surplus samples),
/// then real .mp4 files written through Windows Media Foundation and decoded back with its source reader: a synthetic
/// console that flashes the picture and starts a tone on known frames (picture and sound must line up within a frame, every
/// frame at its exact time), colour bars, a NES ROM and a Game Boy ROM recorded raw and "as displayed" (filter + TV frame),
/// and a movie rendered headless. "check" verifies a file made elsewhere (the Android app's recording, pulled with adb).
/// </summary>
static class VideoTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        if (!ok) _fail++;
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
    }

    static string Arg(string[] args, string name, string def)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : def;
    }

    public static int Run(string[] args)
    {
        if (args.Length > 2 && args[1] == "check") return CheckFile(args[2], double.Parse(Arg(args, "--seconds", "0"), CultureInfo.InvariantCulture));
        string outDir = Arg(args, "--out", Path.Combine(Path.GetTempPath(), "nestest-video"));
        Directory.CreateDirectory(outDir);
        Timing();
        Options();
        Sizes();
        Colours();
        Sound();
        if (!OperatingSystem.IsWindows()) Console.WriteLine("videotest: not Windows, Media Foundation part skipped");
        else
        {
            Synthetic(outDir);
            StereoMp4(outDir, 48000);
            StereoMp4(outDir, 32000); // resampled to 48 kHz on the way: both channels interpolated alike
            string? rom = Arg(args, "--rom", "") is { Length: > 0 } r ? r : null, gb = Arg(args, "--gbrom", "") is { Length: > 0 } g ? g : null;
            int frames = int.Parse(Arg(args, "--frames", "300"), CultureInfo.InvariantCulture);
            if (rom != null) RealNes(rom, outDir, frames);
            if (gb != null) RealGb(gb, outDir, frames);
        }
        Console.WriteLine(_fail == 0 ? "videotest: all ok" : $"videotest: {_fail} failure(s)");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ timestamps
    static void Timing()
    {
        Console.WriteLine("timing:");
        foreach (var (name, fps) in new[] { ("NES NTSC", VideoTiming.NesNtscFps), ("NES PAL", VideoTiming.NesPalFps), ("Game Boy", GameBoy.FrameRate) })
        {
            long n = (long)Math.Round(3600 * fps); // an hour of frames
            long sum = 0, minD = long.MaxValue, maxD = 0;
            bool monotonic = true;
            for (long i = 0; i < n; i++)
            {
                long d = VideoTiming.FrameDuration(i, fps);
                sum += d; minD = Math.Min(minD, d); maxD = Math.Max(maxD, d);
                if (d <= 0) monotonic = false;
            }
            long end = VideoTiming.FrameTime(n, fps);
            double exact = n * 1e7 / fps;
            Check(sum == end && monotonic && maxD - minD <= 1 && Math.Abs(end - exact) <= 0.5,
                $"{name} {fps:0.0000000} fps: an hour ({n} frames) of durations adds up to the last start exactly ({sum} = {end} ticks, exact {exact:0.0}), durations {minD}..{maxD}");
            // the sound's place at the end of the hour vs the picture's
            foreach (int rate in new[] { 44100, 48000 })
            {
                long samples = VideoTiming.SamplesBy(n - 1, fps, rate);
                double audioEnd = samples / (double)rate, videoEnd = end / 1e7;
                Check(Math.Abs(audioEnd - videoEnd) <= 1.0 / rate, $"  {rate} Hz: after an hour sound {audioEnd:0.000000} s, picture {videoEnd:0.000000} s (apart {Math.Abs(audioEnd - videoEnd) * 1e6:0.0} us)");
            }
        }
        Check(VideoTiming.SampleTime(48000L * 3600, 48000) == 36_000_000_000L && VideoTiming.SampleTime(1, 48000) == 208, "sample times exact (an hour at 48 kHz = 36e9 ticks; one sample = 208 ticks rounded)");
        var (nn, nd) = VideoTiming.FrameRateRatio(VideoTiming.NesNtscFps);
        Check(nn == 39375000 && nd == 655171, $"NTSC NES frame rate as a fraction: {nn}/{nd} (39375000/655171)");
        var (gn, gd) = VideoTiming.FrameRateRatio(GameBoy.FrameRate);
        Check(Math.Abs(gn / (double)gd - GameBoy.FrameRate) < 1e-12 && gd <= 70224, $"Game Boy frame rate as a fraction: {gn}/{gd} = {gn / (double)gd:0.0000000}");
        var (pn, pd) = VideoTiming.FrameRateRatio(VideoTiming.NesPalFps);
        Check(Math.Abs(pn / (double)pd - VideoTiming.NesPalFps) < 1e-10, $"PAL NES frame rate as a fraction: {pn}/{pd}");
        var nes = new Nes();
        Check(Math.Abs(VideoTiming.ExactFrameRate(nes) - 60.0988138) < 1e-6 && Math.Abs(nes.FrameRate - VideoTiming.NesNtscFps) < 1e-4,
            $"the NES records at its exact rate {VideoTiming.ExactFrameRate(nes):0.0000000} (paced at {nes.FrameRate})");
        Check(VideoTiming.Clock(59.9) == "0:59" && VideoTiming.Clock(3725) == "1:02:05", "REC clock text");
    }

    // ------------------------------------------------------------------ options
    static void Options()
    {
        Console.WriteLine("options:");
        var d = new VideoOptions();
        Check(d.Picture == VideoPicture.Raw && d.Scale == 3 && d.Quality == VideoQuality.High && d.Audio, "defaults: raw pixels, 3x, high quality, sound on");
        var o = new VideoOptions { Picture = VideoPicture.AsDisplayed, Scale = 2, Quality = VideoQuality.Best, Audio = false };
        var back = VideoOptions.Parse(o.Serialize());
        Check(back.Picture == o.Picture && back.Scale == 2 && back.Quality == VideoQuality.Best && !back.Audio, "serialize / parse round trip: " + o.Serialize());
        var bad = VideoOptions.Parse("p=9;s=12;q=-1;a=x;zz=1");
        Check(bad.Picture == VideoPicture.Raw && bad.Scale == VideoOptions.MaxScale && bad.Quality == VideoQuality.High, "out-of-range values are clamped / ignored");
        int lo = new VideoOptions { Quality = VideoQuality.Small }.VideoBitrate(768, 720, 60), hi = new VideoOptions { Quality = VideoQuality.Best }.VideoBitrate(768, 720, 60);
        Check(lo < hi && lo >= 1_000_000 && hi <= 60_000_000, $"bitrates rise with quality: {lo / 1e6:0.0} .. {hi / 1e6:0.0} Mbit/s at 768x720x60");
    }

    // ------------------------------------------------------------------ picture sizes
    static (int W, int H, IntRect P) Size(VideoOptions v, DisplayOptions d, int sw, int sh, int align = 2)
    {
        var c = new VideoComposer();
        c.Setup(v, d, sw, sh, align);
        return (c.Width, c.Height, c.Picture);
    }

    static void Sizes()
    {
        Console.WriteLine("sizes:");
        var raw3 = new VideoOptions { Scale = 3 };
        var sq = new DisplayOptions();
        var s = Size(raw3, sq, 256, 240);
        Check(s.W == 768 && s.H == 720 && s.P == new IntRect(0, 0, 768, 720), $"NES raw 3x square pixels: {s.W}x{s.H}");
        s = Size(new VideoOptions { Scale = 1 }, new DisplayOptions { Aspect = AspectMode.Ntsc87 }, 256, 240);
        Check(s.W == 294 && s.H == 240 && s.P.W == 293, $"NES 1x 8:7 pixels: picture {s.P.W}x{s.P.H} in {s.W}x{s.H} (even)");
        s = Size(raw3, new DisplayOptions { CropTop = 8, CropBottom = 8 }, 256, 240);
        Check(s.W == 768 && s.H == 672, $"NES 3x with 8 lines cropped top and bottom: {s.W}x{s.H}");
        s = Size(raw3, new DisplayOptions { Rotation = PictureRotation.Cw90 }, 256, 240);
        Check(s.W == 720 && s.H == 768, $"NES 3x turned 90 degrees: {s.W}x{s.H}");
        s = Size(raw3, new DisplayOptions { Aspect = AspectMode.Ntsc87, CropTop = 8 }, 160, 144);
        Check(s.W == 480 && s.H == 432, $"Game Boy 3x (NES crop and aspect do not apply): {s.W}x{s.H}");
        s = Size(new VideoOptions { Scale = 4 }, sq, 160, 144, 16);
        Check(s.W == 640 && s.H == 576 && s.W % 16 == 0, $"Game Boy 4x, aligned to 16: {s.W}x{s.H}");
        s = Size(new VideoOptions { Scale = 1 }, new DisplayOptions { Aspect = AspectMode.Ntsc87 }, 256, 240, 16);
        Check(s.W == 304 && s.H == 240 && s.P.X == 5, $"NES 1x 8:7 aligned to 16: picture centred at x {s.P.X} in {s.W}x{s.H}");
        var tv = new DisplayOptions { TvFrame = TvFrameStyle.BlackTv, Filter = FilterMode.Crt };
        s = Size(new VideoOptions { Picture = VideoPicture.AsDisplayed, Scale = 3 }, tv, 256, 240);
        Check(s.W > 768 && s.H > 720 && s.P.W >= 700 && s.P.X > 0 && s.W % 2 == 0 && s.H % 2 == 0, $"as displayed with a TV frame: {s.W}x{s.H}, picture {s.P.W}x{s.P.H} at {s.P.X},{s.P.Y}");
        s = Size(new VideoOptions { Picture = VideoPicture.Raw, Scale = 3 }, tv, 256, 240);
        Check(s.W == 768 && s.H == 720, "raw pixels leave the TV frame and filter out");

        // the picture: nearest scaling repeats each console pixel exactly
        var c = new VideoComposer();
        c.Setup(raw3, sq, 256, 240, 2);
        var f = new uint[256 * 240];
        for (int i = 0; i < f.Length; i++) f[i] = (uint)(i * 2654435761u) & 0xFFFFFF;
        c.Compose(f, null, 0);
        bool same = true;
        for (int y = 0; y < 720 && same; y++)
            for (int x = 0; x < 768; x++) if (c.Output[y * 768 + x] != (0xFF000000u | f[y / 3 * 256 + x / 3])) { same = false; break; }
        Check(same, "raw 3x: every console pixel is a 3x3 block of the same colour");
        // as displayed: each filter draws something of the right size, the TV frame surrounds it
        foreach (var flt in Enum.GetValues<FilterMode>())
        {
            var o = new DisplayOptions { Filter = flt, TvFrame = TvFrameStyle.WoodConsole };
            var cc = new VideoComposer();
            cc.Setup(new VideoOptions { Picture = VideoPicture.AsDisplayed, Scale = 3 }, o, 256, 240, 2);
            var idx = new ushort[256 * 240];
            for (int i = 0; i < idx.Length; i++) idx[i] = (ushort)(i % 64);
            var sw = Stopwatch.StartNew();
            cc.Compose(f, idx, 0);
            double ms = sw.Elapsed.TotalMilliseconds;
            uint mid = cc.Output[(cc.Picture.Y + cc.Picture.H / 2) * cc.Width + cc.Picture.X + cc.Picture.W / 2];
            uint corner = cc.Output[0];
            Check((mid & 0xFFFFFF) != 0 && corner != mid, $"as displayed, {flt,-13}: {cc.Width}x{cc.Height}, picture drawn, frame around it ({ms:0.0} ms)");
        }
    }

    // ------------------------------------------------------------------ colours
    static void Colours()
    {
        Console.WriteLine("colours:");
        var px = new uint[] { 0xFFFFFF, 0xFFFFFF, 0xFFFFFF, 0xFFFFFF };
        var buf = new byte[6];
        Yuv.ToNv12(px, 2, 2, buf);
        Check(buf[0] == 235 && buf[4] == 128 && buf[5] == 128, $"white = Y 235, U/V 128 (got {buf[0]}, {buf[4]}, {buf[5]})");
        Yuv.ToNv12(new uint[4], 2, 2, buf);
        Check(buf[0] == 16 && buf[4] == 128 && buf[5] == 128, $"black = Y 16, U/V 128 (got {buf[0]}, {buf[4]}, {buf[5]})");
        int worst = 0;
        foreach (uint c in new uint[] { 0xFF0000, 0x00FF00, 0x0000FF, 0x808080, 0xFFFF00, 0x00FFFF, 0xFF00FF, 0x3CBCFC, 0x9C4A00 })
        {
            Yuv.ToNv12(new[] { c, c, c, c }, 2, 2, buf);
            uint back = Yuv.ToRgb(buf[0], buf[4], buf[5]);
            for (int sh = 0; sh <= 16; sh += 8) worst = Math.Max(worst, Math.Abs((int)((c >> sh) & 0xFF) - (int)((back >> sh) & 0xFF)));
        }
        Check(worst <= 3, $"RGB -> Y'CbCr (BT.709 limited) -> RGB within {worst} of 255 on primaries, greys and NES colours");
    }

    // ------------------------------------------------------------------ the recorder's sound bookkeeping (no encoder)
    sealed class FakeSink : IVideoSink
    {
        public VideoStreamFormat Format;
        public readonly List<long> VideoTimes = new();
        public long AudioSamples, LastAudioEnd;
        public bool AudioContiguous = true, Finished, Disposed;
        public int Delay;
        public void Open(VideoStreamFormat format) => Format = format;
        public void WriteVideo(uint[] argb, long time, long duration) { VideoTimes.Add(time); if (Delay > 0) Thread.Sleep(Delay); }
        public void WriteAudio(short[] pcm, int count, long time, long duration)
        {
            if (time != LastAudioEnd) AudioContiguous = false;
            AudioSamples += count;
            LastAudioEnd = time + duration;
        }
        public void Finish() => Finished = true;
        public void Dispose() => Disposed = true;
    }

    static void Sound()
    {
        Console.WriteLine("recorder:");
        double fps = VideoTiming.NesNtscFps;
        foreach (int rate in new[] { 48000, 44100, 96000, 32000 })
        {
            var sink = new FakeSink();
            using var rec = new VideoRecorder(sink, new VideoOptions { Scale = 1 }, new DisplayOptions(), fps, rate, 256, 240);
            rec.Start();
            var frame = new uint[256 * 240];
            var samples = new float[8192];
            long made = 0;
            int frames = 3600;
            for (int f = 0; f < frames; f++)
            {
                // a console at its exact rate: the samples due by the end of the frame
                long due = VideoTiming.SamplesBy(f, fps, rate);
                int n = (int)(due - made);
                made = due;
                if (f == 1000) n = 0;          // a frame whose samples were lost (a dropped frame)
                if (f == 2000) n += 3000;      // a burst of stale samples
                rec.AddFrame(frame, 256, 240, null, 0, samples.AsSpan(0, n), -1);
            }
            rec.Stop();
            int outRate = rate is 44100 or 48000 ? rate : 48000;
            long want = VideoTiming.SamplesBy(frames - 1, fps, outRate);
            bool times = sink.VideoTimes.Count == frames && sink.VideoTimes.Select((t, i) => t == VideoTiming.FrameTime(i, fps)).All(b => b);
            Check(times && sink.Finished && sink.Disposed && sink.AudioContiguous && Math.Abs(sink.AudioSamples - want) <= 2 && sink.Format.AudioRate == outRate,
                $"{rate} Hz in, {outRate} Hz out: {frames} frames at their exact times, sound contiguous, {sink.AudioSamples} samples (due {want}) after a lost frame and a burst");
        }
        // the encoder falling behind: frames are dropped (bounded memory), the count and the times stay right
        {
            var sink = new FakeSink { Delay = 20 };
            using var rec = new VideoRecorder(sink, new VideoOptions { Scale = 1 }, new DisplayOptions(), fps, 48000, 256, 240, slots: 3);
            rec.Start();
            var frame = new uint[256 * 240];
            var samples = new float[800];
            for (int f = 0; f < 60; f++) { rec.AddFrame(frame, 256, 240, null, 0, samples, 0); Thread.Sleep(5); } // 4 times faster than the encoder
            rec.Stop();
            long lastTime = sink.VideoTimes.Count > 0 ? sink.VideoTimes[^1] : -1;
            int last = Enumerable.Range(0, 60).FirstOrDefault(i => VideoTiming.FrameTime(i, fps) == lastTime, -1);
            Check(rec.DroppedFrames > 0 && rec.Frames == 60 && sink.VideoTimes.Count == 60 - rec.DroppedFrames && sink.VideoTimes.Zip(sink.VideoTimes.Skip(1)).All(z => z.Second > z.First)
                && last >= 0 && Math.Abs(sink.AudioSamples - VideoTiming.SamplesBy(last, fps, 48000)) < 800,
                $"a slow encoder: {rec.DroppedFrames} of 60 frames dropped without waiting, the rest at their own frame times, the sound as long as the last frame kept (frame {last}: {sink.AudioSamples} samples)");
        }
        // a sink that cannot open: Start throws and nothing is left running
        {
            var rec = new VideoRecorder(new FailingSink(), new VideoOptions(), new DisplayOptions(), fps, 48000, 256, 240);
            bool threw = false;
            try { rec.Start(); } catch (NotSupportedException) { threw = true; }
            Check(threw && rec.Failed && !rec.AddFrame(new uint[256 * 240], 256, 240, null, 0, default, 0), "an encoder that is missing: Start throws, frames are refused");
            rec.Dispose();
        }
    }

    sealed class FailingSink : IVideoSink
    {
        public void Open(VideoStreamFormat format) => throw new NotSupportedException("no encoder");
        public void WriteVideo(uint[] argb, long time, long duration) { }
        public void WriteAudio(short[] pcm, int count, long time, long duration) { }
        public void Finish() { }
        public void Dispose() { }
    }

    // ------------------------------------------------------------------ Media Foundation: a synthetic console
    static readonly int[] Flashes = [45, 160, 301, 437, 555];
    const int SyntheticFrames = 600, ToneFrames = 6;

    /// <summary>A recording of a console that shows black with a white flash and starts a 1 kHz tone on the same frames, plus
    /// colour bars on frames 10-20. Decoded back: every frame at its time, the flashes on their frames, each tone's onset within
    /// a frame of its flash.</summary>
    static void Synthetic(string outDir)
    {
        Console.WriteLine("media foundation, synthetic flash + tone:");
        string path = Path.Combine(outDir, "videotest-sync.mp4");
        double fps = VideoTiming.NesNtscFps;
        const int rate = 48000;
        var rec = new VideoRecorder(new MfVideoWriter(path), new VideoOptions { Scale = 3, Quality = VideoQuality.High }, new DisplayOptions(), fps, rate, 256, 240);
        var sw = Stopwatch.StartNew();
        try { rec.Start(); }
        catch (NotSupportedException ex) { Check(false, "H.264 / AAC encoder: " + ex.Message); return; }
        var frame = new uint[256 * 240];
        var samples = new float[4096];
        uint[] bars = [0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0x00FFFF, 0xFF00FF, 0x808080];
        long made = 0;
        int toneFrom = -1;
        for (int f = 0; f < SyntheticFrames; f++)
        {
            bool flash = Flashes.Contains(f);
            if (flash) toneFrom = f;
            for (int y = 0; y < 240; y++)
                for (int x = 0; x < 256; x++)
                    frame[y * 256 + x] = f is >= 10 and <= 20 ? bars[x / 32] : flash ? 0xFFFFFFu : 0u;
            long due = VideoTiming.SamplesBy(f, fps, rate);
            int n = (int)(due - made);
            for (int i = 0; i < n; i++)
            {
                long s = made + i;
                bool on = toneFrom >= 0 && f < toneFrom + ToneFrames;
                samples[i] = on ? 0.5f * MathF.Sin(2 * MathF.PI * 1000 * s / rate) : 0;
            }
            made = due;
            rec.AddFrame(frame, 256, 240, null, 0, samples.AsSpan(0, n), -1);
        }
        string? err = rec.Stop();
        double encodeMs = sw.Elapsed.TotalMilliseconds;
        Check(err == null && rec.DroppedFrames == 0, $"recorded {SyntheticFrames} frames 768x720 in {encodeMs:0} ms ({encodeMs / SyntheticFrames:0.00} ms a frame, {SyntheticFrames / (encodeMs / 1000):0} fps){(err != null ? ": " + err : "")}");
        Console.WriteLine("  file: " + path + $" ({new FileInfo(path).Length / 1024} KB)");
        Verify(path, SyntheticFrames, fps, 768, 720, true, out var times, out var bright, out var colours);
        // the flashes: on exactly their frames
        bright.RemoveAll(i => i is >= 10 and <= 20); // the colour bars
        Check(bright.SequenceEqual(Flashes), $"flashes decoded on frames {string.Join(", ", bright)} (want {string.Join(", ", Flashes)})");
        Check(colours, "colour bars decoded within tolerance (BT.709 limited range round trip)");
        // the tones: onset vs the flash frame's start
        var (pcm, arate, first) = MfMediaReader.DecodeAudio(path);
        var onsets = new List<double>();
        int quiet = 0;
        for (int i = 0; i < pcm.Length; i++)
        {
            if (Math.Abs((int)pcm[i]) > 3000) { if (quiet > arate / 30) onsets.Add(first / 1e7 + i / (double)arate); quiet = 0; }
            else quiet++;
        }
        Check(onsets.Count == Flashes.Length, $"{onsets.Count} tone onsets found in {pcm.Length} decoded samples at {arate} Hz (first sample at {first / 1e4:0.00} ms)");
        double frameMs = 1000 / fps, worst = 0;
        for (int k = 0; k < Math.Min(onsets.Count, Flashes.Length); k++)
        {
            double flashAt = (times.Count > Flashes[k] ? times[Flashes[k]] : VideoTiming.FrameTime(Flashes[k], fps)) / 1e4; // ms
            double d = onsets[k] * 1000 - flashAt;
            worst = Math.Max(worst, Math.Abs(d));
            Console.WriteLine($"         flash frame {Flashes[k],3} at {flashAt,9:0.00} ms, tone at {onsets[k] * 1000,9:0.00} ms: sound {(d >= 0 ? "+" : "")}{d:0.00} ms");
        }
        Check(onsets.Count == Flashes.Length && worst < frameMs, $"picture and sound in sync: worst {worst:0.00} ms apart (limit one frame, {frameMs:0.00} ms)");
    }

    /// <summary>A stereo recording: the Game Boy playing hard left (NR51 = 0x10, <see cref="StereoTest.HardLeftRom"/>) at
    /// <paramref name="rate"/> Hz. The file's sound track has two channels, and decoded back the left holds the tone and the right
    /// is silent (AAC leaves a trace of noise at most).</summary>
    static void StereoMp4(string outDir, int rate)
    {
        string path = Path.Combine(outDir, $"videotest-stereo-{rate}.mp4");
        IConsoleCore gb = StereoTest.HardLeftGb(rate);
        var rec = new VideoRecorder(new MfVideoWriter(path), new VideoOptions { Scale = 1 }, new DisplayOptions(), GameBoy.FrameRate, rate,
            gb.FrameWidth, gb.FrameHeight) { System = gb.System, AudioChannels = gb.AudioChannels };
        try { rec.Start(); }
        catch (NotSupportedException ex) { Check(false, "stereo: AAC encoder: " + ex.Message); return; }
        var buf = new float[16384];
        for (int f = 0; f < 180; f++)
        {
            gb.RunFrame();
            int n = gb.ReadSamples(buf);
            rec.AddFrame(gb.FrameBuffer, gb.FrameWidth, gb.FrameHeight, null, 0, buf.AsSpan(0, n), -1);
        }
        string? err = rec.Stop();
        var info = MfMediaReader.Probe(path);
        var (left, arate, _) = MfMediaReader.DecodeAudio(path, 0);
        var (right, _, _) = MfMediaReader.DecodeAudio(path, 1);
        double el = 0, er = 0;
        foreach (short s in left) el += (double)s * s;
        foreach (short s in right) er += (double)s * s;
        el /= Math.Max(1, left.Length); er /= Math.Max(1, right.Length);
        Check(err == null && info.AudioChannels == 2 && arate == 48000 && left.Length > 120000 && el > 1e6 && er < el * 1e-3,
            $"stereo: {rate} Hz Game Boy recording has {info.AudioChannels} channels at {arate} Hz; decoded left mean square {el:E2}, right {er:E2} {err}");
    }

    /// <summary>Probes and decodes a recording: frame count, size, rate, duration, each frame's time; the bright frames and the
    /// colour bars (frames 10-20) for the synthetic file.</summary>
    static void Verify(string path, int frames, double fps, int w, int h, bool audio, out List<long> times, out List<int> bright, out bool colours)
    {
        var info = MfMediaReader.Probe(path);
        double want = frames / fps;
        Check(info.HasVideo && info.Width == w && info.Height == h, $"video stream {info.Width}x{info.Height} (want {w}x{h})");
        Check(Math.Abs(info.Fps - fps) < 0.01, $"frame rate {info.FpsNum}/{info.FpsDen} = {info.Fps:0.0000} (want {fps:0.0000})");
        Check(info.HasAudio == audio && (!audio || (info.AudioRate is 44100 or 48000 && info.AudioChannels == 1)), $"audio stream: {(info.HasAudio ? $"{info.AudioRate} Hz, {info.AudioChannels} channel(s)" : "none")}");
        Check(Math.Abs(info.Duration / 1e7 - want) < 2 / fps + 0.03 + (audio ? 1024.0 / info.AudioRate : 0), // AAC ends on a whole 1024-sample packet
            $"duration {info.Duration / 1e7:0.000} s (want {want:0.000} s)");
        var t = new List<long>();
        var b = new List<int>();
        bool col = true;
        uint[] bars = [0xFFFFFF, 0xFF0000, 0x00FF00, 0x0000FF, 0xFFFF00, 0x00FFFF, 0xFF00FF, 0x808080];
        int n = MfMediaReader.DecodeVideo(path, (in MfFrame f) =>
        {
            int i = t.Count;
            t.Add(f.Time);
            if (f.MeanY() > 128) b.Add(i);
            if (i == 15 && f.Width == 768)
                for (int k = 0; k < bars.Length; k++)
                {
                    uint got = f.Rgb(k * 96 + 48, 360);
                    for (int sh = 0; sh <= 16; sh += 8)
                        if (Math.Abs((int)((bars[k] >> sh) & 0xFF) - (int)((got >> sh) & 0xFF)) > 12) col = false;
                }
        });
        long worstT = 0;
        for (int i = 0; i < t.Count; i++) worstT = Math.Max(worstT, Math.Abs(t[i] - VideoTiming.FrameTime(i, fps)));
        Check(n == frames, $"{n} frames decoded (want {frames})");
        Check(worstT <= 10_000, $"every frame at its exact time n / fps: worst {worstT / 1e4:0.000} ms off");
        times = t; bright = b; colours = col;
    }

    // ------------------------------------------------------------------ Media Foundation: real games
    static void RealNes(string rom, string outDir, int frames)
    {
        Console.WriteLine($"media foundation, NES {Path.GetFileName(rom)}:");
        foreach (var (name, vo, disp) in new[]
        {
            ("raw", new VideoOptions { Scale = 2 }, new DisplayOptions { Aspect = AspectMode.Ntsc87 }),
            ("displayed-ntsc-tv", new VideoOptions { Picture = VideoPicture.AsDisplayed, Scale = 3 }, new DisplayOptions { Signal = SignalMode.Composite, TvFrame = TvFrameStyle.BlackTv, Aspect = AspectMode.Ntsc87 }),
            ("displayed-composite-scanlines", new VideoOptions { Picture = VideoPicture.AsDisplayed, Scale = 3, Audio = false }, new DisplayOptions { Signal = SignalMode.Composite, Filter = FilterMode.Scanlines, Aspect = AspectMode.Ntsc87 }),
            ("displayed-crt-tate", new VideoOptions { Picture = VideoPicture.AsDisplayed, Scale = 3, Audio = false }, new DisplayOptions { Filter = FilterMode.Crt, Rotation = PictureRotation.Cw90, TvFrame = TvFrameStyle.Arcade }),
        })
        {
            var nes = new Nes();
            nes.Apu.SampleRate = 48000;
            nes.LoadCartridge(Cartridge.Load(nes, rom));
            string path = Path.Combine(outDir, $"videotest-nes-{name}.mp4");
            double fps = VideoTiming.ExactFrameRate(nes);
            var rec = new VideoRecorder(new MfVideoWriter(path), vo, disp, fps, nes.Apu.SampleRate, 256, 240);
            rec.ParallelPicture = Limits.MaxThreads > 1; // NES_TEST_THREADS=1: one thread, as asked
            rec.Start();
            nes.Ppu.CaptureIndices = rec.WantsIndices;
            var buf = new float[8192];
            var sw = Stopwatch.StartNew();
            double emuMs = 0;
            for (int f = 0; f < frames; f++)
            {
                long t0 = Stopwatch.GetTimestamp();
                nes.RunFrame();
                int n = nes.Apu.ReadSamples(buf);
                emuMs += Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                rec.AddFrame(nes.Ppu.FrameBuffer, 256, 240, nes.Ppu.IndexBuffer, nes.Ppu.ColorPhase, buf.AsSpan(0, n), -1);
            }
            var fmt = rec.Format;
            string? err = rec.Stop();
            double ms = sw.Elapsed.TotalMilliseconds;
            Check(err == null, $"{name}: {frames} frames {fmt.Width}x{fmt.Height} at {fmt.VideoBitrate / 1e6:0.0} Mbit/s in {ms:0} ms ({(ms - emuMs) / frames:0.00} ms a frame beyond emulation; encoder thread: picture {rec.ComposeMs:0.00} ms + encoding {rec.EncodeMs:0.00} ms a frame)");
            Console.WriteLine("  file: " + path);
            Verify(path, frames, fps, fmt.Width, fmt.Height, vo.Audio, out _, out _, out _);
        }
        MovieRender(rom, outDir);
    }

    /// <summary>A movie (recorded here: 400 frames of pressing Start and A now and then) rendered headless to video: the same
    /// pictures as running the movie live, every frame in the file.</summary>
    static void MovieRender(string rom, string outDir)
    {
        Console.WriteLine("movie render:");
        var live = new Nes();
        live.LoadCartridge(Cartridge.Load(live, rom));
        var session = new MovieSession();
        session.StartRecording(live, fromPowerOn: true);
        var shots = new List<uint>();
        for (int f = 0; f < 400; f++)
        {
            var p = new PortInput { Pad1 = (byte)(f % 90 < 3 ? Controller.Start : f % 37 < 2 ? Controller.A : 0) };
            live.ApplyInput(session.Process(p));
            live.RunFrame();
            session.AfterFrame(live);
            if (f % 100 == 99) shots.Add(Hash(live.Ppu.FrameBuffer));
        }
        var movie = session.Movie!;
        session.Stop(live);
        var nes = new Nes();
        nes.Apu.SampleRate = 48000;
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        string path = Path.Combine(outDir, "videotest-movie.mp4");
        double fps = VideoTiming.ExactFrameRate(nes);
        var sink = new HashingSink(new MfVideoWriter(path));
        var rec = new VideoRecorder(sink, new VideoOptions { Scale = 1 }, new DisplayOptions(), fps, 48000, 256, 240);
        rec.Start();
        int progressCalls = 0;
        var sw = Stopwatch.StartNew();
        int done = MovieVideoRender.Run(nes, movie, rec, (_, _) => progressCalls++, CancellationToken.None);
        string? err = rec.Stop();
        Check(err == null && done == 400 && progressCalls > 2, $"rendered {done} frames in {sw.ElapsedMilliseconds} ms ({done / sw.Elapsed.TotalSeconds:0} fps, not real time)");
        var renderShots = new[] { 99, 199, 299, 399 }.Select(i => sink.Hashes[i]).ToList();
        Check(renderShots.SequenceEqual(shots), "the rendered pictures are the live playback's (frames 100, 200, 300, 400)");
        Verify(path, 400, fps, 256, 240, true, out _, out _, out _);
        // cancelling stops at once
        using var cts = new CancellationTokenSource();
        var rec2 = new VideoRecorder(new FakeSink(), new VideoOptions { Scale = 1 }, new DisplayOptions(), fps, 48000, 256, 240);
        rec2.Start();
        bool cancelled = false;
        try { MovieVideoRender.Run(nes, movie, rec2, (f, _) => { if (f >= 128) cts.Cancel(); }, cts.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        rec2.Stop();
        Check(cancelled && rec2.Frames is > 100 and < 200, $"cancel stops the render ({rec2.Frames} frames)");
    }

    static uint Hash(uint[] px)
    {
        uint h = 2166136261;
        foreach (uint p in px) h = (h ^ (p & 0xFFFFFF)) * 16777619;
        return h;
    }

    /// <summary>Passes through to a real sink, keeping a hash of each picture's top-left 256x240 (scale 1, raw).</summary>
    sealed class HashingSink(IVideoSink inner) : IVideoSink
    {
        public readonly List<uint> Hashes = new();
        public void Open(VideoStreamFormat format) => inner.Open(format);
        public void WriteVideo(uint[] argb, long time, long duration)
        {
            uint h = 2166136261;
            for (int i = 0; i < 256 * 240; i++) h = (h ^ (argb[i] & 0xFFFFFF)) * 16777619;
            Hashes.Add(h);
            inner.WriteVideo(argb, time, duration);
        }
        public void WriteAudio(short[] pcm, int count, long time, long duration) => inner.WriteAudio(pcm, count, time, duration);
        public void Finish() => inner.Finish();
        public void Dispose() => inner.Dispose();
    }

    static void RealGb(string rom, string outDir, int frames)
    {
        Console.WriteLine($"media foundation, Game Boy {Path.GetFileName(rom)}:");
        var gb = new GameBoy { SampleRate = 44100 };
        gb.Load(File.ReadAllBytes(rom), null);
        NesCore.Systems.IConsoleCore core = gb;
        string path = Path.Combine(outDir, "videotest-gb.mp4");
        double fps = VideoTiming.ExactFrameRate(core);
        var rec = new VideoRecorder(new MfVideoWriter(path), new VideoOptions { Picture = VideoPicture.AsDisplayed, Scale = 4 },
            new DisplayOptions { Filter = FilterMode.Scanlines, TvFrame = TvFrameStyle.SilverPortable }, fps, core.SampleRate, core.FrameWidth, core.FrameHeight);
        rec.ParallelPicture = Limits.MaxThreads > 1;
        rec.Start();
        var buf = new float[8192];
        for (int f = 0; f < frames; f++)
        {
            core.RunFrame();
            int n = core.ReadSamples(buf);
            rec.AddFrame(core.FrameBuffer, core.FrameWidth, core.FrameHeight, null, 0, buf.AsSpan(0, n), -1);
        }
        var fmt = rec.Format;
        Check(rec.Stop() == null, $"{frames} frames {fmt.Width}x{fmt.Height} at {fps:0.0000} fps, sound 44100 Hz");
        Console.WriteLine("  file: " + path);
        Verify(path, frames, fps, fmt.Width, fmt.Height, true, out _, out _, out _);
    }

    // ------------------------------------------------------------------ a file made elsewhere
    static int CheckFile(string path, double minSeconds)
    {
        Console.WriteLine("videotest check " + path + ":");
        if (!OperatingSystem.IsWindows()) { Console.WriteLine("  needs Windows (Media Foundation)"); return 1; }
        var info = MfMediaReader.Probe(path);
        Check(info.HasVideo && info.Width > 0, $"video {info.Width}x{info.Height}, {info.FpsNum}/{info.FpsDen} = {info.Fps:0.0000} fps");
        Check(info.HasAudio, $"audio {info.AudioRate} Hz, {info.AudioChannels} channel(s)");
        Check(info.Duration / 1e7 >= minSeconds, $"duration {info.Duration / 1e7:0.000} s (at least {minSeconds:0.0})");
        var times = new List<long>();
        double meanSum = 0;
        int n = MfMediaReader.DecodeVideo(path, (in MfFrame f) => { times.Add(f.Time); meanSum += f.MeanY(); });
        var (pcm, rate, first) = MfMediaReader.DecodeAudio(path);
        double audioSec = pcm.Length / (double)Math.Max(1, rate);
        long gaps = 0;
        for (int i = 1; i < times.Count; i++) if (times[i] - times[i - 1] > 2 * 1e7 / Math.Max(1, info.Fps)) gaps++;
        Check(n > 0 && gaps == 0, $"{n} frames decoded ({n / Math.Max(1e-9, info.Duration / 1e7):0.00} per second), {gaps} gaps over two frames, mean luma {meanSum / Math.Max(1, n):0.0}");
        Check(pcm.Length > 0 && Math.Abs(audioSec - info.Duration / 1e7) < 0.5, $"{pcm.Length} samples of sound decoded ({audioSec:0.000} s, from {first / 1e4:0.0} ms)");
        Console.WriteLine(_fail == 0 ? "videotest check: ok" : $"videotest check: {_fail} failure(s)");
        return _fail == 0 ? 0 : 1;
    }
}
