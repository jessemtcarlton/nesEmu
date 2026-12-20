using System.Text;
using NesCore;
using NesCore.Mappers;

// Black-box probe of a BIOS: the register writes it makes and the console state it leaves, never its code.
static partial class FdsBiosTest
{
    /// <summary>Logs register writes ($2000-$2007, $4000-$4026) and $4030-$4033 reads made while the CPU runs in the BIOS.</summary>
    sealed class RegLog(Nes nes) : IBusHooks
    {
        readonly bool[] _mask = Enumerable.Repeat(true, 0x10000).ToArray();
        public bool WantsAccess => true;
        public bool[]? ExecMask => _mask;
        public ushort Pc;
        public bool Enabled = true;
        public bool GameToo;                // --gameio: the game's own register traffic too
        public List<(int addr, byte[] bytes)> EntryPokes = [];
        public readonly StringBuilder Log = new();
        string _last = "";
        int _repeat;
        long _lastCycle;
        public long GameEntryCycle = -1;
        ushort _prev;

        public HashSet<int> Calls = new();
        int _callSp = -1, _callCount;
        public int MaxCalls = 40;
        public (int pc, int start, int end)? SumAt;   // --sumat pc,start,end: the byte sum of start..end (inclusive) the first time pc runs
        bool _interrupt;                    // the call being watched is an NMI or IRQ entry: RTI returns 3 bytes up, a
                                            // return to the waiting caller 5
        long _callCycle;

        string Zp() => string.Join(" ", Enumerable.Range(0, 16).Select(i => nes.Peek((ushort)i).ToString("X2")));

        public void OnExec(ushort pc)
        {
            var cpu = nes.Cpu;
            if (_callSp >= 0 && pc < 0xE000 && (_interrupt ? cpu.SP == ((_callSp + 3) & 0xFF) || cpu.SP == ((_callSp + 5) & 0xFF) : cpu.SP == ((_callSp + 2) & 0xFF)))
            {
                Flush();
                Log.AppendLine($"   <- back at {pc:X4} after {nes.CycleCount - _callCycle} cycles: A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} P={cpu.P:X2} zp={Zp()}");
                _callSp = -1;
            }
            if (Calls.Contains(pc) && _prev < 0xE000 && _callSp < 0 && _callCount++ < MaxCalls)
            {
                int ret = (nes.Peek((ushort)(0x101 + cpu.SP)) | nes.Peek((ushort)(0x102 + cpu.SP)) << 8) + 1;
                Flush();
                Log.AppendLine($"-> call {pc:X4} from {ret - 3:X4}: A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} P={cpu.P:X2} inline={string.Join(" ", Enumerable.Range(0, 4).Select(i => nes.Peek((ushort)(ret + i)).ToString("X2")))} zp={Zp()} $FF={nes.Peek(0xFF):X2}");
                _callSp = cpu.SP; _callCycle = nes.CycleCount;
                _interrupt = pc is 0xE18B or 0xE1C7;
            }
            if (GameEntryCycle < 0 && pc < 0xE000 && _prev >= 0xE000 && pc == (nes.Peek(0xDFFC) | nes.Peek(0xDFFD) << 8))
            {
                GameEntryCycle = nes.CycleCount;
                foreach (var (addr, bytes) in EntryPokes) for (int k = 0; k < bytes.Length; k++) nes.CpuWrite((ushort)(addr + k), bytes[k]);
                Flush();
                Log.AppendLine($"-- game reset vector entered at cycle {nes.CycleCount} frame {nes.Ppu.FrameCount} sl {nes.Ppu.Scanline} dot {nes.Ppu.Dot}");
            }
            if (SumAt is { } sa && pc == sa.pc)
            {
                int sum = 0;
                for (int k = sa.start; k <= sa.end; k++) sum += nes.Peek((ushort)k);
                Flush();
                Log.AppendLine($"-- at {pc:X4}: sum of {sa.start:X4}-{sa.end:X4} = {sum & 0xFF:X2}");
                SumAt = null;
            }
            _prev = Pc = pc;
        }

