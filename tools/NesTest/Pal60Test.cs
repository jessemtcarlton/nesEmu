using NesCore;
using NesCore.Audio;
using NesCore.Pacing;

/// <summary>
/// pal60test [palRom] [ntscRom] [--seconds N]: "Run 50 Hz games at 60 Hz" (NesCore/Pacing/HostRate.cs).
///  (1) rate decision: paced frame rate and audio tempo for NTSC / PAL / Dendy with the option off and on, in the NSF player,
///      with speed / fast-forward on top (100% = the 60 Hz rate), and in netplay, where the host's choice is the session's;
///  (2) the console really runs at the rate HostRate assumes: emulated frames per emulated second, measured from the APU's
///      sample count for a PAL ROM, the same ROM forced to Dendy and an NTSC ROM;
///  (3) a 60 Hz (and 59.94 Hz) display locks to a 50 Hz game with the option on (one frame per vblank), a 50 Hz display does not;
///  (4) the emulated frames are identical with the option on: it is host pacing only;
///  (5) audio, simulated in real time for N seconds (default 90) with the PAL ROM's real APU output and with a 1 kHz sine:
///      vsync-locked at 60 / 59.94 Hz and on the desktop's exact timer at 60.0988 fps, through SpeedAudio (time stretch at
///      x1.2018, pitch correction off to check the forced stretch) and the FramePacer's rate control into a device that
///      plays 48000 samples/s on its own clock. Checks: the measured frame rate, the queue stays near its target (no
///      underrun, no growth), the ratio stays within +-0.5%, the sine keeps its 1 kHz pitch.
/// </summary>
static class Pal60Test
{
    const string DefaultPal = @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Definitive\Mr. Gimmick (E).nes";
    const string DefaultNtsc = @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Definitive\Super Mario Bros. (W).nes";
    static int _fail, _pass;

