using NesCore;
using NesCore.Video;
using NesEmu;
using NesEmu.Video;

namespace BeamRacer.CrossPlatform;

// Video recording (Windows: Media Foundation, shared with the Windows app): File > Record video is offered for the running game;
// a 2 s recording at 2x raw pixels through the Record video command shows the REC field and writes an MP4 that is read back
// (size, frame rate, sound, every picture); then a movie recorded here is rendered through File > Render movie to video in the
// real progress window, shot and checked for tooltips, and read back too. Elsewhere: the menu says why and starting refuses.
static partial class SelfTest
{
    static void VideoChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string outDir)
    {
        var h = session.Host;
        var record = menus.SelectMany(m => m.All()).FirstOrDefault(n => n.Text == "Record _video…");
        Check(record?.Enabled?.Invoke() == AppCommands.CanRecordVideo && record?.Click != null, "video: File > Record video is offered for the running game");
        if (!AppCommands.CanRecordVideo)
        {
            Check(!commands.StartVideo(Path.Combine(outDir, "no-encoder.mp4")) && !h.RecordingVideo, "video: without an encoder, starting a recording refuses (unverified on Linux and macOS)");
            return;
        }
        int speed = h.SpeedPercent;
        var keep = session.Settings.Video.Clone();
        var window = new MainWindow(session, null);
        window.Show();
        try
        {
            h.SpeedPercent = 100; // a recording is made at normal speed
            h.Paused = false;
            session.Settings.Video = new VideoOptions { Picture = VideoPicture.Raw, Scale = 2 };
            string path = Path.Combine(Path.GetFullPath(outDir), "avalonia-video.mp4");
            ui.Files.Enqueue(path);
            commands.RecordOrStopVideo();
            PumpUntil(() => h.RecordingVideo, 3000);
            var rec = h.Video;
            Check(rec != null && ui.Last.StartsWith("Recording video to avalonia-video.mp4", StringComparison.Ordinal), $"video: Record video starts ({ui.Last})");
            if (rec == null) return;
            long want = (long)(2 * rec.Fps);
            PumpUntil(() => rec.Frames >= want, 12000);
            window.TestTick();
            string recText = window.RecText;
            var fmt = rec.Format;
            commands.RecordOrStopVideo();
            long frames = rec.Frames, dropped = rec.DroppedFrames;
            Check(recText.StartsWith("● REC 0:0", StringComparison.Ordinal), $"video: the status bar shows the REC field ({recText})");
            Check(!h.RecordingVideo && rec.Error == null && frames >= want && dropped == 0, $"video: {frames} frames {fmt.Width}x{fmt.Height} at {rec.Fps:0.0000} fps, {dropped} dropped");
            ReadBack(path, frames, rec.Fps, fmt.Width, fmt.Height, "recording");

            // a movie recorded here, rendered through the menu's command and the progress window
            string moviePath = Path.Combine(Path.GetFullPath(outDir), "avalonia-video.nesmov");
            h.SpeedPercent = 0;
            h.StartMovieRecording(moviePath, fromPowerOn: true);
            long m0 = Interlocked.Read(ref h.FramesRun);
            PumpUntil(() => Interlocked.Read(ref h.FramesRun) >= m0 + 180, 20000);
            h.StopMovie();
            h.Paused = true;
            string mp4 = Path.Combine(Path.GetFullPath(outDir), "avalonia-video-movie.mp4");
            session.Settings.Video = new VideoOptions { Scale = 1 };
            Task<string?>? rendered = null;
            ui.Render = (movie, p, name) =>
            {
                var w = new VideoRenderWindow(h, movie, p, name, session.Settings.Video.Clone(), session.View);
                var done = new TaskCompletionSource<string?>();
                w.Closed += (_, _) => { ui.Status(w.Result); done.SetResult(w.Error); };
                w.Show();
                Pump();
                using (var shot = Shot(w, "avalonia-video-render")) Check(shot != null && DarkCorner(shot), "video: the render window is drawn in the dark theme");
                TipsAudit(w, "video: render");
                return rendered = done.Task;
            };
            ui.Files.Enqueue(moviePath);
            ui.Files.Enqueue(mp4);
            commands.RenderMovieToVideo();
            PumpUntil(() => rendered?.IsCompleted == true, 60000);
            var movieRead = Movie.Load(moviePath);
            Check(rendered?.IsCompleted == true && rendered.Result == null && File.Exists(mp4), $"video: Render movie to video writes the file ({ui.Last})");
            if (File.Exists(mp4)) ReadBack(mp4, movieRead.Length, VideoTiming.ExactFrameRate(h.Core), 256, 240, "movie render");
        }
        finally
        {
            if (h.RecordingVideo) h.StopVideo();
            ui.Render = null;
            session.Settings.Video = keep;
            h.SpeedPercent = speed;
            h.Paused = false;
            window.Close();
        }
    }

    /// <summary>Reads a recording back with Media Foundation (on a thread-pool thread: it wants a multithreaded apartment).</summary>
    static void ReadBack(string path, long frames, double fps, int w, int h, string name)
    {
        var (info, pictures, error) = Task.Run(() =>
        {
            try { return ((MfMediaInfo?)MfMediaReader.Probe(path), MfMediaReader.DecodeVideo(path, (in MfFrame _) => { }), (string?)null); }
            catch (IOException e) { return (null, 0, e.Message); }
        }).GetAwaiter().GetResult();
        Check(info != null && info.HasVideo && info.Width == w && info.Height == h && Math.Abs(info.Fps - fps) < 0.01 && info.HasAudio,
            info == null ? $"video: {name}: cannot read the file back: {error}"
            : $"video: {name}: the file has {info.Width}x{info.Height} H.264 at {info.Fps:0.0000} fps, {(info.HasAudio ? $"AAC {info.AudioRate} Hz" : "no sound")}");
        Check(pictures == frames, $"video: {name}: {pictures} pictures decoded (want {frames})");
    }
}

