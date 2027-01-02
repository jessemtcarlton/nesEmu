using System.Diagnostics;
using Android.Graphics;
using Android.Media;
using Android.Runtime;
using Android.Views;
using Java.Nio;
using NesCore;
using NesCore.Audio;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>
/// Owns the consoles (the NES and the Game Boy, see EmulatorHost.System.cs) and the emulation thread. The emulation thread also does all drawing
/// (SurfaceHolder.LockCanvas / UnlockCanvasAndPost) and audio writes, so the UI thread never touches them.
/// </summary>
public sealed unsafe partial class EmulatorHost : Java.Lang.Object, ISurfaceHolderCallback
{
    public const double NtscFps = NesCore.Pacing.HostRate.NtscFps, PalFps = NesCore.Pacing.HostRate.PalFps;
    const int W = Ppu.Width, H = Ppu.Height;

    public readonly Nes Nes = new();
    public readonly object EmuLock = new();
    readonly InputState _input;
    readonly string _saveDir;

    public volatile bool UserPaused;
    public volatile bool LifecyclePaused = true;
    /// <summary>Held while the in-game menu panel is open ("Pause while menu is open"). Separate from <see cref="UserPaused"/>
    /// so closing the menu never resumes a game the user paused; ignored during netplay (lockstep: pausing one side would stall the peer).</summary>
    public volatile bool MenuPaused;
    public volatile float Fps;
    public string? RomName { get; private set; }
    /// <summary>Display file name of the patch explicitly applied to the loaded ROM (a patched game), or null.</summary>
    public string? PatchName { get; private set; }
    /// <summary>Base name of the loaded game's own files (battery .sav, states, .cht, .ramwatch.json, .fds.sav, screenshots, movie
    /// file suggestions): the ROM file name without extension, or <see cref="NesCore.Library.PatchedGame.SaveName"/> for a patched
    /// game, so it never shares saves with the unpatched ROM. Already safe as a file name.</summary>
    public string? SaveBase { get; private set; }
    /// <summary>Name shown for the game (menu header, cheats title); set by the activity after a load (patched: "Title [patch]").</summary>
    public string? GameTitle { get; set; }
    /// <summary>Frames emulated since the last ROM load (the "restart after a minute of play" question).</summary>
    public long FramesRun;
    public bool IsLoaded => _core.IsLoaded;
    public event Action<string>? Error;

    Thread? _thread;
    volatile bool _quit;
    string? _saveFile;

    // --- video ---
    ISurfaceHolder? _holder;
    volatile int _surfW, _surfH;
    volatile bool _redraw = true;
    readonly object _surfLock = new();
    Bitmap? _bitmap;
    ByteBuffer? _pixBuf;
    uint* _pix;
    readonly Paint _paint = new() { FilterBitmap = false, Dither = false };
    readonly Rect _dst = new();

    // --- audio ---
    AudioTrack? _track;
    ByteBuffer? _audBuf;
    float* _aud;
    const int AudCap = 16384, AudFrames = AudCap / 2; // floats / stereo frames of the direct buffer
    readonly float[] _sampleBuf = new float[AudCap]; // one frame's sound: mono samples or interleaved left/right frames
    long _framesWritten;
    int _targetSamples;
    bool _audioPlaying;
    SpeedAudio? _speedAudio;
    bool _audioMuted, _wasRewindAudio;
    /// <summary>Emulation speed percent while the fast-forward button is not held (100 normal; 75/50/25 = slow motion; 0 = unlimited).</summary>
    public volatile int SpeedPercent = 100;
    bool _pitchCorrect = true;
    /// <summary>Keep the original pitch (time-stretched audio) at fast-forward / slow motion; off = muted at non-1x speeds.</summary>
    public bool PitchCorrectAudio { get => _pitchCorrect; set { _pitchCorrect = value; if (_speedAudio != null) _speedAudio.PitchCorrect = value; } }
    /// <summary>"Sound: Stereo" (default) plays a stereo console's left and right as they are; off ("Mono", for one speaker) mixes
    /// them to the middle. Recordings keep the console's own channels either way. Written by the UI thread, read per frame.</summary>
    public volatile bool StereoAudio = true;
    /// <summary>Master volume, 0-100% (NesCore.Audio.MasterVolume): the gain on the samples written to the AudioTrack only, never on
    /// recordings, states or movies. Written by the UI thread, read per sound batch.</summary>
    public volatile int Volume = NesCore.Audio.MasterVolume.Max;
    /// <summary>Mute: the AudioTrack gets silence, the volume kept. Written by the UI thread, read per sound batch.</summary>
    public volatile bool Muted;

    public EmulatorHost(InputState input, string saveDir)
    {
        _tv.Ready += () => _redraw = true; // a TV frame finished in the background: show it, also while paused (EmulatorHost.TvFrame.cs)
        _input = input;
        _saveDir = saveDir;
        _saves = new NesCore.Sync.StagedSaves(m => Notice?.Invoke(m));
        _core = Nes;
        Lua = new NesCore.Scripting.LuaHost(Nes, new LuaEnv(this));
        _cpuDebugOwner = new NesCore.Inspect.Cpu.CpuDebugOwner(EmuLock);
        _strictTools = MakeStrictTools(); // EmulatorHost.Strict.cs
    }

