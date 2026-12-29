using NesCore;
using NesCore.Scripting;
using NesCore.Systems;
using NesCore.Tas;

namespace NesEmu;

// TAS tools on the emulation side: the TAS editor session (greenzone seeks run on the emulation thread), autofire / autohold,
// frame rewind, movie shortcuts and the OSD snapshot.
public sealed partial class EmulatorHost
{
    /// <summary>Active TAS editor project (input comes from its log instead of the movie session), or null. Assigned under EmuLock.</summary>
    public volatile TasEditor? Tas;
    /// <summary>Raised (emulation thread) when a TAS seek finished.</summary>
    public event Action? TasSeekDone;
    /// <summary>The input display: the user's look, a script's override and the drawing the game view puts over the picture.</summary>
    public readonly InputDisplay InputDisplay = new();

    /// <summary>A .bk2 of a movie for the loaded game (game name + BizHawk's SHA1 of the ROM without header; for the other systems
    /// of the game image as loaded). Things BizHawk has no column for go into <paramref name="warnings"/>. Throws
    /// <see cref="InvalidOperationException"/> for a system without BizHawk names here. Call under EmuLock.</summary>
    public byte[] Bk2Bytes(Movie m, List<string>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (m.System != ConsoleSystem.Nes)
        {
            if (m.System != _core.System) throw new InvalidOperationException("The movie is for the " + Platforms.NameOf(m.System, m.PlatformId) + ": load its game first");
            string? hash = _gameImage is { Length: > 0 } img ? Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(img)) : null;
            return m.ToBk2(_core.Input, RomName, hash, _core.RegionName.Contains("PAL", StringComparison.Ordinal), warnings);
        }
        string? sha1 = null;
        var cart = Nes.Cart;
        if (cart != null && cart.Prg.Length > 0)
        {
            var all = new byte[cart.Prg.Length + (cart.ChrIsRam ? 0 : cart.Chr.Length)];
            Buffer.BlockCopy(cart.Prg, 0, all, 0, cart.Prg.Length);
            if (!cart.ChrIsRam) Buffer.BlockCopy(cart.Chr, 0, all, cart.Prg.Length, cart.Chr.Length);
            sha1 = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(all));
        }
        return m.ToBk2(RomName, sha1);
    }

    /// <summary>Opens a project in the TAS editor: stops any movie, starts the project's movie from its start and pauses.</summary>
    public void OpenTas(TasEditor ed, long greenzoneBudget)
    {
        if (Netplay != null) throw new InvalidOperationException("Not available during netplay");
        if (HardcoreBlocks("The TAS editor")) throw new InvalidOperationException("The TAS editor is disabled in RetroAchievements hardcore mode");
        lock (EmuLock)
        {
            if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
            if (MusicMode) throw new InvalidOperationException("The TAS editor is for games, not the music player");
            StopMovieLocked();
            Tas?.Stop(_core);
            Tas = null;
            ed.Greenzone.MemoryBudget = greenzoneBudget;
            ed.Start(_core);
            Tas = ed;
            ResetRewind();
            Paused = true;
            lock (FrontLock) CopyTasPicture();
        }
        ClearAudio();
        FrameReady?.Invoke();
    }

    /// <summary>Leaves the TAS editor (the emulation keeps its current state; the console's own input devices come back).</summary>
    public void CloseTas()
    {
        lock (EmuLock)
        {
            Tas?.Stop(_core);
            Tas = null;
            ResetRewind();
            Achievements?.OnStateLoaded(); // the editor moved through its greenzone: start achievement state afresh
        }
    }

    /// <summary>Emulation thread: runs a pending TAS seek (bounded per call, nothing presented until it is done). True = handled this iteration.</summary>
    bool TasSeekTick()
    {
        var t = Tas;
        if (t == null || !t.Seeking) return false;
        bool done;
        lock (EmuLock)
        {
            if (Tas != t) return true;
            done = t.SeekStep(_core, 25);
            if (done) lock (FrontLock) CopyTasPicture();
        }
        if (done)
        {
            ClearAudio();
            TasSeekDone?.Invoke();
            FrameReady?.Invoke();
        }
        return true;
    }

    /// <summary>The picture after a TAS seek or branch load into the front buffer (EmuLock and FrontLock held).</summary>
    public void CopyTasPicture()
    {
        if (NesActive) { Buffer.BlockCopy(Nes.Ppu.FrameBuffer, 0, Front, 0, Front.Length * 4); CopyFrontExtras(); }
        else CopyCoreFrame();
    }

    /// <summary>TAS editor: seek the playback cursor (any thread).</summary>
    public void TasSeek(int frame) { lock (EmuLock) Tas?.RequestSeek(frame); }

    // ------------------------------------------------------------------ autofire / autohold
    /// <summary>Autohold: buttons (Controller bits) held on every frame, per pad. Autofire: buttons pressed on even frames and
    /// released on odd frames (emulated frame counter, so recordings are deterministic). Applied to the live input before the
    /// movie / TAS editor records it.</summary>
    public readonly int[] AutoHold = new int[4], AutoFire = new int[4];
    /// <summary>Autofire phase: 0 = pressed on even frames, 1 = on odd frames.</summary>
    public volatile int AutoFireOffset;

    public bool AutoActive { get { for (int i = 0; i < 4; i++) if (Volatile.Read(ref AutoHold[i]) != 0 || Volatile.Read(ref AutoFire[i]) != 0) return true; return false; } }

    public void ClearAuto() { for (int i = 0; i < 4; i++) { Volatile.Write(ref AutoHold[i], 0); Volatile.Write(ref AutoFire[i], 0); } }

    PortInput ApplyAuto(PortInput p)
    {
        if (SnesActive || GbaActive || MdActive || PceActive) return p; // the autofire / autohold masks are NES pad bits
        bool on = ((FrameCounter + AutoFireOffset) & 1) == 0;
        for (int i = 0; i < 4; i++)
        {
            int h = Volatile.Read(ref AutoHold[i]), f = Volatile.Read(ref AutoFire[i]);
            if ((h | f) == 0) continue;
            int b = p[i] | h;
            b = on ? b | f : b & ~f;
            p[i] = (byte)b;
        }
        return p;
    }

    // ------------------------------------------------------------------ frame rewind / movie shortcuts
    /// <summary>Steps back one frame and pauses: through the greenzone in the TAS editor, else the rewind buffer. Returns a status text.</summary>
    public string FrameRewind()
    {
        lock (EmuLock)
        {
            if (!_core.IsLoaded) return "";
            Paused = true;
            var t = Tas;
            if (t != null)
            {
                if (t.Frame == 0) return "At the start of the movie";
                t.RequestSeek((t.Seeking ? t.SeekTarget : t.Frame) - 1);
                return "";
            }
            if (Movies.Active) return "Frame rewind is not available during a movie (use the TAS Editor)";
            if (Hardcore) return "Frame rewind is disabled in RetroAchievements hardcore mode";
            if (Netplay != null) return "Not available during netplay";
            if (!RewindEnabled || _rewind == null || !_rewind.StepBack(_core)) return RewindEnabled ? "No older frame in the rewind buffer" : "Rewind is turned off (Emulation > Rewind)";
            Achievements?.OnStateLoaded();
            lock (FrontLock) CopyCoreFrame();
        }
        ClearAudio();
        FrameReady?.Invoke();
        return "";
    }

    /// <summary>Restarts the current (or last) movie from its start: a recording is saved first and replayed read-only. In the TAS
    /// editor: seek to frame 0 and play.</summary>
    public string PlayMovieFromStart()
    {
        var t = Tas;
        if (t != null) { lock (EmuLock) t.RequestSeek(0); Paused = false; return "TAS editor: playing from the start"; }
        Movie? m; string? path; bool ro;
        lock (EmuLock)
        {
            m = Movies.Movie; path = MoviePath; ro = Movies.Mode == MovieMode.Recording || Movies.ReadOnly;
            if (m == null) return "No movie to play";
            StopMovieLocked();
        }
        StartMoviePlayback(m, path, ro);
        return $"Playing movie from the start ({m.Length} frames{(ro ? ", read-only" : "")})";
    }

    /// <summary>Toggles movie read-only (TAS editor: recording on/off). Returns a status text.</summary>
    public string ToggleReadOnly()
    {
        lock (EmuLock)
        {
            var t = Tas;
            if (t != null) { t.Recording = !t.Recording; return t.Recording ? "TAS editor: recording" : "TAS editor: read-only (playback)"; }
            Movies.ReadOnly = !Movies.ReadOnly;
            return "Movie " + (Movies.ReadOnly ? "read-only" : "read+write");
        }
    }

    // ------------------------------------------------------------------ OSD / Lua view of the movie
    public OsdInfo OsdNow()
    {
        var t = Tas;
        if (!NesActive)
        {
            var o = OsdInfo.From(_core, Movies, FrameCounter);
            return t == null ? o : o with { Frame = t.Frame, Total = t.Length, LagCount = t.Movie.LagFrameCount, Rerecords = t.Movie.Rerecords, Mode = t.Recording ? "TAS REC" : "TAS", HasMovie = true };
        }
        uint pads = 0;
        for (int i = 0; i < 4; i++) pads |= (uint)Nes.Pads[i].Buttons << (i * 8);
        int padCount = Nes.InputConfig.PlayerCount;
        if (t != null)
            return new OsdInfo(t.Frame, t.Length, Nes.LagCount, Nes.LagFrame, t.Movie.Rerecords, t.Recording ? "TAS REC" : "TAS", pads, padCount, true);
        return OsdInfo.From(Nes, Movies);
    }

    LuaMovieInfo? LuaMovie()
    {
        var t = Tas;
        if (t != null)
            return new LuaMovieInfo { Mode = t.Recording ? "record" : "playback", Frame = t.Frame, Length = t.Length, Rerecords = t.Movie.Rerecords, ReadOnly = !t.Recording, FromSavestate = t.Movie.StartState != null, Name = MoviePath ?? "" };
        if (!Movies.Active || Movies.Movie == null) return null;
        return new LuaMovieInfo
        {
            Mode = Movies.Mode == MovieMode.Recording ? "record" : "playback", Frame = Movies.Frame, Length = Movies.Length,
            Rerecords = Movies.Movie.Rerecords, ReadOnly = Movies.ReadOnly, FromSavestate = Movies.Movie.StartState != null, Name = MoviePath ?? "",
        };
    }
}
