using System.Collections.Concurrent;
using NesCore;
using NesCore.Mappers;

/// <summary>
/// The built-in FDS BIOS against the original one (black-box: only what games and the console see, never the original's code).
///   fdsbiostest                         unit checks of the BIOS calls against the documented behaviour, plus the build check
///   fdsbiostest survey &lt;dir&gt;... [--frames N]   which BIOS addresses game code calls or reads (original BIOS)
///   fdsbiostest compat &lt;dir&gt;... [--frames N] [--only text] [--out file]   every disk with both BIOSes, compared
/// The original BIOS comes from NES_FDS_BIOS or --bios.
/// </summary>
static partial class FdsBiosTest
{
    // ---------------------------------------------------------------- shared harness

    /// <summary>Watches the game for the harness: BIOS calls (auto side change), entry into the game, BIOS entry points used.</summary>
    sealed class Watcher : IBusHooks
    {
        readonly Nes _nes;
        readonly bool[] _mask = new bool[0x10000];
        public bool WantsAccess => TrackReads;
        public bool[]? ExecMask => _mask;
        public bool TrackReads;
        public bool TrackEntries;
        ushort _lastPc, _curPc;
        /// <summary>BIOS addresses entered from game code ("J" jsr, "j" jmp, "i" indirect jmp, "r" rts/rti, "?" other).</summary>
        public readonly Dictionary<(int addr, char how), int> Entries = new();
        /// <summary>BIOS addresses read as data by game code (vectors excluded).</summary>
        public readonly Dictionary<int, int> DataReads = new();
        /// <summary>Error codes returned by the disk calls (call address, code).</summary>
        public readonly List<(int call, int code, long frame)> DiskErrors = new();
        public long GameEntryFrame = -1;
        public int SideSwaps;
        readonly List<(int ret, int sp, int call)> _pendingReturns = new();

        public Watcher(Nes nes, bool allPcs)
        {
            _nes = nes;
            if (allPcs) Array.Fill(_mask, true);
            else foreach (int a in DiskCalls) _mask[a] = true;
        }

        /// <summary>From now on only the disk calls are watched (much faster than every instruction).</summary>
        public void NarrowToDiskCalls()
        {
            Array.Clear(_mask);
            foreach (int a in DiskCalls) _mask[a] = true;
            foreach (var p in _pendingReturns) _mask[p.ret & 0xFFFF] = true;
        }

        static readonly int[] DiskCalls = { 0xE1F8, 0xE237, 0xE239, 0xE2B7, 0xE2BB, 0xE301, 0xE305, 0xE32A };

        public byte OnAccess(ushort addr, byte value, bool write)
        {
            if (!write && addr >= 0xE000 && addr < 0xFFFA && _curPc < 0xE000) DataReads[addr] = DataReads.GetValueOrDefault(addr) + 1;
            return value;
        }

        public void OnExec(ushort pc)
        {
            var cpu = _nes.Cpu;
            if (TrackEntries && pc >= 0xE000 && _lastPc < 0xE000 && _lastPc != 0)
            {
                byte op = _nes.Peek(_lastPc);
                char how = op switch { 0x20 => 'J', 0x4C => 'j', 0x6C => 'i', 0x60 or 0x40 => 'r', _ => '?' };
                Entries[(pc, how)] = Entries.GetValueOrDefault((pc, how)) + 1;
            }
            if (GameEntryFrame < 0 && pc < 0xE000 && _lastPc >= 0xE000 && pc == (_nes.Peek(0xDFFC) | _nes.Peek(0xDFFD) << 8))
                GameEntryFrame = _nes.Ppu.FrameCount;
            if (Array.IndexOf(DiskCalls, (int)pc) >= 0 && _lastPc < 0xE000)
            {
                int ret = (_nes.Peek((ushort)(0x101 + cpu.SP)) | _nes.Peek((ushort)(0x102 + cpu.SP)) << 8) + 1;
                int id = _nes.Peek((ushort)ret) | _nes.Peek((ushort)(ret + 1)) << 8;
                AutoSide(id);
                int args = pc is 0xE1F8 or 0xE237 or 0xE239 ? 4 : 2;
                _pendingReturns.Add((ret + args, (cpu.SP + 2) & 0xFF, pc));
                if (_pendingReturns.Count > 8) _pendingReturns.RemoveAt(0);
                for (int i = 0; i < _pendingReturns.Count; i++) _mask[_pendingReturns[i].ret & 0xFFFF] = true;
            }
            for (int i = _pendingReturns.Count - 1; i >= 0; i--)
            {
                var p = _pendingReturns[i];
                if (pc == p.ret && cpu.SP == p.sp)
                {
                    if (cpu.A != 0) DiskErrors.Add((p.call, cpu.A, _nes.Ppu.FrameCount));
                    _pendingReturns.RemoveAt(i);
                }
            }
            _lastPc = pc; _curPc = pc;
        }

