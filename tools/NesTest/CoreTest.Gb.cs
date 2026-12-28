using GbCore;
using NesCore;
using NesCore.Systems;

/// <summary>
/// coretest on the real Game Boy core (blargg's dmg_sound on a DMG and cgb_sound on a Color, from testroms/gb): rewind, run-ahead,
/// rollback netplay on the simulated network, movies with a power cycle in the input, RAM search and the achievements map,
/// through <see cref="IConsoleCore"/> only, every check deterministic.
/// </summary>
static partial class CoreTest
{
    /// <summary>Scripted Game Boy buttons of frame k (8-bit mask, changes every <paramref name="hold"/> frames).</summary>
    static InputFrame GbScript(int k, int player = 0, int hold = 3)
    {
        uint x = (uint)(k / hold + player * 977 + 1) * 2654435761u;
        var f = new InputFrame();
        f[0] = (byte)(x >> 9);
        return f;
    }

    static GameBoy? GbBoot(string rom, GbModel model)
    {
        if (!File.Exists(rom)) { Check(false, $"game boy: missing {rom} (scripts/fetch-gb-testroms.sh)"); return null; }
        var gb = new GameBoy { RequestedModel = model, SampleRate = 48000 };
        gb.Load(File.ReadAllBytes(rom), null);
        return gb;
    }

    static void GameBoyCore()
    {
        string b = Path.Combine("testroms", "gb", "blargg");
        string dmg = Path.Combine(b, "dmg_sound", "dmg_sound", "dmg_sound.gb"), cgb = Path.Combine(b, "cgb_sound", "cgb_sound", "cgb_sound.gb");
        foreach (var (rom, model) in new[] { (dmg, GbModel.Dmg), (cgb, GbModel.Cgb) })
        {
            Func<IConsoleCore?> make = () => GbBoot(rom, model);
            if (make() is not { } probe) continue;
            string sys = ConsoleSystems.Name(probe.System);
            Check(probe.System == (model == GbModel.Cgb ? ConsoleSystem.GameBoyColor : ConsoleSystem.GameBoy)
                && Math.Abs(probe.FrameRate - 59.7275) < 1e-4 && probe.FrameWidth == 160 && probe.FrameHeight == 144
                && probe.Input.Ports.Count == 1 && probe.Input.Ports[0].Buttons[3] == "Start" && probe.Input.FlagsOffset == 11,
                $"{sys}: system, {probe.FrameRate:F4} fps, 160x144, one 8-button port, flags at byte 11");
            GbDeterminism(make, sys);
            StateFileMutations(make, sys, 40);
            GbRewind(make, sys);
            RewindMemoryCap(make, sys); // CoreTest.RewindHistory.cs
            GbRunAhead(make, sys);
            GbNetplay(make, sys);
            GbMovies(make, sys);
            GbMemory((GameBoy)make()!, sys);
        }
        GbNetplayRefusesOtherSystem(dmg, cgb);
    }

    static void GbDeterminism(Func<IConsoleCore?> make, string sys)
    {
        var a = make()!; var b = make()!; var c = make()!;
        for (int k = 0; k < 300; k++)
        {
            a.ApplyInput(GbScript(k)); a.RunFrame();
            b.ApplyInput(GbScript(k)); b.RunFrame();
            c.ApplyInput(GbScript(k + 1)); c.RunFrame();
        }
        Check(a.StateHash() == b.StateHash() && FbHash(a) == FbHash(b) && a.StateHash() != c.StateHash(),
            $"{sys}: deterministic, and different input gives a different state");
    }

    static void GbRewind(Func<IConsoleCore?> make, string sys)
    {
        var core = make()!;
        var rw = new RewindBuffer(seconds: 10);
        var hash = new uint[301]; var pic = new uint[301];
        for (int k = 1; k <= 300; k++)
        {
            core.ApplyInput(GbScript(k)); core.RunFrame();
            hash[k] = core.StateHash(); pic[k] = FbHash(core);
            rw.Capture(core);
        }
        bool ok = true;
        for (int k = 300; k > 200; k--)
            if (!rw.StepBack(core) || core.StateHash() != hash[k - 1] || FbHash(core) != pic[k]) { ok = false; Console.WriteLine($"      step back to {k - 1} differs"); break; }
        Check(ok, $"{sys}: rewind 100 steps back, every state and re-rendered picture equals the original frame");
        int before = rw.Count;
        bool sec = rw.RewindSeconds(core, 1.0);
        int went = before - rw.Count;
        int fps = (int)Math.Round(core.FrameRate); // 50 on a PAL console
        Check(sec && Math.Abs(went - fps) <= 1 && core.StateHash() == hash[200 - went], $"{sys}: rewind 1 second = {went} frames");
        bool fast = rw.StepBack(core, false, RewindBuffer.StepsPerFrame(8, false)) && core.StateHash() == hash[200 - went - 8];
        Check(fast, $"{sys}: rewind at 8x: one shown frame goes back 8 frames");
        StateHistory(make, sys); // CoreTest.RewindHistory.cs
    }

