using System.Text;
using NesCore;

// accuracycoin <AccuracyCoin.nes> [--shot out.png] [--frames N]
//
// Runs every test in 100thCoin's AccuracyCoin (https://github.com/100thCoin/AccuracyCoin) headless:
// presses Start while the cursor is on the page index (the power-on state), which makes the ROM run every
// test and draw its result table. Test names and result addresses are parsed from the ROM's own menu
// tables, so new ROM revisions work without changes here.
//
// ROM layout (see AccuracyCoin.asm, "TestPages:"):
//   TableTable: .word Suite_xxx ... (immediately followed by the first suite, so it ends where Suite #0 begins)
//   Suite:      header text, $FF, then entries [name text, $FF, .word resultAddr, .word testAddr]..., $FF
//   name text may contain $F0-$F4 abbreviation bytes (Indirect / Zero Page / Absolute / Immediate / "Unofficial Instructions: ").
// Results (RAM $0400-$04FF): 0 = not run, $FF = skipped, bit0 = 1 -> PASS (bits 2+ = which of several
// acceptable behaviours), bit0 = 0 -> FAIL with error code = value >> 2. Entries whose result address is on
// page 3 ($03FF) are "DRAW" tests that only print information and are not scored.
static class AccuracyCoinTest
{
    public record Result(string Page, string Name, ushort Addr, byte Value, bool Crashed = false)
    {
        public bool IsDraw => Addr >> 8 == 3;
        public bool Pass => !IsDraw && Value != 0 && Value != 0xFF && (Value & 1) == 1;
        public string Status => IsDraw ? "DRAW" : Crashed ? "CRASH/HANG" : Value switch
        {
            0 => "NOT RUN",
            0xFF => "SKIPPED",
            _ when (Value & 1) == 1 => Value >> 2 == 0 ? "PASS" : $"PASS (behaviour {Value >> 2})",
            _ => $"FAIL {ErrCode(Value >> 2)}",
        };
        // The ROM prints error codes 1-9 then A-Z (see README "Error Codes")
        static string ErrCode(int c) => c < 10 ? c.ToString() : ((char)('A' + c - 10)).ToString();
    }

