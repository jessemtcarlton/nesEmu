using NesCore;
using NesCore.Systems;

/// <summary>The enhancement set as the sessions carry it: netplay (the host's set goes to every peer), movies (recorded as the core
/// ran it, replayed with it) and the host rule (<see cref="EnhancementGate"/>). The games are a Game Boy with a synthetic ROM that
/// spins in a loop: no input, no sprites needed, and the overclock's extra cycles show in every state hash.</summary>
static partial class EnhanceTest
{
    /// <summary>A Game Boy running a loop that spins at 0x0150 (entered from 0x0100): the overclock's extra time changes its state.</summary>
    internal static GbCore.GameBoy SpinningGameBoy()
    {
        var rom = new byte[0x8000];
        rom[0x100] = 0x00; rom[0x101] = 0xC3; rom[0x102] = 0x50; rom[0x103] = 0x01; // NOP; JP 0x0150
        rom[0x150] = 0x3C; rom[0x151] = 0x18; rom[0x152] = 0xFD;                    // loop: INC A; JR loop (A counts the loops)
        var gb = new GbCore.GameBoy { RequestedModel = GbCore.GbModel.Auto };
        gb.Load(rom, null);
        ((IConsoleCore)gb).SampleRate = 48000;
        return gb;
    }

    /// <summary>Button presses for the netplay and movie runs: a pattern per player, a new one every 3 frames.</summary>
    static InputFrame PadScript(int k, int player)
    {
        uint x = (uint)(k / 3 + player * 977 + 1) * 2654435761u;
        var f = new InputFrame();
        f[0] = (byte)(x >> 9);
        return f;
    }

    /// <summary>Netplay on a simulated network with the host's sprite limit and overclock: the joiner starts with its own set (off)
    /// and must take the host's; every peer ends equal to a reference run with the host's set.</summary>
    static void SessionSet(bool hardcore = false)
    {
        const int n = 480, players = 2;
        var hostSet = new Enhancements(true, 50, false);
        var net = new SimNet(21, 30, 20, 0.05);
        var cores = new IConsoleCore[players];
        var locks = new object[players];
        var ses = new NetplaySession[players];
        for (int i = 0; i < players; i++) { cores[i] = SpinningGameBoy(); locks[i] = new object(); }
        // the host's set goes on after its warm-up, so no overclock runs before the session (the hardcore check counts it)
        var expect = hardcore ? hostSet.Shared with { Overclock = 0 } : hostSet.Shared;
        for (int i = 0; i < 61; i++) { cores[0].ApplyInput(PadScript(i, 0)); cores[0].RunFrame(); }
        ((IEnhancedCore)cores[0]).Enhancements = hostSet;
        Func<double> clock = () => net.Now;
        ses[0] = NetplaySession.CreateHost(new SimTransport(net, 0), cores[0], locks[0],
            new NetplayOptions { Delay = 1, MaxRollback = 8, Players = players, PlayerName = "H", ClockMs = clock, ManualService = true });
        // the hardcore joiner makes the session block the overclock for every peer (EnhancementGate, each frame below)
        ses[1] = NetplaySession.CreateJoin(new SimTransport(net, 1), 0, cores[1], locks[1], new NetplayOptions { PlayerName = "C", ClockMs = clock, ManualService = true, Hardcore = hardcore });
        for (int t = 0; t < 40000 && !ses.All(s => s.IsRunning || s.Closed); t++) { net.Now += 1; foreach (var s in ses) s.Service(); }
        if (!ses.All(s => s.IsRunning))
        {
            Check(false, "session set: handshake failed: " + string.Join("; ", ses.Select(s => s.CloseReason)));
            foreach (var s in ses) s.Dispose();
            return;
        }
        var joinerSet = ((IEnhancedCore)cores[1]).Enhancements;
        // the handshake carries the host's stored set; a hardcore session blocks the overclock at run time (checked below)
        Check(joinerSet == hostSet.Shared, $"session set{(hardcore ? " (hardcore)" : "")}: the joiner took the host's sprite limit and overclock ({joinerSet.ToText()})");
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
            var st = ses[i].BeginFrame(PadScript(sample[i], ses[i].PlayerIndex), out InputFrame merged, 0);
            if (st == NetStep.Closed) { Check(false, $"session set: peer {i} closed: {ses[i].CloseReason}"); foreach (var s in ses) s.Dispose(); return; }
            if (st == NetStep.Stall) { next[i] += 1; continue; }
            sample[i]++;
            EnhancementGate.BeforeFrames(cores[i], EnhancementSet.Empty, decided: true, hardcore: ses[i].AnyHardcore);
            cores[i].ApplyInput(merged); cores[i].RunFrame(); ses[i].EndFrame();
            cores[i].ReadSamples(drain);
            frames[i]++;
            next[i] += 1000 / ses[i].SessionFps * (1 + 0.003 * i) * ses[i].FrameTimeScale;
        }
        for (int t = 0; t < 8000 && ses.Any(s => s.ConfirmedFrame < n - 1); t++) { net.Now += 1; foreach (var s in ses) s.Settle(); }
        for (int t = 0; t < 1000; t++) { net.Now += 1; foreach (var s in ses) s.Settle(); }

