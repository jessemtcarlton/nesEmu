using NesCore;
using NesCore.Pacing;
using NesCore.Systems;

/// <summary>
/// coretest: the system-neutral services run on a console that is not a NES (<see cref="TestCore"/>), through
/// <see cref="IConsoleCore"/> only: rewind, run-ahead, rollback netplay on the simulated network, movie record / save / load /
/// playback with a reset in the input, RAM search, achievement memory, pacing from the core's frame rate. Also checks the
/// NES's own adapter (input frame round trip, layout, memory spaces). Exit code 1 on any failure.
/// </summary>
static partial class CoreTest
{
    static int _fail;
    static void StereoChecks() => _fail += StereoTest.Run("core");

    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    /// <summary>Scripted input of frame k (changes every few frames, both ports, 10-button masks).</summary>
    static InputFrame Script(int k, int player = 0, int hold = 3)
    {
        uint x = (uint)(k / hold + player * 977 + 1) * 2654435761u;
        return TestCore.Frame((x >> 7) & 0x3FF, player == 0 ? (x >> 17) & 0x3FF : 0);
    }

    static uint FbHash(IConsoleCore c)
    {
        uint h = 2166136261;
        for (int i = 0; i < c.FrameWidth * c.FrameHeight; i++) h = (h ^ c.FrameBuffer[i]) * 16777619;
        return h;
    }

