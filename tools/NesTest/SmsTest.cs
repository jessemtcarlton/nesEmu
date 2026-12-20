using System.Diagnostics;
using NesCore.Systems;
using SmsCore;

// smstest [--root <dir containing testroms/>] [--part roms|state] [--verbose] [--shots dir]
//   The Sega 8-bit core: the VDP test ROM's result screens, save state round trips, determinism and damaged-state refusal on
//   the three models.
// smsshot <rom|zip> <frames> <out.png> [--model sg|sms|gg] [--idle] [--press f:buttons ...] [--dump addr:len]
//   Runs a game headless with the compat script's input (or none) and saves the last picture.
static class SmsTest
{
    /// <summary>The model a system runs as.</summary>
    public static SmsModel ModelOf(ConsoleSystem s) => s switch
    {
        ConsoleSystem.Sg1000 => SmsModel.Sg1000,
        ConsoleSystem.GameGear => SmsModel.GameGear,
        _ => SmsModel.MasterSystem,
    };

    /// <summary>A game file or the game inside a zip, with the name the region rules read.</summary>
    public static (byte[] Data, string Name) ReadRom(string path, ConsoleSystem sys)
    {
        byte[] file = File.ReadAllBytes(path);
        if (!RomFiles.IsZip(file)) return (file, Path.GetFileName(path));
        var (data, name, _, _) = RomFiles.ExtractRom(file, Path.GetFileName(path), RomFiles.Extensions(sys));
        return (data, Path.GetFileNameWithoutExtension(path) + Path.GetExtension(name));
    }

    static ConsoleSystem SystemOf(string path, string? model) => model switch
    {
        "sg" => ConsoleSystem.Sg1000,
        "gg" => ConsoleSystem.GameGear,
        "sms" => ConsoleSystem.MasterSystem,
        _ => RomFiles.Detect(path) is var s && RomFiles.IsSega8(s) ? s : ConsoleSystem.MasterSystem,
    };

    public static int Shot(string[] a)
    {
        if (a.Length < 4) { Console.WriteLine("smsshot <rom|zip> <frames> <out.png> [--model sg|sms|gg] [--idle] [--press f:hex ...]"); return 1; }
        string? model = null;
        bool idle = false, pcs = false;
        var presses = new List<(int Frame, byte Buttons)>();
        (int At, int Len)? dump = null;
        for (int i = 4; i < a.Length; i++)
        {
            if (a[i] == "--model") model = a[++i];
            else if (a[i] == "--idle") idle = true;
            else if (a[i] == "--pcs") pcs = true;
            else if (a[i] == "--dump")
            {
                var parts = a[++i].Split(':');
                dump = (Convert.ToInt32(parts[0], 16), Convert.ToInt32(parts[1], 16));
            }
            else if (a[i] == "--press")
            {
                var parts = a[++i].Split(':');
                presses.Add((int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), Convert.ToByte(parts[1], 16)));
            }
        }
        var sys = SystemOf(a[1], model);
        var (data, name) = ReadRom(a[1], sys);
        var sms = new Sms { DiscardOutput = true };
        sms.Load(data, ModelOf(sys), name);
        int frames = int.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
        var sw = Stopwatch.StartNew();
        for (int f = 0; f < frames; f++)
        {
            byte b = idle || presses.Count > 0 ? (byte)0 : CompatTest.SmsScriptedInput(f, sms.Model);
            foreach (var (pf, pb) in presses) if (f >= pf && f < pf + 6) b |= pb;
            sms.SetButtons(0, b);
            if (pcs && f == frames - 1)
            {
                var hist = new Dictionary<ushort, int>();
                sms.StepHook = () => hist[sms.Cpu.PC] = hist.GetValueOrDefault(sms.Cpu.PC) + 1;
                sms.RunFrame();
                sms.StepHook = null;
                Console.WriteLine("last frame PCs: " + string.Join(' ', hist.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key:X4}x{kv.Value}")));
                continue;
            }
            sms.RunFrame();
        }
        Console.WriteLine($"{name}: {sms.ConsoleSystem} {sms.RegionName} mapper {sms.Mapper}, {frames} frames in {sw.Elapsed.TotalSeconds:F2} s ({frames / sw.Elapsed.TotalSeconds:F0} fps), PC={sms.Cpu.PC:X4} IFF1={sms.Cpu.Iff1} VDP R0={sms.Vdp.Regs[0]:X2} R1={sms.Vdp.Regs[1]:X2} R10={sms.Vdp.Regs[10]:X2}");
        if (dump is (int at, int len))
            Console.WriteLine(string.Join(' ', Enumerable.Range(at, len).Select(x => sms.Peek((ushort)x).ToString("X2", System.Globalization.CultureInfo.InvariantCulture))));
        CompatTest.Png.Save(sms.FrameBuffer, a[3], sms.FrameWidth, sms.FrameHeight);
        return 0;
    }

