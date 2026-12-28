using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using GbCore;
using NesCore.Display;

// gbtest [--root <dir containing testroms/>] [--only <substring>] [--verbose] [--boot builtin]
//   (--boot builtin: every ROM starts through BeamRacer's own boot program, GbBootRoms, instead of directly)
//   Game Boy core: public test ROMs from testroms/gb (scripts/fetch-gb-testroms.sh), headless, pass/fail per ROM:
//   blargg (serial text / $A000 signature), Mooneye (LD B,B with Fibonacci registers), dmg-acid2 / cgb-acid2 and Mealybug
//   (picture against the reference PNG), then save-state round trip and determinism. Exit code 1 if anything fails.
// gbframes <rom> [frames] [--model dmg|cgb]   speed: frames per second, headless, one core
// gbshot <rom> <frames> <out.png> [--model dmg|cgb] [--idle] [--boot builtin]   (taps Start and A unless --idle)
static class GbTest
{
    sealed record Result(string Suite, string Name, bool? Pass, string Detail);

    public static int Run(string[] a)
    {
        string root = "testroms";
        string? only = null;
        bool verbose = false;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--root") root = Path.Combine(a[++i], "testroms");
            else if (a[i] == "--only") only = a[++i];
            else if (a[i] == "--verbose") verbose = true;
            else if (a[i] == "--boot") _builtinBoot = a[++i] == "builtin";
        }
        string gb = Path.Combine(root, "gb");
        if (!Directory.Exists(gb)) { Console.WriteLine($"missing {gb}: run scripts/fetch-gb-testroms.sh"); return 1; }

        var jobs = new List<(string Suite, string Path, Func<string, Result> Run)>();
        void Add(string suite, IEnumerable<string> files, Func<string, Result> run)
        {
            foreach (var f in files.Order(StringComparer.Ordinal))
                if (only == null || f.Contains(only, StringComparison.OrdinalIgnoreCase)) jobs.Add((suite, f, run));
        }
        string B(string p) => Path.Combine(gb, "blargg", p);
        Add("blargg cpu_instrs", Files(B("cpu_instrs"), "individual"), f => Blargg("blargg cpu_instrs", f, GbModel.Dmg, 60 * 60));
        Add("blargg instr_timing", Files(B("instr_timing"), null), f => Blargg("blargg instr_timing", f, GbModel.Dmg, 60 * 30));
        Add("blargg mem_timing", Files(B("mem_timing"), "individual"), f => Blargg("blargg mem_timing", f, GbModel.Dmg, 60 * 30));
        Add("blargg mem_timing-2", Files(B("mem_timing-2"), "rom_singles"), f => Blargg("blargg mem_timing-2", f, GbModel.Dmg, 60 * 30));
        Add("blargg halt_bug", Files(B("halt_bug"), null), f => Blargg("blargg halt_bug", f, GbModel.Dmg, 60 * 30));
        Add("blargg dmg_sound", Files(B("dmg_sound"), "rom_singles"), f => Blargg("blargg dmg_sound", f, GbModel.Dmg, 60 * 60));
        Add("blargg cgb_sound", Files(B("cgb_sound"), "rom_singles"), f => Blargg("blargg cgb_sound", f, GbModel.Cgb, 60 * 60));
        Add("blargg oam_bug", Files(B("oam_bug"), "rom_singles"), f => Blargg("blargg oam_bug", f, GbModel.Dmg, 60 * 60));
        string mo = Path.Combine(gb, "mooneye");
        Add("mooneye acceptance", Directory.EnumerateFiles(Path.Combine(mo, "acceptance"), "*.gb", SearchOption.AllDirectories), f => Mooneye("mooneye acceptance", f));
        Add("mooneye emulator-only", Directory.EnumerateFiles(Path.Combine(mo, "emulator-only"), "*.gb", SearchOption.AllDirectories), f => Mooneye("mooneye emulator-only", f));
        Add("mooneye misc", Directory.EnumerateFiles(Path.Combine(mo, "misc"), "*.gb", SearchOption.AllDirectories), f => Mooneye("mooneye misc", f));
        string acid = Path.Combine(gb, "acid2");
        Add("acid2", [Path.Combine(acid, "dmg-acid2.gb")], f => Acid("acid2", f, GbModel.Dmg, Path.Combine(acid, "dmg-acid2-reference-dmg.png")));
        Add("acid2", [Path.Combine(acid, "dmg-acid2.gb") + "|cgb"], f => Acid("acid2", f[..^4], GbModel.Cgb, Path.Combine(acid, "dmg-acid2-reference-cgb.png")));
        Add("acid2", [Path.Combine(acid, "cgb-acid2.gbc")], f => Acid("acid2", f, GbModel.Cgb, Path.Combine(acid, "cgb-acid2-reference.png")));
        string mb = Path.Combine(gb, "mealybug");
        if (Directory.Exists(mb))
        {
            Add("mealybug DMG", Directory.EnumerateFiles(Path.Combine(mb, "roms"), "*.gb"), f => Mealybug("mealybug DMG", f, GbModel.Dmg, Path.Combine(mb, "expected", "DMG-blob")));
            Add("mealybug CGB", Directory.EnumerateFiles(Path.Combine(mb, "roms"), "*.gb"), f => Mealybug("mealybug CGB", f, GbModel.Cgb, Path.Combine(mb, "expected", "CPU CGB C")));
        }

