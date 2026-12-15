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

    // ------------------------------------------------------------------ movies
    public void StartMovieRecording(bool fromPowerOn, Action<byte[]> sink)
    {
        if (Netplay != null) throw new InvalidOperationException("Not available during netplay");
        InitMovies();
        lock (EmuLock)
        {
            if (!Nes.IsLoaded) throw new InvalidOperationException("No ROM loaded");
            StopMovieLocked();
            Movies.StartRecording(Nes, fromPowerOn);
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
            if (!Nes.IsLoaded) throw new InvalidOperationException("No ROM loaded");
            StopMovieLocked();
            Movies.StartPlayback(Nes, movie, readOnly);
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
        Movies.Stop(Nes);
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

    public Task StartNetplayHostAsync(int port, int delay, string playerName, Action<string> status, CancellationToken ct) => NetplayStarter.HostAsync(this, port, delay, playerName, status, ct);
    public Task StartNetplayJoinAsync(string address, string playerName, Action<string> status, CancellationToken ct) => NetplayStarter.JoinAsync(this, address, playerName, status, ct);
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
            UserPaused = false;
            Netplay = ses;
            ConvertFrame();
            _redraw = true;
        }
        Notice?.Invoke($"Netplay started ({ses.Role}, vs {ses.PeerName}, delay {ses.Delay} frames)");
    }

    void EndNetplay(NetplaySession ses, string reason)
    {
        lock (EmuLock) { if (Netplay != ses) return; Netplay = null; }
        try { ses.Dispose(); } catch { }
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
    public static async Task HostAsync(EmulatorHost h, int port, int delay, string playerName, Action<string> status, CancellationToken ct)
    {
        if (!h.Nes.IsLoaded) throw new NetplayException("Load a ROM first");
        if (h.Netplay != null) throw new NetplayException("Already in a netplay session");
        h.BeforeNetplay();
        h.NetHold = true;
        try
        {
            using var listener = new NetplayListener(port);
            while (true)
            {
                status($"Waiting for player 2 on port {listener.Port}...");
                var stream = await listener.AcceptAsync(ct);
                status("Player connected, synchronizing...");
                try
                {
                    var ses = await Task.Run(() => NetplaySession.AcceptClient(stream, h.Nes, h.EmuLock,
                        new NetplayOptions { Delay = delay, RomName = h.RomName ?? "", PlayerName = playerName }), ct);
                    h.AttachNetplay(ses);
                    return;
                }
                catch (NetplayException ex) { try { stream.Dispose(); } catch { } status(ex.Message + " - waiting for another player..."); }
            }
        }
        finally { h.NetHold = false; }
    }

    public static async Task JoinAsync(EmulatorHost h, string address, string playerName, Action<string> status, CancellationToken ct)
    {
        if (!h.Nes.IsLoaded) throw new NetplayException("Load the same ROM as the host first");
        if (h.Netplay != null) throw new NetplayException("Already in a netplay session");
        h.BeforeNetplay();
        h.NetHold = true;
        try
        {
            var (host, p) = NetplayListener.ParseAddress(address);
            status($"Connecting to {host}:{p}...");
            var stream = await NetplayListener.ConnectAsync(host, p);
            status("Connected, synchronizing...");
            try
            {
                var ses = await Task.Run(() => NetplaySession.Join(stream, h.Nes, h.EmuLock, new NetplayOptions { PlayerName = playerName }), ct);
                h.AttachNetplay(ses);
            }
            catch { try { stream.Dispose(); } catch { } throw; }
        }
        finally { h.NetHold = false; }
    }
}
