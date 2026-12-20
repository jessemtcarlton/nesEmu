using System.Buffers.Binary;
using GbaCore;
using NesCore;
using NesCore.Systems;

/// <summary>
/// The BIOS's identity in save states, movies and netplay (<see cref="IBiosCore"/>), on the Game Boy Advance and the Famicom Disk
/// System. A stand-in "original" BIOS is the built-in image with its last byte changed (another CRC; the real one is never
/// bundled), given to the cores through the BIOS file override as a user's gba_bios.bin / disksys.rom would be.
/// </summary>
static partial class CoreTest
{
    /// <summary>Runs one part ("states", "movies", "netplay", "fds" or "all"); returns the failures it added.</summary>
    public static int BiosSuite(string part)
    {
        int before = _fail;
        string rom = Path.Combine("testroms", "gba", "jsmolka", "nes", "nes.gba");
        if (!File.Exists(rom)) { Check(false, $"bios: missing {rom}"); return _fail - before; }
        byte[] data = File.ReadAllBytes(rom);
        var fake = (byte[])GbaBios.BuiltInImage.Clone();
        fake[^1] ^= 0x5A;
        uint fakeId = Cartridge.Crc32Of(fake);
        Gba Make(bool original)
        {
            var g = new Gba { SampleRate = 48000, RtcStartTime = 1700000000 };
            g.Load(data, original ? fake : null);
            return g;
        }
        var saved = GbaBiosFile.Override;
        try
        {
            if (part is "states" or "all") GbaBiosStates(Make, fake, fakeId);
            if (part is "movies" or "all") GbaBiosMovies(Make, fake, fakeId);
            if (part is "netplay" or "all") GbaBiosNetplay(Make, fake, fakeId);
        }
        finally { GbaBiosFile.Override = saved; }
        if (part is "fds" or "all") FdsBiosStates();
        return _fail - before;
    }

    static void RunGba(IConsoleCore c, int frames, int from = 0)
    {
        for (int k = 0; k < frames; k++) { c.ApplyInput(GbScript(from + k)); c.RunFrame(); }
    }

    static void GbaBiosStates(Func<bool, Gba> make, byte[] fake, uint fakeId)
    {
        var orig = make(true);
        RunGba(orig, 60);
        byte[] st = orig.SaveState();
        Check(orig.BiosId == fakeId && BinaryPrimitives.ReadUInt32LittleEndian(st.AsSpan(16)) == fakeId,
            $"gba bios: a state names the original BIOS it was made with (CRC {fakeId:X8})");

        // loaded where the setting is Built-in but the user's file is there: switches to it and runs on exactly as the original did
        GbaBiosFile.Override = fake;
        var built = make(false);
        uint? beforeId = built.BiosId;
        built.LoadState(st);
        string? note = BiosIds.SwitchNote(built, beforeId);
        RunGba(built, 60, 60); RunGba(orig, 60, 60);
        Check(built.BiosId == fakeId && built.StateHash() == orig.StateHash() && note != null && note.Contains("original BIOS", StringComparison.Ordinal),
            $"gba bios: a state of the original BIOS loaded on Built-in switches to it and stays in step ({note})");

        // the user's file is not there: refused, the game unchanged
        GbaBiosFile.Override = null;
        var noFile = make(false);
        RunGba(noFile, 10);
        uint h = noFile.StateHash();
        string? err = null;
        try { noFile.LoadState(st); } catch (InvalidDataException e) { err = e.Message; }
        Check(err != null && err.Contains("gba_bios.bin", StringComparison.Ordinal) && noFile.BiosId == BiosIds.BuiltIn && noFile.StateHash() == h,
            $"gba bios: without that BIOS the state is refused and the game is unchanged ({err})");

        // a built-in state loaded where the original runs: the built-in one is always there
        var b2 = make(false);
        RunGba(b2, 60);
        byte[] bst = b2.SaveState();
        var o2 = make(true);
        o2.LoadState(bst);
        RunGba(o2, 30, 60); RunGba(b2, 30, 60);
        Check(o2.BiosId == BiosIds.BuiltIn && o2.StateHash() == b2.StateHash(), "gba bios: a built-in state loaded on the original BIOS switches to built-in and stays in step");

        // a state from before the BIOS was named (version 1: 16-byte header) still loads, on the BIOS in use
        var v1 = new byte[bst.Length - 4];
        bst.AsSpan(0, 16).CopyTo(v1);
        BinaryPrimitives.WriteInt32LittleEndian(v1.AsSpan(4), 1);
        bst.AsSpan(20).CopyTo(v1.AsSpan(16));
        var o3 = make(true);
        string? v1err = null;
        try { o3.LoadState(v1); } catch (InvalidDataException e) { v1err = e.Message; }
        Check(v1err == null && o3.BiosId == fakeId, $"gba bios: a version 1 state (no BIOS named) loads as before, BIOS unchanged {v1err}");
    }