        var results = new Result[jobs.Count];
        var sw = Stopwatch.StartNew();
        Limits.ForEach(Enumerable.Range(0, jobs.Count), Limits.MaxThreads, i =>
        {
            Result r;
            try { r = jobs[i].Run(jobs[i].Path); }
            catch (Exception e) { r = new Result(jobs[i].Suite, Path.GetFileName(jobs[i].Path), false, "exception: " + e.GetType().Name + ": " + e.Message); }
            results[i] = r;
        });

        // save-state round trip and determinism on a few busy ROMs
        var extra = new List<Result>();
        foreach (var f in new[] { Path.Combine(acid, "cgb-acid2.gbc"), Path.Combine(B("cpu_instrs"), "cpu_instrs", "cpu_instrs.gb"), Path.Combine(B("dmg_sound"), "dmg_sound", "dmg_sound.gb") })
            if (File.Exists(f) && (only == null || "state".Contains(only, StringComparison.OrdinalIgnoreCase))) { extra.Add(StateRoundTrip(f)); extra.Add(Determinism(f)); }
        if (only == null || "mbc".Contains(only, StringComparison.OrdinalIgnoreCase)) extra.AddRange(MbcChecks());
        if (only == null || "boot vram".Contains(only, StringComparison.OrdinalIgnoreCase)) extra.AddRange(BootVramChecks());
        if (only == null || "camera tilt".Contains(only, StringComparison.OrdinalIgnoreCase))
            extra.AddRange(GbSensorTest.Checks().Select(c => new Result("camera and tilt", c.Name, c.Ok, c.Detail)));

        int failed = 0;
        foreach (var g in results.Concat(extra).GroupBy(r => r.Suite))
        {
            int pass = g.Count(r => r.Pass == true), skip = g.Count(r => r.Pass == null), total = g.Count() - skip;
            failed += total - pass;
            Console.WriteLine($"{g.Key}: {pass}/{total}" + (skip > 0 ? $" ({skip} skipped: model not emulated or no expected picture)" : ""));
            foreach (var r in g)
                if (r.Pass == false || verbose) Console.WriteLine($"   {(r.Pass == true ? "pass" : r.Pass == null ? "skip" : "FAIL")} {r.Name}  {r.Detail}");
        }
        Console.WriteLine($"gbtest: {results.Length + extra.Count} checks, {failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return failed == 0 ? 0 : 1;
    }

    static IEnumerable<string> Files(string dir, string? sub)
    {
        if (!Directory.Exists(dir)) return [];
        var all = Directory.EnumerateFiles(dir, "*.gb", SearchOption.AllDirectories).ToList();
        if (sub == null) return all;
        return all.Where(f => f.Replace('\\', '/').Contains("/" + sub + "/", StringComparison.Ordinal));
    }