    // ---------------------------------------------------------------- lifecycle
    public void Start()
    {
        _pixBuf = ByteBuffer.AllocateDirect(W * H * 4)!;
        _pixBuf.Order(ByteOrder.NativeOrder()!);
        _pix = (uint*)JNIEnv.GetDirectBufferAddress(_pixBuf.Handle);
        _bitmap = Bitmap.CreateBitmap(W, H, Bitmap.Config.Argb8888!)!;
        _audBuf = ByteBuffer.AllocateDirect(AudCap * 4)!;
        _audBuf.Order(ByteOrder.NativeOrder()!);
        _aud = (float*)JNIEnv.GetDirectBufferAddress(_audBuf.Handle);
        // Emulate straight at the device's native output rate: no resampling in the mixer, which is what keeps an
        // AudioTrack on the FAST (low-latency) path.
        (Nes.Apu.SampleRate, _burst) = NativeAudioConfig();
        Gb.SampleRate = Snes.SampleRate = Gba.SampleRate = Sms.SampleRate = Md.SampleRate = Vb.SampleRate = Pm.SampleRate = Gw.SampleRate = Pce.SampleRate = Nes.Apu.SampleRate;
        _speedAudio = new SpeedAudio(Nes.Apu.SampleRate) { PitchCorrect = _pitchCorrect };
        InitMovies();
        _thread = new Thread(Loop) { IsBackground = true, Name = "Emulation" };
        _thread.Start();
    }

    public void Stop()
    {
        _quit = true;
        CpuDebug?.Release(); // a console stopped at a breakpoint runs on, so the emulation thread can end (EmulatorHost.CpuDebug.cs)
        _thread?.Join(2000);
        SaveCloseState(); // quitting writes the "on close" auto state (EmulatorHost.Close.cs)
        WaitAutoSave();
        if (StopVideo() is { } msg) VideoEnded?.Invoke(msg); // completes the file
        StopVsync();
        DisconnectNetplay();
        lock (EmuLock) { StopMovieLocked(); SaveBattery(); AttachHdPackLocked(null); }
        _saves.Flush(all: true);
        RaiseFaultNotice();
        ReleaseAudio();
    }

    // ---------------------------------------------------------------- surface callbacks (UI thread)
    public void SurfaceCreated(ISurfaceHolder? holder) { lock (_surfLock) _holder = holder; _redraw = true; _requestedHz = -1; }
    public void SurfaceChanged(ISurfaceHolder? holder, Format format, int width, int height)
    {
        lock (_surfLock) { _holder = holder; _surfW = width; _surfH = height; }
        _redraw = true;
    }
    public void SurfaceDestroyed(ISurfaceHolder? holder)
    {
        lock (_surfLock) { _holder = null; _surfW = _surfH = 0; }
        GlSurfaceGone(); // the emulation thread lets go of the EGL surface before the surface is torn down
    }

    // ---------------------------------------------------------------- ROM / save handling
    /// <summary>File-name-safe identity of a game: the ROM name without extension, or "rom + patch" for a patched game.</summary>
    public static string SaveBaseFor(string romName, string? patchName)
    {
        string b = patchName == null ? System.IO.Path.GetFileNameWithoutExtension(romName) : NesCore.Library.PatchedGame.SaveName(romName, patchName);
        var chars = System.IO.Path.GetInvalidFileNameChars();
        return new string(b.Select(c => Array.IndexOf(chars, c) >= 0 ? '_' : c).ToArray());
    }

    /// <summary>Battery save file of a game identity (<see cref="SaveBaseFor"/>) on a console (.srm for the Super NES, .sav for the rest).</summary>
    public string SaveFileFor(string saveBase, NesCore.Systems.ConsoleSystem system = NesCore.Systems.ConsoleSystem.Nes) =>
        System.IO.Path.Combine(_saveDir, saveBase + NesCore.Systems.RomFiles.BatteryExtension(system));

    /// <summary>Stages the running game's battery save (and disk, overlays): the writes happen in <see cref="NesCore.Sync.StagedSaves.Flush"/>,
    /// after EmuLock is let go. Call under EmuLock.</summary>
    void SaveBattery()
    {
        try
        {
            if (!NesActive) { SaveCartBattery(); return; }
            SaveDisk();
            var cart = Nes.Cart;
            if (cart == null || !cart.HasBattery || _saveFile == null) return;
            var ram = (byte[])cart.Mapper.SaveRam.Clone(); // the file's bytes: the emulation keeps running on SaveRam
            _saves.Stage(_saveFile, ram);
            _lastSaved = ram;
        }
        catch (PluginFaultException ex)
        {
            // a plugin's save RAM failed: its game stops, as on any other fault, instead of the failure reaching the emulation thread or the UI
            StopFaultedPluginLocked(ex.Message); // EmulatorHost.Plugins.cs (the notice waits for RaiseFaultNotice, after the lock)
        }
    }

    public void SaveBatteryLocked() { lock (EmuLock) SaveBattery(); _saves.Flush(all: true); RaiseFaultNotice(); }

    /// <summary>Loads a ROM image, optionally with an explicit IPS / UPS / BPS patch (a separate game identity, see <see cref="SaveBase"/>).
    /// Throws on failure, including a patch that does not fit the ROM (InvalidDataException); the running game is untouched then.
    /// <paramref name="ephemeralName"/>: a game from a netplay host for the session only (EmulatorHost.NetplayGame.cs): no save
    /// identity, so nothing is read or written for it; <paramref name="gbModel"/>: the Game Boy model to use instead of the setting;
    /// <paramref name="identityName"/>: the name the game's saves go by when it differs from <paramref name="displayName"/> (a netplay
    /// load reads the host's file name, for identical file-name rules, but keeps the joiner's own file's saves). A netplay load
    /// (either of the two set) uses no HD pack: the host's image must stay exactly as it is.</summary>
    public void LoadRom(byte[] data, string displayName, byte[]? patch = null, string? patchName = null, string? ephemeralName = null, GbCore.GbModel? gbModel = null, string? identityName = null)
    {
        NesCore.Systems.RomFiles.RefuseMusicPlaylist(data, displayName); // a playlist opens from its library folder (MainActivity.Playlists.cs), not by a plain load
        try { LoadRomFile(data, displayName, patch, patchName, ephemeralName, gbModel, identityName); }
        finally { RaiseFaultNotice(); } // a save fault the load's pre-save recorded is raised even when the load throws
    }