    static void GbRunAhead(Func<IConsoleCore?> make, string sys)
    {
        const int ahead = 2;
        var plain = make()!; var fast = make()!;
        var buf = new MemoryStream();
        float[] sa = new float[8192], sb = new float[8192];
        bool states = true, audio = true;
        long samples = 0;
        for (int k = 0; k < 400; k++)
        {
            var inp = GbScript(k, 0, 30);
            plain.ApplyInput(inp); plain.RunFrame();
            fast.ApplyInput(inp); RunAhead.RunFrame(fast, ahead, buf);
            if (plain.StateHash() != fast.StateHash()) states = false;
            int na = plain.ReadSamples(sa), nb = fast.ReadSamples(sb);
            samples += na;
            if (na != nb || !sa.AsSpan(0, na).SequenceEqual(sb.AsSpan(0, nb))) audio = false;
        }
        Check(states, $"{sys}: run-ahead timeline equals a plain run");
        Check(audio && samples > 300 * 700, $"{sys}: run-ahead audio is exactly the real frames' audio ({samples} samples)");
        Check(!fast.Speculating, $"{sys}: speculation ended");
    }

    static void GbNetplay(Func<IConsoleCore?> make, string sys)
    {
        const int players = 2, n = 600, hold = 4;
        string name = $"{sys}: netplay {players}P lat 30+20 loss 8%";
        var net = new SimNet(3, 30, 20, 0.08);
        var cores = new IConsoleCore[players]; var locks = new object[players]; var ses = new NetplaySession[players];
        for (int i = 0; i < players; i++) { cores[i] = make()!; locks[i] = new object(); }
        for (int i = 0; i < 61; i++) { cores[0].ApplyInput(GbScript(i)); cores[0].RunFrame(); }
        Func<double> clock = () => net.Now;
        ses[0] = NetplaySession.CreateHost(new SimTransport(net, 0), cores[0], locks[0],
            new NetplayOptions { Delay = 1, MaxRollback = 8, Players = players, PlayerName = "H", ClockMs = clock, ManualService = true });
        ses[1] = NetplaySession.CreateJoin(new SimTransport(net, 1), 0, cores[1], locks[1], new NetplayOptions { PlayerName = "C", ClockMs = clock, ManualService = true });
        for (int t = 0; t < 20000 && !ses.All(s => s.IsRunning || s.Closed); t++) { net.Now += 1; foreach (var s in ses) s.Service(); }
        if (!ses.All(s => s.IsRunning)) { Check(false, name + ": handshake failed: " + string.Join("; ", ses.Select(s => s.CloseReason))); return; }
        byte[] start = cores[0].SaveState();
        long desync = -1;
        foreach (var s in ses) s.Desync += f => desync = f;
        var next = new double[players]; var frames = new int[players]; var sample = new int[players];
        var drain = new float[8192];
        while (frames.Any(f => f < n))
        {
            int i = frames[0] < n && (frames[1] >= n || next[0] <= next[1]) ? 0 : 1;
            net.Now = Math.Max(net.Now, next[i]);
            foreach (var s in ses) s.Service();
            var st = ses[i].BeginFrame(GbScript(sample[i], ses[i].PlayerIndex, hold), out InputFrame merged, 0);
            if (st == NetStep.Closed) { Check(false, $"{name}: peer {i} closed: {ses[i].CloseReason}"); return; }
            if (st == NetStep.Stall) { next[i] += 1; continue; }
            sample[i]++;
            cores[i].ApplyInput(merged); cores[i].RunFrame(); ses[i].EndFrame();
            cores[i].ReadSamples(drain);
            frames[i]++;
            next[i] += 1000 / ses[i].SessionFps * (1 + 0.003 * i) * ses[i].FrameTimeScale;
        }
        for (int t = 0; t < 5000 && ses.Any(s => s.ConfirmedFrame < n - 1); t++) { net.Now += 1; foreach (var s in ses) s.Settle(); }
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
        long rb = ses.Sum(s => s.Rollbacks);
        Check(same && desync < 0 && rb > 0 && ses.All(s => Math.Abs(s.SessionFps - cores[0].FrameRate) < 1e-9),
            $"{name}: both peers == reference after {n} frames, {rb} rollbacks, no desync, paced at {ses[0].SessionFps:F4} fps");
        foreach (var s in ses) s.Dispose();
    }