    public static int Run(string[] args)
    {
        _ = args;
        Determinism();
        Rewind();
        RewindSpeeds(); // CoreTest.RewindHistory.cs
        RewindLength();
        RunAheadCheck();
        Netplay(2, 10, 6, 0.05, 1);
        Netplay(2, 40, 25, 0.10, 2);
        Movies();
        StateLengths(); // CoreTest.StateHostile.cs
        Memory();
        Pacing();
        NesAdapter();
        GameBoyCore();
        SuperNesCore();
        GameBoyAdvanceCore();
        SegaCores(); // CoreTest.Sms.cs
        VirtualBoyCore(); // CoreTest.Vb.cs
        PokemonMiniCore(); // CoreTest.Pm.cs
        GameAndWatchCore(); // CoreTest.Gw.cs
        MegaDriveCore(); // CoreTest.Md.cs
        CommodoreCores(); // CoreTest.Cbm.cs
        MsxCores(); // CoreTest.Msx.cs
        MarsCore(); // CoreTest.Mars.cs
        PcEngineCore(); // CoreTest.Pce.cs
        TownsCore(); // CoreTest.FmTowns.cs (with FMTOWNS_ROMS)
        Ps1CoreChecks(); // CoreTest.Ps1.cs (with PS1_BIOS)
        N64CoreChecks(); // CoreTest.N64.cs
        SaturnCoreChecks(); // CoreTest.Saturn.cs
        BiosSuite("all");
        StereoChecks();
        Console.WriteLine(_fail == 0 ? "coretest: all passed" : $"coretest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void Determinism()
    {
        var a = new TestCore(); var b = new TestCore();
        for (int k = 0; k < 500; k++) { a.ApplyInput(Script(k)); a.RunFrame(); b.ApplyInput(Script(k)); b.RunFrame(); }
        var c = new TestCore();
        for (int k = 0; k < 500; k++) { c.ApplyInput(Script(k + 1)); c.RunFrame(); }
        Check(a.StateHash() == b.StateHash() && FbHash(a) == FbHash(b) && a.StateHash() != c.StateHash(),
            "test core: deterministic, and different input gives a different state");
    }

    static void Rewind()
    {
        var core = new TestCore();
        var rw = new RewindBuffer(seconds: 10);
        var hash = new uint[401]; var pic = new uint[401];
        for (int k = 1; k <= 400; k++)
        {
            core.ApplyInput(Script(k)); core.RunFrame();
            hash[k] = core.StateHash(); pic[k] = FbHash(core);
            rw.Capture(core);
        }
        bool ok = true;
        for (int k = 400; k > 300; k--)
        {
            // StepBack restores the snapshot after frame k-1 and re-renders frame k with the buttons it had (rewind's own pads)
            if (!rw.StepBack(core) || core.StateHash() != hash[k - 1] || FbHash(core) != pic[k]) { ok = false; Console.WriteLine($"      step back to {k - 1} differs"); break; }
        }
        Check(ok, "rewind: 100 steps back, every state and re-rendered picture equals the original frame (per-port buttons kept)");
        int before = rw.Count;
        bool sec = rw.RewindSeconds(core, 1.0);
        int went = before - rw.Count;
        int want = (int)Math.Round(core.FrameRate);
        Check(sec && Math.Abs(went - want) <= 1 && core.StateHash() == hash[300 - went],
            $"rewind: 1 second back = {went} frames at the core's {core.FrameRate:F4} fps (want {want})");
    }

    static void RunAheadCheck()
    {
        const int ahead = 2;
        var plain = new TestCore(); var fast = new TestCore();
        var buf = new MemoryStream();
        float[] sa = new float[4096], sb = new float[4096];
        var pics = new List<uint>();
        var fastPics = new List<uint>();
        bool states = true, audio = true;
        for (int k = 0; k < 600; k++)
        {
            var inp = Script(k, 0, 30);
            plain.ApplyInput(inp); plain.RunFrame(); pics.Add(FbHash(plain));
            fast.ApplyInput(inp); RunAhead.RunFrame(fast, ahead, buf); fastPics.Add(FbHash(fast));
            if (plain.StateHash() != fast.StateHash()) states = false;
            int na = plain.ReadSamples(sa), nb = fast.ReadSamples(sb);
            if (na != nb || !sa.AsSpan(0, na).SequenceEqual(sb.AsSpan(0, nb))) audio = false;
        }
        // where the input did not change for the next `ahead` frames, the run-ahead picture is the plain picture `ahead` frames later
        int compared = 0, same = 0;
        for (int k = 0; k + ahead < 600; k++)
        {
            if (Script(k, 0, 30) != Script(k + ahead, 0, 30)) continue;
            compared++;
            if (fastPics[k] == pics[k + ahead]) same++;
        }
        Check(states, "run-ahead: the timeline (state after every real frame) equals a plain run");
        Check(audio, "run-ahead: the audio is exactly the real frames' audio (speculative audio dropped)");
        Check(compared > 400 && same == compared, $"run-ahead: shows the picture {ahead} frames early ({same}/{compared} frames)");
        Check(fast.SpeculativeFrames == 600 * ahead && !fast.Speculating, $"run-ahead: {fast.SpeculativeFrames} speculative frames, speculation ended");
    }

    static void Netplay(int players, double lat, double jit, double loss, int seed)
    {
        const int n = 900, hold = 4;
        string name = $"netplay {players}P lat {lat}+{jit} loss {loss:P0}";
        var net = new SimNet(seed, lat, jit, loss);
        var cores = new TestCore[players]; var locks = new object[players]; var ses = new NetplaySession[players];
        for (int i = 0; i < players; i++) { cores[i] = new TestCore(); locks[i] = new object(); }
        for (int i = 0; i < 77; i++) { cores[0].ApplyInput(Script(i)); cores[0].RunFrame(); } // the host is somewhere in the game
        Func<double> clock = () => net.Now;
        ses[0] = NetplaySession.CreateHost(new SimTransport(net, 0), cores[0], locks[0],
            new NetplayOptions { Delay = 1, MaxRollback = 8, Players = players, PlayerName = "H", ClockMs = clock, ManualService = true });
        for (int i = 1; i < players; i++)
            ses[i] = NetplaySession.CreateJoin(new SimTransport(net, i), 0, cores[i], locks[i], new NetplayOptions { PlayerName = "C" + i, ClockMs = clock, ManualService = true });
        for (int t = 0; t < 20000 && !ses.All(s => s.IsRunning || s.Closed); t++) { net.Now += 1; foreach (var s in ses) s.Service(); }
        if (!ses.All(s => s.IsRunning)) { Check(false, name + ": handshake failed: " + string.Join("; ", ses.Select(s => s.CloseReason))); return; }
        byte[] start = cores[0].SaveState();
        Check(ses.All(s => Math.Abs(s.SessionFps - cores[0].FrameRate) < 1e-9), $"{name}: session paced at the core's {cores[0].FrameRate:F4} fps");
        long desync = -1;
        foreach (var s in ses) s.Desync += f => desync = f;
        var next = new double[players]; var frames = new int[players]; var sample = new int[players];
        while (frames.Any(f => f < n))
        {
            int i = -1;
            for (int k = 0; k < players; k++) if (frames[k] < n && (i < 0 || next[k] < next[i])) i = k;
            net.Now = Math.Max(net.Now, next[i]);
            foreach (var s in ses) s.Service();
            var st = ses[i].BeginFrame(Script(sample[i], ses[i].PlayerIndex, hold), out InputFrame merged, 0);
            if (st == NetStep.Closed) { Check(false, $"{name}: peer {i} closed: {ses[i].CloseReason}"); return; }
            if (st == NetStep.Stall) { next[i] += 1; continue; }
            sample[i]++;
            cores[i].ApplyInput(merged); cores[i].RunFrame(); ses[i].EndFrame();
            cores[i].ReadSamples(new float[4096]);
            frames[i]++;
            next[i] += 1000 / ses[i].SessionFps * (1 + 0.003 * i) * ses[i].FrameTimeScale;
        }
        for (int t = 0; t < 5000 && ses.Any(s => s.ConfirmedFrame < n - 1); t++) { net.Now += 1; foreach (var s in ses) s.Settle(); }
        for (int t = 0; t < 1000; t++) { net.Now += 1; foreach (var s in ses) s.Settle(); }

        // reference: one core fed the true merged inputs (the layout's merge: player k's port 1 becomes port k+1)
        var r = new TestCore();
        r.LoadState(start);
        int d = ses[0].Delay;
        var pp = new InputFrame[players];
        for (int k = 0; k < n; k++)
        {
            for (int p = 0; p < players; p++) pp[p] = r.Input.ForPlayer(p, k < d ? default : Script(k - d, p, hold));
            r.ApplyInput(r.Input.Merge(pp)); r.RunFrame();
        }
        bool same = cores.All(c => c.StateHash() == r.StateHash());
        long rb = ses.Sum(s => s.Rollbacks), resim = ses.Sum(s => s.ResimulatedFrames), spec = cores.Sum(c => c.SpeculativeFrames);
        Check(same && desync < 0 && rb > 0 && spec == resim && ses.Sum(s => s.HashesCompared) > 0,
            $"{name}: every peer == reference after {n} frames, rollbacks {rb} ({resim} frames re-simulated silently), no desync, hashes compared {ses.Sum(s => s.HashesCompared)}");
        foreach (var s in ses) s.Dispose();
    }

    static void Movies()
    {
        var core = new TestCore();
        var ses = new MovieSession();
        for (int k = 0; k < 50; k++) { core.ApplyInput(Script(k)); core.RunFrame(); }
        var battery = (byte[])core.BatteryRam!.Clone();
        var m = ses.StartRecording(core, fromPowerOn: true, author: "coretest");
        var hashes = new List<uint>();
        int lagFrames = 0;
        for (int k = 0; k < 400; k++)
        {
            if (k == 200) Check(ses.QueueReset(false), "movie: reset queued while recording");
            core.ApplyInput(ses.Process(Script(k)));
            core.RunFrame();
            ses.AfterFrame(core);
            if (core.LagFrame) lagFrames++;
            hashes.Add(core.StateHash());
        }
        ses.Stop(core);
        Check(core.Resets == 1 && m.Length == 400 && m.System == ConsoleSystem.Test && m.RomCrc == core.ContentCrc,
            $"movie: recorded {m.Length} frames on the {ConsoleSystems.Name(m.System)}, the reset went through the input ({core.Resets})");
        Check(m.LagFrameCount == lagFrames && lagFrames > 0, $"movie: lag frames from the core ({m.LagFrameCount} of {m.Length})");

        var loaded = Movie.FromBytes(m.ToBytes());
        Check(loaded.System == ConsoleSystem.Test && loaded.Length == 400 && loaded.Frames.SequenceEqual(m.Frames),
            "movie: file round trip keeps the system and every input frame");

        var play = new TestCore();
        // somewhere else, with the battery RAM the recorder had when it powered on (battery RAM survives a power cycle, as on a
        // real console): playback powers on
        for (int k = 0; k < 10; k++) { play.ApplyInput(Script(k + 5)); play.RunFrame(); }
        battery.CopyTo(play.BatteryRam!, 0);
        var ps = new MovieSession();
        ps.StartPlayback(play, loaded);
        bool ok = true;
        for (int k = 0; k < 400; k++)
        {
            play.ApplyInput(ps.Process(default(InputFrame))); // live input is ignored in read-only playback
            play.RunFrame();
            ps.AfterFrame(play);
            if (play.StateHash() != hashes[k]) { ok = false; Console.WriteLine($"      playback differs at frame {k}"); break; }
        }
        Check(ok && play.Resets == 1, "movie: playback on a fresh core reproduces every frame, reset included");

        // from a save state
        var mid = new TestCore();
        for (int k = 0; k < 123; k++) { mid.ApplyInput(Script(k)); mid.RunFrame(); }
        var rs = new MovieSession();
        var m2 = rs.StartRecording(mid, fromPowerOn: false);
        for (int k = 0; k < 100; k++) { mid.ApplyInput(rs.Process(Script(k, 0, 7))); mid.RunFrame(); }
        rs.Stop(mid);
        var back = new TestCore();
        var bs = new MovieSession();
        bs.StartPlayback(back, Movie.FromBytes(m2.ToBytes()));
        for (int k = 0; k < 100; k++) { back.ApplyInput(bs.Process(default(InputFrame))); back.RunFrame(); }
        Check(m2.StartState != null && back.StateHash() == mid.StateHash(), "movie: recording from a save state plays back identically");

        // a movie of another system is refused
        string? err = null;
        try { bs.StartPlayback(back, new Movie { RomCrc = back.ContentCrc }); } catch (InvalidDataException e) { err = e.Message; }
        Check(err != null && err.Contains("NES", StringComparison.Ordinal), $"movie: a NES movie is refused on another console ({err})");
        var nesCore = new TestCore(0x12345678);
        err = null;
        try { bs.StartPlayback(nesCore, loaded); } catch (InvalidDataException e) { err = e.Message; }
        Check(err != null && err.Contains("different ROM", StringComparison.Ordinal), $"movie: refused with a different game ({err})");
    }

    static void Memory()
    {
        var core = new TestCore();
        for (int k = 0; k < 30; k++) { core.ApplyInput(Script(k)); core.RunFrame(); }
        var rs = RamSearch.ForCore(core);
        Check(rs.SpaceSize == 256 + 32 && rs.Regions.Length == 2 && rs.ToCpu(0) == 0xC000 && rs.ToCpu(256) == 0xA000,
            "ram search: the core's searchable spaces at their base addresses");
        var ram = core.FindMemory(MemoryKind.WorkRam)!;
        ram.Poke(0x42, 0x99);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x99);
        bool found = Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0xC042);
        Check(found, $"ram search: finds a poked value ({rs.Count} results)");
        var ach = core.FindMemory(MemoryKind.Achievements)!;
        Check(ach.Peek(0x42) == 0x99 && ach.Peek(0x100) == core.BatteryRam![0] && ach.Peek(0x5000) == 0, "achievements: the core's memory map, out of range reads 0");
    }

