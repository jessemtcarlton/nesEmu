using System.Text;
using NesCore;

/// <summary>"uniftest": synthetic UNIF images covering chunk order, PRG/CHR concatenation, mirroring, battery, TVCI, board prefixes and unknown boards.</summary>
static class UnifTest
{
    static int _fail, _pass;
    static void Eq<T>(string what, T got, T exp)
    {
        if (EqualityComparer<T>.Default.Equals(got, exp)) { _pass++; return; }
        _fail++; Console.WriteLine($"FAIL  {what}: expected {exp}, got {got}");
    }

    static void Chunk(MemoryStream ms, string id, byte[] data)
    {
        ms.Write(Encoding.ASCII.GetBytes(id)); ms.Write(BitConverter.GetBytes((uint)data.Length)); ms.Write(data);
    }
    static byte[] Str(string s) => Encoding.ASCII.GetBytes(s + "\0");

    internal static byte[] Build(string board, int mirr, bool battery, int tv, bool reorder, int prgBanks = 4, int chrBanks = 2)
    {
        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("UNIF")); ms.Write(BitConverter.GetBytes(7u)); ms.Write(new byte[24]);
        Chunk(ms, "NAME", Str("test game"));
        Chunk(ms, "MAPR", Str(board));
        // each 16KB PRG chunk starts with its own index; CHR chunks (8KB) start with 0x40 + index
        var order = Enumerable.Range(0, prgBanks).ToList();
        if (reorder) order.Reverse();
        foreach (int i in order) { var d = new byte[0x4000]; d[0] = (byte)i; Chunk(ms, "PRG" + i.ToString("X"), d); }
        var corder = Enumerable.Range(0, chrBanks).ToList();
        if (reorder) corder.Reverse();
        foreach (int i in corder) { var d = new byte[0x2000]; d[0] = (byte)(0x40 + i); Chunk(ms, "CHR" + i.ToString("X"), d); }
        if (mirr >= 0) Chunk(ms, "MIRR", new[] { (byte)mirr });
        if (battery) Chunk(ms, "BATR", new byte[] { 1 });
        if (tv >= 0) Chunk(ms, "TVCI", new[] { (byte)tv });
        Chunk(ms, "CTRL", new byte[] { 1 });
        return ms.ToArray();
    }

    public static int Run()
    {
        var nes = new Nes();
        // chunk order: PRG1 before PRG0 must still concatenate in index order
        var c = Cartridge.FromBytes(nes, Build("NES-SNROM", 1, true, 0, reorder: true, prgBanks: 16, chrBanks: 2));
        Eq("SNROM mapper", c.MapperNumber, 1);
        Eq("PRG size", c.Prg.Length, 16 * 0x4000);
        bool order = true; for (int i = 0; i < 16; i++) order &= c.Prg[i * 0x4000] == i;
        Eq("PRG chunk order", order, true);
        Eq("CHR order", (c.Chr[0], c.Chr[0x2000]), ((byte)0x40, (byte)0x41));
        Eq("battery", c.HasBattery, true);
        Eq("mirroring V", c.Mirroring, MirrorMode.Vertical);
        Eq("NTSC", c.Region, Region.Ntsc);
        Eq("not chr ram", c.ChrIsRam, false);

        c = Cartridge.FromBytes(nes, Build("HVC-NROM-256", 0, false, 1, reorder: false, prgBanks: 2, chrBanks: 1));
        Eq("NROM mapper", c.MapperNumber, 0); Eq("mirroring H", c.Mirroring, MirrorMode.Horizontal);
        Eq("PAL via TVCI", c.Region, Region.Pal); Eq("no battery", c.HasBattery, false);

        c = Cartridge.FromBytes(nes, Build("UNL-TLROM", 4, false, -1, false, prgBanks: 8, chrBanks: 0));
        Eq("TLROM mapper", c.MapperNumber, 4); Eq("four-screen", c.Mirroring, MirrorMode.FourScreen); Eq("chr ram when no CHR chunk", c.ChrIsRam, true);

        c = Cartridge.FromBytes(nes, Build("NES-TKSROM", 2, false, -1, false));
        Eq("TKSROM -> 118", c.MapperNumber, 118); Eq("single screen A", c.Mirroring, MirrorMode.SingleScreenA);
        Eq("SOROM prg ram", Cartridge.FromBytes(nes, Build("NES-SOROM", 0, true, -1, false, 16)).PrgRamSize, 0x4000);
        Eq("UNROM", Cartridge.FromBytes(nes, Build("NES-UOROM", 1, false, -1, false, 8, 0)).MapperNumber, 2);
        Eq("ExROM", Cartridge.FromBytes(nes, Build("HVC-ELROM", 1, false, -1, false, 8, 8)).MapperNumber, 5);
        Eq("NES-EVENT", Cartridge.FromBytes(nes, Build("NES-EVENT", 1, false, -1, false, 16, 0)).MapperNumber, 105);
        Eq("NES-ZZ", Cartridge.FromBytes(nes, Build("NES-ZZ", 1, false, -1, false, 16, 16)).MapperNumber, 37);

        try { Cartridge.FromBytes(nes, Build("UNL-NOSUCHBOARD-9", 1, false, -1, false)); Eq("unknown board throws", false, true); }
        catch (NotSupportedException e) { Eq("unknown board names the board", e.Message.Contains("UNL-NOSUCHBOARD-9"), true); }

        // through Cartridge.Load as .unf, and inside a zip
        var raw = Build("NES-NROM-128", 1, false, -1, false, 1, 1);
        c = Cartridge.Load(nes, raw, "game.unf");
        Eq("Load .unf", c.MapperNumber, 0);
        var zms = new MemoryStream();
        using (var za = new System.IO.Compression.ZipArchive(zms, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            using (var w = za.CreateEntry("readme.txt").Open()) w.Write(new byte[100]);
            using (var w = za.CreateEntry("game.unf").Open()) w.Write(raw);
        }
        c = Cartridge.Load(nes, zms.ToArray(), "pack.zip");
        Eq("zip with .unf", c.MapperNumber, 0);

        Console.WriteLine($"uniftest: {_pass} checks passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }
}