    /// <summary>--boot builtin: start the test ROMs through the built-in boot programs.</summary>
    static bool _builtinBoot;

    static GameBoy Boot(string rom, GbModel model)
    {
        var gb = new GameBoy { RequestedModel = model };
        gb.Apu.DiscardOutput = true;
        byte[] image = File.ReadAllBytes(rom);
        gb.Load(image, _builtinBoot ? GbBootRoms.For(model, GbCartridgeHeader.Parse(image).SupportsCgb) : null);
        if (_builtinBoot && !GbBootTest.RunBootFrames(gb)) throw new InvalidOperationException("the built-in boot program did not hand over");
        return gb; // the boot program has finished, so the tests' frame budgets count from the game's start
    }

    // ---------------------------------------------------------------- blargg

    static Result Blargg(string suite, string rom, GbModel model, int maxFrames)
    {
        var gb = Boot(rom, model);
        var text = new StringBuilder();
        gb.Serial.ByteSent = b => text.Append((char)b);
        string name = Path.GetFileNameWithoutExtension(rom);
        for (int f = 0; f < maxFrames; f++)
        {
            gb.RunFrame();
            if ((f & 15) != 0) continue;
            string s = text.ToString();
            if (s.Contains("Passed", StringComparison.Ordinal)) return new(suite, name, true, "");
            if (s.Contains("Failed", StringComparison.Ordinal)) return new(suite, name, false, Squash(s));
            // the $A000 protocol: signature DE B0 61 at A001, status at A000 (0x80 while running)
            if (gb.RegionSize(GbMemoryRegion.CartRam) >= 0x100 && gb.Peek(GbMemoryRegion.CartRam, 1) == 0xDE && gb.Peek(GbMemoryRegion.CartRam, 2) == 0xB0
                && gb.Peek(GbMemoryRegion.CartRam, 3) == 0x61)
            {
                byte st = gb.Peek(GbMemoryRegion.CartRam, 0);
                if (st != 0x80)
                {
                    var t = new StringBuilder();
                    for (int i = 4; i < gb.RegionSize(GbMemoryRegion.CartRam) && gb.Peek(GbMemoryRegion.CartRam, i) != 0; i++) t.Append((char)gb.Peek(GbMemoryRegion.CartRam, i));
                    return new(suite, name, st == 0, Squash(t.ToString()));
                }
            }
        }
        // tests that only print on screen (halt_bug): blargg's font maps tiles to ASCII codes
        string screen = ScreenText(gb);
        if (screen.Contains("Passed", StringComparison.Ordinal)) return new(suite, name, true, "");
        return new(suite, name, false, "timeout: " + Squash(text.Length > 0 ? text.ToString() : screen));
    }