        /// <summary>The game asks for a disk ID: insert the side whose side/disk numbers match, as a player would.</summary>
        void AutoSide(int idAddr)
        {
            if (_nes.Mapper is not FdsMapper fm || _nes.Cart?.FdsSides is not { } sides) return;
            int side = _nes.Peek((ushort)(idAddr + 6)), disk = _nes.Peek((ushort)(idAddr + 7));
            if (side == 0xFF && disk == 0xFF) return;
            int want = -1;
            for (int s = 0; s < sides.Length; s++)
                if ((side == 0xFF || sides[s][0x15] == side) && (disk == 0xFF || sides[s][0x16] == disk)) { want = s; break; }
            int cur = fm.PendingSide >= 0 ? fm.PendingSide : fm.CurrentSide;
            if (want >= 0 && want != cur) { fm.SwitchSide(want); SideSwaps++; }
        }
    }

    /// <summary>The scripted player: Start for 6 frames every 150 frames from frame 300, A for 4 frames half-way between.</summary>
    static byte Script(long frame)
    {
        if (frame < 300) return 0;
        long k = (frame - 300) % 150;
        return k < 6 ? (byte)0x08 : k is >= 75 and < 79 ? (byte)0x01 : (byte)0;
    }

    static (byte[] data, string name) ReadDisk(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var za = new System.IO.Compression.ZipArchive(new MemoryStream(bytes));
            var e = za.Entries.First(x => x.Name.EndsWith(".fds", StringComparison.OrdinalIgnoreCase) || x.Name.EndsWith(".qd", StringComparison.OrdinalIgnoreCase));
            using var s = e.Open(); var ms = new MemoryStream(); s.CopyTo(ms);
            return (ms.ToArray(), e.Name);
        }
        return (bytes, Path.GetFileName(path));
    }

    static Nes Boot(byte[] disk, byte[] bios)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromFds(nes, disk, bios));
        return nes;
    }

    /// <summary>Our BIOS: the embedded one, or the file NES_FDS_BIOS_OURS names (to try .s changes without a rebuild).</summary>
    static byte[] Ours() => Environment.GetEnvironmentVariable("NES_FDS_BIOS_OURS") is { Length: > 0 } p ? File.ReadAllBytes(p) : FdsBios.BuiltIn;

    static byte[] OriginalBios(string[] a)
    {
        int i = Array.IndexOf(a, "--bios");
        string? p = i >= 0 && i + 1 < a.Length ? a[i + 1] : Environment.GetEnvironmentVariable("NES_FDS_BIOS");
        if (string.IsNullOrEmpty(p) || !File.Exists(p)) throw new FileNotFoundException("set NES_FDS_BIOS or --bios to the original disksys.rom");
        return FdsBios.Extract(File.ReadAllBytes(p)) ?? throw new InvalidDataException("not a BIOS: " + p);
    }

    static List<string> DiskFiles(string[] a)
    {
        var files = new List<string>();
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i].StartsWith("--", StringComparison.Ordinal)) { i++; continue; }
            if (Directory.Exists(a[i]))
                files.AddRange(Directory.GetFiles(a[i]).Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".fds", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".qd", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f));
            else files.Add(a[i]);
        }
        return files;
    }

    static string? Opt(string[] a, string name) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    // ---------------------------------------------------------------- survey

    static int Survey(string[] a)
    {
        var bios = OriginalBios(a);
        int frames = int.Parse(Opt(a, "--frames") ?? "3600");
        var files = DiskFiles(a);
        var entries = new ConcurrentDictionary<(int, char), ConcurrentBag<string>>();
        var reads = new ConcurrentDictionary<int, ConcurrentBag<string>>();
        Limits.ForEach(files, Limits.Jobs(2), f =>
        {
            var (disk, name) = ReadDisk(f);
            try
            {
                var nes = Boot(disk, bios);
                var w = new Watcher(nes, true) { TrackEntries = true, TrackReads = true };
                nes.Hooks = w;
                for (int fr = 0; fr < frames; fr++) { nes.Pads[0].Buttons = Script(fr); nes.RunFrame(); }
                foreach (var e in w.Entries.Keys) entries.GetOrAdd(e, _ => new()).Add(name);
                foreach (var r in w.DataReads.Keys) reads.GetOrAdd(r, _ => new()).Add(name);
                Console.WriteLine($"{name,-70} entry@{w.GameEntryFrame} swaps={w.SideSwaps} errors={string.Join(",", w.DiskErrors.Select(e => $"{e.call:X4}:{e.code:X2}@{e.frame}"))}");
            }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException) { Console.WriteLine($"{name}: {e.Message}"); }
        });
        Console.WriteLine("\n== BIOS addresses entered from game code (address, how, games)");
        foreach (var kv in entries.OrderBy(k => k.Key.Item1))
            Console.WriteLine($"  {kv.Key.Item1:X4} {kv.Key.Item2} {kv.Value.Count,4}  {string.Join("; ", kv.Value.Take(3))}");
        Console.WriteLine("\n== BIOS addresses read as data by game code (address, games)");
        foreach (var kv in reads.OrderBy(k => k.Key))
            Console.WriteLine($"  {kv.Key:X4} {kv.Value.Count,4}  {string.Join("; ", kv.Value.Take(3))}");
        return 0;
    }

    public static int Run(string[] a)
    {
        if (a.Length > 1) switch (a[1])
            {
                case "survey": return Survey(a);
                case "build": return Build();
                case "probe": return Probe(a);
                case "call": return Explore(a);
                case "compat": return Compat(a);
            }
        return Unit(a);
    }

    /// <summary>The repository root (the folder with NesEmu.slnx), searched upwards from the working directory.</summary>
    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(Environment.CurrentDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "NesEmu.slnx"))) return d.FullName;
        throw new DirectoryNotFoundException("run from inside the repository");
    }

    static string BiosSource => Path.Combine(RepoRoot(), "src", "NesCore", "Fds", "Bios", "bios.s");
    static string BiosBinary => Path.Combine(RepoRoot(), "src", "NesCore", "Resources", "fdsbios.bin");

    static byte[] AssembleBios(out Asm6502 asm)
    {
        asm = new Asm6502();
        return asm.Assemble(BiosSource, 0xE000, 0x2000);
    }

    /// <summary>fdsbiostest build: assembles the BIOS into src/NesCore/Resources/fdsbios.bin.</summary>
    static int Build()
    {
        var image = AssembleBios(out var asm);
        File.WriteAllBytes(BiosBinary, image);
        Console.WriteLine($"wrote {BiosBinary}: code and data up to ${asm.HighWater:X4}, {0xFFFA - asm.HighWater} bytes free");
        return 0;
    }
}