    static void Pacing()
    {
        var core = new TestCore();
        Check(HostRate.PacedFps(false, core.FrameRate, false) == core.FrameRate && HostRate.PacedFps(true, core.FrameRate, false) == core.FrameRate
            && HostRate.AudioTempo(150, true, core.FrameRate, false) == 1.5,
            $"pacing: paced at the core's {core.FrameRate:F4} fps, \"50 Hz at 60\" does not apply");
        Check(HostRate.PacedFps(true, HostRate.PalFps, false) == HostRate.PacedFps(true, Region.Pal, false)
            && HostRate.AudioTempo(100, true, HostRate.PalFps, false) == HostRate.AudioTempo(100, true, Region.Pal, false)
            && HostRate.PacedFps(true, HostRate.NtscFps, false) == HostRate.PacedFps(true, Region.Ntsc, false),
            "pacing: frame-rate overloads equal the NES region ones exactly");
    }

    static void NesAdapter()
    {
        var p = new PortInput { Pad1 = 0x81, Pad2 = 0x42, Pad3 = 3, Pad4 = 4, Turbo = 0x5A, TurboPeriod = 6, ZapperX = 100, ZapperY = 200, Paddle = 77, PowerPad = 0xABC, Flags = 0x15 };
        var f = p.ToFrame();
        IConsoleCore nes = new Nes();
        var lay = nes.Input;
        Check(PortInput.FromFrame(f) == p && lay.GetButtons(f, 1) == 0x42 && lay.Ports.Count == 4 && lay.Ports[0].Buttons[3] == "Start",
            "nes: input frame round trip and layout");
        var merged = lay.Merge(new[] { p.ToFrame(), lay.ForPlayer(1, new PortInput { Pad1 = 0x11, Turbo = 0xFF, Pad2 = 9 }.ToFrame()) });
        Check(PortInput.FromFrame(merged) == NetplaySession.Merge(p, new PortInput { Pad1 = 0x11, Turbo = 0xFF, Pad2 = 9 }),
            "nes: layout merge equals the NES netplay merge");
        Check(nes.System == ConsoleSystem.Nes && nes.FrameRate == HostRate.NtscFps && nes.FindMemory("cpu") != null && nes.FindMemory(MemoryKind.SaveRam) == null,
            "nes: system, frame rate, memory spaces without a cartridge");
    }
}