    /// <summary>The BG map at 0x9800 read as ASCII, rows separated by newlines.</summary>
    static string ScreenText(GameBoy gb)
    {
        var sb = new StringBuilder();
        for (int row = 0; row < 18; row++)
        {
            for (int col = 0; col < 20; col++)
            {
                byte t = gb.Peek(GbMemoryRegion.Vram, 0x1800 + row * 32 + col);
                sb.Append(t is >= 0x20 and < 0x7F ? (char)t : ' ');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    static string Squash(string s)
    {
        s = string.Join(' ', s.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries));
        return s.Length > 160 ? s[^160..] : s;
    }

    // ---------------------------------------------------------------- Mooneye

    /// <summary>The model a Mooneye test is for, from its file name suffix (dmgABC, GS, cgb, C, ...); null = not emulated here.</summary>
    static GbModel? MooneyeModel(string name)
    {
        int dash = name.LastIndexOf('-');
        if (dash < 0) return GbModel.Dmg;
        string s = name[(dash + 1)..];
        if (s.StartsWith("dmgABC", StringComparison.Ordinal)) return GbModel.Dmg;
        if (s.StartsWith("cgb", StringComparison.Ordinal) && s != "cgb0") return GbModel.Cgb;
        if (s is "dmg0" or "mgb" or "sgb" or "sgb2" or "cgb0") return null;
        if (s.All(char.IsUpper))
        {
            if (s.Contains('G', StringComparison.Ordinal)) return GbModel.Dmg;
            if (s.Contains('C', StringComparison.Ordinal)) return GbModel.Cgb;
            return null;
        }
        return GbModel.Dmg;
    }

    static Result Mooneye(string suite, string rom)
    {
        string name = Path.GetRelativePath(Path.GetDirectoryName(Path.GetDirectoryName(rom)!)!, rom).Replace('\\', '/');
        name = name[..^3];
        var model = MooneyeModel(Path.GetFileNameWithoutExtension(rom));
        if (model == null) return new(suite, name, null, "");
        var gb = Boot(rom, model.Value);
        var c = gb.Cpu;
        long limit = 4194304L / 4 * 20; // 20 s of M-cycles
        while (gb.CycleCount < limit)
        {
            if (!c.Halted && !c.Stopped && gb.PeekBus(c.PC) == 0x40)
            {
                bool pass = c.B == 3 && c.C == 5 && c.D == 8 && c.E == 13 && c.H == 21 && c.L == 34;
                return new(suite, name, pass, pass ? "" : $"B={c.B:X2} C={c.C:X2} D={c.D:X2} E={c.E:X2} H={c.H:X2} L={c.L:X2}");
            }
            if (c.Locked) return new(suite, name, false, $"CPU locked at {c.PC:X4}");
            c.Step();
        }
        return new(suite, name, false, "timeout");
    }

    // ---------------------------------------------------------------- pictures

    static Result Acid(string suite, string rom, GbModel model, string reference)
    {
        var gb = Boot(rom, model);
        for (int f = 0; f < 120; f++) gb.RunFrame();
        string name = Path.GetFileName(rom) + (model == GbModel.Cgb ? " (CGB)" : " (DMG)");
        return Compare(suite, name, gb, reference);
    }

    /// <summary>SHA-256 of Mealybug's placeholder picture (pinned commit 70e88fb).</summary>
    static readonly HashSet<string> MealybugPlaceholders = ["3F0D4C1721E8260B32DEAFC5EFAF28ED20617931971265F9742390526A334180"];

    static Result Mealybug(string suite, string rom, GbModel model, string expectedDir)
    {
        string name = Path.GetFileNameWithoutExtension(rom);
        string reference = Path.Combine(expectedDir, name + ".png");
        if (!File.Exists(reference)) return new(suite, name, null, "");
        // four "CPU CGB C" pictures are the same placeholder ("Expected result not currently available"): nothing to compare
        if (MealybugPlaceholders.Contains(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(reference)))))
            return new(suite, name, null, "no expected picture");
        var gb = Boot(rom, model);
        var c = gb.Cpu;
        long limit = 4194304L / 4 * 10;
        while (gb.CycleCount < limit)
        {
            if (!c.Halted && gb.PeekBus(c.PC) == 0x40)
            {
                // the test hit its breakpoint: the picture is the next complete frame
                gb.RunFrame();
                gb.RunFrame();
                return Compare(suite, name, gb, reference);
            }
            c.Step();
        }
        return new(suite, name, false, "timeout");
    }

    static Result Compare(string suite, string name, GameBoy gb, string reference)
    {
        var want = PngReader.Decode(File.ReadAllBytes(reference), out int w, out int h);
        if (w != GameBoy.ScreenWidth || h != GameBoy.ScreenHeight) return new(suite, name, false, $"reference is {w}x{h}");
        var got = gb.FrameBuffer;
        int diff = 0;
        for (int i = 0; i < want.Length; i++) if ((want[i] | 0xFF000000) != got[i]) diff++;
        if (diff != 0 && Environment.GetEnvironmentVariable("GB_SHOTS") is { } dir)
        {
            Directory.CreateDirectory(dir);
            PngWriter.Save(Path.Combine(dir, suite.Replace(' ', '_') + "_" + name.Replace(' ', '_') + ".png"), got, w, h);
        }
        return new(suite, name, diff == 0, diff == 0 ? "" : $"{diff} pixels differ");
    }

