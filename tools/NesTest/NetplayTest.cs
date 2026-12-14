using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using NesCore;

/// <summary>Stream wrapper that delays everything written (latency + jitter), preserving order.</summary>
sealed class DelayStream : Stream
{
    readonly Stream _in;
    readonly BlockingCollection<(byte[] d, long due)> _q = new();
    readonly Thread _t;
    readonly int _lat, _jit; readonly Random _rnd;
    long _last;
    public DelayStream(Stream inner, int latencyMs, int jitterMs, int seed)
    {
        _in = inner; _lat = latencyMs; _jit = jitterMs; _rnd = new Random(seed);
        _t = new Thread(() =>
        {
            try
            {
                foreach (var (d, due) in _q.GetConsumingEnumerable())
                {
                    long wait = due - Environment.TickCount64;
                    if (wait > 0) Thread.Sleep((int)wait);
                    _in.Write(d, 0, d.Length); _in.Flush();
                }
            }
            catch { }
        }) { IsBackground = true };
        _t.Start();
    }
    public override void Write(byte[] b, int o, int c)
    {
        lock (_q)
        {
            long due = Environment.TickCount64 + _lat + (_jit > 0 ? _rnd.Next(_jit + 1) : 0);
            due = Math.Max(due, _last); _last = due;
            if (!_q.IsAddingCompleted) _q.Add((b.AsSpan(o, c).ToArray(), due));
        }
    }
    public override int Read(byte[] b, int o, int c) => _in.Read(b, o, c);
    public override void Flush() { }
    protected override void Dispose(bool d) { if (d) { try { _q.CompleteAdding(); } catch { } try { _in.Dispose(); } catch { } } base.Dispose(d); }
    public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
    public override void SetLength(long v) => throw new NotSupportedException();
}

static class NetplayTest
{
    static uint FbHash(Nes nes)
    {
        uint h = 2166136261;
        foreach (var px in nes.Ppu.FrameBuffer) h = (h ^ px) * 16777619;
        return h;
    }