    static void Check(bool ok, string what)
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
    }

    public static int Run(string[] args)
    {
        var pos = new List<string>();
        double seconds = 90;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--seconds" && i + 1 < args.Length) seconds = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
            else pos.Add(args[i]);
        }
        string pal = pos.Count > 0 ? pos[0] : DefaultPal, ntsc = pos.Count > 1 ? pos[1] : DefaultNtsc;

        Decisions();
        ConsoleRates(pal, ntsc);
        Locking();
        Netplay(pal);
        Identity(pal);
        Audio(pal, seconds);

        Console.WriteLine(_fail == 0 ? $"pal60test: ALL PASS ({_pass} checks)" : $"pal60test: {_fail} FAILED, {_pass} passed");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ (1) rate decision
    static void Decisions()
    {
        Console.WriteLine("pal60test: rate decision (paced fps at 100%, audio tempo)");
        foreach (var region in new[] { Region.Ntsc, Region.Pal, Region.Dendy })
            foreach (bool on in new[] { false, true })
                foreach (var (nsf, what) in new[] { (false, "game"), (true, "NSF player") })
                {
                    double fps = HostRate.PacedFps(on, region, nsf), tempo = HostRate.AudioTempo(100, on, region, nsf);
                    bool applies = on && region != Region.Ntsc && !nsf;
                    double wantFps = applies || region == Region.Ntsc ? 60.0988 : 50.0070, wantTempo = applies ? 60.0988 / 50.0070 : 1;
                    Check(HostRate.Pal60Applies(on, region, nsf) == applies && fps == wantFps && Math.Abs(tempo - wantTempo) < 1e-12,
                        $"{region,-5} option {(on ? "on " : "off")} {what,-10}: {fps:0.0000} fps, tempo {tempo:0.00000}{(applies ? " (PAL at 60 Hz)" : "")}");
                }
        Check(Math.Abs(HostRate.Pal60Tempo - 1.20180) < 1e-4, $"PAL at 60 Hz is {(HostRate.Pal60Tempo - 1) * 100:0.00}% faster");
        foreach (int speed in new[] { 50, 200, 400 })
        {
            double t = HostRate.AudioTempo(speed, true, Region.Pal, false);
            double fps = HostRate.PacedFps(true, Region.Pal, false) * speed / 100;
            Check(Math.Abs(t - speed / 100.0 * HostRate.Pal60Tempo) < 1e-12 && Math.Abs(fps - 0.600988 * speed) < 1e-9,
                $"PAL at 60 Hz, speed {speed}%: {fps:0.00} fps, tempo {t:0.0000}");
        }
    }

    // ------------------------------------------------------------------ (2) the console's own rate
    static Nes Load(string rom, Region? force = null)
    {
        var old = Cartridge.ForceRegion;
        Cartridge.ForceRegion = force;
        try { var n = new Nes(); n.LoadCartridge(Cartridge.Load(n, rom)); return n; }
        finally { Cartridge.ForceRegion = old; }
    }

    static void ConsoleRates(string pal, string ntsc)
    {
        Console.WriteLine("pal60test: console frame rates (emulated frames per emulated second, from the APU sample count)");
        foreach (var (rom, force) in new[] { (pal, (Region?)null), (pal, Region.Dendy), (ntsc, (Region?)null) })
        {
            if (!File.Exists(rom)) { Console.WriteLine("SKIP  " + rom + " not found"); continue; }
            var n = Load(rom, force);
            var buf = new float[8192];
            long samples = 0;
            const int frames = 1200;
            for (int f = 0; f < 120; f++) { n.RunFrame(); n.Apu.ReadSamples(buf); }
            for (int f = 0; f < frames; f++) { n.RunFrame(); samples += n.Apu.ReadSamples(buf); }
            double fps = frames * (double)n.Apu.SampleRate / samples;
            double want = HostRate.ConsoleFps(n.Region);
            Check(Math.Abs(fps / want - 1) < 0.001, $"{Path.GetFileName(rom)} as {n.Region}: {fps:0.000} fps (HostRate: {want})");
        }
    }

    // ------------------------------------------------------------------ (3) vsync lock
    static void Locking()
    {
        Console.WriteLine("pal60test: vsync lock (vblanks per frame, 0 = timer pacing)");
        foreach (var (hz, on, want) in new[] { (60.0, false, 0), (60.0, true, 1), (59.94, true, 1), (120.0, true, 2), (50.0, false, 1), (50.0, true, 0) })
        {
            double fps = HostRate.PacedFps(on, Region.Pal, false);
            int n = FramePacer.LockInterval(hz, fps);
            Check(n == want, $"{hz} Hz display, PAL game, option {(on ? "on " : "off")}: N={n}");
        }
        Check(HostRate.Pal60Option(true, null) && !HostRate.Pal60Option(false, null), "outside netplay the local setting counts");
    }

    /// <summary>Netplay: the host's PAL-at-60-Hz choice (and speed) is the session's, on every peer whatever its own setting.</summary>
    static void Netplay(string pal)
    {
        if (!File.Exists(pal)) { Console.WriteLine("SKIP  netplay: " + pal + " not found"); return; }
        foreach (var (hostOn, guestOn, speed) in new[] { (true, false, 100), (false, true, 100), (true, true, 150) })
        {
            var net = new SimNet(1, 5, 1, 0);
            Func<double> clock = () => net.Now;
            var hn = Load(pal); var gn = Load(pal);
            var host = NetplaySession.CreateHost(new SimTransport(net, 0), hn, new object(), new NetplayOptions { Pal60 = hostOn, SpeedPercent = speed, ClockMs = clock, ManualService = true });
            var guest = NetplaySession.CreateJoin(new SimTransport(net, 1), 0, gn, new object(), new NetplayOptions { Pal60 = guestOn, ClockMs = clock, ManualService = true });
            for (int t = 0; t < 20000 && !(host.IsRunning && guest.IsRunning); t++) { net.Now += 1; host.Service(); guest.Service(); }
            double want = (hostOn ? 60.0988 : 50.0070) * speed / 100;
            bool ok = host.IsRunning && guest.IsRunning && HostRate.Pal60Option(guestOn, guest) == hostOn && HostRate.Pal60Option(hostOn, host) == hostOn
                      && Math.Abs(host.SessionFps - want) < 1e-9 && Math.Abs(guest.SessionFps - want) < 1e-9;
            Check(ok, $"netplay PAL game, host option {(hostOn ? "on" : "off")}, guest option {(guestOn ? "on" : "off")}, {speed}%: both pace at {guest.SessionFps:0.000} fps ({guest.SpeedText})");
            host.Dispose(); guest.Dispose();
        }
    }

    // ------------------------------------------------------------------ (4) emulation unchanged
    static ulong Hash(ReadOnlySpan<byte> d)
    {
        ulong h = 14695981039346656037UL;
        foreach (byte b in d) { h ^= b; h *= 1099511628211UL; }
        return h;
    }

    static List<ulong> Timeline(string rom, int frames, Action<float[], int>? host)
    {
        var n = Load(rom);
        var list = new List<ulong>(frames);
        var buf = new float[8192];
        for (int f = 0; f < frames; f++)
        {
            n.ApplyInput(new PortInput { Pad1 = (byte)(f % 120 < 6 ? Controller.Start : f > 400 ? Controller.Right | ((f & 16) != 0 ? Controller.A : 0) : 0) });
            n.RunFrame();
            int c = n.Apu.ReadSamples(buf);
            host?.Invoke(buf, c);
            list.Add(Hash(System.Runtime.InteropServices.MemoryMarshal.AsBytes(n.Ppu.FrameBuffer.AsSpan())) ^ Hash(n.Ram) * 31 ^ (ulong)c);
        }
        return list;
    }

    static void Identity(string pal)
    {
        if (!File.Exists(pal)) { Console.WriteLine("SKIP  emulation identity: " + pal + " not found"); return; }
        var plain = Timeline(pal, 1500, null);
        var sa = new SpeedAudio(48000) { PitchCorrect = false };
        var paced = Timeline(pal, 1500, (b, c) => sa.Process(b, c, HostRate.AudioTempo(100, true, Region.Pal, false), out _, true));
        int diff = plain.Zip(paced).Count(p => p.First != p.Second);
        Check(diff == 0, $"{Path.GetFileName(pal)}: 1500 frames identical with and without PAL at 60 Hz audio / pacing ({diff} differ)");
    }

    // ------------------------------------------------------------------ (5) audio in real time
    sealed class Device(double rate, double target, double drift)
    {
        public double Written = target, Underrun;
        public double Played(double t) => t * rate * (1 + drift);
        public double Queue(double t)
        {
            double q = Written - Played(t);
            if (q < 0) { Underrun += -q; Written -= q; q = 0; }
            return q;
        }
        /// <summary>What a host can read: the position in 192-sample steps (AudioTrack head position / WASAPI period).</summary>
        public double Measured(double t) => Written - Math.Floor(Played(t) / 192) * 192;
    }

    static void Audio(string pal, double seconds)
    {
        Console.WriteLine($"pal60test: audio, {seconds} simulated seconds per case, 48 kHz device, queue target 1184 samples");
        bool haveRom = File.Exists(pal);
        if (!haveRom) Console.WriteLine("SKIP  real APU audio: " + pal + " not found (sine only)");
        foreach (var src in haveRom ? new[] { "sine", "game" } : new[] { "sine" })
            foreach (var (mode, hz) in new[] { ("vsync-locked", 60.0), ("vsync-locked", 59.94), ("exact timer", 0.0) })
                AudioCase(pal, src, mode, hz, seconds, true);
        AudioCase(pal, "sine", "exact timer", 0, seconds, false); // option off: the reference
    }

    static void AudioCase(string pal, string src, string mode, double hz, double seconds, bool on)
    {
        const int Rate = 48000;
        const double Target = 1184;
        double consoleFps = HostRate.PalFps, fps = HostRate.PacedFps(on, Region.Pal, false);
        double tempo = HostRate.AudioTempo(100, on, Region.Pal, false);
        Nes? nes = null;
        if (src == "game") { nes = Load(pal); nes.Apu.SampleRate = Rate; }
        var sa = new SpeedAudio(Rate) { PitchCorrect = false }; // the forced stretch: normal play is never muted
        var pacer = new FramePacer();
        var rs = new RateResampler();
        var dev = new Device(Rate, Target, 100e-6); // the audio clock 100 ppm off the frame clock
        var rng = new Random(7);
        var buf = new float[8192];
        double acc = 0, phase = 0;
        double rMin = 9, rMax = 0, qMin = double.MaxValue, qMax = 0, settle = 10;
        long frames = 0, framesAfterSettle = 0, crossings = 0, outAfterSettle = 0;
        float prev = 0;
        double tFirst = -1, tLast = 0, underrunAtSettle = -1;
        bool locked = false;
        if (hz > 0) { pacer.Vsync.Nominal = Math.Round(hz); pacer.Update(true, fps); locked = pacer.Locked; }
        double period = hz > 0 ? 1 / hz : 1 / fps;
        long tick = 0;
        while (true)
        {
            double t;
            if (locked)
            {
                tick += pacer.Interval;
                t = tick * period + (rng.NextDouble() * 2 - 1) * 0.001; // vblank callback jitter
                pacer.Vsync.Tick(t);
                pacer.Update(true, fps);
            }
            else { tick++; t = tick / fps + rng.NextDouble() * 0.0005; pacer.Update(false, fps); }
            if (t > seconds) break;
            int n;
            if (nes != null)
            {
                nes.ApplyInput(new PortInput { Pad1 = (byte)(frames % 300 < 5 ? Controller.Start : 0) });
                nes.RunFrame();
                n = nes.Apu.ReadSamples(buf);
            }
            else
            {
                acc += Rate / consoleFps; // the APU: one second of samples per emulated second
                n = (int)acc; acc -= n;
                for (int i = 0; i < n; i++) { buf[i] = (float)(0.5 * Math.Sin(phase)); phase += 2 * Math.PI * 1000 / Rate; }
            }
            var o = sa.Process(buf, n, tempo, out int m, on);
            double q = dev.Queue(t);
            // vsync-locked: the pacer's ratio; exact timer (desktop): only the device clock drift, base ratio 1
            double ratio = locked ? pacer.AudioRatio(dev.Measured(t), Target, fps) : pacer.Drc.Update(1.0, dev.Measured(t), Target);
            o = rs.Process(o, m, ratio, out m);
            dev.Written += m;
            frames++;
            if (t > settle)
            {
                if (tFirst < 0) { tFirst = t; underrunAtSettle = dev.Underrun; }
                tLast = t; framesAfterSettle++;
                rMin = Math.Min(rMin, ratio); rMax = Math.Max(rMax, ratio);
                qMin = Math.Min(qMin, q); qMax = Math.Max(qMax, q);
                outAfterSettle += m;
                for (int i = 0; i < m; i++) { if (prev < 0 && o[i] >= 0) crossings++; prev = o[i]; }
            }
        }
        double secs = tLast - tFirst;
        double measuredFps = (framesAfterSettle - 1) / secs;
        double wantFps = locked ? hz / pacer.Interval : fps;
        string name = $"{(on ? "PAL at 60 Hz" : "PAL at 50 Hz")}, {src}, {mode}{(hz > 0 ? $" {hz} Hz" : "")}";
        Console.WriteLine($"      {name}: {measuredFps:0.000} fps (x{measuredFps / consoleFps:0.0000} of the console), ratio {rMin:0.00000}..{rMax:0.00000}, " +
                          $"queue {qMin:0}..{qMax:0}, underrun {dev.Underrun:0} samples ({underrunAtSettle:0} before {settle} s), output {outAfterSettle / secs:0} samples/s");
        Check(hz <= 0 ? !locked : locked, name + (hz > 0 ? ": vsync-locked" : ": timer-paced"));
        Check(Math.Abs(measuredFps / wantFps - 1) < 0.001, $"{name}: frame rate {measuredFps:0.000} (want {wantFps:0.000})");
        Check(dev.Underrun == 0, $"{name}: no underrun, from the start ({dev.Underrun:0} samples)");
        Check(qMin > 0.2 * Target && qMax < 2.2 * Target, $"{name}: queue bounded {qMin:0}..{qMax:0} (target {Target})");
        Check(rMin >= 0.995 - 1e-12 && rMax <= 1.005 + 1e-12, $"{name}: ratio within +-0.5%");
        if (src == "sine")
        {
            double pitch = crossings / secs;
            Check(Math.Abs(pitch / 1000 - 1) < 0.006, $"{name}: pitch {pitch:0.0} Hz (1000 Hz sine)");
        }
    }
}
