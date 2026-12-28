using System.Net;
using System.Net.Sockets;
using NesCore;

/// <summary>Real-time transport decorator: delays every datagram by latency + random jitter (reordering them) and drops some.</summary>
sealed class LagTransport : INetplayTransport
{
    readonly INetplayTransport _in;
    readonly PriorityQueue<(object to, byte[] d), double> _q = new();
    readonly System.Diagnostics.Stopwatch _sw = System.Diagnostics.Stopwatch.StartNew();
    readonly Random _rnd;
    readonly double _lat, _jit, _loss;
    readonly Thread _t;
    volatile bool _quit;

    public LagTransport(INetplayTransport inner, double latencyMs, double jitterMs, double loss, int seed)
    {
        _in = inner; _lat = latencyMs; _jit = jitterMs; _loss = loss; _rnd = new Random(seed);
        _t = new Thread(() =>
        {
            while (!_quit)
            {
                (object to, byte[] d) item;
                lock (_q)
                {
                    if (!_q.TryPeek(out item, out double due)) { Monitor.Wait(_q, 20); continue; }
                    double wait = due - _sw.Elapsed.TotalMilliseconds;
                    if (wait > 0) { Monitor.Wait(_q, Math.Max(1, (int)wait)); continue; }
                    _q.Dequeue();
                }
                _in.Send(item.to, item.d);
            }
        }) { IsBackground = true, Name = "LagTransport" };
        _t.Start();
    }

    public void Send(object to, ReadOnlySpan<byte> datagram)
    {
        lock (_q)
        {
            if (_rnd.NextDouble() < _loss) return;
            _q.Enqueue((to, datagram.ToArray()), _sw.Elapsed.TotalMilliseconds + _lat + _rnd.NextDouble() * _jit);
            Monitor.PulseAll(_q);
        }
    }
    public bool TryReceive(out object from, out byte[] datagram) => _in.TryReceive(out from, out datagram);
    public bool WaitReceive(int ms) => _in.WaitReceive(ms);
    public void Dispose()
    {
        // deliver what is still queued (the session's goodbye) before closing
        for (int i = 0; i < 100; i++) { lock (_q) if (_q.Count == 0) break; Thread.Sleep(5); }
        _quit = true; lock (_q) Monitor.PulseAll(_q); _t.Join(200); _in.Dispose();
    }
}

/// <summary>Shared helpers for netplaytest / rollbacktest.</summary>
static class NetKit
{
    public static int Fail;
    public static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) Fail++; }

    public static Nes Fresh(string rom)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        return nes;
    }

    public static uint FbHash(Nes nes)
    {
        uint h = 2166136261;
        foreach (var px in nes.Ppu.FrameBuffer) h = (h ^ px) * 16777619;
        return h;
    }

    /// <summary>What player <paramref name="player"/>'s sampler returns for its k-th sampled frame. Buttons change every few frames
    /// (<paramref name="hold"/>), so predictions ("same as last frame") are often wrong right after a change.</summary>
    public static PortInput Script(int k, int player, int hold = 3)
    {
        uint x = (uint)(k / hold + player * 977 + 1) * 2654435761u;
        var p = new PortInput { Pad1 = (byte)((x >> 13) & (x >> 5) & 0xFF), Turbo = (byte)((k / 50 + player) & 3) };
        if ((k & 63) == 5 + player) p.Pad1 |= Controller.Start;
        if (player == 0) p.Pad2 = 0x55; // host-only extra pads are kept (unless a client owns that pad)
        return p;
    }

    /// <summary>Reference: one instance fed the merged inputs of frames 0..n-1.</summary>
    public static Nes Reference(string rom, byte[] start, int n, int delay, int players, int hold, out uint[] fb)
    {
        var r = Fresh(rom);
        r.LoadState(start);
        fb = new uint[n];
        var pp = new PortInput[players];
        for (int k = 0; k < n; k++)
        {
            for (int p = 0; p < players; p++)
            {
                var s = k < delay ? default : Script(k - delay, p, hold);
                pp[p] = p == 0 ? s : new PortInput { Pad1 = s.Pad1, Turbo = (byte)(s.Turbo & 3) };
            }
            r.ApplyInput(NetplaySession.MergeAll(pp));
            r.RunFrame();
            fb[k] = FbHash(r);
        }
        return r;
    }

    public static bool SameState(Nes a, Nes b)
    {
        var m1 = new MemoryStream(); var m2 = new MemoryStream();
        a.SaveStateRaw(m1); b.SaveStateRaw(m2);
        return NetplaySession.StateHash(a) == NetplaySession.StateHash(b) && m1.ToArray().AsSpan().SequenceEqual(m2.ToArray());
    }
}

