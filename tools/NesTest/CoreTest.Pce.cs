using NesCore;
using NesCore.Achievements;
using NesCore.Systems;
using PceCore;

/// <summary>
/// coretest on the PC Engine core (BeamRacer's own test card, PceCore.PceTestCard, on a PC Engine and on a SuperGrafx; Bomberman
/// from the ROM set too when it is there, a five-player multitap game): determinism, rewind, run-ahead, five-player rollback
/// netplay, movies with five pads and a power cycle, damaged-state refusal, RAM search and the achievements map, through
/// <see cref="IConsoleCore"/> only. The Game Boy checks are system-neutral and are reused.
/// </summary>
static partial class CoreTest
{
    const string PceSetGame = @"X:\Emulators\Roms\NEC - PC Engine - TurboGrafx-16\Bomberman (USA).zip";

    static void PcEngineCore()
    {
        var card = PceTestCard.Build();
        foreach (bool sgx in new[] { false, true })
        {
            Func<IConsoleCore?> make = () =>
            {
                var p = new Pce { SampleRate = 48000, Multitap = true };
                p.Load(card, sgx, "test card (Japan).pce");
                p.Multitap = true;
                return p;
            };
            PceChecks(make, sgx ? "SuperGrafx test card" : "PC Engine test card", sgx ? ConsoleSystem.SuperGrafx : ConsoleSystem.PcEngine);
        }
        if (File.Exists(PceSetGame))
        {
            var (data, name) = PceTest.ReadRom(PceSetGame);
            Func<IConsoleCore?> make = () =>
            {
                var p = new Pce { SampleRate = 48000 };
                p.Load(data, false, name);
                p.Multitap = true;
                return p;
            };
            PceNetplay(make, "Bomberman (USA)", 5);
        }
    }

    static void PceChecks(Func<IConsoleCore?> make, string sys, ConsoleSystem want)
    {
        var probe = make()!;
        for (int i = 0; i < 120; i++) probe.RunFrame();
        Check(probe.System == want && probe.FrameRate is > 59.7 and < 60.2 && probe.FrameWidth == 256 && probe.FrameHeight == 240
            && probe.AudioChannels == 2 && probe.Input.Ports.Count == 5 && probe.Input.FlagsOffset == 11 && probe.Input.Ports[0].Buttons.Count == 14,
            $"{sys}: system, {probe.FrameRate:F4} fps, {probe.FrameWidth}x{probe.FrameHeight}, {probe.AudioChannels} channels, {probe.Input.Ports.Count} ports of {probe.Input.Ports[0].Buttons.Count} buttons, flags at byte 11");
        GbDeterminism(make, sys);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        PceNetplay(make, sys, 5);
        GbMovies(make, sys);
        PceMovie5(make, sys);
        PceDamagedState(make()!, sys);
        StateFileMutations(make, sys, 40);
        PceMemory(make()!, sys);
    }

    /// <summary>A frame with every one of the five pads pressing something (a different pattern per pad).</summary>
    static InputFrame PceScript(int k, int pads = 5)
    {
        var f = new InputFrame();
        for (int p = 0; p < pads; p++)
        {
            uint x = (uint)(k / 3 + p * 977 + 1) * 2654435761u;
            f[p * 2] = (byte)(x >> 9);
            f[p * 2 + 1] = (byte)((x >> 17) & 0x3F);
        }
        return f;
    }

    /// <summary>Rollback netplay with <paramref name="players"/> peers (the multitap's five): every peer ends equal to a reference
    /// that applies the merged inputs.</summary>
    static void PceNetplay(Func<IConsoleCore?> make, string sys, int players)
    {
        const int n = 600, hold = 4;
        string name = $"{sys}: netplay {players}P lat 30+20 loss 8%";
        var net = new SimNet(11, 30, 20, 0.08);
        var cores = new IConsoleCore[players]; var locks = new object[players]; var ses = new NetplaySession[players];
        for (int i = 0; i < players; i++) { cores[i] = make()!; locks[i] = new object(); }
        for (int i = 0; i < 61; i++) { cores[0].ApplyInput(GbScript(i)); cores[0].RunFrame(); }
        Func<double> clock = () => net.Now;
        ses[0] = NetplaySession.CreateHost(new SimTransport(net, 0), cores[0], locks[0],
            new NetplayOptions { Delay = 1, MaxRollback = 8, Players = players, PlayerName = "H", ClockMs = clock, ManualService = true });
        for (int i = 1; i < players; i++)
            ses[i] = NetplaySession.CreateJoin(new SimTransport(net, i), 0, cores[i], locks[i], new NetplayOptions { PlayerName = "C" + i, ClockMs = clock, ManualService = true });
        for (int t = 0; t < 40000 && !ses.All(s => s.IsRunning || s.Closed); t++) { net.Now += 1; foreach (var s in ses) s.Service(); }
        if (!ses.All(s => s.IsRunning)) { Check(false, name + ": handshake failed: " + string.Join("; ", ses.Select(s => s.CloseReason))); foreach (var s in ses) s.Dispose(); return; }
        byte[] start = cores[0].SaveState();
        long desync = -1;
        foreach (var s in ses) s.Desync += f => desync = f;
        var next = new double[players]; var frames = new int[players]; var sample = new int[players];
        var drain = new float[8192];
        while (frames.Any(f => f < n))
        {
            int i = -1;
            for (int j = 0; j < players; j++) if (frames[j] < n && (i < 0 || next[j] < next[i])) i = j;
            net.Now = Math.Max(net.Now, next[i]);
            foreach (var s in ses) s.Service();
            var st = ses[i].BeginFrame(GbScript(sample[i], ses[i].PlayerIndex, hold), out InputFrame merged, 0);
            if (st == NetStep.Closed) { Check(false, $"{name}: peer {i} closed: {ses[i].CloseReason}"); foreach (var s in ses) s.Dispose(); return; }
            if (st == NetStep.Stall) { next[i] += 1; continue; }
            sample[i]++;
            cores[i].ApplyInput(merged); cores[i].RunFrame(); ses[i].EndFrame();
            cores[i].ReadSamples(drain);
            frames[i]++;
            next[i] += 1000 / ses[i].SessionFps * (1 + 0.003 * i) * ses[i].FrameTimeScale;
        }
        for (int t = 0; t < 8000 && ses.Any(s => s.ConfirmedFrame < n - 1); t++) { net.Now += 1; foreach (var s in ses) s.Settle(); }
        for (int t = 0; t < 1000; t++) { net.Now += 1; foreach (var s in ses) s.Settle(); }

        var r = make()!;
        r.LoadState(start);
        int d = ses[0].Delay;
        var pp = new InputFrame[players];
        for (int k = 0; k < n; k++)
        {
            for (int p = 0; p < players; p++) pp[p] = r.Input.ForPlayer(p, k < d ? default : GbScript(k - d, p, hold));
            r.ApplyInput(r.Input.Merge(pp)); r.RunFrame();
        }
        bool same = cores.All(c => c.StateHash() == r.StateHash());
        bool fifth = r.GetPortButtons(4) != 0 || Enumerable.Range(0, 40).Any(k => r.Input.Merge(Enumerable.Range(0, players).Select(p => r.Input.ForPlayer(p, GbScript(k, p, hold))).ToArray())[8] != 0);
        long rb = ses.Sum(s => s.Rollbacks);
        Check(same && desync < 0 && rb > 0 && fifth,
            $"{name}: all {players} peers == reference after {n} frames, {rb} rollbacks, no desync, player 5's pad reaches port 5");
        foreach (var s in ses) s.Dispose();
    }