    void LoadRomFile(byte[] data, string displayName, byte[]? patch, string? patchName, string? ephemeralName, GbCore.GbModel? gbModel, string? identityName)
    {
        var system = NesCore.Systems.RomFiles.Detect(data, displayName);
        if (DiscSource != null && (NesCore.Systems.RomFiles.IsCdName(displayName) || NesCore.Media.CdImage.IsZipName(displayName) || NesCore.Media.CdImage.IsSevenZipName(displayName))) system = DiscSystem(); // the disc says (EmulatorHost.FmTowns.cs)
        if (system != NesCore.Systems.ConsoleSystem.Nes) { LoadCartridgeGame(system, data, displayName, patch, patchName, ephemeralName, gbModel, identityName); lock (EmuLock) AnaglyphLoaded(null); return; } // EmulatorHost.System.cs
        Cartridge cart;
        lock (EmuLock) cart = Cartridge.Load(Nes, data, displayName, patch, patchName);
        NesCore.HdPacks.HdPack? hdPack = null;
        if (ephemeralName == null && identityName == null)
            cart = PrepareHdPack(cart, data, displayName, patch, out hdPack); // EmulatorHost.HdPack.cs (may apply the pack's patch)
        LeavingGame(); // the "on close" auto state of the game being replaced (EmulatorHost.Close.cs)
        EndVideo("The game changed"); // a recording is of one game (EmulatorHost.Video.cs)
        DisconnectNetplay();
        lock (EmuLock)
        {
            StopMovieLocked();
            Lua.GameLoading(NesCore.Systems.ConsoleSystem.Nes); // a running script carries on with another NES game
            SaveBattery();
            if (!NesActive) LeaveCartCore();
            ApplyRevisionsForLoad(cart);
            AttachHdPackLocked(null);
            Nes.LoadCartridge(cart);
            AnaglyphLoaded(cart); // the Auto list and the detector (EmulatorHost.Stereo.cs)
            AttachHdPackLocked(hdPack);
            _lastRom = ephemeralName == null ? (data, displayName, patch, patchName) : null; // a game from the host is not kept for a reload
            NsfAfterLoad(cart);
            ResetRewind();
            DebugSymbols = null; // the symbols opened for the game before (EmulatorHost.CpuDebug.cs)
            _input.ReleaseLocks();
            RomName = identityName ?? displayName;
            PatchName = patch != null ? patchName ?? "patch" : null;
            SaveBase = ephemeralName == null ? SaveBaseFor(RomName, PatchName) : null;
            EphemeralName = ephemeralName;
            GameTitle = null;
            FramesRun = 0;
            FdsAfterLoad(cart);
            _saveFile = SaveBase == null ? null : SaveFileFor(SaveBase);
            PatchStatus = cart.PatchedWith != null ? "Patched with " + cart.PatchedWith : cart.PatchWarning != null ? "Patch not applied: " + cart.PatchWarning : null;
            if (HdPackStatus != null) PatchStatus = PatchStatus == null ? HdPackStatus : PatchStatus + "; " + HdPackStatus;
            LoadCheats();
            LoadWatch();
            try
            {
                if (cart.HasBattery && _saveFile != null && _saves.Read(_saveFile) is { } sav) // as staged, if a write is pending
                {
                    Array.Copy(sav, cart.Mapper.SaveRam, Math.Min(sav.Length, cart.Mapper.SaveRam.Length));
                }
            }
            catch { }
            SnapshotBattery();
            UserPaused = false;
            Nes.Apu.ReadSamples(_sampleBuf); // drop stale audio
            new Span<uint>(_pix, W * H).Clear();
            _redraw = true;
        }
        _saves.Flush(all: true); // the battery save staged above, written outside EmuLock
        RaiseFaultNotice();
        AchievementsRomLoaded(ephemeralName == null ? cart.Image : null); // a game from a netplay host is not looked up anywhere
    }

    string StateFile(int slot) => System.IO.Path.Combine(_saveDir, (SaveBase ?? "rom") + ".ss" + slot);

    /// <summary>Last write time of a state slot of the loaded ROM, or null if the slot is empty.</summary>
    public DateTime? StateTime(int slot)
    {
        if (RomName == null) return null;
        try { var f = StateFile(slot); return File.Exists(f) ? File.GetLastWriteTime(f) : null; } catch { return null; }
    }

    /// <summary>Saves a state (under EmuLock, i.e. between frames of the emulation thread).</summary>
    public void SaveState(int slot)
    {
        lock (EmuLock)
        {
            if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
            if (Netplay != null) throw new InvalidOperationException("Save states are not available during netplay");
            if (SaveBase == null) throw new InvalidOperationException("This game is kept in memory only: it has no save states");
            var data = StateFileBytes(_core.SaveState()); // with the rewind history when that setting is on (EmulatorHost.Rewind.cs)
            Directory.CreateDirectory(_saveDir);
            NesCore.Sync.SaveSync.WriteAtomic(StateFile(slot), data);
            var marker = Movies.Marker(); // movie position, so loading this state during the movie can rerecord
            var mf = StateFile(slot) + ".mv";
            if (marker != null) File.WriteAllBytes(mf, marker); else if (File.Exists(mf)) File.Delete(mf);
            StateThumbnail.Write(StateFile(slot), _core.FrameBuffer, _core.FrameWidth, _core.FrameHeight); // slot picker thumbnail (same sidecar as the desktop app)
            Lua.NotifyStateSaved(slot);
        }
    }

