using System.IO.Compression;
using AtariCore;
using NesCore.Systems;

/// <summary>
/// lynxprobe &lt;rom or folder&gt; [--bios zip-or-file] [--frames N] [--shots dir]: runs Lynx games headless, with the original boot
/// ROM when given (a black-box comparison: it is run, never disassembled), and reports where the CPU first runs from RAM (the
/// hand-over from the boot ROM) and what the cartridge reads up to then, then a screenshot after N frames.
/// </summary>
static class LynxProbe
{
    public static int Run(string[] a)
    {
        string? bios = null, shots = null; int frames = 600, traceCount = 0; bool hwOnly = false; int untilPage = -1; long bootCycles = 200_000;
        var inputs = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--bios": bios = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i]); break;
                case "--shots": shots = a[++i]; break;
                case "--trace": traceCount = int.Parse(a[++i]); break;
                case "--hw": hwOnly = true; break;
                case "--until-page": untilPage = Convert.ToInt32(a[++i], 16); break;
                case "--boot-cycles": bootCycles = long.Parse(a[++i]); break;
                default: inputs.Add(a[i]); break;
            }
        }
        byte[]? boot = null;
        if (bios != null)
        {
            if (bios.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var z = ZipFile.OpenRead(bios);
                var e = z.Entries.First(x => x.Length == 512);
                using var s = e.Open(); boot = new byte[512]; s.ReadExactly(boot);
            }
            else boot = File.ReadAllBytes(bios);
        }
        if (shots != null) Directory.CreateDirectory(shots);
        CoreTest.AtariEntry(LynxPlatform.Id);
        var entry = Platforms.Find(LynxPlatform.Id)!;
        var roms = inputs.SelectMany(p => File.Exists(p) ? new[] { p } : Directory.GetFiles(p, "*.zip").Order().ToArray()).ToList();
        foreach (var rom in roms)
        {
            byte[] data = File.ReadAllBytes(rom);
            string name = Path.GetFileName(rom);
            if (RomFiles.IsZip(data)) (data, name, _, _) = RomFiles.ExtractRom(data, name, entry.Extensions);
            var l = new Lynx();
            l.Load(new BeamRacer.Sdk.LoadRequest { Image = data, FileName = name, Bios = boot, Settings = PluginSettings.Defaults(entry), HostSampleRate = 48000 });
            // the whole boot, watched from outside: the cartridge bytes read (as runs), the RAM written (as runs), and where the
            // CPU runs outside the boot ROM (as runs of pages), until it has run a while from RAM
            var readRuns = new List<(int Page, int Off, int Len)>();
            var writeRuns = new List<(int Start, int Len)>();
            var pcRuns = new List<(int Page, long Cycle)>();
            // copies: a cartridge byte read, then written to RAM unchanged within a few accesses
            var copies = new List<(int Cart, int Ram, int Len)>();
            int lastCart = -1, lastVal = -1, sinceCart = 99;
            long ramCycles = 0;
            if (boot != null)
            {
                int shown = 0;
                l.Trace = (addr, v, w) =>
                {
                    if (ramCycles > 0 && shown < traceCount && (!hwOnly || addr is >= 0xFC00 and < 0xFE00 or 0xFFF9)) { shown++; Console.WriteLine($"     {(w ? 'W' : 'R')} {addr:X4} {v:X2} PC={l.Cpu.PC:X4}"); }
                    sinceCart++;
                    if (w && sinceCart < 12 && v == lastVal && addr < 0xFC00 && lastCart >= 0)
                    {
                        if (copies.Count > 0 && copies[^1].Cart + copies[^1].Len == lastCart && copies[^1].Ram + copies[^1].Len == addr)
                            copies[^1] = (copies[^1].Cart, copies[^1].Ram, copies[^1].Len + 1);
                        else copies.Add((lastCart, addr, 1));
                        lastCart = -1;
                    }
                    if (!w && addr is 0xFCB2 or 0xFCB3)
                    {
                        int off = (l.Cart.Offset - 1) & 0x7FF;
                        lastCart = l.Cart.Page * l.Cart.PageSize + off; lastVal = v; sinceCart = 0;
                        if (readRuns.Count > 0 && readRuns[^1].Page == l.Cart.Page && readRuns[^1].Off + readRuns[^1].Len == off)
                            readRuns[^1] = (readRuns[^1].Page, readRuns[^1].Off, readRuns[^1].Len + 1);
                        else readRuns.Add((l.Cart.Page, off, 1));
                    }
                    if (w && addr is >= 0x0200 and < 0xFC00)
                    {
                        if (writeRuns.Count > 0 && writeRuns[^1].Start + writeRuns[^1].Len == addr) writeRuns[^1] = (writeRuns[^1].Start, writeRuns[^1].Len + 1);
                        else if (writeRuns.Count == 0 || addr < writeRuns[^1].Start || addr >= writeRuns[^1].Start + writeRuns[^1].Len) writeRuns.Add((addr, 1));
                    }
                };
                for (long n = 0; n < 3_000_000 + bootCycles; n++)
                {
                    int page = l.Cpu.PC >> 8;
                    if (page < 0xFE && l.Cpu.Cycles > 100 && (pcRuns.Count == 0 || pcRuns[^1].Page != page)) pcRuns.Add((page, l.Cpu.Cycles));
                    if (page < 0xFE && l.Cpu.Cycles > 100 && ramCycles++ == 0)
                    {
                        Console.WriteLine("   at hand-over: 0200: " + Convert.ToHexString(l.Ram, 0x200, 48) + " 5000: " + Convert.ToHexString(l.Ram, 0x5000, 16)
                            + $" PC={l.Cpu.PC:X4} S={l.Cpu.S:X2} A={l.Cpu.A:X2} X={l.Cpu.X:X2} Y={l.Cpu.Y:X2}");
                        Console.WriteLine("   small writes: " + string.Join(" ", writeRuns.Skip(1).Take(40).Select(r => $"{r.Start:X4}x{r.Len}")));
                        Console.WriteLine("   zero page: " + Convert.ToHexString(l.Ram, 0, 256));
                    }
                    if (ramCycles > bootCycles) break;
                    l.Cpu.Step();
                }
                l.Trace = null;
            }
            Console.WriteLine("   cart runs: " + string.Join(" ", readRuns.Take(16).Select(r => $"p{r.Page}+{r.Off:X3}x{r.Len}")) + (readRuns.Count > 16 ? $" ... ({readRuns.Count})" : ""));
            Console.WriteLine("   ram runs: " + string.Join(" ", writeRuns.Where(r => r.Len > 4).Take(16).Select(r => $"{r.Start:X4}x{r.Len}")));
            Console.WriteLine("   copies: " + string.Join(" ", copies.Where(c => c.Len >= 8).Take(30).Select(c => $"{c.Cart:X5}->{c.Ram:X4}x{c.Len:X}")));
            Console.WriteLine("   pc pages: " + string.Join(" ", pcRuns.Take(24).Select(r => $"{r.Page:X2}@{r.Cycle}")));
            uint ramHash = DiffTest.FnvBasis;
            for (int i = 0; i < 0x10000; i++) ramHash = (ramHash ^ l.Ram[i]) * DiffTest.FnvPrime;
            string sp = $"S={l.Cpu.S:X2} A={l.Cpu.A:X2} X={l.Cpu.X:X2} Y={l.Cpu.Y:X2} P={l.Cpu.P:X2} MAPCTL={l.MapCtl:X2}";
            if (untilPage >= 0)
            {
                for (long n = 0; n < 40_000_000 && l.Cpu.PC >> 8 != untilPage; n++) l.Cpu.Step();
                var m = l.Mikey;
                Console.WriteLine($"   at page {untilPage:X2}: PC={l.Cpu.PC:X4} S={l.Cpu.S:X2} A={l.Cpu.A:X2} X={l.Cpu.X:X2} Y={l.Cpu.Y:X2} P={l.Cpu.P:X2} MAPCTL={l.MapCtl:X2} cycle {l.Cpu.Cycles}");
                Console.WriteLine($"   mikey: IODIR={m.IoDir:X2} IODAT={m.IoDat:X2} SYSCTL1={m.SysCtl1:X2} DISPCTL={m.DispCtl:X2} DISPADR={m.DispAdr:X4} PBKUP={m.PBackup:X2} pending={m.Pending:X2} cart page {l.Cart.Page} off {l.Cart.Offset}");
                Console.WriteLine("   timers: " + string.Join(" ", Enumerable.Range(0, 8).Select(t => $"{m.TBackup[t]:X2}/{m.TCtlA[t]:X2}/{m.TCount[t]:X2}/{m.TCtlB[t]:X2}")));
                Console.WriteLine($"   suzy: SPRSYS={l.Suzy.SprSys:X2} BUSEN={l.Suzy.SuzyBusEn:X2}");
                Console.WriteLine("   zp: " + Convert.ToHexString(l.Ram, 0, 256));
                Console.WriteLine("   stack: " + Convert.ToHexString(l.Ram, 0x1E0, 32));
                Console.WriteLine("   fffa: " + Convert.ToHexString(l.Ram, 0xFFF0, 16));
            }
            int colours = 0; string err = "";
            try
            {
                for (int f = 0; f < frames; f++)
                {
                    int b = f % 120 < 4 && f > 200 ? 0x100 | 0x10 : (f % 60 < 3 ? 0x10 : 0);
                    l.SetInput([(byte)b, (byte)(b >> 8)]);
                    l.RunFrame();
                }
                colours = l.VideoBuffer.Take(l.VideoWidth * l.VideoHeight).Distinct().Count();
            }
            catch (Exception e) { err = e.GetType().Name + ": " + e.Message; }
            Console.WriteLine($"{Path.GetFileNameWithoutExtension(rom),-44} {sp} ram={ramHash:x8} colours={colours} fps={l.FrameRate:F2} {err}");
            if (shots != null) CompatTest.Png.Save(l.VideoBuffer, Path.Combine(shots, Path.GetFileNameWithoutExtension(rom) + ".png"), l.VideoWidth, l.VideoHeight);
        }
        return 0;
    }
}
