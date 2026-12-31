using System.Diagnostics;
using System.Runtime.InteropServices;
using NesCore;
using NesCore.Audio;
using NesCore.Systems;

namespace NesEmu;

/// <summary>Owns the consoles (the NES, the Game Boy, the Super NES and the Game Boy Advance; <see cref="Core"/> is the running one), the emulation thread, frame
/// pacing, audio and input.</summary>
public sealed partial class EmulatorHost : IDisposable
{
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

    public const double NtscFps = NesCore.Pacing.HostRate.NtscFps, PalFps = NesCore.Pacing.HostRate.PalFps;

    public readonly Nes Nes = new();
    /// <summary>Held around RunFrame and around every UI mutation of emulator state.</summary>
    public readonly object EmuLock = new();
    public readonly object FrontLock = new();
    /// <summary>Last completed frame, 0x00RRGGBB ints (copy under FrontLock).</summary>
    public readonly int[] Front = new int[Ppu.Width * Ppu.Height];

    public volatile bool Paused;
    /// <summary>Speed percent; 0 = unlimited.</summary>
    public volatile int SpeedPercent = 100;
    public long FramesRun;
    public double Fps;
    public string? RomPath { get; private set; }
    /// <summary>Patch explicitly applied to <see cref="RomPath"/> (a remembered ROM + patch combination); null = none
    /// (a same-named .ips next to the ROM or a patch inside its zip is part of the ROM itself and does not count).</summary>
    public string? PatchPath { get; private set; }
    /// <summary>Game identity used to name its files (battery save, save states, cheats, RAM watch, FDS disk save, screenshots):
    /// the ROM file name, or "rom + patch" for a patched game so it never shares saves with the unpatched ROM.</summary>
    public string RomName => RomPath == null ? "" : RomNameFor(RomPath, PatchPath);
    public static string RomNameFor(string rom, string? patch) => patch == null ? Path.GetFileNameWithoutExtension(rom) : NesCore.Library.PatchedGame.SaveName(rom, patch);
    public volatile bool IsFastForwarding;
    /// <summary>Fast-forward speed percent (0 = unlimited) used while Tab is held or fast-forward is toggled on.</summary>
    public volatile int FastForwardPercent;
    /// <summary>Toggled fast-forward (backquote key / menu).</summary>
    public volatile bool FastForwardLocked;
    /// <summary>Frames to skip presenting between presented frames (0-9); -1 = auto (skip when behind schedule).</summary>
    public volatile int FrameSkip;
    /// <summary>Frames whose blit/present was skipped (diagnostics).</summary>
    public long FramesSkipped;

    public event Action? FrameReady;
    public event Action<string>? Error;

    readonly Input _input;
    /// <summary>Keyboard / controller input and its bindings (the devices start on the UI thread, see MainForm.InitInput).</summary>
    public Input Input => _input;
    /// <summary>Live host input (keyboard/gamepad poll + mouse); one <see cref="PortInput"/> is sampled per emulated frame.</summary>
    public readonly InputSampler Sampler = new();
    /// <summary>Mouse button state for the Arkanoid button (set by the display control).</summary>
    public volatile bool MouseButton;
    IHostAudio? _audio;
    SpeedAudio _speedAudio;
    volatile bool _audioResetReq;
    /// <summary>Keep the original pitch at fast-forward / slow motion (time-stretched audio); off = muted at non-1x speeds.</summary>
    public bool PitchCorrectAudio { get => _speedAudio.PitchCorrect; set => _speedAudio.PitchCorrect = value; }
    /// <summary>"Sound: Stereo" (default) plays a stereo console's left and right as they are; off ("Mono", for one speaker) mixes
    /// them to the middle. Recordings keep the console's own channels either way. Written by the UI thread, read per frame.</summary>
    public volatile bool StereoAudio = true;
    /// <summary>Master volume, 0-100% (NesCore.Audio.MasterVolume): the gain on the samples going to the sound device only, never
    /// on recordings, states or movies. Written by the UI thread, read per sound batch.</summary>
    public volatile int Volume = MasterVolume.Max;
    /// <summary>Mute: silence at the sound device, the volume kept. Written by the UI thread, read per sound batch.</summary>
    public volatile bool Muted;