    public static int Run(string[] a)
    {
        string root = "testroms";
        string? part = null, shots = null;
        bool verbose = false;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--root") root = Path.Combine(a[++i], "testroms");
            else if (a[i] == "--part") part = a[++i];
            else if (a[i] == "--shots") shots = a[++i];
            else if (a[i] == "--verbose") verbose = true;
        }
        string dir = Path.Combine(root, "sms");
        int failed = 0;
        var sw = Stopwatch.StartNew();
        if (part is null or "roms") failed += RunRoms(dir, shots, verbose);
        if (part is null or "state") failed += RunStateChecks(dir);
        Console.WriteLine($"smstest: {failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- test ROMs

    /// <summary>FluBBa's VDP test: "SMS VDP Test" runs 55 tests on three pages (button 1 starts it and turns the pages) and
    /// keeps each result in RAM from C900h (test n at C900h + n - 1; 0 = passed, FFh = failed; test 21 holds the TV system).
    /// Every test passes on the Master System.</summary>
    static int RunRoms(string dir, string? shots, bool verbose)
    {
        string rom = Path.Combine(dir, "vdptest", "VDPTEST.sms");
        if (!File.Exists(rom)) { Console.WriteLine($"missing {rom}: run scripts/fetch-sms-testroms.sh"); return 1; }
        var sms = new Sms { DiscardOutput = true };
        sms.Load(File.ReadAllBytes(rom), SmsModel.MasterSystem, "VDPTEST.sms");
        int[] presses = [300, 700, 1100];
        for (int f = 0; f < 1500; f++)
        {
            sms.SetButtons(0, presses.Any(p => f >= p && f < p + 6) ? Sms.Button1 : (byte)0);
            sms.RunFrame();
            if (shots != null && presses.Contains(f + 1))
            {
                Directory.CreateDirectory(shots);
                CompatTest.Png.Save(sms.FrameBuffer, Path.Combine(shots, $"vdptest-page{Array.IndexOf(presses, f + 1)}.png"), sms.FrameWidth, sms.FrameHeight);
            }
        }
        int failed = 0;
        var tests = Enumerable.Range(1, 19).Concat(Enumerable.Range(21, 16)).Concat(Enumerable.Range(41, 20));
        foreach (int t in tests)
        {
            byte r = sms.Peek((ushort)(0xC8FF + t));
            bool ok = t == 21 ? r != 0xFF : r == 0;
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"VDPTEST test {t}: {(ok ? "ok" : "FAIL")} ({r:X2})");
        }
        Console.WriteLine($"VDPTEST: {55 - failed}/55 passed");
        return failed;
    }

    // ---------------------------------------------------------------- states

    /// <summary>On each model: a state saved at frame 120 and loaded after 60 more frames replays the same 60 frames; two power-ons
    /// run identically; a damaged state is refused and leaves the console as it was; the raw (rewind) states round trip.</summary>
    static int RunStateChecks(string dir)
    {
        string rom = Path.Combine(dir, "vdptest", "VDPTEST.sms");
        if (!File.Exists(rom)) { Console.WriteLine($"missing {rom}"); return 1; }
        byte[] data = File.ReadAllBytes(rom);
        int failed = 0;
        foreach (var model in new[] { SmsModel.MasterSystem, SmsModel.GameGear, SmsModel.Sg1000 })
        {
            var a = new Sms { DiscardOutput = true };
            a.Load(data, model, "VDPTEST.sms");
            for (int f = 0; f < 120; f++) { a.SetButtons(0, (byte)(f % 40 < 3 ? Sms.Button1 : 0)); a.RunFrame(); }
            byte[] state = a.SaveState();
            var hashes = new uint[60];
            for (int f = 0; f < 60; f++) { a.SetButtons(0, (byte)(f % 20 < 2 ? Sms.Button2 : 0)); a.RunFrame(); hashes[f] = a.StateHash(); }
            a.LoadState(state);
            bool same = true;
            for (int f = 0; f < 60; f++) { a.SetButtons(0, (byte)(f % 20 < 2 ? Sms.Button2 : 0)); a.RunFrame(); same &= a.StateHash() == hashes[f]; }
            Report($"{model} state round trip", same, ref failed);

            var b = new Sms { DiscardOutput = true };
            b.Load(data, model, "VDPTEST.sms");
            var c = new Sms { DiscardOutput = true };
            c.Load(data, model, "VDPTEST.sms");
            bool det = true;
            for (int f = 0; f < 200; f++) { b.SetButtons(0, (byte)(f % 50 < 4 ? Sms.Button1 : 0)); c.SetButtons(0, (byte)(f % 50 < 4 ? Sms.Button1 : 0)); b.RunFrame(); c.RunFrame(); det &= b.StateHash() == c.StateHash(); }
            Report($"{model} determinism", det, ref failed);

            uint before = a.StateHash();
            var bad = (byte[])state.Clone();
            for (int i = 24; i < bad.Length; i += 7) bad[i] ^= 0x5A;
            bool refused;
            try { a.LoadState(bad); refused = false; }
            catch (InvalidDataException) { refused = true; }
            Report($"{model} damaged state refused", refused && a.StateHash() == before, ref failed);
            var truncated = state.AsSpan(0, state.Length / 2).ToArray();
            try { a.LoadState(truncated); refused = false; }
            catch (InvalidDataException) { refused = true; }
            Report($"{model} truncated state refused", refused && a.StateHash() == before, ref failed);

            using var raw = new MemoryStream();
            a.SaveStateRaw(raw);
            uint h0 = a.StateHash();
            for (int f = 0; f < 30; f++) a.RunFrame();
            a.LoadStateRaw(raw.ToArray());
            Report($"{model} raw state round trip", a.StateHash() == h0, ref failed);
        }
        return failed;
    }

    static void Report(string what, bool ok, ref int failed)
    {
        Console.WriteLine($"{what}: {(ok ? "ok" : "FAIL")}");
        if (!ok) failed++;
    }
}
