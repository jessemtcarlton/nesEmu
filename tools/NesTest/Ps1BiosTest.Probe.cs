using System.Buffers.Binary;
using NesCore.Media;
using Ps1Core;

/// <summary>
/// ps1bios probe: what a game sees when a BIOS hands over to it, by running it as a black box. A disc boots until the CPU reaches
/// the boot program's entry; then the registers, the I/O state and the kernel's observable structures (the table of tables, the
/// event and thread control blocks, the interrupt chains' lengths) are printed. Only values a game can read are printed, never a
/// BIOS byte: code addresses are shown as "kernel RAM" or "ROM", not as their contents.
///   NesTest ps1bios probe --bios file|builtin [--disc path]
/// </summary>
static partial class Ps1BiosTest
{
    static int Probe(string[] a)
    {
        string? bios = null, disc = null;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--bios" && i + 1 < a.Length) bios = a[++i];
            else if (a[i] == "--disc" && i + 1 < a.Length) disc = a[++i];
        }
        var b = bios == null || bios == "builtin" ? Ps1BuiltInBios.For('U') : Ps1Bios.FromFile(bios);
        var ps = new Playstation { BiosFor = _ => b };
        uint entry;
        if (disc != null)
        {
            var img = CdImage.Open(disc);
            var boot = Ps1Disc.BootPath(img) ?? throw new InvalidDataException("no boot file");
            var exe = Ps1Disc.Read(img, boot, Psx.RamSize) ?? throw new InvalidDataException("boot file unreadable");
            entry = BinaryPrimitives.ReadUInt32LittleEndian(exe.AsSpan(0x10));
            ps.LoadDiscs([img], [("probe", Path.GetFileName(disc))], 0);
        }
        else
        {
            var exe = LoopExe();
            entry = 0x80010000;
            ps.LoadExe(exe);
        }
        var m = ps.Machine;
        m.Cpu.BeforeInstruction = pc => pc != entry;
        int frames = 0;
        while (frames < 20000 && ps.RunFrame()) frames++;
        m.Cpu.BeforeInstruction = null;
        Console.WriteLine($"BIOS {b.Model}: {(m.Cpu.Pc == entry ? "at the entry" : "did not reach the entry")} {entry:X8} after {frames} frames, {m.Cycles} cycles");
        Dump(m);
        return 0;
    }

    static string Where(uint v)
    {
        uint p = v & 0x1FFFFFFF;
        if (v == 0) return "0";
        if (p >= 0x1FC00000 && p < 0x1FC80000) return $"ROM({(v >> 28):X})";
        if (p < 0x10000) return $"{v:X8}";
        return $"{v:X8}";
    }

    static void Dump(Psx m)
    {
        var c = m.Cpu;
        var names = new[] { "zr", "at", "v0", "v1", "a0", "a1", "a2", "a3", "t0", "t1", "t2", "t3", "t4", "t5", "t6", "t7", "s0", "s1", "s2", "s3", "s4", "s5", "s6", "s7", "t8", "t9", "k0", "k1", "gp", "sp", "fp", "ra" };
        Console.WriteLine("registers: " + string.Join(" ", Enumerable.Range(1, 31).Select(i => $"{names[i]}={Where(c.R[i])}")));
        Console.WriteLine($"cop0: sr={c.Sr:X8} cause={c.Cause:X8} epc={Where(c.Epc)}");
        Console.WriteLine($"irq: i_stat={m.IStat:X3} i_mask={m.IMask:X3}; dma: dpcr={m.Read32(0x1F8010F0):X8} dicr={m.Read32(0x1F8010F4):X8}");
        Console.WriteLine($"memctrl: " + string.Join(" ", Enumerable.Range(0, 9).Select(i => $"{m.MemControl[i]:X8}")) + $" ramsize={m.RamSizeReg:X8} cache={m.CacheControl:X8}");
        for (int t = 0; t < 3; t++) Console.WriteLine($"timer {t}: mode={m.Read32(0x1F801104u + (uint)t * 16) & 0xFFFF:X4} target={m.Read32(0x1F801108u + (uint)t * 16) & 0xFFFF:X4}");
        Console.WriteLine($"gpu: stat={m.Gpu.Status:X8} display {(m.Gpu.DisplayOff ? "off" : "on")}; cd: stat={m.Cd.Stat:X2} mode={m.Cd.Mode:X2} int_enable={m.Cd.IntEnable:X2} flags={m.Cd.IntFlags:X2}; spu: ctrl={m.Spu.Read(0xDAA):X4} vol={m.Spu.Read(0xD80):X4}/{m.Spu.Read(0xD82):X4}");
        uint W(uint a) => BinaryPrimitives.ReadUInt32LittleEndian(m.Ram.AsSpan((int)(a & 0x1FFFFC)));
        Console.WriteLine($"ram: [0]={W(0):X8} [60]={W(0x60):X8} [64]={W(0x64):X8} [68]={W(0x68):X8} [DFFC]={W(0xDFFC):X8} cmdline=\"{Cstr(m, 0x180)}\"");
        for (uint t = 0x100; t < 0x158; t += 8) if (W(t) != 0 || W(t + 4) != 0) Console.WriteLine($"table {t:X3}: base={W(t):X8} size={W(t + 4):X}");
        // the exception chains
        uint excb = W(0x100);
        for (int p = 0; p < 4; p++)
        {
            int n = 0;
            for (uint e = W(excb + (uint)p * 8); e != 0 && n < 32; e = W(e)) n++;
            Console.WriteLine($"chain {p}: {n} elements");
        }
        uint evcb = W(0x120), evSize = W(0x124);
        for (uint i = 0; i < evSize / 0x1C; i++)
        {
            uint e = evcb + i * 0x1C;
            if (W(e + 4) != 0) Console.WriteLine($"event {i:X2}: class={W(e):X8} status={W(e + 4):X4} spec={W(e + 8):X4} mode={W(e + 12):X4} func={(W(e + 16) == 0 ? "0" : "set")}");
        }
        uint tcb = W(0x110), tcbSize = W(0x114), cur = W(W(0x108));
        for (uint i = 0; i < tcbSize / 0xC0; i++)
        {
            uint t = tcb + i * 0xC0;
            Console.WriteLine($"tcb {i}: status={W(t):X4} [4]={W(t + 4):X4} sr={W(t + 0x94):X8}{(t == (cur & 0x1FFFFF) || (t | 0xA0000000) == cur || (t | 0x80000000) == cur ? " (current)" : "")}");
        }
        Console.WriteLine($"fcb={W(0x140):X8}/{W(0x144):X} dcb={W(0x150):X8}/{W(0x154):X}");
    }

    static string Cstr(Psx m, uint a)
    {
        var sb = new System.Text.StringBuilder();
        for (uint i = 0; i < 128; i++) { byte ch = m.Ram[(a + i) & 0x1FFFFF]; if (ch == 0) break; sb.Append(ch is >= 32 and < 127 ? (char)ch : '.'); }
        return sb.ToString();
    }

    /// <summary>A PS-X EXE at 80010000h that loops (the kernel's state is then the BIOS's own).</summary>
    static byte[] LoopExe(params uint[] code)
    {
        if (code.Length == 0) code = [0x1000FFFF, 0];
        var exe = new byte[0x800 + Math.Max(0x800, code.Length * 4)];
        "PS-X EXE"u8.CopyTo(exe);
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x10), 0x80010000);
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x18), 0x80010000);
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x1C), (uint)(exe.Length - 0x800));
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x30), 0x801FFF00);
        for (int i = 0; i < code.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x800 + i * 4), code[i]);
        return exe;
    }
}