    /// <summary>The thumbnail PNG of a state slot of the loaded game (NesCore.StateThumbnail), or null.</summary>
    public string? StateThumbnailPath(int slot)
    {
        if (RomName == null) return null;
        var p = StateThumbnail.PathFor(StateFile(slot));
        return File.Exists(p) ? p : null;
    }

    /// <summary>Loads a state; returns false if the slot is empty. Throws InvalidDataException if it does not match the ROM.</summary>
    public bool LoadState(int slot)
    {
        if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
        return LoadStateFile(StateFile(slot), slot);
    }

    /// <summary>Loads a state file of the running game: a slot, or an auto state (<paramref name="slot"/> -1, which Lua's state
    /// callbacks are not told about). False when the file does not exist.</summary>
    bool LoadStateFile(string f, int slot)
    {
        lock (EmuLock) if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
        if (!File.Exists(f)) return false;
        // read off the emulation lock; a file with the rewind-history section (NesCore.StateHistoryChunk) splits into the state and it
        StateHistoryChunk.Split(File.ReadAllBytes(f), out byte[] data, out var history, out int historyVersion);
        var marker = ReadMarker(f);
        // a music state whose track's file is not open yet (after a restart, or a track not played since): the file opens here, on this
        // thread and off the lock, and the load runs again; twice at most, then the core refuses the state with its message
        for (int attempt = 0; ; attempt++)
        {
            (NesCore.Music.MusicPlayer Player, string Path)? open = null;
            lock (EmuLock)
            {
                if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
                if (Netplay != null) throw new InvalidOperationException("Save states are not available during netplay");
                if (Hardcore) throw new InvalidOperationException("Loading save states is disabled in RetroAchievements hardcore mode");
                var why = Movies.ValidateLoad(marker);
                if (why != null) throw new InvalidOperationException(why);
                open = attempt < 2 && MusicActive ? Music.StateFileToOpen(data) : null;
                if (open == null)
                {
                    uint? bios = (_core as IBiosCore)?.BiosId;
                    ResumeCpuDebugLocked(); // EmulatorHost.CpuDebug.cs: a stopped instruction starts again from the loaded state
                    _core.LoadState(data);
                    _strictTools.AfterStateLoad(); // EmulatorHost.Strict.cs: what the state's RAM held before is not known
                    if (BiosIds.SwitchNote(_core, bios) is { } note) Notice?.Invoke(note); // made with the other GBA / FDS BIOS
                    Movies.CommitLoad(marker);
                    LoadStateHistory(history, historyVersion); // the history the file brought, or none (EmulatorHost.Rewind.cs)
                    _input.ReleaseLocks();
                    if (_hd != null) _hd.Capture.Valid = false; // the recording is of the frame before the load
                    Achievements?.OnStateLoaded(); // softcore: hit counts restart on the loaded timeline
                    ConvertFrame();
                    if (slot >= 0) Lua.NotifyStateLoaded(slot);
                    _redraw = true;
                    return true;
                }
            }
            open.Value.Player.OpenAhead(open.Value.Path); // the music file, off the lock; the next round loads the state
        }
    }

    public void Reset() { lock (EmuLock) if (_core.IsLoaded && ResetAllowed(false)) { ResumeCpuDebugLocked(); _core.Reset(); Achievements?.Reset(); Lua.NotifyReset(); } }

    /// <summary>Debug: runs exactly one frame (call while paused) and refreshes the game surface. Same per-frame bookkeeping as
    /// the loop (movie lag log, Lua frame end, achievements, FDS timing), so a stepped frame is an ordinary frame; not in netplay
    /// (a frame the others do not run would desync).</summary>
    public void StepFrame()
    {
        if (HardcoreBlocks("Frame advance")) return;
        lock (EmuLock)
        {
            if (!_core.IsLoaded || Netplay != null || CpuDebug is { Broken: true }) return; // a stopped console is parked inside its frame
            ApplyHostInput();
            BlockExtraTime();
            _core.RunFrame();
            Movies.AfterFrame(_core); Lua.AfterFrame(); FramesRun++; AchievementsFrame(); NsfTick();
            FdsTick();
            _core.ReadSamples(_sampleBuf); // discard audio
            ConvertFrame();
            _redraw = true;
        }
    }

    // ---------------------------------------------------------------- audio
    void EnsureAudio()
    {
        if (_track != null) return;
        try
        {
            int sr = Nes.Apu.SampleRate;
            // Always stereo: the Game Boy, Super NES and GBA are stereo consoles, and a mono console (the NES) is written to both
            // sides, so switching consoles never reopens the track. Counts (fill, target, burst) are in frames.
            int min = AudioTrack.GetMinBufferSize(sr, ChannelOut.Stereo, Encoding.PcmFloat);
            // Capacity only bounds the non-blocking writes; the latency is the fill level the loop paces to (_targetSamples).
            int bytes = Math.Max(min, Math.Min(sr / 8, AudFrames) * 8);
            var b = new AudioTrack.Builder()
                .SetAudioAttributes(new AudioAttributes.Builder()!
                    .SetUsage(AudioUsageKind.Game)!
                    .SetContentType(AudioContentType.Music)!
                    .Build()!)!
                .SetAudioFormat(new AudioFormat.Builder()!
                    .SetEncoding(Encoding.PcmFloat)!
                    .SetSampleRate(sr)!
                    .SetChannelMask(ChannelOut.Stereo)!
                    .Build()!)!
                .SetBufferSizeInBytes(bytes)!
                .SetTransferMode(AudioTrackMode.Stream)!;
            if (OperatingSystem.IsAndroidVersionAtLeast(26)) b = b.SetPerformanceMode(AudioTrackPerformanceMode.LowLatency)!;
            _track = b.Build();
            // Target fill: one video frame of audio (the emulator writes once per frame) plus a cushion of two hardware
            // bursts (>= 4 ms). Raised by the latency tuner in AudioWrite when the track underruns.
            _targetSamples = sr / 60 + Math.Max(2 * _burst, sr / 250);
            _maxTarget = Math.Min(sr / 10, AudFrames);
            try
            {
                // a FAST track may come back with a smaller effective size than requested: use all of it, and never pace
                // to a fill level the track cannot hold (a frame's worth of writes must still fit on top)
                _track!.SetBufferSizeInFrames(_track.BufferCapacityInFrames);
                _maxTarget = Math.Max(sr / 60, Math.Min(_maxTarget, _track.BufferSizeInFrames - sr / 60));
            }
            catch { }
            _targetSamples = Math.Min(_targetSamples, _maxTarget);
            _framesWritten = 0;
            _audioPlaying = false;
            LogAudioConfig("start");
            PrimeAudio();
        }
        catch { _track = null; }
    }

