using System.Diagnostics;
using NesCore;

/// <summary>Deterministic in-process network with a virtual clock: per-datagram latency + uniform jitter (so datagrams reorder) and random loss.</summary>
sealed class SimNet
{
    public double Now;
    readonly Random _rnd;
    public double Latency, Jitter, Loss;
    readonly List<(double due, long seq, int from, int to, byte[] d)> _air = new();
    long _seq;
    public long Sent, Dropped;
    public SimNet(int seed, double lat, double jit, double loss) { _rnd = new Random(seed); Latency = lat; Jitter = jit; Loss = loss; }

    public void Send(int from, int to, ReadOnlySpan<byte> d)
    {
        Sent++;
        if (_rnd.NextDouble() < Loss) { Dropped++; return; }
        _air.Add((Now + Latency + _rnd.NextDouble() * Jitter, _seq++, from, to, d.ToArray()));
    }

    public bool TryReceive(int me, out int from, out byte[] d)
    {
        int best = -1;
        for (int i = 0; i < _air.Count; i++)
        {
            var a = _air[i];
            if (a.to != me || a.due > Now) continue;
            if (best < 0 || a.due < _air[best].due || (a.due == _air[best].due && a.seq < _air[best].seq)) best = i;
        }
        if (best < 0) { from = 0; d = null!; return false; }
        (from, d) = (_air[best].from, _air[best].d);
        _air.RemoveAt(best);
        return true;
    }
}

sealed class SimTransport : INetplayTransport
{
    readonly SimNet _net; readonly int _me;
    public SimTransport(SimNet net, int me) { _net = net; _me = me; }
    public void Send(object to, ReadOnlySpan<byte> datagram) => _net.Send(_me, (int)to, datagram);
    public bool TryReceive(out object from, out byte[] datagram) { bool ok = _net.TryReceive(_me, out int f, out datagram); from = f; return ok; }
    public bool WaitReceive(int ms) => false;
    public void Dispose() { }
}

/// <summary>
/// rollbacktest [rom] [--cost-rom rom]... [--cost-only]: rollback netplay on a deterministic simulated network (virtual time, every peer paced at
/// 60 fps with slightly different clocks) - every side must end bit-identical to a single instance fed the true inputs, with rollbacks
/// actually happening, no desync and confirmed-frame hashes exchanged; plus a forced desync, determinism and the rollback cost.
/// </summary>
static class RollbackTest
{
    sealed record Result(bool Ok, long Rollbacks, long Frames, int MaxDepth, long Hashes, long Stalls, string Sig);