    /// <summary>The sound frames just read into <see cref="_sampleBuf"/> as they will be played: folded to mono when
    /// <see cref="StereoAudio"/> is off (after the recording took its copy). Returns the channels.</summary>
    int PlaybackChannels(int frames, int channels) => StereoAudio ? channels : AudioFrames.FoldToMono(_sampleBuf, frames, channels);
    /// <summary>Flushes the device queue and (on the emulation thread) the time stretcher.</summary>
    void ClearAudio() { _audio?.Clear(); _audioResetReq = true; }
    Thread? _thread;
    bool _timerPeriod; // timeBeginPeriod(1) succeeded and must be matched
    volatile bool _quit;
    int _stepReq, _skipRun;
    readonly float[] _sampleBuf = new float[16384]; // one frame's sound: mono samples or interleaved left/right frames

    /// <summary>A host reading the keyboard and controllers of <paramref name="platform"/>.</summary>
    public EmulatorHost(IHostPlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        _platform = platform;
        _saves = new NesCore.Sync.StagedSaves(m => Notice?.Invoke(m));
        _input = new Input(platform) { DeviceSink = Devices };
        Webcam = platform.CreateCamera(PocketCameraSize.Width, PocketCameraSize.Height);
        _core = Nes; _speedAudio = new SpeedAudio(Nes.Apu.SampleRate); Lua = new NesCore.Scripting.LuaHost(Nes, new LuaEnv(this));
    }

    /// <summary>The operating system and window toolkit the host runs on.</summary>
    readonly IHostPlatform _platform;

    public bool IsLoaded => _core.IsLoaded;