/// <summary>netplaytest [rom]: real UDP sockets on loopback (threads, real time).</summary>
static partial class NetplayTest
{
    static (NetplaySession[] s, Nes[] n, object[] l, byte[] start)? Connect(string name, string rom, int players, int delay, int rollback, double lat = 0, double jit = 0, double loss = 0, int speed = 100)
    {
        var nes = new Nes[players]; var locks = new object[players]; var ses = new NetplaySession[players];
        for (int i = 0; i < players; i++) { nes[i] = NetKit.Fresh(rom); locks[i] = new object(); }
        for (int i = 0; i < 77; i++) nes[0].RunFrame(); // host state is "mid-game"
        INetplayTransport Wrap(UdpTransport u, int seed) => lat > 0 || loss > 0 ? new LagTransport(u, lat, jit, loss, seed) : u;
        var hu = new UdpTransport(0, AddressFamily.InterNetwork, loopbackOnly: true);
        var hostEp = new IPEndPoint(IPAddress.Loopback, hu.Port);
        var errs = new Exception?[players];
        var tasks = new List<Task>
        {
            Task.Run(() => { try { ses[0] = NetplaySession.Host(Wrap(hu, 1), nes[0], locks[0], new NetplayOptions { Delay = delay, MaxRollback = rollback, Players = players, RomName = "rom", PlayerName = "H", SpeedPercent = speed }, null, CancellationToken.None); } catch (Exception e) { errs[0] = e; } }),
        };
        for (int i = 1; i < players; i++)
        {
            int k = i;
            tasks.Add(Task.Run(() =>
            {
                try { ses[k] = NetplaySession.Join(Wrap(new UdpTransport(0, AddressFamily.InterNetwork, true), 10 + k), hostEp, nes[k], locks[k], new NetplayOptions { PlayerName = "C" + k }, null, CancellationToken.None); }
                catch (Exception e) { errs[k] = e; }
            }));
        }
        if (!Task.WaitAll(tasks.ToArray(), 30000) || errs.Any(e => e != null))
        {
            NetKit.Check(false, name + ": handshake " + string.Join("; ", errs.Where(e => e != null).Select(e => e!.Message)));
            foreach (var s in ses) s?.Dispose();
            return null;
        }
        byte[] start; lock (locks[0]) start = nes[0].SaveState();
        return (ses, nes, locks, start);
    }

    static uint[] RunPeer(Nes nes, NetplaySession ses, object lk, int player, int n, int hold, bool paced, out string? err)
    {
        var h = new uint[n]; err = null;
        int sample = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double next = 0;
        for (int f = 0; f < n;)
        {
            if (paced)
            {
                while (sw.Elapsed.TotalMilliseconds < next) Thread.Sleep(1);
            }
            var st = ses.BeginFrame(NetKit.Script(sample, player, hold), out var merged, 20);
            if (st == NetStep.Closed) { err = "closed at " + f + ": " + ses.CloseReason; break; }
            if (st == NetStep.Stall) continue;
            sample++;
            lock (lk) { nes.ApplyInput(merged); nes.RunFrame(); ses.EndFrame(); }
            h[f++] = NetKit.FbHash(nes);
            next += 1000 / ses.SessionFps * ses.FrameTimeScale; // the session rate (game fps x session speed)
            if (sw.Elapsed.TotalMilliseconds > next + 100) next = sw.Elapsed.TotalMilliseconds;
        }
        // settle: wait until every input of frames < n is here and any last rollback is applied
        var t0 = DateTime.UtcNow;
        while (err == null && ses.ConfirmedFrame < n - 1 && (DateTime.UtcNow - t0).TotalSeconds < 10) { Thread.Sleep(2); ses.Settle(); }
        Thread.Sleep(50); ses.Settle();
        return h;
    }