    static Result Scenario(string name, string rom, int players, int n, int delay, int window, double lat, double jit, double loss, int seed,
        int hold = 8, bool forceDesync = false, double hostSkewMs = 0, int speed = 100, int changeAt = -1, int newSpeed = 0, bool clientHardcore = false)
    {
        var net = new SimNet(seed, lat, jit, loss);
        var nes = new Nes[players]; var locks = new object[players]; var ses = new NetplaySession[players];
        for (int i = 0; i < players; i++) { nes[i] = NetKit.Fresh(rom); locks[i] = new object(); }
        for (int i = 0; i < 77; i++) nes[0].RunFrame();
        Func<double> clock = () => net.Now;
        ses[0] = NetplaySession.CreateHost(new SimTransport(net, 0), nes[0], locks[0],
            new NetplayOptions { Delay = delay, MaxRollback = window, Players = players, PlayerName = "H", ClockMs = clock, ManualService = true, SpeedPercent = speed });
        for (int i = 1; i < players; i++)
            ses[i] = NetplaySession.CreateJoin(new SimTransport(net, i), 0, nes[i], locks[i], new NetplayOptions { PlayerName = "C" + i, ClockMs = clock, ManualService = true, Hardcore = clientHardcore && i == 1 });
        for (int t = 0; t < 20000 && !ses.All(s => s.IsRunning || s.Closed); t++) { net.Now += 1; foreach (var s in ses) s.Service(); }
        if (!ses.All(s => s.IsRunning)) { NetKit.Check(false, name + ": handshake failed: " + string.Join("; ", ses.Select(s => s.CloseReason))); return new(false, 0, 0, 0, 0, 0, ""); }
        byte[] start = nes[0].SaveState();
        long desyncAt = -1;
        foreach (var s in ses) s.Desync += f => { if (desyncAt < 0) desyncAt = f; };

        double frameMs = 1000 / ses[0].SessionFps; // the session rate (60.0988 x session speed)
        double t0 = net.Now;
        long announced = -1;
        var switchedAt = new long[players]; Array.Fill(switchedAt, -1);
        for (int i = 0; i < players; i++) { int k = i; ses[i].SpeedChanged += (_, _) => switchedAt[k] = ses[k].Frame; }
        var next = new double[players]; var frames = new int[players]; var sample = new int[players];
        var drift = new double[players];
        for (int i = 0; i < players; i++) { next[i] = net.Now + (i == 0 ? hostSkewMs : 0); drift[i] = 1 + (i == 0 ? 0.004 : -0.003 * i); } // host clock slower, clients faster
        var buf = new float[8192];
        int maxSamples = 0;
        var sw = Stopwatch.StartNew();
        while (frames.Any(f => f < n))
        {
            int i = -1;
            for (int k = 0; k < players; k++) if (frames[k] < n && (i < 0 || next[k] < next[i])) i = k;
            net.Now = Math.Max(net.Now, next[i]);
            foreach (var s in ses) s.Service();
            var st = ses[i].BeginFrame(NetKit.Script(sample[i], ses[i].PlayerIndex, hold), out var merged, 0);
            if (st == NetStep.Closed) { NetKit.Check(false, $"{name}: peer {i} closed: {ses[i].CloseReason}"); return new(false, 0, 0, 0, 0, 0, ""); }
            if (st == NetStep.Stall) { next[i] += 1; continue; }
            if (i == 0 && frames[0] == changeAt)
            {
                var err = ses[0].RequestSpeed(newSpeed, false);
                if (clientHardcore) { NetKit.Check(err != null && err.Contains("hardcore"), $"{name}: host request for {newSpeed}% refused: {err}"); changeAt = -1; }
                else { NetKit.Check(err == null, $"{name}: speed change request accepted ({err ?? "ok"})"); announced = ses[0].PendingSpeed?.Frame ?? -1; }
            }
            sample[i]++;
            nes[i].ApplyInput(merged); nes[i].RunFrame(); ses[i].EndFrame();
            if (forceDesync && i == 1 && frames[i] >= 200) nes[i].Poke(0x07F0, 0x5A); // the client's RAM drifts away
            int ns = nes[i].Apu.ReadSamples(buf);
            if (frames[i] > 5) maxSamples = Math.Max(maxSamples, ns);
            frames[i]++;
            next[i] += 1000 / ses[i].SessionFps * drift[i] * ses[i].FrameTimeScale; // each peer at its session rate, switched on the agreed frame
        }
        double tRun = net.Now; // end of the paced run (the settling below advances the clock too)
        // settle: deliver the last inputs, apply the last rollbacks
        for (int t = 0; t < 5000 && ses.Any(s => s.ConfirmedFrame < n - 1); t++) { net.Now += 1; foreach (var s in ses) s.Settle(); }
        for (int t = 0; t < 1000; t++) { net.Now += 1; foreach (var s in ses) s.Settle(); }
        double secs = sw.Elapsed.TotalSeconds;
        double simSecs = (tRun - t0) / 1000;
        if (speed != 100 && changeAt < 0)
        {
            // the simulated time for n frames follows the session rate (clocks differ by up to 0.4%, time sync and stalls add a little)
            double fps = n / simSecs, want = 60.0988 * speed / 100;
            NetKit.Check(Math.Abs(fps / want - 1) < 0.03 && ses.All(s => s.SpeedPercent == speed), $"{name}: every peer at {speed}%: {fps:F1} fps simulated (want {want:F1})");
        }
        if (changeAt >= 0)
        {
            bool sameFrame = announced > changeAt && switchedAt.All(f => f == announced) && ses.All(s => s.SpeedPercent == newSpeed && s.SpeedFrom == announced);
            NetKit.Check(sameFrame, $"{name}: {speed}% -> {newSpeed}% announced at frame {changeAt} for frame {announced}, applied at {string.Join("/", switchedAt)}");
        }

        if (forceDesync)
        {
            bool ok = desyncAt > 200 && desyncAt <= 200 + 3 * NetplaySession.HashInterval;
            NetKit.Check(ok, $"{name}: desync detected at frame {desyncAt} (client RAM poked from frame 200)");
            return new(ok, 0, 0, 0, 0, 0, "");
        }
        int D = ses[0].Delay;
        var refNes = NetKit.Reference(rom, start, n, D, players, hold, out _);
        // per-frame audio: a re-simulated frame's samples must never reach the output (one frame's worth per host frame)
        var plain = NetKit.Fresh(rom); int plainMax = 0;
        for (int k = 0; k < 120; k++) { plain.RunFrame(); if (k > 5) plainMax = Math.Max(plainMax, plain.Apu.ReadSamples(buf)); else plain.Apu.ReadSamples(buf); }
        bool audioOk = maxSamples <= plainMax + 2;
        var same = Enumerable.Range(0, players).Select(i => NetKit.SameState(nes[i], refNes)).ToArray();
        bool states = same.All(x => x);
        if (!states) Console.WriteLine($"      per-peer state==reference: {string.Join(",", same)}; frames {string.Join(",", ses.Select(s => s.Frame))}, confirmed {string.Join(",", ses.Select(s => s.ConfirmedFrame))}, hashes {string.Join(",", nes.Select(x => NetplaySession.StateHash(x).ToString("X8")))} ref {NetplaySession.StateHash(refNes):X8}");
        if (!states)
        {
            var m1 = new MemoryStream(); var m2 = new MemoryStream(); nes[0].SaveStateRaw(m1); refNes.SaveStateRaw(m2);
            var b1 = m1.ToArray(); var b2 = m2.ToArray();
            var diffs = Enumerable.Range(0, Math.Min(b1.Length, b2.Length)).Where(i => b1[i] != b2[i]).Take(20).ToList();
            Console.WriteLine($"      len {b1.Length}/{b2.Length} diffs at {string.Join(",", diffs.Select(i => $"{i}:{b1[i]:X2}/{b2[i]:X2}"))}; last input {Convert.ToHexString(nes[0].LastInput.ToBytes())} vs {Convert.ToHexString(refNes.LastInput.ToBytes())}");
        }
        long rb = ses.Sum(s => s.Rollbacks), rf = ses.Sum(s => s.ResimulatedFrames), cmp = ses.Sum(s => s.HashesCompared), stalls = ses.Sum(s => s.StallCount);
        int depth = ses.Max(s => s.MaxRollbackFramesSeen);
        bool expectRollback = window > 0 && (lat + jit) / frameMs > delay + 0.5;
        bool good = states && desyncAt < 0 && cmp >= players - 1 && audioOk && (!expectRollback || rb > 0) && depth <= window && (window > 0 || rb == 0);
        string sig = $"{rb}/{rf}/{depth}/{stalls}/{NetplaySession.StateHash(nes[0]):X8}";
        NetKit.Check(good, $"{name}: {players}P {n} fr, delay {D}, window {window}, lat {lat}+{jit}ms loss {loss:P0} ({net.Dropped}/{net.Sent} dropped): " +
            $"rollbacks {rb} ({rf} frames re-simulated, deepest {depth}), stalls {stalls}, adv {string.Join("/", ses.Select(s => s.FrameAdvantage.ToString("+0.0;-0.0")))}, " +
            $"hashes compared {cmp}, final states == reference {states}, audio/frame {maxSamples}<={plainMax} ({secs:F1}s)");
        foreach (var s in ses) s.Dispose();
        return new(good, rb, rf, depth, cmp, stalls, sig);
    }

