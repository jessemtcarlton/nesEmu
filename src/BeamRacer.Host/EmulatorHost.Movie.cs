using NesCore;
using NesCore.Inspect;

namespace NesEmu;

// Movie recording/playback and netplay glue for the emulation loop (see NesCore/Movie.cs and Netplay.cs).
public sealed partial class EmulatorHost
{
    public readonly MovieSession Movies = new();
    /// <summary>File the active recording is written to when it stops (null for imported fm2 movies).</summary>
    public string? MoviePath { get; private set; }
    /// <summary>Human readable events (movie finished, desync, disconnect...) for the status bar; raised on arbitrary threads.</summary>
    public event Action<string>? Notice;
    /// <summary>Active netplay session or null. Assigned only by this class.</summary>
    public volatile NetplaySession? Netplay;
    /// <summary>Emulation loop idles while a netplay handshake is in flight (so no frames run between the state transfer and the start).</summary>
    volatile bool _netHold;
    /// <summary>Raised (any thread) after a netplay session ended.</summary>
    public event Action? NetplayEnded;

    void InitMovies()
    {
        Movies.Finished += msg => { Paused = true; Notice?.Invoke(msg); };
    }

    // ------------------------------------------------------------------ movies
    public void StartMovieRecording(string path, bool fromPowerOn, string author = "")
    {
        if (Netplay != null) throw new InvalidOperationException("Not available during netplay");
        lock (EmuLock)
        {
            if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
            StopMovieLocked();
            Tas?.Stop(_core); Tas = null;
            Movies.StartRecording(_core, fromPowerOn, author);
            if (Movies.Movie is { } recording) recording.MsuChip = SnesActive && Snes.Msu != null;
            MoviePath = path;
            ResetRewind();
            Paused = false;
        }
        ClearAudio();
    }

    public void StartMoviePlayback(Movie movie, string? path, bool readOnly)
    {
        if (Netplay != null) throw new InvalidOperationException("Not available during netplay");
        if (HardcoreBlocks("Movie playback")) throw new InvalidOperationException("Movie playback is disabled in RetroAchievements hardcore mode");
        lock (EmuLock)
        {
            if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
            StopMovieLocked();
            Tas?.Stop(_core); Tas = null;
            Movies.StartPlayback(_core, movie, readOnly);
            if (SnesActive && movie.MsuChip != (Snes.Msu != null))
                Notice?.Invoke(movie.MsuChip ? "This movie was recorded with the game's MSU-1 files, which are not beside the game: the music will differ."
                                             : "This game has MSU-1 files beside it; the movie was recorded without them: the music will differ.");
            MoviePath = path;
            ResetRewind();
            Paused = false;
        }
        ClearAudio();
    }

    /// <summary>Stops the movie; a recording (or a read+write playback that turned into one) is written to <see cref="MoviePath"/>.</summary>
    public void StopMovie() { lock (EmuLock) StopMovieLocked(); }

    void StopMovieLocked()
    {
        if (!Movies.Active) return;
        bool save = Movies.Mode == MovieMode.Recording && MoviePath != null;
        var m = Movies.Movie;
        Movies.Stop(_core);
        if (save && m != null)
        {
            try { m.Save(MoviePath!); Notice?.Invoke($"Movie saved: {Path.GetFileName(MoviePath)} ({m.Length} frames, {m.Rerecords} rerecords)"); }
            catch (Exception ex) { Notice?.Invoke("Could not save movie: " + ex.Message); }
        }
    }

    /// <summary>Soft reset / power cycle; while recording it travels through the movie, during playback and netplay it is refused.</summary>
    bool ResetAllowed(bool power)
    {
        if (Netplay != null) { Notice?.Invoke("Reset is not available during netplay"); return false; }
        if (Tas is { } t) { t.QueueReset(power); Notice?.Invoke((power ? "Power cycle" : "Reset") + " goes into the next frame's input (TAS editor)"); return false; }
        if (Movies.Mode == MovieMode.Playing) { Notice?.Invoke("Reset is not available during movie playback"); return false; }
        return !Movies.QueueReset(power);
    }

    byte[]? ReadMarker(string statePath)
    {
        try { var p = statePath + ".mv"; return File.Exists(p) ? File.ReadAllBytes(p) : null; } catch { return null; }
    }

    // ------------------------------------------------------------------ netplay
    public bool NetplayActive => Netplay != null;

    /// <summary>Host in netplay: changes the session speed and / or the PAL-at-60-Hz choice for every player, from a frame a little
    /// ahead (NetplaySession.RequestSpeed). Returns why it was refused, or null.</summary>
    public string? SetSessionSpeed(int percent, bool pal60) => Netplay is { } np ? np.RequestSpeed(percent, pal60) : "Not in a netplay session";

    /// <summary>Pause/resume that is mirrored to the netplay peer.</summary>
    public void SetPausedSynced(bool paused) { Paused = paused; Netplay?.SendPause(paused); }

