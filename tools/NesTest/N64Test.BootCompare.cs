using System.Buffers.Binary;
using N64Core;

// n64test --part bootcmp: what the cartridge's own IPL3 leaves against the boot past it (N64.BootDirect), at the moment the
// CPU first reaches the game's entry point: the system words at 80000300h-8000031Fh (osTvType, osRomType, osRomBase,
// osResetType, osCicId, osVersion, osMemSize and the rest) and the RDRAM ranges that differ (offsets only, never their
// bytes), the CPU's registers that differ and the time taken.
//   NesTest n64test --part bootcmp --rom file
static partial class N64Test
{
    static void BootCompare(string path)
    {
        var rom = ReadCartridge(path);
        var ipl = new Nintendo64 { ExpansionPak = !_noExpansion };
        ipl.Machine.Rdp.Threaded = false;
        ipl.LoadRom(rom);
        var direct = new Nintendo64 { SkipIpl3 = true, ExpansionPak = !_noExpansion };
        direct.Machine.Rdp.Threaded = false;
        direct.LoadRom(rom);
        uint entry = ipl.Machine.Cart.EntryPoint;
        var m = ipl.Machine;
        long limit = m.Cycles + 200_000_000;
        // step until the IPL3 jumps to an address in RDRAM (the entry point, or the 6103 / 6106 load address)
        while (m.Cycles < limit && !(m.Cpu.Pc >= 0x80000000 && m.Cpu.Pc < 0x80800000 && m.Cpu.Pc >= 0x80000400))
        {
            long until = Math.Min(m.NextEvent, m.Cycles + 1000);
            while (m.Cycles < until && !(m.Cpu.Pc >= 0x80000400 && m.Cpu.Pc < 0x80800000)) m.Cpu.Step();
            if (m.Cycles >= m.NextEvent) m.RunEvents();
        }
        var d = direct.Machine;
        Console.WriteLine($"BOOTCMP {Path.GetFileNameWithoutExtension(path)}: CIC {m.Cart.Cic}, entry {entry:X8}; the IPL3 reached {m.Cpu.Pc:X8} "
            + $"after {m.Cycles} cycles (the direct boot starts at {d.Cpu.Pc:X8})");
        var words = new List<string>();
        for (uint a = 0x300; a < 0x320; a += 4)
            words.Add($"{a:X3}: {BinaryPrimitives.ReadUInt32BigEndian(m.Rdram.AsSpan((int)a)):X8} / {BinaryPrimitives.ReadUInt32BigEndian(d.Rdram.AsSpan((int)a)):X8}");
        Console.WriteLine("  system words (IPL3 / direct): " + string.Join(", ", words));
        // RDRAM ranges that differ, in 4 KB pages
        var ranges = new List<string>();
        int start = -1;
        int pages = (int)(m.RdramSize / 4096);
        for (int pg = 0; pg <= pages; pg++)
        {
            bool diff = pg < pages && !m.Rdram.AsSpan(pg * 4096, 4096).SequenceEqual(d.Rdram.AsSpan(pg * 4096, 4096));
            if (diff && start < 0) start = pg;
            if (!diff && start >= 0) { ranges.Add($"{start * 4096:X6}-{pg * 4096 - 1:X6}"); start = -1; }
        }
        Console.WriteLine($"  RDRAM pages that differ: {(ranges.Count == 0 ? "none" : string.Join(" ", ranges.Take(40)))}{(ranges.Count > 40 ? " ..." : "")}");
        var regs = new List<string>();
        for (int r = 1; r < 32; r++) if (m.Cpu.R[r] != d.Cpu.R[r]) regs.Add($"r{r} {m.Cpu.R[r]:X16} / {d.Cpu.R[r]:X16}");
        Console.WriteLine("  registers that differ (IPL3 / direct): " + (regs.Count == 0 ? "none" : string.Join(", ", regs)));
        Console.WriteLine($"  Status {m.Cpu.Status:X8} / {d.Cpu.Status:X8}; MI mask {m.MiMask:X2} / {d.MiMask:X2}; SP status {m.Rsp.ReadReg(0x04040010):X8} / {d.Rsp.ReadReg(0x04040010):X8}; "
            + $"PI status {m.Pi.Read(0x04600010):X8} / {d.Pi.Read(0x04600010):X8}");
        ipl.Dispose();
        direct.Dispose();
    }
}