        // the reference: one instance with the host's set, fed the merged inputs of the frames the peers ran
        IConsoleCore r = SpinningGameBoy();
        r.LoadState(start);
        ((IEnhancedCore)r).Enhancements = expect;
        int d = ses[0].Delay;
        var pp = new InputFrame[players];
        for (int k = 0; k < n; k++)
        {
            for (int p = 0; p < players; p++) pp[p] = r.Input.ForPlayer(p, k < d ? default : PadScript(k - d, p));
            r.ApplyInput(r.Input.Merge(pp)); r.RunFrame();
        }
        uint want = r.StateHash();
        bool same = cores.All(c => c.StateHash() == want);
        bool spun = hardcore ? cores.All(c => OverclockGiven(c) == 0) : cores.All(c => OverclockGiven(c) > 0);
        Check(same && desync < 0 && spun,
            $"session set{(hardcore ? " (hardcore)" : "")}: both peers ran the host's overclock ({OverclockGiven(cores[0])} and {OverclockGiven(cores[1])} cycles) and equal the reference after {n} frames, no desync");
        foreach (var s in ses) s.Dispose();
    }

    /// <summary>The extra cycles a core's overclock gave (0 for a core without one).</summary>
    static long OverclockGiven(IConsoleCore core) => core switch
    {
        GbCore.GameBoy g => g.OverclockCycles,
        _ => 0,
    };

    /// <summary>A movie records the overclock it ran with and replays with it; a replay with the overclock forced off differs.</summary>
    static void MovieSet()
    {
        const int n = 300;
        var core = SpinningGameBoy();
        ((IEnhancedCore)core).Enhancements = new Enhancements(false, 100, false);
        var rec = new MovieSession();
        var m = rec.StartRecording(core, fromPowerOn: true, author: "enhancetest");
        var hashes = new uint[n];
        for (int k = 0; k < n; k++)
        {
            core.ApplyInput(rec.Process(PadScript(k, 0)));
            core.RunFrame();
            rec.AfterFrame(core);
            hashes[k] = core.StateHash();
        }
        rec.Stop(core);
        var loaded = Movie.FromBytes(m.ToBytes());
        Check(loaded.Enhancements.Overclock == 100 && OverclockGiven(core) > 0,
            $"movie set: recorded with the overclock it ran with ({loaded.Enhancements.ToText()})");

        int replayDiff = ReplayDiff(loaded, hashes, forceOff: false, n);
        Check(replayDiff < 0, "movie set: a replay with the movie's set matches the recorded state hashes on every frame");
        int offDiff = ReplayDiff(loaded, hashes, forceOff: true, n);
        Check(offDiff >= 0, $"movie set: a replay with the overclock forced off differs from the recording{(offDiff >= 0 ? $" (from frame {offDiff})" : "")}");

        // a block-less movie (no enhancement block: the format before the sets, or one recorded with everything off) plays
        // with everything off, whatever the core was set to before it
        var plain = SpinningGameBoy();
        ((IEnhancedCore)plain).Enhancements = Enhancements.Off;
        var recPlain = new MovieSession();
        var mp = recPlain.StartRecording(plain, fromPowerOn: true, author: "enhancetest");
        var plainHashes = new uint[n];
        for (int k = 0; k < n; k++)
        {
            plain.ApplyInput(recPlain.Process(PadScript(k, 0)));
            plain.RunFrame();
            recPlain.AfterFrame(plain);
            plainHashes[k] = plain.StateHash();
        }
        recPlain.Stop(plain);
        var blockless = Movie.FromBytes(mp.ToBytes());
        Check(blockless.Enhancements.Shared.IsOff, "block-less movie: it stores no set");
        int plainDiff = ReplayDiff(blockless, plainHashes, forceOff: false, n, start: new Enhancements(true, 100, false));
        Check(plainDiff < 0, $"block-less movie: a core set to sprites and overclock 100 plays it with its set off, same state hashes{(plainDiff >= 0 ? $" (differs from frame {plainDiff})" : "")}");
    }

    /// <summary>The first frame whose state hash differs from <paramref name="hashes"/> when <paramref name="movie"/> plays back (-1: none).
    /// <paramref name="forceOff"/> takes the overclock away after the movie has set its own.</summary>
    static int ReplayDiff(Movie movie, uint[] hashes, bool forceOff, int n, Enhancements? start = null)
    {
        var play = SpinningGameBoy();
        var ps = new MovieSession();
        if (start is { } s) ((IEnhancedCore)play).Enhancements = s; // the core's own set before the movie takes over
        ps.StartPlayback(play, movie);
        if (forceOff) ((IEnhancedCore)play).Enhancements = Enhancements.Off;
        for (int k = 0; k < n; k++)
        {
            play.ApplyInput(ps.Process(default(InputFrame)));
            play.RunFrame();
            ps.AfterFrame(play);
            if (play.StateHash() != hashes[k]) return k;
        }
        return -1;
    }

    /// <summary>A recording stores the overclock the core applies: none while it is blocked (RetroAchievements hardcore).</summary>
    static void MovieRecordsWhatRuns()
    {
        var core = SpinningGameBoy();
        var ec = (IEnhancedCore)core;
        ec.Enhancements = new Enhancements(false, 100, false);
        ec.OverclockBlocked = true;
        var blocked = new MovieSession();
        var mb = blocked.StartRecording(core, fromPowerOn: true);
        blocked.Stop(core);
        Check(mb.Enhancements.Overclock == 0, $"movie in hardcore: the recording's overclock is 0, not the one that never ran ({mb.Enhancements.Overclock})");
        ec.OverclockBlocked = false;
        ec.Enhancements = new Enhancements(false, 100, false); // the core is as the app sets it (the blocked recording left it at none)
        var open = new MovieSession();
        var mo = open.StartRecording(core, fromPowerOn: true);
        open.Stop(core);
        Check(mo.Enhancements.Overclock == 100, $"movie out of hardcore: the recording keeps the overclock ({mo.Enhancements.Overclock})");
    }

    /// <summary>A hardcore switch that ends in the middle of a recording (the app's gate then sees decided and not hardcore):
    /// the recording was started with the overclock blocked, so it stores none and the core keeps running none; the replay matches.</summary>
    static void MovieHardcoreEnds()
    {
        const int n = 300;
        var core = SpinningGameBoy();
        var ec = (IEnhancedCore)core;
        ec.Enhancements = new Enhancements(false, 100, false);
        ec.OverclockBlocked = true;
        var rec = new MovieSession();
        var m = rec.StartRecording(core, fromPowerOn: true, author: "enhancetest");
        var set = EnhancementSet.Empty.With(EnhancementFamily.GameBoy, new Enhancements(false, 100, false));
        EnhancementGate.BeforeFrames(core, set, decided: true, hardcore: false);
        var hashes = new uint[n];
        for (int k = 0; k < n; k++)
        {
            core.ApplyInput(rec.Process(PadScript(k, 0)));
            core.RunFrame();
            rec.AfterFrame(core);
            hashes[k] = core.StateHash();
        }
        rec.Stop(core);
        Check(OverclockGiven(core) == 0 && m.Enhancements.Overclock == 0,
            $"movie: hardcore ending mid-recording runs and stores no overclock (given {OverclockGiven(core)}, stored {m.Enhancements.Overclock})");
        int diff = ReplayDiff(Movie.FromBytes(m.ToBytes()), hashes, forceOff: false, n);
        Check(diff < 0, $"movie: the replay of that recording matches the state hashes on every frame{(diff >= 0 ? $" (differs from frame {diff})" : "")}");
    }

    /// <summary>The host rule: hardcore blocks the overclock; a netplay session or a movie keeps the set it is given.</summary>
    static void GateRule()
    {
        var core = SpinningGameBoy();
        var ec = (IEnhancedCore)core;
        var set = EnhancementSet.Empty.With(EnhancementFamily.GameBoy, new Enhancements(true, 50, false));
        EnhancementGate.BeforeFrames(core, set, decided: false, hardcore: true);
        Check(ec.OverclockBlocked && ec.Enhancements == set.For(ConsoleSystem.GameBoy),
            "gate: hardcore blocks the overclock and the user's set still goes to the core");
        EnhancementGate.BeforeFrames(core, set, decided: false, hardcore: false);
        Check(!ec.OverclockBlocked && ec.Enhancements == set.For(ConsoleSystem.GameBoy), "gate: out of hardcore the overclock is allowed again");
        var own = new Enhancements(false, 100, false);
        ec.Enhancements = own;
        EnhancementGate.BeforeFrames(core, set, decided: true, hardcore: true);
        Check(ec.OverclockBlocked && ec.Enhancements == own, "gate: a session or movie keeps its own set, and hardcore still blocks the overclock");
        EnhancementGate.BeforeFrames(core, set, decided: true, hardcore: false);
        Check(!ec.OverclockBlocked && ec.Enhancements == own, "gate: decided and not hardcore leaves the set alone too");
    }

    /// <summary>The Atari computers' overclock across frame boundaries: a run that saves a state in the middle (the overclock on
    /// both sides, past the start-up settle) and loads it in a new core agrees with the continuous run on every frame after it.</summary>
    static void AtariHold()
    {
        const int n = 300, save = 150;
        AtariCore.Atari8 Make()
        {
            var a = new AtariCore.Atari8(AtariCore.Atari8Model.Xl) { SampleRate = 48000 };
            a.Load("hello8.xex", CoreTest.Hello8());
            a.Enhancements = new Enhancements(false, 100, false);
            return a;
        }
        var run = Make();
        var hashes = new uint[n];
        byte[] snap = [];
        for (int f = 0; f < n; f++)
        {
            ((IConsoleCore)run).RunFrame();
            hashes[f] = ((IConsoleCore)run).StateHash();
            if (f == save) { var ms = new MemoryStream(); ((IConsoleCore)run).SaveStateRaw(ms); snap = ms.ToArray(); }
        }
        var back = Make();
        ((IConsoleCore)back).LoadStateRaw(snap);
        int diff = -1;
        for (int f = save + 1; f < n && diff < 0; f++)
        {
            ((IConsoleCore)back).RunFrame();
            if (((IConsoleCore)back).StateHash() != hashes[f]) diff = f;
        }
        Check(diff < 0 && run.OverclockCycles > 0,
            $"atari overclock across frame boundaries: a state saved at frame {save} and loaded agrees with the continuous run{(diff >= 0 ? $" (differs from frame {diff})" : "")} ({run.OverclockCycles} cycles given)");
    }

    /// <summary>A frame in which the CPU is jammed from the start: the held time the video line starts is never taken in that frame,
    /// so it must not be taken at the start of the next one. A run that goes on after the jammed frame agrees with one that loads the
    /// state saved after it (the state does not hold the hold).</summary>
    static void JammedHold()
    {
        AtariCore.Atari8 Make()
        {
            var a = new AtariCore.Atari8(AtariCore.Atari8Model.Xl) { SampleRate = 48000 };
            a.Load("hello8.xex", CoreTest.Hello8());
            a.Enhancements = new Enhancements(false, 100, false);
            return a;
        }
        var run = Make();
        for (int f = 0; f < Enhancements.SettleFrames + 20; f++) ((IConsoleCore)run).RunFrame(); // past the start-up settle: the overclock runs
        run.Write(0xD40E, 0); // NMIEN off: the jammed frame's hold is the only one (needed, not defensive: the check fails without it)
        run.Cpu.Jammed = true;
        ((IConsoleCore)run).RunFrame();
        var ms = new MemoryStream();
        ((IConsoleCore)run).SaveStateRaw(ms);
        var snap = ms.ToArray();
        run.Reset(); // the Reset key leaves the jam
        ((IConsoleCore)run).RunFrame();
        uint continuous = ((IConsoleCore)run).StateHash();
        var back = Make();
        ((IConsoleCore)back).LoadStateRaw(snap);
        back.Reset();
        ((IConsoleCore)back).RunFrame();
        uint loaded = ((IConsoleCore)back).StateHash();
        Check(continuous == loaded && run.OverclockCycles > 0,
            $"atari overclock after a jammed frame: the next frame agrees with a run that loaded the state (no hold carried over; the overclock gave {run.OverclockCycles} cycles)");
    }

    static void SessionChecks()
    {
        Console.WriteLine("enhancetest: sessions and movies");
        GateRule();
        MovieRecordsWhatRuns();
        MovieHardcoreEnds();
        MovieSet();
        SessionSet();
        SessionSet(hardcore: true);
        AtariHold();
        JammedHold();
    }
}
