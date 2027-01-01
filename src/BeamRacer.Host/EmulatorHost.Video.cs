using GbCore;
using NesCore;
using NesCore.Display;
using NesCore.Systems;
using NesCore.Video;

namespace NesEmu;

// Video recording (NesCore/Video, written by the platform's encoder, IHostPlatform.CreateVideoWriter; Windows: Media Foundation, src/NesEmu/Video/MfVideoWriter.cs). The emulation thread hands every
// finished frame and its samples to the recorder (RecordVideoFrame, from Loop): emulated frames, not wall time, so a recording
// made at fast-forward plays at normal speed, rewinding and TAS-editor seeks are not recorded, a pause is cut out. The sound
// is the console's own, before the speed / pitch processing and the output's rate control.
public sealed partial class EmulatorHost
{
    /// <summary>The running recording, or null. Written under EmuLock.</summary>
    volatile VideoRecorder? _video;
    /// <summary>Waits the emulation thread accepts for the encoder before dropping a frame (exact pacing comes first).</summary>
    const int VideoWaitMs = 6;

    /// <summary>File of the running recording, or null.</summary>
    public string? VideoPath { get; private set; }
    /// <summary>The running recording (length, dropped frames), or null.</summary>
    public VideoRecorder? Video => _video;
    /// <summary>A recording is running.</summary>
    public bool RecordingVideo => _video != null;
    /// <summary>A recording of the NTSC filter's picture wants the PPU's palette indices (the display keeps them on).</summary>
    public bool VideoWantsIndices => _video?.WantsIndices == true;
    /// <summary>Raised (any thread) when a recording ended without the user stopping it (a failure, a game change, closing): the
    /// message says why and where the file is.</summary>
    public event Action<string>? VideoEnded;

