using NesCore;

namespace NesAndroid;

// Movie recording/playback and netplay glue for the emulation loop (see NesCore/Movie.cs and Netplay.cs).
public sealed unsafe partial class EmulatorHost
{
    public readonly MovieSession Movies = new();
    /// <summary>Called with the movie file bytes when a recording stops (the activity writes them to the document the user picked).</summary>
    Action<byte[]>? _movieSink;
    /// <summary>Human readable events for toasts; raised on arbitrary threads.</summary>
    public event Action<string>? Notice;
    public volatile NetplaySession? Netplay;
    volatile bool _netHold;
    public event Action? NetplayEnded;
    bool _moviesInit;

    void InitMovies()
    {
        if (_moviesInit) return;
        _moviesInit = true;
        Movies.Finished += msg => { UserPaused = true; Notice?.Invoke(msg); };
    }

    public bool NetplayActive => Netplay != null;

    /// <summary>Host in netplay: changes the session speed and / or the PAL-at-60-Hz choice for every player, from a frame a little
    /// ahead (NetplaySession.RequestSpeed). Returns why it was refused, or null.</summary>
    public string? SetSessionSpeed(int percent, bool pal60) => Netplay is { } np ? np.RequestSpeed(percent, pal60) : "Not in a netplay session";

    // ------------------------------------------------------------------ movies
    public void StartMovieRecording(bool fromPowerOn, Action<byte[]> sink)
    {
        if (Netplay != null) throw new InvalidOperationException("Not available during netplay");
        InitMovies();
        lock (EmuLock)
        {
            if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
            StopMovieLocked();
            Movies.StartRecording(_core, fromPowerOn);
            if (Movies.Movie is { } recording) recording.MsuChip = SnesActive && Snes.Msu != null;
            _movieSink = sink;
            ResetRewind();
            UserPaused = false;
        }
    }

