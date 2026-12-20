using Android.Content;
using NesCore;
using NesCore.Display;
using NesCore.Video;

namespace NesAndroid;

// Video recording (NesCore/Video, written by MediaCodec: VideoSink.cs). The emulation thread hands every finished frame and its
// samples to the recorder (RecordVideoFrame, from Loop): emulated frames, not wall time, so a recording made at fast-forward plays
// at normal speed, rewinding is not recorded, a pause is cut out. The sound is the console's own, before the speed / pitch
// processing and the output's latency control.
public sealed partial class EmulatorHost
{
    volatile VideoRecorder? _video;
    VideoSink? _videoSink;
    /// <summary>Waits the emulation thread accepts for the encoder before dropping a frame (smooth play comes first).</summary>
    const int VideoWaitMs = 4;

    /// <summary>The running recording (length, dropped frames), or null.</summary>
    public VideoRecorder? Video => _video;
    /// <summary>A recording is running.</summary>
    public bool RecordingVideo => _video != null;
    /// <summary>A recording of the NTSC filter's picture wants the PPU's palette indices.</summary>
    public bool VideoWantsIndices => _video?.WantsIndices == true;
    /// <summary>Raised (any thread) when a recording ended without the user stopping it (failure, game change): the message says why.</summary>
    public event Action<string>? VideoEnded;

    /// <summary>Starts recording the running game (saved to Movies/BeamRacer when stopped). Throws <see cref="NotSupportedException"/>
    /// when the encoders refuse, <see cref="InvalidOperationException"/> without a game.</summary>
    public void StartVideo(Context ctx, VideoOptions options, DisplayOptions display)
    {
        double fps;
        int rate, w, h, channels;
        string name;
        NesCore.Systems.ConsoleSystem system;
        lock (EmuLock)
        {
            if (!_core.IsLoaded) throw new InvalidOperationException("No game loaded");
            if (_video != null) throw new InvalidOperationException("A recording is already running");
            if (Nsf != null) throw new InvalidOperationException("The NSF player has no picture to record");
            fps = VideoTiming.ExactFrameRate(_core);
            rate = _core.SampleRate;
            channels = _core.AudioChannels; // the console's own sound: stereo for the Game Boy, Super NES and GBA, whatever the Mono setting
            (w, h) = FrameSource;
            system = _core.System;
            name = $"{SaveBase ?? "BeamRacer"}_{DateTime.Now:yyyyMMdd_HHmmss}.mp4";
        }
        var sink = new VideoSink(ctx, name);
        var rec = new VideoRecorder(sink, options, display, fps, rate, w, h, align: 16) { System = system, AudioChannels = channels }; // hardware encoders want whole macroblocks
        rec.Start();
        lock (EmuLock)
        {
            if (!_core.IsLoaded || FrameSource != (w, h) || _core.AudioChannels != channels || _video != null) { rec.Stop(); throw new InvalidOperationException("The game changed while the recording started"); }
            _video = rec;
            _videoSink = sink;
            ApplyDisplay(UserDisplay); // palette indices on for a recording of the NTSC filter
        }
    }

    /// <summary>Stops the recording and saves the file (takes a moment: call off the UI thread). Returns the message, or null.</summary>
    public string? StopVideo()
    {
        VideoRecorder? rec;
        VideoSink? sink;
        lock (EmuLock)
        {
            rec = _video; sink = _videoSink;
            _video = null; _videoSink = null;
            if (rec != null) ApplyDisplay(UserDisplay); // the NTSC filter alone keeps the palette indices
        }
        return rec == null ? null : Finish(rec, sink);
    }

    static string Finish(VideoRecorder rec, VideoSink? sink)
    {
        string? err = rec.Stop();
        var f = rec.Format;
        Android.Util.Log.Info("BeamRacer", string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"video: {rec.Frames} frames {f.Width}x{f.Height}, {rec.DroppedFrames} dropped; encoder thread per frame: picture {rec.ComposeMs:0.00} ms, encoding {rec.EncodeMs:0.00} ms"));
        string len = VideoTiming.Clock(rec.Seconds), drop = rec.DroppedFrames > 0 ? $", {rec.DroppedFrames} frames dropped" : "";
        return err != null ? $"Recording failed after {len}: {err}" : $"Video saved: {sink?.Location} ({len}{drop})";
    }

    /// <summary>Ends a recording that must not go on (game change, leaving the app): detaches it at once (no frame of another
    /// game gets in), saves it on the thread pool and tells the activity.</summary>
    public void EndVideo(string why)
    {
        VideoRecorder? rec;
        VideoSink? sink;
        lock (EmuLock) { rec = _video; sink = _videoSink; _video = null; _videoSink = null; }
        if (rec == null) return;
        ThreadPool.QueueUserWorkItem(_ => VideoEnded?.Invoke(why + ". " + Finish(rec, sink)));
    }

    /// <summary>Emulation thread, under EmuLock, after a finished frame whose <paramref name="frames"/> sound frames of
    /// <paramref name="channels"/> channels are in the sample buffer, as the console made them: hands them to the recording. A
    /// failed recording is closed on the thread pool and the activity told.</summary>
    void RecordVideoFrame(int frames, int channels)
    {
        var rec = _video;
        if (rec == null) return;
        int w = _core.FrameWidth, h = _core.FrameHeight; // a Super NES hi-res frame is halved by the recorder (the picture's size is FrameSource)
        if (NesActive) (w, h) = FrameSource;
        rec.AddFrame(_core.FrameBuffer, w, h, NesActive && Nes.Ppu.CaptureIndices ? Nes.Ppu.IndexBuffer : null, NesActive ? Nes.Ppu.ColorPhase : 0,
            channels == rec.AudioChannels ? _sampleBuf.AsSpan(0, frames * channels) : default, VideoWaitMs);
        if (rec.Failed)
        {
            var sink = _videoSink;
            _video = null; _videoSink = null;
            ThreadPool.QueueUserWorkItem(_ => VideoEnded?.Invoke(Finish(rec, sink)));
        }
    }
}
