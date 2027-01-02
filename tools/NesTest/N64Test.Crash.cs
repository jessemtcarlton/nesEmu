using System.Buffers.Binary;
using N64Core;

// n64test --part crash: where a cartridge first takes one of the exceptions named by --codes (default: address, bus and
// reserved-instruction errors and breaks; 2 and 3 add TLB misses). The cartridge runs frame by frame keeping the previous
// frame's snapshot; at the frame the exception comes in, it goes back and steps that frame one instruction at a time, then
// prints the last addresses run (as runs of consecutive addresses), how often each kind of instruction ran in the last 4000
// (the mnemonic only: which parts of the emulated CPU the game was using, never a listing of its code) and the CPU's state.
//   NesTest n64test --part crash --rom file [--frames N] [--press N] [--codes 4,5,10]
static partial class N64Test
{
    static void Crash(string path, int frames, int press, int[] codes)
    {
        var core = new Nintendo64 { ExpansionPak = !_noExpansion };
        core.Machine.Rdp.Threaded = false;
        core.LoadRom(ReadCartridge(path));
        var m = core.Machine;
        var cpu = m.Cpu;
        long Count() { long n = 0; foreach (int c in codes) n += cpu.ExceptionsByCode[c]; return n; }
        var prev = new MemoryStream();
        for (int f = 0; f < frames; f++)
        {
            prev.SetLength(0);
            core.SaveStateRaw(prev);
            long before = Count();
            core.ApplyInput(PressFrame(f, press));
            core.RunFrame();
            if (Count() == before) continue;
            // back to the frame's start: step it
            core.LoadStateRaw(prev.ToArray());
            core.ApplyInput(PressFrame(f, press));
            long baseline = Count();
            var ring = new uint[4000];
            long n = 0;
            m.FrameDone = false;
            bool hit = false;
            while (!m.FrameDone && !hit)
            {
                long until = Math.Min(m.NextEvent, m.Cycles + 100000);
                while (m.Cycles < until)
                {
                    ring[n++ % ring.Length] = cpu.Pc;
                    cpu.Step();
                    if (Count() != baseline) { hit = true; break; }
                }
                if (!hit) m.RunEvents();
            }
            Console.WriteLine($"CRASH {Path.GetFileNameWithoutExtension(path)}: frame {f}, exception {(cpu.Cause >> 2) & 31} at {(uint)cpu.Epc:X8} "
                + $"(BadVAddr {(uint)cpu.BadVAddr:X8}, Status {cpu.Status:X8}, Cause {cpu.Cause:X8}), {n} instructions stepped");
            // the last 48 addresses as runs
            var runs = new List<string>();
            long from = Math.Max(0, n - 48);
            uint start = ring[from % ring.Length], last = start;
            for (long i = from + 1; i < n; i++)
            {
                uint pc = ring[i % ring.Length];
                if (pc == last + 4) { last = pc; continue; }
                runs.Add(start == last ? $"{start:X8}" : $"{start:X8}-{last:X8}");
                start = last = pc;
            }
            runs.Add(start == last ? $"{start:X8}" : $"{start:X8}-{last:X8}");
            Console.WriteLine("  last addresses: " + string.Join(" ", runs));
            var kinds = new Dictionary<string, int>(StringComparer.Ordinal);
            Span<byte> w = stackalloc byte[4];
            for (long i = Math.Max(0, n - ring.Length); i < n; i++)
            {
                uint pc = ring[i % ring.Length];
                if (pc < 0x80000000 || pc >= 0xC0000000) { kinds["(mapped)"] = kinds.GetValueOrDefault("(mapped)") + 1; continue; }
                BinaryPrimitives.WriteUInt32BigEndian(w, m.Read32(pc & 0x1FFFFFFF));
                string text = DisasmVr4300.Instance.Decode(w, pc, 0).Text;
                string op = text.Split(' ', 2)[0];
                kinds[op] = kinds.GetValueOrDefault(op) + 1;
            }
            Console.WriteLine("  kinds run: " + string.Join(", ", kinds.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}")));
            return;
        }
        Console.WriteLine($"CRASH {Path.GetFileNameWithoutExtension(path)}: none of the exceptions {string.Join(",", codes)} in {frames} frames");
    }

    static NesCore.Systems.InputFrame PressFrame(int f, int press)
    {
        var input = new NesCore.Systems.InputFrame();
        if (press > 0 && f >= press)
        {
            int phase = (f - press) % 120;
            if (phase < 10) input[0] = 0x08;
            else if (phase is >= 60 and < 70) input[0] = 0x01;
        }
        return input;
    }
}