    public void Start()
    {
        JitWarmup.Start();
        _timerPeriod = OperatingSystem.IsWindows() && timeBeginPeriod(1) == 0; // 1 ms Sleep granularity for the non-exact pacing paths (Windows)
        try { _audio = _platform.OpenAudio(Nes.Apu.SampleRate); } catch { _audio = null; }
        if (_audio != null && _audio.SampleRate != Nes.Apu.SampleRate)
        {
            // WASAPI runs at the device mix rate: emulate at that rate so nothing resamples
            Nes.Apu.SampleRate = _audio.SampleRate;
            Gb.SampleRate = Snes.SampleRate = Gba.SampleRate = Sms.SampleRate = Md.SampleRate = Vb.SampleRate = Pm.SampleRate = Gw.SampleRate = _audio.SampleRate;
            _speedAudio = new SpeedAudio(_audio.SampleRate) { PitchCorrect = _speedAudio.PitchCorrect };
        }
        Debug.WriteLine("Audio: " + (_audio?.Info ?? "none"));
        InitMovies();
        _thread = new Thread(() => RunInMmcss(Loop)) { IsBackground = true, Name = "Emulation", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Battery save file of a game identity (<see cref="RomName"/>).</summary>
    public static string SavePathFor(string romName) => Path.Combine(Settings.SaveDir, romName + ".sav");

    /// <summary>Stages the running game's battery save (and disk, overlays): the writes happen in <see cref="NesCore.Sync.StagedSaves.Flush"/>,
    /// after EmuLock is let go. Call under EmuLock.</summary>
    void SaveBattery()
    {
        try
        {
            if (!NesActive) { SaveCartBattery(); return; }
            SaveDisk();
            var cart = Nes.Cart;
            if (cart == null || !cart.HasBattery || RomPath == null) return;
            var ram = (byte[])cart.Mapper.SaveRam.Clone(); // the file's bytes: the emulation keeps running on SaveRam
            _saves.Stage(SavePathFor(RomName), ram);
            _lastSaved = ram;
        }
        catch (PluginFaultException ex)
        {
            // a plugin's save RAM failed: its game stops, as on any other fault, instead of the failure reaching the emulation thread or the UI
            // (under EmuLock here: the notice waits for RaiseFaultNotice, which the caller runs after the lock)
            StopFaultedPluginLocked(ex.Message); // EmulatorHost.Plugins.cs
        }
    }

    string? StatePath(int slot) => RomPath == null ? null : Path.Combine(Settings.SaveDir, RomName + ".ss" + slot);
    public bool HasState(int slot) { var p = StatePath(slot); return p != null && File.Exists(p); }
    /// <summary>When a slot was saved (local time), or null if it is empty.</summary>
    public DateTime? StateTime(int slot) { var p = StatePath(slot); try { return p != null && File.Exists(p) ? File.GetLastWriteTime(p) : null; } catch { return null; } }
    /// <summary>The slot's thumbnail PNG (NesCore.StateThumbnail), or null if there is none.</summary>
    public string? StateThumbnailPath(int slot) { var p = StatePath(slot); return p != null && File.Exists(StateThumbnail.PathFor(p)) ? StateThumbnail.PathFor(p) : null; }

    /// <summary>Writes a save state to slot 0-9 (between frames, under EmuLock).</summary>
    public void SaveState(int slot)
    {
        lock (EmuLock)
        {
            var path = StatePath(slot);
            if (!_core.IsLoaded || path == null) throw new InvalidOperationException("No ROM loaded");
            if (Netplay != null) throw new InvalidOperationException("Save states are not available during netplay");
            var data = StateFileBytes(_core.SaveState()); // with the rewind history when that setting is on (EmulatorHost.Rewind.cs)
            Directory.CreateDirectory(Settings.SaveDir);
            NesCore.Sync.SaveSync.WriteAtomic(path, data);
            var marker = Movies.Marker(); // movie position, so loading this state during the movie can rerecord
            if (marker != null) File.WriteAllBytes(path + ".mv", marker); else if (File.Exists(path + ".mv")) File.Delete(path + ".mv");
            StateThumbnail.Write(path, _core.FrameBuffer, _core.FrameWidth, _core.FrameHeight); // slot picker thumbnail (same sidecar format as the Android app)
            Lua.NotifyStateSaved(slot); // script callbacks (Mesen stateSaved, BizHawk onsavestate, FCEUX registersave)
        }
    }

    /// <summary>Loads a save state from slot 0-9. Throws FileNotFoundException if the slot is empty, InvalidDataException if it does not fit.</summary>
    public void LoadState(int slot)
    {
        var path = StatePath(slot);
        if (!_core.IsLoaded || path == null) throw new InvalidOperationException("No ROM loaded");
        LoadStateFile(path, slot);
    }

    /// <summary>Loads a state file of the running game: a numbered slot, or an auto state (<paramref name="slot"/> -1, which
    /// Lua's state callbacks are not told about).</summary>
    void LoadStateFile(string path, int slot)
    {
        lock (EmuLock) if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
        if (!File.Exists(path)) throw new FileNotFoundException(slot >= 0 ? "Slot " + slot + " is empty" : "There is no auto state");
        // read off the emulation lock; a file with the rewind-history section (NesCore.StateHistoryChunk) splits into the state and it
        StateHistoryChunk.Split(File.ReadAllBytes(path), out byte[] data, out var history, out int historyVersion);
        var marker = ReadMarker(path);
        // a music state whose track's file is not open yet (after a restart, or a track not played since): the file opens here, on this
        // thread and off the lock, and the load runs again; twice at most, then the core refuses the state with its message
        for (int attempt = 0; ; attempt++)
        {
            (NesCore.Music.MusicPlayer Player, string Path)? open = null;
            lock (EmuLock)
            {
                if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
                if (Netplay != null) throw new InvalidOperationException("Save states are not available during netplay");
                if (Tas != null) throw new InvalidOperationException("Save states cannot be loaded in the TAS editor (use its branches)");
                if (HardcoreBlocks("Loading save states")) throw new InvalidOperationException("Loading save states is disabled in RetroAchievements hardcore mode");
                var why = Movies.ValidateLoad(marker);
                if (why != null) throw new InvalidOperationException(why);
                open = attempt < 2 && MusicActive ? Music.StateFileToOpen(data) : null;
                if (open == null)
                {
                    uint? bios = (_core as IBiosCore)?.BiosId;
                    ResumeCpuDebugLocked(); // EmulatorHost.CpuDebug.cs: a stopped instruction starts again from the loaded state
                    _core.LoadState(data);
                    StrictAfterStateLoad(); // EmulatorHost.Strict.cs: what the state's RAM held before is not known
                    if (BiosIds.SwitchNote(_core, bios) is { } note) Notice?.Invoke(note); // made with the other GBA / FDS BIOS
                    Movies.CommitLoad(marker);
                    LoadStateHistory(history, historyVersion); // the history the file brought, or none (EmulatorHost.Rewind.cs)
                    Achievements?.OnStateLoaded(); // softcore: hit counts restart on the loaded timeline
                    lock (FrontLock) { HdValid = false; CopyCoreFrame(); }
                    if (slot >= 0) Lua.NotifyStateLoaded(slot); // script callbacks (Mesen stateLoaded, BizHawk onloadstate, FCEUX registerload)
                }
            }
            if (open is not { } need) break;
            need.Player.OpenAhead(need.Path); // the music file, off the lock; the next round loads the state
        }
        ClearAudio();
    }

    /// <summary>Loads a ROM, optionally with an explicit IPS / UPS / BPS patch (a separate game identity, see <see cref="RomName"/>).
    /// Throws on failure, including a patch that does not fit the ROM; the running game is untouched in that case.
    /// <paramref name="asSystem"/>: the console to run it on instead of the one <see cref="RomFiles.Detect(string)"/> says (the open
    /// dialog's Game &amp; Watch filter: its .bin dumps carry no header).</summary>
    public void LoadRom(string path, string? patchPath = null, ConsoleSystem? asSystem = null)
    {
        try { LoadRomFile(path, patchPath, asSystem); }
        finally { RaiseFaultNotice(); } // a save fault the load's pre-save recorded is raised even when the load throws
    }

    void LoadRomFile(string path, string? patchPath, ConsoleSystem? asSystem)
    {
        var system = asSystem ?? RomFiles.Detect(path);
        if (Platforms.Find(system) is { IsBuiltIn: false } plugin) { LoadPluginGame(plugin, path, patchPath); return; } // EmulatorHost.Plugins.cs
        if (system != ConsoleSystem.Nes) { LoadCartridgeGame(system, path, patchPath); return; } // EmulatorHost.System.cs
        Cartridge cart;
        lock (EmuLock)
            cart = patchPath == null ? Cartridge.Load(Nes, path)
                : Cartridge.Load(Nes, File.ReadAllBytes(path), path, File.ReadAllBytes(patchPath), Path.GetFileName(patchPath));
        cart = PrepareHdPack(cart, path, patchPath, out var hdPack); // EmulatorHost.HdPack.cs (may apply the pack's patch)
        InstallCartridge(cart, hdPack, path, patchPath, null);
    }

    /// <summary>Puts a loaded cartridge in (the second half of <see cref="LoadRom"/>). <paramref name="path"/> null with
    /// <paramref name="ephemeralName"/>: a game from a netplay host that lives for the session only (no file is read or written for it).</summary>
    void InstallCartridge(Cartridge cart, NesCore.HdPacks.HdPack? hdPack, string? path, string? patchPath, string? ephemeralName)
    {
        LeavingGame(); // the "on close" auto state of the game being replaced (EmulatorHost.Close.cs)
        EndVideo("The game changed"); // a recording is of one game (EmulatorHost.Video.cs)
        DisconnectNetplay();
        lock (EmuLock)
        {
            StopMovieLocked();
            Tas?.Stop(_core); Tas = null;
            Lua.GameLoading(NesCore.Systems.ConsoleSystem.Nes); // a running script carries on with another NES game
            SaveBattery();
            if (!NesActive) LeaveCartCore();
            ApplyRevisionsForLoad(cart);
            StopNesRecordingLocked(); // Record HD pack is of one game (EmulatorHost.HdTiles.cs)
            AttachHdPackLocked(null);
            Nes.LoadCartridge(cart);
            AttachHdPackLocked(hdPack);
            NsfAfterLoad(cart);
            ResetRewind();
            RomPath = path;
            PatchPath = patchPath;
            EphemeralName = ephemeralName; // EmulatorHost.NetplayGame.cs
            PatchStatus = cart.PatchedWith != null ? "Patched with " + cart.PatchedWith : cart.PatchWarning != null ? "Patch not applied: " + cart.PatchWarning : null;
            if (HdPackStatus != null) PatchStatus = PatchStatus == null ? HdPackStatus : PatchStatus + "; " + HdPackStatus;
            LoadCheats();
            LoadWatch();
            FdsAfterLoad(cart);
            try
            {
                if (cart.HasBattery && path != null && _saves.Read(SavePathFor(RomName)) is { } data) // as staged, if a write is pending
                {
                    Array.Copy(data, cart.Mapper.SaveRam, Math.Min(data.Length, cart.Mapper.SaveRam.Length));
                }
            }
            catch { }
            SnapshotBattery();
            lock (FrontLock) Array.Clear(Front);
            Paused = false;
            Interlocked.Exchange(ref FramesRun, 0);
        }
        _saves.Flush(all: true); // the battery save staged above, written outside EmuLock (EmulatorHost.Battery.cs)
        RaiseFaultNotice();
        ClearAudio();
        if (ephemeralName == null) AchievementsRomLoaded(); // a game received over netplay is not looked up anywhere
        else Achievements?.UnloadGame();
    }

    public void SetInputConfig(InputConfig cfg) { lock (EmuLock) Nes.InputConfig = cfg; }
    public void Reset() { lock (EmuLock) if (_core.IsLoaded && ResetAllowed(false)) { ResumeCpuDebugLocked(); _core.Reset(); Achievements?.Reset(); Lua.NotifyReset(); } }
    public void PowerCycle() { lock (EmuLock) if (_core.IsLoaded && ResetAllowed(true)) { _core.PowerOn(); _strictTools?.PowerOn(); Achievements?.Reset(); Lua.NotifyReset(); } }
    /// <summary>Debugger / memory-editor write (refused in RetroAchievements hardcore mode).</summary>
    public void Poke(ushort addr, byte value) { if (HardcoreBlocks("Memory editing")) return; lock (EmuLock) if (_core.IsLoaded) _core.FindMemory(MemoryKind.Bus)?.Poke(addr, value); }
    public void StepFrame() { if (HardcoreBlocks("Frame advance")) return; Interlocked.Exchange(ref _stepReq, 1); }

    void Loop()
    {
        var sw = Stopwatch.StartNew();
        long freq = Stopwatch.Frequency;
        long next = sw.ElapsedTicks, fpsStart = next;
        int fpsCount = 0;
        long lastNotify = 0, lastPresent = 0;
        while (!_quit)
        {
            PollKeyboard(); // EmulatorHost.Keyboard.cs
            BlockExtraTime(); // "Reduce slowdown" rules, before TAS seeks too (EmulatorHost.ReduceSlowdown.cs)
            if (TasSeekTick()) { _audio?.Pump(); next = sw.ElapsedTicks; continue; } // TAS editor seek: emulation only (EmulatorHost.Tas.cs)
            bool step = Interlocked.Exchange(ref _stepReq, 0) != 0;
            if (Tas is { } tasEnd && tasEnd.WillStop) { if (!Paused) { Paused = true; Notice?.Invoke("TAS editor: end of the input log (turn recording on to extend it)"); } step = false; }
            UpdatePmRumble(); // the Pokémon Mini's motor on the controller: off while paused or after another game (EmulatorHost.PokemonMini.cs)
            UpdateN64Rumble(); // the Rumble Paks' motors on the players' controllers likewise (EmulatorHost.Nintendo64.cs)
            if (!_core.IsLoaded || _netHold || ((Paused || NesDebugger is { Broken: true }) && !step))
            {
                _audio?.Pump();
                _speedAudio.ResetMeasure();
                IdlePacing(); // GPU view: redraw after a resize / option change while paused
                _saves.Flush(); // saves staged by a close or a game swap are written while idle too
                Thread.Sleep(5);
                next = sw.ElapsedTicks; fpsStart = next; fpsCount = 0;
                continue;
            }
            var np = Netplay;
            bool ff = np == null && (_input.FastForwardHeld || FastForwardLocked);
            // fast-forward held while rewinding scrubs (more snapshots per frame, EmulatorHost.Rewind.cs) at the normal pace
            _rewindScrub = ff && np == null && RewindHeldNow();
            if (_rewindScrub) ff = false;
            IsFastForwarding = ff;
            int speed = np != null ? np.SpeedPercent : ff ? FastForwardPercent : SpeedPercent; // netplay: the session speed, the same on every peer
            bool hardcore = Hardcore;
            if (hardcore && np == null && speed is > 0 and < 100) speed = 100; // RetroAchievements hardcore: no slow motion (fast-forward is allowed; netplay refuses < 100%)
            Nes.Cheats.Blocked = hardcore;
            ChoosePacing(speed, ff, np != null, step, sw.ElapsedTicks); // vsync-locked or timer pacing for this frame (EmulatorHost.Pacing.cs)
            bool frameDone = true;
            PortInput netInput = default;
            if (np != null)
            {
                // netplay: predicts / rolls back as needed (takes the emulation lock itself); stalls when too far ahead of the others
                _input.Apply(Sampler, Nes.InputConfig, MouseButton, ConsoleSystems.InputFamily(_core.System));
                _input.ApplyPanel(Sampler, NesActive && Nes.Vs != null);
                var st = np.BeginFrame(ForCore(Sampler.Sample()), out netInput);
                if (st == NetStep.Closed) { DisconnectNetplay(); continue; }
                if (st == NetStep.Stall) { _audio?.Pump(); next = sw.ElapsedTicks; continue; }
            }
            try
            {
                _input.Apply(Sampler, Nes.InputConfig, MouseButton, ConsoleSystems.InputFamily(_core.System));
                _input.ApplyPanel(Sampler, NesActive && Nes.Vs != null);
                lock (EmuLock)
                {
                    // Rewind is suspended while the debugger is attached (its re-render would hit breakpoints) and during movies / netplay.
                    var tas = np == null ? Tas : null;
                    if (NesDebugger != null || CpuDebug != null || np != null || Movies.Active || tas != null || MusicMode || !RewindTick())
                    {
                        if (np != null && Netplay != np) continue; // disconnected meanwhile: drop this frame
                        var luaIn = Lua.BeforeFrame(ForCore(ApplyAuto(Sampler.Sample()))); // autofire/autohold, script callbacks + joypad.set (ignored while a movie plays)
                        PortInput applied;
                        if (np != null) applied = netInput;
                        else if (tas != null) { if (!tas.NextInput(_core, luaIn, out applied)) continue; } // TAS editor: input log (+ recording)
                        else applied = Movies.Process(luaIn);
                        if (!NesActive)
                        {
                            Nes.Watch.ApplyTo(_core, np != null || hardcore); // RAM search freezes (the NES applies its own)
                            Nes.Cheats.ApplyTo(_core, np != null || hardcore); // cheat codes: RAM writes, ROM codes on the core (off in netplay / hardcore)
                        }
                        ApplyCoreInput(applied);
                        frameDone = RunHostFrame(np != null, speed); // real frame + run-ahead (EmulatorHost.RunAhead.cs)
                        if (frameDone)
                        {
                            if (tas != null) tas.AfterFrame(_core); else if (np == null) Movies.AfterFrame(_core); // lag log, greenzone
                            Lua.AfterFrame();
                            // RetroAchievements: real frames only (run-ahead's speculative frames were rolled back above)
                            AchievementsFrame(tas != null || Movies.Mode == MovieMode.Playing);
                            EnforceDebugMutes(); // EmulatorHost.DebugMutes.cs: hardcore or netplay clears the viewers' mutes
                            EnforceCpuDebug(); // EmulatorHost.CpuDebug.cs: and closes the processor debugger
                            DebugServerFrame(); // EmulatorHost.DebugServer.cs: strict mode's frame checks; hardcore or netplay stops the IDE servers
                            if (Nsf != null) { Nsf.Update(); if (Nsf.Stopped) Paused = true; } // NSF player: fade, end of track, auto-advance
                            else if (MusicActive && Music.Player.Stopped) Paused = true; // the music player: the end of the list
                        }
                        if (frameDone && np == null) AutoSaveTick(); // periodic autosave (EmulatorHost.Close.cs)
                        if (np != null) np.EndFrame();
                        else if (frameDone && !Movies.Active && tas == null && !MusicMode) RewindCapture();
                        if (frameDone) FdsTick();
                        int n = AudioFrames.Read(_core, _sampleBuf, out int ch); // frames: mono, or left/right pairs from a stereo console
                        if (frameDone) RecordVideoFrame(n, ch); // the console's own samples, before speed / rate processing (EmulatorHost.Video.cs)
                        if (_audioResetReq) { _audioResetReq = false; _speedAudio.Reset(); _drcResampler.Reset(); }
                        if (n > 0 && !Paused && _audio != null)
                        {
                            ch = PlaybackChannels(n, ch);
                            _speedAudio.Channels = ch; // a change (another console, the Mono setting) starts the stream over
                            // tempo = actual emulation speed (unthrottled: measured); 1 passes straight through
                            // (a 50 Hz game paced at 60 Hz: times 1.2018, stretched even with pitch correction off; EmulatorHost.Pacing.cs)
                            double tempo = speed == 0 ? _speedAudio.MeasureSpeed(sw.ElapsedTicks, freq, ConsoleFps) : AudioTempo(speed);
                            var o = _speedAudio.Process(_sampleBuf, n, tempo, out int m, np != null || (speed == 100 && Pal60Active)); // netplay speed: always pitch-kept
                            if (m > 0) EnqueueAudio(o, m, ch); // dynamic rate control resampling (EmulatorHost.Pacing.cs)
                        }
                    }
                }
            }
            catch (PluginFaultException ex)
            {
                StopFaultedPlugin(ex.Message); // a plugin platform failed: its game stops, the app carries on (EmulatorHost.Plugins.cs)
                continue;
            }
            catch (Exception ex)
            {
                Paused = true;
                Error?.Invoke("Emulation error: " + ex.Message);
                continue;
            }
            // Frameskip: emulation always runs the whole frame; only the blit to Front (and the repaint request) is skipped.
            long tr = sw.ElapsedTicks;
            bool locked = _pacer.Locked && frameDone; // vsync-locked: every frame is shown, for exactly N vblanks
            bool present = !frameDone || step || IsRewinding || locked;
            if (!present)
            {
                int fs = FrameSkip;
                if (fs >= 0) present = _skipRun >= fs;
                else if (speed == 0) present = tr - lastPresent >= freq / 60;
                else present = _skipRun >= 9 || tr <= next + (long)(freq / (GameFps * speed / 100.0));
            }
            if (present)
            {
                _skipRun = 0; lastPresent = tr;
                if (!frameDone || !ComposeHd()) lock (FrontLock) HdValid = false; // HD pack picture (EmulatorHost.HdPack.cs)
                lock (FrontLock) CopyCoreFrame();
            }
            else { _skipRun++; Interlocked.Increment(ref FramesSkipped); }
            // ---- presentation + pacing (EmulatorHost.Pacing.cs) ----
            if (present && !MusicMode) // the NSF player view shows no game picture
            {
                // vsync-locked: present here and wait for the vblank below; otherwise the present thread shows it (EmulatorHost.Exact.cs)
                if (locked) PresentToDisplay(true);
                else PresentAsync(speed == 0 || speed > 100);
            }
            Stats?.Frame(Stopwatch.GetTimestamp() / (double)freq);
            if (!frameDone) { FrameReady?.Invoke(); continue; } // stopped mid-frame by the debugger
            Interlocked.Increment(ref FramesRun);
            BatteryTick();
            _audio?.Pump();
            long t = sw.ElapsedTicks;
            // Notify every presented frame. The cap only bounds fast-forward (receivers coalesce anyway); it must sit well above
            // 60.1 Hz, or frames 16.64 ms apart regularly fall under a 16.67 ms threshold and get dropped (visible judder).
            if (present && t - lastNotify >= freq / 240) { lastNotify = t; FrameReady?.Invoke(); }

            fpsCount++;
            if (t - fpsStart >= freq) { Fps = fpsCount * (double)freq / (t - fpsStart); fpsCount = 0; fpsStart = t; }

            CheckAudioGaps();
            if (locked && WaitVBlank(sw, freq)) { next = sw.ElapsedTicks; _audio?.Pump(); continue; } // the display paces
            if (speed == 0) { next = sw.ElapsedTicks; continue; }
            double ft = freq / (GameFps * speed / 100.0); // the paced rate: 60.0988 for a 50 Hz game with "Run 50 Hz games at 60 Hz"
            if (np != null) ft *= np.FrameTimeScale; // rollback netplay time sync: the side that runs ahead slows down slightly
            if (ExactSpeed(speed, ff, np != null))
            {
                // 100%: an absolute schedule, exactly the console's frame rate; the audio follows by resampling (EmulatorHost.Exact.cs)
                next = ExactNext(next, ft, sw, freq);
                _audio?.Pump();
                continue;
            }
            _catchingUp = false;
            if (speed != 0 && !IsRewinding && _audio is { Available: true } && (speed == 100 || np != null || _speedAudio.PitchCorrect))
            {
                // nudge by queue fill: target ~3 buffers; +-2% max
                double err = (_audio.QueuedSamples - _audio.TargetSamples) / (double)_audio.TargetSamples;
                ft *= 1.0 + Math.Clamp(err * 0.02, -0.02, 0.02);
            }
            next += (long)ft;
            long now = sw.ElapsedTicks;
            if (now > next + freq / 10) { next = now; continue; }
            while (true)
            {
                long rem = next - sw.ElapsedTicks;
                if (rem <= 0) break;
                if (rem > freq / 500) Thread.Sleep(1); else Thread.SpinWait(50);
            }
            _audio?.Pump();
        }
    }

    public void Dispose()
    {
        _quit = true;
        StopDebugServer(); // EmulatorHost.DebugServer.cs: a connected IDE is told the session ended
        StopGdbServer();
        CpuDebug?.Release(); // a console stopped at a breakpoint runs on, so the emulation thread can end
        // The loop finishes its frame and leaves; a frame stuck in a script or a debugger stop can take longer. Audio is only
        // released once the loop has stopped using it: if it is still running (process exit is near), the buffers are left
        // to the OS rather than freed under the loop's feet.
        bool stopped = _thread == null || _thread.Join(5000);
        SaveExitState(); // quitting writes the "on close" auto state (EmulatorHost.Close.cs); no notice: the window is going
        StopVideo(); // completes the file (EmulatorHost.Video.cs)
        Webcam.Dispose();
        StopPresentThread();
        DisconnectNetplay();
        lock (EmuLock) { StopMovieLocked(); SaveBattery(); AttachHdPackLocked(null); }
        RaiseFaultNotice();
        _saves.Flush(all: true);
        if (stopped) { StopPmRumble(); DisposePluginCores(); }
        if (stopped) _audio?.Dispose();
        if (_timerPeriod) { _timerPeriod = false; _ = timeEndPeriod(1); }
    }
}