    static Nes Fresh(string rom)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        return nes;
    }

    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    static (Stream host, Stream client) Pair(int lat, int jit)
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        var c = new TcpClient(); c.Connect(IPAddress.Loopback, ((IPEndPoint)l.LocalEndpoint).Port);
        var s = l.AcceptTcpClient(); l.Stop();
        Stream a = NetplayListener.Tune(s), b = NetplayListener.Tune(c);
        if (lat > 0) { a = new DelayStream(a, lat, jit, 1); b = new DelayStream(b, lat, jit, 2); }
        return (a, b);
    }

    static uint[] RunPeer(Nes nes, NetplaySession ses, object lk, bool host, int n, out string? err)
    {
        var h = new uint[n]; err = null;
        int sample = 0;
        for (int f = 0; f < n;)
        {
            var live = Script(sample, host);
            var st = ses.BeginFrame(live, out var merged, 20);
            if (st == NetStep.Closed) { err = "closed at " + f + ": " + ses.CloseReason; break; }
            if (st == NetStep.Stall) continue;
            sample++;
            lock (lk) { nes.ApplyInput(merged); nes.RunFrame(); ses.EndFrame(); }
            h[f++] = FbHash(nes);
        }
        return h;
    }

    // what each player's sampler returns for its k-th frame
    static PortInput Script(int k, bool host)
    {
        var p = MovieTest.Script(k, host ? 1 : 2);
        return new PortInput { Pad1 = host ? p.Pad1 : p.Pad2, Turbo = (byte)((k / 50) & 3) };
    }

    static bool Scenario(string name, string rom, int n, int lat, int jit, int delay)
    {
        var (sh, sc) = Pair(lat, jit);
        var hn = Fresh(rom); var cn = Fresh(rom);
        for (int i = 0; i < 77; i++) hn.RunFrame(); // host state is "mid-game"
        object hl = new(), cl = new();
        NetplaySession? hs = null, cs = null; Exception? he = null, ce = null;
        var t1 = Task.Run(() => { try { hs = NetplaySession.AcceptClient(sh, hn, hl, new NetplayOptions { Delay = delay, RomName = "rom", PlayerName = "H" }); } catch (Exception e) { he = e; } });
        var t2 = Task.Run(() => { try { cs = NetplaySession.Join(sc, cn, cl, new NetplayOptions { PlayerName = "C" }); } catch (Exception e) { ce = e; } });
        Task.WaitAll(t1, t2);
        if (hs == null || cs == null) { Check(false, name + ": handshake " + (he ?? ce)); return false; }
        bool desync = false;
        hs.Desync += f => desync = true; cs.Desync += f => desync = true;
        var refNes = Fresh(rom);
        lock (hl) refNes.LoadState(hn.SaveState());
        string? e1 = null, e2 = null;
        uint[] h1 = null!, h2 = null!;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var a = Task.Run(() => h1 = RunPeer(hn, hs, hl, true, n, out e1));
        var b = Task.Run(() => h2 = RunPeer(cn, cs, cl, false, n, out e2));
        Task.WaitAll(a, b);
        double secs = sw.Elapsed.TotalSeconds;
        int D = hs.Delay;
        var hr = new uint[n];
        for (int k = 0; k < n; k++)
        {
            var m = k < D ? NetplaySession.Merge(default, default) : NetplaySession.Merge(Script(k - D, true), Script(k - D, false));
            refNes.ApplyInput(m); refNes.RunFrame(); hr[k] = FbHash(refNes);
        }
        Thread.Sleep(300); // let the last hash messages arrive
        bool ok = e1 == null && e2 == null && h1.SequenceEqual(h2) && h1.SequenceEqual(hr) && !desync;
        var ms1 = new MemoryStream(); var ms2 = new MemoryStream(); var ms3 = new MemoryStream();
        hn.SaveStateRaw(ms1); cn.SaveStateRaw(ms2); refNes.SaveStateRaw(ms3);
        bool state = NetplaySession.StateHash(hn) == NetplaySession.StateHash(cn) && NetplaySession.StateHash(hn) == NetplaySession.StateHash(refNes)
            && ms1.ToArray().AsSpan().SequenceEqual(ms3.ToArray()) && ms2.ToArray().AsSpan().SequenceEqual(ms3.ToArray());
        Check(ok && state, $"{name}: {n} frames, delay {D}, rtt {hs.RttMs:F1}ms, {n / secs:F0} fps, frame hashes equal host/client/single-instance, states equal, no desync (hashEq={h1.SequenceEqual(h2)} ref={h1.SequenceEqual(hr)} desync={desync} state={state}) {e1}{e2}");
        string? reason = null; cs.Disconnected += r => reason = r;
        hs.Dispose();
        var st = NetStep.Run;
        for (int i = 0; i < 100 && st != NetStep.Closed; i++) st = cs.BeginFrame(default, out _, 20);
        reason ??= cs.CloseReason; Check(st == NetStep.Closed && reason != null, name + ": peer disconnect detected (" + reason + ")");
        cs.Dispose();
        return ok;
    }

    // netplaytest [rom]
    public static int Run(string[] a)
    {
        string rom = a.Length > 1 ? a[1] : "testroms/other/nestest.nes";
        Scenario("loopback", rom, 600, 0, 0, 2);
        Scenario("auto delay", rom, 300, 0, 0, 0);
        Scenario("latency 40ms+jitter 30ms", rom, 400, 40, 30, 5);
        Scenario("latency 100ms", rom, 300, 100, 20, 8);

        if (!rom.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) // the mismatch test patches raw .nes bytes
        {
            var (sh, sc) = Pair(0, 0);
            var hn = Fresh(rom);
            var data = File.ReadAllBytes(rom); data[^1] ^= 0xFF; data[20] ^= 0x55;
            var cn = new Nes(); cn.LoadCartridge(Cartridge.Load(cn, data, "other.nes"));
            Exception? he = null, ce = null;
            var t1 = Task.Run(() => { try { NetplaySession.AcceptClient(sh, hn, new object(), new NetplayOptions { RomName = "HostGame" }); } catch (Exception e) { he = e; } });
            var t2 = Task.Run(() => { try { NetplaySession.Join(sc, cn, new object(), new NetplayOptions()); } catch (Exception e) { ce = e; } });
            Task.WaitAll(t1, t2);
            Check(he is NetplayException && ce is NetplayException && ce.Message.Contains("ROM mismatch"), "ROM CRC mismatch rejected on both sides: " + ce?.Message);
        }
        Console.WriteLine(_fail == 0 ? "netplaytest: all passed" : $"netplaytest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }
}
