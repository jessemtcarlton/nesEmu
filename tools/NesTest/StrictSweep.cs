using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using GbaCore;
using GbCore;
using NesCore;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Strict;
using NesCore.Systems;
using SmsCore;
using SnesCore;

/// <summary>
/// strictsweep: strict-hardware mode (NesCore.Inspect.Strict) on real games, headless, to find rules that fire on games that run on
/// the console (false positives).
///   NesTest strictsweep &lt;dir&gt;... [--sample N] [--seconds S] [--jobs N] [--examples K] [--tsv out.tsv]
/// Each folder is a set of zips of one system (NES, Game Boy / Color, Super NES, Game Boy Advance, Mega Drive, Master System or Game
/// Gear; the system comes from each file). Licensed releases only: names tagged Unl, Pirate, Proto, Beta, Demo, Sample, Hack,
/// Homebrew, Aftermarket, Program or BIOS are left out. N games are picked evenly over the sorted list (default 100) and each runs S
/// emulated seconds (default 20) with the compat sweep's scripted input and strict mode on. Prints, per system, every rule (the
/// warning kind and its text with the numbers taken out) with the games it fired on, its different warnings, and K example games
/// (default 2). --tsv writes one row per game and rule. Always exits 0: it is a survey, not a test.
/// </summary>
static partial class StrictSweep
{
    static readonly Regex Hex = new(@"\$[0-9A-F]+", RegexOptions.CultureInvariant);
    static readonly Regex Num = new(@"\b\d+\b", RegexOptions.CultureInvariant);
    static readonly string[] NotLicensed = ["(Unl", "(Pirate", "(Proto", "(Beta", "(Demo", "(Sample", "(Hack", "(Homebrew", "(Aftermarket", "(Program", "[BIOS]", "(Kiosk", "(Test"];

    /// <summary>A warning's rule: its kind and text with the addresses and numbers taken out.</summary>
    internal static string RuleOf(StrictWarning w) => w.Kind + ": " + Num.Replace(Hex.Replace(w.Text, "$#"), "#");