    /// <summary>Hosts a rollback netplay game on UDP <paramref name="port"/>: waits for <paramref name="players"/>-1 players, then starts.
    /// <paramref name="delay"/> -1 = auto from ping, 0-8 frames; <paramref name="rollback"/> 0 = delay-based lockstep, else the rollback window;
    /// <paramref name="speed"/>: the session speed percent (50-300), with this side's "Run 50 Hz games at 60 Hz" choice;
    /// <paramref name="game"/>: the game announced to joiners (<see cref="CreateHostGame"/>; null = from the cartridge image).</summary>
    public async Task StartNetplayHostAsync(int port, int delay, int rollback, int players, string playerName, Action<string> status, CancellationToken ct, int speed = 100,
        NesCore.NetplayContent.NetplayHostGame? game = null, Action<NetplaySession>? lobby = null)
    {
        if (!_core.IsLoaded) throw new NetplayException("Load a ROM first");
        if (Netplay != null) throw new NetplayException("Already in a netplay session");
        StopMovie(); CloseTas();
        _netHold = true;
        UdpTransport? t = null;
        try
        {
            t = new UdpTransport(port);
            var opt = new NetplayOptions { Delay = delay, MaxRollback = rollback, Players = players, RomName = RomPath != null ? RomName : EphemeralName ?? "", PlayerName = playerName, SpeedPercent = speed, Pal60 = Pal60, Hardcore = Hardcore, Game = game, Created = lobby };
            var tr = t;
            var ses = await Task.Run(() => NetplaySession.Host(tr, _core, EmuLock, opt, s => status(s + (s.StartsWith("Waiting", StringComparison.Ordinal) ? $" (UDP port {tr.Port})" : "")), ct), ct);
            AttachNetplay(ses);
        }
        catch { t?.Dispose(); throw; }
        finally { _netHold = false; }
    }

    /// <summary>Joins a game. With <paramref name="provider"/> the host's game is found in the library (or received) and loaded
    /// (NesCore/Netplay.Content.cs); without one the host's game must already be loaded. A game loaded for a session that then
    /// does not start is closed again when it was ephemeral.</summary>
    public async Task StartNetplayJoinAsync(string address, string playerName, Action<string> status, CancellationToken ct, NesCore.NetplayContent.INetplayGameProvider? provider = null)
    {
        if (provider == null && !_core.IsLoaded) throw new NetplayException("Load the same ROM as the host first");
        if (Netplay != null) throw new NetplayException("Already in a netplay session");
        StopMovie(); CloseTas();
        _netHold = true;
        UdpTransport? t = null;
        try
        {
            var (h, p) = NetplayAddress.Parse(address);
            status($"Connecting to {h}:{p}…");
            var ep = await Task.Run(() => NetplayAddress.Resolve(h, p), ct);
            t = new UdpTransport(0, ep.AddressFamily);
            var tr = t;
            var ses = await Task.Run(() => NetplaySession.Join(tr, ep, _core, EmuLock, new NetplayOptions { PlayerName = playerName, Hardcore = Hardcore, Provider = provider }, status, ct), ct);
            AttachNetplay(ses);
        }
        catch { t?.Dispose(); CloseEphemeralGame(); throw; }
        finally { _netHold = false; }
    }

    void AttachNetplay(NetplaySession ses)
    {
        ses.Disconnected += reason => EndNetplay(ses, reason);
        ses.Desync += f => Notice?.Invoke($"Netplay: DESYNC detected at frame {f}! The game states differ - disconnect and reconnect.");
        ses.PauseChanged += p => Paused = p;
        lock (EmuLock)
        {
            ResetRewind();
            IsFastForwarding = false; FastForwardLocked = false;
            Paused = false;
            Netplay = ses;
            DebugMutes.ClearIfRestricted(_core, Hardcore, true); // a netplay session starts with no debug mute (DebugMutes.cs)
            lock (FrontLock) CopyCoreFrame();
        }
        ClearAudio();
        Notice?.Invoke($"Netplay started: player {ses.PlayerIndex + 1} of {ses.PlayerCount}, vs {ses.PeerName}, input delay {ses.Delay} frames, " + (ses.MaxRollback > 0 ? $"rollback up to {ses.MaxRollback} frames" : "lockstep (no rollback)") + (ses.SpeedText is { Length: > 0 } sp ? ", " + sp : ""));
        ses.SpeedChanged += (_, _) => Notice?.Invoke("Netplay: session speed " + ses.SpeedPercent + "%" + (ses.Pal60 && NesActive && Nes.Region != NesCore.Region.Ntsc ? ", PAL at 60 Hz" : ""));
    }

    void EndNetplay(NetplaySession ses, string reason)
    {
        lock (EmuLock) { if (Netplay != ses) return; Netplay = null; }
        try { ses.Dispose(); } catch { }
        CloseEphemeralGame(); // a game from the host lives for the session only (EmulatorHost.NetplayGame.cs)
        Notice?.Invoke("Netplay ended: " + reason);
        NetplayEnded?.Invoke();
    }

    public void DisconnectNetplay()
    {
        var s = Netplay;
        if (s != null) EndNetplay(s, "disconnected");
    }
}
