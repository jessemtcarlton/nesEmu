using System.Globalization;

// fdsbiostest call: one call with chosen inputs through the original BIOS and ours, printing everything it changed.
// The way undocumented details are settled by observation (registers, memory and register traffic only).
static partial class FdsBiosTest
{
    static int Explore(string[] a)
    {
        static int Hex(string s) => int.Parse(s, NumberStyles.HexNumber);
        static byte[] HexList(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => (byte)Hex(v)).ToArray();
        int target = Hex(a[2]);
        byte ra = (byte)Hex(Opt(a, "--a") ?? "0"), rx = (byte)Hex(Opt(a, "--x") ?? "0"), ry = (byte)Hex(Opt(a, "--y") ?? "0");
        byte[] inline = HexList(Opt(a, "--inline") ?? "");
        int ioShow = int.Parse(Opt(a, "--io") ?? "40", CultureInfo.InvariantCulture);
        var pokes = new List<(int, byte[])>(); var vpokes = new List<(int, byte[])>();
        for (int i = 3; i + 1 < a.Length; i++)
        {
            if (a[i] is not ("--poke" or "--vram")) continue;
            var parts = a[i + 1].Split('=');
            (a[i] == "--poke" ? pokes : vpokes).Add((Hex(parts[0]), HexList(parts[1])));
        }
        int load = Hex(Opt(a, "--load") ?? "0400");   // where file 1 (ID 1, 40 bytes) loads
        byte[][] sides = [Side(0, 1, 3, new DiskFile(0, 0x6000, Bytes(300, 1)), new DiskFile(1, load, Bytes(40, 2)), new DiskFile(2, 0x1000, Bytes(64, 3), 1))];
        byte[]? original = null;
        try { original = OriginalBios(a); } catch (FileNotFoundException) { }
        foreach (var (name, bios) in new[] { ("original", original), ("ours", Ours()) })
        {
            if (bios == null) continue;
            var r = new Rig(bios, sides) { Timed = a.Contains("--timed") };
            foreach (var (addr, b) in pokes) r.PokeBytes(addr, b);
            foreach (var (addr, b) in vpokes) for (int i = 0; i < b.Length; i++) r.Vram(addr + i, b[i]);
            var ram0 = r.Nes.Ram.ToArray(); var prg0 = r.Nes.Mapper.SaveRam.ToArray();
            var vram0 = new byte[0x3000];
            for (int i = 0; i < 0x2000; i++) vram0[i] = r.Nes.Mapper.PpuPeek((ushort)i);
            for (int i = 0x2000; i < 0x3000; i++) vram0[i] = r.Nes.Ppu.PeekVram((ushort)i);
            var oam0 = r.Nes.Ppu.Oam.ToArray();
            var o = r.Call(target, ra, rx, ry, inline, diskIo: a.Contains("--diskio"), p: Opt(a, "--p") is { } ps ? (byte)Hex(ps) : null);
            Console.WriteLine($"== {name}: A={o.A:X2} X={o.X:X2} Y={o.Y:X2} P={o.P:X2} cycles={o.Cycles}{(o.TimedOut ? " TIMED OUT" : "")} ctrl={o.PpuCtrl:X2} mask={o.PpuMask:X2}");
            static string Changes(byte[] before, byte[] after, int len, int skipFrom = -1, int skipTo = -1)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < len; i++) if (before[i] != after[i] && (i < skipFrom || i > skipTo)) sb.Append($"{i:X4}:{before[i]:X2}>{after[i]:X2} ");
                return sb.ToString();
            }
            Console.WriteLine("  RAM   " + Changes(ram0, o.Ram, 0x800, 0x1E0, 0x1FF));
            Console.WriteLine("  PRG   " + Changes(prg0, o.PrgRam, 0x0FF0));
            Console.WriteLine("  VRAM  " + Changes(vram0, o.Vram, 0x3000));
            Console.WriteLine("  OAM   " + Changes(oam0, o.Oam, 256));
            Console.WriteLine($"  IO ({o.Io.Count}) " + string.Join(" ", o.Io.Take(ioShow)));
        }
        return 0;
    }
}
