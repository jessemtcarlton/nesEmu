using System.Diagnostics;
using MdCore;

/// <summary>
/// mdprobe &lt;rom|zip&gt; [--frames n] [--press frame:hex ...] [--idle] [--pc lo[-hi]] [--watch addr] [--vdpregs] [--ctl] [--trail]
/// [--allpcs] [--vrel addr]: runs a Mega Drive cartridge and prints, once a second, the
/// 68000's PC and SR, whether it is stopped, the display and vertical interrupt bits, the Z80's PC and bus state, the VDP status
/// reads and the system-area addresses (A00000h-A1FFFFh: Z80 space, I/O, bus request, cartridge registers) the 68000 read and
/// wrote, with counts; at the end the PCs the 68000 ran most in the last frame (counts only, never the code there), its
/// registers and the VDP's registers; with --pc lo[-hi] the work RAM addresses the instructions there read and wrote in that frame
/// (addresses and counts); --watch the PCs that wrote a work RAM word; --vdpregs the last writes of VDP registers 0, 1 and 10 with
/// frame, line and PC; --ctl the last frame's control-port words; --trail the last changes of flow (from, to, frame, line, SR,
/// SP); --allpcs every PC of the last frame; --vrel how a work RAM word relates to the V counter values read (never its value).
/// The HV counter reads of the last frame are listed with the line. A tool for finding where a cartridge stops without
/// reading its code. Without --press or --idle it gives compat's scripted input.
/// </summary>
static class MdProbe
{
    public static int Run(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("usage: mdprobe <rom|zip> [--frames n] [--press frame:hex ...] [--idle] [--pc lo[-hi]] [--watch addr] [--vdpregs] [--ctl] [--trail] [--allpcs] [--vrel addr]"); return 2; }
        int frames = 1200;
        bool idle = false;
        uint pcLo = uint.MaxValue, pcHi = 0, watch = uint.MaxValue;
        var presses = new List<(int Frame, ushort Buttons)>();
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--frames") frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--idle") idle = true;
            else if (a[i] == "--watch") watch = Convert.ToUInt32(a[++i], 16) & 0xFFFF;
            else if (a[i] == "--pc") { var r = a[++i].Split('-'); pcLo = Convert.ToUInt32(r[0], 16); pcHi = r.Length > 1 ? Convert.ToUInt32(r[1], 16) : pcLo; }
            else if (a[i] == "--press")
            {
                var p = a[++i].Split(':');
                presses.Add((int.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), Convert.ToUInt16(p[1], 16)));
            }
        }
        var md = MdTest.Boot(a[1]);
        Console.WriteLine($"{md.Cart!.Title} [{md.RegionName}]");
        var access = new Dictionary<(uint, bool), int>();
        int status = 0;
        md.SystemTrace = (addr, w) => { access.TryGetValue((addr, w), out int n); access[(addr, w)] = n + 1; };
        md.Vdp.StatusTrace = () => status++;
        // --watch addr: every frame, the PCs that wrote that work RAM word (the first frame each PC did, and how often)
        var writers = new Dictionary<uint, (int First, int Count)>();
        uint pcNow = 0;
        int frameNow = 0;
        if (watch != uint.MaxValue)
        {
            md.StepHook = () => pcNow = md.Cpu.PC & 0xFFFFFF;
            md.RamTrace = (addr, w) =>
            {
                if (!w || (addr & 0xFFFE) != (watch & 0xFFFE)) return;
                writers[pcNow] = writers.TryGetValue(pcNow, out var e) ? (e.First, e.Count + 1) : (frameNow, 1);
            };
        }
        // --vdpregs: the writes of VDP registers 0, 1 and 10 (the interrupt and display bits), with frame, line and PC
        var regLog = new List<string>();
        if (a.Contains("--vdpregs"))
        {
            var prevStep = md.StepHook;
            md.StepHook = () => { pcNow = md.Cpu.PC & 0xFFFFFF; prevStep?.Invoke(); };
            md.Vdp.ControlTrace = w => { if ((w & 0xE000) == 0x8000 && (w >> 8 & 0x1F) is 0 or 1 or 10) { regLog.Add($"r{w >> 8 & 0x1F}={w & 0xFF:X2} f{frameNow} l{md.Vdp.Line} pc {pcNow:X6}"); if (regLog.Count > 40) regLog.RemoveAt(0); } };
        }
        // --trail: the last 48 changes of flow (PCs that did not follow on from the one before) before the 68000 halted
        var trail = new Queue<string>();
        bool trailOn = a.Contains("--trail"), halted = false;
        uint lastPc = 0;
        if (trailOn)
        {
            var prev2 = md.StepHook;
            md.StepHook = () =>
            {
                prev2?.Invoke();
                uint pc = md.Cpu.PC & 0xFFFFFF;
                if (!halted && (pc < lastPc || pc > lastPc + 10)) { trail.Enqueue($"{lastPc:X6}>{pc:X6}@f{frameNow}l{md.Vdp.Line} sr{md.Cpu.SR:X4} sp{md.Cpu.A[7]:X6}"); if (trail.Count > 48) trail.Dequeue(); }
                lastPc = pc;
            };
        }
        var sw = Stopwatch.StartNew();
        for (int f = 1; f <= frames; f++)
        {
            ushort b = idle || presses.Count > 0 ? (ushort)0 : MdTest.ScriptedInput(f - 1);
            foreach (var (pf, pb) in presses) if (f - 1 >= pf && f - 1 < pf + 6) b |= pb;
            md.SetButtons(0, b);
            frameNow = f;
            md.RunFrame();
            if (f % 60 == 0 || f == frames)
            {
                var c = md.Cpu;
                string io = string.Join(' ', access.OrderBy(kv => kv.Key.Item1).Select(kv => $"{(kv.Key.Item2 ? "W" : "R")} {kv.Key.Item1:X6}:{kv.Value}").Take(24));
                Console.WriteLine($"f{f}: PC {c.PC:X6} SR {c.SR:X4}{(c.Stopped ? " stopped" : "")} display {(md.Vdp.DisplayOn ? "on" : "off")} vint {(md.Vdp.VintEnabled ? "on" : "off")} z80 PC {md.Z80.PC:X4} bus {md.Read8(0xA11100):X2} status reads {status}");
                if (io.Length > 0) Console.WriteLine("   " + io);
                access.Clear(); status = 0;
            }
        }
        if (trailOn) Console.WriteLine("flow: " + string.Join(' ', trail));
        if (regLog.Count > 0) Console.WriteLine("VDP register writes: " + string.Join("; ", regLog));
        if (watch != uint.MaxValue)
            Console.WriteLine($"writers of FF{watch:X4}: " + (writers.Count == 0 ? "none" : string.Join(' ', writers.OrderBy(kv => kv.Value.First).Select(kv => $"{kv.Key:X6} (from f{kv.Value.First}, x{kv.Value.Count})"))));
        // --vrel addr: how a work RAM word relates to the V counter values the game read in the last frame (never the word itself)
        var vSeen = new HashSet<int>();
        uint vrel = uint.MaxValue;
        for (int i = 2; i < a.Length - 1; i++) if (a[i] == "--vrel") vrel = Convert.ToUInt32(a[i + 1], 16) & 0xFFFF;
        var hvs = new List<string>();
        md.Vdp.HvTrace = hv => { vSeen.Add(hv >> 8); hvs.Add($"{hv:X4}@{md.Vdp.Line}"); if (hvs.Count > 120) hvs.RemoveAt(0); };
        var ctl = new List<string>();
        if (a.Contains("--ctl")) md.Vdp.ControlTrace = w => { if (ctl.Count < 80) ctl.Add($"{w:X4}@{md.Vdp.Line}"); };
        var hist = new Dictionary<uint, int>();
        var ram = new Dictionary<(uint, bool), int>();
        uint at = 0;
        md.StepHook = () => { at = md.Cpu.PC & 0xFFFFFF; hist.TryGetValue(at, out int n); hist[at] = n + 1; };
        // --pc lo[-hi]: the work RAM addresses the instructions in that range read and wrote in the last frame (addresses only)
        if (pcLo != uint.MaxValue) md.RamTrace = (addr, w) => { if (at >= pcLo && at <= pcHi) { ram.TryGetValue((addr, w), out int n); ram[(addr, w)] = n + 1; } };
        md.RunFrame();
        md.StepHook = null; md.RamTrace = null; md.Vdp.HvTrace = null;
        md.Vdp.ControlTrace = null;
        if (ctl.Count > 0) Console.WriteLine("control writes (last frame): " + string.Join(' ', ctl));
        if (vrel != uint.MaxValue)
        {
            int hi = md.Read8(0xFF0000 | vrel), lo = md.Read8(0xFF0000 | (vrel + 1));
            string Rel(int x) => vSeen.Contains(x) ? "one of the V values read" : vSeen.Count > 0 && x > vSeen.Max() ? "above every V read" : vSeen.Count > 0 && x < vSeen.Min() ? "below every V read" : $"between V values read, {(x % 2 == 0 ? "even" : "odd")}";
            Console.WriteLine($"FF{vrel:X4} high byte: {Rel(hi)}; low byte: {Rel(lo)} (V values read: {vSeen.Count}, all {(vSeen.All(v => v % 2 == 0) ? "even" : vSeen.All(v => v % 2 == 1) ? "odd" : "mixed")})");
        }
        if (hvs.Count > 0) Console.WriteLine("HV reads (value@line): " + string.Join(' ', hvs));
        if (pcLo != uint.MaxValue)
            Console.WriteLine($"work RAM from PCs {pcLo:X6}-{pcHi:X6}: " + string.Join(' ', ram.OrderBy(kv => kv.Key.Item1).Select(kv => $"{(kv.Key.Item2 ? "W" : "R")} FF{kv.Key.Item1:X4}:{kv.Value}").Take(32)));
        var cpu = md.Cpu;
        Console.WriteLine($"D {string.Join(' ', cpu.D.Select(x => x.ToString("X8")))}");
        Console.WriteLine($"A {string.Join(' ', cpu.A.Select(x => x.ToString("X8")))}");
        Console.WriteLine($"VDP regs {string.Join(' ', md.Vdp.Regs.Take(24).Select(x => x.ToString("X2")))}");
        Console.WriteLine("hot PCs (last frame): " + string.Join(' ', hist.OrderByDescending(kv => kv.Value).Take(16).Select(kv => $"{kv.Key:X6}x{kv.Value}")));
        if (a.Contains("--allpcs")) Console.WriteLine("all PCs (last frame): " + string.Join(' ', hist.Keys.Order().Select(k => k.ToString("X6"))));
        Console.WriteLine($"{sw.Elapsed.TotalMilliseconds / frames:F2} ms/frame");
        return 0;
    }
}