    static bool Scenario(string name, string rom, int players, int n, int delay, int rollback, double lat = 0, double jit = 0, double loss = 0, bool paced = false, int hold = 3, int speed = 100)
    {
        var c = Connect(name, rom, players, delay, rollback, lat, jit, loss, speed);
        if (c == null) return false;
        var (ses, nes, locks, start) = c.Value;
        bool desync = false;
        foreach (var s in ses) s.Desync += _ => desync = true;
        var hs = new uint[players][]; var errs = new string?[players];
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var tasks = Enumerable.Range(0, players).Select(i => Task.Run(() => hs[i] = RunPeer(nes[i], ses[i], locks[i], ses[i].PlayerIndex, n, hold, paced, out errs[i]))).ToArray();
        Task.WaitAll(tasks);
        double secs = sw.Elapsed.TotalSeconds;
        Thread.Sleep(200); foreach (var s in ses) s.Settle(); // last hash messages
        int D = ses[0].Delay;
        var refNes = NetKit.Reference(rom, start, n, D, players, hold, out var fb);
        bool statesOk = Enumerable.Range(0, players).All(i => { lock (locks[i]) return NetKit.SameState(nes[i], refNes); });
        bool framesOk = rollback > 0 || hs.All(h => h.SequenceEqual(fb)); // lockstep: every presented frame equals the reference
        bool errOk = errs.All(e => e == null);
        long rb = ses.Sum(s => s.Rollbacks), rf = ses.Sum(s => s.ResimulatedFrames), cmp = ses.Sum(s => s.HashesCompared);
        bool speedOk = ses.All(s => s.SpeedPercent == speed);
        double wantFps = 60.0988 * speed / 100; // paced runs must follow the session rate (within the time sync's few %)
        bool rateOk = !paced || Math.Abs(n / secs / wantFps - 1) < 0.08;
        bool ok = statesOk && framesOk && errOk && !desync && cmp > 0 && speedOk && rateOk;
        NetKit.Check(ok, $"{name}: {players}P {n} frames, delay {D}, window {ses[0].MaxRollback}, rtt {ses[0].RttMs:F1}ms, {n / secs:F0} fps, " +
            $"rollbacks {rb} ({rf} frames, max {ses.Max(s => s.MaxRollbackFramesSeen)}, worst {ses.Max(s => s.MaxRollbackMs):F1} ms), stalls {ses.Sum(s => s.StallCount)}, hashes compared {cmp}; " +
            $"states==reference {statesOk}, frames {framesOk}, desync {desync}" + (speed != 100 ? $", session speed {string.Join("/", ses.Select(s => s.SpeedPercent))}% (want {wantFps:F1} fps)" : "") + $" {string.Join(" ", errs.Where(e => e != null))}");
        // disconnect: the host leaves, every client notices
        ses[0].Dispose();
        bool allClosed = true;
        for (int i = 1; i < players; i++)
        {
            var st = NetStep.Run;
            for (int k = 0; k < 200 && st != NetStep.Closed; k++) st = ses[i].BeginFrame(default(PortInput), out PortInput _, 20);
            allClosed &= st == NetStep.Closed && ses[i].CloseReason != null;
            if (i == 1) NetKit.Check(st == NetStep.Closed, $"{name}: peer disconnect detected ({ses[i].CloseReason})");
            ses[i].Dispose();
        }
        if (players > 2) NetKit.Check(allClosed, $"{name}: every client noticed the host leaving");
        return ok;
    }

    // netplaytest [rom]
    public static int Run(string[] a)
    {
        if (DebugMuteHostTest.Run(a) != 0) return 1; // a mute set before a session is cleared when it starts
        string rom = a.Length > 1 ? a[1] : "testroms/other/nestest.nes";
        Scenario("lockstep loopback", rom, 2, 600, 2, 0);
        Scenario("lockstep auto delay", rom, 2, 300, -1, 0);
        Scenario("rollback loopback, delay 0", rom, 2, 600, 0, 8);
        Scenario("rollback auto delay", rom, 2, 300, -1, 8);
        Scenario("rollback 40ms+jitter 30ms, 5% loss, paced 60 fps", rom, 2, 400, 1, 8, 40, 30, 0.05, paced: true);
        Scenario("lockstep 40ms+jitter 20ms, 5% loss", rom, 2, 300, 4, 0, 40, 20, 0.05);
        Scenario("3 players rollback", rom, 3, 400, 1, 8);
        Scenario("4 players rollback, 20ms+jitter, 3% loss", rom, 4, 400, 1, 8, 20, 10, 0.03);
        Scenario("session speed 150%, paced, 20ms+jitter, 3% loss", rom, 2, 450, 1, 8, 20, 10, 0.03, paced: true, speed: 150);
        Scenario("3 players at 150%, paced", rom, 3, 450, 1, 8, paced: true, speed: 150);
        SpeedRules(rom);

        if (!rom.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) // the mismatch test patches raw .nes bytes
        {
            var hn = NetKit.Fresh(rom);
            var data = File.ReadAllBytes(rom); data[^1] ^= 0xFF; data[20] ^= 0x55;
            var cn = new Nes(); cn.LoadCartridge(Cartridge.Load(cn, data, "other.nes"));
            var hu = new UdpTransport(0, AddressFamily.InterNetwork, true);
            var host = NetplaySession.CreateHost(hu, hn, new object(), new NetplayOptions { RomName = "HostGame" });
            var cts = new CancellationTokenSource(15000);
            var ht = Task.Run(() => { while (!cts.IsCancellationRequested && !host.Closed) { hu.WaitReceive(5); host.Service(); } });
            Exception? ce = null;
            try { NetplaySession.Join(new UdpTransport(0, AddressFamily.InterNetwork, true), new IPEndPoint(IPAddress.Loopback, hu.Port), cn, new object(), new NetplayOptions(), null, cts.Token); }
            catch (Exception e) { ce = e; }
            NetKit.Check(ce is NetplayException && ce.Message.Contains("ROM mismatch") && !host.IsRunning, "ROM CRC mismatch rejected: " + ce?.Message);

            // an old/new emulator version: the host answers with a readable rejection
            using var raw = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            raw.Client.ReceiveTimeout = 3000;
            var old = new byte[24]; old[0] = 0x52; old[1] = 0x4E; old[2] = 2; // a data header's size: smaller datagrams get no answer (amplification)
            raw.Send(old, old.Length, new IPEndPoint(IPAddress.Loopback, hu.Port));
            string reply = "";
            try { IPEndPoint? ep = null; var r = raw.Receive(ref ep); if (r.Length > 4 && r[3] == 1) reply = System.Text.Encoding.UTF8.GetString(r, 4, r.Length - 4); } catch { }
            NetKit.Check(reply.Contains("Protocol version mismatch"), "protocol version mismatch rejected: " + reply);
            cts.Cancel(); ht.Wait(); host.Dispose();
            ContentTests(rom); // NetplayTest.Content.cs: protocol 8 game announcement, auto-match, patch and game transfers
            LobbyTests(rom); // NetplayTest.Lobby.cs: hostile peers in the lobby, patch limits, deadlines
        }
        NetKit.Fail += CoreTest.BiosSuite("netplay"); // GBA: the host's BIOS wins, or the joiner is told which one it lacks
        Console.WriteLine(NetKit.Fail == 0 ? "netplaytest: all passed" : $"netplaytest: {NetKit.Fail} FAILED");
        return NetKit.Fail == 0 ? 0 : 1;
    }