    // ---------------------------------------------------------------- cartridge hardware (synthetic ROMs, no test ROM needed)

    /// <summary>A ROM of <paramref name="banks"/> 16 KiB banks whose bytes at 0x0000 and 0x0001 of every bank are the bank number,
    /// with cartridge type <paramref name="type"/> and RAM size code <paramref name="ramCode"/>.</summary>
    static byte[] BankedRom(int banks, byte type, byte ramCode)
    {
        var rom = new byte[banks * 0x4000];
        for (int b = 0; b < banks; b++) { rom[b * 0x4000] = (byte)b; rom[b * 0x4000 + 1] = (byte)(b >> 8); }
        rom[0x147] = type; rom[0x149] = ramCode;
        return rom;
    }

    /// <summary>The direct start leaves VRAM as the boot ROMs do (Pan Docs "Power Up Sequence"): the header's logo unpacked into
    /// tiles 1-24 (each nibble 4 pixels, groups top to bottom then left to right, doubled both ways; bitplane 0) and the ® mark
    /// in tile 25, on DMG and Color hardware alike.</summary>
    static List<Result> BootVramChecks()
    {
        var res = new List<Result>();
        var rom = BankedRom(2, 0x00, 0x00);
        for (int i = 0; i < 0x30; i++) rom[0x104 + i] = (byte)(i * 37 + 11); // any logo: the unpacking does not check it
        foreach (var model in new[] { GbModel.Dmg, GbModel.Cgb })
        {
            var gb = new GameBoy { RequestedModel = model };
            gb.Load(rom, null);
            var v = gb.Ppu.Vram;
            string bad = "";
            for (int t = 0; t < 24 && bad.Length == 0; t++)
                for (int n = 0; n < 4; n++)
                {
                    int b = rom[0x104 + t * 2 + n / 2], nibble = n % 2 == 0 ? b >> 4 : b & 15;
                    int want = 0;
                    for (int px = 0; px < 4; px++) if ((nibble & 8 >> px) != 0) want |= 0xC0 >> (px * 2); // leftmost pixel first
                    int at = 0x10 + t * 16 + n * 4;
                    if (v[at] != want || v[at + 2] != want || v[at + 1] != 0 || v[at + 3] != 0) { bad = $"tile {t + 1} rows {n * 2}-{n * 2 + 1}"; break; }
                }
            res.Add(new("boot vram", $"logo tiles ({model})", bad.Length == 0, bad));
            byte[] mark = [0x3C, 0x42, 0xB9, 0xA5, 0xB9, 0xA5, 0x42, 0x3C];
            bool markOk = Enumerable.Range(0, 8).All(r => v[0x190 + r * 2] == mark[r] && v[0x191 + r * 2] == 0);
            res.Add(new("boot vram", $"registered mark tile 0x19 ({model})", markOk, markOk ? "" : "tile 0x19 differs"));
            res.Add(new("boot vram", $"tile 0 and the tile maps blank ({model})", v.AsSpan(0, 16).IndexOfAnyExcept((byte)0) < 0
                && v.AsSpan(0x1A0, 0x2000 - 0x1A0).IndexOfAnyExcept((byte)0) < 0, ""));
        }
        return res;
    }