    /// <summary>A Game Boy client cannot join a Game Boy Color host (or the other way round) even with the same ROM file.</summary>
    static void GbNetplayRefusesOtherSystem(string dmgRom, string cgbRom)
    {
        _ = cgbRom;
        if (GbBoot(dmgRom, GbModel.Dmg) is not { } host || GbBoot(dmgRom, GbModel.Cgb) is not { } client) return;
        var net = new SimNet(5, 10, 0, 0);
        Func<double> clock = () => net.Now;
        var h = NetplaySession.CreateHost(new SimTransport(net, 0), host, new object(),
            new NetplayOptions { Delay = 1, Players = 2, PlayerName = "H", ClockMs = clock, ManualService = true });
        var c = NetplaySession.CreateJoin(new SimTransport(net, 1), 0, client, new object(), new NetplayOptions { PlayerName = "C", ClockMs = clock, ManualService = true });
        for (int t = 0; t < 5000 && !c.Closed; t++) { net.Now += 1; h.Service(); c.Service(); }
        string why = c.CloseReason ?? "";
        Check(c.Closed && !c.IsRunning && why.Contains("Game Boy Color", StringComparison.Ordinal),
            $"netplay: a Game Boy Color peer is refused by a Game Boy host with the same ROM ({why})");
        h.Dispose(); c.Dispose();
    }

    static void GbMovies(Func<IConsoleCore?> make, string sys)
    {
        var core = make()!;
        for (int k = 0; k < 40; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var ses = new MovieSession();
        var m = ses.StartRecording(core, fromPowerOn: true, author: "coretest");
        // battery RAM survives a power cycle (as on the NES): a movie from power on replays with the same .sav
        var sav = core.BatteryRam is { } br ? (byte[])br.Clone() : null;
        var hashes = new List<uint>();
        for (int k = 0; k < 300; k++)
        {
            if (k == 150) ses.QueueReset(true);
            core.ApplyInput(ses.Process(GbScript(k)));
            core.RunFrame();
            ses.AfterFrame(core);
            hashes.Add(core.StateHash());
        }
        ses.Stop(core);
        var loaded = Movie.FromBytes(m.ToBytes());
        Check(loaded.System == core.System && loaded.Length == 300 && loaded.Frames.SequenceEqual(m.Frames) && loaded.RomCrc == core.ContentCrc,
            $"{sys}: movie of {m.Length} frames, file round trip keeps the system and every frame");
        var play = make()!;
        for (int k = 0; k < 17; k++) { play.ApplyInput(GbScript(k + 3)); play.RunFrame(); }
        if (sav != null) sav.CopyTo(play.BatteryRam!, 0);
        var ps = new MovieSession();
        ps.StartPlayback(play, loaded);
        bool ok = true;
        for (int k = 0; k < 300; k++)
        {
            play.ApplyInput(ps.Process(default(InputFrame)));
            play.RunFrame();
            ps.AfterFrame(play);
            if (play.StateHash() != hashes[k]) { ok = false; Console.WriteLine($"      playback differs at frame {k}"); break; }
        }
        Check(ok, $"{sys}: movie playback on another core reproduces every frame, power cycle included");

        var mid = make()!;
        for (int k = 0; k < 90; k++) { mid.ApplyInput(GbScript(k)); mid.RunFrame(); }
        var rs = new MovieSession();
        var m2 = rs.StartRecording(mid, fromPowerOn: false);
        for (int k = 0; k < 100; k++) { mid.ApplyInput(rs.Process(GbScript(k, 0, 7))); mid.RunFrame(); }
        rs.Stop(mid);
        var back = make()!;
        var bs = new MovieSession();
        bs.StartPlayback(back, Movie.FromBytes(m2.ToBytes()));
        for (int k = 0; k < 100; k++) { back.ApplyInput(bs.Process(default(InputFrame))); back.RunFrame(); }
        Check(m2.StartState != null && back.StateHash() == mid.StateHash(), $"{sys}: movie from a save state plays back identically");

        string? err = null;
        try { bs.StartPlayback(back, new Movie { RomCrc = back.ContentCrc }); } catch (InvalidDataException e) { err = e.Message; }
        Check(err != null && err.Contains("NES", StringComparison.Ordinal), $"{sys}: a NES movie is refused ({err})");
    }

    static void GbMemory(GameBoy gb, string sys)
    {
        IConsoleCore core = gb;
        for (int k = 0; k < 30; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var bus = core.FindMemory(MemoryKind.Bus)!;
        bus.Poke(0xC042, 0x99);
        bus.Poke(0xFF90, 0x5A);
        var rs = RamSearch.ForCore(core);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x99);
        bool found = Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0xC042);
        Check(found && rs.ToCpu(0) == 0xC000, $"{sys}: ram search finds a value poked at $C042 ({rs.Count} results)");
        var ach = core.FindMemory(MemoryKind.Achievements)!;
        bool cgb = core.System == ConsoleSystem.GameBoyColor;
        Check(ach.Peek(0xC042) == 0x99 && ach.Peek(0xE042) == 0x99 && ach.Peek(0xFF90) == 0x5A && ach.Peek(0x0147) == gb.Header!.CartridgeType
            && ach.Size == (cgb ? 0x16000 : 0x10000),
            $"{sys}: achievements map: work RAM, echo, high RAM, cartridge header, {ach.Size:X} bytes");
        if (cgb)
        {
            var wram = core.FindMemory("wram-banks")!;
            wram.Poke(0x1010, 0x77); // bank 3, offset 0x10
            Check(ach.Peek(0x11010) == 0x77, $"{sys}: achievements map: Color work RAM bank 3 at $11000");
        }
    }
}