    /// <summary>A movie with all five pads pressed replays on another core frame for frame.</summary>
    static void PceMovie5(Func<IConsoleCore?> make, string sys)
    {
        var core = make()!;
        var ses = new MovieSession();
        var m = ses.StartRecording(core, fromPowerOn: true, author: "coretest");
        var hashes = new List<uint>();
        for (int k = 0; k < 240; k++)
        {
            core.ApplyInput(ses.Process(PceScript(k)));
            core.RunFrame();
            ses.AfterFrame(core);
            hashes.Add(core.StateHash());
        }
        ses.Stop(core);
        var loaded = Movie.FromBytes(m.ToBytes());
        bool all5 = Enumerable.Range(0, 5).All(p => loaded.Frames.Any(f => f[p * 2] != 0));
        var play = make()!;
        var ps = new MovieSession();
        ps.StartPlayback(play, loaded);
        bool ok = true;
        for (int k = 0; k < 240; k++)
        {
            play.ApplyInput(ps.Process(default(InputFrame)));
            play.RunFrame();
            ps.AfterFrame(play);
            if (play.StateHash() != hashes[k]) { ok = false; break; }
        }
        Check(all5 && ok, $"{sys}: a movie with five pads keeps every pad and replays identically");
    }

    static void PceDamagedState(IConsoleCore core, string sys)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(PceScript(k)); core.RunFrame(); }
        var st = core.SaveState();
        uint h = core.StateHash();
        int refused = 0, tries = 0;
        var rnd = new Random(7);
        for (int t = 0; t < 40; t++)
        {
            var bad = (byte[])st.Clone();
            int at = 24 + rnd.Next(bad.Length - 24);
            bad[at] ^= (byte)(1 + rnd.Next(255));
            tries++;
            try { core.LoadState(bad); } catch (InvalidDataException) { refused++; }
            if (core.StateHash() != h) core.LoadState(st); // an accepted change must still be a loadable state
        }
        bool wrongGame = false;
        var other = new Pce();
        other.Load(PceTestCard.Build().Select((b, i) => i == 0x100 ? (byte)(b ^ 1) : b).ToArray(), false);
        try { other.LoadState(st); } catch (InvalidDataException e) { wrongGame = e.Message.Contains("another game", StringComparison.Ordinal); }
        core.LoadState(st);
        Check(refused > 0 && core.StateHash() == h && wrongGame,
            $"{sys}: damaged states refused ({refused} of {tries} flipped bytes), the console unchanged; another game's state refused");
    }

    static void PceMemory(IConsoleCore core, string sys)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var bus = core.FindMemory(MemoryKind.Bus)!;
        var ram = core.Memory.First(m => m.Name == "ram");
        ram.Poke(0x1235, 0x99);
        var rs = RamSearch.ForCore(core);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x99);
        bool found = Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0x1F1235);
        Check(found && bus.Peek(0x1F1235) == 0x99, $"{sys}: ram search finds a value poked at 1F1235h ({rs.Count} results)");
        var ach = core.FindMemory(MemoryKind.Achievements)!;
        Check(ach.Peek(0x1235) == 0x99 && ach.Size == AchievementSession.MemoryMapSize(core.System),
            $"{sys}: achievements map: work RAM at 0, {ach.Size:X} bytes as rcheevos' map");
        Check(AchievementSession.ConsoleId(core.System) == 8u, $"{sys}: RetroAchievements console id 8");
    }
}