    static List<Result> MbcChecks()
    {
        var res = new List<Result>();
        void Check(string name, bool ok, string detail = "") => res.Add(new("mbc", name, ok, ok ? "" : detail));
        void Eq(string name, int got, int exp) => Check(name, got == exp, $"expected {exp:X2}, got {got:X2}");

        // HuC1 (type 0xFF, Pan Docs "HuC1"): 6-bit ROM bank, 2-bit RAM bank, 0x0E at 0x0000 maps the IR port over the RAM
        var rom = BankedRom(64, 0xFF, 0x03);
        var h = GbCartridgeHeader.Parse(rom);
        Check("huc1 header", h.Mapper == GbMapperKind.HuC1 && h.HasBattery && h.RamSize == 32 << 10, $"{h.Mapper} battery {h.HasBattery} ram {h.RamSize}");
        var c = GbCore.Mbcs.Mbc.Create(rom, h);
        Eq("huc1 power-on bank", c.ReadRom(0x4000), 1);
        c.WriteRom(0x2000, 0x3F); Eq("huc1 bank 63", c.ReadRom(0x4000), 63);
        c.WriteRom(0x2000, 0x45); Eq("huc1 bank is 6 bits", c.ReadRom(0x4000), 5);
        c.WriteRom(0x2000, 0); Eq("huc1 bank 0 reads as 1", c.ReadRom(0x4000), 1);
        Eq("huc1 bank 0 fixed", c.ReadRom(0x0000), 0);
        c.WriteRam(0xA000, 0x5A); Eq("huc1 RAM needs no enable", c.ReadRam(0xA000), 0x5A);
        c.WriteRom(0x4000, 2); c.WriteRam(0xA000, 0x22); Eq("huc1 RAM bank 2", c.ReadRam(0xA000), 0x22);
        c.WriteRom(0x4000, 0); Eq("huc1 RAM bank 0 kept", c.ReadRam(0xA000), 0x5A);
        c.WriteRom(0x0000, 0x0E); Eq("huc1 IR mode reads no light", c.ReadRam(0xA000), 0xC0);
        c.WriteRam(0xA000, 0x01); // transmitter on: must not reach the RAM
        c.WriteRom(0x0000, 0x0A); Eq("huc1 RAM mode again", c.ReadRam(0xA000), 0x5A);
        c.WriteRom(0x6000, 1); c.WriteRom(0x2000, 7); Eq("huc1 0x6000 writes ignored", c.ReadRom(0x4000), 7);
        c.PowerOn(); Eq("huc1 power cycle bank", c.ReadRom(0x4000), 1); Eq("huc1 battery RAM kept", c.ReadRam(0xA000), 0x5A);
        var gb = new GameBoy();
        try { gb.Load(rom, null); Check("huc1 loads", gb.Cart is GbCore.Mbcs.HuC1); }
        catch (InvalidDataException e) { Check("huc1 loads", false, e.Message); }

        // a new cartridge's RAM is 0xFF (an all-zero RAM passes save checksums: Famista 3 crashed), and so is RAM without a
        // battery after a power cycle; battery RAM keeps what was written
        foreach (var (type, battery) in new[] { ((byte)0x03, true), ((byte)0x02, false), ((byte)0x1B, true), ((byte)0x13, true), ((byte)0x06, true) })
        {
            var r = BankedRom(8, type, 0x02);
            var m = GbCore.Mbcs.Mbc.Create(r, GbCartridgeHeader.Parse(r));
            Check($"type {type:X2}: new RAM is 0xFF", m.Ram.All(b => b == 0xFF), $"first byte {m.Ram[0]:X2}");
            m.WriteRom(0x0000, 0x0A); m.WriteRam(0xA000, 0x12); m.PowerOn();
            Eq($"type {type:X2}: RAM after a power cycle", m.PeekRam(0xA000), battery ? (type == 0x06 ? 0x02 : 0x12) : 0xFF);
        }
        return res;
    }

    // ---------------------------------------------------------------- state

    static string Hash(GameBoy gb, byte[] audio) =>
        Convert.ToHexString(SHA256.HashData(MemoryMarshalBytes(gb.FrameBuffer).Concat(gb.SaveStateRaw()).Concat(audio).ToArray()))[..16];

    static byte[] MemoryMarshalBytes(uint[] a)
    {
        var b = new byte[a.Length * 4];
        Buffer.BlockCopy(a, 0, b, 0, b.Length);
        return b;
    }

    static (string hash, byte[] audio) RunHash(GameBoy gb, int frames)
    {
        var buf = new float[8192];
        using var ms = new MemoryStream();
        for (int f = 0; f < frames; f++)
        {
            gb.RunFrame();
            int n = gb.ReadSamples(buf);
            for (int i = 0; i < n; i++) ms.Write(BitConverter.GetBytes(buf[i]));
        }
        var audio = ms.ToArray();
        return (Hash(gb, audio), audio);
    }