    /// <summary>Cost of one rollback of each of <paramref name="depths"/> frames on this core: load the snapshot, re-run (and re-snapshot) depth frames silently.</summary>
    static void Cost(string rom, int[] depths)
    {
        var nes = NetKit.Fresh(rom);
        for (int i = 0; i < 300; i++) { nes.ApplyInput(NetKit.Script(i, 0, 8)); nes.RunFrame(); }
        var snaps = Enumerable.Range(0, 16).Select(_ => new MemoryStream()).ToArray();
        // warm up
        for (int w = 0; w < 30; w++) { nes.SaveStateRaw(snaps[0]); nes.RunFrame(); nes.LoadStateRaw(new ReadOnlyMemory<byte>(snaps[0].GetBuffer(), 0, (int)snaps[0].Length), true); }
        var sw = Stopwatch.StartNew();
        const int reps = 60;
        for (int r = 0; r < reps; r++) { nes.ApplyInput(NetKit.Script(r, 0, 8)); nes.RunFrame(); }
        double frame = sw.Elapsed.TotalMilliseconds / reps;
        sw.Restart();
        for (int r = 0; r < reps; r++) nes.SaveStateRaw(snaps[r & 15]);
        double save = sw.Elapsed.TotalMilliseconds / reps;
        Console.WriteLine($"INFO  cost [{Path.GetFileName(rom)}]: frame {frame:F2} ms, raw snapshot {save:F3} ms ({snaps[0].Length} bytes)");
        foreach (int depth in depths)
        {
            var times = new List<double>();
            for (int r = 0; r < 20; r++)
            {
                nes.SaveStateRaw(snaps[0]);
                for (int k = 0; k < depth; k++) { nes.ApplyInput(NetKit.Script(k, 0, 8)); nes.RunFrame(); }
                long t0 = Stopwatch.GetTimestamp();
                nes.LoadStateRaw(new ReadOnlyMemory<byte>(snaps[0].GetBuffer(), 0, (int)snaps[0].Length), true);
                nes.RunSilently(() =>
                {
                    for (int k = 0; k < depth; k++) { if (k > 0) nes.SaveStateRaw(snaps[k]); nes.ApplyInput(NetKit.Script(k + 1, 0, 8)); nes.RunFrame(); }
                });
                nes.SaveStateRaw(snaps[depth & 15]); nes.ApplyInput(default); nes.RunFrame(); // + the new frame and its snapshot
                times.Add((Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency);
                nes.Apu.ReadSamples(new float[16384]);
            }
            times.Sort();
            double med = times[times.Count / 2], worst = times[^1];
            Console.WriteLine($"INFO  rollback {depth,2} frames + new frame: median {med:F2} ms, worst {worst:F2} ms (frame budget 16.64 ms: {(med < 16.64 ? "fits" : "DOES NOT FIT")})");
        }
    }

    public static int Run(string[] a)
    {
        string rom = a.Length > 1 && !a[1].StartsWith("--") ? a[1] : "testroms/other/nestest.nes";
        var costRoms = new List<string> { rom };
        for (int i = 1; i < a.Length - 1; i++) if (a[i] == "--cost-rom") costRoms.Add(a[i + 1]);

        if (a.Contains("--cost-only")) { foreach (var cr in costRoms) Cost(cr, new[] { 1, 2, 4, 6, 7, 8, 10, 15 }); return 0; }
        Scenario("LAN 2ms", rom, 2, 600, -1, 8, 2, 1, 0, 1);
        Scenario("delay 0, 30ms+10ms jitter", rom, 2, 600, 0, 8, 30, 10, 0, 2);
        Scenario("50ms+20ms jitter, 5% loss", rom, 2, 900, 1, 8, 50, 20, 0.05, 3);
        Scenario("auto delay, 100ms+30ms jitter, 10% loss", rom, 2, 900, -1, 8, 100, 30, 0.10, 4);
        Scenario("fast input changes, 40ms", rom, 2, 600, 1, 8, 40, 15, 0.02, 5, hold: 2);
        Scenario("host starts 120 ms late (time sync)", rom, 2, 900, 1, 8, 30, 5, 0, 6, hostSkewMs: 120);
        Scenario("lockstep (window 0), 40ms, 5% loss", rom, 2, 400, -1, 0, 40, 10, 0.05, 7);
        Scenario("3 players, 40ms+10ms, 3% loss", rom, 3, 600, 1, 8, 40, 10, 0.03, 8);
        Scenario("4 players, 30ms+20ms, 5% loss", rom, 4, 600, 1, 8, 30, 20, 0.05, 9);
        Scenario("window 15, 150ms+40ms", rom, 2, 600, 2, 15, 150, 40, 0.02, 10);
        Scenario("forced desync", rom, 2, 500, 1, 8, 30, 10, 0, 11, forceDesync: true);
        Scenario("session speed 150%, 40ms+10ms, 3% loss", rom, 2, 900, 1, 8, 40, 10, 0.03, 13, speed: 150);
        Scenario("3 players at 150%, 30ms+10ms", rom, 3, 900, 1, 8, 30, 10, 0.02, 14, speed: 150);
        Scenario("4 players at 200%, 20ms+10ms", rom, 4, 600, 1, 8, 20, 10, 0.02, 15, speed: 200);
        Scenario("speed change 100% -> 150% mid-session, 3 players, 50ms+20ms, 5% loss", rom, 3, 900, 1, 8, 50, 20, 0.05, 16, changeAt: 300, newSpeed: 150);
        Scenario("speed change 150% -> 75% mid-session", rom, 2, 900, 1, 8, 30, 10, 0.02, 17, speed: 150, changeAt: 250, newSpeed: 75);
        Scenario("hardcore guest: host's change to 75% refused", rom, 2, 500, 1, 8, 20, 5, 0, 18, changeAt: 200, newSpeed: 75, clientHardcore: true);
        var r1 = Scenario("determinism run A", rom, 2, 400, 1, 8, 45, 25, 0.05, 12);
        var r2 = Scenario("determinism run B", rom, 2, 400, 1, 8, 45, 25, 0.05, 12);
        NetKit.Check(r1.Sig == r2.Sig && r1.Sig.Length > 0, $"same seed -> same rollbacks/stalls/state ({r1.Sig} vs {r2.Sig})");

        foreach (var cr in costRoms) Cost(cr, new[] { 1, 2, 4, 6, 8, 10, 15 });
        Console.WriteLine(NetKit.Fail == 0 ? "rollbacktest: all passed" : $"rollbacktest: {NetKit.Fail} FAILED");
        return NetKit.Fail == 0 ? 0 : 1;
    }
}