    public void StartMoviePlayback(Movie movie, bool readOnly, Action<byte[]>? sinkForRerecord)
    {
        if (Netplay != null) throw new InvalidOperationException("Not available during netplay");
        if (Hardcore) throw new InvalidOperationException("Movie playback is disabled in RetroAchievements hardcore mode");
        InitMovies();
        lock (EmuLock)
        {
            if (!_core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
            StopMovieLocked();
            Movies.StartPlayback(_core, movie, readOnly);
            if (SnesActive && movie.MsuChip != (Snes.Msu != null))
                Notice?.Invoke(movie.MsuChip ? "This movie was recorded with the game's MSU-1 files, which are not beside the game: the music will differ."
                                             : "This game has MSU-1 files beside it; the movie was recorded without them: the music will differ.");
            _movieSink = sinkForRerecord;
            ResetRewind();
            UserPaused = false;
        }
    }

    public void StopMovie() { lock (EmuLock) StopMovieLocked(); }

    void StopMovieLocked()
    {
        if (!Movies.Active) return;
        bool save = Movies.Mode == MovieMode.Recording && _movieSink != null;
        var m = Movies.Movie;
        Movies.Stop(_core);
        if (save && m != null)
        {
            try { _movieSink!(m.ToBytes()); Notice?.Invoke($"Movie saved ({m.Length} frames, {m.Rerecords} rerecords)"); }
            catch (Exception ex) { Notice?.Invoke("Could not save movie: " + ex.Message); }
        }
        _movieSink = null;
    }

    bool ResetAllowed(bool power)
    {
        if (Netplay != null) { Notice?.Invoke("Reset is not available during netplay"); return false; }
        if (Movies.Mode == MovieMode.Playing) { Notice?.Invoke("Reset is not available during movie playback"); return false; }
        return !Movies.QueueReset(power);
    }

    byte[]? ReadMarker(string statePath)
    {
        try { var p = statePath + ".mv"; return File.Exists(p) ? File.ReadAllBytes(p) : null; } catch { return null; }
    }

    // ------------------------------------------------------------------ netplay
    public void SetPausedSynced(bool paused) { UserPaused = paused; Netplay?.SendPause(paused); }

    /// <summary><paramref name="delay"/> -1 = auto; <paramref name="rollback"/> 0 = delay-based lockstep, else the rollback window; 2-4 <paramref name="players"/>.</summary>
    /// <summary>Hosts a session; <paramref name="speed"/> is the session speed percent (50-300), with this side's PAL-at-60-Hz choice.</summary>
    public Task StartNetplayHostAsync(int port, int delay, int rollback, int players, string playerName, Action<string> status, CancellationToken ct, int speed = 100) => NetplayStarter.HostAsync(this, port, delay, rollback, players, playerName, status, speed, ct);
    /// <summary>Host: the session while its lobby is open (players waiting, <see cref="NetplaySession.TurnAwayWaiting"/>), else null.</summary>
    public NetplaySession? NetplayLobby { get; internal set; }
    /// <summary>Joins a session; with <paramref name="provider"/> the host's game is found in the library (or received) and loaded.</summary>
    public Task StartNetplayJoinAsync(string address, string playerName, Action<string> status, CancellationToken ct, NesCore.NetplayContent.INetplayGameProvider? provider = null) =>
        NetplayStarter.JoinAsync(this, address, playerName, status, provider, ct);
    internal bool NetHold { set => _netHold = value; }
    internal void BeforeNetplay() { InitMovies(); StopMovie(); }

    internal void AttachNetplay(NetplaySession ses)
    {
        ses.Disconnected += reason => EndNetplay(ses, reason);
        ses.Desync += f => Notice?.Invoke($"Netplay DESYNC at frame {f}! Disconnect and reconnect.");
        ses.PauseChanged += p => UserPaused = p;
        lock (EmuLock)
        {
            ResetRewind();
            _input.ReleaseLocks(); // no fast-forward / rewind in netplay
            UserPaused = false;
            Netplay = ses;
            ConvertFrame();
            _redraw = true;
        }
        Notice?.Invoke($"Netplay started: P{ses.PlayerIndex + 1} of {ses.PlayerCount} vs {ses.PeerName}, delay {ses.Delay}, " + (ses.MaxRollback > 0 ? $"rollback {ses.MaxRollback}" : "lockstep") + (ses.SpeedText is { Length: > 0 } sp ? ", " + sp : ""));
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

/// <summary>Async netplay setup (kept out of the unsafe EmulatorHost class, where await is not allowed).</summary>
static class NetplayStarter
{
    public static async Task HostAsync(EmulatorHost h, int port, int delay, int rollback, int players, string playerName, Action<string> status, int speed, CancellationToken ct)
    {
        if (!h.IsLoaded) throw new NetplayException("Load a ROM first");
        if (h.Netplay != null) throw new NetplayException("Already in a netplay session");
        h.BeforeNetplay();
        h.NetHold = true;
        UdpTransport? t = null;
        try
        {
            t = new UdpTransport(port);
            var tr = t;
            var opt = new NetplayOptions { Delay = delay, MaxRollback = rollback, Players = players, RomName = h.EphemeralName ?? h.RomName ?? "", PlayerName = playerName, SpeedPercent = speed, Pal60 = h.Pal60, Hardcore = h.Hardcore, Game = h.CreateHostGame(), Created = s => h.NetplayLobby = s };
            var ses = await Task.Run(() => NetplaySession.Host(tr, h.Core, h.EmuLock, opt, s => status(s + (s.StartsWith("Waiting", StringComparison.Ordinal) ? $" (UDP port {tr.Port})" : "")), ct), ct);
            h.AttachNetplay(ses);
        }
        catch { t?.Dispose(); throw; }
        finally { h.NetHold = false; h.NetplayLobby = null; }
    }

    public static async Task JoinAsync(EmulatorHost h, string address, string playerName, Action<string> status, NesCore.NetplayContent.INetplayGameProvider? provider, CancellationToken ct)
    {
        if (provider == null && !h.IsLoaded) throw new NetplayException("Load the same ROM as the host first");
        if (h.Netplay != null) throw new NetplayException("Already in a netplay session");
        h.BeforeNetplay();
        h.NetHold = true;
        UdpTransport? t = null;
        try
        {
            var (host, p) = NetplayAddress.Parse(address);
            status($"Connecting to {host}:{p}…");
            var ep = await Task.Run(() => NetplayAddress.Resolve(host, p), ct);
            t = new UdpTransport(0, ep.AddressFamily);
            var tr = t;
            var ses = await Task.Run(() => NetplaySession.Join(tr, ep, h.Core, h.EmuLock, new NetplayOptions { PlayerName = playerName, Hardcore = h.Hardcore, Provider = provider }, status, ct), ct);
            h.AttachNetplay(ses);
        }
        catch { t?.Dispose(); h.CloseEphemeralGame(); throw; }
        finally { h.NetHold = false; }
    }
}