    void PrimeAudio()
    {
        if (_track == null) return;
        // pre-fill with silence so playback starts with a small cushion
        new Span<float>(_aud, AudCap).Clear();
        int n = Math.Min(_targetSamples, AudFrames);
        _audBuf!.Rewind();
        int w = _track.Write(_audBuf, n * 8, WriteMode.NonBlocking);
        if (w > 0) _framesWritten += w / 8;
        _lastWriteTs = 0; // the next write re-baselines the underrun counter (a starved / paused gap is not a tuning signal)
    }

    void ReleaseAudio()
    {
        var t = _track;
        _track = null;
        try { t?.Stop(); t?.Release(); t?.Dispose(); } catch { }
    }

    void AudioPause()
    {
        if (_track == null) return;
        try { _track.Pause(); _track.Flush(); } catch { }
        _audioPlaying = false;
        _framesWritten = 0;
    }

    int AudioQueued()
    {
        if (_track == null) return 0;
        uint played = (uint)_track.PlaybackHeadPosition;
        return (int)(uint)((uint)_framesWritten - played);
    }

    /// <summary>Writes <paramref name="n"/> frames of <paramref name="channels"/> channels to the (stereo) track: a mono sample goes
    /// to both sides.</summary>
    void AudioWrite(float[] buf, int n, int channels)
    {
        if (_track == null || n <= 0) return;
        bool stereo = channels == 2;
        float gain = NesCore.Audio.MasterVolume.Gain(Volume, Muted); // the master volume, at the device only
        for (int off = 0; off < n; off += AudFrames)
        {
            int c = Math.Min(AudFrames, n - off);
            if (stereo) for (int i = 0; i < 2 * c; i++) _aud[i] = buf[2 * off + i] * gain;
            else for (int i = 0; i < c; i++) _aud[2 * i] = _aud[2 * i + 1] = buf[off + i] * gain;
            _audBuf!.Rewind();
            int w = _track.Write(_audBuf, c * 8, WriteMode.NonBlocking); // excess is dropped if the buffer is full
            if (w > 0) _framesWritten += w / 8;
        }
        if (!_audioPlaying) { _track.Play(); _audioPlaying = true; _lastWriteTs = 0; }
        TuneLatency();
    }

    // ---------------------------------------------------------------- video
    void Present()
    {
        ISurfaceHolder? h;
        int sw, sh;
        lock (_surfLock) { h = _holder; sw = _surfW; sh = _surfH; }
        if (h == null || sw <= 0 || _bitmap == null) return;
        if (GlPresent(h, sw, sh)) { Stats?.Present(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency); return; } // OpenGL ES (EmulatorHost.Gl.cs)
        _pixBuf!.Rewind();
        _bitmap.CopyPixelsFromBuffer(_pixBuf);
        Canvas? c = null;
        try
        {
            // GPU-backed canvas on API 26+: the software canvas cannot scale to a 1080p surface at 60 fps.
            c = OperatingSystem.IsAndroidVersionAtLeast(26) ? h.Surface!.LockHardwareCanvas() : h.LockCanvas();
            if (c == null) return;
            c.DrawColor(Color.Black);
            if (Cardboard is { } cardboard) CanvasDrawCardboard(c, cardboard, sw, sh); // EmulatorHost.Stereo.cs
            else DrawGame(c, sw, sh); // aspect / crop / filter: EmulatorHost.Display.cs
        }
        catch { }
        finally
        {
            if (c != null) { try { if (OperatingSystem.IsAndroidVersionAtLeast(26)) h.Surface!.UnlockCanvasAndPost(c); else h.UnlockCanvasAndPost(c); } catch { } }
        }
    }

    void ConvertFrame()
    {
        ConvertFrameOnly();
        FeedAnaglyph(); // red / blue 3-D pictures (EmulatorHost.Stereo.cs)
    }

    void ConvertFrameOnly()
    {
        if (!NesActive) { ConvertCoreFrame(); ConvertDisplayExtras(); return; } // EmulatorHost.System.cs; the signal stage (EmulatorHost.Display.cs)
        if (ConvertGlassesFrame()) { _ntscValid = false; return; } // a Famicom 3D System game in a 3-D view (EmulatorHost.Stereo.cs)
        // Ppu.FrameBuffer is 0xAARRGGBB; Android ARGB_8888 memory order is R,G,B,A = 0xAABBGGRR as a little-endian uint.
        var src = Nes.Ppu.FrameBuffer;
        fixed (uint* s = src)
        {
            uint* d = _pix;
            for (int i = 0; i < W * H; i++)
            {
                uint v = s[i];
                d[i] = 0xFF000000u | (v & 0x0000FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu);
            }
        }
        ConvertDisplayExtras();
        ConvertHd(); // HD pack picture (EmulatorHost.HdPack.cs)
    }