    /// <summary>Real UDP: a guest of the previous protocol (5, before session speed) is turned away with a clear message; a guest in
    /// RetroAchievements hardcore cannot join a session below 100%; a hardcore host cannot open one.</summary>
    static void SpeedRules(string rom)
    {
        string? Join(NetplayOptions hostOpt, NetplayOptions guestOpt)
        {
            var hn = NetKit.Fresh(rom); var cn = NetKit.Fresh(rom);
            var hu = new UdpTransport(0, AddressFamily.InterNetwork, true);
            var host = NetplaySession.CreateHost(hu, hn, new object(), hostOpt);
            var cts = new CancellationTokenSource(15000);
            var ht = Task.Run(() => { while (!cts.IsCancellationRequested && !host.Closed) { hu.WaitReceive(5); host.Service(); } });
            string? msg = null;
            try
            {
                var g = NetplaySession.Join(new UdpTransport(0, AddressFamily.InterNetwork, true), new IPEndPoint(IPAddress.Loopback, hu.Port), cn, new object(), guestOpt, null, cts.Token);
                for (int i = 0; i < 200 && !host.IsRunning; i++) Thread.Sleep(5);
                if (!host.IsRunning) msg = "host did not start";
                g.Dispose();
            }
            catch (Exception e) { msg = e.Message; }
            cts.Cancel(); ht.Wait(); host.Dispose();
            return msg;
        }
        var old = Join(new NetplayOptions { RomName = "HostGame" }, new NetplayOptions { WireVersion = 5 });
        NetKit.Check(old != null && old.Contains("Protocol version mismatch") && old.Contains("you 5", StringComparison.Ordinal), $"guest with protocol 5 rejected: {old}");
        var hc = Join(new NetplayOptions { RomName = "HostGame", SpeedPercent = 75 }, new NetplayOptions { Hardcore = true });
        NetKit.Check(hc != null && hc.Contains("hardcore") && hc.Contains("75%"), $"hardcore guest refused a 75% session: {hc}");
        var ok = Join(new NetplayOptions { RomName = "HostGame", SpeedPercent = 125 }, new NetplayOptions { Hardcore = true });
        NetKit.Check(ok == null, $"hardcore guest joins a 125% session ({ok ?? "started"})");
        string? hostErr = null;
        try { NetplaySession.CreateHost(new UdpTransport(0, AddressFamily.InterNetwork, true), NetKit.Fresh(rom), new object(), new NetplayOptions { SpeedPercent = 50, Hardcore = true }).Dispose(); }
        catch (NetplayException e) { hostErr = e.Message; }
        NetKit.Check(hostErr != null && hostErr.Contains("hardcore"), $"hardcore host cannot open a 50% session: {hostErr}");
        string? range = null;
        try { NetplaySession.CreateHost(new UdpTransport(0, AddressFamily.InterNetwork, true), NetKit.Fresh(rom), new object(), new NetplayOptions { SpeedPercent = 400 }).Dispose(); }
        catch (NetplayException e) { range = e.Message; }
        NetKit.Check(range != null, $"session speed 400% refused: {range}");
    }
}