    /// <summary>A recording's file name: the game's name (characters a file name cannot hold become _), the suffix and the date
    /// and time, as .mp4.</summary>
    public string VideoFileName(string suffix = "")
    {
        string name = string.Concat(RomName.Select(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c));
        if (name.Length == 0) name = "BeamRacer";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name}{suffix}_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
    }

    /// <summary>The status line after a recording starts: where it goes and how to stop it (the hotkey's text, or empty).</summary>
    public static string VideoStartedText(string path, string hotkey) =>
        "Recording video to " + Path.GetFileName(path) + (hotkey.Length > 0 ? " (" + hotkey + " or File > Stop recording to finish)" : " (File > Stop recording to finish)");

    /// <summary>The status bar's REC field: "● REC 1:23", with the dropped frames when the encoder fell behind; empty when none runs.</summary>
    public string VideoRecText() => _video is { } v
        ? "● REC " + VideoTiming.Clock(v.Seconds) + (v.DroppedFrames > 0 ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $" ({v.DroppedFrames} dropped)") : "")
        : "";

    // ---- Render movie to video: the progress window's lines (both desktop apps)
    /// <summary>The Cancel button's tip.</summary>
    public const string RenderCancelTip = "Stop rendering; the unfinished file is deleted.";
    /// <summary>The line before the first frame: the movie, its length and the file.</summary>
    public static string RenderHeadText(string movieName, Movie movie, string path) =>
        $"{movieName}: {movie.Length} frames ({VideoTiming.Clock(movie.Seconds)}) to {Path.GetFileName(path)}";
    /// <summary>The progress line: frame, percentage, speed and the time left.</summary>
    public static string RenderProgressText(int done, int total, double seconds)
    {
        double fps = done / Math.Max(0.001, seconds);
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"Frame {done} of {total} ({done * 100.0 / total:0}%), {fps:0} frames a second; about {VideoTiming.Clock((total - done) / Math.Max(1, fps))} left");
    }
    /// <summary>The status line after a render: written, cancelled or failed (with why); <paramref name="error"/> is null when written.</summary>
    public static string RenderResultText(Exception? error, string path, string movieName, int frames, double seconds) => error switch
    {
        null => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Movie rendered: {path} ({frames} frames in {seconds:0.0} s)"),
        OperationCanceledException => "Movie render cancelled (the partial file was deleted)",
        _ => "Movie render failed: " + error.Message + (error is InvalidDataException ? "" : $" ({movieName})"),
    };
    /// <summary>The errors a render reports (any other is a bug).</summary>
    public static bool IsRenderError(Exception e) =>
        e is OperationCanceledException or IOException or InvalidDataException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException or ArgumentException;

    /// <summary>
    /// Starts recording the running game to <paramref name="path"/> (.mp4). Throws <see cref="NotSupportedException"/> when Windows
    /// has no H.264 / AAC encoder, <see cref="IOException"/> when the file cannot be written, <see cref="InvalidOperationException"/>
    /// without a game.
    /// </summary>
    public void StartVideo(string path, VideoOptions options, DisplayOptions display)
    {
        double fps;
        int rate, w, h, channels;
        ConsoleSystem system;
        lock (EmuLock)
        {
            if (!_core.IsLoaded) throw new InvalidOperationException("No game loaded");
            if (_video != null) throw new InvalidOperationException("A recording is already running");
            if (MusicMode) throw new InvalidOperationException("The music player has no picture to record");
            fps = VideoTiming.ExactFrameRate(_core);
            rate = _core.SampleRate;
            channels = _core.AudioChannels; // the console's own sound: stereo for the Game Boy, Super NES and GBA, whatever the Mono setting
            (w, h) = CoreSource;
            system = _core.System;
        }
        var rec = new VideoRecorder(_platform.CreateVideoWriter(path), options, display, fps, rate, w, h) { System = system, AudioChannels = channels };
        rec.Start(); // opens the encoders (outside the lock: it takes a moment)
        lock (EmuLock)
        {
            if (!_core.IsLoaded || CoreSource != (w, h) || _core.AudioChannels != channels || _video != null) { rec.Stop(); throw new InvalidOperationException("The game changed while the recording started"); }
            _video = rec;
            VideoPath = path;
        }
    }

    /// <summary>Stops the recording and completes the file. Returns a line for the status bar, or null if none was running.</summary>
    public string? StopVideo()
    {
        VideoRecorder? rec;
        string? path;
        lock (EmuLock) { rec = _video; path = VideoPath; _video = null; VideoPath = null; }
        return rec == null ? null : Finish(rec, path);
    }

    static string Finish(VideoRecorder rec, string? path)
    {
        string? err = rec.Stop();
        string len = VideoTiming.Clock(rec.Seconds), drop = rec.DroppedFrames > 0 ? $", {rec.DroppedFrames} frames dropped (encoder too slow)" : "";
        return err != null ? $"Recording failed after {len}: {err}" : $"Recording saved: {path} ({len}{drop})";
    }

    /// <summary>Ends a recording that must not go on (game change, closing), telling the window.</summary>
    void EndVideo(string why)
    {
        if (StopVideo() is { } msg) VideoEnded?.Invoke(why + ". " + msg);
    }

    /// <summary>
    /// Emulation thread, under EmuLock, after a finished frame whose <paramref name="frames"/> sound frames of
    /// <paramref name="channels"/> channels are in the sample buffer, as the console made them: hands them to the recording. A
    /// recording that failed is closed on the thread pool and the window told.
    /// </summary>
    void RecordVideoFrame(int frames, int channels)
    {
        var rec = _video;
        if (rec == null) return;
        int w = _core.FrameWidth, h = _core.FrameHeight; // the recorder halves a Super NES hi-res frame
        rec.AddFrame(_core.FrameBuffer, w, h, NesActive && Nes.Ppu.CaptureIndices ? Nes.Ppu.IndexBuffer : null, NesActive ? Nes.Ppu.ColorPhase : 0,
            channels == rec.AudioChannels ? _sampleBuf.AsSpan(0, frames * channels) : default, VideoWaitMs);
        if (rec.Failed)
        {
            var path = VideoPath;
            _video = null; VideoPath = null;
            ThreadPool.QueueUserWorkItem(_ => VideoEnded?.Invoke(Finish(rec, path)));
        }
    }

    // ------------------------------------------------------------------ movie to video

    /// <summary>
    /// Renders a movie of the running game to <paramref name="path"/> as fast as possible, on a console of its own (the game on
    /// screen is not touched; it may keep running). Call on a worker thread; <paramref name="progress"/> gets (frame, frames).
    /// Throws for a movie of another game or system, a game that is not on disk (received over netplay), the NSF player, and
    /// when cancelled (<see cref="OperationCanceledException"/>; the partial file is deleted).
    /// </summary>
    public void RenderMovie(Movie movie, string path, VideoOptions options, DisplayOptions display, Action<int, int>? progress, CancellationToken cancel)
    {
        ArgumentNullException.ThrowIfNull(movie);
        IConsoleCore core = MakeRenderCore(movie);
        using var owned = core as PluginConsoleCore; // a plugin platform's copy is the render's own (the built-in cores hold nothing to free)
        using var n64Owned = core as N64Core.Nintendo64; // the Nintendo 64's copy: its RDP threads end with the render
        using var msuRelease = core is SnesCore.Snes snesRender ? new SnesRenderRelease(snesRender) : null; // the render's MSU-1 files
        var (w, h) = (core.FrameWidth, core.FrameHeight);
        if (core.System == ConsoleSystem.SuperNes || RomFiles.HasWidePicture(core.System) || (core is PluginConsoleCore && (w > Ppu.Width || h > Ppu.Height)))
            (w, h) = (Ppu.Width, h > Ppu.Height ? h / 2 : h); // hi-res / 320-wide frames: at 256
        var rec = new VideoRecorder(_platform.CreateVideoWriter(path), options, display, VideoTiming.ExactFrameRate(core), core.SampleRate, w, h)
            { System = core.System, AudioChannels = core.AudioChannels };
        rec.Start();
        string? err;
        try { MovieVideoRender.Run(core, movie, rec, progress, cancel); }
        catch
        {
            rec.Stop();
            DeletePartial(path); // a partial file is no use
            throw;
        }
        err = rec.Stop();
        if (err != null) { DeletePartial(path); throw new IOException(err); }
    }

    static void DeletePartial(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { } // best effort: the file stays, the message says what went wrong
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Closes a render's MSU-1 files when the render is done (the render's core is its own, not the game on screen).</summary>
    sealed class SnesRenderRelease(SnesCore.Snes snes) : IDisposable
    {
        public void Dispose() => snes.CloseMsu();
    }

    /// <summary>A new core with the running game loaded (from its file), for <see cref="RenderMovie"/>.</summary>
    internal IConsoleCore MakeRenderCore(Movie movie)
    {
        string? rom, patch;
        ConsoleSystem running;
        GbModel model;
        byte[]? image, gbaBios, pmBios;
        bool spriteLimit, oam, snesPal, smsPal, smsJapan, smsFm, mdSix, pceTg, pceTap, pceSix;
        MdCore.MdRegion mdRegion;
        NesCore.Display.StereoView vbMode;
        lock (EmuLock)
        {
            if (!_core.IsLoaded) throw new InvalidOperationException("No game loaded");
            if (MusicMode) throw new InvalidOperationException("Movies of the music player cannot be rendered");
            rom = RomPath; patch = PatchPath; running = _core.System; model = Gb.RequestedModel; image = _gameImage; gbaBios = _gbaBios; pmBios = _pmBios;
            spriteLimit = Nes.Ppu.RemoveSpriteLimit; oam = Nes.Ppu.EmulateOamCorruption; snesPal = Snes.IsPal;
            smsPal = Sms.Pal; smsJapan = Sms.Japanese; smsFm = Sms.FmUnit;
            vbMode = Vb.DisplayMode;
            mdRegion = Md.Japanese ? MdCore.MdRegion.Japan : Md.Pal ? MdCore.MdRegion.Europe : MdCore.MdRegion.Usa; mdSix = Md.SixButton[0];
            pceTg = Pce.TurboGrafx; pceTap = Pce.Multitap; pceSix = Pce.SixButton[0];
        }
        static ConsoleSystem Family(ConsoleSystem s) => RomFiles.IsGameBoy(s) ? ConsoleSystem.GameBoy : s;
        if (Family(running) != Family(movie.System))
            throw new InvalidDataException($"This movie was recorded on the {ConsoleSystems.Name(movie.System)}: open its game first");
        if (running != ConsoleSystem.Nes)
        {
            if (image == null) throw new InvalidOperationException("No game loaded");
            if (Platforms.Find(running) is { IsBuiltIn: false } plugin) return MakePluginRenderCore(plugin, image, rom ?? EphemeralName ?? "game");
            if (RomFiles.IsCommodore(running)) return MakeCbmRenderCore(rom);
            if (running == ConsoleSystem.Atari8Bit) return MakeA8RenderCore(rom);
            if (RomFiles.IsMsx(running)) return MakeMsxRenderCore(rom);
            if (running == ConsoleSystem.FmTowns) return MakeTownsRenderCore(rom);
            if (running == ConsoleSystem.PlayStation) return MakePs1RenderCore(rom);
            if (running == ConsoleSystem.Saturn) return MakeSaturnRenderCore(rom);
            if (running == ConsoleSystem.Nintendo64) return MakeN64RenderCore(image);
            switch (running)
            {
                case ConsoleSystem.SuperNes:
                {
                    // the game's MSU-1 files, as live playback has them: the render must have the chip exactly when the movie did
                    var s = new SnesCore.Snes { SampleRate = 48000, RegionOverride = snesPal, MsuMedia = rom == null ? null : SnesCore.SnesMsuMedia.ForPath(rom) };
                    s.Load(image);
                    if ((s.Msu != null) != movie.MsuChip)
                    {
                        s.CloseMsu();
                        throw new InvalidDataException("This movie was recorded " + (movie.MsuChip ? "with" : "without") + " the game's MSU-1 files, and the files beside the game now differ: " +
                                                       "the render would not match the movie.");
                    }
                    return s;
                }
                case ConsoleSystem.GameBoyAdvance:
                    var a = new GbaCore.Gba { SampleRate = 48000 };
                    a.Load(image, gbaBios);
                    return a;
                case ConsoleSystem.Sg1000:
                case ConsoleSystem.MasterSystem:
                case ConsoleSystem.GameGear:
                    // the running console's region and FM unit, as the movie was recorded on
                    var m = new SmsCore.Sms { SampleRate = 48000, PalOverride = smsPal, JapaneseOverride = smsJapan, FmUnit = smsFm };
                    m.Load(image, SmsCore.SegaInput.ModelOf(running));
                    return m;
                case ConsoleSystem.VirtualBoy:
                    // the eyes shown as on screen (384 or 768 wide; the recorder squeezes and stretches it back)
                    var v = new VbCore.Vb { SampleRate = 48000, DisplayMode = vbMode };
                    v.Load(image);
                    return v;
                case ConsoleSystem.PokemonMini:
                    var pm = new PmCore.Pm { SampleRate = 48000, OriginalBios = pmBios };
                    pm.Load(image);
                    return pm;
                case ConsoleSystem.GameAndWatch:
                    // 288 wide: the recorder squeezes and stretches it back like the Virtual Boy's
                    var gw = new GwCore.Gw { SampleRate = 48000 };
                    gw.Load(image);
                    return gw;
                case ConsoleSystem.MegaDrive:
                case ConsoleSystem.Sega32X:
                    // a 32X game runs on the running game's boot ROMs (they are not in the state)
                    var md = new MdCore.Md { SampleRate = 48000, RegionOverride = mdRegion, MarsBiosOverride = Md.Mars?.Bios };
                    md.Load(image, running == ConsoleSystem.Sega32X ? "game.32x" : null);
                    md.SixButton[0] = md.SixButton[1] = mdSix;
                    return md;
                case ConsoleSystem.SegaCd:
                {
                    // the disc from its files, on the running game's BIOS (it is not in the state)
                    if (rom == null) throw new InvalidOperationException("This game is held in memory only (received over netplay): it cannot be rendered");
                    var (discs, names, first) = OpenDiscSet(rom);
                    var cd = new MdCore.Md { SampleRate = 48000, RegionOverride = mdRegion, McdBiosOverride = Md.Mcd?.Bios, McdCartRamSize = Md.Mcd?.CartRamSize ?? 0 };
                    cd.LoadDiscs(discs, names, first, rom);
                    cd.SixButton[0] = cd.SixButton[1] = mdSix;
                    return cd;
                }
                case ConsoleSystem.PcEngineCd:
                {
                    // the disc from its files, on BeamRacer's System Card
                    if (rom == null) throw new InvalidOperationException("This game is held in memory only (received over netplay): it cannot be rendered");
                    var pcd = new PceCore.Pce { SampleRate = 48000, TurboGrafxOverride = pceTg };
                    var disc = NesCore.Media.CdImage.Open(rom);
                    try { pcd.LoadCd(disc, Path.GetFileName(rom)); }
                    catch { disc.Dispose(); throw; }
                    pcd.Multitap = pceTap;
                    Array.Fill(pcd.SixButton, pceSix);
                    return pcd;
                }
                case ConsoleSystem.PcEngine:
                case ConsoleSystem.SuperGrafx:
                    // the running console's region and pads, as the movie was recorded on
                    var pce = new PceCore.Pce { SampleRate = 48000, TurboGrafxOverride = pceTg };
                    pce.Load(image, running == ConsoleSystem.SuperGrafx);
                    pce.Multitap = pceTap;
                    Array.Fill(pce.SixButton, pceSix);
                    return pce;
            }
            var g = new GameBoy { RequestedModel = model, SampleRate = 48000 };
            g.DmgPalette = Gb.DmgPalette;
            g.Load(image, GbBootRomFor(model, GbCartridgeHeader.Parse(image).SupportsCgb));
            return g;
        }
        if (rom == null) throw new InvalidOperationException("This game is held in memory only (received over netplay): it cannot be rendered");
        var nes = new Nes();
        nes.Apu.SampleRate = 48000;
        var cart = patch == null ? Cartridge.Load(nes, rom) : Cartridge.Load(nes, File.ReadAllBytes(rom), rom, File.ReadAllBytes(patch), Path.GetFileName(patch));
        nes.LoadCartridge(cart);
        nes.Ppu.RemoveSpriteLimit = spriteLimit;
        nes.Ppu.EmulateOamCorruption = oam;
        return nes;
    }
}