    // ---------------------------------------------------------------- fast forward / frameskip
    /// <summary>Fast-forward speed percent while the button is held (0 = unlimited).</summary>
    public volatile int FastForwardPercent = 300;
    /// <summary>Frames skipped between presented frames: 0-9 (NesCore.Pacing.SpeedChoices), or -1 = auto (skip when behind schedule).</summary>
    public volatile int FrameSkip = -1;
    public long FramesSkipped;
    int _skipRun;
    long _lastPresent;
    bool _wasFf;

    /// <summary>Live host input for the devices that are not plain pads (Zapper aim/trigger, paddle, mat, mic, turbo period).</summary>
    public readonly InputSampler Sampler = new();
    int _padPaddle = 128;

    public void SetInputConfig(InputConfig cfg) { lock (EmuLock) Nes.InputConfig = cfg; }

    /// <summary>Builds this frame's <see cref="PortInput"/> from touch / gamepad state and applies it (call on the emulation thread, inside EmuLock).</summary>
    void ApplyHostInput()
    {
        if (NesActive) { Nes.ApplyInput(Movies.Process(Lua.BeforeFrame(FillSampler()))); return; }
        Nes.Watch.ApplyTo(_core, Netplay != null || Hardcore); // RAM search freezes (the NES applies its own)
        Nes.Cheats.ApplyTo(_core, Netplay != null || Hardcore); // cheat codes: RAM writes, ROM codes on the core (off in netplay / hardcore)
        ApplyCoreInput(Movies.Process(Lua.BeforeFrame(ForCore(FillSampler())))); // scripts run on every system
    }

    /// <summary>Players 3-8 on a multitap (the core's layout says where: DeviceSampler.Fill), their bits within <paramref name="mask"/>.</summary>
    void MultitapPorts(uint mask)
    {
        Span<int> pads = [_input.Pad3, _input.Pad4, Volatile.Read(ref _input.MorePads[0]), Volatile.Read(ref _input.MorePads[1]),
            Volatile.Read(ref _input.MorePads[2]), Volatile.Read(ref _input.MorePads[3])];
        Devices.SetMultitapPads(_core.Input, pads, mask);
    }

    PortInput FillSampler()
    {
        var s = Sampler;
        s.FamilyKeyboard = FamilyKeyboardPlugged; // the key bytes come from the on-screen / physical keyboard (MainActivity.FamilyBasic.cs)
        s.MahjongPlugged = false; // the NES's own frame sets it below
        s.PanelPlugged = NesActive && Nes.Vs != null; // a Vs. System's coin door: frame byte 12 (the coins go through the input)
        s.WidePads = PceActive;
        if (N64Active) { FillN64(s); return s.Sample(); } // EmulatorHost.Nintendo64.cs
        s.Ps1Pads = _core is Ps1Core.Playstation;
        if (s.Ps1Pads)
        {
            // the PlayStation's pads (17 bits: InputSettings.ActionBit) and sticks (InputSampler.Ps1Pads; ForCore)
            s.Pad1 = _input.Combined & 0x1FFFF; s.Pad2 = _input.Pad2 & 0x1FFFF; s.Pad3 = _input.Sticks1; s.Pad4 = _input.Sticks2;
            MultitapPorts(InputSampler.Ps1MultitapMask); // pads 3-8 as buttons (the Analog bit 16 is for pads 1 and 2)
            return s.Sample();
        }
        if (PceActive)
        {
            // the PC Engine's 16-bit pads, players 1-4 (InputSampler.WidePads; ForCore)
            s.Pad1 = _input.Combined; s.Pad2 = _input.Pad2; s.Pad3 = _input.Pad3; s.Pad4 = _input.Pad4;
            return s.Sample();
        }
        if (_core.System is ConsoleSystem.SuperNes or ConsoleSystem.GameBoyAdvance or ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X or ConsoleSystem.SegaCd or ConsoleSystem.VirtualBoy or ConsoleSystem.PlayStation or ConsoleSystem.Saturn)
        {
            // the core's own frame bytes (ForCore): Super NES and Mega Drive pads 1-2 in bytes 0-1 / 2-3, the GBA's and the Virtual
            // Boy's pad in bytes 0-1
            int p1 = _input.Combined, p2 = SnesActive || MdActive || _core is Ps1Core.Playstation || SaturnActive ? _input.Pad2 : 0;
            s.Pad1 = p1 & 0xFF; s.Pad2 = (p1 >> 8) & 0xFF; s.Pad3 = p2 & 0xFF; s.Pad4 = (p2 >> 8) & 0xFF;
            s.Turbo = 0; s.Mic = false; s.PowerPad = 0;
            MultitapPorts(uint.MaxValue);
            return s.Sample();
        }
        s.Pad1 = _input.Combined & 0xFF; s.Pad2 = _input.Pad2; s.Pad3 = _input.Pad3; s.Pad4 = _input.Pad4;
        s.MahjongPlugged = Nes.InputConfig.Expansion == ExpansionDevice.JissenMahjong;
        s.Mahjong = _input.Mahjong;
        s.Turbo = _input.Turbo;
        s.Mic = _input.Mic || _input.PadMic || PhoneShaken; // the Pokémon Mini reads the microphone flag as its shake (PmCore.PmNesPad)
        s.PowerPad = _input.PowerPad;
        // Arkanoid: finger position wins; otherwise the pad's left/right nudge the paddle and A/B press the button.
        int pt = Interlocked.Exchange(ref _input.PaddleTouch, -1);
        int pad = _input.Combined;
        if (pt >= 0) _padPaddle = pt;
        else
        {
            if ((pad & Controller.Left) != 0) _padPaddle = Math.Max(0, _padPaddle - 5);
            if ((pad & Controller.Right) != 0) _padPaddle = Math.Min(255, _padPaddle + 5);
        }
        s.Paddle = _padPaddle;
        s.PaddleButton = _input.PaddleButtonTouch || (pad & (Controller.A | Controller.B)) != 0;
        return s.Sample();
    }