static partial class SelfTest
{
    /// <summary>Settings &gt; Video output &gt; Sync: the four choices are offered; lock to display refresh hands the host the window's
    /// vblank clock (Windows), which cannot wait without a native window (headless: no handle), so the game keeps running on the
    /// timer; any other choice takes the clock away. The real lock needs a display and is checked by hand (unverified here).</summary>
    static void SyncChecks(AppSession session, AppCommands commands, List<MenuNode> menus)
    {
        var h = session.Host;
        var model = new SettingsModel(session.Settings, h, new SettingsApp(commands), SettingApps.Avalonia);
        Check(model.Choices(SettingsModel.Row("sync")).Count == 4 && !menus.SelectMany(m => m.All()).Any(n => n.Text.StartsWith("_Renderer", StringComparison.Ordinal)),
            "sync: Settings > Video output has the four sync choices (the View menu has no Renderer item)");
        var keep = h.Sync;
        int speed = h.SpeedPercent;
        h.SpeedPercent = 100; // the lock is only tried at normal speed
        var window = new MainWindow(session, null);
        window.Show();
        try
        {
            commands.SetSync(EmulatorHost.SyncMode.Display);
            window.TestFollowDisplay();
            var p = window.HostPresenter;
            Check(VBlankPresenter.Supported ? p is VBlankPresenter : p == null, $"sync: lock to display refresh gives the host the display clock ({p?.GetType().Name ?? "none"})");
            if (p != null) Check(!p.CanWaitVBlank && !p.WaitForVBlank(0) && !p.WaitForVBlank(100), "sync: without a native window the clock never waits");
            h.Paused = false;
            long f0 = Interlocked.Read(ref h.FramesRun);
            WaitFrames(h, 30);
            Check(Interlocked.Read(ref h.FramesRun) >= f0 + 30 && !h.PacingLocked, "sync: the game keeps running on the timer");
            commands.SetSync(EmulatorHost.SyncMode.Auto);
            window.TestFollowDisplay();
            Check(window.HostPresenter == null && session.Settings.SyncMode == 0, "sync: automatic takes the display clock away again");
        }
        finally
        {
            commands.SetSync(keep);
            h.SpeedPercent = speed;
            window.Close();
        }
    }
}