    static void GbaBiosMovies(Func<bool, Gba> make, byte[] fake, uint fakeId)
    {
        var rec = make(true);
        var ses = new MovieSession();
        var m = ses.StartRecording(rec, fromPowerOn: true);
        var hashes = new uint[120];
        for (int k = 0; k < 120; k++) { rec.ApplyInput(ses.Process(GbScript(k))); rec.RunFrame(); ses.AfterFrame(rec); hashes[k] = rec.StateHash(); }
        ses.Stop(rec);
        var loaded = Movie.FromBytes(m.ToBytes());
        Check(loaded.Bios == fakeId, $"gba bios: a power-on movie stores the BIOS ({loaded.Bios:X8})");

        GbaBiosFile.Override = fake;
        var play = make(false);
        var ps = new MovieSession();
        ps.StartPlayback(play, loaded);
        bool same = true;
        for (int k = 0; k < 120 && same; k++) { play.ApplyInput(ps.Process(default(InputFrame))); play.RunFrame(); ps.AfterFrame(play); same = play.StateHash() == hashes[k]; }
        Check(same && play.BiosId == fakeId, "gba bios: playback on a Built-in setting switches to the movie's BIOS and reproduces every frame");

        GbaBiosFile.Override = null;
        var none = make(false);
        string? err = null;
        try { new MovieSession().StartPlayback(none, loaded); } catch (InvalidDataException e) { err = e.Message; }
        Check(err != null && err.Contains("movie", StringComparison.Ordinal) && none.BiosId == BiosIds.BuiltIn, $"gba bios: without that BIOS the movie is refused ({err})");

        var old = Movie.FromBytes(m.ToBytes());
        old.Bios = null; // a movie from before the block: plays on the BIOS in use
        string? oerr = null;
        try { new MovieSession().StartPlayback(make(false), Movie.FromBytes(old.ToBytes())); } catch (InvalidDataException e) { oerr = e.Message; }
        Check(oerr == null, "gba bios: a movie without a bios block still starts " + oerr);
    }

    static void GbaBiosNetplay(Func<bool, Gba> make, byte[] fake, uint fakeId)
    {
        // host on the original BIOS, joiner set to Built-in but holding the same gba_bios.bin: it runs the host's, in step
        GbaBiosFile.Override = fake;
        const int n = 300;
        var net = new SimNet(9, 20, 10, 0.03);
        var cores = new Gba[] { make(true), make(false) };
        RunGba(cores[0], 61);
        Func<double> clock = () => net.Now;
        var ses = new NetplaySession[2];
        ses[0] = NetplaySession.CreateHost(new SimTransport(net, 0), cores[0], new object(),
            new NetplayOptions { Delay = 1, MaxRollback = 8, Players = 2, PlayerName = "H", ClockMs = clock, ManualService = true });
        ses[1] = NetplaySession.CreateJoin(new SimTransport(net, 1), 0, cores[1], new object(), new NetplayOptions { PlayerName = "C", ClockMs = clock, ManualService = true });
        for (int t = 0; t < 20000 && !ses.All(s => s.IsRunning || s.Closed); t++) { net.Now += 1; foreach (var s in ses) s.Service(); }
        if (!ses.All(s => s.IsRunning)) { Check(false, "gba bios: netplay handshake failed: " + string.Join("; ", ses.Select(s => s.CloseReason))); return; }
        long desync = -1;
        foreach (var s in ses) s.Desync += f => desync = f;
        var next = new double[2]; var frames = new int[2]; var sample = new int[2];
        var drain = new float[8192];
        while (frames.Any(f => f < n))
        {
            int i = frames[0] < n && (frames[1] >= n || next[0] <= next[1]) ? 0 : 1;
            net.Now = Math.Max(net.Now, next[i]);
            foreach (var s in ses) s.Service();
            var st = ses[i].BeginFrame(GbScript(sample[i], ses[i].PlayerIndex, 4), out InputFrame merged, 0);
            if (st == NetStep.Closed) { Check(false, $"gba bios: netplay peer {i} closed: {ses[i].CloseReason}"); return; }
            if (st == NetStep.Stall) { next[i] += 1; continue; }
            sample[i]++;
            cores[i].ApplyInput(merged); cores[i].RunFrame(); ses[i].EndFrame();
            cores[i].ReadSamples(drain);
            frames[i]++;
            next[i] += 1000 / ses[i].SessionFps * (1 + 0.003 * i) * ses[i].FrameTimeScale;
        }
        for (int t = 0; t < 3000; t++) { net.Now += 1; foreach (var s in ses) s.Settle(); }
        Check(cores[1].BiosId == fakeId && cores[0].StateHash() == cores[1].StateHash() && desync < 0,
            $"gba bios: netplay host on the original BIOS, joiner set to Built-in: the joiner runs the host's and stays in sync for {n} frames");
        foreach (var s in ses) s.Dispose();

        // the joiner lacks the host's BIOS: it leaves at once with a message naming it
        GbaBiosFile.Override = null;
        var net2 = new SimNet(5, 10, 0, 0);
        Func<double> clock2 = () => net2.Now;
        var h = NetplaySession.CreateHost(new SimTransport(net2, 0), make(true), new object(),
            new NetplayOptions { Delay = 1, Players = 2, PlayerName = "H", ClockMs = clock2, ManualService = true });
        var j = make(false);
        var c = NetplaySession.CreateJoin(new SimTransport(net2, 1), 0, j, new object(), new NetplayOptions { PlayerName = "C", ClockMs = clock2, ManualService = true });
        for (int t = 0; t < 8000 && !c.Closed; t++) { net2.Now += 1; h.Service(); c.Service(); }
        string why = c.CloseReason ?? "";
        Check(c.Closed && !c.IsRunning && why.Contains("gba_bios.bin", StringComparison.Ordinal) && j.BiosId == BiosIds.BuiltIn,
            $"gba bios: a joiner without the host's BIOS is told which one ({why})");
        h.Dispose(); c.Dispose();
    }