    /// <summary>
    /// Frameskip decision (emulation thread). Emulation always runs every frame; skipping only saves the
    /// pixel conversion, Bitmap upload and the (vsync-blocking) LockHardwareCanvas/UnlockCanvasAndPost round trip.
    /// </summary>
    bool ShouldPresent(long now, long next, long freq, bool ff)
    {
        int fs = FrameSkip;
        bool p;
        if (ff) p = now - _lastPresent >= (long)(freq * 0.9 / Math.Max(30f, DisplayRefreshHz)) && (fs < 0 || _skipRun >= fs); // present is display-rate bound: cap at the refresh rate
        else if (fs >= 0) p = _skipRun >= fs;
        else p = _skipRun >= 3 || now <= next + (long)(freq / GameFps); // behind by >1 frame: skip
        if (p) { _skipRun = 0; _lastPresent = now; } else { _skipRun++; FramesSkipped++; }
        return p;
    }

    // ---------------------------------------------------------------- main loop
    void Loop()
    {
        try { Android.OS.Process.SetThreadPriority(Android.OS.ThreadPriority.Display); } catch { }
        var sw = Stopwatch.StartNew();
        long freq = Stopwatch.Frequency;
        long next = sw.ElapsedTicks, fpsStart = next;
        int fpsCount = 0;
        bool wasRunning = false;

        while (!_quit)
        {
            _loopTick++; // one keyboard / media tail per frame (EmulatorHost.Keyboard.cs)
            GlServiceRelease();
            // a debugger stop (breakpoint / step) idles the loop exactly like a pause; the debug screen resumes it
            bool running = _core.IsLoaded && !_netHold && !UserPaused && !LifecyclePaused && !(MenuPaused && Netplay == null) && NesDebugger is not { Broken: true };
            UpdatePmRumble(running); // the Pokémon Mini's motor on the vibrator (EmulatorHost.PokemonMini.cs)
            UpdateN64(running); // the Rumble Pak likewise (EmulatorHost.Nintendo64.cs)
            if (!running)
            {
                if (wasRunning) { AudioPause(); wasRunning = false; _speedAudio?.ResetMeasure(); _input.ReleaseLocks(); } // a pause releases locked fast-forward / rewind
                _slowArmed = false;
                if (_alertShown && !AlertLit) _redraw = true; // paused on a frame with the slowdown mark: take it off once it expires
                if (_redraw && !LifecyclePaused) { _redraw = false; Present(); }
                _saves.Flush(); // saves staged by a pause or a close are written while idle too
                Thread.Sleep(16);
                next = sw.ElapsedTicks; fpsStart = next; fpsCount = 0;
                continue;
            }
            if (!wasRunning) { EnsureAudio(); if (_track != null && _framesWritten == 0) PrimeAudio(); wasRunning = true; next = sw.ElapsedTicks; }

            int n, ch = 1;
            var np = Netplay;
            bool hardcore = Hardcore;
            ReleaseUnavailableLocks(np != null, hardcore); // EmulatorHost.Slowdown.cs
            bool ff = np == null && _input.FastForwardHeld, present;
            // fast-forward held while rewinding scrubs (more snapshots per frame, EmulatorHost.Rewind.cs) at the normal pace
            _rewindScrub = ff && np == null && RewindHeldNow();
            if (_rewindScrub) ff = false;
            int speed = np != null ? np.SpeedPercent : ff ? FastForwardPercent : SpeedPercent; // 0 = unlimited; netplay: the session speed, the same on every peer
            if (hardcore && np == null && speed is > 0 and < 100) speed = 100; // RetroAchievements hardcore: no slow motion (fast-forward is fine; netplay refuses < 100%)
            Nes.Cheats.Blocked = hardcore;
            ChoosePacing(speed, ff, np != null, Stopwatch.GetTimestamp()); // vsync-locked or timer pacing (EmulatorHost.Pacing.cs)
            bool frameDone = true;
            PortInput netIn = default;
            long tEmu = Stopwatch.GetTimestamp(); // frame timing readout (EmulatorHost.FrameTiming.cs)
            if (np != null)
            {
                // netplay: predicts / rolls back as needed (takes the emulation lock itself); stalls when too far ahead of the others
                var st = np.BeginFrame(ForCore(FillSampler()), out netIn);
                if (st == NetStep.Closed) { DisconnectNetplay(); continue; }
                if (st == NetStep.Stall) { next = sw.ElapsedTicks; continue; }
            }
            try
            {
                lock (EmuLock)
                {
                    if (np != null && Netplay != np) continue; // disconnected meanwhile
                    // Rewind is suspended while a debugger is attached (its re-render would hit breakpoints) and during movies / netplay.
                    if (NesDebugger == null && CpuDebug == null && np == null && !Movies.Active && !MusicMode && RewindTick())
                    {
                        // the rewind sound: this frame's samples reversed, by frame so left stays left (EmulatorHost.Rewind.cs)
                        n = AudioFrames.Read(_core, _sampleBuf, out ch);
                        if (!_wasRewindAudio) _speedAudio!.Reset(); // the forward stream ends here
                        AudioFrames.Reverse(_sampleBuf, n, ch);
                        present = true; _wasRewindAudio = true;
                    }
                    else
                    {
                        if (np != null) ApplyCoreInput(netIn); else ApplyHostInput();
                        frameDone = RunHostFrame(np != null, speed); // real frame + run-ahead (EmulatorHost.RunAhead.cs)
                        if (frameDone) { if (np == null) Movies.AfterFrame(_core); Lua.AfterFrame(); FramesRun++; AchievementsFrame(); NsfTick(); DebugToolsFrame(); } // EmulatorHost.Strict.cs: hardcore or netplay closes the debugger // movie lag log (TAS), as on desktop
                        if (frameDone && np == null) AutoSaveTick(); // periodic autosave (EmulatorHost.Close.cs)
                        if (np != null) np.EndFrame();
                        else if (frameDone && !Movies.Active && !MusicMode) RewindCapture();
                        FdsTick();
                        n = AudioFrames.Read(_core, _sampleBuf, out ch); // frames: mono, or left/right pairs from a stereo console
                        if (frameDone) RecordVideoFrame(n, ch); // the console's own samples, before speed / latency processing (EmulatorHost.Video.cs)
                        present = !MusicMode && (!frameDone || (_pacer.Locked ? ShowLocked() : ShouldPresent(sw.ElapsedTicks, next, freq, ff || speed == 0 || speed > 100))); // NSF: the player screen covers the picture. Above 100%: show at most one frame per refresh (the display cannot take more; waiting on it would cap the speed)
                    }
                    if (present) ConvertFrame(); // frameskip: skipped frames cost neither the conversion nor the Present
                    else if (frameDone && NesActive) FeedAnaglyph(); // a skipped NES frame still reaches the 3-D detector (EmulatorHost.Stereo.cs)
                }
            }
            catch (PluginFaultException ex)
            {
                StopFaultedPlugin(ex.Message); // a plugin platform failed: its game stops, the app carries on (EmulatorHost.Plugins.cs)
                continue;
            }
            catch (Exception ex)
            {
                UserPaused = true;
                Error?.Invoke("Emulation error: " + ex.Message);
                continue;
            }
            // Audio: samples go through the time stretcher at the actual emulation speed (pitch preserved). Without
            // pitch correction non-1x speeds are muted (the track runs dry) and a silent cushion is re-primed on return.
            bool audible = speed == 100 || _pitchCorrect || np != null; // netplay at its session speed: always pitch-kept
            if (audible)
            {
                if (_audioMuted) PrimeAudio();
                if (_wasRewindAudio && !IsRewinding) { _speedAudio!.Reset(); _wasRewindAudio = false; } // back to forward play
                if (n > 0)
                {
                    if (!StereoAudio) ch = AudioFrames.FoldToMono(_sampleBuf, n, ch); // "Mono" setting: one speaker
                    _speedAudio!.Channels = ch; // a change (another console, the Mono setting) starts the stream over
                    // a 50 Hz game paced at 60 Hz: tempo x1.2018, stretched even without pitch correction (EmulatorHost.Pacing.cs)
                    double tempo = speed == 0 ? _speedAudio!.MeasureSpeed(sw.ElapsedTicks, freq, ConsoleFps) : AudioTempo(speed);
                    var o = _speedAudio!.Process(_sampleBuf, n, tempo, out int m, np != null || (speed == 100 && Pal60Active));
                    o = ResampleForRate(o, m, ch, out m); // dynamic rate control (EmulatorHost.Pacing.cs)
                    AudioWrite(o, m, ch);
                }
            }
            _audioMuted = !audible;
            _wasFf = ff;
            BatteryTick();
            _redraw = false;
            long tPresent = Stopwatch.GetTimestamp();
            _swapStart = _swapEnd = 0;
            if (present) Present();
            Timing.Add(tPresent - tEmu, present, tPresent, _swapStart, _swapEnd, Stopwatch.GetTimestamp());
            if (!frameDone) { _redraw = true; next = sw.ElapsedTicks; continue; } // stopped mid-frame by the debugger

            fpsCount++;
            long t = sw.ElapsedTicks;
            if (t - fpsStart >= freq) { Fps = fpsCount * (float)freq / (t - fpsStart); fpsCount = 0; fpsStart = t; }

            // ---- pacing: vsync-locked frames wait for their vblank (EmulatorHost.Pacing.cs); otherwise the timer below
            // the slowdown indicator watches frames paced to real time (or slower), from the second one on (EmulatorHost.Slowdown.cs)
            bool watch = WatchSlowdown(ff, speed);
            if (_pacer.Locked)
            {
                if (WaitVsync(watch)) { next = sw.ElapsedTicks; continue; }
                watch = _slowArmed = false; // Choreographer stopped delivering: the wait is not a slowdown
            }
            double ft = freq / GameFps; // the paced rate: 60.0988 for a 50 Hz game with "Run 50 Hz games at 60 Hz"
            if (speed <= 0) { next = sw.ElapsedTicks; continue; } // unlimited: no pacing
            ft /= speed / 100.0;
            if (np != null) ft *= np.FrameTimeScale; // rollback netplay time sync: the side that runs ahead slows down slightly
            if (_track != null && !IsRewinding && audible)
            {
                // nudge by audio queue fill: +-2% max
                double err = (AudioQueued() - _targetSamples) / (double)_targetSamples;
                ft *= 1.0 + Math.Clamp(err * 0.02, -0.02, 0.02);
            }
            next += (long)ft;
            long now = sw.ElapsedTicks;
            if (now > next + freq / 10)
            {
                if (watch) Slowdown.Dropped((now - next) * 1000.0 / freq, Stopwatch.GetTimestamp()); // too far behind: restart the schedule
                next = now;
                continue;
            }
            if (watch) { if (now - next > (long)ft) Slowdown.Late(Stopwatch.GetTimestamp()); else Slowdown.OnTime(); } // more than a frame behind: caught up back to back
            while (!_quit)
            {
                long rem = next - sw.ElapsedTicks;
                if (rem <= 0) break;
                if (rem > freq / 500) Thread.Sleep(1); else Thread.SpinWait(50);
            }
        }
        AudioPause();
        GlShutdown();
    }
}
