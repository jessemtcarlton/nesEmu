using NesCore;
using NesCore.Display;
using NesCore.Video;
using NesEmu.Video;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// --selftest video pass: records the running game at normal speed through the File menu's path (raw pixels 2x, then "as
    /// displayed" with the CRT filter and a TV frame), renders a movie recorded here to video through the progress window, and
    /// reads every file back with Media Foundation: size, frame rate, length, every frame decoded, sound present, nothing dropped.
    /// </summary>
    static int VideoSelfTest(MainForm form, EmulatorHost host, string outDir)
    {
        int fail = 0;
        void Check(bool ok, string what) { Console.WriteLine("selftest: video: " + (ok ? "" : "FAIL ") + what); if (!ok) fail++; }
        lock (host.EmuLock) if (host.Nes.Debugger is { Broken: true } d) d.Continue();
        int speed = host.SpeedPercent;
        host.SpeedPercent = 100; // a recording is made at normal speed (exact pacing, the encoder must keep up)
        host.Paused = false;
        var settings = form.AppSettings;
        var keep = settings.Video.Clone();
        var keepDisplay = form.GameView.Options;

        foreach (var (name, opts, display, seconds) in new[]
        {
            ("raw", new VideoOptions { Picture = VideoPicture.Raw, Scale = 2 }, keepDisplay, 3.0),
            ("displayed", new VideoOptions { Picture = VideoPicture.AsDisplayed, Scale = 3 }, new DisplayOptions { Filter = FilterMode.Crt, TvFrame = TvFrameStyle.BlackTv }, 1.5),
        })
        {
            settings.Video = opts;
            form.SetDisplayFromString(display.Serialize());
            string path = Path.Combine(Path.GetFullPath(outDir), $"selftest-video-{name}.mp4");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (!form.StartVideo(path)) { Check(false, "recording did not start"); break; }
            var rec = host.Video;
            Check(rec != null, $"{name}: recording to {path}");
            if (rec == null) break;
            long want = (long)(seconds * rec.Fps);
            while (rec.Frames < want && sw.Elapsed.TotalSeconds < seconds + 10) Pump(20);
            var fmt = rec.Format;
            form.StopVideo();
            long frames = rec.Frames, dropped = rec.DroppedFrames;
            Check(!host.RecordingVideo && rec.Error == null && frames >= want, $"{name}: {frames} frames {fmt.Width}x{fmt.Height} at {rec.Fps:0.0000} fps in {sw.Elapsed.TotalSeconds:0.0} s, {dropped} dropped");
            Check(dropped == 0, $"{name}: the encoder kept up at normal speed");
            fail += VerifyVideo(path, frames - dropped, frames, rec.Fps, fmt.Width, fmt.Height, opts.Audio, name);
        }
        form.SetDisplayFromString(keepDisplay.Serialize());
        settings.Video = new VideoOptions { Scale = 1 };

        // a movie recorded here, rendered to video headless (not in real time) through the progress window
        string moviePath = Path.Combine(Path.GetFullPath(outDir), "selftest-video.nesmov");
        host.SpeedPercent = 0;
        host.StartMovieRecording(moviePath, fromPowerOn: true);
        long m0 = Interlocked.Read(ref host.FramesRun);
        var msw = System.Diagnostics.Stopwatch.StartNew();
        while (Interlocked.Read(ref host.FramesRun) < m0 + 240 && msw.Elapsed.TotalSeconds < 20) Pump(20);
        host.StopMovie();
        if (!File.Exists(moviePath)) Check(false, "movie for the render was not saved");
        else
        {
            var movie = Movie.Load(moviePath);
            string mp4 = Path.Combine(Path.GetFullPath(outDir), "selftest-video-movie.mp4");
            var rsw = System.Diagnostics.Stopwatch.StartNew();
            string? err = form.RenderMovie(movie, mp4, "selftest-video.nesmov");
            double secs = rsw.Elapsed.TotalSeconds;
            Check(err == null && File.Exists(mp4), $"movie of {movie.Length} frames rendered in {secs:0.00} s ({movie.Length / Math.Max(0.001, secs):0} fps){(err != null ? ": " + err : "")}");
            if (err == null) fail += VerifyVideo(mp4, movie.Length, movie.Length, VideoTiming.ExactFrameRate(host.Core), 256, 240, true, "movie");
        }
        settings.Video = keep;
        host.SpeedPercent = speed;
        return fail == 0 ? 0 : 13;
    }

    /// <summary>Reads a recording back (on a thread-pool thread: Media Foundation wants a multithreaded apartment) and checks it.</summary>
    static int VerifyVideo(string path, long pictures, long frames, double fps, int w, int h, bool audio, string name)
    {
        return Task.Run(() =>
        {
            int fail = 0;
            void Check(bool ok, string what) { Console.WriteLine("selftest: video: " + (ok ? "" : "FAIL ") + what); if (!ok) fail++; }
            try
            {
                var info = MfMediaReader.Probe(path);
                double want = frames / fps;
                Check(info.HasVideo && info.Width == w && info.Height == h && Math.Abs(info.Fps - fps) < 0.01,
                    $"{name}: file has {info.Width}x{info.Height} H.264 at {info.Fps:0.0000} fps, {(info.HasAudio ? $"AAC {info.AudioRate} Hz" : "no sound")}, {new FileInfo(path).Length / 1024} KB");
                Check(info.HasAudio == audio, $"{name}: sound {(audio ? "present" : "absent")} as asked");
                Check(Math.Abs(info.Duration / 1e7 - want) < 2 / fps + 0.03, $"{name}: length {info.Duration / 1e7:0.000} s (frames / fps = {want:0.000} s)");
                long worst = 0;
                int i = 0;
                int n = MfMediaReader.DecodeVideo(path, (in MfFrame f) => { worst = Math.Max(worst, Math.Abs(f.Time - VideoTiming.FrameTime(i, fps))); i++; });
                Check(n == pictures, $"{name}: {n} pictures decoded (want {pictures})");
                if (pictures == frames) Check(worst <= 10_000, $"{name}: every picture at n / fps (worst {worst / 1e4:0.000} ms off)");
                if (audio)
                {
                    var (pcm, rate, _) = MfMediaReader.DecodeAudio(path);
                    Check(Math.Abs(pcm.Length / (double)rate - want) < 0.1, $"{name}: {pcm.Length / (double)rate:0.000} s of sound decoded");
                }
            }
            catch (IOException ex) { Check(false, $"{name}: cannot read the file back: {ex.Message}"); }
            return fail;
        }).GetAwaiter().GetResult();
    }
}