    static void FdsBiosStates()
    {
        string rom = Path.Combine("testroms", "fdsirqtests", "fdsirqtests.fds");
        if (!File.Exists(rom)) { Check(false, $"fds bios: missing {rom}"); return; }
        byte[] disk = File.ReadAllBytes(rom);
        var fake = FdsBios.BuiltIn;
        fake[0] ^= 0x5A; // the first byte of $E000: a font tile, never code the test reaches
        uint fakeId = Cartridge.Crc32Of(fake);
        Nes Make(bool original)
        {
            var n = new Nes();
            n.LoadCartridge(Cartridge.FromFds(n, disk, original ? (byte[])fake.Clone() : FdsBios.BuiltIn, rom));
            return n;
        }
        var saved = FdsBios.Override;
        try
        {
            var orig = Make(true);
            for (int i = 0; i < 60; i++) orig.RunFrame();
            byte[] st = orig.SaveState();
            FdsBios.Override = fake;
            var built = Make(false);
            built.LoadState(st);
            for (int i = 0; i < 60; i++) { built.RunFrame(); orig.RunFrame(); }
            Check(orig.BiosId == fakeId && built.BiosId == fakeId && built.StateHash() == orig.StateHash() && built.Cart!.Prg.AsSpan().SequenceEqual(fake),
                "fds bios: a state of the original BIOS loaded on the built-in one switches to it and stays in step");
            FdsBios.Override = null;
            var env = Environment.GetEnvironmentVariable("NES_FDS_BIOS");
            var none = Make(false);
            string? err = null;
            if (FdsBios.FindOriginal(rom) is { } real && Cartridge.Crc32Of(real) == fakeId) err = "(skipped)";
            else try { none.LoadState(st); } catch (InvalidDataException e) { err = e.Message; }
            Check(err != null && err.Contains("disksys.rom", StringComparison.Ordinal) && none.BiosId == BiosIds.BuiltIn,
                $"fds bios: without that disksys.rom the state is refused ({err}){(env != null ? " NES_FDS_BIOS set" : "")}");
            var b2 = Make(false);
            for (int i = 0; i < 30; i++) b2.RunFrame();
            var o2 = Make(true);
            o2.LoadState(b2.SaveState());
            Check(o2.BiosId == BiosIds.BuiltIn && o2.Cart!.Prg.AsSpan().SequenceEqual(FdsBios.BuiltIn), "fds bios: a built-in state switches the original back to built-in");
            var cart = new Nes();
            cart.LoadCartridge(Cartridge.Load(cart, Path.Combine("testroms", "other", "nestest.nes")));
            Check(cart.BiosId == null, "fds bios: a cartridge has no BIOS identity");
        }
        finally { FdsBios.Override = saved; }
    }
}