        public byte OnAccess(ushort addr, byte value, bool write)
        {
            if (!Enabled || (Pc < 0xE000 && !GameToo)) return value;
            if (GameToo && !write && Pc < 0xE000 && addr >= 0xE000)
            {
                // the game reading the BIOS as data: only the address is logged, never the byte (the original's code is not read)
                Flush();
                Log.AppendLine($"{nes.Ppu.FrameCount,5} pc={Pc:X4} reads BIOS address {addr:X4}");
                return value;
            }
            bool reg = write ? addr is >= 0x2000 and <= 0x2007 or >= 0x4000 and <= 0x4026 : addr is >= 0x4030 and <= 0x4033;
            if (!reg) return value;
            // the bytes a BIOS writes to VRAM are its picture data: only their count is logged
            string s = write && addr == 0x2007 ? "W 2007" : $"{(write ? "W" : "R")} {addr:X4}={value:X2}";
            if (s == _last) { _repeat++; return value; }
            Flush();
            long dc = nes.CycleCount - _lastCycle; _lastCycle = nes.CycleCount;
            Log.AppendLine($"{nes.Ppu.FrameCount,5} +{dc,-8} pc={Pc:X4} {s}  side={(nes.Mapper as FdsMapper)?.CurrentSide}");
            _last = s;
            return value;
        }

        public void Flush() { if (_repeat > 0) Log.AppendLine($"      (x{_repeat} more)"); _repeat = 0; _last = ""; }
    }

    /// <summary>fdsbiostest probe &lt;disk&gt; [frames] [--ours] [--gameio] [--calls addr,..] [--maxcalls n] [--sumat pc,start,end] [--entrypoke addr=hex,..]...: BIOS (and with --gameio the game's) register traffic and the state at
    /// the game's entry (the pokes go into memory the moment the game starts, to find what a game depends on).</summary>
    static int Probe(string[] a)
    {
        var bios = a.Contains("--ours") ? Ours() : OriginalBios(a);
        var (disk, _) = ReadDisk(a[2]);
        int frames = a.Length > 3 && int.TryParse(a[3], out int f) ? f : 600;
        var nes = Boot(disk, bios);
        var log = new RegLog(nes);
        string? calls = Opt(a, "--calls");
        if (calls != null) foreach (var c in calls.Split(',')) log.Calls.Add(Convert.ToInt32(c, 16));
        log.Enabled = !a.Contains("--noregs");
        log.GameToo = a.Contains("--gameio");
        if (Opt(a, "--maxcalls") is { } mc) log.MaxCalls = int.Parse(mc);
        if (Opt(a, "--sumat") is { } su) { var v = su.Split(',').Select(x => Convert.ToInt32(x, 16)).ToArray(); log.SumAt = (v[0], v[1], v[2]); }
        for (int i = 3; i + 1 < a.Length; i++)
            if (a[i] == "--entrypoke") { var p = a[i + 1].Split('='); log.EntryPokes.Add((Convert.ToInt32(p[0], 16), p[1].Split(',').Select(x => Convert.ToByte(x, 16)).ToArray())); }
        nes.Hooks = log;
        byte[]? ram = null, pal = null, chr = null;
        for (int i = 0; i < frames; i++)
        {
            if (!a.Contains("--noinput")) nes.Pads[0].Buttons = Script(i);
            nes.RunFrame();
            if (ram == null && log.GameEntryCycle >= 0)
            {
                ram = nes.Ram.ToArray();
                pal = Enumerable.Range(0, 32).Select(k => nes.Ppu.PeekVram((ushort)(0x3F00 + k))).ToArray();
                chr = Enumerable.Range(0, 0x2000).Select(k => nes.Mapper.PpuPeek((ushort)k)).ToArray();
            }
        }
        log.Flush();
        Console.Write(log.Log.ToString());
        if (ram != null)
        {
            Console.WriteLine("== RAM at game entry (non-zero bytes in $0000-$01FF and $0300-$0303)");
            var sb = new StringBuilder();
            for (int i = 0; i < 0x800; i++) if (ram[i] != 0 && (i < 0x200 || i is >= 0x300 and < 0x304)) sb.Append($"{i:X3}={ram[i]:X2} ");
            Console.WriteLine(sb.ToString());
            Console.WriteLine("palette: " + string.Join(" ", pal!.Select(x => x.ToString("X2"))));
            var tiles = new List<int>();
            for (int t = 0; t < 512; t++) if (chr!.AsSpan(t * 16, 16).ContainsAnyExcept((byte)0)) tiles.Add(t);
            Console.WriteLine("non-empty CHR tiles: " + Ranges(tiles));
            Console.WriteLine($"CPU at entry: SP={nes.Cpu.SP:X2}");
        }
        return 0;
    }

    static string Ranges(List<int> v)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < v.Count;)
        {
            int j = i; while (j + 1 < v.Count && v[j + 1] == v[j] + 1) j++;
            sb.Append(i == j ? $"{v[i]:X3} " : $"{v[i]:X3}-{v[j]:X3} ");
            i = j + 1;
        }
        return sb.ToString();
    }
}
