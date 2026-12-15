using NesCore;
using NesCore.Scripting;
using NesCore.Tas;

namespace NesEmu;

/// <summary>What the on-screen display shows (read without the emulation lock: values may be one frame apart).</summary>
public readonly record struct OsdInfo(int Frame, int Total, int LagCount, bool LagFrame, uint Rerecords, string Mode, uint Pads, int PadCount, bool HasMovie);

// TAS tools on the emulation side: the TAS editor session (greenzone seeks run on the emulation thread), autofire / autohold,
// frame rewind, movie shortcuts and the OSD snapshot.
public sealed partial class EmulatorHost
{
    /// <summary>Active TAS editor project (input comes from its log instead of the movie session), or null. Assigned under EmuLock.</summary>
    public volatile TasEditor? Tas;
    /// <summary>Raised (emulation thread) when a TAS seek finished.</summary>
    public event Action? TasSeekDone;

    /// <summary>Opens a project in the TAS editor: stops any movie, starts the project's movie from its start and pauses.</summary>
    public void OpenTas(TasEditor ed, long greenzoneBudget)
    {
        if (Netplay != null) throw new InvalidOperationException("Not available during netplay");
        if (HardcoreBlocks("The TAS editor")) throw new InvalidOperationException("The TAS editor is disabled in RetroAchievements hardcore mode");
        lock (EmuLock)
        {
            if (!Nes.IsLoaded) throw new InvalidOperationException("No ROM loaded");
            StopMovieLocked();
            Tas?.Stop(Nes);
            Tas = null;
            ed.Greenzone.MemoryBudget = greenzoneBudget;
            ed.Start(Nes);
            Tas = ed;
            ResetRewind();
            Paused = true;
            lock (FrontLock) { Buffer.BlockCopy(Nes.Ppu.FrameBuffer, 0, Front, 0, Front.Length * 4); CopyFrontExtras(); }
        }
        ClearAudio();
        FrameReady?.Invoke();
    }

    /// <summary>Leaves the TAS editor (the emulation keeps its current state; the console's own input devices come back).</summary>
    public void CloseTas()
    {
        lock (EmuLock)
        {
            Tas?.Stop(Nes);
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
            done = t.SeekStep(Nes, 25);
            if (done) lock (FrontLock) { Buffer.BlockCopy(Nes.Ppu.FrameBuffer, 0, Front, 0, Front.Length * 4); CopyFrontExtras(); }
        }
        if (done)
        {
            ClearAudio();
            TasSeekDone?.Invoke();
            FrameReady?.Invoke();
        }
        return true;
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
        bool on = ((Nes.Ppu.FrameCount + AutoFireOffset) & 1) == 0;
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
            if (!Nes.IsLoaded) return "";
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
            if (!RewindEnabled || _rewind == null || !_rewind.StepBack(Nes)) return RewindEnabled ? "No older frame in the rewind buffer" : "Rewind is turned off (Emulation > Rewind)";
            Achievements?.OnStateLoaded();
            lock (FrontLock) { Buffer.BlockCopy(Nes.Ppu.FrameBuffer, 0, Front, 0, Front.Length * 4); CopyFrontExtras(); }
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
    public OsdInfo GetOsd()
    {
        var t = Tas;
        uint pads = 0;
        for (int i = 0; i < 4; i++) pads |= (uint)Nes.Pads[i].Buttons << (i * 8);
        int padCount = Nes.InputConfig.PlayerCount;
        if (t != null)
            return new OsdInfo(t.Frame, t.Length, Nes.LagCount, Nes.LagFrame, t.Movie.Rerecords, t.Recording ? "TAS REC" : "TAS", pads, padCount, true);
        var ms = Movies;
        var m = ms.Movie;
        if (ms.Active && m != null)
            return new OsdInfo(ms.Frame, m.Length, Nes.LagCount, Nes.LagFrame, m.Rerecords, ms.ModeText, pads, padCount, true);
        return new OsdInfo((int)Nes.Ppu.FrameCount, -1, Nes.LagCount, Nes.LagFrame, 0, "", pads, padCount, false);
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