    public static int Run(string[] a)
    {
        string rom = a.Length > 1 ? a[1] : Path.Combine("testroms", "accuracycoin", "AccuracyCoin.nes"); // the documented command: from the repo root
        string? shot = null; int maxFrames = 60 * 120; bool quiet = false;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--shot") shot = a[++i];
            else if (a[i] == "--frames") maxFrames = int.Parse(a[++i]);
            else if (a[i] == "--quiet") quiet = true;
            else if (a[i] == "--only") _only = a[++i]; // run only tests whose name contains this text (debugging)
            else if (a[i] == "--nooamcorruption") _oamCorruption = false; // disable Ppu.EmulateOamCorruption (on by default)
        }
        var results = RunAll(rom, maxFrames, shot, out string err);
        if (_only != null) results = results?.Where(r => r.Name.Contains(_only, StringComparison.OrdinalIgnoreCase)).ToList();
        if (results == null) { Console.WriteLine("FAIL  " + err); return 1; }
        string page = "";
        foreach (var r in results)
        {
            if (quiet && (r.Pass || r.IsDraw)) continue;
            if (r.Page != page) { page = r.Page; Console.WriteLine($"-- {page}"); }
            Console.WriteLine($"   {r.Status,-20} {r.Name}");
        }
        int scored = results.Count(r => !r.IsDraw), pass = results.Count(r => r.Pass);
        Console.WriteLine($"\nAccuracyCoin: {pass}/{scored} passed");
        return pass == scored ? 0 : 1;
    }

    /// <summary>
    /// Runs all tests. If a test crashes or hangs the emulated program (the ROM's "running all tests" flag
    /// drops, or the test counter stops advancing), the run is restarted from power-on with every test that
    /// already has a result, plus the crashing one, marked as skipped ($FF, the ROM's own B-button skip marker),
    /// so one bad test cannot hide the results of the rest. Crashed tests get Value = 0 and Crashed = true.
    /// </summary>
    static string? _only;
    static bool _oamCorruption = true;

    public static List<Result>? RunAll(string rom, int maxFrames, string? shot, out string err)
    {
        const ushort RunningAllTests = 0x35, PostAllTestTally = 0x37;
        const int HangFrames = 60 * 20; // no single test takes anywhere near 20 s
        bool dbg = Environment.GetEnvironmentVariable("AC_DEBUG") == "1";
        err = "";
        var known = new Dictionary<ushort, byte>();
        var crashed = new HashSet<ushort>();
        List<(string page, string name, ushort addr)>? tests = null;
        Nes nes = null!;
        for (int attempt = 0; attempt < 40; attempt++)
        {
            nes = new Nes();
            RevEnv.Apply(nes);
            nes.LoadCartridge(Cartridge.Load(nes, rom));
            nes.Ppu.EmulateOamCorruption = _oamCorruption;
            tests ??= ParseMenu(nes);
            var scored = tests.Where(t => t.addr >> 8 != 3).ToList();
            // Wait for the main menu, mark already-known tests as skipped, then press Start on the page index.
            int f = 0;
            for (; f < 120; f++) nes.RunFrame();
            foreach (var t in scored)
                if (known.ContainsKey(t.addr) || crashed.Contains(t.addr) || (_only != null && !t.name.Contains(_only, StringComparison.OrdinalIgnoreCase)))
                    nes.Poke(t.addr, 0xFF);
            // Progress = a change in the result page. Tests may clear zero page (where the "running" flag lives) and
            // a crash may reset the ROM (which clears page 4), so results are collected every frame as they appear.
            bool started = false, done = false; int progressFrame = f; uint lastHash = 0;
            var got = new Dictionary<ushort, byte>();
            for (; f < maxFrames; f++)
            {
                nes.Pads[0].Buttons = f < 130 ? Controller.Start : (byte)0;
                nes.RunFrame();
                byte running = nes.Peek(RunningAllTests);
                if (dbg) Console.WriteLine($"f={f} run={running} tally={nes.Peek(PostAllTestTally)} PC={nes.Cpu.PC:X4}");
                if (running == 1) started = true;
                if (!started) continue;
                uint h = 2166136261;
                foreach (var t in scored)
                {
                    byte v = nes.Peek(t.addr);
                    h = (h ^ v) * 16777619;
                    if (v != 0 && v != 0xFF) got[t.addr] = v;
                }
                if (h != lastHash) { lastHash = h; progressFrame = f; }
                if (running == 0 && scored.All(t => nes.Peek(t.addr) != 0)) { done = true; break; }
                if (f - progressFrame < HangFrames) continue;
                // crash/hang: keep what finished, mark the first test without a result (tests run in menu order) as crashed
                foreach (var kv in got) known.TryAdd(kv.Key, kv.Value);
                var victim = scored.FirstOrDefault(t => !known.ContainsKey(t.addr) && !crashed.Contains(t.addr)
                    && (_only == null || t.name.Contains(_only, StringComparison.OrdinalIgnoreCase)));
                if (victim.name == null) { done = true; break; }
                crashed.Add(victim.addr);
                if (dbg) Console.WriteLine($"crash/hang in {victim.name}");
                break;
            }
            if (done)
            {
                foreach (var t in scored) { byte v = nes.Peek(t.addr); if (v != 0xFF && !known.ContainsKey(t.addr)) known[t.addr] = v; }
                break;
            }
            if (f >= maxFrames) { err = $"AccuracyCoin did not finish within {maxFrames} frames (started={started}, PC={nes.Cpu.PC:X4})"; return null; }
        }
        // let the result table draw
        for (int i = 0; i < 30; i++) nes.RunFrame();
        if (shot != null) NesCore.Display.PngWriter.Save(shot, nes.Ppu.FrameBuffer, 256, 240);
        return tests!.Select(t => new Result(t.page, t.name, t.addr,
            known.TryGetValue(t.addr, out var v) ? v : (byte)0, crashed.Contains(t.addr) && !known.ContainsKey(t.addr))).ToList();
    }

    static List<(string page, string name, ushort addr)> ParseMenu(Nes nes)
    {
        byte Rd(int addr) => nes.Peek((ushort)addr);
        ushort Word(int addr) => (ushort)(Rd(addr) | Rd(addr + 1) << 8);
        // find the first suite header "CPU Behavior",$FF in PRG
        byte[] key = Encoding.ASCII.GetBytes("CPU Behavior\xFF".Replace('\xFF', '?')); key[^1] = 0xFF;
        int suite0 = -1;
        for (int p = 0x8000; p < 0x10000 - key.Length && suite0 < 0; p++)
        {
            int k = 0; while (k < key.Length && Rd(p + k) == key[k]) k++;
            if (k == key.Length) suite0 = p;
        }
        if (suite0 < 0) throw new InvalidDataException("AccuracyCoin menu table not found");
        // TableTable ends at suite0; walk backwards to its first entry, which points at suite0
        int tt = suite0 - 2;
        while (Word(tt) != suite0) tt -= 2;
        var list = new List<(string, string, ushort)>();
        for (int e = tt; e < suite0; e += 2)
        {
            int p = Word(e);
            string page = Text(ref p);
            while (Rd(p) != 0xFF)
            {
                string name = Text(ref p);
                ushort res = Word(p); p += 4;
                list.Add((page, name, res));
            }
        }
        return list;

        string Text(ref int p)
        {
            var sb = new StringBuilder();
            for (byte b; (b = Rd(p++)) != 0xFF;)
                sb.Append(b switch
                {
                    0xF0 => " Indirect", 0xF1 => " Zero Page", 0xF2 => " Absolute", 0xF3 => " Immediate",
                    0xF4 => "Unofficial Instructions: ", _ => ((char)b).ToString(),
                });
            return sb.ToString();
        }
    }
}