    /// <summary>Licensed releases: no tag of an unlicensed, pirate, prototype, demo or homebrew file.</summary>
    internal static bool Licensed(string path)
    {
        string n = Path.GetFileName(path);
        foreach (var t in NotLicensed) if (n.Contains(t, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary><paramref name="n"/> items spread evenly over <paramref name="all"/> (all of them when there are fewer).</summary>
    internal static List<string> Sample(IReadOnlyList<string> all, int n)
    {
        if (all.Count <= n) return [.. all];
        var pick = new List<string>(n);
        for (int i = 0; i < n; i++) pick.Add(all[(int)((long)i * all.Count / n)]);
        return pick;
    }

    public static int Run(string[] a)
    {
        int sample = 100, jobs = 2, examples = 2; double seconds = 20; string? tsv = null, match = null;
        var dirs = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--sample": sample = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--seconds": seconds = double.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--jobs": jobs = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--examples": examples = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--tsv": tsv = a[++i]; break;
                case "--match": match = a[++i]; break;
                case "--context": _withContext = true; break;
                default: dirs.Add(a[i]); break;
            }
        }
        if (dirs.Count == 0)
        {
            Console.WriteLine("strictsweep <dir>... [--sample N] [--seconds S] [--jobs N] [--examples K] [--tsv out.tsv] [--match text] [--context]");
            return 1;
        }
        var rows = new StringBuilder("system\tgame\trule\twarnings\tmet\n");
        foreach (var dir in dirs)
        {
            var all = Directory.GetFiles(dir, "*.zip").Where(Licensed)
                .Where(f => match == null || Path.GetFileName(f).Contains(match, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToList();
            var pick = Sample(all, sample);
            var results = new (string System, string Status, List<StrictWarning> Warnings)[pick.Count];
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Limits.ForEach(Enumerable.Range(0, pick.Count), Limits.Jobs(jobs), i =>
            {
                try { results[i] = RunOne(pick[i], seconds); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or InvalidOperationException
                    or ArgumentException or IndexOutOfRangeException or GbaUnsupportedCartException or SnesUnsupportedChipException)
                {
                    results[i] = ("?", "failed: " + ex.GetType().Name + ": " + ex.Message, []);
                }
            });
            string sys = results.Select(r => r.System).Where(s => s != "?").GroupBy(s => s).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "?";
            int ran = results.Count(r => r.Status == "ok");
            Console.WriteLine($"\n== {Path.GetFileName(dir.TrimEnd('/', '\\'))} ({sys}): {ran} of {pick.Count} games ran {seconds} s each, {results.Count(r => r.Warnings.Count > 0)} with warnings ({sw.Elapsed.TotalSeconds:F0} s)");
            foreach (var f in results.Select((r, k) => (r, k)).Where(x => x.r.Status != "ok"))
                Console.WriteLine($"   not run: {Path.GetFileNameWithoutExtension(pick[f.k])}: {f.r.Status}");
            var byRule = new Dictionary<string, List<(string Game, int Warnings, long Met, StrictWarning First)>>();
            for (int i = 0; i < results.Length; i++)
            {
                string game = Path.GetFileNameWithoutExtension(pick[i]);
                foreach (var g in results[i].Warnings.GroupBy(RuleOf))
                {
                    if (!byRule.TryGetValue(g.Key, out var list)) byRule[g.Key] = list = [];
                    list.Add((game, g.Count(), g.Sum(w => (long)w.Count), g.First()));
                    rows.Append(CultureInfo.InvariantCulture, $"{results[i].System}\t{game}\t{g.Key}\t{g.Count()}\t{g.Sum(w => (long)w.Count)}\n");
                }
            }
            foreach (var (rule, list) in byRule.OrderByDescending(kv => kv.Value.Count).ThenBy(kv => kv.Key, StringComparer.Ordinal))
            {
                Console.WriteLine($"  {list.Count,4} games {list.Sum(x => x.Warnings),6} warnings  {rule}");
                foreach (var e in list.OrderByDescending(x => x.Warnings).Take(examples))
                {
                    Console.WriteLine($"         e.g. {e.Game}: {e.First}");
                    if (_context.TryGetValue(e.First, out var lines)) foreach (var l in lines) Console.WriteLine("              " + l);
                }
            }
        }
        if (tsv != null) File.WriteAllText(tsv, rows.ToString());
        return 0;
    }

    /// <summary>One game with strict mode on: its system, "ok" or why it did not run, and the warnings.</summary>
    static (string System, string Status, List<StrictWarning> Warnings) RunOne(string path, double seconds)
    {
        var sys = RomFiles.Detect(path);
        var log = new StrictLog();
        if (RomFiles.IsGameBoy(sys))
        {
            var gb = new GameBoy { RequestedModel = GbModel.Auto };
            gb.Load(GbRomFile.Read(File.ReadAllBytes(path), path).Image, null);
            Watch(gb, gb, log, (int)(seconds * GameBoy.FrameRate), f => { gb.SetButtons(CompatTest.ScriptedInput(f)); gb.RunFrame(); });
            return (gb.CgbMode ? "GBC" : "GB", "ok", log.Since(0));
        }
        if (RomFiles.IsSega8(sys))
        {
            var sms = new Sms();
            var (data, name) = SmsTest.ReadRom(path, sys);
            sms.Load(data, SmsTest.ModelOf(sys), name);
            Watch(sms, sms, log, (int)(seconds * sms.FrameRate), f => { sms.SetButtons(0, CompatTest.SmsScriptedInput(f, sms.Model)); sms.RunFrame(); });
            return (sys == ConsoleSystem.GameGear ? "GG" : sys == ConsoleSystem.Sg1000 ? "SG" : "SMS", "ok", log.Since(0));
        }
        if (RomFiles.IsMegaDriveFamily(sys))
        {
            var md = MdTest.Boot(path);
            Watch(md, md, log, (int)(seconds * md.FrameRate), f => { md.SetButtons(0, MdTest.ScriptedInput(f)); md.RunFrame(); });
            return ("MD", "ok", log.Since(0));
        }
        if (sys == ConsoleSystem.SuperNes)
        {
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(SnesTest.LoadRomFile(path));
            Watch(s, s, log, (int)(seconds * 60), f => { s.SetButtons(0, SnesTest.SweepButtons(f)); s.RunFrame(); });
            return ("SNES", "ok", log.Since(0));
        }
        if (sys == ConsoleSystem.GameBoyAdvance)
        {
            byte[]? rom = null;
            using (var za = ZipFile.OpenRead(path))
                foreach (var e in za.Entries)
                    if (e.FullName.EndsWith(".gba", StringComparison.OrdinalIgnoreCase) && e.Length <= GbaCartridge.MaxRomSize)
                    {
                        using var st = e.Open(); using var ms = new MemoryStream(); st.CopyTo(ms); rom = ms.ToArray(); break;
                    }
            if (rom == null) return ("GBA", "no .gba in the zip", []);
            var g = new Gba { RtcStartTime = 1700000000 };
            g.Apu.DiscardOutput = true;
            g.Load(rom);
            Watch(g, g, log, (int)(seconds * Gba.FrameRateHz), f => { int t = f % 120; g.Buttons = (ushort)(t < 6 && f > 90 ? ((f / 120) % 2 == 0 ? 8 : 1) : 0); g.RunFrame(); });
            return ("GBA", "ok", log.Since(0));
        }
        if (sys == ConsoleSystem.Nes)
        {
            var nes = new Nes();
            nes.LoadCartridge(Cartridge.Load(nes, path));
            var d = new Debugger(nes);
            nes.AttachDebugger(d);
            var m = new StrictMonitor(((IStrictHardware)nes).CreateStrictRules(), [d.DebugCpu], log);
            d.Observer = _withContext ? new Context(m, log) : m;
            int frames = (int)(seconds * nes.FrameRate);
            for (int f = 0; f < frames; f++) { nes.Pads[0].Buttons = CompatTest.ScriptedInput(f); nes.RunFrame(); m.EndFrame(); }
            d.Observer = null;
            return ("NES", "ok", log.Since(0));
        }
        return (sys.ToString(), "no strict rules for this system in the sweep", []);
    }

    /// <summary>Runs <paramref name="frames"/> frames of a core with every processor watched by a strict monitor.</summary>
    static void Watch(ICpuDebugger core, IStrictHardware hw, StrictLog log, int frames, Action<int> frame)
    {
        var session = new CpuDebugSession(core, null);
        try
        {
            var m = new StrictMonitor(hw.CreateStrictRules(), [.. session.Hooks.Select(h => h.Cpu)], log);
            session.Observer = _withContext ? new Context(m, log) : m;
            for (int f = 0; f < frames; f++) { frame(f); m.EndFrame(); }
            m.Detach();
        }
        finally { session.Release(); }
    }

    static bool _withContext;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<StrictWarning, string[]> _context = new(ReferenceEqualityComparer.Instance);

    /// <summary>--context: the strict monitor with the last instructions before the first warning of each rule in a game.</summary>
    sealed class Context(StrictMonitor inner, StrictLog log) : ICpuObserver
    {
        readonly (int Cpu, DebugCpu? Debug, long Pc)[] _ring = new (int, DebugCpu?, long)[12];
        readonly HashSet<string> _rules = [];
        int _next, _count;
        long _seen;

        public bool WantsAccess => true;

        public void Exec(int index, DebugCpu cpu, long pc)
        {
            _ring[_next] = (index, cpu, pc);
            _next = (_next + 1) % _ring.Length;
            inner.Exec(index, cpu, pc);
            After();
        }

        public void Access(int index, DebugCpu cpu, long address, int value, bool write, int size)
        {
            inner.Access(index, cpu, address, value, write, size);
            After();
        }

        void After()
        {
            int n = log.Count;
            if (n == _count) return;
            _count = n;
            foreach (var w in log.Since(_seen))
            {
                _seen = w.Sequence;
                if (w.Pc < 0 || !_rules.Add(RuleOf(w))) continue; // a per-frame check has no instructions before it
                var lines = new List<string>();
                for (int k = 0; k < _ring.Length; k++)
                {
                    var (_, d, pc) = _ring[(_next + k) % _ring.Length];
                    if (d != null) lines.Add($"{d.Name} {pc:X6}  {d.Disassemble(pc).Text}");
                }
                _context[w] = [.. lines];
            }
        }
    }
}