    static Result StateRoundTrip(string rom)
    {
        var gb = new GameBoy();
        gb.Load(File.ReadAllBytes(rom), null);
        RunHash(gb, 300);
        byte[] file = gb.SaveState();
        gb.ClearAudioBuffer();
        var a = RunHash(gb, 300).hash;
        gb.LoadState(file);
        gb.ClearAudioBuffer();
        var b = RunHash(gb, 300).hash;
        // a fresh console loading the file must continue identically too
        var gb2 = new GameBoy();
        gb2.Load(File.ReadAllBytes(rom), null);
        gb2.LoadState(file);
        var c = RunHash(gb2, 300).hash;
        bool ok = a == b && b == c;
        bool rejects;
        try { gb.LoadState(file[..^5]); rejects = false; } catch (InvalidDataException) { rejects = true; }
        // damaged compressed data (not just a cut-off file) must be refused the same way, not throw from the decompressor
        var bad = (byte[])file.Clone();
        for (int i = 24; i < bad.Length; i += 7) bad[i] ^= 0x5A;
        bool rejectsBad;
        try { gb.LoadState(bad); rejectsBad = false; } catch (InvalidDataException) { rejectsBad = true; }
        rejects &= rejectsBad;
        return new("state round trip", Path.GetFileName(rom), ok && rejects, ok ? (rejects ? "" : rejectsBad ? "truncated file accepted" : "damaged file not refused") : $"{a} {b} {c}");
    }

    static Result Determinism(string rom)
    {
        string Once()
        {
            var gb = new GameBoy();
            gb.Load(File.ReadAllBytes(rom), null);
            return RunHash(gb, 600).hash;
        }
        string x = Once(), y = Once();
        return new("determinism", Path.GetFileName(rom), x == y, x == y ? x : $"{x} vs {y}");
    }

    // ---------------------------------------------------------------- tools

    static GbModel ParseModel(string[] a)
    {
        int i = Array.IndexOf(a, "--model");
        return i < 0 || i + 1 >= a.Length ? GbModel.Auto : a[i + 1].ToLowerInvariant() switch { "dmg" => GbModel.Dmg, "cgb" => GbModel.Cgb, _ => GbModel.Auto };
    }

    public static int Frames(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("gbframes <rom> [frames] [--model dmg|cgb]"); return 1; }
        int frames = a.Length > 2 && int.TryParse(a[2], out int n) ? n : 3600;
        var gb = new GameBoy { RequestedModel = ParseModel(a) };
        gb.Load(File.ReadAllBytes(a[1]), null);
        var buf = new float[8192];
        var sw = Stopwatch.StartNew();
        for (int f = 0; f < frames; f++)
        {
            gb.SetButtons((byte)((f / 30 % 4) == 0 ? 0x08 : (f / 30 % 4) == 2 ? 0x01 : 0)); // tap Start and A to get past title screens
            gb.RunFrame();
            gb.ReadSamples(buf);
        }
        double s = sw.Elapsed.TotalSeconds;
        Console.WriteLine($"{Path.GetFileName(a[1])}: {(gb.IsCgbHardware ? "CGB" : "DMG")} {frames} frames in {s:F2} s = {frames / s:F0} fps ({frames / s / GameBoy.FrameRate:F1}x)");
        return 0;
    }

    public static int Shot(string[] a)
    {
        if (a.Length < 4) { Console.WriteLine("gbshot <rom> <frames> <out.png> [--model dmg|cgb]"); return 1; }
        _builtinBoot = a.Contains("builtin");
        var gb = Boot(a[1], ParseModel(a));
        int frames = int.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
        bool idle = a.Contains("--idle");
        for (int f = 0; f < frames; f++)
        {
            if (!idle) gb.SetButtons((byte)((f / 30 % 4) == 0 ? 0x08 : (f / 30 % 4) == 2 ? 0x01 : 0));
            gb.RunFrame();
        }
        PngWriter.Save(a[3], gb.FrameBuffer, GameBoy.ScreenWidth, GameBoy.ScreenHeight);
        return 0;
    }
}
